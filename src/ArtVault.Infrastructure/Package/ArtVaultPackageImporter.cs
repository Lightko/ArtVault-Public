namespace ArtVault.Infrastructure.Package;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Infrastructure.Imaging;

/// <summary>Secure bounded-memory import of .artvault packages.</summary>
public static class ArtVaultPackageImporter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public sealed record ImportResult(int Imported, int Failed, IReadOnlyList<string> Errors, string? SourceProfileId);

    public static async Task<ImportResult> ImportAsync(
        IProfileSession profile,
        string packagePath,
        bool forceProfileMismatch = false,
        PackageProgressHandler? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(packagePath))
            throw new FileNotFoundException("package not found", packagePath);

        var staging = Path.Combine(profile.Paths.CacheDir, $".import-staging-{DateTime.UtcNow.Ticks}");
        Directory.CreateDirectory(staging);
        var errors = new List<string>();
        try
        {
            progress?.Invoke(new PackageProgress { Op = "import", Phase = "open", FilesDone = 0, FilesTotal = 0 });

            await using var fs = new FileStream(
                packagePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                ArtVaultPackageFormat.CopyBufferBytes,
                FileOptions.Asynchronous);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read, leaveOpen: false);

            if (zip.Entries.Count > ArtVaultPackageFormat.MaxZipEntries)
                throw new InvalidDataException($"too many zip entries: {zip.Entries.Count}");

            // Duplicate entry names
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long declaredCompressed = 0;
            foreach (var e in zip.Entries)
            {
                var n = PackagePathSafety.NormalizeAndValidateEntryName(e.FullName);
                if (!names.Add(n))
                    throw new InvalidDataException("duplicate zip entry: " + n);
                declaredCompressed += Math.Max(0, e.CompressedLength);
                if (e.Length < 0 || e.Length > ArtVaultPackageFormat.MaxSingleEntryBytes)
                    throw new InvalidDataException("entry size invalid: " + n);
            }

            var manifestEntry = zip.GetEntry(ArtVaultPackageFormat.ManifestEntry)
                ?? throw new InvalidDataException("missing manifest.json");
            PackageManifest manifest;
            await using (var ms = manifestEntry.Open())
            {
                manifest = await JsonSerializer.DeserializeAsync<PackageManifest>(ms, JsonOpts, ct).ConfigureAwait(false)
                    ?? throw new InvalidDataException("invalid manifest");
            }

            ValidateManifest(manifest);

            if (!string.Equals(manifest.ProfileId, profile.ProfileId, StringComparison.Ordinal) && !forceProfileMismatch)
            {
                throw new ProfileMismatchException(manifest.ProfileId, profile.ProfileId);
            }

            var entitiesEntry = zip.GetEntry(ArtVaultPackageFormat.EntitiesEntry)
                ?? throw new InvalidDataException("missing data/entities.json");

            // Uncompressed size check
            long totalUncompressed = zip.Entries.Sum(e => e.Length);
            if (totalUncompressed > ArtVaultPackageFormat.MaxUncompressedBytes)
                throw new InvalidDataException("uncompressed size exceeds limit");
            if (declaredCompressed > 0 && totalUncompressed / (double)declaredCompressed > ArtVaultPackageFormat.MaxCompressionRatio)
                throw new InvalidDataException("suspicious compression ratio (zip bomb)");

            // Extract media only (streaming + SHA)
            progress?.Invoke(new PackageProgress
            {
                Op = "import",
                Phase = "extract",
                FilesDone = 0,
                FilesTotal = manifest.Media.Count,
                BytesTotal = manifest.Counts.MediaBytes
            });

            var buffer = new byte[ArtVaultPackageFormat.CopyBufferBytes];
            long bytesDone = 0;
            var filesDone = 0;
            var mediaByArt = new Dictionary<long, (string StagingPath, PackageMediaEntry Meta)>();

            foreach (var m in manifest.Media)
            {
                ct.ThrowIfCancellationRequested();
                var entryName = PackagePathSafety.NormalizeAndValidateEntryName(m.Entry);
                if (!entryName.StartsWith(ArtVaultPackageFormat.MediaPrefix, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("media entry outside media/originals/: " + entryName);

                var zipEntry = zip.GetEntry(m.Entry) ?? zip.GetEntry(entryName)
                    ?? throw new InvalidDataException("missing media entry: " + m.Entry);

                if (zipEntry.Length != m.Bytes && m.Bytes > 0)
                    throw new InvalidDataException($"declared size mismatch for {entryName}: {m.Bytes} vs {zipEntry.Length}");

                var dest = PackagePathSafety.ResolveUnderStaging(staging, entryName);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);

                string sha;
                long written;
                await using (var src = zipEntry.Open())
                await using (var dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, ArtVaultPackageFormat.CopyBufferBytes, FileOptions.Asynchronous))
                {
                    (written, sha) = await CopyAndHashAsync(src, dst, buffer, Math.Max(m.Bytes, zipEntry.Length), ct).ConfigureAwait(false);
                }

                if (!string.Equals(sha, m.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"SHA-256 mismatch for {entryName}");

                mediaByArt[m.ArtId] = (dest, m);
                bytesDone += written;
                filesDone++;
                if (filesDone % 10 == 0 || filesDone == manifest.Media.Count)
                {
                    progress?.Invoke(new PackageProgress
                    {
                        Op = "import",
                        Phase = "extract",
                        FilesDone = filesDone,
                        FilesTotal = manifest.Media.Count,
                        BytesDone = bytesDone,
                        BytesTotal = manifest.Counts.MediaBytes
                    });
                }
            }

            // Parse entities (metadata only — should be small)
            JsonElement root;
            await using (var es = entitiesEntry.Open())
            using (var doc = await JsonDocument.ParseAsync(es, cancellationToken: ct).ConfigureAwait(false))
                root = doc.RootElement.Clone();

            progress?.Invoke(new PackageProgress
            {
                Op = "import",
                Phase = "database",
                FilesDone = filesDone,
                FilesTotal = manifest.Media.Count,
                BytesDone = bytesDone,
                BytesTotal = bytesDone
            });

            var imported = await ImportEntitiesAsync(profile, root, mediaByArt, errors, progress, ct).ConfigureAwait(false);

            progress?.Invoke(new PackageProgress
            {
                Op = "import",
                Phase = "done",
                FilesDone = filesDone,
                FilesTotal = manifest.Media.Count,
                BytesDone = bytesDone,
                BytesTotal = bytesDone
            });

            return new ImportResult(imported, errors.Count, errors, manifest.ProfileId);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        finally
        {
            TryDeleteDir(staging);
        }
    }

    private static void ValidateManifest(PackageManifest m)
    {
        if (!string.Equals(m.FormatId, ArtVaultPackageFormat.FormatId, StringComparison.Ordinal))
            throw new InvalidDataException("unknown format id: " + m.FormatId);
        if (m.FormatVersion != ArtVaultPackageFormat.FormatVersion)
            throw new InvalidDataException("unsupported format version: " + m.FormatVersion);
        if (string.IsNullOrWhiteSpace(m.ProfileId))
            throw new InvalidDataException("manifest missing profileId");
        if (m.Media.Count > ArtVaultPackageFormat.MaxZipEntries)
            throw new InvalidDataException("too many media entries in manifest");
        if (m.Counts.MediaFiles != 0 && m.Counts.MediaFiles != m.Media.Count)
            throw new InvalidDataException("manifest media count mismatch");
    }

    private static async Task<int> ImportEntitiesAsync(
        IProfileSession profile,
        JsonElement root,
        Dictionary<long, (string StagingPath, PackageMediaEntry Meta)> mediaByArt,
        List<string> errors,
        PackageProgressHandler? progress,
        CancellationToken ct)
    {
        var imported = 0;

        if (root.TryGetProperty("games", out var gamesEl) && gamesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in gamesEl.EnumerateArray())
            {
                try
                {
                    var id = g.GetProperty("id").GetString()!;
                    var name = g.TryGetProperty("name", out var n) ? n.GetString() ?? id : id;
                    var color = g.TryGetProperty("color", out var c) ? c.GetString() ?? "var(--accent)" : "var(--accent)";
                    var sort = g.TryGetProperty("sort", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 999;
                    await profile.Games.UpsertAsync(new Game { Id = id, Name = name, Color = color, Sort = sort }, ct).ConfigureAwait(false);
                }
                catch (Exception ex) { if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        var charMap = new Dictionary<long, long>();
        if (root.TryGetProperty("chars", out var charsEl) && charsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var ch in charsEl.EnumerateArray())
            {
                try
                {
                    var oldId = ch.TryGetProperty("id", out var oid) && oid.ValueKind == JsonValueKind.Number ? oid.GetInt64() : -1;
                    var name = ch.GetProperty("name").GetString() ?? "Char";
                    var gameId = ch.TryGetProperty("gameId", out var g) ? g.GetString() : null;
                    var sort = ch.TryGetProperty("sort", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 999;
                    var existing = (await profile.Characters.ListAsync(gameId, ct).ConfigureAwait(false))
                        .FirstOrDefault(c => string.Equals(c.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
                    var newId = existing?.Id ?? await profile.Characters.InsertAsync(new Character
                        {
                            Name = name,
                            GameId = gameId,
                            Sort = sort,
                            CoverArtId = null
                        }, ct).ConfigureAwait(false);
                    if (oldId >= 0) charMap[oldId] = newId;
                }
                catch (Exception ex) { if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        var catMap = new Dictionary<long, long>();
        var existingFolders = await profile.Folders.ListAsync(ct).ConfigureAwait(false);
        if (root.TryGetProperty("cats", out var catsEl) && catsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var cat in catsEl.EnumerateArray())
            {
                try
                {
                    var oldId = cat.TryGetProperty("id", out var oid) && oid.ValueKind == JsonValueKind.Number ? oid.GetInt64() : -1;
                    var name = cat.GetProperty("name").GetString() ?? "Folder";
                    var existing = existingFolders.FirstOrDefault(f =>
                        string.Equals(f.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
                    var newId = existing?.Id ?? await profile.Folders.InsertAsync(name, ct).ConfigureAwait(false);
                    if (existing is null)
                        existingFolders = existingFolders.Append(new Folder { Id = newId, Name = name }).ToArray();
                    if (oldId >= 0) catMap[oldId] = newId;
                }
                catch (Exception ex) { if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        if (root.TryGetProperty("tagmeta", out var tm) && tm.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tm.EnumerateArray())
            {
                try
                {
                    var name = t.GetProperty("name").GetString()!;
                    var color = t.TryGetProperty("color", out var c) ? c.GetString() : null;
                    var hidden = t.TryGetProperty("hidden", out var h) &&
                                 (h.ValueKind == JsonValueKind.True || (h.ValueKind == JsonValueKind.Number && h.GetInt32() != 0));
                    await profile.Tags.UpsertMetaAsync(new TagMeta { Name = name, Color = color, IsHidden = hidden }, ct).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
        }

        if (!root.TryGetProperty("arts", out var artsEl) || artsEl.ValueKind != JsonValueKind.Array)
            return imported;

        var artIndex = 0;
        var artTotal = artsEl.GetArrayLength();
        foreach (var a in artsEl.EnumerateArray())
        {
            ct.ThrowIfCancellationRequested();
            artIndex++;
            long? newArtId = null;
            try
            {
                var oldId = a.TryGetProperty("id", out var aid) && aid.ValueKind == JsonValueKind.Number ? aid.GetInt64() : -1;
                var oldChar = a.TryGetProperty("charId", out var cid) && cid.ValueKind == JsonValueKind.Number ? cid.GetInt64() : (long?)null;
                long? newChar = oldChar is long oc && charMap.TryGetValue(oc, out var mapped) ? mapped : null;
                var cats = new List<long>();
                if (a.TryGetProperty("cats", out var catsArr) && catsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var x in catsArr.EnumerateArray())
                    {
                        if (x.ValueKind != JsonValueKind.Number) continue;
                        var ov = x.GetInt64();
                        if (catMap.TryGetValue(ov, out var nm)) cats.Add(nm);
                    }
                }

                var tags = new List<string>();
                if (a.TryGetProperty("tags", out var tagsArr) && tagsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in tagsArr.EnumerateArray())
                        if (t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } ts)
                            tags.Add(ts);
                }

                var art = new Art
                {
                    Title = a.TryGetProperty("title", out var title) ? title.GetString() : null,
                    GameId = a.TryGetProperty("gameId", out var gid) ? gid.GetString() : null,
                    CharacterId = newChar,
                    FolderIds = cats,
                    Tags = tags,
                    AddedAtUnixMs = a.TryGetProperty("addedAt", out var ad) && ad.ValueKind == JsonValueKind.Number
                        ? ad.GetInt64()
                        : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    IsFavorite = a.TryGetProperty("fav", out var fav) && fav.ValueKind == JsonValueKind.True,
                    Aspect = a.TryGetProperty("aspect", out var asp) && asp.ValueKind == JsonValueKind.Number ? asp.GetDouble() : 1.4,
                    MediaExt = a.TryGetProperty("mediaExt", out var me) ? me.GetString() ?? "webp" : "webp"
                };

                newArtId = await profile.Arts.InsertAsync(art, ct).ConfigureAwait(false);

                if (oldId >= 0 && mediaByArt.TryGetValue(oldId, out var media))
                {
                    var ext = media.Meta.MediaExt.TrimStart('.').ToLowerInvariant();
                    if (string.IsNullOrEmpty(ext)) ext = "webp";
                    var rel = $"media/originals/{newArtId.Value}.{ext}";
                    var destAbs = profile.Paths.ResolveUnderProfile(rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(destAbs)!);
                    File.Copy(media.StagingPath, destAbs, overwrite: true);

                    var stored = await profile.Arts.GetAsync(newArtId.Value, ct).ConfigureAwait(false);
                    if (stored is not null)
                    {
                        stored.OriginalRelativePath = rel.Replace('\\', '/');
                        stored.ContentSha256 = media.Meta.Sha256;
                        stored.MediaExt = ext;
                        // Probe dimensions via rebuild
                        ClassicMediaPipeline.TryRebuildThumbAndCover(profile.Paths, newArtId.Value, stored.OriginalRelativePath);
                        try
                        {
                            await using var ofs = File.OpenRead(destAbs);
                            using var bmp = SkiaSharp.SKBitmap.Decode(ofs);
                            if (bmp is not null && bmp.Width > 0)
                            {
                                stored.Width = bmp.Width;
                                stored.Height = bmp.Height;
                                stored.Aspect = bmp.Height / (double)bmp.Width;
                            }
                        }
                        catch { /* thumbs optional on decode failure */ }

                        await profile.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);
                    }
                }

                imported++;
            }
            catch (Exception ex)
            {
                if (errors.Count < 20) errors.Add(ex.Message);
                if (newArtId is long orphan)
                {
                    try
                    {
                        ClassicMediaPipeline.DeleteArtMedia(profile, orphan, null);
                        await profile.Arts.DeleteAsync(orphan, ct).ConfigureAwait(false);
                    }
                    catch { /* ignore */ }
                }
            }

            if (artIndex % 25 == 0)
            {
                progress?.Invoke(new PackageProgress
                {
                    Op = "import",
                    Phase = "database",
                    FilesDone = artIndex,
                    FilesTotal = artTotal
                });
            }
        }

        return imported;
    }

    private static async Task<(long Written, string Sha256Hex)> CopyAndHashAsync(
        Stream source,
        Stream destination,
        byte[] buffer,
        long maxBytes,
        CancellationToken ct)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long written = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            written += read;
            if (written > maxBytes && maxBytes > 0)
                throw new InvalidDataException("entry exceeded declared size");
            if (written > ArtVaultPackageFormat.MaxSingleEntryBytes)
                throw new InvalidDataException("entry exceeds max single size");
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            hasher.AppendData(buffer, 0, read);
        }
        return (written, Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant());
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch { /* ignore */ }
    }
}

public sealed class ProfileMismatchException : Exception
{
    public ProfileMismatchException(string source, string target)
        : base($"profile mismatch: source={source} target={target}")
    {
        SourceProfile = source;
        TargetProfile = target;
    }

    public string SourceProfile { get; }
    public string TargetProfile { get; }
}
