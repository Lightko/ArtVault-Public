namespace ArtVault.Host;

using ArtVault.Application.Abstractions;
using ArtVault.Application.Paths;
using ArtVault.Domain;

/// <summary>Current hybrid profile session + generation token (prevents cross-profile writes/cache mix).</summary>
public sealed class ActiveProfileContext
{
    private readonly object _gate = new();
    private IProfileSession? _session;
    private long _generation = 1;
    private string _diagnosticsDir = "";

    public ActiveProfileContext(
        IProfileSession initial,
        IReadOnlyList<string> allowedProfileIds,
        string appKind,
        IAppDataRootProvider? dataRoots = null)
    {
        _session = initial ?? throw new ArgumentNullException(nameof(initial));
        AllowedProfileIds = allowedProfileIds;
        AppKind = appKind;
        DataRoots = dataRoots;
        _diagnosticsDir = initial.Paths.LogsDir;
        initial.Paths.EnsureDirectories();
    }

    /// <summary>App kind token — production ArtVault always uses "artvault".</summary>
    public string AppKind { get; }

    public IReadOnlyList<string> AllowedProfileIds { get; }

    /// <summary>Available in the desktop app; null in isolated host tests.</summary>
    public IAppDataRootProvider? DataRoots { get; }

    public IProfileSession Session
    {
        get
        {
            lock (_gate)
            {
                return _session ?? throw new InvalidOperationException("No active profile session.");
            }
        }
    }

    public long Generation
    {
        get { lock (_gate) return _generation; }
    }

    internal (IProfileSession Session, long Generation) Capture()
    {
        lock (_gate)
        {
            return (_session ?? throw new InvalidOperationException("No active profile session."), _generation);
        }
    }

    public string ProfileId => Session.ProfileId;

    public string DiagnosticsDir
    {
        get { lock (_gate) return _diagnosticsDir; }
    }

    public bool IsAllowed(string profileId) =>
        AllowedProfileIds.Any(id => string.Equals(id, profileId, StringComparison.Ordinal));

    public string ThemeHint => ThemeHintFor(ProfileId);

    internal static string ThemeHintFor(string profileId) => profileId switch
    {
        ProfileIds.Mode16 => "mode16",
        ProfileIds.Mode18 => "mode18",
        _ => "classic"
    };

    public string ExportFilePrefix => ExportFilePrefixFor(ProfileId);

    internal static string ExportFilePrefixFor(string profileId) => profileId switch
    {
        ProfileIds.Mode16 => "artvault16",
        ProfileIds.Mode18 => "artvault18",
        _ => "artvault"
    };

    public string DisplayName => ProfileIds.DisplayName(ProfileId);

    /// <summary>Replace session after ProfileManager switch. Caller disposes previous session.</summary>
    public long Attach(IProfileSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!IsAllowed(session.ProfileId))
            throw new InvalidOperationException($"Profile '{session.ProfileId}' is not allowed in this app.");

        lock (_gate)
        {
            _session = session;
            _generation++;
            _diagnosticsDir = session.Paths.LogsDir;
            session.Paths.EnsureDirectories();
            return _generation;
        }
    }

    public bool MatchesGeneration(long gen)
    {
        lock (_gate) return gen == _generation;
    }
}
