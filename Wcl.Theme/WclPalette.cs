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
    public static WclPalette For(WclThemeVariant variant) => variant switch
    {
        WclThemeVariant.Light => new(
            "#FFF3F3F3", "#FFFFFFFF", "#FF1A1A1A", "#FF0067C0",
            "#FF005A9E", "#FF004578", "#FFFFFFFF", "#FF8A8A8A", "#FFF8F8F8", "#FFE5E5E5", "#FFE0E0E0",
            "#FF8A8A8A", "#800067C0", "#FFFFFFFF"),
        WclThemeVariant.Dark => new(
            "#FF202020", "#FF2B2B2B", "#FFF4F4F4", "#FF60CDFF",
            "#FF3A8FBF", "#FF246080", "#FF101010", "#FF666666", "#FF353535", "#FF404040", "#FF3A3A3A",
            "#FF888888", "#8060CDFF", "#FF202020"),
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    /// <summary>Returns a palette with the optional system accent replacing only accent-derived tokens.</summary>
    public static WclPalette For(WclThemeVariant variant, Color? systemAccentColor)
    {
        var baseline = For(variant);
        if (systemAccentColor is not { } accent)
            return baseline;

        var hover = ScaleRgb(accent, 0.84d);
        var pressed = ScaleRgb(accent, 0.68d);
        var foreground = GetContrastingForeground(accent);
        var selection = Color.FromArgb(0x80, accent.R, accent.G, accent.B);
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
