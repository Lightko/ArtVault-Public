namespace ArtVault.Infrastructure.Data;

using System.Security.Cryptography;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Package;
using ArtVault.Infrastructure.Profiles;
using Microsoft.Data.Sqlite;

/// <summary>ArtVault transactional relocation (Classic/16+/18+ only).</summary>
public static class DataRelocator
{
    public sealed class Options
    {
        public required AppKind AppKind { get; init; }
        public required IAppDataRootProvider SourceProvider { get; init; }
        /// <summary>Absolute path to collection data folder (ArtVault Data).</summary>
        public required string TargetDataRoot { get; init; }
        public string? PackageBackupRoot { get; init; }
        public bool AllowTargetExistingData { get; init; }
    }

    public sealed class Report
    {
        public bool Ok { get; set; }
        public string? Error { get; set; }
        public string? JournalPath { get; set; }
        public string? PackageBackupDir { get; set; }
        public string? SourceRollbackDir { get; set; }
        public string? TargetDataRoot { get; set; }
        public List<string> Log { get; } = new();
        public Dictionary<string, ProfileVerify> Profiles { get; } = new(StringComparer.Ordinal);
    }

    public sealed class ProfileVerify
    {
        public int SourceArts { get; set; }
        public int TargetArts { get; set; }
        public int SourceGames { get; set; }
        public int TargetGames { get; set; }
        public int SourceChars { get; set; }
        public int TargetChars { get; set; }
        public int ShaMatched { get; set; }
        public int ShaTotal { get; set; }
        public string Integrity { get; set; } = "";
        public string ForeignKeys { get; set; } = "";
    }

    public sealed class ProgressInfo
    {
        public string Stage { get; init; } = "";
        public string? ProfileId { get; init; }
        public int FilesDone { get; init; }
        public int FilesTotal { get; init; }
        public long BytesDone { get; init; }
        public long BytesTotal { get; init; }
    }

    private static string[] ProfileIdsFor(AppKind kind)
    {
        if (kind != AppKind.ArtVault)
            throw new InvalidOperationException("DataRelocator supports ArtVault only.");
        return [ProfileIds.Classic, ProfileIds.Mode16, ProfileIds.Mode18];
    }

    public static async Task<Report> RelocateAsync(
        Options opt,
        IProgress<ProgressInfo>? progress = null,
        CancellationToken ct = default)
    {
        // Adapter for string progress callers
        return await RelocateAsync(opt, new Progress<string>(s =>
            progress?.Report(new ProgressInfo { Stage = s })), ct).ConfigureAwait(false);
    }

    public static async Task<Report> RelocateAsync(
        Options opt,
        IProgress<string>? progress,
        CancellationToken ct = default)
    {
        var report = new Report { TargetDataRoot = opt.TargetDataRoot };
        void Log(string m)
        {
            report.Log.Add(m);
            progress?.Report(m);
        }

        var ids = ProfileIdsFor(opt.AppKind);
        var validation = DataPathValidator.Validate(opt.TargetDataRoot);
        if (!validation.Ok)
        {
            report.Error = validation.Error;
            return report;
        }

        var targetRoot = validation.NormalizedPath!;
        var existingMarker = Path.Combine(targetRoot, "Profiles", "Classic", "database", "artvault.db");
        if (File.Exists(existingMarker) && !opt.AllowTargetExistingData)
        {
            report.Error = "Целевая папка уже содержит коллекцию. Выберите другую или подтвердите замену.";
            return report;
        }

        foreach (var id in ids)
        {
            var src = ProfilePaths.For(opt.SourceProvider, id).ProfileRoot;
            if (DataPathValidator.PathsOverlap(targetRoot, src))
            {
                report.Error = "Целевой путь пересекается с текущими данными.";
                return report;
            }
        }

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var journalDir = Path.Combine(BootstrapStore.GetDirectory(opt.AppKind), "relocation-journals");
        Directory.CreateDirectory(journalDir);
        var journalPath = Path.Combine(journalDir, $"relocation-{stamp}.json");
        report.JournalPath = journalPath;

        var packageBackupDir = Path.Combine(
            opt.PackageBackupRoot ?? Path.Combine(BootstrapStore.GetDirectory(opt.AppKind), "relocation-package-backups"),
            stamp);
        Directory.CreateDirectory(packageBackupDir);
        report.PackageBackupDir = packageBackupDir;

        var stagingRoot = Path.Combine(targetRoot, $".staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stagingRoot);

        var previousBootstrap = (BootstrapStore.TryLoad(opt.AppKind) ?? new BootstrapConfig()).Clone();
        var bootstrap = previousBootstrap.Clone();
        bootstrap.MigrationState = "relocating";
        bootstrap.RelocationJournalPath = journalPath;
        BootstrapStore.SaveAtomic(opt.AppKind, bootstrap);
        WriteJournal(journalPath, new
        {
            state = "started",
            appKind = opt.AppKind.ToString(),
            utc = DateTimeOffset.UtcNow,
            targetRoot,
            stagingRoot,
            profiles = ids
        });

        try
        {
            var sourceBytes = EstimateBytes(opt.SourceProvider, ids);
            var need = (long)(sourceBytes * 2.2) + 100_000_000L;
            var space = DataPathValidator.Validate(targetRoot, requiredFreeBytes: need);
            if (!space.Ok)
            {
                report.Error = space.Error;
                Abort(opt.AppKind, previousBootstrap, journalPath, "insufficient-space");
                TryDelete(stagingRoot);
                return report;
            }

            Log("Создание резервных копий .artvault…");
            await CreatePackageBackupsAsync(opt.SourceProvider, ids, packageBackupDir, Log, ct)
                .ConfigureAwait(false);

            Log("Копирование в staging…");
            var stagingProvider = new ArtVaultCollectionDataRootProvider(stagingRoot);
            stagingProvider.EnsureDirectories();

            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                var src = ProfilePaths.For(opt.SourceProvider, id).ProfileRoot;
                var dst = ProfilePaths.For(stagingProvider, id).ProfileRoot;
                if (Directory.Exists(dst)) Directory.Delete(dst, true);
                Log($"Копирование {id}…");
                // Legacy LocalAppData: ProfileRoot may coincide with bootstrap/WebView2 — copy payload only.
                // Never copy/move the whole app root — only profile payload.
                await CopyProfilePayloadAsync(src, dst, opt.AppKind, ct).ConfigureAwait(false);
            }

            Log("Проверка целостности…");
            foreach (var id in ids)
            {
                var src = ProfilePaths.For(opt.SourceProvider, id).ProfileRoot;
                var dst = ProfilePaths.For(stagingProvider, id).ProfileRoot;
                var v = await VerifyPairAsync(src, dst, ct).ConfigureAwait(false);
                report.Profiles[id] = v;
                Log($"{id}: arts {v.SourceArts}→{v.TargetArts} sha {v.ShaMatched}/{v.ShaTotal}");
                if (v.SourceArts != v.TargetArts || v.ShaMatched != v.ShaTotal ||
                    v.Integrity != "ok" || v.ForeignKeys != "ok")
                {
                    report.Error = $"Проверка не пройдена: {id}";
                    Abort(opt.AppKind, previousBootstrap, journalPath, "verify-failed");
                    TryDelete(stagingRoot);
                    return report;
                }
            }

            Log("Перенос в целевую папку…");
            var finalProvider = new ArtVaultCollectionDataRootProvider(targetRoot);
            finalProvider.EnsureDirectories();

            foreach (var id in ids)
            {
                var staged = ProfilePaths.For(stagingProvider, id).ProfileRoot;
                var final = ProfilePaths.For(finalProvider, id).ProfileRoot;
                if (Directory.Exists(final))
                    Directory.Move(final, final + ".pre-promote-" + stamp);
                Directory.CreateDirectory(Path.GetDirectoryName(final)!);
                Directory.Move(staged, final);
            }
            TryDelete(stagingRoot);

            var rollbackParent = Path.Combine(
                BootstrapStore.GetDirectory(opt.AppKind),
                $"production-data-before-relocation-{stamp}");
            Directory.CreateDirectory(rollbackParent);
            report.SourceRollbackDir = rollbackParent;
            foreach (var id in ids)
            {
                var label = id switch
                {
                    ProfileIds.Mode16 => "16",
                    ProfileIds.Mode18 => "18",
                    _ => "Classic"
                };
                MoveAsideProfilePayload(
                    ProfilePaths.For(opt.SourceProvider, id).ProfileRoot,
                    Path.Combine(rollbackParent, label),
                    opt.AppKind);
            }

            var next = previousBootstrap.Clone();
            next.SchemaVersion = BootstrapConfig.CurrentSchemaVersion;
            next.DataRoot = targetRoot;
            next.LayoutMode = DataLayoutMode.CollectionData;
            next.LastKnownValidRoot = targetRoot;
            next.LastOpenedUtc = DateTimeOffset.UtcNow;
            next.MigrationState = "complete";
            next.RelocationJournalPath = journalPath;
            next.FirstRunPromptCompleted = true;
            next.InstallPath = InstallerPathHints.DefaultInstallPath(opt.AppKind);
            BootstrapStore.SaveAtomic(opt.AppKind, next);

            WriteJournal(journalPath, new { state = "completed", utc = DateTimeOffset.UtcNow, targetRoot, profiles = report.Profiles });
            report.Ok = true;
            Log("Перенос завершён.");
            return report;
        }
        catch (Exception ex)
        {
            report.Error = ex.Message;
            Log("Ошибка: " + ex.Message);
            Abort(opt.AppKind, previousBootstrap, journalPath, "exception:" + ex.Message);
            TryDelete(stagingRoot);
            return report;
        }
    }

    public static void DiscardIncompleteStaging(AppKind kind, string journalPath)
    {
        if (!File.Exists(journalPath)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(journalPath));
            if (doc.RootElement.TryGetProperty("stagingRoot", out var s))
            {
                var staging = s.GetString();
                if (!string.IsNullOrWhiteSpace(staging))
                    TryDelete(staging);
            }
        }
        catch { /* ignore */ }

        var boot = BootstrapStore.TryLoad(kind);
        if (boot is null) return;
        boot.MigrationState = "none";
        boot.RelocationJournalPath = null;
        BootstrapStore.SaveAtomic(kind, boot);
    }

    // Back-compat Stage 5.1
    public static void DiscardIncompleteStaging(string journalPath) =>
        DiscardIncompleteStaging(AppKind.ArtVault, journalPath);

    private static void Abort(AppKind kind, BootstrapConfig previous, string journalPath, string reason)
    {
        previous.MigrationState = "none";
        previous.RelocationJournalPath = journalPath;
        BootstrapStore.SaveAtomic(kind, previous);
        WriteJournal(journalPath, new { state = "aborted", reason, utc = DateTimeOffset.UtcNow });
    }

    private static async Task CreatePackageBackupsAsync(
        IAppDataRootProvider source, string[] ids, string backupDir, Action<string> log, CancellationToken ct)
    {
        var mgr = new ProfileManager(source);
        try
        {
            foreach (var id in ids)
            {
                ct.ThrowIfCancellationRequested();
                var session = await mgr.OpenAsync(id, ct).ConfigureAwait(false);
                var dest = Path.Combine(backupDir, ArtVaultPackageWriter.DefaultFileName(id));
                log($"Пакет {id}…");
                await ArtVaultPackageWriter.WriteAsync(session, dest, progress: null, ct).ConfigureAwait(false);
                if (!File.Exists(dest) || new FileInfo(dest).Length < 32)
                    throw new InvalidOperationException("Package backup failed for " + id);
            }
        }
        finally
        {
            await mgr.CloseAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
        }
    }

    private static async Task<ProfileVerify> VerifyPairAsync(string srcProfile, string dstProfile, CancellationToken ct)
    {
        var v = new ProfileVerify();
        var srcDb = Path.Combine(srcProfile, "database", "artvault.db");
        var dstDb = Path.Combine(dstProfile, "database", "artvault.db");
        v.SourceArts = await CountAsync(srcDb, "arts", ct).ConfigureAwait(false);
        v.TargetArts = await CountAsync(dstDb, "arts", ct).ConfigureAwait(false);
        v.SourceGames = await CountAsync(srcDb, "games", ct).ConfigureAwait(false);
        v.TargetGames = await CountAsync(dstDb, "games", ct).ConfigureAwait(false);
        v.SourceChars = await CountAsync(srcDb, "characters", ct).ConfigureAwait(false);
        v.TargetChars = await CountAsync(dstDb, "characters", ct).ConfigureAwait(false);
        v.Integrity = await PragmaAsync(dstDb, "PRAGMA integrity_check;", ct).ConfigureAwait(false);
        v.ForeignKeys = await FkAsync(dstDb, ct).ConfigureAwait(false);

        var srcMap = IndexByArtId(Path.Combine(srcProfile, "media", "originals"));
        var dstMap = IndexByArtId(Path.Combine(dstProfile, "media", "originals"));
        foreach (var (id, sp) in srcMap)
        {
            v.ShaTotal++;
            if (dstMap.TryGetValue(id, out var dp) &&
                string.Equals(Sha(sp), Sha(dp), StringComparison.OrdinalIgnoreCase))
                v.ShaMatched++;
        }
        return v;
    }

    private static Dictionary<long, string> IndexByArtId(string dir)
    {
        var map = new Dictionary<long, string>();
        if (!Directory.Exists(dir)) return map;
        foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            if (long.TryParse(Path.GetFileNameWithoutExtension(f), out var id))
                map[id] = f;
        return map;
    }

    /// <summary>
    /// When profile root coincides with bootstrap directory, move payload pieces only.
    /// </summary>
    private static bool IsAppBootstrapCoLocated(string profileRoot, AppKind kind)
    {
        try
        {
            var a = Path.GetFullPath(profileRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var b = Path.GetFullPath(BootstrapStore.GetDirectory(kind))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static readonly HashSet<string> ProfilePayloadDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "database", "media", "cache", "backups", "logs"
    };

    private static readonly HashSet<string> ProfilePayloadFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "settings.json", "ui-state.json", "profile.json",
        "snapshot-meta.json", "migration-complete.json"
    };

    private static bool IsExcludedBootstrapNoiseName(string name) =>
        name.Equals("WebView2", StringComparison.OrdinalIgnoreCase)
        || name.Equals("EBWebView", StringComparison.OrdinalIgnoreCase)
        || name.Equals("relocation-journals", StringComparison.OrdinalIgnoreCase)
        || name.Equals("relocation-package-backups", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("production-data-before-relocation-", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("bootstrap", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith(".staging-", StringComparison.OrdinalIgnoreCase);

    private static async Task CopyProfilePayloadAsync(string src, string dest, AppKind kind, CancellationToken ct)
    {
        if (!IsAppBootstrapCoLocated(src, kind))
        {
            await CopyDirectoryStreamAsync(src, dest, ct).ConfigureAwait(false);
            return;
        }

        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(dir);
            if (IsExcludedBootstrapNoiseName(name)) continue;
            if (!ProfilePayloadDirs.Contains(name)) continue;
            await CopyDirectoryStreamAsync(dir, Path.Combine(dest, name), ct).ConfigureAwait(false);
        }

        foreach (var file in Directory.GetFiles(src))
        {
            var name = Path.GetFileName(file);
            if (IsExcludedBootstrapNoiseName(name)) continue;
            if (!ProfilePayloadFiles.Contains(name)
                && !ProfilePayloadFiles.Any(p => name.Equals(p + ".bak", StringComparison.OrdinalIgnoreCase)))
                continue;
            File.Copy(file, Path.Combine(dest, name), overwrite: true);
        }
    }

    private static async Task CopyDirectoryStreamAsync(string src, string dest, CancellationToken ct)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, dir)));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(dest, Path.GetRelativePath(src, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1024 * 128, FileOptions.SequentialScan);
            await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1024 * 128, FileOptions.SequentialScan);
            await input.CopyToAsync(output, 1024 * 128, ct).ConfigureAwait(false);
        }
    }

    private static long EstimateBytes(IAppDataRootProvider source, string[] ids)
    {
        long total = 0;
        foreach (var id in ids)
        {
            var root = ProfilePaths.For(source, id).ProfileRoot;
            if (!Directory.Exists(root)) continue;
            var kind = ProfileIds.Parse(id).Kind;
            if (IsAppBootstrapCoLocated(root, kind))
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    if (!ProfilePayloadDirs.Contains(name)) continue;
                    total += SafeDirBytes(dir);
                }
                foreach (var file in Directory.GetFiles(root))
                {
                    var name = Path.GetFileName(file);
                    if (ProfilePayloadFiles.Contains(name)
                        || ProfilePayloadFiles.Any(p => name.Equals(p + ".bak", StringComparison.OrdinalIgnoreCase)))
                        total += new FileInfo(file).Length;
                }
            }
            else
            {
                total += SafeDirBytes(root);
            }
        }
        return total;
    }

    private static long SafeDirBytes(string dir)
    {
        try
        {
            return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        catch (UnauthorizedAccessException) { return 0; }
        catch (IOException) { return 0; }
    }

    private static void MoveAsideProfilePayload(string src, string dest, AppKind kind)
    {
        if (!Directory.Exists(src)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

        if (!IsAppBootstrapCoLocated(src, kind))
        {
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            Directory.Move(src, dest);
            return;
        }

        // Co-located: move payload pieces only; keep bootstrap + WebView2 in place.
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src))
        {
            var name = Path.GetFileName(dir);
            if (IsExcludedBootstrapNoiseName(name)) continue;
            if (!ProfilePayloadDirs.Contains(name)) continue;
            var target = Path.Combine(dest, name);
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(dir, target);
        }

        foreach (var file in Directory.GetFiles(src))
        {
            var name = Path.GetFileName(file);
            if (IsExcludedBootstrapNoiseName(name)) continue;
            if (!ProfilePayloadFiles.Contains(name)
                && !ProfilePayloadFiles.Any(p => name.Equals(p + ".bak", StringComparison.OrdinalIgnoreCase)))
                continue;
            var target = Path.Combine(dest, name);
            if (File.Exists(target)) File.Delete(target);
            File.Move(file, target);
        }
    }

    private static void MoveAsideIfExists(string src, string dest)
    {
        if (!Directory.Exists(src)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (Directory.Exists(dest)) Directory.Delete(dest, true);
        Directory.Move(src, dest);
    }

    private static void TryDelete(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, true); } catch { /* leave */ }
    }

    private static void WriteJournal(string path, object payload)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task<int> CountAsync(string db, string table, CancellationToken ct)
    {
        if (!File.Exists(db)) return -1;
        await using var conn = OpenRo(db);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        try { return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)); }
        catch { return -1; }
    }

    private static async Task<string> PragmaAsync(string db, string sql, CancellationToken ct)
    {
        await using var conn = OpenRo(db);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString() ?? "";
    }

    private static async Task<string> FkAsync(string db, CancellationToken ct)
    {
        await using var conn = OpenRo(db);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_key_check;";
        await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await r.ReadAsync(ct).ConfigureAwait(false) ? "FAIL" : "ok";
    }

    private static SqliteConnection OpenRo(string db) =>
        new(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());

    private static string Sha(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
