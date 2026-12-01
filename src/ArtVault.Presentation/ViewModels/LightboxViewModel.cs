namespace ArtVault.Presentation.ViewModels;

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class LightboxViewModel : ObservableObject
{
    private const double MinZoom = 1.0;
    private const double MaxZoom = 6.0;
    private const double ClickZoomFactor = 2.8;
    private const int PrefetchNeighbors = 2;

    private readonly ImageLoader _images;
    private IProfileSession? _session;
    private IReadOnlyList<Art> _arts = Array.Empty<Art>();
    private int _index;
    private CancellationTokenSource? _loadCts;
    private CancellationTokenSource? _prefetchCts;
    private GifAnimationController? _gif;
    private System.Windows.Threading.DispatcherTimer? _hintTimer;

    public LightboxViewModel(ImageLoader images) => _images = images;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private ImageSource? _image;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _meta = string.Empty;
    [ObservableProperty] private string _counter = string.Empty;
    [ObservableProperty] private double _zoom = 1.0;
    [ObservableProperty] private double _panX;
    [ObservableProperty] private double _panY;
    [ObservableProperty] private bool _canPan;
    [ObservableProperty] private Cursor _viewportCursor = Cursors.Arrow;
    [ObservableProperty] private double _hintOpacity = 1.0;

    public void BindSession(IProfileSession session)
    {
        if (!ReferenceEquals(_session, session))
            TearDownTransientState(resetArts: true, closeOverlay: true);
        _session = session;
    }

    public void Open(IReadOnlyList<Art> arts, int index)
    {
        if (arts.Count == 0) return;
        _arts = arts;
        _index = Math.Clamp(index, 0, arts.Count - 1);
        IsOpen = true;
        Zoom = 1;
        PanX = 0;
        PanY = 0;
        CanPan = false;
        HintOpacity = 1;
        _hintTimer?.Stop();
        _hintTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2800) };
        _hintTimer.Tick += (_, _) => { HintOpacity = 0; _hintTimer?.Stop(); };
        _hintTimer.Start();
        _ = ShowCurrentAsync();
    }

    [RelayCommand]
    private void Close()
    {
        TearDownTransientState(resetArts: false, closeOverlay: true);
    }

    [RelayCommand]
    private void Previous()
    {
        if (_arts.Count <= 1) return;
        _index = (_index - 1 + _arts.Count) % _arts.Count;
        ResetTransform();
        _ = ShowCurrentAsync();
    }

    [RelayCommand]
    private void Next()
    {
        if (_arts.Count <= 1) return;
        _index = (_index + 1) % _arts.Count;
        ResetTransform();
        _ = ShowCurrentAsync();
    }

    public void HandleKey(Key key)
    {
        if (!IsOpen) return;
        switch (key)
        {
            case Key.Escape: Close(); break;
            case Key.Left: Previous(); break;
            case Key.Right: Next(); break;
            case Key.Add or Key.OemPlus: AdjustZoom(0.3); break;
            case Key.Subtract or Key.OemMinus: AdjustZoom(-0.3); break;
        }
    }

    public void WheelZoom(double delta, Point cursor, Size viewport, Size imageRender)
    {
        if (!IsOpen || imageRender.Width <= 0 || imageRender.Height <= 0) return;
        if (!PointInImage(cursor, viewport, imageRender)) return;
        var oldZoom = Zoom;
        Zoom = Math.Clamp(Zoom + (delta < 0 ? -0.2 : 0.2), MinZoom, MaxZoom);
        if (Math.Abs(Zoom - oldZoom) < 0.001) return;
        if (Zoom <= 1.001)
        {
            PanX = 0;
            PanY = 0;
        }
        else
        {
            var cx = cursor.X - viewport.Width / 2;
            var cy = cursor.Y - viewport.Height / 2;
            PanX -= cx * (Zoom / oldZoom - 1);
            PanY -= cy * (Zoom / oldZoom - 1);
        }

        CanPan = Zoom > 1.001;
    }

    public void ClickZoom(Point cursor, Size viewport, Size imageRender)
    {
        if (!PointInImage(cursor, viewport, imageRender)) return;
        if (Zoom > 1.001)
        {
            Zoom = 1;
            PanX = 0;
            PanY = 0;
            CanPan = false;
            return;
        }

        var cx = (cursor.X - (viewport.Width - imageRender.Width) / 2) / imageRender.Width - 0.5;
        var cy = (cursor.Y - (viewport.Height - imageRender.Height) / 2) / imageRender.Height - 0.5;
        Zoom = ClickZoomFactor;
        PanX = -cx * imageRender.Width * (Zoom - 1);
        PanY = -cy * imageRender.Height * (Zoom - 1);
        CanPan = true;
    }

    public void UpdateCursor(Point cursor, Size viewport, Size imageRender)
    {
        if (Zoom > 1.001)
        {
            ViewportCursor = Cursors.Arrow;
            return;
        }

        ViewportCursor = PointInImage(cursor, viewport, imageRender) ? Cursors.Hand : Cursors.Arrow;
    }

    public void Fit() => ResetTransform();

    public static double ClampZoom(double value) => Math.Clamp(value, MinZoom, MaxZoom);

    private void ResetTransform()
    {
        Zoom = 1;
        PanX = 0;
        PanY = 0;
        CanPan = false;
    }

    private void AdjustZoom(double delta)
    {
        Zoom = Math.Clamp(Zoom + delta, MinZoom, MaxZoom);
        if (Zoom <= 1.001)
        {
            PanX = 0;
            PanY = 0;
        }

        CanPan = Zoom > 1.001;
    }

    private static bool PointInImage(Point cursor, Size viewport, Size imageRender)
    {
        var left = (viewport.Width - imageRender.Width) / 2;
        var top = (viewport.Height - imageRender.Height) / 2;
        return cursor.X >= left && cursor.X <= left + imageRender.Width
                                && cursor.Y >= top && cursor.Y <= top + imageRender.Height;
    }

    private async Task ShowCurrentAsync()
    {
        if (_session is null || _arts.Count == 0) return;
        var art = _arts[_index];
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(_session.SessionToken);
        var token = _loadCts.Token;

        Title = art.Title ?? $"#{art.Id}";
        Meta = BuildMeta(art);
        Counter = _arts.Count > 1 ? $"{_index + 1} / {_arts.Count}" : string.Empty;

        var path = string.IsNullOrWhiteSpace(art.OriginalRelativePath)
            ? null
            : _session.Files.GetAbsolutePath(art.OriginalRelativePath);

        _gif?.Stop();
        _gif?.Dispose();
        _gif = null;
        if (path is not null && art.IsAnimated && path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
        {
            _gif ??= new GifAnimationController();
            _gif.Start(path, frame => Image = frame);
        }
        else
        {
            Image = path is null
                ? ImageLoader.Placeholder
                : await _images.LoadDisplayAsync(path, token).ConfigureAwait(true);
        }

        PrefetchNeighborsAround(_index);
    }

    private void PrefetchNeighborsAround(int center)
    {
        if (_session is null) return;
        _prefetchCts?.Cancel();
        _prefetchCts?.Dispose();
        _prefetchCts = new CancellationTokenSource();
        var token = _prefetchCts.Token;
        _ = Task.Run(async () =>
        {
            for (var d = 1; d <= PrefetchNeighbors; d++)
            {
                if (token.IsCancellationRequested) return;
                foreach (var idx in new[] { center - d, center + d })
                {
                    if (idx < 0 || idx >= _arts.Count) continue;
                    var rel = _arts[idx].OriginalRelativePath;
                    if (string.IsNullOrWhiteSpace(rel)) continue;
                    var session = _session;
                    if (session is null || token.IsCancellationRequested) return;
                    var path = session.Files.GetAbsolutePath(rel);
                    _images.Prefetch(path, ImageLoader.LightboxDecodeWidth);
                }

                await Task.Delay(40, token).ConfigureAwait(false);
            }
        }, token);
    }

    private static string BuildMeta(Art art)
    {
        var parts = new List<string>();
        if (art.Width is int w && art.Height is int h)
            parts.Add($"{w}×{h}");
        if (!string.IsNullOrWhiteSpace(art.MediaExt))
            parts.Add(art.MediaExt.ToUpperInvariant());
        if (art.IsFavorite)
            parts.Add("❤");
        if (art.Tags.Count > 0)
            parts.Add(string.Join(", ", art.Tags.Take(6)));
        return string.Join("  ·  ", parts);
    }

    private void TearDownTransientState(bool resetArts, bool closeOverlay)
    {
        if (closeOverlay)
            IsOpen = false;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        _prefetchCts?.Cancel();
        _prefetchCts?.Dispose();
        _prefetchCts = null;
        _hintTimer?.Stop();
        _hintTimer = null;
        _gif?.Stop();
        _gif?.Dispose();
        _gif = null;
        Image = null;
        Counter = string.Empty;
        if (resetArts)
        {
            _arts = Array.Empty<Art>();
            _index = 0;
        }
    }
}
