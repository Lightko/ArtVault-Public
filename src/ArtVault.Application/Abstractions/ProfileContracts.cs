namespace ArtVault.Application.Abstractions;

using System.Text.Json.Serialization;
using ArtVault.Application.Paths;

public sealed class ProfileSettings
{
    public string ThemeHint { get; set; } = "classic";
    public bool ShowHiddenTaggedArts { get; set; }
    public int DefaultPageSize { get; set; } = 60;
    public string? LastView { get; set; }
}

public sealed class ProfileUiState
{
    public string View { get; set; } = "home";
    public string? GameId { get; set; }
    public long? CharacterId { get; set; }
    public long? FolderId { get; set; }
    public string? TagFilter { get; set; }
    public string Search { get; set; } = string.Empty;
    public string Sort { get; set; } = "date";
    public double ScrollOffset { get; set; }
    public long? AnchorArtId { get; set; }
    public double AnchorOffsetY { get; set; }
    public List<long> SelectedArtIds { get; set; } = new();
}

public sealed class ProfileMetadata
{
    public required string ProfileId { get; init; }
    public required string DisplayName { get; init; }
    public int SchemaVersion { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public interface IJsonAtomicStore
{
    Task SaveAsync<T>(string path, T value, CancellationToken ct = default);
    Task<T> LoadOrDefaultAsync<T>(string path, Func<T> factory, CancellationToken ct = default);
}

public interface IFileStorageService
{
    Task<StoredFileResult> StoreOriginalAsync(Stream content, string suggestedFileName, string? expectedSha256 = null, CancellationToken ct = default);
    Task CancelCleanupAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> FindOrphansAsync(IReadOnlyCollection<string> knownRelativePaths, CancellationToken ct = default);
    string GetAbsolutePath(string relativePath);
}

public sealed class StoredFileResult
{
    public required string RelativePath { get; init; }
    public required string Sha256 { get; init; }
    public required long ByteLength { get; init; }
    public required string Extension { get; init; }
}

public interface IProfileSession : IAsyncDisposable
{
    string ProfileId { get; }
    ProfilePaths Paths { get; }
    ProfileMetadata Metadata { get; }
    ProfileSettings Settings { get; }
    ProfileUiState UiState { get; }
    IGameRepository Games { get; }
    ICharacterRepository Characters { get; }
    IFolderRepository Folders { get; }
    ITagRepository Tags { get; }
    IArtRepository Arts { get; }
    IFileStorageService Files { get; }
    IDatabaseHealthService Database { get; }
    Task SaveSettingsAsync(CancellationToken ct = default);
    Task SaveUiStateAsync(CancellationToken ct = default);
    CancellationToken SessionToken { get; }
}

public interface IProfileManager
{
    IProfileSession? Current { get; }
    Task<IProfileSession> OpenAsync(string profileId, CancellationToken ct = default);
    Task<IProfileSession> SwitchAsync(string profileId, CancellationToken ct = default);
    /// <summary>Open/prepare target into the pool without changing Current.</summary>
    Task<IProfileSession> PrepareAsync(string profileId, CancellationToken ct = default);
    /// <summary>Atomically set Current to an already-prepared pooled session.</summary>
    Task<IProfileSession> ActivateAsync(string profileId, CancellationToken ct = default);
    Task CloseAsync(CancellationToken ct = default);
}
