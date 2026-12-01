using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Host;
using ArtVault.Infrastructure.Profiles;

namespace ArtVault.Infrastructure.Tests;

public sealed class Stage41ProfileExportGuardTests : IAsyncLifetime
{
    private readonly string _root;
    private readonly string _data;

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

    public Stage41ProfileExportGuardTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "ArtVaultStage41", Guid.NewGuid().ToString("N"));
        _data = Path.Combine(_root, "data");
        Directory.CreateDirectory(Path.Combine(_data, "Classic"));
        Directory.CreateDirectory(Path.Combine(_data, "18"));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
        return Task.CompletedTask;
    }

    private Stage3AppDataRootProvider Roots() => new(_data);

    [Fact]
    public async Task Import_rejects_classic_export_into_mode18_without_force()
    {
        await AssertMismatchAsync(ProfileIds.Mode18, ProfileIds.Classic);
    }

    [Fact]
    public async Task Export_cancel_deletes_temp_file()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var cache = session.Paths.CacheDir;
            Directory.CreateDirectory(cache);
            var tmp = Path.Combine(cache, $".export-cancel-{DateTime.UtcNow.Ticks}.json");
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await ClassicStreamingExport.WriteExportFileAsync(session, tmp, cts.Token));
            Assert.False(File.Exists(tmp), "temp export file must be cleaned after cancel");
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Export_response_cleans_temp_on_cancel()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var before = Directory.Exists(session.Paths.CacheDir)
                ? Directory.GetFiles(session.Paths.CacheDir, ".export-*.json")
                : Array.Empty<string>();
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await ClassicStreamingExport.WriteExportResponseAsync(session, "artvault", cts.Token));
            var after = Directory.Exists(session.Paths.CacheDir)
                ? Directory.GetFiles(session.Paths.CacheDir, ".export-*.json")
                : Array.Empty<string>();
            Assert.Equal(before.Length, after.Length);
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    [Fact]
    public async Task Export_json_includes_profileId()
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var session = await mgr.OpenAsync(ProfileIds.Classic);
            var tmp = Path.Combine(Path.GetTempPath(), $"av-ex-{Guid.NewGuid():N}.json");
            try
            {
                await ClassicStreamingExport.WriteExportFileAsync(session, tmp, CancellationToken.None);
                var text = await File.ReadAllTextAsync(tmp);
                Assert.Contains("\"profileId\":\"artvault.classic\"", text, StringComparison.Ordinal);
                Assert.Contains("artvault-full-v2", text, StringComparison.Ordinal);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }

    private async Task AssertMismatchAsync(string targetProfile, string sourceProfile)
    {
        var mgr = new ProfileManager(Roots());
        try
        {
            var session = await mgr.OpenAsync(targetProfile);
            var ctx = new ActiveProfileContext(session, ProfileIds.ArtVaultProfiles, "artvault");
            await using var host = await InternalWebHost.StartAsync(ctx, WebRoot);
            using var handler = new HttpClientHandler { UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = host.BaseAddress };
            _ = await client.GetAsync("/");

            var payload = $$"""
                {"format":"artvault-full-v2","profileId":"{{sourceProfile}}","games":[],"chars":[],"cats":[],"tagmeta":[],"tags":[],"arts":[]}
                """;
            var resp = await client.PostAsync("/api/import",
                new StringContent(payload, Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            var body = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Assert.Equal("profile mismatch", doc.RootElement.GetProperty("error").GetString());
            Assert.Equal(sourceProfile, doc.RootElement.GetProperty("sourceProfile").GetString());
            Assert.Equal(targetProfile, doc.RootElement.GetProperty("targetProfile").GetString());
        }
        finally
        {
            await mgr.CloseAsync();
        }
    }
}
