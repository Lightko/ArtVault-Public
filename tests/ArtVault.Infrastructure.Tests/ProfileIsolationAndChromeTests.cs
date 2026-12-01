using ArtVault.Application.Paths;
using ArtVault.Desktop;
using ArtVault.Desktop.Storage;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class ProfileIsolationAndChromeTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly ArtVaultCollectionDataRootProvider _provider;

    public ProfileIsolationAndChromeTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultIso", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _provider = new ArtVaultCollectionDataRootProvider(_root);
        _provider.EnsureDirectories();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch { /* best effort */ }
        return Task.CompletedTask;
    }

    [Fact]
    public void Desktop_chrome_min_size_covers_required_toolbar()
    {
        Assert.Equal(1180, DesktopChromeMetrics.MinWindowWidthDip);
        Assert.Equal(700, DesktopChromeMetrics.MinWindowHeightDip);
        Assert.True(DesktopChromeMetrics.MinWindowWidthDip >= 1100);
        Assert.Equal(6, DesktopChromeMetrics.ResizeBorderDip);
        Assert.Equal(1168, DesktopChromeMetrics.MinWebViewWidthDip);
        Assert.Equal(1168, DesktopChromeMetrics.CompactTopbarBreakpointCssPx);
    }

    [Fact]
    public void Collection_profiles_resolve_distinct_db_and_media_roots()
    {
        var classic = ProfilePaths.For(_provider, ProfileIds.Classic);
        var mode16 = ProfilePaths.For(_provider, ProfileIds.Mode16);
        var mode18 = ProfilePaths.For(_provider, ProfileIds.Mode18);

        Assert.Contains($"{Path.DirectorySeparatorChar}Profiles{Path.DirectorySeparatorChar}Classic", classic.ProfileRoot);
        Assert.Contains($"{Path.DirectorySeparatorChar}Profiles{Path.DirectorySeparatorChar}16", mode16.ProfileRoot);
        Assert.Contains($"{Path.DirectorySeparatorChar}Profiles{Path.DirectorySeparatorChar}18", mode18.ProfileRoot);

        Assert.NotEqual(classic.DatabasePath, mode16.DatabasePath);
        Assert.NotEqual(classic.DatabasePath, mode18.DatabasePath);
        Assert.NotEqual(mode16.DatabasePath, mode18.DatabasePath);
        Assert.NotEqual(classic.OriginalsDir, mode16.OriginalsDir);
        Assert.NotEqual(classic.OriginalsDir, mode18.OriginalsDir);
        Assert.NotEqual(mode16.OriginalsDir, mode18.OriginalsDir);
    }

    [Fact]
    public void Storage_snapshot_lists_per_profile_paths_and_backups()
    {
        var snap = DataLocationInfo.Capture(_provider, DataLayoutMode.CollectionData, _root);
        Assert.Equal(3, snap.ProfilePaths.Count);
        Assert.Contains(snap.ProfilePaths, p => p.Label == "Classic" && p.DatabasePath.Contains("Classic"));
        Assert.Contains(snap.ProfilePaths, p => p.Label == "16+" && p.DatabasePath.Contains($"{Path.DirectorySeparatorChar}16{Path.DirectorySeparatorChar}"));
        Assert.Contains(snap.ProfilePaths, p => p.Label == "18+" && p.DatabasePath.Contains($"{Path.DirectorySeparatorChar}18{Path.DirectorySeparatorChar}"));
        Assert.Equal(_provider.BackupsDir, snap.BackupHintPath);
    }

    [Fact]
    public void Storage_accents_follow_profile_theme_tokens_not_fixed_gold()
    {
        var classic = StorageSettingsWindow.AccentFor(AppKind.ArtVault, "classic");
        var mode16 = StorageSettingsWindow.AccentFor(AppKind.ArtVault, "mode16");
        var mode18 = StorageSettingsWindow.AccentFor(AppKind.ArtVault, "mode18");
        var unknownHintFallsBackToClassic = StorageSettingsWindow.AccentFor(AppKind.ArtVault, "unknown");

        Assert.Equal(System.Windows.Media.Color.FromRgb(0xC8, 0xA9, 0x6E), classic);
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xD1, 0x84, 0x5B), mode16);
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xC8, 0x62, 0x7A), mode18);
        Assert.Equal(classic, unknownHintFallsBackToClassic);
        Assert.NotEqual(mode18, classic);
        Assert.NotEqual(mode16, classic);
    }

    [Fact]
    public void Hybrid_css_keeps_required_chrome_and_themed_storage()
    {
        var hybrid = File.ReadAllText(FindWeb("css/hybrid-desktop.css"));
        var artvault = File.ReadAllText(FindWeb("css/artvault.css"));
        var hybridCompact = hybrid.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        Assert.DoesNotContain("#topbar-nav{display:none}", hybridCompact);
        Assert.Contains("grid-template-columns:", hybrid, StringComparison.Ordinal);
        Assert.Contains("minmax(100px, 1fr)", hybrid, StringComparison.Ordinal);
        Assert.Contains("position: static", hybrid, StringComparison.Ordinal);
        Assert.DoesNotContain("min-width: 1160px", hybrid, StringComparison.Ordinal);
        Assert.Contains("@media (max-width: 1168px)", hybrid, StringComparison.Ordinal);
        Assert.Contains("topbar-compact", hybrid, StringComparison.Ordinal);
        Assert.Contains("border-color:var(--accent)", artvault.Replace(" ", "", StringComparison.Ordinal));
        Assert.DoesNotContain("#c9a24a", artvault, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("transition: border-color var(--tr) !important", hybrid, StringComparison.Ordinal);
        Assert.Contains("#settings-btn", artvault, StringComparison.Ordinal);
        Assert.DoesNotContain("#storage-btn{", artvault.Replace(" ", ""), StringComparison.Ordinal);
        Assert.DoesNotContain("#back-btn", hybrid, StringComparison.Ordinal);
        Assert.Contains("ico-settings-cog", hybrid, StringComparison.Ordinal);
        Assert.Contains("bc-back", artvault, StringComparison.Ordinal);
        Assert.Contains("ico-spoiler-eye", artvault, StringComparison.Ordinal);
        Assert.Contains("ico-art-stack", artvault, StringComparison.Ordinal);
        Assert.Contains("reduced-motion", artvault, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Profiles_stay_isolated_unless_explicit_copy_or_move()
    {
        long classicArtId;
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            await classic.Games.UpsertAsync(new Game { Id = "ISO-C", Name = "Classic Only", Sort = 1 });
            var charId = await classic.Characters.InsertAsync(new Character { GameId = "ISO-C", Name = "Classic Hero", Sort = 1 });
            await classic.Folders.InsertAsync("Classic Cat");
            classicArtId = await classic.Arts.InsertAsync(new Art
            {
                Title = "Classic Art",
                GameId = "ISO-C",
                CharacterId = charId,
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "png"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, classicArtId, TinyPng());
            var art = await classic.Arts.GetAsync(classicArtId);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            art.MediaExt = saved.MediaExt;
            art.Width = saved.Width;
            art.Height = saved.Height;
            art.Aspect = saved.Aspect;
            await classic.Arts.UpdateAsync(art);
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16))
        {
            Assert.Empty(await mode16.Games.ListAsync());
            Assert.Empty(await mode16.Characters.ListAsync());
            Assert.Empty(await mode16.Folders.ListAsync());
            Assert.Equal(0, (await mode16.Arts.GetCountsAsync()).Arts);
        }

        await using (var mode18 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode18))
        {
            Assert.Empty(await mode18.Games.ListAsync());
            Assert.Equal(0, (await mode18.Arts.GetCountsAsync()).Arts);
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16))
        {
            await mode16.Games.UpsertAsync(new Game { Id = "ISO-16", Name = "Sixteen Only", Sort = 1 });
            await mode16.Characters.InsertAsync(new Character { GameId = "ISO-16", Name = "Sixteen Hero", Sort = 1 });
        }

        // Re-open providers/sessions — Classic must still be unchanged by Mode16 writes.
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            Assert.Contains(await classic.Games.ListAsync(), g => g.Id == "ISO-C");
            Assert.DoesNotContain(await classic.Games.ListAsync(), g => g.Id == "ISO-16");
            Assert.Equal(1, (await classic.Arts.GetCountsAsync()).Arts);
        }

        await using (var mode18 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode18))
        {
            Assert.Empty(await mode18.Games.ListAsync());
            Assert.Equal(0, (await mode18.Arts.GetCountsAsync()).Arts);
        }

        // Explicit copy Classic → 16+, then move that copy 16+ → 18+.
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var copied = await CrossProfileArtMigrator.TransferAsync(
                classic, _provider, ProfileIds.Mode16, new[] { classicArtId }, move: false);
            Assert.Equal(1, copied.Transferred);
            Assert.NotNull(await classic.Arts.GetAsync(classicArtId));
        }

        long mode16ArtId;
        await using (var mode16 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 20, IncludeHiddenTagged = true });
            var art = Assert.Single(page.Items, a => a.Title == "Classic Art");
            mode16ArtId = art.Id;
            var moved = await CrossProfileArtMigrator.TransferAsync(
                mode16, _provider, ProfileIds.Mode18, new[] { mode16ArtId }, move: true);
            Assert.Equal(1, moved.Transferred);
            Assert.Null(await mode16.Arts.GetAsync(mode16ArtId));
        }

        await using (var mode18 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode18))
        {
            var page = await mode18.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 20, IncludeHiddenTagged = true });
            Assert.Contains(page.Items, a => a.Title == "Classic Art");
        }

        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            Assert.NotNull(await classic.Arts.GetAsync(classicArtId));
        }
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

    private static byte[] TinyPng()
    {
        using var bitmap = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Orange);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
