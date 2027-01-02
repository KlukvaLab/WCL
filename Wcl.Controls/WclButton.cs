using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>A WCL button with a WCL-owned control theme and template.</summary>
public sealed class WclButton : Button
{
    /// <summary>Default WinUI Fluent Button content inset.</summary>
    public static global::Avalonia.Thickness DefaultPadding { get; } = new(11, 5, 11, 6);

    protected override Type StyleKeyOverride => typeof(WclButton);
}
