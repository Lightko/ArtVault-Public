using ArtVault.Application.Paths;
using ArtVault.Application.Settings;
using ArtVault.Desktop;
using ArtVault.Domain;

namespace ArtVault.Infrastructure.Tests;

public sealed class StartupHandshakeTests
{
    [Fact]
    public void Startup_state_machine_reaches_ui_ready()
    {
        var startup = new StartupStateMachine();
        startup.SetFallbackGeneration(4);
        Assert.True(startup.TryTransition(StartupState.HostReady));
        Assert.True(startup.TryTransition(StartupState.WebViewInitializing));
        Assert.True(startup.TryTransition(StartupState.DocumentLoading));
        Assert.True(startup.TryTransition(StartupState.ClientReady));
        Assert.True(startup.TryTransition(StartupState.ProfileAttaching));
        Assert.True(startup.TryTransition(StartupState.SnapshotDelivered));
        Assert.True(startup.TryTransition(StartupState.UiReady));
        Assert.True(startup.IsUiReady);
        Assert.True(startup.IsCurrentGeneration(4));

        var live = 9L;
        startup.BindGenerationProvider(() => live);
        Assert.True(startup.IsCurrentGeneration(9));
        Assert.Equal(9, startup.Generation);
        live = 10;
        Assert.Equal(10, startup.Generation);
        Assert.False(startup.IsCurrentGeneration(9));
    }

    [Fact]
    public void Handshake_source_buffers_client_messages_and_never_navigates_warm_path()
    {
        var text = File.ReadAllText(FindDesktop("HybridMainWindow.cs"));
        Assert.Contains("client.ready", text, StringComparison.Ordinal);
        Assert.Contains("_pendingWebMessages", text, StringComparison.Ordinal);
        Assert.Contains("DeliverColdBootstrapAsync", text, StringComparison.Ordinal);
        Assert.Contains("profile.switch.ready", text, StringComparison.Ordinal);
        var start = text.IndexOf("CompleteProfileSwitchAsync", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = text.IndexOf("NotifyAppSettingsChanged", start, StringComparison.Ordinal);
        Assert.True(end > start);
        Assert.DoesNotContain(".Navigate(", text[start..end], StringComparison.Ordinal);
        Assert.DoesNotContain(".Reload(", text[start..end], StringComparison.Ordinal);
    }

    [Fact]
    public void Corrupt_global_settings_fall_back_to_defaults()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultCorruptSettings", Guid.NewGuid().ToString("N"));
        var previous = BootstrapStore.OverrideBootstrapRoot;
        try
        {
            BootstrapStore.OverrideBootstrapRoot = root;
            Directory.CreateDirectory(Path.GetDirectoryName(GlobalAppSettingsStore.GetPath(AppKind.ArtVault))!);
            File.WriteAllText(GlobalAppSettingsStore.GetPath(AppKind.ArtVault), "{ not json");
            var settings = GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault);
            Assert.Equal("ru", settings.Language);
            Assert.Equal("last", settings.StartupProfile);
        }
        finally
        {
            BootstrapStore.OverrideBootstrapRoot = previous;
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Web_i18n_and_profile_switch_have_safe_handshake_contract()
    {
        var i18n = File.ReadAllText(FindWeb("js/i18n.js"));
        var profile = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("catch (_) { return String(key || ''); }", i18n, StringComparison.Ordinal);
        Assert.Contains("correlationId", profile, StringComparison.Ordinal);
        Assert.Contains("profile.switch.ready", profile, StringComparison.Ordinal);
    }

    private static string FindDesktop(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.Desktop", relative));

    private static string FindWeb(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic", relative));
}
