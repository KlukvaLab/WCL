using Wcl.Controls;
using Avalonia;
using Avalonia.Media;

namespace Wcl.Theme;

/// <summary>Shared geometry and sizing tokens for WCL's baseline controls.</summary>
public sealed record WclMetrics(
    double ButtonMinHeight,
    double ButtonMinWidth,
    Thickness ButtonPadding,
    double CheckBoxMinHeight,
    Thickness CheckBoxPadding,
    double CheckBoxIndicatorSize,
    CornerRadius CheckBoxIndicatorCornerRadius,
    double InputMinHeight,
    double ComboBoxMinWidth,
    Thickness InputPadding,
    double ComboBoxItemMinHeight,
    Thickness ComboBoxItemPadding,
    double MenuItemMinHeight,
    Thickness MenuItemPadding,
    Thickness ListGroupHeaderPadding,
    Thickness GridViewHeaderPadding,
    Thickness ListViewPadding,
    Thickness ScrollViewerPadding,
    CornerRadius ControlCornerRadius,
    CornerRadius ItemCornerRadius,
    CornerRadius OverlayCornerRadius,
    double OverlayElevation,
    BoxShadows OverlayShadow,
    Thickness BorderThickness,
    Thickness FocusBorderThickness)
{
    /// <summary>Gets the horizontal outer layout margin reserved around a CheckBox row.</summary>
    public Thickness CheckBoxMargin { get; init; } =
        new(WclCheckBox.DefaultHorizontalInset, 0);

    /// <summary>Gets any additional inset applied inside the CheckBox's own visual surface.</summary>
    public Thickness CheckBoxOutlineInset { get; init; } = default;

    /// <summary>Gets the standard inset for a simple page's main content.</summary>
    public double PageInset { get; init; } = 24;

    /// <summary>Gets the gap between major sections on a page.</summary>
    public double PageSectionSpacing { get; init; } = 16;

    /// <summary>Gets the gap between groups of related controls.</summary>
    public double ControlGroupSpacing { get; init; } = 12;

    /// <summary>Gets the standard gap between controls in a group.</summary>
    public double ControlSpacing { get; init; } = 8;

    /// <summary>Gets the compact gap between a label and its associated content.</summary>
    public double LabelSpacing { get; init; } = 4;

    /// <summary>Gets the gap between adjacent controls in a horizontal row.</summary>
    public double InlineSpacing { get; init; } = 10;

    /// <summary>Gets the gap between elements inside a Card content surface.</summary>
    public double CardContentSpacing { get; init; } = 6;

    /// <summary>Gets the minimum width of a CheckBox row, matching the WinUI Fluent baseline.</summary>
    public double CheckBoxMinWidth { get; init; } = 120;

    /// <summary>Gets the inner spacing for short transient tooltip content.</summary>
    public Thickness ToolTipPadding { get; init; } = new(8, 4);

    /// <summary>Gets the corner radius used by transient tooltip surfaces.</summary>
    public CornerRadius ToolTipCornerRadius { get; init; } = new(4);

    /// <summary>Gets the nominal design elevation for tooltip surfaces, in epx.</summary>
    public double ToolTipElevation { get; init; } = 16;

    /// <summary>Gets the restrained shadow used to separate tooltips from their host surface.</summary>
    public BoxShadows ToolTipShadow { get; init; } =
        new(BoxShadow.Parse("0 2 8 0 #40000000"));

    /// <summary>Gets the corner radius used by the native ComboBox drop-down surface.</summary>
    public CornerRadius ComboBoxPopupCornerRadius { get; init; } = new(8);

    /// <summary>Gets the outer spacing around each ComboBox popup item, matching WinUI's item template.</summary>
    public Thickness ComboBoxItemMargin { get; init; } = new(5, 2);

    /// <summary>Gets the vertical inset around the ComboBox popup item collection.</summary>
    public Thickness ComboBoxPopupContentMargin { get; init; } = new(0, 4);

    /// <summary>Gets the nominal design elevation for the ComboBox drop-down surface, in epx.</summary>
    public double ComboBoxPopupElevation { get; init; } = 16;

    /// <summary>Gets the shadow separating the ComboBox drop-down from its host surface.</summary>
    public BoxShadows ComboBoxPopupShadow { get; init; } =
        new(BoxShadow.Parse("0 4 16 0 #55000000"));

    /// <summary>Gets the WinUI-derived inner spacing of TextBox content.</summary>
    public Thickness TextBoxPadding { get; init; } = WclTextBox.DefaultPadding;

    /// <summary>Gets the WinUI focused TextBox border geometry (left, top, right, bottom).</summary>
    public Thickness TextBoxFocusedBorderThickness { get; init; } = new(1, 1, 1, 2);

    /// <summary>Gets the WinUI ListViewItem minimum width.</summary>
    public double ListViewItemMinWidth { get; init; } = WclListViewItem.DefaultMinWidth;

    /// <summary>Gets the WinUI ListViewItem minimum height.</summary>
    public double ListViewItemMinHeight { get; init; } = WclListViewItem.DefaultMinHeight;

    /// <summary>Gets the WinUI ListViewItem content inset.</summary>
    public Thickness ListViewItemPadding { get; init; } = WclListViewItem.DefaultPadding;

    /// <summary>Gets the WinUI ListViewItem surface corner radius.</summary>
    public CornerRadius ListViewItemCornerRadius { get; init; } = WclListViewItem.DefaultCornerRadius;

    /// <summary>Gets the minimum height of the WCL tabular GridView header.</summary>
    public double GridViewHeaderMinHeight { get; init; } = WclListViewItem.DefaultMinHeight;

    /// <summary>Gets the default inner spacing of a WCL Card surface.</summary>
    public Thickness CardPadding { get; init; } = WclCard.DefaultPadding;

    /// <summary>Gets the corner radius used by WCL Card surfaces.</summary>
    public CornerRadius CardCornerRadius { get; init; } = new(8);

    /// <summary>Gets the border thickness used by WCL Card surfaces.</summary>
    public Thickness CardBorderThickness { get; init; } = new(1);

    /// <summary>Gets the nominal design elevation for Card surfaces, in epx.</summary>
    public double CardElevation { get; init; } = 8;

    /// <summary>Gets the restrained shadow used to separate Card surfaces from the page.</summary>
    public BoxShadows CardShadow { get; init; } =
        new(BoxShadow.Parse("0 2 8 0 #33000000"));

    /// <summary>The initial Fluent-inspired geometry shared by light and dark themes.</summary>
    public static WclMetrics Default { get; } = new(
        ButtonMinHeight: 32,
        ButtonMinWidth: 80,
        ButtonPadding: WclButton.DefaultPadding,
        CheckBoxMinHeight: 32,
        CheckBoxPadding: new Thickness(WclCheckBox.DefaultContentSpacing, 0, 0, 0),
        CheckBoxIndicatorSize: 20,
        CheckBoxIndicatorCornerRadius: new CornerRadius(3),
        InputMinHeight: 32,
        ComboBoxMinWidth: 120,
        InputPadding: new Thickness(12, 8),
        ComboBoxItemMinHeight: 32,
        ComboBoxItemPadding: new Thickness(11, 5, 11, 7),
        MenuItemMinHeight: 32,
        MenuItemPadding: new Thickness(12, 6),
        ListGroupHeaderPadding: new Thickness(12, 8),
        // The WCL tabular GridView header is a separate table primitive. Keep its
        // established inset so it remains aligned with the existing data-cell grid.
        GridViewHeaderPadding: new Thickness(12, 8),
        ListViewPadding: new Thickness(4),
        // Reserve a stable right-side content gutter so overlay-style scrollbars do not
        // visually collide with the final column of text or controls.
        ScrollViewerPadding: new Thickness(12, 10, 28, 10),
        ControlCornerRadius: new CornerRadius(4),
        ItemCornerRadius: new CornerRadius(3),
        OverlayCornerRadius: new CornerRadius(8),
        // Microsoft documents Flyout elevation as 32 epx. Avalonia has no Z-depth
        // surface primitive, so this restrained drop shadow approximates that layer.
        OverlayElevation: 32,
        OverlayShadow: new BoxShadows(BoxShadow.Parse("0 8 24 0 #55000000")),
        BorderThickness: new Thickness(1),
        FocusBorderThickness: new Thickness(2));
}
