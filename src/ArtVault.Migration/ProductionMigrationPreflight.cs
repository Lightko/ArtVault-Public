namespace ArtVault.Migration;

using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

/// <summary>Stage 5 Phase A — read-only preflight. Never writes to LocalAppData or mutates legacy sources.</summary>
public static class ProductionMigrationPreflight
{
    public sealed class Result
    {
        public bool CanProceed { get; set; }
        public bool SourcesDiverge { get; set; }
        public bool ProductionHasRealData { get; set; }
        public bool InsufficientDisk { get; set; }
        public bool LegacyPortsBusy { get; set; }
        public bool LegacyExpressLikelyRunning { get; set; }
        public string Markdown { get; set; } = "";
        public List<string> StopReasons { get; set; } = new();
        public Dictionary<string, string> ChosenSources { get; set; } = new(StringComparer.Ordinal);
    }

    public sealed record SourcePair(string ProfileKey, string ProfileId, string OriginalDir, string AuditDir);

    public static async Task<Result> RunAsync(
        string originalsRoot,
        string auditRoot,
        string localAppData,
        CancellationToken ct = default)
    {
        var pairs = new SourcePair[]
        {
            new("Classic", "artvault.classic",
                Path.Combine(originalsRoot, "ArtVault"),
                Path.Combine(auditRoot, "ArtVault_Classic")),
            new("Mode18", "artvault.18",
                Path.Combine(originalsRoot, "ArtVault_18"),
                Path.Combine(auditRoot, "ArtVault_18")),
        };

        var sb = new StringBuilder();
        var result = new Result();
        void L(string s) => sb.AppendLine(s);

        L("# Production Migration Preflight — Stage 5");
        L("");
        L($"**Date (UTC):** {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z");
        L($"**Originals root:** `{originalsRoot}`");
        L($"**Audit root:** `{auditRoot}`");
        L($"**LocalAppData:** `{localAppData}`");
        L("");
        L("Read-only: no writes to production or legacy sources.");
        L("");

        // ── Processes / ports ──
        L("## Runtime locks");
        var ports = new[] { 3847, 3848, 3849 };
        var busy = new List<int>();
        foreach (var p in ports)
        {
            var listeners = IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Any(ep => ep.Port == p);
            if (listeners) busy.Add(p);
            L($"- Port {p}: {(listeners ? "IN USE" : "free")}");
        }
        result.LegacyPortsBusy = busy.Count > 0;

        var expressLikely = false;
        try
        {
            foreach (var proc in Process.GetProcessesByName("node"))
            {
                string? path = null;
                try { path = proc.MainModule?.FileName; } catch { /* access */ }
                if (path is not null &&
                    (path.Contains("ArtVault", StringComparison.OrdinalIgnoreCase) ||
                     path.Contains("Инструменты", StringComparison.OrdinalIgnoreCase)))
                {
                    expressLikely = true;
                    L($"- Suspicious node process: pid={proc.Id} path={path}");
                }
            }
        }
        catch { /* ignore */ }
        result.LegacyExpressLikelyRunning = expressLikely;
        if (!expressLikely)
            L("- No ArtVault-related node.exe detected (Cursor helper node processes ignored).");
        L("");

        if (result.LegacyPortsBusy)
        {
            result.StopReasons.Add("Legacy ports 3847–3849 in use — stop Express before migration.");
        }

        // ── Probe each pair ──
        L("## Source inventory");
        L("");
        var divergences = new List<string>();
        long totalMediaBytes = 0;

        foreach (var pair in pairs)
        {
            ct.ThrowIfCancellationRequested();
            L($"### {pair.ProfileKey} (`{pair.ProfileId}`)");
            var orig = await ProbeLegacyAsync(pair.OriginalDir, ct).ConfigureAwait(false);
            var audit = await ProbeLegacyAsync(pair.AuditDir, ct).ConfigureAwait(false);

            L("");
            L("| Field | Original | Audit copy |");
            L("|---|---|---|");
            L($"| Path | `{pair.OriginalDir}` | `{pair.AuditDir}` |");
            L($"| Exists | {orig.Exists} | {audit.Exists} |");
            L($"| DB path | `{orig.DbPath}` | `{audit.DbPath}` |");
            L($"| DB size | {orig.DbBytes:N0} | {audit.DbBytes:N0} |");
            L($"| DB mtime UTC | {orig.DbMtimeUtc:yyyy-MM-dd HH:mm:ss} | {audit.DbMtimeUtc:yyyy-MM-dd HH:mm:ss} |");
            L($"| WAL | {orig.WalBytes:N0} B / exists={orig.WalExists} | {audit.WalBytes:N0} B / exists={audit.WalExists} |");
            L($"| SHM | exists={orig.ShmExists} | exists={audit.ShmExists} |");
            L($"| Consistent DB SHA-256 (backup) | `{Short(orig.DbContentSha)}` | `{Short(audit.DbContentSha)}` |");
            L($"| arts | {orig.Arts} | {audit.Arts} |");
            L($"| games | {orig.Games} | {audit.Games} |");
            L($"| chars | {orig.Chars} | {audit.Chars} |");
            L($"| folders | {orig.Folders} | {audit.Folders} |");
            L($"| tags | {orig.Tags} | {audit.Tags} |");
            L($"| art_tags | {orig.ArtTags} | {audit.ArtTags} |");
            L($"| art_folders | {orig.ArtFolders} | {audit.ArtFolders} |");
            L($"| favorites | {orig.Favorites} | {audit.Favorites} |");
            L($"| media files (full) | {orig.MediaFiles} | {audit.MediaFiles} |");
            L($"| media bytes | {orig.MediaBytes:N0} | {audit.MediaBytes:N0} |");
            if (orig.Exists && audit.Exists)
                await CompareMediaShaAsync(orig, audit, ct).ConfigureAwait(false);
            L($"| media SHA matched | {orig.MediaShaMatched}/{orig.MediaShaCompared} | (same set) |");
            L($"| Notes | {Escape(orig.Notes)} | {Escape(audit.Notes)} |");
            L("");

            totalMediaBytes += Math.Max(orig.MediaBytes, audit.MediaBytes);

            var same =
                orig.Exists && audit.Exists &&
                string.Equals(orig.DbContentSha, audit.DbContentSha, StringComparison.OrdinalIgnoreCase) &&
                orig.Arts == audit.Arts &&
                orig.Games == audit.Games &&
                orig.Chars == audit.Chars &&
                orig.Folders == audit.Folders &&
                orig.MediaFiles == audit.MediaFiles &&
                orig.MediaShaMatched == orig.MediaShaCompared &&
                orig.MediaShaCompared > 0;

            // If media compare partial but DB identical and counts match — treat as match if all compared matched
            if (orig.Exists && audit.Exists &&
                string.Equals(orig.DbContentSha, audit.DbContentSha, StringComparison.OrdinalIgnoreCase) &&
                orig.Arts == audit.Arts && orig.MediaFiles == audit.MediaFiles &&
                (orig.MediaShaCompared == 0 || orig.MediaShaMatched == orig.MediaShaCompared))
            {
                same = true;
            }

            if (!orig.Exists && !audit.Exists)
            {
                divergences.Add($"{pair.ProfileKey}: both sources missing");
                L($"**Status:** BOTH MISSING — cannot migrate this profile.");
            }
            else if (!orig.Exists)
            {
                result.ChosenSources[pair.ProfileKey] = pair.AuditDir;
                L($"**Chosen source:** audit copy (original missing).");
            }
            else if (!audit.Exists)
            {
                result.ChosenSources[pair.ProfileKey] = pair.OriginalDir;
                L($"**Chosen source:** original (audit missing).");
            }
            else if (same)
            {
                // Prefer newer mtime if equal content; else original as SoT
                var chosen = orig.DbMtimeUtc >= audit.DbMtimeUtc ? pair.OriginalDir : pair.AuditDir;
                // Content equal → prefer original path as SoT for documentation
                chosen = pair.OriginalDir;
                result.ChosenSources[pair.ProfileKey] = chosen;
                L($"**Status:** MATCH — source of truth: `{chosen}` (content identical; original preferred).");
            }
            else
            {
                result.SourcesDiverge = true;
                divergences.Add($"{pair.ProfileKey}: original vs audit diverge (DB SHA / counts / media)");
                L("**Status:** DIVERGE — automatic merge disabled. User must choose source of truth.");
                L("");
                L("Difference detail:");
                if (!string.Equals(orig.DbContentSha, audit.DbContentSha, StringComparison.OrdinalIgnoreCase))
                    L($"- DB content SHA differs");
                if (orig.Arts != audit.Arts) L($"- arts {orig.Arts} vs {audit.Arts}");
                if (orig.MediaFiles != audit.MediaFiles) L($"- media files {orig.MediaFiles} vs {audit.MediaFiles}");
                if (orig.MediaShaCompared > 0 && orig.MediaShaMatched != orig.MediaShaCompared)
                    L($"- media SHA mismatches: {orig.MediaShaCompared - orig.MediaShaMatched}");
                if (orig.DbMtimeUtc != audit.DbMtimeUtc)
                    L($"- DB mtime differs by {(orig.DbMtimeUtc - audit.DbMtimeUtc).TotalHours:N1} hours");
            }
            L("");
        }

        // ── LocalAppData ──
        L("## Existing LocalAppData");
        var prodClassic = Path.Combine(localAppData, "Lightko", "ArtVault", "Profiles", "Classic");
        var prod18 = Path.Combine(localAppData, "Lightko", "ArtVault", "Profiles", "18");
        foreach (var (name, path) in new[] { ("Classic", prodClassic), ("18", prod18) })
        {
            var probe = ProbeProduction(path);
            L($"### Production {name}");
            L($"- Path: `{path}`");
            L($"- Exists: {probe.Exists}");
            if (probe.Exists)
            {
                L($"- Total bytes: {probe.TotalBytes:N0}");
                L($"- DB bytes: {probe.DbBytes:N0}");
                L($"- Arts (native schema): {probe.Arts}");
                L($"- Media files: {probe.MediaFiles}");
                L($"- Classification: {probe.Classification}");
                if (probe.Classification == "real-data")
                {
                    result.ProductionHasRealData = true;
                    result.StopReasons.Add($"Production {name} contains real data — will not overwrite without explicit handling.");
                }
            }
            L("");
        }

        // ── Disk space ──
        L("## Disk space");
        var targetRoot = Path.GetPathRoot(Path.Combine(localAppData, "Lightko")) ?? "C:\\";
        var drive = new DriveInfo(targetRoot);
        var free = drive.IsReady ? drive.AvailableFreeSpace : 0L;
        // Need: media + staging copy + backup + thumbs (~1.5x media) + 2GB reserve
        var need = (long)(totalMediaBytes * 3.5) + 2L * 1024 * 1024 * 1024;
        L($"- Drive: `{targetRoot}` free={free / (1024.0 * 1024 * 1024):N2} GB");
        L($"- Peak legacy media (max of pair): {totalMediaBytes / (1024.0 * 1024 * 1024):N2} GB");
        L($"- Required estimate (media×3.5 + 2 GB): {need / (1024.0 * 1024 * 1024):N2} GB");
        result.InsufficientDisk = free < need;
        if (result.InsufficientDisk)
            result.StopReasons.Add("Insufficient free disk space for staging+backup+thumbs.");
        L($"- Space check: {(result.InsufficientDisk ? "FAIL" : "PASS")}");
        L("");

        // ── Decision ──
        L("## Decision");
        if (result.SourcesDiverge)
        {
            result.CanProceed = false;
            result.StopReasons.Add("Sources diverge — user must choose source of truth per profile.");
            L("**STOP:** sources diverge. No production writes.");
            L("");
            L("Divergences:");
            foreach (var d in divergences) L($"- {d}");
            L("");
            L("Reply with explicit choice per profile, e.g.:");
            L("- Classic: original | audit");
            L("- Mode18: original | audit");
        }
        else if (result.StopReasons.Count > 0)
        {
            result.CanProceed = false;
            L("**STOP:**");
            foreach (var r in result.StopReasons) L($"- {r}");
        }
        else
        {
            result.CanProceed = true;
            L("**GO:** sources agree (or single source). Production targets are empty/schema-only smoke.");
            L("");
            L("Chosen sources:");
            foreach (var kv in result.ChosenSources)
                L($"- {kv.Key}: `{kv.Value}`");
        }

        result.Markdown = sb.ToString();
        return result;
    }

    private static string Short(string? sha) =>
        string.IsNullOrEmpty(sha) ? "(none)" : (sha.Length <= 16 ? sha : sha[..16] + "…");

    private static string Escape(string? s) =>
        string.IsNullOrWhiteSpace(s) ? "—" : s.Replace("|", "/", StringComparison.Ordinal);

    private sealed class LegacyProbe
    {
        public bool Exists;
        public string DbPath = "";
        public long DbBytes;
        public DateTime DbMtimeUtc;
        public bool WalExists;
        public long WalBytes;
        public bool ShmExists;
        public string? DbContentSha;
        public int Arts, Games, Chars, Folders, Tags, ArtTags, ArtFolders, Favorites;
        public int MediaFiles;
        public long MediaBytes;
        public int MediaShaCompared;
        public int MediaShaMatched;
        public string? Notes;
        public string FullDir = "";
    }

    private static async Task<LegacyProbe> ProbeLegacyAsync(string appDir, CancellationToken ct)
    {
        var p = new LegacyProbe { Exists = Directory.Exists(appDir) };
        if (!p.Exists) { p.Notes = "directory missing"; return p; }

        var db = Path.Combine(appDir, "data", "artvault.db");
        p.DbPath = db;
        if (!File.Exists(db)) { p.Notes = "data/artvault.db missing"; return p; }

        var fi = new FileInfo(db);
        p.DbBytes = fi.Length;
        p.DbMtimeUtc = fi.LastWriteTimeUtc;
        p.WalExists = File.Exists(db + "-wal");
        p.ShmExists = File.Exists(db + "-shm");
        if (p.WalExists) p.WalBytes = new FileInfo(db + "-wal").Length;

        p.FullDir = Path.Combine(appDir, "data", "uploads", "full");
        if (Directory.Exists(p.FullDir))
        {
            var files = Directory.GetFiles(p.FullDir, "*", SearchOption.AllDirectories);
            p.MediaFiles = files.Length;
            p.MediaBytes = files.Sum(f => new FileInfo(f).Length);
        }

        // Consistent content via sqlite backup API into temp (does not mutate source)
        var tmp = Path.Combine(Path.GetTempPath(), "av-preflight-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await SqliteBackupToAsync(db, tmp, ct).ConfigureAwait(false);
            p.DbContentSha = Sha256File(tmp);
            await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = tmp,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString());
            await conn.OpenAsync(ct).ConfigureAwait(false);
            p.Arts = await ScalarAsync(conn, "SELECT COUNT(*) FROM arts", ct).ConfigureAwait(false);
            p.Games = await ScalarAsync(conn, "SELECT COUNT(*) FROM games", ct).ConfigureAwait(false);
            // Legacy Express schema uses chars/cats; native uses characters/folders.
            p.Chars = await TableCountAsync(conn, "chars", "characters", ct).ConfigureAwait(false);
            p.Folders = await TableCountAsync(conn, "cats", "folders", ct).ConfigureAwait(false);
            p.Tags = await ScalarAsync(conn, "SELECT COUNT(*) FROM tags", ct).ConfigureAwait(false);
            p.ArtTags = await TableCountAsync(conn, "art_tags", null, ct).ConfigureAwait(false);
            p.ArtFolders = await TableCountAsync(conn, "art_cats", "art_folders", ct).ConfigureAwait(false);
            p.Favorites = await TryFavCountAsync(conn, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            p.Notes = "probe error: " + ex.Message;
            // Fallback: direct read-only counts
            try
            {
                await using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = db,
                    Mode = SqliteOpenMode.ReadOnly
                }.ToString());
                await conn.OpenAsync(ct).ConfigureAwait(false);
                p.Arts = await ScalarAsync(conn, "SELECT COUNT(*) FROM arts", ct).ConfigureAwait(false);
            }
            catch (Exception ex2)
            {
                p.Notes += " | " + ex2.Message;
            }
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }

        return p;
    }

    private static async Task CompareMediaShaAsync(LegacyProbe a, LegacyProbe b, CancellationToken ct)
    {
        // filled by caller after both probes — compare by relative file name
        if (!Directory.Exists(a.FullDir) || !Directory.Exists(b.FullDir)) return;
        var aFiles = Directory.GetFiles(a.FullDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(a.FullDir, f).Replace('\\', '/'), f => f, StringComparer.OrdinalIgnoreCase);
        var bFiles = Directory.GetFiles(b.FullDir, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(b.FullDir, f).Replace('\\', '/'), f => f, StringComparer.OrdinalIgnoreCase);

        var keys = aFiles.Keys.Intersect(bFiles.Keys, StringComparer.OrdinalIgnoreCase).OrderBy(k => k).ToList();
        // Full compare if ≤5000 files; else sample all + hash all if Classic size OK
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            a.MediaShaCompared++;
            if (string.Equals(Sha256File(aFiles[key]), Sha256File(bFiles[key]), StringComparison.OrdinalIgnoreCase))
                a.MediaShaMatched++;
        }
    }

    private static async Task SqliteBackupToAsync(string sourceDb, string destDb, CancellationToken ct)
    {
        var srcCs = new SqliteConnectionStringBuilder { DataSource = sourceDb, Mode = SqliteOpenMode.ReadOnly }.ToString();
        var dstCs = new SqliteConnectionStringBuilder { DataSource = destDb, Mode = SqliteOpenMode.ReadWriteCreate }.ToString();
        await using (var src = new SqliteConnection(srcCs))
        await using (var dst = new SqliteConnection(dstCs))
        {
            await src.OpenAsync(ct).ConfigureAwait(false);
            await dst.OpenAsync(ct).ConfigureAwait(false);
            src.BackupDatabase(dst);
            await using (var ck = dst.CreateCommand())
            {
                ck.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                try { await ck.ExecuteNonQueryAsync(ct).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
        // Connections disposed — dest file unlocked for hashing.
    }

    private static async Task<int> ScalarAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            var o = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return Convert.ToInt32(o);
        }
        catch
        {
            return -1;
        }
    }

    private static async Task<int> TableCountAsync(SqliteConnection conn, string primary, string? alt, CancellationToken ct)
    {
        var n = await ScalarAsync(conn, $"SELECT COUNT(*) FROM {primary}", ct).ConfigureAwait(false);
        if (n >= 0) return n;
        if (alt is not null)
            return await ScalarAsync(conn, $"SELECT COUNT(*) FROM {alt}", ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<int> TryFavCountAsync(SqliteConnection conn, CancellationToken ct)
    {
        foreach (var sql in new[]
                 {
                     "SELECT COUNT(*) FROM arts WHERE fav!=0",
                     "SELECT COUNT(*) FROM arts WHERE favorite!=0"
                 })
        {
            var n = await ScalarAsync(conn, sql, ct).ConfigureAwait(false);
            if (n >= 0) return n;
        }
        return 0;
    }

    private sealed class ProdProbe
    {
        public bool Exists;
        public long TotalBytes;
        public long DbBytes;
        public int Arts;
        public int MediaFiles;
        public string Classification = "missing";
    }

    private static ProdProbe ProbeProduction(string root)
    {
        var p = new ProdProbe { Exists = Directory.Exists(root) };
        if (!p.Exists) return p;
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
        p.TotalBytes = files.Sum(f => new FileInfo(f).Length);
        var db = Path.Combine(root, "database", "artvault.db");
        if (File.Exists(db)) p.DbBytes = new FileInfo(db).Length;
        var media = Path.Combine(root, "media", "originals");
        if (Directory.Exists(media))
            p.MediaFiles = Directory.GetFiles(media, "*", SearchOption.AllDirectories).Length;
        try
        {
            if (File.Exists(db))
            {
                using var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = db,
                    Mode = SqliteOpenMode.ReadOnly
                }.ToString());
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM arts";
                p.Arts = Convert.ToInt32(cmd.ExecuteScalar());
            }
        }
        catch { p.Arts = -1; }

        // schema-only smoke: tiny db (~4KB), 0 arts, 0 media
        if (p.Arts <= 0 && p.MediaFiles == 0 && p.DbBytes <= 64 * 1024)
            p.Classification = "schema-only-smoke";
        else if (p.Arts > 0 || p.MediaFiles > 0 || p.TotalBytes > 1_000_000)
            p.Classification = "real-data";
        else
            p.Classification = "unknown-small";
        return p;
    }

    private static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
