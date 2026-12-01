namespace ArtVault.Presentation.ViewModels;

using System.Collections.ObjectModel;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Presentation.Helpers;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class FolderTileViewModel : ObservableObject
{
    public FolderTileViewModel(long id, string name, int artCount)
    {
        Id = id;
        Name = name;
        ArtCount = artCount;
    }

    public long Id { get; }
    public string Name { get; }
    public int ArtCount { get; }
}

public sealed partial class FoldersViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly Func<long, Task> _openFolder;
    private string _search = string.Empty;

    public FoldersViewModel(IProfileSession session, Func<long, Task> openFolder)
    {
        _session = session;
        _openFolder = openFolder;
    }

    public ObservableCollection<FolderTileViewModel> Folders { get; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var folders = await _session.Folders.ListAsync(ct).ConfigureAwait(true);
        Folders.Clear();
        foreach (var folder in folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(_search) &&
                !folder.Name.Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            var count = await _session.Arts.QueryAsync(new ArtQuery
            {
                FolderId = folder.Id,
                Page = 1,
                PageSize = 1,
                IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
            }, ct).ConfigureAwait(true);
            Folders.Add(new FolderTileViewModel(folder.Id, folder.Name, count.TotalCount));
        }
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        _search = search ?? string.Empty;
        return LoadAsync(ct);
    }

    [RelayCommand]
    private Task OpenFolderAsync(FolderTileViewModel? tile) =>
        tile is null ? Task.CompletedTask : _openFolder(tile.Id);
}

public sealed partial class FolderArtsViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly ImageLoader _images;
    private readonly long _folderId;
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;

    public FolderArtsViewModel(
        IProfileSession session,
        ImageLoader images,
        long folderId,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _session = session;
        _images = images;
        _folderId = folderId;
        _openLightbox = openLightbox;
        Gallery = new ArtGalleryViewModel(session, images, q => ArtQueryMutator.WithFolder(q, folderId), "Папка");
    }

    public ArtGalleryViewModel Gallery { get; }

    [ObservableProperty] private string _folderName = string.Empty;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var folder = await _session.Folders.GetAsync(_folderId).ConfigureAwait(true);
        FolderName = folder?.Name ?? "?";
        await Gallery.LoadAsync().ConfigureAwait(true);
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default) =>
        Gallery.ApplySearchAsync(search);

    [RelayCommand]
    private void OpenLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }
}
