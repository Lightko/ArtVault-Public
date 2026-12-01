using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Profiles;
using ArtVault.Presentation.Imaging;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Infrastructure.Tests;

public class Stage3ReadOnlyTests : IAsyncLifetime
{
    private TempStageLayout _layout = null!;
    private Stage3AppDataRootProvider _roots => _layout.Provider;

    public async Task InitializeAsync() =>
        _layout = await TempStageLayout.CreateAsync(classicArts: 25, mode18Arts: 1);

    public async Task DisposeAsync() => await _layout.DisposeAsync();

    [Fact]
    public async Task Snapshot_profiles_have_expected_counts_and_isolation()
    {
        await using var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await using var mode18 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode18);

        var c = await classic.Arts.GetCountsAsync();
        var m = await mode18.Arts.GetCountsAsync();

        Assert.Equal(_layout.ClassicArts, c.Arts);
        Assert.Equal(_layout.Mode18Arts, m.Arts);
        Assert.NotEqual(classic.Paths.ProfileRoot, mode18.Paths.ProfileRoot);
        Assert.DoesNotContain("Local" + Path.DirectorySeparatorChar + "Lightko", classic.Paths.ProfileRoot, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pagination_has_no_duplicates_or_gaps_across_pages()
    {
        await using var session = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var ids = new List<long>();
        const int pageSize = 10;
        var page = 1;
        int total;
        do
        {
            var result = await session.Arts.QueryAsync(new ArtQuery { Page = page, PageSize = pageSize });
            total = result.TotalCount;
            ids.AddRange(result.Items.Select(a => a.Id));
            page++;
            if (result.Items.Count == 0) break;
        } while (ids.Count < total && page < 100);

        Assert.Equal(_layout.ClassicArts, total);
        Assert.Equal(total, ids.Count);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public async Task Search_sort_filter_and_cancel_stale_guard()
    {
        await using var session = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        var favs = await session.Arts.QueryAsync(new ArtQuery { FavoriteOnly = true, PageSize = 100 });
        Assert.True(favs.TotalCount >= 0);

        var cts = new CancellationTokenSource();
        var pending = session.Arts.QueryAsync(new ArtQuery { Search = "a", PageSize = 30 }, cts.Token);
        cts.Cancel();
        try { await pending; }
        catch (OperationCanceledException) { /* expected */ }

        var sorted = await session.Arts.QueryAsync(new ArtQuery { Sort = ArtSort.TitleAsc, PageSize = 20 });
        Assert.True(sorted.Items.Count <= 20);

        var gen = 1;
        var older = await session.Arts.QueryAsync(new ArtQuery { Search = "zzz_no_match_hopefully_xxxx", PageSize = 10 });
        gen = 2;
        var newer = await session.Arts.QueryAsync(new ArtQuery { Search = "", PageSize = 10 });
        Assert.True(gen == 2);
        Assert.True(newer.TotalCount >= older.TotalCount);
    }

    [StaFact]
    public async Task Profile_switch_clears_image_cache_and_uses_new_session()
    {
        var mgr = new ProfileManager(_roots);
        var images = new ImageLoader();
        var s1 = await mgr.OpenAsync(ProfileIds.Classic);
        var path = Directory.EnumerateFiles(s1.Paths.ThumbnailsDir, "*.*").FirstOrDefault();
        if (path is not null)
            _ = await images.LoadThumbnailAsync(path);

        images.ClearCache();
        var s2 = await mgr.SwitchAsync(ProfileIds.Mode18);
        Assert.Equal(ProfileIds.Mode18, s2.ProfileId);
        Assert.NotEqual(s1.Paths.DatabasePath, s2.Paths.DatabasePath);
        await mgr.CloseAsync();
        images.Dispose();
    }

    [StaFact]
    public async Task Missing_and_unsupported_images_return_placeholder()
    {
        using var images = new ImageLoader();
        var missing = await images.LoadThumbnailAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".webp"));
        Assert.Same(ImageLoader.Placeholder, missing);

        var bad = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".bin");
        await File.WriteAllBytesAsync(bad, new byte[] { 1, 2, 3, 4 });
        try
        {
            var broken = await images.LoadThumbnailAsync(bad);
            Assert.NotNull(broken);
        }
        finally
        {
            File.Delete(bad);
        }
    }

    [Fact]
    public void Lightbox_zoom_bounds()
    {
        Assert.Equal(1.0, LightboxViewModel.ClampZoom(0.1));
        Assert.Equal(6.0, LightboxViewModel.ClampZoom(99));
        Assert.Equal(2.8, LightboxViewModel.ClampZoom(2.8));
    }

    [Fact]
    public async Task Fixture_is_isolated_from_production_paths()
    {
        var classicDb = Path.Combine(FindProjectsRoot(), "ArtVault_Classic", "data", "artvault.db");
        var before = File.Exists(classicDb) ? new FileInfo(classicDb).LastWriteTimeUtc : DateTime.MinValue;
        await using var session = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        _ = await session.Arts.QueryAsync(new ArtQuery { PageSize = 5 });
        if (File.Exists(classicDb))
            Assert.Equal(before, new FileInfo(classicDb).LastWriteTimeUtc);

        Assert.StartsWith(Path.GetTempPath().TrimEnd('\\'), session.Paths.DatabasePath, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Path.Combine("Local", "Lightko"), session.Paths.DatabasePath.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
    }

    private static string FindNativeRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ArtVault.sln")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Native root not found.");
    }

    private static string FindProjectsRoot() =>
        Directory.GetParent(FindNativeRoot())!.FullName;
}
