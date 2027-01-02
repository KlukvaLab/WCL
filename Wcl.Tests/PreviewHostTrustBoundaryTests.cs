using Wcl.Render;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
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
        Assert.False(defaults.ForceHighContrast);
        Assert.False(defaults.LayoutTrace);

        var enabled = PreviewOptions.Parse(["--xaml", "view.xaml", "--allow-document-events"]);
        Assert.True(enabled.AllowDocumentEvents);

        var highContrast = PreviewOptions.Parse(["--xaml", "view.xaml", "--high-contrast"]);
        Assert.True(highContrast.ForceHighContrast);

        var trace = PreviewOptions.Parse(["--xaml", "view.xaml", "--layout-trace"]);
        Assert.True(trace.LayoutTrace);

        var demoSample = Path.Combine(AppContext.BaseDirectory, "Samples", "XephyrVisualBench.xaml");
        var demoData = PreviewOptions.Parse(["--xaml", demoSample, "--demo-data"]);
        Assert.True(demoData.DemoData);
        Assert.False(demoData.AllowDocumentEvents);
        Assert.Throws<ArgumentException>(() =>
            PreviewOptions.Parse(["--xaml", "view.xaml", "--demo-data"]));
        Assert.Throws<ArgumentException>(() =>
            PreviewOptions.Parse(["--xaml", demoSample, "--demo-data", "--allow-document-events"]));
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
    public void ThemeGalleryFontSelectorChangesTheThemeFontOnlyWhenDemoEventsAreEnabled()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="Sample" />
                    <Button Name="PrimaryAction" Content="Run" />
                    <ComboBox Name="FontFamilySelector" SelectedIndex="0">
                        <ComboBoxItem Content="WCL automatic fallback" />
                        <ComboBoxItem Content="Segoe UI Variable" />
                        <ComboBoxItem Content="Segoe UI" />
                        <ComboBoxItem Content="Source Sans 3" />
                        <ComboBoxItem Content="Open Sans" />
                        <ComboBoxItem Content="Noto Sans" />
                        <ComboBoxItem Content="Inter" />
                        <ComboBoxItem Content="IBM Plex Sans" />
                        <ComboBoxItem Content="Pixelify Sans" />
                    </ComboBox>
                    <ComboBox Name="DensitySelector" SelectedIndex="1">
                        <ComboBoxItem Content="Compact density" />
                        <ComboBoxItem Content="Comfortable density" />
                    </ComboBox>
                    <ListView Name="SelectionList" SelectedIndex="1">
                        <ListViewItem Content="First item" />
                        <ListViewItem Content="Selected item" />
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var application = Application.Current!;
        global::Wcl.Theme.WclTheme.Apply(application, WclThemeVariant.Dark);
        global::Wcl.Theme.WclTheme.SetFontFamily(application, null);

        var disabledWindow = App.BuildPreviewWindow(
            WclXamlParser.Parse(xaml), WclThemeVariant.Dark, allowDocumentEvents: false);
        disabledWindow.Show();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        try
        {
            var disabledCombo = Assert.Single(disabledWindow.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "FontFamilySelector");
            var disabledButton = Assert.Single(disabledWindow.GetVisualDescendants().OfType<Button>());
            Assert.Null(ToolTip.GetTip(disabledButton));
            Assert.Equal(9, disabledCombo.Items.Count);
            disabledCombo.SelectedIndex = 8;
            Assert.Equal("Segoe UI Variable", Assert.IsType<FontFamily>(application.Resources["Wcl.FontFamily"]).FamilyNames.PrimaryFamilyName);
        }
        finally
        {
            disabledWindow.Close();
        }

        var enabledWindow = App.BuildPreviewWindow(
            WclXamlParser.Parse(xaml), WclThemeVariant.Dark, allowDocumentEvents: true);
        var openedCount = 0;
        enabledWindow.Opened += (_, _) => openedCount++;
        enabledWindow.Show();
        enabledWindow.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Equal(1, openedCount);
            var enabledCombo = Assert.Single(enabledWindow.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "FontFamilySelector");
            var selectedDensity = Assert.Single(enabledWindow.GetVisualDescendants().OfType<ComboBox>(),
                comboBox => comboBox.Name == "DensitySelector");
            var selectionList = Assert.Single(enabledWindow.GetVisualDescendants().OfType<ListBox>(),
                list => list.Name == "SelectionList");
            var selectedListItem = Assert.IsAssignableFrom<TemplatedControl>(selectionList.Items[1]);
            var enabledButton = Assert.Single(enabledWindow.GetVisualDescendants().OfType<Button>());
            Assert.Equal("Example tooltip styled by WCL.", ToolTip.GetTip(enabledButton));
            Assert.Equal("FontFamilySelector", enabledCombo.Name);
            Assert.Equal(9, enabledCombo.Items.Count);
            enabledCombo.SelectedIndex = 8;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var pixelifyFamily = Assert.IsType<FontFamily>(application.Resources["Wcl.FontFamily"]);
            Assert.Equal("Pixelify Sans", pixelifyFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal(pixelifyFamily, selectedDensity.FontFamily);
            Assert.Equal(pixelifyFamily, selectedListItem.FontFamily);

            enabledCombo.SelectedIndex = 0;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var fallbackFamily = Assert.IsType<FontFamily>(application.Resources["Wcl.FontFamily"]);
            Assert.Equal("Segoe UI Variable", fallbackFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal(fallbackFamily, selectedDensity.FontFamily);
            Assert.Equal(fallbackFamily, selectedListItem.FontFamily);
        }
        finally
        {
            global::Wcl.Theme.WclTheme.SetFontFamily(application, null);
            enabledWindow.Close();
        }
    }

    [Fact]
    public void PreviewHostOptInExposesPublicThemeTokensButDefaultPreviewDoesNot()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Spacing="{StaticResource Wcl.Spacing.Control}">
                    <TextBlock Text="First" />
                    <TextBlock Text="Second" />
                </StackPanel>
            </Window>
            """;
        var document = WclXamlParser.Parse(xaml);

        var defaultException = Assert.Throws<WclException>(() =>
            App.BuildPreviewWindow(document, WclThemeVariant.Light, allowDocumentEvents: false));
        Assert.Contains("Wcl.Spacing.Control", defaultException.Message, StringComparison.Ordinal);

        var optedInWindow = App.BuildPreviewWindow(
            document, WclThemeVariant.Light, allowDocumentEvents: true);
        try
        {
            var presenter = Assert.IsType<WclRenderPresenter>(optedInWindow.Content);
            var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
            Assert.Equal(8d, stack.Spacing);
        }
        finally
        {
            optedInWindow.Close();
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
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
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
        var window = new WclRenderBuilder().BuildUntrustedRuntimeWindow(WclXamlParser.Parse(xaml));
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
