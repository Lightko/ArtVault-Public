namespace ArtVault.Infrastructure.Package;

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Domain.Query;

/// <summary>Streams a .artvault ZIP package with bounded buffers (no base64, no full-archive MemoryStream).</summary>
public static class ArtVaultPackageWriter
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public static string DefaultFileName(string profileId, DateTimeOffset? utc = null)
    {
        var t = utc ?? DateTimeOffset.UtcNow;
        var prefix = profileId switch
        {
            ProfileIds.Mode16 => "artvault16",
            ProfileIds.Mode18 => "artvault18",
            _ => "artvault-classic"
        };
        return $"{prefix}-{t:yyyyMMdd-HHmmss}{ArtVaultPackageFormat.FileExtension}";
    }

    public static async Task WriteAsync(
        IProfileSession profile,
        string destinationPath,
        PackageProgressHandler? progress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(destinationPath))
            throw new ArgumentException("destination required", nameof(destinationPath));

        var dir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmpPath = destinationPath + ".partial";
        try
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
            if (File.Exists(destinationPath)) File.Delete(destinationPath);

            await using (var fs = new FileStream(
                tmpPath,
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None,
                ArtVaultPackageFormat.CopyBufferBytes,
                FileOptions.Asynchronous))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                await WritePackageCoreAsync(profile, zip, progress, ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            File.Move(tmpPath, destinationPath, overwrite: true);
        }
        catch
        {
            TryDelete(tmpPath);
            TryDelete(destinationPath);
            throw;
        }
    }

    private static async Task WritePackageCoreAsync(
        IProfileSession profile,
        ZipArchive zip,
        PackageProgressHandler? progress,
        CancellationToken ct)
    {
        var games = await profile.Games.ListAsync(ct).ConfigureAwait(false);
        var chars = await profile.Characters.ListAsync(null, ct).ConfigureAwait(false);
        var cats = await profile.Folders.ListAsync(ct).ConfigureAwait(false);
        var tagmeta = await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false);
        var tags = await profile.Tags.ListNamesAsync(ct).ConfigureAwait(false);

        // Count arts / estimate media for progress
        var firstPage = await profile.Arts.QueryAsync(new ArtQuery
        {
            Page = 1,
            PageSize = 1,
            IncludeHiddenTagged = true
        }, ct).ConfigureAwait(false);
        var artTotal = firstPage.TotalCount;

        progress?.Invoke(new PackageProgress
        {
            Op = "export",
            Phase = "prepare",
            FilesDone = 0,
            FilesTotal = artTotal,
            BytesDone = 0,
            BytesTotal = 0
        });

        var media = new List<PackageMediaEntry>();
        var artsMeta = new List<PackageArtMeta>();
        long bytesTotalEstimate = 0;
        long bytesDone = 0;
        var filesDone = 0;

        // First pass: collect art rows + size for progress (metadata only)
        var allArts = new List<Domain.Entities.Art>();
        const int pageSize = 500;
        for (var page = 1; ; page++)
        {
            ct.ThrowIfCancellationRequested();
            var batch = await profile.Arts.QueryAsync(new ArtQuery
            {
                Page = page,
                PageSize = pageSize,
                IncludeHiddenTagged = true
            }, ct).ConfigureAwait(false);
            allArts.AddRange(batch.Items);
            if (batch.Items.Count < pageSize || page * pageSize >= batch.TotalCount)
                break;
        }

        foreach (var a in allArts)
        {
            if (string.IsNullOrWhiteSpace(a.OriginalRelativePath)) continue;
            try
            {
                var abs = profile.Files.GetAbsolutePath(a.OriginalRelativePath);
                if (File.Exists(abs))
                    bytesTotalEstimate += new FileInfo(abs).Length;
            }
            catch { /* skip */ }
        }

        progress?.Invoke(new PackageProgress
        {
            Op = "export",
            Phase = "media",
            FilesDone = 0,
            FilesTotal = allArts.Count,
            BytesDone = 0,
            BytesTotal = bytesTotalEstimate
        });

        var buffer = new byte[ArtVaultPackageFormat.CopyBufferBytes];
        foreach (var a in allArts)
        {
            ct.ThrowIfCancellationRequested();
            string? mediaEntry = null;
            if (!string.IsNullOrWhiteSpace(a.OriginalRelativePath))
            {
                string abs;
                try { abs = profile.Files.GetAbsolutePath(a.OriginalRelativePath); }
                catch { abs = ""; }

                if (!string.IsNullOrEmpty(abs) && File.Exists(abs))
                {
                    var ext = (a.MediaExt ?? Path.GetExtension(abs).TrimStart('.')).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(ext)) ext = "webp";
                    mediaEntry = $"{ArtVaultPackageFormat.MediaPrefix}{a.Id}.{ext}";
                    PackagePathSafety.NormalizeAndValidateEntryName(mediaEntry);

                    var zipEntry = zip.CreateEntry(mediaEntry, CompressionLevel.NoCompression);
                    long written;
                    string sha;
                    await using (var entryStream = zipEntry.Open())
                    await using (var src = new FileStream(abs, FileMode.Open, FileAccess.Read, FileShare.Read, ArtVaultPackageFormat.CopyBufferBytes, FileOptions.Asynchronous))
                    {
                        (written, sha) = await CopyAndHashAsync(src, entryStream, buffer, ct).ConfigureAwait(false);
                    }

                    if (written > ArtVaultPackageFormat.MaxSingleEntryBytes)
                        throw new InvalidDataException($"original too large: {a.Id}");

                    media.Add(new PackageMediaEntry
                    {
                        ArtId = a.Id,
                        Entry = mediaEntry,
                        Sha256 = sha,
                        Bytes = written,
                        MediaExt = ext,
                        ContentType = ContentTypeFor(ext),
                        OriginalFileName = Path.GetFileName(abs)
                    });
                    bytesDone += written;
                }
            }

            artsMeta.Add(new PackageArtMeta
            {
                Id = a.Id,
                Title = a.Title,
                GameId = a.GameId,
                CharId = a.CharacterId,
                Cats = a.FolderIds?.ToArray() ?? Array.Empty<long>(),
                Tags = a.Tags?.ToArray() ?? Array.Empty<string>(),
                AddedAt = a.AddedAtUnixMs,
                Fav = a.IsFavorite,
                Aspect = a.Aspect,
                MediaExt = a.MediaExt ?? "webp",
                MediaEntry = mediaEntry
            });

            filesDone++;
            if (filesDone % 10 == 0 || filesDone == allArts.Count)
            {
                progress?.Invoke(new PackageProgress
                {
                    Op = "export",
                    Phase = "media",
                    FilesDone = filesDone,
                    FilesTotal = allArts.Count,
                    BytesDone = bytesDone,
                    BytesTotal = bytesTotalEstimate
                });
            }
        }

        progress?.Invoke(new PackageProgress
        {
            Op = "export",
            Phase = "entities",
            FilesDone = filesDone,
            FilesTotal = allArts.Count,
            BytesDone = bytesDone,
            BytesTotal = bytesTotalEstimate
        });

        var entities = new
        {
            games = games.Select(g => new { id = g.Id, name = g.Name, color = g.Color, sort = g.Sort }).ToList(),
            chars = chars.Select(c => new { id = c.Id, gameId = c.GameId, name = c.Name, coverId = c.CoverArtId, sort = c.Sort }).ToList(),
            cats = cats.Select(f => new { id = f.Id, name = f.Name }).ToList(),
            tagmeta = tagmeta.Select(t => new { name = t.Name, color = t.Color, hidden = t.IsHidden }).ToList(),
            tags = tags.Select(n => new { name = n }).ToList(),
            arts = artsMeta
        };

        await WriteJsonEntryAsync(zip, ArtVaultPackageFormat.EntitiesEntry, entities, ct).ConfigureAwait(false);

        var manifest = new PackageManifest
        {
            FormatId = ArtVaultPackageFormat.FormatId,
            FormatVersion = ArtVaultPackageFormat.FormatVersion,
            ProfileId = profile.ProfileId,
            SchemaVersion = profile.Metadata.SchemaVersion,
            CreatedAtUtc = DateTimeOffset.UtcNow.ToString("O"),
            AppKind = "artvault",
            Counts = new PackageCounts
            {
                Arts = artsMeta.Count,
                Games = games.Count,
                Chars = chars.Count,
                Cats = cats.Count,
                Tags = tags.Count,
                MediaFiles = media.Count,
                MediaBytes = bytesDone
            },
            Media = media,
            IncludesThumbnails = false,
            IncludesCovers = false
        };

        await WriteJsonEntryAsync(zip, ArtVaultPackageFormat.ManifestEntry, manifest, ct).ConfigureAwait(false);

        progress?.Invoke(new PackageProgress
        {
            Op = "export",
            Phase = "done",
            FilesDone = filesDone,
            FilesTotal = allArts.Count,
            BytesDone = bytesDone,
            BytesTotal = bytesDone
        });
    }

    private static async Task WriteJsonEntryAsync(ZipArchive zip, string name, object value, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await JsonSerializer.SerializeAsync(stream, value, JsonOpts, ct).ConfigureAwait(false);
    }

    private static async Task<(long Written, string Sha256Hex)> CopyAndHashAsync(
        Stream source,
        Stream destination,
        byte[] buffer,
        CancellationToken ct)
    {
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long written = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            hasher.AppendData(buffer, 0, read);
            written += read;
            if (written > ArtVaultPackageFormat.MaxSingleEntryBytes)
                throw new InvalidDataException("entry exceeds max single size");
        }
        return (written, Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant());
    }

    private static string ContentTypeFor(string ext) => ext.ToLowerInvariant() switch
    {
        "gif" => "image/gif",
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        _ => "application/octet-stream"
    };

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
