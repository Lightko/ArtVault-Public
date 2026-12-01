namespace ArtVault.Presentation.Diagnostics;

using System.Diagnostics;
using ArtVault.Presentation.Imaging;

/// <summary>Aggregates process + image/GIF telemetry for Stage 3.6 memory validation.</summary>
public static class RuntimeDiagnostics
{
    public static RuntimeDiagnosticsSnapshot Capture(ImageLoader images, int realizedContainers = 0, bool lightboxOpen = false)
    {
        using var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var image = images.Snapshot;
        var gif = GifAnimationController.Snapshot;
        return new RuntimeDiagnosticsSnapshot(
            DateTimeOffset.UtcNow,
            WorkingSetBytes: proc.WorkingSet64,
            PrivateBytes: proc.PrivateMemorySize64,
            ManagedHeapBytes: GC.GetTotalMemory(forceFullCollection: false),
            Gen0Collections: GC.CollectionCount(0),
            Gen1Collections: GC.CollectionCount(1),
            Gen2Collections: GC.CollectionCount(2),
            Image: image,
            Gif: gif,
            RealizedContainers: realizedContainers,
            LightboxOpen: lightboxOpen);
    }

    public static string FormatLine(RuntimeDiagnosticsSnapshot s) =>
        $"ws={s.WorkingSetBytes / (1024 * 1024)}MB priv={s.PrivateBytes / (1024 * 1024)}MB " +
        $"heap={s.ManagedHeapBytes / (1024 * 1024)}MB gc={s.Gen0Collections}/{s.Gen1Collections}/{s.Gen2Collections} " +
        $"tile={s.Image.TileCount}/{s.Image.TileBytes / (1024 * 1024)}MB " +
        $"disp={s.Image.DisplayCount}/{s.Image.DisplayBytes / (1024 * 1024)}MB " +
        $"full={s.Image.FullCount}/{s.Image.FullBytes / (1024 * 1024)}MB inflight={s.Image.InflightCount} " +
        $"gif={s.Gif.LiveControllers}/{s.Gif.AnimatingControllers}/{s.Gif.LiveFrameBytes / 1024}KB " +
        $"realized={s.RealizedContainers} lb={(s.LightboxOpen ? 1 : 0)}";
}

public readonly record struct RuntimeDiagnosticsSnapshot(
    DateTimeOffset Utc,
    long WorkingSetBytes,
    long PrivateBytes,
    long ManagedHeapBytes,
    int Gen0Collections,
    int Gen1Collections,
    int Gen2Collections,
    ImageLoaderSnapshot Image,
    GifDiagnosticsSnapshot Gif,
    int RealizedContainers,
    bool LightboxOpen);
