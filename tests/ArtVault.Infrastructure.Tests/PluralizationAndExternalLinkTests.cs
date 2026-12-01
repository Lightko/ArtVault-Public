using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Desktop;
using ArtVault.Desktop.Settings;
using ArtVault.Domain;

namespace ArtVault.Infrastructure.Tests;

public sealed class PluralizationAndExternalLinkTests
{
    public static TheoryData<long, string> RuArtCases => new()
    {
        { 0, "0 артов" }, { 1, "1 арт" }, { 2, "2 арта" }, { 4, "4 арта" },
        { 5, "5 артов" }, { 11, "11 артов" }, { 12, "12 артов" }, { 14, "14 артов" },
        { 21, "21 арт" }, { 22, "22 арта" }, { 25, "25 артов" },
        { 101, "101 арт" }, { 111, "111 артов" }
    };

    public static TheoryData<long, string> RuCharacterCases => new()
    {
        { 0, "0 персонажей" }, { 1, "1 персонаж" }, { 2, "2 персонажа" }, { 5, "5 персонажей" },
        { 11, "11 персонажей" }, { 21, "21 персонаж" }, { 22, "22 персонажа" }
    };

    public static TheoryData<long, string> RuGameCases => new()
    {
        { 0, "0 игр" }, { 1, "1 игра" }, { 2, "2 игры" }, { 5, "5 игр" },
        { 11, "11 игр" }, { 21, "21 игра" }, { 22, "22 игры" }
    };

    [Theory]
    [MemberData(nameof(RuArtCases))]
    public void Ru_art_pluralization(long n, string expected) =>
        Assert.Equal(expected, CountPlural.Format("ru", "art", n));

    [Theory]
    [MemberData(nameof(RuCharacterCases))]
    public void Ru_character_pluralization(long n, string expected) =>
        Assert.Equal(expected, CountPlural.Format("ru", "character", n));

    [Theory]
    [MemberData(nameof(RuGameCases))]
    public void Ru_game_pluralization(long n, string expected) =>
        Assert.Equal(expected, CountPlural.Format("ru", "game", n));

    [Theory]
    [InlineData(0, "0 artworks")]
    [InlineData(1, "1 artwork")]
    [InlineData(2, "2 artworks")]
    [InlineData(5, "5 artworks")]
    [InlineData(11, "11 artworks")]
    [InlineData(21, "21 artworks")]
    public void En_art_pluralization(long n, string expected) =>
        Assert.Equal(expected, CountPlural.Format("en", "art", n));

    [Theory]
    [InlineData("character", 1, "1 character")]
    [InlineData("character", 2, "2 characters")]
    [InlineData("game", 1, "1 game")]
    [InlineData("game", 5, "5 games")]
    public void En_character_and_game_pluralization(string kind, long n, string expected) =>
        Assert.Equal(expected, CountPlural.Format("en", kind, n));

    [Fact]
    public void Home_labels_omit_count_and_use_plain_noun_forms()
    {
        Assert.Equal("арт", CountPlural.Format("ru", "artLabel", 1));
        Assert.Equal("арта", CountPlural.Format("ru", "artLabel", 2));
        Assert.Equal("артов", CountPlural.Format("ru", "artLabel", 5));
        Assert.Equal("артов", CountPlural.Format("ru", "artLabel", 11));
        Assert.Equal("арт", CountPlural.Format("ru", "artLabel", 21));
        Assert.Equal("artwork", CountPlural.Format("en", "artLabel", 1));
        Assert.Equal("artworks", CountPlural.Format("en", "artLabel", 0));
    }

    [Fact]
    public void Web_ui_has_no_alkash_plural_stubs()
    {
        var i18n = File.ReadAllText(FindWeb("js/i18n.js"));
        var util = File.ReadAllText(FindWeb("js/util.js"));
        var app = File.ReadAllText(FindWeb("js/app.js"));
        foreach (var stub in new[] { "(ов)", "(ей)", "(ОВ)", "(ЕЙ)", "item(s)", "character(s)", "tag(s)", "game(s)", "art item(s)" })
        {
            Assert.DoesNotContain(stub, i18n, StringComparison.Ordinal);
            Assert.DoesNotContain(stub, app, StringComparison.Ordinal);
        }
        Assert.Contains("Intl.PluralRules", i18n, StringComparison.Ordinal);
        Assert.Contains("function tp(", i18n, StringComparison.Ordinal);
        Assert.Contains("tpl('art'", app, StringComparison.Ordinal);
        Assert.DoesNotContain("export function plu", util, StringComparison.Ordinal);
        Assert.DoesNotContain("export function pluC", util, StringComparison.Ordinal);
    }

    [Fact]
    public void ExternalLinkLauncher_uses_shell_without_browser_exe_or_webview()
    {
        var src = File.ReadAllText(FindDesktop("ExternalLinkLauncher.cs"));
        Assert.Contains("UseShellExecute = true", src, StringComparison.Ordinal);
        Assert.Contains("ShellExecuteW", src, StringComparison.Ordinal);
        Assert.Contains("Verb = \"open\"", src, StringComparison.Ordinal);
        Assert.DoesNotContain("chrome.exe", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("msedge.exe", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("firefox.exe", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("explorer.exe", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cmd.exe", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WebView2", src, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Navigate(", src, StringComparison.Ordinal);
        Assert.Contains("processNull=", src, StringComparison.Ordinal);

        var settings = File.ReadAllText(FindDesktop(Path.Combine("Settings", "AppSettingsWindow.cs")));
        Assert.Contains("ExternalLinkLauncher.TryOpenGitHub", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("CoreWebView2.Navigate", settings, StringComparison.Ordinal);
        Assert.DoesNotContain("Navigate(\"https://github.com", settings, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("https://github.com/Lightko", NativeUiStrings.DeveloperGitHubUrl);
        Assert.Equal(NativeUiStrings.DeveloperGitHubUrl, AppSettingsWindow.DeveloperGitHubUrl);
    }

    [Fact]
    public void ExternalLinkLauncher_one_github_click_is_exactly_one_shell_launch()
    {
        ExternalLinkLauncher.ResetDiagnostics();
        var starts = 0;
        ExternalLinkLauncher.StartOverride = _ =>
        {
            starts++;
            return null;
        };
        try
        {
            Assert.True(ExternalLinkLauncher.TryOpenGitHub(out var err));
            Assert.Null(err);
            Assert.Equal(1, starts);
            Assert.Equal(1, ExternalLinkLauncher.LaunchAttempts);
            Assert.Equal("process-start", ExternalLinkLauncher.LastBranch);
        }
        finally
        {
            ExternalLinkLauncher.StartOverride = null;
            ExternalLinkLauncher.ResetDiagnostics();
        }
    }

    [Fact]
    public void ExternalLinkLauncher_null_process_does_not_fallback()
    {
        ExternalLinkLauncher.ResetDiagnostics();
        ExternalLinkLauncher.StartOverride = _ => null;
        try
        {
            Assert.True(ExternalLinkLauncher.TryOpen("https://github.com/Lightko", out _));
            Assert.Equal("process-start", ExternalLinkLauncher.LastBranch);
            Assert.Equal(1, ExternalLinkLauncher.LaunchAttempts);
        }
        finally
        {
            ExternalLinkLauncher.StartOverride = null;
            ExternalLinkLauncher.ResetDiagnostics();
        }
    }

    [Fact]
    public void ExternalLinkLauncher_fallback_only_on_exception()
    {
        ExternalLinkLauncher.ResetDiagnostics();
        ExternalLinkLauncher.StartOverride = _ => throw new InvalidOperationException("forced-start-failure");
        try
        {
            // ShellExecuteW may succeed or fail depending on the host; either way Process.Start threw.
            _ = ExternalLinkLauncher.TryOpen("https://github.com/Lightko", out _);
            Assert.True(
                ExternalLinkLauncher.LastBranch is "shell-execute" or "failed",
                "expected fallback branch after exception, got " + ExternalLinkLauncher.LastBranch);
            Assert.True(ExternalLinkLauncher.LaunchAttempts >= 2);
        }
        finally
        {
            ExternalLinkLauncher.StartOverride = null;
            ExternalLinkLauncher.ResetDiagnostics();
        }
    }

    [Fact]
    public void ExternalLinkLauncher_does_not_mutate_process_environment()
    {
        var src = File.ReadAllText(FindDesktop("ExternalLinkLauncher.cs"));
        Assert.DoesNotContain("SetEnvironmentVariable", src, StringComparison.Ordinal);
        Assert.DoesNotContain("LOCALAPPDATA", src, StringComparison.Ordinal);
        Assert.DoesNotContain("APPDATA", src, StringComparison.Ordinal);
        Assert.DoesNotContain("USERPROFILE", src, StringComparison.Ordinal);
    }

    [Fact]
    public void ExternalLinkLauncher_preserves_localappdata_on_success_and_fallback()
    {
        var beforeLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var beforeApp = Environment.GetEnvironmentVariable("APPDATA");
        ExternalLinkLauncher.ResetDiagnostics();
        ExternalLinkLauncher.StartOverride = _ => null;
        try
        {
            Assert.True(ExternalLinkLauncher.TryOpenGitHub(out _));
            Assert.Equal(beforeLocal, Environment.GetEnvironmentVariable("LOCALAPPDATA"));
            Assert.Equal(beforeApp, Environment.GetEnvironmentVariable("APPDATA"));
            Assert.Equal("process-start", ExternalLinkLauncher.LastBranch);
        }
        finally
        {
            ExternalLinkLauncher.StartOverride = null;
            ExternalLinkLauncher.ResetDiagnostics();
        }

        ExternalLinkLauncher.ResetDiagnostics();
        ExternalLinkLauncher.StartOverride = _ => throw new InvalidOperationException("forced");
        try
        {
            _ = ExternalLinkLauncher.TryOpen("https://github.com/Lightko", out _);
            Assert.Equal(beforeLocal, Environment.GetEnvironmentVariable("LOCALAPPDATA"));
            Assert.Equal(beforeApp, Environment.GetEnvironmentVariable("APPDATA"));
            Assert.True(ExternalLinkLauncher.LastBranch is "shell-execute" or "failed");
        }
        finally
        {
            ExternalLinkLauncher.StartOverride = null;
            ExternalLinkLauncher.ResetDiagnostics();
        }
    }

    [Fact]
    public void Isolation_roots_resolve_without_touching_system_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultIsoRoots_" + Guid.NewGuid().ToString("N"));
        var data = Path.Combine(root, "data");
        var config = Path.Combine(root, "config");
        var wv = Path.Combine(root, "webview2");
        var logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(config);
        Directory.CreateDirectory(wv);
        Directory.CreateDirectory(logs);

        var prevData = Environment.GetEnvironmentVariable("ARTVAULT_DATA_ROOT");
        var prevCfg = Environment.GetEnvironmentVariable("ARTVAULT_CONFIG_ROOT");
        var prevBoot = Environment.GetEnvironmentVariable("ARTVAULT_BOOTSTRAP_ROOT");
        var prevWv = Environment.GetEnvironmentVariable("ARTVAULT_WEBVIEW2_ROOT");
        var prevLog = Environment.GetEnvironmentVariable("ARTVAULT_LOG_ROOT");
        var beforeLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("ARTVAULT_DATA_ROOT", data);
            Environment.SetEnvironmentVariable("ARTVAULT_CONFIG_ROOT", config);
            Environment.SetEnvironmentVariable("ARTVAULT_BOOTSTRAP_ROOT", null);
            Environment.SetEnvironmentVariable("ARTVAULT_WEBVIEW2_ROOT", wv);
            Environment.SetEnvironmentVariable("ARTVAULT_LOG_ROOT", logs);

            Assert.Equal(Path.GetFullPath(data), ArtVaultIsolationRoots.TryGetDataRoot());
            Assert.Equal(
                Path.Combine(Path.GetFullPath(config), "ArtVault"),
                BootstrapStore.GetDirectory(AppKind.ArtVault));
            Assert.Equal(
                Path.GetFullPath(wv),
                DataLocationResolver.ResolveWebView2Folder(
                    new ArtVaultCollectionDataRootProvider(data),
                    AppKind.ArtVault));
            Assert.Equal(
                Path.Combine(Path.GetFullPath(logs), "ArtVault"),
                ArtVaultIsolationRoots.LogsDirectory(AppKind.ArtVault));
            Assert.Equal(beforeLocal, Environment.GetEnvironmentVariable("LOCALAPPDATA"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ARTVAULT_DATA_ROOT", prevData);
            Environment.SetEnvironmentVariable("ARTVAULT_CONFIG_ROOT", prevCfg);
            Environment.SetEnvironmentVariable("ARTVAULT_BOOTSTRAP_ROOT", prevBoot);
            Environment.SetEnvironmentVariable("ARTVAULT_WEBVIEW2_ROOT", prevWv);
            Environment.SetEnvironmentVariable("ARTVAULT_LOG_ROOT", prevLog);
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Spoiler_and_hidden_are_separate_topbar_icon_buttons()
    {
        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("id=\"spoiler-toggle\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"hidden-toggle\"", html, StringComparison.Ordinal);
        Assert.Contains("ico-spoiler-eye", html, StringComparison.Ordinal);
        Assert.Contains("eye-slash", html, StringComparison.Ordinal);
        Assert.Contains("ico-art-stack", html, StringComparison.Ordinal);
        Assert.Contains("stack-back", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bc-back\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"bc-path\"", html, StringComparison.Ordinal);
        Assert.Contains("ico-settings-cog", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"back-btn\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"visibility-wrap\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"visibility-popover\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"hide-toggle\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ico-eye-off", html, StringComparison.Ordinal);
        Assert.DoesNotContain("ico-image-off", html, StringComparison.Ordinal);

        var hybrid = File.ReadAllText(FindWeb("css/hybrid-desktop.css"));
        Assert.Contains("/* spoilers */", hybrid, StringComparison.Ordinal);
        Assert.Contains("/* hidden */", hybrid, StringComparison.Ordinal);
        Assert.DoesNotContain("#visibility-wrap", hybrid, StringComparison.Ordinal);
        Assert.DoesNotContain("#back-btn", hybrid, StringComparison.Ordinal);
    }

    [Fact]
    public void Spoiler_and_hidden_toggles_are_independent_and_combo_requires_both()
    {
        var app = File.ReadAllText(FindWeb("js/app.js"));
        Assert.Contains("function setShowHidden(", app, StringComparison.Ordinal);
        Assert.Contains("function setRevealSpoilers(", app, StringComparison.Ordinal);
        Assert.Contains("function toggleRevealSpoilers(", app, StringComparison.Ordinal);
        Assert.Contains("if (hidden && spoiler) return !!(S.showHidden && S.revealSpoilers);", app, StringComparison.Ordinal);
        Assert.Contains("localStorage.setItem(HIDE_STORAGE_KEY", app, StringComparison.Ordinal);
        var revealFn = app.IndexOf("function setRevealSpoilers", StringComparison.Ordinal);
        Assert.True(revealFn >= 0);
        var revealBlock = app.Substring(revealFn, Math.Min(200, app.Length - revealFn));
        Assert.DoesNotContain("localStorage", revealBlock, StringComparison.Ordinal);
        Assert.Contains("syncSpoilerToggleUI", app, StringComparison.Ordinal);
        Assert.Contains("syncHiddenToggleUI", app, StringComparison.Ordinal);
        Assert.Contains("TOPBAR_COMPACT_BREAKPOINT = 1168", app, StringComparison.Ordinal);
        Assert.Contains("bc-back", app, StringComparison.Ordinal);
        Assert.Contains("S.hist.length", app, StringComparison.Ordinal);
        Assert.Contains("altKey", app, StringComparison.Ordinal);

        var state = File.ReadAllText(FindWeb("js/state.js"));
        Assert.Contains("revealSpoilers: false", state, StringComparison.Ordinal);

        var profile = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("__artvaultResetRevealSpoilers", profile, StringComparison.Ordinal);

        var i18n = File.ReadAllText(FindWeb("js/i18n.js"));
        Assert.Contains("'spoiler.toggle.off'", i18n, StringComparison.Ordinal);
        Assert.Contains("'hidden.toggle.off': 'Показать скрытые арты'", i18n, StringComparison.Ordinal);
        Assert.Contains("'hidden.toggle.on': 'Скрыть скрытые арты'", i18n, StringComparison.Ordinal);
        Assert.Contains("'hidden.toggle.off': 'Show hidden artworks'", i18n, StringComparison.Ordinal);
        Assert.Contains("'hidden.toggle.on': 'Hide hidden artworks'", i18n, StringComparison.Ordinal);
        Assert.Contains("'drop.allArts': 'Отпустите, чтобы добавить во Все арты'", i18n, StringComparison.Ordinal);
        Assert.Contains("'drop.allArts': 'Drop to add to All artworks'", i18n, StringComparison.Ordinal);

        var bridge = File.ReadAllText(FindWeb("js/hybrid-bridge.js"));
        Assert.Contains("settings.opened", bridge, StringComparison.Ordinal);
        Assert.Contains("settings.closed", bridge, StringComparison.Ordinal);
        Assert.Contains("settings-open", bridge, StringComparison.Ordinal);
        Assert.Contains("setSettingsOpenUi", bridge, StringComparison.Ordinal);

        var css = File.ReadAllText(FindWeb("css/artvault.css"));
        Assert.Contains("eye-slash", css, StringComparison.Ordinal);
        Assert.Contains("stack-back", css, StringComparison.Ordinal);
        Assert.Contains("body.reduced-motion .ico-spoiler-eye", css, StringComparison.Ordinal);
    }

    [Fact]
    public void All_arts_page_reuses_uploadArtRecord_pipeline_for_external_drop()
    {
        var app = File.ReadAllText(FindWeb("js/app.js"));
        Assert.Contains("data-drop=\"all-arts\"", app, StringComparison.Ordinal);
        Assert.Contains("function bindAllArtsExternalDrop(", app, StringComparison.Ordinal);
        Assert.Contains("function isSupportedArtFile(", app, StringComparison.Ordinal);
        Assert.Contains("uploadArtRecord(", app, StringComparison.Ordinal);
        var compact = app.Replace(" ", "").Replace("\r", "").Replace("\n", "");
        Assert.Contains("quickImportFiles(files,{gameId:null,charId:null},generation)", compact, StringComparison.Ordinal);
        Assert.Contains("uploadArtRecord({file:f,title:f.name,gameId,charId,tags},generation)", compact, StringComparison.Ordinal);
        Assert.Contains("showAllDropOverlay", app, StringComparison.Ordinal);
        Assert.Contains("dtHasExternalFiles", app, StringComparison.Ordinal);
        Assert.Contains("isDragSortActive()", app, StringComparison.Ordinal);

        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("id=\"all-drop-overlay\"", html, StringComparison.Ordinal);
        Assert.Contains("id=\"content-shell\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Viewer_close_does_not_enable_global_reveal_spoilers()
    {
        var app = File.ReadAllText(FindWeb("js/app.js"));
        var closeIdx = app.IndexOf("function closeLB()", StringComparison.Ordinal);
        Assert.True(closeIdx >= 0);
        var snippet = app.Substring(closeIdx, Math.Min(220, app.Length - closeIdx));
        Assert.DoesNotContain("revealSpoilers", snippet, StringComparison.Ordinal);
        Assert.DoesNotContain("setRevealSpoilers", snippet, StringComparison.Ordinal);
    }

    [Fact]
    public void Native_and_web_i18n_still_have_key_parity()
    {
        Assert.True(NativeUiStrings.DictionariesMatch(out var missingEn, out var missingRu));
        Assert.Empty(missingEn);
        Assert.Empty(missingRu);

        var js = File.ReadAllText(FindWeb("js/i18n.js"));
        Assert.Contains("dictionariesMatch", js, StringComparison.Ordinal);
    }

    private static string FindDesktop(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.Desktop", relative));

    private static string FindWeb(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic", relative));
}
