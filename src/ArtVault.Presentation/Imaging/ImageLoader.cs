namespace ArtVault.Presentation.Imaging;

using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkiaSharp;

public sealed class ImageLoader : IDisposable
{
    public const int ThumbnailDecodeWidth = 280;
    public const int LightboxDecodeWidth = 1920;
    private const long TileCacheBudgetBytes = 96L * 1024 * 1024;
    private const long DisplayCacheBudgetBytes = 192L * 1024 * 1024;
    private const long FullCacheBudgetBytes = 256L * 1024 * 1024;
    private const int MaxParallel = 4;

    private readonly LinkedList<string> _lru = new();
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _cacheGate = new();
    private readonly SemaphoreSlim _parallel = new(MaxParallel, MaxParallel);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _inflight = new(StringComparer.OrdinalIgnoreCase);

    private static BitmapSource? _placeholder;

    public static BitmapSource Placeholder =>
        _placeholder ??= CreatePlaceholder();

    public ImageLoaderSnapshot Snapshot
    {
        get
        {
            lock (_cacheGate)
            {
                var tileCount = 0;
                var displayCount = 0;
                var fullCount = 0;
                long tileBytes = 0;
                long displayBytes = 0;
                long fullBytes = 0;
                foreach (var entry in _cache.Values)
                {
                    switch (entry.Kind)
                    {
                        case ImageCacheKind.Tile:
                            tileCount++;
                            tileBytes += entry.EstimatedBytes;
                            break;
                        case ImageCacheKind.Display:
                            displayCount++;
                            displayBytes += entry.EstimatedBytes;
                            break;
                        case ImageCacheKind.Full:
                            fullCount++;
                            fullBytes += entry.EstimatedBytes;
                            break;
                    }
                }

                return new ImageLoaderSnapshot(
                    tileCount,
                    tileBytes,
                    displayCount,
                    displayBytes,
                    fullCount,
                    fullBytes,
                    _inflight.Count);
            }
        }
    }

    public void ClearCache()
    {
        foreach (var kv in _inflight.ToArray())
        {
            kv.Value.Cancel();
            kv.Value.Dispose();
            _inflight.TryRemove(kv.Key, out _);
        }

        lock (_cacheGate)
        {
            _cache.Clear();
            _lru.Clear();
        }
    }

    public Task<BitmapSource> LoadThumbnailAsync(string absolutePath, CancellationToken ct = default) =>
        LoadAsync(absolutePath, ThumbnailDecodeWidth, ct);

    public Task<BitmapSource> LoadDisplayAsync(string absolutePath, CancellationToken ct = default) =>
        LoadAsync(absolutePath, LightboxDecodeWidth, ct);

    public Task<BitmapSource> LoadFullAsync(string absolutePath, CancellationToken ct = default) =>
        LoadAsync(absolutePath, decodeWidth: null, ct);

    public async Task<BitmapSource> LoadAsync(string absolutePath, int? decodeWidth, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(absolutePath) || !File.Exists(absolutePath))
            return Placeholder;

        var cacheKey = $"{absolutePath}|{decodeWidth?.ToString() ?? "full"}";
        lock (_cacheGate)
        {
            if (_cache.TryGetValue(cacheKey, out var hit))
            {
                _lru.Remove(hit.Node);
                _lru.AddFirst(hit.Node);
                return hit.Image;
            }
        }

        var loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _inflight[cacheKey] = loadCts;
        await _parallel.WaitAsync(loadCts.Token).ConfigureAwait(false);
        try
        {
            var bitmap = await Task.Run(() => DecodeFile(absolutePath, decodeWidth, loadCts.Token), loadCts.Token)
                .ConfigureAwait(false);
            Remember(cacheKey, bitmap, Classify(decodeWidth));
            return bitmap;
        }
        catch (OperationCanceledException)
        {
            return Placeholder;
        }
        catch
        {
            return Placeholder;
        }
        finally
        {
            _parallel.Release();
            if (_inflight.TryRemove(cacheKey, out var cts))
                cts.Dispose();
        }
    }

    public void Prefetch(string absolutePath, int? decodeWidth = null)
    {
        _ = LoadAsync(absolutePath, decodeWidth, CancellationToken.None);
    }

    private void Remember(string key, BitmapSource image, ImageCacheKind kind)
    {
        lock (_cacheGate)
        {
            if (_cache.TryGetValue(key, out var existing))
            {
                _lru.Remove(existing.Node);
                _cache[key] = new CacheEntry(_lru.AddFirst(key), image, EstimateBytes(image), kind);
                return;
            }

            var node = _lru.AddFirst(key);
            _cache[key] = new CacheEntry(node, image, EstimateBytes(image), kind);
            EnforceBudget(kind);
        }
    }

    private void EnforceBudget(ImageCacheKind justAddedKind)
    {
        while (true)
        {
            var snapshot = SnapshotUnsafe();
            var overKindBudget = justAddedKind switch
            {
                ImageCacheKind.Tile => snapshot.TileBytes > TileCacheBudgetBytes,
                ImageCacheKind.Display => snapshot.DisplayBytes > DisplayCacheBudgetBytes,
                ImageCacheKind.Full => snapshot.FullBytes > FullCacheBudgetBytes,
                _ => false
            };

            if (!overKindBudget)
                break;

            LinkedListNode<string>? victim = null;
            for (var node = _lru.Last; node is not null; node = node.Previous)
            {
                if (_cache.TryGetValue(node.Value, out var entry) && entry.Kind == justAddedKind)
                {
                    victim = node;
                    break;
                }
            }

            if (victim is null)
                break;

            _lru.Remove(victim);
            _cache.Remove(victim.Value);
        }
    }

    private ImageLoaderSnapshot SnapshotUnsafe()
    {
        var tileCount = 0;
        var displayCount = 0;
        var fullCount = 0;
        long tileBytes = 0;
        long displayBytes = 0;
        long fullBytes = 0;
        foreach (var entry in _cache.Values)
        {
            switch (entry.Kind)
            {
                case ImageCacheKind.Tile:
                    tileCount++;
                    tileBytes += entry.EstimatedBytes;
                    break;
                case ImageCacheKind.Display:
                    displayCount++;
                    displayBytes += entry.EstimatedBytes;
                    break;
                case ImageCacheKind.Full:
                    fullCount++;
                    fullBytes += entry.EstimatedBytes;
                    break;
            }
        }

        return new ImageLoaderSnapshot(tileCount, tileBytes, displayCount, displayBytes, fullCount, fullBytes, _inflight.Count);
    }

    private static long EstimateBytes(BitmapSource image) =>
        Math.Max(1L, (long)image.PixelWidth * image.PixelHeight * 4L);

    private static ImageCacheKind Classify(int? decodeWidth) => decodeWidth switch
    {
        null => ImageCacheKind.Full,
        <= ThumbnailDecodeWidth => ImageCacheKind.Tile,
        _ => ImageCacheKind.Display
    };

    private static BitmapSource DecodeFile(string path, int? decodeWidth, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var ext = Path.GetExtension(path);

        try
        {
            return DecodeWithWic(path, decodeWidth);
        }
        catch when (IsWebp(ext))
        {
            return DecodeWithSkia(path, decodeWidth);
        }
        catch
        {
            if (IsWebp(ext))
                return DecodeWithSkia(path, decodeWidth);
            throw;
        }
    }

    private static BitmapSource DecodeWithWic(string path, int? decodeWidth)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        BitmapSource source = frame;
        if (decodeWidth is int w && w > 0 && frame.PixelWidth > w)
        {
            var scale = w / (double)frame.PixelWidth;
            source = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
        }

        source = ToFrozen(source);
        return source;
    }

    private static BitmapSource DecodeWithSkia(string path, int? decodeWidth)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidOperationException("Skia codec failed.");
        var info = codec.Info;
        var targetW = decodeWidth ?? info.Width;
        var scale = targetW / (double)Math.Max(1, info.Width);
        var targetH = Math.Max(1, (int)Math.Round(info.Height * scale));
        var targetInfo = new SKImageInfo(targetW, targetH, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(targetInfo);
        var result = codec.GetPixels(targetInfo, bitmap.GetPixels());
        if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
            throw new InvalidOperationException($"Skia decode failed: {result}");

        var wb = new WriteableBitmap(targetW, targetH, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, targetW, targetH), bitmap.GetPixels(), bitmap.RowBytes, 0);
        return ToFrozen(wb);
    }

    private static BitmapSource ToFrozen(BitmapSource source)
    {
        if (source.CanFreeze)
            source.Freeze();
        return source;
    }

    private static bool IsWebp(string ext) =>
        string.Equals(ext, ".webp", StringComparison.OrdinalIgnoreCase);

    private static BitmapSource CreatePlaceholder()
    {
        const int w = 28, h = 40;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 24, 28)), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(58, 58, 68)), null, new Rect(8, 10, 12, 12));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(42, 42, 50)), null, new Rect(6, 26, 16, 3));
        }

        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    public void Dispose()
    {
        ClearCache();
        _parallel.Dispose();
    }

    private sealed record CacheEntry(
        LinkedListNode<string> Node,
        BitmapSource Image,
        long EstimatedBytes,
        ImageCacheKind Kind);
}

public enum ImageCacheKind
{
    Tile,
    Display,
    Full
}

public readonly record struct ImageLoaderSnapshot(
    int TileCount,
    long TileBytes,
    int DisplayCount,
    long DisplayBytes,
    int FullCount,
    long FullBytes,
    int InflightCount);
