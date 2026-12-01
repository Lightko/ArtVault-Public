# Database Schema

Engine: Microsoft.Data.Sqlite
Versioning: `PRAGMA user_version`
Current: **4**

## Connection pragmas

- `foreign_keys=ON`
- `journal_mode=WAL`
- `busy_timeout=5000`
- `synchronous=NORMAL`

## Tables (v1)

See `SchemaMigrator.V1Sql` in `ArtVault.Infrastructure/Sqlite/SchemaMigrator.cs`.

Summary:

- `games(id PK, name, color, sort)`
- `characters(id PK, game_id FK CASCADE, name, cover_art_id, sort)`
- `folders(id PK, name UNIQUE)`
- `tags(name PK)`
- `tag_meta(name PK, color, hidden)`
- `arts(...)` with FKs to games/characters
- `art_folders` / `art_tags` many-to-many

Indexes on added_at, game, character, fav, title, tag, folder, hidden.

Version 3 adds `arts.deleted_at` and a partial index for the recycle bin. Active art has a null deletion timestamp. Trashed art keeps its media and metadata until permanent deletion.

Version 4 records `arts.purge_pending` before permanent deletion touches the files. An interrupted deletion stays in Trash and can be retried. Pending items cannot be restored after partial removal of their media.

## Migration safety

Each version bump runs inside a transaction; `user_version` updates only on commit. Failed migration rolls back (tested).
