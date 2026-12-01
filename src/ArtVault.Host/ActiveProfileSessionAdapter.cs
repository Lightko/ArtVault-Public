namespace ArtVault.Host;

using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;

/// <summary>
/// Pins the profile and generation for a request and never disposes the real session
/// (MS.DI would otherwise Dispose Transient/Scoped IAsyncDisposable after each request).
/// </summary>
internal sealed class ActiveProfileSessionAdapter : IProfileSession
{
    public ActiveProfileSessionAdapter(ActiveProfileContext ctx) => (Inner, Generation) = ctx.Capture();
    private IProfileSession Inner { get; }
    public long Generation { get; }

    public string ProfileId => Inner.ProfileId;
    public ProfilePaths Paths => Inner.Paths;
    public ProfileMetadata Metadata => Inner.Metadata;
    public ProfileSettings Settings => Inner.Settings;
    public ProfileUiState UiState => Inner.UiState;
    public IGameRepository Games => Inner.Games;
    public ICharacterRepository Characters => Inner.Characters;
    public IFolderRepository Folders => Inner.Folders;
    public ITagRepository Tags => Inner.Tags;
    public IArtRepository Arts => Inner.Arts;
    public IFileStorageService Files => Inner.Files;
    public IDatabaseHealthService Database => Inner.Database;
    public CancellationToken SessionToken => Inner.SessionToken;

    public Task SaveSettingsAsync(CancellationToken ct = default) => Inner.SaveSettingsAsync(ct);
    public Task SaveUiStateAsync(CancellationToken ct = default) => Inner.SaveUiStateAsync(ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
