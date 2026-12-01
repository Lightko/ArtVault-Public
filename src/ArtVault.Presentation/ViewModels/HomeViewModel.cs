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

public sealed partial class GameTileViewModel : ObservableObject
{
    public GameTileViewModel(Game game, int artCount, int characterCount, Brush accentFallback)
    {
        Id = game.Id;
        Name = game.Name;
        ArtCount = artCount;
        CharacterCount = characterCount;
        AccentBrush = MediaColorHelper.ParseGameColor(game.Color, accentFallback);
    }

    public string Id { get; }
    public string Name { get; }
    public int ArtCount { get; }
    public int CharacterCount { get; }
    public Brush AccentBrush { get; }
}

public sealed partial class HomeViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly ImageLoader _images;
    private readonly Func<string, Task> _openGame;
    private readonly Func<Task> _openAllArts;
    private readonly Func<Task> _openFavorites;
    private readonly Action<ArtTileViewModel, IReadOnlyList<Art>> _openLightbox;

    public HomeViewModel(
        IProfileSession session,
        ImageLoader images,
        Brush accentFallback,
        Func<string, Task> openGame,
        Func<Task> openAllArts,
        Func<Task> openFavorites,
        Action<ArtTileViewModel, IReadOnlyList<Art>> openLightbox)
    {
        _session = session;
        _images = images;
        AccentFallback = accentFallback;
        _openGame = openGame;
        _openAllArts = openAllArts;
        _openFavorites = openFavorites;
        _openLightbox = openLightbox;
    }

    public Brush AccentFallback { get; }

    [ObservableProperty] private int _artCount;
    [ObservableProperty] private int _characterCount;
    [ObservableProperty] private int _gameCount;
    [ObservableProperty] private int _favoriteCount;

    public ObservableCollection<GameTileViewModel> Games { get; } = new();
    public ObservableCollection<ArtTileViewModel> RecentArts { get; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
        var counts = await _session.Arts.GetCountsAsync(ct).ConfigureAwait(true);
        ArtCount = counts.Arts;
        CharacterCount = counts.Characters;
        GameCount = counts.Games;
        FavoriteCount = counts.Favorites;

        var games = await _session.Games.ListAsync(ct).ConfigureAwait(true);
        var chars = await _session.Characters.ListAsync(null, ct).ConfigureAwait(true);
        var charCounts = chars
            .Where(c => !string.IsNullOrWhiteSpace(c.GameId))
            .GroupBy(c => c.GameId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        Games.Clear();
        foreach (var game in games.OrderBy(g => g.Sort).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            var arts = await _session.Arts.QueryAsync(new ArtQuery
            {
                GameId = game.Id,
                Page = 1,
                PageSize = 1,
                IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
            }, ct).ConfigureAwait(true);
            charCounts.TryGetValue(game.Id, out var charCount);
            Games.Add(new GameTileViewModel(game, arts.TotalCount, charCount, AccentFallback));
        }

        var recent = await _session.Arts.QueryAsync(new ArtQuery
        {
            Page = 1,
            PageSize = 12,
            IncludeHiddenTagged = _session.Settings.ShowHiddenTaggedArts
        }, ct).ConfigureAwait(true);

        RecentArts.Clear();
        foreach (var art in recent.Items)
            RecentArts.Add(new ArtTileViewModel(art, _session, _images));
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default) => Task.CompletedTask;

    [RelayCommand]
    private Task OpenGameAsync(GameTileViewModel? tile) =>
        tile is null ? Task.CompletedTask : _openGame(tile.Id);

    [RelayCommand]
    private Task OpenAllArtsAsync() => _openAllArts();

    [RelayCommand]
    private Task OpenFavoritesAsync() => _openFavorites();

    [RelayCommand]
    private void OpenRecentLightbox(ArtTileViewModel? tile)
    {
        if (tile is null) return;
        _openLightbox(tile, RecentArts.Select(r => r.Art).ToList());
    }
}
