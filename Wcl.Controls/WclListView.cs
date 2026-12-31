using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using System;
using System.Collections.Generic;

namespace Wcl.Controls;

/// <summary>Avalonia ListBox retaining native list selection, keyboard and item visuals.</summary>
public sealed class WclListView : ListBox
{
    private ScrollViewer? _headerScrollViewer;
    private bool _isSelectionEnabled = true;
    private bool _clearingDisabledSelection;

    public WclListView()
    {
        Classes.Add("wcl-list-view");
        SelectionChanged += OnSelectionChanged;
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

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs args)
    {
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

    /// <summary>Installs a sticky GridView header without adding it to the selectable item collection.</summary>
    public void SetGridViewColumns(IReadOnlyList<(string Header, double? Width)> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        _headerScrollViewer = null;

        if (columns.Count == 0)
        {
            ClearValue(TemplatedControl.TemplateProperty);
            return;
        }

        Template = new FuncControlTemplate<WclListView>((control, _) =>
        {
            Grid.SetIsSharedSizeScope(control, true);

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
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    [!TextBlock.ForegroundProperty] = new TemplateBinding(TemplatedControl.ForegroundProperty)
                };
                Grid.SetColumn(header, index);
                headerGrid.Children.Add(header);
            }

            var headerBorder = new Border
            {
                Padding = new Thickness(12, 8),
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
            var itemsPresenter = new ItemsPresenter { Name = "PART_ItemsPresenter" };
            var itemsScroll = new ScrollViewer
            {
                Name = "PART_ScrollViewer",
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = itemsPresenter
            };

            _headerScrollViewer = headerScroll;
            itemsScroll.PropertyChanged += (_, args) =>
            {
                if (args.Property == ScrollViewer.OffsetProperty && _headerScrollViewer is not null)
                    _headerScrollViewer.Offset = new Vector(itemsScroll.Offset.X, 0);
            };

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
