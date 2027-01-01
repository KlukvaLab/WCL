using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Wcl.Render;
using Wcl.IR;
using Wcl.Parser;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclComboBoxTests
{
    public WclComboBoxTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void RuntimeComboBoxSupportsObservableItemsSourceDisplayMemberPathAndOriginalSelection()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new DynamicComboBoxModel();
        model.Entries.Add(new ComboBoxPerson("Ada"));
        model.Entries.Add(new ComboBoxPerson("Grace"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.Equal(2, runtime.Items.Count);
        Assert.Equal("Grace", runtime.Items[1].Content);
        Assert.Same(model.Entries[1], native.Items[1]);
        runtime.SelectedIndex = 1;
        Assert.Same(model.Entries[1], runtime.SelectedSourceItem);
        Assert.Equal(1, native.SelectedIndex);

        native.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Same(model.Entries[0], runtime.SelectedSourceItem);

        var selectedSourceItem = runtime.SelectedSourceItem;
        model.Entries.Insert(0, new ComboBoxPerson("Inserted"));
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Same(selectedSourceItem, runtime.SelectedSourceItem);
        Assert.Equal(1, native.SelectedIndex);

        model.Entries.Move(1, 0);
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Same(selectedSourceItem, runtime.SelectedSourceItem);
        Assert.Equal(0, native.SelectedIndex);

        model.Entries.RemoveAt(0);
        Assert.Equal(-1, runtime.SelectedIndex);
        Assert.Equal(-1, native.SelectedIndex);

        model.Entries.Add(new ComboBoxPerson("Linus"));
        Assert.Equal(3, runtime.Items.Count);
        Assert.Equal("Linus", runtime.Items[2].Content);
        Assert.Equal(3, native.Items.Count);
    }

    [Fact]
    public void ComboBoxSetItemsClearsOutOfRangeSelectionWithOriginalOldItem()
    {
        var comboBox = new WclComboBox
        {
            ItemsSource = new ObservableCollection<string> { "Alpha", "Beta" }
        };
        comboBox.SelectedIndex = 1;
        var changes = new List<WclSelectionChangedEventArgs>();
        comboBox.AddHandler(WclComboBox.SelectionChangedEvent,
            (_, args) => changes.Add(Assert.IsType<WclSelectionChangedEventArgs>(args)));

        comboBox.SetItems(new[] { new WclComboBoxItemData("Only") });

        Assert.Equal(-1, comboBox.SelectedIndex);
        var change = Assert.Single(changes);
        Assert.Equal(1, change.OldSelectedIndex);
        Assert.Equal(-1, change.NewSelectedIndex);
        Assert.Equal("Beta", change.OldSelectedItem!.Content);
        Assert.Null(change.NewSelectedItem);
    }

    [Fact]
    public void RuntimeComboBoxAndListViewKeepSelectedIndexUntilItemsSourceBindingArrives()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" />
                    <ListView SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" />
                </StackPanel>
            </Window>
            """;
        var model = new LateItemsSourceModel();
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtimeChildren = presenter.RuntimeRoot.VisualChildren;
        var combo = Assert.IsAssignableFrom<WclComboBox>(runtimeChildren[0]);
        var list = Assert.IsAssignableFrom<WclListView>(runtimeChildren[1]);
        var nativeCombo = Assert.IsType<Wcl.Controls.WclComboBox>(presenter.Children[0]);
        var nativeList = Assert.IsType<Wcl.Controls.WclListView>(presenter.Children[1]);

        Assert.True(combo.HasPendingSelectedIndex);
        Assert.True(list.HasPendingSelectedIndex);
        Assert.Equal(-1, nativeCombo.SelectedIndex);
        Assert.Equal(-1, nativeList.SelectedIndex);

        var entries = new ObservableCollection<ComboBoxPerson>
        {
            new("Ada"),
            new("Grace")
        };
        model.Entries = entries;

        Assert.False(combo.HasPendingSelectedIndex);
        Assert.False(list.HasPendingSelectedIndex);
        Assert.Equal(1, combo.SelectedIndex);
        Assert.Equal(1, list.SelectedIndex);
        Assert.Same(entries[1], combo.SelectedSourceItem);
        Assert.Same(entries[1], list.SelectedSourceItem);
        Assert.Equal(1, nativeCombo.SelectedIndex);
        Assert.Equal(1, nativeList.SelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxAppliesLiteralSelectedIndexWhenItemsSourceArrivesLater()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox SelectedIndex="0" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new DynamicComboBoxModel();
        model.Entries.Add(new ComboBoxPerson("Ada"));
        model.Entries.Add(new ComboBoxPerson("Grace"));

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.False(runtime.HasPendingSelectedIndex);
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal("Ada", runtime.SelectedItem!.Content);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxDefersIndexBeyondAnInitiallyPartialItemsSourceSnapshot()
    {
        const string selectedFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        const string itemsFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox ItemsSource="{Binding Entries}" SelectedIndex="1" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;

        foreach (var xaml in new[] { selectedFirst, itemsFirst })
        {
            var model = new DynamicComboBoxModel();
            model.Entries.Add(new ComboBoxPerson("Ada"));
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

            Assert.True(runtime.HasPendingSelectedIndex);
            Assert.Equal(-1, native.SelectedIndex);
            model.Entries.Add(new ComboBoxPerson("Grace"));

            Assert.False(runtime.HasPendingSelectedIndex);
            Assert.Equal(1, runtime.SelectedIndex);
            Assert.Equal("Grace", runtime.SelectedItem!.Content);
            Assert.Equal(1, native.SelectedIndex);
        }
    }

    [Fact]
    public void RuntimeComboBoxKeepsPendingSelectionUntilObservableItemsArrive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new DynamicComboBoxModel();
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.True(runtime.HasPendingSelectedIndex);
        Assert.Equal(-1, native.SelectedIndex);
        model.Entries.Add(new ComboBoxPerson("Ada"));
        Assert.True(runtime.HasPendingSelectedIndex);
        Assert.Equal(-1, native.SelectedIndex);
        model.Entries.Add(new ComboBoxPerson("Grace"));

        Assert.False(runtime.HasPendingSelectedIndex);
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal("Grace", runtime.SelectedItem!.Content);
        Assert.Equal(1, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxSelectedIndexAndItemsSourceBindingsAreOrderIndependent()
    {
        const string selectedFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox SelectedIndex="{Binding SelectedIndex}" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        const string itemsFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ComboBox ItemsSource="{Binding Entries}" SelectedIndex="{Binding SelectedIndex}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;

        foreach (var xaml in new[] { selectedFirst, itemsFirst })
        {
            var model = new ComboBoxBindingModel { SelectedIndex = 1 };
            model.Entries.Add(new ComboBoxPerson("Ada"));
            model.Entries.Add(new ComboBoxPerson("Grace"));
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

            Assert.False(runtime.HasPendingSelectedIndex);
            Assert.Equal(1, runtime.SelectedIndex);
            Assert.Equal("Grace", runtime.SelectedItem!.Content);
            Assert.Equal(1, native.SelectedIndex);
        }
    }

    [Fact]
    public void ComboBoxSetItemsPreservesSelectedIndexWhenReplacingBoundItemsSource()
    {
        var comboBox = new WclComboBox
        {
            ItemsSource = new ObservableCollection<string> { "Alpha", "Beta" }
        };
        comboBox.SelectedIndex = 1;

        comboBox.SetItems(new[]
        {
            new WclComboBoxItemData("Alpha"),
            new WclComboBoxItemData("Beta")
        });

        Assert.Equal(1, comboBox.SelectedIndex);
        Assert.Equal("Beta", comboBox.SelectedItem!.Content);
    }

    [Fact]
    public void RuntimeComboBoxItemTemplateBindsAgainstOriginalSourceObjects()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox ItemsSource="{Binding Entries}">
                        <ComboBox.ItemTemplate>
                            <DataTemplate><TextBlock Text="{Binding Name}" /></DataTemplate>
                        </ComboBox.ItemTemplate>
                    </ComboBox>
                </StackPanel>
            </Window>
            """;
        var model = new DynamicComboBoxModel();
        model.Entries.Add(new ComboBoxPerson("Ada"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.Same(model.Entries[0], native.Items[0]);
        var visual = Assert.IsType<TextBlock>(native.ItemTemplate!.Build(native.Items[0]));
        Assert.Equal("Ada", visual.Text);
        Assert.Same(model.Entries[0], runtime.SourceItems[0]);
    }

    [Fact]
    public void RuntimeComboBoxMaterializesStaticItemsAndSelectedIndex()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox SelectedIndex="1">
                        <ComboBoxItem Content="First" />
                        <ComboBoxItem Content="Second" />
                        <ComboBoxItem Content="Unavailable" IsEnabled="False" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.Equal(3, runtime.Items.Count);
        Assert.Equal("Second", runtime.SelectedItem!.Content);
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(3, native.Items.Count);
        Assert.Equal(1, native.SelectedIndex);
        Assert.Equal("First", Assert.IsAssignableFrom<ComboBoxItem>(native.Items[0]).Content);
        Assert.False(Assert.IsAssignableFrom<ComboBoxItem>(native.Items[2]).IsEnabled);
    }

    [Fact]
    public void NativeAndRuntimeSelectionChangesStaySynchronizedAndRaiseRoutedEvent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox SelectedIndex="0" SelectionChanged="OnSelectionChanged">
                        <ComboBoxItem Content="Alpha" />
                        <ComboBoxItem Content="Beta" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;
        var resolver = new RecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));
        var changes = new List<WclSelectionChangedEventArgs>();
        runtime.AddHandler(WclComboBox.SelectionChangedEvent,
            (_, args) => changes.Add(Assert.IsType<WclSelectionChangedEventArgs>(args)));

        native.SelectedIndex = 1;
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal("Beta", runtime.SelectedItem!.Content);
        Assert.Contains("OnSelectionChanged", resolver.InvokedHandlers);

        runtime.SelectedIndex = -1;
        Assert.Equal(-1, native.SelectedIndex);
        Assert.Null(runtime.SelectedItem);

        Assert.Equal(2, changes.Count);
        Assert.Equal(0, changes[0].OldSelectedIndex);
        Assert.Equal(1, changes[0].NewSelectedIndex);
        Assert.Equal("Alpha", changes[0].OldSelectedItem!.Content);
        Assert.Equal("Beta", changes[0].NewSelectedItem!.Content);
        Assert.Equal(1, changes[1].OldSelectedIndex);
        Assert.Equal(-1, changes[1].NewSelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxSupportsOneWaySelectedIndexBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox SelectedIndex="{Binding SelectedIndex}">
                        <ComboBoxItem Content="A" />
                        <ComboBoxItem Content="B" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;
        var model = new ComboBoxBindingModel { SelectedIndex = 1 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, native.SelectedIndex);
        model.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxSynchronizesTwoWaySelectedIndexBindingInBothDirections()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ComboBox SelectedIndex="{Binding SelectedIndex, Mode=TwoWay}">
                        <ComboBoxItem Content="A" />
                        <ComboBoxItem Content="B" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;
        var model = new ComboBoxBindingModel { SelectedIndex = 0 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        native.SelectedIndex = 1;
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, model.SelectedIndex);

        model.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeComboBoxSupportsImplicitSelectedIndexStyleSetter()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel.Resources>
                        <Style TargetType="ComboBox">
                            <Setter Property="SelectedIndex" Value="1" />
                        </Style>
                    </StackPanel.Resources>
                    <ComboBox>
                        <ComboBoxItem Content="First" />
                        <ComboBoxItem Content="Second" />
                    </ComboBox>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclComboBox>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclComboBox>(Assert.Single(presenter.Children));

        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, native.SelectedIndex);
    }

    [Fact]
    public void DirectBuilderSupportsComboBoxItemsAndSelectionChanged()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ComboBox SelectedIndex="0" SelectionChanged="OnSelectionChanged">
                    <ComboBoxItem Content="North" />
                    <ComboBoxItem Content="South" />
                </ComboBox>
            </Window>
            """;
        var resolver = new RecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildWindow(WclXamlParser.Parse(xaml));
        var comboBox = Assert.IsType<Wcl.Controls.WclComboBox>(window.Content);

        Assert.Equal(2, comboBox.Items.Count);
        Assert.Equal(0, comboBox.SelectedIndex);
        comboBox.SelectedIndex = 1;
        Assert.Contains("OnSelectionChanged", resolver.InvokedHandlers);
    }

    [Fact]
    public void RuntimeComboBoxRejectsInvalidItemsAndSelection()
    {
        const string invalidItem = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ComboBox><TextBlock Text="Not an item" /></ComboBox>
            </Window>
            """;
        const string missingContent = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ComboBox><ComboBoxItem /></ComboBox>
            </Window>
            """;
        const string invalidSelection = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ComboBox SelectedIndex="2"><ComboBoxItem Content="Only" /></ComboBox>
            </Window>
            """;

        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidItem)));
        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(missingContent)));
        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidSelection)));
    }

    private sealed class RecordingResolver : IWclEventHandlerResolver
    {
        public List<string> InvokedHandlers { get; } = [];

        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source) =>
            (_, _) => InvokedHandlers.Add(handlerName);

        public EventHandler<RoutedEventArgs> ResolveSelectionChanged(string handlerName, WclElement source) =>
            (_, _) => InvokedHandlers.Add(handlerName);
    }

    private sealed record ComboBoxPerson(string Name);

    private sealed class LateItemsSourceModel : INotifyPropertyChanged
    {
        private ObservableCollection<ComboBoxPerson>? _entries;

        public ObservableCollection<ComboBoxPerson>? Entries
        {
            get => _entries;
            set
            {
                if (ReferenceEquals(_entries, value)) return;
                _entries = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Entries)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class DynamicComboBoxModel
    {
        public ObservableCollection<ComboBoxPerson> Entries { get; } = [];
    }

    private sealed class ComboBoxBindingModel : INotifyPropertyChanged
    {
        private int _selectedIndex = -1;

        public ObservableCollection<ComboBoxPerson> Entries { get; } = [];

        public int SelectedIndex
        {
            get => _selectedIndex;
            set
            {
                if (_selectedIndex == value) return;
                _selectedIndex = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedIndex)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
