namespace Wcl.Runtime;

/// <summary>Specifies where a keytip is displayed relative to its target.</summary>
public enum WclKeyTipPlacementMode
{
    Auto = 0,
    Bottom = 1,
    Top = 2,
    Left = 3,
    Right = 4,
    Center = 5,
    Hidden = 6
}

/// <summary>Provides attached access-key metadata and Runtime access-key activation.</summary>
public static class WclAccessKeyManager
{
    /// <summary>Identifies the single-character access key assigned to an element.</summary>
    public static readonly DependencyProperty<string> AccessKeyProperty =
        DependencyProperty<string>.RegisterAttached<FrameworkElement>(
            "AccessKey", new PropertyMetadata<string>(
                string.Empty,
                ValidateAccessKey,
                static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies whether an element defines an independent access-key scope.</summary>
    public static readonly DependencyProperty<bool> IsAccessKeyScopeProperty =
        DependencyProperty<bool>.RegisterAttached<FrameworkElement>(
            "IsAccessKeyScope", new PropertyMetadata<bool>(
                false,
                propertyChanged: static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies the access-key scope used by an element outside that scope's visual subtree.</summary>
    public static readonly DependencyProperty<FrameworkElement?> AccessKeyScopeOwnerProperty =
        DependencyProperty<FrameworkElement?>.RegisterAttached<FrameworkElement>(
            "AccessKeyScopeOwner", new PropertyMetadata<FrameworkElement?>(
                null,
                propertyChanged: static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies the placement mode for an element's access-key keytip.</summary>
    public static readonly DependencyProperty<WclKeyTipPlacementMode> KeyTipPlacementModeProperty =
        DependencyProperty<WclKeyTipPlacementMode>.RegisterAttached<FrameworkElement>(
            "KeyTipPlacementMode", new PropertyMetadata<WclKeyTipPlacementMode>(
                WclKeyTipPlacementMode.Auto,
                static value => Enum.IsDefined(value),
                static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies the element at which an access-key keytip is displayed.</summary>
    public static readonly DependencyProperty<FrameworkElement?> KeyTipTargetProperty =
        DependencyProperty<FrameworkElement?>.RegisterAttached<FrameworkElement>(
            "KeyTipTarget", new PropertyMetadata<FrameworkElement?>(
                null,
                propertyChanged: static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies the horizontal keytip offset in device-independent pixels.</summary>
    public static readonly DependencyProperty<double> KeyTipHorizontalOffsetProperty =
        DependencyProperty<double>.RegisterAttached<FrameworkElement>(
            "KeyTipHorizontalOffset", new PropertyMetadata<double>(0,
                static value => double.IsFinite(value),
                static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies the vertical keytip offset in device-independent pixels.</summary>
    public static readonly DependencyProperty<double> KeyTipVerticalOffsetProperty =
        DependencyProperty<double>.RegisterAttached<FrameworkElement>(
            "KeyTipVerticalOffset", new PropertyMetadata<double>(0,
                static value => double.IsFinite(value),
                static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Identifies whether invoking an access key exits keytip display mode.</summary>
    public static readonly DependencyProperty<bool> ExitDisplayModeOnAccessKeyInvokedProperty =
        DependencyProperty<bool>.RegisterAttached<FrameworkElement>(
            "ExitDisplayModeOnAccessKeyInvoked", new PropertyMetadata<bool>(true,
                propertyChanged: static (target, _, _) => ((FrameworkElement)target).NotifyPresentationStateChanged()));

    /// <summary>Gets the access key assigned to an element, or an empty string.</summary>
    public static string GetAccessKey(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(AccessKeyProperty);
    }

    /// <summary>Assigns a single Unicode text element as the access key for an element.</summary>
    public static void SetAccessKey(FrameworkElement element, string value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(AccessKeyProperty, value?.Trim() ?? string.Empty);
    }

    /// <summary>Gets whether an element defines an independent access-key scope.</summary>
    public static bool GetIsAccessKeyScope(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsAccessKeyScopeProperty);
    }

    /// <summary>Marks or clears an independent access-key scope.</summary>
    public static void SetIsAccessKeyScope(FrameworkElement element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsAccessKeyScopeProperty, value);
    }

    public static WclKeyTipPlacementMode GetKeyTipPlacementMode(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(KeyTipPlacementModeProperty);
    }

    public static void SetKeyTipPlacementMode(FrameworkElement element, WclKeyTipPlacementMode value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(KeyTipPlacementModeProperty, value);
    }

    public static FrameworkElement? GetKeyTipTarget(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(KeyTipTargetProperty);
    }

    public static void SetKeyTipTarget(FrameworkElement element, FrameworkElement? value)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (value is not null) value.VerifyAccess();
        element.SetValue(KeyTipTargetProperty, value);
    }

    public static double GetKeyTipHorizontalOffset(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(KeyTipHorizontalOffsetProperty);
    }

    public static void SetKeyTipHorizontalOffset(FrameworkElement element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(KeyTipHorizontalOffsetProperty, value);
    }

    public static double GetKeyTipVerticalOffset(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(KeyTipVerticalOffsetProperty);
    }

    public static void SetKeyTipVerticalOffset(FrameworkElement element, double value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(KeyTipVerticalOffsetProperty, value);
    }

    public static bool GetExitDisplayModeOnAccessKeyInvoked(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(ExitDisplayModeOnAccessKeyInvokedProperty);
    }

    public static void SetExitDisplayModeOnAccessKeyInvoked(FrameworkElement element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ExitDisplayModeOnAccessKeyInvokedProperty, value);
    }

    /// <summary>Gets the external access-key scope owner assigned to an element.</summary>
    public static FrameworkElement? GetAccessKeyScopeOwner(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var owner = element.GetValue(AccessKeyScopeOwnerProperty);
        return owner is not null && GetIsAccessKeyScope(owner) ? owner : null;
    }

    /// <summary>Associates an element with an independent access-key scope, even across visual subtrees.</summary>
    public static void SetAccessKeyScopeOwner(FrameworkElement element, FrameworkElement? owner)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (owner is not null)
        {
            owner.VerifyAccess();
            if (!GetIsAccessKeyScope(owner))
                throw new ArgumentException("The access-key scope owner must have IsAccessKeyScope set to true.", nameof(owner));
        }
        element.SetValue(AccessKeyScopeOwnerProperty, owner);
    }

    /// <summary>Gets the access-key scope currently active for keyboard input.</summary>
    public static FrameworkElement GetActiveAccessKeyScope(FrameworkElement root, WclFocusManager focusManager)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(focusManager);
        root.VerifyAccess();
        if (!ReferenceEquals(focusManager.Root, root))
            throw new ArgumentException("The focus manager must own the supplied root.", nameof(focusManager));

        var focused = focusManager.FocusedElement;
        for (UIElement? current = focused; current is not null; current = current.Parent)
        {
            if (current is not FrameworkElement frameworkElement)
                continue;
            if (GetAccessKeyScopeOwner(frameworkElement) is { } owner)
                return owner;
            if (GetIsAccessKeyScope(frameworkElement))
                return frameworkElement;
        }

        return focusManager.ActiveFocusScope ?? root;
    }

    /// <summary>
    /// Gets the effective access-key scope for an element. Elements with an explicit
    /// scope owner or nearest access-key scope use that scope; otherwise they use the
    /// active focus scope only when they are inside it.
    /// </summary>
    public static FrameworkElement? GetAccessKeyScopeForElement(
        FrameworkElement element,
        FrameworkElement activeFocusScope)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(activeFocusScope);
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is not FrameworkElement frameworkElement)
                continue;
            if (GetAccessKeyScopeOwner(frameworkElement) is { } owner)
                return owner;
            if (GetIsAccessKeyScope(frameworkElement))
                return frameworkElement;
        }

        return IsDescendantOrSelf(element, activeFocusScope) ? activeFocusScope : null;
    }

    /// <summary>Finds and activates the next eligible matching element in the active access-key scope.</summary>
    /// <remarks>Duplicate keys cycle in visual order. Buttons raise Click; check boxes toggle and raise Click; other focusable controls receive focus.</remarks>
    public static bool TryInvokeAccessKey(FrameworkElement root, string key, WclFocusManager focusManager) =>
        TryInvokeAccessKey(root, key, focusManager, out _);

    public static bool TryInvokeAccessKey(
        FrameworkElement root,
        string key,
        WclFocusManager focusManager,
        out FrameworkElement? invokedTarget)
    {
        invokedTarget = null;
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(focusManager);
        root.VerifyAccess();
        if (!ReferenceEquals(focusManager.Root, root))
            throw new ArgumentException("The focus manager must own the supplied root.", nameof(focusManager));

        var normalizedKey = key.Trim();
        if (!ValidateAccessKey(normalizedKey)) return false;
        var activeFocusScope = focusManager.ActiveFocusScope ?? root;
        var scope = GetActiveAccessKeyScope(root, focusManager);
        var tabStops = focusManager.GetTabStops().ToHashSet();
        var matches = new List<FrameworkElement>();
        Visit(root);
        var match = focusManager.SelectNextAccessKeyTarget(normalizedKey, scope, matches);
        if (match is null) return false;
        invokedTarget = match;

        match.RaiseEvent(new WclRoutedEventArgs(UIElement.AccessKeyInvokedEvent));
        if (match is WclButton button)
        {
            button.RaiseClick();
            return true;
        }
        if (match is WclCheckBox checkBox)
        {
            checkBox.IsChecked = checkBox.IsChecked is not true;
            checkBox.RaiseClick();
            return true;
        }
        return focusManager.TryFocus(match, WclFocusNavigationMethod.Programmatic);

        void Visit(UIElement element)
        {
            if (element is FrameworkElement candidate &&
                ReferenceEquals(GetAccessKeyScopeForElement(candidate, activeFocusScope), scope) &&
                AreAccessKeysEqual(GetAccessKey(candidate), normalizedKey) &&
                candidate.IsEnabled && candidate.Visibility == WclVisibility.Visible &&
                IsEnabledThroughAncestors(candidate) &&
                (candidate is WclButton or WclCheckBox || tabStops.Contains(candidate)))
                matches.Add(candidate);

            foreach (var child in element.VisualChildren)
                Visit(child);
        }
    }

    internal static bool AreAccessKeysEqual(string left, string right) =>
        string.Equals(left, right, StringComparison.CurrentCultureIgnoreCase);

    private static bool IsDescendantOrSelf(UIElement element, UIElement ancestor)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
            if (ReferenceEquals(current, ancestor))
                return true;
        return false;
    }

    private static bool IsEnabledThroughAncestors(FrameworkElement element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
            if (current is FrameworkElement framework &&
                (!framework.IsEnabled || framework.Visibility != WclVisibility.Visible))
                return false;
        return true;
    }

    private static bool ValidateAccessKey(string value)
    {
        if (string.IsNullOrEmpty(value)) return true;
        return System.Globalization.StringInfo.ParseCombiningCharacters(value).Length == 1;
    }
}
