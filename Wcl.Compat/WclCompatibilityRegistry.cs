using Wcl.IR;

namespace Wcl.Compat;

public enum WclControlKind
{
    Window,
    Grid,
    StackPanel,
    Border,
    ContentPresenter,
    ContentControl,
    TextBlock,
    Button,
    CheckBox,
    ComboBox,
    ComboBoxItem,
    ItemsControl,
    ItemsPresenter,
    ListView,
    ListViewItem,
    ScrollViewer,
    TextBox,
    MenuFlyoutItem,
    ToggleMenuFlyoutItem,
    RadioMenuFlyoutItem,
    MenuFlyoutSubItem,
    MenuFlyoutSeparator
}

public sealed record WclTypeDescriptor(
    string XamlTypeName,
    string WclTypeName,
    WclControlKind Kind,
    IReadOnlySet<string> SupportedProperties,
    IReadOnlySet<string> SupportedEvents);

/// <summary>Explicit, intentionally incomplete mapping between XAML names and WCL types.</summary>
public static class WclCompatibilityRegistry
{
    private static readonly string[] RoutedInputEvents =
    {
        "KeyDown", "KeyUp", "TextInput", "AccessKeyInvoked", "AccessKeyDisplayRequested", "AccessKeyDisplayDismissed",
        "PointerPressed", "PointerReleased", "PointerMoved", "PointerEntered", "PointerExited",
        "PointerCaptureLost", "PointerWheelChanged", "GotFocus", "LostFocus"
    };

    private const string PresentationNamespace =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly IReadOnlyDictionary<string, WclTypeDescriptor> Types =
        new Dictionary<string, WclTypeDescriptor>(StringComparer.Ordinal)
        {
            ["Window"] = Create("Window", "WCL.Window", WclControlKind.Window,
                new[] { "Title", "Content", "Width", "Height", "MinWidth", "MinHeight", "Margin", "Background",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["Grid"] = Create("Grid", "WCL.Grid", WclControlKind.Grid,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Background", "RowSpacing", "ColumnSpacing",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["StackPanel"] = Create("StackPanel", "WCL.StackPanel", WclControlKind.StackPanel,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Background", "Orientation", "Spacing",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["Border"] = Create("Border", "WCL.Border", WclControlKind.Border,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Background", "Content",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin", "Focusable", "TabIndex", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" }),
            ["Card"] = Create("Card", "WCL.Card", WclControlKind.Border,
                new[] { "Width", "Height", "Margin", "Padding", "Background", "BorderBrush", "BorderThickness", "CornerRadius", "Content",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin", "Focusable", "TabIndex", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" }),
            ["ContentPresenter"] = Create("ContentPresenter", "WCL.ContentPresenter", WclControlKind.ContentPresenter,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Content", "HorizontalAlignment", "VerticalAlignment",
                    "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["ContentControl"] = Create("ContentControl", "WCL.ContentControl", WclControlKind.ContentControl,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Content", "HorizontalAlignment", "VerticalAlignment",
                    "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["TextBlock"] = Create("TextBlock", "WCL.TextBlock", WclControlKind.TextBlock,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Foreground", "Text", "Content", "TextWrapping", "FontSize", "FontWeight", "LineHeight",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["Button"] = Create("Button", "WCL.Button", WclControlKind.Button,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Background", "Foreground", "Content",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin", "Flyout", "Focusable", "TabIndex", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
                new[] { "Click" }),
            ["CheckBox"] = Create("CheckBox", "WCL.CheckBox", WclControlKind.CheckBox,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Content", "Foreground", "IsChecked", "IsThreeState",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" },
                new[] { "Click", "Checked", "Unchecked" }),
            ["ComboBox"] = Create("ComboBox", "WCL.ComboBox", WclControlKind.ComboBox,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Foreground", "SelectedIndex", "ItemsSource", "DisplayMemberPath",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" },
                new[] { "SelectionChanged" }),
            ["ComboBoxItem"] = Create("ComboBoxItem", "WCL.ComboBoxItem", WclControlKind.ComboBoxItem,
                new[] { "Content", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "RenderTransform", "RenderTransformOrigin" }),
            ["ItemsControl"] = Create("ItemsControl", "WCL.ItemsControl", WclControlKind.ItemsControl,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Foreground", "ItemsSource", "DisplayMemberPath", "HorizontalAlignment",
                    "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["ItemsPresenter"] = Create("ItemsPresenter", "WCL.ItemsPresenter", WclControlKind.ItemsPresenter,
                new[] { "Style", "Width", "Height", "Margin", "HorizontalAlignment", "VerticalAlignment", "IsEnabled",
                    "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["ListView"] = Create("ListView", "WCL.ListView", WclControlKind.ListView,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "SelectedIndex", "SelectedIndices", "SelectedItems", "SelectionMode", "ItemsSource", "DisplayMemberPath", "GroupMemberPath", "IsVirtualizing", "HorizontalAlignment",
                    "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" },
                new[] { "SelectionChanged" }),
            ["ListViewItem"] = Create("ListViewItem", "WCL.ListViewItem", WclControlKind.ListViewItem,
                new[] { "Content", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "RenderTransform", "RenderTransformOrigin" }),
            ["ScrollViewer"] = Create("ScrollViewer", "WCL.ScrollViewer", WclControlKind.ScrollViewer,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Content", "HorizontalScrollBarVisibility",
                    "VerticalScrollBarVisibility", "BringIntoViewOnFocusChange", "AllowAutoHide", "HorizontalAlignment",
                    "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" }),
            ["MenuFlyoutItem"] = Create("MenuFlyoutItem", "WCL.MenuFlyoutItem", WclControlKind.MenuFlyoutItem,
                new[] { "Text", "Icon", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "KeyboardAcceleratorTextOverride" }, new[] { "Click" }),
            ["ToggleMenuFlyoutItem"] = Create("ToggleMenuFlyoutItem", "WCL.ToggleMenuFlyoutItem", WclControlKind.ToggleMenuFlyoutItem,
                new[] { "Text", "Icon", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "IsChecked", "KeyboardAcceleratorTextOverride" }, new[] { "Click" }),
            ["RadioMenuFlyoutItem"] = Create("RadioMenuFlyoutItem", "WCL.RadioMenuFlyoutItem", WclControlKind.RadioMenuFlyoutItem,
                new[] { "Text", "Icon", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "IsChecked", "GroupName", "KeyboardAcceleratorTextOverride" }, new[] { "Click" }),
            ["MenuFlyoutSubItem"] = Create("MenuFlyoutSubItem", "WCL.MenuFlyoutSubItem", WclControlKind.MenuFlyoutSubItem,
                new[] { "Text", "Icon", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "KeyboardAcceleratorTextOverride" }),
            ["MenuFlyoutSeparator"] = Create("MenuFlyoutSeparator", "WCL.MenuFlyoutSeparator", WclControlKind.MenuFlyoutSeparator,
                Array.Empty<string>()),
            ["TextBox"] = Create("TextBox", "WCL.TextBox", WclControlKind.TextBox,
                new[] { "Style", "Width", "Height", "Margin", "Padding", "Background", "Foreground", "Text", "PlaceholderText", "TextWrapping", "AcceptsReturn", "IsReadOnly", "MaxLength",
                    "HorizontalAlignment", "VerticalAlignment", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Visibility", "RenderTransform", "RenderTransformOrigin" },
                new[] { "TextChanged" })
        };

    public static IReadOnlyCollection<WclTypeDescriptor> SupportedTypes => Types.Values.ToArray();

    public static WclTypeDescriptor Resolve(WclElement element)
    {
        if (!string.Equals(element.NamespaceUri, PresentationNamespace, StringComparison.Ordinal))
        {
            throw new WclException(
                $"The namespace '{element.NamespaceUri}' is not supported by WCL.",
                element.Source);
        }

        if (!Types.TryGetValue(element.TypeName, out var descriptor))
            throw new WclException($"Unsupported XAML element '{element.TypeName}'.", element.Source);

        foreach (var property in element.Properties)
        {
            if (IsSupportedGridAttachedProperty(property.Name) ||
                IsSupportedFocusManagerAttachedProperty(property.Name, descriptor.Kind) ||
                IsSupportedPanelAttachedProperty(property.Name, descriptor.Kind))
                continue;

            if (!descriptor.SupportedProperties.Contains(property.Name))
            {
                throw new WclException(
                    $"Property '{property.Name}' is not supported on '{element.TypeName}'.",
                    property.Source);
            }
        }

        foreach (var propertyElement in element.PropertyElements)
        {
            var isGridDefinitions = descriptor.Kind == WclControlKind.Grid &&
                propertyElement.OwnerType == "Grid" &&
                propertyElement.Name is "RowDefinitions" or "ColumnDefinitions";
            var isResources = propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "Resources";
            var isRenderTransform = propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "RenderTransform" && propertyElement.Items.Count == 1;
            var isButtonFlyout = descriptor.Kind == WclControlKind.Button &&
                propertyElement.OwnerType == "Button" && propertyElement.Name == "Flyout" &&
                propertyElement.Items.Count > 0;
            var isContentTemplate = (descriptor.Kind is WclControlKind.Button or WclControlKind.ContentPresenter or WclControlKind.ContentControl or WclControlKind.Border or WclControlKind.ScrollViewer) &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "ContentTemplate" &&
                propertyElement.DataTemplate is not null;
            var isContentTemplateSelector = (descriptor.Kind is WclControlKind.Button or WclControlKind.ContentPresenter or WclControlKind.ContentControl or WclControlKind.Border or WclControlKind.ScrollViewer) &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "ContentTemplateSelector" &&
                propertyElement.DataTemplateSelector is not null;
            var isGridView = descriptor.Kind == WclControlKind.ListView &&
                propertyElement.OwnerType == "ListView" && propertyElement.Name == "View" &&
                propertyElement.GridView is not null;
            var isItemTemplate = descriptor.Kind is WclControlKind.ItemsControl or WclControlKind.ListView or WclControlKind.ComboBox &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "ItemTemplate" &&
                propertyElement.DataTemplate is not null;
            var isItemTemplateSelector = descriptor.Kind is WclControlKind.ItemsControl or WclControlKind.ListView or WclControlKind.ComboBox &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "ItemTemplateSelector" &&
                propertyElement.DataTemplateSelector is not null;
            var isControlTemplate = descriptor.Kind is WclControlKind.Button or WclControlKind.CheckBox or WclControlKind.ContentControl or WclControlKind.ScrollViewer or WclControlKind.ItemsControl or WclControlKind.ListView &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "Template" &&
                propertyElement.ControlTemplate is not null;
            var isVisualStateGroups = propertyElement.OwnerType == "VisualStateManager" &&
                propertyElement.Name == "VisualStateGroups" &&
                propertyElement.VisualStateGroups is not null;
            var isMenuKeyboardAccelerators =
                (descriptor.Kind is WclControlKind.MenuFlyoutItem or WclControlKind.ToggleMenuFlyoutItem or
                    WclControlKind.RadioMenuFlyoutItem or WclControlKind.MenuFlyoutSubItem) &&
                propertyElement.OwnerType == element.TypeName &&
                propertyElement.Name == "KeyboardAccelerators";
            if (!isGridDefinitions && !isResources && !isRenderTransform && !isContentTemplate && !isContentTemplateSelector &&
                !isItemTemplate && !isItemTemplateSelector && !isGridView && !isControlTemplate &&
                !isVisualStateGroups && !isButtonFlyout && !isMenuKeyboardAccelerators)
            {
                throw new WclException(
                    $"Property element '{propertyElement.OwnerType}.{propertyElement.Name}' is not supported on '{element.TypeName}'.",
                    propertyElement.Source);
            }
        }

        foreach (var xamlEvent in element.Events)
        {
            if (!descriptor.SupportedEvents.Contains(xamlEvent.Name))
            {
                throw new WclException(
                    $"Event '{xamlEvent.Name}' is not supported on '{element.TypeName}'.",
                    xamlEvent.Source);
            }
        }

        return descriptor;
    }

    private static bool IsSupportedGridAttachedProperty(string name) => name is
        "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan";

    private static bool IsSupportedFocusManagerAttachedProperty(string name, WclControlKind kind) =>
        name is "FocusManager.IsFocusScope" or "FocusManager.IsSpatialNavigationOccluder" or
            "AccessKeyManager.AccessKey" or "IsAccessKeyScope" or "AccessKeyScopeOwner" or "KeyTipPlacementMode" or "KeyTipTarget" or "KeyTipHorizontalOffset" or "KeyTipVerticalOffset" or "ExitDisplayModeOnAccessKeyInvoked" && kind is
            WclControlKind.Grid or WclControlKind.StackPanel or WclControlKind.Border or
            WclControlKind.ContentPresenter or WclControlKind.ContentControl or WclControlKind.TextBlock or WclControlKind.Button or
            WclControlKind.CheckBox or WclControlKind.ComboBox or WclControlKind.ItemsControl or
            WclControlKind.ListView or WclControlKind.ScrollViewer or WclControlKind.TextBox;

    private static bool IsSupportedPanelAttachedProperty(string name, WclControlKind kind) =>
        name == "WclPanel.ZIndex" && kind is
            WclControlKind.Grid or WclControlKind.StackPanel or WclControlKind.Border or
            WclControlKind.ContentPresenter or WclControlKind.ContentControl or WclControlKind.TextBlock or WclControlKind.Button or
            WclControlKind.CheckBox or WclControlKind.ComboBox or WclControlKind.ItemsControl or
            WclControlKind.ListView or WclControlKind.ScrollViewer or WclControlKind.TextBox;

    private static WclTypeDescriptor Create(
        string xamlName,
        string wclName,
        WclControlKind kind,
        string[] properties,
        string[]? supportedEvents = null) =>
        new(
            xamlName,
            wclName,
            kind,
            properties.Concat(new[]
            {
                "Focusable",
                "TabIndex",
                "AutomationProperties.Name",
                "AutomationProperties.HelpText",
                "AutomationProperties.AutomationId"
            }).ToHashSet(StringComparer.Ordinal),
            (supportedEvents ?? Array.Empty<string>())
                .Concat(kind is WclControlKind.Window or WclControlKind.ComboBoxItem or WclControlKind.ListViewItem or
                    WclControlKind.MenuFlyoutItem or WclControlKind.ToggleMenuFlyoutItem or WclControlKind.RadioMenuFlyoutItem or
                    WclControlKind.MenuFlyoutSubItem or WclControlKind.MenuFlyoutSeparator
                    ? Array.Empty<string>()
                    : RoutedInputEvents)
                .ToHashSet(StringComparer.Ordinal));
}
