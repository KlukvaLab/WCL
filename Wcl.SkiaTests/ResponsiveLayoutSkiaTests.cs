using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using SkiaSharp;
using Wcl.Avalonia;
using Wcl.Parser;
using Xunit;

namespace Wcl.SkiaTests;

[Collection(SkiaHeadlessCollection.Name)]
public sealed class ResponsiveLayoutSkiaTests
{
    public ResponsiveLayoutSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void LowerTextProducesRenderedPixelsAfterNarrowResize()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ResponsiveLayout.xaml");
        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.ParseFile(path));
        try
        {
            window.Width = 640;
            window.Height = 360;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            window.Width = 240;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(new Size(240, 360), window.ClientSize);
            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);

            var nativeLower = Assert.IsType<Border>(presenter.Children[1]);
            var nativeLowerText = Assert.IsType<TextBlock>(nativeLower.Child);
            Assert.True(nativeLowerText.DesiredSize.Height > 0);
            var textOrigin = nativeLowerText.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(textOrigin);
            Assert.True(textOrigin!.Value.Y > 160,
                $"Expected the lower text to remain in the lower viewport region, got {textOrigin.Value}.");

            using var frame = new RenderTargetBitmap(new PixelSize(240, 360));
            frame.Render(presenter);
            using var encoded = new MemoryStream();
            frame.Save(encoded, new PngBitmapEncoderOptions());
            encoded.Position = 0;
            using var pixels = SKBitmap.Decode(encoded);
            Assert.NotNull(pixels);
            Assert.Equal(240, pixels!.Width);
            Assert.Equal(360, pixels.Height);

            var textBounds = new Rect(textOrigin.Value, nativeLowerText.DesiredSize);
            var left = Math.Clamp((int)Math.Floor(textBounds.Left), 0, pixels.Width);
            var top = Math.Clamp((int)Math.Floor(textBounds.Top), 0, pixels.Height);
            var right = Math.Clamp((int)Math.Ceiling(textBounds.Right), 0, pixels.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(textBounds.Bottom), 0, pixels.Height);
            var visibleTextPixels = 0;
            var bottomBandPixels = 0;
            var bottomBandStart = Math.Max(top, bottom - Math.Max(1, (bottom - top) / 3));
            for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var pixel = pixels.GetPixel(x, y);
                if (pixel.Alpha > 0 && (pixel.Red < 240 || pixel.Green < 240 || pixel.Blue < 240))
                {
                    visibleTextPixels++;
                    if (y >= bottomBandStart) bottomBandPixels++;
                }
            }

            Assert.True(visibleTextPixels > 0,
                $"The lower TextBlock has geometry {textBounds} but produced no visible Skia pixels.");
            Assert.True(bottomBandPixels > 0,
                $"The lower TextBlock's bottom text band was clipped; bounds={textBounds}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
