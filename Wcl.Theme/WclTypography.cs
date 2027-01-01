using System.Collections.ObjectModel;

using WclFontWeight = Wcl.Runtime.WclFontWeight;

namespace Wcl.Theme;

/// <summary>One semantic style in the Windows-inspired WCL type ramp.</summary>
public sealed record WclTypographyStyle(double FontSize, double LineHeight, WclFontWeight FontWeight);

/// <summary>
/// Shared WCL type ramp dimensions in device-independent units. The values follow Microsoft's
/// Windows app typography guidance; body copy uses Regular and display hierarchy uses Semibold.
/// </summary>
public static class WclTypography
{
    /// <summary>The minimum supported application text scale. The baseline is always 1.0.</summary>
    public const double MinimumTextScale = 1.0;

    /// <summary>The maximum supported application text scale.</summary>
    public const double MaximumTextScale = 2.0;

    public static IReadOnlyDictionary<string, WclTypographyStyle> TypeRamp { get; } =
        new ReadOnlyDictionary<string, WclTypographyStyle>(new Dictionary<string, WclTypographyStyle>(StringComparer.Ordinal)
        {
            ["Caption"] = new(12, 16, WclFontWeight.Normal),
            ["Text"] = new(14, 20, WclFontWeight.Normal),
            ["TextStrong"] = new(14, 20, WclFontWeight.SemiBold),
            ["BodyLarge"] = new(18, 24, WclFontWeight.Normal),
            ["BodyLargeStrong"] = new(18, 24, WclFontWeight.SemiBold),
            ["Subtitle"] = new(20, 28, WclFontWeight.SemiBold),
            ["Title"] = new(28, 36, WclFontWeight.SemiBold),
            ["TitleLarge"] = new(40, 52, WclFontWeight.SemiBold),
            ["Display"] = new(68, 92, WclFontWeight.SemiBold)
        });

    /// <summary>Returns a read-only type ramp with font sizes and line heights scaled together.</summary>
    public static IReadOnlyDictionary<string, WclTypographyStyle> GetScaledTypeRamp(double textScale)
    {
        if (!double.IsFinite(textScale) || textScale < MinimumTextScale || textScale > MaximumTextScale)
            throw new ArgumentOutOfRangeException(nameof(textScale), textScale,
                $"Text scale must be between {MinimumTextScale} and {MaximumTextScale}.");

        var scaled = new Dictionary<string, WclTypographyStyle>(StringComparer.Ordinal);
        foreach (var (name, style) in TypeRamp)
            scaled.Add(name, style with
            {
                FontSize = style.FontSize * textScale,
                LineHeight = style.LineHeight * textScale
            });

        return new ReadOnlyDictionary<string, WclTypographyStyle>(scaled);
    }
}
