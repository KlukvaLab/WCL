namespace Wcl.Runtime;

/// <summary>Stack direction for <see cref="WclStackPanel"/>.</summary>
public enum WclOrientation
{
    /// <summary>Children are arranged from top to bottom.</summary>
    Vertical,
    /// <summary>Children are arranged from left to right.</summary>
    Horizontal
}

/// <summary>A framework-independent linear panel with WinUI-like stack semantics.</summary>
public sealed class WclStackPanel : WclPanel
{
    private WclOrientation _orientation;
    private double _spacing;

    /// <summary>Gets or sets the direction in which children are laid out.</summary>
    public WclOrientation Orientation
    {
        get { VerifyAccess(); return _orientation; }
        set
        {
            VerifyAccess();
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            if (_orientation == value) return;
            _orientation = value;
            InvalidateMeasure();
        }
    }

    /// <summary>Gets or sets the non-negative gap inserted between participating children.</summary>
    public double Spacing
    {
        get { VerifyAccess(); return _spacing; }
        set
        {
            VerifyAccess();
            if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (_spacing.Equals(value)) return;
            _spacing = value;
            InvalidateMeasure();
        }
    }

    /// <inheritdoc />
    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        var main = 0d;
        var cross = 0d;
        var visibleCount = 0;
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            child.Measure(Orientation == WclOrientation.Vertical
                ? new WclSize(availableSize.Width, double.PositiveInfinity)
                : new WclSize(double.PositiveInfinity, availableSize.Height));
            if (child.Visibility == WclVisibility.Collapsed) continue;

            main += Orientation == WclOrientation.Vertical ? child.DesiredSize.Height : child.DesiredSize.Width;
            cross = Math.Max(cross, Orientation == WclOrientation.Vertical ? child.DesiredSize.Width : child.DesiredSize.Height);
            visibleCount++;
        }

        if (visibleCount > 1) main += Spacing * (visibleCount - 1);
        return Orientation == WclOrientation.Vertical ? new WclSize(cross, main) : new WclSize(main, cross);
    }

    /// <inheritdoc />
    protected override void ArrangeOverride(WclSize finalSize)
    {
        var offset = 0d;
        var origin = ContentRect;
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            if (child.Visibility == WclVisibility.Collapsed)
            {
                child.Arrange(new WclRect(origin.X, origin.Y, 0, 0));
                continue;
            }

            var mainSize = Orientation == WclOrientation.Vertical ? child.DesiredSize.Height : child.DesiredSize.Width;
            // Adapted from WinUI CStackPanel::ArrangeOverride: do not shrink a child's
            // cross-axis slot below its measured desire when the panel was measured
            // with an unbounded cross-axis constraint (for example, in a ScrollViewer).
            var crossSize = Orientation == WclOrientation.Vertical
                ? Math.Max(origin.Width, child.DesiredSize.Width)
                : Math.Max(origin.Height, child.DesiredSize.Height);
            var slot = Orientation == WclOrientation.Vertical
                ? new WclRect(origin.X, origin.Y + offset, crossSize, mainSize)
                : new WclRect(origin.X + offset, origin.Y, mainSize, crossSize);
            child.Arrange(slot);
            offset += mainSize + Spacing;
        }
    }
}
