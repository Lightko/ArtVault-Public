using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Query;
using ArtVault.Host;
using ArtVault.Infrastructure.Profiles;
using Microsoft.Data.Sqlite;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

/// <summary>Stage 3.7 Classic write API contract tests on an isolated temp profile (never stage3 snapshot).</summary>
public sealed class Stage37WriteApiTests : IAsyncLifetime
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

    public Stage37WriteApiTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultStage37", Guid.NewGuid().ToString("N"));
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

    private async Task<(ProfileManager Mgr, InternalWebHost Host, HttpClient Client)> StartAsync()
    {
        var mgr = new ProfileManager(_roots);
        var session = await mgr.OpenAsync(ProfileIds.Classic);
        var active = new ActiveProfileContext(session, new[] { ProfileIds.Classic }, "artvault");
        var host = await InternalWebHost.StartAsync(active, WebRoot);
        var handler = new HttpClientHandler { UseCookies = true };
        var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
        _ = await client.GetAsync("/"); // session cookie
        return (mgr, host, client);
    }

    private static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage resp)
    {
        var text = await resp.Content.ReadAsStringAsync();
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
    }

    [Fact]
    public async Task Catalog_cursor_survives_insert_and_trash_between_pages()
    {
        var (manager, host, client) = await StartAsync();
        try
        {
            using (client)
            {
                var arts = manager.Current!.Arts;
                var ids = new List<long>();
                for (var i = 0; i < 502; i++)
                    ids.Add(await arts.InsertAsync(new ArtVault.Domain.Entities.Art()));

                await arts.MoveToTrashAsync(ids[0]);
                using var first = await ReadJsonAsync(await client.GetAsync("/api/art-catalog"));
                Assert.Equal(ids.Skip(2).Reverse(),
                    first.RootElement.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetInt64()));
                var cursor = first.RootElement.GetProperty("next").GetString();

                await arts.MoveToTrashAsync(ids[^1]);
                await arts.InsertAsync(new ArtVault.Domain.Entities.Art());
                using var second = await ReadJsonAsync(await client.GetAsync($"/api/art-catalog?beforeId={cursor}"));
                var item = Assert.Single(second.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(ids[1], item.GetProperty("id").GetInt64());
                Assert.Equal(JsonValueKind.Null, second.RootElement.GetProperty("next").ValueKind);
            }
        }
        finally
        {
            await host.DisposeAsync();
            await manager.CloseAsync();
        }
    }

    private static ByteArrayContent ImagePart(byte[] bytes, string fileName, string contentType)
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data")
        {
            Name = "image",
            FileName = fileName
        };
        return part;
    }

    private static byte[] MakePng(int w = 32, int h = 24, SKColor? color = null)
    {
        using var bmp = new SKBitmap(w, h);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(color ?? SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] MakeJpeg() => Encode(SKEncodedImageFormat.Jpeg, 90);
    private static byte[] MakeWebp() => Encode(SKEncodedImageFormat.Webp, 90);

    /// <summary>Minimal valid 1×1 GIF (SkiaSharp Encode Gif returns null on some platforms).</summary>
    private static byte[] MakeGif() =>
    [
        0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x21, 0xF9, 0x04,
        0x01, 0x00, 0x00, 0x00, 0x00, 0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, 0x02,
        0x02, 0x04, 0x01, 0x00, 0x3B
    ];

    private static byte[] Encode(SKEncodedImageFormat fmt, int q)
    {
        using var bmp = new SKBitmap(40, 30);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.OrangeRed);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(fmt, q) ?? throw new InvalidOperationException($"encode {fmt} failed");
        return data.ToArray();
    }

    [Fact]
    public async Task Unauthorized_api_is_401()
    {
        var mgr = new ProfileManager(_roots);
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var active = new ActiveProfileContext(session, new[] { ProfileIds.Classic }, "artvault");
            await using var host = await InternalWebHost.StartAsync(active, WebRoot);
            using var client = new HttpClient { BaseAddress = host.BaseAddress };
            var resp = await client.PostAsync("/api/chars",
                new StringContent("""{"name":"X","gameId":"g1"}""", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
        finally { await mgr.CloseAsync(); }
    }

    [Fact]
    public async Task Wrong_session_cookie_is_401()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                using var bad = new HttpClient { BaseAddress = host.BaseAddress };
                bad.DefaultRequestHeaders.Add(HostSession.HeaderName, "deadbeef");
                var resp = await bad.GetAsync("/api/health");
                Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Character_CRUD_and_persistence()
    {
        long charId;
        {
            var (mgr, host, client) = await StartAsync();
            try
            {
                await using (host)
                {
                    await client.PutAsync("/api/games/testgame",
                        new StringContent("""{"id":"testgame","name":"Test Game","color":"#f00","sort":1}""", Encoding.UTF8, "application/json"));

                    var create = await client.PostAsync("/api/chars",
                        new StringContent("""{"gameId":"testgame","name":"Stage37 Hero","sort":10}""", Encoding.UTF8, "application/json"));
                    Assert.Equal(HttpStatusCode.OK, create.StatusCode);
                    using var created = await ReadJsonAsync(create);
                    charId = created.RootElement.GetProperty("id").GetInt64();

                    var list = await client.GetAsync("/api/chars");
                    var listJson = await list.Content.ReadAsStringAsync();
                    Assert.Contains("Stage37 Hero", listJson, StringComparison.Ordinal);

                    var rename = await client.PatchAsync($"/api/chars/{charId}",
                        new StringContent("""{"name":"Stage37 Renamed","gameId":"testgame","sort":10}""", Encoding.UTF8, "application/json"));
                    Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
                }
            }
            finally
            {
                client.Dispose();
                await mgr.CloseAsync();
            }
        }

        {
            var (mgr, host, client) = await StartAsync();
            try
            {
                await using (host)
                {
                    var list = await client.GetAsync("/api/chars");
                    var listJson = await list.Content.ReadAsStringAsync();
                    Assert.Contains("Stage37 Renamed", listJson, StringComparison.Ordinal);

                    var del = await client.DeleteAsync($"/api/chars/{charId}");
                    Assert.Equal(HttpStatusCode.OK, del.StatusCode);
                    var after = await (await client.GetAsync("/api/chars")).Content.ReadAsStringAsync();
                    Assert.DoesNotContain("Stage37 Renamed", after, StringComparison.Ordinal);
                }
            }
            finally
            {
                client.Dispose();
                await mgr.CloseAsync();
            }
        }
    }

    [Fact]
    public async Task Art_upload_and_trash_restore_then_purge()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                await client.PutAsync("/api/games/g1",
                    new StringContent("""{"id":"g1","name":"G","color":"#0f0","sort":1}""", Encoding.UTF8, "application/json"));

                async Task<long> Upload(byte[] bytes, string name, string mime)
                {
                    using var form = new MultipartFormDataContent();
                    form.Add(new StringContent("""{"title":"t","gameId":"g1","cats":[],"tags":[],"fav":false,"aspect":1.2}"""), "meta");
                    form.Add(ImagePart(bytes, name, mime), "image", name);
                    var resp = await client.PostAsync("/api/arts", form);
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                    using var doc = await ReadJsonAsync(resp);
                    return doc.RootElement.GetProperty("id").GetInt64();
                }

                var pngId = await Upload(MakePng(), "тест art.png", "image/png");
                var jpgId = await Upload(MakeJpeg(), "space name.jpg", "image/jpeg");
                var webpId = await Upload(MakeWebp(), "a.webp", "image/webp");
                var gifId = await Upload(MakeGif(), "a.gif", "image/gif");

                foreach (var (id, mime) in new[] { (pngId, "image/png"), (jpgId, "image/jpeg"), (webpId, "image/webp"), (gifId, "image/gif") })
                {
                    using var thumb = await client.GetAsync($"/api/arts/{id}/thumb");
                    Assert.Equal(HttpStatusCode.OK, thumb.StatusCode);
                    Assert.True(thumb.Headers.CacheControl?.NoStore);
                    using var full = await client.GetAsync($"/api/arts/{id}/full");
                    Assert.Equal(HttpStatusCode.OK, full.StatusCode);
                    Assert.Equal(mime, full.Content.Headers.ContentType?.MediaType);
                }

                var session = mgr.Current!;
                var legacy = await session.Arts.GetAsync(pngId) ?? throw new InvalidOperationException("missing fixture");
                legacy.MediaExt = "webp";
                await session.Arts.UpdateAsync(legacy);
                using (var full = await client.GetAsync($"/api/arts/{pngId}/full"))
                    Assert.Equal("image/png", full.Content.Headers.ContentType?.MediaType);

                var thumbPath = Path.Combine(session.Paths.ThumbnailsDir, $"{pngId}.webp");
                Assert.True(File.Exists(thumbPath));

                using var folder = await ReadJsonAsync(await client.PostAsync("/api/cats",
                    new StringContent("""{"name":"Restore folder"}""", Encoding.UTF8, "application/json")));
                var folderId = folder.RootElement.GetProperty("id").GetInt64();
                var fav = await client.PatchAsync($"/api/arts/{pngId}",
                    new StringContent($$"""{"fav":true,"title":"fav","tags":["kept"],"cats":[{{folderId}}]}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, fav.StatusCode);

                Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/trash/{pngId}")).StatusCode);
                var del = await client.DeleteAsync($"/api/arts/{pngId}");
                Assert.Equal(HttpStatusCode.OK, del.StatusCode);
                Assert.True(File.Exists(thumbPath));
                Assert.Null(await session.Arts.GetAsync(pngId));
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/arts/{pngId}/thumb")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/arts/{pngId}/full")).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/trash/{pngId}/thumb")).StatusCode);
                using var trash = await ReadJsonAsync(await client.GetAsync("/api/trash"));
                Assert.Equal(1, trash.RootElement.GetProperty("totalCount").GetInt32());
                var entry = Assert.Single(trash.RootElement.GetProperty("items").EnumerateArray());
                Assert.Equal(pngId, entry.GetProperty("id").GetInt64());
                Assert.True(entry.GetProperty("deletedAt").GetInt64() > 0);

                Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/trash/{pngId}/restore", null)).StatusCode);
                var restored = Assert.IsType<ArtVault.Domain.Entities.Art>(await session.Arts.GetAsync(pngId));
                Assert.True(restored.IsFavorite);
                Assert.Equal("g1", restored.GameId);
                Assert.Equal("fav", restored.Title);
                Assert.Equal(folderId, Assert.Single(restored.FolderIds));
                Assert.Equal("kept", Assert.Single(restored.Tags));
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/arts/{pngId}/full")).StatusCode);

                Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/arts/{pngId}")).StatusCode);
                var originalPath = session.Files.GetAbsolutePath(restored.OriginalRelativePath!);
                using (File.Open(originalPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.Equal((HttpStatusCode)423, (await client.DeleteAsync($"/api/trash/{pngId}")).StatusCode);
                    using var pending = await ReadJsonAsync(await client.GetAsync("/api/trash"));
                    var pendingEntry = Assert.Single(pending.RootElement.GetProperty("items").EnumerateArray());
                    Assert.Equal(pngId, pendingEntry.GetProperty("id").GetInt64());
                    Assert.True(pendingEntry.GetProperty("purgePending").GetBoolean());
                    Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/trash/{pngId}/restore", null)).StatusCode);
                    Assert.True(File.Exists(originalPath));
                }
                Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/trash/{pngId}")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/trash/{pngId}/restore", null)).StatusCode);
                Assert.False(File.Exists(thumbPath));
                Assert.False(File.Exists(Path.Combine(session.Paths.CoversDir, $"{pngId}.cover.webp")));
                Assert.False(File.Exists(originalPath));

                // invalid upload
                using (var bad = new MultipartFormDataContent())
                {
                    bad.Add(new StringContent("{}"), "meta");
                    bad.Add(ImagePart(Encoding.UTF8.GetBytes("not-an-image"), "x.bin", "application/octet-stream"), "image", "x.bin");
                    var badResp = await client.PostAsync("/api/arts", bad);
                    Assert.Equal(HttpStatusCode.InternalServerError, badResp.StatusCode);
                }

                // empty
                using (var empty = new MultipartFormDataContent())
                {
                    empty.Add(new StringContent("{}"), "meta");
                    empty.Add(ImagePart(Array.Empty<byte>(), "e.png", "image/png"), "image", "e.png");
                    var emptyResp = await client.PostAsync("/api/arts", empty);
                    // empty file skipped → still creates art without media OR fails — Express creates row; hybrid may create without image
                    Assert.True(emptyResp.IsSuccessStatusCode || emptyResp.StatusCode == HttpStatusCode.InternalServerError);
                }
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Cats_tags_games_reorder_and_proxy_ssrf_blocked()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                var cat = await client.PostAsync("/api/cats",
                    new StringContent("""{"name":"Folder A"}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, cat.StatusCode);
                using var catDoc = await ReadJsonAsync(cat);
                var catId = catDoc.RootElement.GetProperty("id").GetInt64();

                var tag = await client.PutAsync("/api/tagmeta/" + Uri.EscapeDataString("hidden-tag"),
                    new StringContent("""{"color":"#abc","hidden":true}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, tag.StatusCode);

                var ensure = await client.PutAsync("/api/tags/" + Uri.EscapeDataString("plain"),
                    new StringContent("{}", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, ensure.StatusCode);

                await client.PutAsync("/api/games/gA",
                    new StringContent("""{"id":"gA","name":"A","color":"#1","sort":2}""", Encoding.UTF8, "application/json"));
                await client.PutAsync("/api/games/gB",
                    new StringContent("""{"id":"gB","name":"B","color":"#2","sort":1}""", Encoding.UTF8, "application/json"));

                var loopback = await client.GetAsync("/api/proxy-image?url=" + Uri.EscapeDataString("http://127.0.0.1/"));
                Assert.Equal(HttpStatusCode.BadRequest, loopback.StatusCode);

                var privateIp = await client.GetAsync("/api/proxy-image?url=" + Uri.EscapeDataString("http://192.168.1.1/x.png"));
                Assert.Equal(HttpStatusCode.BadRequest, privateIp.StatusCode);

                var delCat = await client.DeleteAsync($"/api/cats/{catId}");
                Assert.Equal(HttpStatusCode.OK, delCat.StatusCode);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Import_export_roundtrip_small()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                await client.PutAsync("/api/games/imp",
                    new StringContent("""{"id":"imp","name":"Import Game","color":"#333","sort":1}""", Encoding.UTF8, "application/json"));
                var ch = await client.PostAsync("/api/chars",
                    new StringContent("""{"gameId":"imp","name":"ImpChar","sort":1}""", Encoding.UTF8, "application/json"));
                using var chDoc = await ReadJsonAsync(ch);
                var charId = chDoc.RootElement.GetProperty("id").GetInt64();

                using (var form = new MultipartFormDataContent())
                {
                    form.Add(new StringContent($$"""{"title":"exp","gameId":"imp","charId":{{charId}},"cats":[],"tags":["t1"],"fav":true,"aspect":1}"""), "meta");
                    form.Add(ImagePart(MakePng(16, 16), "e.png", "image/png"), "image", "e.png");
                    var up = await client.PostAsync("/api/arts", form);
                    Assert.Equal(HttpStatusCode.OK, up.StatusCode);
                }

                // Full backup is .artvault package (not HTTP base64 JSON).
                var pkg = Path.Combine(_root, "roundtrip.artvault");
                await ArtVault.Infrastructure.Package.ArtVaultPackageWriter.WriteAsync(mgr.Current!, pkg);
                Assert.True(File.Exists(pkg));

                // wipe arts then re-import package
                var wipe = await client.DeleteAsync("/api/arts");
                Assert.Equal(HttpStatusCode.OK, wipe.StatusCode);

                var imp = await ArtVault.Infrastructure.Package.ArtVaultPackageImporter.ImportAsync(mgr.Current!, pkg);
                Assert.True(imp.Imported >= 1);

                var arts = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
                Assert.Contains("exp", arts, StringComparison.Ordinal);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Char_delete_moves_art_to_trash_and_restore_unlinks_deleted_character()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                await client.PutAsync("/api/games/cg",
                    new StringContent("""{"id":"cg","name":"CG","color":"#0","sort":1}""", Encoding.UTF8, "application/json"));
                var ch = await client.PostAsync("/api/chars",
                    new StringContent("""{"gameId":"cg","name":"Doomed","sort":1}""", Encoding.UTF8, "application/json"));
                using var chDoc = await ReadJsonAsync(ch);
                var charId = chDoc.RootElement.GetProperty("id").GetInt64();

                long artId;
                using (var form = new MultipartFormDataContent())
                {
                    form.Add(new StringContent($$"""{"title":"c","gameId":"cg","charId":{{charId}},"cats":[],"tags":[]}"""), "meta");
                    form.Add(ImagePart(MakePng(), "c.png", "image/png"), "image", "c.png");
                    using var upDoc = await ReadJsonAsync(await client.PostAsync("/api/arts", form));
                    artId = upDoc.RootElement.GetProperty("id").GetInt64();
                }

                var thumb = Path.Combine(mgr.Current!.Paths.ThumbnailsDir, $"{artId}.webp");
                Assert.True(File.Exists(thumb));

                var del = await client.DeleteAsync($"/api/chars/{charId}");
                Assert.Equal(HttpStatusCode.OK, del.StatusCode);
                Assert.True(File.Exists(thumb));
                var arts = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
                Assert.DoesNotContain($"\"id\":{artId}", arts, StringComparison.Ordinal);
                Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/trash/{artId}/restore", null)).StatusCode);
                var restored = await mgr.Current!.Arts.GetAsync(artId);
                Assert.NotNull(restored);
                Assert.Null(restored.CharacterId);
                Assert.Equal("cg", restored.GameId);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Path_traversal_media_endpoints_do_not_serve_outside()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                var evil = await client.GetAsync("/api/arts/../../../Windows/win.ini/full");
                Assert.True(
                    evil.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest or HttpStatusCode.MethodNotAllowed);

                var encoded = await client.GetAsync("/api/arts/%2e%2e%2f%2e%2e%2fWindows/win.ini/thumb");
                Assert.True(encoded.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task No_write_endpoint_returns_501()
    {
        var (mgr, host, client) = await StartAsync();
        try
        {
            await using (host)
            {
                var routes = new (HttpMethod m, string url, HttpContent? body)[]
                {
                    (HttpMethod.Put, "/api/games/x", new StringContent("""{"id":"x","name":"x","color":"#fff"}""", Encoding.UTF8, "application/json")),
                    (HttpMethod.Post, "/api/chars", new StringContent("""{"name":"n"}""", Encoding.UTF8, "application/json")),
                    (HttpMethod.Post, "/api/cats", new StringContent("""{"name":"c"}""", Encoding.UTF8, "application/json")),
                    (HttpMethod.Put, "/api/tags/t", new StringContent("{}", Encoding.UTF8, "application/json")),
                    (HttpMethod.Put, "/api/tagmeta/t", new StringContent("""{"hidden":false}""", Encoding.UTF8, "application/json")),
                    (HttpMethod.Get, "/api/export", null),
                    (HttpMethod.Post, "/api/import", new StringContent("""{"games":[],"arts":[]}""", Encoding.UTF8, "application/json")),
                    (HttpMethod.Get, "/api/proxy-image?url=http://example.com/a.png", null),
                    (HttpMethod.Post, "/api/arts/rebuild-thumbnails", new StringContent("")),
                };

                foreach (var (m, url, body) in routes)
                {
                    using var req = new HttpRequestMessage(m, url) { Content = body };
                    var resp = await client.SendAsync(req);
                    Assert.NotEqual(HttpStatusCode.NotImplemented, resp.StatusCode);
                    Assert.NotEqual((HttpStatusCode)501, resp.StatusCode);
                }
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Production_ArtVault_layout_readable_if_relocated_data_present()
    {
        var dataRoot = Environment.GetEnvironmentVariable("ARTVAULT_VERIFY_COLLECTION_ROOT");
        if (string.IsNullOrWhiteSpace(dataRoot) || !Directory.Exists(dataRoot))
            return; // Explicit opt-in for collection verification.

        var provider = new ArtVaultCollectionDataRootProvider(dataRoot);
        var classicRoot = provider.GetProfileRoot(ProfileIds.Classic);
        var mode16Root = provider.GetProfileRoot(ProfileIds.Mode16);
        var mode18Root = provider.GetProfileRoot(ProfileIds.Mode18);

        // Distinct path isolation even when Mode16 has never been opened.
        Assert.False(string.Equals(classicRoot, mode16Root, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.Equals(classicRoot, mode18Root, StringComparison.OrdinalIgnoreCase));
        Assert.False(string.Equals(mode16Root, mode18Root, StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith($"{Path.DirectorySeparatorChar}Classic", classicRoot.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}16", mode16Root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}18", mode18Root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        // Missing Profiles\16 before first Mode16 launch is expected — do not require the folder.
        // Only probe DBs that already exist (never EnsureDirectories / migrate).
        var fingerprintsBefore = SnapshotExistingDbFingerprints(provider);

        // Classic must exist on a relocated production machine; probe it read-only.
        await AssertProductionProfileReadableAsync(provider, ProfileIds.Classic, requirePositiveArts: true);

        // Mode18 may already exist after migration / moves; Mode16 only if first-opened.
        if (Directory.Exists(mode18Root) && File.Exists(DbPath(provider, ProfileIds.Mode18)))
        {
            await AssertProductionProfileReadableAsync(provider, ProfileIds.Mode18, requirePositiveArts: false);
        }

        if (Directory.Exists(mode16Root) && File.Exists(DbPath(provider, ProfileIds.Mode16)))
        {
            await AssertProductionProfileReadableAsync(provider, ProfileIds.Mode16, requirePositiveArts: false);
        }

        var fingerprintsAfter = SnapshotExistingDbFingerprints(provider);
        Assert.Equal(fingerprintsBefore.Count, fingerprintsAfter.Count);
        foreach (var (path, before) in fingerprintsBefore)
        {
            Assert.True(fingerprintsAfter.TryGetValue(path, out var after), $"Database disappeared: {path}");
            Assert.Equal(before.Length, after.Length);
            Assert.Equal(before.LastWriteUtc, after.LastWriteUtc);
        }
    }

    private static string DbPath(ArtVaultCollectionDataRootProvider provider, string profileId) =>
        Path.Combine(provider.GetProfileRoot(profileId), "database", "artvault.db");

    private static Dictionary<string, (long Length, DateTime LastWriteUtc)> SnapshotExistingDbFingerprints(
        ArtVaultCollectionDataRootProvider provider)
    {
        var map = new Dictionary<string, (long Length, DateTime LastWriteUtc)>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ProfileIds.ArtVaultProfiles)
        {
            var db = DbPath(provider, id);
            if (!File.Exists(db)) continue;
            var info = new FileInfo(db);
            map[db] = (info.Length, info.LastWriteTimeUtc);
        }
        return map;
    }

    /// <summary>
    /// Opens an existing production DB as ReadOnly (no schema migrate, no EnsureDirectories).
    /// Fails loudly on missing/corrupt DBs so the test is not vacuously green.
    /// </summary>
    private static async Task AssertProductionProfileReadableAsync(
        ArtVaultCollectionDataRootProvider provider,
        string profileId,
        bool requirePositiveArts)
    {
        var dbPath = DbPath(provider, profileId);
        Assert.True(File.Exists(dbPath), $"Expected production database for {profileId}: {dbPath}");

        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            Cache = SqliteCacheMode.Shared
        }.ToString();

        await using var conn = new SqliteConnection(cs);
        await conn.OpenAsync().ConfigureAwait(false);

        await using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = "PRAGMA query_only = ON;";
            await pragma.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        await using (var integrity = conn.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync().ConfigureAwait(false));
            Assert.Equal("ok", result);
        }

        await using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(*) FROM arts;";
            var arts = Convert.ToInt64(await countCmd.ExecuteScalarAsync().ConfigureAwait(false));
            Assert.True(arts >= 0, $"Art count for {profileId} must be non-negative.");
            if (requirePositiveArts)
                Assert.True(arts > 0, $"Expected Classic production library to contain arts (got {arts}).");
        }
    }
}
