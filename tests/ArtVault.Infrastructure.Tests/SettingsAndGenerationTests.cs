using System.Windows.Threading;
using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Desktop;
using ArtVault.Desktop.Settings;
using ArtVault.Domain;
using ArtVault.Infrastructure.Profiles;

namespace ArtVault.Infrastructure.Tests;

public sealed class SettingsAndGenerationTests
{
    [Fact]
    public void Native_RU_EN_dictionaries_match_and_confirm_move_has_no_english_Move()
    {
        Assert.True(NativeUiStrings.DictionariesMatch(out var missingEn, out var missingRu));
        Assert.Empty(missingEn);
        Assert.Empty(missingRu);

        var ru = NativeUiStrings.T("settings.confirmMove", "ru");
        Assert.Equal("Подтверждать перемещение между профилями", ru);
        Assert.DoesNotContain("Move", ru, StringComparison.Ordinal);

        Assert.Equal("Confirm moves between profiles", NativeUiStrings.T("settings.confirmMove", "en"));
        Assert.Equal("Уменьшить анимацию", NativeUiStrings.T("settings.reducedMotion", "ru"));
        Assert.Equal("Reduce motion", NativeUiStrings.T("settings.reducedMotion", "en"));
        Assert.Equal("Startup profile", NativeUiStrings.T("settings.startupProfile", "en"));
        Assert.Equal("Confirm deletion", NativeUiStrings.T("settings.confirmDelete", "en"));
        Assert.Equal(NativeUiStrings.DeveloperGitHubUrl, "https://github.com/Lightko");
        Assert.Equal(AppSettingsWindow.DeveloperGitHubUrl, "https://github.com/Lightko");
    }

    [Fact]
    public void Settings_theme_defines_dark_templates_for_required_controls()
    {
        var xaml = File.ReadAllText(FindDesktop(Path.Combine("Settings", "SettingsTheme.xaml")));
        foreach (var token in new[]
                 {
                     "TargetType=\"ComboBox\"",
                     "TargetType=\"ComboBoxItem\"",
                     "TargetType=\"CheckBox\"",
                     "TargetType=\"ScrollBar\"",
                     "TargetType=\"ScrollViewer\"",
                     "TargetType=\"TextBox\"",
                     "SettingsButton",
                     "SettingsNavItem",
                     "TargetType=\"ToolTip\"",
                     "Popup"
                 })
            Assert.Contains(token, xaml, StringComparison.Ordinal);

        Assert.DoesNotContain("#FFFFFF", xaml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SystemColors.HighlightBrush", xaml, StringComparison.Ordinal);
        Assert.Contains("SettingsAccentBrush", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_window_never_reparents_shared_storage_visuals()
    {
        var src = File.ReadAllText(FindDesktop(Path.Combine("Settings", "AppSettingsWindow.cs")));
        Assert.Contains("Always build a brand-new visual tree", src, StringComparison.Ordinal);
        Assert.Contains("_contentHost.Content =", src, StringComparison.Ordinal);
        Assert.DoesNotContain("pathRow.Children.Add(_rootPathBox)", src, StringComparison.Ordinal);
        Assert.Contains("DeveloperGitHubUrl", src, StringComparison.Ordinal);
        Assert.Contains("OpenGitHub", src, StringComparison.Ordinal);
        Assert.Contains("ShowError", src, StringComparison.Ordinal);
    }

    [StaFact]
    public void Storage_section_can_be_opened_repeatedly_without_visual_parent_exception()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultSettingsVis", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var prev = BootstrapStore.OverrideBootstrapRoot;
        BootstrapStore.OverrideBootstrapRoot = root;
        try
        {
            var data = Path.Combine(root, "data");
            Directory.CreateDirectory(data);
            var provider = new ArtVaultCollectionDataRootProvider(data);
            provider.EnsureDirectories();
            var resolution = new DataLocationResolver.Resolution
            {
                AppKind = AppKind.ArtVault,
                Provider = provider,
                Bootstrap = new BootstrapConfig(),
                Mode = DataLayoutMode.CollectionData,
                DataRoot = data
            };

            var win = new AppSettingsWindow(resolution, AppKind.ArtVault, logsDir: Path.Combine(root, "logs"));
            win.Show();
            DoEvents();

            var mi = typeof(AppSettingsWindow).GetMethod("ShowSection",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mi);

            var sequence = new[]
            {
                "general", "storage", "safety", "storage",
                "about", "storage", "general", "storage"
            };
            foreach (var id in sequence)
            {
                mi!.Invoke(win, new object[] { id });
                DoEvents();
            }

            for (var i = 0; i < 20; i++)
            {
                mi!.Invoke(win, new object[] { "storage" });
                DoEvents();
            }

            win.Close();
            DoEvents();
        }
        finally
        {
            BootstrapStore.OverrideBootstrapRoot = prev;
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Generation_provider_is_single_source_after_attach()
    {
        var src = File.ReadAllText(FindDesktop("HybridMainWindow.cs"));
        Assert.Contains("BindGenerationProvider(() => _host.Profile.Generation)", src, StringComparison.Ordinal);
        Assert.DoesNotContain("SetGeneration", src, StringComparison.Ordinal);

        var app = File.ReadAllText(FindDesktop("App.xaml.cs"));
        Assert.Contains("TimeSpan.FromSeconds(8)", app, StringComparison.Ordinal);
        Assert.DoesNotContain("SetGeneration", app, StringComparison.Ordinal);

        var js = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("12000", js, StringComparison.Ordinal);
        Assert.Contains("data.correlationId !== pendingCorrelationId", js, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Switch_timeout_keeps_source_and_allows_next_switch()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultTimeout", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var provider = new ArtVaultCollectionDataRootProvider(root);
        provider.EnsureDirectories();
        var mgr = new ProfileManager(provider);
        try
        {
            await mgr.OpenAsync(ProfileIds.Classic);
            Assert.Equal(ProfileIds.Classic, mgr.Current!.ProfileId);

            await mgr.PrepareAsync(ProfileIds.Mode16);
            Assert.Equal(ProfileIds.Classic, mgr.Current.ProfileId);

            await mgr.ActivateAsync(ProfileIds.Mode16);
            Assert.Equal(ProfileIds.Mode16, mgr.Current.ProfileId);

            await mgr.ActivateAsync(ProfileIds.Classic);
            await mgr.PrepareAsync(ProfileIds.Mode18);
            await mgr.ActivateAsync(ProfileIds.Mode18);
            Assert.Equal(ProfileIds.Mode18, mgr.Current.ProfileId);
        }
        finally
        {
            await mgr.CloseAsync();
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static string FindDesktop(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.Desktop", relative));

    private static string FindWeb(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic", relative));
}
