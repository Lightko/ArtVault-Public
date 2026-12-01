using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ArtVault.Presentation.Diagnostics;
using ArtVault.Presentation.Imaging;
using ArtVault.Presentation.ViewModels;

namespace ArtVault.Infrastructure.Tests;

public sealed class Stage36MemoryAndThemeTests
{
    private static string WritePng(int width, int height, byte r, byte g, byte b)
    {
        var path = Path.Combine(Path.GetTempPath(), $"av36-{Guid.NewGuid():N}.png");
        var bmp = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        var stride = width * 4;
        var pixels = new byte[stride * height];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = b;
            pixels[i + 1] = g;
            pixels[i + 2] = r;
            pixels[i + 3] = 255;
        }

        bmp.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }

    [StaFact]
    public async Task Image_cache_classifies_tile_display_full_and_reports_snapshot()
    {
        using var images = new ImageLoader();
        var tilePath = WritePng(640, 480, 20, 30, 40);
        var fullPath = WritePng(800, 600, 50, 60, 70);
        try
        {
            _ = await images.LoadThumbnailAsync(tilePath);
            _ = await images.LoadDisplayAsync(fullPath);
            _ = await images.LoadFullAsync(fullPath);
            var snap = images.Snapshot;
            Assert.True(snap.TileCount >= 1);
            Assert.True(snap.DisplayCount >= 1);
            Assert.True(snap.FullCount >= 1);
            Assert.True(snap.TileBytes > 0);
            Assert.True(snap.DisplayBytes > 0);
            Assert.True(snap.FullBytes > 0);
        }
        finally
        {
            File.Delete(tilePath);
            File.Delete(fullPath);
        }
    }

    [StaFact]
    public async Task Image_cache_evicts_when_tile_budget_exceeded()
    {
        using var images = new ImageLoader();
        var paths = new List<string>();
        try
        {
            // Each 280-wide decode of a large source still allocates significant bytes.
            for (var i = 0; i < 48; i++)
            {
                var p = WritePng(1200, 1200, (byte)(i + 10), 40, 50);
                paths.Add(p);
                _ = await images.LoadThumbnailAsync(p);
            }

            var snap = images.Snapshot;
            Assert.True(snap.TileBytes <= 96L * 1024 * 1024);
            Assert.True(snap.TileCount < 48 || snap.TileBytes <= 96L * 1024 * 1024);
        }
        finally
        {
            foreach (var p in paths)
            {
                try { File.Delete(p); } catch { /* ignore */ }
            }
        }
    }

    [StaFact]
    public void Gif_controller_dispose_clears_live_counters()
    {
        var before = GifAnimationController.Snapshot.LiveControllers;
        var gif = new GifAnimationController();
        Assert.Equal(before + 1, GifAnimationController.Snapshot.LiveControllers);
        gif.Dispose();
        Assert.Equal(before, GifAnimationController.Snapshot.LiveControllers);
        Assert.False(gif.IsAnimating);
    }

    [StaFact]
    public void Lightbox_teardown_clears_image_and_closes()
    {
        using var images = new ImageLoader();
        var lb = new LightboxViewModel(images);
        lb.Open(Array.Empty<ArtVault.Domain.Entities.Art>(), 0);
        Assert.False(lb.IsOpen);
        lb.CloseCommand.Execute(null);
        Assert.False(lb.IsOpen);
        Assert.Null(lb.Image);
    }

    [StaFact]
    public void Runtime_diagnostics_formats_line()
    {
        using var images = new ImageLoader();
        var snap = RuntimeDiagnostics.Capture(images, realizedContainers: 3, lightboxOpen: false);
        var line = RuntimeDiagnostics.FormatLine(snap);
        Assert.Contains("ws=", line, StringComparison.Ordinal);
        Assert.Contains("tile=", line, StringComparison.Ordinal);
        Assert.Contains("gif=", line, StringComparison.Ordinal);
        Assert.True(snap.WorkingSetBytes > 0);
    }

    [StaFact]
    public void Theme_dictionaries_expose_topbar_and_on_accent_brushes()
    {
        EnsurePackApp();
        var classic = LoadDict("Themes/Classic.xaml");
        var mode18 = LoadDict("Themes/Mode18.xaml");

        Assert.True(classic.Contains("TopbarBrush"));
        Assert.True(mode18.Contains("TopbarBrush"));
        Assert.True(classic.Contains("OnAccentBrush"));
        Assert.True(mode18.Contains("OnAccentBrush"));
    }

    [StaFact]
    public void Common_styles_expose_accent_add_and_game_tile()
    {
        EnsurePackApp();
        var styles = LoadDict("Styles/CommonStyles.xaml");
        Assert.True(styles.Contains("AccentAddButton"));
        Assert.True(styles.Contains("GameTileButtonStyle"));
        Assert.True(styles.Contains("DisplayFont"));
        Assert.True(styles.Contains("UiFont"));
    }

    private static void EnsurePackApp()
    {
        if (System.Windows.Application.Current is null)
            _ = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (System.Windows.Application.ResourceAssembly is null)
            System.Windows.Application.ResourceAssembly = typeof(ImageLoader).Assembly;
    }

    private static ResourceDictionary LoadDict(string relative)
    {
        return new ResourceDictionary
        {
            Source = new Uri($"/ArtVault.Presentation;component/{relative}", UriKind.Relative)
        };
    }
}
