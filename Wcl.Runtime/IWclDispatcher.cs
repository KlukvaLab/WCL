namespace Wcl.Runtime;

/// <summary>
/// Schedules work on the thread that owns a runtime object graph.
/// Implementations must preserve the ordering of posted actions.
/// </summary>
public interface IWclDispatcher
{
    /// <summary>Returns whether the caller is currently on the owning thread.</summary>
    bool CheckAccess();

    /// <summary>Schedules an action on the owning thread.</summary>
    void Post(Action action);
}

/// <summary>
/// Dispatcher for hosts that do not provide a synchronization mechanism.
/// Actions execute immediately on the calling thread; this does not provide
/// cross-thread marshaling or make runtime objects thread-safe.
/// </summary>
public sealed class WclInlineDispatcher : IWclDispatcher
{
    public static WclInlineDispatcher Instance { get; } = new();

    private WclInlineDispatcher() { }

    /// <inheritdoc />
    public bool CheckAccess() => true;

    /// <inheritdoc />
    public void Post(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        action();
    }
}
