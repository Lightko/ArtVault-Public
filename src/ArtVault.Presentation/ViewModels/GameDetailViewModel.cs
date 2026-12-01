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

public sealed partial class CharacterTileViewModel : ObservableObject
{
    private readonly ImageLoader _images;
    private readonly IProfileSession _session;

    public CharacterTileViewModel(Character character, int artCount, IProfileSession session, ImageLoader images)
    {
        Character = character;
        ArtCount = artCount;
        _session = session;
        _images = images;
        Name = character.Name;
        IsDefaultJoint = Character.IsDefaultJoint(character.Name);
        _ = LoadCoverAsync();
    }

    public Character Character { get; }
    public string Name { get; }
    public int ArtCount { get; }
    public bool IsDefaultJoint { get; }

    [ObservableProperty] private ImageSource? _cover;

    private async Task LoadCoverAsync()
    {
        if (Character.CoverArtId is not long coverId) return;
        var art = await _session.Arts.GetAsync(coverId, _session.SessionToken).ConfigureAwait(true);
        if (art?.OriginalRelativePath is null) return;
        var path = _session.Files.GetAbsolutePath(art.OriginalRelativePath);
        Cover = await _images.LoadThumbnailAsync(path, _session.SessionToken).ConfigureAwait(true);
    }
}

public sealed partial class GameDetailViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly ImageLoader _images;
    private readonly string _gameId;
    private readonly Func<long, Task> _openCharacter;
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;
    private string _search = string.Empty;

    public GameDetailViewModel(
        IProfileSession session,
        ImageLoader images,
        string gameId,
        Brush accentFallback,
        Func<long, Task> openCharacter,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _session = session;
        _images = images;
        _gameId = gameId;
        AccentFallback = accentFallback;
        _openCharacter = openCharacter;
        _openLightbox = openLightbox;
        Gallery = new ArtGalleryViewModel(session, images, q => ArtQueryMutator.WithGame(q, gameId), "Все арты игры");
        Gallery.GalleryLoaded += arts => { };
    }

    public Brush AccentFallback { get; }
    public ArtGalleryViewModel Gallery { get; }

    [ObservableProperty] private string _gameName = string.Empty;
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private Brush _accentBrush = Brushes.Gold;

    public ObservableCollection<CharacterTileViewModel> Characters { get; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var game = await _session.Games.GetAsync(_gameId, ct).ConfigureAwait(true);
        GameName = game?.Name ?? _gameId;
        AccentBrush = MediaColorHelper.ParseGameColor(game?.Color, AccentFallback);

        var allChars = await _session.Characters.ListAsync(_gameId, ct).ConfigureAwait(true);
        var filtered = FilterChars(allChars, _search).OrderBy(c => c.Sort).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        Characters.Clear();
        foreach (var ch in filtered)
        {
            var count = await _session.Arts.QueryAsync(new ArtQuery
            {
                GameId = _gameId,
                CharacterId = ch.Id,
                Page = 1,
                PageSize = 1,
                IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
            }, ct).ConfigureAwait(true);
            Characters.Add(new CharacterTileViewModel(ch, count.TotalCount, _session, _images));
        }

        Subtitle = $"{Characters.Count} персонаж{(Characters.Count % 10 is >= 2 and <= 4 ? "а" : Characters.Count % 10 == 1 && Characters.Count % 100 != 11 ? "" : "ей")}";
        await Gallery.ApplySearchAsync(_search, ct).ConfigureAwait(true);
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        _search = search ?? string.Empty;
        return LoadAsync(ct);
    }

    [RelayCommand]
    private Task OpenCharacterAsync(CharacterTileViewModel? tile) =>
        tile is null ? Task.CompletedTask : _openCharacter(tile.Character.Id);

    [RelayCommand]
    private void OpenGalleryLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, Gallery.CurrentArts());
    }

    private IEnumerable<Character> FilterChars(IReadOnlyList<Character> chars, string search)
    {
        if (string.IsNullOrWhiteSpace(search)) return chars;
        var q = search.Trim();
        return chars.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
    }
}
