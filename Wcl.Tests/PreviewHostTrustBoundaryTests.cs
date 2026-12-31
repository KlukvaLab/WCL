using Wcl.Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Wcl.Parser;
using Wcl.PreviewHost;
using Wcl.Theme;
using Wcl.IR;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class PreviewHostTrustBoundaryTests
{
    public PreviewHostTrustBoundaryTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    private const string EventDocument = """
        <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Button Content="Before" Click="OnDemoButtonClick" />
        </Window>
        """;

    [Fact]
    public void PreviewOptionsDisableDocumentEventsUnlessExplicitlyEnabled()
    {
        var defaults = PreviewOptions.Parse(["--xaml", "view.xaml"]);
        Assert.False(defaults.AllowDocumentEvents);

        var enabled = PreviewOptions.Parse(["--xaml", "view.xaml", "--allow-document-events"]);
        Assert.True(enabled.AllowDocumentEvents);
    }

    [Fact]
    public void PreviewHostDoesNotWireDocumentEventsByDefault()
    {
        var window = App.BuildPreviewWindow(
            WclXamlParser.Parse(EventDocument), WclThemeVariant.Light, allowDocumentEvents: false);
        try
        {
            var button = Assert.IsAssignableFrom<Button>(window.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Before", GetButtonText(button));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PreviewHostOptInEnablesOnlyTheFixedDemoHandler()
    {
        var window = App.BuildPreviewWindow(
            WclXamlParser.Parse(EventDocument), WclThemeVariant.Light, allowDocumentEvents: true);
        try
        {
            var button = Assert.IsAssignableFrom<Button>(window.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("Clicked!", GetButtonText(button));
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PreviewHostOptInKeepsNullDataContextAndRestrictedBindingAllowList()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><TextBox Text="{Binding Secret}" /></StackPanel>
            </Window>
            """;
        var window = App.BuildPreviewWindow(
            WclXamlParser.Parse(xaml), WclThemeVariant.Light, allowDocumentEvents: true);
        try
        {
            var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
            var runtimeTextBox = Assert.IsAssignableFrom<WclTextBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            Assert.Null(runtimeTextBox.DataContext);

            var source = new UnmarkedBindingModel();
            runtimeTextBox.DataContext = source;
            Assert.Equal(0, source.GetterCalls);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void UntrustedDocumentsCannotInstallReflectiveGroupMemberPaths()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView GroupMemberPath="DangerousKey">
                    <ListViewItem Content="A" />
                    <ListViewItem Content="B" />
                </ListView>
            </Window>
            """;
        var window = new WclAvaloniaBuilder().BuildUntrustedRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            var listView = Assert.IsType<Wcl.Controls.WclListView>(window.Content);
            Assert.Equal(string.Empty, listView.GroupMemberPath);
            Assert.Equal(2, listView.Items.Count);
            Assert.DoesNotContain(listView.Items, item => item is Wcl.Controls.WclListViewGroupHeader);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void PreviewHostOptInStillRejectsUnknownHandlerNames()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Before" Click="RunArbitraryMethod" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() => App.BuildPreviewWindow(
            WclXamlParser.Parse(xaml), WclThemeVariant.Light, allowDocumentEvents: true));

        Assert.Contains("does not define the Click handler", exception.Message, StringComparison.Ordinal);
    }

    private sealed class UnmarkedBindingModel
    {
        public int GetterCalls { get; private set; }
        public string Secret
        {
            get
            {
                GetterCalls++;
                return "must not be read";
            }
        }
    }

    private static string? GetButtonText(Button button) => button.Content switch
    {
        TextBlock textBlock => textBlock.Text,
        string text => text,
        _ => null
    };

    [Fact]
    public void PreviewOptionsRejectsUnknownPermissionFlags()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            PreviewOptions.Parse(["--xaml", "view.xaml", "--enable-everything"]));

        Assert.Contains("Unknown option", exception.Message, StringComparison.Ordinal);
    }
}
