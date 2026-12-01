namespace ArtVault.Domain.Query;

public enum ArtSort
{
    AddedAtDesc = 0,
    AddedAtAsc = 1,
    TitleAsc = 2,
    TitleDesc = 3,
    GameThenTitle = 4,
    IdDesc = 5
}

public sealed class ArtQuery
{
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 60;
    public long? BeforeId { get; init; }
    public bool IncludeTotalCount { get; init; } = true;
    public string? Search { get; init; }
    public string? GameId { get; init; }
    public long? CharacterId { get; init; }
    public long? FolderId { get; init; }
    public string? Tag { get; init; }
    public bool? FavoriteOnly { get; init; }
    public bool IncludeHiddenTagged { get; init; }
    public bool TrashedOnly { get; init; }
    public ArtSort Sort { get; init; } = ArtSort.AddedAtDesc;
}
