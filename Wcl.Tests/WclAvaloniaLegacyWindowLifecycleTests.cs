using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Wcl.Avalonia;
using Wcl.IR;
using Wcl.Parser;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclAvaloniaLegacyWindowLifecycleTests
{
    public WclAvaloniaLegacyWindowLifecycleTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void ClosingLegacyWindowDetachesResolvedNativeEventHandlers()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Run" Click="OnRun" />
                    <CheckBox Content="Toggle" Checked="OnChecked" Unchecked="OnUnchecked" />
                    <ListView SelectionChanged="OnListSelection">
                        <ListViewItem Content="A" />
                        <ListViewItem Content="B" />
                    </ListView>
                    <ComboBox SelectionChanged="OnComboSelection">
                        <ComboBoxItem Content="A" />
                        <ComboBoxItem Content="B" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;
        var resolver = new RecordingResolver();
        var window = new WclAvaloniaBuilder(resolver).BuildWindow(WclXamlParser.Parse(xaml));
        var panel = Assert.IsType<StackPanel>(window.Content);
        var button = Assert.IsAssignableFrom<Button>(panel.Children[0]);
        var checkBox = Assert.IsAssignableFrom<CheckBox>(panel.Children[1]);
        var listView = Assert.IsAssignableFrom<ListBox>(panel.Children[2]);
        var comboBox = Assert.IsAssignableFrom<ComboBox>(panel.Children[3]);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checkBox.IsChecked = true;
            checkBox.IsChecked = false;
            listView.SelectedIndex = 0;
            comboBox.SelectedIndex = 1;
            Assert.Equal((1, 1, 1, 1, 1),
                (resolver.Clicked, resolver.Checked, resolver.Unchecked, resolver.ListSelectionChanged, resolver.ComboSelectionChanged));

            window.Close();
            Dispatcher.UIThread.RunJobs();

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            checkBox.IsChecked = true;
            listView.SelectedIndex = 1;
            comboBox.SelectedIndex = 0;
            Assert.Equal((1, 1, 1, 1, 1),
                (resolver.Clicked, resolver.Checked, resolver.Unchecked, resolver.ListSelectionChanged, resolver.ComboSelectionChanged));
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void FailedLegacyBuildDisposesHandlersAlreadyAttachedToEarlierChildren()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="Run" Click="OnRun" />
                    <TextBlock Unsupported="value" />
                </StackPanel>
            </Window>
            """;
        var resolver = new RecordingResolver();

        var exception = Assert.Throws<WclException>(() =>
            new WclAvaloniaBuilder(resolver).BuildWindow(WclXamlParser.Parse(xaml)));

        Assert.Contains("Unsupported", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, resolver.ResolveCount);
    }

    private sealed class RecordingResolver : IWclEventHandlerResolver
    {
        public int Clicked { get; private set; }
        public int Checked { get; private set; }
        public int Unchecked { get; private set; }
        public int ListSelectionChanged { get; private set; }
        public int ComboSelectionChanged { get; private set; }
        public int ResolveCount { get; private set; }

        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source)
        {
            ResolveCount++;
            return (_, _) => Clicked++;
        }

        public EventHandler<RoutedEventArgs> ResolveChecked(string handlerName, WclElement source) =>
            (_, _) => Checked++;

        public EventHandler<RoutedEventArgs> ResolveUnchecked(string handlerName, WclElement source) =>
            (_, _) => Unchecked++;

        public EventHandler<RoutedEventArgs> ResolveSelectionChanged(string handlerName, WclElement source) =>
            (_, _) =>
            {
                if (handlerName == "OnListSelection") ListSelectionChanged++;
                else if (handlerName == "OnComboSelection") ComboSelectionChanged++;
            };
    }
}
