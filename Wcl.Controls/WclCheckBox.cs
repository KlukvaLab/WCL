using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>A native Avalonia CheckBox that selects WCL-owned theme styles.</summary>
public sealed class WclCheckBox : CheckBox
{
    /// <summary>Default horizontal space between a CheckBox interaction outline and its row edges.</summary>
    public const double DefaultHorizontalInset = 4;

    protected override Type StyleKeyOverride => typeof(WclCheckBox);
}
