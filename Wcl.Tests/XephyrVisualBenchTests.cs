using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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
        var dataContext = new XephyrVisualBenchDataContext();
        var window = App.BuildPreviewWindow(
            document, WclThemeVariant.Light, allowDocumentEvents: false, previewDataContext: dataContext);
        try
        {
            window.Width = 760;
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

            var gridView = Assert.Single(
                window.GetVisualDescendants().OfType<Wcl.Controls.WclListView>(),
                list => list.Name == "GridViewProbe");
            Assert.Equal(6, gridView.Items.Count);
            Assert.NotNull(gridView.ItemTemplate);
            var rowTemplate = Assert.IsType<Grid>(gridView.ItemTemplate!.Build(dataContext.GridRows[0]));
            Assert.Equal(3, rowTemplate.ColumnDefinitions.Count);
            Assert.Equal(3, rowTemplate.Children.Count);
            rowTemplate.DataContext = dataContext.GridRows[0];
            Dispatcher.UIThread.RunJobs();
            var cellText = rowTemplate.Children.OfType<TextBlock>().Select(text => text.Text).ToArray();
            Assert.Equal(
                new[] { "Ada Lovelace", "Ready", "Analytical Engine notes and an intentionally long details column." },
                cellText);

            gridView.ApplyTemplate();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var scrollViewers = gridView.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
            Assert.Equal(2, scrollViewers.Length);
            var itemsScroll = Assert.Single(scrollViewers,
                viewer => viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Auto);
            var headerScroll = Assert.Single(scrollViewers,
                viewer => viewer.VerticalScrollBarVisibility == ScrollBarVisibility.Disabled);
            Assert.True(itemsScroll.Extent.Width > itemsScroll.Viewport.Width);
            itemsScroll.Offset = new Vector(60, 0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(60, headerScroll.Offset.X, precision: 2);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
