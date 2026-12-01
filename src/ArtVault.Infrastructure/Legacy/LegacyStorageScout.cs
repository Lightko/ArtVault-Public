namespace ArtVault.Infrastructure.Legacy;

using System.Security.Cryptography;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

/// <summary>
/// Production ArtVault (Classic / 16+ / 18+) legacy storage discovery.
/// Never mutates candidates; never hardcodes machine-specific data roots.
/// </summary>
public sealed class LegacyStorageScout : ILegacyStorageScout
{
    private static readonly byte[] SqliteHeader = "SQLite format 3\0"u8.ToArray();

    private static readonly HashSet<string> ExcludedDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData",
        "$Recycle.Bin", "System Volume Information", "WebView2", "EBWebView",
        "bin", "obj", "node_modules", ".git", ".vs", "Recovery", "PerfLogs"
    };

    public async Task<IReadOnlyList<LegacyVaultReport>> QuickSearchAsync(
        LegacyScoutOptions options, CancellationToken ct = default)
    {
        var seeds = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try { seeds.Add(Path.GetFullPath(p)); } catch { /* ignore */ }
        }

        Add(options.BootstrapDataRoot);
        Add(options.BootstrapLastKnownValidRoot);
        foreach (var e in options.ExtraCandidateRoots) Add(e);

        var localAv = Path.Combine(options.LocalAppData, "Lightko", "ArtVault");
        Add(localAv);
        Add(Path.Combine(localAv, "Profiles", "Classic"));
        Add(Path.Combine(localAv, "Profiles", "16"));
        Add(Path.Combine(localAv, "Profiles", "18"));

        if (!string.IsNullOrWhiteSpace(options.InstallPath))
        {
            Add(options.InstallPath);
            var parent = Path.GetDirectoryName(options.InstallPath);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Add(parent);
                foreach (var name in KnownLegacyFolderNames())
                    Add(Path.Combine(parent, name));
            }
        }

        Add(InstallerPathHints.DefaultInstallPath(AppKind.ArtVault));
        var programs = Path.Combine(options.LocalAppData, "Programs");
        if (Directory.Exists(programs))
        {
            foreach (var name in KnownLegacyFolderNames())
                Add(Path.Combine(programs, name));
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(programs))
                {
                    ct.ThrowIfCancellationRequested();
                    var leaf = Path.GetFileName(dir);
                    if (LooksLikeArtVaultFolderName(leaf))
                        Add(dir);
                }
            }
            catch { /* skip inaccessible */ }
        }

        // Limited safe scan: fixed local drives, depth 3, only folder-name heuristics.
        if (options.EnableLimitedDriveScan)
        {
            foreach (var drive in SafeFixedDriveRoots())
            {
                ct.ThrowIfCancellationRequested();
                await CollectShallowNamedCandidatesAsync(drive, maxDepth: 3, seeds, options, ct)
                    .ConfigureAwait(false);
            }
        }

        return await ProbeManyAsync(seeds, options, ct).ConfigureAwait(false);
    }

    public Task<LegacyVaultReport?> ProbeFolderAsync(
        string folderPath, LegacyScoutOptions options, CancellationToken ct = default) =>
        ProbeRootAsync(folderPath, options, ct);

    public async Task<LegacyVaultReport?> ProbeDatabaseFileAsync(
        string databasePath, LegacyScoutOptions options, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(databasePath) || !File.Exists(databasePath))
            return null;

        var fullDb = Path.GetFullPath(databasePath);
        var dir = Path.GetDirectoryName(fullDb)!;
        // Express: …/data/artvault.db → root is parent of data
        // Native: …/database/artvault.db → root is parent of database
        string root;
        var parentName = Path.GetFileName(dir);
        if (parentName.Equals("data", StringComparison.OrdinalIgnoreCase) ||
            parentName.Equals("database", StringComparison.OrdinalIgnoreCase))
            root = Path.GetDirectoryName(dir) ?? dir;
        else
            root = dir;

        var report = await ProbeRootAsync(root, options, ct).ConfigureAwait(false);
        if (report is not null) return report;

        // Fallback: treat the file itself as a lone DB candidate.
        return await BuildReportAsync(root, fullDb, options, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<LegacyVaultReport>> FullDiskScanAsync(
        LegacyDiskScanOptions scanOptions,
        IProgress<LegacyScanProgress>? progress,
        CancellationToken ct = default)
    {
        var found = new List<string>();
        var visited = 0;
        var seenInodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var drive in scanOptions.DriveRoots)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(drive) || !Directory.Exists(drive)) continue;
            try
            {
                var di = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(drive)) ?? drive);
                if (!scanOptions.IncludeNetwork && di.DriveType == DriveType.Network) continue;
                if (!scanOptions.IncludeRemovable && di.DriveType is DriveType.Removable or DriveType.CDRom)
                    continue;
            }
            catch { /* proceed cautiously */ }

            await WalkAsync(
                Path.GetFullPath(drive),
                depth: 0,
                scanOptions.MaxDepth,
                scanOptions.Scout,
                found,
                seenInodes,
                () =>
                {
                    visited++;
                    progress?.Report(new LegacyScanProgress
                    {
                        CurrentPath = drive,
                        CandidatesFound = found.Count,
                        DirectoriesVisited = visited
                    });
                },
                ct).ConfigureAwait(false);
        }

        return await ProbeManyAsync(found, scanOptions.Scout, ct).ConfigureAwait(false);
    }

    private async Task WalkAsync(
        string dir,
        int depth,
        int maxDepth,
        LegacyScoutOptions options,
        List<string> found,
        HashSet<string> seenInodes,
        Action onVisit,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        onVisit();

        string canonical;
        try { canonical = CanonicalPath(dir); }
        catch { return; }

        if (!seenInodes.Add(canonical)) return;
        if (IsExcludedPath(canonical, options)) return;

        try
        {
            if (LooksLikeLegacyRoot(dir))
                found.Add(canonical);

            if (depth >= maxDepth) return;

            foreach (var child in Directory.EnumerateDirectories(dir))
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(child);
                if (ExcludedDirNames.Contains(name)) continue;
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;

                FileAttributes attrs;
                try { attrs = File.GetAttributes(child); }
                catch { continue; }

                // Skip reparse points after recording canonical to avoid junction loops.
                if ((attrs & FileAttributes.ReparsePoint) != 0)
                {
                    try
                    {
                        var targetCanon = CanonicalPath(child);
                        if (!seenInodes.Add(targetCanon)) continue;
                        if (LooksLikeLegacyRoot(child))
                            found.Add(targetCanon);
                    }
                    catch { /* inaccessible junction */ }
                    continue;
                }

                await WalkAsync(child, depth + 1, maxDepth, options, found, seenInodes, onVisit, ct)
                    .ConfigureAwait(false);
            }
        }
        catch (UnauthorizedAccessException) { /* skip */ }
        catch (IOException) { /* skip */ }
    }

    private async Task CollectShallowNamedCandidatesAsync(
        string root, int maxDepth, List<string> seeds, LegacyScoutOptions options, CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (path, depth) = queue.Dequeue();
            string canon;
            try { canon = CanonicalPath(path); }
            catch { continue; }
            if (!seen.Add(canon)) continue;
            if (IsExcludedPath(canon, options)) continue;

            var leaf = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (LooksLikeArtVaultFolderName(leaf) || LooksLikeLegacyRoot(path))
                seeds.Add(canon);

            if (depth >= maxDepth) continue;
            try
            {
                foreach (var child in Directory.EnumerateDirectories(path))
                {
                    var name = Path.GetFileName(child);
                    if (ExcludedDirNames.Contains(name)) continue;
                    FileAttributes attrs;
                    try { attrs = File.GetAttributes(child); }
                    catch { continue; }
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    queue.Enqueue((child, depth + 1));
                }
            }
            catch { /* skip */ }
        }
        await Task.CompletedTask;
    }

    private async Task<IReadOnlyList<LegacyVaultReport>> ProbeManyAsync(
        IEnumerable<string> roots, LegacyScoutOptions options, CancellationToken ct)
    {
        var byDb = new Dictionary<string, LegacyVaultReport>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var report = await ProbeRootAsync(root, options, ct).ConfigureAwait(false);
            if (report is null) continue;
            var key = CanonicalPath(report.DatabasePath);
            if (byDb.ContainsKey(key)) continue;
            byDb[key] = report;
        }
        return byDb.Values
            .OrderByDescending(r => r.ArtCount ?? 0)
            .ThenBy(r => r.RootPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task<LegacyVaultReport?> ProbeRootAsync(
        string rootPath, LegacyScoutOptions options, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rootPath)) return null;
        string root;
        try { root = CanonicalPath(rootPath); }
        catch { return null; }
        if (!Directory.Exists(root)) return null;
        if (IsExcludedPath(root, options)) return null;

        // Collection root with Profiles/*
        var classicDb = Path.Combine(root, "Profiles", "Classic", "database", "artvault.db");
        if (File.Exists(classicDb) || Directory.Exists(Path.Combine(root, "Profiles")))
        {
            var profiles = new List<string>();
            foreach (var (label, id) in new[] { ("Classic", ProfileIds.Classic), ("16", ProfileIds.Mode16), ("18", ProfileIds.Mode18) })
            {
                var db = Path.Combine(root, "Profiles", label, "database", "artvault.db");
                if (File.Exists(db)) profiles.Add(id);
            }
            if (profiles.Count > 0)
            {
                var firstDb = Path.Combine(root, "Profiles",
                    profiles[0] == ProfileIds.Mode16 ? "16" : profiles[0] == ProfileIds.Mode18 ? "18" : "Classic",
                    "database", "artvault.db");
                var report = await BuildReportAsync(root, firstDb, options, ct).ConfigureAwait(false);
                if (report is null) return null;
                return CloneWith(report, LegacyLayoutTypes.NativeCollection, profiles, profiles[0]);
            }
        }

        var expressDb = Path.Combine(root, "data", "artvault.db");
        if (File.Exists(expressDb))
            return await BuildReportAsync(root, expressDb, options, ct).ConfigureAwait(false);

        var nativeDb = Path.Combine(root, "database", "artvault.db");
        if (File.Exists(nativeDb))
            return await BuildReportAsync(root, nativeDb, options, ct).ConfigureAwait(false);

        // Parent may be Express app dir when user picked data/
        var sibling = Path.Combine(Directory.GetParent(root)?.FullName ?? root, "data", "artvault.db");
        if (File.Exists(Path.Combine(root, "artvault.db")))
            return await BuildReportAsync(root, Path.Combine(root, "artvault.db"), options, ct).ConfigureAwait(false);

        _ = sibling;
        return null;
    }

    private async Task<LegacyVaultReport?> BuildReportAsync(
        string root, string dbPath, LegacyScoutOptions options, CancellationToken ct)
    {
        var name = new DirectoryInfo(root).Name;
        var unsupported = LooksLikeUnsupportedCompanionLayout(name) ||
                          LooksLikeUnsupportedCompanionLayout(Path.GetFileName(Directory.GetParent(root)?.Name ?? ""));
        var detected = DetectProfileId(name, unsupported);
        var layout = unsupported
            ? LegacyLayoutTypes.UnsupportedLegacy
            : dbPath.Replace('\\', '/').Contains("/data/artvault.db", StringComparison.OrdinalIgnoreCase)
                ? LegacyLayoutTypes.ExpressLegacy
                : LegacyLayoutTypes.NativeProfile;

        var mediaRoot = layout == LegacyLayoutTypes.ExpressLegacy
            ? Path.Combine(root, "data", "uploads")
            : Path.Combine(root, "media");

        var report = new LegacyVaultReport
        {
            RootPath = CanonicalPath(root),
            DetectedProfileId = detected,
            DatabasePath = CanonicalPath(dbPath),
            DatabaseExists = File.Exists(dbPath),
            WalExists = File.Exists(dbPath + "-wal"),
            ShmExists = File.Exists(dbPath + "-shm"),
            MediaFileCount = CountFilesSafe(mediaRoot),
            IsReadOnlyProbe = true,
            IsUnsupportedLegacyLayout = unsupported,
            LayoutType = layout,
            SuggestedDestinationProfileId = unsupported
                ? ProfileIds.Classic
                : (detected is ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18
                    ? detected
                    : ProfileIds.Classic),
            ProfilesFound = unsupported ? Array.Empty<string>() : new[] { detected is ProfileIds.Mode16 or ProfileIds.Mode18 or ProfileIds.Classic ? detected : ProfileIds.Classic }
        };

        if (unsupported)
        {
            report.SchemaCompatibility = LegacySchemaCompatibility.Unsupported;
            report.Notes = "Неподдерживаемое старое хранилище / Unsupported legacy storage";
            report.LastModifiedUtc = SafeMtime(dbPath) ?? SafeDirMtime(root);
            return report;
        }

        if (!report.DatabaseExists)
        {
            report.SchemaCompatibility = LegacySchemaCompatibility.Missing;
            report.Notes = "No artvault.db.";
            return report;
        }

        report.DatabaseBytes = SafeLen(dbPath);
        report.MediaBytes = SafeDirBytes(mediaRoot);
        report.LastModifiedUtc = SafeMtime(dbPath);

        if (IsActiveDb(dbPath, options))
        {
            report.IsActiveDatabase = true;
            report.SchemaCompatibility = LegacySchemaCompatibility.Active;
            report.Notes = "Active ArtVault database — skipped.";
            return report;
        }

        if (!HasSqliteHeader(dbPath))
        {
            report.SchemaCompatibility = LegacySchemaCompatibility.Corrupted;
            report.Integrity = "bad-header";
            report.Notes = "Not a SQLite database.";
            return report;
        }

        try
        {
            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Shared,
                Pooling = false
            }.ToString();
            await using var conn = new SqliteConnection(cs);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using (var pragma = conn.CreateCommand())
            {
                pragma.CommandText = "PRAGMA query_only = ON;";
                await pragma.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            report.ApproximateSchemaHint = await ScalarIntAsync(conn, "PRAGMA user_version;", ct).ConfigureAwait(false);
            var integrity = await ScalarStringAsync(conn, "PRAGMA integrity_check;", ct).ConfigureAwait(false);
            report.Integrity = integrity ?? "";
            var integrityOk = string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase);

            var hasArts = await TableExistsAsync(conn, "arts", ct).ConfigureAwait(false);
            if (!hasArts)
            {
                report.SchemaCompatibility = LegacySchemaCompatibility.Incompatible;
                report.Notes = "Expected tables missing.";
                return report;
            }

            // Legacy Express often has user_version 0.
            var ver = report.ApproximateSchemaHint ?? 0;
            if (ver > SchemaMigrator.CurrentVersion)
            {
                report.SchemaCompatibility = LegacySchemaCompatibility.Incompatible;
                report.Notes = $"Schema user_version {ver} newer than supported.";
                return report;
            }

            report.ArtCount = await TryCountAsync(conn, "SELECT COUNT(*) FROM arts;", ct).ConfigureAwait(false);
            report.GameCount = await TryCountAsync(conn, "SELECT COUNT(*) FROM games;", ct).ConfigureAwait(false);
            report.CharacterCount = await TryCountAsync(conn, "SELECT COUNT(*) FROM chars;", ct).ConfigureAwait(false)
                                    ?? await TryCountAsync(conn, "SELECT COUNT(*) FROM characters;", ct).ConfigureAwait(false);

            report.SchemaCompatibility = integrityOk
                ? LegacySchemaCompatibility.Ok
                : LegacySchemaCompatibility.Corrupted;
            report.Notes = integrityOk
                ? "Read-only probe; WAL/SHM untouched."
                : "Integrity check failed.";
        }
        catch (Exception ex)
        {
            report.SchemaCompatibility = LegacySchemaCompatibility.Corrupted;
            report.Notes = "Probe failed: " + ex.Message;
        }

        return report;
    }


    private static LegacyVaultReport CloneWith(
        LegacyVaultReport src, string layout, IReadOnlyList<string> profiles, string suggested) =>
        new()
        {
            RootPath = src.RootPath,
            DetectedProfileId = suggested,
            DatabasePath = src.DatabasePath,
            DatabaseExists = src.DatabaseExists,
            WalExists = src.WalExists,
            ShmExists = src.ShmExists,
            ApproximateSchemaHint = src.ApproximateSchemaHint,
            ArtCount = src.ArtCount,
            GameCount = src.GameCount,
            CharacterCount = src.CharacterCount,
            MediaFileCount = src.MediaFileCount,
            Notes = src.Notes,
            IsReadOnlyProbe = true,
            IsUnsupportedLegacyLayout = src.IsUnsupportedLegacyLayout,
            LayoutType = layout,
            LastModifiedUtc = src.LastModifiedUtc,
            Integrity = src.Integrity,
            DatabaseBytes = src.DatabaseBytes,
            MediaBytes = src.MediaBytes,
            SchemaCompatibility = src.SchemaCompatibility,
            IsActiveDatabase = src.IsActiveDatabase,
            SuggestedDestinationProfileId = suggested,
            ProfilesFound = profiles
        };

    private static IEnumerable<string> KnownLegacyFolderNames() =>
    [
        "ArtVault_Classic", "ArtVault_18", "ArtVault_16",
        "ArtVault Classic", "ArtVault", "ArtVault Data"
    ];

    private static bool LooksLikeArtVaultFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var lower = name.ToLowerInvariant();
        if (LooksLikeUnsupportedCompanionLayout(name)) return true;
        return lower.Contains("artvault") || lower is "classic" or "16" or "18";
    }

    private static bool LooksLikeLegacyRoot(string path)
    {
        try
        {
            return File.Exists(Path.Combine(path, "data", "artvault.db"))
                   || File.Exists(Path.Combine(path, "database", "artvault.db"))
                   || File.Exists(Path.Combine(path, "Profiles", "Classic", "database", "artvault.db"));
        }
        catch { return false; }
    }

    private static (string DetectedProfileId, bool IsUnsupported) DetectProfileIdTuple(string name)
    {
        if (LooksLikeUnsupportedCompanionLayout(name))
            return ("__unsupported__", true);
        if (name.Contains("_18", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("18", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("18", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("18+", StringComparison.OrdinalIgnoreCase))
            return (ProfileIds.Mode18, false);
        if (name.Contains("_16", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith("16", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("16", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("16+", StringComparison.OrdinalIgnoreCase))
            return (ProfileIds.Mode16, false);
        return (ProfileIds.Classic, false);
    }

    private static string DetectProfileId(string name, bool unsupported) =>
        unsupported ? "__unsupported__" : DetectProfileIdTuple(name).DetectedProfileId;

    internal static bool LooksLikeUnsupportedCompanionLayout(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower.Contains("artvault_") && lower.Contains("orbid");
    }

    private static bool IsActiveDb(string dbPath, LegacyScoutOptions options)
    {
        string canon;
        try { canon = CanonicalPath(dbPath); }
        catch { return false; }
        foreach (var a in options.ActiveDatabasePaths)
        {
            try
            {
                if (string.Equals(CanonicalPath(a), canon, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { /* ignore */ }
        }
        return false;
    }

    private static bool IsExcludedPath(string path, LegacyScoutOptions options)
    {
        foreach (var active in options.ActiveDataRoots)
        {
            if (string.IsNullOrWhiteSpace(active)) continue;
            try
            {
                var a = CanonicalPath(active).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                var p = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(p, a, StringComparison.OrdinalIgnoreCase)) return true;
                if (p.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { /* ignore */ }
        }

        var segments = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (var seg in segments)
        {
            if (ExcludedDirNames.Contains(seg)) return true;
        }
        return false;
    }

    private static IEnumerable<string> SafeFixedDriveRoots()
    {
        foreach (var d in DriveInfo.GetDrives())
        {
            if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
            yield return d.RootDirectory.FullName;
        }
    }

    private static string CanonicalPath(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool HasSqliteHeader(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[SqliteHeader.Length];
            var n = fs.Read(buf, 0, buf.Length);
            if (n < buf.Length) return false;
            return buf.AsSpan().SequenceEqual(SqliteHeader);
        }
        catch { return false; }
    }

    private static int CountFilesSafe(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Count(); }
        catch { return 0; }
    }

    private static long SafeDirBytes(string dir)
    {
        if (!Directory.Exists(dir)) return 0;
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0L; } });
        }
        catch { return 0; }
    }

    private static long SafeLen(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    private static DateTimeOffset? SafeMtime(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        }
        catch { return null; }
    }

    private static DateTimeOffset? SafeDirMtime(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return null;
            return new DateTimeOffset(Directory.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        }
        catch { return null; }
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$n LIMIT 1;";
        cmd.Parameters.AddWithValue("$n", table);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static async Task<int?> TryCountAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        try { return await ScalarIntAsync(conn, sql, ct).ConfigureAwait(false); }
        catch { return null; }
    }

    private static async Task<int> ScalarIntAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var o = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(o);
    }

    private static async Task<string?> ScalarStringAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString();
    }

    /// <summary>Fingerprint for copy-migration source verification (size + mtime + partial hash).</summary>
    public static async Task<string> FingerprintFileAsync(string path, CancellationToken ct = default)
    {
        var fi = new FileInfo(path);
        var len = fi.Length;
        var mtime = fi.LastWriteTimeUtc.Ticks;
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var take = (int)Math.Min(len, 1024 * 256);
        var buf = new byte[take];
        var read = await fs.ReadAsync(buf.AsMemory(0, take), ct).ConfigureAwait(false);
        var hash = Convert.ToHexString(SHA256.HashData(buf.AsSpan(0, read))).ToLowerInvariant();
        return $"{len}:{mtime}:{hash}";
    }
}
