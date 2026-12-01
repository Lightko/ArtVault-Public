namespace ArtVault.Presentation.ViewModels;

using System.Collections.ObjectModel;
using System.Windows.Media;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Query;
using ArtVault.Presentation.Helpers;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

public sealed partial class GamesGridViewModel : ObservableObject, IShellContentViewModel
{
    private readonly IProfileSession _session;
    private readonly Brush _accentFallback;
    private readonly Func<string, Task> _openGame;

    public GamesGridViewModel(IProfileSession session, Brush accentFallback, Func<string, Task> openGame)
    {
        _session = session;
        _accentFallback = accentFallback;
        _openGame = openGame;
    }

    public ObservableCollection<GameTileViewModel> Games { get; } = new();

    public async Task LoadAsync(CancellationToken ct = default)
    {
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
            Games.Add(new GameTileViewModel(game, arts.TotalCount, charCount, _accentFallback));
        }
    }

    public Task ApplySearchAsync(string search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search))
            return LoadAsync(ct);

        var q = search.Trim();
        var filtered = Games.Where(g =>
            g.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            g.Id.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Games.Clear();
        foreach (var g in filtered)
            Games.Add(g);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenGameAsync(GameTileViewModel? tile) =>
        tile is null ? Task.CompletedTask : _openGame(tile.Id);
}
