using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Controls;
using Wcl.Parser;
using Wcl.PreviewHost;
using Wcl.Theme;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class XephyrVisualBenchTests
{
    public XephyrVisualBenchTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void XephyrVisualBenchSampleParsesAndBuildsItsProbeControls()
    {
        var samplePath = Path.Combine(AppContext.BaseDirectory, "Samples", "XephyrVisualBench.xaml");
        Assert.True(File.Exists(samplePath), $"Expected the Xephyr visual bench sample at '{samplePath}'.");

        var document = WclXamlParser.ParseFile(samplePath);
        var window = App.BuildPreviewWindow(document, WclThemeVariant.Light, allowDocumentEvents: false);
        try
        {
            window.Width = 960;
            window.Height = 920;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.Equal(5, window.GetVisualDescendants().OfType<WclCard>().Count());
            Assert.Equal(4, window.GetVisualDescendants().OfType<WclCheckBox>().Count());
            Assert.Equal(2, window.GetVisualDescendants().OfType<WclListView>().Count());

            var firstPaintHeading = Assert.Single(
                window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>(),
                text => text.Text == "First-paint card");
            Assert.True(firstPaintHeading.Bounds.Width > 0 && firstPaintHeading.Bounds.Height > 0);
            Assert.True(firstPaintHeading.IsArrangeValid);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
