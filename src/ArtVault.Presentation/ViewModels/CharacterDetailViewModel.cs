namespace ArtVault.Presentation.ViewModels;

using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Presentation.Helpers;
using ArtVault.Presentation.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class CharacterDetailViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly ImageLoader _images;
    private readonly long _characterId;
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;
    private string _search = string.Empty;

    public CharacterDetailViewModel(
        IProfileSession session,
        ImageLoader images,
        long characterId,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _session = session;
        _images = images;
        _characterId = characterId;
        _openLightbox = openLightbox;
        Gallery = new ArtGalleryViewModel(session, images, q => ArtQueryMutator.WithCharacter(q, characterId), "Галерея");
    }

    public ArtGalleryViewModel Gallery { get; }

    [ObservableProperty] private string _characterName = string.Empty;
    [ObservableProperty] private string _gameName = string.Empty;

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var ch = await _session.Characters.GetAsync(_characterId, ct).ConfigureAwait(true);
        CharacterName = ch?.Name ?? "?";
        if (ch?.GameId is string gid)
        {
            var game = await _session.Games.GetAsync(gid, ct).ConfigureAwait(true);
            GameName = game?.Name ?? gid;
        }

        await Gallery.ApplySearchAsync(_search, ct).ConfigureAwait(true);
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        _search = search ?? string.Empty;
        return Gallery.ApplySearchAsync(_search, ct);
    }

    [RelayCommand]
    private void OpenLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }
}
