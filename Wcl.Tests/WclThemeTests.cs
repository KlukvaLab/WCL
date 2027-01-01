using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Avalonia.Media;
using Wcl.Controls;
using Wcl.Theme;
using Wcl.Parser;
using Wcl.Render;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclThemeTests
{
    public WclThemeTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Theory]
    [InlineData(WclThemeVariant.Light, "#FFF3F3F3", "#FF0067C0", "#FF005A9E", "#FF004578")]
    [InlineData(WclThemeVariant.Dark, "#FF202020", "#FF60CDFF", "#FF3A8FBF", "#FF246080")]
    public void PaletteExposesConsistentSemanticTokens(
        WclThemeVariant variant,
        string window,
        string accent,
        string accentHover,
        string accentPressed)
    {
        var palette = WclPalette.For(variant);

        Assert.Equal(window, palette.WindowBackground);
        Assert.Equal(accent, palette.Accent);
        Assert.Equal(accentHover, palette.AccentHover);
        Assert.Equal(accentPressed, palette.AccentPressed);
        Assert.NotEmpty(palette.AccentFocusRing);
        Assert.NotEmpty(palette.Surface);
        Assert.NotEmpty(palette.Foreground);
        Assert.NotEmpty(palette.Border);
        Assert.NotEmpty(palette.HoverSurface);
        Assert.NotEmpty(palette.PressedSurface);
        Assert.NotEmpty(palette.DisabledSurface);
        Assert.NotEmpty(palette.DisabledForeground);
        Assert.NotEmpty(palette.Selection);
    }

    [Fact]
    public void MetricsProvideSharedGeometryForBothThemeVariants()
    {
        var metrics = WclMetrics.Default;

        Assert.Equal(32, metrics.ButtonMinHeight);
        Assert.Equal(64, metrics.ButtonMinWidth);
        Assert.Equal(new Thickness(12, 6), metrics.ButtonPadding);
        Assert.Equal(32, metrics.CheckBoxMinHeight);
        Assert.Equal(new Thickness(8, 4), metrics.CheckBoxPadding);
        Assert.Equal(18, metrics.CheckBoxIndicatorSize);
        Assert.Equal(32, metrics.InputMinHeight);
        Assert.Equal(120, metrics.ComboBoxMinWidth);
        Assert.Equal(new Thickness(10, 6), metrics.InputPadding);
        Assert.Equal(32, metrics.ComboBoxItemMinHeight);
        Assert.Equal(32, metrics.MenuItemMinHeight);
        Assert.Equal(new Thickness(12, 6), metrics.MenuItemPadding);
        Assert.Equal(new Thickness(12, 8), metrics.ListGroupHeaderPadding);
        Assert.Equal(new Thickness(12, 8), metrics.GridViewHeaderPadding);
        Assert.Equal(new Thickness(4), metrics.ListViewPadding);
        Assert.Equal(new Thickness(12, 10, 28, 10), metrics.ScrollViewerPadding);
        Assert.Equal(new CornerRadius(4), metrics.ControlCornerRadius);
        Assert.Equal(new CornerRadius(3), metrics.ItemCornerRadius);
        Assert.Equal(new Thickness(1), metrics.BorderThickness);
        Assert.Equal(new Thickness(2), metrics.FocusBorderThickness);
    }

    [Fact]
    public void ApplyPublishesTypedGeometryResources()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);

        Assert.Equal(32d, Assert.IsType<double>(application.Resources["Wcl.ButtonMinHeight"]));
        Assert.Equal(new Thickness(12, 6), Assert.IsType<Thickness>(application.Resources["Wcl.ButtonPadding"]));
        Assert.Equal(new Thickness(8, 4), Assert.IsType<Thickness>(application.Resources["Wcl.CheckBoxPadding"]));
        Assert.Equal(new Thickness(12, 6), Assert.IsType<Thickness>(application.Resources["Wcl.MenuItemPadding"]));
        Assert.Equal(new Thickness(12, 8), Assert.IsType<Thickness>(application.Resources["Wcl.ListGroupHeaderPadding"]));
        Assert.Equal(new Thickness(12, 8), Assert.IsType<Thickness>(application.Resources["Wcl.GridViewHeaderPadding"]));
        Assert.Equal(new Thickness(4), Assert.IsType<Thickness>(application.Resources["Wcl.ListViewPadding"]));
        Assert.Equal(new Thickness(12, 10, 28, 10), Assert.IsType<Thickness>(application.Resources["Wcl.ScrollViewerPadding"]));
        Assert.Equal(new CornerRadius(4), Assert.IsType<CornerRadius>(application.Resources["Wcl.ControlCornerRadius"]));
        Assert.Equal(new Thickness(1), Assert.IsType<Thickness>(application.Resources["Wcl.BorderThickness"]));
        Assert.Equal(new Thickness(2), Assert.IsType<Thickness>(application.Resources["Wcl.FocusBorderThickness"]));
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color);
    }

    [Fact]
    public void ListViewAndScrollViewerReceiveWclVisualClassesAndPalette()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var listView = new WclListView
        {
            Items =
            {
                new WclListViewItem { Content = "First" },
                new WclListViewItem { Content = "Second" }
            },
            SelectedIndex = 1
        };
        var scrollViewer = new WclScrollViewer { Content = "Scrollable" };
        var window = new Window
        {
            Width = 360,
            Height = 240,
            Content = new StackPanel { Children = { listView, scrollViewer } }
        };

        Assert.Contains("wcl-list-view", listView.Classes);
        Assert.Contains("wcl-list-view-item", Assert.IsAssignableFrom<ListBoxItem>(listView.Items[0]).Classes);
        Assert.Contains("wcl-scroll-viewer", scrollViewer.Classes);

        window.Show();
        listView.ApplyTemplate();
        scrollViewer.ApplyTemplate();

        Assert.Equal(new Thickness(1), listView.BorderThickness);
        Assert.Equal(new Thickness(4), listView.Padding);
        Assert.Equal(new CornerRadius(4), listView.CornerRadius);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color,
            Assert.IsType<SolidColorBrush>(listView.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color,
            Assert.IsType<SolidColorBrush>(scrollViewer.Background).Color);
        Assert.Equal(new Thickness(12, 10, 28, 10), scrollViewer.Padding);

        window.Close();
    }

    [Fact]
    public void WclGroupedListAndFlyoutEntriesReceiveSharedThemeMetrics()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var groupHeader = new WclListViewGroupHeader("Operations", 2);
        var flyoutItem = new WclMenuFlyoutItem { Header = "Open" };
        var toggleItem = new WclToggleMenuFlyoutItem { Header = "Pinned" };
        var menu = new Menu { Items = { flyoutItem, toggleItem } };
        var listView = new WclListView { Items = { groupHeader } };
        var itemScroll = new ScrollViewer();
        var gridHeader = listView.CreateGridViewHeader(new[] { ("Name", (double?)null) }, itemScroll);
        var window = new Window
        {
            Width = 480,
            Height = 260,
            Content = new StackPanel { Children = { menu, gridHeader, listView } }
        };

        window.Show();
        flyoutItem.ApplyTemplate();
        toggleItem.ApplyTemplate();

        Assert.Contains("wcl-menu-flyout-entry", flyoutItem.Classes);
        Assert.Contains("wcl-menu-flyout-entry", toggleItem.Classes);
        Assert.Equal(new Thickness(12, 6), flyoutItem.Padding);
        Assert.Equal(new Thickness(12, 6), toggleItem.Padding);
        Assert.Equal(32d, flyoutItem.MinHeight);

        var groupSurface = Assert.IsType<Border>(groupHeader.Content);
        Assert.Contains("wcl-list-view-group-header-surface", groupSurface.Classes);
        Assert.Equal(new Thickness(12, 8), groupSurface.Padding);
        Assert.Equal(new Thickness(0, 0, 0, 1), groupSurface.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.WindowBackground"]).Color,
            Assert.IsType<SolidColorBrush>(groupSurface.Background).Color);
        var groupLabel = Assert.IsType<TextBlock>(groupSurface.Child);
        Assert.Contains("wcl-list-view-group-label", groupLabel.Classes);
        Assert.Equal(12d, groupLabel.FontSize);
        Assert.Equal(FontWeight.SemiBold, groupLabel.FontWeight);
        var gridHeaderSurface = Assert.IsType<Border>(gridHeader.Content);
        Assert.Contains("wcl-grid-view-header", gridHeaderSurface.Classes);
        Assert.Equal(new Thickness(12, 8), gridHeaderSurface.Padding);
        Assert.Equal(new Thickness(0, 0, 0, 1), gridHeaderSurface.BorderThickness);
        var gridHeaderGrid = Assert.IsType<Grid>(gridHeaderSurface.Child);
        var gridHeaderLabel = Assert.IsType<TextBlock>(Assert.Single(gridHeaderGrid.Children));
        Assert.Contains("wcl-grid-view-column-header", gridHeaderLabel.Classes);
        Assert.Equal(12d, gridHeaderLabel.FontSize);
        Assert.Equal(FontWeight.SemiBold, gridHeaderLabel.FontWeight);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Foreground"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(gridHeaderLabel.Foreground).Color);

        window.Close();
    }

    [Fact]
    public void ApplyingThemeAgainReusesWclStylesAndUpdatesExistingControlStates()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);

        var button = new WclButton { Content = "Run" };
        var checkBox = new WclCheckBox { Content = "Enabled", IsChecked = true };
        var textBox = new WclTextBox { Text = "Selected text" };
        var item = new WclListViewItem { Content = "List item", Focusable = true };
        var window = new Window
        {
            Width = 360,
            Height = 240,
            Content = new StackPanel { Children = { button, checkBox, textBox, item } }
        };
        window.Show();
        button.ApplyTemplate();
        checkBox.ApplyTemplate();
        textBox.ApplyTemplate();
        item.ApplyTemplate();
        var checkBoxIndicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");

        Assert.True(button.Focus());
        var buttonSurface = Assert.Single(button.GetVisualDescendants().OfType<Border>());
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(buttonSurface.BorderBrush).Color);

        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(checkBoxIndicator.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsType<SolidColorBrush>(textBox.SelectionBrush).Color);

        var styleCount = application.Styles.Count;
        WclTheme.Apply(application, WclThemeVariant.Dark);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(styleCount, application.Styles.Count);
        Assert.Equal(Color.Parse("#FF202020"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.WindowBackground"]).Color);
        Assert.Equal(Color.Parse("#FF202020"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color);
        Assert.Equal(Color.Parse("#FF3A8FBF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHover"]).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(checkBoxIndicator.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsType<SolidColorBrush>(textBox.SelectionBrush).Color);
        SelectingItemsControl.SetIsSelected(item, true);
        Assert.True(item.Focus());
        Assert.Equal(new Thickness(2), item.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(item.BorderBrush).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color);
        Assert.True(button.Focus());
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(buttonSurface.BorderBrush).Color);

        WclTheme.Apply(application, WclThemeVariant.Light);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.Equal(styleCount, application.Styles.Count);
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color);
        Assert.Equal(Color.Parse("#FF005A9E"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHover"]).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(checkBoxIndicator.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsType<SolidColorBrush>(textBox.SelectionBrush).Color);
        Assert.True(item.Focus());
        Assert.True(button.Focus());
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color,
            Assert.IsType<SolidColorBrush>(buttonSurface.BorderBrush).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color);

        window.Close();
    }

    [Fact]
    public void ThemeGallerySampleParsesAndBuildsEveryStyledControlFamily()
    {
        var samplePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "../../../../Wcl.PreviewHost/Samples/ThemeGallery.xaml"));
        Assert.True(File.Exists(samplePath), $"Theme gallery sample was not found at {samplePath}.");

        WclTheme.Apply(Application.Current!, WclThemeVariant.Light);
        var document = WclXamlParser.ParseFile(samplePath);
        var window = new WclRenderBuilder().BuildRuntimeWindow(document);
        window.Show();

        var nativeControls = window.GetVisualDescendants().OfType<Control>().ToArray();
        Assert.Contains(nativeControls, control => control is WclButton);
        Assert.Contains(nativeControls, control => control is WclCheckBox);
        Assert.Contains(nativeControls, control => control is WclComboBox);
        Assert.Contains(nativeControls, control => control is WclListView);
        Assert.Contains(nativeControls, control => control is WclTextBox);
        var galleryTitle = Assert.Single(nativeControls.OfType<TextBlock>(), text => text.Text == "WCL theme gallery");
        var buttonsHeading = Assert.Single(nativeControls.OfType<TextBlock>(), text => text.Text == "Buttons");
        Assert.Equal(26, galleryTitle.FontSize);
        Assert.Equal(FontWeight.SemiBold, galleryTitle.FontWeight);
        Assert.Equal(18, buttonsHeading.FontSize);
        Assert.Equal(FontWeight.SemiBold, buttonsHeading.FontWeight);

        window.Close();
    }

    [Fact]
    public void PaletteRejectsUnknownThemeVariant()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WclPalette.For((WclThemeVariant)99));
    }

    [Fact]
    public void ApplyingUnknownThemeVariantDoesNotPartiallyMutateTheApplication()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);
        var accent = application.Resources["Wcl.Accent"];
        var styleCount = application.Styles.Count;
        var requestedVariant = application.RequestedThemeVariant;

        Assert.Throws<ArgumentOutOfRangeException>(() => WclTheme.Apply(application, (WclThemeVariant)99));

        Assert.Same(accent, application.Resources["Wcl.Accent"]);
        Assert.Equal(styleCount, application.Styles.Count);
        Assert.Equal(requestedVariant, application.RequestedThemeVariant);
    }

    [Fact]
    public void WclButtonUsesWclTemplateAndBindsItsContentAndSurfaceProperties()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);

        var button = new WclButton { Content = "Run", Padding = new Thickness(20, 10) };
        var window = new Window { Width = 320, Height = 160, Content = button };
        window.Show();
        button.ApplyTemplate();

        Assert.NotNull(button.Template);
        var surface = Assert.Single(button.GetVisualDescendants().OfType<Border>());
        var presenter = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
        Assert.Equal("Run", presenter.Content);
        Assert.Equal(new Thickness(20, 10), surface.Padding);
        Assert.Equal(button.Background, surface.Background);

        button.Content = "Updated";
        button.Padding = new Thickness(8);
        Assert.Equal("Updated", presenter.Content);
        Assert.Equal(new Thickness(8), surface.Padding);

        window.Close();

        var checkBox = new WclCheckBox { Content = "Remember selection" };
        var checkBoxWindow = new Window { Width = 320, Height = 120, Content = checkBox };
        checkBoxWindow.Show();
        checkBox.ApplyTemplate();

        Assert.NotNull(checkBox.Template);
        var borders = checkBox.GetVisualDescendants().OfType<Border>().ToArray();
        var indicator = Assert.Single(borders, border => border.Name == "PART_Indicator");
        var checkBoxSurface = Assert.Single(borders, border => border.Name == "PART_Surface");
        var checkmark = Assert.Single(checkBox.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>());
        var contentPresenter = Assert.Single(checkBox.GetVisualDescendants().OfType<ContentPresenter>());
        Assert.Equal("Remember selection", contentPresenter.Content);
        Assert.Equal(0d, checkmark.Opacity);
        Assert.Equal(new Thickness(8, 4), checkBox.Padding);
        Assert.Equal(new Thickness(1), checkBoxSurface.BorderThickness);
        Assert.Equal(new CornerRadius(4), checkBoxSurface.CornerRadius);
        Assert.Equal(checkBox.Background, checkBoxSurface.Background);
        Assert.Equal(checkBox.BorderBrush, checkBoxSurface.BorderBrush);
        Assert.True(checkBox.Focus());
        Assert.Equal(new Thickness(2), checkBox.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsType<SolidColorBrush>(checkBoxSurface.BorderBrush).Color);

        checkBox.IsChecked = true;
        Assert.Equal(1d, checkmark.Opacity);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(checkBox.FindResource("Wcl.Accent")).Color,
            Assert.IsType<SolidColorBrush>(indicator.Background).Color);
        checkBox.IsChecked = false;
        Assert.Equal(0d, checkmark.Opacity);
        checkBox.IsEnabled = false;
        Assert.Equal(0.55d, checkBox.Opacity);

        checkBoxWindow.Close();
    }

    [Fact]
    public void WclComboBoxReceivesWclPaletteAndPreservesSelectionBehavior()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);

        var comboBox = new WclComboBox
        {
            Items =
            {
                new WclComboBoxItem { Content = "First" },
                new WclComboBoxItem { Content = "Second" }
            },
            SelectedIndex = 1
        };
        var standaloneItem = new WclComboBoxItem { Content = "Popup item", Focusable = true };
        var window = new Window
        {
            Width = 360,
            Height = 180,
            Content = new StackPanel { Children = { comboBox, standaloneItem } }
        };
        window.Show();
        comboBox.ApplyTemplate();

        Assert.Contains("wcl-combo-box", comboBox.Classes);
        Assert.Equal(1, comboBox.SelectedIndex);
        Assert.Equal(new Thickness(10, 6), comboBox.Padding);
        Assert.Equal(new Thickness(1), comboBox.BorderThickness);
        Assert.Equal(new CornerRadius(4), comboBox.CornerRadius);
        Assert.Equal(32d, comboBox.MinHeight);
        Assert.Equal(120d, comboBox.MinWidth);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(comboBox.FindResource("Wcl.Surface")).Color,
            Assert.IsType<SolidColorBrush>(comboBox.Background).Color);

        var selectedItem = Assert.IsType<WclComboBoxItem>(comboBox.Items[1]);
        SelectingItemsControl.SetIsSelected(selectedItem, true);
        Assert.Contains("wcl-combo-box-item", selectedItem.Classes);
        Assert.True(((ISelectable)selectedItem).IsSelected);
        Assert.Equal(new Thickness(10, 6), selectedItem.Padding);
        Assert.Equal(new CornerRadius(3), selectedItem.CornerRadius);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(selectedItem.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Foreground"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(selectedItem.Foreground).Color);
        Assert.True(standaloneItem.Focus());
        Assert.Equal(new Thickness(2), standaloneItem.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(standaloneItem.BorderBrush).Color);
        comboBox.SelectedIndex = 0;
        Assert.Equal(0, comboBox.SelectedIndex);
        window.Close();
    }

    [Fact]
    public void WclTextBoxReceivesWclEditingPaletteWithoutReplacingNativeEditingTemplate()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var textBox = new WclTextBox
        {
            Text = "Editable text",
            TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
            SelectionStart = 0,
            SelectionEnd = 8
        };
        var window = new Window { Width = 360, Height = 140, Content = textBox };
        window.Show();
        textBox.ApplyTemplate();

        Assert.Equal("Editable text", textBox.Text);
        Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, textBox.TextWrapping);
        Assert.Equal(0, textBox.SelectionStart);
        Assert.Equal(8, textBox.SelectionEnd);
        Assert.Equal(new Thickness(10, 6), textBox.Padding);
        Assert.Equal(new Thickness(1), textBox.BorderThickness);
        Assert.Equal(new CornerRadius(4), textBox.CornerRadius);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(textBox.FindResource("Wcl.Accent")).Color,
            Assert.IsType<SolidColorBrush>(textBox.CaretBrush).Color);
        Assert.NotNull(textBox.SelectionBrush);
        Assert.NotNull(textBox.SelectionForegroundBrush);


        var plainTextBox = new TextBox();
        var plainWindow = new Window { Width = 200, Height = 80, Content = plainTextBox };
        plainWindow.Show();
        Assert.Equal(new Thickness(0), plainTextBox.Padding);
        plainWindow.Close();

        textBox.Text = "Updated while keeping the native TextBox editing pipeline";
        Assert.StartsWith("Updated", textBox.Text);
        window.Close();
    }

}
