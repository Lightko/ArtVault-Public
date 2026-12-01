namespace ArtVault.Infrastructure.Sqlite;

using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using Microsoft.Data.Sqlite;

internal sealed class GameRepository(SqliteDatabase db) : IGameRepository
{
    public Task<IReadOnlyList<Game>> ListAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, color, sort FROM games ORDER BY sort ASC, id ASC;";
            var list = new List<Game>();
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new Game
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Color = reader.GetString(2),
                    Sort = reader.GetInt32(3)
                });
            }
            return (IReadOnlyList<Game>)list;
        }, ct);

    public Task<Game?> GetAsync(string id, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, color, sort FROM games WHERE id = $id COLLATE NOCASE;";
            cmd.Parameters.AddWithValue("$id", id);
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return new Game
            {
                Id = reader.GetString(0),
                Name = reader.GetString(1),
                Color = reader.GetString(2),
                Sort = reader.GetInt32(3)
            };
        }, ct);

    public Task UpsertAsync(Game game, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO games(id, name, color, sort) VALUES($id,$name,$color,$sort)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, color=excluded.color, sort=excluded.sort;
                """;
            cmd.Parameters.AddWithValue("$id", game.Id);
            cmd.Parameters.AddWithValue("$name", game.Name);
            cmd.Parameters.AddWithValue("$color", game.Color);
            cmd.Parameters.AddWithValue("$sort", game.Sort);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task<string> UpdateIdAsync(string oldId, string newId, string? name, string? color, int? sort, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using (var get = conn.CreateCommand())
            {
                get.Transaction = tx;
                get.CommandText = "SELECT id, name, color, sort FROM games WHERE id=$id;";
                get.Parameters.AddWithValue("$id", oldId);
                await using var reader = await get.ExecuteReaderAsync(token).ConfigureAwait(false);
                if (!await reader.ReadAsync(token).ConfigureAwait(false))
                    throw new InvalidOperationException("Game not found.");
                name ??= reader.GetString(1);
                color ??= reader.GetString(2);
                sort ??= reader.GetInt32(3);
            }

            if (!string.Equals(oldId, newId, StringComparison.OrdinalIgnoreCase))
            {
                if (await ExistsAsync(conn, tx, newId, token).ConfigureAwait(false))
                    throw new InvalidOperationException("code exists");

                await using var insert = conn.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT INTO games(id,name,color,sort) VALUES($id,$name,$color,$sort);";
                insert.Parameters.AddWithValue("$id", newId);
                insert.Parameters.AddWithValue("$name", name);
                insert.Parameters.AddWithValue("$color", color);
                insert.Parameters.AddWithValue("$sort", sort.Value);
                await insert.ExecuteNonQueryAsync(token).ConfigureAwait(false);

                foreach (var sql in new[]
                         {
                             "UPDATE arts SET game_id=$n WHERE game_id=$o;",
                             "UPDATE characters SET game_id=$n WHERE game_id=$o;",
                             "DELETE FROM games WHERE id=$o;"
                         })
                {
                    await using var cmd = conn.CreateCommand();
                    cmd.Transaction = tx;
                    cmd.CommandText = sql;
                    cmd.Parameters.AddWithValue("$n", newId);
                    cmd.Parameters.AddWithValue("$o", oldId);
                    await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                }
                return newId;
            }

            await using var upd = conn.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE games SET name=$name, color=$color, sort=$sort WHERE id=$id;";
            upd.Parameters.AddWithValue("$id", oldId);
            upd.Parameters.AddWithValue("$name", name);
            upd.Parameters.AddWithValue("$color", color);
            upd.Parameters.AddWithValue("$sort", sort.Value);
            await upd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return oldId;
        }, ct);

    public Task DeleteAsync(string id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM games WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task ReorderAsync(IReadOnlyList<string> orderedIds, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            for (var i = 0; i < orderedIds.Count; i++)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE games SET sort=$s WHERE id=$id;";
                cmd.Parameters.AddWithValue("$s", i + 1);
                cmd.Parameters.AddWithValue("$id", orderedIds[i]);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return true;
        }, ct);

    private static async Task<bool> ExistsAsync(SqliteConnection conn, SqliteTransaction tx, string id, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM games WHERE id=$id COLLATE NOCASE LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        var o = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return o is not null;
    }
}
