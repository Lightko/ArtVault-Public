namespace ArtVault.Host;

using System.Net;
using System.Text.Json;
using ArtVault.Application.Abstractions;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Profiles;
using ArtVault.LegacyApiCompatibility;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

public static class ClassicWriteEndpoints
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = null,
        PropertyNameCaseInsensitive = true
    };

    public static void MapWrites(RouteGroupBuilder api)
    {
        // ── Games ──
        api.MapPut("/games/{id}", async (string id, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            if (!TryGetString(body, "name", out var name) || string.IsNullOrWhiteSpace(name))
                return Results.Json(new { error = "name required" }, statusCode: 400);
            var color = TryGetString(body, "color", out var c) && !string.IsNullOrWhiteSpace(c) ? c! : "var(--accent)";
            var sort = TryGetInt(body, "sort") ?? 999;
            await profile.Games.UpsertAsync(new Game { Id = id, Name = name!, Color = color, Sort = sort }, ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapPatch("/games/{id}", async (string id, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
                var body = doc.RootElement;
                var newId = TryGetString(body, "newId", out var nid) && !string.IsNullOrWhiteSpace(nid) ? nid! : id;
                var name = TryGetString(body, "name", out var n) ? n : null;
                var color = TryGetString(body, "color", out var col) ? col : null;
                var sort = TryGetInt(body, "sort");
                if (string.IsNullOrWhiteSpace(newId) || (name is null && sort is null && color is null && string.Equals(newId, id, StringComparison.Ordinal)))
                {
                    // Express requires id+name typically when renaming; allow meta-only updates via UpdateIdAsync
                }

                if (string.IsNullOrWhiteSpace(name) && !string.Equals(newId, id, StringComparison.OrdinalIgnoreCase))
                    return Results.Json(new { error = "id and name required" }, statusCode: 400);

                var next = await profile.Games.UpdateIdAsync(id, newId, name, color, sort, ct).ConfigureAwait(false);
                return Results.Json(new { id = next });
            }
            catch (InvalidOperationException ex)
            {
                var code = ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase) ? 404 : 400;
                return Results.Json(new { error = ex.Message }, statusCode: code);
            }
        });

        api.MapDelete("/games/{id}", async (string id, IProfileSession profile, CancellationToken ct) =>
        {
            await DeleteGameCascadeAsync(profile, id, ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        // ── Chars ──
        api.MapPost("/chars", async (HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            var character = new Character
            {
                GameId = TryGetString(body, "gameId", out var g) ? g : null,
                Name = TryGetString(body, "name", out var n) && !string.IsNullOrWhiteSpace(n) ? n! : "Без имени",
                CoverArtId = TryGetLong(body, "coverId"),
                Sort = TryGetInt(body, "sort") ?? 999
            };
            var id = await profile.Characters.InsertAsync(character, ct).ConfigureAwait(false);
            return Results.Json(new { id });
        });

        api.MapPatch("/chars/{id:long}", async (long id, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                var existing = await profile.Characters.GetAsync(id, ct).ConfigureAwait(false);
                if (existing is null)
                    return Results.Json(new { error = "not found" }, statusCode: 404);

                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
                var body = doc.RootElement;
                var updated = new Character
                {
                    Id = id,
                    GameId = body.TryGetProperty("gameId", out _) ? (TryGetString(body, "gameId", out var g) ? g : null) : existing.GameId,
                    Name = TryGetString(body, "name", out var n) && n is not null ? n : existing.Name,
                    CoverArtId = body.TryGetProperty("coverId", out var cov)
                        ? (cov.ValueKind == JsonValueKind.Null ? null : cov.GetInt64())
                        : existing.CoverArtId,
                    Sort = TryGetInt(body, "sort") ?? existing.Sort
                };
                await profile.Characters.UpdateAsync(updated, ct).ConfigureAwait(false);
                return Results.Json(new { id });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        api.MapDelete("/chars/{id:long}", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                await DeleteCharCascadeAsync(profile, id, ct).ConfigureAwait(false);
                return Results.Json(new { ok = true });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        // ── Cats ──
        api.MapPost("/cats", async (HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
                var name = TryGetString(doc.RootElement, "name", out var n) ? n?.Trim() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name))
                    return Results.Json(new { error = "Название категории не может быть пустым." }, statusCode: 400);
                var id = await profile.Folders.InsertAsync(name, ct).ConfigureAwait(false);
                return Results.Json(new { id });
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return Results.Json(new { error = "Категория с таким названием уже существует." }, statusCode: 409);
            }
        });

        api.MapPatch("/cats/{id:long}", async (long id, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
                var name = TryGetString(doc.RootElement, "name", out var n) ? n?.Trim() ?? "" : "";
                if (string.IsNullOrWhiteSpace(name))
                    return Results.Json(new { error = "Название категории не может быть пустым." }, statusCode: 400);
                if (await profile.Folders.GetAsync(id, ct).ConfigureAwait(false) is null)
                    return Results.Json(new { error = "Категория не найдена." }, statusCode: 404);
                await profile.Folders.UpdateAsync(id, name, ct).ConfigureAwait(false);
                return Results.Json(new { id });
            }
            catch (Microsoft.Data.Sqlite.SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return Results.Json(new { error = "Категория с таким названием уже существует." }, statusCode: 409);
            }
        });

        api.MapDelete("/cats/{id:long}", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                if (await profile.Folders.GetAsync(id, ct).ConfigureAwait(false) is null)
                    return Results.Json(new { error = "Категория не найдена." }, statusCode: 404);
                // Junction rows cleared in repository; Express stripped cats JSON — equivalent for native.
                await profile.Folders.DeleteAsync(id, ct).ConfigureAwait(false);
                return Results.Json(new { ok = true });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        // ── Cross-profile art transfer (Classic / 16+ / 18+) ──
        api.MapPost("/arts/migrate/preview", async (
            HttpRequest req,
            IProfileSession profile,
            ActiveProfileContext active,
            CancellationToken ct) =>
        {
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            var ids = ReadLongArray(body, "ids");
            var targetProfileId = TryGetString(body, "targetProfileId", out var target) ? target : null;

            if (string.IsNullOrWhiteSpace(targetProfileId) ||
                !ProfileIds.ArtVaultProfiles.Contains(targetProfileId, StringComparer.Ordinal) ||
                !active.IsAllowed(targetProfileId) ||
                string.Equals(targetProfileId, profile.ProfileId, StringComparison.Ordinal))
                return Results.Json(new { error = "Недоступный целевой раздел." }, statusCode: 400);
            if (active.DataRoots is null)
                return Results.Json(new { error = "Перенос между разделами недоступен в этом режиме запуска." }, statusCode: 503);

            try
            {
                var preview = await CrossProfileArtMigrator.PreviewAsync(
                    profile, active.DataRoots, targetProfileId, ids, ct).ConfigureAwait(false);
                return Results.Json(new
                {
                    sourceProfileId = preview.SourceProfileId,
                    targetProfileId = preview.TargetProfileId,
                    newIds = preview.NewIds,
                    duplicates = preview.Duplicates.Select(d => new
                    {
                        sourceId = d.SourceId,
                        targetId = d.TargetId,
                        title = d.Title,
                        contentSha256 = d.ContentSha256
                    }).ToArray()
                });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        api.MapPost("/arts/migrate", async (
            HttpRequest req,
            IProfileSession profile,
            ActiveProfileContext active,
            CancellationToken ct) =>
        {
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            var ids = ReadLongArray(body, "ids");
            var targetProfileId = TryGetString(body, "targetProfileId", out var target) ? target : null;
            // Default is copy (move=false). Omitted/missing property must never delete the source.
            var move = body.TryGetProperty("move", out _) && TryGetBool(body, "move");
            var duplicateActions = ReadDuplicateActions(body);

            if (string.IsNullOrWhiteSpace(targetProfileId) ||
                !ProfileIds.ArtVaultProfiles.Contains(targetProfileId, StringComparer.Ordinal) ||
                !active.IsAllowed(targetProfileId) ||
                string.Equals(targetProfileId, profile.ProfileId, StringComparison.Ordinal))
                return Results.Json(new { error = "Недоступный целевой раздел." }, statusCode: 400);
            if (active.DataRoots is null)
                return Results.Json(new { error = "Перенос между разделами недоступен в этом режиме запуска." }, statusCode: 503);

            try
            {
                var result = await CrossProfileArtMigrator.TransferAsync(
                    profile,
                    active.DataRoots,
                    targetProfileId,
                    ids,
                    move,
                    duplicateActions,
                    ct).ConfigureAwait(false);
                return Results.Json(new
                {
                    transferred = result.Transferred,
                    replaced = result.Replaced,
                    skipped = result.Skipped,
                    deletedFromSource = result.DeletedFromSource,
                    failed = result.Failed,
                    moved = result.Moved,
                    sourceProfileId = result.SourceProfileId,
                    targetProfileId = result.TargetProfileId,
                    errors = result.Errors
                });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        // ── Arts ──
        api.MapPost("/arts", async (HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            long? createdId = null;
            try
            {
                if (!req.HasFormContentType)
                    return Results.Json(new { error = "multipart expected" }, statusCode: 400);

                var form = await req.ReadFormAsync(ct).ConfigureAwait(false);
                var metaJson = form["meta"].ToString();
                if (string.IsNullOrWhiteSpace(metaJson)) metaJson = "{}";
                using var metaDoc = JsonDocument.Parse(metaJson);
                var meta = metaDoc.RootElement;

                var art = ArtFromMeta(meta);
                createdId = await profile.Arts.InsertAsync(art, ct).ConfigureAwait(false);
                var id = createdId.Value;
                var aspect = art.Aspect;

                var file = form.Files.GetFile("image");
                ClassicMediaPipeline.SaveResult? saved = null;
                if (file is not null && file.Length > 0)
                {
                    await using var stream = file.OpenReadStream();
                    using var ms = new MemoryStream();
                    await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
                    saved = await ClassicMediaPipeline.SaveArtImagesAsync(profile.Paths, id, ms.ToArray(), ct).ConfigureAwait(false);
                }
                else if (TryGetString(meta, "dataUrl", out var dataUrl) && !string.IsNullOrWhiteSpace(dataUrl))
                {
                    saved = await ClassicMediaPipeline.SaveFromDataUrlAsync(profile.Paths, id, dataUrl!, ct).ConfigureAwait(false);
                }

                if (saved is not null)
                {
                    aspect = saved.Aspect;
                    var stored = await profile.Arts.GetAsync(id, ct).ConfigureAwait(false)
                                 ?? throw new InvalidOperationException("art missing after insert");
                    stored.Aspect = saved.Aspect;
                    stored.MediaExt = saved.MediaExt;
                    stored.Width = saved.Width;
                    stored.Height = saved.Height;
                    stored.OriginalRelativePath = saved.OriginalRelativePath;
                    stored.ContentSha256 = saved.ContentSha256;
                    stored.UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    await profile.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);
                }

                return Results.Json(new { id, aspect });
            }
            catch (Exception ex)
            {
                if (createdId is long orphan)
                {
                    try
                    {
                        var a = await profile.Arts.GetAsync(orphan, CancellationToken.None).ConfigureAwait(false);
                        ClassicMediaPipeline.DeleteArtMedia(profile, orphan, a?.OriginalRelativePath);
                        await profile.Arts.DeleteAsync(orphan, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { /* ignore rollback errors */ }
                }

                return Results.Json(new { error = ex.Message }, statusCode: 500);
            }
        });

        api.MapPatch("/arts/{id:long}", async (long id, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            var existing = await profile.Arts.GetAsync(id, ct).ConfigureAwait(false);
            if (existing is null)
                return Results.Json(new { error = "not found" }, statusCode: 404);

            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            ApplyArtPatch(existing, doc.RootElement);
            existing.UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await profile.Arts.UpdateAsync(existing, ct).ConfigureAwait(false);
            var refreshed = await profile.Arts.GetAsync(id, ct).ConfigureAwait(false) ?? existing;
            return Results.Json(ClassicDtoMapper.ToArt(refreshed, profile));
        });

        api.MapDelete("/arts/{id:long}", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            await profile.Arts.MoveToTrashAsync(id, ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapDelete("/arts", async (IProfileSession profile, CancellationToken ct) =>
        {
            await profile.Arts.MoveAllToTrashAsync(ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapPost("/trash/{id:long}/restore", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            if (!await profile.Arts.RestoreAsync(id, ct).ConfigureAwait(false))
                return Results.NotFound();
            return Results.Json(new { ok = true });
        });

        api.MapDelete("/trash/{id:long}", async (long id, IProfileSession profile, CancellationToken ct) =>
        {
            var art = await profile.Arts.MarkPurgePendingAsync(id, ct).ConfigureAwait(false);
            if (art is null) return Results.NotFound();
            try
            {
                ClassicMediaPipeline.PurgeArtMedia(profile, id, art.OriginalRelativePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Results.Json(new { error = "media_delete_pending" }, statusCode: 423);
            }
            await profile.Arts.CompletePurgeAsync(id, CancellationToken.None).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapPost("/arts/rebuild-thumbnails", async (IProfileSession profile, CancellationToken ct) =>
        {
            var all = await ClassicDtoMapper.LoadAllArtEntitiesAsync(profile, new ArtQuery
            {
                IncludeHiddenTagged = true
            }, ct).ConfigureAwait(false);
            var rebuilt = 0;
            foreach (var a in all)
            {
                if (ClassicMediaPipeline.TryRebuildThumbAndCover(profile.Paths, a.Id, a.OriginalRelativePath))
                    rebuilt++;
            }

            return Results.Json(new { total = all.Count, rebuilt });
        });

        // ── Tags ──
        api.MapPut("/tagmeta/{name}", async (string name, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            name = Uri.UnescapeDataString(name);
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            var existing = (await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing?.IsSystem == true &&
                body.TryGetProperty("name", out var renameEl) &&
                renameEl.ValueKind == JsonValueKind.String &&
                !string.Equals(renameEl.GetString(), name, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Json(new { error = "Системный тег нельзя переименовать." }, statusCode: 400);
            }
            var color = body.TryGetProperty("color", out var c)
                ? (c.ValueKind == JsonValueKind.Null ? null : c.GetString())
                : existing?.Color;
            var hidden = body.TryGetProperty("hidden", out var h)
                ? h.ValueKind == JsonValueKind.True || (h.ValueKind == JsonValueKind.Number && h.GetInt32() != 0)
                : existing?.IsHidden ?? false;
            await profile.Tags.UpsertMetaAsync(new TagMeta
            {
                Name = name,
                Color = color,
                IsHidden = hidden,
                SystemKey = existing?.SystemKey
            }, ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapDelete("/tagmeta/{name}", async (string name, IProfileSession profile, CancellationToken ct) =>
        {
            name = Uri.UnescapeDataString(name);
            var existing = (await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false))
                .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing?.IsSystem == true)
                return Results.Json(new { error = "Системный тег нельзя удалить." }, statusCode: 400);
            await profile.Tags.DeleteMetaAsync(name, ct).ConfigureAwait(false);
            return Results.Json(new { ok = true });
        });

        api.MapPut("/tags/{name}", async (string name, HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            name = Uri.UnescapeDataString(name);
            await profile.Tags.EnsureTagAsync(name, ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
            var body = doc.RootElement;
            if (body.TryGetProperty("color", out _) || body.TryGetProperty("hidden", out _))
            {
                var existing = (await profile.Tags.ListMetaAsync(ct).ConfigureAwait(false))
                    .FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                var color = body.TryGetProperty("color", out var c) ? c.GetString() : existing?.Color;
                var hidden = body.TryGetProperty("hidden", out var h)
                    ? h.ValueKind == JsonValueKind.True
                    : existing?.IsHidden ?? false;
                await profile.Tags.UpsertMetaAsync(new TagMeta
                {
                    Name = name,
                    Color = color,
                    IsHidden = hidden,
                    SystemKey = existing?.SystemKey
                }, ct).ConfigureAwait(false);
            }

            return Results.Json(new { ok = true });
        });

        api.MapDelete("/tags/{name}", async (string name, IProfileSession profile, CancellationToken ct) =>
        {
            name = Uri.UnescapeDataString(name);
            try
            {
                await profile.Tags.DeleteAsync(name, ct).ConfigureAwait(false);
                return Results.Json(new { ok = true });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: 400);
            }
        });

        // ── Export / Import / Proxy ──
        // Full backup is desktop .artvault package (bridge). HTTP export no longer emits base64 JSON.
        api.MapGet("/export", () => Results.Json(new
        {
            error = "deprecated",
            message = "Полный экспорт выполняется через desktop package (.artvault). HTTP base64 JSON отключён."
        }, statusCode: StatusCodes.Status410Gone));

        api.MapPost("/import", async (HttpRequest req, IProfileSession profile, CancellationToken ct) =>
        {
            try
            {
                // Legacy artvault-full-v2 JSON only — hard size cap (no multi-GB body).
                if (req.ContentLength is long len && len > ArtVault.Infrastructure.Package.ArtVaultPackageFormat.LegacyJsonHttpMaxBytes)
                {
                    return Results.Json(new
                    {
                        error = "legacy import too large",
                        maxBytes = ArtVault.Infrastructure.Package.ArtVaultPackageFormat.LegacyJsonHttpMaxBytes,
                        message = "Legacy JSON import ограничен 32 MB. Используйте .artvault package через desktop import."
                    }, statusCode: 413);
                }

                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: ct).ConfigureAwait(false);
                var root = doc.RootElement;
                if (!root.TryGetProperty("arts", out _) || !root.TryGetProperty("games", out _))
                    return Results.Json(new { error = "invalid format" }, statusCode: 400);

                // Reject if payload looks like it embeds data-URLs and is oversized after parse
                var rawEstimate = req.ContentLength ?? 0;
                if (rawEstimate <= 0)
                {
                    // Best-effort: if first art has huge data string, refuse
                    if (root.TryGetProperty("arts", out var artsProbe) &&
                        artsProbe.ValueKind == JsonValueKind.Array &&
                        artsProbe.GetArrayLength() > 0)
                    {
                        var first = artsProbe[0];
                        if (first.TryGetProperty("data", out var dataEl) &&
                            dataEl.ValueKind == JsonValueKind.String &&
                            (dataEl.GetString()?.Length ?? 0) > 2_000_000)
                        {
                            return Results.Json(new
                            {
                                error = "legacy base64 import unsupported at scale",
                                message = "Импортируйте .artvault package через desktop."
                            }, statusCode: 413);
                        }
                    }
                }

                if (root.TryGetProperty("profileId", out var srcPidEl) &&
                    srcPidEl.ValueKind == JsonValueKind.String &&
                    srcPidEl.GetString() is { Length: > 0 } srcPid &&
                    !string.Equals(srcPid, profile.ProfileId, StringComparison.Ordinal))
                {
                    var force =
                        string.Equals(req.Query["forceProfile"], "1", StringComparison.Ordinal) ||
                        (root.TryGetProperty("forceProfileMismatch", out var f) &&
                         (f.ValueKind == JsonValueKind.True ||
                          (f.ValueKind == JsonValueKind.String && f.GetString() is "1" or "true")));
                    if (!force)
                    {
                        return Results.Json(new
                        {
                            error = "profile mismatch",
                            sourceProfile = srcPid,
                            targetProfile = profile.ProfileId,
                            message = "Экспорт принадлежит другому профилю. Подтвердите forceProfileMismatch для продолжения."
                        }, statusCode: 409);
                    }
                }

                var result = await ImportClassicAsync(profile, root, ct).ConfigureAwait(false);
                return Results.Json(result);
            }
            catch (Exception ex)
            {
                return Results.Json(new { error = ex.Message, imported = 0, failed = 0, errors = new[] { ex.Message } }, statusCode: 500);
            }
        });

        api.MapGet("/proxy-image", async (HttpRequest req, CancellationToken ct) =>
        {
            var url = req.Query["url"].ToString();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return Results.Json(new { error = "bad url" }, statusCode: 400);

            if (IsPrivateOrLoopback(uri.Host))
                return Results.Json(new { error = "blocked host" }, statusCode: 400);

            try
            {
                using var handler = new HttpClientHandler { AllowAutoRedirect = false, MaxAutomaticRedirections = 0 };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
                using var resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    return Results.Json(new { error = "upstream error" }, statusCode: 502);
                var ctHeader = resp.Content.Headers.ContentType?.MediaType ?? "";
                if (!ctHeader.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    return Results.Json(new { error = "not image" }, statusCode: 400);
                var len = resp.Content.Headers.ContentLength;
                if (len > ClassicMediaPipeline.MaxUploadBytes)
                    return Results.Json(new { error = "too large" }, statusCode: 413);

                await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var ms = new MemoryStream();
                var buffer = new byte[64 * 1024];
                long total = 0;
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                    if (read == 0) break;
                    total += read;
                    if (total > ClassicMediaPipeline.MaxUploadBytes)
                        return Results.Json(new { error = "too large" }, statusCode: 413);
                    await ms.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }

                return Results.File(ms.ToArray(), ctHeader);
            }
            catch
            {
                return Results.Json(new { error = "fetch failed" }, statusCode: 502);
            }
        });
    }

    // ── helpers ──

    private static async Task DeleteCharCascadeAsync(IProfileSession profile, long id, CancellationToken ct)
    {
        var ch = await profile.Characters.GetAsync(id, ct).ConfigureAwait(false)
                 ?? throw new InvalidOperationException("Персонаж не найден.");
        // «Совместные» may be deleted — leftover default chars from older versions are cleanup targets.
        var arts = await ClassicDtoMapper.LoadAllArtEntitiesAsync(profile, new ArtQuery
        {
            CharacterId = id,
            IncludeHiddenTagged = true
        }, ct).ConfigureAwait(false);

        foreach (var a in arts)
            await profile.Arts.MoveToTrashAsync(a.Id, ct).ConfigureAwait(false);

        await profile.Characters.DeleteAsync(id, ct).ConfigureAwait(false);
    }

    private static async Task DeleteGameCascadeAsync(IProfileSession profile, string id, CancellationToken ct)
    {
        var arts = await ClassicDtoMapper.LoadAllArtEntitiesAsync(profile, new ArtQuery
        {
            GameId = id,
            IncludeHiddenTagged = true
        }, ct).ConfigureAwait(false);
        foreach (var a in arts)
            await profile.Arts.MoveToTrashAsync(a.Id, ct).ConfigureAwait(false);

        var chars = await profile.Characters.ListAsync(id, ct).ConfigureAwait(false);
        foreach (var c in chars)
            await profile.Characters.DeleteAsync(c.Id, ct).ConfigureAwait(false);

        await profile.Games.DeleteAsync(id, ct).ConfigureAwait(false);
    }

    private static Art ArtFromMeta(JsonElement meta)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new Art
        {
            Title = TryGetString(meta, "title", out var t) ? t : null,
            GameId = TryGetString(meta, "gameId", out var g) ? g : null,
            CharacterId = TryGetLong(meta, "charId"),
            FolderIds = ReadLongArray(meta, "cats"),
            Tags = ReadStringArray(meta, "tags"),
            AddedAtUnixMs = TryGetLong(meta, "addedAt") ?? now,
            UpdatedAtUnixMs = now,
            IsFavorite = TryGetBool(meta, "fav"),
            Aspect = TryGetDouble(meta, "aspect") ?? 1.4,
            MediaExt = "webp"
        };
    }

    private static void ApplyArtPatch(Art art, JsonElement body)
    {
        if (body.TryGetProperty("title", out var title))
            art.Title = title.ValueKind == JsonValueKind.Null ? null : title.GetString();
        if (body.TryGetProperty("gameId", out var gameId))
            art.GameId = gameId.ValueKind == JsonValueKind.Null ? null : gameId.GetString();
        if (body.TryGetProperty("charId", out var charId))
            art.CharacterId = charId.ValueKind == JsonValueKind.Null ? null : charId.GetInt64();
        if (body.TryGetProperty("cats", out _))
            art.FolderIds = ReadLongArray(body, "cats");
        if (body.TryGetProperty("tags", out _))
            art.Tags = ReadStringArray(body, "tags");
        if (body.TryGetProperty("addedAt", out _))
            art.AddedAtUnixMs = TryGetLong(body, "addedAt") ?? art.AddedAtUnixMs;
        if (body.TryGetProperty("fav", out _))
            art.IsFavorite = TryGetBool(body, "fav");
        if (body.TryGetProperty("aspect", out _))
            art.Aspect = TryGetDouble(body, "aspect") ?? art.Aspect;
        if (body.TryGetProperty("mediaExt", out var me) && me.ValueKind == JsonValueKind.String)
            art.MediaExt = me.GetString() ?? art.MediaExt;
    }

    private static async Task<object> ImportClassicAsync(IProfileSession profile, JsonElement root, CancellationToken ct)
    {
        var imported = 0;
        var failed = 0;
        var errors = new List<string>();

        var targetGameId = TryGetString(root, "targetGameId", out var tg) && !string.IsNullOrWhiteSpace(tg)
            ? tg
            : null;
        var targetCharacterId = TryGetLong(root, "targetCharacterId");
        var targetFolderId = TryGetLong(root, "targetFolderId");

        if (targetCharacterId is long targetCharId)
        {
            var targetChar = await profile.Characters.GetAsync(targetCharId, ct).ConfigureAwait(false)
                             ?? throw new InvalidOperationException("Целевой персонаж не найден.");
            targetGameId = targetChar.GameId;
        }
        if (targetFolderId is long targetCatId &&
            await profile.Folders.GetAsync(targetCatId, ct).ConfigureAwait(false) is null)
            throw new InvalidOperationException("Целевая папка не найдена.");
        if (targetGameId is not null &&
            await profile.Games.GetAsync(targetGameId, ct).ConfigureAwait(false) is null)
            throw new InvalidOperationException("Целевая игра не найдена.");

        if (root.TryGetProperty("games", out var gamesEl) && gamesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in gamesEl.EnumerateArray())
            {
                try
                {
                    var id = g.GetProperty("id").GetString()!;
                    var name = g.GetProperty("name").GetString() ?? id;
                    var color = g.TryGetProperty("color", out var c) ? c.GetString() ?? "var(--accent)" : "var(--accent)";
                    var sort = g.TryGetProperty("sort", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 999;
                    await profile.Games.UpsertAsync(new Game { Id = id, Name = name, Color = color, Sort = sort }, ct).ConfigureAwait(false);
                }
                catch (Exception ex) { failed++; if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        var charMap = new Dictionary<long, long>();
        if (root.TryGetProperty("chars", out var charsEl) && charsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var ch in charsEl.EnumerateArray())
            {
                try
                {
                    var oldId = ch.TryGetProperty("id", out var oid) && oid.ValueKind == JsonValueKind.Number ? oid.GetInt64() : -1;
                    var name = ch.GetProperty("name").GetString() ?? "Char";
                    var gameId = targetGameId ?? (ch.TryGetProperty("gameId", out var g) ? g.GetString() : null);
                    var sort = ch.TryGetProperty("sort", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : 999;
                    if (targetCharacterId is long fixedCharacterId)
                    {
                        if (oldId >= 0) charMap[oldId] = fixedCharacterId;
                        continue;
                    }

                    var existing = (await profile.Characters.ListAsync(gameId, ct).ConfigureAwait(false))
                        .FirstOrDefault(c => string.Equals(c.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
                    var newId = existing?.Id ?? await profile.Characters.InsertAsync(new Character
                        {
                            Name = name,
                            GameId = gameId,
                            Sort = sort,
                            CoverArtId = null
                        }, ct).ConfigureAwait(false);
                    if (oldId >= 0) charMap[oldId] = newId;
                }
                catch (Exception ex) { failed++; if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        var catMap = new Dictionary<long, long>();
        var existingFolders = await profile.Folders.ListAsync(ct).ConfigureAwait(false);
        if (root.TryGetProperty("cats", out var catsEl) && catsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var cat in catsEl.EnumerateArray())
            {
                try
                {
                    var oldId = cat.TryGetProperty("id", out var oid) ? oid.GetInt64() : -1;
                    var name = cat.GetProperty("name").GetString() ?? "Folder";
                    var existing = existingFolders.FirstOrDefault(f =>
                        string.Equals(f.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));
                    var newId = existing?.Id ?? await profile.Folders.InsertAsync(name, ct).ConfigureAwait(false);
                    if (existing is null)
                    {
                        existingFolders = existingFolders.Append(new Folder { Id = newId, Name = name }).ToArray();
                    }
                    if (oldId >= 0) catMap[oldId] = newId;
                }
                catch (Exception ex) { failed++; if (errors.Count < 20) errors.Add(ex.Message); }
            }
        }

        if (root.TryGetProperty("tagmeta", out var tm) && tm.ValueKind == JsonValueKind.Array)
        {
            foreach (var t in tm.EnumerateArray())
            {
                try
                {
                    var name = t.GetProperty("name").GetString()!;
                    var color = t.TryGetProperty("color", out var c) ? c.GetString() : null;
                    var hidden = t.TryGetProperty("hidden", out var h) && (h.ValueKind == JsonValueKind.True || (h.ValueKind == JsonValueKind.Number && h.GetInt32() != 0));
                    await profile.Tags.UpsertMetaAsync(new TagMeta { Name = name, Color = color, IsHidden = hidden }, ct).ConfigureAwait(false);
                }
                catch { /* ignore */ }
            }
        }

        if (root.TryGetProperty("arts", out var artsEl) && artsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in artsEl.EnumerateArray())
            {
                long? newArtId = null;
                try
                {
                    var oldChar = TryGetLong(a, "charId");
                    // Never reuse source character ids — only mapped ids (or null).
                    long? newChar = oldChar is long oc && charMap.TryGetValue(oc, out var mapped) ? mapped : null;
                    var cats = ReadLongArray(a, "cats")
                        .Select(x => catMap.TryGetValue(x, out var m) ? (long?)m : null)
                        .Where(x => x.HasValue)
                        .Select(x => x!.Value)
                        .ToList();
                    if (targetFolderId is long fixedFolderId && !cats.Contains(fixedFolderId))
                        cats.Add(fixedFolderId);
                    var art = new Art
                    {
                        Title = TryGetString(a, "title", out var t) ? t : null,
                        GameId = targetGameId ?? (TryGetString(a, "gameId", out var g) ? g : null),
                        CharacterId = targetCharacterId ?? newChar,
                        FolderIds = cats,
                        Tags = ReadStringArray(a, "tags"),
                        AddedAtUnixMs = TryGetLong(a, "addedAt") ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                        IsFavorite = TryGetBool(a, "fav"),
                        Aspect = TryGetDouble(a, "aspect") ?? 1.4,
                        MediaExt = "webp"
                    };
                    newArtId = await profile.Arts.InsertAsync(art, ct).ConfigureAwait(false);
                    if (TryGetString(a, "data", out var dataUrl) && !string.IsNullOrWhiteSpace(dataUrl))
                    {
                        var saved = await ClassicMediaPipeline.SaveFromDataUrlAsync(profile.Paths, newArtId.Value, dataUrl!, ct).ConfigureAwait(false);
                        var stored = await profile.Arts.GetAsync(newArtId.Value, ct).ConfigureAwait(false)!;
                        stored!.Aspect = saved.Aspect;
                        stored.MediaExt = saved.MediaExt;
                        stored.Width = saved.Width;
                        stored.Height = saved.Height;
                        stored.OriginalRelativePath = saved.OriginalRelativePath;
                        stored.ContentSha256 = saved.ContentSha256;
                        await profile.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);
                    }

                    imported++;
                }
                catch (Exception ex)
                {
                    failed++;
                    if (errors.Count < 20) errors.Add(ex.Message);
                    if (newArtId is long orphan)
                    {
                        try
                        {
                            ClassicMediaPipeline.DeleteArtMedia(profile, orphan, null);
                            await profile.Arts.DeleteAsync(orphan, ct).ConfigureAwait(false);
                        }
                        catch { /* ignore */ }
                    }
                }
            }
        }

        return new { imported, failed, errors };
    }

    private static bool IsPrivateOrLoopback(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && bytes.Length == 4)
        {
            if (bytes[0] == 10) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 169 && bytes[1] == 254) return true;
        }

        return false;
    }

    private static bool TryGetString(JsonElement el, string name, out string? value)
    {
        value = null;
        if (!el.TryGetProperty(name, out var p)) return false;
        if (p.ValueKind == JsonValueKind.Null) { value = null; return true; }
        if (p.ValueKind == JsonValueKind.String) { value = p.GetString(); return true; }
        value = p.ToString();
        return true;
    }

    private static int? TryGetInt(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var i)) return i;
        if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out var s)) return s;
        return null;
    }

    private static long? TryGetLong(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Null) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var i)) return i;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out var s)) return s;
        return null;
    }

    private static double? TryGetDouble(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return null;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d)) return d;
        return null;
    }

    private static bool TryGetBool(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p)) return false;
        return p.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => p.GetInt32() != 0,
            JsonValueKind.String => p.GetString() is "1" or "true" or "True",
            _ => false
        };
    }

    private static IReadOnlyList<long> ReadLongArray(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array)
            return Array.Empty<long>();
        var list = new List<long>();
        foreach (var i in p.EnumerateArray())
            if (i.ValueKind == JsonValueKind.Number) list.Add(i.GetInt64());
        return list;
    }

    private static IReadOnlyList<string> ReadStringArray(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (var i in p.EnumerateArray())
            if (i.ValueKind == JsonValueKind.String && i.GetString() is { } s)
                list.Add(s);
        return list;
    }

    private static IReadOnlyDictionary<long, CrossProfileArtMigrator.DuplicatePolicy> ReadDuplicateActions(JsonElement body)
    {
        var map = new Dictionary<long, CrossProfileArtMigrator.DuplicatePolicy>();
        if (!body.TryGetProperty("duplicateActions", out var p) || p.ValueKind != JsonValueKind.Object)
            return map;
        foreach (var prop in p.EnumerateObject())
        {
            if (!long.TryParse(prop.Name, out var id) || id <= 0) continue;
            var raw = prop.Value.ValueKind == JsonValueKind.String
                ? prop.Value.GetString()
                : prop.Value.ToString();
            var policy = (raw ?? "").Trim().ToLowerInvariant() switch
            {
                "replace" => CrossProfileArtMigrator.DuplicatePolicy.Replace,
                "copy" => CrossProfileArtMigrator.DuplicatePolicy.Copy,
                "delete" or "deletesource" or "delete_source" => CrossProfileArtMigrator.DuplicatePolicy.DeleteSource,
                "skip" or "leave" or "keep" => CrossProfileArtMigrator.DuplicatePolicy.Skip,
                _ => CrossProfileArtMigrator.DuplicatePolicy.Skip
            };
            map[id] = policy;
        }
        return map;
    }
}
