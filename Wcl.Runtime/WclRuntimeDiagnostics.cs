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
}
