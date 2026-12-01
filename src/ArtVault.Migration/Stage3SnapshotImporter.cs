namespace ArtVault.Migration;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

/// <summary>
/// One-shot Stage 3 development snapshot: read-only legacy backup → native profile under artifacts/stage3-data.
/// Does not touch production LocalAppData or mutate source web databases.
/// </summary>
public static class Stage3SnapshotImporter
{
    private static readonly string[] ExtOrder = [".gif", ".webp", ".png", ".jpg", ".jpeg"];

    public static async Task<Stage3SnapshotReport> RunAsync(
        string projectsRoot,
        string stage3Root,
        bool force,
        CancellationToken ct)
    {
        Directory.CreateDirectory(stage3Root);
        var report = new Stage3SnapshotReport { Stage3Root = stage3Root, GeneratedAtUtc = DateTimeOffset.UtcNow };

        var sources = new (string ProfileId, string Label, string AppDir)[]
        {
            (ProfileIds.Classic, "Classic", Path.Combine(projectsRoot, "ArtVault_Classic")),
            (ProfileIds.Mode18, "18+", Path.Combine(projectsRoot, "ArtVault_18")),
        };

        foreach (var (profileId, label, appDir) in sources)
        {
            ct.ThrowIfCancellationRequested();
            var profile = await ImportOneAsync(profileId, label, appDir, stage3Root, force, ct).ConfigureAwait(false);
            report.Profiles.Add(profile);
        }

        return report;
    }

    /// <summary>Import one legacy Express app into a flat profile root (Classic|18 under <paramref name="flatRoot"/>).</summary>
    public static Task<Stage3ProfileSnapshot> ImportLegacyToFlatRootAsync(
        string profileId,
        string label,
        string appDir,
        string flatRoot,
        bool force,
        bool copyLegacyThumbs,
        bool rebuildThumbs,
        CancellationToken ct) =>
        ImportOneAsync(profileId, label, appDir, flatRoot, force, copyLegacyThumbs, rebuildThumbs, ct);

    private static async Task<Stage3ProfileSnapshot> ImportOneAsync(
        string profileId,
        string label,
        string appDir,
        string stage3Root,
        bool force,
        CancellationToken ct) =>
        await ImportOneAsync(profileId, label, appDir, stage3Root, force, copyLegacyThumbs: true, rebuildThumbs: false, ct)
            .ConfigureAwait(false);

    private static async Task<Stage3ProfileSnapshot> ImportOneAsync(
        string profileId,
        string label,
        string appDir,
        string stage3Root,
        bool force,
        bool copyLegacyThumbs,
        bool rebuildThumbs,
        CancellationToken ct)
    {
        var snap = new Stage3ProfileSnapshot { ProfileId = profileId, Label = label, SourceAppDir = appDir };
        var legacyDb = Path.Combine(appDir, "data", "artvault.db");
        var fullDir = Path.Combine(appDir, "data", "uploads", "full");
        var thumbDir = Path.Combine(appDir, "data", "uploads", "thumb");

        snap.SourceDbExists = File.Exists(legacyDb);
        snap.SourceWalExists = File.Exists(legacyDb + "-wal");
        snap.SourceShmExists = File.Exists(legacyDb + "-shm");

        if (!snap.SourceDbExists)
        {
            snap.Notes = "Source database missing — skipped.";
            return snap;
        }

        var roots = new Stage3AppDataRootProvider(stage3Root);
        var paths = ProfilePaths.For(roots, profileId);
        var marker = Path.Combine(paths.ProfileRoot, "snapshot-meta.json");

        if (!force && File.Exists(marker) && File.Exists(paths.DatabasePath))
        {
            try
            {
                var existing = JsonSerializer.Deserialize<Stage3ProfileSnapshot>(await File.ReadAllTextAsync(marker, ct))
                               ?? snap;
                existing.Notes = (existing.Notes ?? "") + " Reused existing stage3 profile (pass --force to rebuild).";
                return existing;
            }
            catch
            {
                // fall through and rebuild
            }
        }

        if (Directory.Exists(paths.ProfileRoot) && force)
        {
            // Keep deleting resilient to locked files
            try { Directory.Delete(paths.ProfileRoot, recursive: true); } catch { /* retry below */ }
        }

        paths.EnsureDirectories();

        var tempDb = Path.Combine(Path.GetTempPath(), "ArtVaultStage3", Guid.NewGuid().ToString("N"), "legacy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(tempDb)!);

        try
        {
            await BackupSqliteReadOnlyAsync(legacyDb, tempDb, ct).ConfigureAwait(false);
            snap.LegacyDbBackupBytes = new FileInfo(tempDb).Length;
            snap.LegacyDbSha256 = await Sha256FileAsync(tempDb, ct).ConfigureAwait(false);

            await using (var probe = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = tempDb,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString()))
            {
                await probe.OpenAsync(ct).ConfigureAwait(false);
                snap.SourceGames = await ScalarAsync(probe, "SELECT COUNT(*) FROM games", ct);
                snap.SourceCharacters = await ScalarAsync(probe, "SELECT COUNT(*) FROM chars", ct);
                snap.SourceFolders = await ScalarAsync(probe, "SELECT COUNT(*) FROM cats", ct);
                snap.SourceTags = await ScalarAsync(probe, "SELECT COUNT(*) FROM tags", ct);
                snap.SourceArts = await ScalarAsync(probe, "SELECT COUNT(*) FROM arts", ct);
            }

            // Enumerate source media before copy
            var sourceFull = Directory.Exists(fullDir)
                ? Directory.EnumerateFiles(fullDir).ToList()
                : [];
            var sourceThumbs = Directory.Exists(thumbDir)
                ? Directory.EnumerateFiles(thumbDir).Where(f => !f.EndsWith(".cover.webp", StringComparison.OrdinalIgnoreCase)).ToList()
                : [];
            var sourceCovers = Directory.Exists(thumbDir)
                ? Directory.EnumerateFiles(thumbDir).Where(f => f.EndsWith(".cover.webp", StringComparison.OrdinalIgnoreCase)).ToList()
                : [];

            snap.SourceOriginalFiles = sourceFull.Count;
            snap.SourceThumbFiles = sourceThumbs.Count;
            snap.SourceCoverFiles = sourceCovers.Count;

            if (File.Exists(paths.DatabasePath))
                File.Delete(paths.DatabasePath);
            foreach (var side in new[] { paths.DatabasePath + "-wal", paths.DatabasePath + "-shm" })
                if (File.Exists(side)) File.Delete(side);

            var db = new SqliteDatabase(paths.DatabasePath);
            await db.OpenAsync(ct).ConfigureAwait(false);
            await SchemaMigrator.MigrateAsync(db, ct).ConfigureAwait(false);

            var folderIdMap = new Dictionary<long, long>(); // legacy cat id → native folder id
            var artIds = new HashSet<long>();

            await db.InTransactionAsync(async (conn, tx, token) =>
            {
                await CopyGamesAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                folderIdMap = await CopyFoldersAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                await CopyTagsAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                await CopyCharactersAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                artIds = await CopyArtsAsync(tempDb, conn, tx, folderIdMap, token).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);

            // Media copy + missing/orphan accounting
            var copiedOriginals = 0;
            var missingOriginals = 0;
            foreach (var artId in artIds)
            {
                tokenCheck(ct);
                var src = ResolveFull(fullDir, artId);
                if (src is null)
                {
                    missingOriginals++;
                    continue;
                }

                var ext = Path.GetExtension(src).TrimStart('.').ToLowerInvariant();
                var destRel = $"media/originals/{artId}.{ext}";
                var dest = paths.ResolveUnderProfile(destRel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (!File.Exists(dest) || force)
                    File.Copy(src, dest, overwrite: true);
                copiedOriginals++;
                var sha = await Sha256FileAsync(dest, ct).ConfigureAwait(false);

                await db.ExecuteAsync(async (conn, token) =>
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.CommandText = "UPDATE arts SET original_relpath=$p, media_ext=$e, content_sha256=$s WHERE id=$id;";
                    cmd.Parameters.AddWithValue("$p", destRel.Replace('\\', '/'));
                    cmd.Parameters.AddWithValue("$e", ext);
                    cmd.Parameters.AddWithValue("$s", sha);
                    cmd.Parameters.AddWithValue("$id", artId);
                    await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }, ct).ConfigureAwait(false);
            }

            var copiedThumbs = 0;
            var copiedCovers = 0;
            if (copyLegacyThumbs)
            {
                foreach (var artId in artIds)
                {
                    var src = Path.Combine(thumbDir, $"{artId}.webp");
                    if (!File.Exists(src)) continue;
                    var dest = paths.ResolveUnderProfile($"media/thumbnails/{artId}.webp");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (!File.Exists(dest) || force)
                        File.Copy(src, dest, overwrite: true);
                    copiedThumbs++;
                }

                foreach (var artId in artIds)
                {
                    var src = Path.Combine(thumbDir, $"{artId}.cover.webp");
                    if (!File.Exists(src)) continue;
                    var dest = paths.ResolveUnderProfile($"media/covers/{artId}.cover.webp");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (!File.Exists(dest) || force)
                        File.Copy(src, dest, overwrite: true);
                    copiedCovers++;
                }
            }

            if (rebuildThumbs)
            {
                foreach (var artId in artIds)
                {
                    ct.ThrowIfCancellationRequested();
                    var rel = await db.ExecuteAsync(async (conn, token) =>
                    {
                        await using var cmd = conn.CreateCommand();
                        cmd.CommandText = "SELECT original_relpath FROM arts WHERE id=$id;";
                        cmd.Parameters.AddWithValue("$id", artId);
                        return (await cmd.ExecuteScalarAsync(token).ConfigureAwait(false)) as string;
                    }, ct).ConfigureAwait(false);
                    if (ArtVault.Infrastructure.Imaging.ClassicMediaPipeline.TryRebuildThumbAndCover(paths, artId, rel))
                    {
                        copiedThumbs++;
                        copiedCovers++;
                    }
                }
            }

            // Orphans: files in source with no art id
            var orphanFull = sourceFull.Count(f =>
            {
                var name = Path.GetFileNameWithoutExtension(f);
                return !long.TryParse(name, out var id) || !artIds.Contains(id);
            });
            var orphanThumb = sourceThumbs.Count(f =>
            {
                var name = Path.GetFileNameWithoutExtension(f);
                return !long.TryParse(name, out var id) || !artIds.Contains(id);
            });

            snap.CopiedOriginals = copiedOriginals;
            snap.CopiedThumbnails = copiedThumbs;
            snap.CopiedCovers = copiedCovers;
            snap.MissingOriginals = missingOriginals;
            snap.OrphanSourceFiles = orphanFull + orphanThumb;
            snap.ProfileRoot = paths.ProfileRoot;

            await using (var native = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = paths.DatabasePath,
                Mode = SqliteOpenMode.ReadOnly
            }.ToString()))
            {
                await native.OpenAsync(ct).ConfigureAwait(false);
                snap.NativeGames = await ScalarAsync(native, "SELECT COUNT(*) FROM games", ct);
                snap.NativeCharacters = await ScalarAsync(native, "SELECT COUNT(*) FROM characters", ct);
                snap.NativeFolders = await ScalarAsync(native, "SELECT COUNT(*) FROM folders", ct);
                snap.NativeTags = await ScalarAsync(native, "SELECT COUNT(*) FROM tags", ct);
                snap.NativeArts = await ScalarAsync(native, "SELECT COUNT(*) FROM arts", ct);
            }

            // Flush destination WAL into the main DB file (never checkpoint legacy sources).
            await db.ExecuteAsync(async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            await db.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            snap.NativeDbBytes = new FileInfo(paths.DatabasePath).Length;
            snap.NativeDbSha256 = await Sha256FileAsync(paths.DatabasePath, ct).ConfigureAwait(false);

            snap.Notes = "Imported via read-only SQLite backup API; source DB not checkpointed. Destination WAL truncated.";
            await File.WriteAllTextAsync(marker, JsonSerializer.Serialize(snap, new JsonSerializerOptions { WriteIndented = true }), ct)
                .ConfigureAwait(false);
            return snap;
        }
        finally
        {
            try
            {
                var tempRoot = Path.GetDirectoryName(tempDb);
                if (tempRoot is not null && Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch { /* best effort */ }
        }
    }

    private static void tokenCheck(CancellationToken ct) => ct.ThrowIfCancellationRequested();

    private static async Task BackupSqliteReadOnlyAsync(string sourceDb, string destDb, CancellationToken ct)
    {
        SQLitePCL.Batteries_V2.Init();
        var srcCs = new SqliteConnectionStringBuilder
        {
            DataSource = sourceDb,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        var dstCs = new SqliteConnectionStringBuilder
        {
            DataSource = destDb,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();

        await using var src = new SqliteConnection(srcCs);
        await using var dst = new SqliteConnection(dstCs);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await dst.OpenAsync(ct).ConfigureAwait(false);
        // Consistent copy including WAL-visible committed pages; does not checkpoint source.
        src.BackupDatabase(dst);
    }

    private static async Task CopyGamesAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenLegacy(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await using var read = src.CreateCommand();
        read.CommandText = "SELECT id, name, color, sort FROM games;";
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR REPLACE INTO games(id,name,color,sort) VALUES($id,$n,$c,$s);";
            ins.Parameters.AddWithValue("$id", reader.GetString(0));
            ins.Parameters.AddWithValue("$n", reader.GetString(1));
            ins.Parameters.AddWithValue("$c", reader.IsDBNull(2) ? "var(--accent)" : reader.GetString(2));
            ins.Parameters.AddWithValue("$s", reader.IsDBNull(3) ? 999 : reader.GetInt32(3));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<Dictionary<long, long>> CopyFoldersAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        var map = new Dictionary<long, long>();
        await using var src = OpenLegacy(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await using var read = src.CreateCommand();
        read.CommandText = "SELECT id, name FROM cats;";
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var legacyId = reader.GetInt64(0);
            var name = reader.GetString(1);
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO folders(id, name) VALUES($id,$n) ON CONFLICT(name) DO UPDATE SET name=excluded.name RETURNING id;";
            // SQLite RETURNING may not work with ON CONFLICT the same on all builds — use explicit id preserve.
            ins.CommandText = "INSERT OR REPLACE INTO folders(id, name) VALUES($id,$n);";
            ins.Parameters.AddWithValue("$id", legacyId);
            ins.Parameters.AddWithValue("$n", name);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            map[legacyId] = legacyId;
        }

        return map;
    }

    private static async Task CopyTagsAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenLegacy(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);

        await using (var read = src.CreateCommand())
        {
            read.CommandText = "SELECT name FROM tags;";
            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                await using var ins = dest.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
                ins.Parameters.AddWithValue("$n", reader.GetString(0));
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        var hasHidden = await ColumnExistsAsync(src, "tagmeta", "hidden", ct).ConfigureAwait(false);
        await using (var read = src.CreateCommand())
        {
            read.CommandText = hasHidden
                ? "SELECT name, color, IFNULL(hidden,0) FROM tagmeta;"
                : "SELECT name, color, 0 FROM tagmeta;";
            await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var name = reader.GetString(0);
                await using var tagIns = dest.CreateCommand();
                tagIns.Transaction = tx;
                tagIns.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
                tagIns.Parameters.AddWithValue("$n", name);
                await tagIns.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                await using var meta = dest.CreateCommand();
                meta.Transaction = tx;
                meta.CommandText = "INSERT OR REPLACE INTO tag_meta(name,color,hidden) VALUES($n,$c,$h);";
                meta.Parameters.AddWithValue("$n", name);
                meta.Parameters.AddWithValue("$c", reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1));
                meta.Parameters.AddWithValue("$h", reader.GetInt32(2));
                await meta.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task CopyCharactersAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenLegacy(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await using var read = src.CreateCommand();
        read.CommandText = "SELECT id, gameId, name, coverId, sort FROM chars;";
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR REPLACE INTO characters(id, game_id, name, cover_art_id, sort)
                VALUES($id,$g,$n,$c,$s);
                """;
            ins.Parameters.AddWithValue("$id", reader.GetInt64(0));
            ins.Parameters.AddWithValue("$g", reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1));
            ins.Parameters.AddWithValue("$n", reader.GetString(2));
            // cover may reference art not yet inserted — set NULL first, fix after arts
            ins.Parameters.AddWithValue("$c", DBNull.Value);
            ins.Parameters.AddWithValue("$s", reader.IsDBNull(4) ? 999 : reader.GetInt32(4));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<HashSet<long>> CopyArtsAsync(
        string legacyDb,
        SqliteConnection dest,
        SqliteTransaction tx,
        Dictionary<long, long> folderMap,
        CancellationToken ct)
    {
        var ids = new HashSet<long>();
        var coverUpdates = new List<(long CharId, long CoverId)>();

        await using var src = OpenLegacy(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);

        await using (var coverRead = src.CreateCommand())
        {
            coverRead.CommandText = "SELECT id, coverId FROM chars WHERE coverId IS NOT NULL;";
            await using var cr = await coverRead.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await cr.ReadAsync(ct).ConfigureAwait(false))
                coverUpdates.Add((cr.GetInt64(0), cr.GetInt64(1)));
        }

        await using var read = src.CreateCommand();
        read.CommandText = """
            SELECT id, title, gameId, charId, cats, tags, addedAt, fav, aspect, IFNULL(mediaExt,'webp')
            FROM arts;
            """;
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            ids.Add(id);
            var catsJson = reader.IsDBNull(4) ? "[]" : reader.GetString(4);
            var tagsJson = reader.IsDBNull(5) ? "[]" : reader.GetString(5);
            var added = reader.IsDBNull(6) ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : reader.GetInt64(6);

            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR REPLACE INTO arts(
                    id, title, game_id, character_id, added_at, updated_at, fav, aspect, media_ext, original_relpath)
                VALUES($id,$t,$g,$c,$a,$u,$f,$as,$e,NULL);
                """;
            ins.Parameters.AddWithValue("$id", id);
            ins.Parameters.AddWithValue("$t", reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1));
            ins.Parameters.AddWithValue("$g", reader.IsDBNull(2) ? DBNull.Value : reader.GetString(2));
            ins.Parameters.AddWithValue("$c", reader.IsDBNull(3) ? DBNull.Value : reader.GetInt64(3));
            ins.Parameters.AddWithValue("$a", added);
            ins.Parameters.AddWithValue("$u", added);
            ins.Parameters.AddWithValue("$f", reader.IsDBNull(7) ? 0 : reader.GetInt32(7));
            ins.Parameters.AddWithValue("$as", reader.IsDBNull(8) ? 1.4 : reader.GetDouble(8));
            ins.Parameters.AddWithValue("$e", reader.GetString(9));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            foreach (var folderLegacy in ParseLongArray(catsJson))
            {
                if (!folderMap.TryGetValue(folderLegacy, out var folderId)) continue;
                await using var link = dest.CreateCommand();
                link.Transaction = tx;
                link.CommandText = "INSERT OR IGNORE INTO art_folders(art_id, folder_id) VALUES($a,$f);";
                link.Parameters.AddWithValue("$a", id);
                link.Parameters.AddWithValue("$f", folderId);
                await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            foreach (var tag in ParseStringArray(tagsJson))
            {
                await using var tagIns = dest.CreateCommand();
                tagIns.Transaction = tx;
                tagIns.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
                tagIns.Parameters.AddWithValue("$n", tag);
                await tagIns.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                await using var link = dest.CreateCommand();
                link.Transaction = tx;
                link.CommandText = "INSERT OR IGNORE INTO art_tags(art_id, tag_name) VALUES($a,$t);";
                link.Parameters.AddWithValue("$a", id);
                link.Parameters.AddWithValue("$t", tag);
                await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        foreach (var (charId, coverId) in coverUpdates)
        {
            if (!ids.Contains(coverId)) continue;
            await using var up = dest.CreateCommand();
            up.Transaction = tx;
            up.CommandText = "UPDATE characters SET cover_art_id=$c WHERE id=$id;";
            up.Parameters.AddWithValue("$c", coverId);
            up.Parameters.AddWithValue("$id", charId);
            await up.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return ids;
    }

    private static SqliteConnection OpenLegacy(string path) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());

    private static string? ResolveFull(string fullDir, long id)
    {
        foreach (var ext in ExtOrder)
        {
            var p = Path.Combine(fullDir, id + ext);
            if (File.Exists(p)) return p;
        }

        return null;
    }

    private static IEnumerable<long> ParseLongArray(string json)
    {
        List<long> list = [];
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n))
                    list.Add(n);
                else if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var s))
                    list.Add(s);
            }
        }
        catch
        {
            // tolerate malformed Classic JSON
        }

        return list;
    }

    private static IEnumerable<string> ParseStringArray(string json)
    {
        List<string> list = [];
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
                }
            }
        }
        catch
        {
            // tolerate Classic parse quirks
        }

        return list;
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection conn, string table, string column, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static async Task<int> ScalarAsync(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var o = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(o);
    }

    private static async Task<string> Sha256FileAsync(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

public sealed class Stage3SnapshotReport
{
    public string Stage3Root { get; set; } = "";
    public DateTimeOffset GeneratedAtUtc { get; set; }
    public List<Stage3ProfileSnapshot> Profiles { get; set; } = [];

    public string SummaryLine() =>
        string.Join(" | ", Profiles.Select(p => $"{p.Label}: arts={p.NativeArts}/{p.SourceArts}"));

    public string ToMarkdown()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Stage 3 Data Snapshot");
        sb.AppendLine();
        sb.AppendLine($"**Generated (UTC):** {GeneratedAtUtc:O}");
        sb.AppendLine($"**Stage3 root:** `{Stage3Root}`");
        sb.AppendLine();
        sb.AppendLine("Development-only safe copy. Sources opened read-only via SQLite Backup API (no checkpoint on originals). Media copied into native `media/` layout. Production `%LocalAppData%` was not used.");
        sb.AppendLine();
        foreach (var p in Profiles)
        {
            sb.AppendLine($"## {p.Label} (`{p.ProfileId}`)");
            sb.AppendLine();
            sb.AppendLine($"- Source app: `{p.SourceAppDir}`");
            sb.AppendLine($"- Profile root: `{p.ProfileRoot}`");
            sb.AppendLine($"- Source DB/WAL/SHM: {p.SourceDbExists}/{p.SourceWalExists}/{p.SourceShmExists}");
            sb.AppendLine($"- Legacy DB SHA-256: `{p.LegacyDbSha256}` ({p.LegacyDbBackupBytes} bytes)");
            sb.AppendLine($"- Native DB SHA-256: `{p.NativeDbSha256}` ({p.NativeDbBytes} bytes)");
            sb.AppendLine();
            sb.AppendLine("| Metric | Source | Native / copied |");
            sb.AppendLine("|---|---:|---:|");
            sb.AppendLine($"| Games | {p.SourceGames} | {p.NativeGames} |");
            sb.AppendLine($"| Characters | {p.SourceCharacters} | {p.NativeCharacters} |");
            sb.AppendLine($"| Folders | {p.SourceFolders} | {p.NativeFolders} |");
            sb.AppendLine($"| Tags | {p.SourceTags} | {p.NativeTags} |");
            sb.AppendLine($"| Arts | {p.SourceArts} | {p.NativeArts} |");
            sb.AppendLine($"| Originals | {p.SourceOriginalFiles} | {p.CopiedOriginals} |");
            sb.AppendLine($"| Thumbnails | {p.SourceThumbFiles} | {p.CopiedThumbnails} |");
            sb.AppendLine($"| Covers | {p.SourceCoverFiles} | {p.CopiedCovers} |");
            sb.AppendLine($"| Missing originals | — | {p.MissingOriginals} |");
            sb.AppendLine($"| Orphan source files | — | {p.OrphanSourceFiles} |");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(p.Notes))
                sb.AppendLine($"Notes: {p.Notes}");
            sb.AppendLine();
        }

        return sb.ToString();
    }
}

public sealed class Stage3ProfileSnapshot
{
    public string ProfileId { get; set; } = "";
    public string Label { get; set; } = "";
    public string SourceAppDir { get; set; } = "";
    public string? ProfileRoot { get; set; }
    public bool SourceDbExists { get; set; }
    public bool SourceWalExists { get; set; }
    public bool SourceShmExists { get; set; }
    public long LegacyDbBackupBytes { get; set; }
    public string? LegacyDbSha256 { get; set; }
    public long NativeDbBytes { get; set; }
    public string? NativeDbSha256 { get; set; }
    public int SourceGames { get; set; }
    public int SourceCharacters { get; set; }
    public int SourceFolders { get; set; }
    public int SourceTags { get; set; }
    public int SourceArts { get; set; }
    public int SourceOriginalFiles { get; set; }
    public int SourceThumbFiles { get; set; }
    public int SourceCoverFiles { get; set; }
    public int NativeGames { get; set; }
    public int NativeCharacters { get; set; }
    public int NativeFolders { get; set; }
    public int NativeTags { get; set; }
    public int NativeArts { get; set; }
    public int CopiedOriginals { get; set; }
    public int CopiedThumbnails { get; set; }
    public int CopiedCovers { get; set; }
    public int MissingOriginals { get; set; }
    public int OrphanSourceFiles { get; set; }
    public string? Notes { get; set; }
}
