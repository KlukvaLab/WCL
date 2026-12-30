namespace Wcl.Runtime;

/// <summary>Live, typed DynamicResource expressions and their visual-scope subscriptions.</summary>
public partial class FrameworkElement
{
    private readonly List<IDynamicResourceExpression> _dynamicResourceExpressions = new();

    /// <summary>Creates a disposable expression that reapplies a resource when its value or scope changes.</summary>
    public IDisposable BindDynamicResource<T>(string key, Action<T> apply, IWclDispatcher? dispatcher = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(apply);
        var expression = new WclDynamicResourceExpression<T>(this, key, apply, dispatcher ?? WclInlineDispatcher.Instance);
        _dynamicResourceExpressions.Add(expression);
        RegisterBinding(expression);
        try
        {
            expression.RefreshScope();
            expression.Refresh(true);
            return expression;
        }
        catch
        {
            _dynamicResourceExpressions.Remove(expression);
            UnregisterBinding(expression);
            expression.Dispose();
            throw;
        }
    }

    private void OnWclResourceParentChanged() => RefreshDynamicResourceScopesRecursively(this);

    private static void RefreshDynamicResourceScopesRecursively(UIElement element)
    {
        if (element is FrameworkElement frameworkElement)
        {
            foreach (var expression in frameworkElement._dynamicResourceExpressions.ToArray())
                expression.RefreshScope();
        }

        foreach (var child in element.VisualChildren)
            RefreshDynamicResourceScopesRecursively(child);
    }

    private interface IDynamicResourceExpression : IDisposable
    {
        void RefreshScope();
        void Refresh(bool requireValue);
    }

    private sealed class WclDynamicResourceExpression<T> : IDynamicResourceExpression
    {
        private readonly FrameworkElement _owner;
        private readonly string _key;
        private readonly Action<T> _apply;
        private readonly IWclDispatcher _dispatcher;
        private readonly List<WclResourceDictionary> _observed = new();
        private readonly object _dispatchGate = new();
        private bool _hasValue;
        private T? _lastValue;
        private volatile bool _disposed;
        private bool _refreshPending;
        private bool _refreshing;
        private bool _refreshRequested;
        private int _dispatchGeneration;
        private const int MaxReentrantRefreshPasses = 32;

        public WclDynamicResourceExpression(FrameworkElement owner, string key, Action<T> apply, IWclDispatcher dispatcher)
        {
            _owner = owner;
            _key = key;
            _apply = apply;
            _dispatcher = dispatcher;
            _owner.ActualThemeChanged += OnThemeChanged;
        }

        public void RefreshScope()
        {
            lock (_dispatchGate)
            {
                if (_disposed) return;
                // Scope changes are processed synchronously by the Runtime owner and
                // supersede any queued notification from the previous scope.
                _dispatchGeneration++;
                _refreshPending = false;
            }
            foreach (var dictionary in _observed) dictionary.Changed -= OnDictionaryChanged;
            _observed.Clear();
            for (UIElement? current = _owner; current is not null; current = current.Parent)
            {
                if (current is FrameworkElement element)
                {
                    _observed.Add(element.Resources);
                    element.Resources.Changed += OnDictionaryChanged;
                }
            }
            Refresh(false);
        }

        public void Refresh(bool requireValue)
        {
            if (_disposed) return;
            if (_refreshing)
            {
                // Resource changes raised by application code during _apply are
                // coalesced and handled after the current callback returns.
                _refreshRequested = true;
                return;
            }

            _refreshing = true;
            try
            {
                var passes = 0;
                var requireValueThisPass = requireValue;
                do
                {
                    _refreshRequested = false;
                    if (_disposed) return;
                    if (!_owner.TryFindResource(_key, out var raw))
                    {
                        if (requireValueThisPass || !_hasValue)
                            throw new KeyNotFoundException($"Dynamic resource '{_key}' was not found.");
                    }
                    else
                    {
                        if (raw is not T typed)
                            throw new InvalidOperationException($"Dynamic resource '{_key}' has type {raw?.GetType().Name ?? "null"}; expected {typeof(T).Name}.");
                        if (!_hasValue || !EqualityComparer<T>.Default.Equals(_lastValue!, typed))
                        {
                            _apply(typed);
                            // Application code may dispose this expression reentrantly.
                            if (_disposed) return;
                            _lastValue = typed;
                            _hasValue = true;
                        }
                    }

                    requireValueThisPass = false;
                    if (_refreshRequested && ++passes >= MaxReentrantRefreshPasses)
                        throw new InvalidOperationException($"Dynamic resource '{_key}' did not stabilize after {MaxReentrantRefreshPasses} reentrant refreshes.");
                }
                while (_refreshRequested && !_disposed);
            }
            finally
            {
                _refreshRequested = false;
                _refreshing = false;
            }
        }

        private void OnThemeChanged(object? sender, WclThemeChangedEventArgs args) => ScheduleRefresh();
        private void OnDictionaryChanged(object? sender, EventArgs args) => ScheduleRefresh();

        private void ScheduleRefresh()
        {
            if (_dispatcher.CheckAccess())
            {
                Refresh(false);
                return;
            }

            int generation;
            lock (_dispatchGate)
            {
                if (_disposed || _refreshPending) return;
                _refreshPending = true;
                generation = _dispatchGeneration;
            }

            try
            {
                _dispatcher.Post(() =>
                {
                    lock (_dispatchGate)
                    {
                        if (_disposed || generation != _dispatchGeneration) return;
                        _refreshPending = false;
                    }
                    Refresh(false);
                });
            }
            catch
            {
                lock (_dispatchGate)
                {
                    if (generation == _dispatchGeneration) _refreshPending = false;
                }
                throw;
            }
        }

        public void Dispose()
        {
            lock (_dispatchGate)
            {
                if (_disposed) return;
                _disposed = true;
                _dispatchGeneration++;
                _refreshPending = false;
            }
            _owner.ActualThemeChanged -= OnThemeChanged;
            foreach (var dictionary in _observed) dictionary.Changed -= OnDictionaryChanged;
            _observed.Clear();
            _owner._dynamicResourceExpressions.Remove(this);
            _owner.UnregisterBinding(this);
        }
    }
}
