using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Render;
using Wcl.IR;
using Wcl.Parser;
using Wcl.Runtime;
using Wcl.Theme;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclScrollViewerTests
{
    public WclScrollViewerTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void RuntimeScrollViewerMaterializesContentAndVisibilitySettings()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ScrollViewer Width="240" Height="120"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Hidden"
                                  BringIntoViewOnFocusChange="False"
                                  AllowAutoHide="False">
                        <TextBlock Text="Scrollable content" Height="420" />
                    </ScrollViewer>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclScrollViewer>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclScrollViewer>(Assert.Single(presenter.Children));

        Assert.Equal(WclScrollBarVisibility.Disabled, runtime.HorizontalScrollBarVisibility);
        Assert.Equal(WclScrollBarVisibility.Hidden, runtime.VerticalScrollBarVisibility);
        Assert.False(runtime.BringIntoViewOnFocusChange);
        Assert.False(runtime.AllowAutoHide);
        Assert.Equal(ScrollBarVisibility.Disabled, native.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Hidden, native.VerticalScrollBarVisibility);
        Assert.False(native.BringIntoViewOnFocusChange);
        Assert.False(ScrollViewer.GetAllowAutoHide(native));
        Assert.IsType<TextBlock>(native.Content);
        Assert.Equal("Scrollable content", ((TextBlock)native.Content!).Text);
    }

    [Fact]
    public void RuntimeScrollViewerAllowAutoHideControlsOverlayVersusReservedGutterGeometry()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="500" Height="220">
                <StackPanel Orientation="Horizontal" Spacing="12">
                    <ScrollViewer Width="220" Height="160"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Visible"
                                  AllowAutoHide="True">
                        <Border Height="420" />
                    </ScrollViewer>
                    <ScrollViewer Width="220" Height="160"
                                  HorizontalScrollBarVisibility="Disabled"
                                  VerticalScrollBarVisibility="Visible"
                                  AllowAutoHide="False">
                        <Border Height="420" />
                    </ScrollViewer>
                </StackPanel>
            </Window>
            """;

        var application = Application.Current!;
        var fluentTheme = new FluentTheme();
        application.Styles.Add(fluentTheme);
        Wcl.Theme.WclTheme.Apply(application, WclThemeVariant.Light);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var scrollViewers = window.GetVisualDescendants()
                .OfType<Wcl.Controls.WclScrollViewer>()
                .OrderBy(viewer => viewer.Bounds.X)
                .ToArray();
            Assert.Equal(2, scrollViewers.Length);

            foreach (var scrollViewer in scrollViewers)
                scrollViewer.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var overlayPresenter = Assert.Single(scrollViewers[0].GetVisualDescendants()
                .OfType<ScrollContentPresenter>(), presenter => presenter.Name == "PART_ContentPresenter");
            var overlayBar = Assert.Single(scrollViewers[0].GetVisualDescendants()
                .OfType<ScrollBar>(), bar => bar.Orientation == Orientation.Vertical);
            var reservedPresenter = Assert.Single(scrollViewers[1].GetVisualDescendants()
                .OfType<ScrollContentPresenter>(), presenter => presenter.Name == "PART_ContentPresenter");
            var reservedBar = Assert.Single(scrollViewers[1].GetVisualDescendants()
                .OfType<ScrollBar>(), bar => bar.Orientation == Orientation.Vertical);

            Assert.True(overlayBar.Bounds.Width > 0);
            Assert.True(reservedBar.Bounds.Width > 0);
            Assert.Equal(scrollViewers[0].Bounds.Width, overlayPresenter.Bounds.Width, precision: 2);
            Assert.Equal(scrollViewers[0].Bounds.Height, overlayPresenter.Bounds.Height, precision: 2);
            Assert.Equal(scrollViewers[1].Bounds.Width - reservedBar.Bounds.Width, reservedPresenter.Bounds.Width, precision: 2);
            Assert.Equal(scrollViewers[1].Bounds.Height, reservedPresenter.Bounds.Height, precision: 2);
            Assert.True(overlayPresenter.Bounds.Width > reservedPresenter.Bounds.Width);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void RuntimeScrollViewerPropertyChangesUpdateNativeControl()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ScrollViewer Content="Content" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclScrollViewer>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclScrollViewer>(Assert.Single(presenter.Children));

        var platformDefaultAllowAutoHide = ScrollViewer.GetAllowAutoHide(native);
        runtime.HorizontalScrollBarVisibility = WclScrollBarVisibility.Visible;
        runtime.VerticalScrollBarVisibility = WclScrollBarVisibility.Disabled;
        runtime.BringIntoViewOnFocusChange = false;
        runtime.AllowAutoHide = true;
        Assert.True(ScrollViewer.GetAllowAutoHide(native));
        runtime.AllowAutoHide = false;
        Assert.False(ScrollViewer.GetAllowAutoHide(native));
        runtime.AllowAutoHide = null;
        Assert.Equal(platformDefaultAllowAutoHide, ScrollViewer.GetAllowAutoHide(native));

        Assert.Equal(ScrollBarVisibility.Visible, native.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Disabled, native.VerticalScrollBarVisibility);
        Assert.False(native.BringIntoViewOnFocusChange);
    }

    [Fact]
    public void ScrollViewerSupportsImplicitStyleSetters()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel.Resources>
                        <Style TargetType="ScrollViewer">
                            <Setter Property="HorizontalScrollBarVisibility" Value="Visible" />
                            <Setter Property="VerticalScrollBarVisibility" Value="Disabled" />
                            <Setter Property="BringIntoViewOnFocusChange" Value="False" />
                            <Setter Property="AllowAutoHide" Value="False" />
                        </Style>
                    </StackPanel.Resources>
                    <ScrollViewer Content="Styled content" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclScrollViewer>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclScrollViewer>(Assert.Single(presenter.Children));

        Assert.True(runtime.TryFindResource("__wcl_implicit_style__:ScrollViewer", out var styleResource));
        var runtimeStyle = Assert.IsType<WclStyle>(styleResource);
        Assert.Equal(4, runtimeStyle.Setters.Count);
        Assert.Equal(WclScrollBarVisibility.Visible, Assert.IsType<WclScrollBarVisibility>(runtimeStyle.Setters[0].Value));
        Assert.True(runtime.HasStyleValue(WclScrollViewer.HorizontalScrollBarVisibilityProperty, runtimeStyle.Setters[0]));
        Assert.Equal(WclScrollBarVisibility.Visible, runtime.HorizontalScrollBarVisibility);
        Assert.Equal(WclScrollBarVisibility.Disabled, runtime.VerticalScrollBarVisibility);
        Assert.False(runtime.BringIntoViewOnFocusChange);
        Assert.False(runtime.AllowAutoHide);
        Assert.False(ScrollViewer.GetAllowAutoHide(native));
        Assert.Equal(ScrollBarVisibility.Visible, native.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Disabled, native.VerticalScrollBarVisibility);
    }

    [Fact]
    public void DirectBuilderSupportsScrollViewerContentAndProperties()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ScrollViewer Content="Direct content"
                              HorizontalScrollBarVisibility="Hidden"
                              VerticalScrollBarVisibility="Visible"
                              BringIntoViewOnFocusChange="False"
                              AllowAutoHide="False" />
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var scrollViewer = Assert.IsType<Wcl.Controls.WclScrollViewer>(window.Content);

        Assert.Equal("Direct content", scrollViewer.Content);
        Assert.Equal(ScrollBarVisibility.Hidden, scrollViewer.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Visible, scrollViewer.VerticalScrollBarVisibility);
        Assert.False(scrollViewer.BringIntoViewOnFocusChange);
        Assert.False(ScrollViewer.GetAllowAutoHide(scrollViewer));
    }
    [Fact]
    public void RuntimeScrollViewerRejectsMultipleContentChildren()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ScrollViewer>
                    <TextBlock Text="First" />
                    <TextBlock Text="Second" />
                </ScrollViewer>
            </Window>
            """;

        Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
    }

    [Fact]
    public void RuntimeScrollViewerRejectsContentAttributeCombinedWithChild()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ScrollViewer Content="Attribute content">
                    <TextBlock Text="Child content" />
                </ScrollViewer>
            </Window>
            """;

        Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
    }

}
