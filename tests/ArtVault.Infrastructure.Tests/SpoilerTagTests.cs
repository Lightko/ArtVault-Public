using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class SpoilerTagTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly ArtVaultCollectionDataRootProvider _provider;

    public SpoilerTagTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultSpoiler", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _provider = new ArtVaultCollectionDataRootProvider(_root);
        _provider.EnsureDirectories();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* ignore */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Spoiler_system_tag_created_once_and_stable_across_reopen()
    {
        string name1;
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var spoiler = Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler);
            Assert.Equal(SystemTags.SpoilerKey, spoiler.SystemKey);
            Assert.Equal(SystemTags.SpoilerDisplayName, spoiler.Name);
            name1 = spoiler.Name;
        }

        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var spoiler = Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler);
            Assert.Equal(name1, spoiler.Name);
        }
    }

    [Fact]
    public async Task Profiles_have_independent_spoiler_tag_instances()
    {
        await using var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic);
        await using var mode16 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16);
        await using var mode18 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode18);

        var c = Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler);
        var m16 = Assert.Single(await mode16.Tags.ListMetaAsync(), m => m.IsSpoiler);
        var m18 = Assert.Single(await mode18.Tags.ListMetaAsync(), m => m.IsSpoiler);
        Assert.Equal(SystemTags.SpoilerKey, c.SystemKey);
        Assert.Equal(SystemTags.SpoilerKey, m16.SystemKey);
        Assert.Equal(SystemTags.SpoilerKey, m18.SystemKey);
        Assert.NotEqual(classic.Paths.DatabasePath, mode16.Paths.DatabasePath);
        Assert.NotEqual(classic.Paths.DatabasePath, mode18.Paths.DatabasePath);
    }

    [Fact]
    public async Task Assign_and_clear_spoiler_persists_after_reopen()
    {
        long artId;
        string spoilerName;
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            spoilerName = Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler).Name;
            artId = await classic.Arts.InsertAsync(new Art
            {
                Title = "Blur me",
                Tags = new[] { spoilerName },
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "png"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, artId, TinyPng());
            var art = await classic.Arts.GetAsync(artId);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            art.MediaExt = saved.MediaExt;
            await classic.Arts.UpdateAsync(art);
        }

        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var art = await classic.Arts.GetAsync(artId);
            Assert.Contains(spoilerName, art!.Tags, StringComparer.OrdinalIgnoreCase);
            art.Tags = Array.Empty<string>();
            await classic.Arts.UpdateAsync(art);
        }

        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var art = await classic.Arts.GetAsync(artId);
            Assert.DoesNotContain(spoilerName, art!.Tags, StringComparer.OrdinalIgnoreCase);
            Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler);
        }
    }

    [Fact]
    public async Task Copy_and_move_preserve_spoiler_system_key()
    {
        long classicArtId;
        await using (var classic = await ProfileSession.OpenAsync(_provider, ProfileIds.Classic))
        {
            var spoiler = Assert.Single(await classic.Tags.ListMetaAsync(), m => m.IsSpoiler).Name;
            classicArtId = await classic.Arts.InsertAsync(new Art
            {
                Title = "Secret",
                Tags = new[] { spoiler },
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "png"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, classicArtId, TinyPng());
            var art = await classic.Arts.GetAsync(classicArtId);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            art.MediaExt = saved.MediaExt;
            await classic.Arts.UpdateAsync(art);

            var copied = await CrossProfileArtMigrator.TransferAsync(
                classic, _provider, ProfileIds.Mode16, new[] { classicArtId }, move: false);
            Assert.Equal(1, copied.Transferred);
        }

        long mode16Id;
        await using (var mode16 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true });
            var art = Assert.Single(page.Items);
            mode16Id = art.Id;
            var spoiler = Assert.Single(await mode16.Tags.ListMetaAsync(), m => m.IsSpoiler);
            Assert.Contains(spoiler.Name, art.Tags, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(SystemTags.SpoilerKey, spoiler.SystemKey);

            var moved = await CrossProfileArtMigrator.TransferAsync(
                mode16, _provider, ProfileIds.Mode18, new[] { mode16Id }, move: true);
            Assert.Equal(1, moved.Transferred);
        }

        await using var mode18 = await ProfileSession.OpenAsync(_provider, ProfileIds.Mode18);
        var target = Assert.Single((await mode18.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true })).Items);
        var targetSpoiler = Assert.Single(await mode18.Tags.ListMetaAsync(), m => m.IsSpoiler);
        Assert.Contains(targetSpoiler.Name, target.Tags, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ordinary_spoiler_named_tag_without_system_key_is_not_system()
    {
        var ordinary = new TagMeta { Name = SystemTags.SpoilerDisplayName, SystemKey = null };
        Assert.False(ordinary.IsSpoiler);
        Assert.False(ordinary.IsSystem);
        var system = new TagMeta { Name = "Anything", SystemKey = SystemTags.SpoilerKey };
        Assert.True(system.IsSpoiler);
    }

    [Fact]
    public void Spoiler_helper_script_matches_by_system_key()
    {
        var js = File.ReadAllText(FindWeb("js/spoiler.js"));
        Assert.Contains("systemKey === SPOILER_KEY", js, StringComparison.Ordinal);
        Assert.Contains("aitem-spoiler", js, StringComparison.Ordinal);
        Assert.DoesNotContain("tag.Name ==", js, StringComparison.Ordinal);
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
        using var bitmap = new SKBitmap(8, 10);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.DarkRed);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
