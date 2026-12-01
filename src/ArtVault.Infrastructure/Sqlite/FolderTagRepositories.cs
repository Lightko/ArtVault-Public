namespace ArtVault.Infrastructure.Sqlite;

using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using Microsoft.Data.Sqlite;

internal sealed class FolderRepository(SqliteDatabase db) : IFolderRepository
{
    public Task<IReadOnlyList<Folder>> ListAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name FROM folders ORDER BY name COLLATE NOCASE;";
            var list = new List<Folder>();
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                list.Add(new Folder { Id = reader.GetInt64(0), Name = reader.GetString(1) });
            return (IReadOnlyList<Folder>)list;
        }, ct);

    public Task<Folder?> GetAsync(long id, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name FROM folders WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return new Folder { Id = reader.GetInt64(0), Name = reader.GetString(1) };
        }, ct);

    public Task<long> InsertAsync(string name, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO folders(name) VALUES($n); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$n", name);
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(token).ConfigureAwait(false));
        }, ct);

    public Task UpdateAsync(long id, string name, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE folders SET name=$n WHERE id=$id;";
            cmd.Parameters.AddWithValue("$n", name);
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DeleteAsync(long id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            // Clear junctions explicitly — do not rely solely on FK CASCADE
            // (some migrated DBs may have older art_folders definitions).
            await using (var clear = conn.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM art_folders WHERE folder_id=$id;";
                clear.Parameters.AddWithValue("$id", id);
                await clear.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM folders WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            var n = await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            if (n == 0)
                throw new InvalidOperationException("Категория не найдена.");
            return true;
        }, ct);
}

internal sealed class TagRepository(SqliteDatabase db) : ITagRepository
{
    public Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name FROM tags ORDER BY name COLLATE NOCASE;";
            var list = new List<string>();
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                list.Add(reader.GetString(0));
            return (IReadOnlyList<string>)list;
        }, ct);

    public Task<IReadOnlyList<TagMeta>> ListMetaAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT name, color, hidden, system_key FROM tag_meta ORDER BY name COLLATE NOCASE;";
            var list = new List<TagMeta>();
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new TagMeta
                {
                    Name = reader.GetString(0),
                    Color = reader.IsDBNull(1) ? null : reader.GetString(1),
                    IsHidden = reader.GetInt32(2) != 0,
                    SystemKey = reader.IsDBNull(3) ? null : reader.GetString(3)
                });
            }
            return (IReadOnlyList<TagMeta>)list;
        }, ct);

    public Task UpsertMetaAsync(TagMeta meta, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var ensure = conn.CreateCommand();
            ensure.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
            ensure.Parameters.AddWithValue("$n", meta.Name);
            await ensure.ExecuteNonQueryAsync(token).ConfigureAwait(false);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO tag_meta(name, color, hidden, system_key) VALUES($n,$c,$h,$sk)
                ON CONFLICT(name) DO UPDATE SET
                    color=excluded.color,
                    hidden=excluded.hidden,
                    system_key=COALESCE(tag_meta.system_key, excluded.system_key);
                """;
            cmd.Parameters.AddWithValue("$n", meta.Name);
            cmd.Parameters.AddWithValue("$c", (object?)meta.Color ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$h", meta.IsHidden ? 1 : 0);
            cmd.Parameters.AddWithValue("$sk", (object?)meta.SystemKey ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task EnsureTagAsync(string name, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO tags(name) VALUES($n);";
            cmd.Parameters.AddWithValue("$n", name);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DeleteMetaAsync(string name, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM tag_meta WHERE name=$n COLLATE NOCASE AND system_key IS NULL;";
            cmd.Parameters.AddWithValue("$n", name);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DeleteAsync(string name, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using (var guard = conn.CreateCommand())
            {
                guard.Transaction = tx;
                guard.CommandText = "SELECT system_key FROM tag_meta WHERE name=$n COLLATE NOCASE;";
                guard.Parameters.AddWithValue("$n", name);
                var sk = await guard.ExecuteScalarAsync(token).ConfigureAwait(false) as string;
                if (!string.IsNullOrWhiteSpace(sk))
                    throw new InvalidOperationException("Системный тег нельзя удалить.");
            }

            foreach (var sql in new[]
                     {
                         "DELETE FROM art_tags WHERE tag_name=$n COLLATE NOCASE;",
                         "DELETE FROM tag_meta WHERE name=$n COLLATE NOCASE;",
                         "DELETE FROM tags WHERE name=$n COLLATE NOCASE;"
                     })
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$n", name);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return true;
        }, ct);
}
