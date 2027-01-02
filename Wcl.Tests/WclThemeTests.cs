using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Layout;
using Avalonia.Styling;
using Wcl.Controls;
using Wcl.Theme;
using Wcl.Parser;
using Wcl.Render;
using WclRuntimeGrid = Wcl.Runtime.WclGrid;
using WclRuntimeScrollViewer = Wcl.Runtime.WclScrollViewer;
using WclRuntimeVisualStateManager = Wcl.Runtime.WclVisualStateManager;
using WclRuntimeThickness = Wcl.Runtime.WclThickness;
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

    [Theory]
    [InlineData(WclThemeVariant.Light)]
    [InlineData(WclThemeVariant.Dark)]
    public void DefaultPaletteMeetsTextAndControlContrastThresholds(WclThemeVariant variant)
    {
        var palette = WclPalette.For(variant);
        var surface = Color.Parse(palette.Surface);
        var hoverSurface = Color.Parse(palette.HoverSurface);
        var pressedSurface = Color.Parse(palette.PressedSurface);
        var foreground = Color.Parse(palette.Foreground);
        var accent = Color.Parse(palette.Accent);
        var accentHover = Color.Parse(palette.AccentHover);
        var accentPressed = Color.Parse(palette.AccentPressed);
        var selection = Color.Parse(palette.Selection);

        Assert.True(ContrastRatio(foreground, surface) >= 4.5d);
        Assert.True(ContrastRatio(foreground, Color.Parse(palette.WindowBackground)) >= 4.5d);
        Assert.True(ContrastRatio(Color.Parse(palette.AccentForeground), accent) >= 4.5d);
        Assert.True(ContrastRatio(Color.Parse(palette.Border), surface) >= 3d);
        Assert.True(ContrastRatio(Color.Parse(palette.Border), hoverSurface) >= 3d);
        Assert.True(ContrastRatio(Color.Parse(palette.Border), pressedSurface) >= 3d);
        Assert.True(ContrastRatio(accent, surface) >= 3d);
        Assert.True(ContrastRatio(accent, hoverSurface) >= 3d);
        Assert.True(ContrastRatio(accent, pressedSurface) >= 3d);

        var hoverForeground = WclPalette.GetContrastingForeground(accentHover);
        var pressedForeground = WclPalette.GetContrastingForeground(accentPressed);
        Assert.True(ContrastRatio(hoverForeground, accentHover) >= 4.5d);
        Assert.True(ContrastRatio(pressedForeground, accentPressed) >= 4.5d);
        Assert.True(ContrastRatio(Color.Parse(palette.AccentFocusRing), accent) >= 3d);

        var selectionComposite = CompositeOver(selection, surface);
        var selectionForeground = WclPalette.GetContrastingForeground(selectionComposite);
        Assert.True(ContrastRatio(selectionForeground, selectionComposite) >= 4.5d);
    }

    [Theory]
    [InlineData(WclThemeVariant.Light, null, "#FF0000AA")]
    [InlineData(WclThemeVariant.Dark, null, "#FF00FFFF")]
    [InlineData(WclThemeVariant.Light, "#FF0C75DE", "#FF0C75DE")]
    [InlineData(WclThemeVariant.Dark, "#FF0C75DE", "#FF0C75DE")]
    [InlineData(WclThemeVariant.Light, "#FFFFFF00", "#FF0000AA")]
    [InlineData(WclThemeVariant.Dark, "#FF000000", "#FF00FFFF")]
    public void HighContrastPaletteKeepsTextBordersAccentAndSelectionReadable(
        WclThemeVariant variant,
        string? systemAccent,
        string expectedAccent)
    {
        var suppliedAccent = systemAccent is null ? (Color?)null : Color.Parse(systemAccent);
        var palette = WclPalette.ForHighContrast(variant, suppliedAccent);
        var surface = Color.Parse(palette.Surface);
        var foreground = Color.Parse(palette.Foreground);
        var accent = Color.Parse(palette.Accent);
        var accentHover = Color.Parse(palette.AccentHover);
        var accentPressed = Color.Parse(palette.AccentPressed);
        var border = Color.Parse(palette.Border);
        var hoverSurface = Color.Parse(palette.HoverSurface);
        var pressedSurface = Color.Parse(palette.PressedSurface);
        var selection = Color.Parse(palette.Selection);
        var selectionForeground = WclPalette.GetContrastingForeground(selection);

        Assert.Equal(expectedAccent, palette.Accent);
        Assert.Equal(surface, Color.Parse(palette.WindowBackground));
        Assert.True(ContrastRatio(foreground, surface) >= 7d);
        Assert.True(ContrastRatio(border, surface) >= 7d);
        Assert.True(ContrastRatio(border, hoverSurface) >= 3d);
        Assert.True(ContrastRatio(border, pressedSurface) >= 3d);
        Assert.True(ContrastRatio(accent, surface) >= 3d);
        Assert.True(ContrastRatio(Color.Parse(palette.AccentForeground), accent) >= 4.5d);
        Assert.True(ContrastRatio(WclPalette.GetContrastingForeground(accentHover), accentHover) >= 4.5d);
        Assert.True(ContrastRatio(WclPalette.GetContrastingForeground(accentPressed), accentPressed) >= 4.5d);
        Assert.True(ContrastRatio(Color.Parse(palette.AccentFocusRing), accent) >= 3d);
        Assert.Equal(accent, selection);
        Assert.True(ContrastRatio(selectionForeground, selection) >= 4.5d);
    }

    [Fact]
    public void DynamicAccentAndSelectionForegroundsKeepContrastForCustomSystemAccent()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        try
        {
            WclTheme.SetAccentColor(application, Color.Parse("#FF000000"));
            var hoverBackground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHover"]).Color;
            var hoverForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHoverForeground"]).Color;
            var pressedBackground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentPressed"]).Color;
            var pressedForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentPressedForeground"]).Color;
            var selection = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color;
            var selectionForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.SelectionForeground"]).Color;
            var surface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color;

            Assert.True(ContrastRatio(hoverForeground, hoverBackground) >= 4.5d);
            Assert.True(ContrastRatio(pressedForeground, pressedBackground) >= 4.5d);
            Assert.True(ContrastRatio(selectionForeground, CompositeOver(selection, surface)) >= 4.5d);

            WclTheme.SetAccentColor(application, Color.Parse("#FFFFFFFF"));
            selection = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color;
            selectionForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.SelectionForeground"]).Color;
            surface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color;
            Assert.True(ContrastRatio(selectionForeground, CompositeOver(selection, surface)) >= 4.5d);

            WclTheme.SetAccentColor(application, null);
        }
        finally
        {
            WclTheme.SetAccentColor(application, null);
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void DarkPrimaryButtonChangesForegroundForHoverAndPressedAccentStates()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        var button = new WclButton { Content = "Accent state" };
        var window = new Window { Width = 220, Height = 100, Content = button };
        window.Show();
        button.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            Assert.Equal(32d, button.MinHeight);
            Assert.Equal(new Thickness(11, 5, 11, 6), button.Padding);
            Assert.Same(application.Resources["Wcl.Accent"], button.Background);

            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
            Assert.NotNull(center);
            window.MouseMove(center!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":pointerover", button.Classes);
            Assert.Same(application.Resources["Wcl.AccentHover"], button.Background);
            Assert.Equal(
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHoverForeground"]).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Foreground).Color);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color) >= 4.5d);

            window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":pressed", button.Classes);
            Assert.Same(application.Resources["Wcl.AccentPressed"], button.Background);
            Assert.Equal(
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentPressedForeground"]).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Foreground).Color);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(button.Background).Color) >= 4.5d);

            button.IsEnabled = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":disabled", button.Classes);
            Assert.Same(application.Resources["Wcl.DisabledSurface"], button.Background);
            Assert.Same(application.Resources["Wcl.DisabledForeground"], button.Foreground);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclButtonShowsFocusRingForKeyboardFocusButNotPointerFocus()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        var button = new WclButton { Content = "Keyboard focus" };
        var pointerButton = new Button { Content = "Pointer focus" };
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { button, pointerButton }
        };
        var window = new Window { Width = 260, Height = 100, Content = panel };
        window.Show();
        button.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();

            Assert.True(button.IsFocused);
            Assert.Contains(":focus", button.Classes);
            Assert.Contains(":focus-visible", button.Classes);
            Assert.Equal(new Thickness(2), button.BorderThickness);
            Assert.Null(button.FocusAdorner);

            Assert.True(pointerButton.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.True(pointerButton.IsFocused);
            Assert.False(button.IsFocused);

            Assert.True(button.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsFocused);
            Assert.Contains(":focus", button.Classes);
            Assert.DoesNotContain(":focus-visible", button.Classes);
            Assert.Equal(new Thickness(1), button.BorderThickness);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void NativeTabTraversalShowsFocusVisibleAcrossPrimaryControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Save" Focusable="True" TabIndex="0" />
                    <CheckBox Content="Remember" Focusable="True" TabIndex="1" />
                    <ComboBox Focusable="True" TabIndex="2" />
                    <TextBox Text="Name" Focusable="True" TabIndex="3" />
                </StackPanel>
            </Window>
            """;
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var checkBox = Assert.IsType<Wcl.Controls.WclCheckBox>(presenter.Children[1]);
        var comboBox = Assert.IsType<Wcl.Controls.WclComboBox>(presenter.Children[2]);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[3]);
        window.Show();
        try
        {
            button.ApplyTemplate();
            checkBox.ApplyTemplate();
            comboBox.ApplyTemplate();
            textBox.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            var indicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
            var textBoxBorder = Assert.Single(textBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_BorderElement");

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(button.IsFocused);
            Assert.Contains(":focus-visible", button.Classes);
            Assert.Equal(new Thickness(2), button.BorderThickness);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(checkBox.IsFocused);
            Assert.Contains(":focus-visible", checkBox.Classes);
            Assert.Equal(new Thickness(2), indicator.BorderThickness);
            Assert.DoesNotContain(":focus-visible", button.Classes);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(comboBox.IsFocused);
            Assert.Contains(":focus-visible", comboBox.Classes);
            Assert.Equal(new Thickness(2), comboBox.BorderThickness);
            Assert.DoesNotContain(":focus-visible", checkBox.Classes);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(textBox.IsFocused);
            Assert.Contains(":focus-visible", textBox.Classes);
            Assert.Equal(new Thickness(2), textBoxBorder.BorderThickness);
            Assert.DoesNotContain(":focus-visible", comboBox.Classes);

            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(comboBox.IsFocused);
            Assert.Contains(":focus-visible", comboBox.Classes);
            Assert.Equal(new Thickness(2), comboBox.BorderThickness);
            Assert.DoesNotContain(":focus-visible", textBox.Classes);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclCheckBoxIndicatorFocusRingIsKeyboardOnly()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var checkBox = new WclCheckBox { Content = "Keyboard focus", Focusable = true };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 260,
            Height = 100,
            Content = new StackPanel { Children = { checkBox, other } }
        };
        window.Show();
        checkBox.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            var surface = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Surface");
            var surfaceOrigin = surface.TranslatePoint(new Point(0, 0), checkBox);
            Assert.NotNull(surfaceOrigin);
            Assert.Equal(default, surface.Margin);
            Assert.Equal(0d, surfaceOrigin!.Value.X, 2);
            Assert.Equal(0d, checkBox.Bounds.Width - surfaceOrigin.Value.X - surface.Bounds.Width, 2);
            Assert.Equal(new Thickness(8, 0), checkBox.Margin);

            var indicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
            var contentPresenter = Assert.Single(checkBox.GetVisualDescendants().OfType<ContentPresenter>(),
                presenter => presenter.Name == "PART_ContentPresenter");
            Assert.Equal(new Thickness(1), indicator.BorderThickness);
            Assert.Equal(new Size(20, 20), indicator.Bounds.Size);
            Assert.Equal(120, checkBox.MinWidth);
            Assert.Equal(new Thickness(0), contentPresenter.Margin);
            Assert.Equal(VerticalAlignment.Center, checkBox.VerticalContentAlignment);
            var layout = Assert.Single(surface.GetVisualDescendants().OfType<Grid>());
            Assert.Equal(8d, layout.ColumnSpacing);
            var indicatorOrigin = indicator.TranslatePoint(new Point(0, 0), surface);
            var contentOrigin = contentPresenter.TranslatePoint(new Point(0, 0), surface);
            Assert.NotNull(indicatorOrigin);
            Assert.NotNull(contentOrigin);
            Assert.Equal(1d, indicatorOrigin!.Value.X, 2);
            Assert.Equal(29d, contentOrigin!.Value.X, 2);

            var indicatorInLayout = indicator.TranslatePoint(new Point(0, 0), layout);
            var presenterInLayout = contentPresenter.TranslatePoint(new Point(0, 0), layout);
            Assert.NotNull(indicatorInLayout);
            Assert.NotNull(presenterInLayout);
            Assert.Equal((layout.Bounds.Height - indicator.Bounds.Height) / 2d, indicatorInLayout!.Value.Y, 1);
            Assert.Equal((layout.Bounds.Height - contentPresenter.Bounds.Height) / 2d, presenterInLayout!.Value.Y, 1);

            checkBox.Padding = new Thickness(12, 0, 0, 0);
            Assert.Equal(12d, layout.ColumnSpacing);
            checkBox.Padding = new Thickness(8, 0, 0, 0);
            Assert.Equal(8d, layout.ColumnSpacing);

            Assert.True(checkBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.True(checkBox.IsFocused);
            Assert.DoesNotContain(":focus-visible", checkBox.Classes);
            Assert.Equal(new Thickness(1), indicator.BorderThickness);

            Assert.True(other.Focus(NavigationMethod.Pointer));
            Assert.True(checkBox.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":focus-visible", checkBox.Classes);
            Assert.Equal(new Thickness(2), indicator.BorderThickness);
            Assert.Equal(
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
                Assert.IsType<SolidColorBrush>(indicator.BorderBrush).Color);
            checkBox.IsChecked = true;
            Assert.Equal(new Thickness(2), indicator.BorderThickness);
            checkBox.IsChecked = false;
            Assert.Equal(new Thickness(2), indicator.BorderThickness);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclCheckBoxKeepsDisabledRowOutlineHiddenButShowsInsetOutlineOnHover()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var enabled = new WclCheckBox { Content = "Enabled", Width = 260 };
        var disabled = new WclCheckBox { Content = "Disabled", Width = 260, IsEnabled = false };
        var window = new Window
        {
            Width = 300,
            Height = 120,
            Content = new StackPanel { Children = { enabled, disabled } }
        };

        try
        {
            window.Show();
            enabled.ApplyTemplate();
            disabled.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var enabledSurface = Assert.Single(enabled.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_Surface");
            var disabledSurface = Assert.Single(disabled.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_Surface");
            var disabledIndicator = Assert.Single(disabled.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_Indicator");

            Assert.Same(Brushes.Transparent, enabledSurface.BorderBrush);
            Assert.Same(Brushes.Transparent, disabledSurface.BorderBrush);
            Assert.Equal(default, disabledSurface.Margin);
            Assert.Equal(new Thickness(8, 0), disabled.Margin);
            Assert.Equal(
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledForeground"]).Color,
                Assert.IsType<SolidColorBrush>(disabledIndicator.BorderBrush).Color);

            var hoverPoint = enabled.TranslatePoint(new Point(enabled.Bounds.Width / 2, enabled.Bounds.Height / 2), window);
            Assert.NotNull(hoverPoint);
            window.MouseMove(hoverPoint!.Value);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(":pointerover", enabled.Classes);
            Assert.Same(application.Resources["Wcl.Border"], enabledSurface.BorderBrush);
            var surfaceOrigin = enabledSurface.TranslatePoint(new Point(0, 0), enabled);
            Assert.NotNull(surfaceOrigin);
            Assert.Equal(0d, surfaceOrigin!.Value.X, 2);
            Assert.Equal(0d, enabled.Bounds.Width - surfaceOrigin.Value.X - enabledSurface.Bounds.Width, 2);
            Assert.DoesNotContain(":pointerover", disabled.Classes);
            Assert.Same(Brushes.Transparent, disabledSurface.BorderBrush);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclComboBoxUsesFocusVisibleOnlyForKeyboardNavigation()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var comboBox = new WclComboBox { Focusable = true, Items = { "One", "Two" } };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 260,
            Height = 100,
            Content = new StackPanel { Children = { comboBox, other } }
        };
        window.Show();
        comboBox.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            Assert.True(comboBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(":focus-visible", comboBox.Classes);
            Assert.Equal(new Thickness(1), comboBox.BorderThickness);

            Assert.True(other.Focus(NavigationMethod.Pointer));
            Assert.True(comboBox.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":focus-visible", comboBox.Classes);
            Assert.Equal(new Thickness(2), comboBox.BorderThickness);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclListViewItemUsesFocusVisibleOnlyForKeyboardNavigation()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var item = new WclListViewItem { Content = "List item", Focusable = true };
        var listView = new WclListView { Items = { item } };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 260,
            Height = 140,
            Content = new StackPanel { Children = { listView, other } }
        };
        window.Show();
        listView.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            Assert.Contains("wcl-list-view-item", item.Classes);
            Assert.True(item.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(":focus-visible", item.Classes);
            Assert.Equal(new Thickness(1), item.BorderThickness);

            Assert.True(other.Focus(NavigationMethod.Pointer));
            Assert.True(item.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":focus-visible", item.Classes);
            Assert.Equal(new Thickness(2), item.BorderThickness);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclListViewItemUsesWinUiGeometryAndStateBrushes()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var item = new WclListViewItem { Content = "WinUI ListView row", Focusable = true };
        var listView = new WclListView { Width = 340, Items = { item }, SelectedIndex = 0 };
        var window = new Window { Width = 380, Height = 140, Content = listView };
        window.Show();
        listView.ApplyTemplate();
        item.ApplyTemplate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var surface = Assert.Single(item.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Surface");
            var contentPresenter = Assert.Single(item.GetVisualDescendants().OfType<ContentPresenter>(),
                presenter => presenter.Name == "PART_ContentPresenter");
            Assert.Equal(88d, item.MinWidth);
            Assert.Equal(40d, item.MinHeight);
            Assert.Equal(new Thickness(16, 0, 12, 0), item.Padding);
            Assert.Equal(new CornerRadius(4), item.CornerRadius);
            Assert.Equal(HorizontalAlignment.Stretch, item.HorizontalContentAlignment);
            Assert.Equal(VerticalAlignment.Center, item.VerticalContentAlignment);
            Assert.Equal(new Thickness(16, 0, 12, 0), surface.Padding);
            var presenterOrigin = contentPresenter.TranslatePoint(new Point(0, 0), item);
            Assert.NotNull(presenterOrigin);
            Assert.Equal(item.Bounds.Height / 2d,
                presenterOrigin!.Value.Y + (contentPresenter.Bounds.Height / 2d), precision: 1);

            var selectedBackground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedBackground"]);
            var selectedForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedForeground"]);
            Assert.Same(selectedBackground, item.Background);
            Assert.Same(selectedForeground, item.Foreground);
            Assert.Same(selectedBackground, surface.Background);

            var center = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window);
            Assert.NotNull(center);
            window.MouseMove(center!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":pointerover", item.Classes);
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPointerOverBackground"], item.Background);

            window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":pressed", item.Classes);
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPressedBackground"], item.Background);
            window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            item.IsSelected = false;
            Assert.Same(application.Resources["Wcl.HoverSurface"], item.Background);
            item.IsSelected = true;
            window.MouseMove(new Point(2, 2));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(":pointerover", item.Classes);
            Assert.Same(selectedBackground, item.Background);

            WclTheme.Apply(application, WclThemeVariant.Dark);
            WclTheme.SetHighContrast(application, true);
            // This valid dark-mode accent is only just above 3:1 against black. Its
            // lighter hover/pressed derivatives need their own foreground calculation.
            WclTheme.SetAccentColor(application, Color.Parse("#FF5A5A5A"));
            Assert.Equal(Color.Parse("#FF5A5A5A"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color);
            var highContrastListSelection = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedBackground"]);
            var highContrastListForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedForeground"]);
            Assert.Equal(Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color, highContrastListSelection.Color);
            Assert.Equal(Assert.IsType<SolidColorBrush>(application.Resources["Wcl.SelectionForeground"]).Color, highContrastListForeground.Color);
            Assert.Same(highContrastListSelection, item.Background);
            Assert.Same(highContrastListForeground, item.Foreground);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color) >= 4.5d);

            window.MouseMove(center.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPointerOverBackground"], item.Background);
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPointerOverForeground"], item.Foreground);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color) >= 4.5d);
            window.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPressedBackground"], item.Background);
            Assert.Same(application.Resources["Wcl.ListViewItemSelectedPressedForeground"], item.Foreground);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color) >= 4.5d);
            window.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(new Point(2, 2));
            Dispatcher.UIThread.RunJobs();
            Assert.Same(highContrastListSelection, item.Background);
            Assert.Same(highContrastListForeground, item.Foreground);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Foreground).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color) >= 4.5d);

            item.IsEnabled = false;
            Assert.Same(application.Resources["Wcl.DisabledSurface"], item.Background);
            Assert.Same(application.Resources["Wcl.DisabledForeground"], item.Foreground);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetAccentColor(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
    }

    [Fact]
    public void WclFlyoutMenuItemUsesFocusVisibleOnlyForKeyboardNavigation()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var menuItem = new WclMenuFlyoutItem { Header = "Open", Focusable = true };
        var menu = new Menu { Items = { menuItem } };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 260,
            Height = 140,
            Content = new StackPanel { Children = { menu, other } }
        };
        window.Show();
        menuItem.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            Assert.Contains("wcl-menu-flyout-entry", menuItem.Classes);
            Assert.True(menuItem.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(":focus-visible", menuItem.Classes);
            Assert.Equal(new Thickness(1), menuItem.BorderThickness);

            Assert.True(other.Focus(NavigationMethod.Pointer));
            Assert.True(menuItem.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":focus-visible", menuItem.Classes);
            Assert.Equal(new Thickness(2), menuItem.BorderThickness);
            Assert.Equal(
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
                Assert.IsAssignableFrom<ISolidColorBrush>(menuItem.BorderBrush).Color);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclTextBoxClearButtonMatchesWinUiVisibilityRulesAndClearsText()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var textBox = new WclTextBox
        {
            Width = 240,
            FontSize = 16,
            Text = "Clear this value",
            Focusable = true
        };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 320,
            Height = 120,
            Content = new StackPanel { Children = { textBox, other } }
        };
        window.Show();
        textBox.ApplyTemplate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Equal(240, textBox.Bounds.Width);
            Assert.Contains("clearButton", textBox.Classes);
            Assert.DoesNotContain(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
            Assert.True(textBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();

            var clearButton = Assert.Single(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
            Assert.True(clearButton.IsVisible);
            Assert.False(clearButton.Focusable);
            Assert.True(other.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
            Assert.True(textBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.Single(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));

            textBox.IsReadOnly = true;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("clearButton", textBox.Classes);
            textBox.IsReadOnly = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", textBox.Classes);

            textBox.AcceptsReturn = true;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("clearButton", textBox.Classes);
            textBox.AcceptsReturn = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", textBox.Classes);

            textBox.TextWrapping = global::Avalonia.Media.TextWrapping.Wrap;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("clearButton", textBox.Classes);
            textBox.TextWrapping = global::Avalonia.Media.TextWrapping.NoWrap;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", textBox.Classes);

            textBox.Width = 79;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(textBox.Bounds.Width <= textBox.FontSize * WclTextBox.ClearButtonMinimumWidthEm);
            Assert.DoesNotContain("clearButton", textBox.Classes);

            textBox.Width = 240;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", textBox.Classes);

            textBox.Width = 96;
            textBox.FontSize = 20;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("clearButton", textBox.Classes);
            textBox.FontSize = 16;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", textBox.Classes);

            var restoredButton = Assert.Single(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
            Assert.True(restoredButton.IsVisible);

            var clearPoint = restoredButton.TranslatePoint(
                new Point(restoredButton.Bounds.Width / 2, restoredButton.Bounds.Height / 2), window);
            Assert.NotNull(clearPoint);
            window.MouseMove(clearPoint!.Value);
            Dispatcher.UIThread.RunJobs();
            window.MouseDown(clearPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(clearPoint.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(string.Empty, textBox.Text);
            Assert.DoesNotContain(textBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void RuntimeTextBoxClearButtonWritesTheEmptyValueBackToWclRuntime()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="320" Height="120">
                <StackPanel>
                    <TextBox Width="240" Text="Runtime clear action" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(Assert.Single(root.VisualChildren));
        var nativeTextBox = Assert.IsType<WclTextBox>(
            runtimeTextBox.GetType().GetProperty("NativeControl")!.GetValue(runtimeTextBox));

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("clearButton", nativeTextBox.Classes);
            Assert.Equal("Runtime clear action", runtimeTextBox.Text);
            Assert.True(nativeTextBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();

            var clearButton = Assert.Single(nativeTextBox.GetVisualDescendants().OfType<Button>(),
                button => button.GetType() == typeof(Button));
            Assert.True(clearButton.IsVisible);
            var point = clearButton.TranslatePoint(
                new Point(clearButton.Bounds.Width / 2, clearButton.Bounds.Height / 2), window);
            Assert.NotNull(point);
            window.MouseMove(point!.Value);
            window.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            window.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(string.Empty, nativeTextBox.Text);
            Assert.Equal(string.Empty, runtimeTextBox.Text);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclTextBoxUsesFocusVisibleOnlyForKeyboardNavigation()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var textBox = new WclTextBox { Text = "Input", Focusable = true };
        var other = new Button { Content = "Other" };
        var window = new Window
        {
            Width = 260,
            Height = 100,
            Content = new StackPanel { Children = { textBox, other } }
        };
        window.Show();
        textBox.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            var surface = Assert.Single(
                textBox.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_BorderElement");

            Assert.True(textBox.Focus(NavigationMethod.Pointer));
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(":focus-visible", textBox.Classes);
            Assert.Equal(new Thickness(1, 1, 1, 2), surface.BorderThickness);
            Assert.Equal(new Thickness(10, 5, 6, 6), textBox.Padding);
            var editorScrollViewer = Assert.Single(textBox.GetVisualDescendants().OfType<ScrollViewer>(),
                viewer => viewer.Name == "PART_ScrollViewer");
            Assert.Equal(new Thickness(10, 5, 6, 6), editorScrollViewer.Padding);
            Assert.Equal(32d, textBox.MinHeight);
            Assert.Equal(new CornerRadius(4), textBox.CornerRadius);

            Assert.True(other.Focus(NavigationMethod.Pointer));
            var hoverPoint = textBox.TranslatePoint(new Point(textBox.Bounds.Width / 2, textBox.Bounds.Height / 2), window);
            Assert.NotNull(hoverPoint);
            window.MouseMove(hoverPoint!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":pointerover", textBox.Classes);
            Assert.Same(application.Resources["Wcl.HoverSurface"], surface.Background);
            Assert.Same(application.Resources["Wcl.Border"], surface.BorderBrush);

            Assert.True(textBox.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":focus-visible", textBox.Classes);
            Assert.Equal(new Thickness(2), surface.BorderThickness);
            Assert.Same(application.Resources["Wcl.Accent"], surface.BorderBrush);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Theory]
    [InlineData(0d, 0.5d, 1d, 0, 128, 255)]
    [InlineData(0.047058823529411764d, 0.45882352941176469d, 0.87058823529411766d, 12, 117, 222)]
    public void SystemAccentColorProviderConvertsSrgbTriples(
        double red,
        double green,
        double blue,
        byte expectedRed,
        byte expectedGreen,
        byte expectedBlue)
    {
        Assert.True(WclSystemAccentColorProvider.TryCreateColor(red, green, blue, out var color));
        Assert.Equal(Color.FromArgb(255, expectedRed, expectedGreen, expectedBlue), color);
    }

    [Theory]
    [InlineData(double.NaN, 0d, 0d)]
    [InlineData(double.PositiveInfinity, 0d, 0d)]
    [InlineData(-0.001d, 0d, 0d)]
    [InlineData(0d, 1.001d, 0d)]
    public void SystemAccentColorProviderRejectsInvalidSrgbTriples(double red, double green, double blue)
    {
        Assert.False(WclSystemAccentColorProvider.TryCreateColor(red, green, blue, out _));
    }

    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, true)]
    [InlineData(2u, false)]
    [InlineData(uint.MaxValue, false)]
    public void SystemContrastPortalMapsOnlyValueOneToHighContrast(uint value, bool expected)
    {
        Assert.Equal(expected, WclSystemAccentColorProvider.IsHighContrastPreference(value));
    }

    [Fact]
    public async Task OptionalSystemAppearanceSettingFailureDoesNotDisableOtherKeys()
    {
        using var cancellation = new CancellationTokenSource();

        var missingAccent = await WclSystemAccentColorProvider.ReadOptionalSettingAsync<Color?>(
            _ => Task.FromException<Color?>(new InvalidOperationException("accent-color is unsupported")),
            fallback: null,
            cancellation.Token);
        var missingContrast = await WclSystemAccentColorProvider.ReadOptionalSettingAsync<bool?>(
            _ => Task.FromException<bool?>(new InvalidOperationException("contrast is unsupported")),
            fallback: null,
            cancellation.Token);
        var availableContrast = await WclSystemAccentColorProvider.ReadOptionalSettingAsync<bool?>(
            _ => Task.FromResult<bool?>(true),
            fallback: null,
            cancellation.Token);

        Assert.Null(missingAccent);
        Assert.Null(missingContrast);
        Assert.True(availableContrast);
    }

    [Fact]
    public async Task OptionalSystemAppearanceSettingDoesNotSwallowCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WclSystemAccentColorProvider.ReadOptionalSettingAsync<bool?>(
                token => Task.FromCanceled<bool?>(token),
                fallback: null,
                cancellation.Token));
    }

    [Theory]
    [InlineData(WclThemeVariant.Light)]
    [InlineData(WclThemeVariant.Dark)]
    public void HighContrastModeUpdatesExistingBrushesAndRestoresTheSelectedTheme(WclThemeVariant initialVariant)
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, initialVariant);
        var button = new WclButton { Content = "Accessible action" };
        var checkBox = new WclCheckBox { Content = "Accessible option", IsChecked = true };
        var listView = new WclListView
        {
            Items = { new WclListViewItem { Content = "Selected item" } },
            SelectedIndex = 0
        };
        var textBox = new WclTextBox { Text = "Selected text", SelectionStart = 0, SelectionEnd = 8 };
        var window = new Window
        {
            Width = 340,
            Height = 260,
            Content = new StackPanel { Children = { button, checkBox, listView, textBox } }
        };
        window.Show();
        button.ApplyTemplate();
        checkBox.ApplyTemplate();
        listView.ApplyTemplate();
        textBox.ApplyTemplate();
        window.UpdateLayout();

        try
        {
            var buttonBackground = Assert.IsType<SolidColorBrush>(button.Background);
            var buttonForeground = Assert.IsType<SolidColorBrush>(button.Foreground);
            var selectedListItem = Assert.IsType<WclListViewItem>(listView.Items[0]);
            Assert.True(((ISelectable)selectedListItem).IsSelected);
            var indicator = Assert.Single(
                checkBox.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_Indicator");
            var originalStylesCount = application.Styles.Count;

            WclTheme.SetHighContrast(application, true);
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));
            Assert.Same(buttonBackground, button.Background);
            Assert.Same(buttonForeground, button.Foreground);
            checkBox.IsEnabled = false;
            var disabledSurface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledSurface"]);
            var disabledForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledForeground"]);
            var disabledIndicatorForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledIndicatorForeground"]);
            Assert.Equal(1d, checkBox.Opacity);
            Assert.Same(disabledSurface, checkBox.Background);
            Assert.Same(disabledForeground, checkBox.Foreground);
            Assert.Same(disabledForeground, indicator.Background);
            Assert.Same(disabledIndicatorForeground, checkBox.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>().Single().Stroke);
            Assert.True(ContrastRatio(disabledIndicatorForeground.Color, disabledForeground.Color) >= 4.5d);
            Assert.Equal(
                initialVariant == WclThemeVariant.Light ? Colors.White : Colors.Black,
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color);
            Assert.Equal(
                initialVariant == WclThemeVariant.Light ? Colors.Black : Colors.White,
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Foreground"]).Color);
            Assert.Equal(
                initialVariant == WclThemeVariant.Light ? Color.Parse("#FF0000AA") : Color.Parse("#FF00FFFF"),
                buttonBackground.Color);
            Assert.Equal(WclPalette.GetContrastingForeground(buttonBackground.Color), buttonForeground.Color);
            Assert.Same(disabledForeground, indicator.Background);
            var selectionBrush = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]);
            var selectionForegroundBrush = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.SelectionForeground"]);
            var listItemSelectionBrush = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedBackground"]);
            var listItemSelectionForegroundBrush = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedForeground"]);
            Assert.Equal(selectionBrush.Color, listItemSelectionBrush.Color);
            Assert.Equal(selectionForegroundBrush.Color, listItemSelectionForegroundBrush.Color);
            Assert.Equal(listItemSelectionBrush.Color, Assert.IsAssignableFrom<ISolidColorBrush>(selectedListItem.Background).Color);
            Assert.Equal(listItemSelectionForegroundBrush.Color, Assert.IsAssignableFrom<ISolidColorBrush>(selectedListItem.Foreground).Color);
            var selectedSurface = Assert.Single(
                selectedListItem.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_Surface");
            Assert.Same(listItemSelectionBrush, selectedSurface.Background);
            Assert.Equal(1d, selectedSurface.Opacity);
            Assert.Same(selectionBrush, textBox.SelectionBrush);
            Assert.Same(selectionForegroundBrush, textBox.SelectionForegroundBrush);
            Assert.True(ContrastRatio(selectionForegroundBrush.Color, selectionBrush.Color) >= 4.5d);

            selectedListItem.IsEnabled = false;
            Assert.Equal(1d, selectedListItem.Opacity);
            Assert.Same(disabledSurface, selectedListItem.Background);
            Assert.Same(disabledForeground, selectedListItem.Foreground);
            Assert.Same(disabledSurface, selectedSurface.Background);

            textBox.IsEnabled = false;
            var textBoxSurface = Assert.Single(
                textBox.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PART_BorderElement");
            Assert.Equal(1d, textBoxSurface.Opacity);
            Assert.Same(disabledSurface, textBoxSurface.Background);
            Assert.Same(disabledForeground, textBoxSurface.BorderBrush);
            Assert.Same(disabledForeground, textBox.Foreground);
            Assert.Same(disabledForeground, textBox.PlaceholderForeground);
            Assert.Equal(originalStylesCount, application.Styles.Count);

            WclTheme.SetAccentColor(application, Color.Parse("#FF0C75DE"));
            Assert.Equal(Color.Parse("#FF0C75DE"), buttonBackground.Color);
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            var nextVariant = initialVariant == WclThemeVariant.Light
                ? WclThemeVariant.Dark
                : WclThemeVariant.Light;
            WclTheme.Apply(application, nextVariant);
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));
            Assert.Equal(
                nextVariant == WclThemeVariant.Light ? Colors.White : Colors.Black,
                Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color);

            WclTheme.SetHighContrast(application, false);
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));
            Assert.Equal(
                Color.Parse(WclPalette.For(nextVariant, Color.Parse("#FF0C75DE")).Accent),
                buttonBackground.Color);
            Assert.Equal(originalStylesCount, application.Styles.Count);

            WclTheme.SetAccentColor(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
        finally
        {
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetAccentColor(application, null);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Theory]
    [InlineData("#FFFFFFFF", "#FF000000")]
    [InlineData("#FF000000", "#FFFFFFFF")]
    [InlineData("#FFFFC107", "#FF000000")]
    [InlineData("#FF0067C0", "#FFFFFFFF")]
    public void AccentPaletteChoosesContrastingForeground(string accent, string expectedForeground)
    {
        var color = Color.Parse(accent);
        var palette = WclPalette.For(WclThemeVariant.Light, color);

        Assert.Equal(accent, palette.Accent);
        Assert.Equal(expectedForeground, palette.AccentForeground);
        Assert.Equal(expectedForeground, palette.AccentFocusRing);
    }

    [Fact]
    public void ApplyingSystemAccentUpdatesExistingControlsAndCanRestoreDefaultPalette()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);
        var stylesCount = application.Styles.Count;
        var button = new WclButton { Content = "Accent action" };
        var checkBox = new WclCheckBox { Content = "Accent check", IsChecked = true };
        var window = new Window
        {
            Width = 360,
            Height = 180,
            Content = new StackPanel { Children = { button, checkBox } }
        };
        window.Show();
        button.ApplyTemplate();
        checkBox.ApplyTemplate();

        var accentBrush = Assert.IsType<SolidColorBrush>(button.Background);
        var foregroundBrush = Assert.IsType<SolidColorBrush>(button.Foreground);
        var indicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
        var checkmark = Assert.Single(checkBox.GetVisualDescendants().OfType<global::Avalonia.Controls.Shapes.Path>());
        var defaultAccent = WclPalette.For(WclThemeVariant.Light).Accent;
        var suppliedAccent = Color.Parse("#FFFFC107");

        WclTheme.SetAccentColor(application, suppliedAccent);

        Assert.Same(accentBrush, button.Background);
        Assert.Same(foregroundBrush, button.Foreground);
        Assert.Equal(suppliedAccent, accentBrush.Color);
        Assert.Equal(Colors.Black, foregroundBrush.Color);
        Assert.Same(accentBrush, indicator.Background);
        Assert.Same(foregroundBrush, checkmark.Stroke);
        Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(checkmark.Stroke).Color);
        Assert.Equal(stylesCount, application.Styles.Count);
        Assert.Same(accentBrush, application.Resources["Wcl.Accent"]);

        WclTheme.Apply(application, WclThemeVariant.Dark);
        Assert.Equal(suppliedAccent, accentBrush.Color);
        Assert.Same(accentBrush, button.Background);
        Assert.Equal(stylesCount, application.Styles.Count);
        WclTheme.Apply(application, WclThemeVariant.Light);

        WclTheme.SetAccentColor(application, null);

        Assert.Equal(Color.Parse(defaultAccent), accentBrush.Color);
        Assert.Equal(Colors.White, foregroundBrush.Color);
        Assert.Equal(stylesCount, application.Styles.Count);

        window.Close();
    }

    [Fact]
    public void TypographyTypeRampExposesSemanticWindowsTextStyles()
    {
        Assert.Equal(9, WclTypography.TypeRamp.Count);
        Assert.Equal(new WclTypographyStyle(12, 16, global::Wcl.Runtime.WclFontWeight.Normal), WclTypography.TypeRamp["Caption"]);
        Assert.Equal(new WclTypographyStyle(14, 20, global::Wcl.Runtime.WclFontWeight.Normal), WclTypography.TypeRamp["Text"]);
        Assert.Equal(new WclTypographyStyle(14, 20, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["TextStrong"]);
        Assert.Equal(new WclTypographyStyle(18, 24, global::Wcl.Runtime.WclFontWeight.Normal), WclTypography.TypeRamp["BodyLarge"]);
        Assert.Equal(new WclTypographyStyle(18, 24, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["BodyLargeStrong"]);
        Assert.Equal(new WclTypographyStyle(20, 28, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["Subtitle"]);
        Assert.Equal(new WclTypographyStyle(28, 36, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["Title"]);
        Assert.Equal(new WclTypographyStyle(40, 52, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["TitleLarge"]);
        Assert.Equal(new WclTypographyStyle(68, 92, global::Wcl.Runtime.WclFontWeight.SemiBold), WclTypography.TypeRamp["Display"]);
    }

    [Fact]
    public void MetricsProvideSharedGeometryForBothThemeVariants()
    {
        var metrics = WclMetrics.Default;

        Assert.Equal(32, metrics.ButtonMinHeight);
        Assert.Equal(80, metrics.ButtonMinWidth);
        Assert.Equal(new Thickness(11, 5, 11, 6), metrics.ButtonPadding);
        Assert.Equal(32, metrics.CheckBoxMinHeight);
        Assert.Equal(new Thickness(8, 0), metrics.CheckBoxMargin);
        Assert.Equal(default, metrics.CheckBoxOutlineInset);
        Assert.Equal(24d, metrics.PageInset);
        Assert.Equal(16d, metrics.PageSectionSpacing);
        Assert.Equal(12d, metrics.ControlGroupSpacing);
        Assert.Equal(8d, metrics.ControlSpacing);
        Assert.Equal(4d, metrics.LabelSpacing);
        Assert.Equal(10d, metrics.InlineSpacing);
        Assert.Equal(6d, metrics.CardContentSpacing);
        Assert.Equal(120, metrics.CheckBoxMinWidth);
        Assert.Equal(new Thickness(8, 0, 0, 0), metrics.CheckBoxPadding);
        Assert.Equal(20, metrics.CheckBoxIndicatorSize);
        Assert.Equal(32, metrics.InputMinHeight);
        Assert.Equal(120, metrics.ComboBoxMinWidth);
        Assert.Equal(new Thickness(12, 8), metrics.InputPadding);
        Assert.Equal(new Thickness(10, 5, 6, 6), metrics.TextBoxPadding);
        Assert.Equal(new Thickness(1, 1, 1, 2), metrics.TextBoxFocusedBorderThickness);
        Assert.Equal(32, metrics.ComboBoxItemMinHeight);
        Assert.Equal(32, metrics.MenuItemMinHeight);
        Assert.Equal(new Thickness(12, 6), metrics.MenuItemPadding);
        Assert.Equal(new Thickness(12, 8), metrics.ListGroupHeaderPadding);
        Assert.Equal(new Thickness(12, 8), metrics.GridViewHeaderPadding);
        Assert.Equal(new Thickness(4), metrics.ListViewPadding);
        Assert.Equal(88d, metrics.ListViewItemMinWidth);
        Assert.Equal(40d, metrics.ListViewItemMinHeight);
        Assert.Equal(new Thickness(16, 0, 12, 0), metrics.ListViewItemPadding);
        Assert.Equal(new CornerRadius(4), metrics.ListViewItemCornerRadius);
        Assert.Equal(40d, metrics.GridViewHeaderMinHeight);
        Assert.Equal(new Thickness(12, 8), metrics.GridViewHeaderPadding);
        Assert.Equal(new Thickness(12, 10, 28, 10), metrics.ScrollViewerPadding);
        Assert.Equal(new CornerRadius(4), metrics.ControlCornerRadius);
        Assert.Equal(new CornerRadius(3), metrics.ItemCornerRadius);
        Assert.Equal(new CornerRadius(8), metrics.OverlayCornerRadius);
        Assert.Equal(32d, metrics.OverlayElevation);
        Assert.Equal(new BoxShadows(BoxShadow.Parse("0 8 24 0 #55000000")), metrics.OverlayShadow);
        Assert.Equal(new Thickness(1), metrics.BorderThickness);
        Assert.Equal(new Thickness(2), metrics.FocusBorderThickness);
    }

    [Fact]
    public void ApplyPublishesTypedGeometryResources()
    {
        var application = Application.Current!;
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetTextScale(application, 1.0);

        Assert.Equal(32d, Assert.IsType<double>(application.Resources["Wcl.ButtonMinHeight"]));
        Assert.Equal(80d, Assert.IsType<double>(application.Resources["Wcl.ButtonMinWidth"]));
        Assert.Equal(new Thickness(11, 5, 11, 6), Assert.IsType<Thickness>(application.Resources["Wcl.ButtonPadding"]));
        Assert.Equal(new Thickness(8, 0), Assert.IsType<Thickness>(application.Resources["Wcl.CheckBoxMargin"]));
        Assert.Equal(default, Assert.IsType<Thickness>(application.Resources["Wcl.CheckBoxOutlineInset"]));
        Assert.Equal(24d, Assert.IsType<double>(application.Resources["Wcl.Spacing.PageInset"]));
        Assert.Equal(16d, Assert.IsType<double>(application.Resources["Wcl.Spacing.PageSection"]));
        Assert.Equal(12d, Assert.IsType<double>(application.Resources["Wcl.Spacing.ControlGroup"]));
        Assert.Equal(8d, Assert.IsType<double>(application.Resources["Wcl.Spacing.Control"]));
        Assert.Equal(4d, Assert.IsType<double>(application.Resources["Wcl.Spacing.Label"]));
        Assert.Equal(10d, Assert.IsType<double>(application.Resources["Wcl.Spacing.Inline"]));
        Assert.Equal(6d, Assert.IsType<double>(application.Resources["Wcl.Spacing.CardContent"]));
        Assert.Equal(120d, Assert.IsType<double>(application.Resources["Wcl.CheckBoxMinWidth"]));
        Assert.Equal(new Thickness(8, 0, 0, 0), Assert.IsType<Thickness>(application.Resources["Wcl.CheckBoxPadding"]));
        Assert.Equal(new Thickness(12, 6), Assert.IsType<Thickness>(application.Resources["Wcl.MenuItemPadding"]));
        Assert.Equal(new Thickness(12, 8), Assert.IsType<Thickness>(application.Resources["Wcl.ListGroupHeaderPadding"]));
        Assert.Equal(new Thickness(12, 8), Assert.IsType<Thickness>(application.Resources["Wcl.GridViewHeaderPadding"]));
        Assert.Equal(new Thickness(4), Assert.IsType<Thickness>(application.Resources["Wcl.ListViewPadding"]));
        Assert.Equal(88d, Assert.IsType<double>(application.Resources["Wcl.ListViewItemMinWidth"]));
        Assert.Equal(40d, Assert.IsType<double>(application.Resources["Wcl.ListViewItemMinHeight"]));
        Assert.Equal(new Thickness(16, 0, 12, 0), Assert.IsType<Thickness>(application.Resources["Wcl.ListViewItemPadding"]));
        Assert.Equal(new CornerRadius(4), Assert.IsType<CornerRadius>(application.Resources["Wcl.ListViewItemCornerRadius"]));
        Assert.Equal(40d, Assert.IsType<double>(application.Resources["Wcl.GridViewHeaderMinHeight"]));
        Assert.Equal(new Thickness(12, 10, 28, 10), Assert.IsType<Thickness>(application.Resources["Wcl.ScrollViewerPadding"]));
        Assert.Equal(new CornerRadius(4), Assert.IsType<CornerRadius>(application.Resources["Wcl.ControlCornerRadius"]));
        Assert.Equal(new CornerRadius(8), Assert.IsType<CornerRadius>(application.Resources["Wcl.OverlayCornerRadius"]));
        Assert.Equal(32d, Assert.IsType<double>(application.Resources["Wcl.OverlayElevation"]));
        Assert.Equal(new BoxShadows(BoxShadow.Parse("0 8 24 0 #55000000")), Assert.IsType<BoxShadows>(application.Resources["Wcl.OverlayShadow"]));
        Assert.Equal(14d, Assert.IsType<double>(application.Resources["Wcl.TypeRamp.Text.FontSize"]));
        Assert.Equal(20d, Assert.IsType<double>(application.Resources["Wcl.TypeRamp.Text.LineHeight"]));
        Assert.Equal("SemiBold", Assert.IsType<string>(application.Resources["Wcl.TypeRamp.Title.FontWeight"]));
        Assert.Equal(36d, Assert.IsType<double>(application.Resources["Wcl.TypeRamp.Title.LineHeight"]));
        Assert.True(WclTheme.RuntimeResources.TryGetValue("Wcl.TypeRamp.Text.FontSize", out var runtimeTextSize));
        Assert.True(WclTheme.RuntimeResources.TryGetValue("Wcl.TypeRamp.Text.LineHeight", out var runtimeTextLineHeight));
        Assert.Equal(14d, Assert.IsType<double>(runtimeTextSize));
        Assert.Equal(20d, Assert.IsType<double>(runtimeTextLineHeight));
        Assert.Equal(new Thickness(1), Assert.IsType<Thickness>(application.Resources["Wcl.BorderThickness"]));
        Assert.Equal(new Thickness(10, 5, 6, 6), Assert.IsType<Thickness>(application.Resources["Wcl.TextBoxPadding"]));
        Assert.Equal(new Thickness(1, 1, 1, 2), Assert.IsType<Thickness>(application.Resources["Wcl.TextBoxFocusedBorderThickness"]));
        Assert.Equal(new Thickness(2), Assert.IsType<Thickness>(application.Resources["Wcl.FocusBorderThickness"]));
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color);
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentForeground"]).Color);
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

    [Theory]
    [InlineData(360, ScrollBarVisibility.Visible, false)]
    [InlineData(760, ScrollBarVisibility.Visible, false)]
    [InlineData(1100, ScrollBarVisibility.Visible, false)]
    [InlineData(360, ScrollBarVisibility.Visible, true)]
    [InlineData(760, ScrollBarVisibility.Visible, true)]
    [InlineData(1100, ScrollBarVisibility.Visible, true)]
    [InlineData(360, ScrollBarVisibility.Auto, false)]
    [InlineData(760, ScrollBarVisibility.Auto, false)]
    [InlineData(1100, ScrollBarVisibility.Auto, false)]
    [InlineData(360, ScrollBarVisibility.Auto, true)]
    [InlineData(760, ScrollBarVisibility.Auto, true)]
    [InlineData(1100, ScrollBarVisibility.Auto, true)]
    public void ScrollViewerContentKeepsARightGutterBesideVerticalScrollbar(
        double width,
        ScrollBarVisibility visibility,
        bool allowAutoHide)
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var rightEdgeMarker = new TextBlock
        {
            Text = "RIGHT EDGE",
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        var content = new Grid
        {
            Height = 720,
            Children = { rightEdgeMarker }
        };
        var scrollViewer = new WclScrollViewer
        {
            Width = width,
            Height = 180,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = visibility,
            AllowAutoHide = allowAutoHide,
            Content = content
        };
        var window = new Window
        {
            Width = width + 24,
            Height = 240,
            Content = new StackPanel
            {
                Margin = new Thickness(12),
                Children = { scrollViewer }
            }
        };

        try
        {
            window.Show();
            scrollViewer.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var verticalBar = Assert.Single(
                scrollViewer.GetVisualDescendants().OfType<ScrollBar>(),
                bar => bar.Orientation == Orientation.Vertical);
            Assert.True(verticalBar.IsVisible,
                $"Expected a vertical scrollbar for {visibility} at viewport width {width}.");
            Assert.Equal(allowAutoHide, verticalBar.AllowAutoHide);
            Assert.True(content.Bounds.Height > scrollViewer.Viewport.Height,
                "The content must extend beyond the viewport for this gutter check.");

            var markerPoint = rightEdgeMarker.TranslatePoint(
                new Point(rightEdgeMarker.Bounds.Width, 0), scrollViewer);
            var scrollbarPoint = verticalBar.TranslatePoint(new Point(0, 0), scrollViewer);
            Assert.NotNull(markerPoint);
            Assert.NotNull(scrollbarPoint);
            var markerRight = markerPoint.Value.X;
            var scrollbarLeft = scrollbarPoint.Value.X;
            var gap = scrollbarLeft - markerRight;
            Assert.True(gap >= 8,
                $"The right-aligned content overlapped or nearly touched the scrollbar: width={width}, visibility={visibility}, markerRight={markerRight}, scrollbarLeft={scrollbarLeft}, gap={gap}, viewport={scrollViewer.Viewport}, bar={verticalBar.Bounds}.");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Theory]
    [InlineData(ScrollBarVisibility.Hidden)]
    [InlineData(ScrollBarVisibility.Disabled)]
    public void ScrollViewerKeepsItsContentInsetWhenVerticalScrollbarIsSuppressed(
        ScrollBarVisibility visibility)
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var scrollViewer = new WclScrollViewer
        {
            Width = 360,
            Height = 180,
            VerticalScrollBarVisibility = visibility,
            Content = new Grid { Height = 720 }
        };
        var window = new Window { Width = 384, Height = 240, Content = scrollViewer };

        try
        {
            window.Show();
            scrollViewer.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var verticalBar = Assert.Single(
                scrollViewer.GetVisualDescendants().OfType<ScrollBar>(),
                bar => bar.Orientation == Orientation.Vertical);
            Assert.False(verticalBar.IsVisible);
            Assert.Equal(new Thickness(12, 10, 28, 10), scrollViewer.Padding);
            Assert.True(scrollViewer.Viewport.Width > 0);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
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
        Assert.Equal(14d, groupLabel.FontSize);
        Assert.Equal(FontWeight.SemiBold, groupLabel.FontWeight);
        var gridHeaderSurface = Assert.IsType<Border>(gridHeader.Content);
        Assert.Contains("wcl-grid-view-header", gridHeaderSurface.Classes);
        Assert.Equal(new Thickness(12, 8), gridHeaderSurface.Padding);
        Assert.Equal(40d, gridHeaderSurface.MinHeight);
        Assert.Equal(new Thickness(0, 0, 0, 1), gridHeaderSurface.BorderThickness);
        var gridHeaderGrid = Assert.IsType<Grid>(gridHeaderSurface.Child);
        var gridHeaderLabel = Assert.IsType<TextBlock>(Assert.Single(gridHeaderGrid.Children));
        Assert.Contains("wcl-grid-view-column-header", gridHeaderLabel.Classes);
        Assert.Equal(14d, gridHeaderLabel.FontSize);
        Assert.Equal(FontWeight.SemiBold, gridHeaderLabel.FontWeight);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Foreground"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(gridHeaderLabel.Foreground).Color);

        window.Close();
    }

    [Fact]
    public void SetFontFamilyUpdatesExistingAndFutureControlsAndCanRestoreAutomaticFallback()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        WclTheme.SetFontFamily(application, null);
        var styleGroups = application.Styles.OfType<Styles>().ToArray();
        var baselineStyleCounts = styleGroups.Select(group => group.Count).ToArray();

        var sampleText = new TextBlock { Text = "Font sample" };
        var button = new WclButton { Content = "Button" };
        var window = new Window
        {
            Width = 360,
            Height = 180,
            Content = new StackPanel { Children = { sampleText, button } }
        };
        window.Show();
        button.ApplyTemplate();

        try
        {
            var pixelify = FontFamily.Parse("Pixelify Sans");
            WclTheme.SetFontFamily(application, pixelify);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Pixelify Sans", sampleText.FontFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal("Pixelify Sans", button.FontFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal("Pixelify Sans", Assert.IsType<FontFamily>(application.Resources["Wcl.FontFamily"]).FamilyNames.PrimaryFamilyName);
            var overriddenStyleCounts = styleGroups.Select(group => group.Count).ToArray();
            var changedGroups = overriddenStyleCounts
                .Select((count, index) => (count, index))
                .Where(entry => entry.count == baselineStyleCounts[entry.index] + 14)
                .ToArray();
            Assert.Single(changedGroups);
            Assert.Equal(baselineStyleCounts.Where((_, index) => index != changedGroups[0].index),
                overriddenStyleCounts.Where((_, index) => index != changedGroups[0].index));

            WclTheme.SetFontFamily(application, FontFamily.Parse("Inter"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(overriddenStyleCounts, styleGroups.Select(group => group.Count).ToArray());
            Assert.Equal("Inter", sampleText.FontFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal("Inter", button.FontFamily.FamilyNames.PrimaryFamilyName);

            WclTheme.SetFontFamily(application, pixelify);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(overriddenStyleCounts, styleGroups.Select(group => group.Count).ToArray());

            var createdLater = new TextBlock { Text = "Created after switching" };
            var createdWindow = new Window { Width = 240, Height = 100, Content = createdLater };
            createdWindow.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Pixelify Sans", createdLater.FontFamily.FamilyNames.PrimaryFamilyName);
            createdWindow.Close();

            WclTheme.SetFontFamily(application, null);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Segoe UI Variable", sampleText.FontFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal("Segoe UI Variable", button.FontFamily.FamilyNames.PrimaryFamilyName);
            Assert.Equal("Segoe UI Variable", Assert.IsType<FontFamily>(application.Resources["Wcl.FontFamily"]).FamilyNames.PrimaryFamilyName);
            Assert.Equal(baselineStyleCounts, styleGroups.Select(group => group.Count).ToArray());
        }
        finally
        {
            WclTheme.SetFontFamily(application, null);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void SetTextScaleUpdatesExistingAndFutureControlsAndTracksSemanticResources()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetFontFamily(application, null);
        WclTheme.SetTextScale(application, 1.0);

        var body = new TextBlock { Text = "Body" };
        var strong = new TextBlock { Text = "Strong", Classes = { "wcl-list-view-group-label" } };
        var explicitText = new TextBlock { Text = "Explicit", FontSize = 28, LineHeight = 36 };
        var button = new WclButton { Content = "Button" };
        var checkBox = new WclCheckBox { Content = "Check" };
        var comboBox = new WclComboBox();
        comboBox.Classes.Add("wcl-combo-box");
        var listView = new WclListView();
        listView.Classes.Add("wcl-list-view");
        var textBox = new WclTextBox { Text = "Input" };
        textBox.Classes.Add("wcl-text-box");
        var explicitLineHeightTextBox = new WclTextBox { Text = "Fixed line height", LineHeight = 44 };
        explicitLineHeightTextBox.Classes.Add("wcl-text-box");
        var panel = new StackPanel
        {
            Children = { body, strong, explicitText, button, checkBox, comboBox, listView, textBox, explicitLineHeightTextBox }
        };
        var window = new Window { Width = 480, Height = 360, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var initialTextBoxHeight = textBox.Bounds.Height;
        Assert.Equal(20, textBox.LineHeight);
        Assert.Equal(44, explicitLineHeightTextBox.LineHeight);
        var styleGroups = application.Styles.OfType<Styles>().ToArray();
        var baselineStyleCount = styleGroups.Sum(styles => styles.Count);

        try
        {
            WclTheme.SetTextScale(application, 1.5);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(21, body.FontSize);
            Assert.Equal(30, body.LineHeight);
            Assert.Equal(FontWeight.Normal, body.FontWeight);
            Assert.Equal(21, strong.FontSize);
            Assert.Equal(30, strong.LineHeight);
            Assert.Equal(FontWeight.SemiBold, strong.FontWeight);
            Assert.Equal(21, button.FontSize);
            Assert.Equal(21, checkBox.FontSize);
            Assert.Equal(21, comboBox.FontSize);
            Assert.Equal(21, listView.FontSize);
            Assert.Equal(21, textBox.FontSize);
            Assert.Equal(30, textBox.LineHeight);
            Assert.Equal(44, explicitLineHeightTextBox.LineHeight);
            Assert.True(textBox.Bounds.Height > initialTextBoxHeight,
                "The native TextBox editor should request more height when its inherited font size grows.");
            Assert.Equal(28, explicitText.FontSize);
            Assert.Equal(36, explicitText.LineHeight);
            Assert.Equal(21, Assert.IsType<double>(application.Resources["Wcl.BodyFontSize"]));
            Assert.Equal(42, Assert.IsType<double>(application.Resources["Wcl.TypeRamp.Title.FontSize"]));
            Assert.Equal(54, Assert.IsType<double>(application.Resources["Wcl.TypeRamp.Title.LineHeight"]));
            Assert.Equal(baselineStyleCount + 15, styleGroups.Sum(styles => styles.Count));

            var scaledRuntimeResources = WclTheme.CreateRuntimeResources(1.5);
            Assert.True(scaledRuntimeResources.TryGetValue("Wcl.TypeRamp.Title.FontSize", out var scaledTitleSize));
            Assert.Equal(42, Assert.IsType<double>(scaledTitleSize));
            Assert.True(WclTheme.RuntimeResources.TryGetValue("Wcl.TypeRamp.Title.FontSize", out var defaultTitleSize));
            Assert.Equal(28, Assert.IsType<double>(defaultTitleSize));
            Assert.True(scaledRuntimeResources.TryGetValue("Wcl.Spacing.PageInset", out var scaledPageInset));
            Assert.Equal(24d, Assert.IsType<double>(scaledPageInset));
            Assert.True(scaledRuntimeResources.TryGetValue("Wcl.Spacing.Control", out var scaledControlSpacing));
            Assert.Equal(8d, Assert.IsType<double>(scaledControlSpacing));

            WclTheme.SetTextScale(application, 1.25);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(17.5, body.FontSize);
            Assert.Equal(25, body.LineHeight);
            Assert.Equal(25, textBox.LineHeight);
            Assert.Equal(44, explicitLineHeightTextBox.LineHeight);
            Assert.Equal(baselineStyleCount + 15, styleGroups.Sum(styles => styles.Count));

            var createdLater = new TextBlock { Text = "Created later" };
            panel.Children.Add(createdLater);
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(17.5, createdLater.FontSize);
            Assert.Equal(25, createdLater.LineHeight);

            WclTheme.SetTextScale(application, 2.0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(28, body.FontSize);
            Assert.Equal(40, body.LineHeight);
            Assert.Equal(28, textBox.FontSize);
            Assert.Equal(40, textBox.LineHeight);
            Assert.Equal(44, explicitLineHeightTextBox.LineHeight);

            WclTheme.SetTextScale(application, 1.0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(14, body.FontSize);
            Assert.Equal(20, body.LineHeight);
            Assert.Equal(14, button.FontSize);
            Assert.Equal(20, textBox.LineHeight);
            Assert.Equal(44, explicitLineHeightTextBox.LineHeight);
            Assert.Equal(baselineStyleCount, styleGroups.Sum(styles => styles.Count));
        }
        finally
        {
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Theory]
    [InlineData(0.99)]
    [InlineData(2.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void TypographyRejectsUnsupportedTextScale(double textScale)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WclTypography.GetScaledTypeRamp(textScale));
        Assert.Throws<ArgumentOutOfRangeException>(() => WclTheme.CreateRuntimeResources(textScale));
    }

    [Fact]
    public void WclFlyoutPresenterUsesAccentBorderOverlayRadiusAndBodyTypography()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var presenter = new FlyoutPresenter();
        presenter.Classes.Add("wcl-flyout-presenter");
        var window = new Window
        {
            Width = 320,
            Height = 180,
            Content = presenter
        };

        window.Show();
        presenter.ApplyTemplate();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Same(application.Resources["Wcl.Accent"], presenter.BorderBrush);
            Assert.Equal(new Thickness(1), presenter.BorderThickness);
            Assert.Equal(new CornerRadius(8), presenter.CornerRadius);
            Assert.Same(application.Resources["Wcl.Surface"], presenter.Background);
            Assert.Equal(new Thickness(4), presenter.Padding);
            var popupSurface = Assert.Single(presenter.GetVisualDescendants().OfType<Border>(), border => border.Name == "LayoutRoot");
            Assert.Equal(new BoxShadows(BoxShadow.Parse("0 8 24 0 #55000000")), popupSurface.BoxShadow);
            Assert.Equal(32d, Assert.IsType<double>(application.Resources["Wcl.OverlayElevation"]));
            Assert.Equal(
                new[] { "Segoe UI Variable", "Segoe UI", "Source Sans 3", "Open Sans", "Noto Sans", "Inter", "IBM Plex Sans", "sans-serif" },
                presenter.FontFamily.FamilyNames.ToArray());
            Assert.Equal(14d, presenter.FontSize);
            Assert.Equal(FontWeight.Normal, presenter.FontWeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclCardUsesASemanticSurfaceWithoutRestylingOrdinaryBorders()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Spacing="12">
                    <Card Name="DefaultCard">
                        <StackPanel Spacing="4">
                            <TextBlock Text="Card heading" />
                            <TextBlock Text="Card body remains inside its inset surface." TextWrapping="Wrap" />
                        </StackPanel>
                    </Card>
                    <Card Name="CustomCard" Padding="20,12" BorderThickness="2,1,2,1"
                          BorderBrush="#FFAA5500" Background="#FFFFF0E0" CornerRadius="2,4,6,8">
                        <TextBlock Text="Explicit geometry" />
                    </Card>
                    <Border Name="PlainBorder" Padding="8">
                        <TextBlock Text="Not a Card" />
                    </Border>
                </StackPanel>
            </Window>
            """;

        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetHighContrast(application, false);
        WclTheme.SetTextScale(application, 1.0);
        WclTheme.SetFontFamily(application, null);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var cards = window.GetVisualDescendants().OfType<Border>()
                .Where(border => border.Name is "DefaultCard" or "CustomCard")
                .ToDictionary(border => border.Name!);
            var defaultCard = cards["DefaultCard"];
            var customCard = cards["CustomCard"];
            Assert.IsType<global::Wcl.Controls.WclCard>(defaultCard);
            Assert.IsType<global::Wcl.Controls.WclCard>(customCard);
            var plainBorder = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PlainBorder");

            Assert.Contains("wcl-card", defaultCard.Classes);
            Assert.Contains("wcl-card", customCard.Classes);
            Assert.DoesNotContain("wcl-card", plainBorder.Classes);
            Assert.Same(application.Resources["Wcl.Surface"], defaultCard.Background);
            Assert.Same(application.Resources["Wcl.Border"], defaultCard.BorderBrush);
            Assert.Equal(new Thickness(16, 12), defaultCard.Padding);
            Assert.Equal(new Thickness(1), defaultCard.BorderThickness);
            Assert.Equal(new CornerRadius(8), defaultCard.CornerRadius);
            Assert.Equal(8d, Assert.IsType<double>(application.Resources["Wcl.CardElevation"]));
            Assert.Equal(new BoxShadows(BoxShadow.Parse("0 2 8 0 #33000000")), defaultCard.BoxShadow);
            Assert.Null(plainBorder.Background);
            Assert.Null(plainBorder.BorderBrush);
            Assert.Equal(default, plainBorder.BoxShadow);

            Assert.Equal(new Thickness(20, 12), customCard.Padding);
            Assert.Equal(new Thickness(2, 1, 2, 1), customCard.BorderThickness);
            Assert.Equal(new CornerRadius(2, 4, 6, 8), customCard.CornerRadius);
            Assert.Equal(Color.Parse("#FFFFF0E0"), Assert.IsAssignableFrom<ISolidColorBrush>(customCard.Background).Color);
            Assert.Equal(Color.Parse("#FFAA5500"), Assert.IsAssignableFrom<ISolidColorBrush>(customCard.BorderBrush).Color);

            var liveSurface = Assert.IsAssignableFrom<SolidColorBrush>(defaultCard.Background);
            WclTheme.SetHighContrast(application, true);
            Assert.Equal(Colors.White, liveSurface.Color);
            WclTheme.Apply(application, WclThemeVariant.Dark);
            Assert.Equal(Colors.Black, liveSurface.Color);
            Assert.Same(liveSurface, defaultCard.Background);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
    }

    [Fact]
    public void ChangingFontFamilyUpdatesExistingSelectedComboBoxAndListViewText()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox Name="Density" SelectedIndex="1">
                        <ComboBoxItem Content="Compact density" />
                        <ComboBoxItem Content="Comfortable density" />
                    </ComboBox>
                    <ListView Name="Entries" SelectedIndex="1">
                        <ListViewItem Content="First item" />
                        <ListViewItem Content="Selected item" />
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        WclTheme.SetFontFamily(application, null);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var comboBox = Assert.Single(window.GetVisualDescendants().OfType<ComboBox>());
            var listItem = Assert.Single(window.GetVisualDescendants().OfType<WclListViewItem>(),
                item => item.Content?.ToString() == "Selected item");
            var comboText = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                item => item.Text == "Comfortable density");
            var comboValuePresenter = Assert.Single(comboBox.GetVisualDescendants().OfType<ContentControl>(),
                item => item.Name == "ContentPresenter");
            var listText = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                item => item.Text == "Selected item");
            var listContentPresenter = Assert.Single(listItem.GetVisualDescendants().OfType<ContentPresenter>(),
                item => item.Name == "PART_ContentPresenter");

            var selectedFont = FontFamily.Parse("Inter");
            WclTheme.SetFontFamily(application, selectedFont);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(selectedFont, comboBox.FontFamily);
            Assert.Equal(selectedFont, listItem.FontFamily);
            Assert.Equal(selectedFont, comboText.FontFamily);
            Assert.Equal(selectedFont, comboValuePresenter.FontFamily);
            Assert.Equal(selectedFont, listText.FontFamily);
            Assert.Equal(selectedFont, listContentPresenter.FontFamily);
        }
        finally
        {
            WclTheme.SetFontFamily(application, null);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclComboBoxDropDownUsesTheLiveThemeSurfaceAndNativePopupParts()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetHighContrast(application, false);
        WclTheme.SetTextScale(application, 1.0);
        WclTheme.SetFontFamily(application, null);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var selectedItem = new WclComboBoxItem { Content = "Selected option" };
        var disabledItem = new WclComboBoxItem { Content = "Unavailable option", IsEnabled = false };
        var comboBox = new WclComboBox { SelectedIndex = 0 };
        comboBox.Items.Add(selectedItem);
        comboBox.Items.Add(disabledItem);
        comboBox.SelectedIndex = 0;
        var window = new Window { Width = 360, Height = 220, Content = comboBox };

        try
        {
            window.Show();
            comboBox.ApplyTemplate();
            comboBox.IsDropDownOpen = true;
            Dispatcher.UIThread.RunJobs();

            var popupBorder = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                border => border.Name == "PopupBorder");
            var popupScrollViewer = Assert.Single(window.GetVisualDescendants().OfType<ScrollViewer>());
            Assert.Same(application.Resources["Wcl.Surface"], popupBorder.Background);
            Assert.Same(application.Resources["Wcl.Border"], popupBorder.BorderBrush);
            Assert.Equal(new Thickness(1), popupBorder.BorderThickness);
            Assert.Equal(new CornerRadius(8), popupBorder.CornerRadius);
            var popupItemsPresenter = Assert.Single(window.GetVisualDescendants().OfType<ItemsPresenter>());
            Assert.Equal(new Thickness(0, 4), popupItemsPresenter.Margin);
            Assert.Equal(new BoxShadows(BoxShadow.Parse("0 4 16 0 #55000000")), popupBorder.BoxShadow);
            Assert.Same(Brushes.Transparent, popupScrollViewer.Background);
            Assert.Equal(16d, Assert.IsType<double>(application.Resources["Wcl.ComboBoxPopupElevation"]));

            Assert.Contains("wcl-combo-box-item", selectedItem.Classes);
            Assert.True(selectedItem.IsSelected);
            Assert.Same(application.Resources["Wcl.Selection"], selectedItem.Background);
            Assert.Same(application.Resources["Wcl.SelectionForeground"], selectedItem.Foreground);
            var lightSelectionBackground = CompositeOver(
                Assert.IsAssignableFrom<SolidColorBrush>(selectedItem.Background).Color,
                Assert.IsAssignableFrom<SolidColorBrush>(application.Resources["Wcl.Surface"]).Color);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<SolidColorBrush>(selectedItem.Foreground).Color, lightSelectionBackground) >= 4.5d);
            Assert.False(disabledItem.IsEnabled);
            Assert.Same(application.Resources["Wcl.DisabledForeground"], disabledItem.Foreground);

            var popupSurface = Assert.IsAssignableFrom<SolidColorBrush>(popupBorder.Background);
            var itemSelection = Assert.IsAssignableFrom<SolidColorBrush>(selectedItem.Background);
            WclTheme.SetHighContrast(application, true);
            Assert.Equal(Colors.White, popupSurface.Color);
            Assert.Equal(Colors.Black, Assert.IsAssignableFrom<SolidColorBrush>(application.Resources["Wcl.Foreground"]).Color);
            Assert.Same(application.Resources["Wcl.SelectionForeground"], selectedItem.Foreground);
            Assert.Equal(Color.Parse("#FF0000AA"), itemSelection.Color);
            Assert.True(ContrastRatio(
                Assert.IsAssignableFrom<SolidColorBrush>(selectedItem.Foreground).Color, itemSelection.Color) >= 4.5d);

            WclTheme.Apply(application, WclThemeVariant.Dark);
            Assert.Equal(Colors.Black, popupSurface.Color);
            WclTheme.SetHighContrast(application, false);
            Assert.Equal(Color.Parse("#FF2B2B2B"), popupSurface.Color);
        }
        finally
        {
            comboBox.IsDropDownOpen = false;
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
    }

    [Fact]
    public void WclToolTipUsesTransientSurfaceGeometryAndLiveThemeTypography()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetHighContrast(application, false);
        WclTheme.SetTextScale(application, 1.0);
        WclTheme.SetFontFamily(application, null);
        WclTheme.Apply(application, WclThemeVariant.Light);

        var toolTip = new ToolTip { Content = "Primary action details" };
        var window = new Window
        {
            Width = 320,
            Height = 180,
            Content = toolTip
        };

        window.Show();
        toolTip.ApplyTemplate();
        Dispatcher.UIThread.RunJobs();

        try
        {
            Assert.Same(application.Resources["Wcl.Surface"], toolTip.Background);
            Assert.Same(application.Resources["Wcl.Foreground"], toolTip.Foreground);
            Assert.Same(application.Resources["Wcl.Border"], toolTip.BorderBrush);
            Assert.Equal(new Thickness(1), toolTip.BorderThickness);
            Assert.Equal(new Thickness(8, 4), toolTip.Padding);
            Assert.Equal(new CornerRadius(4), toolTip.CornerRadius);
            Assert.Equal(14, toolTip.FontSize);
            Assert.Equal(FontWeight.Normal, toolTip.FontWeight);
            Assert.Equal(16d, Assert.IsType<double>(application.Resources["Wcl.ToolTipElevation"]));
            Assert.Equal(new Thickness(8, 4), Assert.IsType<Thickness>(application.Resources["Wcl.ToolTipPadding"]));

            var tooltipBorders = toolTip.GetVisualDescendants().OfType<Border>().ToArray();
            Assert.NotEmpty(tooltipBorders);
            Assert.All(tooltipBorders, border =>
                Assert.Equal(new BoxShadows(BoxShadow.Parse("0 2 8 0 #40000000")), border.BoxShadow));

            var background = Assert.IsAssignableFrom<SolidColorBrush>(toolTip.Background);
            var foreground = Assert.IsAssignableFrom<SolidColorBrush>(toolTip.Foreground);
            WclTheme.SetHighContrast(application, true);
            Assert.Equal(Colors.White, background.Color);
            Assert.Equal(Colors.Black, foreground.Color);

            WclTheme.Apply(application, WclThemeVariant.Dark);
            Assert.Equal(Colors.Black, background.Color);
            Assert.Equal(Colors.White, foreground.Color);

            WclTheme.SetTextScale(application, 2.0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(28, toolTip.FontSize);
            WclTheme.SetFontFamily(application, FontFamily.Parse("Inter"));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Inter", toolTip.FontFamily.FamilyNames.Single());

            WclTheme.SetTextScale(application, 1.0);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(14, toolTip.FontSize);
        }
        finally
        {
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            WclTheme.SetHighContrast(application, false);
            WclTheme.Apply(application, WclThemeVariant.Light);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclToolTipAttachedPropertyOpensTheStyledNativePopup()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        WclTheme.SetHighContrast(application, false);
        WclTheme.SetTextScale(application, 1.0);
        WclTheme.SetFontFamily(application, null);
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var trigger = new Button { Content = "Run" };
        ToolTip.SetTip(trigger, "WCL popup tooltip");
        var window = new Window { Width = 320, Height = 180, Content = trigger };

        try
        {
            window.Show();
            ToolTip.SetIsOpen(trigger, true);
            Dispatcher.UIThread.RunJobs();

            var toolTip = Assert.Single(window.GetVisualDescendants().OfType<ToolTip>());
            Assert.Equal("WCL popup tooltip", ToolTip.GetTip(trigger));
            Assert.Same(application.Resources["Wcl.Surface"], toolTip.Background);
            Assert.Same(application.Resources["Wcl.Foreground"], toolTip.Foreground);
            Assert.Same(application.Resources["Wcl.Border"], toolTip.BorderBrush);
            Assert.Equal(new Thickness(8, 4), toolTip.Padding);
            Assert.Equal(new CornerRadius(4), toolTip.CornerRadius);
            Assert.Contains(toolTip.GetVisualDescendants().OfType<Border>(), border =>
                border.BoxShadow == new BoxShadows(BoxShadow.Parse("0 2 8 0 #40000000")));
        }
        finally
        {
            ToolTip.SetIsOpen(trigger, false);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
            WclTheme.SetHighContrast(application, false);
            WclTheme.SetTextScale(application, 1.0);
            WclTheme.SetFontFamily(application, null);
            WclTheme.Apply(application, WclThemeVariant.Light);
        }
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

        Assert.True(button.Focus(NavigationMethod.Tab));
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
        checkBoxIndicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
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
        Assert.True(item.Focus(NavigationMethod.Tab));
        Assert.Equal(new Thickness(2), item.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(item.BorderBrush).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedBackground"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(item.Background).Color);
        Assert.True(button.Focus(NavigationMethod.Tab));
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(buttonSurface.BorderBrush).Color);

        WclTheme.Apply(application, WclThemeVariant.Light);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        checkBoxIndicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
        Assert.Equal(styleCount, application.Styles.Count);
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color);
        Assert.Equal(Color.Parse("#FFFFFFFF"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentForeground"]).Color);
        Assert.Equal(Color.Parse("#FF005A9E"), Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentHover"]).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(checkBoxIndicator.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsType<SolidColorBrush>(textBox.SelectionBrush).Color);
        Assert.True(item.Focus(NavigationMethod.Tab));
        Assert.True(button.Focus(NavigationMethod.Tab));
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentFocusRing"]).Color,
            Assert.IsType<SolidColorBrush>(buttonSurface.BorderBrush).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.ListViewItemSelectedBackground"]).Color,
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
        var window = new WclRenderBuilder(applicationResources: WclTheme.RuntimeResources).BuildRuntimeWindow(document);
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var rootPresenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var rootGrid = Assert.IsType<WclRuntimeGrid>(rootPresenter.RuntimeRoot);
        var responsiveGroup = Assert.Single(WclRuntimeVisualStateManager.GetVisualStateGroups(rootGrid).Groups);
        var pageScrollViewer = Assert.Single(rootGrid.VisualChildren.OfType<WclRuntimeScrollViewer>());
        Assert.Equal("Comfortable", responsiveGroup.CurrentState?.Name);
        Assert.Equal(new WclRuntimeThickness(24, 10, 40, 10), pageScrollViewer.Padding);

        var nativeControls = window.GetVisualDescendants().OfType<Control>().ToArray();
        Assert.Contains(nativeControls, control => control is WclButton);
        Assert.Contains(nativeControls, control => control is WclCheckBox);
        Assert.Contains(nativeControls, control => control is WclComboBox);
        Assert.Contains(nativeControls, control => control is WclListView);
        var galleryList = Assert.Single(nativeControls.OfType<WclListView>());
        Assert.Equal(8, galleryList.Items.Count);
        Assert.Equal(1, galleryList.SelectedIndex);
        Assert.False(Assert.IsAssignableFrom<ListBoxItem>(galleryList.Items[3]).IsEnabled);
        Assert.Contains(nativeControls, control => control is WclTextBox);
        var galleryTitle = Assert.Single(nativeControls.OfType<TextBlock>(), text => text.Text == "WCL theme gallery");
        var buttonsHeading = Assert.Single(nativeControls.OfType<TextBlock>(), text => text.Text == "Buttons");
        Assert.Equal(28, galleryTitle.FontSize);
        Assert.Equal(36, galleryTitle.LineHeight);
        Assert.Equal(FontWeight.SemiBold, galleryTitle.FontWeight);
        Assert.Contains("Segoe UI Variable", galleryTitle.FontFamily.ToString(), StringComparison.Ordinal);
        Assert.Equal(18, buttonsHeading.FontSize);
        Assert.Equal(24, buttonsHeading.LineHeight);
        Assert.Equal(FontWeight.SemiBold, buttonsHeading.FontWeight);

        var bodyTypography = WclTypography.TypeRamp["Text"];
        var bodyCopy = Assert.Single(nativeControls.OfType<TextBlock>(),
            text => text.Text?.StartsWith("A single surface", StringComparison.Ordinal) == true);
        Assert.Equal(bodyTypography.FontSize, bodyCopy.FontSize);
        Assert.Equal(bodyTypography.LineHeight, bodyCopy.LineHeight);
        Assert.Equal(FontWeight.Normal, bodyCopy.FontWeight);

        var bodyControls = nativeControls.OfType<TemplatedControl>()
            .Where(control => control is WclButton or WclCheckBox or WclComboBox or WclListView or WclTextBox)
            .ToArray();
        Assert.NotEmpty(bodyControls);
        Assert.All(bodyControls, control =>
        {
            Assert.Equal(bodyTypography.FontSize, control.FontSize);
            Assert.Equal(FontWeight.Normal, control.FontWeight);
        });

        // Runtime TextBlocks without explicit FontSize/LineHeight must keep the
        // application theme style as their value source so live scaling reaches them.
        WclTheme.SetTextScale(Application.Current!, 1.5);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(21, bodyCopy.FontSize);
        Assert.Equal(30, bodyCopy.LineHeight);
        Assert.Equal(28, galleryTitle.FontSize);
        Assert.Equal(36, galleryTitle.LineHeight);
        WclTheme.SetTextScale(Application.Current!, 1.0);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(14, bodyCopy.FontSize);
        Assert.Equal(20, bodyCopy.LineHeight);

        window.Close();
    }

    [Fact]
    public void ThemeGalleryRemainsScrollableAndFlyoutReachableAtNarrowWindowWidth()
    {
        var samplePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "../../../../Wcl.PreviewHost/Samples/ThemeGallery.xaml"));
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        var window = new WclRenderBuilder(applicationResources: WclTheme.RuntimeResources)
            .BuildRuntimeWindow(WclXamlParser.ParseFile(samplePath));
        window.Width = 360;
        window.Height = 420;
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var rootPresenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var rootGrid = Assert.IsType<WclRuntimeGrid>(rootPresenter.RuntimeRoot);
            var responsiveGroup = Assert.Single(WclRuntimeVisualStateManager.GetVisualStateGroups(rootGrid).Groups);
            var scrollViewer = Assert.Single(window.GetVisualDescendants().OfType<WclScrollViewer>());
            Assert.Equal("Compact", responsiveGroup.CurrentState?.Name);
            Assert.Equal(new Thickness(12, 10, 28, 10), scrollViewer.Padding);
            var gallerySectionsPresenter = Assert.IsType<WclRenderPresenter>(scrollViewer.Content);
            var gallerySections = Assert.IsType<Wcl.Runtime.WclStackPanel>(gallerySectionsPresenter.RuntimeRoot);
            Assert.Equal(16d, gallerySections.Spacing);
            var galleryTitleGroup = Assert.IsType<Wcl.Runtime.WclStackPanel>(gallerySections.Children[0]);
            Assert.Equal(4d, galleryTitleGroup.Spacing);
            var typographyGroup = Assert.IsType<Wcl.Runtime.WclStackPanel>(gallerySections.Children[1]);
            Assert.Equal(8d, typographyGroup.Spacing);
            var buttonGroup = Assert.IsType<Wcl.Runtime.WclStackPanel>(gallerySections.Children[2]);
            var inlineButtons = Assert.IsType<Wcl.Runtime.WclStackPanel>(buttonGroup.Children[1]);
            Assert.Equal(10d, inlineButtons.Spacing);
            var card = Assert.Single(window.GetVisualDescendants().OfType<WclCard>());
            var cardContentPresenter = Assert.IsType<WclRenderPresenter>(card.Child);
            var cardContentStack = Assert.IsType<Wcl.Runtime.WclStackPanel>(cardContentPresenter.RuntimeRoot);
            Assert.Equal(6d, cardContentStack.Spacing);
            scrollViewer.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ScrollBarVisibility.Disabled, scrollViewer.HorizontalScrollBarVisibility);
            Assert.Equal(ScrollBarVisibility.Auto, scrollViewer.VerticalScrollBarVisibility);
            Assert.True(scrollViewer.Viewport.Width > 0);
            var narrowViewportWidth = scrollViewer.Viewport.Width;
            Assert.True(scrollViewer.Extent.Height > scrollViewer.Viewport.Height);
            Assert.True(scrollViewer.Extent.Width <= scrollViewer.Viewport.Width + 1,
                $"Gallery content width {scrollViewer.Extent.Width} exceeded viewport {scrollViewer.Viewport.Width}.");

            var primaryAction = Assert.Single(window.GetVisualDescendants().OfType<WclButton>(),
                button => button.Name == "PrimaryAction");
            Assert.Equal(136, primaryAction.Bounds.Width);
            Assert.Equal(32, primaryAction.MinHeight);
            Assert.True(primaryAction.Bounds.Height >= primaryAction.MinHeight);

            var flyoutButton = Assert.Single(window.GetVisualDescendants().OfType<WclButton>(),
                button => button.Name == "FlyoutTrigger");
            Assert.NotNull(flyoutButton.Flyout);
            var nativeFlyout = Assert.IsType<Flyout>(flyoutButton.Flyout);
            Assert.Contains("wcl-flyout-presenter", nativeFlyout.FlyoutPresenterClasses);

            scrollViewer.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            Assert.True(scrollViewer.Offset.Y > 0);
            var buttonOrigin = flyoutButton.TranslatePoint(new Point(0, 0), scrollViewer);
            Assert.NotNull(buttonOrigin);
            Assert.True(buttonOrigin.Value.Y >= 0,
                $"Flyout trigger started above the viewport: y={buttonOrigin.Value.Y}, height={flyoutButton.Bounds.Height}, viewport={scrollViewer.Viewport.Height}, offset={scrollViewer.Offset.Y}.");
            Assert.True(buttonOrigin.Value.Y + flyoutButton.Bounds.Height <= scrollViewer.Viewport.Height + 1,
                $"Flyout trigger ended below the viewport: y={buttonOrigin.Value.Y}, height={flyoutButton.Bounds.Height}, viewport={scrollViewer.Viewport.Height}, offset={scrollViewer.Offset.Y}.");

            window.Width = 720;
            window.Height = 600;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(scrollViewer.Viewport.Width > narrowViewportWidth + 100,
                "The content viewport should follow a wider window instead of retaining a stale fixed width.");
            Assert.True(scrollViewer.Extent.Width <= scrollViewer.Viewport.Width + 1,
                $"The resized gallery overflows horizontally: extent={scrollViewer.Extent.Width}, viewport={scrollViewer.Viewport.Width}.");
            Assert.Equal("Comfortable", responsiveGroup.CurrentState?.Name);
            Assert.Equal(new Thickness(24, 10, 40, 10), scrollViewer.Padding);

            window.Width = 1100;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Spacious", responsiveGroup.CurrentState?.Name);
            Assert.Equal(new Thickness(32, 10, 48, 10), scrollViewer.Padding);

            window.Width = 720;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Comfortable", responsiveGroup.CurrentState?.Name);
            Assert.Equal(new Thickness(24, 10, 40, 10), scrollViewer.Padding);

            window.Width = 500;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Compact", responsiveGroup.CurrentState?.Name);
            Assert.Equal(new Thickness(12, 10, 28, 10), scrollViewer.Padding);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void ThemeGalleryRemainsScrollableAtMaximumTextScale()
    {
        var samplePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "../../../../Wcl.PreviewHost/Samples/ThemeGallery.xaml"));
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Light);
        WclTheme.SetFontFamily(application, null);
        WclTheme.SetTextScale(application, WclTypography.MaximumTextScale);
        var window = new WclRenderBuilder(
                applicationResources: WclTheme.CreateRuntimeResources(WclTypography.MaximumTextScale))
            .BuildRuntimeWindow(WclXamlParser.ParseFile(samplePath));
        window.Width = 360;
        window.Height = 420;
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var galleryTitle = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == "WCL theme gallery");
            var bodyCopy = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.StartsWith("A single surface", StringComparison.Ordinal) == true);
            Assert.Equal(56, galleryTitle.FontSize);
            Assert.Equal(72, galleryTitle.LineHeight);
            Assert.Equal(TextWrapping.Wrap, galleryTitle.TextWrapping);
            Assert.True(galleryTitle.Bounds.Height >= 144,
                $"The gallery title should wrap at 200% instead of clipping: height={galleryTitle.Bounds.Height}.");
            Assert.Equal(28, bodyCopy.FontSize);
            Assert.Equal(40, bodyCopy.LineHeight);

            var scrollViewer = Assert.Single(window.GetVisualDescendants().OfType<WclScrollViewer>());
            scrollViewer.ApplyTemplate();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(ScrollBarVisibility.Disabled, scrollViewer.HorizontalScrollBarVisibility);
            Assert.Equal(ScrollBarVisibility.Auto, scrollViewer.VerticalScrollBarVisibility);
            Assert.True(scrollViewer.Extent.Height > scrollViewer.Viewport.Height,
                "At 200% scale the gallery should remain vertically scrollable.");
            Assert.True(scrollViewer.Extent.Width <= scrollViewer.Viewport.Width + 1,
                $"At 200% scale the gallery overflows horizontally: extent={scrollViewer.Extent.Width}, viewport={scrollViewer.Viewport.Width}.");
        }
        finally
        {
            WclTheme.SetTextScale(application, 1.0);
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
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
        WclTheme.Apply(application, WclThemeVariant.Dark);
        var accent = application.Resources["Wcl.Accent"];
        var styleCount = application.Styles.Count;
        var requestedVariant = application.RequestedThemeVariant;

        Assert.Equal(ThemeVariant.Dark, requestedVariant);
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
        Assert.Equal(32d, button.MinHeight);
        Assert.Equal(80d, button.MinWidth);
        Assert.Equal(
            new[] { "Segoe UI Variable", "Segoe UI", "Source Sans 3", "Open Sans", "Noto Sans", "Inter", "IBM Plex Sans", "sans-serif" },
            button.FontFamily.FamilyNames.ToArray());
        Assert.Equal(14d, button.FontSize);
        Assert.Equal(FontWeight.Normal, button.FontWeight);
        Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
        Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
        Assert.Equal(HorizontalAlignment.Center, presenter.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, presenter.VerticalAlignment);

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
        Assert.Equal(HorizontalAlignment.Center, checkmark.HorizontalAlignment);
        Assert.Equal(VerticalAlignment.Center, checkmark.VerticalAlignment);
        Assert.Equal(12d, checkmark.Width);
        Assert.Equal(12d, checkmark.Height);
        Assert.Equal(Stretch.Uniform, checkmark.Stretch);
        Assert.Equal(new Thickness(0), checkmark.Margin);
        Assert.Equal(new Thickness(8, 0), checkBox.Margin);
        Assert.Equal(default, checkBoxSurface.Margin);
        Assert.Equal(new Thickness(8, 0, 0, 0), checkBox.Padding);
        Assert.Equal(new Thickness(1), checkBoxSurface.BorderThickness);
        Assert.Equal(new CornerRadius(4), checkBoxSurface.CornerRadius);
        Assert.Equal(checkBox.Background, checkBoxSurface.Background);
        Assert.Equal(checkBox.BorderBrush, checkBoxSurface.BorderBrush);
        Assert.True(checkBox.Focus(NavigationMethod.Tab));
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
        var disabledSurface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledSurface"]);
        var disabledForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledForeground"]);
        var disabledIndicatorForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledIndicatorForeground"]);
        Assert.Equal(1d, checkBox.Opacity);
        Assert.Same(disabledSurface, checkBox.Background);
        Assert.Same(disabledForeground, checkBox.Foreground);
        Assert.Same(Brushes.Transparent, checkBox.BorderBrush);
        Assert.Same(disabledForeground, indicator.BorderBrush);

        checkBox.IsChecked = true;
        Assert.Same(disabledForeground, indicator.Background);
        Assert.Same(disabledIndicatorForeground, checkmark.Stroke);
        Assert.True(ContrastRatio(disabledIndicatorForeground.Color, disabledForeground.Color) >= 4.5d);

        checkBox.IsEnabled = true;
        var accentBrush = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]);
        Assert.Same(accentBrush, indicator.Background);
        Assert.Same(Assert.IsType<SolidColorBrush>(application.Resources["Wcl.AccentForeground"]), checkmark.Stroke);

        checkBoxWindow.Close();
    }

    [Fact]
    public void WclComboBoxReceivesWclPaletteAndPreservesSelectionBehavior()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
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
        Assert.Equal(new Thickness(12, 8), comboBox.Padding);
        var selectedValuePresenter = Assert.Single(
            comboBox.GetVisualDescendants().OfType<ContentControl>(),
            control => control.Name == "ContentPresenter");
        Assert.Equal(new Thickness(12, 8), selectedValuePresenter.Padding);
        Assert.Equal(HorizontalAlignment.Left, selectedValuePresenter.HorizontalContentAlignment);
        Assert.Equal(VerticalAlignment.Center, selectedValuePresenter.VerticalContentAlignment);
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
        Assert.Equal(new Thickness(11, 5, 11, 7), selectedItem.Padding);
        Assert.Equal(new Thickness(5, 2), selectedItem.Margin);
        Assert.Equal(new CornerRadius(3), selectedItem.CornerRadius);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Selection"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(selectedItem.Background).Color);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.SelectionForeground"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(selectedItem.Foreground).Color);
        Assert.True(standaloneItem.Focus(NavigationMethod.Pointer));
        Assert.DoesNotContain(":focus-visible", standaloneItem.Classes);
        Assert.Equal(new Thickness(1), standaloneItem.BorderThickness);
        Assert.True(comboBox.Focus(NavigationMethod.Pointer));
        Assert.True(standaloneItem.Focus(NavigationMethod.Tab));
        Assert.Contains(":focus-visible", standaloneItem.Classes);
        Assert.Equal(new Thickness(2), standaloneItem.BorderThickness);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(application.Resources["Wcl.Accent"]).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(standaloneItem.BorderBrush).Color);
        comboBox.SelectedIndex = 0;
        Assert.Equal(0, comboBox.SelectedIndex);

        var disabledSurface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledSurface"]);
        var disabledForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledForeground"]);
        comboBox.IsEnabled = false;
        Assert.Equal(1d, comboBox.Opacity);
        Assert.Same(disabledSurface, comboBox.Background);
        Assert.Same(disabledForeground, comboBox.Foreground);
        selectedItem.IsEnabled = false;
        Assert.Equal(1d, selectedItem.Opacity);
        Assert.Same(disabledSurface, selectedItem.Background);
        Assert.Same(disabledForeground, selectedItem.Foreground);
        window.Close();
        application.Styles.Remove(fluentTheme);
    }

    [Fact]
    public void DisabledFlyoutMenuItemsUseExplicitPaletteWithoutOpacity()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        WclTheme.Apply(application, WclThemeVariant.Dark);
        WclTheme.SetHighContrast(application, true);

        var menuItem = new MenuItem { Header = "Unavailable action", IsEnabled = false };
        menuItem.Classes.Add("wcl-menu-flyout-entry");
        var window = new Window { Width = 260, Height = 100, Content = menuItem };
        window.Show();
        menuItem.ApplyTemplate();

        try
        {
            var disabledSurface = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledSurface"]);
            var disabledForeground = Assert.IsType<SolidColorBrush>(application.Resources["Wcl.DisabledForeground"]);
            Assert.Equal(1d, menuItem.Opacity);
            Assert.Same(disabledSurface, menuItem.Background);
            Assert.Same(disabledForeground, menuItem.Foreground);
            Assert.True(ContrastRatio(disabledForeground.Color, disabledSurface.Color) >= 4.5d);
        }
        finally
        {
            window.Close();
            WclTheme.SetHighContrast(application, false);
            WclTheme.Apply(application, WclThemeVariant.Light);
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void WclTextBoxReceivesWclEditingPaletteWithoutReplacingNativeEditingTemplate()
    {
        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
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
        var placeholderBrush = Assert.IsType<SolidColorBrush>(textBox.PlaceholderForeground);
        Assert.Same(application.Resources["Wcl.PlaceholderForeground"], placeholderBrush);
        Assert.Equal(Color.Parse(WclPalette.For(WclThemeVariant.Dark).PlaceholderForeground), placeholderBrush.Color);
        Assert.Equal(new Thickness(10, 5, 6, 6), textBox.Padding);
        var textScrollViewer = Assert.Single(
            textBox.GetVisualDescendants().OfType<ScrollViewer>(),
            scrollViewer => scrollViewer.Name == "PART_ScrollViewer");
        Assert.Equal(new Thickness(10, 5, 6, 6), textScrollViewer.Padding);
        Assert.Equal(new Thickness(1), textBox.BorderThickness);
        Assert.Equal(new CornerRadius(4), textBox.CornerRadius);
        Assert.Equal(
            Assert.IsType<SolidColorBrush>(textBox.FindResource("Wcl.Accent")).Color,
            Assert.IsType<SolidColorBrush>(textBox.CaretBrush).Color);
        Assert.NotNull(textBox.SelectionBrush);
        Assert.NotNull(textBox.SelectionForegroundBrush);
        WclTheme.Apply(application, WclThemeVariant.Light);
        Assert.Same(placeholderBrush, textBox.PlaceholderForeground);
        Assert.Equal(Color.Parse(WclPalette.For(WclThemeVariant.Light).PlaceholderForeground), placeholderBrush.Color);
        WclTheme.Apply(application, WclThemeVariant.Dark);

        var plainTextBox = new TextBox();
        var plainWindow = new Window { Width = 200, Height = 80, Content = plainTextBox };
        plainWindow.Show();
        Assert.DoesNotContain("wcl-text-box", plainTextBox.Classes);
        plainWindow.Close();

        textBox.Text = "Updated while keeping the native TextBox editing pipeline";
        Assert.StartsWith("Updated", textBox.Text);
        window.Close();
        application.Styles.Remove(fluentTheme);
    }

    private static Color CompositeOver(Color foreground, Color background)
    {
        var alpha = foreground.A / 255d;
        return Color.FromArgb(
            255,
            (byte)Math.Clamp(Math.Round((foreground.R * alpha) + (background.R * (1 - alpha))), 0, 255),
            (byte)Math.Clamp(Math.Round((foreground.G * alpha) + (background.G * (1 - alpha))), 0, 255),
            (byte)Math.Clamp(Math.Round((foreground.B * alpha) + (background.B * (1 - alpha))), 0, 255));
    }

    private static double ContrastRatio(Color first, Color second)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.04045d
                ? value / 12.92d
                : Math.Pow((value + 0.055d) / 1.055d, 2.4d);
        }

        static double Luminance(Color color) =>
            (0.2126d * Linearize(color.R)) +
            (0.7152d * Linearize(color.G)) +
            (0.0722d * Linearize(color.B));

        var firstLuminance = Luminance(first);
        var secondLuminance = Luminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05d) / (darker + 0.05d);
    }

}
