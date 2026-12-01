using System.Diagnostics;
using System.IO;
using System.Windows;
using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Application.Settings;
using ArtVault.Desktop.Settings;
using ArtVault.Desktop.Storage;
using ArtVault.Domain;
using ArtVault.Host;
using ArtVault.Infrastructure.Data;
using ArtVault.Infrastructure.Profiles;
using WpfApplication = System.Windows.Application;

namespace ArtVault.Desktop;

public partial class App : WpfApplication
{
    private static Mutex? _singleInstanceMutex;
    private ProfileManager? _profiles;
    private InternalWebHost? _host;
    private HybridMainWindow? _window;
    private AppSettingsWindow? _settingsWindow;
    private readonly CancellationTokenSource _updateLifetime = new();
    private Task<GitHubUpdateChecker.Result>? _pendingUpdateCheck;
    private GitHubUpdateChecker.Result? _lastUpdateCheck;
    private bool _switching;
    private DataLocationResolver.Resolution? _location;

    private bool _openLegacyWizard;

    protected override async void OnStartup(StartupEventArgs e)
    {
        // CRITICAL: prevent WPF from shutting down when first-run dialog closes
        // (default OnLastWindowClose would exit before Shell is created).
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        StartupLog.Write(AppKind.ArtVault, "startup", "OnExplicitShutdown set");

        _openLegacyWizard = e.Args.Any(a =>
            string.Equals(a, "--discover-legacy", StringComparison.OrdinalIgnoreCase));

        DispatcherUnhandledException += (_, args) =>
        {
            StartupLog.Write(AppKind.ArtVault, "dispatcher-ex", args.Exception.ToString());
            try
            {
                NativeErrorWindow.ShowSafe(
                    MainWindow,
                    NativeUiStrings.T("msg.fatalTitle"),
                    NativeUiStrings.T("msg.fatalBody"),
                    args.Exception,
                    BootstrapStore.GetDirectory(AppKind.ArtVault),
                    GlobalAppSettings.NormalizeLanguage(
                        GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault).Language));
            }
            catch
            {
                // last resort — still never dump raw MessageBox stack as primary UX if dialog fails
            }
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            var text = args.ExceptionObject?.ToString() ?? "unknown";
            StartupLog.Write(AppKind.ArtVault, "fatal", text);
            try
            {
                NativeErrorWindow.ShowSafe(
                    null,
                    NativeUiStrings.T("msg.fatalTitle"),
                    NativeUiStrings.T("msg.fatalBody"),
                    args.ExceptionObject as Exception,
                    BootstrapStore.GetDirectory(AppKind.ArtVault),
                    "ru");
            }
            catch { /* ignore */ }
        };

        base.OnStartup(e);

        const string mutexName = @"Local\Lightko.ArtVault";
        // The named handle itself is the guard. No thread needs to own the mutex.
        _singleInstanceMutex = new Mutex(false, mutexName, out var createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            MessageBox.Show(NativeUiStrings.T("msg.alreadyRunning"), "ArtVault", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        try
        {
            _location = await ResolveLocationInteractiveAsync().ConfigureAwait(true);
            if (_location is null)
            {
                StartupLog.Write(AppKind.ArtVault, "startup-cancel", "no location");
                Shutdown();
                return;
            }

            await StartShellAsync(_location).ConfigureAwait(true);
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            StartupLog.Write(AppKind.ArtVault, "shell-ready", _location.DataRoot ?? "legacy");

            await MaybeOfferLegacyDiscoveryAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StartupLog.Write(AppKind.ArtVault, "startup-failed", ex.ToString());
            try
            {
                NativeErrorWindow.ShowSafe(
                    null,
                    NativeUiStrings.T("msg.fatalTitle"),
                    NativeUiStrings.T("msg.fatalBody"),
                    ex,
                    BootstrapStore.GetDirectory(AppKind.ArtVault),
                    "ru");
            }
            catch { /* ignore */ }
            Shutdown();
        }
    }

    private async Task StartShellAsync(DataLocationResolver.Resolution location)
    {
        _profiles = new ProfileManager(location.Provider);

        var startId = ResolveStartupProfileId();
        if (startId is not (ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18))
            startId = ProfileIds.Classic;

        var session = await _profiles.OpenAsync(startId).ConfigureAwait(true);
        var active = new ActiveProfileContext(
            session,
            ProfileIds.ArtVaultProfiles,
            appKind: "artvault",
            dataRoots: location.Provider);

        var webRoot = ResolveClassicWebRoot();
        _host = await InternalWebHost.StartAsync(active, webRoot).ConfigureAwait(true);

        var webView2 = DataLocationResolver.ResolveWebView2Folder(location.Provider, AppKind.ArtVault);
        _window = new HybridMainWindow(
            _host,
            SwitchProfileAsync,
            webView2UserDataFolder: webView2,
            openStorageSettings: OpenAppSettings);
        MainWindow = _window;
        _window.Show();
        PersistLastProfile(startId);
        TouchBootstrapOpened();

        if (string.Equals(Environment.GetEnvironmentVariable("ARTVAULT_SMOKE_MATRIX"), "1", StringComparison.Ordinal))
            _ = RunSmokeMatrixAsync();
        else
            _ = CheckUpdatesPeriodicallyAsync(_updateLifetime.Token);
    }

    private async Task RunSmokeMatrixAsync()
    {
        try
        {
            // Wait for UiReady
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (DateTime.UtcNow < deadline && _window is not null && !_window.Startup.IsUiReady)
                await Task.Delay(100).ConfigureAwait(true);
            if (_window is null || !_window.Startup.IsUiReady)
            {
                StartupLog.Write(AppKind.ArtVault, "smoke-matrix", "FAIL no UiReady");
                Shutdown(2);
                return;
            }

            // Full cold/warm matrix on a fresh temp root + explicit Classic→16→18 regression.
            var steps = new[]
            {
                ProfileIds.Mode16,                                    // Classic → 16+
                ProfileIds.Mode18,                                    // 16+ → 18+ (regression)
                ProfileIds.Classic,                                   // 18+ → Classic
                ProfileIds.Mode18,                                    // Classic → 18+
                ProfileIds.Mode16,                                    // 18+ → 16+
                ProfileIds.Classic,                                   // 16+ → Classic
                ProfileIds.Mode16, ProfileIds.Mode18, ProfileIds.Classic, // Classic → 16 → 18 → Classic
                ProfileIds.Mode18, ProfileIds.Mode16, ProfileIds.Classic, // Classic → 18 → 16 → Classic
                ProfileIds.Mode16, ProfileIds.Mode18, ProfileIds.Classic  // rapid Classic → 16 → 18 → Classic
            };

            foreach (var target in steps)
            {
                var from = _host!.Profile.ProfileId;
                var beforeNav = _window.ColdNavigateCount + _window.WarmNavigateCount;
                var beforeAck = _window.RenderedAckCount;
                StartupLog.Write(AppKind.ArtVault, "smoke-matrix", $"BEGIN {from}->{target}");
                await SwitchProfileAsync(target).ConfigureAwait(true);

                var renderedDeadline = DateTime.UtcNow.AddSeconds(12);
                while (DateTime.UtcNow < renderedDeadline &&
                       (_window.RenderedAckCount <= beforeAck ||
                        !string.Equals(_host.Profile.ProfileId, target, StringComparison.Ordinal)))
                    await Task.Delay(50).ConfigureAwait(true);

                if (!string.Equals(_host.Profile.ProfileId, target, StringComparison.Ordinal))
                {
                    StartupLog.Write(AppKind.ArtVault, "smoke-matrix", $"FAIL stuck expected={target} actual={_host.Profile.ProfileId}");
                    Shutdown(3);
                    return;
                }

                if (_window.RenderedAckCount <= beforeAck)
                {
                    StartupLog.Write(AppKind.ArtVault, "smoke-matrix", $"FAIL no RenderedAck for {from}->{target}");
                    Shutdown(6);
                    return;
                }

                var afterNav = _window.ColdNavigateCount + _window.WarmNavigateCount;
                if (afterNav != beforeNav)
                {
                    StartupLog.Write(AppKind.ArtVault, "smoke-matrix", $"FAIL Navigate during warm switch count={afterNav - beforeNav}");
                    Shutdown(4);
                    return;
                }

                StartupLog.Write(AppKind.ArtVault, "smoke-matrix",
                    $"OK {from}->{target} gen={_host.Profile.Generation} renderedAck={_window.RenderedAckCount}");
                await Task.Delay(100).ConfigureAwait(true);
            }

            // Leave on Classic for manual inspection
            if (!string.Equals(_host!.Profile.ProfileId, ProfileIds.Classic, StringComparison.Ordinal))
                await SwitchProfileAsync(ProfileIds.Classic).ConfigureAwait(true);

            StartupLog.Write(AppKind.ArtVault, "smoke-matrix", "PASS all transitions");
        }
        catch (Exception ex)
        {
            StartupLog.Write(AppKind.ArtVault, "smoke-matrix", "FAIL " + ex);
            try { Shutdown(5); } catch { /* ignore */ }
        }
    }

    private async Task<DataLocationResolver.Resolution?> ResolveLocationInteractiveAsync()
    {
#if DEBUG
        var allowDebug = true;
#else
        var allowDebug = false;
#endif
        while (true)
        {
            var resolution = DataLocationResolver.Resolve(AppKind.ArtVault, allowDebugStageFallback: allowDebug);

            if (!string.IsNullOrEmpty(resolution.Error) && resolution.UnavailableDataRoot is null)
            {
                var damaged = new UnavailableDataRootWindow("(bootstrap повреждён)", resolution.Error, AppKind.ArtVault);
                damaged.ShowDialog();
                if (damaged.Selected == UnavailableDataRootWindow.ActionKind.Close)
                    return null;
                if (damaged.Selected == UnavailableDataRootWindow.ActionKind.ChooseLocation)
                {
                    var picked = await RunWizardAsync(resolution.Provider).ConfigureAwait(true);
                    if (picked is null) return null;
                    if (picked.Result is CollectionLocationWizard.WizardResult.LeaveHere
                        or CollectionLocationWizard.WizardResult.Relocated)
                        return picked.ResolutionAfter ?? DataLocationResolver.Resolve(AppKind.ArtVault);
                    continue;
                }
                continue;
            }

            if (resolution.NeedsRelocationResume)
            {
                var resume = MessageBox.Show(
                    "Обнаружен незавершённый перенос коллекции ArtVault.\n\nДа — очистить staging и продолжить.\nНет — закрыть.",
                    "ArtVault",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (resume != MessageBoxResult.Yes) return null;
                if (!string.IsNullOrWhiteSpace(resolution.Bootstrap.RelocationJournalPath))
                    DataRelocator.DiscardIncompleteStaging(AppKind.ArtVault, resolution.Bootstrap.RelocationJournalPath);
                continue;
            }

            if (resolution.UnavailableDataRoot is not null)
            {
                var dlg = new UnavailableDataRootWindow(resolution.UnavailableDataRoot, resolution.Error, AppKind.ArtVault);
                dlg.ShowDialog();
                switch (dlg.Selected)
                {
                    case UnavailableDataRootWindow.ActionKind.Retry:
                        continue;
                    case UnavailableDataRootWindow.ActionKind.ChooseLocation:
                        var picked = await RunWizardAsync(new ArtVaultLegacyLocalProvider()).ConfigureAwait(true);
                        if (picked is null) return null;
                        if (picked.Result != CollectionLocationWizard.WizardResult.Cancel)
                            return picked.ResolutionAfter ?? DataLocationResolver.Resolve(AppKind.ArtVault);
                        continue;
                    default:
                        return null;
                }
            }

            if (resolution.NeedsFirstRunPrompt)
            {
                var wizard = await RunWizardAsync(resolution.Provider).ConfigureAwait(true);
                if (wizard is null || wizard.Result == CollectionLocationWizard.WizardResult.Cancel)
                    return null;
                return wizard.ResolutionAfter ?? DataLocationResolver.Resolve(AppKind.ArtVault);
            }

            return resolution;
        }
    }

    private Task<CollectionLocationWizard?> RunWizardAsync(IAppDataRootProvider source)
    {
        var wizard = new CollectionLocationWizard(AppKind.ArtVault, source);
        wizard.ShowDialog();
        // After Hide()/Close(), capture result then ensure window is closed.
        var captured = wizard;
        if (captured.IsVisible)
            captured.Close();
        if (captured.Result == CollectionLocationWizard.WizardResult.Cancel)
            return Task.FromResult<CollectionLocationWizard?>(null);
        return Task.FromResult<CollectionLocationWizard?>(captured);
    }

    private async Task MaybeOfferLegacyDiscoveryAsync()
    {
        if (_location is null || _profiles is null || _window is null) return;

        var force = _openLegacyWizard;
        _openLegacyWizard = false;
        if (!force && !await IsCollectionEmptyAsync(_location.Provider).ConfigureAwait(true)) return;
        if (!await _window.WaitForUiReadyAsync().ConfigureAwait(true)) return;

        if (!force)
        {
            var offer = MessageBox.Show(
                NativeUiStrings.T("legacy.firstRunOffer"),
                "ArtVault",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (offer != MessageBoxResult.Yes) return;
        }

        await OpenLegacyWizardAsync(prepare: true).ConfigureAwait(true);
    }

    private static async Task<bool> IsCollectionEmptyAsync(IAppDataRootProvider roots)
    {
        foreach (var id in ProfileIds.ArtVaultProfiles)
        {
            var db = ProfilePaths.For(roots, id).DatabasePath;
            if (!File.Exists(db)) continue;
            try
            {
                await using var conn = new Microsoft.Data.Sqlite.SqliteConnection(
                    new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    {
                        DataSource = db,
                        Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
                        Pooling = false
                    }.ToString());
                await conn.OpenAsync().ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM arts;";
                var n = Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false));
                if (n > 0) return false;
            }
            catch
            {
                // missing/corrupt table → treat as empty-ish for offer purposes
            }
        }
        return true;
    }

    private async Task OpenLegacyWizardAsync(bool prepare)
    {
        if (_location is null) return;
        try
        {
            if (prepare && _profiles is not null)
            {
                try
                {
                    if (_host?.Profile.Session is not null)
                    {
                        await _host.Profile.Session.SaveUiStateAsync().ConfigureAwait(true);
                        await _host.Profile.Session.SaveSettingsAsync().ConfigureAwait(true);
                    }
                }
                catch { /* ignore */ }
                await _profiles.CloseAsync().ConfigureAwait(true);
            }

            var wizard = new LegacyStorageWizard(_location.Provider)
            {
                Owner = _window
            };
            wizard.ShowDialog();
            if (wizard.Migrated)
            {
                MessageBox.Show(NativeUiStrings.T("msg.restartStorage"), "ArtVault");
                Shutdown();
                return;
            }
        }
        finally
        {
            await EnsureProfilesReopenedAsync().ConfigureAwait(true);
        }
    }

    private void OpenAppSettings()
    {
        if (_location is null || _host is null) return;

        if (_settingsWindow is not null)
        {
            if (_settingsWindow.WindowState == WindowState.Minimized)
                _settingsWindow.WindowState = WindowState.Normal;
            _settingsWindow.Activate();
            _window?.NotifySettingsOpened();
            return;
        }

        AppSettingsWindow? win = null;
        try
        {
            win = new AppSettingsWindow(
                _location,
                AppKind.ArtVault,
                prepareForRelocation: async () =>
                {
                    if (_window?.PackageBusy == true)
                        throw new InvalidOperationException(NativeUiStrings.T("msg.waitPackage"));
                    try
                    {
                        await _host.Profile.Session.SaveUiStateAsync().ConfigureAwait(true);
                        await _host.Profile.Session.SaveSettingsAsync().ConfigureAwait(true);
                    }
                    catch { /* ignore */ }
                    await _profiles!.CloseAsync().ConfigureAwait(true);
                },
                onSettingsSaved: settings =>
                {
                    _window?.NotifyAppSettingsChanged(settings.Language, settings.ReducedMotion, settings.ColorTheme);
                },
                themeHint: _host.Profile.ThemeHint,
                logsDir: _host.Profile.DiagnosticsDir)
            {
                CheckForUpdates = CheckForUpdatesAsync,
                InitialUpdateStatus = _lastUpdateCheck
            };
            win.Owner = _window;
            _settingsWindow = win;
            win.Closed += (_, _) =>
            {
                var relocated = win.Relocated;
                _settingsWindow = null;
                _window?.NotifySettingsClosed();
                if (relocated)
                {
                    MessageBox.Show(NativeUiStrings.T("msg.restartStorage"), "ArtVault");
                    Shutdown();
                    return;
                }
                _ = EnsureProfilesReopenedAsync();
            };
            win.Show();
            _window?.NotifySettingsOpened();
        }
        catch
        {
            _settingsWindow = null;
            try { win?.Close(); } catch { /* ignore */ }
            _window?.NotifySettingsClosed();
        }
    }

    private async Task EnsureProfilesReopenedAsync()
    {
        try
        {
            if (_profiles?.Current is not null || _location is null || _host is null) return;
            var id = ResolveStartupProfileId();
            var session = await _profiles!.OpenAsync(id).ConfigureAwait(true);
            _host.AttachProfile(session);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "ArtVault — reopen");
        }
    }

    private async Task SwitchProfileAsync(string targetProfileId)
    {
        if (_switching || _host is null || _profiles is null || _window is null)
            return;
        if (targetProfileId is not (ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18))
            throw new InvalidOperationException("Only Classic, 16+ and 18+ are available in ArtVault.");
        if (string.Equals(targetProfileId, _host.Profile.ProfileId, StringComparison.Ordinal))
            return;

        _switching = true;
        var previousId = _host.Profile.ProfileId;
        var swTotal = Stopwatch.StartNew();
        var timing = new ProfileSwitchTiming
        {
            ColdOpen = !_profiles.IsPooled(targetProfileId)
        };
        using var switchCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        try
        {
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"SwitchRequested {previousId}->{targetProfileId} sourceGen={_host.Profile.Generation}");

            var sw = Stopwatch.StartNew();
            await _window.PrepareForProfileSwitchAsync().ConfigureAwait(true);
            timing.PrepareMs = sw.ElapsedMilliseconds;

            sw.Restart();
            try
            {
                await _host.Profile.Session.SaveUiStateAsync().ConfigureAwait(true);
                await _host.Profile.Session.SaveSettingsAsync().ConfigureAwait(true);
            }
            catch { /* best effort */ }
            timing.SaveMs = sw.ElapsedMilliseconds;

            // Prepare target WITHOUT changing Current / ActiveProfile yet.
            sw.Restart();
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"TargetSessionPreparing {targetProfileId}");
            var prepared = await _profiles.PrepareAsync(targetProfileId, switchCts.Token).ConfigureAwait(true);
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"TargetReady {targetProfileId} db={prepared.Paths.DatabasePath}");
            timing.SessionMs = sw.ElapsedMilliseconds;

            // Atomic commit: activate pool pointer + attach host together.
            sw.Restart();
            await _profiles.ActivateAsync(targetProfileId, switchCts.Token).ConfigureAwait(true);
            _host.AttachProfile(prepared);
            // Generation is authoritative on host; Startup reads via BindGenerationProvider.
            timing.AttachMs = sw.ElapsedMilliseconds;
            PersistLastProfile(targetProfileId);
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"ProfileCommitted {targetProfileId} gen={_host.Profile.Generation}");

            sw.Restart();
            timing.TotalMs = swTotal.ElapsedMilliseconds;
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"ClientRendering {targetProfileId} gen={_host.Profile.Generation}");
            await _window.CompleteProfileSwitchAsync(timing: timing).ConfigureAwait(true);
            timing.NotifyMs = sw.ElapsedMilliseconds;
            timing.TotalMs = swTotal.ElapsedMilliseconds;
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"MessageSent {targetProfileId} gen={_host.Profile.Generation}");

            var line = $"{previousId}->{targetProfileId} cold={timing.ColdOpen} total={timing.TotalMs}ms session={timing.SessionMs}ms prepare={timing.PrepareMs}ms save={timing.SaveMs}ms attach={timing.AttachMs}ms";
            StartupLog.Write(AppKind.ArtVault, "profile-switch", line);
        }
        catch (Exception ex)
        {
            StartupLog.Write(AppKind.ArtVault, "switch-stage",
                $"SwitchFailed {previousId}->{targetProfileId} {ex.GetType().Name}: {ex.Message}");
            try
            {
                // Keep previous profile active — never leave a half-switched generation.
                if (_profiles.Current is null ||
                    !string.Equals(_profiles.Current.ProfileId, previousId, StringComparison.Ordinal))
                {
                    var recovered = await _profiles.OpenAsync(previousId).ConfigureAwait(true);
                    _host.AttachProfile(recovered);
                }
                else if (!string.Equals(_host.Profile.ProfileId, previousId, StringComparison.Ordinal))
                {
                    _host.AttachProfile(_profiles.Current);
                }
            }
            catch { /* ignore */ }

            try { await _window.CompleteProfileSwitchAsync(failed: true).ConfigureAwait(true); }
            catch { /* ignore */ }
        }
        finally
        {
            _switching = false;
        }
    }

    private async Task CheckUpdatesPeriodicallyAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(12));
        Version? notified = null;
        try
        {
            do
            {
                var result = await CheckForUpdatesAsync();
                if (result.State == GitHubUpdateChecker.Status.Available &&
                    result.Version is { } version && version != notified)
                {
                    _window?.NotifyUpdateAvailable(version);
                    notified = version;
                }
            } while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task<GitHubUpdateChecker.Result> CheckForUpdatesAsync()
    {
        var pending = _pendingUpdateCheck ??= GitHubUpdateChecker.CheckAsync(_updateLifetime.Token);
        try { return _lastUpdateCheck = await pending; }
        finally
        {
            if (ReferenceEquals(_pendingUpdateCheck, pending))
                _pendingUpdateCheck = null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updateLifetime.Cancel();
        _updateLifetime.Dispose();
        if (_host is { } host)
        {
            // Stop Kestrel off the WPF dispatcher, which is blocked during OnExit.
            try { Task.Run(() => host.DisposeAsync().AsTask()).GetAwaiter().GetResult(); }
            catch { /* ignore */ }
            _host = null;
        }

        _profiles?.CloseAsync().GetAwaiter().GetResult();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    private static void TouchBootstrapOpened()
    {
        try
        {
            var boot = BootstrapStore.LoadOrCreate(AppKind.ArtVault);
            boot.LastOpenedUtc = DateTimeOffset.UtcNow;
            if (string.IsNullOrWhiteSpace(boot.InstallPath))
                boot.InstallPath = InstallerPathHints.DefaultInstallPath(AppKind.ArtVault);
            BootstrapStore.SaveAtomic(AppKind.ArtVault, boot);
        }
        catch { /* ignore */ }
    }

    private static string ResolveStartupProfileId()
    {
        try
        {
            var env = Environment.GetEnvironmentVariable("ARTVAULT_PROFILE");
            if (!string.IsNullOrWhiteSpace(env) &&
                (env == ProfileIds.Classic || env == ProfileIds.Mode16 || env == ProfileIds.Mode18))
                return env;

            var settings = GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault);
            if (settings.StartupProfile is ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18)
                return settings.StartupProfile;

            var stored = ReadLastProfile();
            if (!string.IsNullOrWhiteSpace(stored) &&
                (stored == ProfileIds.Classic || stored == ProfileIds.Mode16 || stored == ProfileIds.Mode18))
                return stored;
        }
        catch { /* ignore */ }
        return ProfileIds.Classic;
    }

    private static string? ReadLastProfile()
    {
        var path = LastProfileStorePath();
        if (!File.Exists(path)) return null;
        return File.ReadAllText(path).Trim();
    }

    private static void PersistLastProfile(string profileId)
    {
        try
        {
            var path = LastProfileStorePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, profileId);
        }
        catch { /* ignore */ }
    }

    private static string LastProfileStorePath() =>
        Path.Combine(BootstrapStore.GetDirectory(AppKind.ArtVault), "artvault-last-profile.txt");

    private static string ResolveClassicWebRoot()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "wwwroot"),
            Path.Combine(AppContext.BaseDirectory, "wwwroot", "classic"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "ArtVault.WebUi", "Classic")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic"))
        };

        foreach (var path in candidates)
        {
            if (File.Exists(Path.Combine(path, "index.html")))
                return path;
        }

        throw new DirectoryNotFoundException(
            "Classic Web UI (index.html) not found. Expected wwwroot next to ArtVault.exe.");
    }
}
