namespace ArtVault.Infrastructure.Legacy;

using System.Security.Cryptography;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Sqlite;
using Microsoft.Data.Sqlite;

/// <summary>
/// Copy-only legacy → native migration for ArtVault Classic / 16+ / 18+.
/// Source is opened read-only; never deleted or moved.
/// </summary>
public sealed class LegacyCopyMigrator : ILegacyCopyMigrator
{
    private static readonly string[] ExtOrder = [".gif", ".webp", ".png", ".jpg", ".jpeg"];

    public async Task<LegacyCopyMigrationResult> CopyMigrateAsync(
        LegacyCopyMigrationRequest request, CancellationToken ct = default)
    {
        var result = new LegacyCopyMigrationResult { SourcePreserved = true };
        void Log(string m)
        {
            result.Log.Add(m);
            request.Progress?.Report(m);
        }

        if (request.DestinationProfileId is not (ProfileIds.Classic or ProfileIds.Mode16 or ProfileIds.Mode18))
        {
            result.Error = "Destination must be Classic, 16+, or 18+.";
            return result;
        }

        var srcDb = request.SourceDatabasePath;
        if (!File.Exists(srcDb))
        {
            result.Error = "Source database missing.";
            return result;
        }

        var rootName = new DirectoryInfo(request.SourceRoot).Name;
        if (LegacyStorageScout.LooksLikeUnsupportedCompanionLayout(rootName))
        {
            result.Error = "Неподдерживаемое старое хранилище / Unsupported legacy storage";
            return result;
        }

        var destPaths = ProfilePaths.For(request.DestinationRoots, request.DestinationProfileId);
        var journalDir = string.IsNullOrWhiteSpace(request.JournalDirectory)
            ? Path.Combine(BootstrapStore.GetDirectory(AppKind.ArtVault), "logs", "legacy-migration")
            : request.JournalDirectory;
        Directory.CreateDirectory(journalDir);
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var journalPath = Path.Combine(journalDir, $"legacy-copy-{stamp}-{Guid.NewGuid():N}.json");
        result.JournalPath = journalPath;

        string fingerprint;
        try
        {
            Log("Opening source read-only…");
            fingerprint = await LegacyStorageScout.FingerprintFileAsync(srcDb, ct).ConfigureAwait(false);
            await EnsureIntegrityAsync(srcDb, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result.Error = ex.Message;
            WriteJournal(journalPath, new { state = "failed-precheck", error = ex.Message });
            return result;
        }

        var targetEmpty = await IsProfileEmptyAsync(destPaths, ct).ConfigureAwait(false);
        result.UsedMerge = !targetEmpty;

        var stagingParent = Path.Combine(
            Path.GetDirectoryName(destPaths.ProfileRoot) ?? destPaths.ProfileRoot,
            $".legacy-staging-{Guid.NewGuid():N}");
        var stagingRoot = Path.Combine(stagingParent, "profile");
        string? backupDir = null;

        try
        {
            if (!targetEmpty)
            {
                Log("Backing up non-empty target…");
                backupDir = Path.Combine(journalDir, $"target-backup-{stamp}");
                await CopyDirectoryAsync(destPaths.ProfileRoot, backupDir, ct).ConfigureAwait(false);
            }

            Log("Migrating into staging…");
            Directory.CreateDirectory(stagingRoot);
            var stagingPaths = new ProfilePaths(request.DestinationProfileId, stagingRoot);
            stagingPaths.EnsureDirectories();

            var importStats = await ImportLegacyIntoNativeAsync(
                request.SourceRoot, srcDb, stagingPaths, forceReplace: true, ct, Log)
                .ConfigureAwait(false);

            Log("Verifying staging…");
            var integrity = await PragmaAsync(stagingPaths.DatabasePath, "PRAGMA integrity_check;", ct)
                .ConfigureAwait(false);
            if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Staging integrity_check failed: " + integrity);

            var stagingArts = await CountAsync(stagingPaths.DatabasePath, "arts", ct).ConfigureAwait(false);
            if (stagingArts < 0)
                throw new InvalidOperationException("Staging arts count failed.");

            if (targetEmpty)
            {
                Log("Activating staging (empty target)…");
                if (Directory.Exists(destPaths.ProfileRoot))
                {
                    var trash = destPaths.ProfileRoot + ".pre-legacy-" + stamp;
                    if (Directory.Exists(trash)) Directory.Delete(trash, true);
                    Directory.Move(destPaths.ProfileRoot, trash);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(destPaths.ProfileRoot)!);
                Directory.Move(stagingRoot, destPaths.ProfileRoot);
                result.Imported = importStats.Imported;
                result.Skipped = importStats.Skipped;
            }
            else
            {
                Log("Merging into non-empty target with dedupe…");
                var merge = await MergeStagingIntoTargetAsync(stagingPaths, destPaths, ct, Log)
                    .ConfigureAwait(false);
                result.Imported = merge.Imported;
                result.Skipped = merge.Skipped;
                result.Conflicts = merge.Conflicts;
                result.Errors = merge.Errors;
            }

            TryDelete(stagingParent);

            var after = await LegacyStorageScout.FingerprintFileAsync(srcDb, ct).ConfigureAwait(false);
            result.SourceFingerprintUnchanged = string.Equals(fingerprint, after, StringComparison.Ordinal);
            if (!result.SourceFingerprintUnchanged)
                Log("Warning: source fingerprint changed during copy (source still preserved).");

            result.Ok = true;
            Log("Source preserved — do not delete until verified.");
            WriteJournal(journalPath, new
            {
                state = "completed",
                utc = DateTimeOffset.UtcNow,
                sourceRoot = request.SourceRoot,
                sourceDb = srcDb,
                destination = request.DestinationProfileId,
                targetPath = destPaths.ProfileRoot,
                usedMerge = result.UsedMerge,
                imported = result.Imported,
                skipped = result.Skipped,
                conflicts = result.Conflicts,
                errors = result.Errors,
                sourceFingerprintUnchanged = result.SourceFingerprintUnchanged,
                sourcePreserved = true,
                log = result.Log
            });
            return result;
        }
        catch (Exception ex)
        {
            result.Ok = false;
            result.Error = ex.Message;
            Log("Error: " + ex.Message);
            TryDelete(stagingParent);
            if (backupDir is not null && Directory.Exists(backupDir))
            {
                try
                {
                    Log("Restoring target from backup…");
                    if (Directory.Exists(destPaths.ProfileRoot))
                        TryDelete(destPaths.ProfileRoot);
                    Directory.CreateDirectory(Path.GetDirectoryName(destPaths.ProfileRoot)!);
                    await CopyDirectoryAsync(backupDir, destPaths.ProfileRoot, ct).ConfigureAwait(false);
                }
                catch (Exception rex)
                {
                    Log("Restore failed: " + rex.Message);
                }
            }

            try
            {
                var after = await LegacyStorageScout.FingerprintFileAsync(srcDb, ct).ConfigureAwait(false);
                result.SourceFingerprintUnchanged = string.Equals(fingerprint, after, StringComparison.Ordinal);
            }
            catch { /* ignore */ }

            WriteJournal(journalPath, new
            {
                state = "failed",
                utc = DateTimeOffset.UtcNow,
                error = ex.Message,
                sourcePreserved = true,
                log = result.Log
            });
            return result;
        }
    }

    private sealed record ImportStats(int Imported, int Skipped);
    private sealed record MergeStats(int Imported, int Skipped, int Conflicts, int Errors);

    private static async Task EnsureIntegrityAsync(string dbPath, CancellationToken ct)
    {
        if (!File.Exists(dbPath))
            throw new FileNotFoundException("Source DB missing", dbPath);

        await using var conn = OpenRo(dbPath);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using (var q = conn.CreateCommand())
        {
            q.CommandText = "PRAGMA query_only = ON;";
            await q.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        var integrity = (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))?.ToString();
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Source integrity_check failed: " + integrity);

        await using var tables = conn.CreateCommand();
        tables.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='arts' LIMIT 1;";
        if (await tables.ExecuteScalarAsync(ct).ConfigureAwait(false) is null)
            throw new InvalidOperationException("Incompatible schema: arts table missing.");

        await using var ver = conn.CreateCommand();
        ver.CommandText = "PRAGMA user_version;";
        var v = Convert.ToInt32(await ver.ExecuteScalarAsync(ct).ConfigureAwait(false));
        if (v > SchemaMigrator.CurrentVersion)
            throw new InvalidOperationException($"Incompatible schema: user_version {v}.");
    }

    private static async Task<bool> IsProfileEmptyAsync(ProfilePaths paths, CancellationToken ct)
    {
        if (!File.Exists(paths.DatabasePath)) return true;
        var arts = await CountAsync(paths.DatabasePath, "arts", ct).ConfigureAwait(false);
        return arts <= 0;
    }

    private async Task<ImportStats> ImportLegacyIntoNativeAsync(
        string sourceRoot,
        string legacyDb,
        ProfilePaths paths,
        bool forceReplace,
        CancellationToken ct,
        Action<string> log)
    {
        var fullDir = Path.Combine(sourceRoot, "data", "uploads", "full");
        if (!Directory.Exists(fullDir))
            fullDir = Path.Combine(sourceRoot, "media", "originals");

        var tempDb = Path.Combine(Path.GetTempPath(), "ArtVaultLegacyCopy", Guid.NewGuid().ToString("N"), "legacy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(tempDb)!);

        try
        {
            await BackupSqliteReadOnlyAsync(legacyDb, tempDb, ct).ConfigureAwait(false);

            if (File.Exists(paths.DatabasePath) && forceReplace)
            {
                File.Delete(paths.DatabasePath);
                foreach (var side in new[] { paths.DatabasePath + "-wal", paths.DatabasePath + "-shm" })
                    if (File.Exists(side)) File.Delete(side);
            }

            var db = new SqliteDatabase(paths.DatabasePath);
            await db.OpenAsync(ct).ConfigureAwait(false);
            await SchemaMigrator.MigrateAsync(db, ct).ConfigureAwait(false);

            var folderIdMap = new Dictionary<long, long>();
            HashSet<long> artIds = [];

            await db.InTransactionAsync(async (conn, tx, token) =>
            {
                await CopyGamesAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                folderIdMap = await CopyFoldersAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                await CopyTagsAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                await CopyCharactersAsync(tempDb, conn, tx, token).ConfigureAwait(false);
                artIds = await CopyArtsAsync(tempDb, conn, tx, folderIdMap, token).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);

            var imported = 0;
            var skipped = 0;
            foreach (var artId in artIds)
            {
                ct.ThrowIfCancellationRequested();
                var src = ResolveFull(fullDir, artId);
                if (src is null)
                {
                    skipped++;
                    continue;
                }

                var ext = Path.GetExtension(src).TrimStart('.').ToLowerInvariant();
                var destRel = $"media/originals/{artId}.{ext}";
                var dest = paths.ResolveUnderProfile(destRel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest, overwrite: true);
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

                ClassicMediaPipeline.TryRebuildThumbAndCover(paths, artId, destRel);
                imported++;
            }

            await db.ExecuteAsync(async (conn, token) =>
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            await db.DisposeAsync().ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            log($"Staging import: {imported} media, {skipped} missing originals, {artIds.Count} arts.");
            return new ImportStats(artIds.Count, skipped);
        }
        finally
        {
            try
            {
                var tempRoot = Path.GetDirectoryName(tempDb);
                if (tempRoot is not null && Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, true);
            }
            catch { /* ignore */ }
        }
    }

    private static async Task<MergeStats> MergeStagingIntoTargetAsync(
        ProfilePaths staging, ProfilePaths target, CancellationToken ct, Action<string> log)
    {
        // Ensure target schema
        var targetDb = new SqliteDatabase(target.DatabasePath);
        await targetDb.OpenAsync(ct).ConfigureAwait(false);
        await SchemaMigrator.MigrateAsync(targetDb, ct).ConfigureAwait(false);
        await targetDb.DisposeAsync().ConfigureAwait(false);

        var existingSha = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var conn = OpenRo(target.DatabasePath))
        {
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT content_sha256 FROM arts WHERE content_sha256 IS NOT NULL AND content_sha256 != '';";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
                existingSha.Add(r.GetString(0));
        }

        // Map staging games/tags into target
        await using var src = OpenRo(staging.DatabasePath);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await using var dst = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = target.DatabasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString());
        await dst.OpenAsync(ct).ConfigureAwait(false);

        var imported = 0;
        var skipped = 0;
        var conflicts = 0;
        var errors = 0;

        // Upsert games
        await using (var g = src.CreateCommand())
        {
            g.CommandText = "SELECT id, name, color, sort FROM games;";
            await using var gr = await g.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await gr.ReadAsync(ct).ConfigureAwait(false))
            {
                await using var ins = dst.CreateCommand();
                ins.CommandText = "INSERT OR IGNORE INTO games(id,name,color,sort) VALUES($id,$n,$c,$s);";
                ins.Parameters.AddWithValue("$id", gr.GetString(0));
                ins.Parameters.AddWithValue("$n", gr.GetString(1));
                ins.Parameters.AddWithValue("$c", gr.IsDBNull(2) ? "var(--accent)" : gr.GetString(2));
                ins.Parameters.AddWithValue("$s", gr.IsDBNull(3) ? 999 : gr.GetInt32(3));
                await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        var folderMap = new Dictionary<long, long>();
        await using (var f = src.CreateCommand())
        {
            f.CommandText = "SELECT id, name FROM folders;";
            await using var fr = await f.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await fr.ReadAsync(ct).ConfigureAwait(false))
            {
                var legacyId = fr.GetInt64(0);
                var name = fr.GetString(1);
                await using var find = dst.CreateCommand();
                find.CommandText = "SELECT id FROM folders WHERE name=$n LIMIT 1;";
                find.Parameters.AddWithValue("$n", name);
                var existing = await find.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (existing is long el)
                {
                    folderMap[legacyId] = el;
                    continue;
                }
                if (existing is not null)
                {
                    folderMap[legacyId] = Convert.ToInt64(existing);
                    continue;
                }
                await using var ins = dst.CreateCommand();
                ins.CommandText = "INSERT INTO folders(name) VALUES($n); SELECT last_insert_rowid();";
                ins.Parameters.AddWithValue("$n", name);
                var newId = Convert.ToInt64(await ins.ExecuteScalarAsync(ct).ConfigureAwait(false));
                folderMap[legacyId] = newId;
            }
        }

        var charMap = new Dictionary<long, long>();
        await using (var c = src.CreateCommand())
        {
            c.CommandText = "SELECT id, game_id, name, sort FROM characters;";
            await using var cr = await c.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await cr.ReadAsync(ct).ConfigureAwait(false))
            {
                var legacyId = cr.GetInt64(0);
                var gameId = cr.IsDBNull(1) ? null : cr.GetString(1);
                var name = cr.GetString(2);
                await using var find = dst.CreateCommand();
                find.CommandText = gameId is null
                    ? "SELECT id FROM characters WHERE name=$n AND game_id IS NULL LIMIT 1;"
                    : "SELECT id FROM characters WHERE name=$n AND game_id=$g LIMIT 1;";
                find.Parameters.AddWithValue("$n", name);
                if (gameId is not null) find.Parameters.AddWithValue("$g", gameId);
                var existing = await find.ExecuteScalarAsync(ct).ConfigureAwait(false);
                if (existing is not null)
                {
                    charMap[legacyId] = Convert.ToInt64(existing);
                    continue;
                }
                await using var ins = dst.CreateCommand();
                ins.CommandText = "INSERT INTO characters(game_id, name, sort) VALUES($g,$n,$s); SELECT last_insert_rowid();";
                ins.Parameters.AddWithValue("$g", (object?)gameId ?? DBNull.Value);
                ins.Parameters.AddWithValue("$n", name);
                ins.Parameters.AddWithValue("$s", cr.IsDBNull(3) ? 999 : cr.GetInt32(3));
                charMap[legacyId] = Convert.ToInt64(await ins.ExecuteScalarAsync(ct).ConfigureAwait(false));
            }
        }

        await using (var a = src.CreateCommand())
        {
            a.CommandText = """
                SELECT id, title, game_id, character_id, added_at, fav, aspect, media_ext, content_sha256, original_relpath
                FROM arts;
                """;
            await using var ar = await a.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await ar.ReadAsync(ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var sha = ar.IsDBNull(8) ? null : ar.GetString(8);
                    if (!string.IsNullOrWhiteSpace(sha) && existingSha.Contains(sha))
                    {
                        skipped++;
                        continue;
                    }

                    var rel = ar.IsDBNull(9) ? null : ar.GetString(9);
                    if (string.IsNullOrWhiteSpace(rel))
                    {
                        skipped++;
                        continue;
                    }

                    var srcMedia = staging.ResolveUnderProfile(rel);
                    if (!File.Exists(srcMedia))
                    {
                        errors++;
                        continue;
                    }

                    long? charId = null;
                    if (!ar.IsDBNull(3))
                    {
                        var legacyChar = ar.GetInt64(3);
                        if (charMap.TryGetValue(legacyChar, out var mapped))
                            charId = mapped;
                    }

                    await using var ins = dst.CreateCommand();
                    ins.CommandText = """
                        INSERT INTO arts(title, game_id, character_id, added_at, updated_at, fav, aspect, media_ext, content_sha256, original_relpath)
                        VALUES($t,$g,$c,$a,$u,$f,$as,$e,$sha,NULL);
                        SELECT last_insert_rowid();
                        """;
                    var added = ar.IsDBNull(4) ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : ar.GetInt64(4);
                    ins.Parameters.AddWithValue("$t", ar.IsDBNull(1) ? DBNull.Value : ar.GetString(1));
                    ins.Parameters.AddWithValue("$g", ar.IsDBNull(2) ? DBNull.Value : ar.GetString(2));
                    ins.Parameters.AddWithValue("$c", (object?)charId ?? DBNull.Value);
                    ins.Parameters.AddWithValue("$a", added);
                    ins.Parameters.AddWithValue("$u", added);
                    ins.Parameters.AddWithValue("$f", ar.IsDBNull(5) ? 0 : ar.GetInt32(5));
                    ins.Parameters.AddWithValue("$as", ar.IsDBNull(6) ? 1.4 : ar.GetDouble(6));
                    ins.Parameters.AddWithValue("$e", ar.IsDBNull(7) ? "webp" : ar.GetString(7));
                    ins.Parameters.AddWithValue("$sha", (object?)sha ?? DBNull.Value);
                    var newId = Convert.ToInt64(await ins.ExecuteScalarAsync(ct).ConfigureAwait(false));

                    var ext = Path.GetExtension(srcMedia).TrimStart('.').ToLowerInvariant();
                    var destRel = $"media/originals/{newId}.{ext}";
                    var destMedia = target.ResolveUnderProfile(destRel);
                    Directory.CreateDirectory(Path.GetDirectoryName(destMedia)!);
                    File.Copy(srcMedia, destMedia, overwrite: false);

                    await using var up = dst.CreateCommand();
                    up.CommandText = "UPDATE arts SET original_relpath=$p, media_ext=$e WHERE id=$id;";
                    up.Parameters.AddWithValue("$p", destRel.Replace('\\', '/'));
                    up.Parameters.AddWithValue("$e", ext);
                    up.Parameters.AddWithValue("$id", newId);
                    await up.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

                    // Folders from staging links
                    var stagingArtId = ar.GetInt64(0);
                    await using (var fl = src.CreateCommand())
                    {
                        fl.CommandText = "SELECT folder_id FROM art_folders WHERE art_id=$a;";
                        fl.Parameters.AddWithValue("$a", stagingArtId);
                        await using var flr = await fl.ExecuteReaderAsync(ct).ConfigureAwait(false);
                        while (await flr.ReadAsync(ct).ConfigureAwait(false))
                        {
                            if (!folderMap.TryGetValue(flr.GetInt64(0), out var fid)) continue;
                            await using var link = dst.CreateCommand();
                            link.CommandText = "INSERT OR IGNORE INTO art_folders(art_id, folder_id) VALUES($a,$f);";
                            link.Parameters.AddWithValue("$a", newId);
                            link.Parameters.AddWithValue("$f", fid);
                            await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }
                    }

                    await using (var tl = src.CreateCommand())
                    {
                        tl.CommandText = "SELECT tag_name FROM art_tags WHERE art_id=$a;";
                        tl.Parameters.AddWithValue("$a", stagingArtId);
                        await using var tlr = await tl.ExecuteReaderAsync(ct).ConfigureAwait(false);
                        while (await tlr.ReadAsync(ct).ConfigureAwait(false))
                        {
                            var tag = tlr.GetString(0);
                            await using var tagIns = dst.CreateCommand();
                            tagIns.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
                            tagIns.Parameters.AddWithValue("$n", tag);
                            await tagIns.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                            await using var link = dst.CreateCommand();
                            link.CommandText = "INSERT OR IGNORE INTO art_tags(art_id, tag_name) VALUES($a,$t);";
                            link.Parameters.AddWithValue("$a", newId);
                            link.Parameters.AddWithValue("$t", tag);
                            await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                        }
                    }

                    ClassicMediaPipeline.TryRebuildThumbAndCover(target, newId, destRel);
                    if (!string.IsNullOrWhiteSpace(sha)) existingSha.Add(sha);
                    imported++;
                }
                catch (IOException)
                {
                    conflicts++;
                }
                catch
                {
                    errors++;
                }
            }
        }

        SqliteConnection.ClearAllPools();
        log($"Merge: imported={imported}, skipped={skipped}, conflicts={conflicts}, errors={errors}");
        return new MergeStats(imported, skipped, conflicts, errors);
    }

    #region Entity copy (from temp legacy backup)

    private static async Task CopyGamesAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenRo(legacyDb);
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

    private static async Task<Dictionary<long, long>> CopyFoldersAsync(
        string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        var map = new Dictionary<long, long>();
        await using var src = OpenRo(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);

        // Express uses cats; native uses folders
        var table = await TableExistsAsync(src, "cats", ct).ConfigureAwait(false) ? "cats" : "folders";
        await using var read = src.CreateCommand();
        read.CommandText = $"SELECT id, name FROM {table};";
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var legacyId = reader.GetInt64(0);
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR REPLACE INTO folders(id, name) VALUES($id,$n);";
            ins.Parameters.AddWithValue("$id", legacyId);
            ins.Parameters.AddWithValue("$n", reader.GetString(1));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            map[legacyId] = legacyId;
        }
        return map;
    }

    private static async Task CopyTagsAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenRo(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);
        await using var read = src.CreateCommand();
        read.CommandText = "SELECT name FROM tags;";
        try
        {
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
        catch { /* optional */ }
    }

    private static async Task CopyCharactersAsync(string legacyDb, SqliteConnection dest, SqliteTransaction tx, CancellationToken ct)
    {
        await using var src = OpenRo(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);
        var table = await TableExistsAsync(src, "chars", ct).ConfigureAwait(false) ? "chars" : "characters";
        await using var read = src.CreateCommand();
        read.CommandText = table == "chars"
            ? "SELECT id, gameId, name, sort FROM chars;"
            : "SELECT id, game_id, name, sort FROM characters;";
        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR REPLACE INTO characters(id, game_id, name, cover_art_id, sort)
                VALUES($id,$g,$n,NULL,$s);
                """;
            ins.Parameters.AddWithValue("$id", reader.GetInt64(0));
            ins.Parameters.AddWithValue("$g", reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1));
            ins.Parameters.AddWithValue("$n", reader.GetString(2));
            ins.Parameters.AddWithValue("$s", reader.IsDBNull(3) ? 999 : reader.GetInt32(3));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<HashSet<long>> CopyArtsAsync(
        string legacyDb, SqliteConnection dest, SqliteTransaction tx,
        Dictionary<long, long> folderMap, CancellationToken ct)
    {
        var ids = new HashSet<long>();
        await using var src = OpenRo(legacyDb);
        await src.OpenAsync(ct).ConfigureAwait(false);

        var isLegacy = await TableExistsAsync(src, "chars", ct).ConfigureAwait(false);
        var version = isLegacy ? 0 : await SchemaMigrator.GetUserVersionAsync(src, ct).ConfigureAwait(false);
        var trashColumn = version >= 3 ? "deleted_at" : "NULL";
        var purgeColumn = version >= 4 ? "purge_pending" : "0";
        await using var read = src.CreateCommand();
        read.CommandText = isLegacy
            ? """
              SELECT id, title, gameId, charId, cats, tags, addedAt, fav, aspect, IFNULL(mediaExt,'webp'), NULL, 0
              FROM arts;
              """
            : $"""
              SELECT id, title, game_id, character_id, NULL, NULL, added_at, fav, aspect, IFNULL(media_ext,'webp'), {trashColumn}, {purgeColumn}
              FROM arts;
              """;

        await using var reader = await read.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = reader.GetInt64(0);
            ids.Add(id);
            await using var ins = dest.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT OR REPLACE INTO arts(
                    id, title, game_id, character_id, added_at, updated_at, fav, aspect, media_ext, original_relpath, deleted_at, purge_pending)
                VALUES($id,$t,$g,$c,$a,$u,$f,$as,$e,NULL,$deleted,$purge);
                """;
            var added = reader.IsDBNull(6) ? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() : reader.GetInt64(6);
            ins.Parameters.AddWithValue("$id", id);
            ins.Parameters.AddWithValue("$t", reader.IsDBNull(1) ? DBNull.Value : reader.GetString(1));
            ins.Parameters.AddWithValue("$g", reader.IsDBNull(2) ? DBNull.Value : reader.GetString(2));
            ins.Parameters.AddWithValue("$c", reader.IsDBNull(3) ? DBNull.Value : reader.GetInt64(3));
            ins.Parameters.AddWithValue("$a", added);
            ins.Parameters.AddWithValue("$u", added);
            ins.Parameters.AddWithValue("$f", reader.IsDBNull(7) ? 0 : reader.GetInt32(7));
            ins.Parameters.AddWithValue("$as", reader.IsDBNull(8) ? 1.4 : reader.GetDouble(8));
            ins.Parameters.AddWithValue("$e", reader.GetString(9));
            ins.Parameters.AddWithValue("$deleted", reader.IsDBNull(10) ? DBNull.Value : reader.GetInt64(10));
            ins.Parameters.AddWithValue("$purge", reader.GetInt32(11));
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            if (isLegacy && !reader.IsDBNull(4))
            {
                foreach (var folderLegacy in ParseLongArray(reader.GetString(4)))
                {
                    if (!folderMap.TryGetValue(folderLegacy, out var folderId)) continue;
                    await using var link = dest.CreateCommand();
                    link.Transaction = tx;
                    link.CommandText = "INSERT OR IGNORE INTO art_folders(art_id, folder_id) VALUES($a,$f);";
                    link.Parameters.AddWithValue("$a", id);
                    link.Parameters.AddWithValue("$f", folderId);
                    await link.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            if (isLegacy && !reader.IsDBNull(5))
            {
                foreach (var tag in ParseStringArray(reader.GetString(5)))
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
        }

        return ids;
    }

    #endregion

    private static async Task BackupSqliteReadOnlyAsync(string sourceDb, string destDb, CancellationToken ct)
    {
        SQLitePCL.Batteries_V2.Init();
        await using var src = OpenRo(sourceDb);
        await using var dst = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destDb,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());
        await src.OpenAsync(ct).ConfigureAwait(false);
        await dst.OpenAsync(ct).ConfigureAwait(false);
        src.BackupDatabase(dst);
    }

    private static SqliteConnection OpenRo(string path) =>
        new(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());

    private static async Task<bool> TableExistsAsync(SqliteConnection conn, string table, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$n LIMIT 1;";
        cmd.Parameters.AddWithValue("$n", table);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is not null;
    }

    private static string? ResolveFull(string fullDir, long id)
    {
        if (!Directory.Exists(fullDir)) return null;
        foreach (var ext in ExtOrder)
        {
            var p = Path.Combine(fullDir, id + ext);
            if (File.Exists(p)) return p;
        }
        // native layout may already be id.ext in originals
        try
        {
            foreach (var f in Directory.EnumerateFiles(fullDir, id + ".*"))
                return f;
        }
        catch { /* ignore */ }
        return null;
    }

    private static IEnumerable<long> ParseLongArray(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var n))
                    yield return n;
                else if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), out var s))
                    yield return s;
            }
        }
        finally { /* empty */ }
    }

    private static IEnumerable<string> ParseStringArray(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "[]" : json);
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) yield return s;
                }
            }
        }
        finally { /* empty */ }
    }

    private static async Task CopyDirectoryAsync(string src, string dest, CancellationToken ct)
    {
        Directory.CreateDirectory(dest);
        foreach (var dir in Directory.GetDirectories(src, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(dest, Path.GetRelativePath(src, dir)));
        foreach (var file in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.Combine(dest, Path.GetRelativePath(src, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024, FileOptions.SequentialScan);
            await using var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, FileOptions.SequentialScan);
            await input.CopyToAsync(output, ct).ConfigureAwait(false);
        }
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

    private static async Task<string> Sha256FileAsync(string path, CancellationToken ct)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
