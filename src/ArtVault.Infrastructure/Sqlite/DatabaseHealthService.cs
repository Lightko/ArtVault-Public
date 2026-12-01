namespace ArtVault.Infrastructure.Sqlite;

using ArtVault.Application.Abstractions;
using Microsoft.Data.Sqlite;

internal sealed class DatabaseHealthService(SqliteDatabase db) : IDatabaseHealthService
{
    public Task<int> GetUserVersionAsync(CancellationToken ct = default) =>
        db.ExecuteAsync((conn, token) => SchemaMigrator.GetUserVersionAsync(conn, token), ct);

    public Task<string> IntegrityCheckAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var result = await cmd.ExecuteScalarAsync(token).ConfigureAwait(false);
            return Convert.ToString(result) ?? "unknown";
        }, ct);

    public Task CheckpointAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(async (conn, token) =>
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            await cmd.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            return true;
        }, ct);
}
