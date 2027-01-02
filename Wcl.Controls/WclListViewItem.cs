using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>Native list item container used by WCL's static ListView subset.</summary>
public sealed class WclListViewItem : ListBoxItem
{
    /// <summary>WinUI ListViewItem minimum width.</summary>
    public const double DefaultMinWidth = 88;

    /// <summary>WinUI ListViewItem minimum height.</summary>
    public const double DefaultMinHeight = 40;

    /// <summary>WinUI ListViewItem horizontal content inset.</summary>
    public static global::Avalonia.Thickness DefaultPadding { get; } = new(16, 0, 12, 0);

    /// <summary>WinUI ListViewItem surface corner radius.</summary>
    public static global::Avalonia.CornerRadius DefaultCornerRadius { get; } = new(4);

    public WclListViewItem() => Classes.Add("wcl-list-view-item");

    protected override Type StyleKeyOverride => typeof(WclListViewItem);
}
