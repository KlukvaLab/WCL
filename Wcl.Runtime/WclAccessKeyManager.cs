namespace Wcl.Runtime;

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

    /// <summary>Finds and activates the next eligible matching element in the active focus scope.</summary>
    /// <remarks>Duplicate keys cycle in visual order. Buttons raise Click; check boxes toggle and raise Click; other focusable controls receive focus.</remarks>
    public static bool TryInvokeAccessKey(FrameworkElement root, string key, WclFocusManager focusManager)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(focusManager);
        root.VerifyAccess();
        if (!ReferenceEquals(focusManager.Root, root))
            throw new ArgumentException("The focus manager must own the supplied root.", nameof(focusManager));

        var normalizedKey = key.Trim();
        if (!ValidateAccessKey(normalizedKey)) return false;
        var scope = focusManager.ActiveFocusScope ?? root;
        var tabStops = focusManager.GetTabStops().ToHashSet();
        var matches = new List<FrameworkElement>();
        Visit(scope);
        var match = focusManager.SelectNextAccessKeyTarget(normalizedKey, scope, matches);
        if (match is null) return false;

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
                string.Equals(GetAccessKey(candidate), normalizedKey, StringComparison.OrdinalIgnoreCase) &&
                candidate.IsEnabled && candidate.Visibility == WclVisibility.Visible &&
                IsEnabledThroughAncestors(candidate) &&
                (candidate is WclButton or WclCheckBox || tabStops.Contains(candidate)))
                matches.Add(candidate);

            foreach (var child in element.VisualChildren)
                Visit(child);
        }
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
