using System.Net.Http;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Host;
using ArtVault.Infrastructure.Profiles;

namespace ArtVault.Infrastructure.Tests;

public sealed class HybridHostTests
{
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
            throw new DirectoryNotFoundException("Classic wwwroot not found for hybrid tests.");
        }
    }

    [Fact]
    public async Task Internal_host_binds_loopback_random_port_and_serves_classic()
    {
        await using var layout = await TempStageLayout.CreateAsync(classicArts: 3);
        var mgr = new ProfileManager(layout.Provider);
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var active = new ActiveProfileContext(session, new[] { ProfileIds.Classic }, "artvault");
            await using var host = await InternalWebHost.StartAsync(active, WebRoot);

            Assert.Equal("127.0.0.1", host.BaseAddress.Host);
            Assert.True(host.Port is > 0 and < 65536);
            Assert.False(string.IsNullOrWhiteSpace(host.SessionToken));

            using var handler = new HttpClientHandler { UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
            var index = await client.GetAsync("/");
            Assert.True(index.IsSuccessStatusCode);
            var html = await index.Content.ReadAsStringAsync();
            Assert.Contains("ARTVAULT", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("local-fonts.css", html, StringComparison.Ordinal);

            var health = await client.GetAsync("/api/health");
            Assert.Equal(System.Net.HttpStatusCode.OK, health.StatusCode);
            var body = await health.Content.ReadAsStringAsync();
            Assert.Contains("\"ok\":true", body, StringComparison.Ordinal);

            var arts = await client.GetAsync("/api/arts");
            Assert.Equal(System.Net.HttpStatusCode.OK, arts.StatusCode);
            var artsJson = await arts.Content.ReadAsStringAsync();
            Assert.Contains("\"id\":", artsJson, StringComparison.Ordinal);

            var css = await client.GetAsync("/css/artvault.css");
            Assert.Equal(System.Net.HttpStatusCode.OK, css.StatusCode);

            var font = await client.GetAsync("/fonts/Rajdhani-Regular.ttf");
            Assert.Equal(System.Net.HttpStatusCode.OK, font.StatusCode);

            var js = await client.GetAsync("/js/main.js");
            Assert.Equal(System.Net.HttpStatusCode.OK, js.StatusCode);
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Api_rejects_missing_session()
    {
        await using var layout = await TempStageLayout.CreateAsync(classicArts: 1);
        var mgr = new ProfileManager(layout.Provider);
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var active = new ActiveProfileContext(session, new[] { ProfileIds.Classic }, "artvault");
            await using var host = await InternalWebHost.StartAsync(active, WebRoot);

            using var client = new HttpClient { BaseAddress = host.BaseAddress };
            var health = await client.GetAsync("/api/health");
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, health.StatusCode);
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Path_traversal_on_static_is_blocked()
    {
        await using var layout = await TempStageLayout.CreateAsync(classicArts: 1);
        var mgr = new ProfileManager(layout.Provider);
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var active = new ActiveProfileContext(session, new[] { ProfileIds.Classic }, "artvault");
            await using var host = await InternalWebHost.StartAsync(active, WebRoot);

            using var handler = new HttpClientHandler { UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
            _ = await client.GetAsync("/");
            var resp = await client.GetAsync("/css/../../ArtVault.sln");
            Assert.True(
                resp.StatusCode is System.Net.HttpStatusCode.NotFound
                    or System.Net.HttpStatusCode.BadRequest
                    or System.Net.HttpStatusCode.Unauthorized
                    or (System.Net.HttpStatusCode)403);
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }
}
