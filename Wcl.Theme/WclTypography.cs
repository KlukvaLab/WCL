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
}
