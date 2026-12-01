namespace ArtVault.Host;

using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Imaging;
using ArtVault.LegacyApiCompatibility;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

public static class ClassicApiEndpoints
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never
    };

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/config", (ActiveProfileContext active, ActiveProfileSessionAdapter profile) =>
        {
            var settings = ArtVault.Application.Settings.GlobalAppSettingsStore.LoadOrCreate(
                ArtVault.Domain.AppKind.ArtVault);
            return Results.Json(new
            {
                tokenRequired = false,
                profileId = profile.ProfileId,
                generation = profile.Generation,
                theme = ActiveProfileContext.ThemeHintFor(profile.ProfileId),
                displayName = ArtVault.Domain.ProfileIds.DisplayName(profile.ProfileId),
                exportPrefix = ActiveProfileContext.ExportFilePrefixFor(profile.ProfileId),
                appKind = active.AppKind,
                switchEnabled = active.AllowedProfileIds.Count > 1,
                language = settings.Language,
                reducedMotion = settings.ReducedMotion,
                colorTheme = settings.ColorTheme,
                confirmDelete = settings.ConfirmDelete,
                confirmCrossProfileMove = settings.ConfirmCrossProfileMove,
                allowedProfiles = active.AllowedProfileIds.Select(id => new
                {
                    id,
                    label = ArtVault.Domain.ProfileIds.DisplayName(id)
                }).ToList()
            }, JsonOpts);
        });

        api.MapGet("/health", async (IProfileSession profile, CancellationToken ct) =>
        {
            var counts = await profile.Arts.GetCountsAsync(ct).ConfigureAwait(false);
            return Results.Json(new { ok = true, arts = counts.Arts }, JsonOpts);
        });

        api.MapGet("/games", async (IProfileSession profile, CancellationToken ct) =>
        {
            var games = await profile.Games.ListAsync(ct).ConfigureAwait(false);
            return Results.Json(games.Select(ClassicDtoMapper.ToGame).ToList(), JsonOpts);
        });

        api.MapGet("/chars", async (IProfileSession profile, CancellationToken ct) =>
        {
            var chars = await profile.Characters.ListAsync(null, ct).ConfigureAwait(false);
            return Results.Json(chars.Select(ClassicDtoMapper.ToChar).ToList(), JsonOpts);
        });

        api.MapGet("/cats", async (IProfileSession profile, CancellationToken ct) =>
        {
            var folders = await profile.Folders.ListAsync(ct).ConfigureAwait(false);
            return Results.Json(folders.Select(ClassicDtoMapper.ToCat).ToList(), JsonOpts);
        });

        api.MapGet("/arts", async (IProfileSession profile, CancellationToken ct) =>
        {
            var arts = await ClassicDtoMapper.LoadAllArtsAsync(profile, ct).ConfigureAwait(false);
            return Results.Json(arts, JsonOpts);
        });

        api.MapGet("/art-catalog", async (long? beforeId, IProfileSession profile, CancellationToken ct) =>
        {
            const int pageSize = 500;
            var batch = await profile.Arts.QueryAsync(new ArtQuery
            {
                BeforeId = beforeId,
                PageSize = pageSize,
                IncludeTotalCount = false,
                IncludeHiddenTagged = true,
                Sort = ArtSort.IdDesc
            }, ct).ConfigureAwait(false);
            return Results.Json(new
            {
                items = batch.Items.Select(art => ClassicDtoMapper.ToArt(art, profile)).ToArray(),
                next = batch.Items.Count == pageSize
                    ? batch.Items[^1].Id.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : null
            }, JsonOpts);
        });

        api.MapGet("/trash", async (int? page, IProfileSession profile, CancellationToken ct) =>
        {
            var batch = await profile.Arts.QueryAsync(new ArtQuery
            {
                Page = Math.Clamp(page ?? 1, 1, int.MaxValue / 60),
                TrashedOnly = true,
                IncludeHiddenTagged = true
            }, ct).ConfigureAwait(false);
            return Results.Json(new
            {
                items = batch.Items.Select(art => ClassicDtoMapper.ToArt(art, profile)).ToArray(),
                totalCount = batch.TotalCount,
                page = batch.Page,
                pageSize = batch.PageSize
            }, JsonOpts);
        });

        api.MapGet("/tagmeta", async (IProfileSession profile, CancellationToken ct) =>
        {
            var meta = await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false);
            return Results.Json(meta.Select(ClassicDtoMapper.ToTagMeta).ToList(), JsonOpts);
        });

        api.MapGet("/tags", async (IProfileSession profile, CancellationToken ct) =>
        {
            var names = await profile.Tags.ListNamesAsync(ct).ConfigureAwait(false);
            return Results.Json(names.ToList(), JsonOpts);
        });

        api.MapGet("/arts/{id:long}/thumb", async (long id, IProfileSession profile, CancellationToken ct) =>
            await ReadThumbnailAsync(id, profile, inTrash: false, ct).ConfigureAwait(false));

        api.MapGet("/trash/{id:long}/thumb", async (long id, IProfileSession profile, CancellationToken ct) =>
            await ReadThumbnailAsync(id, profile, inTrash: true, ct).ConfigureAwait(false));

        api.MapGet("/arts/{id:long}/cover-thumb", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            var art = await profile.Arts.GetAsync(id, ct).ConfigureAwait(false);
            if (art is null) return Results.NotFound();
            var cover = Path.Combine(profile.Paths.CoversDir, $"{id}.cover.webp");
            if (!File.Exists(cover))
                ClassicMediaPipeline.EnsureCover(profile.Paths, id, art.OriginalRelativePath);

            if (File.Exists(cover))
                return Results.File(cover, "image/webp", enableRangeProcessing: true);

            var thumb = Path.Combine(profile.Paths.ThumbnailsDir, $"{id}.webp");
            if (!File.Exists(thumb))
            {
                if (!string.IsNullOrWhiteSpace(art.OriginalRelativePath))
                    ClassicMediaPipeline.TryRebuildThumbAndCover(profile.Paths, id, art.OriginalRelativePath);
                if (File.Exists(cover))
                    return Results.File(cover, "image/webp", enableRangeProcessing: true);
            }

            if (File.Exists(thumb))
                return Results.File(thumb, "image/webp", enableRangeProcessing: true);

            // Last resort: stream original (still relative path; never persist absolute URLs).
            {
                if (art.OriginalRelativePath is null)
                    return Results.NotFound();
                var original = profile.Files.GetAbsolutePath(art.OriginalRelativePath);
                if (!File.Exists(original))
                    return Results.NotFound();
                return OriginalFile(original, art.MediaExt);
            }
        });

        api.MapGet("/arts/{id:long}/full", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            var art = await profile.Arts.GetAsync(id, ct).ConfigureAwait(false);
            if (art?.OriginalRelativePath is null)
                return Results.NotFound();
            var path = profile.Files.GetAbsolutePath(art.OriginalRelativePath);
            if (!File.Exists(path)) return Results.NotFound();
            return OriginalFile(path, art.MediaExt);
        });

        ClassicWriteEndpoints.MapWrites(api);
    }

    private static async Task<IResult> ReadThumbnailAsync(long id, IProfileSession profile, bool inTrash, CancellationToken ct)
    {
        var path = Path.Combine(profile.Paths.ThumbnailsDir, $"{id}.webp");
        if (!File.Exists(path) || !await profile.Arts.ContainsAsync(id, inTrash, ct).ConfigureAwait(false))
            return Results.NotFound();
        return Results.File(path, "image/webp", enableRangeProcessing: true);
    }

    private static IResult OriginalFile(string path, string extension) =>
        Results.File(path, MimeFromExt(ClassicMediaPipeline.OriginalExtensionForResponse(path, extension)), enableRangeProcessing: true);

    private static string MimeFromExt(string? ext) => (ext ?? "").TrimStart('.').ToLowerInvariant() switch
    {
        "gif" => "image/gif",
        "png" => "image/png",
        "jpg" or "jpeg" => "image/jpeg",
        "webp" => "image/webp",
        _ => "application/octet-stream"
    };
}
