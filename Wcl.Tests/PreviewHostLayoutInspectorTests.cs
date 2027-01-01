using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Wcl.PreviewHost;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class PreviewHostLayoutInspectorTests
{
    public PreviewHostLayoutInspectorTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void F12InspectorOutlinesControlsAndReportsCheckBoxLayoutGeometry()
    {
        var checkBox = new CheckBox
        {
            Name = "InspectMe",
            Content = "Notifications enabled",
            Margin = new Thickness(8, 2, 8, 2),
            Padding = new Thickness(8, 4)
        };
        var panel = new StackPanel { Children = { checkBox } };
        var window = new Window { Width = 360, Height = 180, Content = panel };
        var inspector = PreviewLayoutInspector.Attach(window);

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.False(inspector.IsEnabled);
            Assert.Equal(0, inspector.OutlineCount);

            inspector.SetEnabled(true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(inspector.IsEnabled);
            Assert.True(inspector.OutlineCount >= 3);

            var description = inspector.DescribeForTesting(checkBox);
            Assert.Contains("Avalonia.Controls.CheckBox", description);
            Assert.Contains("Name: InspectMe", description);
            Assert.Contains("Margin: 8,2,8,2", description);
            Assert.Contains("Padding: 8,4,8,4", description);
            Assert.Contains("DesiredSize:", description);
            Assert.Contains("Parent: StackPanel", description);

            inspector.SetEnabled(false);
            Assert.False(inspector.IsEnabled);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void F12TogglesInspectorWithoutConsumingOtherKeys()
    {
        var window = new Window { Width = 200, Height = 100, Content = new Border() };
        var inspector = PreviewLayoutInspector.Attach(window);
        try
        {
            window.Show();
            window.UpdateLayout();
            var otherKey = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.A };
            window.RaiseEvent(otherKey);
            Assert.False(otherKey.Handled);
            Assert.False(inspector.IsEnabled);

            var toggle = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F12 };
            window.RaiseEvent(toggle);
            Assert.True(toggle.Handled);
            Assert.True(inspector.IsEnabled);

            var toggleOff = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F12 };
            window.RaiseEvent(toggleOff);
            Assert.True(toggleOff.Handled);
            Assert.False(inspector.IsEnabled);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
