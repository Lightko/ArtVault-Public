namespace ArtVault.Desktop;

using ArtVault.Application.Paths;
using ArtVault.Desktop.Storage;
using ArtVault.Domain;

/// <summary>Cold-start / shell lifecycle states for hybrid Desktop.</summary>
public enum StartupState
{
    HostStarting = 0,
    HostReady = 1,
    WebViewInitializing = 2,
    DocumentLoading = 3,
    ClientReady = 4,
    ProfileAttaching = 5,
    SnapshotDelivered = 6,
    UiReady = 7,
    Failed = 8
}

/// <summary>
/// Thread-safe startup state machine. Generation is read from a single authoritative provider
/// (host ActiveProfileContext) — never kept as a second mutable copy.
/// </summary>
public sealed class StartupStateMachine
{
    private readonly object _gate = new();
    private readonly long _started = Environment.TickCount64;
    private readonly string _sessionId = Guid.NewGuid().ToString("N")[..12];
    private StartupState _state = StartupState.HostStarting;
    private Func<long>? _generationProvider;
    private long _fallbackGeneration;
    private string? _failReason;

    public string SessionId => _sessionId;
    public StartupState State { get { lock (_gate) return _state; } }

    /// <summary>Authoritative generation from host provider when bound; otherwise bootstrap fallback.</summary>
    public long Generation
    {
        get
        {
            lock (_gate)
            {
                return _generationProvider?.Invoke() ?? _fallbackGeneration;
            }
        }
    }

    public string? FailReason { get { lock (_gate) return _failReason; } }
    public bool IsUiReady => State == StartupState.UiReady;
    public bool IsFailed => State == StartupState.Failed;
    public bool HasGenerationProvider
    {
        get { lock (_gate) return _generationProvider is not null; }
    }

    /// <summary>Bind to host/session coordinator. After this, generation is never manually synced.</summary>
    public void BindGenerationProvider(Func<long> provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        lock (_gate) _generationProvider = provider;
    }

    /// <summary>Bootstrap-only fallback before the host provider is available.</summary>
    public void SetFallbackGeneration(long generation)
    {
        lock (_gate) _fallbackGeneration = generation;
    }

    public bool TryTransition(StartupState next, string detail = "")
    {
        lock (_gate)
        {
            if (_state == StartupState.Failed && next != StartupState.HostStarting)
                return false;
            if (_state == StartupState.UiReady && next is not (StartupState.Failed or StartupState.HostStarting))
                return false;

            if ((int)next < (int)_state && next != StartupState.Failed)
                return false;

            _state = next;
            if (next == StartupState.Failed)
                _failReason = detail;
            else if (next == StartupState.HostStarting)
                _failReason = null;

            LogLocked(detail);
            return true;
        }
    }

    public void Fail(string reason) => TryTransition(StartupState.Failed, reason);

    public bool IsCurrentGeneration(long generation)
    {
        var current = Generation;
        return generation == 0 || generation == current;
    }

    private void LogLocked(string detail)
    {
        var gen = _generationProvider?.Invoke() ?? _fallbackGeneration;
        var elapsed = Environment.TickCount64 - _started;
        var msg = $"startup-state {_state} session={_sessionId} gen={gen} elapsedMs={elapsed}"
                  + (string.IsNullOrWhiteSpace(detail) ? "" : " " + detail);
        StartupLog.Write(AppKind.ArtVault, "startup-state", msg);
    }
}
