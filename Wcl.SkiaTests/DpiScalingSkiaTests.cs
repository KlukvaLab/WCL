using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using Wcl.Parser;
using Wcl.Render;
using Xunit;

namespace Wcl.SkiaTests;

[Collection(SkiaHeadlessCollection.Name)]
public sealed class DpiScalingSkiaTests
{
    public DpiScalingSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void RuntimeLayoutRemainsInDipsWhileSkiaOutputTracksPhysicalDpi(double scaling)
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="240" Height="120">
                <Grid>
                    <Border Name="DpiMarker" Width="80" Height="24"
                            Margin="16,12,0,0"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="#FFFF0000" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            window.SetRenderScaling(scaling);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(scaling, window.RenderScaling, 3);
            Assert.Equal(new Size(240, 120), window.ClientSize);

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var marker = Assert.Single(presenter.GetVisualDescendants().OfType<Border>(), element => element.Name == "DpiMarker");
            Assert.Equal(new Size(80, 24), marker.Bounds.Size);
            var markerOrigin = marker.TranslatePoint(new Point(0, 0), presenter);
            Assert.Equal(new Point(16, 12), markerOrigin);

            var pixelWidth = (int)Math.Round(window.ClientSize.Width * scaling);
            var pixelHeight = (int)Math.Round(window.ClientSize.Height * scaling);
            var dpi = new Vector(96 * scaling, 96 * scaling);
            using var frame = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), dpi);
            frame.Render(presenter);
            using var encoded = new MemoryStream();
            frame.Save(encoded, new PngBitmapEncoderOptions());
            encoded.Position = 0;
            using var pixels = SKBitmap.Decode(encoded) ?? throw new InvalidOperationException("Skia could not decode the DPI-scaled frame.");

            Assert.Equal(pixelWidth, pixels.Width);
            Assert.Equal(pixelHeight, pixels.Height);

            var markerCenterX = (int)Math.Floor((16 + 40) * scaling);
            var markerCenterY = (int)Math.Floor((12 + 12) * scaling);
            var markerPixel = pixels.GetPixel(markerCenterX, markerCenterY);
            Assert.True(markerPixel.Red > 240 && markerPixel.Green < 20 && markerPixel.Blue < 20,
                $"Expected the marker at physical pixel ({markerCenterX},{markerCenterY}) for RenderScaling={scaling}, got {markerPixel}.");

            var redBounds = FindRedPixelBounds(pixels);
            var expectedRedBounds = new SKRectI(
                (int)Math.Round(16 * scaling),
                (int)Math.Round(12 * scaling),
                (int)Math.Round((16 + 80) * scaling),
                (int)Math.Round((12 + 24) * scaling));
            Assert.Equal(expectedRedBounds, redBounds);

            var outsidePixel = pixels.GetPixel((int)Math.Floor(8 * scaling), (int)Math.Floor(8 * scaling));
            Assert.False(outsidePixel.Red > 240 && outsidePixel.Green < 20 && outsidePixel.Blue < 20,
                $"The marker leaked into a point outside its DIP bounds at RenderScaling={scaling}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static SKRectI FindRedPixelBounds(SKBitmap bitmap)
    {
        var left = bitmap.Width;
        var top = bitmap.Height;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red <= 240 || pixel.Green >= 20 || pixel.Blue >= 20)
                continue;

            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }

        return right < left || bottom < top
            ? SKRectI.Empty
            : new SKRectI(left, top, right + 1, bottom + 1);
    }
}
