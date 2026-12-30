namespace Wcl.Runtime;

/// <summary>Modifier keys associated with a keyboard or pointer input event.</summary>
[Flags]
public enum WclKeyModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
    Meta = 8
}

/// <summary>Pointer button associated with a pointer input event.</summary>
public enum WclPointerButton
{
    None,
    Left,
    Right,
    Middle,
    XButton1,
    XButton2
}

/// <summary>Routed keyboard input shared by all presentation backends.</summary>
public sealed class WclKeyEventArgs(
    WclRoutedEvent routedEvent,
    string key,
    WclKeyModifiers modifiers,
    bool isRepeat = false) : WclRoutedEventArgs(routedEvent)
{
    public string Key { get; } = string.IsNullOrWhiteSpace(key)
        ? throw new ArgumentException("A key name is required.", nameof(key))
        : key;
    public WclKeyModifiers Modifiers { get; } = modifiers;
    public bool IsRepeat { get; } = isRepeat;
}

/// <summary>Routed pointer input shared by all presentation backends.</summary>
public sealed class WclPointerEventArgs(
    WclRoutedEvent routedEvent,
    WclPoint position,
    long pointerId,
    WclPointerButton button,
    WclKeyModifiers modifiers,
    WclPoint wheelDelta = default,
    bool isPrimary = true) : WclRoutedEventArgs(routedEvent)
{
    public WclPoint Position { get; } = WclTransformValidation.IsFinite(position)
        ? position
        : throw new ArgumentOutOfRangeException(nameof(position));
    public long PointerId { get; } = pointerId;
    public WclPointerButton Button { get; } = button;
    public WclKeyModifiers Modifiers { get; } = modifiers;
    public WclPoint WheelDelta { get; } = WclTransformValidation.IsFinite(wheelDelta)
        ? wheelDelta
        : throw new ArgumentOutOfRangeException(nameof(wheelDelta));
    public bool IsPrimary { get; } = isPrimary;
}

/// <summary>Routed focus transition reported by the presentation host.</summary>
public sealed class WclFocusRoutedEventArgs(
    WclRoutedEvent routedEvent,
    FrameworkElement? oldFocusedElement,
    FrameworkElement? newFocusedElement) : WclRoutedEventArgs(routedEvent)
{
    public FrameworkElement? OldFocusedElement { get; } = oldFocusedElement;
    public FrameworkElement? NewFocusedElement { get; } = newFocusedElement;
}

/// <summary>Routed text mutation notification from a TextBox.</summary>
public sealed class WclTextChangedEventArgs(
    WclRoutedEvent routedEvent,
    string oldText,
    string newText) : WclRoutedEventArgs(routedEvent)
{
    public string OldText { get; } = oldText;
    public string NewText { get; } = newText;
}


/// <summary>Committed text input (after keyboard layout and input-method processing).</summary>
public sealed class WclTextInputEventArgs(WclRoutedEvent routedEvent, string text) : WclRoutedEventArgs(routedEvent)
{
    public string Text { get; } = text ?? string.Empty;
}
