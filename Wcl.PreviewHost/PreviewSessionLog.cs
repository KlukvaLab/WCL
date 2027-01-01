using System.Text;
using Wcl.Runtime;

namespace Wcl.PreviewHost;

/// <summary>Thread-safe per-process log. A writable fallback is selected if the app directory is read-only.</summary>
internal sealed class PreviewSessionLog : IWclRuntimeDiagnosticSink, IDisposable
{
    private readonly object _gate = new();
    private readonly StreamWriter? _writer;
    private bool _disposed;

    private PreviewSessionLog(StreamWriter? writer, string? path, Exception? initializationError)
    {
        _writer = writer;
        Path = path;
        if (initializationError is not null)
            Write("WARN", "Could not create a log beside the application; using a fallback location.", initializationError);
        if (path is null)
            Console.Error.WriteLine("WCL Preview: no writable log location is available; diagnostics will be written to stderr.");
        else
            Write("INFO", $"Session started. Log: {path}");
    }

    public string? Path { get; }

    public static PreviewSessionLog Create()
    {
        var candidates = new[]
        {
            System.IO.Path.Combine(AppContext.BaseDirectory, "Logs"),
            GetUserLogDirectory(),
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "WCL", "PreviewHost", "Logs")
        };
        return CreateForDirectories(candidates);
    }

    internal static PreviewSessionLog CreateForDirectories(IEnumerable<string> directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        var fileName = $"wcl-preview-{DateTimeOffset.Now:yyyyMMdd-HHmmss-fffffff}-{Environment.ProcessId}-{Guid.NewGuid():N}.log";
        var candidates = directories
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Exception? lastError = null;
        foreach (var directory in candidates)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var path = System.IO.Path.Combine(directory, fileName);
                var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
                return new PreviewSessionLog(new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true }, path, lastError);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                lastError = exception;
            }
        }

        return new PreviewSessionLog(null, null, lastError);
    }

    private static string GetUserLogDirectory()
    {
        if (OperatingSystem.IsLinux())
        {
            var stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
            if (!string.IsNullOrWhiteSpace(stateHome) && System.IO.Path.IsPathFullyQualified(stateHome))
                return System.IO.Path.Combine(stateHome, "wcl", "preview-host", "logs");

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return System.IO.Path.Combine(home, ".local", "state", "wcl", "preview-host", "logs");
        }

        var localAppData = Environment.GetFolderPath(
            OperatingSystem.IsWindows()
                ? Environment.SpecialFolder.LocalApplicationData
                : Environment.SpecialFolder.ApplicationData);
        return System.IO.Path.Combine(localAppData, "WCL", "PreviewHost", "Logs");
    }

    public void Report(WclRuntimeDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        var details = new StringBuilder()
            .Append(diagnostic.Code).Append(" [").Append(diagnostic.Severity).Append("]: ")
            .Append(diagnostic.Message);
        if (diagnostic.Subject is not null) details.Append(" | subject: ").Append(diagnostic.Subject);
        if (diagnostic.Operation is not null) details.Append(" | operation: ").Append(diagnostic.Operation);
        if (diagnostic.Path is not null) details.Append(" | path: ").Append(diagnostic.Path);
        if (diagnostic.SourceLocation is not null) details.Append(" | source: ").Append(diagnostic.SourceLocation);
        if (diagnostic.Exception is not null) details.AppendLine().Append(diagnostic.Exception);
        var level = diagnostic.Severity switch
        {
            WclDiagnosticSeverity.Info => "INFO",
            WclDiagnosticSeverity.Warning => "WARN",
            WclDiagnosticSeverity.Error => "ERROR",
            _ => "INFO"
        };
        Write(level, details.ToString());
    }

    public void Write(string level, string message, Exception? exception = null)
    {
        var entry = $"[{DateTimeOffset.Now:O}] [{level}] {message}";
        if (exception is not null) entry += Environment.NewLine + exception;
        lock (_gate)
        {
            if (_disposed) return;
            if (_writer is not null)
            {
                try { _writer.WriteLine(entry); }
                catch (Exception writeError) when (writeError is IOException or ObjectDisposedException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine(entry);
                    Console.Error.WriteLine($"WCL Preview log write failed: {writeError.Message}");
                }
            }
            else
            {
                Console.Error.WriteLine(entry);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _writer?.Dispose();
        }
    }
}
