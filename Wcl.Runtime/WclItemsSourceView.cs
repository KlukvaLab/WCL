using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Wcl.Runtime;

public sealed class WclItemsSourceViewChangedEventArgs(
    IReadOnlyList<object?> previousItems, IReadOnlyList<object?> currentItems) : EventArgs
{
    public IReadOnlyList<object?> PreviousItems { get; } = previousItems;
    public IReadOnlyList<object?> CurrentItems { get; } = currentItems;
}

/// <summary>
/// Backend-neutral snapshot and display projection for controls backed by ItemsSource.
/// Selection and control-specific item wrappers remain the responsibility of each control.
/// Source replacement and snapshot reads are owner-thread operations. Collection and item
/// notifications are refreshed on the injected dispatcher; the source itself must not be
/// concurrently mutated while a snapshot is being enumerated.
/// </summary>
public sealed class WclItemsSourceView : IDisposable
{
    private IEnumerable? _itemsSource;
    private INotifyCollectionChanged? _observedSource;
    private NotifyCollectionChangedEventHandler? _observedSourceHandler;
    private readonly Dictionary<INotifyPropertyChanged, ItemPropertySubscription> _observedItems =
        new(ReferenceEqualityComparer.Instance);
    private IReadOnlyList<object?> _sourceItems = Array.Empty<object?>();
    private IReadOnlyList<string> _displayValues = Array.Empty<string>();
    private string _displayMemberPath = string.Empty;
    private volatile bool _disposed;
    private readonly IWclDispatcher _dispatcher;
    private readonly IWclRuntimeDiagnosticSink? _diagnosticSink;
    private readonly string? _sourceLocation;
    private readonly object _dispatchGate = new();
    private int _generation;
    private long _sourceMutationVersion;
    private bool _refreshPending;
    private long _pendingRefreshRevision;
    private bool _updatingItemSubscriptions;
    private bool _disposeItemSubscriptionsPending;
    private bool _settingSnapshot;
    private bool _hasPendingSnapshot;
    private IEnumerable<object?>? _pendingSnapshotItems;
    private bool _raisingChanged;
    private readonly Queue<WclItemsSourceViewChangedEventArgs> _pendingChanged = new();
    private const int MaximumSnapshotItems = 100_000;
    private const int MaximumReentrantSnapshotPasses = 32;
    private readonly Thread _ownerThread = Thread.CurrentThread;

    public WclItemsSourceView(
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
    {
        _dispatcher = dispatcher ?? WclInlineDispatcher.Instance;
        _diagnosticSink = diagnosticSink;
        _sourceLocation = sourceLocation;
    }

    /// <summary>Returns whether the current thread is the owner of the view snapshot.</summary>
    public bool CheckAccess() => ReferenceEquals(Thread.CurrentThread, _ownerThread);

    /// <summary>Rejects access outside the thread that owns the view snapshot.</summary>
    public void VerifyAccess()
    {
        if (!CheckAccess())
            throw new InvalidOperationException(
                $"'{nameof(WclItemsSourceView)}' can only be accessed from its owning thread " +
                $"({_ownerThread.ManagedThreadId}); current thread is {Thread.CurrentThread.ManagedThreadId}.");
    }

    private EventHandler<WclItemsSourceViewChangedEventArgs>? _changed;
    public event EventHandler<WclItemsSourceViewChangedEventArgs>? Changed
    {
        add { VerifyAccess(); _changed += value; }
        remove { VerifyAccess(); _changed -= value; }
    }

    public IEnumerable? ItemsSource
    {
        get { VerifyAccess(); return _itemsSource; }
        set
        {
            VerifyAccess();
            ThrowIfDisposed();
            if (ReferenceEquals(_itemsSource, value)) return;
            var requestVersion = ++_sourceMutationVersion;
            InvalidatePendingRefresh();
            DetachObservedSource();
            // A custom remove accessor may synchronously install another source.
            // The re-entrant (later) request wins; do not overwrite its subscription.
            if (_disposed || requestVersion != _sourceMutationVersion) return;
            _itemsSource = value;
            if (value is INotifyCollectionChanged notifying)
            {
                _observedSource = notifying;
                NotifyCollectionChangedEventHandler? handler = null;
                handler = (sender, args) => OnCollectionChanged(notifying, handler!, sender, args);
                _observedSourceHandler = handler;
                var subscriptionFailed = false;
                try
                {
                    notifying.CollectionChanged += handler;
                }
                catch (Exception)
                {
                    // A custom collection can reject subscriptions after partially
                    // attaching. Only detach this attempt; a reentrant source replacement
                    // may already have installed a different active collection.
                    if (ReferenceEquals(_observedSource, notifying) &&
                        ReferenceEquals(_observedSourceHandler, handler))
                    {
                        DetachObservedSource();
                        subscriptionFailed = true;
                    }
                    else
                    {
                        try { notifying.CollectionChanged -= handler; }
                        catch (Exception) { /* Stale attachment tokens are ignored by the callback. */ }
                        return;
                    }
                }

                // The add accessor is application code and may synchronously dispose
                // this view or replace ItemsSource before it actually stores the handler.
                // Remove the just-completed stale attachment after control returns.
                if (!subscriptionFailed && (_disposed || requestVersion != _sourceMutationVersion ||
                    !ReferenceEquals(_observedSource, notifying) ||
                    !ReferenceEquals(_observedSourceHandler, handler)))
                {
                    try { notifying.CollectionChanged -= handler; }
                    catch (Exception) { /* A rejected removal leaves an inert stale token. */ }
                    return;
                }
            }
            Refresh();
        }
    }

    public string DisplayMemberPath
    {
        get { VerifyAccess(); return _displayMemberPath; }
        set
        {
            VerifyAccess();
            ThrowIfDisposed();
            value ??= string.Empty;
            if (string.Equals(_displayMemberPath, value, StringComparison.Ordinal)) return;
            _displayMemberPath = value;
            Refresh();
        }
    }

    public IReadOnlyList<object?> SourceItems { get { VerifyAccess(); return _sourceItems; } }
    public IReadOnlyList<string> DisplayValues { get { VerifyAccess(); return _displayValues; } }

    /// <summary>Replaces the current source with a static snapshot and detaches collection notifications.</summary>
    public void SetStaticItems(IEnumerable<object?> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        VerifyAccess();
        ThrowIfDisposed();
        var requestVersion = ++_sourceMutationVersion;
        InvalidatePendingRefresh();
        DetachObservedSource();
        if (_disposed || requestVersion != _sourceMutationVersion) return;
        _itemsSource = null;
        SetSnapshot(items);
    }

    public void Dispose()
    {
        VerifyAccess();
        lock (_dispatchGate)
        {
            if (_disposed) return;
            _disposed = true;
            _sourceMutationVersion++;
            _generation++;
            _refreshPending = false;
        }
        DetachObservedSource();
        if (_updatingItemSubscriptions)
            _disposeItemSubscriptionsPending = true;
        else
            DetachObservedItems();
        _itemsSource = null;
        _sourceItems = Array.Empty<object?>();
        _displayValues = Array.Empty<string>();
        _pendingChanged.Clear();
        _changed = null;
    }

    private void OnCollectionChanged(
        INotifyCollectionChanged source,
        NotifyCollectionChangedEventHandler handler,
        object? sender,
        NotifyCollectionChangedEventArgs args)
    {
        // A custom remove accessor may throw and leave an old delegate installed.
        // A per-attachment delegate identity prevents it becoming active again if
        // the same source instance is assigned later.
        if (_disposed || !ReferenceEquals(sender, source) ||
            !ReferenceEquals(source, _observedSource) || !ReferenceEquals(handler, _observedSourceHandler))
            return;
        ScheduleRefresh();
    }

    private void ScheduleRefresh()
    {
        if (CheckAccess() && _dispatcher.CheckAccess())
        {
            InvalidatePendingRefresh();
            Refresh();
            return;
        }

        int generation;
        long postRevision;
        lock (_dispatchGate)
        {
            if (_disposed) return;
            postRevision = ++_pendingRefreshRevision;
            if (_refreshPending) return;
            _refreshPending = true;
            generation = _generation;
        }

        PostPendingRefresh(generation, postRevision);
    }

    private void PostPendingRefresh(int generation, long postRevision)
    {
        Exception? firstFailure = null;
        while (true)
        {
            Exception? failure = null;
            try
            {
                _dispatcher.Post(() =>
                {
                    lock (_dispatchGate)
                    {
                        if (generation != _generation || _disposed || !_refreshPending) return;
                        _refreshPending = false;
                    }
                    Refresh();
                });
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (failure is null)
            {
                if (firstFailure is not null)
                    ExceptionDispatchInfo.Capture(firstFailure).Throw();
                return;
            }

            firstFailure ??= failure;
            var retry = false;
            lock (_dispatchGate)
            {
                if (generation == _generation && !_disposed && _refreshPending)
                {
                    if (_pendingRefreshRevision != postRevision)
                    {
                        postRevision = _pendingRefreshRevision;
                        retry = true;
                    }
                    else
                    {
                        _refreshPending = false;
                    }
                }
            }

            if (retry) continue;
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
            return;
        }
    }

    private void InvalidatePendingRefresh()
    {
        lock (_dispatchGate)
        {
            _generation++;
            _refreshPending = false;
        }
    }

    private void Refresh()
    {
        VerifyAccess();
        if (_disposed) return;
        SetSnapshot(_itemsSource is null ? Array.Empty<object?>() : _itemsSource.Cast<object?>());
    }

    private void DetachObservedSource()
    {
        var source = _observedSource;
        var handler = _observedSourceHandler;
        _observedSource = null;
        _observedSourceHandler = null;
        if (source is null || handler is null) return;
        try { source.CollectionChanged -= handler; }
        catch (Exception) { /* Custom event accessors may refuse removal; stale senders are ignored. */ }
    }

    private void DetachObservedItems()
    {
        var subscriptions = _observedItems.Values.ToArray();
        _observedItems.Clear();
        foreach (var subscription in subscriptions)
        {
            // Disable the callback before invoking an application-defined remove accessor.
            // If removal is rejected or a delegate is already in flight, it stays inert.
            subscription.Deactivate();
            try { subscription.Detach(); }
            catch (Exception) { /* Continue releasing the remaining source-item observers. */ }
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(WclItemsSourceView));
    }

    private void SetSnapshot(IEnumerable<object?> items)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(items);
        if (_disposed) return;

        // Display getters and custom event accessors are application code. If they
        // synchronously replace the source, serialize that request after the current
        // snapshot instead of allowing nested projection to overwrite half its state.
        if (_settingSnapshot)
        {
            _pendingSnapshotItems = items;
            _hasPendingSnapshot = true;
            return;
        }

        _settingSnapshot = true;
        try
        {
            var nextItems = items;
            for (var pass = 0; ; pass++)
            {
                _hasPendingSnapshot = false;
                ApplySnapshot(nextItems);
                if (_disposed || !_hasPendingSnapshot) break;
                if (pass + 1 >= MaximumReentrantSnapshotPasses)
                    throw new InvalidOperationException(
                        $"ItemsSource snapshot did not stabilize after {MaximumReentrantSnapshotPasses} reentrant refreshes.");
                nextItems = _pendingSnapshotItems!;
            }
        }
        finally
        {
            _settingSnapshot = false;
            _hasPendingSnapshot = false;
            _pendingSnapshotItems = null;
        }
    }

    private void ApplySnapshot(IEnumerable<object?> items)
    {
        VerifyAccess();
        if (_disposed) return;

        object?[] source;
        try
        {
            var snapshot = new List<object?>();
            foreach (var item in items)
            {
                if (snapshot.Count >= MaximumSnapshotItems)
                {
                    ReportSnapshotDiagnostic(
                        WclRuntimeDiagnosticCodes.ItemsSourceSnapshotTooLarge,
                        $"ItemsSource contains more than the supported {MaximumSnapshotItems} items; the previous snapshot was kept.",
                        operation: "EnumerateItemsSource");
                    return;
                }
                snapshot.Add(item);
            }
            source = snapshot.ToArray();
        }
        catch (Exception exception)
        {
            // Enumerators belong to application code and may throw or mutate while
            // being read. Keep the last known-good snapshot and make the failure observable.
            ReportSnapshotDiagnostic(
                WclRuntimeDiagnosticCodes.ItemsSourceEnumerationFailed,
                "ItemsSource enumeration failed; the previous snapshot was kept.",
                operation: "EnumerateItemsSource",
                exception: exception);
            return;
        }

        // Compute display values before publishing either half of the new snapshot.
        // A getter may re-enter SetSnapshot; its request is queued by the outer frame.
        var displayMemberPath = _displayMemberPath;
        var displayValues = source.Select(item => ResolveDisplayValue(item, displayMemberPath)).ToArray();
        if (_disposed) return;

        // Event accessors are application code and may synchronously raise the event
        // while a handler is being detached or attached. The snapshot is about to be
        // rebuilt from the current source, so owner-thread notifications in this window
        // are already represented by the upcoming projection and must not re-enter it.
        _updatingItemSubscriptions = true;
        try
        {
            DetachObservedItems();
            foreach (var item in source.OfType<INotifyPropertyChanged>())
            {
                if (_disposed) break;
                if (_observedItems.ContainsKey(item)) continue;
                var subscription = new ItemPropertySubscription(this, item);
                _observedItems.Add(item, subscription);
                try
                {
                    subscription.Attach();
                }
                catch (Exception)
                {
                    _observedItems.Remove(item);
                    subscription.Deactivate();
                    try { subscription.Detach(); }
                    catch (Exception) { /* A failing custom event accessor must not abort the item snapshot. */ }
                }
            }
        }
        finally
        {
            _updatingItemSubscriptions = false;
            if (_disposeItemSubscriptionsPending)
            {
                _disposeItemSubscriptionsPending = false;
                DetachObservedItems();
            }
        }

        if (_disposed) return;
        var previous = _sourceItems;
        _sourceItems = Array.AsReadOnly(source);
        _displayValues = Array.AsReadOnly(displayValues);
        RaiseChanged(new WclItemsSourceViewChangedEventArgs(previous, _sourceItems));
    }

    private void ReportSnapshotDiagnostic(
        string code,
        string message,
        string operation,
        Exception? exception = null) =>
        WclRuntimeDiagnostics.ReportSafely(_diagnosticSink, new WclRuntimeDiagnostic(
            code,
            WclDiagnosticSeverity.Warning,
            message,
            Subject: nameof(ItemsSource),
            Exception: exception,
            Operation: operation,
            SourceLocation: _sourceLocation));

    private void RaiseChanged(WclItemsSourceViewChangedEventArgs args)
    {
        VerifyAccess();
        if (_disposed) return;
        _pendingChanged.Enqueue(args);
        if (_raisingChanged) return;

        _raisingChanged = true;
        try
        {
            while (!_disposed && _pendingChanged.TryDequeue(out var pendingArgs))
            {
                // Snapshot the invocation list for this transition. Reentrant changes
                // are queued until every subscriber has observed the current transition.
                var handlers = _changed?.GetInvocationList();
                if (handlers is null) continue;
                foreach (var callback in handlers)
                {
                    if (_disposed) break;
                    ((EventHandler<WclItemsSourceViewChangedEventArgs>)callback)(this, pendingArgs);
                }
            }
        }
        catch
        {
            _pendingChanged.Clear();
            throw;
        }
        finally
        {
            _raisingChanged = false;
        }
    }

    private void OnItemPropertyChanged(ItemPropertySubscription subscription, object? sender, PropertyChangedEventArgs args)
    {
        if (_disposed || !subscription.IsActive || !ReferenceEquals(sender, subscription.Item)) return;
        // Notifications raised synchronously by custom add/remove accessors while
        // rebuilding the observer set are already covered by the snapshot being built.
        if (_updatingItemSubscriptions && _dispatcher.CheckAccess()) return;
        ScheduleRefresh();
    }

    private sealed class ItemPropertySubscription
    {
        private readonly WeakReference<WclItemsSourceView> _owner;
        private readonly PropertyChangedEventHandler _handler;
        private volatile bool _isActive = true;

        public ItemPropertySubscription(WclItemsSourceView owner, INotifyPropertyChanged item)
        {
            _owner = new WeakReference<WclItemsSourceView>(owner);
            Item = item;
            _handler = OnPropertyChanged;
        }

        public INotifyPropertyChanged Item { get; }
        public bool IsActive => _isActive;
        public void Attach() => Item.PropertyChanged += _handler;
        public void Deactivate() => _isActive = false;
        public void Detach() => Item.PropertyChanged -= _handler;

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (!_isActive || !_owner.TryGetTarget(out var owner)) return;
            owner.OnItemPropertyChanged(this, sender, args);
        }
    }

    private string ResolveDisplayValue(object? item, string displayMemberPath)
    {
        if (item is null) return string.Empty;
        if (string.IsNullOrWhiteSpace(displayMemberPath))
        {
            try { return item.ToString() ?? string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        var segments = displayMemberPath.Split('.');
        if (displayMemberPath.Length > 2_048 || segments.Length > 32 ||
            segments.Any(segment => segment.Length == 0))
            return string.Empty;

        object? value = item;
        foreach (var segment in segments)
        {
            if (value is null) break;
            var property = WclReflectionPropertyResolver.FindPublicInstanceProperty(value.GetType(), segment);
            if (property?.GetMethod is not { IsPublic: true } || property.GetIndexParameters().Length != 0)
                return string.Empty;
            try
            {
                value = property.GetValue(value);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
        try { return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty; }
        catch (Exception) { return string.Empty; }
    }
}
