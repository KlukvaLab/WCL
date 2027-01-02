using Avalonia.Controls.Presenters;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using System.Runtime.CompilerServices;
using Wcl.Controls;
using WclResourceDictionary = Wcl.Runtime.WclResourceDictionary;
using WclFontWeight = Wcl.Runtime.WclFontWeight;

namespace Wcl.Theme;

public enum WclThemeVariant
{
    Light,
    Dark
}

/// <summary>
/// WCL-owned theme tokens and first-party control templates. Avalonia supplies the
/// rendering and input primitives; WCL supplies its own Button and CheckBox visuals.
/// </summary>
public static class WclTheme
{
    private static readonly ConditionalWeakTable<Application, WclThemeState> ApplicationThemeStates = new();
    private static readonly FontFamily DefaultFontFamily = FontFamily.Parse("Segoe UI Variable, Segoe UI, Source Sans 3, Open Sans, Noto Sans, Inter, IBM Plex Sans, sans-serif");

    /// <summary>
    /// Backend-neutral public WCL theme resources. Pass this dictionary through the
    /// <c>applicationResources</c> argument of <c>WclRenderBuilder</c> when building Runtime XAML.
    /// It contains public semantic typography and spacing tokens, not application services or private state.
    /// </summary>
    public static WclResourceDictionary RuntimeResources { get; } = CreateRuntimeResources();

    /// <summary>
    /// Creates backend-neutral semantic typography and spacing resources for Runtime XAML at the requested text scale.
    /// Explicit local XAML font values remain explicit and are not rewritten; spacing tokens stay in epx.
    /// </summary>
    public static WclResourceDictionary CreateRuntimeResources(double textScale = 1.0)
    {
        var resources = new WclResourceDictionary();
        foreach (var (name, typography) in WclTypography.GetScaledTypeRamp(textScale))
        {
            var resourcePrefix = $"Wcl.TypeRamp.{name}";
            resources.Add($"{resourcePrefix}.FontSize", typography.FontSize);
            resources.Add($"{resourcePrefix}.LineHeight", typography.LineHeight);
            resources.Add($"{resourcePrefix}.FontWeight", typography.FontWeight.ToString());
        }

        var metrics = WclMetrics.Default;
        resources.Add("Wcl.Spacing.PageInset", metrics.PageInset);
        resources.Add("Wcl.Spacing.PageSection", metrics.PageSectionSpacing);
        resources.Add("Wcl.Spacing.ControlGroup", metrics.ControlGroupSpacing);
        resources.Add("Wcl.Spacing.Control", metrics.ControlSpacing);
        resources.Add("Wcl.Spacing.Label", metrics.LabelSpacing);
        resources.Add("Wcl.Spacing.Inline", metrics.InlineSpacing);
        resources.Add("Wcl.Spacing.CardContent", metrics.CardContentSpacing);
        return resources;
    }

    public static void Apply(Application application, WclThemeVariant variant)
    {
        ArgumentNullException.ThrowIfNull(application);
        _ = WclPalette.For(variant);

        var metrics = WclMetrics.Default;
        application.RequestedThemeVariant =
            variant == WclThemeVariant.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var themeState = ApplicationThemeStates.GetValue(application, static owner => new WclThemeState(owner));
        var typeRamp = WclTypography.GetScaledTypeRamp(themeState.TextScale);
        var bodyTypography = typeRamp["Text"];
        var strongTypography = typeRamp["TextStrong"];
        var bodyFontWeight = ToAvaloniaFontWeight(bodyTypography.FontWeight);
        var strongFontWeight = ToAvaloniaFontWeight(strongTypography.FontWeight);
        var systemAccentColor = themeState.SystemAccentColor;
        themeState.UpdatePalette(
            variant,
            WclPalette.For(variant, systemAccentColor, themeState.HighContrast),
            systemAccentColor);
        var themeStyles = themeState.Styles;

        application.Resources["Wcl.WindowBackground"] = themeState.WindowBackground;
        application.Resources["Wcl.Surface"] = themeState.Surface;
        application.Resources["Wcl.Foreground"] = themeState.Foreground;
        application.Resources["Wcl.PlaceholderForeground"] = themeState.PlaceholderForeground;
        application.Resources["Wcl.Accent"] = themeState.Accent;
        application.Resources["Wcl.AccentHover"] = themeState.AccentHover;
        application.Resources["Wcl.AccentPressed"] = themeState.AccentPressed;
        application.Resources["Wcl.AccentForeground"] = themeState.AccentForeground;
        application.Resources["Wcl.AccentHoverForeground"] = themeState.AccentHoverForeground;
        application.Resources["Wcl.AccentPressedForeground"] = themeState.AccentPressedForeground;
        application.Resources["Wcl.Border"] = themeState.Border;
        application.Resources["Wcl.HoverSurface"] = themeState.HoverSurface;
        application.Resources["Wcl.PressedSurface"] = themeState.PressedSurface;
        application.Resources["Wcl.DisabledSurface"] = themeState.DisabledSurface;
        application.Resources["Wcl.DisabledForeground"] = themeState.DisabledForeground;
        application.Resources["Wcl.DisabledIndicatorForeground"] = themeState.DisabledIndicatorForeground;
        application.Resources["Wcl.Selection"] = themeState.Selection;
        application.Resources["Wcl.SelectionForeground"] = themeState.SelectionForeground;
        application.Resources["Wcl.AccentFocusRing"] = themeState.AccentFocusRing;
        application.Resources["Wcl.HighContrast"] = themeState.HighContrast;
        application.Resources["Wcl.FontFamily"] = themeState.FontFamilyOverride ?? DefaultFontFamily;
        UpdateTypographyResources(application, typeRamp, themeState.TextScale);
        application.Resources["Wcl.ButtonMinHeight"] = metrics.ButtonMinHeight;
        application.Resources["Wcl.ButtonMinWidth"] = metrics.ButtonMinWidth;
        application.Resources["Wcl.ButtonPadding"] = metrics.ButtonPadding;
        application.Resources["Wcl.CheckBoxMinHeight"] = metrics.CheckBoxMinHeight;
        application.Resources["Wcl.CheckBoxMargin"] = metrics.CheckBoxMargin;
        application.Resources["Wcl.CheckBoxOutlineInset"] = metrics.CheckBoxOutlineInset;
        application.Resources["Wcl.Spacing.PageInset"] = metrics.PageInset;
        application.Resources["Wcl.Spacing.PageSection"] = metrics.PageSectionSpacing;
        application.Resources["Wcl.Spacing.ControlGroup"] = metrics.ControlGroupSpacing;
        application.Resources["Wcl.Spacing.Control"] = metrics.ControlSpacing;
        application.Resources["Wcl.Spacing.Label"] = metrics.LabelSpacing;
        application.Resources["Wcl.Spacing.Inline"] = metrics.InlineSpacing;
        application.Resources["Wcl.Spacing.CardContent"] = metrics.CardContentSpacing;
        application.Resources["Wcl.CheckBoxMinWidth"] = metrics.CheckBoxMinWidth;
        application.Resources["Wcl.CheckBoxPadding"] = metrics.CheckBoxPadding;
        application.Resources["Wcl.CheckBoxIndicatorSize"] = metrics.CheckBoxIndicatorSize;
        application.Resources["Wcl.CheckBoxIndicatorCornerRadius"] = metrics.CheckBoxIndicatorCornerRadius;
        application.Resources["Wcl.InputMinHeight"] = metrics.InputMinHeight;
        application.Resources["Wcl.ComboBoxMinWidth"] = metrics.ComboBoxMinWidth;
        application.Resources["Wcl.InputPadding"] = metrics.InputPadding;
        application.Resources["Wcl.TextBoxPadding"] = metrics.TextBoxPadding;
        application.Resources["Wcl.TextBoxFocusedBorderThickness"] = metrics.TextBoxFocusedBorderThickness;
        application.Resources["Wcl.ComboBoxItemMinHeight"] = metrics.ComboBoxItemMinHeight;
        application.Resources["Wcl.ComboBoxItemPadding"] = metrics.ComboBoxItemPadding;
        application.Resources["Wcl.MenuItemMinHeight"] = metrics.MenuItemMinHeight;
        application.Resources["Wcl.MenuItemPadding"] = metrics.MenuItemPadding;
        application.Resources["Wcl.ListGroupHeaderPadding"] = metrics.ListGroupHeaderPadding;
        application.Resources["Wcl.GridViewHeaderPadding"] = metrics.GridViewHeaderPadding;
        application.Resources["Wcl.GridViewHeaderMinHeight"] = metrics.GridViewHeaderMinHeight;
        application.Resources["Wcl.ListViewPadding"] = metrics.ListViewPadding;
        application.Resources["Wcl.ListViewItemMinWidth"] = metrics.ListViewItemMinWidth;
        application.Resources["Wcl.ListViewItemMinHeight"] = metrics.ListViewItemMinHeight;
        application.Resources["Wcl.ListViewItemPadding"] = metrics.ListViewItemPadding;
        application.Resources["Wcl.ListViewItemCornerRadius"] = metrics.ListViewItemCornerRadius;
        application.Resources["Wcl.ListViewItemSelectedBackground"] = themeState.ListViewItemSelectedBackground;
        application.Resources["Wcl.ListViewItemSelectedForeground"] = themeState.ListViewItemSelectedForeground;
        application.Resources["Wcl.ListViewItemSelectedPointerOverBackground"] = themeState.ListViewItemSelectedPointerOverBackground;
        application.Resources["Wcl.ListViewItemSelectedPointerOverForeground"] = themeState.ListViewItemSelectedPointerOverForeground;
        application.Resources["Wcl.ListViewItemSelectedPressedBackground"] = themeState.ListViewItemSelectedPressedBackground;
        application.Resources["Wcl.ListViewItemSelectedPressedForeground"] = themeState.ListViewItemSelectedPressedForeground;
        application.Resources["Wcl.ScrollViewerPadding"] = metrics.ScrollViewerPadding;
        application.Resources["Wcl.ControlCornerRadius"] = metrics.ControlCornerRadius;
        application.Resources["Wcl.ItemCornerRadius"] = metrics.ItemCornerRadius;
        application.Resources["Wcl.OverlayCornerRadius"] = metrics.OverlayCornerRadius;
        application.Resources["Wcl.OverlayElevation"] = metrics.OverlayElevation;
        application.Resources["Wcl.OverlayShadow"] = metrics.OverlayShadow;
        application.Resources["Wcl.ToolTipPadding"] = metrics.ToolTipPadding;
        application.Resources["Wcl.ToolTipCornerRadius"] = metrics.ToolTipCornerRadius;
        application.Resources["Wcl.ToolTipElevation"] = metrics.ToolTipElevation;
        application.Resources["Wcl.ToolTipShadow"] = metrics.ToolTipShadow;
        application.Resources["Wcl.ComboBoxPopupCornerRadius"] = metrics.ComboBoxPopupCornerRadius;
        application.Resources["Wcl.ComboBoxPopupElevation"] = metrics.ComboBoxPopupElevation;
        application.Resources["Wcl.ComboBoxPopupShadow"] = metrics.ComboBoxPopupShadow;
        application.Resources["Wcl.CardPadding"] = metrics.CardPadding;
        application.Resources["Wcl.CardCornerRadius"] = metrics.CardCornerRadius;
        application.Resources["Wcl.CardBorderThickness"] = metrics.CardBorderThickness;
        application.Resources["Wcl.CardElevation"] = metrics.CardElevation;
        application.Resources["Wcl.CardShadow"] = metrics.CardShadow;
        application.Resources["Wcl.BorderThickness"] = metrics.BorderThickness;
        application.Resources["Wcl.FocusBorderThickness"] = metrics.FocusBorderThickness;

        if (!themeState.StylesInitialized)
        {
            // Prefer the Windows UI typeface, then use humanist/UI-focused open fonts
            // before the neutral cross-platform and generic sans-serif fallbacks.
            themeStyles.Add(new Style(selector => selector.OfType<TemplatedControl>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                    new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                    new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBlock>())
            {
                Setters =
                {
                    new Setter(TextBlock.FontFamilyProperty, DefaultFontFamily),
                    new Setter(TextBlock.FontSizeProperty, bodyTypography.FontSize),
                    new Setter(TextBlock.LineHeightProperty, bodyTypography.LineHeight),
                    new Setter(TextBlock.FontWeightProperty, bodyFontWeight)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<FlyoutPresenter>().Class("wcl-flyout-presenter"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                    new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                    new Setter(TemplatedControl.CornerRadiusProperty, metrics.OverlayCornerRadius),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(4)),
                    new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                    new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                    new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight)
                }
            });

            // Tooltips use the same semantic surface/foreground as other transient UI,
            // but keep a quieter frame and a lower elevation than Flyouts.
            themeStyles.Add(new Style(selector => selector.OfType<ToolTip>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.Border),
                    new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                    new Setter(TemplatedControl.PaddingProperty, metrics.ToolTipPadding),
                    new Setter(TemplatedControl.CornerRadiusProperty, metrics.ToolTipCornerRadius),
                    new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                    new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                    new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ToolTip>().Template().OfType<Border>())
            {
                Setters = { new Setter(Border.BoxShadowProperty, metrics.ToolTipShadow) }
            });

            // Card is a semantic WCL surface backed by a native Border. Keep the
            // treatment restrained: palette surface, one outline and a small elevation.
            themeStyles.Add(new Style(selector => selector.OfType<Border>().Class("wcl-card"))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, themeState.Surface),
                    new Setter(Border.BorderBrushProperty, themeState.Border),
                    new Setter(Border.BorderThicknessProperty, metrics.CardBorderThickness),
                    new Setter(Border.CornerRadiusProperty, metrics.CardCornerRadius),
                    new Setter(Border.BoxShadowProperty, metrics.CardShadow)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<Border>().Class("wcl-menu-submenu-presenter"))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, themeState.Surface),
                    new Setter(Border.BorderBrushProperty, themeState.Accent),
                    new Setter(Border.BorderThicknessProperty, metrics.BorderThickness),
                    new Setter(Border.CornerRadiusProperty, metrics.OverlayCornerRadius),
                    new Setter(Border.BoxShadowProperty, metrics.OverlayShadow)
                }
            });

            // The Fluent FlyoutPresenter template wraps its scrollable content in
            // a Border named LayoutRoot. Put the shadow on that surface, not on each
            // menu item, to communicate the popup's elevation as one coherent layer.
            themeStyles.Add(new Style(selector => selector.OfType<FlyoutPresenter>().Class("wcl-flyout-presenter")
                .Template().OfType<Border>().Name("LayoutRoot"))
            {
                Setters =
                {
                    new Setter(Border.BoxShadowProperty, metrics.OverlayShadow)
                }
            });

            // WclButton keeps the WinUI AccentButton state model while using the
            // shared WinUI Button content geometry from Button_themeresources.xaml.
            themeStyles.Add(new Style(selector => selector.OfType<WclButton>())
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinHeightProperty, metrics.ButtonMinHeight),
                new Setter(Layoutable.MinWidthProperty, metrics.ButtonMinWidth),
                new Setter(TemplatedControl.PaddingProperty, metrics.ButtonPadding),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.BackgroundProperty, themeState.Accent),
                new Setter(TemplatedControl.ForegroundProperty, themeState.AccentForeground),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ControlCornerRadius),
                new Setter(TemplatedControl.TemplateProperty, CreateButtonTemplate())
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclButton>().Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.AccentHover),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.AccentHoverForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclButton>().Class(":pressed"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.AccentPressed),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.AccentPressedForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclButton>().Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.AccentFocusRing),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclButton>().Class(":disabled"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground)
            }
            });

            var checkBoxAccent = themeState.Accent;
            themeStyles.Add(new Style(selector => selector.OfType<WclCheckBox>())
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinHeightProperty, metrics.CheckBoxMinHeight),
                new Setter(Layoutable.MinWidthProperty, metrics.CheckBoxMinWidth),
                new Setter(Layoutable.MarginProperty, metrics.CheckBoxMargin),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.PaddingProperty, metrics.CheckBoxPadding),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ControlCornerRadius),
                new Setter(TemplatedControl.TemplateProperty, CreateCheckBoxTemplate(
                    checkBoxAccent,
                    themeState.AccentForeground,
                    themeState.Border,
                    themeState.DisabledForeground,
                    themeState.DisabledIndicatorForeground,
                    metrics))
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclCheckBox>().Class(":pointerover"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface),
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Border)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclCheckBox>().Class(":pressed"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, themeState.PressedSurface),
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclCheckBox>().Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclCheckBox>().Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    // Disabled state belongs to the indicator and text, not a full-width row frame.
                    new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent)
                }
            });

            // Keep Avalonia's ComboBox template, popup placement, scrolling and selection behavior.
            // WCL styles the popup shell and item-container surfaces without replacing the native parts.
            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box"))
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinHeightProperty, metrics.InputMinHeight),
                new Setter(Layoutable.MinWidthProperty, metrics.ComboBoxMinWidth),
                new Setter(TemplatedControl.PaddingProperty, metrics.InputPadding),
                new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Border),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ControlCornerRadius)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box").Class(":pointerover"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box").Class(":pressed"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.PressedSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box").Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box").Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.DisabledForeground)
                }
            });

            // Fluent hosts the drop-down in a native Popup whose Border is named PopupBorder.
            // Target that template descendant so the native popup mechanics remain untouched.
            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box")
                .Template().Descendant().OfType<Border>().Name("PopupBorder"))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, themeState.Surface),
                    new Setter(Border.BorderBrushProperty, themeState.Border),
                    new Setter(Border.BorderThicknessProperty, metrics.BorderThickness),
                    new Setter(Border.CornerRadiusProperty, metrics.ComboBoxPopupCornerRadius),
                    new Setter(Border.BoxShadowProperty, metrics.ComboBoxPopupShadow)
                }
            });

            // WinUI's ComboBox template gives the item collection a small vertical
            // inset inside the popup border. Preserve that spacing on Avalonia's
            // native ItemsPresenter without replacing the popup or scroll mechanics.
            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box")
                .Template().Descendant().OfType<ItemsPresenter>())
            {
                Setters = { new Setter(Layoutable.MarginProperty, metrics.ComboBoxPopupContentMargin) }
            });

            // Keep the popup ScrollViewer transparent so the rounded PopupBorder
            // remains the single painted surface at the drop-down's corners.
            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box")
                .Template().Descendant().OfType<ScrollViewer>())
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent) }
            });

            // The selected-value presenter is an inner ContentControl in Avalonia's Fluent
            // template; ComboBox.Padding alone does not inset this final display field.
            themeStyles.Add(new Style(selector => selector.OfType<ComboBox>().Class("wcl-combo-box")
                .Template().Descendant().OfType<ContentControl>().Name("ContentPresenter"))
            {
                Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, metrics.InputPadding),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Left),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center)
            }
            });

            // ComboBox items live in the native popup, but their visual tokens belong to WCL.
            themeStyles.Add(new Style(selector => selector.OfType<TextBlock>().Class("wcl-menu-flyout-icon"))
            {
                Setters =
            {
                new Setter(TextBlock.FontSizeProperty, 16d),
                new Setter(TextBlock.ForegroundProperty, themeState.Foreground)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<Separator>().Class("wcl-menu-flyout-separator"))
            {
                Setters =
            {
                new Setter(Separator.BackgroundProperty, themeState.Border),
                new Setter(Visual.OpacityProperty, 0.8d),
                new Setter(Layoutable.HeightProperty, 1d),
                new Setter(Layoutable.MarginProperty, new Thickness(8, 4))
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry"))
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinHeightProperty, metrics.MenuItemMinHeight),
                new Setter(TemplatedControl.PaddingProperty, metrics.MenuItemPadding),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ItemCornerRadius)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class(":pointerover"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class(":selected"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class(":pressed"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.PressedSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.DisabledForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<MenuItem>().Class("wcl-menu-flyout-entry").Class("wcl-keyboard-focus"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<Border>().Class("wcl-list-view-group-header-surface"))
            {
                Setters =
            {
                new Setter(Border.PaddingProperty, metrics.ListGroupHeaderPadding),
                new Setter(Border.BackgroundProperty, themeState.WindowBackground),
                new Setter(Border.BorderBrushProperty, themeState.Border),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1))
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBlock>().Class("wcl-list-view-group-label"))
            {
                Setters =
            {
                new Setter(TextBlock.FontSizeProperty, strongTypography.FontSize),
                new Setter(TextBlock.LineHeightProperty, strongTypography.LineHeight),
                new Setter(TextBlock.FontWeightProperty, strongFontWeight),
                new Setter(TextBlock.ForegroundProperty, themeState.Accent)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<Border>().Class("wcl-grid-view-header"))
            {
                Setters =
            {
                new Setter(Border.PaddingProperty, metrics.GridViewHeaderPadding),
                new Setter(Layoutable.MinHeightProperty, metrics.GridViewHeaderMinHeight),
                new Setter(Border.BackgroundProperty, themeState.WindowBackground),
                new Setter(Border.BorderBrushProperty, themeState.Border),
                new Setter(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1))
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBlock>().Class("wcl-grid-view-column-header"))
            {
                Setters =
            {
                new Setter(TextBlock.FontSizeProperty, strongTypography.FontSize),
                new Setter(TextBlock.LineHeightProperty, strongTypography.LineHeight),
                new Setter(TextBlock.FontWeightProperty, strongFontWeight),
                new Setter(TextBlock.ForegroundProperty, themeState.Foreground)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("wcl-combo-box-item"))
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinHeightProperty, metrics.ComboBoxItemMinHeight),
                new Setter(Layoutable.MarginProperty, metrics.ComboBoxItemMargin),
                new Setter(TemplatedControl.PaddingProperty, metrics.ComboBoxItemPadding),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ItemCornerRadius)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("wcl-combo-box-item").Class(":pointerover"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("wcl-combo-box-item").Class(":selected"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, themeState.Selection),
                new Setter(TemplatedControl.ForegroundProperty, themeState.SelectionForeground)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("wcl-combo-box-item").Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<ComboBoxItem>().Class("wcl-combo-box-item").Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.DisabledForeground)
                }
            });

            // ListView keeps Avalonia's virtualization, keyboard navigation and selection model.
            // WCL styles the list surface and its item-container states only.
            themeStyles.Add(new Style(selector => selector.OfType<ListBox>().Class("wcl-list-view"))
            {
                Setters =
            {
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Border),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ControlCornerRadius),
                new Setter(TemplatedControl.PaddingProperty, metrics.ListViewPadding)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item"))
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.TemplateProperty, CreateListViewItemTemplate()),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(Layoutable.MinWidthProperty, metrics.ListViewItemMinWidth),
                new Setter(Layoutable.MinHeightProperty, metrics.ListViewItemMinHeight),
                new Setter(TemplatedControl.PaddingProperty, metrics.ListViewItemPadding),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderBrushProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ListViewItemCornerRadius)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item").Class(":pointerover"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.HoverSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item").Class(":pressed"))
            {
                Setters = { new Setter(TemplatedControl.BackgroundProperty, themeState.PressedSurface) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item").Class(":selected"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.ListViewItemSelectedBackground),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.ListViewItemSelectedForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item")
                .Class(":selected").Class(":pointerover"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.ListViewItemSelectedPointerOverBackground),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.ListViewItemSelectedPointerOverForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item")
                .Class(":selected").Class(":pressed"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.ListViewItemSelectedPressedBackground),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.ListViewItemSelectedPressedForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item").Class(":focus-visible"))
            {
                Setters =
            {
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Accent),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<WclListViewItem>().Class("wcl-list-view-item").Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.DisabledForeground)
                }
            });

            // The native ScrollViewer template remains intact; these values only set its surface.
            themeStyles.Add(new Style(selector => selector.OfType<ScrollViewer>().Class("wcl-scroll-viewer"))
            {
                Setters =
            {
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TemplatedControl.PaddingProperty, metrics.ScrollViewerPadding)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box"))
            {
                Setters =
            {
                new Setter(Control.FocusAdornerProperty, null),
                new Setter(TemplatedControl.FontFamilyProperty, DefaultFontFamily),
                new Setter(TemplatedControl.FontSizeProperty, bodyTypography.FontSize),
                new Setter(TemplatedControl.FontWeightProperty, bodyFontWeight),
                new Setter(TextBox.LineHeightProperty, bodyTypography.LineHeight),
                new Setter(Layoutable.MinHeightProperty, metrics.InputMinHeight),
                new Setter(TemplatedControl.PaddingProperty, metrics.TextBoxPadding),
                new Setter(TemplatedControl.BackgroundProperty, themeState.Surface),
                new Setter(TemplatedControl.ForegroundProperty, themeState.Foreground),
                new Setter(TextBox.PlaceholderForegroundProperty, themeState.PlaceholderForeground),
                new Setter(TemplatedControl.BorderBrushProperty, themeState.Border),
                new Setter(TemplatedControl.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(TemplatedControl.CornerRadiusProperty, metrics.ControlCornerRadius),
                new Setter(TextBox.CaretBrushProperty, themeState.Accent),
                new Setter(TextBox.SelectionBrushProperty, themeState.Selection),
                new Setter(TextBox.SelectionForegroundBrushProperty, themeState.SelectionForeground)
            }
            });

            // Keep Avalonia's editing template and its required TextPresenter/ScrollViewer
            // parts, but replace the visual surface with WCL-owned palette values.
            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box")
                .Template().Descendant().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
            {
                new Setter(Border.BackgroundProperty, themeState.Surface),
                new Setter(Border.BorderBrushProperty, themeState.Border),
                new Setter(Border.BorderThicknessProperty, metrics.BorderThickness),
                new Setter(Border.CornerRadiusProperty, metrics.ControlCornerRadius)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box").Class(":pointerover")
                .Template().Descendant().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
            {
                new Setter(Border.BackgroundProperty, themeState.HoverSurface),
                new Setter(Border.BorderBrushProperty, themeState.Border)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box").Class(":focus")
                .Template().Descendant().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
            {
                new Setter(Border.BackgroundProperty, themeState.Surface),
                new Setter(Border.BorderBrushProperty, themeState.Accent),
                new Setter(Border.BorderThicknessProperty, metrics.TextBoxFocusedBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box").Class(":focus-visible")
                .Template().Descendant().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
            {
                new Setter(Border.BorderBrushProperty, themeState.Accent),
                new Setter(Border.BorderThicknessProperty, metrics.FocusBorderThickness)
            }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box")
                .Template().Descendant().OfType<ScrollViewer>().Name("PART_ScrollViewer"))
            {
                Setters = { new Setter(TemplatedControl.PaddingProperty, metrics.TextBoxPadding) }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box").Class(":disabled"))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(TemplatedControl.ForegroundProperty, themeState.DisabledForeground),
                    new Setter(TextBox.PlaceholderForegroundProperty, themeState.DisabledForeground),
                    new Setter(TemplatedControl.BorderBrushProperty, themeState.DisabledForeground),
                    new Setter(TextBox.CaretBrushProperty, themeState.DisabledForeground)
                }
            });

            themeStyles.Add(new Style(selector => selector.OfType<TextBox>().Class("wcl-text-box").Class(":disabled")
                .Template().Descendant().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, themeState.DisabledSurface),
                    new Setter(Border.BorderBrushProperty, themeState.DisabledForeground)
                }
            });
            themeState.StylesInitialized = true;
        }
    }

    /// <summary>Overrides the WCL font family for all themed text controls in an Application.</summary>
    /// <remarks>Pass null to restore the normal WCL system-font fallback chain. Call on Avalonia's UI thread.</remarks>
    public static void SetFontFamily(Application application, FontFamily? fontFamily)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("Font family updates must run on the Avalonia UI thread.");
        if (!ApplicationThemeStates.TryGetValue(application, out var themeState) || !themeState.StylesInitialized)
            throw new InvalidOperationException("Apply a WCL theme before setting its font family.");

        themeState.SetFontFamily(fontFamily);
        application.Resources["Wcl.FontFamily"] = fontFamily ?? DefaultFontFamily;
    }

    /// <summary>
    /// Scales WCL theme typography, including both font sizes and line heights, for existing and future controls.
    /// Explicit local XAML font values remain unchanged. Trusted Runtime XAML should use
    /// <see cref="CreateRuntimeResources(double)"/> with the same scale.
    /// </summary>
    /// <remarks>Call on Avalonia's UI thread after applying a WCL theme. Valid values are 1.0–2.0.</remarks>
    public static void SetTextScale(Application application, double textScale)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("Text scale updates must run on the Avalonia UI thread.");
        if (!ApplicationThemeStates.TryGetValue(application, out var themeState) || !themeState.StylesInitialized)
            throw new InvalidOperationException("Apply a WCL theme before setting its text scale.");

        var typeRamp = WclTypography.GetScaledTypeRamp(textScale);
        themeState.SetTextScale(textScale, typeRamp);
        UpdateTypographyResources(application, typeRamp, textScale);
    }

    private static void UpdateTypographyResources(
        Application application,
        IReadOnlyDictionary<string, WclTypographyStyle> typeRamp,
        double textScale)
    {
        application.Resources["Wcl.TextScale"] = textScale;
        application.Resources["Wcl.BodyFontSize"] = typeRamp["Text"].FontSize;
        foreach (var (name, typography) in typeRamp)
        {
            var resourcePrefix = $"Wcl.TypeRamp.{name}";
            application.Resources[$"{resourcePrefix}.FontSize"] = typography.FontSize;
            application.Resources[$"{resourcePrefix}.LineHeight"] = typography.LineHeight;
            application.Resources[$"{resourcePrefix}.FontWeight"] = typography.FontWeight.ToString();
        }
    }

    /// <summary>Enables or disables WCL's high-contrast palette without changing the Light/Dark variant.</summary>
    /// <remarks>Call on Avalonia's UI thread after applying a WCL theme. Existing themed controls update in place.</remarks>
    public static void SetHighContrast(Application application, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("High-contrast updates must run on the Avalonia UI thread.");
        if (!ApplicationThemeStates.TryGetValue(application, out var themeState))
            throw new InvalidOperationException("Apply a WCL theme before setting high contrast.");

        themeState.SetHighContrast(enabled);
        application.Resources["Wcl.HighContrast"] = enabled;
    }

    /// <summary>Applies an optional system accent to the existing theme brushes.</summary>
    /// <remarks>Call on Avalonia's UI thread. Passing null restores the built-in theme accent.</remarks>
    public static void SetAccentColor(Application application, Color? systemAccentColor)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException("System accent updates must run on the Avalonia UI thread.");
        if (!ApplicationThemeStates.TryGetValue(application, out var themeState))
            throw new InvalidOperationException("Apply a WCL theme before setting its system accent color.");

        themeState.SetAccentColor(systemAccentColor);
    }

    private static FontWeight ToAvaloniaFontWeight(WclFontWeight weight) => weight switch
    {
        WclFontWeight.Normal => FontWeight.Normal,
        WclFontWeight.Medium => FontWeight.Medium,
        WclFontWeight.SemiBold => FontWeight.SemiBold,
        WclFontWeight.Bold => FontWeight.Bold,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Unsupported WCL font weight.")
    };

    private sealed class WclThemeState
    {
        public WclThemeState(Application application)
        {
            Styles = new Styles();
            application.Styles.Add(Styles);
        }

        public Styles Styles { get; }
        public bool StylesInitialized { get; set; }
        public FontFamily? FontFamilyOverride { get; private set; }
        private readonly List<Style> _fontFamilyOverrideStyles = new();
        private readonly List<Style> _textScaleOverrideStyles = new();
        public double TextScale { get; private set; } = 1.0;
        public SolidColorBrush WindowBackground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush Surface { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush Foreground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush PlaceholderForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush Accent { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentHover { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentPressed { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentHoverForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentPressedForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush Border { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush HoverSurface { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush PressedSurface { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush DisabledSurface { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush DisabledForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush DisabledIndicatorForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush Selection { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush SelectionForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedBackground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedPointerOverBackground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedPointerOverForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedPressedBackground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush ListViewItemSelectedPressedForeground { get; } = new(Color.Parse("#00000000"));
        public SolidColorBrush AccentFocusRing { get; } = new(Color.Parse("#00000000"));

        private WclThemeVariant _variant;
        private Color? _systemAccentColor;

        public Color? SystemAccentColor => _systemAccentColor;
        public bool HighContrast { get; private set; }

        public void SetFontFamily(FontFamily? fontFamily)
        {
            if (Equals(FontFamilyOverride, fontFamily))
                return;

            foreach (var style in _fontFamilyOverrideStyles)
                Styles.Remove(style);
            _fontFamilyOverrideStyles.Clear();
            FontFamilyOverride = fontFamily;

            if (fontFamily is null)
                return;

            void AddFontStyle(Style style)
            {
                Styles.Add(style);
                _fontFamilyOverrideStyles.Add(style);
            }

            static Style FontStyle(Func<Selector?, Selector> selectorFactory, FontFamily family, AvaloniaProperty property) =>
                new(selectorFactory) { Setters = { new Setter(property, family) } };

            // Match the WCL control selectors as well as the generic text selectors.
            // A plain TemplatedControl style is less specific than the WCL control
            // styles and therefore cannot override their font family setter.
            AddFontStyle(FontStyle(selector => selector!.OfType<TemplatedControl>(), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<TextBlock>(), fontFamily, TextBlock.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<WclButton>(), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<WclCheckBox>(), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<ComboBox>().Class("wcl-combo-box"), fontFamily, TemplatedControl.FontFamilyProperty));
            // Fluent's selected-value field is a separate template ContentControl.
            // Update it explicitly so an already-selected label changes immediately.
            AddFontStyle(FontStyle(selector => selector!.OfType<ComboBox>().Class("wcl-combo-box")
                .Template().Descendant().OfType<ContentControl>().Name("ContentPresenter"),
                fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<FlyoutPresenter>().Class("wcl-flyout-presenter"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<ToolTip>(), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<MenuItem>().Class("wcl-menu-flyout-entry"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<ComboBoxItem>().Class("wcl-combo-box-item"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<ListBox>().Class("wcl-list-view"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<WclListViewItem>().Class("wcl-list-view-item"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<ScrollViewer>().Class("wcl-scroll-viewer"), fontFamily, TemplatedControl.FontFamilyProperty));
            AddFontStyle(FontStyle(selector => selector!.OfType<TextBox>().Class("wcl-text-box"), fontFamily, TemplatedControl.FontFamilyProperty));
        }

        public void SetTextScale(double textScale, IReadOnlyDictionary<string, WclTypographyStyle> typeRamp)
        {
            if (TextScale == textScale)
                return;

            foreach (var style in _textScaleOverrideStyles)
                Styles.Remove(style);
            _textScaleOverrideStyles.Clear();
            TextScale = textScale;
            if (textScale == 1.0)
                return;

            void AddScaledStyle(Func<Selector?, Selector> selectorFactory, AvaloniaProperty fontSizeProperty,
                AvaloniaProperty fontWeightProperty, WclTypographyStyle typography,
                AvaloniaProperty? lineHeightProperty = null)
            {
                var style = new Style(selectorFactory);
                style.Setters.Add(new Setter(fontSizeProperty, typography.FontSize));
                style.Setters.Add(new Setter(fontWeightProperty, ToAvaloniaFontWeight(typography.FontWeight)));
                if (lineHeightProperty is not null)
                    style.Setters.Add(new Setter(lineHeightProperty, typography.LineHeight));
                Styles.Add(style);
                _textScaleOverrideStyles.Add(style);
            }

            var body = typeRamp["Text"];
            var strong = typeRamp["TextStrong"];
            AddScaledStyle(selector => selector!.OfType<TemplatedControl>(),
                TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<TextBlock>(),
                TextBlock.FontSizeProperty, TextBlock.FontWeightProperty, body, TextBlock.LineHeightProperty);
            AddScaledStyle(selector => selector!.OfType<WclButton>(), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<WclCheckBox>(), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<ComboBox>().Class("wcl-combo-box"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<FlyoutPresenter>().Class("wcl-flyout-presenter"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<ToolTip>(), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<MenuItem>().Class("wcl-menu-flyout-entry"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<ComboBoxItem>().Class("wcl-combo-box-item"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<ListBox>().Class("wcl-list-view"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<WclListViewItem>().Class("wcl-list-view-item"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<ScrollViewer>().Class("wcl-scroll-viewer"), TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body);
            AddScaledStyle(selector => selector!.OfType<TextBox>().Class("wcl-text-box"),
                TemplatedControl.FontSizeProperty, TemplatedControl.FontWeightProperty, body, TextBox.LineHeightProperty);
            AddScaledStyle(selector => selector!.OfType<TextBlock>().Class("wcl-list-view-group-label"),
                TextBlock.FontSizeProperty, TextBlock.FontWeightProperty, strong, TextBlock.LineHeightProperty);
            AddScaledStyle(selector => selector!.OfType<TextBlock>().Class("wcl-grid-view-column-header"),
                TextBlock.FontSizeProperty, TextBlock.FontWeightProperty, strong, TextBlock.LineHeightProperty);
        }

        public void UpdatePalette(WclThemeVariant variant, WclPalette palette, Color? systemAccentColor)
        {
            _variant = variant;
            _systemAccentColor = systemAccentColor;
            WindowBackground.Color = Color.Parse(palette.WindowBackground);
            Surface.Color = Color.Parse(palette.Surface);
            Foreground.Color = Color.Parse(palette.Foreground);
            PlaceholderForeground.Color = Color.Parse(palette.PlaceholderForeground);
            Border.Color = Color.Parse(palette.Border);
            HoverSurface.Color = Color.Parse(palette.HoverSurface);
            PressedSurface.Color = Color.Parse(palette.PressedSurface);
            DisabledSurface.Color = Color.Parse(palette.DisabledSurface);
            DisabledForeground.Color = Color.Parse(palette.DisabledForeground);
            DisabledIndicatorForeground.Color = WclPalette.GetContrastingForeground(DisabledForeground.Color);
            UpdateAccentBrushes(palette);
            ListViewItemSelectedBackground.Color = HighContrast
                ? Color.Parse(palette.Selection)
                : Color.Parse(palette.HoverSurface);
            ListViewItemSelectedForeground.Color = HighContrast
                ? SelectionForeground.Color
                : Color.Parse(palette.Foreground);
            ListViewItemSelectedPointerOverBackground.Color = HighContrast
                ? Color.Parse(palette.AccentHover)
                : Color.Parse(palette.PressedSurface);
            ListViewItemSelectedPressedBackground.Color = HighContrast
                ? Color.Parse(palette.AccentPressed)
                : Color.Parse(palette.HoverSurface);
            ListViewItemSelectedPointerOverForeground.Color = WclPalette.GetContrastingForeground(
                ListViewItemSelectedPointerOverBackground.Color);
            ListViewItemSelectedPressedForeground.Color = WclPalette.GetContrastingForeground(
                ListViewItemSelectedPressedBackground.Color);
        }

        public void SetAccentColor(Color? systemAccentColor)
        {
            if (_systemAccentColor == systemAccentColor)
                return;

            _systemAccentColor = systemAccentColor;
            UpdatePalette(
                _variant,
                WclPalette.For(_variant, systemAccentColor, HighContrast),
                systemAccentColor);
        }

        public void SetHighContrast(bool enabled)
        {
            if (HighContrast == enabled)
                return;

            HighContrast = enabled;
            UpdatePalette(
                _variant,
                WclPalette.For(_variant, _systemAccentColor, HighContrast),
                _systemAccentColor);
        }

        private void UpdateAccentBrushes(WclPalette palette)
        {
            Accent.Color = Color.Parse(palette.Accent);
            AccentHover.Color = Color.Parse(palette.AccentHover);
            AccentPressed.Color = Color.Parse(palette.AccentPressed);
            AccentForeground.Color = Color.Parse(palette.AccentForeground);
            AccentHoverForeground.Color = WclPalette.GetContrastingForeground(Color.Parse(palette.AccentHover));
            AccentPressedForeground.Color = WclPalette.GetContrastingForeground(Color.Parse(palette.AccentPressed));
            Selection.Color = Color.Parse(palette.Selection);
            SelectionForeground.Color = WclPalette.GetContrastingForeground(
                Composite(Color.Parse(palette.Selection), Color.Parse(palette.Surface)));
            AccentFocusRing.Color = Color.Parse(palette.AccentFocusRing);
        }

        private static Color Composite(Color foreground, Color background)
        {
            var alpha = foreground.A / 255d;
            return Color.FromArgb(
                255,
                (byte)Math.Clamp(Math.Round((foreground.R * alpha) + (background.R * (1 - alpha))), 0, 255),
                (byte)Math.Clamp(Math.Round((foreground.G * alpha) + (background.G * (1 - alpha))), 0, 255),
                (byte)Math.Clamp(Math.Round((foreground.B * alpha) + (background.B * (1 - alpha))), 0, 255));
        }
    }

    private static FuncControlTemplate<WclCheckBox> CreateCheckBoxTemplate(
        IBrush accent,
        IBrush accentForeground,
        IBrush borderBrush,
        IBrush disabledIndicatorBackground,
        IBrush disabledIndicatorForeground,
        WclMetrics metrics) =>
        new((checkBox, nameScope) =>
        {
            var checkmark = new Avalonia.Controls.Shapes.Path
            {
                Name = "PART_Checkmark",
                Data = Geometry.Parse("M 2,8 L 6,12 L 14,3"),
                Stroke = accentForeground,
                StrokeThickness = 1.75,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                Width = 12,
                Height = 12,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0),
                Opacity = 0
            };
            var uncheckedBorder = borderBrush;
            var indicator = new Border
            {
                Name = "PART_Indicator",
                Width = metrics.CheckBoxIndicatorSize,
                Height = metrics.CheckBoxIndicatorSize,
                CornerRadius = metrics.CheckBoxIndicatorCornerRadius,
                BorderThickness = metrics.BorderThickness,
                BorderBrush = uncheckedBorder,
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
                Child = checkmark
            };

            void UpdateCheckVisual(bool showFocusRing = false)
            {
                var isChecked = checkBox.IsChecked == true;
                var isIndeterminate = checkBox.IsChecked is null;
                var isEnabled = checkBox.IsEnabled;
                var hasMark = isChecked || isIndeterminate;
                checkmark.Data = isIndeterminate
                    ? Geometry.Parse("M 3,8 L 13,8")
                    : Geometry.Parse("M 2,8 L 6,12 L 14,3");
                checkmark.Stroke = isEnabled ? accentForeground : disabledIndicatorForeground;
                checkmark.Opacity = hasMark ? 1 : 0;
                indicator.Background = hasMark
                    ? (isEnabled ? accent : disabledIndicatorBackground)
                    : Brushes.Transparent;
                indicator.BorderBrush = !isEnabled
                    ? disabledIndicatorBackground
                    : hasMark || showFocusRing ? accent : uncheckedBorder;
                indicator.BorderThickness = isEnabled && showFocusRing
                    ? metrics.FocusBorderThickness
                    : metrics.BorderThickness;
            }

            checkBox.PropertyChanged += (_, args) =>
            {
                if (args.Property == ToggleButton.IsCheckedProperty || args.Property == InputElement.IsEnabledProperty)
                    UpdateCheckVisual(checkBox.Classes.Contains(":focus-visible"));
            };
            checkBox.GotFocus += (_, args) =>
            {
                var keyboardNavigation = args.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional;
                UpdateCheckVisual(keyboardNavigation);
            };
            checkBox.LostFocus += (_, _) => UpdateCheckVisual();
            UpdateCheckVisual();
            var contentPresenter = new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                [!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty),
                [!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentControl.ContentTemplateProperty),
                [!ContentPresenter.ForegroundProperty] = new TemplateBinding(TemplatedControl.ForegroundProperty),
                [!ContentPresenter.HorizontalAlignmentProperty] = new TemplateBinding(ContentControl.HorizontalContentAlignmentProperty),
                [!ContentPresenter.VerticalAlignmentProperty] = new TemplateBinding(ContentControl.VerticalContentAlignmentProperty)
            };

            var layout = new Grid
            {
                ColumnSpacing = Math.Max(0, checkBox.Padding.Left)
            };
            layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            layout.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            layout.Children.Add(indicator);
            layout.Children.Add(contentPresenter);
            Grid.SetColumn(contentPresenter, 1);

            void UpdateContentSpacing()
            {
                // The horizontal gap is a Grid track gap, not a margin on the
                // presenter. This keeps the text visibly separated from the
                // indicator while centering its line box vertically in the row.
                layout.ColumnSpacing = Math.Max(0, checkBox.Padding.Left);
                contentPresenter.Margin = new Thickness(0, checkBox.Padding.Top,
                    checkBox.Padding.Right, checkBox.Padding.Bottom);
            }

            checkBox.PropertyChanged += (_, args) =>
            {
                if (args.Property == TemplatedControl.PaddingProperty)
                    UpdateContentSpacing();
            };
            UpdateContentSpacing();

            nameScope.Register("PART_Indicator", indicator);
            nameScope.Register("PART_Checkmark", checkmark);
            nameScope.Register("PART_ContentPresenter", contentPresenter);

            // Mirrors WinUI's two-column CheckBox template. WCL places the horizontal
            // inset in Grid.ColumnSpacing so Avalonia cannot collapse it into the
            // indicator column; the text remains vertically centered for this row.
            return new Border
            {
                Name = "PART_Surface",
                Margin = metrics.CheckBoxOutlineInset,
                [!Border.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
                [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
                [!Border.BorderThicknessProperty] = new TemplateBinding(TemplatedControl.BorderThicknessProperty),
                [!Border.CornerRadiusProperty] = new TemplateBinding(TemplatedControl.CornerRadiusProperty),
                Child = layout
            };
        });

    private static FuncControlTemplate<ListBoxItem> CreateListViewItemTemplate() =>
        new((item, _) => new Border
        {
            Name = "PART_Surface",
            [!Border.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
            [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
            [!Border.BorderThicknessProperty] = new TemplateBinding(TemplatedControl.BorderThicknessProperty),
            [!Border.CornerRadiusProperty] = new TemplateBinding(TemplatedControl.CornerRadiusProperty),
            [!Border.PaddingProperty] = new TemplateBinding(TemplatedControl.PaddingProperty),
            Child = new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                [!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty),
                [!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentControl.ContentTemplateProperty),
                [!ContentPresenter.ForegroundProperty] = new TemplateBinding(TemplatedControl.ForegroundProperty),
                [!TemplatedControl.FontFamilyProperty] = new TemplateBinding(TemplatedControl.FontFamilyProperty),
                [!TemplatedControl.FontSizeProperty] = new TemplateBinding(TemplatedControl.FontSizeProperty),
                [!TemplatedControl.FontWeightProperty] = new TemplateBinding(TemplatedControl.FontWeightProperty),
                [!ContentPresenter.HorizontalAlignmentProperty] = new TemplateBinding(ContentControl.HorizontalContentAlignmentProperty),
                [!ContentPresenter.VerticalAlignmentProperty] = new TemplateBinding(ContentControl.VerticalContentAlignmentProperty),
                RecognizesAccessKey = true
            }
        });

    private static FuncControlTemplate<WclButton> CreateButtonTemplate() =>
        new((button, _) => new Border
        {
            Name = "PART_Surface",
            [!Border.BackgroundProperty] = new TemplateBinding(TemplatedControl.BackgroundProperty),
            [!Border.BorderBrushProperty] = new TemplateBinding(TemplatedControl.BorderBrushProperty),
            [!Border.BorderThicknessProperty] = new TemplateBinding(TemplatedControl.BorderThicknessProperty),
            [!Border.CornerRadiusProperty] = new TemplateBinding(TemplatedControl.CornerRadiusProperty),
            [!Border.PaddingProperty] = new TemplateBinding(TemplatedControl.PaddingProperty),
            Child = new ContentPresenter
            {
                Name = "PART_ContentPresenter",
                [!ContentPresenter.ContentProperty] = new TemplateBinding(ContentControl.ContentProperty),
                [!ContentPresenter.ContentTemplateProperty] = new TemplateBinding(ContentControl.ContentTemplateProperty),
                [!ContentPresenter.ForegroundProperty] = new TemplateBinding(TemplatedControl.ForegroundProperty),
                [!ContentPresenter.HorizontalAlignmentProperty] = new TemplateBinding(ContentControl.HorizontalContentAlignmentProperty),
                [!ContentPresenter.VerticalAlignmentProperty] = new TemplateBinding(ContentControl.VerticalContentAlignmentProperty),
                RecognizesAccessKey = true
            }
        });

}
