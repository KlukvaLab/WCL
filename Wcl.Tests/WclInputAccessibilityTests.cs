using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Wcl.Render;
using Wcl.IR;
using Wcl.Parser;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclInputAccessibilityTests
{
    public WclInputAccessibilityTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void RuntimeControlsApplyFocusableTabOrderAndAutomationMetadata()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Focusable="True" TabIndex="4"
                            AutomationProperties.Name="Main form">
                    <Button Content="Save" Focusable="True" TabIndex="2"
                            AutomationProperties.Name="Save document"
                            AutomationProperties.HelpText="Saves the current document"
                            AutomationProperties.AutomationId="save-document" />
                    <CheckBox Content="Remember me" Focusable="True" TabIndex="0"
                              AutomationProperties.Name="Remember preference" />
                    <TextBox Text="Name" Focusable="True" TabIndex="1"
                             AutomationProperties.Name="Name input" />
                    <TextBlock Text="A label" Focusable="True" TabIndex="3"
                               AutomationProperties.Name="Status label" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        Assert.True(presenter.Focusable);
        Assert.Equal(4, presenter.TabIndex);
        Assert.Equal("Main form", AutomationProperties.GetName(presenter));

        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var checkBox = Assert.IsType<Wcl.Controls.WclCheckBox>(presenter.Children[1]);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[2]);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[3]);

        Assert.True(button.Focusable);
        Assert.Equal(2, button.TabIndex);
        Assert.Equal("Save document", AutomationProperties.GetName(button));
        Assert.Equal("Saves the current document", AutomationProperties.GetHelpText(button));
        Assert.Equal("save-document", AutomationProperties.GetAutomationId(button));

        Assert.True(checkBox.Focusable);
        Assert.Equal(0, checkBox.TabIndex);
        Assert.Equal("Remember preference", AutomationProperties.GetName(checkBox));

        Assert.True(textBox.Focusable);
        Assert.Equal(1, textBox.TabIndex);
        Assert.Equal("Name input", AutomationProperties.GetName(textBox));

        Assert.True(textBlock.Focusable);
        Assert.Equal(3, textBlock.TabIndex);
        Assert.Equal("Status label", AutomationProperties.GetName(textBlock));
    }

    [Fact]
    public void NativeTabTraversalSkipsDisabledControlsAndDisabledAncestors()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Disabled button" IsEnabled="False" Focusable="True" TabIndex="0"
                            AutomationProperties.Name="Unavailable action" />
                    <Button Content="Enabled action" Focusable="True" TabIndex="1"
                            AutomationProperties.Name="Enabled action" />
                    <StackPanel IsEnabled="False">
                        <CheckBox Content="Disabled group choice" Focusable="True" TabIndex="2"
                                  AutomationProperties.Name="Unavailable preference" />
                    </StackPanel>
                    <TextBox Text="Editable" Focusable="True" TabIndex="3"
                             AutomationProperties.Name="Editable field" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nativeDisabledButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeEnabledButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);
        var disabledGroup = Assert.IsType<WclRenderPresenter>(presenter.Children[2]);
        var nativeDisabledCheckBox = Assert.IsType<Wcl.Controls.WclCheckBox>(disabledGroup.Children[0]);
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[3]);
        var runtimeDisabledButton = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeEnabledButton = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var runtimeDisabledGroup = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[2]);
        var runtimeDisabledCheckBox = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(runtimeDisabledGroup.VisualChildren[0]);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[3]);

        Assert.False(nativeDisabledButton.IsEnabled);
        Assert.False(nativeDisabledCheckBox.IsEffectivelyEnabled);
        Assert.False(runtimeDisabledCheckBox.IsEffectivelyEnabled);
        Assert.Equal("Unavailable action", AutomationProperties.GetName(nativeDisabledButton));
        Assert.Equal("Unavailable preference", AutomationProperties.GetName(nativeDisabledCheckBox));

        window.Show();
        try
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(nativeEnabledButton.IsFocused);
            Assert.Same(runtimeEnabledButton, presenter.RuntimeFocusManager!.FocusedElement);
            Assert.False(nativeDisabledButton.IsFocused);
            Assert.False(nativeDisabledCheckBox.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(nativeTextBox.IsFocused);
            Assert.Same(runtimeTextBox, presenter.RuntimeFocusManager!.FocusedElement);
            Assert.False(nativeDisabledButton.IsFocused);
            Assert.False(nativeDisabledCheckBox.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(nativeEnabledButton.IsFocused);
            Assert.Same(runtimeEnabledButton, presenter.RuntimeFocusManager!.FocusedElement);

            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Assert.True(nativeTextBox.IsFocused);
            Assert.Same(runtimeTextBox, presenter.RuntimeFocusManager!.FocusedElement);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeBuilderSupportsNestedFocusScopeAttributesAndRestoration()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel FocusManager.IsFocusScope="True">
                        <Button Content="Inside first" />
                        <Button Content="Inside second" />
                    </StackPanel>
                    <Button Content="Outside" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = presenter.RuntimeRoot;
        var scope = Assert.IsType<Wcl.Runtime.WclStackPanel>(root.VisualChildren[0]);
        var first = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(scope.VisualChildren[0]);
        var second = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(scope.VisualChildren[1]);
        var outside = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(root.VisualChildren[1]);

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scope));
            Assert.True(focusManager.TryFocus(first));
            Assert.Same(first, focusManager.GetFocusedElementForScope(scope));
            Assert.True(focusManager.TryFocus(second));
            Assert.True(focusManager.TryFocus(outside));
            Assert.Same(second, focusManager.GetFocusedElementForScope(scope));
            Assert.True(focusManager.TryFocusLastFocusedElement(scope));
            Assert.Same(second, focusManager.FocusedElement);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void NativeTabNavigationRestoresRememberedElementWhenEnteringNestedFocusScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Before" />
                    <StackPanel FocusManager.IsFocusScope="True">
                        <Button Content="First" />
                        <Button Content="Remembered" />
                    </StackPanel>
                    <Button Content="After" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var before = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var scopePresenter = Assert.IsType<WclRenderPresenter>(presenter.Children[1]);
        var first = Assert.IsType<Wcl.Controls.WclButton>(scopePresenter.Children[0]);
        var remembered = Assert.IsType<Wcl.Controls.WclButton>(scopePresenter.Children[1]);
        var after = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[2]);
        var runtimeBefore = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeScope = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var runtimeRemembered = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(runtimeScope.VisualChildren[1]);
        var runtimeAfter = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[2]);

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(runtimeRemembered));
            Assert.True(focusManager.TryFocus(runtimeBefore));

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(remembered.IsFocused);
            Assert.False(first.IsFocused);
            Assert.Same(runtimeRemembered, focusManager.FocusedElement);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(after.IsFocused);
            Assert.False(remembered.IsFocused);
            Assert.Same(runtimeAfter, focusManager.FocusedElement);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void NativeKeyTipTextInputDispatchRespectsActiveFocusScope()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel FocusManager.IsFocusScope="True">
                        <Button Content="Inner action" AccessKeyManager.AccessKey="i" />
                    </StackPanel>
                    <Button Content="Outer action" AccessKeyManager.AccessKey="o" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scopePresenter = Assert.IsType<WclRenderPresenter>(presenter.Children[0]);
        var innerNative = Assert.IsType<Wcl.Controls.WclButton>(scopePresenter.Children[0]);
        var outerNative = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);
        var runtimeScope = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var innerRuntime = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(runtimeScope.VisualChildren[0]);
        var outerRuntime = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[1]);
        var activations = new List<string>();
        innerRuntime.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("inner"));
        outerRuntime.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("outer"));

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(innerRuntime));
            var innerAccessText = Assert.Single(innerNative.GetVisualDescendants().OfType<AccessText>());
            var outerAccessText = Assert.Single(outerNative.GetVisualDescendants().OfType<AccessText>());

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.True(innerAccessText.ShowAccessKey);
            Assert.False(outerAccessText.ShowAccessKey);

            var outerKey = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.O,
                KeyModifiers = KeyModifiers.Alt
            };
            window.RaiseEvent(outerKey);
            Assert.False(outerKey.Handled);
            Assert.Empty(activations);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.False(innerAccessText.ShowAccessKey);
            Assert.Contains(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "I");

            window.KeyTextInput("i");
            Assert.Equal(new[] { "inner" }, activations);
            Assert.False(outerAccessText.ShowAccessKey);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void NativeKeyTipsShowPositionedBadgesAndRemainAfterAltRelease()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Открыть" AccessKeyManager.AccessKey="й"
                            KeyTipPlacementMode="Right" KeyTipHorizontalOffset="6" KeyTipVerticalOffset="3" />
                    <Button Content="Hidden" AccessKeyManager.AccessKey="h" KeyTipPlacementMode="Hidden" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var open = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var nativeOpen = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var activations = 0;
        var displayRequests = 0;
        var displayDismissals = 0;
        open.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations++);
        open.AddHandler(Wcl.Runtime.UIElement.AccessKeyDisplayRequestedEvent, (_, _) => displayRequests++);
        open.AddHandler(Wcl.Runtime.UIElement.AccessKeyDisplayDismissedEvent, (_, _) => displayDismissals++);

        window.Show();
        try
        {
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });

            var badge = Assert.Single(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "Й");
            Assert.Equal(1, displayRequests);
            Assert.Equal(0, displayDismissals);
            Assert.DoesNotContain(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "H");
            var nativeOrigin = nativeOpen.TranslatePoint(new Point(0, 0), presenter);
            Assert.NotNull(nativeOrigin);
            Assert.Equal(nativeOrigin.Value.X + nativeOpen.Bounds.Width + 6, Canvas.GetLeft(badge), 1);
            Assert.Equal(nativeOrigin.Value.Y + (nativeOpen.Bounds.Height - badge.DesiredSize.Height) / 2 + 3,
                Canvas.GetTop(badge), 1);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.Contains(badge, presenter.GetVisualDescendants());

            var physicalKey = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.O,
                KeyModifiers = KeyModifiers.None
            };
            window.RaiseEvent(physicalKey);
            Assert.False(physicalKey.Handled);
            Assert.Equal(0, activations);

            window.KeyTextInput("й");
            Assert.Equal(1, activations);
            Assert.Equal(1, displayDismissals);
            Assert.DoesNotContain(badge, presenter.GetVisualDescendants());

            Wcl.Runtime.WclAccessKeyManager.SetExitDisplayModeOnAccessKeyInvoked(open, false);
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            var persistentBadge = Assert.Single(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "Й");
            window.KeyTextInput("Й");
            Assert.Equal(2, activations);
            Assert.Equal(1, displayDismissals);
            Assert.Single(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "Й");

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                KeyModifiers = KeyModifiers.None
            });
            Assert.Equal(2, displayDismissals);
            Assert.DoesNotContain(persistentBadge, presenter.GetVisualDescendants());
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeAccessKeySupportsLiveLocalizedBindingAndStyleDefaults()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="LocalizedButtonStyle" TargetType="Button">
                        <Setter Property="AccessKeyManager.AccessKey" Value="й" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <Button Content="Йти" AccessKeyManager.AccessKey="{Binding LocalizedAccessKey}" />
                    <Button Content="Сохранить" Style="{StaticResource LocalizedButtonStyle}" />
                </StackPanel>
            </Window>
            """;
        var model = new AccessKeyLocalizationModel { LocalizedAccessKey = "й" };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var bound = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var styled = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[1]);
        Assert.Equal("й", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(bound));
        Assert.Equal("й", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(styled));

        window.Show();
        try
        {
            var boundNative = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
            var boundCue = Assert.Single(boundNative.GetVisualDescendants().OfType<AccessText>());
            Assert.Equal("_Йти", boundCue.Text);

            var activations = 0;
            bound.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations++);
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.Contains(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "Й");

            model.LocalizedAccessKey = "к";
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("к", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(bound));
            Assert.Equal("Йти", boundCue.Text);
            Assert.Contains(presenter.GetVisualDescendants().OfType<Border>(),
                border => border.Child is TextBlock text && text.Text == "К");

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            window.KeyTextInput("к");
            Assert.Equal(1, activations);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeAccessKeyTemplateBindingTracksTemplatedParentChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Йти" AccessKeyManager.AccessKey="й">
                        <Button.Template>
                            <ControlTemplate>
                                <Border AccessKeyManager.AccessKey="{TemplateBinding AccessKeyManager.AccessKey}" />
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var templateRoot = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(button.PresentedContent);

        Assert.Equal("й", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(button));
        Assert.Equal("й", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(templateRoot));

        Wcl.Runtime.WclAccessKeyManager.SetAccessKey(button, "к");
        Assert.Equal("к", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(templateRoot));

        Wcl.Runtime.WclAccessKeyManager.SetAccessKey(button, string.Empty);
        Assert.Equal(string.Empty, Wcl.Runtime.WclAccessKeyManager.GetAccessKey(templateRoot));

        window.Close();
    }

    [Fact]
    public void RuntimeXamlUidLocalizesTextContentAccessKeysAndAutomationMetadataLive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    x:Uid="ApplicationWindow" Title="Default window title">
                <Window.Resources>
                    <Style TargetType="TextBlock">
                        <Setter Property="Text" Value="Style fallback" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <Button x:Uid="OpenAction" Content="Open default"
                            AccessKeyManager.AccessKey="o"
                            AutomationProperties.Name="Open default name">
                        <Button.Template>
                            <ControlTemplate>
                                <Border>
                                    <TextBlock x:Uid="ActionTemplateLabel" Text="Default template label" />
                                </Border>
                            </ControlTemplate>
                        </Button.Template>
                    </Button>
                    <TextBlock x:Uid="Header" Text="Default header" />
                    <TextBlock x:Uid="StyledHeader" />
                </StackPanel>
            </Window>
            """;
        var resources = new Wcl.Runtime.WclResourceDictionary();
        resources.Add("ApplicationWindow.Title", "Localized window title");
        resources.Add("OpenAction.Content", "Open localized");
        resources.Add("OpenAction.AccessKeyManager.AccessKey", "o");
        resources.Add("OpenAction.AutomationProperties.Name", "Open localized name");
        resources.Add("Header.Text", "Localized header");
        resources.Add("ActionTemplateLabel.Text", "Localized template label");

        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var textBlock = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBlock>(presenter.RuntimeRoot.VisualChildren[1]);
        var styledTextBlock = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBlock>(presenter.RuntimeRoot.VisualChildren[2]);
        var templateBorder = Assert.IsAssignableFrom<Wcl.Runtime.WclBorder>(button.PresentedContent);
        var templateText = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBlock>(templateBorder.PresentedContent);

        Assert.Equal("Localized window title", window.Title);
        Assert.Equal("Open localized", button.Content);
        Assert.Equal("Localized template label", templateText.Text);
        Assert.Equal("o", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(button));
        Assert.Equal("Open localized name", button.AutomationName);
        Assert.Equal("Localized header", textBlock.Text);
        Assert.Equal("Style fallback", styledTextBlock.Text);

        resources.Set("StyledHeader.Text", "Styled translation");
        Assert.Equal("Styled translation", styledTextBlock.Text);

        resources.Set("ApplicationWindow.Title", "Заголовок окна");
        resources.Set("OpenAction.Content", "Открыть");
        resources.Set("OpenAction.AccessKeyManager.AccessKey", "к");
        resources.Set("OpenAction.AutomationProperties.Name", "Открыть файл");
        resources.Set("Header.Text", "Настройки");
        resources.Set("ActionTemplateLabel.Text", "Открыть файл");

        Assert.Equal("Заголовок окна", window.Title);
        Assert.Equal("Открыть", button.Content);
        Assert.Equal("к", Wcl.Runtime.WclAccessKeyManager.GetAccessKey(button));
        Assert.Equal("Открыть файл", button.AutomationName);
        Assert.Equal("Настройки", textBlock.Text);
        Assert.Equal("Открыть файл", templateText.Text);

        resources.Remove("ApplicationWindow.Title");
        resources.Remove("OpenAction.Content");
        resources.Remove("Header.Text");
        resources.Remove("StyledHeader.Text");
        resources.Remove("ActionTemplateLabel.Text");
        Assert.Equal("Default window title", window.Title);
        Assert.Equal("Open default", button.Content);
        Assert.Equal("Default template label", templateText.Text);
        Assert.Equal("Default header", textBlock.Text);
        Assert.Equal("Style fallback", styledTextBlock.Text);

        window.Close();
    }

    [Fact]
    public void RuntimeXamlUidLocalizesTextBoxPlaceholderTextAndPreservesExplicitExpressions()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:String x:Key="StaticHint">Static prompt</x:String>
                    <Style x:Key="InputStyle" TargetType="TextBox">
                        <Setter Property="PlaceholderText" Value="Style prompt" />
                    </Style>
                    <Style x:Key="DynamicInputStyle" TargetType="TextBox">
                        <Setter Property="PlaceholderText" Value="{DynamicResource StyledDynamicHint}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <TextBox x:Uid="Search" PlaceholderText="Search by name" />
                    <TextBox x:Uid="StaticSearch" PlaceholderText="{StaticResource StaticHint}" />
                    <TextBox x:Uid="DynamicSearch" PlaceholderText="{DynamicResource DynamicHint}" />
                    <TextBox x:Uid="BoundSearch" PlaceholderText="{Binding Prompt}" />
                    <TextBox x:Uid="StyledSearch" Style="{StaticResource InputStyle}" />
                    <TextBox Style="{StaticResource DynamicInputStyle}" />
                </StackPanel>
            </Window>
            """;
        var applicationResources = new Wcl.Runtime.WclResourceDictionary();
        applicationResources.Add("DynamicHint", "Dynamic prompt");
        applicationResources.Add("StaticSearch.PlaceholderText", "Ignored static localization");
        applicationResources.Add("DynamicSearch.PlaceholderText", "Ignored dynamic localization");
        applicationResources.Add("BoundSearch.PlaceholderText", "Ignored binding localization");
        applicationResources.Add("StyledDynamicHint", "Dynamic style prompt");
        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml), dataContext: new { Prompt = "Bound prompt" });
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = presenter.RuntimeRoot;
        var textBoxes = root.VisualChildren.Cast<Wcl.Runtime.WclTextBox>().ToArray();
        Assert.Equal(6, textBoxes.Length);

        Assert.Equal("Search by name", textBoxes[0].PlaceholderText);
        Assert.Equal("Static prompt", textBoxes[1].PlaceholderText);
        Assert.Equal("Dynamic prompt", textBoxes[2].PlaceholderText);
        Assert.Equal("Bound prompt", textBoxes[3].PlaceholderText);
        Assert.Equal("Style prompt", textBoxes[4].PlaceholderText);
        Assert.Equal("Dynamic style prompt", textBoxes[5].PlaceholderText);

        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(
            textBoxes[0].GetType().GetProperty("NativeControl")!.GetValue(textBoxes[0]));
        Assert.Equal("Search by name", nativeTextBox.PlaceholderText);

        applicationResources.Set("Search.PlaceholderText", "Localized search");
        applicationResources.Set("StyledSearch.PlaceholderText", "Localized styled search");
        root.Resources.Set("DynamicHint", "Updated dynamic prompt");
        root.Resources.Set("StyledDynamicHint", "Updated dynamic style prompt");
        Assert.Equal("Localized search", textBoxes[0].PlaceholderText);
        Assert.Equal("Localized styled search", textBoxes[4].PlaceholderText);
        Assert.Equal("Updated dynamic prompt", textBoxes[2].PlaceholderText);
        Assert.Equal("Updated dynamic style prompt", textBoxes[5].PlaceholderText);
        Assert.Equal("Localized search", nativeTextBox.PlaceholderText);

        applicationResources.Remove("Search.PlaceholderText");
        applicationResources.Remove("StyledSearch.PlaceholderText");
        Assert.Equal("Search by name", textBoxes[0].PlaceholderText);
        Assert.Equal("Style prompt", textBoxes[4].PlaceholderText);

        window.Close();
    }

    [Fact]
    public void LocalizationManagerSwitchesXamlLanguageWithoutRebuildingTheWindow()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <TextBlock x:Uid="Greeting" Text="Default greeting" />
                </Grid>
            </Window>
            """;
        var localization = new Wcl.Runtime.WclLocalizationManager("en");
        var english = new Wcl.Runtime.WclResourceDictionary();
        english.Add("Greeting.Text", "Hello");
        var russian = new Wcl.Runtime.WclResourceDictionary();
        russian.Add("Greeting.Text", "Привет");
        localization.AddLanguage("en", english);
        localization.AddLanguage("ru", russian);
        var applicationResources = new Wcl.Runtime.WclResourceDictionary();
        applicationResources.AddMergedDictionary(localization.Resources);
        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.Equal("Default greeting", textBlock.Text);
        localization.SetLanguage("en");
        Assert.Equal("Hello", textBlock.Text);
        localization.SetLanguage("ru");
        Assert.Equal("Привет", textBlock.Text);
        localization.SetLanguage("en");
        Assert.Equal("Hello", textBlock.Text);

        window.Close();
    }

    [Fact]
    public void RuntimeXamlUidTracksMergedLanguageDictionaryReplacement()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <TextBlock x:Uid="Greeting" Text="Default greeting" />
                </Grid>
            </Window>
            """;
        var english = new Wcl.Runtime.WclResourceDictionary();
        english.Add("Greeting.Text", "Hello");
        var russian = new Wcl.Runtime.WclResourceDictionary();
        russian.Add("Greeting.Text", "Привет");
        var applicationResources = new Wcl.Runtime.WclResourceDictionary();
        applicationResources.AddMergedDictionary(english);

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var textBlock = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBlock>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.Equal("Hello", textBlock.Text);

        Assert.True(applicationResources.RemoveMergedDictionary(english));
        applicationResources.AddMergedDictionary(russian);
        Assert.Equal("Привет", textBlock.Text);

        window.Close();
    }

    [Fact]
    public void RuntimeXamlUidUsesElementThenWindowThenApplicationResourcePrecedence()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <x:String x:Key="Shared.Content">Window value</x:String>
                    <x:String x:Key="Local.Content">Window fallback</x:String>
                </Window.Resources>
                <StackPanel>
                    <Button x:Uid="Shared" Content="Default shared" />
                    <Button x:Uid="Local" Content="Default local">
                        <Button.Resources>
                            <x:String x:Key="Local.Content">Element value</x:String>
                        </Button.Resources>
                    </Button>
                </StackPanel>
            </Window>
            """;
        var applicationResources = new Wcl.Runtime.WclResourceDictionary();
        applicationResources.Add("Shared.Content", "Application value");
        applicationResources.Add("Local.Content", "Application fallback");

        var window = new WclRenderBuilder(applicationResources: applicationResources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = presenter.RuntimeRoot;
        var shared = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(root.VisualChildren[0]);
        var local = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(root.VisualChildren[1]);

        Assert.Equal("Window value", shared.Content);
        Assert.Equal("Element value", local.Content);

        applicationResources.Set("Shared.Content", "New application value");
        root.Resources.Set("Shared.Content", "Updated window value");
        root.Resources.Set("Local.Content", "Updated window fallback");

        Assert.Equal("Updated window value", shared.Content);
        Assert.Equal("Element value", local.Content);
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderBindsAccessKeyScopeOwnerAcrossBranchesAndShowsSharedCues()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel IsAccessKeyScope="True">
                        <Button Content="Shared action" AccessKeyManager.AccessKey="x" />
                    </StackPanel>
                    <StackPanel AccessKeyScopeOwner="{Binding ScopeOwner}">
                        <Button Content="Flyout action" AccessKeyManager.AccessKey="x" />
                    </StackPanel>
                    <Button Content="Unrelated action" AccessKeyManager.AccessKey="x" />
                </StackPanel>
            </Window>
            """;
        var model = new AccessKeyScopeOwnerModel();
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scopePresenter = Assert.IsType<WclRenderPresenter>(presenter.Children[0]);
        var popupPresenter = Assert.IsType<WclRenderPresenter>(presenter.Children[1]);
        var sharedNative = Assert.IsType<Wcl.Controls.WclButton>(scopePresenter.Children[0]);
        var popupNative = Assert.IsType<Wcl.Controls.WclButton>(popupPresenter.Children[0]);
        var unrelatedNative = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[2]);
        var scope = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var sharedButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(scope.VisualChildren[0]);
        var popupBranch = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var popupButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(popupBranch.VisualChildren[0]);
        var unrelatedButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[2]);
        model.ScopeOwner = scope;
        Assert.Same(scope, Wcl.Runtime.WclAccessKeyManager.GetAccessKeyScopeOwner(popupBranch));

        var activations = new List<string>();
        sharedButton.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("shared"));
        popupButton.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("popup"));
        unrelatedButton.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("unrelated"));

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(popupButton));
            var sharedCue = Assert.Single(sharedNative.GetVisualDescendants().OfType<AccessText>());
            var popupCue = Assert.Single(popupNative.GetVisualDescendants().OfType<AccessText>());
            var unrelatedCue = Assert.Single(unrelatedNative.GetVisualDescendants().OfType<AccessText>());

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.True(sharedCue.ShowAccessKey);
            Assert.True(popupCue.ShowAccessKey);
            Assert.False(unrelatedCue.ShowAccessKey);

            Assert.True(Wcl.Runtime.WclAccessKeyManager.TryInvokeAccessKey(
                presenter.RuntimeRoot, "x", focusManager));
            Assert.True(Wcl.Runtime.WclAccessKeyManager.TryInvokeAccessKey(
                presenter.RuntimeRoot, "x", focusManager));
            Assert.Equal(new[] { "shared", "popup" }, activations);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.False(sharedCue.ShowAccessKey);
            Assert.False(popupCue.ShowAccessKey);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeFocusScopeSupportsLiveOneWayBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel FocusManager.IsFocusScope="{Binding ScopeIsFocusScope}">
                        <Button Content="Inside" />
                    </StackPanel>
                </StackPanel>
            </Window>
            """;
        var model = new FocusMetadataModel { ScopeIsFocusScope = true };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scope = Assert.IsType<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scope));
        model.ScopeIsFocusScope = false;
        Assert.False(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scope));
        model.ScopeIsFocusScope = true;
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scope));

        window.Close();
    }

    [Fact]
    public void RuntimeFocusScopeSupportsStaticAndDynamicResourcesAndDynamicStyleSetters()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Window.Resources>
                    <Style TargetType="StackPanel">
                        <Setter Property="FocusManager.IsFocusScope" Value="{DynamicResource StyledScope}" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <StackPanel FocusManager.IsFocusScope="{StaticResource StaticScope}" />
                    <StackPanel FocusManager.IsFocusScope="{DynamicResource LiveScope}" />
                    <StackPanel />
                </StackPanel>
            </Window>
            """;
        var resources = new Wcl.Runtime.WclResourceDictionary();
        resources.Add("StaticScope", true);
        resources.Add("LiveScope", false);
        resources.Add("StyledScope", false);
        var window = new WclRenderBuilder(applicationResources: resources)
            .BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scopes = Assert.IsType<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot).VisualChildren
            .Cast<Wcl.Runtime.WclStackPanel>().ToArray();

        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[0]));
        Assert.False(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[1]));
        Assert.False(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[2]));

        resources.Set("LiveScope", true);
        resources.Set("StyledScope", true);
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[1]));
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[2]));

        window.Show();
        window.Close();
        resources.Set("LiveScope", false);
        resources.Set("StyledScope", false);
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[1]));
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scopes[2]));
    }

    [Fact]
    public void RuntimeFocusScopeSupportsLiteralStyleSetters()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Window.Resources>
                    <Style TargetType="StackPanel">
                        <Setter Property="FocusManager.IsFocusScope" Value="True" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <StackPanel>
                        <Button Content="Inside" />
                    </StackPanel>
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var scope = Assert.IsType<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(presenter.RuntimeRoot));
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsFocusScope(scope));
        window.Close();
    }

    [Fact]
    public void RuntimeBuilderMapsPanelZIndexToNativeVisualsAndKeepsItLive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Back" WclPanel.ZIndex="-2" />
                    <Border WclPanel.ZIndex="4"
                            FocusManager.IsSpatialNavigationOccluder="True" />
                </Grid>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeBack = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeFront = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var nativeBack = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeFront = Assert.IsType<Border>(presenter.Children[1]);

        Assert.Equal(-2, Wcl.Runtime.WclPanel.GetZIndex(runtimeBack));
        Assert.Equal(4, Wcl.Runtime.WclPanel.GetZIndex(runtimeFront));
        Assert.Equal(-2, nativeBack.ZIndex);
        Assert.Equal(4, nativeFront.ZIndex);
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsSpatialNavigationOccluder(runtimeFront));

        Wcl.Runtime.WclPanel.SetZIndex(runtimeBack, 7);
        Assert.Equal(7, nativeBack.ZIndex);
        window.Close();
    }

    [Fact]
    public void SpatialNavigationOccluderBindingTracksSourceAndDetachesOnClose()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Border FocusManager.IsSpatialNavigationOccluder="{Binding IsOccluder}" />
                </Grid>
            </Window>
            """;
        var model = new SpatialOccluderModel { IsOccluder = false };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var border = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.False(Wcl.Runtime.WclFocusManager.GetIsSpatialNavigationOccluder(border));
        model.IsOccluder = true;
        Assert.True(Wcl.Runtime.WclFocusManager.GetIsSpatialNavigationOccluder(border));
        model.IsOccluder = false;
        Assert.False(Wcl.Runtime.WclFocusManager.GetIsSpatialNavigationOccluder(border));

        window.Close();
        model.IsOccluder = true;
        Assert.False(Wcl.Runtime.WclFocusManager.GetIsSpatialNavigationOccluder(border));
    }

    [Fact]
    public void RuntimeBuilderRejectsInvalidSpatialNavigationOccluderMetadata()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Border FocusManager.IsSpatialNavigationOccluder="maybe" />
                </Grid>
            </Window>
            """;
        Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
    }

    [Fact]
    public void IsEnabledInheritanceSynchronizesEffectiveStateAcrossRuntimeAndNativeTrees()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Grid>
                        <Button Content="Save" />
                    </Grid>
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeRoot = Assert.IsAssignableFrom<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot);
        var runtimeGrid = Assert.IsAssignableFrom<Wcl.Runtime.WclGrid>(Assert.Single(runtimeRoot.VisualChildren));
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(runtimeGrid.VisualChildren));
        var nativeGrid = Assert.IsType<WclRenderPresenter>(Assert.Single(presenter.Children));
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(nativeGrid.Children));

        Assert.True(runtimeButton.IsEnabled);
        Assert.True(runtimeButton.IsEffectivelyEnabled);
        Assert.True(nativeButton.IsEffectivelyEnabled);

        runtimeRoot.IsEnabled = false;
        Assert.True(runtimeButton.IsEnabled);
        Assert.False(runtimeButton.IsEffectivelyEnabled);
        Assert.False(nativeGrid.IsEffectivelyEnabled);
        Assert.False(nativeButton.IsEffectivelyEnabled);

        runtimeRoot.IsEnabled = true;
        Assert.True(runtimeButton.IsEffectivelyEnabled);
        Assert.True(nativeGrid.IsEffectivelyEnabled);
        Assert.True(nativeButton.IsEffectivelyEnabled);

        runtimeGrid.IsEnabled = false;
        Assert.False(runtimeButton.IsEffectivelyEnabled);
        runtimeGrid.IsEnabled = true;
        runtimeButton.IsEnabled = false;
        Assert.False(runtimeButton.IsEffectivelyEnabled);
        runtimeButton.IsEnabled = true;
        Assert.True(runtimeButton.IsEffectivelyEnabled);
    }

    [Fact]
    public void IsHitTestVisibleIsAppliedAndUpdatedOnNativeControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Ignored" IsHitTestVisible="False" />
                    <TextBlock Text="Visible" IsHitTestVisible="True" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[1]);

        Assert.False(button.IsHitTestVisible);
        Assert.True(textBlock.IsHitTestVisible);

        button.IsHitTestVisible = true;
        Assert.True(button.IsHitTestVisible);
    }

    [Fact]
    public void IsHitTestVisibleStyleSetterRespectsLocalValuePrecedenceAndSynchronizesNativeControl()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="NonHitTestableButton" TargetType="Button">
                        <Setter Property="IsHitTestVisible" Value="False" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <Button Style="{StaticResource NonHitTestableButton}" IsHitTestVisible="True" />
                    <Button Style="{StaticResource NonHitTestableButton}" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeRoot = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot);
        var runtimeLocal = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(runtimeRoot.VisualChildren[0]);
        var runtimeStyled = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(runtimeRoot.VisualChildren[1]);
        var nativeLocal = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeStyled = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);

        Assert.True(runtimeLocal.IsHitTestVisible);
        Assert.False(runtimeStyled.IsHitTestVisible);
        Assert.True(nativeLocal.IsHitTestVisible);
        Assert.False(nativeStyled.IsHitTestVisible);

        runtimeLocal.ClearValue(Wcl.Runtime.FrameworkElement.IsHitTestVisibleProperty);
        Assert.False(runtimeLocal.IsHitTestVisible);
        Assert.False(nativeLocal.IsHitTestVisible);
    }

    [Fact]
    public void ClipToBoundsIsAppliedAndUpdatedOnNativeControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Clipped" ClipToBounds="True" />
                    <TextBlock Text="Default" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var textBlock = Assert.IsType<TextBlock>(presenter.Children[1]);

        Assert.True(button.ClipToBounds);
        Assert.False(textBlock.ClipToBounds);

        button.ClipToBounds = false;
        Assert.False(button.ClipToBounds);
    }

    [Fact]
    public void RenderTransformSupportsTranslateScaleAndRotate()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Move">
                        <Button.RenderTransform>
                            <TranslateTransform X="12.5" Y="-4" />
                        </Button.RenderTransform>
                    </Button>
                    <Button Content="Scale">
                        <Button.RenderTransform>
                            <ScaleTransform ScaleX="1.5" ScaleY="0.75" />
                        </Button.RenderTransform>
                    </Button>
                    <Button Content="Rotate">
                        <Button.RenderTransform>
                            <RotateTransform Angle="30" />
                        </Button.RenderTransform>
                    </Button>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var move = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var scale = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);
        var rotate = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[2]);

        var translateTransform = Assert.IsType<global::Avalonia.Media.TranslateTransform>(move.RenderTransform);
        Assert.Equal(12.5, translateTransform.X);
        Assert.Equal(-4, translateTransform.Y);
        var scaleTransform = Assert.IsType<global::Avalonia.Media.ScaleTransform>(scale.RenderTransform);
        Assert.Equal(1.5, scaleTransform.ScaleX);
        Assert.Equal(0.75, scaleTransform.ScaleY);
        var rotateTransform = Assert.IsType<global::Avalonia.Media.RotateTransform>(rotate.RenderTransform);
        Assert.Equal(30, rotateTransform.Angle);
    }

    [Fact]
    public void RenderTransformSupportsGroupsAndNormalizedOrigin()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Grouped" RenderTransformOrigin="0.25,0.75">
                    <Button.RenderTransform>
                        <TransformGroup>
                            <ScaleTransform ScaleX="2" ScaleY="0.5" />
                            <RotateTransform Angle="45" />
                            <TranslateTransform X="8" Y="-3" />
                        </TransformGroup>
                    </Button.RenderTransform>
                </Button>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var button = Assert.IsType<Wcl.Controls.WclButton>(window.Content);
        var group = Assert.IsType<global::Avalonia.Media.TransformGroup>(button.RenderTransform);
        Assert.Collection(group.Children,
            transform => Assert.IsType<global::Avalonia.Media.ScaleTransform>(transform),
            transform => Assert.IsType<global::Avalonia.Media.RotateTransform>(transform),
            transform => Assert.IsType<global::Avalonia.Media.TranslateTransform>(transform));
        Assert.Equal(0.25, button.RenderTransformOrigin.Point.X);
        Assert.Equal(0.75, button.RenderTransformOrigin.Point.Y);
    }

    [Fact]
    public void RuntimeRenderTransformChangesSynchronizeToNativeControl()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Transform" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));

        runtimeButton.RenderTransform = new Wcl.Runtime.WclTranslateTransform(17, -9);
        var translated = Assert.IsType<global::Avalonia.Media.TranslateTransform>(nativeButton.RenderTransform);
        Assert.Equal(17, translated.X);
        Assert.Equal(-9, translated.Y);

        runtimeButton.RenderTransformOrigin = new Wcl.Runtime.WclPoint(0.1, 0.9);
        Assert.Equal(0.1, nativeButton.RenderTransformOrigin.Point.X);
        Assert.Equal(0.9, nativeButton.RenderTransformOrigin.Point.Y);

        runtimeButton.RenderTransform = null;
        Assert.Null(nativeButton.RenderTransform);
    }

    [Fact]
    public void RuntimeTransformMutationRejectsWorkerThreadBeforeNativeSynchronization()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Transform" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var stateNotifications = 0;
        runtimeButton.StateChanged += (_, _) => stateNotifications++;

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var initialNotifications = stateNotifications;
            Exception? transformError = null;
            Exception? originError = null;
            var worker = new Thread(() =>
            {
                try { runtimeButton.RenderTransform = new Wcl.Runtime.WclTranslateTransform(41, 23); }
                catch (Exception exception) { transformError = exception; }
                try { runtimeButton.RenderTransformOrigin = new Wcl.Runtime.WclPoint(0.1, 0.9); }
                catch (Exception exception) { originError = exception; }
            });

            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The transform mutation worker did not finish.");

            Assert.IsType<InvalidOperationException>(transformError);
            Assert.Contains("owning thread", transformError!.Message, StringComparison.Ordinal);
            Assert.IsType<InvalidOperationException>(originError);
            Assert.Contains("owning thread", originError!.Message, StringComparison.Ordinal);
            Assert.Null(runtimeButton.RenderTransform);
            Assert.Equal(new Wcl.Runtime.WclPoint(0.5, 0.5), runtimeButton.RenderTransformOrigin);
            Assert.Equal(initialNotifications, stateNotifications);
            Assert.Null(nativeButton.RenderTransform);
            Assert.Equal(0.5, nativeButton.RenderTransformOrigin.Point.X);
            Assert.Equal(0.5, nativeButton.RenderTransformOrigin.Point.Y);

            Dispatcher.UIThread.RunJobs();
            Assert.Null(nativeButton.RenderTransform);
            Assert.Equal(initialNotifications, stateNotifications);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void ItemControlsExposeFocusableAndAutomationMetadataOnNativeControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox Focusable="True" TabIndex="1"
                              AutomationProperties.Name="Choose category" />
                    <ListView Focusable="True" TabIndex="2"
                              AutomationProperties.Name="Results list" />
                    <ItemsControl Focusable="True" TabIndex="3"
                                  AutomationProperties.Name="Read-only results" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var comboBox = Assert.IsType<Wcl.Controls.WclComboBox>(presenter.Children[0]);
        var listView = Assert.IsType<Wcl.Controls.WclListView>(presenter.Children[1]);
        var itemsControl = Assert.IsType<Wcl.Controls.WclItemsControl>(presenter.Children[2]);

        Assert.True(comboBox.Focusable);
        Assert.Equal(1, comboBox.TabIndex);
        Assert.Equal("Choose category", AutomationProperties.GetName(comboBox));
        Assert.True(listView.Focusable);
        Assert.Equal(2, listView.TabIndex);
        Assert.Equal("Results list", AutomationProperties.GetName(listView));
        Assert.True(itemsControl.Focusable);
        Assert.Equal(3, itemsControl.TabIndex);
        Assert.Equal("Read-only results", AutomationProperties.GetName(itemsControl));
    }

    [Fact]
    public void ComboBoxAndListViewParticipateInNativeTabOrder()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox Focusable="True" TabIndex="2" />
                    <ListView Focusable="True" TabIndex="0" />
                    <TextBox Focusable="True" TabIndex="1" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var comboBox = Assert.IsType<Wcl.Controls.WclComboBox>(presenter.Children[0]);
        var listView = Assert.IsType<Wcl.Controls.WclListView>(presenter.Children[1]);
        var textBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[2]);
        var runtimeComboBox = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeListView = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[2]);

        Assert.False(runtimeComboBox.IsFocused);
        Assert.False(runtimeListView.IsFocused);
        Assert.False(runtimeTextBox.IsFocused);
        Assert.False(presenter.RuntimeRoot.IsFocused);

        window.Show();
        try
        {
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(listView.IsFocused);
            Assert.True(runtimeListView.IsFocused);
            Assert.False(presenter.RuntimeRoot.IsFocused);
            Assert.False(runtimeComboBox.IsFocused);
            Assert.False(runtimeTextBox.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(textBox.IsFocused);
            Assert.True(runtimeTextBox.IsFocused);
            Assert.False(runtimeListView.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(comboBox.IsFocused);
            Assert.True(runtimeComboBox.IsFocused);
            Assert.False(runtimeTextBox.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Assert.True(textBox.IsFocused);
            Assert.True(runtimeTextBox.IsFocused);
            Assert.False(runtimeComboBox.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeFocusManagerDrivesNativeFocusAndClearsPlatformFocus()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="First" TabIndex="0" />
                    <TextBox Text="Second" TabIndex="1" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeTextBox = Assert.IsType<Wcl.Controls.WclTextBox>(presenter.Children[1]);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeTextBox = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(runtimeButton));
            Assert.Same(runtimeButton, focusManager.FocusedElement);
            Assert.True(runtimeButton.IsFocused);
            Assert.True(nativeButton.IsFocused);
            Assert.Same(nativeButton, window.FocusManager.GetFocusedElement());
            Assert.False(runtimeTextBox.IsFocused);

            Assert.True(focusManager.MoveFocus(Wcl.Runtime.WclFocusNavigationDirection.Next));
            Assert.Same(runtimeTextBox, focusManager.FocusedElement);
            Assert.False(runtimeButton.IsFocused);
            Assert.True(runtimeTextBox.IsFocused);
            Assert.True(nativeTextBox.IsFocused);
            Assert.Same(nativeTextBox, window.FocusManager.GetFocusedElement());

            focusManager.ClearFocus();
            Assert.Null(focusManager.FocusedElement);
            Assert.False(runtimeButton.IsFocused);
            Assert.False(runtimeTextBox.IsFocused);
            Assert.False(nativeButton.IsFocused);
            Assert.False(nativeTextBox.IsFocused);
        }
        finally
        {
            window.Close();
        }

        Assert.Null(presenter.RuntimeFocusManager);
    }

    [Fact]
    public void RuntimeControlsFollowNativeTabAndReverseTabOrderInShownWindow()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Second" TabIndex="2" />
                    <Button Content="First" TabIndex="0" />
                    <Button Content="Third" TabIndex="1" />
                    <Button Content="Disabled" TabIndex="-1" IsEnabled="False" />
                    <Button Content="Not focusable" TabIndex="-2" Focusable="False" />
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var second = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var first = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);
        var third = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[2]);
        var runtimeSecond = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);
        var runtimeFirst = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[1]);
        var runtimeThird = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[2]);

        Assert.False(presenter.RuntimeRoot.IsFocused);
        Assert.False(runtimeFirst.IsFocused);
        Assert.False(runtimeSecond.IsFocused);
        Assert.False(runtimeThird.IsFocused);

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            // Deliberately invert the native order after attach. Runtime navigation
            // must still follow the Runtime TabIndex snapshot rather than Avalonia's.
            first.TabIndex = 9;
            third.TabIndex = 8;
            second.TabIndex = 7;
            focusManager.ClearFocus();

            window.KeyPress(Key.Tab, RawInputModifiers.Control, PhysicalKey.Tab, null);
            Assert.True(second.IsFocused);
            Assert.Same(runtimeSecond, focusManager.FocusedElement);
            Assert.Same(second, window.FocusManager.GetFocusedElement());

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(first.IsFocused);
            Assert.Same(runtimeFirst, focusManager.FocusedElement);
            Assert.True(runtimeFirst.IsFocused);
            Assert.False(presenter.RuntimeRoot.IsFocused);
            Assert.False(runtimeSecond.IsFocused);
            Assert.False(runtimeThird.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(third.IsFocused);
            Assert.Same(runtimeThird, focusManager.FocusedElement);
            Assert.True(runtimeThird.IsFocused);
            Assert.False(runtimeFirst.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Assert.True(second.IsFocused);
            Assert.True(runtimeSecond.IsFocused);
            Assert.False(runtimeThird.IsFocused);

            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Assert.True(third.IsFocused);
            Assert.True(runtimeThird.IsFocused);
            Assert.False(runtimeSecond.IsFocused);
        }
        finally
        {
            window.Close();
        }

        Assert.False(runtimeFirst.IsFocused);
        Assert.False(runtimeSecond.IsFocused);
        Assert.False(runtimeThird.IsFocused);
    }

    [Fact]
    public void RuntimeAutomationPropertiesSupportLiveAndOneTimeBindingsOnNativeControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel AutomationProperties.Name="{Binding GroupName}">
                    <Button Content="Save"
                            AutomationProperties.Name="{Binding ButtonName}"
                            AutomationProperties.HelpText="{Binding ButtonHelpText}"
                            AutomationProperties.AutomationId="{Binding ButtonId, Mode=OneTime}" />
                </StackPanel>
            </Window>
            """;
        var model = new AutomationMetadataModel
        {
            GroupName = "Initial group",
            ButtonName = "Initial button",
            ButtonHelpText = "Initial help",
            ButtonId = "save-action"
        };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);

        Assert.Equal("Initial group", AutomationProperties.GetName(presenter));
        Assert.Equal("Initial button", AutomationProperties.GetName(button));
        Assert.Equal("Initial help", AutomationProperties.GetHelpText(button));
        Assert.Equal("save-action", AutomationProperties.GetAutomationId(button));

        model.GroupName = "Updated group";
        model.ButtonName = "Updated button";
        model.ButtonHelpText = "Updated help";
        model.ButtonId = "updated-action";

        Assert.Equal("Updated group", AutomationProperties.GetName(presenter));
        Assert.Equal("Updated button", AutomationProperties.GetName(button));
        Assert.Equal("Updated help", AutomationProperties.GetHelpText(button));
        Assert.Equal("save-action", AutomationProperties.GetAutomationId(button));
    }

    [Fact]
    public void RuntimeFocusableAndTabIndexSupportOneWayAndOneTimeBindingsOnRootAndControls()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel Focusable="{Binding RootFocusable}"
                            TabIndex="{Binding RootTabIndex, Mode=OneTime}">
                    <Button Content="Save"
                            Focusable="{Binding ButtonFocusable}"
                            TabIndex="{Binding ButtonTabIndex}" />
                </StackPanel>
            </Window>
            """;
        var model = new FocusMetadataModel
        {
            RootFocusable = false,
            RootTabIndex = 5,
            ButtonFocusable = true,
            ButtonTabIndex = 2
        };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);

        Assert.False(presenter.Focusable);
        Assert.Equal(5, presenter.TabIndex);
        Assert.True(button.Focusable);
        Assert.Equal(2, button.TabIndex);

        model.RootFocusable = true;
        model.RootTabIndex = 8;
        model.ButtonFocusable = false;
        model.ButtonTabIndex = 4;

        Assert.True(presenter.Focusable);
        Assert.Equal(5, presenter.TabIndex);
        Assert.False(button.Focusable);
        Assert.Equal(4, button.TabIndex);
    }

    [Fact]
    public void RuntimeStyleSetsFocusAndAutomationMetadataWithLocalValuePrecedence()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Window.Resources>
                    <Style x:Key="AccessibleButton" TargetType="Button">
                        <Setter Property="Focusable" Value="True" />
                        <Setter Property="TabIndex" Value="7" />
                        <Setter Property="AutomationProperties.Name" Value="Styled action" />
                        <Setter Property="AutomationProperties.HelpText" Value="Styled help" />
                        <Setter Property="AutomationProperties.AutomationId" Value="styled-action" />
                    </Style>
                </Window.Resources>
                <StackPanel>
                    <Button Style="{StaticResource AccessibleButton}"
                            TabIndex="2" AutomationProperties.Name="Local action" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsType<Wcl.Controls.WclButton>(Assert.Single(presenter.Children));
        var runtime = Assert.IsAssignableFrom<Wcl.Runtime.FrameworkElement>(presenter.RuntimeRoot.VisualChildren[0]);

        Assert.True(runtime.Focusable);
        Assert.Equal(2, runtime.TabIndex);
        Assert.Equal("Local action", runtime.AutomationName);
        Assert.Equal("Styled help", runtime.AutomationHelpText);
        Assert.Equal("styled-action", runtime.AutomationId);
        Assert.True(button.Focusable);
        Assert.Equal(2, button.TabIndex);
        Assert.Equal("Local action", AutomationProperties.GetName(button));
        Assert.Equal("Styled help", AutomationProperties.GetHelpText(button));
        Assert.Equal("styled-action", AutomationProperties.GetAutomationId(button));

        runtime.ClearValue(Wcl.Runtime.FrameworkElement.TabIndexProperty);
        runtime.ClearValue(Wcl.Runtime.FrameworkElement.AutomationNameProperty);
        Assert.Equal(7, runtime.TabIndex);
        Assert.Equal("Styled action", runtime.AutomationName);
        Assert.Equal(7, button.TabIndex);
        Assert.Equal("Styled action", AutomationProperties.GetName(button));
    }

    [Fact]
    public void DirectBuilderAppliesFocusableAndAutomationMetadata()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Content="Continue" Focusable="True" TabIndex="4"
                        AutomationProperties.Name="Continue action"
                        AutomationProperties.AutomationId="continue" />
            </Window>
            """;

        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var button = Assert.IsType<Wcl.Controls.WclButton>(window.Content);

        Assert.True(button.Focusable);
        Assert.Equal(4, button.TabIndex);
        Assert.Equal("Continue action", AutomationProperties.GetName(button));
        Assert.Equal("continue", AutomationProperties.GetAutomationId(button));
    }

    private sealed class AccessKeyLocalizationModel : System.ComponentModel.INotifyPropertyChanged
    {
        private string _localizedAccessKey = string.Empty;

        public string LocalizedAccessKey
        {
            get => _localizedAccessKey;
            set
            {
                if (_localizedAccessKey == value) return;
                _localizedAccessKey = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(LocalizedAccessKey)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class AccessKeyScopeOwnerModel : System.ComponentModel.INotifyPropertyChanged
    {
        private Wcl.Runtime.FrameworkElement? _scopeOwner;

        public Wcl.Runtime.FrameworkElement? ScopeOwner
        {
            get => _scopeOwner;
            set
            {
                if (ReferenceEquals(_scopeOwner, value)) return;
                _scopeOwner = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ScopeOwner)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class SpatialOccluderModel : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _isOccluder;
        public bool IsOccluder
        {
            get => _isOccluder;
            set
            {
                if (_isOccluder == value) return;
                _isOccluder = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsOccluder)));
            }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class FocusMetadataModel : System.ComponentModel.INotifyPropertyChanged
    {
        private bool _rootFocusable;
        private int _rootTabIndex;
        private bool _buttonFocusable;
        private int _buttonTabIndex;
        private bool _scopeIsFocusScope;

        public bool ScopeIsFocusScope { get => _scopeIsFocusScope; set => Set(ref _scopeIsFocusScope, value); }
        public bool RootFocusable { get => _rootFocusable; set => Set(ref _rootFocusable, value); }
        public int RootTabIndex { get => _rootTabIndex; set => Set(ref _rootTabIndex, value); }
        public bool ButtonFocusable { get => _buttonFocusable; set => Set(ref _buttonFocusable, value); }
        public int ButtonTabIndex { get => _buttonTabIndex; set => Set(ref _buttonTabIndex, value); }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
        }
    }

    private sealed class AutomationMetadataModel : System.ComponentModel.INotifyPropertyChanged
    {
        private string _groupName = string.Empty;
        private string _buttonName = string.Empty;
        private string _buttonHelpText = string.Empty;
        private string _buttonId = string.Empty;

        public string GroupName { get => _groupName; set => Set(ref _groupName, value); }
        public string ButtonName { get => _buttonName; set => Set(ref _buttonName, value); }
        public string ButtonHelpText { get => _buttonHelpText; set => Set(ref _buttonHelpText, value); }
        public string ButtonId { get => _buttonId; set => Set(ref _buttonId, value); }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        private void Set(ref string field, string value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(propertyName));
        }
    }

    [Fact]
    public void WclButtonAndCheckBoxShowVisibleFocusIndicators()
    {
        Wcl.Theme.WclTheme.Apply(Application.Current!, Wcl.Theme.WclThemeVariant.Light);

        var button = new Wcl.Controls.WclButton { Content = "Focusable", Focusable = true };
        var checkBox = new Wcl.Controls.WclCheckBox { Content = "Toggle", Focusable = true };
        var panel = new StackPanel { Children = { button, checkBox } };
        var window = new Window { Width = 320, Height = 180, Content = panel };
        window.Show();
        button.ApplyTemplate();
        checkBox.ApplyTemplate();

        Assert.True(button.Focus(NavigationMethod.Tab));
        Assert.True(button.IsFocused);
        var buttonSurface = Assert.Single(button.GetVisualDescendants().OfType<Border>());
        Assert.Equal(new Thickness(2), buttonSurface.BorderThickness);

        Assert.True(checkBox.Focus(NavigationMethod.Tab));
        Assert.True(checkBox.IsFocused);
        var indicator = Assert.Single(checkBox.GetVisualDescendants().OfType<Border>(), border => border.Name == "PART_Indicator");
        Assert.Equal(new Thickness(2), indicator.BorderThickness);

        window.Close();
    }

    [Fact]
    public void FocusableAndTabIndexRejectMalformedLiteralValues()
    {
        const string invalidFocusable = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button Focusable="sometimes" />
            </Window>
            """;
        const string invalidTabIndex = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Button TabIndex="first" />
            </Window>
            """;

        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidFocusable)));
        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidTabIndex)));
    }


    [Fact]
    public void RuntimeInputEventsBridgeKeyboardTextFocusAndTextChangedWithBubbling()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel x:Name="Root" KeyDown="ParentKeyDown" KeyUp="ParentKeyUp"
                            TextInput="ParentTextInput" GotFocus="ParentGotFocus">
                    <Button x:Name="InputButton" Content="Input" Focusable="True"
                            KeyDown="ChildKeyDown" KeyUp="ChildKeyUp" TextInput="ChildTextInput"
                            GotFocus="ChildGotFocus" LostFocus="ChildLostFocus" />
                    <TextBox x:Name="Editor" Text="before" TextChanged="EditorTextChanged"
                             GotFocus="EditorGotFocus" />
                </StackPanel>
            </Window>
            """;
        var resolver = new RoutedInputRecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var root = Assert.IsAssignableFrom<Wcl.Runtime.WclStackPanel>(presenter.RuntimeRoot);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(root.VisualChildren[0]);
        var editor = Assert.IsAssignableFrom<Wcl.Runtime.WclTextBox>(root.VisualChildren[1]);

        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(button));
            Assert.Contains(resolver.Events, item => item.HandlerName == "ChildGotFocus");
            Assert.Contains(resolver.Events, item => item.HandlerName == "ParentGotFocus");

            resolver.Events.Clear();
            window.KeyPress(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
            window.KeyRelease(Key.A, RawInputModifiers.Control, PhysicalKey.A, "a");
            window.KeyTextInput("λ");

            var keyDown = Assert.Single(resolver.Events, item => item.HandlerName == "ChildKeyDown");
            var keyDownArgs = Assert.IsType<Wcl.Runtime.WclKeyEventArgs>(keyDown.Args);
            Assert.Equal("A", keyDownArgs.Key);
            Assert.Equal(Wcl.Runtime.WclKeyModifiers.Control, keyDownArgs.Modifiers);
            Assert.Equal(button, keyDownArgs.OriginalSource);
            Assert.Contains(resolver.Events, item => item.HandlerName == "ParentKeyDown" && item.Args.OriginalSource == button);

            var keyUp = Assert.Single(resolver.Events, item => item.HandlerName == "ChildKeyUp");
            var keyUpArgs = Assert.IsType<Wcl.Runtime.WclKeyEventArgs>(keyUp.Args);
            Assert.Equal("A", keyUpArgs.Key);
            Assert.Contains(resolver.Events, item => item.HandlerName == "ParentKeyUp");

            var childText = Assert.Single(resolver.Events, item => item.HandlerName == "ChildTextInput");
            Assert.Equal("λ", Assert.IsType<Wcl.Runtime.WclTextInputEventArgs>(childText.Args).Text);
            Assert.Contains(resolver.Events, item => item.HandlerName == "ParentTextInput");

            resolver.Events.Clear();
            editor.Text = "after";
            var changed = Assert.Single(resolver.Events, item => item.HandlerName == "EditorTextChanged");
            var changedArgs = Assert.IsType<Wcl.Runtime.WclTextChangedEventArgs>(changed.Args);
            Assert.Equal("before", changedArgs.OldText);
            Assert.Equal("after", changedArgs.NewText);

            resolver.Events.Clear();
            editor.Text = "updated";
            Assert.Contains(resolver.Events, item => item.HandlerName == "EditorTextChanged");
            Assert.True(focusManager.TryFocus(editor));
            Assert.Contains(resolver.Events, item => item.HandlerName == "ChildLostFocus");
            Assert.Contains(resolver.Events, item => item.HandlerName == "EditorGotFocus");
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void NativeKeyTipTextInputCyclesDuplicateButtonsAcrossAltRelease()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Open_file" AccessKeyManager.AccessKey="o" />
                    <Button Content="Open second" AccessKeyManager.AccessKey="o" />
                    <CheckBox Content="Save_file" AccessKeyManager.AccessKey="s" />
                </StackPanel>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var first = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[0]);
        var second = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(presenter.RuntimeRoot.VisualChildren[1]);
        var nativeFirst = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[0]);
        var nativeSecond = Assert.IsType<Wcl.Controls.WclButton>(presenter.Children[1]);
        var nativeCheckBox = Assert.IsType<Wcl.Controls.WclCheckBox>(presenter.Children[2]);
        var activations = new List<string>();
        Wcl.Runtime.WclAccessKeyManager.SetExitDisplayModeOnAccessKeyInvoked(first, false);
        Wcl.Runtime.WclAccessKeyManager.SetExitDisplayModeOnAccessKeyInvoked(second, false);
        first.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("first"));
        second.AddHandler(Wcl.Runtime.WclButton.ClickEvent, (_, _) => activations.Add("second"));

        window.Show();
        try
        {
            var firstAccessText = Assert.Single(nativeFirst.GetVisualDescendants().OfType<AccessText>());
            var secondAccessText = Assert.Single(nativeSecond.GetVisualDescendants().OfType<AccessText>());
            var checkBoxAccessText = Assert.Single(nativeCheckBox.GetVisualDescendants().OfType<AccessText>());
            Assert.Equal("_Open__file", firstAccessText.Text);
            Assert.Equal("_Open second", secondAccessText.Text);
            Assert.Equal("_Save__file", checkBoxAccessText.Text);

            var altDown = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            };
            window.RaiseEvent(altDown);
            Assert.True(firstAccessText.ShowAccessKey);
            Assert.True(secondAccessText.ShowAccessKey);
            Assert.True(checkBoxAccessText.ShowAccessKey);

            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.False(firstAccessText.ShowAccessKey);
            Assert.False(secondAccessText.ShowAccessKey);
            Assert.False(checkBoxAccessText.ShowAccessKey);
            Assert.Equal(2, presenter.GetVisualDescendants().OfType<Border>()
                .Count(border => border.Child is TextBlock text && text.Text == "O"));

            window.KeyTextInput("o");
            window.KeyTextInput("o");
            Assert.Equal(new[] { "first", "second" }, activations);

            // Runtime metadata can change after the native text presenter exists.
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Wcl.Runtime.WclAccessKeyManager.SetAccessKey(first, "f");
            Assert.Equal("Open___file", firstAccessText.Text);
            Assert.True(firstAccessText.ShowAccessKey);
            window.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyUpEvent,
                Key = Key.LeftAlt,
                KeyModifiers = KeyModifiers.None
            });
            Assert.False(firstAccessText.ShowAccessKey);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeInputHandledStateStopsBubblingAndMarksNativeKeyEventHandled()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel KeyDown="ParentKeyDown">
                    <Button Content="Consume Escape" Focusable="True" KeyDown="HandleEscape" />
                </StackPanel>
            </Window>
            """;
        var resolver = new RoutedInputRecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var button = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        window.Show();
        try
        {
            var focusManager = Assert.IsType<Wcl.Runtime.WclFocusManager>(presenter.RuntimeFocusManager);
            Assert.True(focusManager.TryFocus(button));
            resolver.Events.Clear();

            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Escape,
                KeyModifiers = KeyModifiers.None
            };
            window.RaiseEvent(args);

            Assert.True(args.Handled);
            Assert.Single(resolver.Events);
            Assert.Equal("HandleEscape", resolver.Events[0].HandlerName);
            Assert.True(resolver.Events[0].Args.Handled);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void RuntimeInputEventsBridgePointerPositionButtonsWheelAndDirectEnterExit()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="320" Height="180">
                <Grid>
                    <Button Content="Pointer" Width="200" Height="80"
                            PointerPressed="Pressed" PointerReleased="Released" PointerMoved="Moved"
                            PointerEntered="Entered" PointerExited="Exited" PointerWheelChanged="Wheel" />
                </Grid>
            </Window>
            """;
        var resolver = new RoutedInputRecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.MouseMove(new Point(30, 30));
            window.MouseDown(new Point(30, 30), MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(new Point(44, 38), RawInputModifiers.Shift);
            window.MouseUp(new Point(44, 38), MouseButton.Left, RawInputModifiers.Shift);
            window.MouseWheel(new Point(44, 38), new Vector(0, 1), RawInputModifiers.Control);
            window.MouseMove(new Point(300, 160));

            var entered = Assert.Single(resolver.Events, item => item.HandlerName == "Entered");
            Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(entered.Args);

            var pressed = Assert.Single(resolver.Events, item => item.HandlerName == "Pressed");
            var pressedArgs = Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(pressed.Args);
            Assert.Equal(Wcl.Runtime.WclPointerButton.Left, pressedArgs.Button);
            Assert.True(pressedArgs.IsPrimary);
            Assert.Equal(new Wcl.Runtime.WclPoint(30, 30), pressedArgs.Position);

            var moved = resolver.Events.Where(item => item.HandlerName == "Moved").ToArray();
            Assert.Equal(2, moved.Length);
            Assert.Equal(Wcl.Runtime.WclKeyModifiers.None,
                Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(moved[0].Args).Modifiers);
            Assert.Equal(Wcl.Runtime.WclKeyModifiers.Shift,
                Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(moved[1].Args).Modifiers);

            var released = Assert.Single(resolver.Events, item => item.HandlerName == "Released");
            Assert.Equal(Wcl.Runtime.WclPointerButton.Left,
                Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(released.Args).Button);
            var wheel = Assert.Single(resolver.Events, item => item.HandlerName == "Wheel");
            var wheelArgs = Assert.IsType<Wcl.Runtime.WclPointerEventArgs>(wheel.Args);
            Assert.Equal(Wcl.Runtime.WclKeyModifiers.Control, wheelArgs.Modifiers);
            Assert.NotEqual(default, wheelArgs.WheelDelta);
            Assert.Single(resolver.Events, item => item.HandlerName == "Exited");
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void UntrustedRuntimeDocumentDoesNotResolveOrWireInputHandlers()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <Grid>
                    <Button Content="Input" KeyDown="HandleKey" PointerPressed="HandlePointer" />
                </Grid>
            </Window>
            """;
        var resolver = new RoutedInputRecordingResolver();
        var window = new WclRenderBuilder(resolver, allowDocumentEvents: false)
            .BuildUntrustedRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeButton = Assert.IsAssignableFrom<Wcl.Runtime.WclButton>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        runtimeButton.RaiseEvent(new Wcl.Runtime.WclKeyEventArgs(
            Wcl.Runtime.UIElement.KeyDownEvent, "A", Wcl.Runtime.WclKeyModifiers.None));
        Assert.Empty(resolver.Events);
    }

    private sealed class RoutedInputRecordingResolver : IWclEventHandlerResolver
    {
        public List<(string EventName, string HandlerName, Wcl.Runtime.WclRoutedEventArgs Args)> Events { get; } = [];

        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source) =>
            (_, _) => { };

        public EventHandler<Wcl.Runtime.WclRoutedEventArgs> ResolveRoutedInputEvent(
            string eventName, string handlerName, WclElement source) =>
            (_, args) =>
            {
                Events.Add((eventName, handlerName, args));
                if (handlerName == "HandleEscape" && args is Wcl.Runtime.WclKeyEventArgs { Key: "Escape" })
                    args.Handled = true;
            };
    }

}
