using Avalonia;
using Avalonia.Controls;

namespace Wcl.Controls;

/// <summary>WCL's TextBox customization point; its native editing template is retained.</summary>
public sealed class WclTextBox : TextBox
{
    /// <summary>Default WinUI Fluent text-control content inset.</summary>
    public static global::Avalonia.Thickness DefaultPadding { get; } = new(10, 5, 6, 6);

    /// <summary>Minimum width, in em units, required before WinUI shows its clear button.</summary>
    public const double ClearButtonMinimumWidthEm = 5;

    public WclTextBox()
    {
        Classes.Add("wcl-text-box");
        SizeChanged += (_, _) => UpdateClearButtonClass();
        PropertyChanged += (_, args) =>
        {
            if (args.Property.Name is nameof(FontSize) or nameof(AcceptsReturn) or nameof(IsReadOnly) or nameof(TextWrapping))
                UpdateClearButtonClass();
        };
        UpdateClearButtonClass();
    }

    protected override Type StyleKeyOverride => typeof(TextBox);

    private void UpdateClearButtonClass()
    {
        // WinUI's CTextBox::CanInvokeDeleteButton requires a minimum 5em viewport,
        // a focused non-empty editor, NoWrap, single-line input and an editable field.
        // Avalonia Fluent supplies the native clear-button template/action for the
        // `clearButton` class; it already handles focus and non-empty Text itself.
        var shouldEnable = Bounds.Width > FontSize * ClearButtonMinimumWidthEm &&
                           TextWrapping == global::Avalonia.Media.TextWrapping.NoWrap &&
                           !AcceptsReturn &&
                           !IsReadOnly;
        var hasClass = Classes.Contains("clearButton");
        if (shouldEnable && !hasClass)
            Classes.Add("clearButton");
        else if (!shouldEnable && hasClass)
            Classes.Remove("clearButton");
    }
}
