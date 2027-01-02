using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Wcl.Render;
using Wcl.IR;
using Wcl.Parser;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclListViewTests
{
    public WclListViewTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void RuntimeListViewSupportsObservableItemsSourceAndDisplayMemberPath()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(2, runtime.Items.Count);
        runtime.SelectedIndex = 1;
        Assert.Equal("Grace", runtime.SelectedItem!.Content);
        Assert.Same(model.Entries[1], runtime.SelectedSourceItem);
        Assert.Equal(2, native.Items.Count);
        Assert.Same(model.Entries[0], native.Items[0]);
        Assert.Equal(1, native.SelectedIndex);

        native.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Same(model.Entries[0], runtime.SelectedSourceItem);

        var selectedSourceItem = runtime.SelectedSourceItem;
        model.Entries.Insert(0, new ListViewPerson("Inserted"));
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

        model.Entries.Add(new ListViewPerson("Linus"));
        Assert.Equal(3, runtime.Items.Count);
        Assert.Equal(3, native.Items.Count);
        Assert.Equal("Linus", runtime.Items[2].Content);
    }

    [Fact]
    public void RuntimeListViewAppliesLiteralSelectedIndexWhenItemsSourceArrivesLater()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView SelectedIndex="0" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.False(runtime.HasPendingSelectedIndex);
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal("Ada", runtime.SelectedItem!.Content);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeListViewDefersIndexBeyondAnInitiallyPartialItemsSourceSnapshot()
    {
        const string selectedFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        const string itemsFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView ItemsSource="{Binding Entries}" SelectedIndex="1" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;

        foreach (var xaml in new[] { selectedFirst, itemsFirst })
        {
            var model = new ListViewBindingModel();
            model.Entries.Add(new ListViewPerson("Ada"));
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

            Assert.True(runtime.HasPendingSelectedIndex);
            Assert.Equal(-1, native.SelectedIndex);
            model.Entries.Add(new ListViewPerson("Grace"));

            Assert.False(runtime.HasPendingSelectedIndex);
            Assert.Equal(1, runtime.SelectedIndex);
            Assert.Equal("Grace", runtime.SelectedItem!.Content);
            Assert.Equal(1, native.SelectedIndex);
        }
    }

    [Fact]
    public void RuntimeListViewKeepsPendingSelectionUntilObservableItemsArrive()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView SelectedIndex="1" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        var model = new ListViewBindingModel();
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.True(runtime.HasPendingSelectedIndex);
        Assert.Equal(-1, native.SelectedIndex);
        model.Entries.Add(new ListViewPerson("Ada"));
        Assert.True(runtime.HasPendingSelectedIndex);
        Assert.Equal(-1, native.SelectedIndex);
        model.Entries.Add(new ListViewPerson("Grace"));

        Assert.False(runtime.HasPendingSelectedIndex);
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal("Grace", runtime.SelectedItem!.Content);
        Assert.Equal(1, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeListViewSelectedIndexAndItemsSourceBindingsAreOrderIndependent()
    {
        const string selectedFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView SelectedIndex="{Binding SelectedIndex}" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;
        const string itemsFirst = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel><ListView ItemsSource="{Binding Entries}" SelectedIndex="{Binding SelectedIndex}" DisplayMemberPath="Name" /></StackPanel>
            </Window>
            """;

        foreach (var xaml in new[] { selectedFirst, itemsFirst })
        {
            var model = new ListViewBindingModel { SelectedIndex = 1 };
            model.Entries.Add(new ListViewPerson("Ada"));
            model.Entries.Add(new ListViewPerson("Grace"));
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

            Assert.False(runtime.HasPendingSelectedIndex);
            Assert.Equal(1, runtime.SelectedIndex);
            Assert.Equal("Grace", runtime.SelectedItem!.Content);
            Assert.Equal(1, native.SelectedIndex);
        }
    }

    [Fact]
    public void RuntimeListViewControlTemplateHostsNativeItemsPresenterAndPreservesSelection()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <ListView Width="240" Height="170" ItemsSource="{Binding Entries}" SelectionMode="Single">
                        <ListView.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ScrollViewer x:Name="PART_ScrollViewer">
                                        <ItemsPresenter x:Name="PART_ItemsPresenter" />
                                    </ScrollViewer>
                                </Border>
                            </ControlTemplate>
                        </ListView.Template>
                        <ListView.View>
                            <GridView>
                                <GridView.Columns>
                                    <GridViewColumn Header="Name" DisplayMemberBinding="{Binding Name}" Width="280" />
                                </GridView.Columns>
                            </GridView>
                        </ListView.View>
                    </ListView>
                </Grid>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));
        for (var index = 0; index < 250; index++)
            model.Entries.Add(new ListViewPerson($"Item {index}"));
        var theme = new global::Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        try
        {
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var root = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(root.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(root.Children));
            native.SelectedIndex = 1;
            Assert.Equal(1, native.SelectedIndex);

            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            native.ApplyTemplate();

            var itemsPresenter = Assert.Single(native.GetVisualDescendants()
                .OfType<global::Avalonia.Controls.Presenters.ItemsPresenter>());
            var scrollViewers = native.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
            Assert.Equal(2, scrollViewers.Length);
            var itemsScroll = Assert.Single(scrollViewers, scroll => ReferenceEquals(scroll.Content, itemsPresenter));
            var headerScroll = Assert.Single(scrollViewers, scroll => !ReferenceEquals(scroll, itemsScroll));
            Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == "Name");
            Assert.Same(native.ItemsPanel, itemsPresenter.ItemsPanel);
            Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(itemsPresenter.Panel);
            Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(native.ItemsPanelRoot);
            Assert.True(ReferenceEquals(native, itemsPresenter.TemplatedParent));
            var virtualizingPanel = Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(native.ItemsPanelRoot);
            Assert.True(virtualizingPanel.Children.Count < native.Items.Count);
            Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == "Ada");
            Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == "Grace");
            Assert.Equal(1, native.SelectedIndex);
            itemsScroll.Offset = new Vector(48, 0);
            Assert.Equal(48, headerScroll.Offset.X);

            model.Entries.Add(new ListViewPerson("Linus"));
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(253, native.Items.Count);
            Assert.Equal(1, native.SelectedIndex);
            Assert.Same(model.Entries[^1], native.Items[^1]);

            runtime.IsVirtualizing = false;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.IsType<global::Avalonia.Controls.StackPanel>(itemsPresenter.Panel);
            Assert.IsType<global::Avalonia.Controls.StackPanel>(native.ItemsPanelRoot);
            Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), item => item.Text == "Linus");

            runtime.IsVirtualizing = true;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(itemsPresenter.Panel);
            Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(native.ItemsPanelRoot);
            window.Close();
        }
        finally
        {
            Application.Current.Styles.Remove(theme);
        }
    }

    [Fact]
    public void RuntimeListViewMultipleSelectionExposesImmutableDeltasAndPreservesSelectedItems()
    {
        var listView = new WclListView();
        listView.SetItems(new[]
        {
            new WclListViewItemData("Alpha"),
            new WclListViewItemData("Beta"),
            new WclListViewItemData("Gamma")
        });
        listView.SelectionMode = WclListViewSelectionMode.Multiple;
        var changes = new List<WclListViewSelectionChangedEventArgs>();
        listView.AddHandler(WclListView.SelectionChangedEvent,
            (_, args) => changes.Add(Assert.IsType<WclListViewSelectionChangedEventArgs>(args)));

        listView.UpdateSelectedIndicesFromPlatform(new[] { 2, 0, 2 });

        Assert.Equal(new[] { 0, 2 }, listView.SelectedIndices);
        Assert.Equal(new[] { "Alpha", "Gamma" }, listView.SelectedDisplayItems.Select(item => item.Content));
        Assert.Equal(0, listView.SelectedIndex);
        Assert.Equal(new[] { "Alpha", "Gamma" }, listView.SelectedSourceItems
            .Cast<WclListViewItemData>().Select(item => item.Content));
        var firstChange = Assert.Single(changes);
        Assert.Equal(new[] { 0, 2 }, firstChange.SelectedIndices);
        Assert.Equal(new[] { 0, 2 }, firstChange.AddedIndices);
        Assert.Empty(firstChange.RemovedIndices);

        listView.UpdateSelectedIndicesFromPlatform(new[] { 1, 0 });
        Assert.Equal(new[] { 0, 1 }, listView.SelectedIndices);
        var secondChange = changes[1];
        Assert.Equal(new[] { 1 }, secondChange.AddedIndices);
        Assert.Equal(new[] { 2 }, secondChange.RemovedIndices);

        listView.SelectionMode = WclListViewSelectionMode.Single;
        Assert.Equal(new[] { 0 }, listView.SelectedIndices);
        listView.SelectedIndex = 2;
        Assert.Equal(new[] { 2 }, listView.SelectedIndices);
        Assert.Equal("Gamma", listView.SelectedItem!.Content);
    }

    [Fact]
    public void RuntimeListViewMultipleSelectionTracksSourceObjectsAndNativeSelection()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView SelectionMode="Multiple" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" />
                </StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        var ada = new ListViewPerson("Ada");
        var grace = new ListViewPerson("Grace");
        var linus = new ListViewPerson("Linus");
        model.Entries.Add(ada);
        model.Entries.Add(grace);
        model.Entries.Add(linus);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(WclListViewSelectionMode.Multiple, runtime.SelectionMode);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Multiple | global::Avalonia.Controls.SelectionMode.Toggle, native.SelectionMode);
        runtime.UpdateSelectedIndicesFromPlatform(new[] { 2, 0 });
        Assert.Equal(new[] { 0, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { ada, linus }, runtime.SelectedSourceItems);
        Assert.True(native.SelectedItems!.Contains(ada));
        Assert.True(native.SelectedItems!.Contains(linus));

        var inserted = new ListViewPerson("Inserted");
        model.Entries.Insert(0, inserted);
        Assert.Equal(new[] { 1, 3 }, runtime.SelectedIndices);
        Assert.Equal(new[] { ada, linus }, runtime.SelectedSourceItems);
        Assert.True(native.SelectedItems!.Contains(ada));
        Assert.True(native.SelectedItems!.Contains(linus));

        model.Entries.Remove(ada);
        Assert.Equal(new[] { 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { linus }, runtime.SelectedSourceItems);

        native.SelectedItems!.Add(inserted);
        Assert.Equal(new[] { 0, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { inserted, linus }, runtime.SelectedSourceItems);

        runtime.SelectionMode = WclListViewSelectionMode.Single;
        Assert.Equal(new[] { 0 }, runtime.SelectedIndices);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Single, native.SelectionMode);
        Assert.Equal(0, native.SelectedIndex);
        window.Close();
    }

    [Fact]
    public void RuntimeListViewGroupsSourceItemsWithoutChangingFlatSelectionIndices()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel>
                    <ListView Height="180" ItemsSource="{Binding Entries}" DisplayMemberPath="Name"
                              GroupMemberPath="Department" SelectionMode="Multiple">
                        <ListView.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ScrollViewer>
                                        <ItemsPresenter x:Name="PART_ItemsPresenter" />
                                    </ScrollViewer>
                                </Border>
                            </ControlTemplate>
                        </ListView.Template>
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new GroupedListViewModel();
        var ada = new GroupedListViewPerson("Ada", "Operations");
        var grace = new GroupedListViewPerson("Grace", "Research");
        var linus = new GroupedListViewPerson("Linus", "Operations");
        var margaret = new GroupedListViewPerson("Margaret", "Design");
        var alan = new GroupedListViewPerson("Alan", "Research");
        model.Entries.Add(ada);
        model.Entries.Add(grace);
        model.Entries.Add(linus);
        model.Entries.Add(margaret);
        model.Entries.Add(alan);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        native.ApplyTemplate();
        var itemsPresenter = Assert.Single(native.GetVisualDescendants()
            .OfType<global::Avalonia.Controls.Presenters.ItemsPresenter>());
        Assert.Same(native.ItemsPanel, itemsPresenter.ItemsPanel);

        Assert.Equal(5, runtime.Items.Count);
        Assert.Equal(8, native.Items.Count);
        Assert.Equal(new[] { -1, 0, 2, -1, 1, 4, -1, 3 }, native.NativeIndexToSourceIndex);
        Assert.Collection(native.Items.OfType<Wcl.Controls.WclListViewGroupHeader>(),
            header => { Assert.Equal("Operations", header.Header); Assert.Equal(2, header.ItemCount); Assert.False(header.IsEnabled); },
            header => { Assert.Equal("Research", header.Header); Assert.Equal(2, header.ItemCount); Assert.False(header.IsEnabled); },
            header => { Assert.Equal("Design", header.Header); Assert.Equal(1, header.ItemCount); Assert.False(header.IsEnabled); });

        runtime.UpdateSelectedIndicesFromPlatform(new[] { 4, 0, 2 });
        Assert.Equal(new[] { 0, 2, 4 }, runtime.SelectedIndices);
        Assert.Equal(new[] { 0, 2, 4 }, native.SelectedSourceIndices);
        Assert.Equal(new[] { 1, 2, 5 }, native.Selection.SelectedIndexes);
        Assert.Equal(new[] { ada, linus, alan }, runtime.SelectedSourceItems);

        native.Selection.Select(native.NativeIndexForSourceIndex(1));
        Assert.Equal(new[] { 0, 1, 2, 4 }, runtime.SelectedIndices);
        Assert.Equal(new[] { ada, grace, linus, alan }, runtime.SelectedSourceItems);

        // Source insertions update the grouped view and keep selected references at their new flat indexes.
        var eve = new GroupedListViewPerson("Eve", "Operations");
        model.Entries.Insert(0, eve);
        Assert.Equal(new[] { 1, 2, 3, 5 }, runtime.SelectedIndices);
        Assert.Equal(new[] { ada, grace, linus, alan }, runtime.SelectedSourceItems);
        Assert.Equal(new[] { -1, 0, 1, 3, -1, 2, 5, -1, 4 }, native.NativeIndexToSourceIndex);
        Assert.Equal(new[] { 1, 2, 3, 5 }, native.SelectedSourceIndices);

        // Changing a grouping key on an existing item rebuilds the native group projection.
        grace.Department = "Operations";
        Assert.Equal(new[] { -1, 0, 1, 2, 3, -1, 4, -1, 5 }, native.NativeIndexToSourceIndex);
        Assert.Collection(native.Items.OfType<Wcl.Controls.WclListViewGroupHeader>(),
            header => { Assert.Equal("Operations", header.Header); Assert.Equal(4, header.ItemCount); },
            header => { Assert.Equal("Design", header.Header); Assert.Equal(1, header.ItemCount); },
            header => { Assert.Equal("Research", header.Header); Assert.Equal(1, header.ItemCount); });
        Assert.Equal(new[] { 1, 2, 3, 5 }, runtime.SelectedIndices);
        Assert.Equal(new[] { ada, grace, linus, alan }, runtime.SelectedSourceItems);
        Assert.Equal(new[] { 1, 2, 3, 5 }, native.SelectedSourceIndices);

        runtime.GroupMemberPath = string.Empty;
        Assert.Equal(6, native.Items.Count);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, native.NativeIndexToSourceIndex);
        Assert.Equal(runtime.SelectedIndices, native.SelectedSourceIndices);
        window.Close();
    }

    [Fact]
    public void RuntimeListViewGroupsByDottedPathAndRefreshesWhenIntermediateObjectIsReplaced()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <StackPanel>
                    <ListView Height="180" ItemsSource="{Binding Entries}" DisplayMemberPath="Name"
                              GroupMemberPath="Department.Name" SelectionMode="Multiple">
                        <ListView.Template>
                            <ControlTemplate>
                                <Border Padding="{TemplateBinding Padding}">
                                    <ScrollViewer>
                                        <ItemsPresenter x:Name="PART_ItemsPresenter" />
                                    </ScrollViewer>
                                </Border>
                            </ControlTemplate>
                        </ListView.Template>
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new NestedGroupedListViewModel();
        var ada = new NestedGroupedListViewPerson("Ada", new GroupedListViewDepartment("Operations"));
        var grace = new NestedGroupedListViewPerson("Grace", new GroupedListViewDepartment("Research"));
        var linus = new NestedGroupedListViewPerson("Linus", new GroupedListViewDepartment("Operations"));
        var alan = new NestedGroupedListViewPerson("Alan", new GroupedListViewDepartment("Research"));
        model.Entries.Add(ada);
        model.Entries.Add(grace);
        model.Entries.Add(linus);
        model.Entries.Add(alan);

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        native.ApplyTemplate();
        var itemsPresenter = Assert.Single(native.GetVisualDescendants()
            .OfType<global::Avalonia.Controls.Presenters.ItemsPresenter>());
        Assert.Same(native.ItemsPanel, itemsPresenter.ItemsPanel);

        Assert.Equal(new[] { -1, 0, 2, -1, 1, 3 }, native.NativeIndexToSourceIndex);
        Assert.Collection(native.Items.OfType<Wcl.Controls.WclListViewGroupHeader>(),
            header => { Assert.Equal("Operations", header.Header); Assert.Equal(2, header.ItemCount); },
            header => { Assert.Equal("Research", header.Header); Assert.Equal(2, header.ItemCount); });

        runtime.UpdateSelectedIndicesFromPlatform(new[] { 1, 2 });
        Assert.Equal(new[] { grace, linus }, runtime.SelectedSourceItems);
        Assert.Equal(new[] { 1, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { 1, 2 }, native.SelectedSourceIndices);

        // Replacing an intermediate object raises PropertyChanged on the source item and refreshes the dotted path.
        grace.Department = new GroupedListViewDepartment("Operations");
        Assert.Equal(new[] { -1, 0, 1, 2, -1, 3 }, native.NativeIndexToSourceIndex);
        Assert.Collection(native.Items.OfType<Wcl.Controls.WclListViewGroupHeader>(),
            header => { Assert.Equal("Operations", header.Header); Assert.Equal(3, header.ItemCount); },
            header => { Assert.Equal("Research", header.Header); Assert.Equal(1, header.ItemCount); });
        Assert.Equal(new[] { 1, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { grace, linus }, runtime.SelectedSourceItems);
        Assert.Equal(new[] { 1, 2 }, native.SelectedSourceIndices);
        Assert.Equal(new[] { 2, 3 }, native.Selection.SelectedIndexes);
        window.Close();
    }

    [Fact]
    public void RuntimeGroupedListViewVirtualizesWithinFiniteViewportAndKeepsFlatSelectionIndices()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <Grid>
                    <ListView Height="160" Width="260" ItemsSource="{Binding Entries}" DisplayMemberPath="Name"
                              GroupMemberPath="Department" SelectionMode="Single">
                        <ListView.Template>
                            <ControlTemplate>
                                <Border>
                                    <ScrollViewer>
                                        <ItemsPresenter x:Name="PART_ItemsPresenter" />
                                    </ScrollViewer>
                                </Border>
                            </ControlTemplate>
                        </ListView.Template>
                    </ListView>
                </Grid>
            </Window>
            """;
        var model = new GroupedListViewModel();
        for (var index = 0; index < 240; index++)
        {
            var department = (index % 3) switch
            {
                0 => "Operations",
                1 => "Research",
                _ => "Design"
            };
            model.Entries.Add(new GroupedListViewPerson($"Person {index:D3}", department));
        }

        var theme = new global::Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(theme);
        try
        {
            var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
            var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
            var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
            var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            native.ApplyTemplate();
            var itemsPresenter = Assert.Single(native.GetVisualDescendants()
                .OfType<global::Avalonia.Controls.Presenters.ItemsPresenter>());
            var scrollViewer = Assert.Single(native.GetVisualDescendants().OfType<ScrollViewer>());
            var panel = Assert.IsType<global::Avalonia.Controls.VirtualizingStackPanel>(itemsPresenter.Panel);

            Assert.Equal(240, runtime.Items.Count);
            Assert.Equal(243, native.Items.Count);
            Assert.Same(native.ItemsPanel, itemsPresenter.ItemsPanel);
            Assert.True(panel.Children.Count < native.Items.Count);
            Assert.True(panel.LastRealizedIndex < native.Items.Count - 1);

            scrollViewer.Offset = new Vector(0, 900);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(panel.FirstRealizedIndex > 0);
            Assert.True(panel.Children.Count < native.Items.Count);

            const int selectedSourceIndex = 180;
            runtime.SelectedIndex = selectedSourceIndex;
            Assert.Equal(selectedSourceIndex, runtime.SelectedIndex);
            Assert.Equal(selectedSourceIndex, native.SelectedSourceIndex);
            Assert.Same(model.Entries[selectedSourceIndex], runtime.SelectedSourceItem);
            Assert.Equal(native.NativeIndexForSourceIndex(selectedSourceIndex), native.SelectedIndex);

            window.Close();
        }
        finally
        {
            Application.Current.Styles.Remove(theme);
        }
    }

    [Fact]
    public void RuntimeListViewRejectsInvalidGroupMemberPath()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" GroupMemberPath="Missing.Department" />
                </StackPanel>
            </Window>
            """;
        var model = new GroupedListViewModel();
        model.Entries.Add(new GroupedListViewPerson("Ada", "Operations"));

        var exception = Assert.Throws<ArgumentException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model));
        Assert.Contains("GroupMemberPath", exception.Message);
    }

    [Fact]
    public void RuntimeListViewUsesVirtualizingPanelByDefaultAndSupportsOptOut()
    {
        const string virtualizedXaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView Height="170" ItemsSource="{Binding Entries}" DisplayMemberPath="Name" />
                </StackPanel>
            </Window>
            """;
        var model = new VirtualizedListViewModel();
        for (var index = 0; index < 250; index++)
            model.Entries.Add(new ListViewPerson($"Item {index}"));

        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(fluentTheme);
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(virtualizedXaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        Assert.True(runtime.IsVirtualizing);
        Assert.True(native.IsVirtualizing);

        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        native.ApplyTemplate();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        var virtualizingPanel = Assert.IsType<VirtualizingStackPanel>(native.ItemsPanelRoot);
        Assert.True(virtualizingPanel.FirstRealizedIndex >= 0);
        Assert.True(virtualizingPanel.LastRealizedIndex < native.Items.Count - 1);
        Assert.True(virtualizingPanel.Children.Count < native.Items.Count);

        runtime.IsVirtualizing = false;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        Assert.False(native.IsVirtualizing);
        Assert.IsType<StackPanel>(native.ItemsPanelRoot);
        window.Close();
        Application.Current.Styles.Remove(fluentTheme);
    }

    [Fact]
    public void DirectBuilderSupportsFlatSelectionIndicesWhenListViewIsGrouped()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView GroupMemberPath="IsEnabled" IsVirtualizing="False" SelectionMode="Single" SelectedIndex="1">
                    <ListViewItem Content="Disabled" IsEnabled="False" />
                    <ListViewItem Content="North" IsEnabled="True" />
                    <ListViewItem Content="South" IsEnabled="True" />
                </ListView>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var native = Assert.IsType<Wcl.Controls.WclListView>(window.Content);

        Assert.Equal(new[] { -1, 0, -1, 1, 2 }, native.NativeIndexToSourceIndex);
        Assert.False(native.IsVirtualizing);
        Assert.Equal(1, native.SelectedSourceIndex);
        Assert.Equal(3, native.SelectedIndex);
        Assert.Equal("North", Assert.IsType<Wcl.Controls.WclListViewItem>(native.Items[3]).Content);
        window.Close();
    }

    [Fact]
    public void NativeListViewSelectionModelSupportsRangesAndToggleMode()
    {
        var extendedSelection = new Wcl.Controls.WclListView
        {
            SelectionMode = global::Avalonia.Controls.SelectionMode.Multiple
        };
        foreach (var item in Enumerable.Range(0, 5)
                     .Select(index => new Wcl.Controls.WclListViewItem { Content = $"Item {index}" }))
            extendedSelection.Items.Add(item);

        extendedSelection.Selection.Select(1);
        extendedSelection.Selection.SelectRange(1, 4);
        Assert.Equal(new[] { 1, 2, 3, 4 }, extendedSelection.Selection.SelectedIndexes);
        extendedSelection.Selection.DeselectRange(2, 3);
        Assert.Equal(new[] { 1, 4 }, extendedSelection.Selection.SelectedIndexes);

        var multiple = new Wcl.Controls.WclListView
        {
            SelectionMode = global::Avalonia.Controls.SelectionMode.Multiple | global::Avalonia.Controls.SelectionMode.Toggle
        };
        Assert.True(multiple.SelectionMode.HasFlag(global::Avalonia.Controls.SelectionMode.Multiple));
        Assert.True(multiple.SelectionMode.HasFlag(global::Avalonia.Controls.SelectionMode.Toggle));
        Assert.True(extendedSelection.SelectionMode.HasFlag(global::Avalonia.Controls.SelectionMode.Multiple));
        Assert.False(extendedSelection.SelectionMode.HasFlag(global::Avalonia.Controls.SelectionMode.Toggle));
    }

    [Fact]
    public void RuntimeListViewExtendedSelectionMapsToNativeRangeSelectionAndKeepsSnapshots()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" DisplayMemberPath="Name" SelectionMode="Extended" />
                </StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));
        model.Entries.Add(new ListViewPerson("Linus"));
        model.Entries.Add(new ListViewPerson("Margaret"));

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(WclListViewSelectionMode.Extended, runtime.SelectionMode);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Multiple, native.SelectionMode);
        runtime.UpdateSelectedIndicesFromPlatform(new[] { 3, 1 });
        Assert.Equal(new[] { 1, 3 }, runtime.SelectedIndices);
        Assert.Equal(new[] { 1, 3 }, native.Selection.SelectedIndexes);
        Assert.Equal(new[] { model.Entries[1], model.Entries[3] }, runtime.SelectedSourceItems);

        runtime.SelectionMode = WclListViewSelectionMode.Single;
        Assert.Equal(new[] { 1 }, runtime.SelectedIndices);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Single, native.SelectionMode);
        window.Close();
    }

    [Fact]
    public void RuntimeListViewNoneSelectionClearsAndRejectsRuntimeAndNativeChanges()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" DisplayMemberPath="Name"
                              SelectionMode="None" />
                </StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));
        model.Entries.Add(new ListViewPerson("Linus"));

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(WclListViewSelectionMode.None, runtime.SelectionMode);
        Assert.Empty(runtime.SelectedIndices);
        Assert.Equal(-1, runtime.SelectedIndex);
        Assert.False(native.IsSelectionEnabled);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Single, native.SelectionMode);
        Assert.Equal(-1, native.SelectedIndex);

        native.SelectedIndex = 0;
        Assert.Equal(-1, native.SelectedIndex);
        runtime.SelectionMode = WclListViewSelectionMode.Multiple;
        runtime.SetSelectedIndices(new[] { 0, 2 });
        Assert.Equal(new[] { 0, 2 }, runtime.SelectedIndices);
        runtime.SelectionMode = WclListViewSelectionMode.None;
        runtime.SelectedIndex = 1;
        runtime.UpdateSelectedIndicesFromPlatform(new[] { 0, 2 });
        runtime.SetSelectedIndices(new[] { 1 });
        Assert.Equal(-1, runtime.SelectedIndex);
        Assert.Empty(runtime.SelectedIndices);
        Assert.Equal(-1, native.SelectedIndex);

        runtime.SelectionMode = WclListViewSelectionMode.Single;
        Assert.True(native.IsSelectionEnabled);
        runtime.SelectedIndex = 1;
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, native.SelectedIndex);
        window.Close();
    }

    [Fact]
    public void DirectBuilderListViewNoneSelectionRejectsNativeSelection()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView SelectionMode="None" SelectedIndex="0">
                    <ListViewItem Content="North" />
                    <ListViewItem Content="South" />
                </ListView>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var listView = Assert.IsType<Wcl.Controls.WclListView>(window.Content);

        Assert.False(listView.IsSelectionEnabled);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Single, listView.SelectionMode);
        Assert.Equal(-1, listView.SelectedIndex);
        listView.SelectedIndex = 1;
        Assert.Equal(-1, listView.SelectedIndex);
        window.Close();
    }

    [Fact]
    public void RuntimeListViewRejectsUnsupportedSelectionMode()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView SelectionMode="InvalidSelectionMode"><ListViewItem Content="Only" /></ListView>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("SelectionMode", exception.Message);
    }

    [Fact]
    public void RuntimeListViewNoneSelectionClearsExistingSelectionAndIgnoresUpdates()
    {
        var listView = new WclListView();
        listView.SetItems(new[]
        {
            new WclListViewItemData("Alpha"),
            new WclListViewItemData("Beta"),
            new WclListViewItemData("Gamma")
        });
        listView.SelectionMode = WclListViewSelectionMode.Multiple;
        listView.SetSelectedIndices(new[] { 0, 2 });
        var changes = new List<WclListViewSelectionChangedEventArgs>();
        listView.AddHandler(WclListView.SelectionChangedEvent,
            (_, args) => changes.Add(Assert.IsType<WclListViewSelectionChangedEventArgs>(args)));

        listView.SelectionMode = WclListViewSelectionMode.None;

        Assert.Empty(listView.SelectedIndices);
        Assert.Equal(-1, listView.SelectedIndex);
        var cleared = Assert.Single(changes);
        Assert.Equal(new[] { 0, 2 }, cleared.RemovedIndices);
        listView.SelectedIndex = 1;
        listView.SetSelectedIndices(new[] { 1 });
        listView.UpdateSelectedIndicesFromPlatform(new[] { 0, 2 });
        Assert.Empty(listView.SelectedIndices);
        Assert.Equal(-1, listView.SelectedIndex);
        Assert.Single(changes);

        listView.SelectionMode = WclListViewSelectionMode.Single;
        listView.SelectedIndex = 1;
        Assert.Equal(new[] { 1 }, listView.SelectedIndices);
    }

    [Fact]
    public void RuntimeListViewSynchronizesTwoWaySelectedIndicesBindingForChangesWithSamePrimaryIndex()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" SelectionMode="Multiple"
                              SelectedIndices="{Binding SelectedIndices, Mode=TwoWay}" DisplayMemberPath="Name" />
                </StackPanel>
            </Window>
            """;
        var model = new SelectedIndicesBindingModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        model.Entries.Add(new ListViewPerson("Grace"));
        model.Entries.Add(new ListViewPerson("Linus"));
        model.SelectedIndices = new[] { 0, 2 };

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(new[] { 0, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { 0, 2 }, native.SelectedItems!.Cast<ListViewPerson>().Select(model.Entries.IndexOf));

        // The primary index remains zero; the collection binding must still observe this delta.
        native.SelectedItems!.Add(model.Entries[1]);
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal(new[] { 0, 1, 2 }, model.SelectedIndices);

        model.SelectedIndices = new[] { 1, 2 };
        Assert.Equal(new[] { 1, 2 }, runtime.SelectedIndices);
        Assert.Equal(new[] { 1, 2 }, native.SelectedItems!.Cast<ListViewPerson>().Select(model.Entries.IndexOf));
        window.Close();
    }

    [Fact]
    public void RuntimeListViewSynchronizesTwoWaySelectedItemsBindingWithTypedSourceCollection()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" SelectionMode="Multiple"
                              SelectedItems="{Binding SelectedItems, Mode=TwoWay}" DisplayMemberPath="Name" />
                </StackPanel>
            </Window>
            """;
        var model = new SelectedItemsBindingModel();
        var ada = new ListViewPerson("Ada");
        var grace = new ListViewPerson("Grace");
        var linus = new ListViewPerson("Linus");
        model.Entries.Add(ada);
        model.Entries.Add(grace);
        model.Entries.Add(linus);
        model.SelectedItems = new[] { ada, linus };

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(new[] { ada, linus }, runtime.SelectedItems);
        Assert.Equal(new[] { ada, linus }, runtime.SelectedSourceItems);
        Assert.True(native.SelectedItems!.Contains(ada));
        Assert.True(native.SelectedItems!.Contains(linus));

        native.SelectedItems!.Add(grace);
        Assert.Equal(new[] { ada, grace, linus }, model.SelectedItems);
        Assert.Equal(0, runtime.SelectedIndex);

        native.SelectedItems.Remove(linus);
        Assert.Equal(new[] { ada, grace }, model.SelectedItems);

        model.SelectedItems = new[] { ada, grace };
        Assert.Equal(new[] { ada, grace }, runtime.SelectedItems);
        Assert.Equal(new[] { 0, 1 }, runtime.SelectedIndices);
        Assert.True(native.SelectedItems.Contains(ada));
        Assert.True(native.SelectedItems.Contains(grace));
        window.Close();
    }

    [Fact]
    public void RuntimeListViewGridViewBuildsColumnBoundRows()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}" IsVirtualizing="False">
                        <ListView.View>
                            <GridView>
                                <GridView.Columns>
                                    <GridViewColumn Header="Name" DisplayMemberBinding="{Binding Name}" Width="280" />
                                    <GridViewColumn Header="City" DisplayMemberBinding="{Binding Address.City}" />
                                </GridView.Columns>
                            </GridView>
                        </ListView.View>
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        window.Width = 200;
        window.Height = 180;
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        window.Show();
        native.ApplyTemplate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var nativeScrollViewers = native.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
        Assert.Equal(2, nativeScrollViewers.Length);
        Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Name");
        Assert.Contains(native.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "City");
        var firstContainer = Assert.IsAssignableFrom<ListBoxItem>(native.ContainerFromIndex(0));
        Assert.Equal("Ada", Avalonia.Automation.AutomationProperties.GetName(firstContainer));
        Assert.Equal(1, Avalonia.Automation.AutomationProperties.GetPositionInSet(firstContainer));
        Assert.Equal(1, Avalonia.Automation.AutomationProperties.GetSizeOfSet(firstContainer));

        Assert.Collection(runtime.GridView!,
            column => { Assert.Equal("Name", column.Header); Assert.Equal("Name", column.DisplayMemberPath); Assert.Equal(280, column.Width); },
            column => { Assert.Equal("City", column.Header); Assert.Equal("Address.City", column.DisplayMemberPath); Assert.Null(column.Width); });
        var row = Assert.IsType<Grid>(native.ItemTemplate!.Build(model.Entries[0]));
        Assert.Equal(2, row.ColumnDefinitions.Count);
        Assert.Equal(2, row.Children.Count);
        Assert.Equal(new GridLength(280, GridUnitType.Pixel), row.ColumnDefinitions[0].Width);
        Assert.Equal(GridLength.Auto, row.ColumnDefinitions[1].Width);
        Assert.Equal("WclListViewColumn1", row.ColumnDefinitions[1].SharedSizeGroup);

        // GridView templates must remain active when the observable source changes;
        // the adapter should retain the original source objects rather than snapshots.
        var added = new ListViewPerson("Grace");
        model.Entries.Add(added);
        Assert.Equal(2, native.Items.Count);
        Assert.Same(added, native.Items[1]);
        native.ScrollIntoView(1);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var addedRow = Assert.IsType<Grid>(native.ItemTemplate!.Build(added));
        Assert.Equal(2, addedRow.ColumnDefinitions.Count);
        Assert.Equal("WclListViewColumn1", addedRow.ColumnDefinitions[1].SharedSizeGroup);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        var addedContainer = Assert.IsAssignableFrom<ListBoxItem>(native.ContainerFromIndex(1));
        Assert.Equal("Grace", Avalonia.Automation.AutomationProperties.GetName(addedContainer));
        Assert.Equal(2, Avalonia.Automation.AutomationProperties.GetPositionInSet(addedContainer));
        Assert.Equal(2, Avalonia.Automation.AutomationProperties.GetSizeOfSet(addedContainer));
        window.Close();
    }

    [Fact]
    public void GridViewHeaderAndRowsShareGeometryAndHorizontalScrollOffset()
    {
        var listView = new Wcl.Controls.WclListView { Width = 200, Height = 180 };
        listView.SetGridViewColumns(new[] { ("Name", (double?)280), ("City", (double?)280) });
        listView.ItemTemplate = new global::Avalonia.Controls.Templates.FuncDataTemplate<object?>(
            (item, _) =>
            {
                var grid = new Grid { ColumnSpacing = 12 };
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(280)));
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(280)));
                grid.Children.Add(new TextBlock { Text = item?.ToString() ?? "item" });
                var second = new TextBlock { Text = "A city name wider than the viewport" };
                Grid.SetColumn(second, 1);
                grid.Children.Add(second);
                return grid;
            });
        listView.Items.Add("Ada");

        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(fluentTheme);
        var window = new Window { Width = 240, Height = 220, Content = listView };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        listView.ApplyTemplate();

        var header = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Name");
        var cityHeader = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "City");
        var headerScroll = Assert.Single(header.GetVisualAncestors().OfType<ScrollViewer>());
        var headerViewport = Assert.Single(headerScroll.GetVisualDescendants()
            .OfType<global::Avalonia.Controls.Presenters.ScrollContentPresenter>());
        Assert.True(headerViewport.ClipToBounds, "The header viewport must clip content outside its visible bounds.");
        var itemsPresenter = Assert.Single(listView.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.ItemsPresenter>());
        var itemsScroll = Assert.Single(itemsPresenter.GetVisualAncestors().OfType<ScrollViewer>());
        Assert.True(itemsScroll.Extent.Width > itemsScroll.Viewport.Width,
            $"Expected horizontal overflow; extent={itemsScroll.Extent}, viewport={itemsScroll.Viewport}");
        var itemsViewport = Assert.Single(itemsScroll.GetVisualDescendants()
            .OfType<global::Avalonia.Controls.Presenters.ScrollContentPresenter>());
        Assert.True(itemsViewport.ClipToBounds, "The item viewport must clip content outside its visible bounds.");
        var firstCell = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Ada");
        var secondCell = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "A city name wider than the viewport");
        var headerOrigin = header.TranslatePoint(new Point(0, 0), listView);
        var cityHeaderOrigin = cityHeader.TranslatePoint(new Point(0, 0), listView);
        var rowOrigin = firstCell.TranslatePoint(new Point(0, 0), listView);
        var secondCellOrigin = secondCell.TranslatePoint(new Point(0, 0), listView);
        Assert.NotNull(headerOrigin);
        Assert.NotNull(cityHeaderOrigin);
        Assert.NotNull(rowOrigin);
        Assert.NotNull(secondCellOrigin);
        Assert.Equal(rowOrigin!.Value.X, headerOrigin!.Value.X, precision: 3);
        Assert.Equal(secondCellOrigin!.Value.X, cityHeaderOrigin!.Value.X, precision: 3);

        itemsScroll.Offset = new Vector(80, 0);
        Assert.Equal(80, headerScroll.Offset.X, precision: 3);

        window.Close();
        Application.Current.Styles.Remove(fluentTheme);
    }

    [Fact]
    public void GridViewAutoColumnsShareMeasuredWidthsAcrossRowsAndAfterResize()
    {
        var listView = new Wcl.Controls.WclListView { Width = 420, Height = 180 };
        listView.SetGridViewColumns(new[] { ("Name", (double?)null), ("City", (double?)null) });
        listView.ItemTemplate = new global::Avalonia.Controls.Templates.FuncDataTemplate<object?>(
            (item, _) =>
            {
                var value = item?.ToString() ?? "item";
                var grid = new Grid { ColumnSpacing = 12 };
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)
                    { SharedSizeGroup = "WclListViewColumn0" });
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto)
                    { SharedSizeGroup = "WclListViewColumn1" });
                grid.Children.Add(new TextBlock { Text = value });
                var city = new TextBlock { Text = value == "Ada" ? "Oslo" : "A city name considerably wider than its header" };
                Grid.SetColumn(city, 1);
                grid.Children.Add(city);
                return grid;
            });
        listView.Items.Add("Ada");
        listView.Items.Add("A substantially longer person name");

        var fluentTheme = new global::Avalonia.Themes.Fluent.FluentTheme();
        Application.Current!.Styles.Add(fluentTheme);
        var window = new Window { Width = 460, Height = 220, Content = listView };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        void AssertSharedGeometry()
        {
            var headerName = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Name");
            var headerCity = Assert.Single(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "City");
            var rowNames = listView.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Text is "Ada" or "A substantially longer person name").ToArray();
            var rowCities = listView.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Text is "Oslo" or "A city name considerably wider than its header").ToArray();
            Assert.Equal(2, rowNames.Length);
            Assert.Equal(2, rowCities.Length);

            var headerGrid = headerName.GetVisualAncestors().OfType<Grid>().First();
            Assert.Same(headerGrid, headerCity.GetVisualAncestors().OfType<Grid>().First());
            var rowGrids = rowNames.Select(text => text.GetVisualAncestors().OfType<Grid>().First()).ToArray();
            Assert.Equal(headerGrid.ColumnDefinitions[0].ActualWidth, rowGrids[0].ColumnDefinitions[0].ActualWidth, precision: 3);
            Assert.Equal(headerGrid.ColumnDefinitions[1].ActualWidth, rowGrids[0].ColumnDefinitions[1].ActualWidth, precision: 3);
            Assert.Equal(rowGrids[0].ColumnDefinitions[0].ActualWidth, rowGrids[1].ColumnDefinitions[0].ActualWidth, precision: 3);
            Assert.Equal(rowGrids[0].ColumnDefinitions[1].ActualWidth, rowGrids[1].ColumnDefinitions[1].ActualWidth, precision: 3);

            var headerCityOrigin = headerCity.TranslatePoint(new Point(0, 0), listView);
            foreach (var rowCity in rowCities)
            {
                var rowCityOrigin = rowCity.TranslatePoint(new Point(0, 0), listView);
                Assert.NotNull(headerCityOrigin);
                Assert.NotNull(rowCityOrigin);
                Assert.Equal(headerCityOrigin!.Value.X, rowCityOrigin!.Value.X, precision: 3);
            }
        }

        AssertSharedGeometry();
        window.Width = 280;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AssertSharedGeometry();

        window.Close();
        Application.Current.Styles.Remove(fluentTheme);
    }

    [Fact]
    public void GridViewHeaderIsStickyAndDoesNotBecomeASelectableItem()
    {
        var listView = new Wcl.Controls.WclListView();
        listView.SetGridViewColumns(new[] { ("Name", (double?)160), ("City", (double?)null) });
        listView.Items.Add(new Wcl.Controls.WclListViewItem { Content = "Ada" });
        listView.Items.Add(new Wcl.Controls.WclListViewItem { Content = "Grace" });
        listView.SelectedIndex = 1;

        var window = new Window { Width = 320, Height = 180, Content = listView };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        listView.ApplyTemplate();

        var scrollViewers = listView.GetVisualDescendants().OfType<ScrollViewer>().ToArray();
        Assert.Equal(2, scrollViewers.Length);
        Assert.Contains(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Name");
        Assert.Contains(listView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "City");
        Assert.Equal(2, listView.Items.Count);
        Assert.Equal(1, listView.SelectedIndex);

        window.Close();
    }

    [Fact]
    public void RuntimeListViewGridViewControlTemplateRequiresNamedItemsScrollViewer()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <ListView>
                    <ListView.Template>
                        <ControlTemplate>
                            <Border>
                                <ScrollViewer>
                                    <ItemsPresenter x:Name="PART_ItemsPresenter" />
                                </ScrollViewer>
                            </Border>
                        </ControlTemplate>
                    </ListView.Template>
                    <ListView.View>
                        <GridView>
                            <GridView.Columns>
                                <GridViewColumn Header="Name" DisplayMemberBinding="{Binding Name}" />
                            </GridView.Columns>
                        </GridView>
                    </ListView.View>
                </ListView>
            </Window>
            """;

        var exception = Assert.Throws<WclException>(() =>
            new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml)));
        Assert.Contains("must contain exactly one ScrollViewer named 'PART_ScrollViewer'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeListViewItemTemplateBindsAgainstOriginalSourceObjects()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView ItemsSource="{Binding Entries}">
                        <ListView.ItemTemplate>
                            <DataTemplate><TextBlock Text="{Binding Name}" /></DataTemplate>
                        </ListView.ItemTemplate>
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new DynamicListViewModel();
        model.Entries.Add(new ListViewPerson("Ada"));
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        Assert.Single(native.Items);
        Assert.Same(model.Entries[0], native.Items[0]);
        var visual = Assert.IsType<TextBlock>(native.ItemTemplate!.Build(native.Items[0]));
        Assert.Equal("Ada", visual.Text);
    }

    [Fact]
    public void RuntimeListViewMaterializesStaticItemsAndSelectedIndex()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView SelectedIndex="1">
                        <ListViewItem Content="First" />
                        <ListViewItem Content="Second" />
                        <ListViewItem Content="Unavailable" IsEnabled="False" />
                    </ListView>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(3, runtime.Items.Count);
        Assert.Equal("Second", runtime.SelectedItem!.Content);
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(3, native.Items.Count);
        Assert.Equal(1, native.SelectedIndex);
        Assert.Equal("First", Assert.IsAssignableFrom<ListBoxItem>(native.Items[0]).Content);
        Assert.False(Assert.IsAssignableFrom<ListBoxItem>(native.Items[2]).IsEnabled);
        Assert.Equal(typeof(ListBox), native.StyleKey);
    }

    [Fact]
    public void NativeAndRuntimeSelectionChangesStaySynchronizedAndRaiseRoutedEvent()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView SelectedIndex="0" SelectionMode="Multiple" SelectionChanged="OnSelectionChanged">
                        <ListViewItem Content="Alpha" />
                        <ListViewItem Content="Beta" />
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var resolver = new RecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));
        var changes = new List<WclListViewSelectionChangedEventArgs>();
        runtime.AddHandler(WclListView.SelectionChangedEvent,
            (_, args) => changes.Add(Assert.IsType<WclListViewSelectionChangedEventArgs>(args)));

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
    public void RuntimeListViewSupportsOneWaySelectedIndexBinding()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView SelectedIndex="{Binding SelectedIndex}">
                        <ListViewItem Content="A" />
                        <ListViewItem Content="B" />
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new ListViewBindingModel { SelectedIndex = 1 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, native.SelectedIndex);
        model.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeListViewSynchronizesTwoWaySelectedIndexBindingInBothDirections()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <ListView SelectedIndex="{Binding SelectedIndex, Mode=TwoWay}">
                        <ListViewItem Content="A" />
                        <ListViewItem Content="B" />
                    </ListView>
                </StackPanel>
            </Window>
            """;
        var model = new ListViewBindingModel { SelectedIndex = 0 };
        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), model);
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        native.SelectedIndex = 1;
        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, model.SelectedIndex);

        model.SelectedIndex = 0;
        Assert.Equal(0, runtime.SelectedIndex);
        Assert.Equal(0, native.SelectedIndex);
    }

    [Fact]
    public void RuntimeListViewSupportsImplicitSelectedIndexStyleSetter()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <StackPanel.Resources>
                        <Style TargetType="ListView">
                            <Setter Property="SelectedIndex" Value="1" />
                        </Style>
                    </StackPanel.Resources>
                    <ListView>
                        <ListViewItem Content="First" />
                        <ListViewItem Content="Second" />
                    </ListView>
                </StackPanel>
            </Window>
            """;

        var window = new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclRenderPresenter>(window.Content);
        var runtime = Assert.IsAssignableFrom<WclListView>(Assert.Single(presenter.RuntimeRoot.VisualChildren));
        var native = Assert.IsType<Wcl.Controls.WclListView>(Assert.Single(presenter.Children));

        Assert.Equal(1, runtime.SelectedIndex);
        Assert.Equal(1, native.SelectedIndex);
    }

    [Fact]
    public void DirectBuilderSupportsListViewItemsAndSelectionChanged()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView SelectedIndex="0" SelectionMode="Multiple" SelectionChanged="OnSelectionChanged">
                    <ListViewItem Content="North" />
                    <ListViewItem Content="South" />
                </ListView>
            </Window>
            """;
        var resolver = new RecordingResolver();
        var window = new WclRenderBuilder(resolver).BuildWindow(WclXamlParser.Parse(xaml));
        var listView = Assert.IsType<Wcl.Controls.WclListView>(window.Content);

        Assert.Equal(2, listView.Items.Count);
        Assert.Equal(0, listView.SelectedIndex);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Multiple | global::Avalonia.Controls.SelectionMode.Toggle, listView.SelectionMode);
        Assert.Equal("North", Assert.IsAssignableFrom<ListBoxItem>(listView.Items[0]).Content);
        listView.SelectedIndex = 1;
        Assert.Contains("OnSelectionChanged", resolver.InvokedHandlers);
    }

    [Fact]
    public void DirectBuilderSupportsExtendedSelectionMode()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView SelectionMode="Extended">
                    <ListViewItem Content="North" />
                    <ListViewItem Content="South" />
                </ListView>
            </Window>
            """;
        var window = new WclRenderBuilder().BuildWindow(WclXamlParser.Parse(xaml));
        var listView = Assert.IsType<Wcl.Controls.WclListView>(window.Content);

        Assert.True(listView.IsSelectionEnabled);
        Assert.Equal(global::Avalonia.Controls.SelectionMode.Multiple, listView.SelectionMode);
        window.Close();
    }

    [Fact]
    public void RuntimeListViewRejectsInvalidItemsAndSelection()
    {
        const string invalidType = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView><TextBlock Text="Not an item" /></ListView>
            </Window>
            """;
        const string missingContent = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView><ListViewItem /></ListView>
            </Window>
            """;
        const string invalidSelection = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <ListView SelectedIndex="2"><ListViewItem Content="Only" /></ListView>
            </Window>
            """;

        Assert.Throws<WclException>(() => new WclRenderBuilder().BuildRuntimeWindow(WclXamlParser.Parse(invalidType)));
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

    private sealed class GroupedListViewPerson(string name, string department) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _department = department;

        public string Name { get; } = name;

        public string Department
        {
            get => _department;
            set
            {
                if (string.Equals(_department, value, StringComparison.Ordinal)) return;
                _department = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Department)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class GroupedListViewDepartment(string name)
    {
        public string Name { get; } = name;
    }

    private sealed class NestedGroupedListViewPerson(string name, GroupedListViewDepartment department)
        : System.ComponentModel.INotifyPropertyChanged
    {
        private GroupedListViewDepartment _department = department;

        public string Name { get; } = name;

        public GroupedListViewDepartment Department
        {
            get => _department;
            set
            {
                if (ReferenceEquals(_department, value)) return;
                _department = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Department)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class NestedGroupedListViewModel
    {
        public System.Collections.ObjectModel.ObservableCollection<NestedGroupedListViewPerson> Entries { get; } = new();
    }

    private sealed class GroupedListViewModel
    {
        public System.Collections.ObjectModel.ObservableCollection<GroupedListViewPerson> Entries { get; } = new();
    }

    private sealed class VirtualizedListViewModel
    {
        public System.Collections.ObjectModel.ObservableCollection<ListViewPerson> Entries { get; } = new();
    }

    private sealed record ListViewPerson(string Name);

    private sealed class DynamicListViewModel
    {
        public System.Collections.ObjectModel.ObservableCollection<ListViewPerson> Entries { get; } = new();
    }

    private sealed class SelectedIndicesBindingModel : INotifyPropertyChanged
    {
        private IReadOnlyList<int> _selectedIndices = Array.Empty<int>();

        public System.Collections.ObjectModel.ObservableCollection<ListViewPerson> Entries { get; } = new();

        public IReadOnlyList<int> SelectedIndices
        {
            get => _selectedIndices;
            set
            {
                _selectedIndices = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedIndices)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class SelectedItemsBindingModel : INotifyPropertyChanged
    {
        private IReadOnlyList<ListViewPerson> _selectedItems = Array.Empty<ListViewPerson>();

        public System.Collections.ObjectModel.ObservableCollection<ListViewPerson> Entries { get; } = new();

        public IReadOnlyList<ListViewPerson> SelectedItems
        {
            get => _selectedItems;
            set
            {
                _selectedItems = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedItems)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class ListViewBindingModel : INotifyPropertyChanged
    {
        private int _selectedIndex = -1;

        public ObservableCollection<ListViewPerson> Entries { get; } = [];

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
