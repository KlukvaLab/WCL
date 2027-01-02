namespace Wcl.Runtime;

public sealed partial class WclGrid
{
    /// <summary>
    /// Redistributes an Arrange deficit across all tracks, preserving each effective minimum.
    /// Adapted from WinUI CGrid::SetFinalSize and its stable overflow-order helper. Fixed
    /// Pixel definitions enter this pass with their clamped Pixel size as their effective minimum.
    /// </summary>
    private static void RedistributeArrangeOverflow(List<Track> tracks, double available)
    {
        if (tracks.Count == 0 || double.IsPositiveInfinity(available)) return;

        var totalSize = tracks.Sum(track => track.Size);
        var overflow = totalSize - available;
        if (overflow <= WinUiRealEpsilon) return;

        // WinUI uses stable insertion sort by (current size - effective minimum).
        // OrderBy is stable, so equal shrink capacities retain definition order.
        var ordered = tracks
            .OrderBy(track => track.Size - track.EffectiveMinimum)
            .ToArray();
        var sizeToDistribute = -overflow;

        for (var index = 0; index < ordered.Length; index++)
        {
            var track = ordered[index];
            var nextSize = track.Size + sizeToDistribute / (ordered.Length - index);
            nextSize = Math.Max(nextSize, track.EffectiveMinimum);
            nextSize = Math.Min(nextSize, track.Size);
            sizeToDistribute -= nextSize - track.Size;
            track.Size = nextSize;
        }
    }
}
