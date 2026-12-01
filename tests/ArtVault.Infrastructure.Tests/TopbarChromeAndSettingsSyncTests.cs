using ArtVault.Desktop;

namespace ArtVault.Infrastructure.Tests;

public sealed class TopbarChromeAndSettingsSyncTests
{
    [Fact]
    public void Settings_window_state_is_synced_via_native_host_messages()
    {
        var bridge = File.ReadAllText(FindWeb("js/hybrid-bridge.js"));
        Assert.Contains("settings.opened", bridge, StringComparison.Ordinal);
        Assert.Contains("settings.closed", bridge, StringComparison.Ordinal);
        Assert.Contains("setSettingsOpenUi", bridge, StringComparison.Ordinal);
        Assert.Contains("settings-open", bridge, StringComparison.Ordinal);
        Assert.Contains("aria-pressed", bridge, StringComparison.Ordinal);

        var appCs = File.ReadAllText(FindDesktop("App.xaml.cs"));
        Assert.Contains("NotifySettingsOpened", appCs, StringComparison.Ordinal);
        Assert.Contains("NotifySettingsClosed", appCs, StringComparison.Ordinal);
        Assert.Contains("_settingsWindow", appCs, StringComparison.Ordinal);
        Assert.Contains("win.Show()", appCs, StringComparison.Ordinal);
        var openIdx = appCs.IndexOf("private void OpenAppSettings()", StringComparison.Ordinal);
        Assert.True(openIdx >= 0);
        var nextMethod = appCs.IndexOf("\n    private ", openIdx + 1, StringComparison.Ordinal);
        Assert.True(nextMethod > openIdx);
        var openBlock = appCs[openIdx..nextMethod];
        Assert.Contains("NotifySettingsOpened", openBlock, StringComparison.Ordinal);
        Assert.Contains("NotifySettingsClosed", openBlock, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog()", openBlock, StringComparison.Ordinal);

        var hybridCs = File.ReadAllText(FindDesktop("HybridMainWindow.cs"));
        Assert.Contains("settings.opened", hybridCs, StringComparison.Ordinal);
        Assert.Contains("settings.closed", hybridCs, StringComparison.Ordinal);
        Assert.Contains("NotifySettingsOpened", hybridCs, StringComparison.Ordinal);
        Assert.Contains("NotifySettingsClosed", hybridCs, StringComparison.Ordinal);

        var css = File.ReadAllText(FindWeb("css/hybrid-desktop.css"));
        Assert.Contains("ico-settings-cog", css, StringComparison.Ordinal);
        Assert.Contains("rotate(0deg)", css, StringComparison.Ordinal);
        Assert.Contains("rotate(270deg)", css, StringComparison.Ordinal);
        Assert.Contains("360ms", css, StringComparison.Ordinal);
        Assert.Contains("will-change: transform", css, StringComparison.Ordinal);
        Assert.Contains("reduced-motion #settings-btn svg.ico-settings-cog", css, StringComparison.Ordinal);
        Assert.DoesNotContain("ico-settings-dial", css, StringComparison.Ordinal);
        Assert.DoesNotContain("dial-rotor", css, StringComparison.Ordinal);
        Assert.DoesNotContain("dial-ring", css, StringComparison.Ordinal);

        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("ico-settings-cog", html, StringComparison.Ordinal);
        Assert.Contains("stroke-width=\"1.65\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ico-settings-dial", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dial-ring", html, StringComparison.Ordinal);
        Assert.DoesNotContain("dial-rotor", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Back_lives_in_route_bar_not_topbar()
    {
        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("id=\"bc-back\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bc-path\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"back-btn\"", html, StringComparison.Ordinal);

        var topbarSlice = html.Substring(
            html.IndexOf("id=\"topbar\"", StringComparison.Ordinal),
            html.IndexOf("id=\"bc\"", StringComparison.Ordinal) - html.IndexOf("id=\"topbar\"", StringComparison.Ordinal));
        Assert.DoesNotContain("goBack()", topbarSlice, StringComparison.Ordinal);
        Assert.DoesNotContain("nav.back", topbarSlice, StringComparison.Ordinal);

        var app = File.ReadAllText(FindWeb("js/app.js"));
        Assert.Contains("getElementById('bc-back')", app, StringComparison.Ordinal);
        Assert.Contains("getElementById('bc-path')", app, StringComparison.Ordinal);
        Assert.DoesNotContain("back-btn", app, StringComparison.Ordinal);
    }

    [Fact]
    public void Compact_topbar_breakpoint_matches_webview_min_width()
    {
        Assert.Equal(1168, DesktopChromeMetrics.CompactTopbarBreakpointCssPx);
        Assert.Equal(
            DesktopChromeMetrics.MinWindowWidthDip - 2 * DesktopChromeMetrics.ResizeBorderDip,
            DesktopChromeMetrics.MinWebViewWidthDip);

        var app = File.ReadAllText(FindWeb("js/app.js"));
        Assert.Contains("TOPBAR_COMPACT_BREAKPOINT = 1168", app, StringComparison.Ordinal);
        Assert.Contains("topbar-compact", app, StringComparison.Ordinal);

        var hybrid = File.ReadAllText(FindWeb("css/hybrid-desktop.css"));
        Assert.Contains("@media (max-width: 1168px)", hybrid, StringComparison.Ordinal);
        Assert.Contains("body.hybrid-desktop.topbar-compact", hybrid, StringComparison.Ordinal);
        Assert.DoesNotContain("#topbar-nav{display:none", hybrid.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
    }

    private static string FindWeb(string relative)
    {
        var fromRepo = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic", relative));
        if (File.Exists(fromRepo)) return fromRepo;
        var near = Path.Combine(AppContext.BaseDirectory, "wwwroot", relative);
        if (File.Exists(near)) return near;
        throw new FileNotFoundException(relative);
    }

    private static string FindDesktop(string relative)
    {
        var fromRepo = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.Desktop", relative));
        if (File.Exists(fromRepo)) return fromRepo;
        throw new FileNotFoundException(relative);
    }
}
