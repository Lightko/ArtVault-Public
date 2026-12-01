namespace ArtVault.Infrastructure.Sqlite;

using System.Text;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using Microsoft.Data.Sqlite;

internal sealed class ArtRepository(SqliteDatabase db) : IArtRepository
{
    private const string Columns = """
        a.id, a.title, a.game_id, a.character_id, a.added_at, a.updated_at, a.fav, a.aspect,
        a.media_ext, a.width, a.height, a.content_sha256, a.original_relpath, a.deleted_at, a.purge_pending
        """;

    public Task<PagedResult<Art>> QueryAsync(ArtQuery query, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            var page = Math.Max(1, query.Page);
            var pageSize = Math.Clamp(query.PageSize, 1, 500);
            var where = new StringBuilder(query.TrashedOnly
                ? " WHERE a.deleted_at IS NOT NULL "
                : " WHERE a.deleted_at IS NULL ");
            var args = new List<SqliteParameter>();

            void Add(string name, object value)
            {
                args.Add(new SqliteParameter(name, value));
            }

            if (query.BeforeId is long beforeId)
            {
                where.Append(" AND a.id<$beforeId ");
                Add("$beforeId", beforeId);
            }

            if (!string.IsNullOrWhiteSpace(query.GameId))
            {
                where.Append(" AND a.game_id=$game ");
                Add("$game", query.GameId);
            }
            if (query.CharacterId is long cid)
            {
                where.Append(" AND a.character_id=$char ");
                Add("$char", cid);
            }
            if (query.FolderId is long fid)
            {
                where.Append(" AND EXISTS(SELECT 1 FROM art_folders af WHERE af.art_id=a.id AND af.folder_id=$folder) ");
                Add("$folder", fid);
            }
            if (!string.IsNullOrWhiteSpace(query.Tag))
            {
                where.Append(" AND EXISTS(SELECT 1 FROM art_tags atg WHERE atg.art_id=a.id AND atg.tag_name=$tag COLLATE NOCASE) ");
                Add("$tag", query.Tag);
            }
            if (query.FavoriteOnly == true)
                where.Append(" AND a.fav=1 ");
            if (!query.IncludeHiddenTagged)
            {
                where.Append("""
                     AND NOT EXISTS(
                        SELECT 1 FROM art_tags ht
                        INNER JOIN tag_meta tm ON tm.name=ht.tag_name COLLATE NOCASE
                        WHERE ht.art_id=a.id AND tm.hidden=1)
                    """);
            }
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                where.Append("""
                     AND (
                        IFNULL(a.title,'') LIKE $q
                        OR IFNULL(a.game_id,'') LIKE $q
                        OR EXISTS(SELECT 1 FROM games g WHERE g.id=a.game_id AND g.name LIKE $q)
                        OR EXISTS(SELECT 1 FROM characters c WHERE c.id=a.character_id AND c.name LIKE $q)
                        OR EXISTS(SELECT 1 FROM art_tags t WHERE t.art_id=a.id AND t.tag_name LIKE $q)
                     )
                    """);
                Add("$q", "%" + query.Search.Trim() + "%");
            }

            var order = query.TrashedOnly ? "a.deleted_at DESC, a.id DESC" : query.Sort switch
            {
                ArtSort.AddedAtAsc => "a.added_at ASC, a.id ASC",
                ArtSort.TitleAsc => "IFNULL(a.title,'') COLLATE NOCASE ASC, a.id ASC",
                ArtSort.TitleDesc => "IFNULL(a.title,'') COLLATE NOCASE DESC, a.id DESC",
                ArtSort.GameThenTitle => "IFNULL(a.game_id,'') COLLATE NOCASE ASC, IFNULL(a.title,'') COLLATE NOCASE ASC",
                ArtSort.IdDesc => "a.id DESC",
                _ => "a.added_at DESC, a.id DESC"
            };

            var total = 0;
            if (query.IncludeTotalCount)
            {
                await using var countCmd = conn.CreateCommand();
                countCmd.CommandText = "SELECT COUNT(*) FROM arts a " + where;
                foreach (var p in args) countCmd.Parameters.Add(Clone(p));
                total = Convert.ToInt32(await countCmd.ExecuteScalarAsync(token).ConfigureAwait(false));
            }

            await using var listCmd = conn.CreateCommand();
            listCmd.CommandText = $"""
                SELECT {Columns}
                FROM arts a
                {where}
                ORDER BY {order}
                LIMIT $limit OFFSET $offset;
                """;
            foreach (var p in args) listCmd.Parameters.Add(Clone(p));
            listCmd.Parameters.AddWithValue("$limit", pageSize);
            listCmd.Parameters.AddWithValue("$offset", (page - 1) * pageSize);

            var items = new List<Art>();
            await using var reader = await listCmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                items.Add(ReadArt(reader));

            foreach (var art in items)
            {
                art.FolderIds = await LoadFoldersAsync(conn, art.Id, token).ConfigureAwait(false);
                art.Tags = await LoadTagsAsync(conn, art.Id, token).ConfigureAwait(false);
            }

            return new PagedResult<Art>
            {
                Items = items,
                TotalCount = total,
                Page = page,
                PageSize = pageSize
            };
        }, ct);

    public Task<Art?> GetAsync(long id, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM arts a WHERE a.id=$id AND a.deleted_at IS NULL;";
            cmd.Parameters.AddWithValue("$id", id);
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            var art = ReadArt(reader);
            art.FolderIds = await LoadFoldersAsync(conn, art.Id, token).ConfigureAwait(false);
            art.Tags = await LoadTagsAsync(conn, art.Id, token).ConfigureAwait(false);
            return art;
        }, ct);

    public Task<bool> ContainsAsync(long id, bool inTrash, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = inTrash
                ? "SELECT EXISTS(SELECT 1 FROM arts WHERE id=$id AND deleted_at IS NOT NULL);"
                : "SELECT EXISTS(SELECT 1 FROM arts WHERE id=$id AND deleted_at IS NULL);";
            cmd.Parameters.AddWithValue("$id", id);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false)) != 0;
        }, ct);

    public Task<IReadOnlyDictionary<string, long>> ListContentShaIndexAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            var map = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT id, content_sha256 FROM arts
                WHERE deleted_at IS NULL AND content_sha256 IS NOT NULL AND TRIM(content_sha256) <> '';
                """;
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var sha = reader.GetString(1).Trim();
                if (sha.Length == 0) continue;
                // Keep the oldest id for a given hash.
                if (!map.ContainsKey(sha))
                    map[sha] = reader.GetInt64(0);
            }
            return (IReadOnlyDictionary<string, long>)map;
        }, ct);

    public Task<long> InsertAsync(Art art, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO arts(title, game_id, character_id, added_at, updated_at, fav, aspect, media_ext, width, height, content_sha256, original_relpath)
                VALUES($t,$g,$c,$a,$u,$f,$as,$m,$w,$h,$sha,$p);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$t", (object?)art.Title ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$g", (object?)art.GameId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$c", (object?)art.CharacterId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$a", art.AddedAtUnixMs == 0 ? now : art.AddedAtUnixMs);
            cmd.Parameters.AddWithValue("$u", art.UpdatedAtUnixMs == 0 ? now : art.UpdatedAtUnixMs);
            cmd.Parameters.AddWithValue("$f", art.IsFavorite ? 1 : 0);
            cmd.Parameters.AddWithValue("$as", art.Aspect);
            cmd.Parameters.AddWithValue("$m", art.MediaExt);
            cmd.Parameters.AddWithValue("$w", (object?)art.Width ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$h", (object?)art.Height ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sha", (object?)art.ContentSha256 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$p", (object?)art.OriginalRelativePath ?? DBNull.Value);
            var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
            await ReplaceRelationsAsync(conn, tx, id, art.FolderIds, art.Tags, token).ConfigureAwait(false);
            return id;
        }, ct);

    public Task UpdateAsync(Art art, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE arts SET title=$t, game_id=$g, character_id=$c, added_at=$a, updated_at=$u, fav=$f,
                    aspect=$as, media_ext=$m, width=$w, height=$h, content_sha256=$sha, original_relpath=$p
                WHERE id=$id AND deleted_at IS NULL;
                """;
            cmd.Parameters.AddWithValue("$id", art.Id);
            cmd.Parameters.AddWithValue("$t", (object?)art.Title ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$g", (object?)art.GameId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$c", (object?)art.CharacterId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$a", art.AddedAtUnixMs);
            cmd.Parameters.AddWithValue("$u", now);
            cmd.Parameters.AddWithValue("$f", art.IsFavorite ? 1 : 0);
            cmd.Parameters.AddWithValue("$as", art.Aspect);
            cmd.Parameters.AddWithValue("$m", art.MediaExt);
            cmd.Parameters.AddWithValue("$w", (object?)art.Width ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$h", (object?)art.Height ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sha", (object?)art.ContentSha256 ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$p", (object?)art.OriginalRelativePath ?? DBNull.Value);
            var n = await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            if (n == 0) throw new InvalidOperationException("Art not found.");
            await ReplaceRelationsAsync(conn, tx, art.Id, art.FolderIds, art.Tags, token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DeleteAsync(long id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await DeleteRowAsync(conn, tx, id, token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task MoveToTrashAsync(long id, CancellationToken ct = default) =>
        ChangeTrashStateAsync(id, restore: false, ct);

    public Task MoveAllToTrashAsync(CancellationToken ct = default) =>
        ChangeTrashStateAsync(null, restore: false, ct);

    public Task<bool> RestoreAsync(long id, CancellationToken ct = default) =>
        ChangeTrashStateAsync(id, restore: true, ct);

    private Task<bool> ChangeTrashStateAsync(long? id, bool restore, CancellationToken ct) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = restore
                ? "UPDATE arts SET deleted_at=NULL WHERE id=$id AND deleted_at IS NOT NULL AND purge_pending=0;"
                : "UPDATE arts SET deleted_at=$now WHERE deleted_at IS NULL AND ($id IS NULL OR id=$id);";
            cmd.Parameters.AddWithValue("$id", (object?)id ?? DBNull.Value);
            if (!restore)
                cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            return await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    public Task<Art?> MarkPurgePendingAsync(long id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"SELECT {Columns} FROM arts a WHERE a.id=$id AND a.deleted_at IS NOT NULL;";
            cmd.Parameters.AddWithValue("$id", id);
            Art art;
            await using (var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
                art = ReadArt(reader);
            }
            cmd.CommandText = "UPDATE arts SET purge_pending=1 WHERE id=$id;";
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return art;
        }, ct);

    public Task CompletePurgeAsync(long id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM arts WHERE id=$id AND deleted_at IS NOT NULL AND purge_pending=1);";
            cmd.Parameters.AddWithValue("$id", id);
            if (Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false)) != 0)
                await DeleteRowAsync(conn, tx, id, token).ConfigureAwait(false);
            return true;
        }, ct);

    private static async Task DeleteRowAsync(SqliteConnection conn, SqliteTransaction tx, long id, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE characters SET cover_art_id=NULL WHERE cover_art_id=$id; DELETE FROM arts WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public Task BulkSetFavoriteAsync(IReadOnlyList<long> ids, bool favorite, CancellationToken ct = default) =>
        BulkIdsAsync(ids, async (conn, tx, id, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE arts SET fav=$f, updated_at=$u WHERE id=$id AND deleted_at IS NULL;";
            cmd.Parameters.AddWithValue("$f", favorite ? 1 : 0);
            cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
        }, ct);

    public Task BulkAddTagAsync(IReadOnlyList<long> ids, string tag, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var ensure = conn.CreateCommand();
            ensure.Transaction = tx;
            ensure.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
            ensure.Parameters.AddWithValue("$n", tag);
            await ensure.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            foreach (var id in ids)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR IGNORE INTO art_tags(art_id, tag_name)
                    SELECT id,$n FROM arts WHERE id=$id AND deleted_at IS NULL;
                    """;
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$n", tag);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return true;
        }, ct);

    public Task BulkSetFoldersAsync(IReadOnlyList<long> ids, IReadOnlyList<long> folderIds, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            foreach (var id in ids)
            {
                await using var clear = conn.CreateCommand();
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM art_folders WHERE art_id=(SELECT id FROM arts WHERE id=$id AND deleted_at IS NULL);";
                clear.Parameters.AddWithValue("$id", id);
                await clear.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                foreach (var folderId in folderIds)
                {
                    await using var ins = conn.CreateCommand();
                    ins.Transaction = tx;
                    ins.CommandText = """
                        INSERT OR IGNORE INTO art_folders(art_id, folder_id)
                        SELECT id,$f FROM arts WHERE id=$a AND deleted_at IS NULL;
                        """;
                    ins.Parameters.AddWithValue("$a", id);
                    ins.Parameters.AddWithValue("$f", folderId);
                    await ins.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }
            }
            return true;
        }, ct);

    public Task<LibraryCounts> GetCountsAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            async Task<int> Scalar(string sql)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = sql;
                return Convert.ToInt32(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
            }

            return new LibraryCounts
            {
                Arts = await Scalar("SELECT COUNT(*) FROM arts WHERE deleted_at IS NULL;").ConfigureAwait(false),
                Characters = await Scalar("SELECT COUNT(*) FROM characters;").ConfigureAwait(false),
                Games = await Scalar("SELECT COUNT(*) FROM games;").ConfigureAwait(false),
                Favorites = await Scalar("SELECT COUNT(*) FROM arts WHERE fav=1 AND deleted_at IS NULL;").ConfigureAwait(false),
                Folders = await Scalar("SELECT COUNT(*) FROM folders;").ConfigureAwait(false),
                Tags = await Scalar("SELECT COUNT(*) FROM tags;").ConfigureAwait(false)
            };
        }, ct);

    private Task BulkIdsAsync(IReadOnlyList<long> ids, Func<SqliteConnection, SqliteTransaction, long, CancellationToken, Task> perId, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            foreach (var id in ids)
                await perId(conn, tx, id, token).ConfigureAwait(false);
            return true;
        }, ct);

    private static async Task ReplaceRelationsAsync(
        SqliteConnection conn, SqliteTransaction tx, long artId,
        IReadOnlyList<long> folderIds, IReadOnlyList<string> tags, CancellationToken ct)
    {
        await using (var clearF = conn.CreateCommand())
        {
            clearF.Transaction = tx;
            clearF.CommandText = "DELETE FROM art_folders WHERE art_id=$id;";
            clearF.Parameters.AddWithValue("$id", artId);
            await clearF.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
        await using (var clearT = conn.CreateCommand())
        {
            clearT.Transaction = tx;
            clearT.CommandText = "DELETE FROM art_tags WHERE art_id=$id;";
            clearT.Parameters.AddWithValue("$id", artId);
            await clearT.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        foreach (var folderId in folderIds.Distinct())
        {
            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO art_folders(art_id, folder_id) VALUES($a,$f);";
            ins.Parameters.AddWithValue("$a", artId);
            ins.Parameters.AddWithValue("$f", folderId);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        foreach (var tag in tags.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await using var ensure = conn.CreateCommand();
            ensure.Transaction = tx;
            ensure.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
            ensure.Parameters.AddWithValue("$n", tag);
            await ensure.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT INTO art_tags(art_id, tag_name) VALUES($a,$n);";
            ins.Parameters.AddWithValue("$a", artId);
            ins.Parameters.AddWithValue("$n", tag);
            await ins.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }
    }

    private static async Task<IReadOnlyList<long>> LoadFoldersAsync(SqliteConnection conn, long artId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_id FROM art_folders WHERE art_id=$id ORDER BY folder_id;";
        cmd.Parameters.AddWithValue("$id", artId);
        var list = new List<long>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) list.Add(reader.GetInt64(0));
        return list;
    }

    private static async Task<IReadOnlyList<string>> LoadTagsAsync(SqliteConnection conn, long artId, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT tag_name FROM art_tags WHERE art_id=$id ORDER BY tag_name COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("$id", artId);
        var list = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false)) list.Add(reader.GetString(0));
        return list;
    }

    private static Art ReadArt(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        Title = reader.IsDBNull(1) ? null : reader.GetString(1),
        GameId = reader.IsDBNull(2) ? null : reader.GetString(2),
        CharacterId = reader.IsDBNull(3) ? null : reader.GetInt64(3),
        AddedAtUnixMs = reader.GetInt64(4),
        UpdatedAtUnixMs = reader.GetInt64(5),
        IsFavorite = reader.GetInt32(6) != 0,
        Aspect = reader.GetDouble(7),
        MediaExt = reader.GetString(8),
        Width = reader.IsDBNull(9) ? null : reader.GetInt32(9),
        Height = reader.IsDBNull(10) ? null : reader.GetInt32(10),
        ContentSha256 = reader.IsDBNull(11) ? null : reader.GetString(11),
        OriginalRelativePath = reader.IsDBNull(12) ? null : reader.GetString(12),
        DeletedAtUnixMs = reader.IsDBNull(13) ? null : reader.GetInt64(13),
        PurgePending = reader.GetInt32(14) != 0
    };

    private static SqliteParameter Clone(SqliteParameter p) =>
        new(p.ParameterName, p.Value ?? DBNull.Value);
}
