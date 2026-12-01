namespace ArtVault.Presentation.Navigation;

public sealed class NavigationHistory
{
    private readonly Stack<NavigationFrame> _stack = new();
    private const int MaxDepth = 30;

    public void Push(NavigationFrame frame)
    {
        _stack.Push(frame);
        while (_stack.Count > MaxDepth)
        {
            var items = _stack.ToArray();
            _stack.Clear();
            for (var i = items.Length - 2; i >= 0; i--)
                _stack.Push(items[i]);
        }
    }

    public bool TryPop(out NavigationFrame frame)
    {
        if (_stack.Count == 0)
        {
            frame = default!;
            return false;
        }

        frame = _stack.Pop();
        return true;
    }

    public void Clear() => _stack.Clear();
}
