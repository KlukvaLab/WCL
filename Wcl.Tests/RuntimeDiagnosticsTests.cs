using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class RuntimeDiagnosticsTests
{
    [WclTemplatePart("PART_Required", typeof(WclTextBlock), IsRequired = true)]
    private sealed class DiagnosticControl : WclControl { }

    private sealed class ProbeMeasureElement(double width, double height) : FrameworkElement
    {
        public WclSize LastConstraint { get; private set; }
        protected override WclSize MeasureOverride(WclSize availableSize)
        {
            LastConstraint = availableSize;
            return new WclSize(width, height);
        }
    }

    private sealed class InvalidMeasureElement : FrameworkElement
    {
        protected override WclSize MeasureOverride(WclSize availableSize) => new(double.NaN, 12);
    }

    private sealed class RecordingDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public List<WclRuntimeDiagnostic> Diagnostics { get; } = new();
        public void Report(WclRuntimeDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    [Fact]
    public void TemplateDiagnosticChangesArePublishedAsImmutableSnapshots()
    {
        var control = new DiagnosticControl();
        var notifications = 0;
        control.TemplateDiagnosticsChanged += (_, _) => notifications++;

        control.Template = new WclControlTemplate(_ => new WclBorder());

        var first = Assert.Single(control.TemplateDiagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.MissingRequiredTemplatePart, first.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, first.Severity);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<WclRuntimeDiagnostic>)control.TemplateDiagnostics).Clear());

        control.Template = new WclControlTemplate(_ =>
            new WclTextBlock { Name = "PART_Required" });

        Assert.Empty(control.TemplateDiagnostics);
        Assert.Equal(2, notifications);
    }

    [Fact]
    public void DuplicateTemplateNamesThrowAnExceptionWithStructuredError()
    {
        var first = new WclTextBlock { Name = "PART_Duplicate" };
        var second = new WclBorder { Name = "PART_Duplicate" };
        var root = new WclStackPanel();
        root.AddChild(first);
        root.AddChild(second);

        var exception = Assert.Throws<WclTemplateValidationException>(() =>
            WclNameScope.CreateFromVisualTree(root));

        Assert.Equal(WclRuntimeDiagnosticCodes.DuplicateTemplateName, exception.Diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Error, exception.Diagnostic.Severity);
        Assert.Equal("PART_Duplicate", exception.Diagnostic.Subject);
    }

    [Fact]
    public void NullTemplateRootThrowsAnExceptionWithStructuredError()
    {
        var template = new WclControlTemplate(_ => null!);
        var exception = Assert.Throws<WclTemplateValidationException>(() => template.Build(new WclControl()));

        Assert.Equal(WclRuntimeDiagnosticCodes.MissingTemplateRoot, exception.Diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Error, exception.Diagnostic.Severity);
    }

    [Fact]
    public void LayoutTraceReportsMeasureArrangeAndDynamicChildrenWithVisualPaths()
    {
        var root = new WclStackPanel { Name = "Root" };
        var sink = new RecordingDiagnosticSink();
        using var session = WclLayoutDiagnostics.Attach(root, sink, WclLayoutDiagnosticMode.Trace);
        var child = new ProbeMeasureElement(24, 12) { Name = "Probe" };
        root.AddChild(child);

        root.Measure(new WclSize(100, 50));
        root.Arrange(new WclRect(0, 0, 100, 50));

        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutMeasureTrace &&
            diagnostic.Subject is not null && diagnostic.Subject.Contains("WclStackPanel#Root[0]"));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutMeasureTrace &&
            diagnostic.Subject is not null && diagnostic.Subject.Contains("ProbeMeasureElement#Probe[0]"));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutArrangeTrace);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Operation == "Measure" &&
            diagnostic.Message.Contains("Available=100 × +∞"));
        Assert.Equal(WclLayoutDiagnosticMode.Trace, session.Mode);
    }

    [Fact]
    public void LayoutFailureIsReportedWithExceptionAndElementPathWithoutVerboseTrace()
    {
        var root = new WclStackPanel { Name = "Root" };
        var child = new InvalidMeasureElement { Name = "BrokenChild" };
        root.AddChild(child);
        var sink = new RecordingDiagnosticSink();
        using var session = WclLayoutDiagnostics.Attach(root, sink);

        Assert.Throws<InvalidOperationException>(() => root.Measure(new WclSize(100, 50)));

        var childFailure = Assert.Single(sink.Diagnostics, diagnostic =>
            diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutMeasureFailed &&
            diagnostic.Subject is not null && diagnostic.Subject.Contains("InvalidMeasureElement#BrokenChild"));
        Assert.Equal(WclDiagnosticSeverity.Error, childFailure.Severity);
        Assert.Equal(nameof(FrameworkElement.Measure), childFailure.Operation);
        Assert.IsType<InvalidOperationException>(childFailure.Exception);
        Assert.DoesNotContain(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutMeasureTrace);
    }

    [Fact]
    public void GridTraceReportsCellGroupsConstraintsDesiredSizesAndTrackResolution()
    {
        var grid = new WclGrid { Name = "GridRoot" };
        grid.RowDefinitions.Add(new WclRowDefinition(WclGridLength.Pixel(30)));
        grid.ColumnDefinitions.Add(new WclColumnDefinition(WclGridLength.Star()));
        var child = new ProbeMeasureElement(42, 18) { Name = "CellContent" };
        grid.AddChild(child);
        var sink = new RecordingDiagnosticSink();
        using var session = WclLayoutDiagnostics.Attach(grid, sink, WclLayoutDiagnosticMode.Trace);

        grid.Measure(new WclSize(240, 90));
        grid.Arrange(new WclRect(0, 0, 240, 90));

        var cellTrace = Assert.Single(sink.Diagnostics, diagnostic =>
            diagnostic.Code == WclRuntimeDiagnosticCodes.GridMeasureGroupTrace);
        Assert.Contains("Group=Four", cellTrace.Message);
        Assert.Contains("row=0", cellTrace.Message);
        Assert.Contains("column=0", cellTrace.Message);
        Assert.Contains("constraint=240 × 30", cellTrace.Message);
        Assert.Contains("desired=42 × 18", cellTrace.Message);
        Assert.Contains("CellContent", cellTrace.Subject);
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.GridTrackTrace &&
            diagnostic.Message.Contains("size=240"));
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutArrangeTrace);
    }

    [Fact]
    public void GridReportsClampedCellIndexesAsWarnings()
    {
        var grid = new WclGrid();
        grid.ColumnDefinitions.Add(new WclColumnDefinition(WclGridLength.Pixel(20)));
        var child = new ProbeMeasureElement(5, 5) { Name = "OutOfRange" };
        child.SetValue(WclGridProperties.ColumnProperty, 99);
        child.SetValue(WclGridProperties.ColumnSpanProperty, 100);
        grid.AddChild(child);
        var sink = new RecordingDiagnosticSink();
        using var session = WclLayoutDiagnostics.Attach(grid, sink);

        grid.Measure(new WclSize(100, 50));
        grid.Arrange(new WclRect(0, 0, 100, 50));

        var diagnostics = sink.Diagnostics.Where(item => item.Code == WclRuntimeDiagnosticCodes.GridCellIndexClamped).ToArray();
        Assert.Equal(2, diagnostics.Length); // one warning from Measure and one from Arrange
        Assert.Contains(diagnostics, diagnostic => diagnostic.Operation == "Grid.Measure.CreateCell" &&
            diagnostic.Message.Contains("Requested row=0, column=99") &&
            diagnostic.Message.Contains("effective row=0, column=0") &&
            diagnostic.Subject is not null && diagnostic.Subject.Contains("OutOfRange"));
        Assert.Contains(diagnostics, diagnostic => diagnostic.Operation == "Grid.Arrange.CreateCell");
        Assert.All(diagnostics, diagnostic => Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity));

        var spanDiagnostics = sink.Diagnostics.Where(item => item.Code == WclRuntimeDiagnosticCodes.GridCellSpanClamped).ToArray();
        Assert.Equal(2, spanDiagnostics.Length); // one warning from Measure and one from Arrange
        Assert.Contains(spanDiagnostics, diagnostic => diagnostic.Operation == "Grid.Measure.CreateCell" &&
            diagnostic.Message.Contains("Requested rowSpan=1, columnSpan=100") &&
            diagnostic.Message.Contains("effective rowSpan=1, columnSpan=1"));
        Assert.All(spanDiagnostics, diagnostic => Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity));
    }

    [Fact]
    public void DiagnosticCodesAreStableAndDistinct()
    {
        Assert.Equal("WCLTPL001", WclRuntimeDiagnosticCodes.MissingRequiredTemplatePart);
        Assert.Equal("WCLTPL002", WclRuntimeDiagnosticCodes.TemplatePartTypeMismatch);
        Assert.Equal("WCLTPL003", WclRuntimeDiagnosticCodes.DuplicateTemplateName);
        Assert.Equal("WCLTPL004", WclRuntimeDiagnosticCodes.MissingTemplateRoot);
        Assert.NotEqual(
            WclRuntimeDiagnosticCodes.MissingRequiredTemplatePart,
            WclRuntimeDiagnosticCodes.TemplatePartTypeMismatch);
    }
}
