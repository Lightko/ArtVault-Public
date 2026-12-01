using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Host;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class SpoilerCoverCaptionUiTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly ArtVaultCollectionDataRootProvider _provider;

    private static string ClassicRoot
    {
        get
        {
            var fromRepo = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic"));
            if (File.Exists(Path.Combine(fromRepo, "index.html")))
                return fromRepo;
            throw new DirectoryNotFoundException("Classic wwwroot not found.");
        }
    }

    public SpoilerCoverCaptionUiTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultUiFix_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _provider = new ArtVaultCollectionDataRootProvider(Path.Combine(_root, "ArtVault Data"));
        _provider.EnsureDirectories();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* ignore */ }
        return Task.CompletedTask;
    }

    private static string ReadClassic(string relative) =>
        File.ReadAllText(Path.Combine(ClassicRoot, relative));

    [Fact]
    public void Spoiler_overlay_has_eyeoff_no_visible_text()
    {
        var spoilerJs = ReadClassic(Path.Combine("js", "spoiler.js"));
        Assert.Contains("spoiler-reveal-btn", spoilerJs);
        Assert.Contains("spoiler-eyeoff", spoilerJs);
        Assert.DoesNotContain("spoiler-overlay-text", spoilerJs);
        Assert.DoesNotContain("spoiler.open", spoilerJs);
        Assert.Contains("spoiler.reveal", spoilerJs);

        var css = ReadClassic(Path.Combine("css", "artvault.css"));
        Assert.Contains("--spoiler-blur:clamp(32px,4vw,56px)", css);
        Assert.Contains("--spoiler-bright:.47", css);
        Assert.Contains("--spoiler-sat:.52", css);
        Assert.Contains("--spoiler-scrim:.22", css);
        Assert.Contains("--spoiler-dur:290ms", css);
        Assert.Contains("cubic-bezier(.22,.8,.25,1)", css);
        Assert.Contains("min-width:44px", css);
        Assert.Contains("min-height:44px", css);
        Assert.Contains("body.reveal-spoilers", css);
        Assert.Contains("spoiler-revealed", css);
        Assert.Contains("spoilerEyePulse", css);
        Assert.Contains("reduced-motion", css);
    }

    [Fact]
    public void Spoiler_local_reveal_does_not_set_global_flag()
    {
        var app = ReadClassic(Path.Combine("js", "app.js"));
        var idx = app.IndexOf("function revealSpoilerLocal", StringComparison.Ordinal);
        Assert.True(idx >= 0);
        var slice = app.Substring(idx, Math.Min(320, app.Length - idx));
        Assert.Contains("spoiler-revealed", slice);
        Assert.DoesNotContain("S.revealSpoilers", slice);

        Assert.Contains("function setRevealSpoilers", app);
        Assert.Contains("pulseSpoilerToggle", app);
        Assert.Contains("refreshSpoilerMediaSrc", app);
        Assert.Contains("never load animated full", app);
    }

    [Fact]
    public void Cover_wrap_fills_card_absolutely()
    {
        var css = ReadClassic(Path.Combine("css", "artvault.css"));
        Assert.Contains(".chcover-wrap{", css);
        Assert.Contains("position:absolute;inset:0", css);
        Assert.DoesNotContain(".chcover-wrap{position:relative;overflow:hidden;}", css);
    }

    [Fact]
    public void Caption_resolver_centralized_in_art_caption_js()
    {
        var js = ReadClassic(Path.Combine("js", "art-caption.js"));
        Assert.Contains("resolveArtCaption", js);
        Assert.Contains("ArtVaultCaptions", js);
        Assert.Contains(" × ", js);
        Assert.Contains(" · ", js);
        Assert.Contains("mode: 'character'", js);
        Assert.Contains("mode: 'game'", js);
        Assert.Contains("mode: 'standalone'", js);
        Assert.DoesNotContain("art.title =", js);

        var index = ReadClassic("index.html");
        Assert.Contains("art-caption.js", index);
        var app = ReadClassic(Path.Combine("js", "app.js"));
        Assert.Contains("ArtVaultCaptions", app);
        Assert.Contains("captionHtml", app);
    }

    [Fact]
    public async Task Cover_thumb_http_200_webp_for_explicit_cover()
    {
        await using var session = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic);
        await session.Games.UpsertAsync(new Game
        {
            Id = "genshin",
            Name = "Genshin Impact",
            Color = "#c8a96e",
            Sort = 0
        });
        var charId = await session.Characters.InsertAsync(new Character
        {
            GameId = "genshin",
            Name = "Розария",
            CoverArtId = null,
            Sort = 0
        });

        var artId = await session.Arts.InsertAsync(new Art
        {
            Title = "download.jpg",
            GameId = "genshin",
            CharacterId = charId,
            AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            MediaExt = "png"
        });
        var saved = await ClassicMediaPipeline.SaveArtImagesAsync(session.Paths, artId, TinyPng(64, 96));
        var art = await session.Arts.GetAsync(artId);
        art!.OriginalRelativePath = saved.OriginalRelativePath;
        art.ContentSha256 = saved.ContentSha256;
        art.MediaExt = saved.MediaExt;
        art.Width = saved.Width;
        art.Height = saved.Height;
        art.Aspect = saved.Aspect;
        await session.Arts.UpdateAsync(art);

        var ch = await session.Characters.GetAsync(charId);
        ch!.CoverArtId = artId;
        await session.Characters.UpdateAsync(ch);

        var coverPath = Path.Combine(session.Paths.CoversDir, $"{artId}.cover.webp");
        if (File.Exists(coverPath)) File.Delete(coverPath);

        var mgr = new ProfileManager(_provider);
        await mgr.OpenAsync(ProfileIds.Classic);
        var active = new ActiveProfileContext(mgr.Current!, ProfileIds.ArtVaultProfiles, "artvault", _provider);
        await using var host = await InternalWebHost.StartAsync(active, ClassicRoot);
        using var client = new HttpClient { BaseAddress = host.BaseAddress };
        _ = await client.GetAsync("/");

        var resp = await client.GetAsync($"/api/arts/{artId}/cover-thumb?pv=1");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("image/webp", resp.Content.Headers.ContentType?.MediaType);
        var bytes = await resp.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.Length > 32);
        using var decoded = SKBitmap.Decode(bytes);
        Assert.NotNull(decoded);
        Assert.True(decoded!.Width > 0 && decoded.Height > 0);
    }

    [Fact]
    public async Task Cover_thumb_rebuilds_when_only_original_exists()
    {
        await using var session = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16);
        var artId = await session.Arts.InsertAsync(new Art
        {
            Title = "only-orig",
            AddedAtUnixMs = 1,
            MediaExt = "png"
        });
        var saved = await ClassicMediaPipeline.SaveArtImagesAsync(session.Paths, artId, TinyPng(48, 72));
        var art = await session.Arts.GetAsync(artId);
        art!.OriginalRelativePath = saved.OriginalRelativePath;
        art.ContentSha256 = saved.ContentSha256;
        await session.Arts.UpdateAsync(art);

        File.Delete(Path.Combine(session.Paths.CoversDir, $"{artId}.cover.webp"));
        File.Delete(Path.Combine(session.Paths.ThumbnailsDir, $"{artId}.webp"));
        Assert.True(File.Exists(session.Paths.ResolveUnderProfile(saved.OriginalRelativePath)));

        Assert.True(ClassicMediaPipeline.EnsureCover(session.Paths, artId, saved.OriginalRelativePath));
        Assert.True(File.Exists(Path.Combine(session.Paths.CoversDir, $"{artId}.cover.webp")));
        Assert.True(File.Exists(Path.Combine(session.Paths.ThumbnailsDir, $"{artId}.webp")));
    }

    [Fact]
    public async Task Cover_files_isolated_across_classic_16_18()
    {
        async Task Seed(string profileId, byte r, byte g, byte b)
        {
            await using var s = await ProfileSession.OpenAsync(_provider, profileId);
            var artId = await s.Arts.InsertAsync(new Art { Title = "x", AddedAtUnixMs = 1, MediaExt = "png" });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(s.Paths, artId, TinyPng(40, 60, r, g, b));
            var art = await s.Arts.GetAsync(artId);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            await s.Arts.UpdateAsync(art);
        }

        await Seed(ProfileIds.Classic, 0x10, 0x20, 0x30);
        await Seed(ProfileIds.Mode16, 0xA0, 0xB0, 0xC0);
        await Seed(ProfileIds.Mode18, 0x40, 0x50, 0x60);

        var classicRoot = _provider.GetProfileRoot(ProfileIds.Classic);
        var m16Root = _provider.GetProfileRoot(ProfileIds.Mode16);
        var m18Root = _provider.GetProfileRoot(ProfileIds.Mode18);
        Assert.Contains($"{Path.DirectorySeparatorChar}Classic", classicRoot);
        Assert.Contains($"{Path.DirectorySeparatorChar}16", m16Root);
        Assert.Contains($"{Path.DirectorySeparatorChar}18", m18Root);
        Assert.NotEqual(classicRoot, m16Root);
        Assert.True(Directory.Exists(Path.Combine(classicRoot, "media", "covers")));
        Assert.True(Directory.Exists(Path.Combine(m16Root, "media", "covers")));
        Assert.True(Directory.Exists(Path.Combine(m18Root, "media", "covers")));
    }

    [Fact]
    public void Bulk_delete_and_delete_all_guard_are_wired()
    {
        var appJs = ReadClassic("js/app.js");
        var utilJs = ReadClassic("js/util.js");
        var i18n = ReadClassic("js/i18n.js");
        var css = ReadClassic("css/artvault.css");
        Assert.Contains("deleteSelectedArts", appJs, StringComparison.Ordinal);
        Assert.Contains("onclick=\"deleteSelectedArts()\"", appJs, StringComparison.Ordinal);
        Assert.Contains("confirmPhrase", utilJs, StringComparison.Ordinal);
        Assert.Contains("confirm.deleteAll.phrase", i18n, StringComparison.Ordinal);
        Assert.Contains("'bulk.delete'", i18n, StringComparison.Ordinal);
        Assert.Contains("confirm.deleteSelected.title", i18n, StringComparison.Ordinal);
        // Two-step delete-all: first continue, then typed phrase.
        Assert.Contains("confirm.deleteAll.confirmTitle", appJs, StringComparison.Ordinal);
        Assert.Contains("confirmPhrase:phrase", appJs.Replace(" ", ""), StringComparison.Ordinal);
        // Character/folder delete must remain reachable (incl. leftover «Совместные»).
        Assert.Contains("async function delChar", appJs, StringComparison.Ordinal);
        Assert.Contains("async function delCat", appJs, StringComparison.Ordinal);
        Assert.Contains("onclick=\"delChar(${S.charId})\"", appJs, StringComparison.Ordinal);
        Assert.Contains("onclick=\"delCat(${S.catId})\"", appJs, StringComparison.Ordinal);
        Assert.DoesNotContain("isDefaultChar", appJs, StringComparison.Ordinal);
        Assert.Contains("pointer-events:none; /* let .chacts receive clicks", css, StringComparison.Ordinal);
        // confirm OK must not go through cm('mconfirm') — that path force-cancels.
        Assert.Contains("Must resolve before removing", utilJs, StringComparison.Ordinal);
        Assert.DoesNotContain("cm('mconfirm');\n  window._confirmDlgPhrase", utilJs.Replace("\r\n", "\n"), StringComparison.Ordinal);
        // Message HTML must escape user text; Escape dismisses confirm.
        Assert.Contains(".split('\\n').map(escHtml)", utilJs.Replace(" ", ""), StringComparison.Ordinal);
        Assert.Contains("e.key !== 'Escape'", utilJs, StringComparison.Ordinal);
        Assert.Contains("confirmDlgClose(false)", utilJs, StringComparison.Ordinal);
        // Module graph is cache-busted with the same asset version as index.html.
        var mainJs = ReadClassic("js/main.js");
        var indexHtml = ReadClassic("index.html");
        Assert.Contains("?v=1.1.0-fix7", mainJs, StringComparison.Ordinal);
        Assert.Contains("?v=1.1.0-fix7", indexHtml, StringComparison.Ordinal);
        Assert.Contains("M15 5L8 12l7 7", indexHtml, StringComparison.Ordinal);
        Assert.Contains("M9 5l7 7-7 7", indexHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("вЂ№", indexHtml, StringComparison.Ordinal);
    }

    [Fact]
    public void Gallery_mounts_visible_cards_and_removes_cards_outside_the_window()
    {
        var appJs = ReadClassic("js/app.js");
        var css = ReadClassic("css/artvault.css");
        Assert.Contains("agrid-main", appJs);
        Assert.Contains("const indices=galleryRange(layout", appJs);
        Assert.Contains("observer.unobserve(card);", appJs);
        Assert.Contains("cards.delete(index);", appJs);
        Assert.Contains("lbList=currentArtList.map(art=>art.id)", appJs);
        Assert.Contains("uniqueArtsById", appJs);
        Assert.Contains(".agrid{", css.Replace(" ", ""), StringComparison.Ordinal);
        Assert.Contains("--art-columns:", css, StringComparison.Ordinal);
        Assert.DoesNotContain("GRID_CARD_ASPECT", appJs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Art_title_unchanged_after_cover_pipeline()
    {
        await using var session = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic);
        const string originalTitle = "download.jpg";
        var artId = await session.Arts.InsertAsync(new Art
        {
            Title = originalTitle,
            AddedAtUnixMs = 1,
            MediaExt = "png"
        });
        var saved = await ClassicMediaPipeline.SaveArtImagesAsync(session.Paths, artId, TinyPng());
        var art = await session.Arts.GetAsync(artId);
        art!.OriginalRelativePath = saved.OriginalRelativePath;
        art.ContentSha256 = saved.ContentSha256;
        await session.Arts.UpdateAsync(art);
        _ = ClassicMediaPipeline.EnsureCover(session.Paths, artId, saved.OriginalRelativePath);
        var again = await session.Arts.GetAsync(artId);
        Assert.Equal(originalTitle, again!.Title);
    }

    private static byte[] TinyPng(int w = 12, int h = 18, byte r = 0x40, byte g = 0x60, byte b = 0x90)
    {
        using var bmp = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(new SKColor(r, g, b));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }
}
