using Wcl.Compat;
using Wcl.IR;
using Wcl.Parser;
using Xunit;

namespace Wcl.Tests;

public sealed class VisualStateParserTests
{
    private const string Prefix = """
        <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <Button>
                <Button.Template>
                    <ControlTemplate>
                        <Border>
                            <VisualStateManager.VisualStateGroups>
                                <VisualStateGroup x:Name="CommonStates">
                                    <VisualState x:Name="Normal" />
                                    <VisualState x:Name="PointerOver">
                                        <VisualState.Setters>
                                            <Setter Target="Surface.Opacity" Value="0.75" />
                                        </VisualState.Setters>
                                    </VisualState>
                                </VisualStateGroup>
                            </VisualStateManager.VisualStateGroups>
                        </Border>
                    </ControlTemplate>
                </Button.Template>
            </Button>
        </Window>
        """;

    [Fact]
    public void ParsesVisualStateGroupsAndLiteralSettersIntoBackendNeutralIr()
    {
        var document = WclXamlParser.Parse(Prefix);
        var button = document.Root.Children[0];
        var template = Assert.Single(button.PropertyElements).ControlTemplate!;
        var root = template.VisualRoot;
        var definition = Assert.IsType<WclVisualStateGroupsDefinition>(root.VisualStateGroups);

        var group = Assert.Single(definition.Groups);
        Assert.Equal("CommonStates", group.Name);
        Assert.Collection(group.States,
            state => Assert.Equal("Normal", state.Name),
            state =>
            {
                Assert.Equal("PointerOver", state.Name);
                var setter = Assert.Single(state.Setters);
                Assert.Equal("Surface.Opacity", setter.Target);
                Assert.Equal("0.75", setter.Value);
                Assert.True(setter.Source.Line > 0);
            });
    }

    [Fact]
    public void ParsesAttachedGridAndTrackLayoutSetterTargets()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="LayoutStates">
                            <VisualState x:Name="Compact">
                                <VisualState.Setters>
                                    <Setter Target="PageGrid.RowDefinitions" Value="Auto,*" />
                                    <Setter Target="PageGrid.ColumnDefinitions" Value="*" />
                                    <Setter Target="Card.Grid.Row" Value="1" />
                                    <Setter Target="Card.Grid.Column" Value="0" />
                                    <Setter Target="Card.Grid.RowSpan" Value="2" />
                                    <Setter Target="Card.Grid.ColumnSpan" Value="1" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var setters = Assert.Single(WclXamlParser.Parse(xaml).Root.Children[0].VisualStateGroups!.Groups).States[0].Setters;

        Assert.Collection(setters,
            setter => Assert.Equal("PageGrid.RowDefinitions", setter.Target),
            setter => Assert.Equal("PageGrid.ColumnDefinitions", setter.Target),
            setter => Assert.Equal("Card.Grid.Row", setter.Target),
            setter => Assert.Equal("Card.Grid.Column", setter.Target),
            setter => Assert.Equal("Card.Grid.RowSpan", setter.Target),
            setter => Assert.Equal("Card.Grid.ColumnSpan", setter.Target));
    }

    [Theory]
    [InlineData("Card.Other.Row")]
    [InlineData("Card.Grid.Margin.Extra")]
    public void RejectsUnsupportedAttachedVisualStateSetterTargetShapes(string target)
    {
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="LayoutStates">
                            <VisualState x:Name="Compact">
                                <VisualState.Setters>
                                    <Setter Target="{{target}}" Value="0" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));
        Assert.Contains("Setter Target must use", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void ParsesGeneratedDurationForSingleVisualTransition()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="CommonStates">
                            <VisualStateGroup.Transitions>
                                <VisualTransition GeneratedDuration="0:0:0.25" />
                            </VisualStateGroup.Transitions>
                            <VisualState x:Name="Normal" />
                            <VisualState x:Name="PointerOver" />
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var group = Assert.Single(WclXamlParser.Parse(xaml).Root.Children[0].VisualStateGroups!.Groups);

        Assert.Equal(TimeSpan.FromMilliseconds(250), group.GeneratedDuration);
    }

    [Fact]
    public void ParsesAdaptiveTriggerMinimumWindowDimensionsIntoIr()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="WindowWidthStates">
                            <VisualState x:Name="Compact">
                                <VisualState.StateTriggers>
                                    <AdaptiveTrigger MinWindowWidth="0" />
                                </VisualState.StateTriggers>
                            </VisualState>
                            <VisualState x:Name="Expanded">
                                <VisualState.StateTriggers>
                                    <AdaptiveTrigger MinWindowWidth="1008" MinWindowHeight="600" />
                                </VisualState.StateTriggers>
                                <VisualState.Setters>
                                    <Setter Target="Content.Margin" Value="24" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var group = Assert.Single(WclXamlParser.Parse(xaml).Root.Children[0].VisualStateGroups!.Groups);
        Assert.Equal(0, group.States[0].AdaptiveTrigger!.MinWindowWidth);
        Assert.Equal(0, group.States[0].AdaptiveTrigger!.MinWindowHeight);
        Assert.False(group.States[0].AdaptiveTrigger!.IsContainerScope);
        Assert.Equal(1008, group.States[1].AdaptiveTrigger!.MinWindowWidth);
        Assert.Equal(600, group.States[1].AdaptiveTrigger!.MinWindowHeight);
        Assert.True(group.States[1].AdaptiveTrigger!.Source.Line > 0);
        Assert.Equal("Content.Margin", Assert.Single(group.States[1].Setters).Target);
    }

    [Fact]
    public void ParsesContainerAdaptiveTriggerDimensionsIntoIr()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Border>
                        <VisualStateManager.VisualStateGroups>
                            <VisualStateGroup x:Name="CardWidthStates">
                                <VisualState x:Name="Compact">
                                    <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                </VisualState>
                                <VisualState x:Name="Expanded">
                                    <VisualState.StateTriggers><AdaptiveTrigger MinWidth="320" MinHeight="180" /></VisualState.StateTriggers>
                                </VisualState>
                            </VisualStateGroup>
                        </VisualStateManager.VisualStateGroups>
                    </Border>
                </Grid>
            </Window>
            """;

        var nestedRoot = WclXamlParser.Parse(xaml).Root.Children[0].Children[0];
        var group = Assert.Single(nestedRoot.VisualStateGroups!.Groups);
        Assert.True(group.States[0].AdaptiveTrigger!.IsContainerScope);
        Assert.Equal(0, group.States[0].AdaptiveTrigger!.MinWindowWidth);
        Assert.Equal(320, group.States[1].AdaptiveTrigger!.MinWindowWidth);
        Assert.Equal(180, group.States[1].AdaptiveTrigger!.MinWindowHeight);
    }

    [Theory]
    [InlineData("<VisualState x:Name=\"Compact\"><VisualState.StateTriggers><AdaptiveTrigger /></VisualState.StateTriggers></VisualState>", "requires MinWindowWidth")]
    [InlineData("<VisualState x:Name=\"Compact\"><VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth=\"-1\" /></VisualState.StateTriggers></VisualState>", "between 0 and 32768")]
    [InlineData("<VisualState x:Name=\"Compact\"><VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth=\"NaN\" /></VisualState.StateTriggers></VisualState>", "between 0 and 32768")]
    [InlineData("<VisualState x:Name=\"Compact\"><VisualState.StateTriggers><AdaptiveTrigger MinWidth=\"640\" /></VisualState.StateTriggers></VisualState>", "cannot mix Window-scoped and container-scoped")]
    [InlineData("<VisualState x:Name=\"Compact\"><VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth=\"0\" MinWidth=\"640\" /></VisualState.StateTriggers></VisualState>", "cannot mix MinWindowWidth/MinWindowHeight with MinWidth/MinHeight")]
    public void RejectsMalformedAdaptiveTriggerDeclarations(string visualStateMarkup, string expectedMessage)
    {
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="WindowWidthStates">
                            <VisualState x:Name="Baseline">
                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="0" /></VisualState.StateTriggers>
                            </VisualState>
                            {{visualStateMarkup}}
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));
        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RejectsAdaptiveTriggerGroupWithoutAnAlwaysActiveBaseline()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="WindowWidthStates">
                            <VisualState x:Name="Wide">
                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="641" /></VisualState.StateTriggers>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));
        Assert.Contains("exactly one baseline state", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void CompatibilityRegistryAcceptsVisualStateGroupsOnTemplateVisualRoot()
    {
        var root = WclXamlParser.Parse(Prefix).Root.Children[0]
            .PropertyElements.Single().ControlTemplate!.VisualRoot;

        var descriptor = WclCompatibilityRegistry.Resolve(root);

        Assert.Equal(WclControlKind.Border, descriptor.Kind);
    }

    [Theory]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualStateGroup.Transitions><VisualTransition /></VisualStateGroup.Transitions></VisualStateGroup>", "GeneratedDuration")]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualStateGroup.Transitions><VisualTransition GeneratedDuration=\"-1\" /></VisualStateGroup.Transitions></VisualStateGroup>", "non-negative")]
    [InlineData("<VisualStateGroup />", "x:Name")]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualState x:Name=\"A\" /><VisualState x:Name=\"A\" /></VisualStateGroup>", "duplicated")]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualState x:Name=\"A\"><VisualState.Setters><Setter Value=\"1\" /></VisualState.Setters></VisualState></VisualStateGroup>", "Target")]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualState x:Name=\"A\"><VisualState.Setters><Setter Target=\"Surface.Opacity\" Value=\"{Binding Value}\" /></VisualState.Setters></VisualState></VisualStateGroup>", "literals")]
    [InlineData("<VisualStateGroup x:Name=\"Common\"><VisualState x:Name=\"A\"><VisualState.Setters><Setter Target=\"Opacity\" Value=\"1\" /></VisualState.Setters></VisualState></VisualStateGroup>", "ElementName.PropertyName")]
    public void RejectsMalformedVisualStateDeclarations(string groupMarkup, string expectedMessage)
    {
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>{{groupMarkup}}</VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void PreservesSetterWhitespaceAndEmptyValuesAndUnescapesLiteralBraces()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="A">
                            <VisualState x:Name="Ready">
                                <VisualState.Setters>
                                    <Setter Target="Label.Text" Value="  ready  " />
                                    <Setter Target="Empty.Text" Value="" />
                                    <Setter Target="Literal.Text" Value="{}{x}" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var groups = WclXamlParser.Parse(xaml).Root.Children[0].VisualStateGroups!;
        var setters = Assert.Single(Assert.Single(groups.Groups).States).Setters;
        Assert.Equal("  ready  ", setters[0].Value);
        Assert.Equal("", setters[1].Value);
        Assert.Equal("{x}", setters[2].Value);
    }

    [Fact]
    public void RejectsDuplicateStateNamesAcrossGroupsOnOneTemplateRoot()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="CommonStates">
                            <VisualState x:Name="Normal" />
                        </VisualStateGroup>
                        <VisualStateGroup x:Name="FocusStates">
                            <VisualState x:Name="Normal" />
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));
        Assert.Contains("duplicated in this template", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsDuplicateVisualStateGroupsPropertyElements()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <VisualStateManager.VisualStateGroups />
                    <VisualStateManager.VisualStateGroups />
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => WclXamlParser.Parse(xaml));

        Assert.Contains("only once", exception.Message, StringComparison.Ordinal);
    }
}
