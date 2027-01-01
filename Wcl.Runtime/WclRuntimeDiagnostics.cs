namespace Wcl.Runtime;

/// <summary>Severity of a non-fatal or fatal WCL runtime diagnostic.</summary>
public enum WclDiagnosticSeverity
{
    /// <summary>Informational diagnostic; behavior remains valid.</summary>
    Info,
    /// <summary>Potentially incorrect or incomplete behavior that does not prevent use.</summary>
    Warning,
    /// <summary>Invalid runtime configuration that cannot be used safely.</summary>
    Error
}

/// <summary>A stable, machine-readable diagnostic produced by the WCL runtime.</summary>
/// <param name="Code">Stable diagnostic identifier, suitable for filtering and tests.</param>
/// <param name="Severity">Diagnostic severity.</param>
/// <param name="Message">Human-readable explanation.</param>
/// <param name="Subject">Optional logical subject, such as a template part name.</param>
/// <param name="Exception">The exception associated with the failure, when available.</param>
/// <param name="Operation">The Runtime operation that failed.</param>
/// <param name="Path">The binding or resource path associated with the failure.</param>
/// <param name="SourceLocation">Optional source coordinates formatted by the host/parser boundary.</param>
public sealed record WclRuntimeDiagnostic(
    string Code,
    WclDiagnosticSeverity Severity,
    string Message,
    string? Subject = null,
    Exception? Exception = null,
    string? Operation = null,
    string? Path = null,
    string? SourceLocation = null);

/// <summary>Receives diagnostics emitted by a WCL Runtime instance.</summary>
public interface IWclRuntimeDiagnosticSink
{
    /// <summary>Receives one immutable diagnostic record.</summary>
    void Report(WclRuntimeDiagnostic diagnostic);
}

/// <summary>Dispatches diagnostics without allowing a host sink failure to escape into Runtime.</summary>
public static class WclRuntimeDiagnostics
{
    /// <summary>Reports a diagnostic; exceptions thrown by the host sink are deliberately contained.</summary>
    public static void ReportSafely(IWclRuntimeDiagnosticSink? sink, WclRuntimeDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (sink is null) return;
        try { sink.Report(diagnostic); }
        catch (Exception) { /* Diagnostics must never destabilize Runtime or the UI thread. */ }
    }
}

/// <summary>Stable diagnostic codes emitted by WCL Runtime.</summary>
public static class WclRuntimeDiagnosticCodes
{
    /// <summary>Runtime tree construction failed and the host must not show the partial tree.</summary>
    public const string RuntimeBuildFailed = "WCLBLD001";
    /// <summary>A Binding or DynamicResource was ignored by the legacy native BuildWindow path.</summary>
    public const string LegacyMarkupExtensionIgnored = "WCLBLD002";
    /// <summary>A required template part was not found.</summary>
    public const string MissingRequiredTemplatePart = "WCLTPL001";
    /// <summary>A template part did not match its declared runtime type.</summary>
    public const string TemplatePartTypeMismatch = "WCLTPL002";
    /// <summary>A template visual tree contains duplicate element names.</summary>
    public const string DuplicateTemplateName = "WCLTPL003";
    /// <summary>A template factory returned no visual root.</summary>
    public const string MissingTemplateRoot = "WCLTPL004";
    /// <summary>A binding source getter or path resolver threw while refreshing.</summary>
    public const string BindingSourceReadFailed = "WCLBND001";
    /// <summary>A TwoWay binding could not convert the target value to the source property type.</summary>
    public const string BindingConversionFailed = "WCLBND002";
    /// <summary>A TwoWay binding source getter or setter threw during write-back.</summary>
    public const string BindingWriteBackFailed = "WCLBND003";
    /// <summary>A caller-supplied binding access policy threw; access was denied.</summary>
    public const string BindingAccessPolicyFailed = "WCLBND004";
    /// <summary>A TwoWay binding repeatedly queued reentrant write-backs without stabilizing.</summary>
    public const string BindingWriteBackDidNotStabilize = "WCLBND005";
    /// <summary>A required dynamic resource could not be resolved.</summary>
    public const string DynamicResourceMissing = "WCLRES001";
    /// <summary>A dynamic resource value did not match the requested type.</summary>
    public const string DynamicResourceTypeMismatch = "WCLRES002";
    /// <summary>Applying a dynamic resource value to its target failed.</summary>
    public const string DynamicResourceApplyFailed = "WCLRES003";
    /// <summary>A dynamic resource callback repeatedly mutated its own resource.</summary>
    public const string DynamicResourceDidNotStabilize = "WCLRES004";
    /// <summary>An ItemsSource enumerable exceeded the bounded snapshot size.</summary>
    public const string ItemsSourceSnapshotTooLarge = "WCLITM001";
    /// <summary>An ItemsSource enumerable threw while a snapshot was being read.</summary>
    public const string ItemsSourceEnumerationFailed = "WCLITM002";
    /// <summary>A Measure pass failed or received invalid layout input.</summary>
    public const string LayoutMeasureFailed = "WCLLAY001";
    /// <summary>An Arrange pass failed or received invalid layout input.</summary>
    public const string LayoutArrangeFailed = "WCLLAY002";
    /// <summary>A completed Measure pass invalidated itself before it could become stable.</summary>
    public const string LayoutMeasureInvalidated = "WCLLAY003";
    /// <summary>An Arrange pass was skipped or invalidated because its Measure result was stale.</summary>
    public const string LayoutArrangeInvalidated = "WCLLAY004";
    /// <summary>A Grid child failed during one of its cell-measurement groups.</summary>
    public const string GridChildMeasureFailed = "WCLLAY005";
    /// <summary>A Grid child index was outside the defined track range and was clamped.</summary>
    public const string GridCellIndexClamped = "WCLLAY006";
    /// <summary>A Grid child row or column span extended beyond the defined tracks and was clamped.</summary>
    public const string GridCellSpanClamped = "WCLLAY007";
    /// <summary>A successful Measure pass and its resulting desired size.</summary>
    public const string LayoutMeasureTrace = "WCLLAY101";
    /// <summary>A successful Arrange pass and its resulting geometry.</summary>
    public const string LayoutArrangeTrace = "WCLLAY102";
    /// <summary>A Grid measure-group child constraint and desired-size trace.</summary>
    public const string GridMeasureGroupTrace = "WCLLAY103";
    /// <summary>A Grid track-resolution or child-slot trace.</summary>
    public const string GridTrackTrace = "WCLLAY104";
}


/// <summary>Controls how much layout detail is emitted by an attached diagnostic session.</summary>
public enum WclLayoutDiagnosticMode
{
    /// <summary>Report only invalid constraints, failed passes and suspicious invalidation results.</summary>
    FailuresOnly,
    /// <summary>Also report every Measure/Arrange pass and Grid cell/track calculation.</summary>
    Trace
}

/// <summary>Captures layout diagnostics for one WCL visual tree.</summary>
public sealed class WclLayoutDiagnosticSession : IDisposable
{
    private readonly FrameworkElement _root;
    private readonly IWclRuntimeDiagnosticSink _sink;
    private long _sequence;
    private bool _disposed;

    internal WclLayoutDiagnosticSession(FrameworkElement root, IWclRuntimeDiagnosticSink sink, WclLayoutDiagnosticMode mode)
    {
        _root = root;
        _sink = sink;
        Mode = mode;
    }

    /// <summary>Gets the detail level used by this session.</summary>
    public WclLayoutDiagnosticMode Mode { get; }

    internal bool IsTraceEnabled => !_disposed && Mode == WclLayoutDiagnosticMode.Trace;

    internal void Report(
        FrameworkElement element,
        string code,
        WclDiagnosticSeverity severity,
        string operation,
        string message,
        Exception? exception = null,
        string? subjectOverride = null)
    {
        if (_disposed || (severity == WclDiagnosticSeverity.Info && !IsTraceEnabled))
            return;

        var sequence = Interlocked.Increment(ref _sequence);
        var subject = subjectOverride ?? WclLayoutDiagnostics.GetElementPath(element);
        WclRuntimeDiagnostics.ReportSafely(_sink, new WclRuntimeDiagnostic(
            code,
            severity,
            $"layout#{sequence:D6} {message}",
            Subject: subject,
            Exception: exception,
            Operation: operation));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (ReferenceEquals(_root.LayoutDiagnosticSession, this))
            _root.LayoutDiagnosticSession = null;
    }
}

/// <summary>Attaches structured layout diagnostics to a WCL visual tree.</summary>
public static class WclLayoutDiagnostics
{
    /// <summary>Attaches one diagnostic session to a visual-tree root.</summary>
    public static WclLayoutDiagnosticSession Attach(
        FrameworkElement root,
        IWclRuntimeDiagnosticSink sink,
        WclLayoutDiagnosticMode mode = WclLayoutDiagnosticMode.FailuresOnly)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(sink);
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode));
        root.VerifyAccess();
        if (root.LayoutDiagnosticSession is not null)
            throw new InvalidOperationException("A layout diagnostic session is already attached to this visual-tree root.");
        var session = new WclLayoutDiagnosticSession(root, sink, mode);
        root.LayoutDiagnosticSession = session;
        return session;
    }

    internal static WclLayoutDiagnosticSession? Find(UIElement element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement && frameworkElement.LayoutDiagnosticSession is { } session)
                return session;
        }
        return null;
    }

    /// <summary>Returns whether verbose layout pass tracing is enabled for this element's tree.</summary>
    public static bool IsTraceEnabledFor(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return Find(element)?.IsTraceEnabled == true;
    }

    /// <summary>Reports a diagnostic associated with an element in an attached layout session.</summary>
    public static void Report(
        FrameworkElement element,
        string code,
        WclDiagnosticSeverity severity,
        string operation,
        string message,
        Exception? exception = null,
        string? subjectOverride = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        Find(element)?.Report(element, code, severity, operation, message, exception, subjectOverride);
    }

    /// <summary>Returns a stable visual-tree path containing type, optional name and child index.</summary>
    public static string GetElementPath(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.VerifyAccess();
        var parts = new Stack<string>();
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            var typeName = current.GetType().Name;
            var name = current is FrameworkElement frameworkElement && !string.IsNullOrWhiteSpace(frameworkElement.Name)
                ? $"#{frameworkElement.Name}"
                : string.Empty;
            var index = current.Parent is { } parent
                ? Array.IndexOf(parent.VisualChildren.ToArray(), current)
                : 0;
            parts.Push($"{typeName}{name}[{index}]");
        }
        return string.Join("/", parts);
    }

    /// <summary>Formats a WCL size for diagnostic messages, preserving infinity and NaN.</summary>
    public static string FormatSize(WclSize size) => $"{FormatNumber(size.Width)} × {FormatNumber(size.Height)}";

    /// <summary>Formats a WCL rectangle for diagnostic messages, preserving infinity and NaN.</summary>
    public static string FormatRect(WclRect rect) =>
        $"X={FormatNumber(rect.X)}, Y={FormatNumber(rect.Y)}, W={FormatNumber(rect.Width)}, H={FormatNumber(rect.Height)}";

    /// <summary>Formats a numeric layout value for diagnostic messages.</summary>
    public static string FormatNumber(double value) =>
        double.IsPositiveInfinity(value) ? "+∞" :
        double.IsNegativeInfinity(value) ? "-∞" :
        double.IsNaN(value) ? "NaN" :
        value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
