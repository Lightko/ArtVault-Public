using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Host;
using ArtVault.Infrastructure.Profiles;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class AllArtsDropTests : IAsyncLifetime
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
            throw new DirectoryNotFoundException("Classic wwwroot not found.");
        }
    }

    public AllArtsDropTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultAllDrop_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _roots = new FixedAppDataRootProvider(Path.Combine(_root, "ArtVault"));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { /* ignore */ }
        return Task.CompletedTask;
    }

    private async Task<(ProfileManager Mgr, InternalWebHost Host, HttpClient Client)> StartAsync(string profileId)
    {
        var mgr = new ProfileManager(_roots);
        var session = await mgr.OpenAsync(profileId);
        var active = new ActiveProfileContext(session, ProfileIds.ArtVaultProfiles, "artvault");
        var host = await InternalWebHost.StartAsync(active, WebRoot);
        var client = new HttpClient(new HttpClientHandler { UseCookies = true }) { BaseAddress = host.BaseAddress };
        _ = await client.GetAsync("/");
        return (mgr, host, client);
    }

    [Fact]
    public async Task Multi_file_upload_into_active_classic_as_unassigned_all_arts()
    {
        var (mgr, host, client) = await StartAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                foreach (var (name, bytes, mime) in new[]
                         {
                             ("a.png", MakePng(), "image/png"),
                             ("b.jpg", MakeJpeg(), "image/jpeg"),
                             ("c.webp", MakeWebp(), "image/webp")
                         })
                {
                    using var form = new MultipartFormDataContent();
                    form.Add(new StringContent(
                        "{\"title\":\"" + Path.GetFileNameWithoutExtension(name) +
                        "\",\"gameId\":null,\"charId\":null,\"cats\":[],\"tags\":[],\"fav\":false,\"aspect\":1.2}"),
                        "meta");
                    form.Add(ImagePart(bytes, name, mime), "image", name);
                    var resp = await client.PostAsync("/api/arts", form);
                    Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
                }

                var list = await client.GetAsync("/api/arts");
                list.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
                Assert.Equal(3, doc.RootElement.GetArrayLength());
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    Assert.True(
                        !el.TryGetProperty("gameId", out var g) ||
                        g.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ||
                        (g.ValueKind == JsonValueKind.String && string.IsNullOrEmpty(g.GetString())));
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
    public async Task Unsupported_upload_is_rejected_without_growing_gallery()
    {
        var (mgr, host, client) = await StartAsync(ProfileIds.Classic);
        try
        {
            await using (host)
            {
                using (var bad = new MultipartFormDataContent())
                {
                    bad.Add(new StringContent(
                        "{\"title\":\"bad\",\"gameId\":null,\"cats\":[],\"tags\":[],\"fav\":false,\"aspect\":1}"),
                        "meta");
                    bad.Add(ImagePart(Encoding.UTF8.GetBytes("not-an-image"), "x.bin", "application/octet-stream"),
                        "image", "x.bin");
                    var badResp = await client.PostAsync("/api/arts", bad);
                    Assert.Equal(HttpStatusCode.InternalServerError, badResp.StatusCode);
                }

                var list = await client.GetAsync("/api/arts");
                list.EnsureSuccessStatusCode();
                using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
                Assert.Equal(0, doc.RootElement.GetArrayLength());

                var session = mgr.Current!;
                var originals = Directory.Exists(session.Paths.OriginalsDir)
                    ? Directory.GetFiles(session.Paths.OriginalsDir, "*", SearchOption.AllDirectories)
                    : Array.Empty<string>();
                Assert.Empty(originals);
            }
        }
        finally
        {
            client.Dispose();
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Uploads_are_isolated_across_classic_16_18()
    {
        async Task Seed(string profileId, string title)
        {
            var (mgr, host, client) = await StartAsync(profileId);
            try
            {
                await using (host)
                {
                    using var form = new MultipartFormDataContent();
                    form.Add(new StringContent(
                        "{\"title\":\"" + title + "\",\"gameId\":null,\"cats\":[],\"tags\":[],\"fav\":false,\"aspect\":1}"),
                        "meta");
                    form.Add(ImagePart(MakePng(), title + ".png", "image/png"), "image", title + ".png");
                    Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/arts", form)).StatusCode);
                }
            }
            finally
            {
                client.Dispose();
                await mgr.CloseAsync();
            }
        }

        await Seed(ProfileIds.Classic, "only-classic");
        await Seed(ProfileIds.Mode16, "only-16");
        await Seed(ProfileIds.Mode18, "only-18");

        async Task AssertTitles(string profileId, string expected, params string[] unexpected)
        {
            var (mgr, host, client) = await StartAsync(profileId);
            try
            {
                await using (host)
                {
                    var json = await (await client.GetAsync("/api/arts")).Content.ReadAsStringAsync();
                    Assert.Contains(expected, json, StringComparison.Ordinal);
                    foreach (var u in unexpected)
                        Assert.DoesNotContain(u, json, StringComparison.Ordinal);
                }
            }
            finally
            {
                client.Dispose();
                await mgr.CloseAsync();
            }
        }

        await AssertTitles(ProfileIds.Classic, "only-classic", "only-16", "only-18");
        await AssertTitles(ProfileIds.Mode16, "only-16", "only-classic", "only-18");
        await AssertTitles(ProfileIds.Mode18, "only-18", "only-classic", "only-16");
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

    private static byte[] MakePng()
    {
        using var bmp = new SKBitmap(32, 24);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static byte[] MakeJpeg()
    {
        using var bmp = new SKBitmap(32, 24);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Orange);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static byte[] MakeWebp()
    {
        using var bmp = new SKBitmap(32, 24);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.Green);
        using var image = SKImage.FromBitmap(bmp);
        using var data = image.Encode(SKEncodedImageFormat.Webp, 90);
        return data.ToArray();
    }
}
