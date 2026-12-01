namespace ArtVault.Migration;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

/// <summary>Stage 5 production migration: dry-run / apply / verify / rollback with staging cutover.</summary>
public static class ProductionMigrator
{
    public sealed class Options
    {
        public required string NativeRoot { get; init; }
        public required IReadOnlyDictionary<string, string> SourcesByProfileKey { get; init; }
        public string LocalAppData { get; init; } =
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        public bool ForceOverwriteCompleted { get; init; }
    }

    public sealed class Report
    {
        public string Mode { get; set; } = "";
        public string BackupRoot { get; set; } = "";
        public string StagingRoot { get; set; } = "";
        public List<ProfileReport> Profiles { get; set; } = new();
        public bool Ok { get; set; }
        public string Markdown { get; set; } = "";
        public List<string> Errors { get; set; } = new();
    }

    public sealed class ProfileReport
    {
        public string Key { get; set; } = "";
        public string ProfileId { get; set; } = "";
        public string SourceDir { get; set; } = "";
        public string TargetDir { get; set; } = "";
        public int SourceArts { get; set; }
        public int TargetArts { get; set; }
        public int SourceGames { get; set; }
        public int TargetGames { get; set; }
        public int SourceChars { get; set; }
        public int TargetChars { get; set; }
        public int MissingMedia { get; set; }
        public int ShaMatched { get; set; }
        public int ShaTotal { get; set; }
        public string Integrity { get; set; } = "";
        public string ForeignKeys { get; set; } = "";
        public long ProfileBytes { get; set; }
        public string? Notes { get; set; }
    }

    public static async Task<Report> DryRunAsync(Options opt, CancellationToken ct = default)
    {
        var report = new Report { Mode = "dry-run", Ok = true };
        var sb = new StringBuilder();
        sb.AppendLine("# Production Migration Dry-Run");
        sb.AppendLine();
        foreach (var (key, profileId, target) in Targets(opt.LocalAppData))
        {
            if (!opt.SourcesByProfileKey.TryGetValue(key, out var src))
            {
                report.Errors.Add($"missing source for {key}");
                report.Ok = false;
                continue;
            }
            var legacyDb = Path.Combine(src, "data", "artvault.db");
            var arts = await CountLegacyAsync(legacyDb, "arts", ct).ConfigureAwait(false);
            sb.AppendLine($"- {key}: source=`{src}` → target=`{target}` arts≈{arts}");
            report.Profiles.Add(new ProfileReport
            {
                Key = key,
                ProfileId = profileId,
                SourceDir = src,
                TargetDir = target,
                SourceArts = arts
            });
        }
        sb.AppendLine();
        sb.AppendLine("No files written.");
        report.Markdown = sb.ToString();
        report.Ok = report.Errors.Count == 0;
        return report;
    }

    public static async Task<Report> ApplyAsync(Options opt, CancellationToken ct = default)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var backupRoot = Path.Combine(opt.NativeRoot, "artifacts", "production-migration-backups", stamp);
        var stagingRoot = Path.Combine(opt.LocalAppData, "Lightko", $".artvault-staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(backupRoot);
        Directory.CreateDirectory(stagingRoot);

        var report = new Report
        {
            Mode = "apply",
            BackupRoot = backupRoot,
            StagingRoot = stagingRoot
        };
        var log = new StringBuilder();
        log.AppendLine("# Production Migration Report");
        log.AppendLine();
        log.AppendLine($"**UTC:** {DateTimeOffset.UtcNow:O}");
        log.AppendLine($"**Backup:** `{backupRoot}`");
        log.AppendLine($"**Staging:** `{stagingRoot}`");
        log.AppendLine();

        try
        {
            // Refuse completed production without force
            foreach (var (key, profileId, target) in Targets(opt.LocalAppData))
            {
                var marker = Path.Combine(target, "migration-complete.json");
                if (File.Exists(marker) && !opt.ForceOverwriteCompleted)
                {
                    report.Errors.Add($"{key}: migration-complete.json exists — pass --force to replace.");
                }
            }
            if (report.Errors.Count > 0)
            {
                report.Ok = false;
                report.Markdown = log + string.Join("\n", report.Errors);
                return report;
            }

            // Backup smoke / existing targets + legacy DB/JSON (not node_modules)
            await BackupExistingTargetsAsync(opt, backupRoot, log, ct).ConfigureAwait(false);
            await BackupLegacyManifestAsync(opt, backupRoot, log, ct).ConfigureAwait(false);

            // Import into flat staging
            foreach (var (key, profileId, _) in Targets(opt.LocalAppData))
            {
                ct.ThrowIfCancellationRequested();
                if (!opt.SourcesByProfileKey.TryGetValue(key, out var src))
                {
                    report.Errors.Add($"missing source {key}");
                    continue;
                }

                log.AppendLine($"## Import {key}");
                var snap = await Stage3SnapshotImporter.ImportLegacyToFlatRootAsync(
                    profileId,
                    key,
                    src,
                    stagingRoot,
                    force: true,
                    copyLegacyThumbs: false,
                    rebuildThumbs: true,
                    ct).ConfigureAwait(false);

                log.AppendLine($"- Source arts: {snap.SourceArts}, native arts: {snap.NativeArts}");
                log.AppendLine($"- Copied originals: {snap.CopiedOriginals}, missing: {snap.MissingOriginals}");
                log.AppendLine($"- Rebuilt thumbs/covers: {snap.CopiedThumbnails}/{snap.CopiedCovers}");
                if (snap.MissingOriginals > 0)
                    report.Errors.Add($"{key}: missing originals {snap.MissingOriginals}");
            }

            if (report.Errors.Count > 0)
            {
                report.Ok = false;
                log.AppendLine();
                log.AppendLine("**STOP before cutover:** " + string.Join("; ", report.Errors));
                report.Markdown = log.ToString();
                return report;
            }

            // Verify staging + integrity
            foreach (var (key, profileId, target) in Targets(opt.LocalAppData))
            {
                var flatName = key switch
                {
                    "Mode18" => "18",
                    _ => "Classic"
                };
                var staged = Path.Combine(stagingRoot, flatName);
                var pr = await VerifyProfileAsync(key, profileId, opt.SourcesByProfileKey[key], staged, ct)
                    .ConfigureAwait(false);
                report.Profiles.Add(pr);
                log.AppendLine($"### Verify staging {key}");
                log.AppendLine($"- arts {pr.SourceArts}→{pr.TargetArts}, sha {pr.ShaMatched}/{pr.ShaTotal}");
                log.AppendLine($"- integrity={pr.Integrity}, fk={pr.ForeignKeys}, missingMedia={pr.MissingMedia}");
                if (pr.SourceArts != pr.TargetArts || pr.ShaMatched != pr.ShaTotal || pr.MissingMedia > 0 ||
                    !string.Equals(pr.Integrity, "ok", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(pr.ForeignKeys, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    report.Errors.Add($"{key}: staging verification failed");
                }
            }

            if (report.Errors.Count > 0)
            {
                report.Ok = false;
                log.AppendLine("**STOP: staging verification failed — production unchanged.**");
                report.Markdown = log.ToString();
                return report;
            }

            // Atomic cutover
            log.AppendLine();
            log.AppendLine("## Cutover");
            foreach (var (key, _, target) in Targets(opt.LocalAppData))
            {
                var flatName = key switch
                {
                    "Mode18" => "18",
                    _ => "Classic"
                };
                var staged = Path.Combine(stagingRoot, flatName);
                var rollback = Path.Combine(backupRoot, "pre-cutover-targets", key);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);

                if (Directory.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(rollback)!);
                    if (Directory.Exists(rollback)) Directory.Delete(rollback, true);
                    Directory.Move(target, rollback);
                    log.AppendLine($"- Moved existing `{target}` → `{rollback}`");
                }

                Directory.Move(staged, target);
                await File.WriteAllTextAsync(
                    Path.Combine(target, "migration-complete.json"),
                    JsonSerializer.Serialize(new
                    {
                        profile = key,
                        completedUtc = DateTimeOffset.UtcNow,
                        source = opt.SourcesByProfileKey[key],
                        backup = backupRoot
                    }, new JsonSerializerOptions { WriteIndented = true }),
                    ct).ConfigureAwait(false);
                log.AppendLine($"- Cutover `{staged}` → `{target}`");
            }

            report.Ok = true;
            log.AppendLine();
            log.AppendLine("**RESULT: SUCCESS**");
        }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Errors.Add(ex.Message);
            log.AppendLine();
            log.AppendLine("**RESULT: FAILED**");
            log.AppendLine(ex.ToString());
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingRoot))
                    Directory.Delete(stagingRoot, true);
            }
            catch { /* leftover staging is OK for resume inspection */ }
        }

        report.Markdown = log.ToString();
        return report;
    }

    public static async Task<Report> VerifyAsync(Options opt, CancellationToken ct = default)
    {
        var report = new Report { Mode = "verify", Ok = true };
        var sb = new StringBuilder();
        sb.AppendLine("# Production Verification");
        sb.AppendLine();
        foreach (var (key, profileId, target) in Targets(opt.LocalAppData))
        {
            if (!opt.SourcesByProfileKey.TryGetValue(key, out var src))
            {
                report.Errors.Add($"missing source {key}");
                continue;
            }
            var pr = await VerifyProfileAsync(key, profileId, src, target, ct).ConfigureAwait(false);
            report.Profiles.Add(pr);
            sb.AppendLine($"## {key}");
            sb.AppendLine($"- Target: `{target}`");
            sb.AppendLine($"- Arts {pr.SourceArts} → {pr.TargetArts}");
            sb.AppendLine($"- Games {pr.SourceGames} → {pr.TargetGames}");
            sb.AppendLine($"- Chars {pr.SourceChars} → {pr.TargetChars}");
            sb.AppendLine($"- SHA originals {pr.ShaMatched}/{pr.ShaTotal}");
            sb.AppendLine($"- Missing media: {pr.MissingMedia}");
            sb.AppendLine($"- Integrity: {pr.Integrity}");
            sb.AppendLine($"- Foreign keys: {pr.ForeignKeys}");
            sb.AppendLine($"- Profile bytes: {pr.ProfileBytes:N0}");
            sb.AppendLine();
            if (pr.SourceArts != pr.TargetArts || pr.ShaMatched != pr.ShaTotal || pr.MissingMedia != 0 ||
                pr.Integrity != "ok" || pr.ForeignKeys != "ok")
            {
                report.Ok = false;
                report.Errors.Add($"{key} verification mismatch");
            }
        }
        report.Markdown = sb.ToString();
        return report;
    }

    public static Task<Report> RollbackAsync(Options opt, string backupRoot, CancellationToken ct = default)
    {
        var report = new Report { Mode = "rollback", BackupRoot = backupRoot };
        var sb = new StringBuilder();
        sb.AppendLine("# Rollback");
        sb.AppendLine($"Backup: `{backupRoot}`");
        try
        {
            var pre = Path.Combine(backupRoot, "pre-cutover-targets");
            if (!Directory.Exists(pre))
            {
                // Restore schema-only smoke from smoke-backup if cutover never happened
                var smoke = Path.Combine(backupRoot, "smoke-targets");
                if (!Directory.Exists(smoke))
                    throw new DirectoryNotFoundException("No rollback material in backup.");
                pre = smoke;
            }

            foreach (var (key, _, target) in Targets(opt.LocalAppData))
            {
                var src = Path.Combine(pre, key);
                if (!Directory.Exists(src))
                {
                    sb.AppendLine($"- {key}: no backup folder (skip)");
                    continue;
                }
                if (Directory.Exists(target))
                {
                    var trash = target + ".rollback-trash-" + DateTime.UtcNow.Ticks;
                    Directory.Move(target, trash);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                CopyDirectory(src, target);
                sb.AppendLine($"- Restored {key} → `{target}`");
            }
            report.Ok = true;
            sb.AppendLine("**Rollback OK**");
        }
        catch (Exception ex)
        {
            report.Ok = false;
            report.Errors.Add(ex.Message);
            sb.AppendLine(ex.ToString());
        }
        report.Markdown = sb.ToString();
        return Task.FromResult(report);
    }

    private static IEnumerable<(string Key, string ProfileId, string Target)> Targets(string localAppData)
    {
        yield return ("Classic", ProfileIds.Classic,
            Path.Combine(localAppData, "Lightko", "ArtVault", "Profiles", "Classic"));
        yield return ("Mode18", ProfileIds.Mode18,
            Path.Combine(localAppData, "Lightko", "ArtVault", "Profiles", "18"));
    }

    private static async Task BackupExistingTargetsAsync(Options opt, string backupRoot, StringBuilder log, CancellationToken ct)
    {
        var smoke = Path.Combine(backupRoot, "smoke-targets");
        Directory.CreateDirectory(smoke);
        foreach (var (key, _, target) in Targets(opt.LocalAppData))
        {
            if (!Directory.Exists(target)) continue;
            var dest = Path.Combine(smoke, key);
            CopyDirectory(target, dest);
            log.AppendLine($"- Backed up existing target {key} → `{dest}`");
        }
        await Task.CompletedTask;
    }

    private static async Task BackupLegacyManifestAsync(Options opt, string backupRoot, StringBuilder log, CancellationToken ct)
    {
        var manifest = new Dictionary<string, object>();
        foreach (var (key, src) in opt.SourcesByProfileKey)
        {
            var db = Path.Combine(src, "data", "artvault.db");
            var entry = new Dictionary<string, object?>
            {
                ["source"] = src,
                ["dbExists"] = File.Exists(db),
                ["dbBytes"] = File.Exists(db) ? new FileInfo(db).Length : 0,
                ["dbMtimeUtc"] = File.Exists(db) ? new FileInfo(db).LastWriteTimeUtc : null,
                ["wal"] = File.Exists(db + "-wal"),
                ["shm"] = File.Exists(db + "-shm")
            };
            if (File.Exists(db))
            {
                var tmp = Path.Combine(backupRoot, "legacy-db", key + ".db");
                Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
                await BackupSqliteAsync(db, tmp, ct).ConfigureAwait(false);
                entry["backupDb"] = tmp;
                entry["backupSha256"] = Sha256File(tmp);
            }
            // Copy small JSON configs if present
            foreach (var name in new[] { "package.json" })
            {
                var p = Path.Combine(src, name);
                if (!File.Exists(p)) continue;
                var dest = Path.Combine(backupRoot, "legacy-meta", key, name);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(p, dest, true);
            }
            manifest[key] = entry;
            log.AppendLine($"- Legacy DB backup for {key}");
        }
        await File.WriteAllTextAsync(
            Path.Combine(backupRoot, "manifest.json"),
            JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }),
            ct).ConfigureAwait(false);
    }

    private static async Task<ProfileReport> VerifyProfileAsync(
        string key, string profileId, string sourceDir, string targetDir, CancellationToken ct)
    {
        var pr = new ProfileReport
        {
            Key = key,
            ProfileId = profileId,
            SourceDir = sourceDir,
            TargetDir = targetDir
        };
        var legacyDb = Path.Combine(sourceDir, "data", "artvault.db");
        pr.SourceArts = await CountLegacyAsync(legacyDb, "arts", ct).ConfigureAwait(false);
        pr.SourceGames = await CountLegacyAsync(legacyDb, "games", ct).ConfigureAwait(false);
        pr.SourceChars = await CountLegacyAsync(legacyDb, "chars", ct).ConfigureAwait(false);

        var nativeDb = Path.Combine(targetDir, "database", "artvault.db");
        if (!File.Exists(nativeDb))
        {
            pr.Notes = "native db missing";
            return pr;
        }

        pr.TargetArts = await CountNativeAsync(nativeDb, "arts", ct).ConfigureAwait(false);
        pr.TargetGames = await CountNativeAsync(nativeDb, "games", ct).ConfigureAwait(false);
        pr.TargetChars = await CountNativeAsync(nativeDb, "characters", ct).ConfigureAwait(false);
        pr.Integrity = await PragmaAsync(nativeDb, "PRAGMA integrity_check;", ct).ConfigureAwait(false);
        pr.ForeignKeys = await ForeignKeyCheckAsync(nativeDb, ct).ConfigureAwait(false);

        // SHA all originals by art id
        var fullDir = Path.Combine(sourceDir, "data", "uploads", "full");
        var originals = Path.Combine(targetDir, "media", "originals");
        var srcById = IndexMediaByArtId(fullDir);
        var dstById = IndexMediaByArtId(originals);
        foreach (var (id, srcPath) in srcById)
        {
            pr.ShaTotal++;
            if (!dstById.TryGetValue(id, out var dstPath))
            {
                pr.MissingMedia++;
                continue;
            }
            if (string.Equals(Sha256File(srcPath), Sha256File(dstPath), StringComparison.OrdinalIgnoreCase))
                pr.ShaMatched++;
        }
        foreach (var id in dstById.Keys)
            if (!srcById.ContainsKey(id))
                pr.Notes = (pr.Notes ?? "") + $" orphan-original:{id};";

        if (Directory.Exists(targetDir))
            pr.ProfileBytes = DirSize(targetDir);

        return pr;
    }

    private static Dictionary<long, string> IndexMediaByArtId(string dir)
    {
        var map = new Dictionary<long, string>();
        if (!Directory.Exists(dir)) return map;
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileNameWithoutExtension(f);
            if (long.TryParse(name, out var id))
                map[id] = f;
        }
        return map;
    }

    private static async Task<int> CountLegacyAsync(string db, string table, CancellationToken ct)
    {
        if (!File.Exists(db)) return -1;
        var tmp = Path.Combine(Path.GetTempPath(), "av-cnt-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await BackupSqliteAsync(db, tmp, ct).ConfigureAwait(false);
            return await CountNativeAsync(tmp, table, ct).ConfigureAwait(false);
        }
        catch { return -1; }
        finally { try { File.Delete(tmp); } catch { } }
    }

    private static async Task<int> CountNativeAsync(string db, string table, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        try { return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)); }
        catch { return -1; }
    }

    private static async Task<string> PragmaAsync(string db, string sql, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var o = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return o?.ToString() ?? "";
    }

    private static async Task<string> ForeignKeyCheckAsync(string db, CancellationToken ct)
    {
        await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_key_check;";
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? "FAIL" : "ok";
    }

    private static async Task BackupSqliteAsync(string sourceDb, string destDb, CancellationToken ct)
    {
        SQLitePCL.Batteries_V2.Init();
        var srcCs = new SqliteConnectionStringBuilder { DataSource = sourceDb, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
        var dstCs = new SqliteConnectionStringBuilder { DataSource = destDb, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        await using var src = new SqliteConnection(srcCs);
        await using var dst = new SqliteConnection(dstCs);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await dst.OpenAsync(ct).ConfigureAwait(false);
        src.BackupDatabase(dst);
    }

    private static void CopyDirectory(string src, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, dir)));
        }
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(src, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private static long DirSize(string dir) =>
        Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    private static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
