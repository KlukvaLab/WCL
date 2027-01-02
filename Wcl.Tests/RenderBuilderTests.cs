using System.Globalization;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Animation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Render;
using Wcl.Controls;
using Wcl.IR;
using Wcl.Parser;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class RenderBuilderTests
{
    private const string Sample = """
        <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                Title="WCL test" Width="640" Height="360">
            <StackPanel Margin="8">
                <TextBlock Text="Hello from XAML" />
                <Button Content="Click me" Padding="12,6" />
                <TextBox Text="Editable" Width="240" />
            </StackPanel>
        </Window>
        """;

    public RenderBuilderTests(AvaloniaHeadlessFixture fixture)
    {
        _ = fixture;
    }

    private sealed class TemplateAwareButton : global::Wcl.Runtime.WclButton
    {
        public UIElement? AppliedPart { get; private set; }
        public int ApplyCount { get; private set; }

        protected override void OnApplyTemplate()
        {
            ApplyCount++;
            AppliedPart = GetTemplateChild("PART_ContentPresenter");
        }

        public UIElement? GetTemplatePartForTest(string name) => GetTemplateChild(name);
    }


    [Fact]
    public void RuntimeBuilderRejectsMaterializationOffTheAvaloniaUiThread()
    {
        Assert.True(Dispatcher.UIThread.CheckAccess());
        var document = WclXamlParser.Parse(
            """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="x" /></Window>""");
        Exception? buildError = null;
        var worker = new Thread(() =>
        {
            try { _ = new WclRenderBuilder().BuildRuntimeWindow(document); }
            catch (Exception exception) { buildError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(buildError);
        Assert.Contains("Avalonia UI thread", buildError!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderAttachesLayoutTraceAndDetachesItWhenWindowCloses()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <TextBlock Text="Layout trace" />
                </Grid>
            </Window>
            """;
        var sink = new TestRuntimeDiagnosticSink();
        var window = new WclRenderBuilder(
            diagnosticSink: sink,
            layoutDiagnosticMode: WclLayoutDiagnosticMode.Trace)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);

        Assert.True(WclLayoutDiagnostics.IsTraceEnabledFor(presenter.RuntimeRoot));
        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(sink.Diagnostics, diagnostic =>
                diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutMeasureTrace &&
                diagnostic.Operation == "WclRenderPresenter.MeasureOverride");
            Assert.Contains(sink.Diagnostics, diagnostic =>
                diagnostic.Code == WclRuntimeDiagnosticCodes.GridTrackTrace &&
                diagnostic.Operation == "Grid");
            Assert.Contains(sink.Diagnostics, diagnostic =>
                diagnostic.Code == WclRuntimeDiagnosticCodes.LayoutArrangeTrace &&
                diagnostic.Operation == "WclRenderPresenter.ArrangeOverride");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.False(WclLayoutDiagnostics.IsTraceEnabledFor(presenter.RuntimeRoot));
    }

    [Fact]
    public void RuntimeButtonMaterializesFlyoutMenuItems()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Actions">
                        <Button.Flyout>
                            <MenuFlyoutItem Text="Open" KeyboardAcceleratorTextOverride="Ctrl+O" />
                            <MenuFlyoutItem Text="Unavailable" IsEnabled="False" />
                            <MenuFlyoutItem Text="Settings" Icon="⚙" />
                            <ToggleMenuFlyoutItem Text="Show grid" IsChecked="True" />
                            <ToggleMenuFlyoutItem Text="Snap to grid" IsEnabled="False" />
                            <MenuFlyoutSubItem Text="Export" Icon="⇧">
                                <MenuFlyoutItem Text="As PDF" />
                                <MenuFlyoutSubItem Text="Images">
                                    <MenuFlyoutItem Text="PNG" />
                                    <MenuFlyoutItem Text="SVG" />
                                </MenuFlyoutSubItem>
                                <MenuFlyoutSeparator />
                                <ToggleMenuFlyoutItem Text="Include metadata" IsChecked="True" />
                            </MenuFlyoutSubItem>
                            <MenuFlyoutSeparator />
                        </Button.Flyout>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var flyout = Assert.IsType<Flyout>(nativeButton.Flyout);
        var menu = Assert.IsType<StackPanel>(flyout.Content);
        var items = menu.Children.ToArray();

        Assert.Equal(7, items.Length);
        Assert.Equal("Open", Assert.IsAssignableFrom<MenuItem>(items[0]).Header);
        Assert.NotNull(Assert.IsAssignableFrom<MenuItem>(items[0]).InputGesture);
        Assert.True(Assert.IsAssignableFrom<MenuItem>(items[0]).IsEnabled);
        Assert.Equal("Unavailable", Assert.IsAssignableFrom<MenuItem>(items[1]).Header);
        Assert.False(Assert.IsAssignableFrom<MenuItem>(items[1]).IsEnabled);
        var iconItem = Assert.IsAssignableFrom<MenuItem>(items[2]);
        var iconHeader = Assert.IsType<StackPanel>(iconItem.Header);
        Assert.Equal(2, iconHeader.Children.Count);
        Assert.Equal("⚙", Assert.IsType<TextBlock>(iconHeader.Children[0]).Text);
        Assert.Equal("Settings", Assert.IsType<TextBlock>(iconHeader.Children[1]).Text);
        var checkedItem = Assert.IsType<Wcl.Controls.WclToggleMenuFlyoutItem>(items[3]);
        Assert.Equal(MenuItemToggleType.CheckBox, checkedItem.ToggleType);
        Assert.True(checkedItem.IsChecked);
        var uncheckedItem = Assert.IsType<Wcl.Controls.WclToggleMenuFlyoutItem>(items[4]);
        Assert.False(uncheckedItem.IsChecked);
        Assert.False(uncheckedItem.IsEnabled);
        var exportItem = Assert.IsType<Wcl.Controls.WclMenuFlyoutSubItem>(items[5]);
        var exportHeader = Assert.IsType<StackPanel>(exportItem.Header);
        Assert.Equal("⇧", Assert.IsType<TextBlock>(exportHeader.Children[0]).Text);
        Assert.Equal("Export", Assert.IsType<TextBlock>(exportHeader.Children[1]).Text);
        Assert.Equal(4, exportItem.Items.Count);
        Assert.Equal("As PDF", Assert.IsAssignableFrom<MenuItem>(exportItem.Items[0]).Header);
        var imagesItem = Assert.IsType<Wcl.Controls.WclMenuFlyoutSubItem>(exportItem.Items[1]);
        Assert.Equal(2, imagesItem.Items.Count);
        Assert.Equal("PNG", Assert.IsAssignableFrom<MenuItem>(imagesItem.Items[0]).Header);
        Assert.Equal("SVG", Assert.IsAssignableFrom<MenuItem>(imagesItem.Items[1]).Header);
        Assert.IsType<Wcl.Controls.WclMenuFlyoutSeparator>(exportItem.Items[2]);
        var metadataItem = Assert.IsType<Wcl.Controls.WclToggleMenuFlyoutItem>(exportItem.Items[3]);
        Assert.True(metadataItem.IsChecked);
        Assert.IsType<Wcl.Controls.WclMenuFlyoutSeparator>(items[6]);
    }

    [Fact]
    public void LegacyBuilderCreatesCardAsANativeWclCard()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Card Name="SummaryCard" Padding="18,10">
                    <TextBlock Text="Summary" />
                </Card>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var card = Assert.IsType<global::Wcl.Controls.WclCard>(window.Content);

        Assert.Equal("SummaryCard", card.Name);
        Assert.Contains("wcl-card", card.Classes);
        Assert.Equal(new Thickness(18, 10), card.Padding);
        Assert.IsType<TextBlock>(card.Child);
    }

    [Fact]
    public void RuntimeFlyoutPopupSupportsTogglePointerInputKeyboardFocusAndEscapeDismissal()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Actions">
                        <Button.Flyout>
                            <MenuFlyoutItem Text="Create" />
                            <ToggleMenuFlyoutItem Text="Show guides" IsChecked="True" />
                            <RadioMenuFlyoutItem Text="Grid view" GroupName="view" IsChecked="True" />
                            <MenuFlyoutItem Text="Unavailable" IsEnabled="False" />
                            <RadioMenuFlyoutItem Text="List view" GroupName="view" />
                        </Button.Flyout>
                    </Button>
                </Grid>
            </Window>
            """;

        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        global::Wcl.Theme.WclTheme.Apply(application, global::Wcl.Theme.WclThemeVariant.Light);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<global::Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<global::Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var flyout = Assert.IsType<Flyout>(nativeButton.Flyout);
        var menu = Assert.IsType<StackPanel>(flyout.Content);
        var createItem = Assert.IsType<global::Wcl.Controls.WclMenuFlyoutItem>(menu.Children[0]);
        var toggleItem = Assert.IsType<global::Wcl.Controls.WclToggleMenuFlyoutItem>(menu.Children[1]);
        var gridItem = Assert.IsType<global::Wcl.Controls.WclRadioMenuFlyoutItem>(menu.Children[2]);
        var disabledItem = Assert.IsType<global::Wcl.Controls.WclMenuFlyoutItem>(menu.Children[3]);
        var listItem = Assert.IsType<global::Wcl.Controls.WclRadioMenuFlyoutItem>(menu.Children[4]);
        var createClickCount = 0;
        var toggleClickCount = 0;
        createItem.Click += (_, _) => createClickCount++;
        toggleItem.Click += (_, _) => toggleClickCount++;

        window.Show();
        try
        {
            window.UpdateLayout();
            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);

            var popupRoot = TopLevel.GetTopLevel(toggleItem);
            Assert.NotNull(popupRoot);
            // Avalonia Headless hosts Popup content in the owner TopLevel rather than
            // creating a separate native popup surface as the desktop backends do.
            Assert.Same(window, popupRoot);
            var flyoutPresenter = Assert.Single(
                popupRoot!.GetVisualDescendants().OfType<FlyoutPresenter>());
            Assert.Contains("wcl-flyout-presenter", flyoutPresenter.Classes);
            Assert.Equal(new Thickness(4), flyoutPresenter.Padding);
            Assert.Equal(new Thickness(1), flyoutPresenter.BorderThickness);

            Assert.True(toggleItem.IsChecked);
            Assert.Equal(new Thickness(1), toggleItem.BorderThickness);
            Assert.Equal(0, createClickCount);
            Assert.Equal(0, toggleClickCount);

            var createCenter = createItem.TranslatePoint(
                new Point(createItem.Bounds.Width / 2, createItem.Bounds.Height / 2),
                popupRoot);
            Assert.NotNull(createCenter);
            createItem.StaysOpenOnClick = true;
            popupRoot.MouseMove(createCenter!.Value);
            popupRoot.MouseDown(createCenter.Value, MouseButton.Left, RawInputModifiers.None);
            popupRoot.MouseUp(createCenter.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, createClickCount);
            Assert.True(flyout.IsOpen);

            createItem.StaysOpenOnClick = false;
            popupRoot.MouseDown(createCenter.Value, MouseButton.Left, RawInputModifiers.None);
            popupRoot.MouseUp(createCenter.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, createClickCount);
            Assert.False(flyout.IsOpen);

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);

            var center = toggleItem.TranslatePoint(
                new Point(toggleItem.Bounds.Width / 2, toggleItem.Bounds.Height / 2),
                popupRoot);
            Assert.NotNull(center);
            popupRoot.MouseMove(center!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggleItem.IsPointerOver, $"Pointer did not reach toggle item at {center.Value}; item bounds are {toggleItem.Bounds}.");
            popupRoot.MouseDown(center.Value, MouseButton.Left, RawInputModifiers.None);
            popupRoot.MouseUp(center.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, toggleClickCount);
            Assert.False(toggleItem.IsChecked);
            Assert.False(flyout.IsOpen);

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            Assert.True(createItem.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggleItem.IsFocused, "ArrowDown did not advance from the first Flyout item to the next item.");
            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(gridItem.IsFocused, "The second ArrowDown did not advance to the next Flyout item.");
            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(listItem.IsFocused, "ArrowDown did not skip the disabled entry.");
            Assert.False(disabledItem.IsFocused);
            popupRoot.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(gridItem.IsFocused, "ArrowUp did not return across the disabled entry.");
            popupRoot.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(toggleItem.IsFocused, "ArrowUp did not return to the previous Flyout item.");
            Assert.Contains("wcl-keyboard-focus", toggleItem.Classes);
            Assert.Equal(new Thickness(2), toggleItem.BorderThickness);

            popupRoot.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(createItem.IsFocused, "Home did not focus the first Flyout item.");
            popupRoot.KeyPress(Key.End, RawInputModifiers.None, PhysicalKey.End, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(listItem.IsFocused, "End did not focus the last Flyout item.");
            popupRoot.KeyPress(Key.Up, RawInputModifiers.None, PhysicalKey.ArrowUp, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(gridItem.IsFocused, "ArrowUp after End did not move to the previous item.");

            popupRoot.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(listItem.IsFocused, "Tab did not advance from the focused Flyout item.");
            Assert.Contains(":focus-visible", listItem.Classes);

            popupRoot.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(gridItem.IsFocused, "Shift+Tab did not return to the previous Flyout item.");

            var radioCenter = listItem.TranslatePoint(
                new Point(listItem.Bounds.Width / 2, listItem.Bounds.Height / 2),
                popupRoot);
            Assert.NotNull(radioCenter);
            popupRoot.MouseMove(radioCenter!.Value);
            popupRoot.MouseDown(radioCenter.Value, MouseButton.Left, RawInputModifiers.None);
            popupRoot.MouseUp(radioCenter.Value, MouseButton.Left, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(listItem.IsChecked);
            Assert.False(gridItem.IsChecked);
            Assert.DoesNotContain("wcl-keyboard-focus", toggleItem.Classes);
            Assert.False(flyout.IsOpen);

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            popupRoot.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(flyout.IsOpen);
        }
        finally
        {
            flyout.Hide();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void RuntimeFlyoutNestedSubmenusOpenAndNestedActionsDismissTheRootFlyout()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Actions">
                        <Button.Flyout>
                            <MenuFlyoutSubItem Text="More">
                                <MenuFlyoutItem Text="Nested action" />
                                <ToggleMenuFlyoutItem Text="Nested toggle" IsChecked="True" />
                                <MenuFlyoutSubItem Text="Nested group">
                                    <RadioMenuFlyoutItem Text="Alpha" GroupName="nested" IsChecked="True" />
                                    <RadioMenuFlyoutItem Text="Beta" GroupName="nested" />
                                </MenuFlyoutSubItem>
                            </MenuFlyoutSubItem>
                        </Button.Flyout>
                    </Button>
                </Grid>
            </Window>
            """;

        var application = Application.Current!;
        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        application.Styles.Add(fluentTheme);
        global::Wcl.Theme.WclTheme.Apply(application, global::Wcl.Theme.WclThemeVariant.Light);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<global::Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<global::Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var flyout = Assert.IsType<Flyout>(nativeButton.Flyout);
        var rootMenu = Assert.IsType<StackPanel>(flyout.Content);
        var more = Assert.IsType<global::Wcl.Controls.WclMenuFlyoutSubItem>(Assert.Single(rootMenu.Children));
        var nestedAction = Assert.IsType<global::Wcl.Controls.WclMenuFlyoutItem>(more.Items[0]);
        var nestedToggle = Assert.IsType<global::Wcl.Controls.WclToggleMenuFlyoutItem>(more.Items[1]);
        var nestedGroup = Assert.IsType<global::Wcl.Controls.WclMenuFlyoutSubItem>(more.Items[2]);
        var alpha = Assert.IsType<global::Wcl.Controls.WclRadioMenuFlyoutItem>(nestedGroup.Items[0]);
        var beta = Assert.IsType<global::Wcl.Controls.WclRadioMenuFlyoutItem>(nestedGroup.Items[1]);
        var nestedActionClicks = 0;
        nestedAction.Click += (_, _) => nestedActionClicks++;

        window.Show();
        try
        {
            window.UpdateLayout();
            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            var popupRoot = TopLevel.GetTopLevel(more);
            Assert.NotNull(popupRoot);

            Assert.True(more.Focus(NavigationMethod.Tab));
            popupRoot.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(more.IsSubMenuOpen);
            Assert.True(nestedAction.IsFocused, "ArrowRight did not open the submenu and focus its first item.");

            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(nestedToggle.IsFocused);
            Assert.Contains("wcl-keyboard-focus", nestedToggle.Classes);
            Assert.Equal(new Thickness(2), nestedToggle.BorderThickness);

            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(nestedGroup.IsFocused);
            popupRoot.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(nestedGroup.IsSubMenuOpen);
            Assert.True(alpha.IsFocused, "The second ArrowRight did not open the nested submenu.");

            popupRoot.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            Dispatcher.UIThread.RunJobs();
            Assert.True(beta.IsFocused);
            popupRoot.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(nestedGroup.IsSubMenuOpen);
            Assert.True(nestedGroup.IsFocused, $"Escape did not return focus to the submenu owner; focused element is {window.FocusManager.GetFocusedElement()?.GetType().Name}, nestedGroup={nestedGroup.IsFocused}, more={more.IsFocused}, beta={beta.IsFocused}.");
            Assert.True(more.IsSubMenuOpen);
            Assert.True(flyout.IsOpen);

            popupRoot.KeyPress(Key.Left, RawInputModifiers.None, PhysicalKey.ArrowLeft, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(more.IsSubMenuOpen);
            Assert.True(more.IsFocused, "ArrowLeft did not return focus to the parent submenu item.");
            Assert.True(flyout.IsOpen);

            popupRoot.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Dispatcher.UIThread.RunJobs();
            Assert.False(flyout.IsOpen, "Escape on the root submenu item did not dismiss the Flyout.");

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            more.Open();
            Dispatcher.UIThread.RunJobs();
            Assert.True(more.IsSubMenuOpen);
            Assert.True(flyout.IsOpen);
            var morePopup = Assert.Single(more.GetVisualDescendants().OfType<Popup>());
            var moreSurface = Assert.IsType<Border>(morePopup.Child);
            Assert.Contains("wcl-menu-submenu-presenter", moreSurface.Classes);
            Assert.Same(application.Resources["Wcl.Surface"], moreSurface.Background);
            Assert.Same(application.Resources["Wcl.Accent"], moreSurface.BorderBrush);
            Assert.Equal(new Thickness(1), moreSurface.BorderThickness);
            Assert.Equal(new CornerRadius(8), moreSurface.CornerRadius);
            Assert.Equal(application.Resources["Wcl.OverlayShadow"], moreSurface.BoxShadow);

            nestedGroup.Open();
            Dispatcher.UIThread.RunJobs();
            Assert.True(nestedGroup.IsSubMenuOpen);
            Assert.True(more.IsSubMenuOpen);
            Assert.True(flyout.IsOpen);
            var nestedPopup = Assert.Single(nestedGroup.GetVisualDescendants().OfType<Popup>());
            var nestedSurface = Assert.IsType<Border>(nestedPopup.Child);
            Assert.Contains("wcl-menu-submenu-presenter", nestedSurface.Classes);
            Assert.Same(application.Resources["Wcl.Surface"], nestedSurface.Background);
            Assert.Same(application.Resources["Wcl.Accent"], nestedSurface.BorderBrush);
            Assert.Equal(new Thickness(1), nestedSurface.BorderThickness);
            Assert.Equal(new CornerRadius(8), nestedSurface.CornerRadius);
            Assert.Equal(application.Resources["Wcl.OverlayShadow"], nestedSurface.BoxShadow);

            beta.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.True(beta.IsChecked);
            Assert.False(alpha.IsChecked);
            Assert.False(flyout.IsOpen);

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            more.Open();
            Dispatcher.UIThread.RunJobs();
            nestedAction.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, nestedActionClicks);
            Assert.False(flyout.IsOpen);

            flyout.ShowAt(nativeButton);
            Dispatcher.UIThread.RunJobs();
            Assert.True(flyout.IsOpen);
            more.Open();
            Dispatcher.UIThread.RunJobs();
            Assert.True(nestedToggle.IsChecked);
            nestedToggle.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(nestedToggle.IsChecked);
            Assert.False(flyout.IsOpen);
        }
        finally
        {
            flyout.Hide();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            application.Styles.Remove(fluentTheme);
        }
    }

    [Fact]
    public void RuntimeWindowDispatchesKeyboardAcceleratorToMenuItem()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Actions">
                        <Button.Flyout>
                            <MenuFlyoutItem Text="Open">
                                <MenuFlyoutItem.KeyboardAccelerators>
                                    <KeyboardAccelerator Key="O" Modifiers="Control" />
                                </MenuFlyoutItem.KeyboardAccelerators>
                            </MenuFlyoutItem>
                            <MenuFlyoutItem Text="Disabled" IsEnabled="False">
                                <MenuFlyoutItem.KeyboardAccelerators>
                                    <KeyboardAccelerator Key="X" Modifiers="Control" />
                                </MenuFlyoutItem.KeyboardAccelerators>
                            </MenuFlyoutItem>
                            <MenuFlyoutSubItem Text="More">
                                <MenuFlyoutItem Text="Save">
                                    <MenuFlyoutItem.KeyboardAccelerators>
                                        <KeyboardAccelerator Key="S" Modifiers="Control, Shift" />
                                    </MenuFlyoutItem.KeyboardAccelerators>
                                </MenuFlyoutItem>
                            </MenuFlyoutSubItem>
                        </Button.Flyout>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var menu = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(nativeButton.Flyout).Content);
        var open = Assert.IsAssignableFrom<MenuItem>(menu.Children[0]);
        var disabled = Assert.IsAssignableFrom<MenuItem>(menu.Children[1]);
        Assert.False(disabled.IsEnabled);
        var submenu = Assert.IsType<Wcl.Controls.WclMenuFlyoutSubItem>(menu.Children[2]);
        Assert.NotNull(open.InputGesture);
        var save = Assert.IsAssignableFrom<MenuItem>(Assert.Single(submenu.Items));
        var openClicks = 0;
        var saveClicks = 0;
        open.Click += (_, _) => openClicks++;
        save.Click += (_, _) => saveClicks++;

        var openArgs = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.O,
            KeyModifiers = KeyModifiers.Control
        };
        window.RaiseEvent(openArgs);
        Assert.True(openArgs.Handled);
        Assert.Equal(1, openClicks);
        Assert.Equal(0, saveClicks);

        var disabledArgs = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.X,
            KeyModifiers = KeyModifiers.Control
        };
        window.RaiseEvent(disabledArgs);
        Assert.False(disabledArgs.Handled);

        var saveArgs = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.S,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift
        };
        window.RaiseEvent(saveArgs);
        Assert.True(saveArgs.Handled);
        Assert.Equal(1, saveClicks);

        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Dispatcher.UIThread.RunJobs();

        var afterCloseArgs = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.O,
            KeyModifiers = KeyModifiers.Control
        };
        window.RaiseEvent(afterCloseArgs);
        Assert.False(afterCloseArgs.Handled);
    }

    [Fact]
    public void RuntimeWindowRejectsDuplicateKeyboardAccelerators()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Actions">
                    <Button.Flyout>
                        <MenuFlyoutItem Text="First">
                            <MenuFlyoutItem.KeyboardAccelerators>
                                <KeyboardAccelerator Key="O" Modifiers="Control" />
                            </MenuFlyoutItem.KeyboardAccelerators>
                        </MenuFlyoutItem>
                        <MenuFlyoutItem Text="Second">
                            <MenuFlyoutItem.KeyboardAccelerators>
                                <KeyboardAccelerator Key="O" Modifiers="Control" />
                            </MenuFlyoutItem.KeyboardAccelerators>
                        </MenuFlyoutItem>
                    </Button.Flyout>
                </Button>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("assigned to more than one menu item", exception.Message);
    }

    [Fact]
    public void RuntimeButtonMaterializesRadioMenuFlyoutItemsWithGroups()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="View">
                        <Button.Flyout>
                            <RadioMenuFlyoutItem Text="List" GroupName="view" IsChecked="True" />
                            <RadioMenuFlyoutItem Text="Details" GroupName="view" />
                            <RadioMenuFlyoutItem Text="Compact" GroupName="density" IsChecked="True" />
                        </Button.Flyout>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var menu = Assert.IsType<StackPanel>(Assert.IsType<Flyout>(nativeButton.Flyout).Content);
        var list = Assert.IsType<Wcl.Controls.WclRadioMenuFlyoutItem>(menu.Children[0]);
        var details = Assert.IsType<Wcl.Controls.WclRadioMenuFlyoutItem>(menu.Children[1]);
        var compact = Assert.IsType<Wcl.Controls.WclRadioMenuFlyoutItem>(menu.Children[2]);

        Assert.Equal(MenuItemToggleType.Radio, list.ToggleType);
        Assert.Equal("view", list.GroupName);
        Assert.True(list.IsChecked);
        Assert.Equal("view", details.GroupName);
        Assert.False(details.IsChecked);
        Assert.Equal("density", compact.GroupName);
        Assert.True(compact.IsChecked);

        details.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.True(details.IsChecked);
        Assert.False(list.IsChecked);
        Assert.True(compact.IsChecked);
    }

    [Fact]
    public void RuntimeBuilderMaterializesVisualStatesAndAppliesTypedSetters()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface">
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="CommonStates">
                                            <VisualStateGroup.Transitions>
                                                <VisualTransition GeneratedDuration="0:0:0.2" />
                                            </VisualStateGroup.Transitions>
                                            <VisualState x:Name="Normal">
                                                <VisualState.Setters>
                                                    <Setter Target="Label.Text" Value="Ready" />
                                                    <Setter Target="Surface.Opacity" Value="1" />
                                                    <Setter Target="Surface.Width" Value="180" />
                                                    <Setter Target="Surface.Margin" Value="4" />
                                                    <Setter Target="Surface.Padding" Value="8" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="PointerOver">
                                                <VisualState.Setters>
                                                    <Setter Target="Label.Text" Value="Hovered" />
                                                    <Setter Target="Surface.Opacity" Value="0.6" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                        <VisualStateGroup x:Name="SizeStates">
                                            <VisualStateGroup.Transitions>
                                                <VisualTransition GeneratedDuration="0:0:0.4" />
                                            </VisualStateGroup.Transitions>
                                            <VisualState x:Name="SizeCompact">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.Width" Value="90" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="SizeExpanded">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.Width" Value="180" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                    <TextBlock x:Name="Label" Text="Default" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<WclControl>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var label = Assert.IsAssignableFrom<WclTextBlock>(button.FindTemplateName("Label"));
        var surface = Assert.IsAssignableFrom<WclBorder>(button.PresentedContent);

        Assert.True(WclVisualStateManager.GoToState(button, "Normal"));
        Assert.Equal("Ready", label.Text);
        Assert.Equal(1d, surface.Opacity);

        var nativeSurface = Assert.IsAssignableFrom<Control>(
            surface.GetType().GetProperty("NativeControl")!.GetValue(surface));
        Assert.Equal(180d, nativeSurface.Width);
        Assert.Equal(default, nativeSurface.Margin);
        Assert.Equal(new Thickness(8), Assert.IsType<Border>(nativeSurface).Padding);

        Assert.True(WclVisualStateManager.GoToState(button, "PointerOver"));
        Assert.Equal("Hovered", label.Text);
        Assert.Equal(0.6d, surface.Opacity);
        var animatedProperties = nativeSurface.Transitions!
            .OfType<TransitionBase>()
            .Select(transition => transition.Property!.Name)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("Opacity", animatedProperties);
        Assert.Contains("Width", animatedProperties);
        Assert.Contains("Margin", animatedProperties);
        Assert.Contains("Padding", animatedProperties);

        var widthTransition = nativeSurface.Transitions!.OfType<TransitionBase>()
            .Single(transition => transition.Property == Layoutable.WidthProperty);
        Assert.True(WclVisualStateManager.GoToState(button, "SizeStates", "SizeCompact"));
        Assert.Equal(TimeSpan.FromMilliseconds(400), widthTransition.Duration);
        Assert.Equal(90d, nativeSurface.Width);
        Assert.True(WclVisualStateManager.GoToState(button, "SizeStates", "SizeExpanded"));
        Assert.Equal(TimeSpan.FromMilliseconds(400), widthTransition.Duration);
        Assert.Equal(180d, nativeSurface.Width);
    }

    [Fact]
    public void GridDefinitionMinimumsRejectInfinityWhileMaximumsAllowPositiveInfinity()
    {
        const string invalidMinimum = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition MinHeight="Infinity" />
                    </Grid.RowDefinitions>
                </Grid>
            </Window>
            """;
        var minException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidMinimum)));
        Assert.Contains("Invalid Grid definition constraint", minException.Message, StringComparison.Ordinal);
        Assert.True(minException.Location.Line > 0);

        const string validMaximum = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition MaxHeight="Infinity" />
                    </Grid.RowDefinitions>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(validMaximum));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        Assert.True(double.IsPositiveInfinity(Assert.Single(grid.RowDefinitions).MaxHeight));
    }

    [Fact]
    public void RuntimeWindowAppliesMinimumWidthAndHeightConstraints()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="800" Height="600" MinWidth="480" MinHeight="320">
                <Grid />
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));

        Assert.Equal(800d, window.Width);
        Assert.Equal(600d, window.Height);
        Assert.Equal(480d, window.MinWidth);
        Assert.Equal(320d, window.MinHeight);
    }

    [Fact]
    public void RuntimeTextBoxProxyPreservesTheWinUiDefaultPadding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBox Text="Edit text" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(Assert.Single(root.VisualChildren));
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(
            runtimeTextBox.GetType().GetProperty("NativeControl")!.GetValue(runtimeTextBox));

        Assert.Equal(new WclThickness(10, 5, 6, 6), runtimeTextBox.Padding);
        Assert.Equal(new Thickness(10, 5, 6, 6), nativeTextBox.Padding);

        const string styledXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Window.Resources>
                    <Style TargetType="TextBox">
                        <Setter Property="Padding" Value="3,4,5,6" />
                    </Style>
                </Window.Resources>
                <StackPanel><TextBox Text="Styled" /></StackPanel>
            </Window>
            """;
        var styledWindow = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(styledXaml));
        var styledPresenter = Assert.IsType<WclRenderPresenter>(styledWindow.Content);
        var styledRoot = Assert.IsType<WclStackPanel>(styledPresenter.RuntimeRoot);
        var styledRuntimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(Assert.Single(styledRoot.VisualChildren));
        var styledNativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(
            styledRuntimeTextBox.GetType().GetProperty("NativeControl")!.GetValue(styledRuntimeTextBox));
        Assert.Equal(new WclThickness(3, 4, 5, 6), styledRuntimeTextBox.Padding);
        Assert.Equal(new Thickness(3, 4, 5, 6), styledNativeTextBox.Padding);
    }

    [Fact]
    public void RuntimeTextBoxAppliesTextWrappingToNativeEditor()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="320" Height="180">
                <Grid>
                    <TextBox Width="220" Height="96" AcceptsReturn="True" TextWrapping="Wrap" Text="A long editable line that should wrap inside the text box instead of extending horizontally." />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(runtimeTextBox.GetType().GetProperty("NativeControl")!.GetValue(runtimeTextBox));

        Assert.Equal(WclTextWrapping.Wrap, runtimeTextBox.TextWrapping);
        Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, nativeTextBox.TextWrapping);
        Assert.True(runtimeTextBox.AcceptsReturn);
        Assert.True(nativeTextBox.AcceptsReturn);
        Assert.Equal(runtimeTextBox.Text, nativeTextBox.Text);
    }

    [Fact]
    public void RuntimeTextBlockWrapsWithinTheAvailableWindowWidthWhenRequested()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="320" Height="240">
                <Grid>
                    <TextBlock TextWrapping="Wrap" Text="A long line of text that should wrap when the available window width becomes smaller." />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeText = Assert.IsType<TextBlock>(runtimeText.GetType().GetProperty("NativeControl")!.GetValue(runtimeText));

        Assert.Equal(WclTextWrapping.Wrap, runtimeText.TextWrapping);
        Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, nativeText.TextWrapping);

        presenter.Measure(new Size(120, 240));
        var narrowHeight = runtimeText.DesiredSize.Height;
        presenter.Arrange(new Rect(0, 0, 120, 240));

        presenter.Measure(new Size(300, 240));
        var wideHeight = runtimeText.DesiredSize.Height;
        presenter.Arrange(new Rect(0, 0, 300, 240));

        Assert.True(narrowHeight > wideHeight,
            $"Expected wrapped text to need more height at 120px than at 300px; got {narrowHeight} and {wideHeight}.");
    }

    [Fact]
    public void RuntimeRootAdaptiveTriggersFollowWindowClientSize()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Width="500" Height="400">
                <Grid>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="WindowWidthStates">
                            <VisualState x:Name="Compact">
                                <VisualState.StateTriggers>
                                    <AdaptiveTrigger MinWindowWidth="0" />
                                </VisualState.StateTriggers>
                                <VisualState.Setters>
                                    <Setter Target="Content.Margin" Value="12" />
                                </VisualState.Setters>
                            </VisualState>
                            <VisualState x:Name="Expanded">
                                <VisualState.StateTriggers>
                                    <AdaptiveTrigger MinWindowWidth="641" />
                                </VisualState.StateTriggers>
                                <VisualState.Setters>
                                    <Setter Target="Content.Margin" Value="24" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                    <Border x:Name="Content"><TextBlock Text="Adaptive page content" /></Border>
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
            var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var content = Assert.IsAssignableFrom<WclBorder>(Assert.Single(grid.VisualChildren));
            var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(grid).Groups);
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(12), content.Margin);

            window.Width = 640;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(640, window.ClientSize.Width);
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(12), content.Margin);

            window.Width = 641;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(641, window.ClientSize.Width);
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(24), content.Margin);

            window.Width = 900;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(24), content.Margin);

            window.Width = 500;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(12), content.Margin);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void NestedContainerAdaptiveTriggersFollowTheirOwnArrangedSizeAndDetachOnClose()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Width="800" Height="400">
                <Grid>
                    <Border x:Name="Host" Width="300" HorizontalAlignment="Left">
                        <Grid x:Name="Card">
                            <VisualStateManager.VisualStateGroups>
                                <VisualStateGroup x:Name="CardWidthStates">
                                    <VisualState x:Name="Compact">
                                        <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                        <VisualState.Setters>
                                            <Setter Target="CardContent.Margin" Value="4" />
                                        </VisualState.Setters>
                                    </VisualState>
                                    <VisualState x:Name="Expanded">
                                        <VisualState.StateTriggers><AdaptiveTrigger MinWidth="250" MinHeight="100" /></VisualState.StateTriggers>
                                        <VisualState.Setters>
                                            <Setter Target="CardContent.Margin" Value="16" />
                                        </VisualState.Setters>
                                    </VisualState>
                                </VisualStateGroup>
                            </VisualStateManager.VisualStateGroups>
                            <Border x:Name="CardContent" Margin="1" />
                        </Grid>
                    </Border>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        WclGrid card;
        WclBorder host;
        WclBorder cardContent;
        WclVisualStateGroup group;

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var page = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            host = Assert.IsAssignableFrom<WclBorder>(Assert.Single(page.VisualChildren));
            card = Assert.IsType<WclGrid>(host.PresentedContent);
            cardContent = Assert.IsAssignableFrom<WclBorder>(Assert.Single(card.VisualChildren));
            group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(card).Groups);

            Assert.Equal(300, card.ArrangedRect.Width);
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(16), cardContent.Margin);

            // The Window remains wide; only the nested host's width changes.
            host.Width = 220;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(220, card.ArrangedRect.Width);
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(4), cardContent.Margin);

            window.Width = 500;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(4), cardContent.Margin);

            host.Width = 360;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(360, card.ArrangedRect.Width);
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(16), cardContent.Margin);

            window.Width = 400;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(new WclThickness(16), cardContent.Margin);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        // Closing the Window disposes the nested scope subscription with the Runtime tree.
        card.Measure(new WclSize(120, 100));
        card.Arrange(new WclRect(0, 0, 120, 100));
        Assert.Equal("Expanded", group.CurrentState?.Name);
        Assert.Equal(new WclThickness(16), cardContent.Margin);
    }

    [Fact]
    public void ContainerAdaptiveTriggersUseParentSlotWhenRootSetterChangesItsOwnWidth()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Width="500" Height="260">
                <Grid>
                    <Grid x:Name="Host" Width="300" Height="160">
                        <Grid x:Name="AdaptiveRoot">
                            <VisualStateManager.VisualStateGroups>
                                <VisualStateGroup x:Name="Responsive">
                                    <VisualState x:Name="Compact">
                                        <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                    </VisualState>
                                    <VisualState x:Name="Expanded">
                                        <VisualState.StateTriggers><AdaptiveTrigger MinWidth="250" /></VisualState.StateTriggers>
                                        <VisualState.Setters>
                                            <Setter Target="AdaptiveRoot.Width" Value="200" />
                                        </VisualState.Setters>
                                    </VisualState>
                                </VisualStateGroup>
                            </VisualStateManager.VisualStateGroups>
                        </Grid>
                    </Grid>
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
            var page = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var host = Assert.IsType<WclGrid>(Assert.Single(page.VisualChildren));
            var root = Assert.IsType<WclGrid>(Assert.Single(host.VisualChildren));
            var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(root).Groups);

            Assert.Equal(300, root.LayoutSlot.Width);
            Assert.Equal(200, root.ArrangedRect.Width);
            Assert.Equal("Expanded", group.CurrentState?.Name);

            // The host gives the root less space. Its explicit Width setter is removed
            // when the slot crosses the breakpoint, without oscillating back to Expanded.
            host.Width = 220;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(220, root.LayoutSlot.Width);
            Assert.Equal(220, root.ArrangedRect.Width);
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.True(double.IsNaN(root.Width));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeAdaptiveVisualStatesReflowGridTracksAndAttachedPlacement()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Width="500" Height="400">
                <Grid x:Name="PageGrid">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="42" MinHeight="20" />
                        <RowDefinition Height="*" />
                    </Grid.RowDefinitions>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="3*" MinWidth="120" />
                        <ColumnDefinition Width="2*" MinWidth="80" />
                    </Grid.ColumnDefinitions>
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="WindowWidthStates">
                            <VisualState x:Name="Compact">
                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="0" /></VisualState.StateTriggers>
                                <VisualState.Setters>
                                    <Setter Target="PageGrid.RowDefinitions" Value="Auto,Auto" />
                                    <Setter Target="PageGrid.ColumnDefinitions" Value="*,*" />
                                    <Setter Target="First.Grid.Row" Value="0" />
                                    <Setter Target="First.Grid.Column" Value="0" />
                                    <Setter Target="First.Grid.ColumnSpan" Value="2" />
                                    <Setter Target="Second.Grid.Row" Value="1" />
                                    <Setter Target="Second.Grid.Column" Value="0" />
                                </VisualState.Setters>
                            </VisualState>
                            <VisualState x:Name="Expanded">
                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="641" /></VisualState.StateTriggers>
                                <VisualState.Setters>
                                    <Setter Target="PageGrid.RowDefinitions" Value="Auto" />
                                    <Setter Target="PageGrid.ColumnDefinitions" Value="*,*" />
                                    <Setter Target="First.Grid.Row" Value="0" />
                                    <Setter Target="First.Grid.Column" Value="0" />
                                    <Setter Target="First.Grid.ColumnSpan" Value="1" />
                                    <Setter Target="Second.Grid.Row" Value="0" />
                                    <Setter Target="Second.Grid.Column" Value="1" />
                                </VisualState.Setters>
                            </VisualState>
                            <VisualState x:Name="Original" />
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                    <Border x:Name="First" Grid.Row="0" Grid.Column="0" Padding="12">
                        <TextBlock Text="First section" />
                    </Border>
                    <Border x:Name="Second" Grid.Row="1" Grid.Column="1" Padding="12">
                        <TextBlock Text="Second section" />
                    </Border>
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
            var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var children = grid.VisualChildren.Cast<FrameworkElement>().ToArray();
            var first = Assert.IsAssignableFrom<WclBorder>(children[0]);
            var second = Assert.IsAssignableFrom<WclBorder>(children[1]);
            var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(grid).Groups);

            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(2, grid.RowDefinitions.Count);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.True(first.LayoutSlot.Width > second.LayoutSlot.Width);
            Assert.True(second.LayoutSlot.Y > first.LayoutSlot.Y);
            Assert.Equal(2, first.GetValue(WclGridProperties.ColumnSpanProperty));

            window.Width = 900;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Single(grid.RowDefinitions);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.True(second.LayoutSlot.X > first.LayoutSlot.X);
            Assert.Equal(first.LayoutSlot.Y, second.LayoutSlot.Y);
            Assert.Equal(1, first.GetValue(WclGridProperties.ColumnSpanProperty));
            Assert.Equal(1, second.GetValue(WclGridProperties.ColumnProperty));

            Assert.True(WclVisualStateManager.GoToState(grid, "WindowWidthStates", "Original"));
            Assert.Equal(2, grid.RowDefinitions.Count);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.Equal(WclGridLength.Pixel(42), grid.RowDefinitions[0].Height);
            Assert.Equal(20, grid.RowDefinitions[0].MinHeight);
            Assert.Equal(WclGridLength.Star(2), grid.ColumnDefinitions[1].Width);
            Assert.Equal(80, grid.ColumnDefinitions[1].MinWidth);
            Assert.Equal(1, first.GetValue(WclGridProperties.ColumnSpanProperty));
            Assert.Equal(1, second.GetValue(WclGridProperties.RowProperty));

            var addedRow = new WclRowDefinition(WclGridLength.Pixel(37)) { MinHeight = 18, MaxHeight = 90 };
            grid.RowDefinitions.Add(addedRow);
            Assert.Same(addedRow, grid.RowDefinitions[2]);
            Assert.True(WclVisualStateManager.GoToState(grid, "WindowWidthStates", "Compact"));
            Assert.Equal(2, grid.RowDefinitions.Count);
            Assert.True(WclVisualStateManager.GoToState(grid, "WindowWidthStates", "Original"));
            Assert.Equal(3, grid.RowDefinitions.Count);
            Assert.Equal(WclGridLength.Pixel(37), grid.RowDefinitions[2].Height);
            Assert.Equal(18, grid.RowDefinitions[2].MinHeight);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void ResponsiveReflowSampleStacksAndThenPlacesSectionsInColumns()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ResponsiveReflow.xaml");
        var xaml = File.ReadAllText(path);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var children = grid.VisualChildren.Cast<FrameworkElement>().ToArray();
            var header = Assert.IsAssignableFrom<WclBorder>(children[0]);
            var overview = Assert.IsAssignableFrom<WclBorder>(children[1]);
            var details = Assert.IsAssignableFrom<WclBorder>(children[2]);
            var metrics = Assert.IsAssignableFrom<WclBorder>(children[3]);
            var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(grid).Groups);

            Assert.Equal("Medium", group.CurrentState?.Name);
            Assert.Equal(3, grid.RowDefinitions.Count);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.Equal(2, header.GetValue(WclGridProperties.ColumnSpanProperty));
            Assert.True(details.LayoutSlot.X > overview.LayoutSlot.X);
            Assert.Equal(overview.LayoutSlot.Y, details.LayoutSlot.Y);
            Assert.Equal(2, metrics.GetValue(WclGridProperties.RowProperty));
            Assert.Equal(2, metrics.GetValue(WclGridProperties.ColumnSpanProperty));

            window.Width = 500;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(4, grid.RowDefinitions.Count);
            Assert.Single(grid.ColumnDefinitions);
            Assert.Equal(1, header.GetValue(WclGridProperties.ColumnSpanProperty));
            Assert.True(overview.LayoutSlot.Y > header.LayoutSlot.Y);
            Assert.True(details.LayoutSlot.Y > overview.LayoutSlot.Y);
            Assert.True(metrics.LayoutSlot.Y > details.LayoutSlot.Y);

            window.Width = 900;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Medium", group.CurrentState?.Name);
            Assert.Equal(3, grid.RowDefinitions.Count);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.True(details.LayoutSlot.X > overview.LayoutSlot.X);

            window.Width = 1100;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("Large", group.CurrentState?.Name);
            Assert.Equal(2, grid.RowDefinitions.Count);
            Assert.Equal(3, grid.ColumnDefinitions.Count);
            Assert.True(details.LayoutSlot.X > overview.LayoutSlot.X);
            Assert.True(metrics.LayoutSlot.X > details.LayoutSlot.X);

            window.Width = 900;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Medium", group.CurrentState?.Name);
            Assert.Equal(2, grid.ColumnDefinitions.Count);
            Assert.Equal(2, metrics.GetValue(WclGridProperties.ColumnSpanProperty));
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Theory]
    [InlineData("First.Grid.Row", "-1", "Invalid value")]
    [InlineData("First.Grid.RowSpan", "0", "Invalid value")]
    [InlineData("PageGrid.RowDefinitions", "Auto,,*", "Invalid value")]
    [InlineData("PageGrid.ColumnDefinitions", "Auto,NaN", "Invalid Grid length")]
    public void RuntimeBuilderRejectsInvalidAdaptiveGridSetterValuesWithSourceLocation(
        string target, string value, string expectedMessage)
    {
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid x:Name="PageGrid">
                    <VisualStateManager.VisualStateGroups>
                        <VisualStateGroup x:Name="LayoutStates">
                            <VisualState x:Name="Broken">
                                <VisualState.Setters>
                                    <Setter Target="{{target}}" Value="{{value}}" />
                                </VisualState.Setters>
                            </VisualState>
                        </VisualStateGroup>
                    </VisualStateManager.VisualStateGroups>
                    <Border x:Name="First" />
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains(expectedMessage, exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void ContainerAdaptiveLayoutSampleReflowsUsingWorkspaceWidthNotWindowWidth()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ContainerAdaptiveLayout.xaml");
        var xaml = File.ReadAllText(path);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var page = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var pageChildren = page.VisualChildren.Cast<FrameworkElement>().ToArray();
            var contentArea = Assert.IsAssignableFrom<WclBorder>(pageChildren[2]);
            var cardHost = Assert.IsAssignableFrom<WclGrid>(contentArea.PresentedContent);
            var cardChildren = cardHost.VisualChildren.Cast<FrameworkElement>().ToArray();
            var activity = Assert.IsAssignableFrom<WclBorder>(cardChildren[1]);
            var storage = Assert.IsAssignableFrom<WclBorder>(cardChildren[2]);
            var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(cardHost).Groups);

            Assert.True(window.ClientSize.Width > 641);
            Assert.True(cardHost.ArrangedRect.Width >= 480);
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(2, cardHost.RowDefinitions.Count);
            Assert.Equal(2, cardHost.ColumnDefinitions.Count);
            Assert.Equal(1, activity.GetValue(WclGridProperties.RowProperty));
            Assert.Equal(1, storage.GetValue(WclGridProperties.ColumnProperty));

            // Window width remains above 641 epx, but the workspace falls below 480 epx.
            window.Width = 700;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.True(window.ClientSize.Width > 641);
            Assert.True(cardHost.ArrangedRect.Width < 480);
            Assert.Equal("Compact", group.CurrentState?.Name);
            Assert.Equal(3, cardHost.RowDefinitions.Count);
            Assert.Single(cardHost.ColumnDefinitions);
            Assert.Equal(2, storage.GetValue(WclGridProperties.RowProperty));

            window.Width = 900;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Expanded", group.CurrentState?.Name);
            Assert.Equal(2, cardHost.RowDefinitions.Count);
            Assert.Equal(2, cardHost.ColumnDefinitions.Count);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeBuilderRejectsAdaptiveTriggersOnNestedPageElementsInsteadOfIgnoringThem()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Border>
                        <VisualStateManager.VisualStateGroups>
                            <VisualStateGroup x:Name="NestedWindowWidthStates">
                                <VisualState x:Name="Baseline">
                                    <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="0" /></VisualState.StateTriggers>
                                </VisualState>
                                <VisualState x:Name="Wide">
                                    <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="641" /></VisualState.StateTriggers>
                                </VisualState>
                            </VisualStateGroup>
                        </VisualStateManager.VisualStateGroups>
                    </Border>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Window-scoped AdaptiveTrigger", exception.Message, StringComparison.Ordinal);
        Assert.Contains("MinWidth/MinHeight", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsAdaptiveTriggersInsideDataTemplatesUntilWindowScopeIsAvailable()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <ItemsControl>
                        <ItemsControl.ItemTemplate>
                            <DataTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="ItemWidthStates">
                                            <VisualState x:Name="Baseline">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="0" /></VisualState.StateTriggers>
                                            </VisualState>
                                            <VisualState x:Name="Wide">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="641" /></VisualState.StateTriggers>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </DataTemplate>
                        </ItemsControl.ItemTemplate>
                    </ItemsControl>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Window-scoped AdaptiveTrigger", exception.Message, StringComparison.Ordinal);
        Assert.Contains("MinWidth/MinHeight", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsAdaptiveTriggersInsideControlTemplatesUntilWindowScopeIsAvailable()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="WindowWidthStates">
                                            <VisualState x:Name="Baseline">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="0" /></VisualState.StateTriggers>
                                            </VisualState>
                                            <VisualState x:Name="Wide">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWindowWidth="641" /></VisualState.StateTriggers>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Window content root", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsUnsupportedVisualStateSetterPropertyWithSourceLocation()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="CommonStates">
                                            <VisualState x:Name="Normal">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.Background" Value="Red" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("not supported", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsInvalidVisualStateSetterValuesDuringTemplateMaterialization()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface">
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="CommonStates">
                                            <VisualState x:Name="Invalid">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.Opacity" Value="2.5" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Invalid value", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void ButtonDisabledVisualStateTracksInheritedAvaloniaEnabledState()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid IsEnabled="False">
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface">
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="CommonStates">
                                            <VisualState x:Name="Normal">
                                                <VisualState.Setters>
                                                    <Setter Target="Label.Text" Value="Normal" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="Disabled">
                                                <VisualState.Setters>
                                                    <Setter Target="Label.Text" Value="Disabled" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                    <TextBlock x:Name="Label" Text="Default" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeGrid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<WclControl>(Assert.Single(runtimeGrid.VisualChildren));
        var label = Assert.IsAssignableFrom<WclTextBlock>(button.FindTemplateName("Label"));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));

        Assert.False(nativeButton.IsEffectivelyEnabled);
        Assert.Equal("Disabled", label.Text);

        runtimeGrid.IsEnabled = true;

        Assert.True(nativeButton.IsEffectivelyEnabled);
        Assert.Equal("Normal", label.Text);
    }

    [Fact]
    public void RuntimeBuilderAppliesImplicitStylesAndLocalValuesOverrideStyleSetters()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="Width" Value="180" />
                        <Setter Property="Opacity" Value="0.5" />
                        <Setter Property="Padding" Value="10,6" />
                    </Style>
                    <Style TargetType="TextBlock">
                        <Setter Property="Text" Value="Styled" />
                        <Setter Property="TextWrapping" Value="Wrap" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <Button Width="240" Content="Action" />
                    <TextBlock Text="Local" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(grid.VisualChildren[0]);
        var text = Assert.IsAssignableFrom<WclTextBlock>(grid.VisualChildren[1]);

        Assert.Equal(240, button.Width);
        Assert.Equal(0.5, button.Opacity);
        Assert.Equal(new WclThickness(10, 6, 10, 6), button.Padding);
        Assert.Equal("Local", text.Text);
        Assert.Equal(WclTextWrapping.Wrap, text.TextWrapping);
        Assert.True(button.HasStyleValue(FrameworkElement.OpacityProperty,
            Assert.IsType<WclStyle>(window.Content is WclRenderPresenter p ? p.RuntimeRoot.Resources.Get("__wcl_implicit_style__:Button") : null).Setters[1]));
    }

    [Fact]
    public void RuntimeBuilderAppliesExplicitStyleAndRejectsMismatchedTargetType()
    {
        const string validXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="CompactButton" TargetType="Button">
                        <Setter Property="Height" Value="32" />
                    </Style>
                </Window.Resources>
                <Button Style="{StaticResource CompactButton}" />
            </Window>
            """;
        var validWindow = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(validXaml));
        var validButton = Assert.IsType<Wcl.Controls.WclButton>(validWindow.Content);
        Assert.Equal(32, validButton.Height);

        const string invalidXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="WrongStyle" TargetType="TextBlock">
                        <Setter Property="Text" Value="Wrong" />
                    </Style>
                </Window.Resources>
                <Button Style="{StaticResource WrongStyle}" />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidXaml)));
        Assert.Contains("does not match", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyDirectBuilderRejectsStyleInsteadOfSilentlyIgnoringIt()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Button Style="{StaticResource MissingStyle}" />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("only through BuildRuntimeWindow", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsUnsupportedStyleSetterForTargetType()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="TextWrapping" Value="Wrap" />
                    </Style>
                </Window.Resources>
                <Button />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("not supported for TargetType 'Button'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderUsesNearestImplicitStyleResourceScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Point x:Key="AncestorStyleOrigin" X="0.2" Y="0.8" />
                    <Style TargetType="Button">
                        <Setter Property="Width" Value="120" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <Grid.Resources>
                        <Style TargetType="Button">
                            <Setter Property="Width" Value="240" />
                            <Setter Property="RenderTransformOrigin" Value="{StaticResource AncestorStyleOrigin}" />
                        </Style>
                    </Grid.Resources>
                    <Button Content="Nearest style" />
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.IsType<WclGrid>(presenter.RuntimeRoot).VisualChildren[0]);
        Assert.Equal(240, button.Width);
        Assert.Equal(new WclPoint(0.2, 0.8), button.RenderTransformOrigin);
    }

    [Fact]
    public void RuntimeBuilderRejectsDuplicateImplicitStyleKeys()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button"><Setter Property="Width" Value="100" /></Style>
                    <Style TargetType="Button"><Setter Property="Width" Value="200" /></Style>
                </Window.Resources>
                <Button />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("Duplicate resource key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderValidatesStyleSetterValuesEvenWhenStyleIsUnused()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="Unused" TargetType="Button">
                        <Setter Property="Width" Value="Infinity" />
                    </Style>
                </Window.Resources>
                <TextBlock Text="No Button uses the style" />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("Style Setter value", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderResolvesWindowSolidColorBrushResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <SolidColorBrush x:Key="AccentBrush" Color="#336699" />
                </Window.Resources>
                <TextBlock Text="Ready" Foreground="{StaticResource AccentBrush}" />
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var text = Assert.IsType<TextBlock>(window.Content);
        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground);
        Assert.Equal(Color.Parse("#336699"), brush.Color);
    }

    [Fact]
    public void RuntimeBuilderResolvesNearestNestedResourceScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <SolidColorBrush x:Key="AccentBrush" Color="#112233" />
                </Window.Resources>
                <Grid>
                    <Grid.Resources>
                        <SolidColorBrush x:Key="AccentBrush" Color="#AABBCC" />
                    </Grid.Resources>
                    <TextBlock Text="Nested" Foreground="{StaticResource AccentBrush}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeGrid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(runtimeGrid.VisualChildren));
        var nativeText = Assert.IsType<TextBlock>(Assert.Single(presenter.Children));
        var brush = Assert.IsAssignableFrom<ISolidColorBrush>(nativeText.Foreground);

        Assert.Equal(Color.Parse("#AABBCC"), brush.Color);
        Assert.True(runtimeGrid.Resources.TryGetValue("AccentBrush", out var resource));
        Assert.IsType<WclSolidColorBrush>(resource);
        Assert.True(runtimeText.TryFindResource("AccentBrush", out var inherited));
        Assert.Equal(resource, inherited);
    }

    [Fact]
    public void RuntimeBuilderReportsMissingStaticResourceAtUseSite()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Foreground="{StaticResource MissingBrush}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("MissingBrush", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsUnsupportedResourceTypesWithoutActivation()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Object x:Key="Dangerous" />
                </Window.Resources>
                <TextBlock Text="Safe" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("not supported", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SolidColorBrush", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsStaticResourceOnUnsupportedProperty()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{StaticResource SomeText}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("StaticResource is currently supported only", exception.Message, StringComparison.Ordinal);
        Assert.Contains("FontSize, FontWeight and LineHeight", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderResolvesDoubleResourcesForWidthHeightAndOpacity()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="ControlWidth">240</x:Double>
                    <x:Double x:Key="ControlHeight">48</x:Double>
                    <x:Double x:Key="FadedOpacity">0.65</x:Double>
                </Window.Resources>
                <Grid>
                    <Button Content="Run"
                            Width="{StaticResource ControlWidth}"
                            Height="{StaticResource ControlHeight}"
                            Opacity="{StaticResource FadedOpacity}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeGrid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(runtimeGrid.VisualChildren[0]);

        Assert.Equal(240, button.Width);
        Assert.Equal(48, button.Height);
        Assert.Equal(0.65, button.Opacity);
        Assert.True(runtimeGrid.Resources.TryGetValue("ControlWidth", out var resource));
        Assert.Equal(240d, Assert.IsType<double>(resource));
    }

    [Fact]
    public void RuntimeBuilderRejectsInvalidDoubleResourceValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="BadWidth">NaN</x:Double>
                </Window.Resources>
                <Button Width="{StaticResource BadWidth}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("finite", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DoubleResourcesAllowNegativeTransformValuesButRejectNegativeDimensions()
    {
        const string transformXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="NegativeOffset">-12.5</x:Double>
                </Window.Resources>
                <Grid>
                    <Button>
                        <Button.RenderTransform>
                            <TranslateTransform X="{StaticResource NegativeOffset}" Y="0" />
                        </Button.RenderTransform>
                    </Button>
                </Grid>
            </Window>
            """;
        var transformWindow = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(transformXaml));
        var transformPresenter = Assert.IsType<WclRenderPresenter>(transformWindow.Content);
        var transformGrid = Assert.IsType<WclGrid>(transformPresenter.RuntimeRoot);
        var transformButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(transformGrid.VisualChildren));
        var translate = Assert.IsType<WclTranslateTransform>(transformButton.RenderTransform);
        Assert.Equal(-12.5, translate.X);

        const string negativeWidthXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Double x:Key="NegativeWidth">-12.5</x:Double>
                </Window.Resources>
                <Button Width="{StaticResource NegativeWidth}" />
            </Window>
            """;
        var widthException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(negativeWidthXaml)));
        Assert.Contains("non-negative", widthException.Message, StringComparison.Ordinal);
        Assert.True(widthException.Location.Line > 0);
    }

    [Fact]
    public void RuntimeLegacyAndStyleOpacityRejectOutOfRangeAndGroupedNumericText()
    {
        static WclException BuildRuntimeFailure(string opacity)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button Opacity=\"{opacity}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        }

        static WclException BuildLegacyFailure(string opacity)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button Opacity=\"{opacity}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));
        }

        foreach (var invalid in new[] { "-0.1", "1.1", "0,1", "NaN", "Infinity", "1e9999" })
        {
            var runtimeException = BuildRuntimeFailure(invalid);
            if (invalid is "-0.1" or "1.1")
                Assert.Contains("Opacity must be finite and between zero and one", runtimeException.Message, StringComparison.Ordinal);
            else
                Assert.Contains("Invalid numeric value", runtimeException.Message, StringComparison.Ordinal);
            Assert.True(runtimeException.Location.Line > 0);

            var legacyException = BuildLegacyFailure(invalid);
            Assert.Contains("Invalid value", legacyException.Message, StringComparison.Ordinal);
            Assert.True(legacyException.Location.Line > 0);
        }

        const string invalidStyle = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="Opacity" Value="0,1" />
                    </Style>
                </Window.Resources>
                <Button />
            </Window>
            """;
        var styleException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidStyle)));
        Assert.Contains("Invalid Style Setter value", styleException.Message, StringComparison.Ordinal);
        Assert.True(styleException.Location.Line > 0);

        const string staticResourceXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Opacity="{StaticResource ExcessiveOpacity}" />
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("ExcessiveOpacity", 1.5d);
        var resourceException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: resources)
                .BuildRuntimeWindow(WclXamlParser.Parse(staticResourceXaml)));
        Assert.Contains("Opacity resource values must be between zero and one", resourceException.Message, StringComparison.Ordinal);
        Assert.True(resourceException.Location.Line > 0);
    }

    [Fact]
    public void RuntimeAndLegacyGridLengthParsingUseInvariantNumericSyntax()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");

            const string validXaml = """
                <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="1.5*" />
                        </Grid.RowDefinitions>
                    </Grid>
                </Window>
                """;
            var runtimeWindow = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(validXaml));
            var runtimePresenter = Assert.IsType<WclRenderPresenter>(runtimeWindow.Content);
            var runtimeGrid = Assert.IsType<WclGrid>(runtimePresenter.RuntimeRoot);
            Assert.Equal(1.5, Assert.Single(runtimeGrid.RowDefinitions).Height.Value);

            var legacyWindow = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(validXaml));
            var legacyGrid = Assert.IsType<Grid>(legacyWindow.Content);
            Assert.Equal(1.5, Assert.Single(legacyGrid.RowDefinitions).Height.Value);

            const string invalidXaml = """
                <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="1,5*" />
                        </Grid.RowDefinitions>
                    </Grid>
                </Window>
                """;
            Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidXaml)));
            Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(invalidXaml)));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void RuntimeBuilderAcceptsAutoDimensionsButRejectsNonFiniteDimensionLiterals()
    {
        const string validXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Width="Auto" Height="Auto" />
            </Window>
            """;
        var validWindow = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(validXaml));
        var validButton = Assert.IsType<Wcl.Controls.WclButton>(validWindow.Content);
        Assert.True(double.IsNaN(validButton.Width));
        Assert.True(double.IsNaN(validButton.Height));

        static WclException BuildFailure(string width)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button Width=\"{width}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        }

        foreach (var invalid in new[] { "NaN", "Infinity", "+Infinity", "-Infinity", "1e9999" })
        {
            var exception = BuildFailure(invalid);
            Assert.Contains("Invalid value", exception.Message, StringComparison.Ordinal);
            Assert.True(exception.Location.Line > 0);
        }
    }

    [Fact]
    public void RuntimeBuilderResolvesDoubleStaticResourcesForStackPanelSpacing()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Spacing="{StaticResource SectionSpacing}">
                    <TextBlock Text="First" />
                    <TextBlock Text="Second" />
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("SectionSpacing", 16d);

        var runtimeWindow = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        try
        {
            var presenter = Assert.IsType<WclRenderPresenter>(runtimeWindow.Content);
            var runtimeStack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
            Assert.Equal(16d, runtimeStack.Spacing);
        }
        finally
        {
            runtimeWindow.Close();
        }

    }

    [Fact]
    public void RuntimeBuilderRejectsInvalidStaticResourceStackPanelSpacing()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Spacing="{StaticResource SectionSpacing}" />
            </Window>
            """;

        var wrongTypeResources = new WclResourceDictionary();
        wrongTypeResources.Add("SectionSpacing", "16");
        var wrongTypeException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: wrongTypeResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("not Double", wrongTypeException.Message, StringComparison.Ordinal);

        var negativeResources = new WclResourceDictionary();
        negativeResources.Add("SectionSpacing", -1d);
        var negativeException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: negativeResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("must be non-negative", negativeException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeAndLegacyBuildersRejectInvalidThicknessAndNonFiniteSpacing()
    {
        static WclException BuildRuntimeFailure(string element, string property, string value)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><{element} {property}=\"{value}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        }

        static WclException BuildLegacyFailure(string element, string property, string value)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><{element} {property}=\"{value}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));
        }

        foreach (var invalidThickness in new[] { "-1", "NaN", "Infinity", "1e308,1e308" })
        {
            var runtimeException = BuildRuntimeFailure("Border", "Margin", invalidThickness);
            Assert.True(runtimeException.Location.Line > 0);
            var legacyException = BuildLegacyFailure("Button", "Margin", invalidThickness);
            Assert.True(legacyException.Location.Line > 0);
        }

        foreach (var invalidSpacing in new[] { "NaN", "Infinity", "Auto", "-1" })
        {
            var runtimeException = BuildRuntimeFailure("StackPanel", "Spacing", invalidSpacing);
            Assert.True(runtimeException.Location.Line > 0);
            var legacyException = BuildLegacyFailure("StackPanel", "Spacing", invalidSpacing);
            Assert.True(legacyException.Location.Line > 0);
        }
    }

    [Fact]
    public void RuntimeBuilderValidatesProgrammaticStaticResourcesBeforeApplyingNumericProperties()
    {
        const string thicknessXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Border Margin="{StaticResource InvalidThickness}" />
            </Window>
            """;
        var thicknessResources = new WclResourceDictionary();
        thicknessResources.Add("InvalidThickness", new WclThickness(-1));
        var thicknessException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: thicknessResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(thicknessXaml)));
        Assert.Contains("invalid Thickness", thicknessException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(thicknessException.Location.Line > 0);

        const string doubleXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Width="{StaticResource InvalidDouble}" />
            </Window>
            """;
        var doubleResources = new WclResourceDictionary();
        doubleResources.Add("InvalidDouble", double.PositiveInfinity);
        var doubleException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: doubleResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(doubleXaml)));
        Assert.Contains("finite Double", doubleException.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(doubleException.Location.Line > 0);
    }

    [Fact]
    public void DynamicNumericResourcesRejectInvalidWidthAndOpacityWithoutChangingTargets()
    {
        const string widthXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Width="{DynamicResource DynamicWidth}" />
                </Grid>
            </Window>
            """;
        var widthResources = new WclResourceDictionary();
        widthResources.Add("DynamicWidth", 80d);
        var widthWindow = new WclRenderBuilder(applicationResources: widthResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(widthXaml));
        var widthPresenter = Assert.IsType<WclRenderPresenter>(widthWindow.Content);
        var widthGrid = Assert.IsType<WclGrid>(widthPresenter.RuntimeRoot);
        var widthButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(widthGrid.VisualChildren));
        Assert.Equal(80d, widthButton.Width);

        var nonFiniteWidth = Assert.Throws<WclException>(() => widthResources.Set("DynamicWidth", double.NaN));
        Assert.Contains("finite Double", nonFiniteWidth.Message, StringComparison.Ordinal);
        Assert.True(nonFiniteWidth.Location.Line > 0);
        Assert.Equal(80d, widthButton.Width);

        var negativeWidth = Assert.Throws<WclException>(() => widthResources.Set("DynamicWidth", -1d));
        Assert.Contains("non-negative", negativeWidth.Message, StringComparison.Ordinal);
        Assert.True(negativeWidth.Location.Line > 0);
        Assert.Equal(80d, widthButton.Width);

        // Restore the width resource before exercising the independent Opacity expression.
        widthResources.Set("DynamicWidth", 80d);

        const string opacityXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Opacity="{DynamicResource DynamicOpacity}" />
                </Grid>
            </Window>
            """;
        var opacityResources = new WclResourceDictionary();
        opacityResources.Add("DynamicOpacity", 0.5d);
        var opacityWindow = new WclRenderBuilder(applicationResources: opacityResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(opacityXaml));
        var opacityPresenter = Assert.IsType<WclRenderPresenter>(opacityWindow.Content);
        var opacityGrid = Assert.IsType<WclGrid>(opacityPresenter.RuntimeRoot);
        var opacityButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(opacityGrid.VisualChildren));
        Assert.Equal(0.5d, opacityButton.Opacity);

        var invalidOpacity = Assert.Throws<WclException>(() => opacityResources.Set("DynamicOpacity", 1.5d));
        Assert.Contains("between zero and one", invalidOpacity.Message, StringComparison.Ordinal);
        Assert.True(invalidOpacity.Location.Line > 0);
        Assert.Equal(0.5d, opacityButton.Opacity);
    }

    [Fact]
    public void DynamicThicknessAndPointResourcesRejectInvalidValuesWithoutChangingTargets()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Border Margin="{DynamicResource LiveMargin}"
                            Padding="{DynamicResource LivePadding}"
                            RenderTransformOrigin="{DynamicResource LiveOrigin}" />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveMargin", new WclThickness(1, 2, 3, 4));
        resources.Add("LivePadding", new WclThickness(4, 3, 2, 1));
        resources.Add("LiveOrigin", new WclPoint(0.25, 0.75));

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var border = Assert.IsAssignableFrom<WclBorder>(Assert.Single(grid.VisualChildren));

        Assert.Equal(new WclThickness(1, 2, 3, 4), border.Margin);
        Assert.Equal(new WclThickness(4, 3, 2, 1), border.Padding);
        Assert.Equal(new WclPoint(0.25, 0.75), border.RenderTransformOrigin);

        var invalidThickness = Assert.Throws<WclException>(() =>
            resources.Set("LiveMargin", new WclThickness(double.NaN, 0, 0, 0)));
        Assert.Contains("Thickness sides", invalidThickness.Message, StringComparison.Ordinal);
        Assert.True(invalidThickness.Location.Line > 0);
        Assert.Equal(new WclThickness(1, 2, 3, 4), border.Margin);
        resources.Set("LiveMargin", new WclThickness(1, 2, 3, 4));

        var invalidPadding = Assert.Throws<WclException>(() =>
            resources.Set("LivePadding", new WclThickness(0, -1, 0, 0)));
        Assert.Contains("Thickness sides", invalidPadding.Message, StringComparison.Ordinal);
        Assert.True(invalidPadding.Location.Line > 0);
        Assert.Equal(new WclThickness(4, 3, 2, 1), border.Padding);
        resources.Set("LivePadding", new WclThickness(4, 3, 2, 1));

        var invalidPoint = Assert.Throws<WclException>(() =>
            resources.Set("LiveOrigin", new WclPoint(double.PositiveInfinity, 0.5)));
        Assert.Contains("finite Point coordinates", invalidPoint.Message, StringComparison.Ordinal);
        Assert.True(invalidPoint.Location.Line > 0);
        Assert.Equal(new WclPoint(0.25, 0.75), border.RenderTransformOrigin);
    }

    [Fact]
    public void RuntimeBuilderResolvesThicknessResourcesForPaddingAndMargin()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Thickness x:Key="ButtonPadding">8,4</Thickness>
                    <Thickness x:Key="OuterMargin">1,2,3,4</Thickness>
                </Window.Resources>
                <Grid>
                    <Button Content="Padded" Padding="{StaticResource ButtonPadding}" />
                    <TextBlock Text="Margin" Margin="{StaticResource OuterMargin}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeGrid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(runtimeGrid.VisualChildren[0]);
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(runtimeGrid.VisualChildren[1]);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeText = Assert.IsType<TextBlock>(presenter.Children[1]);

        Assert.Equal(new WclThickness(8, 4), runtimeButton.Padding);
        Assert.Equal(new Thickness(8, 4), nativeButton.Padding);
        Assert.Equal(new WclThickness(1, 2, 3, 4), runtimeText.Margin);
        // WCL Runtime owns Margin and applies it during its own layout pass; it is not copied to the native child.
        Assert.True(runtimeGrid.Resources.TryGetValue("ButtonPadding", out var resource));
        Assert.Equal(new WclThickness(8, 4), Assert.IsType<WclThickness>(resource));
    }

    [Fact]
    public void RuntimeBuilderSupportsInheritedPaddingBindingAndStyleOnFrameworkElements()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="TextBlock">
                        <Setter Property="Padding" Value="9,5" />
                    </Style>
                </Window.Resources>
                <StackPanel Padding="{Binding PanelPadding}">
                    <TextBlock Text="Bound" Padding="{Binding TextPadding}" />
                </StackPanel>
            </Window>
            """;
        var dataContext = new { PanelPadding = new WclThickness(2, 3, 4, 5), TextPadding = new WclThickness(6) };

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), dataContext);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var text = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(stack.VisualChildren));

        Assert.Equal(dataContext.PanelPadding, stack.Padding);
        Assert.Equal(dataContext.TextPadding, text.Padding);
        Assert.True(text.HasStyleValue(FrameworkElement.PaddingProperty,
            Assert.IsType<WclStyle>(stack.Resources.Get("__wcl_implicit_style__:TextBlock")).Setters[0]));
    }

    [Fact]
    public void RuntimeCheckBoxProxyPreservesTheDefaultContentGap()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <CheckBox Content="Notifications enabled" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var runtimeCheckBox = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(Assert.Single(root.VisualChildren));
        var nativeCheckBox = Assert.IsType<Wcl.Controls.WclCheckBox>(
            runtimeCheckBox.GetType().GetProperty("NativeControl")!.GetValue(runtimeCheckBox));

        Assert.Equal(new WclThickness(Wcl.Controls.WclCheckBox.DefaultContentSpacing, 0, 0, 0), runtimeCheckBox.Padding);
        Assert.Equal(new Thickness(Wcl.Controls.WclCheckBox.DefaultContentSpacing, 0, 0, 0), nativeCheckBox.Padding);
    }

    [Fact]
    public void RuntimeButtonProxyPreservesTheWinUiDefaultPadding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Primary action" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(root.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(
            runtimeButton.GetType().GetProperty("NativeControl")!.GetValue(runtimeButton));
        var expectedPadding = Wcl.Controls.WclButton.DefaultPadding;

        Assert.Equal(new WclThickness(expectedPadding.Left, expectedPadding.Top,
            expectedPadding.Right, expectedPadding.Bottom), runtimeButton.Padding);
        Assert.Equal(expectedPadding, nativeButton.Padding);
    }

    [Fact]
    public void RuntimeBuilderForwardsPaddingToNativeTemplatedControlsWithoutDoubleInsets()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <CheckBox Padding="1,2,3,4" Content="Check" />
                    <ComboBox Padding="2"><ComboBoxItem Content="Choice" /></ComboBox>
                    <ItemsControl Padding="3"><TextBlock Text="Item" /></ItemsControl>
                    <ListView Padding="4"><ListViewItem Content="Row" /></ListView>
                    <ScrollViewer Padding="5"><TextBlock Text="Scroll" /></ScrollViewer>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var children = root.VisualChildren.OfType<FrameworkElement>().ToArray();
        Assert.Equal(5, children.Length);

        static Thickness GetNativePadding(FrameworkElement element)
        {
            var native = element.GetType().GetProperty("NativeControl")!.GetValue(element)!;
            return Assert.IsType<Thickness>(native.GetType().GetProperty("Padding")!.GetValue(native));
        }

        Assert.Equal(new Thickness(1, 2, 3, 4), GetNativePadding(children[0]));
        Assert.Equal(new Thickness(2), GetNativePadding(children[1]));
        Assert.Equal(new Thickness(3), GetNativePadding(children[2]));
        Assert.Equal(new Thickness(4), GetNativePadding(children[3]));
        Assert.Equal(new Thickness(5), GetNativePadding(children[4]));

        window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var child in children)
            Assert.Equal(child.ArrangedRect, child.ContentRect);
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderTracksDynamicPaddingResourcesOnGenericFrameworkElements()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Padding="{DynamicResource Insets}">
                    <TextBlock Text="Padded" />
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("Insets", new WclThickness(1, 2, 3, 4));

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);

        Assert.Equal(new WclThickness(1, 2, 3, 4), stack.Padding);
        resources.Set("Insets", new WclThickness(5));
        Assert.Equal(new WclThickness(5), stack.Padding);

        window.Show();
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderSupportsRenderTransformBindingAndTemplateBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button x:Name="Source" Content="Bound"
                            RenderTransform="{Binding Shift}"
                            RenderTransformOrigin="{Binding Origin}">
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface"
                                        RenderTransform="{TemplateBinding RenderTransform}"
                                        RenderTransformOrigin="{TemplateBinding RenderTransformOrigin}" />
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;
        var dataContext = new
        {
            Shift = new WclTranslateTransform(12, 7),
            Origin = new WclPoint(0.25, 0.75)
        };

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), dataContext);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var surface = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(button.FindTemplateName("Surface"));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeSurface = Assert.IsType<Border>(nativeButton.Content);

        Assert.Equal(dataContext.Shift, button.RenderTransform);
        Assert.Equal(dataContext.Shift, surface.RenderTransform);
        Assert.Equal(dataContext.Origin, button.RenderTransformOrigin);
        Assert.Equal(dataContext.Origin, surface.RenderTransformOrigin);
        Assert.Equal(12, Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeButton.RenderTransform).X);
        Assert.Equal(7, Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeSurface.RenderTransform).Y);
        Assert.Equal(new RelativePoint(0.25, 0.75, RelativeUnit.Relative), nativeSurface.RenderTransformOrigin);
    }

    [Fact]
    public void RuntimeBuilderTracksTransformComponentBindingsAndRebuildsNestedGroups()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Bound transform">
                        <Button.RenderTransform>
                            <TransformGroup>
                                <TranslateTransform X="{Binding OffsetX}" Y="-7" />
                                <ScaleTransform ScaleX="{Binding ScaleX}" ScaleY="0.5" />
                                <RotateTransform Angle="{Binding Angle}" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
                </Grid>
            </Window>
            """;
        var model = new TransformBindingModel { OffsetX = -25, ScaleX = 1.5, Angle = 30 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));

        Assert.Equal(3, model.ActiveSubscriptions);
        var initialGroup = Assert.IsType<WclTransformGroup>(button.RenderTransform);
        Assert.Equal(new WclTranslateTransform(-25, -7), initialGroup.Children[0]);
        Assert.Equal(new WclScaleTransform(1.5, 0.5), initialGroup.Children[1]);
        Assert.Equal(new WclRotateTransform(30), initialGroup.Children[2]);

        model.OffsetX = 42;
        model.ScaleX = -2.25;
        model.Angle = 270;

        var updatedGroup = Assert.IsType<WclTransformGroup>(button.RenderTransform);
        Assert.Equal(new WclTranslateTransform(42, -7), updatedGroup.Children[0]);
        Assert.Equal(new WclScaleTransform(-2.25, 0.5), updatedGroup.Children[1]);
        Assert.Equal(new WclRotateTransform(270), updatedGroup.Children[2]);
        var nativeGroup = Assert.IsType<global::Avalonia.Media.TransformGroup>(nativeButton.RenderTransform);
        Assert.Equal(42, Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeGroup.Children[0]).X);
        Assert.Equal(-2.25, Assert.IsType<global::Avalonia.Media.ScaleTransform>(nativeGroup.Children[1]).ScaleX);
        Assert.Equal(270, Assert.IsType<global::Avalonia.Media.RotateTransform>(nativeGroup.Children[2]).Angle);

        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, model.ActiveSubscriptions);

        model.OffsetX = 99;
        Assert.Equal(updatedGroup, button.RenderTransform);
    }

    [Fact]
    public void RuntimeBuilderSupportsOneTimeTransformComponentBindingsAndRejectsTwoWay()
    {
        const string oneTimeXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button>
                    <Button.RenderTransform>
                        <TranslateTransform X="{Binding OffsetX, Mode=OneTime}" Y="3" />
                    </Button.RenderTransform>
                </Button>
            </Window>
            """;
        var model = new TransformBindingModel { OffsetX = 17 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(oneTimeXaml), model);
        var button = Assert.IsType<Wcl.Controls.WclButton>(window.Content);

        var oneTimeTransform = Assert.IsType<global::Avalonia.Media.TranslateTransform>(button.RenderTransform);
        Assert.Equal(17, oneTimeTransform.X);
        Assert.Equal(3, oneTimeTransform.Y);
        Assert.Equal(0, model.ActiveSubscriptions);
        model.OffsetX = 28;
        Assert.Equal(17, Assert.IsType<global::Avalonia.Media.TranslateTransform>(button.RenderTransform).X);
        window.Close();

        const string twoWayXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button>
                    <Button.RenderTransform>
                        <TranslateTransform X="{Binding OffsetX}" Y="{Binding OffsetX, Mode=TwoWay}" />
                    </Button.RenderTransform>
                </Button>
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(twoWayXaml), model));
        Assert.Contains("TwoWay Binding is not supported for transform component", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, model.ActiveSubscriptions);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicNumericTransformComponentResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button>
                        <Button.RenderTransform>
                            <TransformGroup>
                                <TranslateTransform X="{StaticResource StaticX}" Y="{DynamicResource LiveY}" />
                                <ScaleTransform ScaleX="{DynamicResource LiveScale}" ScaleY="{StaticResource StaticScale}" />
                                <RotateTransform Angle="{DynamicResource LiveAngle}" />
                            </TransformGroup>
                        </Button.RenderTransform>
                    </Button>
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("StaticX", 14d);
        resources.Add("StaticScale", 2d);
        resources.Add("LiveY", 3d);
        resources.Add("LiveScale", 1.5d);
        resources.Add("LiveAngle", 45d);

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var initial = Assert.IsType<WclTransformGroup>(button.RenderTransform);
        Assert.Equal(new WclTranslateTransform(14, 3), initial.Children[0]);
        Assert.Equal(new WclScaleTransform(1.5, 2), initial.Children[1]);
        Assert.Equal(new WclRotateTransform(45), initial.Children[2]);

        resources.Set("LiveY", -8d);
        resources.Set("LiveScale", 0.75d);
        resources.Set("LiveAngle", 180d);
        var updated = Assert.IsType<WclTransformGroup>(button.RenderTransform);
        Assert.Equal(new WclTranslateTransform(14, -8), updated.Children[0]);
        Assert.Equal(new WclScaleTransform(0.75, 2), updated.Children[1]);
        Assert.Equal(new WclRotateTransform(180), updated.Children[2]);

        window.Close();
        resources.Set("LiveY", 99d);
        Assert.Equal(updated, button.RenderTransform);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicRenderTransformResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <TranslateTransform x:Key="StaticShift" X="8" Y="4" />
                    <Point x:Key="StaticOrigin" X="0.2" Y="0.8" />
                </Window.Resources>
                <Grid>
                    <Button Content="Static"
                            RenderTransform="{StaticResource StaticShift}"
                            RenderTransformOrigin="{StaticResource StaticOrigin}" />
                    <TextBlock Text="Live"
                               RenderTransform="{DynamicResource LiveShift}"
                               RenderTransformOrigin="{DynamicResource LiveOrigin}" />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveShift", new WclScaleTransform(2, 3));
        resources.Add("LiveOrigin", new WclPoint(0.1, 0.9));

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(grid.VisualChildren[0]);
        var text = Assert.IsAssignableFrom<WclTextBlock>(grid.VisualChildren[1]);

        Assert.Equal(new WclTranslateTransform(8, 4), button.RenderTransform);
        Assert.Equal(new WclPoint(0.2, 0.8), button.RenderTransformOrigin);
        Assert.Equal(new WclScaleTransform(2, 3), text.RenderTransform);
        Assert.Equal(new WclPoint(0.1, 0.9), text.RenderTransformOrigin);

        resources.Set("LiveShift", new WclRotateTransform(35));
        resources.Set("LiveOrigin", new WclPoint(0.6, 0.4));
        Assert.Equal(new WclRotateTransform(35), text.RenderTransform);
        Assert.Equal(new WclPoint(0.6, 0.4), text.RenderTransformOrigin);
        var nativeText = Assert.IsType<TextBlock>(presenter.Children[1]);
        Assert.IsType<global::Avalonia.Media.RotateTransform>(nativeText.RenderTransform);
        Assert.Equal(new RelativePoint(0.6, 0.4, RelativeUnit.Relative), nativeText.RenderTransformOrigin);

        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        Assert.Equal(8, Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeButton.RenderTransform).X);
        window.Show();
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderSupportsRenderTransformAndOriginStyleResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <TranslateTransform x:Key="StyledShift" X="5" Y="9" />
                    <Point x:Key="StyledOrigin" X="0.3" Y="0.7" />
                    <Style TargetType="Button">
                        <Setter Property="RenderTransform" Value="{StaticResource StyledShift}" />
                        <Setter Property="RenderTransformOrigin" Value="{StaticResource StyledOrigin}" />
                    </Style>
                    <Style TargetType="TextBlock">
                        <Setter Property="RenderTransform" Value="{DynamicResource LiveStyleShift}" />
                        <Setter Property="RenderTransformOrigin" Value="{DynamicResource LiveStyleOrigin}" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <Button Content="Style" />
                    <TextBlock Text="Dynamic style" />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveStyleShift", new WclScaleTransform(1.5, 2));
        resources.Add("LiveStyleOrigin", new WclPoint(0.15, 0.85));

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(grid.VisualChildren[0]);
        var text = Assert.IsAssignableFrom<WclTextBlock>(grid.VisualChildren[1]);

        Assert.Equal(new WclTranslateTransform(5, 9), button.RenderTransform);
        Assert.Equal(new WclPoint(0.3, 0.7), button.RenderTransformOrigin);
        Assert.Equal(new WclScaleTransform(1.5, 2), text.RenderTransform);
        Assert.Equal(new WclPoint(0.15, 0.85), text.RenderTransformOrigin);
        resources.Set("LiveStyleShift", new WclRotateTransform(18));
        resources.Set("LiveStyleOrigin", new WclPoint(0.25, 0.75));
        Assert.Equal(new WclRotateTransform(18), text.RenderTransform);
        Assert.Equal(new WclPoint(0.25, 0.75), text.RenderTransformOrigin);

        var unsupportedStyleTransform = new WclTransformGroup(new WclTransform[]
        {
            new WclTranslateTransform(1, 2),
            new UnsupportedTestTransform()
        });
        var invalidStyleTransform = Assert.Throws<WclException>(() =>
            resources.Set("LiveStyleShift", unsupportedStyleTransform));
        Assert.Contains("unsupported transform type 'UnsupportedTestTransform'", invalidStyleTransform.Message, StringComparison.Ordinal);
        Assert.True(invalidStyleTransform.Location.Line > 0);
        Assert.Equal(new WclRotateTransform(18), text.RenderTransform);
        resources.Set("LiveStyleShift", new WclRotateTransform(18));

        var invalidOrigin = Assert.Throws<WclException>(() =>
            resources.Set("LiveStyleOrigin", new WclPoint(double.NaN, 0.5)));
        Assert.Contains("finite Point coordinates", invalidOrigin.Message, StringComparison.Ordinal);
        Assert.True(invalidOrigin.Location.Line > 0);
        Assert.Equal(new WclPoint(0.25, 0.75), text.RenderTransformOrigin);
        resources.Set("LiveStyleOrigin", new WclPoint(0.25, 0.75));
        window.Close();
    }

    [Fact]
    public void RuntimeTransformResourcesRejectUnknownSubtypesAndPreserveLastValidValue()
    {
        const string staticXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button RenderTransform="{StaticResource UnsupportedTransform}" />
            </Window>
            """;
        var staticResources = new WclResourceDictionary();
        staticResources.Add("UnsupportedTransform", new UnsupportedTestTransform());
        var staticException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: staticResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(staticXaml)));
        Assert.Contains("unsupported transform type 'UnsupportedTestTransform'", staticException.Message, StringComparison.Ordinal);
        Assert.True(staticException.Location.Line > 0);

        const string dynamicXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <TextBlock Text="Live transform" RenderTransform="{DynamicResource LiveTransform}" />
                </Grid>
            </Window>
            """;
        var dynamicResources = new WclResourceDictionary();
        dynamicResources.Add("LiveTransform", new WclTranslateTransform(4, 6));
        var window = new WclRenderBuilder(applicationResources: dynamicResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(dynamicXaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var text = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(grid.VisualChildren));
        Assert.Equal(new WclTranslateTransform(4, 6), text.RenderTransform);

        var nestedUnsupported = new WclTransformGroup(new WclTransform[]
        {
            new WclScaleTransform(2, 2),
            new WclTransformGroup(new WclTransform[] { new UnsupportedTestTransform() })
        });
        var dynamicException = Assert.Throws<WclException>(() =>
            dynamicResources.Set("LiveTransform", nestedUnsupported));
        Assert.Contains("unsupported transform type 'UnsupportedTestTransform'", dynamicException.Message, StringComparison.Ordinal);
        Assert.True(dynamicException.Location.Line > 0);
        Assert.Equal(new WclTranslateTransform(4, 6), text.RenderTransform);

        dynamicResources.Set("LiveTransform", new WclRotateTransform(45));
        Assert.Equal(new WclRotateTransform(45), text.RenderTransform);
        window.Close();
    }

    [Fact]
    public void RuntimeVisualStateTransformResourcesRejectUnknownSubtypes()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button>
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface">
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="TransformStates">
                                            <VisualState x:Name="Invalid">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.RenderTransform"
                                                            Value="{StaticResource UnsupportedTransform}" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("UnsupportedTransform", new UnsupportedTestTransform());

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: resources)
                .BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("unsupported transform type 'UnsupportedTestTransform'", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeStyleSetterResolvesApplicationPointResourcesAndRejectsNonFiniteValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="RenderTransformOrigin" Value="{StaticResource InvalidOrigin}" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <Button />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("InvalidOrigin", new WclPoint(0.5, double.PositiveInfinity));
        var builder = new WclRenderBuilder(applicationResources: resources);

        var exception = Assert.Throws<WclException>(() =>
            builder.BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("finite Point coordinates", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);

        // A failed Window resource materialization must pop the application scope.
        resources.Set("InvalidOrigin", new WclPoint(0.25, 0.75));
        var window = builder.BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(grid.VisualChildren));
        Assert.Equal(new WclPoint(0.25, 0.75), button.RenderTransformOrigin);
        window.Close();
    }

    [Fact]
    public void RuntimeVisualStatesAnimateRenderTransformAndOrigin()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <TranslateTransform x:Key="Shift" X="14" Y="6" />
                    <RotateTransform x:Key="Tilt" Angle="42" />
                </Window.Resources>
                <Grid>
                    <Button Content="States">
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="Surface">
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="TransformStates">
                                            <VisualStateGroup.Transitions>
                                                <VisualTransition GeneratedDuration="0:0:0.25" />
                                            </VisualStateGroup.Transitions>
                                            <VisualState x:Name="Shifted">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.RenderTransform" Value="{StaticResource Shift}" />
                                                    <Setter Target="Surface.RenderTransformOrigin" Value="0.2,0.8" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="Tilted">
                                                <VisualState.Setters>
                                                    <Setter Target="Surface.RenderTransform" Value="{StaticResource Tilt}" />
                                                    <Setter Target="Surface.RenderTransformOrigin" Value="0.7,0.3" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<WclControl>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var surface = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(button.FindTemplateName("Surface"));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeSurface = Assert.IsType<Border>(nativeButton.Content);

        Assert.True(WclVisualStateManager.GoToState(button, "TransformStates", "Shifted"));
        Assert.Equal(new WclTranslateTransform(14, 6), surface.RenderTransform);
        Assert.Equal(new WclPoint(0.2, 0.8), surface.RenderTransformOrigin);
        var transformTransition = Assert.Single(nativeSurface.Transitions!.OfType<TransformOperationsTransition>());
        var originTransition = Assert.Single(nativeSurface.Transitions!.OfType<RelativePointTransition>());
        Assert.Equal(TimeSpan.FromMilliseconds(250), transformTransition.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(250), originTransition.Duration);

        Assert.True(WclVisualStateManager.GoToState(button, "TransformStates", "Tilted"));
        Assert.Equal(new WclRotateTransform(42), surface.RenderTransform);
        Assert.Equal(new WclPoint(0.7, 0.3), surface.RenderTransformOrigin);
        Assert.IsType<global::Avalonia.Media.RotateTransform>(nativeSurface.RenderTransform);
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderRejectsThicknessResourceUsedAsBrush()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Thickness x:Key="Spacing">4</Thickness>
                </Window.Resources>
                <TextBlock Foreground="{StaticResource Spacing}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("requires a brush", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderMaterializesAccessKeyAttachedProperty()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Open" AccessKeyManager.AccessKey="o" AccessKeyInvoked="Invoked" />
                </Grid>
            </Window>
            """;
        var resolver = new AccessKeyRecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(grid.VisualChildren));
        Assert.Equal("o", WclAccessKeyManager.GetAccessKey(button));
        var clicks = 0;
        button.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => clicks++);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            window.KeyTextInput("o");
            Assert.Equal(1, clicks);
            Assert.Single(resolver.Events);
            Assert.Equal("AccessKeyInvoked", resolver.Events[0].EventName);
            Assert.Equal("Invoked", resolver.Events[0].HandlerName);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeBuilderResolvesAccessKeyFromStaticStringResource()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:String x:Key="OpenAccessKey">к</x:String>
                </Window.Resources>
                <Grid>
                    <Button Content="Открыть" AccessKeyManager.AccessKey="{StaticResource OpenAccessKey}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));

        Assert.Equal("к", WclAccessKeyManager.GetAccessKey(button));
    }

    [Fact]
    public void RuntimeBuilderRejectsNonStringStaticResourceForAccessKey()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Boolean x:Key="NotAnAccessKey">True</x:Boolean>
                </Window.Resources>
                <Button Content="Open" AccessKeyManager.AccessKey="{StaticResource NotAnAccessKey}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("must resolve to a String", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderTracksAccessKeyDynamicStringResourceChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Grid.Resources>
                        <x:String x:Key="OpenAccessKey">o</x:String>
                    </Grid.Resources>
                    <Button Content="Open" AccessKeyManager.AccessKey="{DynamicResource OpenAccessKey}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(grid.VisualChildren));

        Assert.Equal("o", WclAccessKeyManager.GetAccessKey(button));
        grid.Resources.Set("OpenAccessKey", "й");
        Assert.Equal("й", WclAccessKeyManager.GetAccessKey(button));
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicAccessKeyStyleResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Grid.Resources>
                        <x:String x:Key="StaticOpenKey">o</x:String>
                        <x:String x:Key="LiveOpenKey">k</x:String>
                        <Style x:Key="StaticAccessKeyStyle" TargetType="Button">
                            <Setter Property="AccessKeyManager.AccessKey" Value="{StaticResource StaticOpenKey}" />
                        </Style>
                        <Style x:Key="LiveAccessKeyStyle" TargetType="Button">
                            <Setter Property="AccessKeyManager.AccessKey" Value="{DynamicResource LiveOpenKey}" />
                        </Style>
                    </Grid.Resources>
                    <Button Content="Open" Style="{StaticResource StaticAccessKeyStyle}" />
                    <Button Content="Close" Style="{StaticResource LiveAccessKeyStyle}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var buttons = grid.VisualChildren.Cast<Wcl.Runtime.WclButton>().ToArray();

        Assert.Equal("o", WclAccessKeyManager.GetAccessKey(buttons[0]));
        Assert.Equal("k", WclAccessKeyManager.GetAccessKey(buttons[1]));
        grid.Resources.Set("LiveOpenKey", "й");
        Assert.Equal("й", WclAccessKeyManager.GetAccessKey(buttons[1]));
    }

    [Fact]
    public void RuntimeBuilderRejectsMultiCharacterAccessKey()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Open" AccessKeyManager.AccessKey="open" />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("exactly one Unicode text element", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildsAvaloniaWindowAndNestedControls()
    {
        var document = WclXamlParser.Parse(Sample);
        var window = new WclRenderBuilder().BuildWindow(document);

        Assert.Equal("WCL test", window.Title);
        Assert.Equal(640d, window.Width);
        Assert.Equal(360d, window.Height);

        var panel = Assert.IsType<StackPanel>(window.Content);
        Assert.Equal(3, panel.Children.Count);
        Assert.Equal(new Thickness(8), panel.Margin);

        var text = Assert.IsType<TextBlock>(panel.Children[0]);
        Assert.Equal("Hello from XAML", text.Text);

        var button = Assert.IsType<Wcl.Controls.WclButton>(panel.Children[1]);
        Assert.Equal("Click me", button.Content);
        Assert.Equal(new Thickness(12, 6), button.Padding);
        Assert.Equal(typeof(Wcl.Controls.WclButton), button.StyleKey);

        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(panel.Children[2]);
        Assert.Equal("Editable", textBox.Text);
        Assert.Equal(typeof(TextBox), textBox.StyleKey);
        Assert.Equal(240d, textBox.Width);
    }

    [Fact]
    public void BuildsGridDefinitionsAndAttachedChildPlacement()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="2*" />
                    </Grid.RowDefinitions>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="120" />
                        <ColumnDefinition Width="*" />
                    </Grid.ColumnDefinitions>
                    <TextBlock Text="Header" Grid.Row="0" Grid.Column="0" />
                    <Button Content="Main" Grid.Row="1" Grid.Column="1" Grid.ColumnSpan="1" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var grid = Assert.IsType<Grid>(window.Content);

        Assert.Equal(2, grid.RowDefinitions.Count);
        Assert.True(grid.RowDefinitions[0].Height.IsAuto);
        Assert.True(grid.RowDefinitions[1].Height.IsStar);
        Assert.Equal(2, grid.RowDefinitions[1].Height.Value);
        Assert.Equal(2, grid.ColumnDefinitions.Count);
        Assert.Equal(120, grid.ColumnDefinitions[0].Width.Value);
        Assert.True(grid.ColumnDefinitions[1].Width.IsStar);

        var header = Assert.IsType<TextBlock>(grid.Children[0]);
        Assert.Equal(0, Grid.GetRow(header));
        Assert.Equal(0, Grid.GetColumn(header));
        var main = Assert.IsAssignableFrom<Button>(grid.Children[1]);
        Assert.Equal(1, Grid.GetRow(main));
        Assert.Equal(1, Grid.GetColumn(main));
        Assert.Equal(1, Grid.GetColumnSpan(main));
    }

    [Fact]
    public void RuntimeBuilderUsesWclGridForMeasureAndArrange()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid RowSpacing="5" ColumnSpacing="10">
                    <Grid.RowDefinitions>
                        <RowDefinition Height="30" />
                        <RowDefinition Height="*" MinHeight="40" />
                    </Grid.RowDefinitions>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="100" />
                        <ColumnDefinition Width="*" MinWidth="120" MaxWidth="400" />
                    </Grid.ColumnDefinitions>
                    <TextBlock Text="Header" Grid.Row="0" Grid.Column="0" />
                    <Button Content="Main" Grid.Row="1" Grid.Column="1" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        Assert.True(presenter.ClipToBounds);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        Assert.Equal(5, grid.RowSpacing);
        Assert.Equal(10, grid.ColumnSpacing);
        Assert.Equal(40, grid.RowDefinitions[1].MinHeight);
        Assert.Equal(120, grid.ColumnDefinitions[1].MinWidth);
        Assert.Equal(400, grid.ColumnDefinitions[1].MaxWidth);

        presenter.Measure(new Size(400, 200));
        presenter.Arrange(new Rect(0, 0, 400, 200));

        Assert.Equal(100, grid.ColumnDefinitions[0].ActualWidth);
        Assert.Equal(290, grid.ColumnDefinitions[1].ActualWidth);
        Assert.Equal(30, grid.RowDefinitions[0].ActualHeight);
        Assert.Equal(165, grid.RowDefinitions[1].ActualHeight);
        var header = Assert.IsAssignableFrom<FrameworkElement>(grid.Children[0]);
        var main = Assert.IsAssignableFrom<FrameworkElement>(grid.Children[1]);
        Assert.Equal(new WclRect(0, 0, 100, 30), header.LayoutSlot);
        Assert.Equal(new WclRect(110, 35, 290, 165), main.LayoutSlot);
        Assert.IsType<TextBlock>(presenter.Children[0]);
        Assert.IsAssignableFrom<Button>(presenter.Children[1]);

        // A host resize must trigger a fresh WCL measure/arrange pass, not reuse
        // the Star allocation from the previous 400px-wide pass.
        presenter.Measure(new Size(200, 120));
        presenter.Arrange(new Rect(0, 0, 200, 120));
        Assert.Equal(120, grid.ColumnDefinitions[1].ActualWidth);
        Assert.Equal(85, grid.RowDefinitions[1].ActualHeight);
        Assert.Equal(new WclRect(110, 35, 120, 85), main.LayoutSlot);
        Assert.True(presenter.ClipToBounds);

        // MinWidth is a track constraint, not permission to shrink below 120px.
        // The layout may overflow the viewport, while the root presenter clips pixels.
        presenter.Measure(new Size(80, 80));
        presenter.Arrange(new Rect(0, 0, 80, 80));
        Assert.Equal(120, grid.ColumnDefinitions[1].ActualWidth);
        Assert.Equal(new WclRect(110, 35, 120, 45), main.LayoutSlot);
        Assert.True(main.LayoutSlot.X + main.LayoutSlot.Width > 80);
        Assert.True(presenter.ClipToBounds);
    }

    [Fact]
    public void RuntimeGridMeasuresAutoRowStarColumnTextAtAvailableWidth()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="*" />
                    </Grid.RowDefinitions>
                    <StackPanel Grid.Row="0" Orientation="Vertical" Spacing="8" Margin="16">
                        <TextBlock Text="Responsive layout" />
                        <TextBlock TextWrapping="Wrap"
                            Text="Resize the window to a narrow width. This paragraph should reflow inside the available Grid column instead of continuing beyond the right edge. The WCL layout tree is measured again when the host size changes." />
                    </StackPanel>
                    <Border Grid.Row="1" Margin="16" Padding="12">
                        <TextBlock TextWrapping="Wrap"
                            Text="The lower region occupies the remaining star-sized row. Its text also wraps to the current available width." />
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var header = Assert.IsType<WclStackPanel>(grid.VisualChildren[0]);
        var heading = Assert.IsAssignableFrom<WclTextBlock>(header.VisualChildren[0]);
        var paragraph = Assert.IsAssignableFrom<WclTextBlock>(header.VisualChildren[1]);
        var lowerRegion = Assert.IsAssignableFrom<WclBorder>(grid.VisualChildren[1]);

        presenter.Measure(new Size(640, 360));
        presenter.Arrange(new Rect(0, 0, 640, 360));
        var wideHeight = grid.RowDefinitions[0].ActualHeight;
        Assert.True(wideHeight > 0);
        Assert.True(heading.LayoutSlot.Height > 0);
        Assert.True(paragraph.LayoutSlot.Height > 0);
        var nativeHeading = Assert.IsType<TextBlock>(heading.GetType().GetProperty("NativeControl")!.GetValue(heading));
        var nativeParagraph = Assert.IsType<TextBlock>(paragraph.GetType().GetProperty("NativeControl")!.GetValue(paragraph));
        var nativeLowerRegion = Assert.IsType<Border>(lowerRegion.GetType().GetProperty("NativeControl")!.GetValue(lowerRegion));
        Assert.True(nativeHeading.Bounds.Height > 0);
        Assert.True(nativeParagraph.Bounds.Height > 0);
        // Compare runtime slots here: native Bounds belong to different presenters
        // unless explicitly transformed into a shared visual coordinate space.
        Assert.True(lowerRegion.LayoutSlot.Y >= header.LayoutSlot.Y + header.LayoutSlot.Height,
            $"Grid children overlap: header={header.LayoutSlot}, lower={lowerRegion.LayoutSlot}.");

        presenter.Measure(new Size(240, 360));
        presenter.Arrange(new Rect(0, 0, 240, 360));
        var narrowHeight = grid.RowDefinitions[0].ActualHeight;

        Assert.True(narrowHeight > wideHeight,
            $"Expected the Auto row to grow when text wraps: wide={wideHeight}, narrow={narrowHeight}.");
        Assert.True(paragraph.DesiredSize.Height > 0);
        Assert.True(lowerRegion.LayoutSlot.Y >= header.LayoutSlot.Y + header.LayoutSlot.Height,
            $"Grid children overlap after resize: header={header.LayoutSlot}, lower={lowerRegion.LayoutSlot}.");
        Assert.Equal(240, grid.LayoutSlot.Width);
    }

    [Fact]
    public void ResponsiveLayoutWindowArrangesNestedPresenterAndKeepsMarginSingleApplied()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Samples", "ResponsiveLayout.xaml");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.ParseFile(path));
        var layoutPasses = 0;
        window.LayoutUpdated += (_, _) => layoutPasses++;

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
            var stack = Assert.IsType<WclStackPanel>(grid.VisualChildren[0]);
            var nativeStack = Assert.IsType<WclRenderPresenter>(presenter.Children[0]);
            var paragraph = Assert.IsAssignableFrom<WclTextBlock>(stack.VisualChildren[1]);
            var nativeParagraph = Assert.IsType<TextBlock>(nativeStack.Children[1]);
            var lowerRegion = Assert.IsType<Border>(presenter.Children[1]);
            var lowerRuntime = Assert.IsAssignableFrom<WclBorder>(grid.VisualChildren[1]);

            Assert.True(nativeStack.Bounds.Width > 0 && nativeStack.Bounds.Height > 0,
                $"Nested presenter was not arranged: {nativeStack.Bounds}.");
            Assert.Equal(window.ClientSize.Width, nativeStack.Bounds.Width);
            Assert.Equal(window.ClientSize.Height, nativeStack.Bounds.Height);
            Assert.True(nativeParagraph.Bounds.Width > 0 && nativeParagraph.Bounds.Height > 0);
            var paragraphOrigin = nativeParagraph.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(paragraphOrigin);
            Assert.True(lowerRegion.Bounds.Y >= paragraphOrigin!.Value.Y + nativeParagraph.Bounds.Height,
                $"Native controls overlap in presenter coordinates: paragraph={paragraphOrigin.Value}, height={nativeParagraph.Bounds.Height}, lower={lowerRegion.Bounds}.");
            Assert.Equal(default, lowerRegion.Margin);

            var wideParagraphHeight = nativeParagraph.Bounds.Height;
            var previousPasses = layoutPasses;
            window.Width = 240;
            window.Height = 360;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.True(layoutPasses > previousPasses,
                "Changing Window size should schedule another completed layout pass.");
            Assert.Equal(240, window.ClientSize.Width);
            Assert.True(nativeStack.Bounds.Width > 0 && nativeStack.Bounds.Height > 0,
                $"Nested presenter lost its bounds after resize: {nativeStack.Bounds}.");
            Assert.Equal(window.ClientSize.Width, nativeStack.Bounds.Width);
            Assert.Equal(window.ClientSize.Height, nativeStack.Bounds.Height);
            Assert.True(nativeParagraph.Bounds.Height > wideParagraphHeight,
                $"Expected wrapped paragraph height to grow after narrowing: wide={wideParagraphHeight}, narrow={nativeParagraph.Bounds.Height}.");
            Assert.True(paragraph.DesiredSize.Width <= 208,
                $"WCL paragraph should be measured at the narrow viewport width, got {paragraph.DesiredSize.Width}.");
            Assert.True(grid.RowDefinitions[1].ActualHeight > 0,
                "The lower Star row must retain a positive viewport allocation after the Auto row wraps.");
            var narrowParagraphOrigin = nativeParagraph.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(narrowParagraphOrigin);
            Assert.True(lowerRegion.Bounds.Y >= narrowParagraphOrigin!.Value.Y + nativeParagraph.Bounds.Height,
                $"Native controls overlap after resize in presenter coordinates: paragraph={narrowParagraphOrigin.Value}, height={nativeParagraph.Bounds.Height}, lower={lowerRegion.Bounds}.");
            Assert.Equal(default, lowerRegion.Margin);
            Assert.Equal(lowerRuntime.ArrangedRect.X, lowerRegion.Bounds.X);
            Assert.Equal(lowerRuntime.ArrangedRect.Y, lowerRegion.Bounds.Y);
            Assert.Equal(lowerRuntime.ArrangedRect.Width, lowerRegion.Bounds.Width);
            Assert.Equal(lowerRuntime.ArrangedRect.Height, lowerRegion.Bounds.Height);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void RuntimeLayoutInvalidationSchedulesAvaloniaMeasureAgain()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="100" />
                    </Grid.ColumnDefinitions>
                    <Button Content="Before" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<FrameworkElement>(grid.Children[0]);

        presenter.Measure(new Size(300, 120));
        presenter.Arrange(new Rect(0, 0, 300, 120));
        Assert.True(presenter.IsMeasureValid);
        Assert.True(presenter.IsArrangeValid);

        button.Margin = new WclThickness(8);

        Assert.False(button.IsMeasureValid);
        Assert.False(grid.IsMeasureValid);
        Assert.False(presenter.IsMeasureValid);
    }

    [Fact]
    public void RuntimeTextBlockAndFrameworkStateSynchronizeWithAvalonia()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid IsEnabled="False">
                    <TextBlock Text="Before" IsEnabled="False" Opacity="0.5" Visibility="Hidden" />
                    <Button Content="Run" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        Assert.False(presenter.RuntimeRoot.IsEnabled);
        Assert.False(presenter.IsEnabled);
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeText = Assert.IsType<TextBlock>(presenter.Children[0]);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[1]);
        var nativeButton = Assert.IsAssignableFrom<global::Avalonia.Controls.Button>(presenter.Children[1]);

        Assert.Equal("Before", nativeText.Text);
        Assert.False(nativeText.IsEnabled);
        Assert.Equal(0.5, nativeText.Opacity);
        Assert.False(nativeText.IsVisible);

        runtimeText.Text = "After";
        runtimeText.IsEnabled = true;
        runtimeButton.IsEnabled = false;
        runtimeButton.Opacity = 0.25;

        Assert.Equal("After", nativeText.Text);
        Assert.True(nativeText.IsEnabled);
        Assert.False(nativeButton.IsEnabled);
        Assert.Equal(0.25, nativeButton.Opacity);
    }

    [Fact]
    public void RuntimeBuilderBindsTextBlockToInheritedDataContextAndPropertyChanges()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><StackPanel><TextBlock Text="{Binding Title}" /></StackPanel></Window>""";
        var model = new BindingTestModel("Initial title"); var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content); var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]); var nativeText = Assert.IsType<TextBlock>(presenter.Children[0]);
        Assert.Equal("Initial title", runtimeText.Text); Assert.Equal("Initial title", nativeText.Text); model.Title = "Updated title"; Assert.Equal("Updated title", nativeText.Text);
        presenter.RuntimeRoot.DataContext = new BindingTestModel("Replacement context"); Assert.Equal("Replacement context", nativeText.Text);
    }
    [Fact]
    public void RuntimeBuilderStringFormatFormatsNumericUpdatesAndNullValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="{Binding OptionalNumber, StringFormat=Number: {0:D3}}" />
                </StackPanel>
            </Window>
            """;
        var model = new NullableBindingModel { OptionalNumber = 7 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var number = Assert.IsType<TextBlock>(presenter.Children[0]);

        Assert.Equal("Number: 007", number.Text);
        model.OptionalNumber = 42;
        Assert.Equal("Number: 042", number.Text);
        model.OptionalNumber = null;
        Assert.Equal("Number: ", number.Text);
    }

    [Fact]
    public void RuntimeBuilderTwoWayTextBindingWritesEmptyTextToNullableSourceAsNull()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBox Text="{Binding OptionalNumber, Mode=TwoWay}" />
                </StackPanel>
            </Window>
            """;
        var model = new NullableBindingModel { OptionalNumber = 42 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[0]);

        textBox.Text = string.Empty;
        Assert.Null(model.OptionalNumber);
    }

    [Fact]
    public void RuntimeBuilderOneTimeBindingCapturesInitialDataContextValue()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="{Binding Title, Mode=OneTime}" />
                </StackPanel>
            </Window>
            """;
        var model = new BindingTestModel("Initial snapshot");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var target = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);
        var native = Assert.IsType<TextBlock>(presenter.Children[0]);

        Assert.Equal("Initial snapshot", target.Text);
        Assert.Equal("Initial snapshot", native.Text);
        model.Title = "Changed source";
        Assert.Equal("Initial snapshot", target.Text);
        Assert.Equal("Initial snapshot", native.Text);

        presenter.RuntimeRoot.DataContext = new BindingTestModel("Replacement context");
        Assert.Equal("Initial snapshot", target.Text);
        Assert.Equal("Initial snapshot", native.Text);
    }

    [Theory]
    [InlineData("ItemsControl")]
    [InlineData("ListView")]
    [InlineData("ComboBox")]
    public void RuntimeItemTemplateInstancesAreDisposedWhenItemsOrTemplateChanges(string controlType)
    {
        var first = new TrackedTemplateItem("first");
        var second = new TrackedTemplateItem("second");
        var items = new ObservableCollection<TrackedTemplateItem> { first, second };
        var source = new ItemTemplateCollectionModel(items);
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <{{controlType}} ItemsSource="{Binding Items}">
                        <{{controlType}}.ItemTemplate>
                            <DataTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="ItemWidthStates">
                                            <VisualState x:Name="Compact">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                                <VisualState.Setters><Setter Target="ItemContent.Margin" Value="4" /></VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="Expanded">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="250" /></VisualState.StateTriggers>
                                                <VisualState.Setters><Setter Target="ItemContent.Margin" Value="16" /></VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                    <Border x:Name="ItemContent"><TextBlock Text="{Binding Name}" /></Border>
                                </Border>
                            </DataTemplate>
                        </{{controlType}}.ItemTemplate>
                    </{{controlType}}>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), source);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeControl = presenter.RuntimeRoot.VisualChildren[0];
        var template = runtimeControl switch
        {
            Wcl.Runtime.WclItemsControl value => value.ItemTemplate,
            Wcl.Runtime.WclListView value => value.ItemTemplate,
            Wcl.Runtime.WclComboBox value => value.ItemTemplate,
            _ => null
        };
        Assert.NotNull(template);

        try
        {
            var firstVisual = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(template!.Build(first));
            var secondVisual = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(template.Build(second));
            var firstContent = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(firstVisual.VisualChildren));
            var secondContent = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(secondVisual.VisualChildren));
            var firstText = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(firstContent.VisualChildren));
            var secondText = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(secondContent.VisualChildren));
            var firstGroup = Assert.Single(WclVisualStateManager.GetVisualStateGroups(firstVisual).Groups);
            var secondGroup = Assert.Single(WclVisualStateManager.GetVisualStateGroups(secondVisual).Groups);
            Assert.Equal("first", firstText.Text);
            Assert.Equal("second", secondText.Text);
            Assert.Equal(2, first.ActiveSubscriptions); // ItemsSource observer + generated TextBlock binding.
            Assert.Equal(2, second.ActiveSubscriptions);

            firstVisual.Measure(new WclSize(300, 120));
            firstVisual.Arrange(new WclRect(0, 0, 300, 120));
            secondVisual.Measure(new WclSize(200, 120));
            secondVisual.Arrange(new WclRect(0, 0, 200, 120));
            Assert.Equal("Expanded", firstGroup.CurrentState?.Name);
            Assert.Equal("Compact", secondGroup.CurrentState?.Name);
            Assert.Equal(new WclThickness(16), firstContent.Margin);
            Assert.Equal(new WclThickness(4), secondContent.Margin);

            firstVisual.Measure(new WclSize(180, 120));
            firstVisual.Arrange(new WclRect(0, 0, 180, 120));
            Assert.Equal("Compact", firstGroup.CurrentState?.Name);
            Assert.Equal("Compact", secondGroup.CurrentState?.Name);
            Assert.Equal(new WclThickness(4), firstContent.Margin);
            Assert.Equal(new WclThickness(4), secondContent.Margin);

            // The current native adapter rebuilds the entire Items collection for a new
            // Runtime snapshot, so all generated visuals from the old snapshot are retired.
            items.Remove(first);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, first.ActiveSubscriptions);
            Assert.Equal(1, second.ActiveSubscriptions); // The surviving item still belongs to ItemsSource.

            var replacementVisual = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(template.Build(second));
            var replacementContent = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(replacementVisual.VisualChildren));
            var replacementText = Assert.IsAssignableFrom<WclTextBlock>(Assert.Single(replacementContent.VisualChildren));
            Assert.Equal("second", replacementText.Text);
            Assert.Equal(2, second.ActiveSubscriptions);

            SetItemTemplate(runtimeControl, null);
            Assert.Equal(1, second.ActiveSubscriptions);
            SetItemTemplate(runtimeControl, template);
            _ = template.Build(second);
            Assert.Equal(2, second.ActiveSubscriptions);

            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(0, first.ActiveSubscriptions);
            Assert.Equal(0, second.ActiveSubscriptions);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void SetItemTemplate(Wcl.Runtime.UIElement element, WclDataTemplate? template)
    {
        switch (element)
        {
            case Wcl.Runtime.WclItemsControl itemsControl: itemsControl.ItemTemplate = template; break;
            case Wcl.Runtime.WclListView listView: listView.ItemTemplate = template; break;
            case Wcl.Runtime.WclComboBox comboBox: comboBox.ItemTemplate = template; break;
            default: throw new InvalidOperationException($"Unexpected item control '{element.GetType().Name}'.");
        }
    }

    private sealed class ItemTemplateCollectionModel(ObservableCollection<TrackedTemplateItem> items)
    {
        public ObservableCollection<TrackedTemplateItem> Items { get; } = items;
    }

    private sealed class TrackedTemplateItem(string name) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public string Name { get; } = name;
        public int ActiveSubscriptions { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _propertyChanged += value;
                ActiveSubscriptions++;
            }
            remove
            {
                _propertyChanged -= value;
                ActiveSubscriptions--;
            }
        }
    }

    [Fact]
    public void RuntimeBuilderOneTimeBindingInsideDataTemplateInitializesAfterParentingIncludingLateContent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button>
                        <Button.ContentTemplate>
                        <DataTemplate>
                            <TextBlock Text="{Binding DisplayName, Mode=OneTime}" />
                        </DataTemplate>
                        </Button.ContentTemplate>
                    </Button>
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);

        button.Content = new CustomerModel("Initial data-template snapshot");
        var nativeText = Assert.IsType<TextBlock>(nativeButton.Content);
        Assert.Equal("Initial data-template snapshot", nativeText.Text);

        ((CustomerModel)button.Content!).DisplayName = "Changed after template creation";
        Assert.Equal("Initial data-template snapshot", nativeText.Text);

        button.Content = new CustomerModel("Late data-template snapshot");
        var lateNativeText = Assert.IsType<TextBlock>(nativeButton.Content);
        Assert.Equal("Late data-template snapshot", lateNativeText.Text);
        ((CustomerModel)button.Content!).DisplayName = "Changed after late template creation";
        Assert.Equal("Late data-template snapshot", lateNativeText.Text);
    }

    [Fact]
    public void RuntimeBuilderOneTimeBindingHonorsFallbackAndTargetNullValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="{Binding Missing, Mode=OneTime, FallbackValue=Fallback snapshot}" />
                    <TextBlock Text="{Binding NullTitle, Mode=OneTime, TargetNullValue=Null snapshot}" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new NullBindingModel());
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var first = Assert.IsType<TextBlock>(presenter.Children[0]);
        var second = Assert.IsType<TextBlock>(presenter.Children[1]);

        Assert.Equal("Fallback snapshot", first.Text);
        Assert.Equal("Null snapshot", second.Text);
    }

    [Fact]
    public void RuntimeBuilderOneTimeElementNameBindingResolvesForwardReferenceOnce()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel>
                    <TextBlock Text="{Binding Text, Mode=OneTime, ElementName=Source}" />
                    <TextBlock x:Name="Source" Text="Forward source" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var target = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);
        var source = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[1]);

        Assert.Equal("Forward source", target.Text);
        source.Text = "Changed source";
        Assert.Equal("Forward source", target.Text);
    }

    [Fact]
    public void RuntimeBuilderOneTimeRelativeSourceWaitsForVisualTreeAndDoesNotTrackChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Opacity="0.25">
                    <StackPanel>
                        <TextBlock Text="{Binding Opacity, Mode=OneTime, RelativeSource={RelativeSource FindAncestor, AncestorType=Grid}}" />
                    </StackPanel>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var gridPresenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(gridPresenter.RuntimeRoot);
        var stackPresenter = Assert.IsType<WclRenderPresenter>(gridPresenter.Children[0]);
        var target = Assert.IsAssignableFrom<WclTextBlock>(stackPresenter.RuntimeRoot.VisualChildren[0]);

        Assert.Equal("0.25", target.Text);
        grid.Opacity = 0.75;
        Assert.Equal("0.25", target.Text);
    }

    [Fact]
    public void RuntimeBuilderTracksNestedBindingPropertiesAndIntermediateReplacement()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Customer.DisplayName}" /></Window>""";
        var model = new NestedBindingModel(new CustomerModel("First"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeText = Assert.IsType<TextBlock>(window.Content);
        Assert.Equal("First", nativeText.Text);

        var originalCustomer = model.Customer!;
        originalCustomer.DisplayName = "Updated";
        Assert.Equal("Updated", nativeText.Text);

        model.Customer = new CustomerModel("Replacement");
        Assert.Equal("Replacement", nativeText.Text);
        originalCustomer.DisplayName = "Detached old object";
        Assert.Equal("Replacement", nativeText.Text);
        model.Customer!.DisplayName = "After replacement";
        Assert.Equal("After replacement", nativeText.Text);
    }

    [Fact]
    public void RuntimeBindingHandlesNullIntermediateObjectsAndReattachment()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Customer.DisplayName}" /></Window>""";
        var model = new NestedBindingModel(null);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeText = Assert.IsType<TextBlock>(window.Content);
        Assert.Equal(string.Empty, nativeText.Text);
        model.Customer = new CustomerModel("Attached later");
        Assert.Equal("Attached later", nativeText.Text);
    }

    private sealed class NestedBindingModel(CustomerModel? customer) : System.ComponentModel.INotifyPropertyChanged
    {
        private CustomerModel? _customer = customer;
        public CustomerModel? Customer
        {
            get => _customer;
            set { if (ReferenceEquals(_customer, value)) return; _customer = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Customer))); }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class CustomerModel(string displayName) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _displayName = displayName;
        public string DisplayName
        {
            get => _displayName;
            set { if (_displayName == value) return; _displayName = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(DisplayName))); }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void RuntimeBuilderResolvesElementNameAndTracksNamedElementChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel>
                    <TextBlock Text="{Binding Text, ElementName=Source}" />
                    <TextBlock x:Name="Source" Text="Initial" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var target = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);
        var source = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[1]);
        Assert.Equal("Initial", target.Text);
        source.Text = "Changed source";
        Assert.Equal("Changed source", target.Text);
    }

    [Fact]
    public void RuntimeBuilderRejectsElementNameReferenceToWindowRoot()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" x:Name="Root">
                <TextBlock Text="{Binding Name, ElementName=Root}" />
            </Window>
            """;
        var document = WclXamlParser.Parse(xaml);
        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(document));
        Assert.Contains("Window root 'Root'", exception.Message);
    }

    [Fact]
    public void RuntimeBuilderResolvesRelativeSourceAncestorAndTracksItsChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Opacity="0.25">
                    <StackPanel>
                        <TextBlock Text="{Binding Opacity, RelativeSource={RelativeSource FindAncestor, AncestorType=Grid}}" />
                    </StackPanel>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var gridPresenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(gridPresenter.RuntimeRoot);
        var stackPresenter = Assert.IsType<WclRenderPresenter>(gridPresenter.Children[0]);
        var target = Assert.IsAssignableFrom<WclTextBlock>(stackPresenter.RuntimeRoot.VisualChildren[0]);
        Assert.Equal("0.25", target.Text);
        grid.Opacity = 0.75;
        Assert.Equal("0.75", target.Text);
    }

    [Fact]
    public void RuntimeBuilderBindsWindowTitleAndDetachesOnClose()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding Title}">
                <Grid>
                    <TextBlock Text="Window title binding" />
                </Grid>
            </Window>
            """;
        var model = new BindingTestModel("Initial window title");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);

        Assert.Equal("Initial window title", window.Title);
        model.Title = "Updated window title";
        Assert.Equal("Updated window title", window.Title);

        window.Close();
        model.Title = "Changed after close";
        Assert.Equal("Updated window title", window.Title);
    }

    [Fact]
    public void RuntimeBuilderSupportsOneTimeWindowTitleBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding Title, Mode=OneTime}">
                <Grid />
            </Window>
            """;
        var model = new BindingTestModel("Initial snapshot title");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);

        Assert.Equal("Initial snapshot title", window.Title);
        model.Title = "Changed after snapshot";
        Assert.Equal("Initial snapshot title", window.Title);
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderRejectsWindowTitleTwoWayBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding Title, Mode=TwoWay}">
                <Grid />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new BindingTestModel("Title")));
        Assert.Contains("TwoWay binding is not supported", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsWindowTitleBindingWithoutRootVisual()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding Title}" />
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new BindingTestModel("Title")));
        Assert.Contains("requires a Runtime root visual element", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsWindowRootElementNameAsWindowTitleBindingSource()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Name="RootWindow"
                    Title="{Binding Title, ElementName=RootWindow}">
                <Grid />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("cannot target the Window root", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsRelativeSourceWindowTitleBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding Opacity, RelativeSource={RelativeSource FindAncestor, AncestorType=Grid}}">
                <Grid />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("not RelativeSource FindAncestor", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderSupportsElementNameWindowTitleBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Title="{Binding Text, ElementName=TitleSource}">
                <Grid>
                    <TextBlock x:Name="TitleSource" Text="Initial element title" />
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsAssignableFrom<WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.Equal("Initial element title", window.Title);
        textBlock.Text = "Updated element title";
        Assert.Equal("Updated element title", window.Title);
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderBindsButtonContentAndTracksSourceChanges()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Button Content="{Binding Title}" /></Window>""";
        var model = new BindingTestModel("Initial button content");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(window.Content);
        Assert.Equal("Initial button content", Assert.IsType<TextBlock>(nativeButton.Content).Text);

        model.Title = "Updated button content";
        Assert.Equal("Updated button content", Assert.IsType<TextBlock>(nativeButton.Content).Text);

    }

    [Fact]
    public void RuntimeBuilderBindsBorderContentAndTracksSourceChanges()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Border Content="{Binding Title}" /></Window>""";
        var model = new BindingTestModel("Initial border content");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeBorder = Assert.IsType<Border>(window.Content);
        Assert.Equal("Initial border content", Assert.IsType<TextBlock>(nativeBorder.Child).Text);
        model.Title = "Updated border content";
        Assert.Equal("Updated border content", Assert.IsType<TextBlock>(nativeBorder.Child).Text);
    }

    [Fact]
    public void RuntimeBuilderBindsContentPresenterContent()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><ContentPresenter Content="{Binding Title}" /></Window>""";
        var model = new BindingTestModel("Initial presenter content");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeHost = Assert.IsType<Border>(window.Content);
        Assert.Equal("Initial presenter content", Assert.IsType<TextBlock>(nativeHost.Child).Text);
        model.Title = "Updated presenter content";
        Assert.Equal("Updated presenter content", Assert.IsType<TextBlock>(nativeHost.Child).Text);
    }

    [Fact]
    public void RuntimeBuilderBindsFrameworkPropertiesAndTracksSourceChanges()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Button IsEnabled="{Binding Enabled}" Opacity="{Binding Fade}" Width="{Binding ButtonWidth}" /></Window>""";
        var model = new FrameworkBindingModel { Enabled = false, Fade = 0.4, ButtonWidth = 180 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var button = Assert.IsType<Wcl.Controls.WclButton>(window.Content);
        Assert.False(button.IsEnabled);
        Assert.Equal(0.4, button.Opacity);
        Assert.Equal(180, button.Width);

        model.Enabled = true;
        model.Fade = 0.8;
        model.ButtonWidth = 240;
        Assert.True(button.IsEnabled);
        Assert.Equal(0.8, button.Opacity);
        Assert.Equal(240, button.Width);
    }

    [Fact]
    public void RuntimeBuilderRejectsInvalidBindingConversionsWithSourceLocations()
    {
        static WclException BuildFailure(string element, string property, object value)
        {
            var xaml = $"<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><{element} {property}=\"{{Binding Value}}\" /></Window>";
            return Assert.Throws<WclException>(() =>
                new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new { Value = value }));
        }

        var invalidBoolean = BuildFailure("Button", "IsEnabled", "enabled");
        Assert.Contains("Binding value for 'IsEnabled' must be a Boolean", invalidBoolean.Message, StringComparison.Ordinal);
        Assert.True(invalidBoolean.Location.Line > 0);

        var invalidEnum = BuildFailure("Button", "HorizontalAlignment", "Middleish");
        Assert.Contains("Binding value for 'HorizontalAlignment' must be a defined WclHorizontalAlignment", invalidEnum.Message, StringComparison.Ordinal);
        Assert.True(invalidEnum.Location.Line > 0);

        var invalidSize = BuildFailure("Button", "Width", "wide");
        Assert.Contains("Binding value for 'Width' must be Auto or a finite non-negative number", invalidSize.Message, StringComparison.Ordinal);

        var invalidThickness = BuildFailure("Border", "Margin", "1, nope");
        Assert.Contains("Binding value for 'Margin' must be a WclThickness", invalidThickness.Message, StringComparison.Ordinal);
        Assert.True(invalidThickness.Location.Line > 0);

        var invalidTypedThickness = BuildFailure("Border", "Padding", new WclThickness(-1));
        Assert.Contains("Binding value for 'Padding' must be a WclThickness with finite non-negative sides", invalidTypedThickness.Message, StringComparison.Ordinal);

        var invalidPoint = BuildFailure("Border", "RenderTransformOrigin", new WclPoint(0.5, double.NaN));
        Assert.Contains("Binding value for 'RenderTransformOrigin' must be a WclPoint with finite coordinates", invalidPoint.Message, StringComparison.Ordinal);

        var invalidOpacity = BuildFailure("Button", "Opacity", 1.5);
        Assert.Contains("Binding value for 'Opacity' must be a finite number between zero and one", invalidOpacity.Message, StringComparison.Ordinal);

        var invalidIndex = BuildFailure("ComboBox", "SelectedIndex", "first");
        Assert.Contains("Binding value for 'SelectedIndex' must be an integer", invalidIndex.Message, StringComparison.Ordinal);

        var invalidNullableBoolean = BuildFailure("CheckBox", "IsChecked", "sometimes");
        Assert.Contains("Binding value for 'IsChecked' must be Boolean or null", invalidNullableBoolean.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderBindingConversionFailureKeepsPreviousTargetValueAndCanRecover()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Button Opacity="{Binding Fade}" /></Window>""";
        var model = new FrameworkBindingModel { Fade = 0.4 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var button = Assert.IsType<Wcl.Controls.WclButton>(window.Content);

        var exception = Assert.Throws<WclException>(() => model.Fade = 1.5);
        Assert.Contains("Binding value for 'Opacity' must be a finite number between zero and one", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0.4, button.Opacity);

        model.Fade = 0.75;
        Assert.Equal(0.75, button.Opacity);
    }

    [Fact]
    public void RuntimeBuilderMaterializesFrameworkBindingsForPanelsAndBorder()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><StackPanel Width="{Binding PanelWidth}"><Border Width="{Binding BorderWidth}" /></StackPanel></Window>""";
        var model = new PanelBorderBindingModel { PanelWidth = 320, BorderWidth = 140 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        Assert.Equal(320, presenter.RuntimeRoot.Width);
        var border = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        Assert.Equal(140, border.Width);

        model.PanelWidth = 400;
        model.BorderWidth = 200;
        Assert.Equal(400, presenter.RuntimeRoot.Width);
        Assert.Equal(200, border.Width);
    }

    [Fact]
    public void RuntimeBuilderMirrorsBoundRootAlignmentToNativeControl()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><Border HorizontalAlignment="{Binding Horizontal}" /></Window>""";
        var model = new RootAlignmentBindingModel { Horizontal = WclHorizontalAlignment.Left };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeBorder = Assert.IsType<Border>(window.Content);
        Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Left, nativeBorder.HorizontalAlignment);

        model.Horizontal = WclHorizontalAlignment.Right;
        Assert.Equal(global::Avalonia.Layout.HorizontalAlignment.Right, nativeBorder.HorizontalAlignment);
    }

    [Fact]
    public void RuntimeBuilderBindsTextBoxTextToDataContext()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Name}" /></Window>""";
        var model = new BindingTestModel("Ignored") { Name = "Bound name" }; var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        Assert.Equal("Bound name", Assert.IsType<Wcl.Controls.WclTextBox>(window.Content).Text);
    }
    [Fact]
    public void RuntimeBuilderSynchronizesTwoWayTextBoxBindingInBothDirections()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Name, Mode=TwoWay}" /></Window>""";
        var model = new TwoWayBindingModel("Initial");
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(window.Content);
        Assert.Equal("Initial", nativeTextBox.Text);

        nativeTextBox.Text = "Edited in view";
        Assert.Equal("Edited in view", model.Name);

        model.Name = "Updated in model";
        Assert.Equal("Updated in model", nativeTextBox.Text);
    }

    [Fact]
    public void RuntimeBuilderStringFormatUsesCurrentCultureForOneWayText()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding OptionalNumber, StringFormat=Number: {0:F2}}" />
            </Window>
            """;
        var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            var model = new NullableBindingModel { OptionalNumber = 1234 };
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var text = Assert.IsType<TextBlock>(window.Content);

            Assert.Equal("Number: 1234,00", text.Text);
            window.Close();
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void RuntimeBuilderRejectsStringFormatOnTwoWayTextBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBox Text="{Binding Amount, Mode=TwoWay, StringFormat=Amount: {0:N2}}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new NullableBindingModel { OptionalNumber = 12 }));

        Assert.Contains("StringFormat cannot be used with TwoWay Binding", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsTwoWayBindingOnUnsupportedTargets()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="{Binding Name, Mode=TwoWay}" /></Window>""";
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new TwoWayBindingModel("Initial")));
        Assert.Contains("Text", exception.Message);
        Assert.Contains("TextBlock", exception.Message);
    }

    [Fact]
    public void RuntimeBuilderReportsFatalBuildFailureAndStillThrowsOriginalException()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock UnknownProperty="value" /></Window>""";
        var sink = new TestRuntimeDiagnosticSink();
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(diagnosticSink: sink).BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.RuntimeBuildFailed, diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Same(exception, diagnostic.Exception);
        Assert.Equal(nameof(WclRenderBuilder.BuildRuntimeWindow), diagnostic.Operation);
        Assert.NotNull(diagnostic.SourceLocation);
    }

    [Fact]
    public void ThrowingBuildDiagnosticSinkDoesNotReplaceOriginalBuildException()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock UnknownProperty="value" /></Window>""";

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(diagnosticSink: new ThrowingBuildDiagnosticSink())
                .BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("UnknownProperty", exception.Message);
    }

    [Fact]
    public void RuntimeBuilderForwardsBindingDiagnosticsToHostSink()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Count, Mode=TwoWay}" /></Window>""";
        var model = new NumericTwoWayBindingModel(12);
        var sink = new TestRuntimeDiagnosticSink();
        var window = new WclRenderBuilder(diagnosticSink: sink).BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(window.Content);

        textBox.Text = "not a number";

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code);
        Assert.Equal("Count", diagnostic.Path);
        Assert.StartsWith("line 1, column ", diagnostic.SourceLocation);
        Assert.Equal(12, model.Count);
    }

    [Fact]
    public void RuntimeBuilderIgnoresInvalidIntermediateTwoWayScalarEdits()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Count, Mode=TwoWay}" /></Window>""";
        var model = new NumericTwoWayBindingModel(12);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(window.Content);

        textBox.Text = "";
        Assert.Equal(12, model.Count);
        textBox.Text = "not a number";
        Assert.Equal(12, model.Count);
        textBox.Text = "999999999999999999999999999999";
        Assert.Equal(12, model.Count);
        textBox.Text = "42";
        Assert.Equal(42, model.Count);
    }

    [Fact]
    public void RuntimeBuilderRejectsTwoWayBindingToReadOnlySourceProperty()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox Text="{Binding Name, Mode=TwoWay}" /></Window>""";
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new ReadOnlyTwoWayBindingModel()));
        Assert.Contains("public writable property", exception.Message);
    }

    private sealed class ThrowingBuildDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public void Report(WclRuntimeDiagnostic diagnostic) => throw new InvalidOperationException("sink failed");
    }

    private sealed class TestRuntimeDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public List<WclRuntimeDiagnostic> Diagnostics { get; } = new();
        public void Report(WclRuntimeDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    private sealed class NumericTwoWayBindingModel(int count) : System.ComponentModel.INotifyPropertyChanged
    {
        private int _count = count;
        public int Count
        {
            get => _count;
            set
            {
                if (_count == value) return;
                _count = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Count)));
            }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class ReadOnlyTwoWayBindingModel
    {
        public string Name => "Read only";
    }

    private sealed class TwoWayBindingModel(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _name = name;
        public string Name
        {
            get => _name;
            set
            {
                if (_name == value) return;
                _name = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
            }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class PanelBorderBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private double _panelWidth;
        private double _borderWidth;
        public double PanelWidth { get => _panelWidth; set { if (_panelWidth == value) return; _panelWidth = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(PanelWidth))); } }
        public double BorderWidth { get => _borderWidth; set { if (_borderWidth == value) return; _borderWidth = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(BorderWidth))); } }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class RootAlignmentBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private WclHorizontalAlignment _horizontal;
        public WclHorizontalAlignment Horizontal { get => _horizontal; set { if (_horizontal == value) return; _horizontal = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Horizontal))); } }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class FrameworkBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _enabled;
        private double _fade;
        private double _buttonWidth;
        public bool Enabled { get => _enabled; set { if (_enabled == value) return; _enabled = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Enabled))); } }
        public double Fade { get => _fade; set { if (_fade == value) return; _fade = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Fade))); } }
        public double ButtonWidth { get => _buttonWidth; set { if (_buttonWidth == value) return; _buttonWidth = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ButtonWidth))); } }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void RuntimeBuilderTracksControlBehaviorBindingsForWrappingAndThreeState()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock TextWrapping="{Binding Wrapping}" />
                    <TextBox TextWrapping="{Binding Wrapping}" AcceptsReturn="{Binding AcceptsReturn}" IsReadOnly="{Binding ReadOnly}" MaxLength="{Binding MaxLength}" />
                    <CheckBox IsThreeState="{Binding ThreeState}" />
                    <Button Padding="{Binding ButtonPadding}" />
                    <ScrollViewer VerticalScrollBarVisibility="{Binding ScrollBars}"
                                  AllowAutoHide="{Binding AllowAutoHide}" />
                </StackPanel>
            </Window>
            """;
        var model = new ControlBehaviorBindingModel
        {
            Wrapping = WclTextWrapping.NoWrap,
            AcceptsReturn = false,
            ReadOnly = false,
            MaxLength = 24,
            ThreeState = false,
            ButtonPadding = new WclThickness(2),
            ScrollBars = WclScrollBarVisibility.Auto,
            AllowAutoHide = false
        };

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsAssignableFrom<WclStackPanel>(presenter.RuntimeRoot);
        var textBlock = Assert.IsAssignableFrom<WclTextBlock>(root.VisualChildren[0]);
        var textBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[1]);
        var checkBox = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(root.VisualChildren[2]);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(root.VisualChildren[3]);
        var scrollViewer = Assert.IsAssignableFrom<Wcl.Runtime.WclScrollViewer>(root.VisualChildren[4]);
        var nativeText = Assert.IsType<TextBlock>(textBlock.GetType().GetProperty("NativeControl")!.GetValue(textBlock));
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(textBox.GetType().GetProperty("NativeControl")!.GetValue(textBox));
        var nativeCheckBox = Assert.IsType<Wcl.Controls.WclCheckBox>(checkBox.GetType().GetProperty("NativeControl")!.GetValue(checkBox));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(button.GetType().GetProperty("NativeControl")!.GetValue(button));
        var nativeScrollViewer = Assert.IsType<Wcl.Controls.WclScrollViewer>(scrollViewer.GetType().GetProperty("NativeControl")!.GetValue(scrollViewer));

        Assert.Equal(WclTextWrapping.NoWrap, textBlock.TextWrapping);
        Assert.Equal(global::Avalonia.Media.TextWrapping.NoWrap, nativeText.TextWrapping);
        Assert.False(textBox.AcceptsReturn);
        Assert.False(nativeTextBox.AcceptsReturn);
        Assert.False(textBox.IsReadOnly);
        Assert.False(nativeTextBox.IsReadOnly);
        Assert.Equal(24, textBox.MaxLength);
        Assert.Equal(24, nativeTextBox.MaxLength);
        Assert.False(checkBox.IsThreeState);
        Assert.False(nativeCheckBox.IsThreeState);
        Assert.Equal(new WclThickness(2), button.Padding);
        Assert.Equal(new global::Avalonia.Thickness(2), nativeButton.Padding);
        Assert.Equal(WclScrollBarVisibility.Auto, scrollViewer.VerticalScrollBarVisibility);
        Assert.Equal(global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, nativeScrollViewer.VerticalScrollBarVisibility);
        Assert.False(scrollViewer.AllowAutoHide);
        Assert.False(global::Avalonia.Controls.ScrollViewer.GetAllowAutoHide(nativeScrollViewer));

        model.Wrapping = WclTextWrapping.Wrap;
        model.AcceptsReturn = true;
        model.ReadOnly = true;
        model.MaxLength = 64;
        model.ThreeState = true;
        model.ButtonPadding = new WclThickness(12, 6);
        model.ScrollBars = WclScrollBarVisibility.Hidden;
        model.AllowAutoHide = true;

        Assert.Equal(WclTextWrapping.Wrap, textBlock.TextWrapping);
        Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, nativeText.TextWrapping);
        Assert.Equal(WclTextWrapping.Wrap, textBox.TextWrapping);
        Assert.Equal(global::Avalonia.Media.TextWrapping.Wrap, nativeTextBox.TextWrapping);
        Assert.True(textBox.AcceptsReturn);
        Assert.True(nativeTextBox.AcceptsReturn);
        Assert.True(textBox.IsReadOnly);
        Assert.True(nativeTextBox.IsReadOnly);
        Assert.Equal(64, textBox.MaxLength);
        Assert.Equal(64, nativeTextBox.MaxLength);
        Assert.True(checkBox.IsThreeState);
        Assert.True(nativeCheckBox.IsThreeState);
        Assert.Equal(new WclThickness(12, 6), button.Padding);
        Assert.Equal(new global::Avalonia.Thickness(12, 6), nativeButton.Padding);
        Assert.Equal(WclScrollBarVisibility.Hidden, scrollViewer.VerticalScrollBarVisibility);
        Assert.Equal(global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, nativeScrollViewer.VerticalScrollBarVisibility);
        Assert.True(scrollViewer.AllowAutoHide);
        Assert.True(global::Avalonia.Controls.ScrollViewer.GetAllowAutoHide(nativeScrollViewer));
    }

    private sealed class ControlBehaviorBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private WclTextWrapping _wrapping;
        private bool _acceptsReturn;
        private bool _readOnly;
        private int _maxLength;
        private bool _threeState;
        private WclThickness _buttonPadding;
        private WclScrollBarVisibility _scrollBars;
        private bool _allowAutoHide;
        public bool AllowAutoHide { get => _allowAutoHide; set { if (_allowAutoHide == value) return; _allowAutoHide = value; Changed(); } }
        public WclThickness ButtonPadding { get => _buttonPadding; set { if (_buttonPadding == value) return; _buttonPadding = value; Changed(); } }
        public WclScrollBarVisibility ScrollBars { get => _scrollBars; set { if (_scrollBars == value) return; _scrollBars = value; Changed(); } }
        public WclTextWrapping Wrapping { get => _wrapping; set { if (_wrapping == value) return; _wrapping = value; Changed(); } }
        public bool AcceptsReturn { get => _acceptsReturn; set { if (_acceptsReturn == value) return; _acceptsReturn = value; Changed(); } }
        public bool ReadOnly { get => _readOnly; set { if (_readOnly == value) return; _readOnly = value; Changed(); } }
        public int MaxLength { get => _maxLength; set { if (_maxLength == value) return; _maxLength = value; Changed(); } }
        public bool ThreeState { get => _threeState; set { if (_threeState == value) return; _threeState = value; Changed(); } }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }

    [Fact]
    public void RuntimeBuilderAppliesReadOnlyTextBoxLiteralAndStyleSetter()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="TextBox">
                        <Setter Property="IsReadOnly" Value="True" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox />
                    <TextBox IsReadOnly="False" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var styledTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[0]);
        var localTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[1]);
        var styledNative = Assert.IsType<Wcl.Controls.WclTextBox>(styledTextBox.GetType().GetProperty("NativeControl")!.GetValue(styledTextBox));
        var localNative = Assert.IsType<Wcl.Controls.WclTextBox>(localTextBox.GetType().GetProperty("NativeControl")!.GetValue(localTextBox));

        Assert.True(styledTextBox.IsReadOnly);
        Assert.True(styledNative.IsReadOnly);
        Assert.False(localTextBox.IsReadOnly);
        Assert.False(localNative.IsReadOnly);
    }

    [Fact]
    public void RuntimeBuilderAppliesTextBoxMaxLengthLiteralAndStyleSetter()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="TextBox">
                        <Setter Property="MaxLength" Value="36" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox />
                    <TextBox MaxLength="12" />
                    <TextBox MaxLength="0" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var styled = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[0]);
        var local = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[1]);
        var unlimited = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[2]);
        var styledNative = Assert.IsType<Wcl.Controls.WclTextBox>(styled.GetType().GetProperty("NativeControl")!.GetValue(styled));
        var localNative = Assert.IsType<Wcl.Controls.WclTextBox>(local.GetType().GetProperty("NativeControl")!.GetValue(local));
        var unlimitedNative = Assert.IsType<Wcl.Controls.WclTextBox>(unlimited.GetType().GetProperty("NativeControl")!.GetValue(unlimited));

        Assert.Equal(36, styled.MaxLength);
        Assert.Equal(36, styledNative.MaxLength);
        Assert.Equal(12, local.MaxLength);
        Assert.Equal(12, localNative.MaxLength);
        Assert.Equal(0, unlimited.MaxLength);
        Assert.Equal(0, unlimitedNative.MaxLength);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicTextBoxMaxLengthResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Int32 x:Key="StaticLimit">18</x:Int32>
                    <Style TargetType="TextBox">
                        <Setter Property="MaxLength" Value="{StaticResource StaticLimit}" />
                    </Style>
                    <Style x:Key="DynamicStyle" TargetType="TextBox">
                        <Setter Property="MaxLength" Value="{DynamicResource StyleLimit}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox />
                    <TextBox MaxLength="{StaticResource DirectLimit}" />
                    <TextBox MaxLength="{DynamicResource LiveLimit}" />
                    <TextBox Style="{StaticResource DynamicStyle}" />
                </StackPanel>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        applicationResources.Add("DirectLimit", 24);
        applicationResources.Add("LiveLimit", 32);
        applicationResources.Add("StyleLimit", 40);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var boxes = root.VisualChildren
            .Select(child => Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(child))
            .ToArray();
        var nativeBoxes = boxes.Select(box => Assert.IsType<Wcl.Controls.WclTextBox>(
            box.GetType().GetProperty("NativeControl")!.GetValue(box))).ToArray();

        Assert.Equal(new[] { 18, 24, 32, 40 }, boxes.Select(box => box.MaxLength));
        Assert.Equal(new[] { 18, 24, 32, 40 }, nativeBoxes.Select(box => box.MaxLength));

        applicationResources.Set("LiveLimit", 48);
        applicationResources.Set("StyleLimit", 56);
        Assert.Equal(new[] { 18, 24, 48, 56 }, boxes.Select(box => box.MaxLength));
        Assert.Equal(new[] { 18, 24, 48, 56 }, nativeBoxes.Select(box => box.MaxLength));

        window.Show();
        window.Close();
        applicationResources.Set("LiveLimit", 64);
        Assert.Equal(48, boxes[2].MaxLength);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicTextBoxIsReadOnlyResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Boolean x:Key="StaticReadOnly">True</x:Boolean>
                    <Style TargetType="TextBox">
                        <Setter Property="IsReadOnly" Value="{StaticResource StaticReadOnly}" />
                    </Style>
                    <Style x:Key="DynamicStyle" TargetType="TextBox">
                        <Setter Property="IsReadOnly" Value="{DynamicResource StyleReadOnly}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox />
                    <TextBox IsReadOnly="{StaticResource DirectReadOnly}" />
                    <TextBox IsReadOnly="{DynamicResource LiveReadOnly}" />
                    <TextBox Style="{StaticResource DynamicStyle}" />
                </StackPanel>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        applicationResources.Add("DirectReadOnly", false);
        applicationResources.Add("LiveReadOnly", true);
        applicationResources.Add("StyleReadOnly", false);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var boxes = root.VisualChildren
            .Select(child => Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(child))
            .ToArray();
        var nativeBoxes = boxes.Select(box => Assert.IsType<Wcl.Controls.WclTextBox>(
            box.GetType().GetProperty("NativeControl")!.GetValue(box))).ToArray();

        Assert.Equal(new[] { true, false, true, false }, boxes.Select(box => box.IsReadOnly));
        Assert.Equal(new[] { true, false, true, false }, nativeBoxes.Select(box => box.IsReadOnly));

        applicationResources.Set("LiveReadOnly", false);
        applicationResources.Set("StyleReadOnly", true);
        Assert.Equal(new[] { true, false, false, true }, boxes.Select(box => box.IsReadOnly));
        Assert.Equal(new[] { true, false, false, true }, nativeBoxes.Select(box => box.IsReadOnly));

        window.Show();
        window.Close();
        applicationResources.Set("LiveReadOnly", true);
        Assert.False(boxes[2].IsReadOnly);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicTextBoxEditingResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Boolean x:Key="StaticAcceptsReturn">True</x:Boolean>
                    <Style TargetType="TextBox">
                        <Setter Property="AcceptsReturn" Value="{StaticResource StaticAcceptsReturn}" />
                        <Setter Property="TextWrapping" Value="{DynamicResource StyleWrapping}" />
                    </Style>
                    <Style x:Key="DynamicStyle" TargetType="TextBox">
                        <Setter Property="AcceptsReturn" Value="{DynamicResource StyleAcceptsReturn}" />
                        <Setter Property="TextWrapping" Value="{DynamicResource StyleWrapping}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox AcceptsReturn="{StaticResource StaticAcceptsReturn}" TextWrapping="{StaticResource StaticWrapping}" />
                    <TextBox AcceptsReturn="{DynamicResource LiveAcceptsReturn}" TextWrapping="{DynamicResource LiveWrapping}" />
                    <TextBox Style="{StaticResource DynamicStyle}" />
                </StackPanel>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        applicationResources.Add("StaticWrapping", WclTextWrapping.Wrap);
        applicationResources.Add("LiveAcceptsReturn", false);
        applicationResources.Add("LiveWrapping", WclTextWrapping.NoWrap);
        applicationResources.Add("StyleAcceptsReturn", true);
        applicationResources.Add("StyleWrapping", WclTextWrapping.Wrap);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var boxes = root.VisualChildren
            .Select(child => Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(child))
            .ToArray();
        var nativeBoxes = boxes.Select(box => Assert.IsType<Wcl.Controls.WclTextBox>(
            box.GetType().GetProperty("NativeControl")!.GetValue(box))).ToArray();

        Assert.Equal(new[] { true, false, true }, boxes.Select(box => box.AcceptsReturn));
        Assert.Equal(new[] { WclTextWrapping.Wrap, WclTextWrapping.NoWrap, WclTextWrapping.Wrap }, boxes.Select(box => box.TextWrapping));
        Assert.Equal(boxes.Select(box => box.AcceptsReturn), nativeBoxes.Select(box => box.AcceptsReturn));
        Assert.Equal(boxes.Select(box => box.TextWrapping == WclTextWrapping.Wrap
            ? global::Avalonia.Media.TextWrapping.Wrap : global::Avalonia.Media.TextWrapping.NoWrap), nativeBoxes.Select(box => box.TextWrapping));

        applicationResources.Set("LiveAcceptsReturn", true);
        applicationResources.Set("LiveWrapping", WclTextWrapping.Wrap);
        applicationResources.Set("StyleAcceptsReturn", false);
        applicationResources.Set("StyleWrapping", WclTextWrapping.NoWrap);
        Assert.Equal(new[] { true, true, false }, boxes.Select(box => box.AcceptsReturn));
        Assert.Equal(new[] { WclTextWrapping.Wrap, WclTextWrapping.Wrap, WclTextWrapping.NoWrap }, boxes.Select(box => box.TextWrapping));

        window.Show();
        window.Close();
        applicationResources.Set("LiveAcceptsReturn", false);
        applicationResources.Set("LiveWrapping", WclTextWrapping.NoWrap);
        Assert.True(boxes[1].AcceptsReturn);
        Assert.Equal(WclTextWrapping.Wrap, boxes[1].TextWrapping);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicCheckBoxAndScrollViewerResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Boolean x:Key="StaticThreeState">True</x:Boolean>
                    <Style TargetType="CheckBox">
                        <Setter Property="IsThreeState" Value="{StaticResource StaticThreeState}" />
                    </Style>
                    <Style TargetType="ScrollViewer">
                        <Setter Property="HorizontalScrollBarVisibility" Value="{DynamicResource StyleHorizontal}" />
                        <Setter Property="VerticalScrollBarVisibility" Value="{DynamicResource StyleVertical}" />
                        <Setter Property="BringIntoViewOnFocusChange" Value="{DynamicResource StyleBringIntoView}" />
                        <Setter Property="AllowAutoHide" Value="{DynamicResource StyleAllowAutoHide}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <CheckBox IsThreeState="{StaticResource StaticThreeState}" />
                    <CheckBox IsThreeState="{DynamicResource LiveThreeState}" />
                    <ScrollViewer HorizontalScrollBarVisibility="{StaticResource StaticHorizontal}"
                                  VerticalScrollBarVisibility="{DynamicResource LiveVertical}"
                                  BringIntoViewOnFocusChange="{StaticResource StaticBringIntoView}"
                                  AllowAutoHide="{StaticResource StaticAllowAutoHide}" />
                    <ScrollViewer AllowAutoHide="{DynamicResource LiveAllowAutoHide}" />
                    <ScrollViewer />
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("StaticThreeState", true);
        resources.Add("LiveThreeState", false);
        resources.Add("StaticHorizontal", WclScrollBarVisibility.Hidden);
        resources.Add("LiveVertical", WclScrollBarVisibility.Disabled);
        resources.Add("StaticBringIntoView", false);
        resources.Add("StaticAllowAutoHide", false);
        resources.Add("LiveAllowAutoHide", true);
        resources.Add("StyleAllowAutoHide", true);
        resources.Add("StyleHorizontal", WclScrollBarVisibility.Auto);
        resources.Add("StyleVertical", WclScrollBarVisibility.Visible);
        resources.Add("StyleBringIntoView", true);

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var checkBoxes = root.VisualChildren.OfType<Wcl.Runtime.WclCheckBox>().ToArray();
        var scrollViewers = root.VisualChildren.OfType<Wcl.Runtime.WclScrollViewer>().ToArray();

        Assert.Equal(new[] { true, false }, checkBoxes.Select(x => x.IsThreeState));
        Assert.Equal(WclScrollBarVisibility.Hidden, scrollViewers[0].HorizontalScrollBarVisibility);
        Assert.Equal(WclScrollBarVisibility.Disabled, scrollViewers[0].VerticalScrollBarVisibility);
        Assert.False(scrollViewers[0].BringIntoViewOnFocusChange);
        Assert.Equal(WclScrollBarVisibility.Auto, scrollViewers[1].HorizontalScrollBarVisibility);
        Assert.Equal(WclScrollBarVisibility.Visible, scrollViewers[1].VerticalScrollBarVisibility);
        Assert.True(scrollViewers[1].BringIntoViewOnFocusChange);
        Assert.False(scrollViewers[0].AllowAutoHide);
        Assert.True(scrollViewers[1].AllowAutoHide);
        Assert.True(scrollViewers[2].AllowAutoHide);

        resources.Set("LiveThreeState", true);
        resources.Set("LiveVertical", WclScrollBarVisibility.Hidden);
        resources.Set("StyleHorizontal", WclScrollBarVisibility.Disabled);
        resources.Set("StyleBringIntoView", false);
        resources.Set("LiveAllowAutoHide", false);
        resources.Set("StyleAllowAutoHide", false);
        Assert.True(checkBoxes[1].IsThreeState);
        Assert.Equal(WclScrollBarVisibility.Hidden, scrollViewers[0].VerticalScrollBarVisibility);
        Assert.Equal(WclScrollBarVisibility.Disabled, scrollViewers[1].HorizontalScrollBarVisibility);
        Assert.False(scrollViewers[1].BringIntoViewOnFocusChange);
        Assert.False(scrollViewers[1].AllowAutoHide);
        Assert.False(scrollViewers[2].AllowAutoHide);

        window.Show();
        window.Close();
        resources.Set("LiveThreeState", false);
        resources.Set("LiveVertical", WclScrollBarVisibility.Visible);
        resources.Set("LiveAllowAutoHide", true);
        resources.Set("StyleAllowAutoHide", true);
        Assert.True(checkBoxes[1].IsThreeState);
        Assert.Equal(WclScrollBarVisibility.Hidden, scrollViewers[0].VerticalScrollBarVisibility);
        Assert.False(scrollViewers[1].AllowAutoHide);
        Assert.False(scrollViewers[2].AllowAutoHide);
    }

    [Fact]
    public void RuntimeBuilderSupportsStaticAndDynamicSelectionResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="CheckBox">
                        <Setter Property="IsChecked" Value="{DynamicResource StyleChecked}" />
                    </Style>
                    <Style TargetType="ComboBox">
                        <Setter Property="SelectedIndex" Value="{DynamicResource StyleComboIndex}" />
                    </Style>
                    <Style TargetType="ListView">
                        <Setter Property="SelectedIndex" Value="{DynamicResource StyleListIndex}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <CheckBox IsChecked="{StaticResource StaticChecked}" />
                    <CheckBox IsChecked="{DynamicResource LiveChecked}" />
                    <CheckBox />
                    <ComboBox SelectedIndex="{StaticResource StaticComboIndex}"><ComboBoxItem Content="A" /></ComboBox>
                    <ComboBox SelectedIndex="{DynamicResource LiveComboIndex}"><ComboBoxItem Content="B" /></ComboBox>
                    <ComboBox><ComboBoxItem Content="C" /></ComboBox>
                    <ListView SelectedIndex="{StaticResource StaticListIndex}"><ListViewItem Content="A" /></ListView>
                    <ListView><ListViewItem Content="B" /></ListView>
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("StaticChecked", true);
        resources.Add("LiveChecked", false);
        resources.Add("StyleChecked", false);
        resources.Add("StaticComboIndex", 0);
        resources.Add("LiveComboIndex", 0);
        resources.Add("StyleComboIndex", 0);
        resources.Add("StaticListIndex", 0);
        resources.Add("StyleListIndex", 0);

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var checkBoxes = root.VisualChildren.OfType<Wcl.Runtime.WclCheckBox>().ToArray();
        var comboBoxes = root.VisualChildren.OfType<Wcl.Runtime.WclComboBox>().ToArray();
        var listViews = root.VisualChildren.OfType<Wcl.Runtime.WclListView>().ToArray();

        Assert.True(checkBoxes[0].IsChecked);
        Assert.False(checkBoxes[1].IsChecked);
        Assert.False(checkBoxes[2].IsChecked);
        Assert.Equal(0, comboBoxes[0].SelectedIndex);
        Assert.Equal(0, comboBoxes[1].SelectedIndex);
        Assert.Equal(0, comboBoxes[2].SelectedIndex);
        Assert.Equal(0, listViews[0].SelectedIndex);
        Assert.Equal(0, listViews[1].SelectedIndex);

        resources.Set("LiveChecked", true);
        resources.Set("StyleChecked", true);
        resources.Set("LiveComboIndex", -1);
        resources.Set("StyleComboIndex", -1);
        resources.Set("StyleListIndex", -1);
        Assert.True(checkBoxes[1].IsChecked);
        Assert.True(checkBoxes[2].IsChecked);
        Assert.Equal(-1, comboBoxes[1].SelectedIndex);
        Assert.Equal(-1, comboBoxes[2].SelectedIndex);
        Assert.Equal(-1, listViews[1].SelectedIndex);

        window.Show();
        window.Close();
        resources.Set("LiveChecked", false);
        resources.Set("StyleChecked", false);
        resources.Set("LiveComboIndex", 0);
        resources.Set("StyleComboIndex", 0);
        resources.Set("StyleListIndex", 0);
        Assert.True(checkBoxes[1].IsChecked);
        Assert.True(checkBoxes[2].IsChecked);
        Assert.Equal(-1, comboBoxes[1].SelectedIndex);
        Assert.Equal(-1, comboBoxes[2].SelectedIndex);
        Assert.Equal(-1, listViews[1].SelectedIndex);
    }

    [Fact]
    public void RuntimeBuilderRejectsNegativeStaticTextBoxMaxLengthResource()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources><x:Int32 x:Key="InvalidLimit">-1</x:Int32></Window.Resources>
                <TextBox MaxLength="{StaticResource InvalidLimit}" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("TextBox.MaxLength must be a non-negative integer", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderSupportsOneTimeTextBoxMaxLengthBinding()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><StackPanel><TextBox MaxLength="{Binding Limit, Mode=OneTime}" /></StackPanel></Window>""";
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new { Limit = 72 });
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var textBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[0]);
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(textBox.GetType().GetProperty("NativeControl")!.GetValue(textBox));

        Assert.Equal(72, textBox.MaxLength);
        Assert.Equal(72, nativeTextBox.MaxLength);

        textBox.DataContext = new { Limit = 8 };
        Assert.Equal(72, textBox.MaxLength);
        Assert.Equal(72, nativeTextBox.MaxLength);
    }

    [Fact]
    public void RuntimeBuilderRejectsNegativeTextBoxMaxLengthAndInvalidBindingValues()
    {
        const string literalXaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox MaxLength="-1" /></Window>""";
        var literalException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(literalXaml)));
        Assert.Contains("TextBox.MaxLength must be a non-negative integer", literalException.Message, StringComparison.Ordinal);

        const string bindingXaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox MaxLength="{Binding MaxLength}" /></Window>""";
        var bindingException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(bindingXaml), new { MaxLength = -3 }));
        Assert.Contains("TextBox.MaxLength must be a non-negative integer", bindingException.Message, StringComparison.Ordinal);

        var wrongTypeException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(bindingXaml), new { MaxLength = true }));
        Assert.Contains("Binding value for 'MaxLength' must be a non-negative integer", wrongTypeException.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsTwoWayTextBoxMaxLengthBinding()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox MaxLength="{Binding MaxLength, Mode=TwoWay}" /></Window>""";
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new { MaxLength = 20 }));

        Assert.Contains("TwoWay binding is not supported for target property 'MaxLength'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsTwoWayReadOnlyTextBoxBinding()
    {
        const string xaml = """<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBox IsReadOnly="{Binding ReadOnly, Mode=TwoWay}" /></Window>""";
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), new { ReadOnly = true }));

        Assert.Contains("TwoWay binding is not supported for target property 'IsReadOnly'", exception.Message, StringComparison.Ordinal);
    }

    private sealed class NullableBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private int? _optionalNumber;
        public int? OptionalNumber
        {
            get => _optionalNumber;
            set
            {
                if (_optionalNumber == value) return;
                _optionalNumber = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(OptionalNumber)));
            }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class NullBindingModel
    {
        public string? NullTitle => null;
    }

    private sealed class BindingTestModel(string title) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _title = title;
        public string Title { get => _title; set { if (_title == value) return; _title = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Title))); } }
        public string Name { get; set; } = title;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
    [Fact]
    public void RuntimeButtonAppliesControlTemplateAndTemplateBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Original">
                        <Button.Template>
                            <ControlTemplate>
                                <Border Padding="2" Background="#FF336699">
                                    <ContentPresenter Content="{TemplateBinding Content}" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var firstBorder = Assert.IsType<Border>(nativeButton.Content);
        var firstContentHost = Assert.IsType<Border>(firstBorder.Child);
        Assert.Equal("Original", Assert.IsType<TextBlock>(firstContentHost.Child).Text);

        button.Content = "Updated";
        var updatedBorder = Assert.IsType<Border>(nativeButton.Content);
        Assert.Same(firstBorder, updatedBorder);
        var updatedContentHost = Assert.IsType<Border>(updatedBorder.Child);
        Assert.Equal("Updated", Assert.IsType<TextBlock>(updatedContentHost.Child).Text);

        button.Template = new WclControlTemplate(parent => new WclTextBlock { Text = $"Replacement: {parent.Content}" });
        Assert.Equal("Replacement: Updated", Assert.IsType<TextBlock>(nativeButton.Content).Text);
        button.Content = "After replacement";
        Assert.Equal("Updated", Assert.IsType<TextBlock>(updatedContentHost.Child).Text);
        Assert.Equal("Replacement: Updated", Assert.IsType<TextBlock>(nativeButton.Content).Text);
    }

    [Fact]
    public void RuntimeCheckBoxAppliesControlTemplateAndTemplateBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <CheckBox Content="Accept" IsChecked="True">
                        <CheckBox.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ContentPresenter Content="{TemplateBinding Content}" />
                                </Border>
                            </ControlTemplate>
                        </CheckBox.Template>
                    </CheckBox>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var checkBox = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeCheckBox = Assert.IsType<Wcl.Controls.WclCheckBox>(presenter.Children[0]);
        var templateRoot = Assert.IsType<Border>(nativeCheckBox.Content);
        var contentHost = Assert.IsType<Border>(templateRoot.Child);

        Assert.True(checkBox.IsChecked);
        Assert.Equal("Accept", Assert.IsType<TextBlock>(contentHost.Child).Text);
        checkBox.Content = "Updated";
        Assert.Same(templateRoot, nativeCheckBox.Content);
        Assert.Equal("Updated", Assert.IsType<TextBlock>(contentHost.Child).Text);
    }

    [Fact]
    public void RuntimeCheckBoxControlTemplateBindsCheckStateToNestedCheckBox()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <CheckBox IsChecked="True" IsThreeState="True">
                        <CheckBox.Template>
                            <ControlTemplate>
                                <CheckBox IsChecked="{TemplateBinding IsChecked}" IsThreeState="{TemplateBinding IsThreeState}" />
                            </ControlTemplate>
                        </CheckBox.Template>
                    </CheckBox>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var parent = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeParent = Assert.IsType<Wcl.Controls.WclCheckBox>(presenter.Children[0]);
        var nested = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(parent.PresentedContent);
        var nativeNested = Assert.IsType<Wcl.Controls.WclCheckBox>(nativeParent.Content);

        Assert.True(nested.IsChecked);
        Assert.True(nested.IsThreeState);
        Assert.True(nativeNested.IsChecked);
        Assert.True(nativeNested.IsThreeState);

        parent.IsChecked = false;
        parent.IsThreeState = false;
        Assert.False(nested.IsChecked);
        Assert.False(nested.IsThreeState);
        Assert.False(nativeNested.IsChecked);
        Assert.False(nativeNested.IsThreeState);
    }

    [Fact]
    public void RuntimeContentControlAppliesControlTemplateAndTemplateBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentControl Content="Original" Padding="3">
                        <ContentControl.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ContentPresenter Content="{TemplateBinding Content}" />
                                </Border>
                            </ControlTemplate>
                        </ContentControl.Template>
                    </ContentControl>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentControl = Assert.IsAssignableFrom<WclControl>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeContentControl = Assert.IsType<global::Avalonia.Controls.ContentControl>(presenter.Children[0]);
        var templateRoot = Assert.IsType<Border>(nativeContentControl.Content);
        Assert.Equal(new Thickness(3), templateRoot.Padding);
        var contentHost = Assert.IsType<Border>(templateRoot.Child);
        Assert.Equal("Original", Assert.IsType<TextBlock>(contentHost.Child).Text);

        contentControl.Content = "Updated";
        Assert.Same(templateRoot, nativeContentControl.Content);
        Assert.Equal("Updated", Assert.IsType<TextBlock>(contentHost.Child).Text);
    }

    [Fact]
    public void RuntimeScrollViewerAppliesControlTemplateAndTemplateBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ScrollViewer Content="Original" Padding="4">
                        <ScrollViewer.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ContentPresenter Content="{TemplateBinding Content}" />
                                </Border>
                            </ControlTemplate>
                        </ScrollViewer.Template>
                    </ScrollViewer>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scrollViewer = Assert.IsAssignableFrom<Wcl.Runtime.WclScrollViewer>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeScrollViewer = Assert.IsType<Wcl.Controls.WclScrollViewer>(presenter.Children[0]);
        var templateRoot = Assert.IsType<Border>(nativeScrollViewer.Content);
        Assert.Equal(new Thickness(4), templateRoot.Padding);
        var contentHost = Assert.IsType<Border>(templateRoot.Child);
        Assert.Equal("Original", Assert.IsType<TextBlock>(contentHost.Child).Text);

        scrollViewer.Content = "Updated";
        Assert.Same(templateRoot, nativeScrollViewer.Content);
        Assert.Equal("Updated", Assert.IsType<TextBlock>(contentHost.Child).Text);
    }

    [Fact]
    public void RuntimeScrollViewerRejectsContentAndControlTemplatesTogether()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ScrollViewer>
                    <ScrollViewer.ContentTemplate><DataTemplate><TextBlock /></DataTemplate></ScrollViewer.ContentTemplate>
                    <ScrollViewer.Template><ControlTemplate><Border /></ControlTemplate></ScrollViewer.Template>
                </ScrollViewer>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("both ContentTemplate and ControlTemplate", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeContentControlRejectsContentAndControlTemplatesTogether()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentControl>
                    <ContentControl.ContentTemplate><DataTemplate><TextBlock Text="Data" /></DataTemplate></ContentControl.ContentTemplate>
                    <ContentControl.Template><ControlTemplate><Border /></ControlTemplate></ContentControl.Template>
                </ContentControl>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("both ContentTemplate and ControlTemplate", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeContentControlRejectsVisualChildAlongsideControlTemplate()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentControl>
                    <ContentControl.Template><ControlTemplate><Border /></ControlTemplate></ContentControl.Template>
                    <TextBlock Text="Child" />
                </ContentControl>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("cannot combine visual child content and a template", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ContainerAdaptiveTriggersWorkOnControlTemplateInstances()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <Button Width="300">
                        <Button.Template>
                            <ControlTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="TemplateWidthStates">
                                            <VisualState x:Name="Compact">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                                <VisualState.Setters>
                                                    <Setter Target="TemplateContent.Margin" Value="4" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="Expanded">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="250" /></VisualState.StateTriggers>
                                                <VisualState.Setters>
                                                    <Setter Target="TemplateContent.Margin" Value="16" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                    <Border x:Name="TemplateContent" Margin="1" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var page = Assert.IsType<WclGrid>(Assert.IsType<WclRenderPresenter>(window.Content).RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(page.VisualChildren));
        var templateRoot = Assert.IsAssignableFrom<FrameworkElement>(button.PresentedContent);
        var content = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(templateRoot.VisualChildren));
        var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(templateRoot).Groups);

        templateRoot.Measure(new WclSize(300, 120));
        templateRoot.Arrange(new WclRect(0, 0, 300, 120));
        Assert.Equal("Expanded", group.CurrentState?.Name);
        Assert.Equal(new WclThickness(16), content.Margin);

        templateRoot.Measure(new WclSize(200, 120));
        templateRoot.Arrange(new WclRect(0, 0, 200, 120));
        Assert.Equal("Compact", group.CurrentState?.Name);
        Assert.Equal(new WclThickness(4), content.Margin);

        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void ContainerAdaptiveTriggersWorkOnDataTemplateInstances()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <ContentControl Width="300" Content="Card">
                        <ContentControl.ContentTemplate>
                            <DataTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="DataTemplateWidthStates">
                                            <VisualState x:Name="Compact">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="0" /></VisualState.StateTriggers>
                                                <VisualState.Setters>
                                                    <Setter Target="TemplateContent.Margin" Value="4" />
                                                </VisualState.Setters>
                                            </VisualState>
                                            <VisualState x:Name="Expanded">
                                                <VisualState.StateTriggers><AdaptiveTrigger MinWidth="250" /></VisualState.StateTriggers>
                                                <VisualState.Setters>
                                                    <Setter Target="TemplateContent.Margin" Value="16" />
                                                </VisualState.Setters>
                                            </VisualState>
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                    <Border x:Name="TemplateContent" Margin="1" />
                                </Border>
                            </DataTemplate>
                        </ContentControl.ContentTemplate>
                    </ContentControl>
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var page = Assert.IsType<WclGrid>(Assert.IsType<WclRenderPresenter>(window.Content).RuntimeRoot);
        var contentControl = Assert.IsAssignableFrom<WclContentControl>(Assert.Single(page.VisualChildren));
        var templateRoot = Assert.IsAssignableFrom<FrameworkElement>(contentControl.PresentedContent);
        var content = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(Assert.Single(templateRoot.VisualChildren));
        var group = Assert.Single(WclVisualStateManager.GetVisualStateGroups(templateRoot).Groups);

        templateRoot.Measure(new WclSize(300, 120));
        templateRoot.Arrange(new WclRect(0, 0, 300, 120));
        Assert.Equal("Expanded", group.CurrentState?.Name);
        Assert.Equal(new WclThickness(16), content.Margin);

        templateRoot.Measure(new WclSize(200, 120));
        templateRoot.Arrange(new WclRect(0, 0, 200, 120));
        Assert.Equal("Compact", group.CurrentState?.Name);
        Assert.Equal(new WclThickness(4), content.Margin);

        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void RuntimeCheckBoxAutomaticallyUpdatesCheckStatesForAllThreeValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <CheckBox IsThreeState="True">
                        <CheckBox.Template>
                            <ControlTemplate>
                                <Border>
                                    <VisualStateManager.VisualStateGroups>
                                        <VisualStateGroup x:Name="CheckStates">
                                            <VisualState x:Name="Unchecked" />
                                            <VisualState x:Name="Checked" />
                                            <VisualState x:Name="Indeterminate" />
                                        </VisualStateGroup>
                                        <VisualStateGroup x:Name="CommonStates">
                                            <VisualState x:Name="Normal" />
                                            <VisualState x:Name="PointerOver" />
                                            <VisualState x:Name="Pressed" />
                                            <VisualState x:Name="Disabled" />
                                        </VisualStateGroup>
                                        <VisualStateGroup x:Name="FocusStates">
                                            <VisualState x:Name="Unfocused" />
                                            <VisualState x:Name="Focused" />
                                        </VisualStateGroup>
                                    </VisualStateManager.VisualStateGroups>
                                </Border>
                            </ControlTemplate>
                        </CheckBox.Template>
                    </CheckBox>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var checkBox = Assert.IsAssignableFrom<Wcl.Runtime.WclCheckBox>(presenter.RuntimeRoot.VisualChildren[0]);
        var groups = WclVisualStateManager.GetVisualStateGroups(Assert.IsAssignableFrom<Wcl.Runtime.UIElement>(checkBox.PresentedContent));
        var checkStates = Assert.Single(groups.Groups, group => group.Name == "CheckStates");
        var commonStates = Assert.Single(groups.Groups, group => group.Name == "CommonStates");

        Assert.Equal("Normal", commonStates.CurrentState?.Name);
        Assert.Equal("Unchecked", checkStates.CurrentState?.Name);
        checkBox.IsChecked = true;
        Assert.Equal("Checked", checkStates.CurrentState?.Name);
        checkBox.IsChecked = null;
        Assert.Equal("Indeterminate", checkStates.CurrentState?.Name);
        checkBox.IsChecked = false;
        Assert.Equal("Unchecked", checkStates.CurrentState?.Name);
        checkBox.IsEnabled = false;
        Assert.Equal("Disabled", commonStates.CurrentState?.Name);
        checkBox.IsEnabled = true;
        Assert.Equal("Normal", commonStates.CurrentState?.Name);
    }

    [Fact]
    public void RuntimeCheckBoxRejectsVisualChildAlongsideControlTemplate()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <CheckBox>
                        <CheckBox.Template>
                            <ControlTemplate><Border /></ControlTemplate>
                        </CheckBox.Template>
                        <TextBlock Text="Child" />
                    </CheckBox>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("cannot combine a visual child", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RuntimeButtonTemplateBindsCommonPropertiesAndUpdatesWithoutRebuilding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Initial" Padding="4" IsEnabled="False" Opacity="0.5">
                        <Button.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}"
                                        IsEnabled="{TemplateBinding IsEnabled}"
                                        Opacity="{TemplateBinding Opacity}">
                                    <ContentPresenter Content="{TemplateBinding Content}" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var border = Assert.IsAssignableFrom<WclBorder>(runtimeButton.PresentedContent);
        var nativeBorder = Assert.IsType<Border>(button.Content);

        Assert.Equal(new WclThickness(4), border.Padding);
        Assert.False(border.IsEnabled);
        Assert.Equal(0.5, border.Opacity);
        Assert.Equal(new Thickness(4), nativeBorder.Padding);
        Assert.False(nativeBorder.IsEnabled);
        Assert.Equal(0.5, nativeBorder.Opacity);

        runtimeButton.Padding = new WclThickness(9);
        runtimeButton.IsEnabled = true;
        runtimeButton.Opacity = 0.8;

        Assert.Same(border, runtimeButton.PresentedContent);
        Assert.Equal(new WclThickness(9), border.Padding);
        Assert.True(border.IsEnabled);
        Assert.Equal(0.8, border.Opacity);
        Assert.Equal(new Thickness(9), nativeBorder.Padding);
        Assert.True(nativeBorder.IsEnabled);
        Assert.Equal(0.8, nativeBorder.Opacity);
    }

    [Fact]
    public void RuntimeButtonTemplateBindsFocusAndAutomationProperties()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Action" Focusable="False" TabIndex="7"
                            AutomationProperties.Name="Primary action" AutomationProperties.HelpText="Runs the primary action"
                            AutomationProperties.AutomationId="primary-action">
                        <Button.Template>
                            <ControlTemplate>
                                <Border Focusable="{TemplateBinding Focusable}"
                                        TabIndex="{TemplateBinding TabIndex}"
                                        AutomationProperties.Name="{TemplateBinding AutomationProperties.Name}"
                                        AutomationProperties.HelpText="{TemplateBinding AutomationProperties.HelpText}"
                                        AutomationProperties.AutomationId="{TemplateBinding AutomationProperties.AutomationId}" />
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var border = Assert.IsAssignableFrom<WclBorder>(runtimeButton.PresentedContent);
        var nativeBorder = Assert.IsType<Border>(Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]).Content);

        Assert.False(border.Focusable);
        Assert.Equal(7, border.TabIndex);
        Assert.Equal("Primary action", border.AutomationName);
        Assert.Equal("Runs the primary action", border.AutomationHelpText);
        Assert.Equal("primary-action", border.AutomationId);
        Assert.False(nativeBorder.Focusable);
        Assert.Equal(7, nativeBorder.TabIndex);
        Assert.Equal("Primary action", AutomationProperties.GetName(nativeBorder));
        Assert.Equal("Runs the primary action", AutomationProperties.GetHelpText(nativeBorder));
        Assert.Equal("primary-action", AutomationProperties.GetAutomationId(nativeBorder));

        runtimeButton.Focusable = true;
        runtimeButton.TabIndex = 11;
        runtimeButton.AutomationName = "Updated action";
        runtimeButton.AutomationHelpText = "Updated help";
        runtimeButton.AutomationId = "updated-action";

        Assert.True(border.Focusable);
        Assert.Equal(11, border.TabIndex);
        Assert.Equal("Updated action", border.AutomationName);
        Assert.Equal("Updated help", border.AutomationHelpText);
        Assert.Equal("updated-action", border.AutomationId);
        Assert.True(nativeBorder.Focusable);
        Assert.Equal(11, nativeBorder.TabIndex);
        Assert.Equal("Updated action", AutomationProperties.GetName(nativeBorder));
        Assert.Equal("Updated help", AutomationProperties.GetHelpText(nativeBorder));
        Assert.Equal("updated-action", AutomationProperties.GetAutomationId(nativeBorder));
    }

    [Fact]
    public void ControlTemplateCreatesAnIsolatedNamescopePerInstance()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <TextBlock x:Name="Outside" Text="Outside" />
                    <Button x:Name="FirstButton" Content="First">
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="TemplateRoot">
                                    <Grid x:Name="TemplateLayout">
                                        <ContentPresenter x:Name="ContentSlot" Content="{TemplateBinding Content}" />
                                    </Grid>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                    <Button x:Name="SecondButton" Content="Second">
                        <Button.Template>
                            <ControlTemplate>
                                <Border x:Name="TemplateRoot">
                                    <Grid x:Name="TemplateLayout">
                                        <ContentPresenter x:Name="ContentSlot" Content="{TemplateBinding Content}" />
                                    </Grid>
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var first = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[1]);
        var second = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[2]);

        var firstRoot = Assert.IsAssignableFrom<WclBorder>(first.FindTemplateName("TemplateRoot"));
        var firstLayout = Assert.IsType<WclGrid>(first.FindTemplateName("TemplateLayout"));
        var firstContent = Assert.IsAssignableFrom<WclContentPresenter>(first.FindTemplateName("ContentSlot"));
        var secondRoot = Assert.IsAssignableFrom<WclBorder>(second.FindTemplateName("TemplateRoot"));

        Assert.Same(firstRoot, first.PresentedContent);
        Assert.Same(first, firstRoot.Parent);
        Assert.Same(firstLayout, firstContent.Parent);
        Assert.NotSame(firstRoot, secondRoot);
        Assert.Null(first.FindTemplateName("Outside"));
        Assert.Null(first.FindTemplateName("MissingPart"));
        Assert.Equal("FirstButton", first.Name);
        Assert.Equal("SecondButton", second.Name);

        first.Template = new WclControlTemplate(_ => new WclTextBlock { Name = "ReplacementPart", Text = "Replacement" });
        Assert.Null(first.FindTemplateName("TemplateRoot"));
        Assert.NotNull(first.FindTemplateName("ReplacementPart"));
        Assert.Null(first.FindTemplateName("ContentSlot"));
        Assert.NotSame(first.TemplateNameScope, second.TemplateNameScope);
    }

    [Fact]
    public void ControlTemplateRejectsDuplicateNamesWithinOneTemplateScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Button>
                    <Button.Template>
                        <ControlTemplate>
                            <Grid>
                                <TextBlock x:Name="Repeated" Text="A" />
                                <TextBlock x:Name="Repeated" Text="B" />
                            </Grid>
                        </ControlTemplate>
                    </Button.Template>
                </Button>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("duplicate name 'Repeated'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ControlTemplateInvokesApplyHookAfterNamescopeIsReadyAndOnReplacementOrClear()
    {
        var button = new TemplateAwareButton();
        var firstPart = new WclTextBlock { Name = "PART_ContentPresenter", Text = "First" };

        button.Template = new WclControlTemplate(_ => firstPart);

        Assert.Equal(1, button.ApplyCount);
        Assert.Same(firstPart, button.AppliedPart);
        Assert.Same(firstPart, button.GetTemplatePartForTest("PART_ContentPresenter"));

        button.Content = "Updated content";
        Assert.Equal(1, button.ApplyCount);

        var secondPart = new WclBorder { Name = "PART_ContentPresenter" };
        button.Template = new WclControlTemplate(_ => secondPart);

        Assert.Equal(2, button.ApplyCount);
        Assert.Same(secondPart, button.AppliedPart);
        Assert.Null(button.FindTemplateName("OldPart"));

        button.Template = null;

        Assert.Equal(3, button.ApplyCount);
        Assert.Null(button.AppliedPart);
        Assert.Null(button.FindTemplateName("PART_ContentPresenter"));
    }

    [Fact]
    public void LegacyBuilderIgnoresBindingAndDynamicResourceWithWarningsInsteadOfFailing()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Title="{Binding WindowTitle}">
                <Button Content="{Binding ButtonText}" Opacity="{DynamicResource ButtonOpacity}" />
            </Window>
            """;
        var sink = new TestRuntimeDiagnosticSink();

        var window = new WclRenderBuilder(diagnosticSink: sink).BuildWindow(WclXamlParser.Parse(xaml));

        Assert.IsType<Wcl.Controls.WclButton>(window.Content);
        Assert.Equal(3, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(WclRuntimeDiagnosticCodes.LegacyMarkupExtensionIgnored, diagnostic.Code);
            Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(nameof(WclRenderBuilder.BuildWindow), diagnostic.Operation);
            Assert.NotNull(diagnostic.SourceLocation);
            Assert.Contains("was ignored", diagnostic.Message, StringComparison.Ordinal);
        });
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Subject == "Window.Title" && diagnostic.Path == "WindowTitle");
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Subject == "Button.Content" && diagnostic.Path == "ButtonText");
        Assert.Contains(sink.Diagnostics, diagnostic => diagnostic.Subject == "Button.Opacity" && diagnostic.Path == "ButtonOpacity");
    }

    [Fact]
    public void LegacyBuilderDoesNotFailWhenDiagnosticSinkThrowsForIgnoredMarkupExtensions()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding Caption}" />
            </Window>
            """;

        var window = new WclRenderBuilder(diagnosticSink: new ThrowingBuildDiagnosticSink())
            .BuildWindow(WclXamlParser.Parse(xaml));

        Assert.IsType<TextBlock>(window.Content);
    }

    [Fact]
    public void DirectBuilderRejectsTemplateBindingWithoutRuntimeTemplateContext()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter Content="{TemplateBinding Content}" />
            </Window>
            """;
        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("TemplateBinding is available only", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeButtonMaterializesContentTemplateAndBindsItsContent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Hello"><Button.ContentTemplate><DataTemplate><TextBlock Text="{Binding Length}" /></DataTemplate></Button.ContentTemplate></Button>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(window.Content);
        Assert.Equal("5", Assert.IsType<TextBlock>(nativeButton.Content).Text);
    }

    [Fact]
    public void RuntimeContentPresenterSupportsStaticAndDynamicContentResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ContentPresenter Content="{StaticResource StaticPresenterContent}" />
                    <ContentPresenter Content="{DynamicResource LivePresenterContent}" />
                </StackPanel>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("StaticPresenterContent", "Static resource content");
        resources.Add("LivePresenterContent", "Initial dynamic content");

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var contentPresenters = root.VisualChildren.OfType<WclContentPresenter>().ToArray();
        var nativeHosts = presenter.Children.OfType<Border>().ToArray();

        Assert.Equal("Static resource content", contentPresenters[0].Content);
        Assert.Equal("Static resource content", Assert.IsType<TextBlock>(nativeHosts[0].Child).Text);
        Assert.Equal("Initial dynamic content", contentPresenters[1].Content);
        Assert.Equal("Initial dynamic content", Assert.IsType<TextBlock>(nativeHosts[1].Child).Text);

        resources.Set("LivePresenterContent", "Updated dynamic content");
        Assert.Equal("Updated dynamic content", contentPresenters[1].Content);
        Assert.Equal("Updated dynamic content", Assert.IsType<TextBlock>(nativeHosts[1].Child).Text);

        window.Show();
        window.Close();
        resources.Set("LivePresenterContent", "After close");
        Assert.Equal("Updated dynamic content", contentPresenters[1].Content);
    }

    [Fact]
    public void RuntimeContentPresenterMaterializesTemplateWithDataContextAndParentResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources><SolidColorBrush x:Key="AccentBrush" Color="#FF336699" /></Window.Resources>
                <Grid><ContentPresenter Content="placeholder"><ContentPresenter.ContentTemplate><DataTemplate><TextBlock Text="{Binding Title}" Foreground="{StaticResource AccentBrush}" /></DataTemplate></ContentPresenter.ContentTemplate></ContentPresenter></Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeHost = Assert.IsType<Border>(Assert.Single(presenter.Children));
        var first = new TemplateItem("First"); contentPresenter.Content = first;
        var firstRuntime = Assert.IsAssignableFrom<WclTextBlock>(contentPresenter.PresentedContent);
        var firstNative = Assert.IsType<TextBlock>(nativeHost.Child);
        Assert.Equal("First", firstNative.Text);
        Assert.Equal(Color.Parse("#FF336699"), Assert.IsAssignableFrom<ISolidColorBrush>(firstNative.Foreground).Color);
        var second = new TemplateItem("Second"); contentPresenter.Content = second;
        var secondNative = Assert.IsType<TextBlock>(nativeHost.Child);
        Assert.Equal("Second", secondNative.Text);
        first.Title = "Detached update";
        Assert.Equal("First", firstRuntime.Text);
        Assert.Equal("Second", secondNative.Text);
    }

    private sealed class TemplateItem(string title) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _title = title;
        public string Title { get => _title; set { if (_title == value) return; _title = value; PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Title))); } }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void RuntimeContentControlSupportsContentTemplateAndSelector()
    {
        var itemType = typeof(TemplateItem).FullName!;
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentControl Content="{Binding Item}">
                        <ContentControl.ContentTemplate>
                            <DataTemplate><TextBlock Text="{Binding Title}" /></DataTemplate>
                        </ContentControl.ContentTemplate>
                    </ContentControl>
                    <ContentControl Content="{Binding Item}">
                        <ContentControl.ContentTemplateSelector>
                            <DataTemplateSelector>
                                <DataTemplate DataType="{{itemType}}"><TextBlock Text="{Binding Title}" /></DataTemplate>
                            </DataTemplateSelector>
                        </ContentControl.ContentTemplateSelector>
                    </ContentControl>
                </Grid>
            </Window>
            """;
        var model = new ContentControlTemplateModel(new TemplateItem("First"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var controls = presenter.RuntimeRoot.VisualChildren.Cast<WclContentControl>().ToArray();
        var nativeControls = presenter.Children.Cast<ContentControl>().ToArray();

        Assert.Equal("First", Assert.IsType<TextBlock>(nativeControls[0].Content).Text);
        Assert.Equal("First", Assert.IsType<TextBlock>(nativeControls[1].Content).Text);
        Assert.IsAssignableFrom<WclTextBlock>(controls[0].PresentedContent);
        Assert.IsAssignableFrom<WclTextBlock>(controls[1].PresentedContent);

        model.Item = new TemplateItem("Second");
        Dispatcher.UIThread.RunJobs();

        Assert.Same(model.Item, controls[0].Content);
        Assert.Same(model.Item, controls[1].Content);
        Assert.Equal("Second", Assert.IsType<TextBlock>(nativeControls[0].Content).Text);
        Assert.Equal("Second", Assert.IsType<TextBlock>(nativeControls[1].Content).Text);
    }

    private sealed class ContentControlTemplateModel(TemplateItem item) : INotifyPropertyChanged
    {
        private TemplateItem _item = item;
        public TemplateItem Item
        {
            get => _item;
            set
            {
                _item = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Item)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    [Fact]
    public void RuntimeContentTemplateSelectorSwitchesOnExactTypeAndFallback()
    {
        var personType = typeof(ContentSelectorPerson).FullName!;
        var orderType = typeof(ContentSelectorOrder).FullName!;
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter Content="initial">
                        <ContentPresenter.ContentTemplateSelector>
                            <DataTemplateSelector>
                                <DataTemplate DataType="{{personType}}"><TextBlock Text="{Binding Name}" /></DataTemplate>
                                <DataTemplate DataType="{{orderType}}"><TextBlock Text="{Binding Code}" /></DataTemplate>
                                <DataTemplate><TextBlock Text="fallback content" /></DataTemplate>
                            </DataTemplateSelector>
                        </ContentPresenter.ContentTemplateSelector>
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeHost = Assert.IsType<Border>(Assert.Single(presenter.Children));

        Assert.Equal("fallback content", Assert.IsType<TextBlock>(nativeHost.Child).Text);

        contentPresenter.Content = new ContentSelectorPerson("Ada");
        Assert.Equal("Ada", Assert.IsType<TextBlock>(nativeHost.Child).Text);

        contentPresenter.Content = new ContentSelectorOrder("SO-27");
        Assert.Equal("SO-27", Assert.IsType<TextBlock>(nativeHost.Child).Text);
    }

    [Fact]
    public void RuntimeContentTemplateSelectorWithoutFallbackRejectsUnknownType()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter>
                        <ContentPresenter.ContentTemplateSelector>
                            <DataTemplateSelector>
                                <DataTemplate DataType="System.String"><TextBlock Text="known" /></DataTemplate>
                            </DataTemplateSelector>
                        </ContentPresenter.ContentTemplateSelector>
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));

        Assert.Equal(string.Empty, Assert.IsAssignableFrom<WclTextBlock>(contentPresenter.PresentedContent).Text);
        var exception = Assert.Throws<WclException>(() => contentPresenter.Content = 123);

        Assert.Contains("no DataTemplate assignable to runtime type", exception.Message, StringComparison.Ordinal);
    }

    private sealed record ContentSelectorPerson(string Name);
    private sealed record ContentSelectorOrder(string Code);

    [Fact]
    public void RuntimeContentTemplateSelectorMatchesAssignableBaseAndInterfaceTypes()
    {
        var baseType = typeof(ContentSelectorBaseItem).FullName!;
        var derivedType = typeof(ContentSelectorDerivedItem).FullName!;
        var markerType = typeof(IContentSelectorMarker).FullName!;
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter>
                        <ContentPresenter.ContentTemplateSelector>
                            <DataTemplateSelector>
                                <DataTemplate DataType="{{baseType}}"><TextBlock Text="base" /></DataTemplate>
                                <DataTemplate DataType="{{derivedType}}"><TextBlock Text="derived" /></DataTemplate>
                                <DataTemplate DataType="{{markerType}}"><TextBlock Text="marker" /></DataTemplate>
                                <DataTemplate><TextBlock Text="fallback" /></DataTemplate>
                            </DataTemplateSelector>
                        </ContentPresenter.ContentTemplateSelector>
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeHost = Assert.IsType<Border>(Assert.Single(presenter.Children));

        contentPresenter.Content = new ContentSelectorBaseItem();
        Assert.Equal("base", Assert.IsType<TextBlock>(nativeHost.Child).Text);

        contentPresenter.Content = new ContentSelectorLeafItem();
        Assert.Equal("derived", Assert.IsType<TextBlock>(nativeHost.Child).Text);

        contentPresenter.Content = new ContentSelectorMarkedItem();
        Assert.Equal("marker", Assert.IsType<TextBlock>(nativeHost.Child).Text);
    }

    [Fact]
    public void RuntimeContentTemplateSelectorRejectsIncomparableAssignableMatches()
    {
        var baseType = typeof(ContentSelectorBaseItem).FullName!;
        var markerType = typeof(IContentSelectorMarker).FullName!;
        var xaml = $$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter>
                        <ContentPresenter.ContentTemplateSelector>
                            <DataTemplateSelector>
                                <DataTemplate DataType="{{baseType}}"><TextBlock Text="base" /></DataTemplate>
                                <DataTemplate DataType="{{markerType}}"><TextBlock Text="marker" /></DataTemplate>
                            </DataTemplateSelector>
                        </ContentPresenter.ContentTemplateSelector>
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        contentPresenter.Content = new ContentSelectorBaseItem();
        var previousVisual = contentPresenter.PresentedContent;

        var exception = Assert.Throws<WclException>(() => contentPresenter.Content = new ContentSelectorAmbiguousItem());

        Assert.Contains("ambiguous DataTemplate matches", exception.Message, StringComparison.Ordinal);
        Assert.Same(previousVisual, contentPresenter.PresentedContent);
    }

    private class ContentSelectorBaseItem
    {
        public string Name => "base-item";
    }

    private class ContentSelectorDerivedItem : ContentSelectorBaseItem { }
    private sealed class ContentSelectorLeafItem : ContentSelectorDerivedItem { }
    private interface IContentSelectorMarker { }
    private sealed class ContentSelectorMarkedItem : IContentSelectorMarker { }
    private sealed class ContentSelectorAmbiguousItem : ContentSelectorBaseItem, IContentSelectorMarker { }

    [Fact]
    public void RuntimeDataTemplateResourcesSupportStaticDynamicAndLocalPrecedence()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <ContentPresenter Content="item">
                        <ContentPresenter.ContentTemplate>
                            <DataTemplate>
                                <DataTemplate.Resources>
                                    <x:Double x:Key="ActionWidth">123</x:Double>
                                </DataTemplate.Resources>
                                <StackPanel>
                                    <Button Width="{DynamicResource ActionWidth}" />
                                    <Button Width="{StaticResource ActionWidth}" />
                                    <Button Width="{StaticResource ActionWidth}">
                                        <Button.Resources>
                                            <x:Double x:Key="ActionWidth">77</x:Double>
                                        </Button.Resources>
                                    </Button>
                                </StackPanel>
                            </DataTemplate>
                        </ContentPresenter.ContentTemplate>
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var templateRoot = Assert.IsType<WclStackPanel>(contentPresenter.PresentedContent);
        var buttons = templateRoot.VisualChildren.Cast<FrameworkElement>().ToArray();

        Assert.Equal(new[] { 123d, 123d, 77d }, buttons.Select(button => button.Width));

        var templateResources = Assert.Single(templateRoot.Resources.MergedDictionaries);
        templateResources.Set("ActionWidth", 150d);

        Assert.Equal(150d, buttons[0].Width);
        Assert.Equal(123d, buttons[1].Width);
        Assert.Equal(77d, buttons[2].Width);
    }

    [Fact]
    public void RuntimeBorderAndScrollViewerMaterializeContentTemplates()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Border Content="placeholder">
                        <Border.ContentTemplate><DataTemplate><TextBlock Text="{Binding Title}" /></DataTemplate></Border.ContentTemplate>
                    </Border>
                    <ScrollViewer Content="placeholder">
                        <ScrollViewer.ContentTemplate><DataTemplate><TextBlock Text="{Binding Title}" /></DataTemplate></ScrollViewer.ContentTemplate>
                    </ScrollViewer>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var border = Assert.IsAssignableFrom<WclBorder>(stack.VisualChildren[0]);
        var scrollViewer = Assert.IsAssignableFrom<Wcl.Runtime.WclScrollViewer>(stack.VisualChildren[1]);

        var borderItem = new TemplateItem("Border content");
        var scrollItem = new TemplateItem("ScrollViewer content");
        border.Content = borderItem;
        scrollViewer.Content = scrollItem;

        Assert.Equal("Border content", Assert.IsAssignableFrom<WclTextBlock>(border.PresentedContent).Text);
        Assert.Equal("ScrollViewer content", Assert.IsAssignableFrom<WclTextBlock>(scrollViewer.PresentedContent).Text);
        var nativeBorder = Assert.Single(presenter.Children.OfType<Border>());
        var nativeScrollViewer = Assert.Single(presenter.Children.OfType<Wcl.Controls.WclScrollViewer>());
        Assert.Equal("Border content", Assert.IsType<TextBlock>(nativeBorder.Child).Text);
        Assert.Equal("ScrollViewer content", Assert.IsType<TextBlock>(nativeScrollViewer.Content).Text);

        borderItem.Title = "Updated Border";
        scrollItem.Title = "Updated ScrollViewer";
        Assert.Equal("Updated Border", Assert.IsAssignableFrom<WclTextBlock>(border.PresentedContent).Text);
        Assert.Equal("Updated ScrollViewer", Assert.IsAssignableFrom<WclTextBlock>(scrollViewer.PresentedContent).Text);
        Assert.Equal("Updated Border", Assert.IsType<TextBlock>(nativeBorder.Child).Text);
        Assert.Equal("Updated ScrollViewer", Assert.IsType<TextBlock>(nativeScrollViewer.Content).Text);
    }

    [Fact]
    public void RuntimeButtonAndTextBoxSynchronizeWithAvaloniaAndRouteClick()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Initial" Padding="3" />
                    <TextBox Text="Before" Padding="2" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(presenter.RuntimeRoot.VisualChildren[1]);
        var nativeButton = Assert.IsAssignableFrom<global::Avalonia.Controls.Button>(presenter.Children[0]);
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[1]);

        runtimeButton.Content = "Updated";
        runtimeButton.Padding = new WclThickness(7);
        Assert.Equal("Updated", Assert.IsType<TextBlock>(nativeButton.Content).Text);
        Assert.Equal(new Thickness(7), nativeButton.Padding);

        runtimeTextBox.Text = "Runtime update";
        Assert.Equal("Runtime update", nativeTextBox.Text);
        nativeTextBox.Text = "Platform update";
        Assert.Equal("Platform update", runtimeTextBox.Text);

        WclRoutedEventArgs? routedArgs = null;
        presenter.RuntimeRoot.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, args) => routedArgs = args);
        nativeButton.RaiseEvent(new RoutedEventArgs(global::Avalonia.Controls.Button.ClickEvent));
        Assert.NotNull(routedArgs);
        Assert.Same(runtimeButton, routedArgs!.OriginalSource);
    }

    [Fact]
    public void RuntimeBuilderAppliesGridAttachedPropertiesToBorderChildren()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="*" />
                    </Grid.RowDefinitions>
                    <Border Grid.Row="1" Grid.Column="0" Grid.RowSpan="1" Padding="8">
                        <TextBlock Text="Placed border" />
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var border = Assert.IsAssignableFrom<WclBorder>(Assert.Single(grid.VisualChildren));

        Assert.Equal(1, border.GetValue(WclGridProperties.RowProperty));
        Assert.Equal(0, border.GetValue(WclGridProperties.ColumnProperty));
        Assert.Equal(1, border.GetValue(WclGridProperties.RowSpanProperty));
    }

    [Fact]
    public void RuntimeBuilderKeepsNestedGridInsideBorderOnWclLayoutPath()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Border Padding="4">
                    <Grid>
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>
                        <TextBlock Text="Nested" Grid.Row="0" />
                        <Button Content="Body" Grid.Row="1" />
                    </Grid>
                </Border>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var nativeBorder = Assert.IsType<Border>(window.Content);
        var presenter = Assert.IsType<WclRenderPresenter>(nativeBorder.Child);
        var grid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        Assert.Equal(2, grid.RowDefinitions.Count);
        Assert.IsAssignableFrom<WclBorder>(grid.Parent);
        Assert.IsType<TextBlock>(presenter.Children[0]);
        Assert.IsAssignableFrom<Button>(presenter.Children[1]);
    }

    [Fact]
    public void RuntimeBorderOwnsContentAndSynchronizesPaddingAndFrameworkState()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Border Padding="6,4" IsEnabled="False" Opacity="0.75">
                        <TextBlock Text="Inside" />
                    </Border>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var border = Assert.IsAssignableFrom<WclBorder>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var nativeBorder = Assert.IsType<Border>(Assert.Single(presenter.Children));
        var child = Assert.IsAssignableFrom<WclTextBlock>(border.Content);
        var nativeText = Assert.IsType<TextBlock>(nativeBorder.Child);

        Assert.Same(border, child.Parent);
        Assert.Equal(new WclThickness(6, 4), border.Padding);
        Assert.Equal(new Thickness(6, 4), nativeBorder.Padding);
        Assert.False(nativeBorder.IsEnabled);
        Assert.Equal(0.75, nativeBorder.Opacity);
        Assert.Equal("Inside", child.Text);

        presenter.Measure(new Size(240, 120));
        presenter.Arrange(new Rect(0, 0, 240, 120));
        Assert.True(border.IsMeasureValid);
        Assert.True(child.IsArrangeValid);

        border.Padding = new WclThickness(9);
        border.IsEnabled = true;
        child.Text = "Updated";

        Assert.Equal(new Thickness(9), nativeBorder.Padding);
        Assert.True(nativeBorder.IsEnabled);
        Assert.Equal("Updated", nativeText.Text);
    }

    [Fact]
    public void RuntimeContentPresenterOwnsContentAndHostsNativeChild()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter IsEnabled="False">
                        <TextBlock Text="Presented" />
                    </ContentPresenter>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var contentPresenter = Assert.IsAssignableFrom<WclContentPresenter>(
            Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(contentPresenter.Content);
        var nativeHost = Assert.IsType<Border>(Assert.Single(presenter.Children));
        var nativeText = Assert.IsType<TextBlock>(nativeHost.Child);

        Assert.Same(contentPresenter, runtimeText.Parent);
        Assert.Equal("Presented", nativeText.Text);
        Assert.False(nativeHost.IsEnabled);

        presenter.Measure(new Size(240, 120));
        presenter.Arrange(new Rect(0, 0, 240, 120));
        runtimeText.Text = "Updated";
        Assert.Equal("Updated", nativeText.Text);
    }

    [Fact]
    public void RuntimeButtonCanPresentVisualXamlContent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Padding="8">
                        <TextBlock Text="Nested button content" />
                    </Button>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var runtimeText = Assert.IsAssignableFrom<WclTextBlock>(button.PresentedContent);
        var nativeText = Assert.IsType<TextBlock>(nativeButton.Content);

        Assert.Same(button, runtimeText.Parent);
        Assert.Equal("Nested button content", nativeText.Text);
        runtimeText.Text = "Updated child";
        Assert.Equal("Updated child", nativeText.Text);

        button.ContentTemplate = new WclDataTemplate(value =>
            new WclTextBlock { Text = $"Template: {value}" });
        button.Content = "template data";
        Assert.Equal("Template: template data", Assert.IsType<TextBlock>(nativeButton.Content).Text);
    }

    [Fact]
    public void RuntimeContentPresenterRendersDataContentAndUpdatesIt()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <ContentPresenter Content="Data item" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeContent = Assert.IsAssignableFrom<WclContentPresenter>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeHost = Assert.IsType<Border>(presenter.Children[0]);
        Assert.Equal("Data item", Assert.IsType<TextBlock>(nativeHost.Child).Text);

        runtimeContent.Content = 123;
        Assert.Equal("123", Assert.IsType<TextBlock>(nativeHost.Child).Text);
    }

    [Fact]
    public void RuntimeBuilderUsesWclStackPanelOrientationAndSpacing()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Orientation="Horizontal" Spacing="12">
                    <TextBlock Text="A" />
                    <Button Content="B" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var stack = Assert.IsAssignableFrom<WclStackPanel>(presenter.RuntimeRoot);
        Assert.Equal(WclOrientation.Horizontal, stack.Orientation);
        Assert.Equal(12, stack.Spacing);
    }

    [Fact]
    public void SupportsContentPresenterInDirectRenderBuilder()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ContentPresenter>
                    <TextBlock Text="Direct path" />
                </ContentPresenter>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var contentPresenter = Assert.IsType<ContentControl>(window.Content);
        var child = Assert.IsType<TextBlock>(contentPresenter.Content);

        Assert.Equal("Direct path", child.Text);
    }

    [Fact]
    public void RejectsGridAttachedPropertiesOutsideGrid()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <TextBlock Text="Not in a Grid" Grid.Row="1" />
                </StackPanel>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("direct child of Grid", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsZeroGridSpan()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Grid.RowSpan="0" />
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("greater than zero", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsInvalidGridDefinitionLength()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="-2*" />
                    </Grid.RowDefinitions>
                </Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Grid length", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SupportsNestedGridAndRowColumnSpans()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto" />
                        <RowDefinition Height="*" />
                    </Grid.RowDefinitions>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="2*" />
                    </Grid.ColumnDefinitions>
                    <Grid Grid.Row="1" Grid.Column="0" Grid.ColumnSpan="2">
                        <Grid.RowDefinitions>
                            <RowDefinition Height="Auto" />
                            <RowDefinition Height="*" />
                        </Grid.RowDefinitions>
                        <TextBlock Text="Nested header" Grid.Row="0" />
                        <Button Content="Nested body" Grid.Row="1" Grid.RowSpan="1" />
                    </Grid>
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var outer = Assert.IsType<Grid>(window.Content);
        var nested = Assert.IsType<Grid>(outer.Children[0]);

        Assert.Equal(1, Grid.GetRow(nested));
        Assert.Equal(0, Grid.GetColumn(nested));
        Assert.Equal(2, Grid.GetColumnSpan(nested));
        Assert.Equal(2, nested.RowDefinitions.Count);
        Assert.Equal(0, Grid.GetRow(nested.Children[0]));
        Assert.Equal(1, Grid.GetRow(nested.Children[1]));
        Assert.Equal(1, Grid.GetRowSpan(nested.Children[1]));
    }

    [Fact]
    public void ConvertsThicknessColorsAndEnums()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Border Padding="1,2,3,4" Background="#FFFF0000">
                    <StackPanel Orientation="Horizontal" />
                </Border>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var border = Assert.IsType<Border>(window.Content);

        Assert.Equal(new Thickness(1, 2, 3, 4), border.Padding);
        Assert.Equal(Color.Parse("#FFFF0000"), ((ISolidColorBrush)border.Background!).Color);
        Assert.Equal(
            Orientation.Horizontal,
            Assert.IsType<StackPanel>(border.Child).Orientation);
    }

    [Fact]
    public void DoesNotSilentlyIgnoreUnknownProperties()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button UnknownProperty="0.5" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("UnknownProperty", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WiresClickHandlerThroughResolver()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Run" Click="OnRun" />
            </Window>
            """;
        var resolver = new RecordingClickResolver();
        var window = new WclRenderBuilder(resolver).BuildWindow(WclXamlParser.Parse(xaml));
        var button = Assert.IsAssignableFrom<Button>(window.Content);

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.True(resolver.WasInvoked);
        Assert.Equal("OnRun", resolver.HandlerName);
    }

    [Fact]
    public void BuildUntrustedRuntimeWindowDisablesEventsEvenWhenBuilderHasResolver()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Run" Click="PotentiallyPrivilegedAction" />
            </Window>
            """;
        var resolver = new RecordingClickResolver();
        var builder = new WclRenderBuilder(resolver);

        var window = builder.BuildUntrustedRuntimeWindow(WclXamlParser.Parse(xaml));
        var button = Assert.IsAssignableFrom<Button>(window.Content);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.False(resolver.WasInvoked);
        Assert.Null(resolver.HandlerName);
    }

    [Fact]
    public void BuildUntrustedRuntimeWindowIgnoresDisplayMemberPath()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ItemsControl DisplayMemberPath="Secret.Value" />
            </Window>
            """;

        var window = new WclRenderBuilder().BuildUntrustedRuntimeWindow(WclXamlParser.Parse(xaml));
        var itemsControl = Assert.IsType<Wcl.Controls.WclItemsControl>(window.Content);

        Assert.Null(itemsControl.ItemTemplate);
    }

    private sealed class AccessKeyRecordingResolver : IWclEventHandlerResolver
    {
        public List<(string EventName, string HandlerName)> Events { get; } = [];
        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source) => (_, _) => { };
        public EventHandler<WclRoutedEventArgs> ResolveRoutedInputEvent(string eventName, string handlerName, WclElement source) =>
            (_, _) => Events.Add((eventName, handlerName));
    }

    private sealed class RecordingClickResolver : IWclEventHandlerResolver
    {
        public bool WasInvoked { get; private set; }
        public string? HandlerName { get; private set; }

        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source)
        {
            HandlerName = handlerName;
            return (_, _) => WasInvoked = true;
        }
    }

    [Fact]
    public void UntrustedDocumentModeDoesNotResolveOrWireDocumentEvents()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Run" Click="PotentiallyPrivilegedAction" />
            </Window>
            """;
        var resolver = new RecordingClickResolver();
        var window = new WclRenderBuilder(resolver, allowDocumentEvents: false)
            .BuildWindow(WclXamlParser.Parse(xaml));
        var button = Assert.IsAssignableFrom<Button>(window.Content);

        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.False(resolver.WasInvoked);
        Assert.Null(resolver.HandlerName);
    }

    [Fact]
    public void RequiresResolverForCodeBehindClickHandlers()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Run" Click="OnRun" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("event resolver", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderResolvesApplicationResourcesAsFallbackScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid><Border Background="{StaticResource Accent}" /></Grid>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        var accent = new WclSolidColorBrush("#123456");
        applicationResources.Add("Accent", accent);
        applicationResources.Add("Greeting", "Initial");

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeRoot = Assert.IsAssignableFrom<FrameworkElement>(Assert.Single(presenter.RuntimeRoot.VisualChildren));

        Assert.True(runtimeRoot.TryFindResource("Accent", out var resolved));
        Assert.Same(accent, resolved);

        var observed = new List<string>();
        using var binding = runtimeRoot.BindDynamicResource<string>("Greeting", observed.Add);
        applicationResources.Set("Greeting", "Updated");
        Assert.Equal(new[] { "Initial", "Updated" }, observed);
    }

    [Fact]
    public void RuntimeBuilderMaterializesDynamicResourceAndTracksApplicationResourceChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <TextBlock Foreground="{DynamicResource Accent}" />
                    <Button Width="{DynamicResource ActionWidth}" />
                </Grid>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        applicationResources.Add("Accent", new WclSolidColorBrush("#123456"));
        applicationResources.Add("ActionWidth", 120d);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[0]);
        var runtimeButton = Assert.IsAssignableFrom<FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        Assert.Equal(Brush.Parse("#123456"), textBlock.Foreground);
        Assert.Equal(120d, runtimeButton.Width);

        applicationResources.Set("Accent", new WclSolidColorBrush("#ABCDEF"));
        applicationResources.Set("ActionWidth", 240d);

        Assert.Equal(Brush.Parse("#ABCDEF"), textBlock.Foreground);
        Assert.Equal(240d, runtimeButton.Width);

        window.Show();
        window.Close();
        applicationResources.Set("Accent", new WclSolidColorBrush("#FEDCBA"));
        Assert.Equal(Brush.Parse("#ABCDEF"), textBlock.Foreground);
    }



    [Fact]
    public void RuntimeBuilderRejectsInvalidXamlSolidColorBrushResourceAtDeclaration()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <SolidColorBrush x:Key="BrokenBrush" Color="not-a-color" />
                </Window.Resources>
                <TextBlock Text="Unused resource" />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Invalid color or brush", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeStyleRejectsBrushSetterForUnsupportedTargetProperty()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="TextBlock">
                        <Setter Property="Background" Value="#123456" />
                    </Style>
                </Window.Resources>
                <Grid><TextBlock Text="Not supported" /></Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("not supported for TargetType 'TextBlock'", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void XamlParserRejectsDynamicResourceForUnsupportedStyleSetter()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="Width" Value="{DynamicResource LiveWidth}" />
                    </Style>
                </Window.Resources>
                <Grid><Button Content="Not materialized" /></Grid>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("DynamicResource is not supported for Style Setter 'Width'", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderRejectsUnsupportedDynamicStyleSetterInProgrammaticIr()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="InvalidStyle" TargetType="Button">
                        <Setter Property="Width" Value="42" />
                    </Style>
                </Window.Resources>
                <Grid><Button Style="{StaticResource InvalidStyle}" /></Grid>
            </Window>
            """;
        var parsed = WclXamlParser.Parse(xaml);
        var resources = Assert.Single(parsed.Root.PropertyElements, property =>
            property.OwnerType == "Window" && property.Name == "Resources");
        var styleElement = Assert.Single(resources.Items);
        var styleDefinition = Assert.IsType<WclStyleDefinition>(styleElement.StyleDefinition);
        var dynamicSetter = Assert.Single(styleDefinition.Setters) with
        {
            Value = "{DynamicResource LiveWidth}",
            DynamicResourceReference = new WclDynamicResourceReference("LiveWidth")
        };
        var replacedStyle = styleElement with
        {
            StyleDefinition = styleDefinition with { Setters = new[] { dynamicSetter } }
        };
        var replacedResources = resources with { Items = new[] { replacedStyle } };
        var replacedProperties = parsed.Root.PropertyElements
            .Select(property => ReferenceEquals(property, resources) ? replacedResources : property)
            .ToArray();
        var programmaticDocument = parsed with
        {
            Root = parsed.Root with { PropertyElements = replacedProperties }
        };

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(programmaticDocument));

        Assert.Contains("DynamicResource is not supported for Style Setter 'Width'", exception.Message, StringComparison.Ordinal);
        Assert.Equal(dynamicSetter.Source, exception.Location);
    }

    [Fact]
    public void LegacyBuilderRejectsBindingsAndDynamicResourcesInsteadOfIgnoringThem()
    {
        const string rootBinding = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Opacity="{Binding WindowOpacity}">
                <Grid />
            </Window>
            """;
        const string childBinding = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Width="{Binding ContentWidth}" />
            </Window>
            """;
        const string childDynamicResource = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Width="{DynamicResource ContentWidth}" />
            </Window>
            """;

        foreach (var xaml in new[] { rootBinding, childBinding, childDynamicResource })
        {
            var sink = new TestRuntimeDiagnosticSink();
            var window = new WclRenderBuilder(diagnosticSink: sink).BuildWindow(WclXamlParser.Parse(xaml));

            Assert.NotNull(window);
            var diagnostic = Assert.Single(sink.Diagnostics);
            Assert.Equal(WclRuntimeDiagnosticCodes.LegacyMarkupExtensionIgnored, diagnostic.Code);
            Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal(nameof(WclRenderBuilder.BuildWindow), diagnostic.Operation);
            Assert.NotNull(diagnostic.SourceLocation);
            Assert.Contains("was ignored", diagnostic.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RuntimeWindowRejectsNonTitleRootBindingsExplicitly()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Opacity="{Binding WindowOpacity}">
                <Grid />
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Binding for root Window property 'Opacity' is not supported", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderValidatesProgrammaticBrushResourcesAndPreservesLastValidBrush()
    {
        const string staticXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Foreground="{StaticResource BrokenAccent}" />
            </Window>
            """;
        var staticResources = new WclResourceDictionary();
        staticResources.Add("BrokenAccent", new WclSolidColorBrush("not-a-color"));
        var staticException = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: staticResources)
                .BuildRuntimeWindow(WclXamlParser.Parse(staticXaml)));
        Assert.Contains("Invalid color or brush", staticException.Message, StringComparison.Ordinal);
        Assert.True(staticException.Location.Line > 0);

        const string dynamicXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <TextBlock Text="Live brush" Foreground="{DynamicResource LiveAccent}" />
                </Grid>
            </Window>
            """;
        var dynamicResources = new WclResourceDictionary();
        dynamicResources.Add("LiveAccent", new WclSolidColorBrush("#123456"));
        var window = new WclRenderBuilder(applicationResources: dynamicResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(dynamicXaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsType<TextBlock>(Assert.Single(presenter.Children));
        Assert.Equal(Brush.Parse("#123456"), textBlock.Foreground);

        var invalidColor = Assert.Throws<WclException>(() =>
            dynamicResources.Set("LiveAccent", new WclSolidColorBrush("not-a-color")));
        Assert.Contains("Invalid color or brush", invalidColor.Message, StringComparison.Ordinal);
        Assert.True(invalidColor.Location.Line > 0);
        Assert.Equal(Brush.Parse("#123456"), textBlock.Foreground);

        var emptyColor = Assert.Throws<WclException>(() =>
            dynamicResources.Set("LiveAccent", new WclSolidColorBrush("  ")));
        Assert.Contains("non-empty brush color", emptyColor.Message, StringComparison.Ordinal);
        Assert.True(emptyColor.Location.Line > 0);
        Assert.Equal(Brush.Parse("#123456"), textBlock.Foreground);

        dynamicResources.Set("LiveAccent", new WclSolidColorBrush("#ABCDEF"));
        Assert.Equal(Brush.Parse("#ABCDEF"), textBlock.Foreground);
        window.Close();
    }

    [Fact]
    public void RuntimeStyleSettersSupportStaticDynamicAndLiteralBrushValues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <SolidColorBrush x:Key="ButtonFill" Color="#112233" />
                    <Style TargetType="Button">
                        <Setter Property="Background" Value="{StaticResource ButtonFill}" />
                    </Style>
                    <Style TargetType="TextBlock">
                        <Setter Property="Foreground" Value="{DynamicResource LiveTextBrush}" />
                    </Style>
                    <Style TargetType="Border">
                        <Setter Property="Background" Value="#CC224466" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <Button Content="Static style brush" />
                    <TextBlock Text="Dynamic style brush" />
                    <Border />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("LiveTextBrush", new WclSolidColorBrush("#445566"));

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[1]);
        var border = Assert.IsType<Border>(presenter.Children[2]);

        Assert.Equal(Brush.Parse("#112233"), button.Background);
        Assert.Equal(Brush.Parse("#445566"), textBlock.Foreground);
        Assert.Equal(Brush.Parse("#CC224466"), border.Background);

        resources.Set("LiveTextBrush", new WclSolidColorBrush("#778899"));
        Assert.Equal(Brush.Parse("#778899"), textBlock.Foreground);

        var invalidUpdate = Assert.Throws<WclException>(() =>
            resources.Set("LiveTextBrush", new WclSolidColorBrush("definitely-not-a-brush")));
        Assert.Contains("Invalid color or brush", invalidUpdate.Message, StringComparison.Ordinal);
        Assert.True(invalidUpdate.Location.Line > 0);
        Assert.Equal(Brush.Parse("#778899"), textBlock.Foreground);

        resources.Set("LiveTextBrush", new WclSolidColorBrush("#AABBCC"));
        Assert.Equal(Brush.Parse("#AABBCC"), textBlock.Foreground);
        window.Close();
    }

    [Fact]
    public void RuntimeContentPresenterStyleSupportsBackgroundBrush()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="ContentPresenter">
                        <Setter Property="Background" Value="#334455" />
                    </Style>
                </Window.Resources>
                <Grid>
                    <ContentPresenter Content="Presenter content" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nativeBorder = Assert.IsType<Border>(Assert.Single(presenter.Children));

        Assert.Equal(Brush.Parse("#334455"), nativeBorder.Background);
        window.Close();
    }

    [Fact]
    public void RuntimeStyleStaticBrushResourceRejectsInvalidProgrammaticColor()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style TargetType="Button">
                        <Setter Property="Background" Value="{StaticResource BrokenStyleBrush}" />
                    </Style>
                </Window.Resources>
                <Grid><Button /></Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("BrokenStyleBrush", new WclSolidColorBrush("not-a-color"));

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder(applicationResources: resources)
                .BuildRuntimeWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Invalid color or brush", exception.Message, StringComparison.Ordinal);
        Assert.True(exception.Location.Line > 0);
    }

    [Fact]
    public void RuntimeBuilderMaterializesBooleanDynamicResourceForIsHitTestVisible()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:Boolean x:Key="HitTestVisible">False</x:Boolean>
                </Window.Resources>
                <Grid>
                    <Button Content="Target" IsHitTestVisible="{DynamicResource HitTestVisible}" />
                </Grid>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeGrid = Assert.IsType<WclGrid>(presenter.RuntimeRoot);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(Assert.Single(runtimeGrid.VisualChildren));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));

        Assert.False(runtimeButton.IsHitTestVisible);
        Assert.False(nativeButton.IsHitTestVisible);
        Assert.True(runtimeGrid.Resources.TryGetValue("HitTestVisible", out var initialResource));
        Assert.False(Assert.IsType<bool>(initialResource));

        runtimeGrid.Resources.Set("HitTestVisible", true);
        Assert.True(runtimeButton.IsHitTestVisible);
        Assert.True(nativeButton.IsHitTestVisible);

        runtimeGrid.Resources.Set("HitTestVisible", false);
        Assert.False(runtimeButton.IsHitTestVisible);
        Assert.False(nativeButton.IsHitTestVisible);
    }

    [Fact]
    public void RuntimeBuilderUsesApplicationThemeAndRefreshesDynamicResourcesWhenThemeChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <TextBlock Foreground="{DynamicResource Accent}" />
                </Grid>
            </Window>
            """;
        var light = new WclResourceDictionary();
        light.Add("Accent", new WclSolidColorBrush("#EEEEEE"));
        var dark = new WclResourceDictionary();
        dark.Add("Accent", new WclSolidColorBrush("#222222"));
        var applicationResources = new WclResourceDictionary();
        applicationResources.SetThemeDictionary(WclTheme.Light, light);
        applicationResources.SetThemeDictionary(WclTheme.Dark, dark);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml), applicationTheme: WclTheme.Dark);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[0]);
        var runtimeRoot = presenter.RuntimeRoot;

        Assert.Equal(WclTheme.Dark, runtimeRoot.ActualTheme);
        Assert.Equal(Brush.Parse("#222222"), textBlock.Foreground);

        runtimeRoot.RequestedTheme = WclTheme.Light;
        Assert.Equal(WclTheme.Light, runtimeRoot.ActualTheme);
        Assert.Equal(Brush.Parse("#EEEEEE"), textBlock.Foreground);

        runtimeRoot.RequestedTheme = WclTheme.Dark;
        Assert.Equal(Brush.Parse("#222222"), textBlock.Foreground);
    }

    [Fact]
    public void RuntimeBuilderAppliesDynamicBackgroundToRuntimePanels()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid Background="{DynamicResource Surface}">
                    <StackPanel Background="{DynamicResource Surface}" />
                </Grid>
            </Window>
            """;
        var resources = new WclResourceDictionary();
        resources.Add("Surface", new WclSolidColorBrush("#123456"));
        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var rootPresenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nestedPresenter = Assert.IsType<WclRenderPresenter>(Assert.Single(rootPresenter.Children));
        Assert.Equal(Brush.Parse("#123456"), rootPresenter.Background);
        Assert.Equal(Brush.Parse("#123456"), nestedPresenter.Background);

        resources.Set("Surface", new WclSolidColorBrush("#ABCDEF"));
        Assert.Equal(Brush.Parse("#ABCDEF"), rootPresenter.Background);
        Assert.Equal(Brush.Parse("#ABCDEF"), nestedPresenter.Background);
    }

    [Fact]
    public void RuntimeBuilderRejectsDynamicResourceOnWindowRootExplicitly()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    Width="{DynamicResource WindowWidth}" />
            """;
        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("not supported on the Window root", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderPrefersWindowResourcesOverApplicationResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <SolidColorBrush x:Key="Accent" Color="#ABCDEF" />
                </Window.Resources>
                <Grid><TextBlock Text="Window resource" /></Grid>
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        var applicationAccent = new WclSolidColorBrush("#123456");
        applicationResources.Add("Accent", applicationAccent);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeRoot = Assert.IsAssignableFrom<FrameworkElement>(Assert.Single(presenter.RuntimeRoot.VisualChildren));

        Assert.True(runtimeRoot.TryFindResource("Accent", out var resolved));
        Assert.Equal(new WclSolidColorBrush("#ABCDEF"), resolved);
    }

    [Fact]
    public void RuntimeBuilderRejectsDeepIrBeforeRecursiveMaterialization()
    {
        var child = CreateElement("TextBlock");
        for (var depth = 0; depth < 130; depth++)
            child = CreateElement("StackPanel", new[] { child });
        var document = new WclDocument(CreateElement("Window", new[] { child }), "manual", string.Empty);

        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(document));

        Assert.Contains("nesting cannot exceed 128", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectBuilderRejectsOversizedIrBeforeCreatingNativeControls()
    {
        var children = Enumerable.Range(0, 100_001).Select(_ => CreateElement("TextBlock")).ToArray();
        var document = new WclDocument(CreateElement("Window", new[] { CreateElement("StackPanel", children) }), "manual", string.Empty);

        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildWindow(document));

        Assert.Contains("more than 100000 element occurrences", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderRejectsCyclicIrGraph()
    {
        var children = new List<WclElement>();
        var cyclic = CreateElement("StackPanel", children);
        children.Add(cyclic);
        var document = new WclDocument(CreateElement("Window", new[] { cyclic }), "manual", string.Empty);

        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(document));

        Assert.Contains("contains a cycle", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeBuilderCountsTemplateVisualRootsInItsTreeBudget()
    {
        var templateRoot = CreateElement("TextBlock");
        for (var depth = 0; depth < 130; depth++)
            templateRoot = CreateElement("StackPanel", new[] { templateRoot });
        var button = CreateElement("Button") with
        {
            PropertyElements = new[]
            {
                new WclPropertyElement("Button", "ContentTemplate", Array.Empty<WclElement>(), WclSourceLocation.Unknown)
                {
                    DataTemplate = new WclDataTemplateDefinition(new[] { templateRoot }, WclSourceLocation.Unknown)
                }
            }
        };
        var document = new WclDocument(CreateElement("Window", new[] { button }), "manual", string.Empty);

        var exception = Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(document));

        Assert.Contains("nesting cannot exceed 128", exception.Message, StringComparison.Ordinal);
    }

    private static WclElement CreateElement(string typeName, IReadOnlyList<WclElement>? children = null) =>
        new(typeName, "http://schemas.microsoft.com/winfx/2006/xaml/presentation", null,
            Array.Empty<WclProperty>(), Array.Empty<WclEvent>(), children ?? Array.Empty<WclElement>(), WclSourceLocation.Unknown);

    [Fact]
    public void RuntimeWindowCloseDisposesBindingsAndDetachesApplicationResources()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid />
            </Window>
            """;
        var applicationResources = new WclResourceDictionary();
        applicationResources.Add("Greeting", "Initial");
        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeRoot = presenter.RuntimeRoot;
        var observed = new List<string>();
        runtimeRoot.BindDynamicResource<string>("Greeting", observed.Add);

        window.Show();
        window.Close();
        applicationResources.Set("Greeting", "After close");

        Assert.Equal(new[] { "Initial" }, observed);
    }

    private sealed record UnsupportedTestTransform : WclTransform;

    private sealed class TransformBindingModel : INotifyPropertyChanged
    {
        private double _offsetX;
        private double _scaleX;
        private double _angle;
        private PropertyChangedEventHandler? _propertyChanged;

        public double OffsetX
        {
            get => _offsetX;
            set { if (_offsetX == value) return; _offsetX = value; OnPropertyChanged(nameof(OffsetX)); }
        }

        public double ScaleX
        {
            get => _scaleX;
            set { if (_scaleX == value) return; _scaleX = value; OnPropertyChanged(nameof(ScaleX)); }
        }

        public double Angle
        {
            get => _angle;
            set { if (_angle == value) return; _angle = value; OnPropertyChanged(nameof(Angle)); }
        }

        public int ActiveSubscriptions { get; private set; }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { _propertyChanged += value; ActiveSubscriptions++; }
            remove { _propertyChanged -= value; ActiveSubscriptions--; }
        }

        private void OnPropertyChanged(string propertyName) =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

}
