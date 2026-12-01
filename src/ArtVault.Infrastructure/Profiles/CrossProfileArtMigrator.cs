namespace ArtVault.Infrastructure.Profiles;

using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Domain.Entities;
using ArtVault.Infrastructure.Imaging;
using ArtVault.Infrastructure.Sqlite;

/// <summary>
/// Copies or moves selected arts between the isolated Classic / 16+ / 18+ profiles.
/// Destination entities are matched by stable game id and case-insensitive display names.
/// Identical media is detected by content SHA-256; callers choose replace / skip / copy / delete-source.
/// Source rows are deleted only after their destination media and metadata are complete
/// (except DeleteSource, which removes the source duplicate without touching the target).
/// </summary>
public static class CrossProfileArtMigrator
{
    public enum DuplicatePolicy
    {
        /// <summary>Leave source art in place; do not change target.</summary>
        Skip = 0,
        /// <summary>Overwrite the existing target art (media + metadata).</summary>
        Replace = 1,
        /// <summary>Insert another copy even though the SHA already exists.</summary>
        Copy = 2,
        /// <summary>Delete the source art; leave the existing target untouched.</summary>
        DeleteSource = 3
    }

    public sealed record DuplicateHit(
        long SourceId,
        long TargetId,
        string? Title,
        string ContentSha256);

    public sealed record PreviewResult(
        string SourceProfileId,
        string TargetProfileId,
        IReadOnlyList<long> NewIds,
        IReadOnlyList<DuplicateHit> Duplicates);

    public sealed record TransferResult(
        int Transferred,
        int Replaced,
        int Skipped,
        int DeletedFromSource,
        int Failed,
        bool Moved,
        string SourceProfileId,
        string TargetProfileId,
        IReadOnlyList<string> Errors);

    public static async Task<PreviewResult> PreviewAsync(
        IProfileSession source,
        IAppDataRootProvider roots,
        string targetProfileId,
        IReadOnlyList<long> artIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(roots);
        ValidateProfiles(source.ProfileId, targetProfileId);

        var ids = NormalizeIds(artIds);
        await using var target = await ProfileSession.OpenAsync(roots, targetProfileId, ct).ConfigureAwait(false);
        var shaIndex = await target.Arts.ListContentShaIndexAsync(ct).ConfigureAwait(false);

        var neu = new List<long>();
        var dups = new List<DuplicateHit>();
        foreach (var sourceId in ids)
        {
            ct.ThrowIfCancellationRequested();
            var art = await source.Arts.GetAsync(sourceId, ct).ConfigureAwait(false);
            if (art is null) continue;
            var sha = await ResolveContentShaAsync(source, art, ct).ConfigureAwait(false);
            if (sha is not null && shaIndex.TryGetValue(sha, out var targetId))
                dups.Add(new DuplicateHit(sourceId, targetId, art.Title, sha));
            else
                neu.Add(sourceId);
        }

        return new PreviewResult(source.ProfileId, targetProfileId, neu, dups);
    }

    public static async Task<TransferResult> TransferAsync(
        IProfileSession source,
        IAppDataRootProvider roots,
        string targetProfileId,
        IReadOnlyList<long> artIds,
        bool move,
        IReadOnlyDictionary<long, DuplicatePolicy>? duplicateActions = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(roots);
        ValidateProfiles(source.ProfileId, targetProfileId);

        var ids = NormalizeIds(artIds);
        if (ids.Length == 0)
            throw new InvalidOperationException("Не выбраны арты для переноса.");

        await using var target = await ProfileSession.OpenAsync(roots, targetProfileId, ct).ConfigureAwait(false);

        var sourceGames = (await source.Games.ListAsync(ct).ConfigureAwait(false))
            .ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        var sourceChars = (await source.Characters.ListAsync(null, ct).ConfigureAwait(false))
            .ToDictionary(c => c.Id);
        var sourceFolders = (await source.Folders.ListAsync(ct).ConfigureAwait(false))
            .ToDictionary(f => f.Id);
        var sourceMeta = (await source.Tags.ListMetaAsync(ct).ConfigureAwait(false))
            .ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

        var targetGames = (await target.Games.ListAsync(ct).ConfigureAwait(false))
            .ToDictionary(g => g.Id, StringComparer.OrdinalIgnoreCase);
        var targetChars = (await target.Characters.ListAsync(null, ct).ConfigureAwait(false)).ToList();
        var targetFolders = (await target.Folders.ListAsync(ct).ConfigureAwait(false)).ToList();
        var targetMetaNames = (await target.Tags.ListMetaAsync(ct).ConfigureAwait(false))
            .Select(t => t.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shaIndex = (await target.Arts.ListContentShaIndexAsync(ct).ConfigureAwait(false))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        var transferred = 0;
        var replaced = 0;
        var skipped = 0;
        var deletedFromSource = 0;
        var failed = 0;
        var errors = new List<string>();
        var actions = duplicateActions ?? new Dictionary<long, DuplicatePolicy>();

        foreach (var sourceId in ids)
        {
            ct.ThrowIfCancellationRequested();
            long? createdTargetId = null;
            try
            {
                var art = await source.Arts.GetAsync(sourceId, ct).ConfigureAwait(false)
                          ?? throw new InvalidOperationException($"Арт #{sourceId} не найден.");

                var sha = await ResolveContentShaAsync(source, art, ct).ConfigureAwait(false);
                if (sha is not null && NormalizeSha(art.ContentSha256) is null)
                    art.ContentSha256 = sha;
                long? existingTargetId = sha is not null && shaIndex.TryGetValue(sha, out var hit) ? hit : null;
                var policy = DuplicatePolicy.Copy;
                if (existingTargetId is not null)
                {
                    if (!actions.TryGetValue(sourceId, out policy))
                        policy = DuplicatePolicy.Skip; // safe default when UI omitted an action
                    if (policy == DuplicatePolicy.Skip)
                    {
                        skipped++;
                        continue;
                    }
                    if (policy == DuplicatePolicy.DeleteSource)
                    {
                        await EnsureTargetMediaExistsAsync(target, existingTargetId.Value, ct).ConfigureAwait(false);
                        await source.Arts.DeleteAsync(art.Id, ct).ConfigureAwait(false);
                        ClassicMediaPipeline.DeleteArtMedia(source, art.Id, art.OriginalRelativePath);
                        deletedFromSource++;
                        continue;
                    }
                }

                var mapped = await MapRelationsAsync(
                    art, source, target,
                    sourceGames, sourceChars, sourceFolders, sourceMeta,
                    targetGames, targetChars, targetFolders, targetMetaNames,
                    ct).ConfigureAwait(false);

                if (existingTargetId is long targetArtId && policy == DuplicatePolicy.Replace)
                {
                    await ReplaceExistingAsync(
                        source, target, art, targetArtId, mapped, ct).ConfigureAwait(false);
                    replaced++;
                    transferred++;
                }
                else
                {
                    createdTargetId = await InsertCopyAsync(
                        source, target, art, mapped, ct).ConfigureAwait(false);
                    if (sha is not null)
                        shaIndex[sha] = createdTargetId.Value;
                    transferred++;
                }

                if (move)
                {
                    await source.Arts.DeleteAsync(art.Id, ct).ConfigureAwait(false);
                    ClassicMediaPipeline.DeleteArtMedia(source, art.Id, art.OriginalRelativePath);
                }
            }
            catch (Exception ex)
            {
                failed++;
                if (errors.Count < 30) errors.Add($"#{sourceId}: {ex.Message}");
                if (createdTargetId is long orphanId)
                {
                    try
                    {
                        var orphan = await target.Arts.GetAsync(orphanId, CancellationToken.None).ConfigureAwait(false);
                        ClassicMediaPipeline.DeleteArtMedia(target, orphanId, orphan?.OriginalRelativePath);
                        await target.Arts.DeleteAsync(orphanId, CancellationToken.None).ConfigureAwait(false);
                    }
                    catch { /* best-effort rollback of this art */ }
                }
                // Replace path does not create a new id; leave target as-is on failure.
            }
        }

        return new TransferResult(
            transferred, replaced, skipped, deletedFromSource, failed, move,
            source.ProfileId, targetProfileId, errors);
    }

    private static void ValidateProfiles(string sourceProfileId, string targetProfileId)
    {
        if (!ProfileIds.ArtVaultProfiles.Contains(sourceProfileId, StringComparer.Ordinal) ||
            !ProfileIds.ArtVaultProfiles.Contains(targetProfileId, StringComparer.Ordinal))
            throw new InvalidOperationException("Перенос доступен только между Classic, 16+ и 18+.");
        if (string.Equals(sourceProfileId, targetProfileId, StringComparison.Ordinal))
            throw new InvalidOperationException("Исходный и целевой раздел совпадают.");
    }

    private static long[] NormalizeIds(IReadOnlyList<long> artIds) =>
        artIds.Where(id => id > 0).Distinct().Take(10_000).ToArray();

    private static string? NormalizeSha(string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha)) return null;
        var t = sha.Trim();
        return t.Length == 0 ? null : t;
    }

    /// <summary>Prefer stored SHA; if missing, hash the on-disk original so preview/transfer still detect dups.</summary>
    private static async Task<string?> ResolveContentShaAsync(IProfileSession session, Art art, CancellationToken ct)
    {
        var stored = NormalizeSha(art.ContentSha256);
        if (stored is not null) return stored;
        if (string.IsNullOrWhiteSpace(art.OriginalRelativePath)) return null;
        try
        {
            var abs = session.Files.GetAbsolutePath(art.OriginalRelativePath);
            if (!File.Exists(abs)) return null;
            await using var fs = new FileStream(abs, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous);
            var hash = await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
        catch
        {
            return null;
        }
    }

    private static async Task EnsureTargetMediaExistsAsync(IProfileSession target, long targetArtId, CancellationToken ct)
    {
        var existing = await target.Arts.GetAsync(targetArtId, ct).ConfigureAwait(false)
                       ?? throw new InvalidOperationException($"Целевой дубликат #{targetArtId} не найден.");
        if (string.IsNullOrWhiteSpace(existing.OriginalRelativePath) ||
            !File.Exists(target.Files.GetAbsolutePath(existing.OriginalRelativePath)))
        {
            throw new InvalidOperationException(
                $"В целевом разделе нет файла дубликата #{targetArtId} — удаление источника отменено.");
        }
    }

    private sealed record MappedRelations(
        long? TargetCharacterId,
        Character? TargetCharacter,
        IReadOnlyList<long> TargetFolderIds,
        IReadOnlyList<string> MappedTags);

    private static async Task<MappedRelations> MapRelationsAsync(
        Art art,
        IProfileSession source,
        IProfileSession target,
        Dictionary<string, Game> sourceGames,
        Dictionary<long, Character> sourceChars,
        Dictionary<long, Folder> sourceFolders,
        Dictionary<string, TagMeta> sourceMeta,
        Dictionary<string, Game> targetGames,
        List<Character> targetChars,
        List<Folder> targetFolders,
        HashSet<string> targetMetaNames,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(art.GameId) && !targetGames.ContainsKey(art.GameId))
        {
            var game = sourceGames.TryGetValue(art.GameId, out var sourceGame)
                ? sourceGame
                : new Game { Id = art.GameId, Name = art.GameId };
            await target.Games.UpsertAsync(new Game
            {
                Id = game.Id,
                Name = game.Name,
                Color = game.Color,
                Sort = game.Sort
            }, ct).ConfigureAwait(false);
            targetGames[game.Id] = game;
        }

        long? targetCharacterId = null;
        Character? targetCharacter = null;
        if (art.CharacterId is long sourceCharacterId && sourceChars.TryGetValue(sourceCharacterId, out var sourceCharacter))
        {
            if (!string.IsNullOrWhiteSpace(sourceCharacter.GameId) &&
                !targetGames.ContainsKey(sourceCharacter.GameId))
            {
                var characterGame = sourceGames.TryGetValue(sourceCharacter.GameId, out var knownGame)
                    ? knownGame
                    : new Game { Id = sourceCharacter.GameId, Name = sourceCharacter.GameId };
                await target.Games.UpsertAsync(new Game
                {
                    Id = characterGame.Id,
                    Name = characterGame.Name,
                    Color = characterGame.Color,
                    Sort = characterGame.Sort
                }, ct).ConfigureAwait(false);
                targetGames[characterGame.Id] = characterGame;
            }

            targetCharacter = targetChars.FirstOrDefault(c =>
                string.Equals(c.GameId, sourceCharacter.GameId, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.Name.Trim(), sourceCharacter.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (targetCharacter is null)
            {
                var newCharacterId = await target.Characters.InsertAsync(new Character
                {
                    GameId = sourceCharacter.GameId,
                    Name = sourceCharacter.Name,
                    Sort = sourceCharacter.Sort,
                    CoverArtId = null
                }, ct).ConfigureAwait(false);
                targetCharacter = new Character
                {
                    Id = newCharacterId,
                    GameId = sourceCharacter.GameId,
                    Name = sourceCharacter.Name,
                    Sort = sourceCharacter.Sort,
                    CoverArtId = null
                };
                targetChars.Add(targetCharacter);
            }
            targetCharacterId = targetCharacter.Id;
        }

        var targetFolderIds = new List<long>();
        foreach (var sourceFolderId in art.FolderIds.Distinct())
        {
            if (!sourceFolders.TryGetValue(sourceFolderId, out var sourceFolder)) continue;
            var targetFolder = targetFolders.FirstOrDefault(f =>
                string.Equals(f.Name.Trim(), sourceFolder.Name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (targetFolder is null)
            {
                var newFolderId = await target.Folders.InsertAsync(sourceFolder.Name, ct).ConfigureAwait(false);
                targetFolder = new Folder { Id = newFolderId, Name = sourceFolder.Name };
                targetFolders.Add(targetFolder);
            }
            targetFolderIds.Add(targetFolder.Id);
        }

        var mappedTags = new List<string>();
        foreach (var tag in art.Tags.Where(t => !string.IsNullOrWhiteSpace(t)))
        {
            var sourceTagName = tag;
            var targetTagName = sourceTagName;
            if (sourceMeta.TryGetValue(sourceTagName, out var meta) &&
                !string.IsNullOrWhiteSpace(meta.SystemKey))
            {
                await SystemTagBootstrap.EnsureAsync(target.Tags, ct).ConfigureAwait(false);
                var targetMetas = await target.Tags.ListMetaAsync(ct).ConfigureAwait(false);
                var targetSystem = targetMetas.FirstOrDefault(m =>
                    string.Equals(m.SystemKey, meta.SystemKey, StringComparison.Ordinal));
                if (targetSystem is null)
                {
                    await target.Tags.UpsertMetaAsync(new TagMeta
                    {
                        Name = meta.Name,
                        Color = meta.Color,
                        IsHidden = meta.IsHidden,
                        SystemKey = meta.SystemKey
                    }, ct).ConfigureAwait(false);
                    targetTagName = meta.Name;
                    targetMetaNames.Add(meta.Name);
                }
                else
                {
                    targetTagName = targetSystem.Name;
                }
            }
            else
            {
                await target.Tags.EnsureTagAsync(targetTagName, ct).ConfigureAwait(false);
                if (!targetMetaNames.Contains(targetTagName) && sourceMeta.TryGetValue(sourceTagName, out var userMeta))
                {
                    await target.Tags.UpsertMetaAsync(new TagMeta
                    {
                        Name = userMeta.Name,
                        Color = userMeta.Color,
                        IsHidden = userMeta.IsHidden
                    }, ct).ConfigureAwait(false);
                    targetMetaNames.Add(targetTagName);
                }
            }

            mappedTags.Add(targetTagName);
        }

        return new MappedRelations(
            targetCharacterId,
            targetCharacter,
            targetFolderIds,
            mappedTags.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static async Task<long> InsertCopyAsync(
        IProfileSession source,
        IProfileSession target,
        Art art,
        MappedRelations mapped,
        CancellationToken ct)
    {
        var targetArtId = await target.Arts.InsertAsync(new Art
        {
            Title = art.Title,
            GameId = art.GameId,
            CharacterId = mapped.TargetCharacterId,
            FolderIds = mapped.TargetFolderIds,
            Tags = mapped.MappedTags,
            AddedAtUnixMs = art.AddedAtUnixMs,
            UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            IsFavorite = art.IsFavorite,
            Aspect = art.Aspect,
            MediaExt = art.MediaExt,
            Width = art.Width,
            Height = art.Height,
            ContentSha256 = art.ContentSha256
        }, ct).ConfigureAwait(false);

        await CopyMediaAsync(source, target, art, targetArtId, ct).ConfigureAwait(false);
        await MaybeSetCoverAsync(source, target, art, mapped.TargetCharacter, targetArtId, ct).ConfigureAwait(false);
        return targetArtId;
    }

    private static async Task ReplaceExistingAsync(
        IProfileSession source,
        IProfileSession target,
        Art art,
        long targetArtId,
        MappedRelations mapped,
        CancellationToken ct)
    {
        var stored = await target.Arts.GetAsync(targetArtId, ct).ConfigureAwait(false)
                     ?? throw new InvalidOperationException($"Целевой арт #{targetArtId} не найден.");

        var oldRel = stored.OriginalRelativePath;
        stored.Title = art.Title;
        stored.GameId = art.GameId;
        stored.CharacterId = mapped.TargetCharacterId;
        stored.FolderIds = mapped.TargetFolderIds.ToArray();
        stored.Tags = mapped.MappedTags.ToArray();
        stored.IsFavorite = art.IsFavorite;
        stored.Aspect = art.Aspect;
        stored.UpdatedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // Keep AddedAt of the existing target entry.

        if (string.IsNullOrWhiteSpace(art.OriginalRelativePath))
        {
            // No source bytes — update metadata only; never wipe target media / SHA.
            await target.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);
            await MaybeSetCoverAsync(source, target, art, mapped.TargetCharacter, targetArtId, ct).ConfigureAwait(false);
            return;
        }

        // Stage new original; keep previous media until copy + thumb rebuild succeed.
        var sourcePath = source.Files.GetAbsolutePath(art.OriginalRelativePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Исходный файл арта отсутствует.", sourcePath);

        var ext = (art.MediaExt ?? Path.GetExtension(sourcePath).TrimStart('.')).Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = "webp";
        var finalRel = $"media/originals/{targetArtId}.{ext}";
        var stagedRel = $"media/originals/{targetArtId}.incoming.{ext}";
        var stagedAbs = target.Paths.ResolveUnderProfile(stagedRel);
        var finalAbs = target.Paths.ResolveUnderProfile(finalRel);
        Directory.CreateDirectory(Path.GetDirectoryName(stagedAbs)!);

        try
        {
            File.Copy(sourcePath, stagedAbs, overwrite: true);
            if (!ClassicMediaPipeline.TryRebuildThumbAndCover(target.Paths, targetArtId, stagedRel))
                throw new InvalidOperationException("Не удалось создать миниатюру перенесённого арта.");

            File.Copy(stagedAbs, finalAbs, overwrite: true);

            if (!string.IsNullOrWhiteSpace(oldRel))
            {
                var oldAbs = target.Paths.ResolveUnderProfile(oldRel);
                if (!string.Equals(Path.GetFullPath(oldAbs), Path.GetFullPath(finalAbs), StringComparison.OrdinalIgnoreCase))
                    TryDeleteQuiet(oldAbs);
            }

            stored.OriginalRelativePath = finalRel.Replace('\\', '/');
            stored.MediaExt = ext;
            stored.Width = art.Width;
            stored.Height = art.Height;
            stored.ContentSha256 = art.ContentSha256;
            stored.Aspect = art.Aspect;
            await target.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);
            await MaybeSetCoverAsync(source, target, art, mapped.TargetCharacter, targetArtId, ct).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteQuiet(stagedAbs);
        }
    }

    private static void TryDeleteQuiet(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }

    private static async Task CopyMediaAsync(
        IProfileSession source,
        IProfileSession target,
        Art art,
        long targetArtId,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(art.OriginalRelativePath)) return;

        var sourcePath = source.Files.GetAbsolutePath(art.OriginalRelativePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Исходный файл арта отсутствует.", sourcePath);

        var ext = (art.MediaExt ?? Path.GetExtension(sourcePath).TrimStart('.')).Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(ext)) ext = "webp";
        var targetRelativePath = $"media/originals/{targetArtId}.{ext}";
        var targetPath = target.Paths.ResolveUnderProfile(targetRelativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        File.Copy(sourcePath, targetPath, overwrite: true);

        var stored = await target.Arts.GetAsync(targetArtId, ct).ConfigureAwait(false)
                     ?? throw new InvalidOperationException("Не удалось прочитать целевой арт после копирования файла.");
        stored.OriginalRelativePath = targetRelativePath.Replace('\\', '/');
        stored.MediaExt = ext;
        stored.Width = art.Width;
        stored.Height = art.Height;
        stored.ContentSha256 = art.ContentSha256;
        stored.Aspect = art.Aspect;
        await target.Arts.UpdateAsync(stored, ct).ConfigureAwait(false);

        if (!ClassicMediaPipeline.TryRebuildThumbAndCover(target.Paths, targetArtId, stored.OriginalRelativePath))
            throw new InvalidOperationException("Не удалось создать миниатюру перенесённого арта.");
    }

    private static async Task MaybeSetCoverAsync(
        IProfileSession source,
        IProfileSession target,
        Art art,
        Character? targetCharacter,
        long targetArtId,
        CancellationToken ct)
    {
        if (targetCharacter is null || art.CharacterId is null) return;
        var sourceCharacter = await source.Characters.GetAsync(art.CharacterId.Value, ct).ConfigureAwait(false);
        if (sourceCharacter?.CoverArtId != art.Id) return;
        if (targetCharacter.CoverArtId is not null) return;
        targetCharacter.CoverArtId = targetArtId;
        await target.Characters.UpdateAsync(targetCharacter, ct).ConfigureAwait(false);
    }
}
