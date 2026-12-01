namespace ArtVault.Infrastructure.Sqlite;

using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using Microsoft.Data.Sqlite;

internal sealed class CharacterRepository(SqliteDatabase db) : ICharacterRepository
{
    public Task<IReadOnlyList<Character>> ListAsync(string? gameId = null, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT c.id, c.game_id, c.name,
                       CASE WHEN a.deleted_at IS NULL THEN c.cover_art_id END, c.sort
                FROM characters c LEFT JOIN arts a ON a.id=c.cover_art_id
                """ + (gameId is null ? "" : " WHERE c.game_id=$g ") + " ORDER BY c.sort ASC, c.id ASC;";
            if (gameId is not null) cmd.Parameters.AddWithValue("$g", gameId);
            var list = new List<Character>();
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                list.Add(Read(reader));
            return (IReadOnlyList<Character>)list;
        }, ct);

    public Task<Character?> GetAsync(long id, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, game_id, name, cover_art_id, sort FROM characters WHERE id=$id;";
            cmd.Parameters.AddWithValue("$id", id);
            await using var reader = await cmd.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return Read(reader);
        }, ct);

    public Task<long> InsertAsync(Character character, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO characters(game_id, name, cover_art_id, sort)
                VALUES($g,$n,$c,$s);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$g", (object?)character.GameId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$n", character.Name);
            cmd.Parameters.AddWithValue("$c", (object?)character.CoverArtId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", character.Sort);
            var id = await cmd.ExecuteScalarAsync(token).ConfigureAwait(false);
            return Convert.ToInt64(id);
        }, ct);

    public Task UpdateAsync(Character character, CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE characters SET game_id=$g, name=$n, cover_art_id=$c, sort=$s WHERE id=$id;
                """;
            cmd.Parameters.AddWithValue("$id", character.Id);
            cmd.Parameters.AddWithValue("$g", (object?)character.GameId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$n", character.Name);
            cmd.Parameters.AddWithValue("$c", (object?)character.CoverArtId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", character.Sort);
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task DeleteAsync(long id, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            await using var clear = conn.CreateCommand();
            clear.Transaction = tx;
            clear.CommandText = "UPDATE arts SET character_id=NULL WHERE character_id=$id;";
            clear.Parameters.AddWithValue("$id", id);
            await clear.ExecuteNonQueryAsync(token).ConfigureAwait(false);

            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM characters WHERE id=$id;";
            del.Parameters.AddWithValue("$id", id);
            await del.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken ct = default) =>
        db.InTransactionAsync(async (conn, tx, token) =>
        {
            for (var i = 0; i < orderedIds.Count; i++)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE characters SET sort=$s WHERE id=$id;";
                cmd.Parameters.AddWithValue("$s", i + 1);
                cmd.Parameters.AddWithValue("$id", orderedIds[i]);
                await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
            return true;
        }, ct);

    private static Character Read(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        GameId = reader.IsDBNull(1) ? null : reader.GetString(1),
        Name = reader.GetString(2),
        CoverArtId = reader.IsDBNull(3) ? null : reader.GetInt64(3),
        Sort = reader.GetInt32(4)
    };
}
