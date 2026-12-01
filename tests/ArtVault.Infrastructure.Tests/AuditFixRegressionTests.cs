using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Host;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using ArtVault.LegacyApiCompatibility;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

/// <summary>Regression coverage for the Aug 2026 audit (PageSize clamp, migrate, joint/folder delete).</summary>
public sealed class AuditFixRegressionTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly FixedAppDataRootProvider _roots;

    private static string WebRoot
    {
        get
        {
            var fromRepo = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic"));
            if (File.Exists(Path.Combine(fromRepo, "index.html")))
                return fromRepo;
            var near = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (File.Exists(Path.Combine(near, "index.html")))
                return near;
            throw new DirectoryNotFoundException("Classic wwwroot not found.");
        }
    }

    public AuditFixRegressionTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultAuditFix", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _roots = new FixedAppDataRootProvider(Path.Combine(_root, "ArtVault"));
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

    private static byte[] TestPng(SKColor? color = null)
    {
        using var bitmap = new SKBitmap(24, 30);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color ?? SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public async Task LoadAllArtEntities_pages_past_query_page_size_clamp()
    {
        await using var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic);
        await classic.Games.UpsertAsync(new Game { Id = "G", Name = "Game", Sort = 1 });
        var charId = await classic.Characters.InsertAsync(new Character { GameId = "G", Name = "Hero", Sort = 1 });
        const int n = 520;
        for (var i = 0; i < n; i++)
        {
            await classic.Arts.InsertAsync(new Art
            {
                Title = $"a{i}",
                GameId = "G",
                CharacterId = charId,
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + i,
                MediaExt = "png"
            });
        }

        var clamped = await classic.Arts.QueryAsync(new ArtQuery
        {
            CharacterId = charId,
            Page = 1,
            PageSize = 50_000,
            IncludeHiddenTagged = true
        });
        Assert.Equal(500, clamped.Items.Count);
        Assert.Equal(n, clamped.TotalCount);

        var all = await ClassicDtoMapper.LoadAllArtEntitiesAsync(classic, new ArtQuery
        {
            CharacterId = charId,
            IncludeHiddenTagged = true
        });
        Assert.Equal(n, all.Count);
    }

    [Fact]
    public async Task DeleteSource_refuses_when_target_media_missing()
    {
        long sourceArtId;
        long targetArtId;
        string targetRel = "";

        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            await classic.Games.UpsertAsync(new Game { Id = "GI", Name = "Genshin", Sort = 1 });
            sourceArtId = await classic.Arts.InsertAsync(new Art
            {
                Title = "Src",
                GameId = "GI",
                AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                MediaExt = "webp"
            });
            var saved = await ClassicMediaPipeline.SaveArtImagesAsync(classic.Paths, sourceArtId, TestPng());
            var art = await classic.Arts.GetAsync(sourceArtId);
            art!.OriginalRelativePath = saved.OriginalRelativePath;
            art.ContentSha256 = saved.ContentSha256;
            art.MediaExt = saved.MediaExt;
            await classic.Arts.UpdateAsync(art);

            var copied = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false);
            Assert.Equal(1, copied.Transferred);
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16))
        {
            var page = await mode16.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true });
            var target = Assert.Single(page.Items);
            targetArtId = target.Id;
            targetRel = target.OriginalRelativePath!;
            File.Delete(mode16.Paths.ResolveUnderProfile(targetRel));
        }

        await using (var classic = await ProfileSession.OpenAsync(_roots, ProfileIds.Classic))
        {
            var result = await CrossProfileArtMigrator.TransferAsync(
                classic, _roots, ProfileIds.Mode16, new[] { sourceArtId }, move: false,
                duplicateActions: new Dictionary<long, CrossProfileArtMigrator.DuplicatePolicy>
                {
                    [sourceArtId] = CrossProfileArtMigrator.DuplicatePolicy.DeleteSource
                });
            Assert.Equal(1, result.Failed);
            Assert.Equal(0, result.DeletedFromSource);
            Assert.NotNull(await classic.Arts.GetAsync(sourceArtId));
        }

        await using (var mode16 = await ProfileSession.OpenAsync(_roots, ProfileIds.Mode16))
        {
            Assert.NotNull(await mode16.Arts.GetAsync(targetArtId));
        }
    }

    [Fact]
    public async Task Http_migrate_defaults_to_copy_and_joint_folder_deletes_work()
    {
        var mgr = new ProfileManager(_roots);
        var session = await mgr.OpenAsync(ProfileIds.Classic);
        var active = new ActiveProfileContext(
            session,
            ProfileIds.ArtVaultProfiles.ToArray(),
            "artvault",
            _roots);
        await using var host = await InternalWebHost.StartAsync(active, WebRoot);
        using var handler = new HttpClientHandler { UseCookies = true };
        using var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
        _ = await client.GetAsync("/");

        await client.PutAsync("/api/games/WOW",
            new StringContent("""{"id":"WOW","name":"WoW","color":"#1","sort":1}""", Encoding.UTF8, "application/json"));

        var jointResp = await client.PostAsync("/api/chars",
            new StringContent($$"""{"gameId":"WOW","name":"{{Character.DefaultJointName}}","sort":0}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, jointResp.StatusCode);
        using var jointDoc = JsonDocument.Parse(await jointResp.Content.ReadAsStringAsync());
        var jointId = jointDoc.RootElement.GetProperty("id").GetInt64();

        var catResp = await client.PostAsync("/api/cats",
            new StringContent("""{"name":"Refs"}""", Encoding.UTF8, "application/json"));
        using var catDoc = JsonDocument.Parse(await catResp.Content.ReadAsStringAsync());
        var catId = catDoc.RootElement.GetProperty("id").GetInt64();

        long artId;
        using (var form = new MultipartFormDataContent())
        {
            form.Add(new StringContent($$"""{"title":"JointArt","gameId":"WOW","charId":{{jointId}},"cats":[{{catId}}]}"""), "meta");
            var img = new ByteArrayContent(TestPng());
            img.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(img, "image", "a.png");
            var created = await client.PostAsync("/api/arts", form);
            Assert.Equal(HttpStatusCode.OK, created.StatusCode);
            using var artDoc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            artId = artDoc.RootElement.GetProperty("id").GetInt64();
        }

        // Folder delete with junctions: art remains, folder gone.
        var delCat = await client.DeleteAsync($"/api/cats/{catId}");
        Assert.Equal(HttpStatusCode.OK, delCat.StatusCode);
        var artsAfterCat = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
        Assert.Contains($"\"id\":{artId}", artsAfterCat, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"cats\":[{catId}]", artsAfterCat.Replace(" ", ""), StringComparison.Ordinal);

        // Migrate preview + migrate without move → copy (source kept).
        var preview = await client.PostAsync("/api/arts/migrate/preview",
            new StringContent($$"""{"ids":[{{artId}}],"targetProfileId":"{{ProfileIds.Mode16}}"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);

        var migrate = await client.PostAsync("/api/arts/migrate",
            new StringContent($$"""{"ids":[{{artId}}],"targetProfileId":"{{ProfileIds.Mode16}}"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.OK, migrate.StatusCode);
        using var migDoc = JsonDocument.Parse(await migrate.Content.ReadAsStringAsync());
        Assert.False(migDoc.RootElement.GetProperty("moved").GetBoolean());
        Assert.Equal(1, migDoc.RootElement.GetProperty("transferred").GetInt32());
        var artsAfterMigrate = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
        Assert.Contains($"\"id\":{artId}", artsAfterMigrate, StringComparison.Ordinal);

        var thumb = Path.Combine(session.Paths.ThumbnailsDir, $"{artId}.webp");
        Assert.True(File.Exists(thumb));

        // Joint character cascade delete.
        var delJoint = await client.DeleteAsync($"/api/chars/{jointId}");
        Assert.Equal(HttpStatusCode.OK, delJoint.StatusCode);
        Assert.True(File.Exists(thumb));
        var artsAfterJoint = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
        Assert.DoesNotContain($"\"id\":{artId}", artsAfterJoint, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/trash/{artId}/thumb")).StatusCode);

        await mgr.CloseAsync();
    }
}
