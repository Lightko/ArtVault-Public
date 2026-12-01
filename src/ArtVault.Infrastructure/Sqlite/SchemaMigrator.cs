namespace ArtVault.Infrastructure.Sqlite;

using Microsoft.Data.Sqlite;

public static class SchemaMigrator
{
    public const int CurrentVersion = 4;

    public static async Task<int> MigrateAsync(SqliteDatabase db, CancellationToken ct = default)
    {
        return await db.ExecuteAsync(async (conn, token) =>
        {
            var version = await GetUserVersionAsync(conn, token).ConfigureAwait(false);
            if (version > CurrentVersion)
                throw new InvalidOperationException($"Database user_version {version} is newer than supported {CurrentVersion}.");

            var migrations = new[] { V1Sql, V2Sql, V3Sql, V4Sql };
            while (version < migrations.Length)
            {
                await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
                try
                {
                    await ExecAsync(conn, tx, migrations[version], token).ConfigureAwait(false);
                    await SetUserVersionAsync(conn, tx, version + 1, token).ConfigureAwait(false);
                    await tx.CommitAsync(token).ConfigureAwait(false);
                    version++;
                }
                catch
                {
                    await tx.RollbackAsync(token).ConfigureAwait(false);
                    throw;
                }
            }

            return version;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Used by tests to inject a failing migration mid-way.</summary>
    public static async Task ApplyFailingMigrationAsync(SqliteDatabase db, CancellationToken ct = default)
    {
        await db.ExecuteAsync(async (conn, token) =>
        {
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                await ExecAsync(conn, tx, "CREATE TABLE IF NOT EXISTS __fail_probe(id INTEGER PRIMARY KEY);", token).ConfigureAwait(false);
                await ExecAsync(conn, tx, "INSERT INTO __definitely_missing DEFAULT VALUES;", token).ConfigureAwait(false);
                await SetUserVersionAsync(conn, tx, 99, token).ConfigureAwait(false);
                await tx.CommitAsync(token).ConfigureAwait(false);
            }
            catch
            {
                await tx.RollbackAsync(token).ConfigureAwait(false);
                throw;
            }
        }, ct).ConfigureAwait(false);
    }

    public static async Task<int> GetUserVersionAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return Convert.ToInt32(result);
    }

    private static async Task SetUserVersionAsync(SqliteConnection conn, SqliteTransaction tx, int version, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA user_version = {version};";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task ExecAsync(SqliteConnection conn, SqliteTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private const string V1Sql = """
        CREATE TABLE IF NOT EXISTS games (
            id TEXT PRIMARY KEY COLLATE NOCASE,
            name TEXT NOT NULL,
            color TEXT NOT NULL DEFAULT 'var(--accent)',
            sort INTEGER NOT NULL DEFAULT 999
        );

        CREATE TABLE IF NOT EXISTS characters (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            game_id TEXT NULL REFERENCES games(id) ON DELETE CASCADE,
            name TEXT NOT NULL,
            cover_art_id INTEGER NULL,
            sort INTEGER NOT NULL DEFAULT 999
        );

        CREATE TABLE IF NOT EXISTS folders (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL UNIQUE COLLATE NOCASE
        );

        CREATE TABLE IF NOT EXISTS tags (
            name TEXT PRIMARY KEY COLLATE NOCASE
        );

        CREATE TABLE IF NOT EXISTS tag_meta (
            name TEXT PRIMARY KEY COLLATE NOCASE,
            color TEXT NULL,
            hidden INTEGER NOT NULL DEFAULT 0 CHECK (hidden IN (0,1))
        );

        CREATE TABLE IF NOT EXISTS arts (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            title TEXT NULL,
            game_id TEXT NULL REFERENCES games(id) ON DELETE SET NULL,
            character_id INTEGER NULL REFERENCES characters(id) ON DELETE SET NULL,
            added_at INTEGER NOT NULL,
            updated_at INTEGER NOT NULL,
            fav INTEGER NOT NULL DEFAULT 0 CHECK (fav IN (0,1)),
            aspect REAL NOT NULL DEFAULT 1.4,
            media_ext TEXT NOT NULL DEFAULT 'webp',
            width INTEGER NULL,
            height INTEGER NULL,
            content_sha256 TEXT NULL,
            original_relpath TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS art_folders (
            art_id INTEGER NOT NULL REFERENCES arts(id) ON DELETE CASCADE,
            folder_id INTEGER NOT NULL REFERENCES folders(id) ON DELETE CASCADE,
            PRIMARY KEY (art_id, folder_id)
        );

        CREATE TABLE IF NOT EXISTS art_tags (
            art_id INTEGER NOT NULL REFERENCES arts(id) ON DELETE CASCADE,
            tag_name TEXT NOT NULL COLLATE NOCASE REFERENCES tags(name) ON DELETE CASCADE,
            PRIMARY KEY (art_id, tag_name)
        );

        CREATE INDEX IF NOT EXISTS ix_characters_game_sort ON characters(game_id, sort, id);
        CREATE INDEX IF NOT EXISTS ix_arts_added_at ON arts(added_at DESC, id DESC);
        CREATE INDEX IF NOT EXISTS ix_arts_game ON arts(game_id);
        CREATE INDEX IF NOT EXISTS ix_arts_character ON arts(character_id);
        CREATE INDEX IF NOT EXISTS ix_arts_fav ON arts(fav);
        CREATE INDEX IF NOT EXISTS ix_arts_title ON arts(title);
        CREATE INDEX IF NOT EXISTS ix_art_tags_tag ON art_tags(tag_name);
        CREATE INDEX IF NOT EXISTS ix_art_folders_folder ON art_folders(folder_id);
        CREATE INDEX IF NOT EXISTS ix_tag_meta_hidden ON tag_meta(hidden);
        """;

    private const string V2Sql = """
        ALTER TABLE tag_meta ADD COLUMN system_key TEXT NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS ux_tag_meta_system_key
            ON tag_meta(system_key) WHERE system_key IS NOT NULL;
        """;

    private const string V3Sql = """
        ALTER TABLE arts ADD COLUMN deleted_at INTEGER NULL;
        CREATE INDEX ix_arts_trash ON arts(deleted_at DESC, id DESC) WHERE deleted_at IS NOT NULL;
        """;

    private const string V4Sql = """
        ALTER TABLE arts ADD COLUMN purge_pending INTEGER NOT NULL DEFAULT 0 CHECK (purge_pending IN (0,1));
        """;
}
