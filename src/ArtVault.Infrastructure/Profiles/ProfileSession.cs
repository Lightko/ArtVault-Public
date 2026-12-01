namespace ArtVault.Infrastructure.Profiles;

using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Infrastructure.Sqlite;
using ArtVault.Infrastructure.Storage;

public sealed class ProfileSession : IProfileSession
{
    private readonly CancellationTokenSource _cts = new();
    private readonly SqliteDatabase _db;
    private readonly IJsonAtomicStore _json;
    private bool _disposed;

    private ProfileSession(
        string profileId,
        ProfilePaths paths,
        ProfileMetadata metadata,
        ProfileSettings settings,
        ProfileUiState uiState,
        SqliteDatabase db,
        IJsonAtomicStore json,
        IGameRepository games,
        ICharacterRepository characters,
        IFolderRepository folders,
        ITagRepository tags,
        IArtRepository arts,
        IFileStorageService files,
        IDatabaseHealthService database)
    {
        ProfileId = profileId;
        Paths = paths;
        Metadata = metadata;
        Settings = settings;
        UiState = uiState;
        _db = db;
        _json = json;
        Games = games;
        Characters = characters;
        Folders = folders;
        Tags = tags;
        Arts = arts;
        Files = files;
        Database = database;
    }

    public string ProfileId { get; }
    public ProfilePaths Paths { get; }
    public ProfileMetadata Metadata { get; }
    public ProfileSettings Settings { get; }
    public ProfileUiState UiState { get; }
    public IGameRepository Games { get; }
    public ICharacterRepository Characters { get; }
    public IFolderRepository Folders { get; }
    public ITagRepository Tags { get; }
    public IArtRepository Arts { get; }
    public IFileStorageService Files { get; }
    public IDatabaseHealthService Database { get; }
    public CancellationToken SessionToken => _cts.Token;

    public static async Task<ProfileSession> OpenAsync(IAppDataRootProvider roots, string profileId, CancellationToken ct = default)
    {
        // Validate ArtVault profile ids; companion apps may open other ids via flat providers.
        if (ProfileIds.ArtVaultProfiles.All(id => !string.Equals(id, profileId, StringComparison.Ordinal)))
        {
            if (roots is not IFlatProfileLayout)
                throw new ArgumentException($"Unknown profile id '{profileId}'.", nameof(profileId));
        }

        var paths = ProfilePaths.For(roots, profileId);
        paths.EnsureDirectories();
        var json = new JsonAtomicStore();

        var metadata = await json.LoadOrDefaultAsync(paths.ProfileMetaPath, () => new ProfileMetadata
        {
            ProfileId = profileId,
            DisplayName = ProfileIds.DisplayName(profileId),
            SchemaVersion = 0,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }, ct).ConfigureAwait(false);

        var settings = await json.LoadOrDefaultAsync(paths.SettingsPath, () => new ProfileSettings
        {
            ThemeHint = profileId switch
            {
                ProfileIds.Mode16 => "mode16",
                ProfileIds.Mode18 => "mode18",
                _ => "classic"
            }
        }, ct).ConfigureAwait(false);

        var ui = await json.LoadOrDefaultAsync(paths.UiStatePath, () => new ProfileUiState(), ct).ConfigureAwait(false);

        var db = new SqliteDatabase(paths.DatabasePath);
        await db.OpenAsync(ct).ConfigureAwait(false);
        var version = await SchemaMigrator.MigrateAsync(db, ct).ConfigureAwait(false);

        metadata = new ProfileMetadata
        {
            ProfileId = profileId,
            DisplayName = ProfileIds.DisplayName(profileId),
            SchemaVersion = version,
            CreatedAt = metadata.CreatedAt == default ? DateTimeOffset.UtcNow : metadata.CreatedAt,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        await json.SaveAsync(paths.ProfileMetaPath, metadata, ct).ConfigureAwait(false);

        var games = new GameRepository(db);
        var characters = new CharacterRepository(db);
        var folders = new FolderRepository(db);
        var tags = new TagRepository(db);
        await SystemTagBootstrap.EnsureAsync(tags, ct).ConfigureAwait(false);
        var arts = new ArtRepository(db);
        var files = new FileStorageService(paths);
        var health = new DatabaseHealthService(db);

        return new ProfileSession(profileId, paths, metadata, settings, ui, db, json, games, characters, folders, tags, arts, files, health);
    }

    public Task SaveSettingsAsync(CancellationToken ct = default) =>
        _json.SaveAsync(Paths.SettingsPath, Settings, ct);

    public Task SaveUiStateAsync(CancellationToken ct = default) =>
        _json.SaveAsync(Paths.UiStatePath, UiState, ct);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts.Cancel(); } catch { /* ignore */ }
        try { await SaveSettingsAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* ignore */ }
        try { await SaveUiStateAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* ignore */ }
        try { await Files.CancelCleanupAsync().ConfigureAwait(false); } catch { /* ignore */ }
        await _db.DisposeAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}

public sealed class ProfileManager : IProfileManager
{
    private readonly IAppDataRootProvider _roots;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, ProfileSession> _pool = new(StringComparer.Ordinal);
    private ProfileSession? _current;

    public ProfileManager(IAppDataRootProvider roots) => _roots = roots;

    public IProfileSession? Current => _current;

    /// <summary>Warm pool size (opened profiles kept alive until CloseAsync).</summary>
    public int PooledSessionCount => _pool.Count;

    public bool IsPooled(string profileId) => _pool.ContainsKey(profileId);

    public async Task<IProfileSession> OpenAsync(string profileId, CancellationToken ct = default)
    {
        await PrepareAsync(profileId, ct).ConfigureAwait(false);
        return await ActivateAsync(profileId, ct).ConfigureAwait(false);
    }

    public Task<IProfileSession> SwitchAsync(string profileId, CancellationToken ct = default) => OpenAsync(profileId, ct);

    public async Task<IProfileSession> PrepareAsync(string profileId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_pool.TryGetValue(profileId, out var cached))
                return cached;

            var opened = await ProfileSession.OpenAsync(_roots, profileId, ct).ConfigureAwait(false);
            _pool[profileId] = opened;
            return opened;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IProfileSession> ActivateAsync(string profileId, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!_pool.TryGetValue(profileId, out var next))
                throw new InvalidOperationException($"Profile '{profileId}' is not prepared.");

            if (_current is not null &&
                !string.Equals(_current.ProfileId, profileId, StringComparison.Ordinal))
            {
                try { await _current.SaveUiStateAsync(ct).ConfigureAwait(false); } catch { /* best effort */ }
                try { await _current.SaveSettingsAsync(ct).ConfigureAwait(false); } catch { /* best effort */ }
            }

            _current = next;
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task CloseAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            foreach (var session in _pool.Values)
            {
                try { await session.DisposeAsync().ConfigureAwait(false); } catch { /* ignore */ }
            }
            _pool.Clear();
            _current = null;
        }
        finally
        {
            _gate.Release();
        }
    }
}
