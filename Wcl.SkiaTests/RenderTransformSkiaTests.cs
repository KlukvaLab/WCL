using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
    public void RuntimeTransformMutationUpdatesRenderedPixelsAndPointerHitTesting()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="80">
                <Grid>
                    <Button Width="20" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="#FFFF0000" />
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
            var nativeButton = Assert.Single(presenter.Children);
            var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var clicks = 0;
            nativeButton.AddHandler(Button.ClickEvent, (_, _) => clicks++);

            runtimeButton.RenderTransform = new Wcl.Runtime.WclTranslateTransform(30, 10);
            Dispatcher.UIThread.RunJobs();

            var firstTransform = Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeButton.RenderTransform);
            Assert.Equal(30, firstTransform.X);
            Assert.Equal(10, firstTransform.Y);
            using (var firstFrame = Render(presenter, 120, 80))
            {
                Assert.True(IsRed(firstFrame.GetPixel(35, 15)),
                    $"First transform was not rendered at (35,15): {DescribeColorBounds(firstFrame, IsRed)}.");
                AssertNotRed(firstFrame, 5, 5, "the old layout position should be empty after the first mutation");
            }
            Click(window, new Point(35, 15));
            Assert.Equal(1, clicks);

            runtimeButton.RenderTransform = new Wcl.Runtime.WclTranslateTransform(60, 30);
            Dispatcher.UIThread.RunJobs();

            var secondTransform = Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeButton.RenderTransform);
            Assert.Equal(60, secondTransform.X);
            Assert.Equal(30, secondTransform.Y);
            using (var secondFrame = Render(presenter, 120, 80))
            {
                Assert.True(IsRed(secondFrame.GetPixel(65, 35)),
                    $"Second transform was not rendered at (65,35): {DescribeColorBounds(secondFrame, IsRed)}.");
                AssertNotRed(secondFrame, 35, 15, "the previous transformed position should be empty");
            }
            Click(window, new Point(35, 15));
            Assert.Equal(1, clicks);
            Click(window, new Point(65, 35));
            Assert.Equal(2, clicks);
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

    [Fact]
    public void MouseInputHitsTranslatedButtonAtItsRenderedPosition()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="160" Height="100">
                <Grid>
                    <Button Width="30" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="#FFFF0000">
                        <Button.RenderTransform>
                            <TranslateTransform X="50" Y="30" />
                        </Button.RenderTransform>
                    </Button>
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
            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            Click(window, new Point(5, 5));
            Assert.Equal(0, clicks);

            Click(window, new Point(55, 35));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void IsHitTestVisibleFalsePreventsClicksOnTransformedButton()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="160" Height="100">
                <Grid>
                    <Button Width="30" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            IsHitTestVisible="False"
                            Background="#FFFF0000">
                        <Button.RenderTransform>
                            <TranslateTransform X="50" Y="30" />
                        </Button.RenderTransform>
                    </Button>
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
            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            Click(window, new Point(55, 35));
            Assert.Equal(0, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void MouseInputHitsScaledButtonOutsideItsUntransformedBounds()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="20" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0.5,0.5"
                            Background="#FF00AA00">
                        <Button.RenderTransform>
                            <ScaleTransform ScaleX="2" ScaleY="2" />
                        </Button.RenderTransform>
                    </Button>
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
            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            // (25,25) is inside the scaled 40x40 rectangle but outside
            // the original 20x20 layout rectangle.
            Click(window, new Point(25, 25));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void MouseInputHitsRotatedButtonOutsideItsUntransformedBounds()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0.5,0.5"
                            Background="#FF0000FF">
                        <Button.RenderTransform>
                            <RotateTransform Angle="90" />
                        </Button.RenderTransform>
                    </Button>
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
            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            // (15,25) is inside the 90-degree rotated rectangle but outside
            // the original untransformed 40x20 layout rectangle.
            Click(window, new Point(15, 25));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void ClipToBoundsExcludesTransformedPixelsFromHitTestingOutsideClip()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="80">
                <Grid>
                    <Border Width="50" Height="40"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            ClipToBounds="True">
                        <Grid>
                            <Button Width="30" Height="20"
                                    HorizontalAlignment="Left" VerticalAlignment="Top"
                                    Background="#FFFF0000">
                                <Button.RenderTransform>
                                    <TranslateTransform X="40" Y="20" />
                                </Button.RenderTransform>
                            </Button>
                        </Grid>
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

            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            // Inside the clip and transformed button.
            Click(window, new Point(45, 25));
            Assert.Equal(1, clicks);

            // Inside the transformed button's bounds, but outside its parent's clip.
            Click(window, new Point(55, 25));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void NegativeScaleKeepsRenderedGeometryAndPointerHitTestingConsistent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0,0"
                            Background="#FFFF0000">
                        <Button.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform ScaleX="-1" ScaleY="1" />
                                <TranslateTransform X="50" Y="0" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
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
            AssertRed(pixels, 15, 5, "negative scale followed by translation should render at the transformed position");
            AssertNotRed(pixels, 5, 5, "the original untransformed position should remain empty");

            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;
            Click(window, new Point(5, 5));
            Assert.Equal(0, clicks);
            Click(window, new Point(15, 5));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void ZeroScaleProducesNoVisibleOrHitTestableButtonGeometry()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0.5,0.5"
                            Background="#FFFF0000">
                        <Button.RenderTransform>
                            <ScaleTransform ScaleX="0" ScaleY="1" />
                        </Button.RenderTransform>
                    </Button>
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
            Assert.Equal("none", DescribeColorBounds(pixels, IsRed));

            var button = Assert.IsAssignableFrom<Button>(Assert.Single(presenter.Children));
            var clicks = 0;
            button.Click += (_, _) => clicks++;
            Click(window, new Point(20, 10));
            Assert.Equal(0, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void NestedTransformsComposeForRenderingAndPointerInput()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="80">
                <Grid>
                    <Border Width="80" Height="50"
                            HorizontalAlignment="Left" VerticalAlignment="Top">
                        <Border.RenderTransform>
                            <TranslateTransform X="30" Y="10" />
                        </Border.RenderTransform>
                        <Grid>
                            <Button Width="20" Height="20"
                                    HorizontalAlignment="Left" VerticalAlignment="Top"
                                    Background="#FFFF0000">
                                <Button.RenderTransform>
                                    <TranslateTransform X="20" Y="10" />
                                </Button.RenderTransform>
                            </Button>
                        </Grid>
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
            using var pixels = Render(presenter, 120, 80);
            AssertRed(pixels, 55, 25, "parent and child translations should compose");
            AssertNotRed(pixels, 25, 5, "the original child location should remain empty");

            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            var clicks = 0;
            button.Click += (_, _) => clicks++;
            Click(window, new Point(55, 25));
            Assert.Equal(1, clicks);
            Click(window, new Point(25, 5));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void PointerMovedReportsCoordinatesInEachTransformedVisualSpace()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="80">
                <Grid>
                    <Border Width="80" Height="50"
                            HorizontalAlignment="Left" VerticalAlignment="Top">
                        <Border.RenderTransform>
                            <TranslateTransform X="30" Y="10" />
                        </Border.RenderTransform>
                        <Grid>
                            <Button Width="20" Height="20"
                                    HorizontalAlignment="Left" VerticalAlignment="Top"
                                    Background="#FFFF0000">
                                <Button.RenderTransform>
                                    <TranslateTransform X="20" Y="10" />
                                </Button.RenderTransform>
                            </Button>
                        </Grid>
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
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            Point? buttonPosition = null;
            Point? presenterPosition = null;
            button.PointerMoved += (_, args) =>
            {
                buttonPosition = args.GetPosition(button);
                presenterPosition = args.GetPosition(presenter);
            };

            window.MouseMove(new Point(55, 25));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(new Point(5, 5), buttonPosition);
            Assert.Equal(new Point(55, 25), presenterPosition);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void PointerMovedReportsLocalCoordinatesUnderRotationAndNonUniformScale()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="100">
                <Grid>
                    <Button Width="30" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            Background="#FFFF0000" RenderTransformOrigin="0,0">
                        <Button.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform ScaleX="1.5" ScaleY="0.75" />
                                <RotateTransform Angle="30" />
                                <TranslateTransform X="30" Y="20" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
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
            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            Point? buttonPosition = null;
            Point? presenterPosition = null;
            button.PointerMoved += (_, args) =>
            {
                buttonPosition = args.GetPosition(button);
                presenterPosition = args.GetPosition(presenter);
            };

            var expectedLocalPoint = new Point(10, 10);
            var transformedPoint = button.TranslatePoint(expectedLocalPoint, window);
            Assert.NotNull(transformedPoint);
            window.MouseMove(transformedPoint!.Value);
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(buttonPosition);
            Assert.InRange(Math.Abs(buttonPosition!.Value.X - expectedLocalPoint.X), 0, 0.01);
            Assert.InRange(Math.Abs(buttonPosition.Value.Y - expectedLocalPoint.Y), 0, 0.01);
            Assert.Equal(transformedPoint.Value, presenterPosition);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void NearSingularScaleProducesFiniteTransformedCoordinates()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0,0" Background="#FFFF0000">
                        <Button.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform ScaleX="0.01" ScaleY="1" />
                                <TranslateTransform X="30" Y="0" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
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

            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            var transformedCenter = button.TranslatePoint(new Point(20, 10), window);
            Assert.NotNull(transformedCenter);
            Assert.True(double.IsFinite(transformedCenter!.Value.X), $"Transformed X was {transformedCenter.Value.X}.");
            Assert.True(double.IsFinite(transformedCenter.Value.Y), $"Transformed Y was {transformedCenter.Value.Y}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.05)]
    [InlineData(0.01)]
    public void NarrowTransformedButtonCanReceivePointerInput(double scaleX)
    {
        var xaml = $"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="100" Height="80">
                <Grid>
                    <Button Width="40" Height="20"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            RenderTransformOrigin="0,0" Background="#FFFF0000">
                        <Button.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform ScaleX="{scaleX.ToString(System.Globalization.CultureInfo.InvariantCulture)}" ScaleY="1" />
                                <TranslateTransform X="30" Y="0" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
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

            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            var clicks = 0;
            button.Click += (_, _) => clicks++;
            var transformedCenter = button.TranslatePoint(new Point(20, 10), window);
            Assert.NotNull(transformedCenter);
            Click(window, transformedCenter!.Value);
            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
            using var pixels = Render(presenter, 100, 80);
            var expectedPixelX = (int)Math.Floor(30 + (20 * scaleX));
            Assert.True(IsRed(pixels.GetPixel(expectedPixelX, 10)),
                $"Expected transformed pixel at ({expectedPixelX},10) for ScaleX={scaleX}; red={DescribeColorBounds(pixels, IsRed)}.");
            Assert.True(clicks > 0,
                $"No click at transformed center {transformedCenter.Value} for ScaleX={scaleX}; bounds={button.Bounds}; transform={button.RenderTransform}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void NestedClipToBoundsRegionsBothRestrictTransformedPointerInput()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="120" Height="80">
                <Grid>
                    <Border Width="60" Height="40"
                            HorizontalAlignment="Left" VerticalAlignment="Top"
                            ClipToBounds="True">
                        <Border Width="40" Height="30"
                                HorizontalAlignment="Left" VerticalAlignment="Top"
                                ClipToBounds="True">
                            <Grid>
                                <Button Width="30" Height="20"
                                        HorizontalAlignment="Left" VerticalAlignment="Top"
                                        Background="#FFFF0000">
                                    <Button.RenderTransform>
                                        <TranslateTransform X="30" Y="20" />
                                    </Button.RenderTransform>
                                </Button>
                            </Grid>
                        </Border>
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

            var button = Assert.Single(window.GetVisualDescendants().OfType<Button>());
            var clicks = 0;
            button.Click += (_, _) => clicks++;

            // (35,25) is within both clips and the translated Button.
            Click(window, new Point(35, 25));
            Assert.Equal(1, clicks);

            // (45,25) is within the outer clip and Button, but outside the inner clip.
            Click(window, new Point(45, 25));
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Click(Window window, Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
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
