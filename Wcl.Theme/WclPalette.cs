using Avalonia.Media;

namespace Wcl.Theme;

/// <summary>Semantic color tokens shared by WCL control styles.</summary>
public sealed record WclPalette(
    string WindowBackground,
    string Surface,
    string Foreground,
    string Accent,
    string AccentHover,
    string AccentPressed,
    string AccentForeground,
    string Border,
    string HoverSurface,
    string PressedSurface,
    string DisabledSurface,
    string DisabledForeground,
    string Selection,
    string AccentFocusRing)
{
    /// <summary>Secondary text color used by TextBox placeholder and watermark content.</summary>
    public string PlaceholderForeground { get; init; } = "#FF666666";

    public static WclPalette For(WclThemeVariant variant) => variant switch
    {
        WclThemeVariant.Light => new(
            "#FFF3F3F3", "#FFFFFFFF", "#FF1A1A1A", "#FF0067C0",
            "#FF005A9E", "#FF004578", "#FFFFFFFF", "#FF707070", "#FFF8F8F8", "#FFE5E5E5", "#FFE0E0E0",
            "#FF8A8A8A", "#800067C0", "#FFFFFFFF") { PlaceholderForeground = "#FF666666" },
        WclThemeVariant.Dark => new(
            "#FF202020", "#FF2B2B2B", "#FFF4F4F4", "#FF60CDFF",
            "#FF3A8FBF", "#FF246080", "#FF101010", "#FF909090", "#FF353535", "#FF404040", "#FF3A3A3A",
            "#FF888888", "#7060CDFF", "#FF202020") { PlaceholderForeground = "#FFB8B8B8" },
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    /// <summary>
    /// Returns the regular palette with the optional system accent replacing only accent-derived tokens,
    /// or the dedicated high-contrast palette when the host requests increased contrast.
    /// </summary>
    public static WclPalette For(
        WclThemeVariant variant,
        Color? systemAccentColor,
        bool highContrast) =>
        highContrast
            ? ForHighContrast(variant, systemAccentColor)
            : For(variant, systemAccentColor);

    /// <summary>
    /// Creates a high-contrast palette with a monochrome surface/foreground pair and an accent
    /// that remains distinguishable from the surface. An unsuitable system accent is replaced
    /// by a high-contrast variant default.
    /// </summary>
    public static WclPalette ForHighContrast(WclThemeVariant variant, Color? systemAccentColor = null)
    {
        var dark = variant switch
        {
            WclThemeVariant.Light => false,
            WclThemeVariant.Dark => true,
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        var surface = dark ? Colors.Black : Colors.White;
        var foreground = dark ? Colors.White : Colors.Black;
        var fallbackAccent = dark
            ? Color.Parse("#FF00FFFF")
            : Color.Parse("#FF0000AA");
        var accent = systemAccentColor is { } supplied &&
                     ContrastRatio(supplied, surface) >= 3d &&
                     ContrastRatio(GetContrastingForeground(supplied), supplied) >= 4.5d
            ? supplied
            : fallbackAccent;
        var hover = dark ? BlendTowardWhite(accent, 0.20d) : ScaleRgb(accent, 0.82d);
        var pressed = dark ? BlendTowardWhite(accent, 0.40d) : ScaleRgb(accent, 0.68d);

        return new WclPalette(
            WindowBackground: ToHex(surface),
            Surface: ToHex(surface),
            Foreground: ToHex(foreground),
            Accent: ToHex(accent),
            AccentHover: ToHex(hover),
            AccentPressed: ToHex(pressed),
            AccentForeground: ToHex(GetContrastingForeground(accent)),
            Border: ToHex(foreground),
            HoverSurface: dark ? "#FF282828" : "#FFE6E6E6",
            PressedSurface: dark ? "#FF444444" : "#FFCCCCCC",
            DisabledSurface: dark ? "#FF1A1A1A" : "#FFF0F0F0",
            DisabledForeground: dark ? "#FFAAAAAA" : "#FF595959",
            Selection: ToHex(accent),
            AccentFocusRing: ToHex(GetContrastingForeground(accent)))
        {
            PlaceholderForeground = ToHex(foreground)
        };
    }

    /// <summary>Returns a palette with the optional system accent replacing only accent-derived tokens.</summary>
    public static WclPalette For(WclThemeVariant variant, Color? systemAccentColor)
    {
        var baseline = For(variant);
        if (systemAccentColor is not { } accent)
            return baseline;

        var hover = ScaleRgb(accent, 0.84d);
        var pressed = ScaleRgb(accent, 0.68d);
        var foreground = GetContrastingForeground(accent);
        var selection = Color.FromArgb(0x70, accent.R, accent.G, accent.B);
        return baseline with
        {
            Accent = ToHex(accent),
            AccentHover = ToHex(hover),
            AccentPressed = ToHex(pressed),
            AccentForeground = ToHex(foreground),
            Selection = ToHex(selection),
            AccentFocusRing = ToHex(foreground)
        };
    }

    /// <summary>Chooses whichever of black or white provides stronger WCAG contrast.</summary>
    public static Color GetContrastingForeground(Color background)
    {
        var luminance = RelativeLuminance(background);
        var whiteContrast = 1.05d / (luminance + 0.05d);
        var blackContrast = (luminance + 0.05d) / 0.05d;
        return whiteContrast >= blackContrast ? Colors.White : Colors.Black;
    }

    private static Color BlendTowardWhite(Color color, double amount) => Color.FromArgb(
        color.A,
        ToByte(color.R + ((byte.MaxValue - color.R) * amount)),
        ToByte(color.G + ((byte.MaxValue - color.G) * amount)),
        ToByte(color.B + ((byte.MaxValue - color.B) * amount)));

    private static double ContrastRatio(Color first, Color second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05d) / (darker + 0.05d);
    }

    private static Color ScaleRgb(Color color, double factor) => Color.FromArgb(
        color.A,
        ToByte(color.R * factor),
        ToByte(color.G * factor),
        ToByte(color.B * factor));

    private static double RelativeLuminance(Color color)
    {
        static double Linearize(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.04045d
                ? value / 12.92d
                : Math.Pow((value + 0.055d) / 1.055d, 2.4d);
        }

        return (0.2126d * Linearize(color.R)) +
               (0.7152d * Linearize(color.G)) +
               (0.0722d * Linearize(color.B));
    }

    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), byte.MinValue, byte.MaxValue);

    private static string ToHex(Color color) =>
        $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
}
