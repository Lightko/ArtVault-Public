using System.Diagnostics;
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
using ArtVault.Infrastructure.Sqlite;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class Stage4ProfileIsolationTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly string _stage4;
    private static string WebRoot
    {
        get
        {
            var fromRepo = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "ArtVault.WebUi", "Classic"));
            if (File.Exists(Path.Combine(fromRepo, "index.html"))) return fromRepo;
            var near = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (File.Exists(Path.Combine(near, "index.html"))) return near;
            throw new DirectoryNotFoundException("Classic wwwroot missing");
        }
    }

    private readonly int _classicArts = 5;
    private readonly int _mode18Arts = 1;

    public Stage4ProfileIsolationTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultStage4", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _stage4 = Path.Combine(_root, "stage4-data");
        Directory.CreateDirectory(_stage4);
        var provider = new Stage3AppDataRootProvider(_stage4);
        TempStageLayout.SeedAsync(provider, ProfileIds.Classic, _classicArts).GetAwaiter().GetResult();
        TempStageLayout.SeedAsync(provider, ProfileIds.Mode18, _mode18Arts).GetAwaiter().GetResult();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
        return Task.CompletedTask;
    }

    private Stage3AppDataRootProvider Roots() => new(_stage4);

    private static byte[] Png()
    {
        using var bmp = new SKBitmap(24, 32);
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.MediumVioletRed);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private async Task<(ProfileManager Mgr, ActiveProfileContext Ctx, InternalWebHost Host, HttpClient Client)> StartArtVaultAsync(string profileId)
    {
        var mgr = new ProfileManager(Roots());
        var session = await mgr.OpenAsync(profileId);
        var ctx = new ActiveProfileContext(session, new[] { ProfileIds.Classic, ProfileIds.Mode18 }, "artvault");
        var host = await InternalWebHost.StartAsync(ctx, WebRoot);
        var handler = new HttpClientHandler { UseCookies = true };
        var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
        _ = await client.GetAsync("/");
        return (mgr, ctx, host, client);
    }

    [Fact]
    public async Task Classic_and_Mode18_have_seeded_counts()
    {
        await using var classic = await ProfileSession.OpenAsync(Roots(), ProfileIds.Classic);
        await using var mode18 = await ProfileSession.OpenAsync(Roots(), ProfileIds.Mode18);
        Assert.Equal(_classicArts, (await classic.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 1, IncludeHiddenTagged = true })).TotalCount);
        Assert.Equal(_mode18Arts, (await mode18.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 1, IncludeHiddenTagged = true })).TotalCount);
    }

    [Fact]
    public async Task Switch_Classic_Mode18_counts_and_isolation()
    {
        var (mgr, ctx, host, client) = await StartArtVaultAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                async Task<int> HealthArts()
                {
                    var json = await (await client.GetAsync("/api/health")).Content.ReadAsStringAsync();
                    using var d = JsonDocument.Parse(json);
                    return d.RootElement.GetProperty("arts").GetInt32();
                }

                Assert.Equal(_classicArts, await HealthArts());

                var next = await mgr.SwitchAsync(ProfileIds.Mode18);
                var gen = host.AttachProfile(next);
                Assert.True(gen >= 2);
                Assert.Equal(_mode18Arts, await HealthArts());

                // Character only in Mode18
                var create = await client.PostAsync("/api/chars",
                    new StringContent("""{"name":"Only18","gameId":null,"sort":1}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.OK, create.StatusCode);

                next = await mgr.SwitchAsync(ProfileIds.Classic);
                host.AttachProfile(next);
                Assert.Equal(_classicArts, await HealthArts());
                var chars = await (await client.GetAsync("/api/chars")).Content.ReadAsStringAsync();
                Assert.DoesNotContain("Only18", chars, StringComparison.Ordinal);

                // 20 switches
                for (var i = 0; i < 20; i++)
                {
                    var id = i % 2 == 0 ? ProfileIds.Mode18 : ProfileIds.Classic;
                    next = await mgr.SwitchAsync(id);
                    host.AttachProfile(next);
                }

                Assert.NotNull(mgr.Current);
                Assert.Equal(ProfileIds.Classic, mgr.Current!.ProfileId);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Same_art_id_media_not_mixed_across_profiles()
    {
        var (mgr, ctx, host, client) = await StartArtVaultAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                // Upload distinctive PNG into Classic
                using (var form = new MultipartFormDataContent())
                {
                    form.Add(new StringContent("""{"title":"classic-only","cats":[],"tags":[]}"""), "meta");
                    var part = new ByteArrayContent(Png());
                    part.Headers.ContentType = new MediaTypeHeaderValue("image/png");
                    form.Add(part, "image", "same-name.png");
                    var up = await client.PostAsync("/api/arts", form);
                    Assert.Equal(HttpStatusCode.OK, up.StatusCode);
                }

                var classicArts = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
                Assert.Contains("classic-only", classicArts, StringComparison.Ordinal);

                var next = await mgr.SwitchAsync(ProfileIds.Mode18);
                host.AttachProfile(next);
                var modeArts = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
                Assert.DoesNotContain("classic-only", modeArts, StringComparison.Ordinal);

                var cfg = await (await client.GetAsync("/api/config")).Content.ReadAsStringAsync();
                Assert.Contains("mode18", cfg, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"switchEnabled\":true", cfg, StringComparison.Ordinal);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Media_URL_from_previous_generation_cannot_read_same_id_in_new_profile()
    {
        var (mgr, ctx, host, client) = await StartArtVaultAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                const long id = 42;
                const string file = "42.webp";
                async Task SeedIdentityAsync(string database)
                {
                    await using var db = new SqliteDatabase(database);
                    await db.OpenAsync();
                    await db.ExecuteAsync(async (conn, token) =>
                    {
                        await using var command = conn.CreateCommand();
                        command.CommandText = "INSERT INTO arts(id,added_at,updated_at) VALUES($id,1,1);";
                        command.Parameters.AddWithValue("$id", id);
                        await command.ExecuteNonQueryAsync(token);
                    });
                }
                await SeedIdentityAsync(ctx.Session.Paths.DatabasePath);
                var before = ctx.Generation;
                await File.WriteAllTextAsync(Path.Combine(ctx.Session.Paths.ThumbnailsDir, file), "classic");
                using var original = await client.GetAsync($"/api/arts/42/thumb?pv={before}");
                Assert.Equal("classic", await original.Content.ReadAsStringAsync());
                Assert.True(original.Headers.CacheControl?.NoStore);

                var target = await mgr.SwitchAsync(ProfileIds.Mode18);
                await SeedIdentityAsync(target.Paths.DatabasePath);
                await File.WriteAllTextAsync(Path.Combine(target.Paths.ThumbnailsDir, file), "mode18");
                var after = host.AttachProfile(target);
                using var stale = await client.GetAsync($"/api/arts/42/thumb?pv={before}");
                Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
                using var current = await client.GetAsync($"/api/arts/42/thumb?pv={after}");
                Assert.Equal("mode18", await current.Content.ReadAsStringAsync());
                Assert.True(current.Headers.CacheControl?.NoStore);

                using var staleCatalog = new HttpRequestMessage(HttpMethod.Get, "/api/arts");
                staleCatalog.Headers.Add("X-ArtVault-Profile-Gen", before.ToString());
                using var catalog = await client.SendAsync(staleCatalog);
                Assert.Equal(HttpStatusCode.Conflict, catalog.StatusCode);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Http_export_is_gone_use_package()
    {
        var (mgr, ctx, host, client) = await StartArtVaultAsync(ProfileIds.Mode18);
        try
        {
            await using (host)
            {
                var resp = await client.GetAsync("/api/export");
                Assert.Equal(HttpStatusCode.Gone, resp.StatusCode);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Stale_generation_write_returns_409()
    {
        var (mgr, ctx, host, client) = await StartArtVaultAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                client.DefaultRequestHeaders.Remove("X-ArtVault-Profile-Gen");
                client.DefaultRequestHeaders.Add("X-ArtVault-Profile-Gen", "1");
                // Bump generation
                var next = await mgr.SwitchAsync(ProfileIds.Mode18);
                host.AttachProfile(next);
                // Client still sends gen=1
                var resp = await client.PostAsync("/api/chars",
                    new StringContent("""{"name":"Stale"}""", Encoding.UTF8, "application/json"));
                Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }
}
