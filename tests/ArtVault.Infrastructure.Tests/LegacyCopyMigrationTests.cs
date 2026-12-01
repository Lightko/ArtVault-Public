using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Legacy;
using ArtVault.Infrastructure.Profiles;
using Microsoft.Data.Sqlite;

namespace ArtVault.Infrastructure.Tests;

public sealed class LegacyCopyMigrationTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "av-legacy-copy-" + Guid.NewGuid().ToString("N"));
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
    public async Task Source_byte_identical_after_copy_to_empty_target()
    {
        var (legacyRoot, srcDb) = await CreateExpressWithMediaAsync("ArtVault_Classic", arts: 2);
        var beforeFp = await LegacyStorageScout.FingerprintFileAsync(srcDb);
        var beforeLen = new FileInfo(srcDb).Length;
        var beforeMtime = File.GetLastWriteTimeUtc(srcDb);

        var destRoots = new FixedAppDataRootProvider(Path.Combine(_root, "dest-empty"));
        var migrator = new LegacyCopyMigrator();
        var result = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = legacyRoot,
            SourceDatabasePath = srcDb,
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });

        Assert.True(result.Ok, result.Error);
        Assert.True(result.SourcePreserved);
        Assert.True(result.SourceFingerprintUnchanged);
        Assert.False(result.UsedMerge);
        SqliteConnection.ClearAllPools();
        Assert.Equal(beforeFp, await LegacyStorageScout.FingerprintFileAsync(srcDb));
        Assert.Equal(beforeLen, new FileInfo(srcDb).Length);
        Assert.Equal(beforeMtime, File.GetLastWriteTimeUtc(srcDb));

        await using var session = await ProfileSession.OpenAsync(destRoots, ProfileIds.Classic);
        var arts = await session.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 50, IncludeHiddenTagged = true });
        Assert.Equal(2, arts.TotalCount);
    }

    [Fact]
    public async Task Non_empty_merge_dedupes_by_sha()
    {
        var (legacyRoot, srcDb) = await CreateExpressWithMediaAsync("ArtVault_Classic", arts: 2);
        var destRoots = new FixedAppDataRootProvider(Path.Combine(_root, "dest-merge"));

        // Seed destination with one overlapping art (same media bytes → same sha after first import)
        var migrator = new LegacyCopyMigrator();
        var first = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = legacyRoot,
            SourceDatabasePath = srcDb,
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });
        Assert.True(first.Ok, first.Error);

        var second = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = legacyRoot,
            SourceDatabasePath = srcDb,
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });
        Assert.True(second.Ok, second.Error);
        Assert.True(second.UsedMerge);
        Assert.True(second.Skipped >= 1);

        await using var session = await ProfileSession.OpenAsync(destRoots, ProfileIds.Classic);
        var arts = await session.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 50, IncludeHiddenTagged = true });
        Assert.Equal(2, arts.TotalCount);
    }

    [Fact]
    public async Task Rollback_on_error_restores_target()
    {
        var destRoots = new FixedAppDataRootProvider(Path.Combine(_root, "dest-rollback"));
        await using (var s = await ProfileSession.OpenAsync(destRoots, ProfileIds.Classic))
        {
            await s.Games.UpsertAsync(new Game { Id = "KEEP", Name = "Keep" });
            await s.Arts.InsertAsync(new Art
            {
                Title = "Existing",
                GameId = "KEEP",
                AddedAtUnixMs = 1,
                MediaExt = "webp"
            });
        }

        var marker = Path.Combine(ProfilePaths.For(destRoots, ProfileIds.Classic).ProfileRoot, "marker.txt");
        File.WriteAllText(marker, "keep-me");

        var migrator = new LegacyCopyMigrator();
        var result = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = Path.Combine(_root, "missing-src"),
            SourceDatabasePath = Path.Combine(_root, "missing-src", "data", "artvault.db"),
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });

        Assert.False(result.Ok);
        Assert.True(File.Exists(marker));
        await using var session = await ProfileSession.OpenAsync(destRoots, ProfileIds.Classic);
        Assert.NotNull(await session.Games.GetAsync("KEEP"));
    }

    [Fact]
    public async Task Classic_16_18_physical_isolation()
    {
        var (classicSrc, classicDb) = await CreateExpressWithMediaAsync("ArtVault_Classic", arts: 1);
        var (mode18Src, mode18Db) = await CreateExpressWithMediaAsync("ArtVault_18", arts: 1);
        var destRoots = new FixedAppDataRootProvider(Path.Combine(_root, "dest-iso"));
        var migrator = new LegacyCopyMigrator();

        var classicMigrate = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = classicSrc,
            SourceDatabasePath = classicDb,
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });
        Assert.True(classicMigrate.Ok, classicMigrate.Error + "\n" + string.Join("\n", classicMigrate.Log));

        var mode18Migrate = await migrator.CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = mode18Src,
            SourceDatabasePath = mode18Db,
            DestinationProfileId = ProfileIds.Mode18,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });
        Assert.True(mode18Migrate.Ok, mode18Migrate.Error + "\n" + string.Join("\n", mode18Migrate.Log));

        var c = ProfilePaths.For(destRoots, ProfileIds.Classic).ProfileRoot;
        var m16 = ProfilePaths.For(destRoots, ProfileIds.Mode16).ProfileRoot;
        var m18 = ProfilePaths.For(destRoots, ProfileIds.Mode18).ProfileRoot;
        Assert.NotEqual(c, m18);
        Assert.NotEqual(c, m16);
        Assert.Contains($"{Path.DirectorySeparatorChar}Classic", c);
        Assert.Contains($"{Path.DirectorySeparatorChar}18", m18);

        await using var classic = await ProfileSession.OpenAsync(destRoots, ProfileIds.Classic);
        await using var mode18 = await ProfileSession.OpenAsync(destRoots, ProfileIds.Mode18);
        Assert.Equal(1, (await classic.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true })).TotalCount);
        Assert.Equal(1, (await mode18.Arts.QueryAsync(new ArtQuery { Page = 1, PageSize = 10, IncludeHiddenTagged = true })).TotalCount);
    }

    [Fact]
    public async Task Unsupported_layout_is_not_migrated()
    {
        var dir = Path.Combine(_root, "ArtVault_orbidCompanion");
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        var db = Path.Combine(dir, "data", "artvault.db");
        await using (var conn = new SqliteConnection($"Data Source={db}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE TABLE arts(id INTEGER PRIMARY KEY); INSERT INTO arts(id) VALUES(1);";
            await cmd.ExecuteNonQueryAsync();
        }

        var destRoots = new FixedAppDataRootProvider(Path.Combine(_root, "dest-unsup"));
        var result = await new LegacyCopyMigrator().CopyMigrateAsync(new LegacyCopyMigrationRequest
        {
            SourceRoot = dir,
            SourceDatabasePath = db,
            DestinationProfileId = ProfileIds.Classic,
            DestinationRoots = destRoots,
            JournalDirectory = Path.Combine(_root, "journals")
        });

        Assert.False(result.Ok);
        Assert.Contains("Unsupported legacy storage", result.Error ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(ProfilePaths.For(destRoots, ProfileIds.Classic).DatabasePath));
    }

    private async Task<(string Root, string Db)> CreateExpressWithMediaAsync(string folderName, int arts)
    {
        var legacyRoot = Path.Combine(_root, "legacy", folderName + "-" + Guid.NewGuid().ToString("N")[..8]);
        var data = Path.Combine(legacyRoot, "data");
        var full = Path.Combine(data, "uploads", "full");
        Directory.CreateDirectory(full);

        var seedRoot = Path.Combine(_root, "seed-" + Guid.NewGuid().ToString("N"));
        var roots = new FixedAppDataRootProvider(seedRoot);
        var ids = new List<long>();
        await using (var session = await ProfileSession.OpenAsync(roots, ProfileIds.Classic))
        {
            await session.Games.UpsertAsync(new Game { Id = "G", Name = "Game" });
            for (var i = 0; i < arts; i++)
            {
                var id = await session.Arts.InsertAsync(new Art
                {
                    Title = "Art" + i,
                    GameId = "G",
                    AddedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    MediaExt = "webp"
                });
                ids.Add(id);
                File.WriteAllBytes(Path.Combine(full, id + ".webp"), new byte[] { 9, 8, 7, (byte)i, (byte)arts });
            }
        }

        var srcDb = ProfilePaths.For(roots, ProfileIds.Classic).DatabasePath;
        // Checkpoint seed so a file copy is self-contained (no WAL dependency).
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

        var destDb = Path.Combine(data, "artvault.db");
        File.Copy(srcDb, destDb, true);

        await using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = destDb, Mode = SqliteOpenMode.ReadOnly, Pooling = false
               }.ToString()))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM arts;";
            Assert.Equal(arts, Convert.ToInt32(await cmd.ExecuteScalarAsync()));
        }
        SqliteConnection.ClearAllPools();

        return (legacyRoot, destDb);
    }
}
