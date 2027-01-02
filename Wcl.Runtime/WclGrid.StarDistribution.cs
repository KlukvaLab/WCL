namespace Wcl.Runtime;

public sealed partial class WclGrid
{
    // WinUI's XFLOAT epsilon and overflow-safe Star weight ceiling. WCL stores
    // layout values as double but keeps these input semantics for compatibility.
    private const double WinUiRealEpsilon = 1.1920928955078125e-07;
    private const double WinUiStarValueMax = (double)(float.MaxValue / (float)uint.MaxValue - 1f);

    /// <summary>
    /// Resolves weighted Star definitions in stable ascending MaxSize/StarWeight order.
    /// Adapted from microsoft/microsoft-ui-xaml, `Grid.cpp` CGrid::ResolveStar,
    /// CGrid::DistributeStarSpace and SortDefinitionsForStarSizeDistribution.
    /// </summary>
    private static void ResolveStars(List<Track> tracks, double available)
    {
        if (double.IsPositiveInfinity(available)) return;

        var fixedSize = tracks.Where(track => track.EffectiveType != WclGridUnitType.Star)
            .Sum(track => track.EffectiveType == WclGridUnitType.Auto
                ? track.EffectiveMinimum
                : track.Size);
        var starSpace = Math.Max(0, available - fixedSize);

        var stars = tracks
            .Where(track => track.EffectiveType == WclGridUnitType.Star)
            .Select(track =>
            {
                var starWeight = track.Length.Value < WinUiRealEpsilon
                    ? 0
                    : Math.Min(track.Length.Value, WinUiStarValueMax);
                var maximumSize = Math.Min(WinUiStarValueMax,
                    Math.Max(track.EffectiveMinimum, track.Maximum));
                var maxSizePerWeight = starWeight == 0 ? 0 : maximumSize / starWeight;
                return new StarAllocation(track, starWeight, maxSizePerWeight);
            })
            // LINQ OrderBy is stable, matching WinUI's stable insertion sort for ties.
            .OrderBy(allocation => allocation.MaxSizePerWeight)
            .ToArray();

        if (stars.Length == 0) return;

        // Cache suffix sums so each track receives its share of the still-unallocated
        // space, while earlier Max-limited tracks have already been resolved.
        var remainingWeights = new double[stars.Length];
        var totalWeight = 0d;
        for (var index = stars.Length - 1; index >= 0; index--)
        {
            totalWeight += stars[index].Weight;
            remainingWeights[index] = totalWeight;
        }

        var allocatedStarSpace = 0d;
        for (var index = 0; index < stars.Length; index++)
        {
            var allocation = stars[index];
            var track = allocation.Track;
            double resolvedSize;

            if (allocation.Weight == 0)
            {
                resolvedSize = track.EffectiveMinimum;
            }
            else
            {
                var stillAvailable = Math.Max(starSpace - allocatedStarSpace, 0);
                var proportionalShare = stillAvailable * (allocation.Weight / remainingWeights[index]);
                resolvedSize = Math.Max(track.EffectiveMinimum, Math.Min(proportionalShare, track.Maximum));
            }

            track.Size = resolvedSize;
            allocatedStarSpace += resolvedSize;
        }
    }

    private readonly record struct StarAllocation(Track Track, double Weight, double MaxSizePerWeight);
}
