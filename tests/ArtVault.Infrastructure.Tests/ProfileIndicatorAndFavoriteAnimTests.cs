namespace ArtVault.Infrastructure.Tests;

public sealed class ProfileIndicatorAndFavoriteAnimTests
{
    [Fact]
    public void Profile_indicator_has_three_translate_slots_and_pending_rollback()
    {
        var css = File.ReadAllText(FindWeb("css/theme-classic.css"));
        Assert.Contains(".profile-indicator", css, StringComparison.Ordinal);
        Assert.Contains("translateX(0%)", css, StringComparison.Ordinal);
        Assert.Contains("translateX(100%)", css, StringComparison.Ordinal);
        Assert.Contains("translateX(200%)", css, StringComparison.Ordinal);
        Assert.Contains("240ms", css, StringComparison.Ordinal);
        Assert.Contains("cubic-bezier(.22, .8, .25, 1)", css, StringComparison.Ordinal);
        Assert.Contains("body.reduced-motion #profile-switch .profile-indicator", css, StringComparison.Ordinal);
        Assert.DoesNotContain("transition: all", css.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("class=\"profile-indicator\"", html, StringComparison.Ordinal);
        Assert.Contains("data-slot=\"0\"", html, StringComparison.Ordinal);
        Assert.Contains("data-slot=\"1\"", html, StringComparison.Ordinal);
        Assert.Contains("data-slot=\"2\"", html, StringComparison.Ordinal);

        var js = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("function setIndicatorSlot(", js, StringComparison.Ordinal);
        Assert.Contains("pendingProfileId = profileId", js, StringComparison.Ordinal);
        Assert.Contains("setIndicatorSlot(profileId)", js, StringComparison.Ordinal);
        Assert.Contains("setIndicatorSlot(pendingProfileId || cfg.profileId)", js, StringComparison.Ordinal);
        Assert.Contains("aria-selected", js, StringComparison.Ordinal);
        Assert.Contains("aria-pressed", js, StringComparison.Ordinal);
        // Optimistic move happens before lock/prepare; failure clears pending then restores UI.
        var reqIdx = js.IndexOf("function requestSwitch", StringComparison.Ordinal);
        var prepCall = js.IndexOf("onPrepare()", reqIdx, StringComparison.Ordinal);
        var pendingSet = js.IndexOf("pendingProfileId = profileId", reqIdx, StringComparison.Ordinal);
        Assert.True(pendingSet > reqIdx && pendingSet < prepCall);
        var failIdx = js.IndexOf("function onFailed", StringComparison.Ordinal);
        var failBlock = js.Substring(failIdx, Math.Min(700, js.Length - failIdx));
        Assert.Contains("pendingProfileId = null", failBlock, StringComparison.Ordinal);
        Assert.Contains("setSwitchUi(META)", failBlock, StringComparison.Ordinal);
    }

    [Fact]
    public void Profile_switch_animation_does_not_navigate_webview()
    {
        var js = File.ReadAllText(FindWeb("js/hybrid-profile.js"));
        Assert.Contains("softSwitch", js, StringComparison.Ordinal);
        Assert.Contains("profile.switch.request", js, StringComparison.Ordinal);
        Assert.DoesNotContain(".Navigate(", js, StringComparison.Ordinal);
        Assert.DoesNotContain("location.href", js, StringComparison.Ordinal);
        Assert.DoesNotContain("location.assign", js, StringComparison.Ordinal);
        Assert.DoesNotContain("window.location", js, StringComparison.Ordinal);
    }

    [Fact]
    public void Favorite_heart_uses_shared_outline_fill_and_pulse_on_state_change_only()
    {
        var html = File.ReadAllText(FindWeb("index.html"));
        Assert.Contains("class=\"av-heart\"", html, StringComparison.Ordinal);
        Assert.Contains("av-heart-outline", html, StringComparison.Ordinal);
        Assert.Contains("av-heart-fill", html, StringComparison.Ordinal);
        Assert.Contains("id=\"nfavs\"", html, StringComparison.Ordinal);

        var css = File.ReadAllText(FindWeb("css/artvault.css"));
        Assert.Contains(".av-heart.is-filled", css, StringComparison.Ordinal);
        Assert.Contains("avHeartPulseIn", css, StringComparison.Ordinal);
        Assert.Contains("avHeartPulseOut", css, StringComparison.Ordinal);
        Assert.Contains("body.reduced-motion .av-heart-fill", css, StringComparison.Ordinal);
        Assert.DoesNotContain(".favbtn button{transition:all", css.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

        var app = File.ReadAllText(FindWeb("js/app.js"));
        Assert.Contains("function heartSvgHtml(", app, StringComparison.Ordinal);
        Assert.Contains("function playHeartPulse(", app, StringComparison.Ordinal);
        Assert.Contains("function applyFavVisual(", app, StringComparison.Ordinal);
        Assert.Contains("function syncFavsNavHeart(", app, StringComparison.Ordinal);
        Assert.Contains("_favBusy", app, StringComparison.Ordinal);
        Assert.Contains("if(animate&&was!==!!filled)playHeartPulse", app.Replace(" ", ""), StringComparison.Ordinal);
        Assert.Contains("heartSvgHtml(!!a.fav)", app, StringComparison.Ordinal);
        // Render path must not force pulse-in class into markup.
        Assert.DoesNotContain("heartSvgHtml(!!a.fav,'pulse", app, StringComparison.Ordinal);
        Assert.DoesNotContain("pulse-in is-filled", app, StringComparison.Ordinal);
        Assert.Contains("aria-pressed", app, StringComparison.Ordinal);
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
}
