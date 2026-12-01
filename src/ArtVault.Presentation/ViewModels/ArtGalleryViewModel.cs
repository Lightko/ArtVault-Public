namespace ArtVault.Presentation.ViewModels;

using System.Collections.ObjectModel;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

public sealed partial class ArtGalleryViewModel : ObservableObject
{
    public const int PageSize = 60;

    private readonly IProfileSession _session;
    private readonly ImageLoader _images;
    private readonly Func<ArtQuery, ArtQuery> _queryFactory;
    private int _loadGeneration;
    private int _currentPage;
    private bool _hasMore = true;
    private bool _isLoading;
    private string _search = string.Empty;

    public ArtGalleryViewModel(
        IProfileSession session,
        ImageLoader images,
        Func<ArtQuery, ArtQuery> queryFactory,
        string heading,
        string? subtitle = null)
    {
        _session = session;
        _images = images;
        _queryFactory = queryFactory;
        Heading = heading;
        Subtitle = subtitle ?? string.Empty;
    }

    public string Heading { get; }
    public string Subtitle { get; private set; }

    public ObservableCollection<ArtTileViewModel> Items { get; } = new();

    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _realizedContainerCount;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _isLoadingMore;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isInitialLoadComplete;
    [ObservableProperty] private bool _isLayoutStable;

    public long? PendingAnchorArtId { get; private set; }
    public double PendingAnchorOffsetY { get; private set; }
    public long? LastAnchorArtId { get; private set; }
    public double LastAnchorOffsetY { get; private set; }

    public event Action<IReadOnlyList<ArtTileViewModel>>? GalleryLoaded;
    public event Action<long?, double>? ScrollAnchorChanged;

    public void ReportScrollAnchor(long? artId, double offsetY)
    {
        LastAnchorArtId = artId;
        LastAnchorOffsetY = offsetY;
        ScrollAnchorChanged?.Invoke(artId, offsetY);
    }

    public void SetPendingAnchor(long? artId, double offsetY)
    {
        PendingAnchorArtId = artId;
        PendingAnchorOffsetY = offsetY;
    }

    public void ClearPendingAnchor()
    {
        PendingAnchorArtId = null;
        PendingAnchorOffsetY = 0;
    }


    public async Task LoadAsync(CancellationToken ct = default)
    {
        _loadGeneration++;
        var gen = _loadGeneration;
        _currentPage = 0;
        _hasMore = true;
        ClearItems();
        TotalCount = 0;
        IsEmpty = false;
        IsInitialLoadComplete = false;
        IsLayoutStable = false;
        await LoadNextPageAsync(reset: true, gen, ct).ConfigureAwait(true);
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        _search = search ?? string.Empty;
        return LoadAsync(ct);
    }

    public async Task LoadNextPageAsync(CancellationToken ct = default)
    {
        var gen = _loadGeneration;
        await LoadNextPageAsync(reset: false, gen, ct).ConfigureAwait(true);
    }

    private async Task LoadNextPageAsync(bool reset, int gen, CancellationToken ct)
    {
        if (!_hasMore || _isLoading) return;
        _isLoading = true;
        IsLoadingMore = !reset;
        try
        {
            var page = reset ? 1 : _currentPage + 1;
            var baseQuery = new ArtQuery
            {
                Page = page,
                PageSize = PageSize,
                Search = string.IsNullOrWhiteSpace(_search) ? null : _search.Trim(),
                IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
            };
            var query = _queryFactory(baseQuery);
            var result = await _session.Arts.QueryAsync(query, ct).ConfigureAwait(true);
            if (gen != _loadGeneration) return;

            TotalCount = result.TotalCount;
            Subtitle = $"{result.TotalCount} арт{(result.TotalCount % 10 is >= 2 and <= 4 && (result.TotalCount % 100 is < 10 or >= 20) ? "а" : result.TotalCount % 10 == 1 && result.TotalCount % 100 != 11 ? "" : "ов")}";
            OnPropertyChanged(nameof(Subtitle));

            if (reset)
                ClearItems();

            foreach (var art in result.Items)
                Items.Add(new ArtTileViewModel(art, _session, _images));

            _currentPage = page;
            _hasMore = Items.Count < result.TotalCount;
            IsEmpty = Items.Count == 0;
            StatusText = _hasMore ? $"Загружено {Items.Count} из {result.TotalCount}" : $"Все {result.TotalCount}";
            IsInitialLoadComplete = true;
            GalleryLoaded?.Invoke(Items.ToList());
        }
        finally
        {
            _isLoading = false;
            IsLoadingMore = false;
        }
    }

    public IReadOnlyList<Art> CurrentArts() => Items.Select(i => i.Art).ToList();

    private void ClearItems()
    {
        foreach (var item in Items)
            item.Dispose();
        Items.Clear();
    }

    public void ReportLayoutStable(bool value) => IsLayoutStable = value;
}
