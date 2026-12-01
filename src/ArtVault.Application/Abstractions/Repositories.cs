namespace ArtVault.Application.Abstractions;

using ArtVault.Domain.Entities;
using ArtVault.Domain.Query;

public interface IGameRepository
{
    Task<IReadOnlyList<Game>> ListAsync(CancellationToken ct = default);
    Task<Game?> GetAsync(string id, CancellationToken ct = default);
    Task UpsertAsync(Game game, CancellationToken ct = default);
    Task<string> UpdateIdAsync(string oldId, string newId, string? name, string? color, int? sort, CancellationToken ct = default);
    Task DeleteAsync(string id, CancellationToken ct = default);
    Task ReorderAsync(IReadOnlyList<string> orderedIds, CancellationToken ct = default);
}

public interface ICharacterRepository
{
    Task<IReadOnlyList<Character>> ListAsync(string? gameId = null, CancellationToken ct = default);
    Task<Character?> GetAsync(long id, CancellationToken ct = default);
    Task<long> InsertAsync(Character character, CancellationToken ct = default);
    Task UpdateAsync(Character character, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
    Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken ct = default);
}

public interface IFolderRepository
{
    Task<IReadOnlyList<Folder>> ListAsync(CancellationToken ct = default);
    Task<Folder?> GetAsync(long id, CancellationToken ct = default);
    Task<long> InsertAsync(string name, CancellationToken ct = default);
    Task UpdateAsync(long id, string name, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
}

public interface ITagRepository
{
    Task<IReadOnlyList<string>> ListNamesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<TagMeta>> ListMetaAsync(CancellationToken ct = default);
    Task UpsertMetaAsync(TagMeta meta, CancellationToken ct = default);
    Task EnsureTagAsync(string name, CancellationToken ct = default);
    Task DeleteMetaAsync(string name, CancellationToken ct = default);
    Task DeleteAsync(string name, CancellationToken ct = default);
}

public interface IArtRepository
{
    Task<PagedResult<Art>> QueryAsync(ArtQuery query, CancellationToken ct = default);
    Task<Art?> GetAsync(long id, CancellationToken ct = default);
    Task<bool> ContainsAsync(long id, bool inTrash, CancellationToken ct = default);
    /// <summary>Map content SHA-256 → art id for all arts that have a hash.</summary>
    Task<IReadOnlyDictionary<string, long>> ListContentShaIndexAsync(CancellationToken ct = default);
    Task<long> InsertAsync(Art art, CancellationToken ct = default);
    Task UpdateAsync(Art art, CancellationToken ct = default);
    Task DeleteAsync(long id, CancellationToken ct = default);
    Task MoveToTrashAsync(long id, CancellationToken ct = default);
    Task MoveAllToTrashAsync(CancellationToken ct = default);
    Task<bool> RestoreAsync(long id, CancellationToken ct = default);
    Task<Art?> MarkPurgePendingAsync(long id, CancellationToken ct = default);
    Task CompletePurgeAsync(long id, CancellationToken ct = default);
    Task BulkSetFavoriteAsync(IReadOnlyList<long> ids, bool favorite, CancellationToken ct = default);
    Task BulkAddTagAsync(IReadOnlyList<long> ids, string tag, CancellationToken ct = default);
    Task BulkSetFoldersAsync(IReadOnlyList<long> ids, IReadOnlyList<long> folderIds, CancellationToken ct = default);
    Task<LibraryCounts> GetCountsAsync(CancellationToken ct = default);
}

public interface IDatabaseHealthService
{
    Task<int> GetUserVersionAsync(CancellationToken ct = default);
    Task<string> IntegrityCheckAsync(CancellationToken ct = default);
    Task CheckpointAsync(CancellationToken ct = default);
}
