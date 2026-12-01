namespace ArtVault.Infrastructure.Imaging;

using System.Security.Cryptography;
using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using SkiaSharp;

/// <summary>Express-compatible art media pipeline (thumb/cover/original) using SkiaSharp.</summary>
public static class ClassicMediaPipeline
{
    public const int ThumbWidth = 800;
    public const int CoverWidth = 400;
    public const int CoverHeight = 600;
    public const long MaxUploadBytes = 80L * 1024 * 1024;

    public sealed record SaveResult(
        string MediaExt,
        double Aspect,
        int Width,
        int Height,
        string OriginalRelativePath,
        string ContentSha256);

    public static async Task<SaveResult> SaveArtImagesAsync(
        ProfilePaths paths,
        long artId,
        byte[] buffer,
        CancellationToken ct = default)
    {
        if (buffer.Length == 0)
            throw new InvalidOperationException("empty file");
        if (buffer.Length > MaxUploadBytes)
            throw new InvalidOperationException("file too large");

        paths.EnsureDirectories();
        var mediaExt = DetectOriginalExtension(buffer) ?? "webp";
        var originalRel = $"media/originals/{artId}.{mediaExt}";
        var originalAbs = paths.ResolveUnderProfile(originalRel);
        var thumbAbs = Path.Combine(paths.ThumbnailsDir, $"{artId}.webp");
        var coverAbs = Path.Combine(paths.CoversDir, $"{artId}.cover.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(originalAbs)!);

        var sha = Convert.ToHexString(SHA256.HashData(buffer)).ToLowerInvariant();

        try
        {
            using var decoded = DecodeFirstFrame(buffer);
            var width = decoded.Width;
            var height = decoded.Height;
            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("unsupported or corrupt image");

            await using (var fs = new FileStream(originalAbs, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
                await fs.WriteAsync(buffer, ct).ConfigureAwait(false);

            var aspect = height / (double)Math.Max(1, width);
            WriteThumb(decoded, thumbAbs);
            WriteCover(decoded, coverAbs);

            return new SaveResult(mediaExt, aspect, width, height, originalRel.Replace('\\', '/'), sha);
        }
        catch
        {
            TryDelete(originalAbs);
            TryDelete(thumbAbs);
            TryDelete(coverAbs);
            throw;
        }
    }

    public static async Task<SaveResult> SaveFromDataUrlAsync(ProfilePaths paths, long artId, string dataUrl, CancellationToken ct = default)
    {
        var m = System.Text.RegularExpressions.Regex.Match(
            dataUrl,
            @"^data:image/([\w+.-]+);base64,(.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
        if (!m.Success)
            throw new InvalidOperationException("Invalid data URL");
        var buffer = Convert.FromBase64String(m.Groups[2].Value);
        return await SaveArtImagesAsync(paths, artId, buffer, ct).ConfigureAwait(false);
    }

    public static void DeleteArtMedia(IProfileSession session, long artId, string? originalRelativePath)
    {
        TryDelete(Path.Combine(session.Paths.ThumbnailsDir, $"{artId}.webp"));
        TryDelete(Path.Combine(session.Paths.CoversDir, $"{artId}.cover.webp"));
        if (!string.IsNullOrWhiteSpace(originalRelativePath))
        {
            try { TryDelete(session.Files.GetAbsolutePath(originalRelativePath)); }
            catch { /* ignore path errors */ }
        }

        // Express also probes multiple full extensions under uploads/full — clean leftovers by id.
        foreach (var ext in new[] { "gif", "webp", "png", "jpg", "jpeg" })
            TryDelete(session.Paths.ResolveUnderProfile($"media/originals/{artId}.{ext}"));
    }

    public static void PurgeArtMedia(IProfileSession session, long artId, string? originalRelativePath)
    {
        var original = string.IsNullOrWhiteSpace(originalRelativePath)
            ? null
            : session.Files.GetAbsolutePath(originalRelativePath);

        DeleteIfPresent(Path.Combine(session.Paths.ThumbnailsDir, $"{artId}.webp"));
        DeleteIfPresent(Path.Combine(session.Paths.CoversDir, $"{artId}.cover.webp"));
        foreach (var ext in new[] { "gif", "webp", "png", "jpg", "jpeg" })
        {
            var candidate = session.Paths.ResolveUnderProfile($"media/originals/{artId}.{ext}");
            if (!string.Equals(candidate, original, StringComparison.OrdinalIgnoreCase))
                DeleteIfPresent(candidate);
        }
        if (original is not null) DeleteIfPresent(original);
    }

    private static void DeleteIfPresent(string path)
    {
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
    }

    public static bool TryRebuildThumbAndCover(ProfilePaths paths, long artId, string? originalRelativePath)
    {
        if (string.IsNullOrWhiteSpace(originalRelativePath))
            return false;
        var abs = paths.ResolveUnderProfile(originalRelativePath);
        if (!File.Exists(abs))
            return false;
        // Decode from file stream — avoid allocating a full base64/string of the gallery.
        using var fs = File.OpenRead(abs);
        using var decoded = SKBitmap.Decode(fs);
        if (decoded is null)
            return false;
        WriteThumb(decoded, Path.Combine(paths.ThumbnailsDir, $"{artId}.webp"));
        WriteCover(decoded, Path.Combine(paths.CoversDir, $"{artId}.cover.webp"));
        return true;
    }

    public static bool EnsureCover(ProfilePaths paths, long artId, string? originalRelativePath)
    {
        var coverAbs = Path.Combine(paths.CoversDir, $"{artId}.cover.webp");
        if (File.Exists(coverAbs))
            return true;
        return TryRebuildThumbAndCover(paths, artId, originalRelativePath);
    }

    private static void WriteThumb(SKBitmap source, string path)
    {
        var targetW = Math.Min(ThumbWidth, source.Width);
        var scale = targetW / (double)Math.Max(1, source.Width);
        var targetH = Math.Max(1, (int)Math.Round(source.Height * scale));
        using var resized = source.Resize(
                               new SKImageInfo(targetW, targetH),
                               new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None))
                          ?? throw new InvalidOperationException("thumb resize failed");
        using var image = SKImage.FromBitmap(resized);
        using var data = image.Encode(SKEncodedImageFormat.Webp, 92);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static void WriteCover(SKBitmap source, string path)
    {
        // Express: resize COVER_W x COVER_H fit cover, position north
        using var surface = SKSurface.Create(new SKImageInfo(CoverWidth, CoverHeight));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Black);
        var scale = Math.Max(CoverWidth / (double)source.Width, CoverHeight / (double)source.Height);
        var drawW = source.Width * scale;
        var drawH = source.Height * scale;
        var left = (CoverWidth - drawW) / 2.0;
        var top = 0.0; // north
        var dest = SKRect.Create((float)left, (float)top, (float)drawW, (float)drawH);
        canvas.DrawBitmap(source, dest);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Webp, 88);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static SKBitmap DecodeFirstFrame(byte[] buffer)
    {
        using var stream = new MemoryStream(buffer, writable: false);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidOperationException("unsupported image");
        var info = codec.Info;
        // First frame only (GIF animated → still thumb)
        var bitmap = new SKBitmap(new SKImageInfo(info.Width, info.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
        {
            bitmap.Dispose();
            throw new InvalidOperationException($"decode failed: {result}");
        }

        return bitmap;
    }

    public static string OriginalExtensionForResponse(string path, string storedExtension)
    {
        // Earlier uploads kept the original bytes under a .webp name.
        if (!string.Equals(storedExtension, "webp", StringComparison.OrdinalIgnoreCase))
            return storedExtension;
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[12];
            var length = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
            return DetectOriginalExtension(header[..length]) ?? storedExtension;
        }
        catch (IOException)
        {
            return storedExtension;
        }
    }

    private static string? DetectOriginalExtension(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8)) return "gif";
        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a })) return "png";
        if (bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff })) return "jpg";
        return null;
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
