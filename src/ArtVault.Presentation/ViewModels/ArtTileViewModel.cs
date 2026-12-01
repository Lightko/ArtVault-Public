namespace ArtVault.Presentation.ViewModels;

using System.Globalization;
using System.Windows.Media;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

public sealed partial class ArtTileViewModel : ObservableObject, IDisposable
{
    private readonly ImageLoader _images;
    private CancellationTokenSource? _thumbCts;
    private GifAnimationController? _gif;

    public ArtTileViewModel(Art art, IProfileSession session, ImageLoader images)
    {
        Art = art;
        Session = session;
        _images = images;
        Aspect = art.Aspect > 0 ? art.Aspect : 1.4;
        Title = art.Title ?? string.Empty;
        IsFavorite = art.IsFavorite;
        TagsLine = art.Tags.Count > 0
            ? string.Join("  ", art.Tags.Take(6).Select(t => t.ToUpperInvariant()))
            : string.Empty;
        DateLine = FormatDate(art.AddedAtUnixMs);
        MetaLine = art.GameId ?? string.Empty;
        FavoriteGlyphOpacity = art.IsFavorite ? 1 : 0;
        _ = InitAsync();
    }

    public Art Art { get; }
    public IProfileSession Session { get; }
    public double Aspect { get; }

    [ObservableProperty] private ImageSource? _thumbnail;
    [ObservableProperty] private string _title;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private string _metaLine = string.Empty;
    [ObservableProperty] private string _dateLine = string.Empty;
    [ObservableProperty] private string _tagsLine = string.Empty;
    [ObservableProperty] private double _favoriteGlyphOpacity;

    public string? AbsoluteOriginalPath =>
        string.IsNullOrWhiteSpace(Art.OriginalRelativePath)
            ? null
            : Session.Files.GetAbsolutePath(Art.OriginalRelativePath);

    public string? AbsoluteThumbPath
    {
        get
        {
            var thumbRel = $"media/thumbnails/{Art.Id}.webp";
            try
            {
                var abs = Session.Paths.ResolveUnderProfile(thumbRel);
                if (System.IO.File.Exists(abs)) return abs;
            }
            catch { /* ignore */ }

            return AbsoluteOriginalPath;
        }
    }

    private async Task InitAsync()
    {
        try
        {
            if (Art.CharacterId is long cid)
            {
                var ch = await Session.Characters.GetAsync(cid).ConfigureAwait(true);
                if (ch is not null)
                {
                    Title = ch.Name;
                    if (!string.IsNullOrWhiteSpace(Art.Title) &&
                        !string.Equals(Art.Title, ch.Name, StringComparison.OrdinalIgnoreCase))
                        MetaLine = string.IsNullOrWhiteSpace(Art.GameId)
                            ? Art.Title
                            : $"{Art.GameId} · {Art.Title}";
                    else if (!string.IsNullOrWhiteSpace(Art.GameId))
                        MetaLine = Art.GameId!;
                }
            }
            else if (!string.IsNullOrWhiteSpace(Art.GameId))
            {
                var game = await Session.Games.GetAsync(Art.GameId!).ConfigureAwait(true);
                MetaLine = game?.Name ?? Art.GameId!;
            }
        }
        catch { /* ignore label errors */ }

        await LoadThumbnailAsync().ConfigureAwait(true);
    }

    public async Task LoadThumbnailAsync(CancellationToken ct = default)
    {
        _thumbCts?.Cancel();
        _thumbCts?.Dispose();
        _thumbCts = CancellationTokenSource.CreateLinkedTokenSource(ct, Session.SessionToken);
        var token = _thumbCts.Token;

        // Web: animated arts use full file in grid; stills use thumb.
        var path = Art.IsAnimated ? AbsoluteOriginalPath : AbsoluteThumbPath;
        if (path is null)
        {
            Thumbnail = ImageLoader.Placeholder;
            return;
        }

        if (Art.IsAnimated && path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
        {
            _gif ??= new GifAnimationController();
            _gif.Start(path, frame => Thumbnail = frame);
            return;
        }

        Thumbnail = await _images.LoadThumbnailAsync(path, token).ConfigureAwait(true);
    }

    public void CancelLoads()
    {
        _thumbCts?.Cancel();
        _thumbCts?.Dispose();
        _thumbCts = null;
        _gif?.Stop();
        // Drop frames so out-of-viewport GIFs release memory; reload on re-realize.
        if (_gif is not null)
            Thumbnail = null;
    }

    public void Dispose()
    {
        CancelLoads();
        _gif?.Dispose();
    }

    private static string FormatDate(long unixMs)
    {
        if (unixMs <= 0) return string.Empty;
        var dt = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime();
        return dt.ToString("dd.MM.yyyy", CultureInfo.GetCultureInfo("ru-RU"));
    }
}
