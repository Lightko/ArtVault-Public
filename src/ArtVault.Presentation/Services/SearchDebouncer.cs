namespace ArtVault.Presentation.Services;

public sealed class SearchDebouncer : IDisposable
{
    private readonly TimeSpan _delay;
    private CancellationTokenSource? _cts;
    private readonly object _gate = new();

    public SearchDebouncer(TimeSpan delay) => _delay = delay;

    public async Task DebounceAsync(Func<CancellationToken, Task> action, CancellationToken outerCt = default)
    {
        CancellationTokenSource linked;
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
            linked = _cts;
        }

        try
        {
            await Task.Delay(_delay, linked.Token).ConfigureAwait(false);
            await action(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            // superseded
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }
    }

    public void Dispose() => Cancel();
}
