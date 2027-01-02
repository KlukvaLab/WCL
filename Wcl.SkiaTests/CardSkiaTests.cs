using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using SkiaSharp;
using Wcl.Parser;
using Wcl.Render;
using Wcl.Theme;
using Xunit;

namespace Wcl.SkiaTests;

[Collection(SkiaHeadlessCollection.Name)]
public sealed class CardSkiaTests
{
    public CardSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

    [Theory]
    [InlineData(360, WclThemeVariant.Light, false)]
    [InlineData(760, WclThemeVariant.Light, false)]
    [InlineData(1100, WclThemeVariant.Light, false)]
    [InlineData(360, WclThemeVariant.Dark, false)]
    [InlineData(760, WclThemeVariant.Dark, false)]
    [InlineData(1100, WclThemeVariant.Dark, false)]
    [InlineData(360, WclThemeVariant.Light, true)]
    [InlineData(760, WclThemeVariant.Dark, true)]
    public void CardResponsiveSurfaceAndShadowRenderAcrossWidthsAndThemes(
        int width, WclThemeVariant variant, bool highContrast)
    {
        var expectedPalette = WclPalette.For(variant, null, highContrast);
        var xaml = $"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ScrollViewer Padding="12,10,28,10"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Auto">
                        <StackPanel Spacing="16">
                            <Border Height="140" />
                            <TextBlock Text="Card surfaces" FontSize="18" FontWeight="SemiBold"
                                       Foreground="{expectedPalette.Foreground}" />
                            <Card Name="SurfaceCard">
                                <StackPanel Spacing="6">
                                    <TextBlock Text="A WCL surface card" FontSize="18" FontWeight="SemiBold"
                                               Foreground="{expectedPalette.Foreground}" />
                                    <TextBlock Text="Cards use a semantic surface, a restrained outline and a subtle shadow. The content wraps with the available page width, while the padding and surface geometry remain stable across compact, comfortable and spacious layouts."
                                               TextWrapping="Wrap" Foreground="{expectedPalette.Foreground}" />
                                    <Button Content="Card action" Width="112" Height="36" HorizontalAlignment="Left" />
                                </StackPanel>
                            </Card>
                            <Border Height="36" />
                        </StackPanel>
                    </ScrollViewer>
                </Grid>
            </Window>
            """;

        var application = Application.Current!;
        WclTheme.Apply(application, variant);
        WclTheme.SetHighContrast(application, highContrast);
        WclTheme.SetTextScale(application, 1.0);
        WclTheme.SetFontFamily(application, null);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        window.Width = width;
        window.Height = 620;
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var card = Assert.Single(window.GetVisualDescendants().OfType<global::Wcl.Controls.WclCard>());
            var heading = Assert.Single(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "A WCL surface card");
            var body = Assert.Single(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text!.StartsWith("Cards use a semantic surface", StringComparison.Ordinal));
            Assert.True(card.Bounds.Y > 140, $"The Card must keep a non-zero layout offset; got {card.Bounds}.");
            Assert.True(card.Bounds.Width > width - 90 && card.Bounds.Width < width,
                $"Card width should track the page viewport at {width} epx; got {card.Bounds.Width}.");
            Assert.True(body.Bounds.Height >= 20, $"Wrapped Card body should have a positive line box; got {body.Bounds}.");
            if (width == 360)
                Assert.True(body.Bounds.Height >= 40, $"Compact Card content should wrap onto multiple lines; got {body.Bounds}.");

            Assert.Equal(Color.Parse(expectedPalette.Surface), Assert.IsAssignableFrom<SolidColorBrush>(card.Background).Color);
            Assert.Equal(Color.Parse(expectedPalette.Border), Assert.IsAssignableFrom<SolidColorBrush>(card.BorderBrush).Color);
            Assert.Equal(new Thickness(16, 12), card.Padding);
            Assert.Equal(new Thickness(1), card.BorderThickness);
            Assert.Equal(new CornerRadius(8), card.CornerRadius);
            Assert.Equal(new BoxShadows(BoxShadow.Parse("0 2 8 0 #33000000")), card.BoxShadow);

            var headingOrigin = heading.TranslatePoint(new Point(0, 0), presenter);
            var bodyOrigin = body.TranslatePoint(new Point(0, 0), presenter);
            var cardOrigin = card.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(headingOrigin);
            Assert.NotNull(bodyOrigin);
            Assert.NotNull(cardOrigin);

            var frameSize = new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height);
            var configuredShadow = card.BoxShadow;
            card.BoxShadow = default;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using var noShadowPixels = RenderSkiaFrame(presenter, frameSize);
            Assert.Equal(default(BoxShadows), card.BoxShadow);

            card.BoxShadow = configuredShadow;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            using var pixels = RenderSkiaFrame(presenter, frameSize);

            var foreground = Color.Parse(expectedPalette.Foreground);
            var headingPixels = CountPixelsNearColor(pixels, headingOrigin!.Value, heading.Bounds.Size, foreground, 48);
            var bodyPixels = CountPixelsNearColor(pixels, bodyOrigin!.Value, body.Bounds.Size, foreground, 64);
            Assert.True(headingPixels > 0, $"Card heading produced no visible foreground pixels at width {width}, theme {variant}, highContrast={highContrast}.");
            Assert.True(bodyPixels > 0, $"Card body produced no visible foreground pixels at width {width}, theme {variant}, highContrast={highContrast}.");

            var cardX = (int)Math.Round(cardOrigin!.Value.X);
            var cardY = (int)Math.Round(cardOrigin.Value.Y);
            var cardWidth = (int)Math.Round(card.Bounds.Width);
            var backgroundPoint = pixels.GetPixel(
                Math.Clamp(cardX + cardWidth - 8, 0, pixels.Width - 1),
                Math.Clamp(cardY + 12, 0, pixels.Height - 1));
            Assert.True(ColorDistance(backgroundPoint, Color.Parse(expectedPalette.Surface)) < 40,
                $"The Card interior pixel does not match the {variant} surface at {width} epx.");

            var borderPixels = CountPixelsNearColor(pixels,
                new Point(cardX + 8, cardY), new Size(cardWidth - 16, 3), Color.Parse(expectedPalette.Border), 48);
            Assert.True(borderPixels > 0,
                $"The Card outline should remain visible at width {width}, theme {variant}, highContrast={highContrast}.");

            var changedOuterShadowPixels = CountShadowPixelChanges(
                noShadowPixels, pixels, cardX, cardY, cardWidth, (int)Math.Round(card.Bounds.Height), margin: 12);
            // High-contrast Dark uses black for both the window and Card surfaces;
            // the 1 epx contrasting outline is the visible boundary in this mode.
            if (!(highContrast && variant == WclThemeVariant.Dark))
                Assert.True(changedOuterShadowPixels > 0,
                    $"The Card shadow must change pixels outside the surface at width {width}, theme {variant}, highContrast={highContrast}; observed {changedOuterShadowPixels}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
    }

    [Fact]
    public void CardNestedPresenterRendersAtNonZeroOffsetOnInitialLayout()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="760" Height="620">
                <Grid>
                    <ScrollViewer Padding="12,10,28,10"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Auto">
                        <StackPanel Spacing="16">
                            <Border Height="300" Background="#FF202020" />
                            <StackPanel Spacing="8">
                                <TextBlock Text="Card surfaces" FontSize="18" FontWeight="SemiBold" />
                                <Card Name="SurfaceCard">
                                    <StackPanel Spacing="6">
                                        <TextBlock Text="Card heading" FontSize="18" FontWeight="SemiBold" Foreground="#FFFFFFFF" />
                                        <TextBlock Text="Card body remains inside its inset surface." TextWrapping="Wrap" />
                                        <Button Content="Card action" Width="112" Height="36" HorizontalAlignment="Left" />
                                    </StackPanel>
                                </Card>
                            </StackPanel>
                            <Border Height="900" Background="#FF202020" />
                        </StackPanel>
                    </ScrollViewer>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var card = Assert.Single(window.GetVisualDescendants().OfType<global::Wcl.Controls.WclCard>());
            var heading = Assert.Single(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Card heading");
            var headingOrigin = heading.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(headingOrigin);
            Assert.True(heading.Bounds.Width > 0 && heading.Bounds.Height > 0);
            Assert.True(heading.IsArrangeValid);
            Assert.True(card.Bounds.Y > 250, $"The Card must exercise a non-zero layout offset; got {card.Bounds}.");

            using var frame = new RenderTargetBitmap(new PixelSize((int)window.ClientSize.Width, (int)window.ClientSize.Height));
            frame.Render(presenter);
            using var encoded = new MemoryStream();
            frame.Save(encoded, new PngBitmapEncoderOptions());
            encoded.Position = 0;
            using var pixels = SKBitmap.Decode(encoded);
            Assert.NotNull(pixels);

            var origin = headingOrigin!.Value;
            var left = Math.Clamp((int)Math.Floor(origin.X), 0, pixels!.Width);
            var top = Math.Clamp((int)Math.Floor(origin.Y), 0, pixels.Height);
            var right = Math.Clamp((int)Math.Ceiling(origin.X + heading.Bounds.Width), 0, pixels.Width);
            var bottom = Math.Clamp((int)Math.Ceiling(origin.Y + heading.Bounds.Height), 0, pixels.Height);
            var visibleGlyphPixels = 0;
            for (var y = top; y < bottom; y++)
            for (var x = left; x < right; x++)
            {
                var pixel = pixels.GetPixel(x, y);
                if (pixel.Alpha > 0 && pixel.Red > 190 && pixel.Green > 190 && pixel.Blue > 190)
                    visibleGlyphPixels++;
            }

            Assert.True(visibleGlyphPixels > 0,
                $"Card heading has valid layout bounds ({origin}, {heading.Bounds.Size}) but produced no visible light glyph pixels.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static int CountPixelsNearColor(SKBitmap pixels, Point origin, Size size, Color expected, int tolerance)
    {
        var left = Math.Clamp((int)Math.Floor(origin.X), 0, pixels.Width);
        var top = Math.Clamp((int)Math.Floor(origin.Y), 0, pixels.Height);
        var right = Math.Clamp((int)Math.Ceiling(origin.X + size.Width), 0, pixels.Width);
        var bottom = Math.Clamp((int)Math.Ceiling(origin.Y + size.Height), 0, pixels.Height);
        var count = 0;
        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            var pixel = pixels.GetPixel(x, y);
            if (Math.Abs(pixel.Red - expected.R) <= tolerance &&
                Math.Abs(pixel.Green - expected.G) <= tolerance &&
                Math.Abs(pixel.Blue - expected.B) <= tolerance)
                count++;
        }
        return count;
    }

    private static SKBitmap RenderSkiaFrame(Control presenter, PixelSize size)
    {
        using var frame = new RenderTargetBitmap(size);
        frame.Render(presenter);
        using var encoded = new MemoryStream();
        frame.Save(encoded, new PngBitmapEncoderOptions());
        encoded.Position = 0;
        return SKBitmap.Decode(encoded)
            ?? throw new InvalidOperationException("Skia could not decode the rendered Card frame.");
    }

    private static int CountShadowPixelChanges(
        SKBitmap withoutShadow,
        SKBitmap withShadow,
        int cardX,
        int cardY,
        int cardWidth,
        int cardHeight,
        int margin)
    {
        Assert.Equal(withoutShadow.Width, withShadow.Width);
        Assert.Equal(withoutShadow.Height, withShadow.Height);
        var left = Math.Clamp(cardX - margin, 0, withShadow.Width);
        var top = Math.Clamp(cardY - margin, 0, withShadow.Height);
        var right = Math.Clamp(cardX + cardWidth + margin, left, withShadow.Width);
        var bottom = Math.Clamp(cardY + cardHeight + margin, top, withShadow.Height);
        var cardRight = cardX + cardWidth;
        var cardBottom = cardY + cardHeight;
        var count = 0;

        for (var y = top; y < bottom; y++)
        for (var x = left; x < right; x++)
        {
            // The test is specifically about the outer shadow, not pixels painted by the Card itself.
            if (x >= cardX && x < cardRight && y >= cardY && y < cardBottom)
                continue;

            var before = withoutShadow.GetPixel(x, y);
            var after = withShadow.GetPixel(x, y);
            var difference = Math.Abs(after.Red - before.Red) +
                             Math.Abs(after.Green - before.Green) +
                             Math.Abs(after.Blue - before.Blue) +
                             Math.Abs(after.Alpha - before.Alpha);
            if (difference > 4)
                count++;
        }

        return count;
    }

    private static int ColorDistance(SKColor actual, Color expected) =>
        Math.Abs(actual.Red - expected.R) + Math.Abs(actual.Green - expected.G) + Math.Abs(actual.Blue - expected.B);
}
