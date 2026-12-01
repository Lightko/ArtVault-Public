namespace ArtVault.Presentation.Helpers;

using ArtVault.Domain.Query;

public static class ArtQueryMutator
{
    public static ArtQuery Copy(ArtQuery source) => new()
    {
        Page = source.Page,
        PageSize = source.PageSize,
        Search = source.Search,
        GameId = source.GameId,
        CharacterId = source.CharacterId,
        FolderId = source.FolderId,
        Tag = source.Tag,
        FavoriteOnly = source.FavoriteOnly,
        IncludeHiddenTagged = source.IncludeHiddenTagged,
        Sort = source.Sort
    };

    public static ArtQuery WithGame(ArtQuery source, string gameId)
    {
        var q = Copy(source);
        return new ArtQuery
        {
            Page = q.Page,
            PageSize = q.PageSize,
            Search = q.Search,
            GameId = gameId,
            CharacterId = q.CharacterId,
            FolderId = q.FolderId,
            Tag = q.Tag,
            FavoriteOnly = q.FavoriteOnly,
            IncludeHiddenTagged = q.IncludeHiddenTagged,
            Sort = q.Sort
        };
    }

    public static ArtQuery WithCharacter(ArtQuery source, long characterId) => new()
    {
        Page = source.Page,
        PageSize = source.PageSize,
        Search = source.Search,
        GameId = source.GameId,
        CharacterId = characterId,
        FolderId = source.FolderId,
        Tag = source.Tag,
        FavoriteOnly = source.FavoriteOnly,
        IncludeHiddenTagged = source.IncludeHiddenTagged,
        Sort = source.Sort
    };

    public static ArtQuery WithFolder(ArtQuery source, long folderId) => new()
    {
        Page = source.Page,
        PageSize = source.PageSize,
        Search = source.Search,
        GameId = source.GameId,
        CharacterId = source.CharacterId,
        FolderId = folderId,
        Tag = source.Tag,
        FavoriteOnly = source.FavoriteOnly,
        IncludeHiddenTagged = source.IncludeHiddenTagged,
        Sort = source.Sort
    };

    public static ArtQuery WithTag(ArtQuery source, string tag) => new()
    {
        Page = source.Page,
        PageSize = source.PageSize,
        Search = source.Search,
        GameId = source.GameId,
        CharacterId = source.CharacterId,
        FolderId = source.FolderId,
        Tag = tag,
        FavoriteOnly = source.FavoriteOnly,
        IncludeHiddenTagged = source.IncludeHiddenTagged,
        Sort = source.Sort
    };

    public static ArtQuery WithFavorites(ArtQuery source) => new()
    {
        Page = source.Page,
        PageSize = source.PageSize,
        Search = source.Search,
        GameId = source.GameId,
        CharacterId = source.CharacterId,
        FolderId = source.FolderId,
        Tag = source.Tag,
        FavoriteOnly = true,
        IncludeHiddenTagged = source.IncludeHiddenTagged,
        Sort = source.Sort
    };
}
