using Avalonia;
using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>A semantic WCL card surface backed by Avalonia's native Border layout.</summary>
public sealed class WclCard : Border
{
    /// <summary>Gets the default inner spacing shared by the WCL runtime and native theme.</summary>
    public static Thickness DefaultPadding { get; } = new(16, 12);

    public WclCard()
    {
        Classes.Add("wcl-card");
        Padding = DefaultPadding;
    }

    protected override Type StyleKeyOverride => typeof(Border);
}
