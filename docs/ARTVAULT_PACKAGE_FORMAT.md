# ArtVault Package Format (`.artvault`)

**Stage:** 4.2
**Format id:** `artvault-package`
**Format version:** `1`
**Container:** ZIP

## File naming

| Profile | Pattern |
|---|---|
| Classic | `artvault-classic-YYYYMMDD-HHMMSS.artvault` |
| 18+ | `artvault18-YYYYMMDD-HHMMSS.artvault` |

## Layout

```
manifest.json
data/entities.json
media/originals/{artId}.{ext}
```

Thumbnails/covers are **not** included (rebuilt after import).

## `manifest.json`

- `formatId`, `formatVersion`
- `profileId`, `schemaVersion`, `appKind`
- `createdAtUtc`
- `counts` (arts/games/chars/cats/tags/mediaFiles/mediaBytes)
- `media[]`: `artId`, `entry`, `sha256`, `bytes`, `mediaExt`, `contentType`, `originalFileName`
- `includesThumbnails` / `includesCovers` (false)

## `data/entities.json`

Metadata only: games, chars, cats, tagmeta, tags, arts (ids, relations, titles, aspect…).
**No** `data:` URLs, **no** base64.

## Streaming rules

- Originals: `FileStream` → `ZipArchiveEntry.Open()` via `CopyTo`/`WriteAsync` with **128 KB** buffer + incremental SHA-256.
