namespace ArtVault.Host;

using System.Text;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Domain.Query;
using ArtVault.LegacyApiCompatibility;
using Microsoft.AspNetCore.Http;

public static class ClassicStreamingExport
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = null
    };

    public static string ExportFilePrefix(string profileId) => profileId switch
    {
        ProfileIds.Mode16 => "artvault16",
        ProfileIds.Mode18 => "artvault18",
        _ => "artvault"
    };

    public static async Task<IResult> WriteExportResponseAsync(
        IProfileSession profile,
        string exportPrefix,
        CancellationToken ct)
    {
        profile.Paths.EnsureDirectories();
        var tmpPath = Path.Combine(profile.Paths.CacheDir, $".export-{DateTime.UtcNow.Ticks}.json");

        try
        {
            await WriteExportFileAsync(profile, tmpPath, ct).ConfigureAwait(false);

            var stream = new FileStream(
                tmpPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 64 * 1024,
                FileOptions.DeleteOnClose | FileOptions.Asynchronous);

            var fileName = $"{exportPrefix}-{DateTime.UtcNow:yyyy-MM-dd}.json";
            return Results.File(stream, "application/json", fileName);
        }
        catch (IOException ex) when (ex.Message.Contains("insufficient disk", StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(tmpPath);
            return Results.Json(new { error = "insufficient disk space", message = ex.Message }, statusCode: 507);
        }
        catch (OperationCanceledException)
        {
            TryDelete(tmpPath);
            throw;
        }
        catch
        {
            TryDelete(tmpPath);
            throw;
        }
    }

    public static async Task WriteExportFileAsync(IProfileSession profile, string tmpPath, CancellationToken ct)
    {
        // Preflight free space: rough lower bound (metadata + small reserve).
        try
        {
            var root = Path.GetPathRoot(tmpPath);
            if (!string.IsNullOrEmpty(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.AvailableFreeSpace < 32L * 1024 * 1024)
                    throw new IOException("insufficient disk space for export");
            }
        }
        catch (IOException) { throw; }
        catch { /* ignore DriveInfo failures */ }

        try
        {
            await using var fs = new FileStream(
                tmpPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous);
            await using var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var games = await profile.Games.ListAsync(ct).ConfigureAwait(false);
            var chars = await profile.Characters.ListAsync(null, ct).ConfigureAwait(false);
            var cats = await profile.Folders.ListAsync(ct).ConfigureAwait(false);
            var tagmeta = await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false);
            var tags = await profile.Tags.ListNamesAsync(ct).ConfigureAwait(false);

            await writer.WriteAsync("{\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"format\":{JsonSerializer.Serialize("artvault-full-v2", JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"profileId\":{JsonSerializer.Serialize(profile.ProfileId, JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"exportedAt\":{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"games\":{JsonSerializer.Serialize(games.Select(ClassicDtoMapper.ToGame), JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"chars\":{JsonSerializer.Serialize(chars.Select(ClassicDtoMapper.ToChar), JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"cats\":{JsonSerializer.Serialize(cats.Select(ClassicDtoMapper.ToCat), JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"tagmeta\":{JsonSerializer.Serialize(tagmeta.Select(ClassicDtoMapper.ToTagMeta), JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync($"\"tags\":{JsonSerializer.Serialize(tags.Select(n => new { name = n }), JsonOpts)},\n").ConfigureAwait(false);
            await writer.WriteAsync("\"arts\":[\n").ConfigureAwait(false);

            var first = true;
            const int pageSize = 500;
            var page = 1;
            while (true)
            {
                var batch = await profile.Arts.QueryAsync(new ArtQuery
                {
                    Page = page,
                    PageSize = pageSize,
                    IncludeHiddenTagged = true
                }, ct).ConfigureAwait(false);

                foreach (var a in batch.Items)
                {
                    ct.ThrowIfCancellationRequested();

                    string? data = null;
                    string? thumbnail = null;
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(a.OriginalRelativePath))
                        {
                            var full = profile.Files.GetAbsolutePath(a.OriginalRelativePath);
                            if (File.Exists(full))
                                data = ToDataUrl(full, a.MediaExt);
                        }

                        var thumb = Path.Combine(profile.Paths.ThumbnailsDir, $"{a.Id}.webp");
                        if (File.Exists(thumb))
                            thumbnail = ToDataUrl(thumb, "webp");
                        else
                            thumbnail = data;
                    }
                    catch { /* skip media */ }

                    var artObj = new
                    {
                        id = a.Id,
                        title = a.Title,
                        gameId = a.GameId,
                        charId = a.CharacterId,
                        cats = a.FolderIds,
                        tags = a.Tags,
                        addedAt = a.AddedAtUnixMs,
                        fav = a.IsFavorite,
                        aspect = a.Aspect,
                        mediaExt = a.MediaExt,
                        data,
                        thumbnail
                    };

                    if (!first)
                        await writer.WriteAsync(",\n").ConfigureAwait(false);
                    else
                        first = false;

                    await writer.WriteAsync(JsonSerializer.Serialize(artObj, JsonOpts)).ConfigureAwait(false);
                }

                if (batch.Items.Count < pageSize || page * pageSize >= batch.TotalCount)
                    break;
                page++;
            }

            await writer.WriteAsync("\n]}").ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            TryDelete(tmpPath);
            throw;
        }
    }

    internal static string ToDataUrl(string path, string ext)
    {
        var mime = ext.TrimStart('.').ToLowerInvariant() switch
        {
            "gif" => "image/gif",
            "png" => "image/png",
            "jpg" or "jpeg" => "image/jpeg",
            _ => "image/webp"
        };
        var b64 = Convert.ToBase64String(File.ReadAllBytes(path));
        return $"data:{mime};base64,{b64}";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { /* ignore */ }
    }
}
