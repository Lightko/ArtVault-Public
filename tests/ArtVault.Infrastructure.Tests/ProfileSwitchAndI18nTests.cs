using ArtVault.Application.Localization;
using ArtVault.Application.Paths;
using ArtVault.Application.Settings;
using ArtVault.Domain;
using ArtVault.Infrastructure.Profiles;
using System.Text.RegularExpressions;

namespace ArtVault.Infrastructure.Tests;

public sealed class ProfileSwitchAndI18nTests
{
    [Fact]
    public void Native_and_web_i18n_dictionaries_have_matching_keys()
    {
        Assert.True(NativeUiStrings.DictionariesMatch(out var missingEn, out var missingRu));
        Assert.Empty(missingEn);
        Assert.Empty(missingRu);
    }

    [Fact]
    public void Web_i18n_js_ru_en_key_parity()
    {
        var js = File.ReadAllText(FindWeb("js/i18n.js"));
        Assert.Contains("dictionariesMatch", js, StringComparison.Ordinal);
        Assert.Contains("'system.spoiler'", js, StringComparison.Ordinal);
        Assert.Contains("'spoiler.reveal'", js, StringComparison.Ordinal);
        Assert.DoesNotContain("'spoiler.open'", js, StringComparison.Ordinal);
        // crude extract of quoted keys from ru and en object literals
        var ruKeys = ExtractI18nKeys(js, "var ru = {", "var en = {");
        var enKeys = ExtractI18nKeys(js, "var en = {", "var dictionaries");
        Assert.NotEmpty(ruKeys);
        Assert.Equal(ruKeys.Count, enKeys.Count);
        Assert.Empty(ruKeys.Except(enKeys, StringComparer.Ordinal).OrderBy(x => x));
        Assert.Empty(enKeys.Except(ruKeys, StringComparer.Ordinal).OrderBy(x => x));
    }

    [Fact]
    public void Global_language_persists_outside_profile_settings()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultGlobalSettings", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var prev = BootstrapStore.OverrideBootstrapRoot;
        try
        {
            BootstrapStore.OverrideBootstrapRoot = root;
            var s = GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault);
            Assert.Equal("profile", s.ColorTheme);
            s.Language = "en";
            s.ColorTheme = " ASH ";
            s.StartupProfile = ProfileIds.Mode16;
            s.ReducedMotion = true;
            GlobalAppSettingsStore.SaveAtomic(AppKind.ArtVault, s);

            var loaded = GlobalAppSettingsStore.LoadOrCreate(AppKind.ArtVault);
            Assert.Equal("en", loaded.Language);
            Assert.Equal("ash", loaded.ColorTheme);
            Assert.Equal("ash", loaded.Clone().ColorTheme);
            Assert.Equal("profile", GlobalAppSettings.NormalizeColorTheme("unknown"));
            Assert.Equal(ProfileIds.Mode16, loaded.StartupProfile);
            Assert.True(loaded.ReducedMotion);

            // Not stored under profile paths
            var profileSettings = Path.Combine(root, "Profiles", "Classic", "settings.json");
            Assert.False(File.Exists(profileSettings));
            Assert.True(File.Exists(GlobalAppSettingsStore.GetPath(AppKind.ArtVault)));
        }
        finally
        {
            BootstrapStore.OverrideBootstrapRoot = prev;
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void System_spoiler_localizes_by_key_not_db_rename()
    {
        Assert.Equal("Спойлер", NativeUiStrings.T("system.spoiler", "ru"));
        Assert.Equal("Spoiler", NativeUiStrings.T("system.spoiler", "en"));
        Assert.Equal(SystemTags.SpoilerDisplayName, "Спойлер");
    }

    [Fact]
    public void Warm_switch_path_does_not_navigate_webview()
    {
        var text = File.ReadAllText(FindDesktop("HybridMainWindow.cs"));
        Assert.Contains("profile.switch.ready", text, StringComparison.Ordinal);
        Assert.DoesNotContain("type = \"profile.switched\"", text, StringComparison.Ordinal);
        Assert.Contains("Warm profile switch", text, StringComparison.Ordinal);
        var completeIdx = text.IndexOf("CompleteProfileSwitchAsync", StringComparison.Ordinal);
        Assert.True(completeIdx > 0);
        var completeBody = text[completeIdx..];
        Assert.Contains("PostWebMessageAsJson", completeBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Network.clearBrowserCache", completeBody, StringComparison.Ordinal);
    }

    [Fact]
    public void Hybrid_profile_js_uses_soft_switch_without_boot_reconnect()
    {
        var js = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("softSwitch", js, StringComparison.Ordinal);
        Assert.Contains("profile.switched", js, StringComparison.Ordinal);
        Assert.Contains("content-skeleton", js, StringComparison.Ordinal);
        Assert.DoesNotContain("waitForServer", js, StringComparison.Ordinal);
        Assert.Contains("ArtVaultProfileSwitch", js, StringComparison.Ordinal);
    }

    [Fact]
    public void Profile_switch_group_stays_mounted_during_loading()
    {
        var classic = File.ReadAllText(FindWeb("css/theme-classic.css"));
        var hybrid = File.ReadAllText(FindWeb("css/hybrid-desktop.css"));
        var index = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("hybrid-switch-enabled", index, StringComparison.Ordinal);
        Assert.Contains("border: 1px solid transparent", classic.Replace("  ", " "), StringComparison.Ordinal);
        Assert.DoesNotContain("body.profile-switching #profile-switch{display:none", hybrid.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("settings-btn", index, StringComparison.Ordinal);
        Assert.DoesNotContain("id=\"storage-btn\"", index, StringComparison.Ordinal);
    }

    [Fact]
    public void Settings_window_exposes_working_sections_only()
    {
        var src = FindDesktop(Path.Combine("Settings", "AppSettingsWindow.cs"));
        var text = File.ReadAllText(src);
        Assert.Contains("settings.nav.general", text, StringComparison.Ordinal);
        Assert.Contains("settings.nav.storage", text, StringComparison.Ordinal);
        Assert.Contains("settings.nav.safety", text, StringComparison.Ordinal);
        Assert.Contains("settings.nav.about", text, StringComparison.Ordinal);
        Assert.Contains("Assembly.GetName().Version?.ToString(3)", text, StringComparison.Ordinal);
        Assert.Contains("DeveloperGitHubUrl", text, StringComparison.Ordinal);
        Assert.DoesNotContain("TODO settings", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ProfileManager_pools_sessions_for_warm_switch()
    {
        var root = Path.Combine(Path.GetTempPath(), "ArtVaultPool", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var provider = new ArtVaultCollectionDataRootProvider(root);
        provider.EnsureDirectories();
        var mgr = new ProfileManager(provider);
        try
        {
            await mgr.OpenAsync(ProfileIds.Classic);
            Assert.Equal(1, mgr.PooledSessionCount);
            Assert.True(mgr.IsPooled(ProfileIds.Classic));
            Assert.False(mgr.IsPooled(ProfileIds.Mode16));

            await mgr.SwitchAsync(ProfileIds.Mode16);
            Assert.Equal(2, mgr.PooledSessionCount);
            Assert.Equal(ProfileIds.Mode16, mgr.Current!.ProfileId);
            Assert.True(mgr.IsPooled(ProfileIds.Classic));

            var classicPath = ProfilePaths.For(provider, ProfileIds.Classic).DatabasePath;
            await mgr.SwitchAsync(ProfileIds.Classic);
            Assert.Equal(2, mgr.PooledSessionCount);
            Assert.Equal(ProfileIds.Classic, mgr.Current!.ProfileId);
            Assert.Equal(classicPath, mgr.Current.Paths.DatabasePath);
        }
        finally
        {
            await mgr.CloseAsync();
            try { Directory.Delete(root, true); } catch { /* ignore */ }
        }
    }

    private static HashSet<string> ExtractI18nKeys(string js, string startMarker, string endMarker)
    {
        var start = js.IndexOf(startMarker, StringComparison.Ordinal);
        var end = js.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var slice = js[start..end];
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(slice, @"'([a-z0-9]+(?:\.[a-z0-9]+)+)'\s*:"))
            keys.Add(m.Groups[1].Value);
        return keys;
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
