using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Parser;
using Wcl.Render;
using Wcl.IR;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclTextBlockTypographyTests
{
    public WclTextBlockTypographyTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void RuntimeTextBlockAppliesFontSizeAndWeightToNativeTextBlock()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="Heading" FontSize="26" FontWeight="SemiBold" LineHeight="36" />
                    <TextBlock Text="Body" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var heading = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[0]);
        var body = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[1]);

        Assert.Equal(26, heading.FontSize);
        Assert.Equal(WclFontWeight.SemiBold, heading.FontWeight);
        Assert.Equal(36, heading.LineHeight);
        Assert.True(double.IsNaN(body.LineHeight));
        Assert.Equal(14, body.FontSize);
        Assert.Equal(WclFontWeight.Normal, body.FontWeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var nativeHeading = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Heading");
            var nativeBody = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Body");
            Assert.Equal(26, nativeHeading.FontSize);
            Assert.Equal(FontWeight.SemiBold, nativeHeading.FontWeight);
            Assert.Equal(36, nativeHeading.LineHeight);
            Assert.Equal(14, nativeBody.FontSize);
            Assert.Equal(FontWeight.Normal, nativeBody.FontWeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeTextBlockTypographyBindingsUpdateLive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="Bound heading"
                           FontSize="{Binding Size}"
                           FontWeight="{Binding Weight}" />
            </Window>
            """;
        var model = new TypographyModel(19, "Medium");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeText = Assert.IsType<TextBlock>(window.Content);

        Assert.Equal(19, nativeText.FontSize);
        Assert.Equal(FontWeight.Medium, nativeText.FontWeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(19, nativeText.FontSize);
            Assert.Equal(FontWeight.Medium, nativeText.FontWeight);

            model.Size = 31;
            model.Weight = "Bold";
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(31, nativeText.FontSize);
            Assert.Equal(FontWeight.Bold, nativeText.FontWeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void LegacyBuilderProjectsTextBlockLineHeight()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="Legacy" LineHeight="24" />
            </Window>
            """;
        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var textBlock = Assert.IsType<TextBlock>(window.Content);
        Assert.Equal(24, textBlock.LineHeight);
        window.Close();
    }

    [Fact]
    public void RuntimeTextBlockLineHeightBindingUpdatesLive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="Bound body" LineHeight="{Binding LineHeight}" />
            </Window>
            """;
        var model = new LineHeightModel(20);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeText = Assert.IsType<TextBlock>(window.Content);
        Assert.Equal(20, nativeText.LineHeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            model.LineHeight = 28;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(28, nativeText.LineHeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeTextBlockSupportsLineHeightStyleSettersAndStaticResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="TitleLineHeight">36</x:Double>
                    <Style TargetType="TextBlock">
                        <Setter Property="LineHeight" Value="24" />
                    </Style>
                    <Style x:Key="ResourceLineHeight" TargetType="TextBlock">
                        <Setter Property="LineHeight" Value="{StaticResource TitleLineHeight}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBlock Text="Explicit" LineHeight="{StaticResource TitleLineHeight}" />
                    <TextBlock Text="Styled" />
                    <TextBlock Text="Resource styled" Style="{StaticResource ResourceLineHeight}" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var explicitText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[0]);
        var styledText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[1]);
        var resourceStyledText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[2]);
        Assert.Equal(36, explicitText.LineHeight);
        Assert.Equal(24, styledText.LineHeight);
        Assert.Equal(36, resourceStyledText.LineHeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var nativeExplicit = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Explicit");
            var nativeStyled = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Styled");
            var nativeResourceStyled = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Resource styled");
            Assert.Equal(36, nativeExplicit.LineHeight);
            Assert.Equal(24, nativeStyled.LineHeight);
            Assert.Equal(36, nativeResourceStyled.LineHeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeTextBlockSupportsDirectAndStyleDynamicLineHeightResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Window.Resources>
                    <Style TargetType="TextBlock">
                        <Setter Property="LineHeight" Value="{DynamicResource LiveStyleLineHeight}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBlock Text="Dynamic body" LineHeight="{DynamicResource LiveLineHeight}" />
                    <TextBlock Text="Dynamic styled body" />
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveLineHeight", 20d);
        resources.Add("LiveStyleLineHeight", 24d);
        var window = new WclRenderBuilder(applicationResources: resources).BuildRuntimeWindow(WclXamlParser.Parse(xaml));

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var directText = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Dynamic body");
            var styledText = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Dynamic styled body");
            Assert.Equal(20, directText.LineHeight);
            Assert.Equal(24, styledText.LineHeight);

            resources.Set("LiveLineHeight", 28d);
            resources.Set("LiveStyleLineHeight", 32d);
            Assert.Equal(28, directText.LineHeight);
            Assert.Equal(32, styledText.LineHeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeTextBlockSupportsTypographyStyleSettersAndStaticResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="HeaderSize">28</x:Double>
                    <x:String x:Key="HeaderWeight">Bold</x:String>
                    <Style TargetType="TextBlock">
                        <Setter Property="FontSize" Value="17" />
                        <Setter Property="FontWeight" Value="Medium" />
                    </Style>
                    <Style x:Key="ResourceTypography" TargetType="TextBlock">
                        <Setter Property="FontSize" Value="{StaticResource HeaderSize}" />
                        <Setter Property="FontWeight" Value="{StaticResource HeaderWeight}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBlock Text="Explicit" FontSize="{StaticResource HeaderSize}"
                               FontWeight="{StaticResource HeaderWeight}" />
                    <TextBlock Text="Styled" />
                    <TextBlock Text="Resource styled" Style="{StaticResource ResourceTypography}" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var explicitText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[0]);
        var styledText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[1]);
        var resourceStyledText = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[2]);

        Assert.Equal(28, explicitText.FontSize);
        Assert.Equal(WclFontWeight.Bold, explicitText.FontWeight);
        Assert.Equal(17, styledText.FontSize);
        Assert.Equal(WclFontWeight.Medium, styledText.FontWeight);
        Assert.Equal(28, resourceStyledText.FontSize);
        Assert.Equal(WclFontWeight.Bold, resourceStyledText.FontWeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var nativeExplicit = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Explicit");
            var nativeStyled = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Styled");
            var nativeResourceStyled = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Resource styled");
            Assert.Equal(28, nativeExplicit.FontSize);
            Assert.Equal(FontWeight.Bold, nativeExplicit.FontWeight);
            Assert.Equal(17, nativeStyled.FontSize);
            Assert.Equal(FontWeight.Medium, nativeStyled.FontWeight);
            Assert.Equal(28, nativeResourceStyled.FontSize);
            Assert.Equal(FontWeight.Bold, nativeResourceStyled.FontWeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeTextBlockSupportsDirectAndStyleDynamicTypographyResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="TextBlock">
                        <Setter Property="FontWeight" Value="{DynamicResource LiveWeight}" />
                    </Style>
                </Window.Resources>
                <TextBlock Text="Dynamic heading" FontSize="{DynamicResource LiveSize}" />
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveSize", 20d);
        resources.Add("LiveWeight", "SemiBold");
        var window = new WclRenderBuilder(applicationResources: resources).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var nativeText = Assert.IsType<TextBlock>(window.Content);

        Assert.Equal(20, nativeText.FontSize);
        Assert.Equal(FontWeight.SemiBold, nativeText.FontWeight);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            resources.Set("LiveSize", 32d);
            resources.Set("LiveWeight", "Bold");

            Assert.Equal(32, nativeText.FontSize);
            Assert.Equal(FontWeight.Bold, nativeText.FontWeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.5")]
    [InlineData("513")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void RuntimeTextBlockRejectsInvalidFontSize(string value)
    {
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(
                $"""<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock FontSize="{value}" /></Window>""")));

        Assert.Contains("FontSize", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.5")]
    [InlineData("1025")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void RuntimeTextBlockRejectsInvalidLineHeight(string value)
    {
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(
                $"""<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock LineHeight="{value}" /></Window>""")));

        Assert.Contains("LineHeight", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeTextBlockRejectsUnknownFontWeight()
    {
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(
                """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock FontWeight="UltraBlack" /></Window>""")));

        Assert.Contains("FontWeight", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeTextBlockDependencyPropertiesValidateFontMetrics()
    {
        var text = new WclTextBlock();

        Assert.Throws<ArgumentException>(() => text.FontSize = double.NaN);
        Assert.Throws<ArgumentException>(() => text.FontSize = 0);
        Assert.Throws<ArgumentException>(() => text.FontSize = 513);
        Assert.Throws<ArgumentException>(() => text.LineHeight = 0);
        Assert.Throws<ArgumentException>(() => text.LineHeight = 1025);
        Assert.Throws<ArgumentException>(() => text.LineHeight = double.PositiveInfinity);
        Assert.Throws<ArgumentException>(() => text.FontWeight = (WclFontWeight)99);

        text.FontSize = 512;
        text.LineHeight = 1024;
        text.FontWeight = WclFontWeight.Bold;
        Assert.Equal(512, text.FontSize);
        Assert.Equal(1024, text.LineHeight);
        Assert.Equal(WclFontWeight.Bold, text.FontWeight);
    }

    private sealed class LineHeightModel(double lineHeight) : INotifyPropertyChanged
    {
        private double _lineHeight = lineHeight;
        public event PropertyChangedEventHandler? PropertyChanged;

        public double LineHeight
        {
            get => _lineHeight;
            set
            {
                if (_lineHeight.Equals(value)) return;
                _lineHeight = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LineHeight)));
            }
        }
    }

    private sealed class TypographyModel(double size, string weight) : INotifyPropertyChanged
    {
        private double _size = size;
        private string _weight = weight;

        public event PropertyChangedEventHandler? PropertyChanged;

        public double Size
        {
            get => _size;
            set
            {
                if (_size == value) return;
                _size = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Size)));
            }
        }

        public string Weight
        {
            get => _weight;
            set
            {
                if (_weight == value) return;
                _weight = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Weight)));
            }
        }
    }
}
