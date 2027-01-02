using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>WCL's TextBox customization point; its native editing template is retained.</summary>
public sealed class WclTextBox : TextBox
{
    /// <summary>Default WinUI Fluent text-control content inset.</summary>
    public static global::Avalonia.Thickness DefaultPadding { get; } = new(10, 5, 6, 6);

    public WclTextBox() => Classes.Add("wcl-text-box");

    protected override Type StyleKeyOverride => typeof(TextBox);
}
