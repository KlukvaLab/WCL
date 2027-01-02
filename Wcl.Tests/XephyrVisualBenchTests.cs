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

            var cards = window.GetVisualDescendants().OfType<WclCard>().ToArray();
            Assert.Equal(3, cards.Length);

            var checkBoxes = window.GetVisualDescendants().OfType<WclCheckBox>().ToArray();
            Assert.Equal(4, checkBoxes.Length);

            var listViews = window.GetVisualDescendants().OfType<WclListView>().ToArray();
            Assert.Equal(2, listViews.Length);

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
