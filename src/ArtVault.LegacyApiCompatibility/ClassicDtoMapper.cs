namespace ArtVault.LegacyApiCompatibility;

using ArtVault.Application.Abstractions;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;

/// <summary>Maps domain entities to Classic Express JSON shapes expected by public/js.</summary>
public static class ClassicDtoMapper
{
    public static object ToGame(Game g) => new
    {
        id = g.Id,
        name = g.Name,
        color = g.Color,
        sort = g.Sort
    };

    public static object ToChar(Character c) => new
    {
        id = c.Id,
        gameId = c.GameId,
        name = c.Name,
        coverId = c.CoverArtId,
        sort = c.Sort
    };

    public static object ToCat(Folder f) => new
    {
        id = f.Id,
        name = f.Name
    };

    public static object ToTagMeta(TagMeta t) => new
    {
        name = t.Name,
        color = t.Color,
        hidden = t.IsHidden,
        systemKey = t.SystemKey
    };

    public static object ToArt(Art a, IProfileSession session)
    {
        var hasThumb = File.Exists(Path.Combine(session.Paths.ThumbnailsDir, $"{a.Id}.webp"));
        var hasFull = !string.IsNullOrWhiteSpace(a.OriginalRelativePath) &&
                      File.Exists(session.Files.GetAbsolutePath(a.OriginalRelativePath));
        return new
        {
            id = a.Id,
            title = a.Title,
            gameId = a.GameId,
            charId = a.CharacterId,
            cats = a.FolderIds.ToArray(),
            tags = a.Tags.ToArray(),
            addedAt = a.AddedAtUnixMs,
            deletedAt = a.DeletedAtUnixMs,
            purgePending = a.PurgePending,
            fav = a.IsFavorite,
            aspect = a.Aspect,
            mediaExt = a.MediaExt,
            animated = a.IsAnimated,
            hasThumb,
            hasFull
        };
    }

    /// <summary>
    /// Loads every art matching <paramref name="filter"/> by paging past the repository's page-size clamp.
    /// Use for cascade delete / rebuild paths that must not silently truncate at 500.
    /// </summary>
    public static async Task<IReadOnlyList<Art>> LoadAllArtEntitiesAsync(
        IProfileSession session,
        ArtQuery? filter = null,
        CancellationToken ct = default)
    {
        const int pageSize = 500;
        var page = 1;
        var list = new List<Art>();
        while (true)
        {
            var batch = await session.Arts.QueryAsync(new ArtQuery
            {
                Page = page,
                PageSize = pageSize,
                Search = filter?.Search,
                GameId = filter?.GameId,
                CharacterId = filter?.CharacterId,
                FolderId = filter?.FolderId,
                Tag = filter?.Tag,
                FavoriteOnly = filter?.FavoriteOnly,
                IncludeHiddenTagged = filter?.IncludeHiddenTagged ?? true,
                TrashedOnly = filter?.TrashedOnly ?? false,
                Sort = filter?.Sort ?? ArtSort.AddedAtDesc
            }, ct).ConfigureAwait(false);

            list.AddRange(batch.Items);
            if (batch.Items.Count < pageSize || list.Count >= batch.TotalCount)
                break;
            page++;
        }

        return list;
    }

    public static async Task<IReadOnlyList<object>> LoadAllArtsAsync(IProfileSession session, CancellationToken ct)
    {
        var entities = await LoadAllArtEntitiesAsync(session, new ArtQuery
        {
            IncludeHiddenTagged = true,
            Sort = ArtSort.AddedAtDesc
        }, ct).ConfigureAwait(false);

        var list = new List<object>(entities.Count);
        foreach (var art in entities)
            list.Add(ToArt(art, session));
        return list;
    }
}
