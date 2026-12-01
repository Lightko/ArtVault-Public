using ArtVault.Desktop;
using SkiaSharp;

namespace ArtVault.Infrastructure.Tests;

public sealed class ClipboardImageTests
{
    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void Decodes_original_pixels_and_releases_the_file(SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(15, 9);
        bitmap.Erase(SKColors.Red);
        using var encoded = bitmap.Encode(format, 95);
        VerifyClipboardImage(encoded.ToArray(), 15, 9);
    }

    [Fact]
    public void Decodes_the_first_gif_frame() =>
        VerifyClipboardImage(Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7"), 1, 1);

    private static void VerifyClipboardImage(byte[] bytes, int width, int height)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes);
            var image = ClipboardImage.Decode(path);
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            Assert.Equal(width, image.PixelWidth);
            Assert.Equal(height, image.PixelHeight);
            Assert.True(image.IsFrozen);
            var pixels = new byte[width * height * 4];
            image.CopyPixels(pixels, width * 4, 0);
            if (width > 1) Assert.True(pixels[2] > 230);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
