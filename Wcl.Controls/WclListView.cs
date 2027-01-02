using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Wcl.Controls;

/// <summary>A non-selectable visual heading inserted before each grouped item range.</summary>
public sealed class WclListViewGroupHeader : ListBoxItem
{
    public WclListViewGroupHeader(string header, int itemCount)
    {
        Header = header ?? throw new ArgumentNullException(nameof(header));
        ItemCount = itemCount;
        IsEnabled = false;
        Focusable = false;
        Classes.Add("wcl-list-view-group-header");
        Content = new Border
        {
            Padding = new Thickness(12, 8),
            Classes = { "wcl-list-view-group-header-surface" },
            Child = new TextBlock
            {
                Text = header,
                FontWeight = FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "wcl-list-view-group-label" }
            }
        };
    }

    public string Header { get; }
    public int ItemCount { get; }
}

/// <summary>Avalonia ListBox retaining native list selection, keyboard, grouping and virtualized item visuals.</summary>
public sealed class WclListView : ListBox
{
    private ScrollViewer? _headerScrollViewer;
    private ScrollViewer? _headerItemsScrollViewer;
    private EventHandler<AvaloniaPropertyChangedEventArgs>? _headerItemsScrollHandler;
    private bool _isSelectionEnabled = true;
    private bool _clearingDisabledSelection;
    private bool _isVirtualizing = true;
    private string? _itemAutomationNamePath;
    private readonly ConditionalWeakTable<ListBoxItem, DerivedAutomationName> _derivedAutomationNames = new();
    private string _groupMemberPath = string.Empty;
    private object?[] _sourceItems = Array.Empty<object?>();
    private IReadOnlyList<int> _nativeIndexToSourceIndex = Array.AsReadOnly(Array.Empty<int>());
    private int[] _sourceIndexToNativeIndex = Array.Empty<int>();
    private bool _rebuildingItems;

    public WclListView()
    {
        Classes.Add("wcl-list-view");
        SelectionChanged += OnSelectionChanged;
        ContainerIndexChanged += OnContainerIndexChanged;
        UpdateItemsPanel();
    }

    /// <summary>Gets or sets whether users and callers can select list items.</summary>
    public bool IsSelectionEnabled
    {
        get
        {
            VerifyAccess();
            return _isSelectionEnabled;
        }
        set
        {
            VerifyAccess();
            if (_isSelectionEnabled == value) return;
            _isSelectionEnabled = value;
            if (!value) ClearSelection();
        }
    }

    /// <summary>Gets or sets whether the item panel virtualizes off-screen containers.</summary>
    public bool IsVirtualizing
    {
        get
        {
            VerifyAccess();
            return _isVirtualizing;
        }
        set
        {
            VerifyAccess();
            if (_isVirtualizing == value) return;
            _isVirtualizing = value;
            UpdateItemsPanel();
        }
    }

    /// <summary>Gets or sets the public property path used to group the current source items.</summary>
    public string GroupMemberPath
    {
        get
        {
            VerifyAccess();
            return _groupMemberPath;
        }
        set
        {
            VerifyAccess();
            value ??= string.Empty;
            ValidatePropertyPath(value, nameof(value));
            if (string.Equals(_groupMemberPath, value, StringComparison.Ordinal)) return;
            var projection = BuildProjection(_sourceItems, value);
            var selected = SelectedSourceIndices;
            _groupMemberPath = value;
            ApplyItemProjection(projection, selected);
        }
    }

    /// <summary>
    /// Sets the public item property path used for generated ListBoxItem automation names.
    /// WCL's Runtime adapter supplies the DisplayMemberPath or first GridView column path.
    /// </summary>
    internal void SetItemAutomationNamePath(string? propertyPath)
    {
        VerifyAccess();
        propertyPath = string.IsNullOrWhiteSpace(propertyPath) ? null : propertyPath.Trim();
        if (propertyPath is not null)
            ValidatePropertyPath(propertyPath, nameof(propertyPath));
        if (string.Equals(_itemAutomationNamePath, propertyPath, StringComparison.Ordinal))
            return;

        _itemAutomationNamePath = propertyPath;
        foreach (var container in GetRealizedContainers())
        {
            var index = IndexFromContainer(container);
            if (index >= 0)
                UpdateContainerAutomationProperties(container, index);
        }
    }

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        UpdateContainerAutomationProperties(container, index);
    }

    private void OnContainerIndexChanged(object? sender, ContainerIndexChangedEventArgs args) =>
        UpdateContainerAutomationProperties(args.Container, args.NewIndex);

    private void UpdateContainerAutomationProperties(Control container, int nativeIndex)
    {
        if (container is not ListBoxItem listItem || nativeIndex < 0 || nativeIndex >= Items.Count)
            return;

        var item = Items[nativeIndex];
        var sourceIndex = SourceIndexFromNativeIndex(nativeIndex);
        var wasDerived = _derivedAutomationNames.TryGetValue(listItem, out var previousDerived);
        var currentName = AutomationProperties.GetName(listItem);
        var stillOwnsName = wasDerived && string.Equals(currentName, previousDerived!.Value, StringComparison.Ordinal);

        if (item is WclListViewGroupHeader || sourceIndex < 0)
        {
            ClearDerivedAutomationName(listItem, stillOwnsName);
            listItem.ClearValue(AutomationProperties.PositionInSetProperty);
            listItem.ClearValue(AutomationProperties.SizeOfSetProperty);
            return;
        }

        if (string.IsNullOrEmpty(_groupMemberPath) && sourceIndex < _sourceItems.Length)
        {
            AutomationProperties.SetPositionInSet(listItem, sourceIndex + 1);
            AutomationProperties.SetSizeOfSet(listItem, _sourceItems.Length);
        }
        else
        {
            listItem.ClearValue(AutomationProperties.PositionInSetProperty);
            listItem.ClearValue(AutomationProperties.SizeOfSetProperty);
        }

        // Explicit WCL ListViewItem containers own their content and automation properties.
        if (item is ListBoxItem || string.IsNullOrWhiteSpace(_itemAutomationNamePath))
        {
            ClearDerivedAutomationName(listItem, stillOwnsName);
            return;
        }

        // Preserve an explicit AutomationProperties.Name supplied by the application.
        if (!stillOwnsName && !string.IsNullOrWhiteSpace(currentName))
        {
            _derivedAutomationNames.Remove(listItem);
            return;
        }

        var accessibleName = ResolveAccessibleItemName(item, _itemAutomationNamePath);
        if (string.IsNullOrWhiteSpace(accessibleName))
        {
            ClearDerivedAutomationName(listItem, stillOwnsName);
            return;
        }

        _derivedAutomationNames.Remove(listItem);
        _derivedAutomationNames.Add(listItem, new DerivedAutomationName(accessibleName));
        AutomationProperties.SetName(listItem, accessibleName);
    }

    private static string ResolveAccessibleItemName(object? item, string propertyPath)
    {
        try
        {
            var value = ResolvePropertyPath(item, propertyPath);
            var text = Convert.ToString(value, CultureInfo.CurrentCulture);
            if (!string.IsNullOrWhiteSpace(text))
                return text;
        }
        catch (Exception)
        {
            // A failed display binding should not make container realization fail as well.
        }

        return item?.ToString() ?? string.Empty;
    }

    private void ClearDerivedAutomationName(ListBoxItem item, bool stillOwnsName)
    {
        if (stillOwnsName)
            item.ClearValue(AutomationProperties.NameProperty);
        _derivedAutomationNames.Remove(item);
    }

    private sealed record DerivedAutomationName(string Value);

    /// <summary>Maps current native item indices to original, flat source indices. Group headers map to -1.</summary>
    public IReadOnlyList<int> NativeIndexToSourceIndex
    {
        get
        {
            VerifyAccess();
            return _nativeIndexToSourceIndex;
        }
    }

    /// <summary>Gets selected indices in the original, flat source collection.</summary>
    public IReadOnlyList<int> SelectedSourceIndices
    {
        get
        {
            VerifyAccess();
            return Array.AsReadOnly(Selection.SelectedIndexes
                .Select(SourceIndexFromNativeIndex)
                .Where(index => index >= 0)
                .Distinct()
                .Order()
                .ToArray());
        }
    }

    /// <summary>Gets or sets the primary selected index in the original, flat source collection.</summary>
    public int SelectedSourceIndex
    {
        get
        {
            VerifyAccess();
            return SourceIndexFromNativeIndex(SelectedIndex);
        }
        set
        {
            VerifyAccess();
            SelectedIndex = NativeIndexForSourceIndex(value);
        }
    }

    /// <summary>Replaces the flat source items and rebuilds grouped native items without changing source-index semantics.</summary>
    public void SetSourceItems(IEnumerable<object?> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        VerifyAccess();
        var replacement = items.ToArray();
        var projection = BuildProjection(replacement, _groupMemberPath);
        var selected = SelectedSourceIndices;
        _sourceItems = replacement;
        ApplyItemProjection(projection, selected);
    }

    /// <summary>Finds the native item index corresponding to a flat source index, or -1 when absent.</summary>
    public int NativeIndexForSourceIndex(int sourceIndex)
    {
        VerifyAccess();
        return sourceIndex >= 0 && sourceIndex < _sourceIndexToNativeIndex.Length
            ? _sourceIndexToNativeIndex[sourceIndex]
            : -1;
    }

    /// <summary>Finds the source index for a native item index, returning -1 for group headers and invalid indices.</summary>
    public int SourceIndexFromNativeIndex(int nativeIndex)
    {
        VerifyAccess();
        return nativeIndex >= 0 && nativeIndex < _nativeIndexToSourceIndex.Count
            ? _nativeIndexToSourceIndex[nativeIndex]
            : -1;
    }

    private void UpdateItemsPanel() => ItemsPanel = new FuncTemplate<Panel?>(() =>
        _isVirtualizing ? new VirtualizingStackPanel() : new StackPanel());

    private static IReadOnlyList<ProjectedItem> BuildProjection(IReadOnlyList<object?> sourceItems, string groupMemberPath)
    {
        var projection = new List<ProjectedItem>(sourceItems.Count + Math.Min(sourceItems.Count, 256));
        if (string.IsNullOrEmpty(groupMemberPath))
        {
            for (var index = 0; index < sourceItems.Count; index++)
                projection.Add(new ProjectedItem(sourceItems[index], index));
            return projection.AsReadOnly();
        }

        foreach (var group in BuildGroups(sourceItems, groupMemberPath))
        {
            projection.Add(new ProjectedItem(new WclListViewGroupHeader(group.Header, group.SourceIndices.Count), -1));
            foreach (var sourceIndex in group.SourceIndices)
                projection.Add(new ProjectedItem(sourceItems[sourceIndex], sourceIndex));
        }
        return projection.AsReadOnly();
    }

    private void ApplyItemProjection(IReadOnlyList<ProjectedItem> projection, IReadOnlyList<int> previouslySelected)
    {
        if (_rebuildingItems) return;
        _rebuildingItems = true;
        try
        {
            Items.Clear();
            var nativeToSource = new int[projection.Count];
            for (var index = 0; index < projection.Count; index++)
            {
                Items.Add(projection[index].Item);
                nativeToSource[index] = projection[index].SourceIndex;
            }
            _nativeIndexToSourceIndex = Array.AsReadOnly(nativeToSource);
            _sourceIndexToNativeIndex = Enumerable.Repeat(-1, _sourceItems.Length).ToArray();
            for (var nativeIndex = 0; nativeIndex < nativeToSource.Length; nativeIndex++)
            {
                var sourceIndex = nativeToSource[nativeIndex];
                if (sourceIndex >= 0 && sourceIndex < _sourceIndexToNativeIndex.Length)
                    _sourceIndexToNativeIndex[sourceIndex] = nativeIndex;
            }

            // Item containers are prepared during Items.Add, before the projection maps above exist.
            // Revisit realized containers once source/native indices have been rebuilt.
            RefreshRealizedContainerAutomationProperties();
            if (previouslySelected.Count == 0) return;

            var nativeSelection = previouslySelected
                .Select(NativeIndexForSourceIndex)
                .Where(index => index >= 0)
                .Distinct()
                .Order()
                .ToArray();
            if (Selection.SingleSelect)
                SelectedIndex = nativeSelection.FirstOrDefault(-1);
            else
            {
                Selection.Clear();
                foreach (var index in nativeSelection) Selection.Select(index);
            }
        }
        finally
        {
            _rebuildingItems = false;
        }
    }

    private void RefreshRealizedContainerAutomationProperties()
    {
        foreach (var container in GetRealizedContainers())
        {
            var index = IndexFromContainer(container);
            if (index >= 0)
                UpdateContainerAutomationProperties(container, index);
        }
    }

    private static IReadOnlyList<GroupProjection> BuildGroups(IReadOnlyList<object?> items, string propertyPath)
    {
        var groups = new List<GroupBuilder>();
        var lookup = new Dictionary<object, GroupBuilder>();
        GroupBuilder? nullGroup = null;
        for (var index = 0; index < items.Count; index++)
        {
            var key = ResolvePropertyPath(items[index], propertyPath);
            GroupBuilder group;
            if (key is null)
            {
                if (nullGroup is null)
                {
                    nullGroup = new GroupBuilder("(null)");
                    groups.Add(nullGroup);
                }
                group = nullGroup;
            }
            else if (!lookup.TryGetValue(key, out group!))
            {
                string header;
                try { header = Convert.ToString(key, CultureInfo.InvariantCulture) ?? string.Empty; }
                catch (Exception) { header = string.Empty; }
                group = new GroupBuilder(header);
                lookup.Add(key, group);
                groups.Add(group);
            }
            group.SourceIndices.Add(index);
        }
        return groups.Select(group => new GroupProjection(group.Header, group.SourceIndices)).ToArray();
    }

    private static object? ResolvePropertyPath(object? item, string propertyPath)
    {
        object? current = item;
        foreach (var segment in propertyPath.Split('.'))
        {
            if (current is null) return null;
            var property = current.GetType().GetProperty(segment, BindingFlags.Instance | BindingFlags.Public);
            if (property?.GetMethod is not { IsPublic: true } || property.GetIndexParameters().Length != 0)
                throw new ArgumentException($"GroupMemberPath '{propertyPath}' cannot resolve public property '{segment}' on '{current.GetType().FullName}'.", nameof(propertyPath));
            try
            {
                current = property.GetValue(current);
            }
            catch (Exception exception)
            {
                throw new ArgumentException($"GroupMemberPath '{propertyPath}' failed while reading '{segment}'.", nameof(propertyPath), exception);
            }
        }
        return current;
    }

    private static void ValidatePropertyPath(string propertyPath, string parameterName)
    {
        var segments = propertyPath.Split('.');
        if (propertyPath.Length > 2_048 || segments.Length > 32 ||
            (propertyPath.Length > 0 && segments.Any(segment => segment.Length == 0)))
            throw new ArgumentException("GroupMemberPath must be a dotted public-property path of at most 2,048 characters and 32 segments.", parameterName);
    }

    private sealed class GroupBuilder(string header)
    {
        public string Header { get; } = header;
        public List<int> SourceIndices { get; } = new();
    }

    private sealed record GroupProjection(string Header, IReadOnlyList<int> SourceIndices);
    private sealed record ProjectedItem(object? Item, int SourceIndex);

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (_rebuildingItems) return;
        if (!_isSelectionEnabled && !_clearingDisabledSelection)
            ClearSelection();
    }

    private void ClearSelection()
    {
        if (_clearingDisabledSelection) return;
        _clearingDisabledSelection = true;
        try
        {
            SelectedIndex = -1;
            SelectedItems?.Clear();
        }
        finally
        {
            _clearingDisabledSelection = false;
        }
    }

    protected override Type StyleKeyOverride => typeof(ListBox);

    /// <summary>Creates a sticky GridView header synchronized with the supplied item scroll viewer.</summary>
    public ScrollViewer CreateGridViewHeader(
        IReadOnlyList<(string Header, double? Width)> columns,
        ScrollViewer itemsScroll)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(itemsScroll);
        VerifyAccess();
        if (columns.Count == 0)
            throw new ArgumentException("At least one GridView column is required.", nameof(columns));

        var headerGrid = new Grid { ColumnSpacing = 12 };
        for (var index = 0; index < columns.Count; index++)
        {
            var column = columns[index];
            var definition = column.Width is { } width
                ? new ColumnDefinition(new GridLength(width, GridUnitType.Pixel))
                : new ColumnDefinition(GridLength.Auto);
            if (column.Width is null)
                definition.SharedSizeGroup = $"WclListViewColumn{index}";
            headerGrid.ColumnDefinitions.Add(definition);

            var header = new TextBlock
            {
                Text = column.Header,
                VerticalAlignment = VerticalAlignment.Center,
                [!TextBlock.ForegroundProperty] = new TemplateBinding(TemplatedControl.ForegroundProperty),
                Classes = { "wcl-grid-view-column-header" }
            };
            Grid.SetColumn(header, index);
            headerGrid.Children.Add(header);
        }

        var headerBorder = new Border
        {
            // The tabular header has its own existing inset, distinct from the
            // WinUI ListViewItem container padding. Keep it aligned to row cells.
            Padding = new Thickness(12, 8),
            MinHeight = WclListViewItem.DefaultMinHeight,
            BorderThickness = new Thickness(0, 0, 0, 1),
            [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
            Child = headerGrid
        };
        headerBorder.Classes.Add("wcl-grid-view-header");

        var headerScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = headerBorder
        };
        DetachGridViewHeaderScrollSync();
        _headerScrollViewer = headerScroll;
        _headerItemsScrollViewer = itemsScroll;
        _headerItemsScrollHandler = (_, args) =>
        {
            if (args.Property == ScrollViewer.OffsetProperty && ReferenceEquals(_headerScrollViewer, headerScroll))
                headerScroll.Offset = new Vector(itemsScroll.Offset.X, 0);
        };
        itemsScroll.PropertyChanged += _headerItemsScrollHandler;
        return headerScroll;
    }

    private void DetachGridViewHeaderScrollSync()
    {
        if (_headerItemsScrollViewer is not null && _headerItemsScrollHandler is not null)
            _headerItemsScrollViewer.PropertyChanged -= _headerItemsScrollHandler;
        _headerItemsScrollViewer = null;
        _headerItemsScrollHandler = null;
        _headerScrollViewer = null;
    }

    /// <summary>Installs a sticky GridView header without adding it to the selectable item collection.</summary>
    public void SetGridViewColumns(IReadOnlyList<(string Header, double? Width)> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        DetachGridViewHeaderScrollSync();

        if (columns.Count == 0)
        {
            ClearValue(TemplatedControl.TemplateProperty);
            return;
        }

        Template = new FuncControlTemplate<WclListView>((control, _) =>
        {
            Grid.SetIsSharedSizeScope(control, true);
            var itemsPresenter = new ItemsPresenter { Name = "PART_ItemsPresenter" };
            var itemsScroll = new ScrollViewer
            {
                Name = "PART_ScrollViewer",
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = itemsPresenter
            };
            var headerScroll = CreateGridViewHeader(columns, itemsScroll);
            var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(headerScroll, 0);
            Grid.SetRow(itemsScroll, 1);
            layout.Children.Add(headerScroll);
            layout.Children.Add(itemsScroll);
            return new Border
            {
                [!Border.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
                [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
                [!Border.BorderThicknessProperty] = new TemplateBinding(TemplatedControl.BorderThicknessProperty),
                [!Border.CornerRadiusProperty] = new TemplateBinding(TemplatedControl.CornerRadiusProperty),
                Child = layout
            };
        });
        ApplyTemplate();
    }
}
