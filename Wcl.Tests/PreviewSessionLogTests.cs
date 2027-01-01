using Wcl.PreviewHost;
using Xunit;

namespace Wcl.Tests;

public sealed class PreviewSessionLogTests
{
    [Fact]
    public void UsesNextWritableDirectoryWhenEarlierCandidateIsNotADirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "wcl-log-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var blockingFile = Path.Combine(root, "not-a-directory");
        File.WriteAllText(blockingFile, "block");
        var fallbackDirectory = Path.Combine(root, "fallback");

        try
        {
            using var log = PreviewSessionLog.CreateForDirectories([blockingFile, fallbackDirectory]);
            Assert.NotNull(log.Path);
            Assert.StartsWith(fallbackDirectory, log.Path!, StringComparison.Ordinal);
            log.Write("TEST", "fallback selected");
            log.Dispose();

            var contents = File.ReadAllText(log.Path!);
            Assert.Contains("Session started", contents, StringComparison.Ordinal);
            Assert.Contains("fallback selected", contents, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void RuntimeDiagnosticsPreserveSeveritySubjectOperationAndException()
    {
        var root = Path.Combine(Path.GetTempPath(), "wcl-log-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var log = PreviewSessionLog.CreateForDirectories([root]);
            log.Report(new Wcl.Runtime.WclRuntimeDiagnostic(
                "WCLLAY101", Wcl.Runtime.WclDiagnosticSeverity.Info, "Measure completed",
                Subject: "WclGrid#Root[0]/WclTextBlock#Title[0]", Operation: "Measure"));
            log.Report(new Wcl.Runtime.WclRuntimeDiagnostic(
                "WCLLAY006", Wcl.Runtime.WclDiagnosticSeverity.Warning, "Cell index clamped",
                Subject: "WclGrid#Root[0]/WclTextBlock#Title[0]", Operation: "Grid.Measure.CreateCell"));
            log.Report(new Wcl.Runtime.WclRuntimeDiagnostic(
                "WCLLAY001", Wcl.Runtime.WclDiagnosticSeverity.Error, "Measure failed",
                Subject: "WclGrid#Root[0]/WclTextBlock#Title[0]", Operation: "Measure",
                Exception: new InvalidOperationException("invalid desired size")));
            log.Dispose();

            var contents = File.ReadAllText(log.Path!);
            Assert.Contains("[INFO] WCLLAY101 [Info]: Measure completed", contents);
            Assert.Contains("[WARN] WCLLAY006 [Warning]: Cell index clamped", contents);
            Assert.Contains("[ERROR] WCLLAY001 [Error]: Measure failed", contents);
            Assert.Contains("subject: WclGrid#Root[0]/WclTextBlock#Title[0]", contents);
            Assert.Contains("operation: Grid.Measure.CreateCell", contents);
            Assert.Contains("invalid desired size", contents);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void UsesStderrModeWhenNoCandidateDirectoryCanBeCreated()
    {
        var root = Path.Combine(Path.GetTempPath(), "wcl-log-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var blockingFile = Path.Combine(root, "not-a-directory");
        File.WriteAllText(blockingFile, "block");
        var originalError = Console.Error;
        using var capturedError = new StringWriter();

        try
        {
            Console.SetError(capturedError);
            using var log = PreviewSessionLog.CreateForDirectories([blockingFile]);
            Assert.Null(log.Path);
            log.Write("TEST", "stderr selected");
            Assert.Contains("no writable log location", capturedError.ToString(), StringComparison.Ordinal);
            Assert.Contains("stderr selected", capturedError.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Console.SetError(originalError);
            Directory.Delete(root, recursive: true);
        }
    }
}
