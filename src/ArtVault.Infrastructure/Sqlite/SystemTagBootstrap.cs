namespace ArtVault.Infrastructure.Sqlite;

using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Domain.Entities;

/// <summary>Ensures each profile has exactly one row per known system tag key.</summary>
public static class SystemTagBootstrap
{
    public static async Task EnsureAsync(ITagRepository tags, CancellationToken ct = default)
    {
        var metas = await tags.ListMetaAsync(ct).ConfigureAwait(false);
        if (metas.Any(m => SystemTags.IsSpoilerKey(m.SystemKey)))
            return;

        await tags.UpsertMetaAsync(new TagMeta
        {
            Name = SystemTags.SpoilerDisplayName,
            Color = null,
            IsHidden = false,
            SystemKey = SystemTags.SpoilerKey
        }, ct).ConfigureAwait(false);
    }
}
