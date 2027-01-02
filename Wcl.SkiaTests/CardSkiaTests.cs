using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Avalonia.Threading;
using SkiaSharp;
using Wcl.Parser;
using Wcl.Render;
using Xunit;

namespace Wcl.SkiaTests;

[Collection(SkiaHeadlessCollection.Name)]
public sealed class CardSkiaTests
{
    public CardSkiaTests(SkiaHeadlessFixture fixture) => _ = fixture;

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
}
