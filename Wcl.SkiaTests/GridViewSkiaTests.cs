using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Wcl.Render;
using Wcl.Parser;
using Xunit;

namespace Wcl.SkiaTests;

[Collection(SkiaHeadlessCollection.Name)]
public sealed class GridViewSkiaTests
{
    public GridViewSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void AutoColumnsStayAlignedAndHorizontalOverflowIsClippedAfterResizeAndScroll()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="320" Height="180">
                <ListView ItemsSource="{Binding Entries}">
                    <ListView.View>
                        <GridView>
                            <GridView.Columns>
                                <GridViewColumn Header="Name" DisplayMemberBinding="{Binding Name}" />
                                <GridViewColumn Header="City" DisplayMemberBinding="{Binding Address.City}" />
                            </GridView.Columns>
                        </GridView>
                    </ListView.View>
                </ListView>
            </Window>
            """;
        var longCity = string.Concat(Enumerable.Repeat("OverflowCity ", 24));
        var model = new GridModel([
            new GridItem("Ada", new GridAddress(longCity)),
            new GridItem("Grace", new GridAddress("Oslo")),
            new GridItem("A substantially longer name", new GridAddress("Berlin"))]);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var listView = Assert.IsType<Wcl.Controls.WclListView>(window.Content);
            listView.ApplyTemplate();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var nameHeader = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Name");
            var cityHeader = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "City");
            var nameCell = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Ada");
            var cityCell = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == longCity);
            var graceCityCell = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Oslo");
            var nameHeaderGrid = Assert.IsType<Grid>(nameHeader.GetVisualAncestors().OfType<Grid>().First());
            var nameRowGrid = Assert.IsType<Grid>(nameCell.GetVisualAncestors().OfType<Grid>().First());
            var cityRowGrid = Assert.IsType<Grid>(cityCell.GetVisualAncestors().OfType<Grid>().First());
            var secondRowGrid = Assert.IsType<Grid>(graceCityCell.GetVisualAncestors().OfType<Grid>().First());
            Assert.Equal(nameHeaderGrid.ColumnDefinitions[0].ActualWidth, nameRowGrid.ColumnDefinitions[0].ActualWidth, precision: 3);
            Assert.Equal(nameHeaderGrid.ColumnDefinitions[1].ActualWidth, nameRowGrid.ColumnDefinitions[1].ActualWidth, precision: 3);
            Assert.Equal(nameRowGrid.ColumnDefinitions[1].ActualWidth, cityRowGrid.ColumnDefinitions[1].ActualWidth, precision: 3);
            Assert.Equal(nameRowGrid.ColumnDefinitions[0].ActualWidth, secondRowGrid.ColumnDefinitions[0].ActualWidth, precision: 3);
            Assert.Equal(nameRowGrid.ColumnDefinitions[1].ActualWidth, secondRowGrid.ColumnDefinitions[1].ActualWidth, precision: 3);

            var headerScroll = Assert.Single(nameHeader.GetVisualAncestors().OfType<ScrollViewer>());
            var itemsScroll = Assert.Single(listView.GetVisualDescendants().OfType<ItemsPresenter>())
                .GetVisualAncestors().OfType<ScrollViewer>().First();
            var itemsViewport = Assert.Single(itemsScroll.GetVisualDescendants().OfType<ScrollContentPresenter>());
            var headerViewport = Assert.Single(headerScroll.GetVisualDescendants().OfType<ScrollContentPresenter>());
            Assert.True(itemsViewport.ClipToBounds);
            Assert.True(headerViewport.ClipToBounds);
            Assert.True(itemsScroll.Extent.Width > itemsScroll.Viewport.Width,
                $"Expected horizontal overflow: extent={itemsScroll.Extent}, viewport={itemsScroll.Viewport}.");

            var firstHeaderOrigin = nameHeader.TranslatePoint(new Point(0, 0), listView);
            var firstCellOrigin = nameCell.TranslatePoint(new Point(0, 0), listView);
            var secondHeaderOrigin = cityHeader.TranslatePoint(new Point(0, 0), listView);
            var secondCellOrigin = cityCell.TranslatePoint(new Point(0, 0), listView);
            Assert.NotNull(firstHeaderOrigin);
            Assert.NotNull(firstCellOrigin);
            Assert.NotNull(secondHeaderOrigin);
            Assert.NotNull(secondCellOrigin);
            Assert.Equal(firstHeaderOrigin!.Value.X, firstCellOrigin!.Value.X, precision: 2);
            Assert.Equal(secondHeaderOrigin!.Value.X, secondCellOrigin!.Value.X, precision: 2);

            foreach (var width in new[] { 250d, 420d, 210d, 320d })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.True(itemsScroll.Extent.Width > itemsScroll.Viewport.Width,
                    $"Expected horizontal overflow at width {width}: extent={itemsScroll.Extent}, viewport={itemsScroll.Viewport}.");

                var maximumOffset = Math.Max(0, itemsScroll.Extent.Width - itemsScroll.Viewport.Width);
                var expectedOffset = Math.Min(width / 4, maximumOffset);
                itemsScroll.Offset = new Vector(expectedOffset, 0);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(expectedOffset, headerScroll.Offset.X, precision: 2);

                var resizedHeaderOrigin = cityHeader.TranslatePoint(new Point(0, 0), listView);
                var resizedCellOrigin = cityCell.TranslatePoint(new Point(0, 0), listView);
                Assert.NotNull(resizedHeaderOrigin);
                Assert.NotNull(resizedCellOrigin);
                Assert.Equal(resizedHeaderOrigin!.Value.X, resizedCellOrigin!.Value.X, precision: 2);

                using var pixels = Render(listView, (int)listView.Bounds.Width, (int)listView.Bounds.Height);
                var viewportOrigin = itemsViewport.TranslatePoint(new Point(0, 0), listView);
                var cellOrigin = cityCell.TranslatePoint(new Point(0, 0), listView);
                Assert.NotNull(viewportOrigin);
                Assert.NotNull(cellOrigin);
                var clipLeft = (int)Math.Floor(viewportOrigin!.Value.X);
                var clipRight = (int)Math.Ceiling(viewportOrigin.Value.X + itemsViewport.Bounds.Width);
                var rowTop = Math.Clamp((int)Math.Floor(cellOrigin!.Value.Y), 0, pixels.Height);
                var rowBottom = Math.Clamp((int)Math.Ceiling(cellOrigin.Value.Y + cityCell.Bounds.Height), 0, pixels.Height);
                var visibleGlyphPixels = CountDarkPixels(pixels, clipLeft, clipRight, rowTop, rowBottom);
                var leakedLeftGlyphPixels = CountDarkPixels(pixels, 0, clipLeft - 2, rowTop, rowBottom);
                var leakedRightGlyphPixels = CountDarkPixels(pixels, clipRight + 2, pixels.Width - 2, rowTop, rowBottom);
                Assert.True(visibleGlyphPixels > 0,
                    $"The scrolled GridView cell should render visible glyph pixels inside its item viewport at width {width}.");
                Assert.Equal(0, leakedLeftGlyphPixels);
                Assert.Equal(0, leakedRightGlyphPixels);
            }
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static SKBitmap Render(Control control, int width, int height)
    {
        using var frame = new RenderTargetBitmap(new PixelSize(width, height));
        frame.Render(control);
        using var encoded = new MemoryStream();
        frame.Save(encoded, new PngBitmapEncoderOptions());
        encoded.Position = 0;
        return SKBitmap.Decode(encoded) ?? throw new InvalidOperationException("Skia could not decode the rendered frame.");
    }

    private static int CountDarkPixels(SKBitmap pixels, int left, int right, int top, int bottom)
    {
        left = Math.Clamp(left, 0, pixels.Width);
        right = Math.Clamp(right, left, pixels.Width);
        top = Math.Clamp(top, 0, pixels.Height);
        bottom = Math.Clamp(bottom, top, pixels.Height);
        var count = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = pixels.GetPixel(x, y);
            if (pixel.Alpha > 0 && pixel.Red < 100 && pixel.Green < 100 && pixel.Blue < 100)
                count++;
        }
        return count;
    }

    private sealed record GridModel(IReadOnlyList<GridItem> Entries);
    private sealed record GridItem(string Name, GridAddress Address);
    private sealed record GridAddress(string City);
}
