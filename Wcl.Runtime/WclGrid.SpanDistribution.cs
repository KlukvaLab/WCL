namespace Wcl.Runtime;

public sealed partial class WclGrid
{
    /// <summary>
    /// Distributes a spanning child's minimum requirement across the definitions in its range.
    /// Adapted from microsoft/microsoft-ui-xaml, `dxaml/xcp/core/core/elements/Grid.cpp`
    /// (commit 5864dd487cbbdad78e664bd109df0617b40651a0), CGrid::EnsureMinSizeInDefinitionRange
    /// and its span sorting helpers. Preferred-size semantics follow GridDefinitions.h.
    /// The algorithm uses WCL's effective-pixel track state and existing Measure/Arrange ownership.
    /// </summary>
    private static void DistributeSpan(List<Track> tracks, int start, int span, double spacing, double childDesiredSize)
    {
        // The gaps between spanned definitions belong to the Grid, not to the definitions.
        var requestedSize = Math.Max(childDesiredSize - spacing * (span - 1), 0);
        if (requestedSize <= 1e-9) return;

        var range = tracks.Skip(start).Take(span).ToArray();
        var autoDefinitionsCount = 0;
        var rangeMinimumSize = 0d;
        var rangeMaximumSize = 0d;
        var rangePreferredSize = 0d;
        var maximumOfMaximums = 0d;

        foreach (var track in range)
        {
            var effectiveMinimum = track.EffectiveMinimum;
            var preferredSize = track.PreferredSize;
            var maximumSize = Math.Max(track.Maximum, effectiveMinimum);

            rangeMinimumSize += effectiveMinimum;
            rangePreferredSize += preferredSize;
            rangeMaximumSize += maximumSize;
            maximumOfMaximums = Math.Max(maximumOfMaximums, maximumSize);
            track.SizeCache = maximumSize;

            if (track.IsUserAuto) autoDefinitionsCount++;
        }

        if (requestedSize <= rangeMinimumSize)
        {
            // The definitions already satisfy the spanning child's requirement.
            return;
        }

        if (requestedSize <= rangePreferredSize)
        {
            // WinUI keeps Auto tracks tight while a request fits within preferred sizes.
            // Remaining minimum size is assigned to non-Auto tracks in ascending preferred-size order.
            var ordered = SortForPreferredDistribution(range);
            var sizeToDistribute = requestedSize;

            for (var i = 0; i < autoDefinitionsCount; i++)
                sizeToDistribute -= ordered[i].EffectiveMinimum;

            for (var i = autoDefinitionsCount; i < ordered.Length; i++)
            {
                var track = ordered[i];
                var newMinimum = Math.Min(sizeToDistribute / (ordered.Length - i), track.PreferredSize);
                UpdateEffectiveMinimum(track, newMinimum);
                sizeToDistribute -= newMinimum;
                if (sizeToDistribute < 1e-9) break;
            }

            return;
        }

        if (requestedSize <= rangeMaximumSize)
        {
            // Between preferred and maximum, fill non-Auto definitions first, ordered by max size.
            // Auto definitions participate only after non-Auto capacity has been exhausted.
            var ordered = SortForMaximumDistribution(range);
            var sizeToDistribute = requestedSize - rangePreferredSize;
            var nonAutoDefinitionsCount = ordered.Length - autoDefinitionsCount;

            for (var i = 0; i < ordered.Length; i++)
            {
                var track = ordered[i];
                var preferredSize = track.PreferredSize;
                var newMinimum = preferredSize;

                if (i < nonAutoDefinitionsCount)
                    newMinimum += sizeToDistribute / (nonAutoDefinitionsCount - i);
                else
                    newMinimum += sizeToDistribute / (ordered.Length - i);

                newMinimum = Math.Min(newMinimum, track.SizeCache);
                UpdateEffectiveMinimum(track, newMinimum);
                sizeToDistribute -= track.EffectiveMinimum - preferredSize;
                if (sizeToDistribute < 1e-9) break;
            }

            return;
        }

        // The child asks for more than the sum of all declared maxima. WinUI still
        // preserves the spanning minimum: first grow smaller maxima proportionally,
        // then use equal minima once the common maximum is reached.
        var equallyDistributedSize = requestedSize / range.Length;
        if (equallyDistributedSize < maximumOfMaximums && maximumOfMaximums - equallyDistributedSize > 1e-9)
        {
            var totalRemainingSize = maximumOfMaximums * range.Length - rangeMaximumSize;
            var sizeToDistribute = requestedSize - rangeMaximumSize;

            if (double.IsFinite(totalRemainingSize) && totalRemainingSize > 0 &&
                double.IsFinite(sizeToDistribute) && sizeToDistribute > 0)
            {
                foreach (var track in range)
                {
                    var delta = (maximumOfMaximums - track.SizeCache) * sizeToDistribute / totalRemainingSize;
                    UpdateEffectiveMinimum(track, track.SizeCache + delta);
                }
            }
            else
            {
                // Defensive fallback for floating-point edge cases; the source algorithm
                // assumes finite positive values in this branch.
                foreach (var track in range)
                    UpdateEffectiveMinimum(track, equallyDistributedSize);
            }
        }
        else
        {
            foreach (var track in range)
                UpdateEffectiveMinimum(track, equallyDistributedSize);
        }
    }

    private static Track[] SortForPreferredDistribution(Track[] tracks) =>
        tracks.OrderBy(track => track.IsUserAuto ? 0 : 1)
            .ThenBy(track => track.IsUserAuto ? track.EffectiveMinimum : track.PreferredSize)
            .ToArray();

    private static Track[] SortForMaximumDistribution(Track[] tracks) =>
        tracks.OrderBy(track => track.IsUserAuto ? 1 : 0)
            .ThenBy(track => track.SizeCache)
            .ToArray();

    private static void UpdateEffectiveMinimum(Track track, double minimum) =>
        track.EffectiveMinimum = Math.Max(track.EffectiveMinimum, minimum);
}
