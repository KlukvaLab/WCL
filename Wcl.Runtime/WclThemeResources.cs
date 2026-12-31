using System.Runtime.ExceptionServices;

namespace Wcl.Runtime;

/// <summary>Live, typed DynamicResource expressions and their visual-scope subscriptions.</summary>
public partial class FrameworkElement
{
    private readonly List<IDynamicResourceExpression> _dynamicResourceExpressions = new();

    /// <summary>Creates a disposable expression that reapplies a resource when its value or scope changes.</summary>
    public IDisposable BindDynamicResource<T>(string key, Action<T> apply, IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null, string? sourceLocation = null) =>
        BindDynamicResourceCore(key, apply, hasFallback: false, fallbackValue: default,
            dispatcher, diagnosticSink, sourceLocation);

    /// <summary>
    /// Creates a live resource expression that applies <paramref name="fallbackValue"/>
    /// whenever the resource is absent. This is intended for optional localization entries.
    /// </summary>
    public IDisposable BindDynamicResourceWithFallback<T>(string key, T fallbackValue, Action<T> apply,
        IWclDispatcher? dispatcher = null, IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null) =>
        BindDynamicResourceCore(key, apply, hasFallback: true, fallbackValue,
            dispatcher, diagnosticSink, sourceLocation);

    private IDisposable BindDynamicResourceCore<T>(string key, Action<T> apply, bool hasFallback, T? fallbackValue,
        IWclDispatcher? dispatcher, IWclRuntimeDiagnosticSink? diagnosticSink, string? sourceLocation)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(apply);
        var expression = new WclDynamicResourceExpression<T>(this, key, apply,
            hasFallback, fallbackValue, dispatcher ?? WclInlineDispatcher.Instance, diagnosticSink, sourceLocation);
        _dynamicResourceExpressions.Add(expression);
        RegisterBinding(expression);
        try
        {
            expression.RefreshScope();
            expression.Refresh(!hasFallback);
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
        private readonly IWclRuntimeDiagnosticSink? _diagnosticSink;
        private readonly string? _sourceLocation;
        private readonly bool _hasFallback;
        private readonly T? _fallbackValue;
        private readonly List<WclResourceDictionary> _observed = new();
        private readonly object _dispatchGate = new();
        private bool _hasValue;
        private T? _lastValue;
        private volatile bool _disposed;
        private bool _refreshPending;
        private long _pendingRefreshRevision;
        private bool _refreshing;
        private bool _refreshRequested;
        private int _dispatchGeneration;
        private const int MaxReentrantRefreshPasses = 32;

        public WclDynamicResourceExpression(FrameworkElement owner, string key, Action<T> apply,
            bool hasFallback, T? fallbackValue, IWclDispatcher dispatcher,
            IWclRuntimeDiagnosticSink? diagnosticSink, string? sourceLocation)
        {
            _owner = owner;
            _key = key;
            _apply = apply;
            _hasFallback = hasFallback;
            _fallbackValue = fallbackValue;
            _dispatcher = dispatcher;
            _diagnosticSink = diagnosticSink;
            _sourceLocation = sourceLocation;
            _owner.ActualThemeChanged += OnThemeChanged;
        }

        public void RefreshScope()
        {
            _owner.VerifyAccess();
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
            _owner.VerifyAccess();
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
                        if (_hasFallback)
                        {
                            ApplyValue(_fallbackValue!);
                        }
                        else
                        {
                            var exception = new KeyNotFoundException($"Dynamic resource '{_key}' was not found.");
                            ReportDiagnostic(WclRuntimeDiagnosticCodes.DynamicResourceMissing,
                                requireValueThisPass || !_hasValue ? WclDiagnosticSeverity.Error : WclDiagnosticSeverity.Warning,
                                exception.Message, "ResourceLookup", exception);
                            if (requireValueThisPass || !_hasValue) throw exception;
                        }
                    }
                    else if (raw is not T typed)
                    {
                        var exception = new InvalidOperationException($"Dynamic resource '{_key}' has type {raw?.GetType().Name ?? "null"}; expected {typeof(T).Name}.");
                        ReportDiagnostic(WclRuntimeDiagnosticCodes.DynamicResourceTypeMismatch,
                            requireValueThisPass || !_hasValue ? WclDiagnosticSeverity.Error : WclDiagnosticSeverity.Warning,
                            exception.Message, "ResourceTypeCheck", exception);
                        if (_hasFallback)
                            ApplyValue(_fallbackValue!);
                        else if (requireValueThisPass || !_hasValue)
                            throw exception;
                    }
                    else
                    {
                        ApplyValue(typed);
                    }

                    requireValueThisPass = false;
                    if (_refreshRequested && ++passes >= MaxReentrantRefreshPasses)
                    {
                        var exception = new InvalidOperationException($"Dynamic resource '{_key}' did not stabilize after {MaxReentrantRefreshPasses} reentrant refreshes.");
                        ReportDiagnostic(WclRuntimeDiagnosticCodes.DynamicResourceDidNotStabilize,
                            WclDiagnosticSeverity.Error, exception.Message, "ReentrantRefresh", exception);
                        throw exception;
                    }
                }
                while (_refreshRequested && !_disposed);
            }
            finally
            {
                _refreshRequested = false;
                _refreshing = false;
            }
        }

        private void ApplyValue(T value)
        {
            // A diagnostic callback or another application-controlled callback may
            // dispose the expression before a fallback/value application resumes.
            if (_disposed) return;
            if (_hasValue && EqualityComparer<T>.Default.Equals(_lastValue!, value)) return;
            try
            {
                _apply(value);
            }
            catch (Exception exception)
            {
                ReportDiagnostic(WclRuntimeDiagnosticCodes.DynamicResourceApplyFailed,
                    WclDiagnosticSeverity.Error,
                    $"Applying dynamic resource '{_key}' failed.", "ResourceApply", exception);
                throw;
            }
            // Application code may dispose this expression reentrantly.
            if (_disposed) return;
            _lastValue = value;
            _hasValue = true;
        }

        private void ReportDiagnostic(string code, WclDiagnosticSeverity severity, string message,
            string operation, Exception? exception = null) =>
            WclRuntimeDiagnostics.ReportSafely(_diagnosticSink, new WclRuntimeDiagnostic(
                code, severity, message, _key, exception, operation, _key, _sourceLocation));

        private void OnThemeChanged(object? sender, WclThemeChangedEventArgs args) => ScheduleRefresh();
        private void OnDictionaryChanged(object? sender, EventArgs args) => ScheduleRefresh();

        private void ScheduleRefresh()
        {
            if (_owner.CheckAccess() && _dispatcher.CheckAccess())
            {
                Refresh(false);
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
                generation = _dispatchGeneration;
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
                            if (_disposed || generation != _dispatchGeneration || !_refreshPending) return;
                            _refreshPending = false;
                        }
                        Refresh(false);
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
                    if (generation == _dispatchGeneration && !_disposed && _refreshPending)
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

        public void Dispose()
        {
            _owner.VerifyAccess();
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
