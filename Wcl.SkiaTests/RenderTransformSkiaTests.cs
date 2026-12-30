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
public sealed class RenderTransformSkiaTests
{
    public RenderTransformSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void TranslateTransformMovesTheRenderedPixelsWithoutMovingTheLayoutSlot()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="160" Height="100">
                <Grid>
                    <Border Width="30" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="#FFFF0000">
                        <Border.RenderTransform>
                            <TranslateTransform X="50" Y="30" />
                        </Border.RenderTransform>
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
            var border = Assert.IsType<Border>(Assert.Single(presenter.Children));
            var transformedOrigin = border.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(transformedOrigin);
            Assert.Equal(new Point(50, 30), transformedOrigin!.Value);
            using var pixels = Render(presenter, 160, 100);
            Assert.True(IsRed(pixels.GetPixel(55, 35)),
                $"Expected translated pixel at (55,35); red bounds={DescribeColorBounds(pixels, IsRed)}; border={border.Bounds}, transform={border.RenderTransform}.");
            AssertNotRed(pixels, 5, 5, "the original layout slot should not contain the translated Border");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void TransformGroupAndOriginAffectRenderedGeometry()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="160" Height="120">
                <Grid>
                    <Border Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0.5,0.5"
                            Background="#FF00AA00">
                        <Border.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform ScaleX="2" ScaleY="2" />
                                <TranslateTransform X="40" Y="30" />
                            </TransformGroup>
                        </Border.RenderTransform>
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
            using var pixels = Render(presenter, 160, 120);
            Assert.True(IsGreen(pixels.GetPixel(45, 35)),
                $"Expected transformed green pixel at (45,35); green bounds={DescribeColorBounds(pixels, IsGreen)}.");
            AssertNotGreen(pixels, 5, 5, "the untransformed origin should remain empty");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RotateTransformRotatesPixelsAroundTheNormalizedOrigin()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Border Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0.5,0.5"
                            Background="#FF0000FF">
                        <Border.RenderTransform>
                            <RotateTransform Angle="90" />
                        </Border.RenderTransform>
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
            using var pixels = Render(presenter, 100, 80);
            AssertBlue(pixels, 15, 5, "rotated bounds should cover the upper-left part of the rotated rectangle");
            AssertNotBlue(pixels, 5, 5, "rotation around the center should leave this point outside");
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

    private static bool IsRed(SKColor pixel) =>
        pixel.Alpha > 0 && pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80;

    private static bool IsGreen(SKColor pixel) =>
        pixel.Alpha > 0 && pixel.Green > 120 && pixel.Red < 80 && pixel.Blue < 80;

    private static string DescribeColorBounds(SKBitmap pixels, Func<SKColor, bool> predicate)
    {
        var left = pixels.Width;
        var top = pixels.Height;
        var right = -1;
        var bottom = -1;
        for (var y = 0; y < pixels.Height; y++)
        for (var x = 0; x < pixels.Width; x++)
        {
            if (!predicate(pixels.GetPixel(x, y))) continue;
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x);
            bottom = Math.Max(bottom, y);
        }
        return right < left ? "none" : $"[{left},{top}..{right},{bottom}]";
    }

    private static void AssertBlue(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.True(pixel.Alpha > 0 && pixel.Blue > 200 && pixel.Red < 80 && pixel.Green < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }

    private static void AssertNotBlue(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.False(pixel.Alpha > 0 && pixel.Blue > 200 && pixel.Red < 80 && pixel.Green < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }

    private static void AssertRed(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.True(pixel.Alpha > 0 && pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }

    private static void AssertNotRed(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.False(pixel.Alpha > 0 && pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }

    private static void AssertGreen(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.True(pixel.Alpha > 0 && pixel.Green > 120 && pixel.Red < 80 && pixel.Blue < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }

    private static void AssertNotGreen(SKBitmap pixels, int x, int y, string message)
    {
        var pixel = pixels.GetPixel(x, y);
        Assert.False(pixel.Alpha > 0 && pixel.Green > 120 && pixel.Red < 80 && pixel.Blue < 80,
            $"{message}; pixel({x},{y})={pixel}.");
    }
}
