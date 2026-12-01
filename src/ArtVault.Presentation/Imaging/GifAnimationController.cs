namespace ArtVault.Presentation.Imaging;

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

/// <summary>Animates multi-frame GIF via WIC; falls back to first frame.</summary>
public sealed class GifAnimationController : IDisposable
{
    private static int _liveControllers;
    private static int _animatingControllers;
    private static long _liveFrameBytes;

    private readonly DispatcherTimer _timer;
    private BitmapSource[] _frames = Array.Empty<BitmapSource>();
    private int[] _delaysMs = Array.Empty<int>();
    private int _index;
    private Action<BitmapSource>? _onFrame;
    private bool _disposed;

    public GifAnimationController()
    {
        Interlocked.Increment(ref _liveControllers);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _timer.Tick += OnTick;
    }

    public bool IsAnimating => _timer.IsEnabled;

    public static GifDiagnosticsSnapshot Snapshot =>
        new(Volatile.Read(ref _liveControllers), Volatile.Read(ref _animatingControllers), Volatile.Read(ref _liveFrameBytes));

    public void Start(string path, Action<BitmapSource> onFrame)
    {
        Stop();
        _onFrame = onFrame;
        if (!TryLoadFrames(path, out _frames, out _delaysMs) || _frames.Length == 0)
            return;

        _index = 0;
        onFrame(_frames[0]);
        if (_frames.Length == 1) return;
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, _delaysMs[0]));
        _timer.Start();
        Interlocked.Increment(ref _animatingControllers);
    }

    public void Stop()
    {
        if (_timer.IsEnabled)
            Interlocked.Decrement(ref _animatingControllers);
        _timer.Stop();
        Interlocked.Add(ref _liveFrameBytes, -EstimateFrameBytes(_frames));
        _frames = Array.Empty<BitmapSource>();
        _delaysMs = Array.Empty<int>();
        _index = 0;
        _onFrame = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_frames.Length == 0 || _onFrame is null) return;
        _index = (_index + 1) % _frames.Length;
        _onFrame(_frames[_index]);
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, _delaysMs[_index]));
    }

    private static bool TryLoadFrames(string path, out BitmapSource[] frames, out int[] delays)
    {
        frames = Array.Empty<BitmapSource>();
        delays = Array.Empty<int>();
        try
        {
            using var stream = System.IO.File.OpenRead(path);
            var decoder = new GifBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return false;

            var list = new List<BitmapSource>(decoder.Frames.Count);
            var dlist = new List<int>(decoder.Frames.Count);
            foreach (var frame in decoder.Frames)
            {
                var frozen = frame.Clone();
                if (frozen.CanFreeze) frozen.Freeze();
                list.Add(frozen);
                dlist.Add(ReadDelayMs(frame));
            }

            frames = list.ToArray();
            delays = dlist.ToArray();
            Interlocked.Add(ref _liveFrameBytes, EstimateFrameBytes(frames));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int ReadDelayMs(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("/grctlext/Delay"))
            {
                var delay = meta.GetQuery("/grctlext/Delay");
                if (delay is ushort u) return Math.Max(20, u * 10);
                if (delay is int i) return Math.Max(20, i * 10);
            }
        }
        catch { /* ignore */ }

        return 100;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        Interlocked.Decrement(ref _liveControllers);
    }

    private static long EstimateFrameBytes(IEnumerable<BitmapSource> frames)
    {
        long total = 0;
        foreach (var frame in frames)
            total += Math.Max(1L, (long)frame.PixelWidth * frame.PixelHeight * 4L);
        return total;
    }
}

public readonly record struct GifDiagnosticsSnapshot(
    int LiveControllers,
    int AnimatingControllers,
    long LiveFrameBytes);
