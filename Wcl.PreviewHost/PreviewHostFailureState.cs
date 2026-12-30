namespace Wcl.PreviewHost;

internal enum PreviewHostState
{
    Starting,
    Running,
    Fatal,
    Stopped
}

/// <summary>One-way host lifecycle. A fatal UI failure permanently disables the preview session.</summary>
internal sealed class PreviewHostFailureState
{
    private int _state = (int)PreviewHostState.Starting;

    public PreviewHostState State => (PreviewHostState)Volatile.Read(ref _state);

    public bool TryMarkRunning() => Interlocked.CompareExchange(
        ref _state, (int)PreviewHostState.Running, (int)PreviewHostState.Starting)
        == (int)PreviewHostState.Starting;

    public bool TryEnterFatal()
    {
        while (true)
        {
            var current = Volatile.Read(ref _state);
            if (current is (int)PreviewHostState.Fatal or (int)PreviewHostState.Stopped)
                return false;
            if (Interlocked.CompareExchange(ref _state, (int)PreviewHostState.Fatal, current) == current)
                return true;
        }
    }

    public bool TryStop()
    {
        while (true)
        {
            var current = Volatile.Read(ref _state);
            if (current == (int)PreviewHostState.Stopped) return false;
            if (Interlocked.CompareExchange(ref _state, (int)PreviewHostState.Stopped, current) == current)
                return true;
        }
    }
}
