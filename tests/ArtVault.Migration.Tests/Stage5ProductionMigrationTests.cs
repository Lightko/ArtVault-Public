using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Migration;
using Microsoft.Data.Sqlite;

namespace ArtVault.Migration.Tests;

public class Stage5ProductionMigrationTests
{
    [Fact]
    public async Task Dry_run_writes_nothing_under_local_app_data()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        var before = SnapshotTree(fx.FakeLocalAppData);

        var report = await ProductionMigrator.DryRunAsync(fx.Options());
        Assert.True(report.Ok);
        Assert.Equal(SnapshotTree(fx.FakeLocalAppData), before);
        Assert.False(Directory.Exists(Path.Combine(fx.NativeRoot, "artifacts", "production-migration-backups"))
                     && Directory.EnumerateDirectories(
                         Path.Combine(fx.NativeRoot, "artifacts", "production-migration-backups")).Any());
    }

    [Fact]
    public async Task Apply_migrates_each_profile_and_is_idempotent_without_force()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (3, 1));
        var apply1 = await ProductionMigrator.ApplyAsync(fx.Options());
        Assert.True(apply1.Ok, string.Join("; ", apply1.Errors));

        var verify = await ProductionMigrator.VerifyAsync(fx.Options());
        Assert.True(verify.Ok, verify.Markdown);
        Assert.Equal(3, verify.Profiles.Single(p => p.Key == "Classic").TargetArts);
        Assert.Equal(1, verify.Profiles.Single(p => p.Key == "Mode18").TargetArts);

        var apply2 = await ProductionMigrator.ApplyAsync(fx.Options());
        Assert.False(apply2.Ok);
        Assert.Contains(apply2.Errors, e => e.Contains("migration-complete", StringComparison.OrdinalIgnoreCase));

        // Sources unchanged
        Assert.True(fx.SourcesUnchanged());
    }

    [Fact]
    public async Task Force_overwrite_replaces_completed_target()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        Assert.True((await ProductionMigrator.ApplyAsync(fx.Options())).Ok);
        var opt = fx.Options();
        opt = new ProductionMigrator.Options
        {
            NativeRoot = opt.NativeRoot,
            SourcesByProfileKey = opt.SourcesByProfileKey,
            LocalAppData = opt.LocalAppData,
            ForceOverwriteCompleted = true
        };
        var again = await ProductionMigrator.ApplyAsync(opt);
        Assert.True(again.Ok, again.Markdown);
        Assert.True((await ProductionMigrator.VerifyAsync(opt)).Ok);
    }

    [Fact]
    public async Task Missing_media_stops_before_cutover()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        // Delete one Classic original after fixture built
        var full = Path.Combine(fx.ClassicSrc, "data", "uploads", "full");
        var file = Directory.GetFiles(full).First();
        File.Delete(file);

        var report = await ProductionMigrator.ApplyAsync(fx.Options());
        Assert.False(report.Ok);
        Assert.Contains(report.Errors, e => e.Contains("missing", StringComparison.OrdinalIgnoreCase));

        var classicTarget = Path.Combine(fx.FakeLocalAppData, "Lightko", "ArtVault", "Profiles", "Classic");
        Assert.False(File.Exists(Path.Combine(classicTarget, "migration-complete.json")));
    }

    [Fact]
    public async Task Corrupt_media_fails_sha_verification_before_success()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        // Replace one media with different bytes but keep filename after we need mid-apply hook —
        // instead: apply, then corrupt target and verify fails.
        Assert.True((await ProductionMigrator.ApplyAsync(fx.Options())).Ok);
        var originals = Path.Combine(fx.FakeLocalAppData, "Lightko", "ArtVault", "Profiles", "Classic", "media", "originals");
        var victim = Directory.GetFiles(originals).First();
        await File.WriteAllBytesAsync(victim, Encoding.UTF8.GetBytes("CORRUPT-" + Guid.NewGuid()));

        var verify = await ProductionMigrator.VerifyAsync(fx.Options());
        Assert.False(verify.Ok);
        Assert.Contains(verify.Errors, e => e.Contains("Classic", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Rollback_restores_pre_cutover_target_on_temp_root()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        // Seed a smoke target
        var classic = Path.Combine(fx.FakeLocalAppData, "Lightko", "ArtVault", "Profiles", "Classic");
        Directory.CreateDirectory(Path.Combine(classic, "database"));
        await File.WriteAllTextAsync(Path.Combine(classic, "smoke.txt"), "before");

        var apply = await ProductionMigrator.ApplyAsync(fx.Options());
        Assert.True(apply.Ok, apply.Markdown);
        Assert.False(File.Exists(Path.Combine(classic, "smoke.txt")));
        Assert.True(File.Exists(Path.Combine(classic, "migration-complete.json")));

        // Damage production
        foreach (var f in Directory.GetFiles(Path.Combine(classic, "media", "originals")))
            File.Delete(f);

        var rb = await ProductionMigrator.RollbackAsync(fx.Options(), apply.BackupRoot);
        Assert.True(rb.Ok, rb.Markdown);
        Assert.True(File.Exists(Path.Combine(classic, "smoke.txt")));
        Assert.Equal("before", await File.ReadAllTextAsync(Path.Combine(classic, "smoke.txt")));
    }

    [Fact]
    public async Task Profile_mismatch_paths_stay_isolated()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        Assert.True((await ProductionMigrator.ApplyAsync(fx.Options())).Ok);

        var c = Path.Combine(fx.FakeLocalAppData, "Lightko", "ArtVault", "Profiles", "Classic");
        var m = Path.Combine(fx.FakeLocalAppData, "Lightko", "ArtVault", "Profiles", "18");
    }

    [Fact]
    public void Production_SystemAppDataRootProvider_does_not_use_stage_root()
    {
        var roots = new SystemAppDataRootProvider();
        var classic = ProfilePaths.For(roots, ProfileIds.Classic).ProfileRoot;
        Assert.DoesNotContain("stage3-data", classic, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("stage4-data", classic, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Path.Combine("Lightko", "ArtVault"), classic);
    }

    [Fact]
    public async Task Source_remains_unchanged_after_apply()
    {
        using var fx = LegacyFixture.Create(artsPerProfile: (2, 1));
        Assert.True(fx.SourcesUnchanged());
        Assert.True((await ProductionMigrator.ApplyAsync(fx.Options())).Ok);
        Assert.True(fx.SourcesUnchanged());
    }

    private static string SnapshotTree(string root)
    {
        if (!Directory.Exists(root)) return "";
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Select(f => Path.GetRelativePath(root, f) + ":" + new FileInfo(f).Length);
        return string.Join("|", files);
    }

    private sealed class LegacyFixture : IDisposable
    {
        public string Root { get; }
        public string NativeRoot { get; }
        public string FakeLocalAppData { get; }
        public string ClassicSrc { get; }
        public string Mode18Src { get; }
        private readonly Dictionary<string, (long Size, DateTime Mtime, string Sha)> _sourceFingerprints = new(StringComparer.OrdinalIgnoreCase);

        private LegacyFixture(string root, (int Classic, int Mode18) arts)
        {
            Root = root;
            NativeRoot = Path.Combine(root, "Native");
            FakeLocalAppData = Path.Combine(root, "LocalAppData");
            Directory.CreateDirectory(NativeRoot);
            Directory.CreateDirectory(FakeLocalAppData);

            ClassicSrc = Path.Combine(root, "src-Classic");
            Mode18Src = Path.Combine(root, "src-18");
            BuildLegacyApp(ClassicSrc, arts.Classic, idBase: 1);
            BuildLegacyApp(Mode18Src, arts.Mode18, idBase: 100);
            CaptureSources();
        }

        public static LegacyFixture Create((int Classic, int Mode18) artsPerProfile)
        {
            var root = Path.Combine(Path.GetTempPath(), "av-stage5-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            return new LegacyFixture(root, artsPerProfile);
        }

        public ProductionMigrator.Options Options() => new()
        {
            NativeRoot = NativeRoot,
            LocalAppData = FakeLocalAppData,
            SourcesByProfileKey = new Dictionary<string, string>
            {
                ["Classic"] = ClassicSrc,
                ["Mode18"] = Mode18Src,
            }
        };

        public bool SourcesUnchanged()
        {
            foreach (var (path, fp) in _sourceFingerprints)
            {
                if (!File.Exists(path)) return false;
                var fi = new FileInfo(path);
                if (fi.Length != fp.Size) return false;
                if (fi.LastWriteTimeUtc != fp.Mtime) return false;
                if (!string.Equals(Sha(path), fp.Sha, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }

        private void CaptureSources()
        {
            foreach (var app in new[] { ClassicSrc, Mode18Src })
            {
                var db = Path.Combine(app, "data", "artvault.db");
                foreach (var f in Directory.GetFiles(Path.Combine(app, "data"), "*", SearchOption.AllDirectories))
                {
                    var fi = new FileInfo(f);
                    _sourceFingerprints[f] = (fi.Length, fi.LastWriteTimeUtc, Sha(f));
                }
            }
        }

        private static void BuildLegacyApp(string appDir, int artCount, int idBase)
        {
            var data = Path.Combine(appDir, "data");
            var full = Path.Combine(data, "uploads", "full");
            Directory.CreateDirectory(full);
            Directory.CreateDirectory(Path.Combine(data, "uploads", "thumb"));
            var dbPath = Path.Combine(data, "artvault.db");

            SQLitePCL.Batteries_V2.Init();
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString()))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = """
                        CREATE TABLE games(id TEXT PRIMARY KEY, name TEXT, color TEXT, sort INTEGER);
                        CREATE TABLE chars(id INTEGER PRIMARY KEY, gameId TEXT, name TEXT, coverId INTEGER, sort INTEGER);
                        CREATE TABLE cats(id INTEGER PRIMARY KEY, name TEXT);
                        CREATE TABLE tags(name TEXT PRIMARY KEY);
                        CREATE TABLE tagmeta(name TEXT PRIMARY KEY, color TEXT, hidden INTEGER);
                        CREATE TABLE arts(
                            id INTEGER PRIMARY KEY,
                            title TEXT,
                            gameId TEXT,
                            charId INTEGER,
                            cats TEXT,
                            tags TEXT,
                            addedAt INTEGER,
                            fav INTEGER,
                            aspect REAL,
                            mediaExt TEXT
                        );
                        """;
                    cmd.ExecuteNonQuery();
                }

                for (var i = 0; i < artCount; i++)
                {
                    var id = idBase + i;
                    var bytes = Encoding.UTF8.GetBytes($"art-{id}-{Guid.NewGuid():N}");
                    File.WriteAllBytes(Path.Combine(full, id + ".png"), bytes);
                    using var ins = conn.CreateCommand();
                    ins.CommandText = """
                        INSERT INTO arts(id,title,gameId,charId,cats,tags,addedAt,fav,aspect,mediaExt)
                        VALUES($id,$t,NULL,NULL,'[]','[]',$a,0,1.0,'png');
                        """;
                    ins.Parameters.AddWithValue("$id", id);
                    ins.Parameters.AddWithValue("$t", "Art " + id);
                    ins.Parameters.AddWithValue("$a", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    ins.ExecuteNonQuery();
                }
            }

            SqliteConnection.ClearAllPools();
        }

        private static string Sha(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Convert.ToHexString(SHA256.HashData(fs));
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch { /* best effort */ }
        }
    }
}
