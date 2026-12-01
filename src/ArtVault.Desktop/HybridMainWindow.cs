namespace ArtVault.Desktop;

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using ArtVault.Application.Settings;
using ArtVault.Desktop.Storage;
using ArtVault.Host;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

public sealed class HybridMainWindow : Window
{
    private static int ResizeBorderDip => (int)DesktopChromeMetrics.ResizeBorderDip;

    private readonly InternalWebHost _host;
    private readonly Func<string, Task>? _switchProfile;
    private readonly string? _webView2UserDataFolder;
    private readonly Action? _openStorageSettings;
    private readonly WebView2 _webView = new();
    private readonly Grid _root = new();
    private readonly Queue<string> _pendingWebMessages = new();
    private readonly object _messageGate = new();
    private CancellationTokenSource? _startupCts;
    private bool _coreReady;
    private bool _clientReady;
    private bool _appReady;
    private int _coldNavigateCount;
    private int _warmNavigateCount = 0;
    private bool _switchBusy;
    private string? _switchCorrelationId;
    private CancellationTokenSource? _packageCts;
    private bool _packageBusy;
    private bool _clipboardBusy;
    private bool _closed;
    private readonly TaskCompletionSource<bool> _uiReady = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task<bool> WaitForUiReadyAsync() => _uiReady.Task;
    public bool PackageBusy => _packageBusy;
    public StartupStateMachine Startup { get; } = new();
    public int ColdNavigateCount => _coldNavigateCount;
    public int WarmNavigateCount => _warmNavigateCount;
    public int RenderedAckCount { get; private set; }
    public long LastRenderedGeneration { get; private set; }
    public string? LastRenderedProfileId { get; private set; }

    public HybridMainWindow(
        InternalWebHost host,
        Func<string, Task>? switchProfile = null,
        string? webView2UserDataFolder = null,
        Action? openStorageSettings = null,
        Func<bool>? isPackageBusy = null,
        Action<bool>? setPackageBusy = null)
    {
        _host = host;
        _switchProfile = switchProfile;
        _webView2UserDataFolder = webView2UserDataFolder;
        _openStorageSettings = openStorageSettings;
        Startup.BindGenerationProvider(() => _host.Profile.Generation);
        // isPackageBusy/setPackageBusy kept for API compatibility; window tracks its own flag.
        _ = isPackageBusy;
        _ = setPackageBusy;
        Title = ChromeTitle(host.Profile.ProfileId);
        Width = DesktopChromeMetrics.DefaultWindowWidthDip;
        Height = DesktopChromeMetrics.DefaultWindowHeightDip;
        MinWidth = DesktopChromeMetrics.MinWindowWidthDip;
        MinHeight = DesktopChromeMetrics.MinWindowHeightDip;
        Background = new SolidColorBrush(Color.FromRgb(0x0A, 0x0A, 0x0B));
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        AllowsTransparency = false;

        var chrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(ResizeBorderDip),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        };
        WindowChrome.SetWindowChrome(this, chrome);

        _webView.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 0x0A, 0x0A, 0x0B);
        _root.Background = Background;
        _root.Children.Add(_webView);
        Content = _root;

        try
        {
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
                new Uri("pack://application:,,,/app.ico"));
        }
        catch { /* icon optional at design-time */ }

        BorderlessWindowInterop.Hook(this);
        StateChanged += OnStateChanged;
        ApplyWebViewResizeMargin();

        Loaded += OnLoaded;
        PreviewKeyDown += OnPreviewKeyDown;
        Closed += (_, _) =>
        {
            _closed = true;
            _uiReady.TrySetResult(false);
            _packageCts?.Cancel();
            _startupCts?.Cancel();
            _startupCts?.Dispose();
            _pendingWebMessages.Clear();
            if (_webView.CoreWebView2 is { } core)
                core.WebMessageReceived -= OnWebMessage;
            _webView.Dispose();
        };
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.S &&
            (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control &&
            (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift)
        {
            _openStorageSettings?.Invoke();
            e.Handled = true;
        }
    }

    private static string ChromeTitle(string profileId) => profileId switch
    {
        ArtVault.Domain.ProfileIds.Mode16 => "ARTVAULT ◈",
        ArtVault.Domain.ProfileIds.Mode18 => "ARTVAULT ✦",
        _ => "ARTVAULT"
    };

    private void ApplyWebViewResizeMargin()
    {
        _webView.Margin = WindowState == WindowState.Maximized
            ? new Thickness(0)
            : new Thickness(ResizeBorderDip);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        ApplyWebViewResizeMargin();
        _ = NotifyMaximizedStateAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            Startup.TryTransition(StartupState.HostReady);
            Startup.TryTransition(StartupState.WebViewInitializing);
            var udf = _webView2UserDataFolder;
            if (!string.IsNullOrWhiteSpace(udf))
                Directory.CreateDirectory(udf);
            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: string.IsNullOrWhiteSpace(udf) ? null : udf).ConfigureAwait(true);
            if (_closed) return;
            await _webView.EnsureCoreWebView2Async(env).ConfigureAwait(true);
            if (_closed) return;
            ConfigureSecurity(_webView.CoreWebView2);
            await InjectSessionCookieAsync().ConfigureAwait(true);
            _coreReady = true;
            _webView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                StartupLog.Write(ArtVault.Domain.AppKind.ArtVault, "navigation-completed",
                    $"success={args.IsSuccess} error={args.WebErrorStatus}");
                if (!args.IsSuccess)
                {
                    await FailStartupAsync("navigation:" + args.WebErrorStatus).ConfigureAwait(true);
                    return;
                }
                await NotifyMaximizedStateAsync().ConfigureAwait(true);
            };
            Startup.TryTransition(StartupState.DocumentLoading);
            _webView.CoreWebView2.Navigate(_host.BaseAddress.ToString());
            _coldNavigateCount++;
            _startupCts = new CancellationTokenSource();
            _ = EnforceStartupTimeoutAsync(_startupCts.Token);
        }
        catch (Exception) when (_closed) { }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(
                "Не найден Microsoft Edge WebView2 Runtime.\n\n" +
                "Установите Evergreen Runtime с официальной страницы Microsoft:\n" +
                "https://developer.microsoft.com/microsoft-edge/webview2/",
                "ArtVault — WebView2",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Close();
        }
        catch (Exception ex)
        {
            Startup.Fail(ex.Message);
            MessageBox.Show(ex.ToString(), "ArtVault — WebView2 init");
            Close();
        }
    }

    private async Task EnforceStartupTimeoutAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(true);
            if (!_appReady)
                await FailStartupAsync("ui-ready-timeout").ConfigureAwait(true);
        }
        catch (OperationCanceledException) { }
    }

    private async Task FailStartupAsync(string reason)
    {
        if (Startup.IsUiReady || Startup.IsFailed) return;
        Startup.Fail(reason);
        _uiReady.TrySetResult(false);
        if (_webView.CoreWebView2 is null) return;
        try
        {
            var stage = JsonSerializer.Serialize("startup");
            var detail = JsonSerializer.Serialize(reason);
            await _webView.CoreWebView2.ExecuteScriptAsync(
                $"try{{window.showStartupFailed&&window.showStartupFailed({stage},{detail});}}catch(e){{}}")
                .ConfigureAwait(true);
        }
        catch { /* page may not be ready */ }
    }

    private void ConfigureSecurity(CoreWebView2 core)
    {
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled =
#if DEBUG
            true;
#else
            false;
#endif
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        try { core.Settings.IsNonClientRegionSupportEnabled = true; } catch { /* older runtime */ }

        core.NewWindowRequested += (_, args) => { args.Handled = true; };

        core.NavigationStarting += (_, args) =>
        {
            if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri))
            {
                args.Cancel = true;
                return;
            }

            var allowed =
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                (uri.Host is "127.0.0.1" or "localhost" or "::1") &&
                uri.Port == _host.Port;

            if (!allowed)
                args.Cancel = true;
        };

        core.WebMessageReceived += OnWebMessage;
    }

    private async Task InjectSessionCookieAsync()
    {
        var cookie = _webView.CoreWebView2.CookieManager.CreateCookie(
            HostSession.CookieName,
            _host.SessionToken,
            "127.0.0.1",
            "/");
        cookie.IsHttpOnly = true;
        _webView.CoreWebView2.CookieManager.AddOrUpdateCookie(cookie);
        await Task.CompletedTask;
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            if (!TryReadMessageType(e, out var type) || type is null)
                return;
            if (IsStaleGeneration(e))
                return;

            switch (type)
            {
                case "client.ready":
                    _clientReady = true;
                    Startup.TryTransition(StartupState.ClientReady);
                    FlushPendingWebMessages();
                    await DeliverColdBootstrapAsync().ConfigureAwait(true);
                    break;
                case "app.ready":
                    _appReady = true;
                    Startup.TryTransition(StartupState.SnapshotDelivered);
                    Startup.TryTransition(StartupState.UiReady);
                    _uiReady.TrySetResult(Startup.IsUiReady);
                    _startupCts?.Cancel();
                    break;
                case "window.minimize":
                    SystemCommands.MinimizeWindow(this);
                    break;
                case "window.maximize":
                    SystemCommands.MaximizeWindow(this);
                    break;
                case "window.restore":
                    SystemCommands.RestoreWindow(this);
                    break;
                case "window.maximizeToggle":
                    if (WindowState == WindowState.Maximized)
                        SystemCommands.RestoreWindow(this);
                    else
                        SystemCommands.MaximizeWindow(this);
                    break;
                case "window.close":
                    // Return to the dispatcher before disposing the WebView from Closed.
                    _ = Dispatcher.BeginInvoke(new Action(Close));
                    break;
                case "diag.client":
                    TryLogClientDiag(e);
                    break;
                case "profile.switch":
                case "profile.switch.request":
                    await HandleProfileSwitchMessageAsync(e).ConfigureAwait(true);
                    break;
                case "profile.switch.rendered":
                    RenderedAckCount++;
                    LastRenderedGeneration = _host.Profile.Generation;
                    LastRenderedProfileId = _host.Profile.ProfileId;
                    StartupLog.Write(ArtVault.Domain.AppKind.ArtVault, "switch-stage",
                        $"RenderedAck profile={_host.Profile.ProfileId} gen={_host.Profile.Generation}");
                    break;
                case "package.export":
                    _ = HandlePackageExportAsync();
                    break;
                case "package.import":
                    _ = HandlePackageImportAsync(e);
                    break;
                case "package.cancel":
                    try { _packageCts?.Cancel(); } catch { /* ignore */ }
                    break;
                case "storage.open":
                    _openStorageSettings?.Invoke();
                    break;
                case "clipboard.copyArt":
                    await CopyArtToClipboardAsync(e).ConfigureAwait(true);
                    break;
            }
        }
        catch
        {
            // ignore malformed messages
        }
    }

    private async Task CopyArtToClipboardAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var source) || source != _host.BaseAddress)
            return;
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var root = message.RootElement;
        if (!root.TryGetProperty("artId", out var id) || !id.TryGetInt64(out var artId) || artId <= 0 ||
            !root.TryGetProperty("generation", out var gen) || !gen.TryGetInt64(out var generation) ||
            !_host.Profile.MatchesGeneration(generation) || _clipboardBusy)
            return;

        _clipboardBusy = true;
        var copied = false;
        try
        {
            var profile = _host.Profile.Session;
            var art = await profile.Arts.GetAsync(artId, profile.SessionToken);
            if (art?.OriginalRelativePath is not { } relativePath) return;

            var path = profile.Files.GetAbsolutePath(relativePath);
            var image = await Task.Run(() => ClipboardImage.Decode(path), profile.SessionToken);
            if (_closed || !_host.Profile.MatchesGeneration(generation)) return;

            Clipboard.SetImage(image);
            copied = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or
                                   System.Runtime.InteropServices.ExternalException or OperationCanceledException)
        {
            // Report missing/invalid media and clipboard contention through the UI.
        }
        finally
        {
            _clipboardBusy = false;
            if (!_closed && _host.Profile.MatchesGeneration(generation))
                PostToClient(JsonSerializer.Serialize(new { type = "clipboard.copyArt.result", copied }));
        }
    }

    private bool IsStaleGeneration(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            // Switch requests carry the SOURCE generation (current profile before switch).
            // Compare against the live host generation — Startup can lag if not updated yet.
            if (root.TryGetProperty("type", out var typeEl) &&
                typeEl.ValueKind == JsonValueKind.String)
            {
                var type = typeEl.GetString();
                if (type is "profile.switch" or "profile.switch.request")
                {
                    if (!root.TryGetProperty("generation", out var reqGen) || !reqGen.TryGetInt64(out var sourceGen))
                        return false; // allow missing generation
                    if (sourceGen != _host.Profile.Generation)
                    {
                        StartupLog.Write(ArtVault.Domain.AppKind.ArtVault, "switch-stage",
                            $"StaleSwitchIgnored sourceGen={sourceGen} hostGen={_host.Profile.Generation} startupGen={Startup.Generation}");
                        return true;
                    }
                    return false;
                }

                // Lifecycle handshake messages must never be dropped as "stale".
                if (type is "client.ready" or "app.ready" or "profile.switch.rendered")
                    return false;
            }

            if (!root.TryGetProperty("generation", out var generation) || !generation.TryGetInt64(out var value))
                return false;
            return value != _host.Profile.Generation && !Startup.IsCurrentGeneration(value);
        }
        catch { return false; }
    }

    private async Task DeliverColdBootstrapAsync()
    {
        if (Startup.IsFailed) return;
        Startup.TryTransition(StartupState.ProfileAttaching);
        var settings = GlobalAppSettingsStore.LoadOrCreate(ArtVault.Domain.AppKind.ArtVault);
        PostToClient(JsonSerializer.Serialize(new
        {
            type = "app.bootstrap",
            profileId = _host.Profile.ProfileId,
            generation = _host.Profile.Generation,
            theme = _host.Profile.ThemeHint,
            exportPrefix = _host.Profile.ExportFilePrefix,
            switchEnabled = _host.Profile.AllowedProfileIds.Count > 1,
            language = settings.Language,
            reducedMotion = settings.ReducedMotion,
            colorTheme = settings.ColorTheme
        }));
        Startup.TryTransition(StartupState.SnapshotDelivered);
        await Task.CompletedTask;
    }

    public void PostToClient(string json)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => PostToClient(json));
            return;
        }
        if (_closed) return;
        if (!_clientReady || !_coreReady || _webView.CoreWebView2 is null)
        {
            lock (_messageGate) _pendingWebMessages.Enqueue(json);
            return;
        }

        try { _webView.CoreWebView2.PostWebMessageAsJson(json); }
        catch { lock (_messageGate) _pendingWebMessages.Enqueue(json); }
    }

    private void FlushPendingWebMessages()
    {
        while (true)
        {
            string? json;
            lock (_messageGate)
            {
                if (_pendingWebMessages.Count == 0) return;
                json = _pendingWebMessages.Dequeue();
            }
            try { _webView.CoreWebView2?.PostWebMessageAsJson(json); }
            catch
            {
                lock (_messageGate) _pendingWebMessages.Enqueue(json);
                return;
            }
        }
    }

    private async Task HandlePackageExportAsync()
    {
        if (_packageBusy) return;
        _packageBusy = true;
        _packageCts = new CancellationTokenSource();
        var ct = _packageCts.Token;
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Экспорт ArtVault",
                Filter = "ArtVault package (*.artvault)|*.artvault",
                FileName = ArtVault.Infrastructure.Package.ArtVaultPackageWriter.DefaultFileName(_host.Profile.ProfileId),
                AddExtension = true,
                DefaultExt = ".artvault"
            };
            if (dlg.ShowDialog(this) != true)
            {
                await PostPackageAsync(new { type = "package.result", op = "export", ok = false, cancelled = true }).ConfigureAwait(true);
                return;
            }

            var path = dlg.FileName;
            await ArtVault.Infrastructure.Package.ArtVaultPackageWriter.WriteAsync(
                _host.Profile.Session,
                path,
                p => _ = PostPackageProgressAsync(p),
                ct).ConfigureAwait(true);

            await PostPackageAsync(new
            {
                type = "package.result",
                op = "export",
                ok = true,
                path,
                bytes = new FileInfo(path).Length
            }).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            await PostPackageAsync(new { type = "package.result", op = "export", ok = false, cancelled = true }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await PostPackageAsync(new { type = "package.error", op = "export", message = ex.Message }).ConfigureAwait(true);
        }
        finally
        {
            _packageBusy = false;
            _packageCts?.Dispose();
            _packageCts = null;
        }
    }

    private async Task HandlePackageImportAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_packageBusy) return;
        _packageBusy = true;
        _packageCts = new CancellationTokenSource();
        var ct = _packageCts.Token;
        var force = false;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (doc.RootElement.TryGetProperty("forceProfileMismatch", out var f) &&
                (f.ValueKind == JsonValueKind.True ||
                 (f.ValueKind == JsonValueKind.String && f.GetString() is "1" or "true")))
                force = true;
        }
        catch { /* ignore */ }

        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Импорт ArtVault",
                Filter = "ArtVault package (*.artvault)|*.artvault|Legacy JSON (*.json)|*.json",
                CheckFileExists = true
            };
            if (dlg.ShowDialog(this) != true)
            {
                await PostPackageAsync(new { type = "package.result", op = "import", ok = false, cancelled = true }).ConfigureAwait(true);
                return;
            }

            var path = dlg.FileName;
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                await PostPackageAsync(new
                {
                    type = "package.error",
                    op = "import",
                    message = "Legacy JSON через desktop ограничен. Используйте .artvault или небольшой JSON через UI (≤32 MB)."
                }).ConfigureAwait(true);
                return;
            }

            try
            {
                var result = await ArtVault.Infrastructure.Package.ArtVaultPackageImporter.ImportAsync(
                    _host.Profile.Session,
                    path,
                    forceProfileMismatch: force,
                    progress: p => _ = PostPackageProgressAsync(p),
                    ct: ct).ConfigureAwait(true);

                await PostPackageAsync(new
                {
                    type = "package.result",
                    op = "import",
                    ok = true,
                    imported = result.Imported,
                    failed = result.Failed,
                    errors = result.Errors
                }).ConfigureAwait(true);
            }
            catch (ArtVault.Infrastructure.Package.ProfileMismatchException pex)
            {
                var confirm = MessageBox.Show(
                    this,
                    $"Пакет принадлежит профилю «{pex.SourceProfile}», текущий — «{pex.TargetProfile}».\n\nИмпортировать всё равно?",
                    "Несовпадение профиля",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes)
                {
                    await PostPackageAsync(new { type = "package.result", op = "import", ok = false, cancelled = true }).ConfigureAwait(true);
                    return;
                }

                var result = await ArtVault.Infrastructure.Package.ArtVaultPackageImporter.ImportAsync(
                    _host.Profile.Session,
                    path,
                    forceProfileMismatch: true,
                    progress: p => _ = PostPackageProgressAsync(p),
                    ct: ct).ConfigureAwait(true);

                await PostPackageAsync(new
                {
                    type = "package.result",
                    op = "import",
                    ok = true,
                    imported = result.Imported,
                    failed = result.Failed,
                    errors = result.Errors
                }).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            await PostPackageAsync(new { type = "package.result", op = "import", ok = false, cancelled = true }).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            await PostPackageAsync(new { type = "package.error", op = "import", message = ex.Message }).ConfigureAwait(true);
        }
        finally
        {
            _packageBusy = false;
            _packageCts?.Dispose();
            _packageCts = null;
        }
    }

    private Task PostPackageProgressAsync(ArtVault.Infrastructure.Package.PackageProgress p) =>
        PostPackageAsync(new
        {
            type = "package.progress",
            op = p.Op,
            phase = p.Phase,
            filesDone = p.FilesDone,
            filesTotal = p.FilesTotal,
            bytesDone = p.BytesDone,
            bytesTotal = p.BytesTotal
        });

    private async Task PostPackageAsync(object payload)
    {
        try
        {
            PostToClient(JsonSerializer.Serialize(payload));
            await Task.CompletedTask;
        }
        catch { /* ignore */ }
    }

    private async Task HandleProfileSwitchMessageAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_switchProfile is null || _switchBusy) return;
        string? target = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            if (doc.RootElement.TryGetProperty("profileId", out var p))
                target = p.GetString();
            if (doc.RootElement.TryGetProperty("correlationId", out var correlation))
                _switchCorrelationId = correlation.GetString();
        }
        catch { return; }

        if (string.IsNullOrWhiteSpace(target)) return;
        _switchBusy = true;
        try
        {
            await _switchProfile(target).ConfigureAwait(true);
        }
        finally
        {
            _switchBusy = false;
        }
    }

    /// <summary>Close lightbox / lock switcher before session attach. Does not hide profile buttons.</summary>
    public async Task PrepareForProfileSwitchAsync()
    {
        if (!_coreReady || _webView.CoreWebView2 is null) return;
        try
        {
            await _webView.CoreWebView2.ExecuteScriptAsync(
                "try{if(typeof closeLB==='function')closeLB();}catch(e){};" +
                "try{window.__hybridSwitchLock=true;document.body.classList.add('profile-switching');" +
                "if(window.ArtVaultProfileSwitch&&ArtVaultProfileSwitch.onPrepare)ArtVaultProfileSwitch.onPrepare();" +
                "}catch(e){}")
                .ConfigureAwait(true);
        }
        catch { /* ignore */ }
    }

    /// <summary>Warm profile switch keeps the current document alive.</summary>
    public async Task CompleteProfileSwitchAsync(bool failed = false, ProfileSwitchTiming? timing = null)
    {
        Title = ChromeTitle(_host.Profile.ProfileId);
        if (!_coreReady || _webView.CoreWebView2 is null) return;
        var correlationId = _switchCorrelationId;
        _switchCorrelationId = null;

        if (failed)
        {
            try
            {
                await _webView.CoreWebView2.ExecuteScriptAsync(
                    "try{window.__hybridSwitchLock=false;document.body.classList.remove('profile-switching');" +
                    "if(window.ArtVaultProfileSwitch&&ArtVaultProfileSwitch.onFailed)ArtVaultProfileSwitch.onFailed();" +
                    "}catch(e){}")
                    .ConfigureAwait(true);
            }
            catch { /* ignore */ }
            PostToClient(JsonSerializer.Serialize(new
            {
                type = "profile.switch.failed",
                correlationId,
                generation = _host.Profile.Generation,
                profileId = _host.Profile.ProfileId
            }));
            return;
        }

        // Single message only — dual ready+switched caused double softSwitch / races.
        PostToClient(JsonSerializer.Serialize(new
        {
            type = "profile.switch.ready",
            correlationId,
            profileId = _host.Profile.ProfileId,
            generation = _host.Profile.Generation,
            theme = _host.Profile.ThemeHint,
            exportPrefix = _host.Profile.ExportFilePrefix,
            switchEnabled = _host.Profile.AllowedProfileIds.Count > 1,
            displayName = _host.Profile.DisplayName,
            coldOpen = timing?.ColdOpen ?? false,
            timingsMs = timing is null ? null : new
            {
                prepare = timing.PrepareMs,
                save = timing.SaveMs,
                session = timing.SessionMs,
                attach = timing.AttachMs,
                notify = timing.NotifyMs,
                total = timing.TotalMs
            }
        }));

        try
        {
            HybridApiDiagnostics.AppendClientDiag(
                _host.ClientLogPath,
                "profile-switch",
                timing is null
                    ? $"switched:{_host.Profile.ProfileId} gen={_host.Profile.Generation} correlation={correlationId}"
                    : $"switched:{_host.Profile.ProfileId} gen={_host.Profile.Generation} cold={timing.ColdOpen} totalMs={timing.TotalMs} sessionMs={timing.SessionMs} correlation={correlationId}");
        }
        catch { /* ignore */ }

        await Task.CompletedTask;
    }

    public void NotifyUpdateAvailable(Version version) =>
        PostToClient(JsonSerializer.Serialize(new { type = "app.update", version = version.ToString() }));

    public void NotifyAppSettingsChanged(string language, bool reducedMotion, string colorTheme)
    {
        try
        {
            PostToClient(JsonSerializer.Serialize(new
            {
                type = "app.settings",
                language,
                reducedMotion,
                colorTheme
            }));
        }
        catch { /* ignore */ }
    }

    public void NotifySettingsOpened()
    {
        try
        {
            PostToClient(JsonSerializer.Serialize(new { type = "settings.opened" }));
        }
        catch { /* ignore */ }
    }

    public void NotifySettingsClosed()
    {
        try
        {
            PostToClient(JsonSerializer.Serialize(new { type = "settings.closed" }));
        }
        catch { /* ignore */ }
    }

    private void TryLogClientDiag(CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var kind = root.TryGetProperty("kind", out var k) ? k.GetString() ?? "client" : "client";
            var message = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            HybridApiDiagnostics.AppendClientDiag(_host.ClientLogPath, kind, message);
        }
        catch
        {
            // ignore
        }
    }

    internal static bool TryReadMessageType(CoreWebView2WebMessageReceivedEventArgs e, out string? type)
    {
        type = null;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.String)
            {
                type = root.GetString();
                return !string.IsNullOrWhiteSpace(type);
            }

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("type", out var typeEl) &&
                typeEl.ValueKind == JsonValueKind.String)
            {
                type = typeEl.GetString();
                return !string.IsNullOrWhiteSpace(type);
            }
        }
        catch
        {
            try
            {
                type = e.TryGetWebMessageAsString();
                return !string.IsNullOrWhiteSpace(type);
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private async Task NotifyMaximizedStateAsync()
    {
        if (!_coreReady || _webView.CoreWebView2 is null)
            return;

        try
        {
            var maximized = WindowState == WindowState.Maximized ? "true" : "false";
            var json = $"{{\"type\":\"window.state\",\"maximized\":{maximized}}}";
            _webView.CoreWebView2.PostWebMessageAsJson(json);
            await Task.CompletedTask;
        }
        catch
        {
            // page may not be ready
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.F4)
        {
            SystemCommands.CloseWindow(this);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }
}
