namespace ArtVault.Desktop;

using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

internal static class ClipboardImage
{
    // WPF and the system clipboard each take a copy of the decoded pixels.
    internal const long MaxPixels = 32_000_000;

    internal static BitmapSource Decode(string path)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream)
            ?? throw new InvalidDataException("Unsupported clipboard image.");
        var size = codec.Info;
        if ((long)size.Width * size.Height > MaxPixels)
            throw new InvalidDataException("Clipboard image exceeds the pixel limit.");

        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException("Could not decode clipboard image.");

        var image = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Pbgra32,
            null, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
        image.Freeze();
        return image;
    }
}
