namespace ArtVault.Presentation.ViewModels;

using System.Collections.ObjectModel;
using System.Windows.Media;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Presentation.Helpers;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class TagTileViewModel : ObservableObject
{
    public TagTileViewModel(string name, int artCount, bool isHidden, Brush accentFallback, string? color)
    {
        Name = name;
        ArtCount = artCount;
        IsHidden = isHidden;
        BorderBrush = color is not null
            ? MediaColorHelper.ParseGameColor(color, accentFallback)
            : accentFallback;
    }

    public string Name { get; }
    public int ArtCount { get; }
    public bool IsHidden { get; }
    public Brush BorderBrush { get; }
}

public sealed partial class TagsViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly Brush _accentFallback;
    private readonly Func<string, Task> _openTag;
    private string _search = string.Empty;

    public TagsViewModel(IProfileSession session, Brush accentFallback, Func<string, Task> openTag)
    {
        _session = session;
        _accentFallback = accentFallback;
        _openTag = openTag;
    }

    public ObservableCollection<TagTileViewModel> Tags { get; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var names = await _session.Tags.ListNamesAsync(ct).ConfigureAwait(true);
        var meta = (await _session.Tags.ListMetaAsync(ct).ConfigureAwait(true))
            .ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);

        Tags.Clear();
        foreach (var name in names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(_search) &&
                !name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            meta.TryGetValue(name, out var m);
            if (m?.IsHidden == true && !_session.Settings.ShowHiddenTaggedArts)
                continue;

            var count = await _session.Arts.QueryAsync(new ArtQuery
            {
                Tag = name,
                Page = 1,
                PageSize = 1,
                IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
            }, ct).ConfigureAwait(true);
            Tags.Add(new TagTileViewModel(name, count.TotalCount, m?.IsHidden == true, _accentFallback, m?.Color));
        }
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        _search = search ?? string.Empty;
        return LoadAsync(ct);
    }

    [RelayCommand]
    private Task OpenTagAsync(TagTileViewModel? tile) =>
        tile is null ? Task.CompletedTask : _openTag(tile.Name);
}

public sealed partial class TagArtsViewModel : ObservableObject, IShellContentViewModel
{
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;

    public TagArtsViewModel(
        IProfileSession session,
        ImageLoader images,
        string tag,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        Tag = tag;
        _openLightbox = openLightbox;
        Gallery = new ArtGalleryViewModel(session, images, q => ArtQueryMutator.WithTag(q, tag), tag);
    }

    public string Tag { get; }
    public ArtGalleryViewModel Gallery { get; }

    public Task LoadAsync(CancellationToken ct = default) => Gallery.LoadAsync(ct);
    public Task ApplySearchAsync(string search, CancellationToken ct = default) => Gallery.ApplySearchAsync(search);

    [RelayCommand]
    private void OpenLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }
}

public sealed partial class AllArtsViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;
    private ArtSort _sort = ArtSort.AddedAtDesc;
    private string? _tag;
    private long? _folderId;

    public AllArtsViewModel(
        IProfileSession session,
        ImageLoader images,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _session = session;
        _openLightbox = openLightbox;
        if (Enum.TryParse<ArtSort>(session.UiState.Sort, ignoreCase: true, out var parsed))
            _sort = parsed;
        else
            _sort = session.UiState.Sort switch
            {
                "game" => ArtSort.GameThenTitle,
                "title" => ArtSort.TitleAsc,
                _ => ArtSort.AddedAtDesc
            };
        _tag = session.UiState.TagFilter;
        _folderId = session.UiState.FolderId;
        Gallery = new ArtGalleryViewModel(session, images, BuildQuery, "Галерея");
        _ = LoadChipsAsync();
    }

    public ArtGalleryViewModel Gallery { get; }
    public ObservableCollection<ChipItem> SortChips { get; } = new();
    public ObservableCollection<ChipItem> TagChips { get; } = new();
    public ObservableCollection<ChipItem> FolderChips { get; } = new();

    public Task LoadAsync(CancellationToken ct = default) => Gallery.LoadAsync(ct);
    public Task ApplySearchAsync(string search, CancellationToken ct = default) => Gallery.ApplySearchAsync(search, ct);

    private ArtQuery BuildQuery(ArtQuery q) => new()
    {
        Page = q.Page,
        PageSize = q.PageSize,
        Search = q.Search,
        IncludeHiddenTagged = q.IncludeHiddenTagged,
        Sort = _sort,
        Tag = _tag,
        FolderId = _folderId
    };

    private async Task LoadChipsAsync()
    {
        SortChips.Clear();
        SortChips.Add(new ChipItem("По дате", "date", _sort == ArtSort.AddedAtDesc));
        SortChips.Add(new ChipItem("По игре", "game", _sort == ArtSort.GameThenTitle));

        FolderChips.Clear();
        foreach (var f in await _session.Folders.ListAsync().ConfigureAwait(true))
            FolderChips.Add(new ChipItem(f.Name, "folder:" + f.Id, _folderId == f.Id));

        TagChips.Clear();
        TagChips.Add(new ChipItem("Все", "all", string.IsNullOrEmpty(_tag)));
        foreach (var t in await _session.Tags.ListNamesAsync().ConfigureAwait(true))
            TagChips.Add(new ChipItem(t, "tag:" + t, string.Equals(_tag, t, StringComparison.OrdinalIgnoreCase)));
    }

    [RelayCommand]
    private async Task SelectChipAsync(ChipItem? chip)
    {
        if (chip is null) return;
        if (chip.Key is "date")
        {
            _sort = ArtSort.AddedAtDesc;
            _session.UiState.Sort = "date";
        }
        else if (chip.Key is "game")
        {
            _sort = ArtSort.GameThenTitle;
            _session.UiState.Sort = "game";
        }
        else if (chip.Key is "all")
        {
            _tag = null;
            _session.UiState.TagFilter = null;
        }
        else if (chip.Key.StartsWith("tag:", StringComparison.Ordinal))
        {
            _tag = chip.Key["tag:".Length..];
            _session.UiState.TagFilter = _tag;
        }
        else if (chip.Key.StartsWith("folder:", StringComparison.Ordinal) &&
                 long.TryParse(chip.Key["folder:".Length..], out var fid))
        {
            _folderId = _folderId == fid ? null : fid;
            _session.UiState.FolderId = _folderId;
        }

        await LoadChipsAsync().ConfigureAwait(true);
        await Gallery.LoadAsync().ConfigureAwait(true);
        await _session.SaveUiStateAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void OpenLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }
}

public sealed partial class ChipItem : ObservableObject
{
    public ChipItem(string label, string key, bool isOn)
    {
        Label = label;
        Key = key;
        IsOn = isOn;
    }

    public string Label { get; }
    public string Key { get; }
    [ObservableProperty] private bool _isOn;
}

public sealed partial class FavoritesViewModel : ObservableObject, IShellContentViewModel
{
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;

    public FavoritesViewModel(
        IProfileSession session,
        ImageLoader images,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _openLightbox = openLightbox;
        Gallery = new ArtGalleryViewModel(session, images, ArtQueryMutator.WithFavorites, "❤ Избранное");
    }

    public ArtGalleryViewModel Gallery { get; }

    public Task LoadAsync(CancellationToken ct = default) => Gallery.LoadAsync();
    public Task ApplySearchAsync(string search, CancellationToken ct = default) => Gallery.ApplySearchAsync(search);

    [RelayCommand]
    private void OpenLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }
}
