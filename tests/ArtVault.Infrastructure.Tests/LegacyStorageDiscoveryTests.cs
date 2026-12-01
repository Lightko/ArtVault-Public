using System.Diagnostics;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Infrastructure.Legacy;
using ArtVault.Infrastructure.Profiles;
using Microsoft.Data.Sqlite;

namespace ArtVault.Infrastructure.Tests;

public sealed class LegacyStorageDiscoveryTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "av-legacy-discover-" + Guid.NewGuid().ToString("N"));
    private string? _bootPrev;

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _bootPrev = BootstrapStore.OverrideBootstrapRoot;
        BootstrapStore.OverrideBootstrapRoot = Path.Combine(_root, "boot");
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        BootstrapStore.OverrideBootstrapRoot = _bootPrev;
        try { Directory.Delete(_root, true); } catch { /* ignore */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Bootstrap_relocated_root_is_discovered()
    {
        var legacy = await CreateExpressLegacyAsync("ArtVault_Classic", arts: 2);
        BootstrapStore.SaveAtomic(AppKind.ArtVault, new BootstrapConfig
        {
            DataRoot = Path.Combine(_root, "collection"),
            LastKnownValidRoot = legacy,
            FirstRunPromptCompleted = true,
            InstallPath = Path.Combine(_root, "install")
        });

        var scout = new LegacyStorageScout();
        var reports = await scout.QuickSearchAsync(new LegacyScoutOptions
        {
            BootstrapDataRoot = Path.Combine(_root, "collection"),
            BootstrapLastKnownValidRoot = legacy,
            ExtraCandidateRoots = new[] { legacy },
            LocalAppData = Path.Combine(_root, "localapp"),
            EnableLimitedDriveScan = false
        });

        Assert.Contains(reports, r =>
            string.Equals(Path.GetFullPath(r.RootPath), Path.GetFullPath(legacy), StringComparison.OrdinalIgnoreCase)
            && r.DatabaseExists
            && r.SchemaCompatibility == LegacySchemaCompatibility.Ok);
    }

    [Fact]
    public async Task Manual_folder_and_database_choose()
    {
        var legacy = await CreateExpressLegacyAsync("ArtVault_18", arts: 1);
        var scout = new LegacyStorageScout();
        var opts = new LegacyScoutOptions { LocalAppData = Path.Combine(_root, "la") };

        var byFolder = await scout.ProbeFolderAsync(legacy, opts);
        Assert.NotNull(byFolder);
        Assert.Equal(ProfileIds.Mode18, byFolder!.SuggestedDestinationProfileId);

        var db = Path.Combine(legacy, "data", "artvault.db");
        var byDb = await scout.ProbeDatabaseFileAsync(db, opts);
        Assert.NotNull(byDb);
        Assert.Equal(byFolder.DatabasePath, byDb!.DatabasePath);
    }

    [Fact]
    public async Task Corrupted_sqlite_is_flagged()
    {
        var dir = Path.Combine(_root, "bad");
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        File.WriteAllText(Path.Combine(dir, "data", "artvault.db"), "not-a-database");

        var report = await new LegacyStorageScout().ProbeFolderAsync(dir, new LegacyScoutOptions());
        Assert.NotNull(report);
        Assert.Equal(LegacySchemaCompatibility.Corrupted, report!.SchemaCompatibility);
    }

    [Fact]
    public async Task Incompatible_schema_is_flagged()
    {
        var legacy = await CreateExpressLegacyAsync("ArtVault_Classic", arts: 0);
        var db = Path.Combine(legacy, "data", "artvault.db");
        await using (var conn = new SqliteConnection($"Data Source={db}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 99;";
            await cmd.ExecuteNonQueryAsync();
        }

        var report = await new LegacyStorageScout().ProbeFolderAsync(legacy, new LegacyScoutOptions());
        Assert.NotNull(report);
        Assert.Equal(LegacySchemaCompatibility.Incompatible, report!.SchemaCompatibility);
    }

    [Fact]
    public async Task Duplicate_candidates_are_deduped_by_database_path()
    {
        var legacy = await CreateExpressLegacyAsync("ArtVault_Classic", arts: 1);
        var scout = new LegacyStorageScout();
        var opts = new LegacyScoutOptions
        {
            ExtraCandidateRoots = new[] { legacy, legacy, Path.Combine(legacy, "data") },
            LocalAppData = Path.Combine(_root, "x")
        };
        // Use Discover service path (probe-only) + scout quick with same seed
        var a = await new LegacyDiscoveryService().DiscoverAsync(new[] { legacy, legacy });
        Assert.Single(a);

        var folder = await scout.ProbeFolderAsync(legacy, opts);
        var again = await scout.ProbeFolderAsync(legacy, opts);
        Assert.Equal(folder!.DatabasePath, again!.DatabasePath);
    }

    [Fact]
    public async Task Disk_scan_cancel_stops()
    {
        var drive = Path.GetPathRoot(_root) ?? "C:\\";
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var scout = new LegacyStorageScout();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await scout.FullDiskScanAsync(new LegacyDiskScanOptions
            {
                Scout = new LegacyScoutOptions { LocalAppData = Path.Combine(_root, "la") },
                DriveRoots = new[] { drive },
                MaxDepth = 2
            }, progress: null, cts.Token);
        });
    }

    [Fact]
    public async Task Junction_cycle_does_not_loop_forever()
    {
        if (!OperatingSystem.IsWindows()) return;

        var a = Path.Combine(_root, "junc-a");
        var b = Path.Combine(_root, "junc-b");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        var linkAtoB = Path.Combine(a, "to-b");
        var linkBtoA = Path.Combine(b, "to-a");
        try
        {
            CreateJunction(linkAtoB, b);
            CreateJunction(linkBtoA, a);
        }
        catch
        {
            // Creating junctions may require privileges — skip soft.
            return;
        }

        var sw = Stopwatch.StartNew();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        var scout = new LegacyStorageScout();
        var reports = await scout.FullDiskScanAsync(new LegacyDiskScanOptions
        {
            Scout = new LegacyScoutOptions { LocalAppData = Path.Combine(_root, "la") },
            DriveRoots = new[] { a },
            MaxDepth = 12
        }, progress: null, cts.Token);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
        _ = reports;
    }

    [Fact]
    public async Task Unsupported_legacy_layout_skipped_for_import()
    {
        // Heuristic: artvault_ + orbid (companion) without embedding the UI token.
        var dir = Path.Combine(_root, "ArtVault_orbidX");
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        // minimal valid sqlite so probe reaches layout check first via folder name
        await using (var conn = new SqliteConnection($"Data Source={Path.Combine(dir, "data", "artvault.db")}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE arts(id INTEGER);";
            await cmd.ExecuteNonQueryAsync();
        }

        var report = await new LegacyStorageScout().ProbeFolderAsync(dir, new LegacyScoutOptions());
        Assert.NotNull(report);
        Assert.True(report!.IsUnsupportedLegacyLayout);
        Assert.Equal(LegacySchemaCompatibility.Unsupported, report.SchemaCompatibility);
        Assert.Contains("Unsupported legacy storage", report.Notes, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<string> CreateExpressLegacyAsync(string folderName, int arts)
    {
        var legacyRoot = Path.Combine(_root, "legacy-apps", folderName);
        var data = Path.Combine(legacyRoot, "data");
        Directory.CreateDirectory(Path.Combine(data, "uploads", "full"));

        var nativeRoot = Path.Combine(_root, "seed-" + Guid.NewGuid().ToString("N"));
        var roots = new FixedAppDataRootProvider(nativeRoot);
        await using (var session = await ProfileSession.OpenAsync(roots, ProfileIds.Classic))
        {
            await session.Games.UpsertAsync(new Game { Id = "G", Name = "Game" });
            for (var i = 0; i < arts; i++)
            {
                var id = await session.Arts.InsertAsync(new Art
                {
                    Title = "A" + i,
                    GameId = "G",
                    AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    MediaExt = "webp"
                });
                File.WriteAllBytes(Path.Combine(data, "uploads", "full", id + ".webp"), new byte[] { 1, 2, 3, (byte)i });
            }
        }

        var srcDb = ProfilePaths.For(roots, ProfileIds.Classic).DatabasePath;
        await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = srcDb, Mode = SqliteOpenMode.ReadWrite, Pooling = false
               }.ToString()))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();
        File.Copy(srcDb, Path.Combine(data, "artvault.db"), true);
        return legacyRoot;
    }

    private static void CreateJunction(string linkPath, string targetPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{linkPath}\" \"{targetPath}\"",
            CreateNoWindow = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("mklink failed to start");
        p.WaitForExit(5000);
        if (p.ExitCode != 0 || !Directory.Exists(linkPath))
            throw new InvalidOperationException("mklink exit " + p.ExitCode);
    }
}
