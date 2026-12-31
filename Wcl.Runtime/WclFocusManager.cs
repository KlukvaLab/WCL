namespace Wcl.Runtime;

/// <summary>Specifies the direction used when moving between Runtime tab stops.</summary>
public enum WclFocusNavigationDirection
{
    /// <summary>Move to the next tab stop, wrapping from the last to the first.</summary>
    Next,
    /// <summary>Move to the previous tab stop, wrapping from the first to the last.</summary>
    Previous,
    /// <summary>Move to the nearest eligible element above the current element.</summary>
    Up,
    /// <summary>Move to the nearest eligible element below the current element.</summary>
    Down,
    /// <summary>Move to the nearest eligible element to the left of the current element.</summary>
    Left,
    /// <summary>Move to the nearest eligible element to the right of the current element.</summary>
    Right
}

/// <summary>Describes why Runtime focus is being transferred.</summary>
public enum WclFocusNavigationMethod
{
    /// <summary>Focus was requested directly by application code.</summary>
    Programmatic,
    /// <summary>Focus is moving through keyboard Tab / Shift+Tab navigation.</summary>
    Tab,
    /// <summary>Focus is moving through directional keyboard navigation.</summary>
    Directional,
    /// <summary>Focus is being assigned as a result of pointer interaction.</summary>
    Pointer
}

/// <summary>Provides the platform operation used to focus a Runtime element.</summary>
public interface IWclFocusHost
{
    /// <summary>Attempts to give native focus to the supplied Runtime element for the specified reason.</summary>
    bool TryFocus(FrameworkElement element, WclFocusNavigationMethod method);

    /// <summary>Asks the platform to clear its current focus.</summary>
    void ClearFocus();
}

/// <summary>Describes a change to the focused Runtime element.</summary>
public sealed class WclFocusedElementChangedEventArgs(
    FrameworkElement? oldElement,
    FrameworkElement? newElement) : EventArgs
{
    /// <summary>Gets the previously focused element, or null.</summary>
    public FrameworkElement? OldElement { get; } = oldElement;

    /// <summary>Gets the newly focused element, or null.</summary>
    public FrameworkElement? NewElement { get; } = newElement;
}

/// <summary>
/// Owns tab-stop discovery and focus traversal for one Runtime visual subtree.
/// The backend supplies only the operation that transfers native focus; ordering,
/// eligibility and wraparound are determined by the Runtime tree.
/// </summary>
public sealed class WclFocusManager : IDisposable
{
    /// <summary>Identifies the attached flag that marks a FrameworkElement as a logical focus scope.</summary>
    public static readonly DependencyProperty<bool> IsFocusScopeProperty =
        DependencyProperty<bool>.RegisterAttached<FrameworkElement>(
            "IsFocusScope", new PropertyMetadata<bool>(false, propertyChanged: OnIsFocusScopeChanged));

    /// <summary>
    /// Identifies an element whose entire arranged rectangle is guaranteed by the
    /// application to be painted fully opaque. This explicit contract allows spatial
    /// navigation to ignore candidates completely covered by that element.
    /// </summary>
    public static readonly DependencyProperty<bool> IsSpatialNavigationOccluderProperty =
        DependencyProperty<bool>.RegisterAttached<FrameworkElement>(
            "IsSpatialNavigationOccluder", new PropertyMetadata<bool>(false,
                propertyChanged: OnSpatialNavigationOccluderChanged));

    private readonly FrameworkElement _root;
    private readonly IWclFocusHost? _focusHost;
    private readonly HashSet<FrameworkElement> _observed = new();
    private readonly Dictionary<FrameworkElement, FrameworkElement> _focusedElementsByScope = new();
    private FrameworkElement? _focusedElement;
    private string? _lastInvokedAccessKey;
    private WeakReference<FrameworkElement>? _lastAccessKeyScope;
    private WeakReference<FrameworkElement>? _lastAccessKeyTarget;
    private bool _synchronizingFocusState;
    private bool _disposed;
    private EventHandler<WclFocusedElementChangedEventArgs>? _focusedElementChanged;

    /// <summary>Gets whether the supplied element is a logical focus scope.</summary>
    public static bool GetIsFocusScope(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsFocusScopeProperty);
    }

    /// <summary>Marks or clears a logical focus scope on the supplied element.</summary>
    public static void SetIsFocusScope(FrameworkElement element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsFocusScopeProperty, value);
    }

    /// <summary>Gets whether the element declares a fully opaque rectangular visual surface.</summary>
    public static bool GetIsSpatialNavigationOccluder(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(IsSpatialNavigationOccluderProperty);
    }

    /// <summary>Declares whether the element's entire arranged rectangle is fully opaque.</summary>
    /// <remarks>The caller is responsible for ensuring the element really paints every point in that rectangle opaquely.</remarks>
    public static void SetIsSpatialNavigationOccluder(FrameworkElement element, bool value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(IsSpatialNavigationOccluderProperty, value);
    }

    private static void OnSpatialNavigationOccluderChanged(DependencyObject target, bool oldValue, bool newValue)
    {
        if (target is FrameworkElement element)
            element.NotifyPresentationStateChanged();
    }

    private static void OnIsFocusScopeChanged(DependencyObject target, bool oldValue, bool newValue)
    {
        if (target is FrameworkElement element)
            element.NotifyFocusScopeChanged();
    }

    /// <summary>Creates a focus manager for the supplied Runtime subtree.</summary>
    public WclFocusManager(FrameworkElement root, IWclFocusHost? focusHost = null)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _root.VerifyAccess();
        _focusHost = focusHost;
        _root.LayoutInvalidated += OnRootLayoutInvalidated;
        RefreshObservedElements();
        SynchronizeFromRuntimeState();
    }

    /// <summary>Gets the root of the managed visual subtree.</summary>
    public FrameworkElement Root
    {
        get { VerifyUsable(); return _root; }
    }

    /// <summary>Gets the element currently recorded as focused within this subtree.</summary>
    public FrameworkElement? FocusedElement
    {
        get { VerifyUsable(); return _focusedElement; }
    }

    /// <summary>
    /// Gets the innermost explicit focus scope containing <see cref="FocusedElement"/>.
    /// The manager root acts as an implicit scope. Returns null when focus is clear.
    /// </summary>
    public FrameworkElement? ActiveFocusScope
    {
        get
        {
            VerifyUsable();
            return _focusedElement is null ? null : FindNearestFocusScope(_focusedElement);
        }
    }

    /// <summary>
    /// Gets the last element focused within the specified scope. The manager root is
    /// always a scope; other elements must have <see cref="IsFocusScopeProperty"/> set.
    /// The remembered element may currently be hidden or disabled.
    /// </summary>
    public FrameworkElement? GetFocusedElementForScope(FrameworkElement focusScope)
    {
        VerifyUsable();
        ValidateFocusScope(focusScope);
        if (!_focusedElementsByScope.TryGetValue(focusScope, out var remembered))
            return null;
        if (!_observed.Contains(remembered) || !IsDescendantOrSelf(remembered, focusScope))
        {
            _focusedElementsByScope.Remove(focusScope);
            return null;
        }
        return remembered;
    }

    /// <summary>
    /// Restores the last eligible element remembered by the scope. If it is no longer
    /// eligible, focuses the first eligible tab stop in that scope instead.
    /// </summary>
    public bool TryFocusLastFocusedElement(FrameworkElement focusScope)
    {
        VerifyUsable();
        ValidateFocusScope(focusScope);

        var remembered = GetFocusedElementForScope(focusScope);
        if (remembered is not null && IsEligibleTabStop(remembered))
            return TryFocusCore(remembered, WclFocusNavigationMethod.Programmatic);

        foreach (var candidate in GetTabStops())
        {
            if (IsDescendantOrSelf(candidate, focusScope) &&
                !ReferenceEquals(candidate, _focusedElement) &&
                TryFocusCore(candidate, WclFocusNavigationMethod.Programmatic))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Selects the next duplicate access-key target in visual order. A different key,
    /// a different active access-key scope, or a target that is no longer eligible
    /// restarts at the first current match. The scope may be an external ScopeOwner.
    /// </summary>
    internal FrameworkElement? SelectNextAccessKeyTarget(
        string key,
        FrameworkElement scope,
        IReadOnlyList<FrameworkElement> matches)
    {
        VerifyUsable();
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        scope.VerifyAccess();
        ArgumentNullException.ThrowIfNull(matches);
        if (matches.Count == 0)
        {
            ResetAccessKeyCycle();
            return null;
        }

        var previousIndex = -1;
        if (WclAccessKeyManager.AreAccessKeysEqual(_lastInvokedAccessKey ?? string.Empty, key) &&
            _lastAccessKeyScope is not null &&
            _lastAccessKeyScope.TryGetTarget(out var previousScope) &&
            ReferenceEquals(previousScope, scope) &&
            _lastAccessKeyTarget is not null &&
            _lastAccessKeyTarget.TryGetTarget(out var previousTarget))
        {
            previousIndex = IndexOfReference(matches, previousTarget);
        }

        var nextIndex = (previousIndex + 1) % matches.Count;
        var selected = matches[nextIndex];
        _lastInvokedAccessKey = key;
        _lastAccessKeyScope = new WeakReference<FrameworkElement>(scope);
        _lastAccessKeyTarget = new WeakReference<FrameworkElement>(selected);
        return selected;
    }

    private void ResetAccessKeyCycle()
    {
        _lastInvokedAccessKey = null;
        _lastAccessKeyScope = null;
        _lastAccessKeyTarget = null;
    }

    /// <summary>Raised whenever <see cref="FocusedElement"/> changes.</summary>
    public event EventHandler<WclFocusedElementChangedEventArgs>? FocusedElementChanged
    {
        add { VerifyUsable(); _focusedElementChanged += value; }
        remove { _root.VerifyAccess(); _focusedElementChanged -= value; }
    }

    /// <summary>Returns the current tab-stop snapshot in Runtime navigation order.</summary>
    public IReadOnlyList<FrameworkElement> GetTabStops()
    {
        VerifyUsable();
        var ordered = new List<(FrameworkElement Element, int TabIndex, int VisualOrder)>();
        var visualOrder = 0;
        foreach (var element in EnumerateSubtree())
        {
            var order = visualOrder++;
            if (IsEligibleTabStop(element))
                ordered.Add((element, element.TabIndex ?? 0, order));
        }

        ordered.Sort(static (left, right) =>
        {
            var tabIndexComparison = left.TabIndex.CompareTo(right.TabIndex);
            return tabIndexComparison != 0
                ? tabIndexComparison
                : left.VisualOrder.CompareTo(right.VisualOrder);
        });

        return Array.AsReadOnly(ordered.Select(item => item.Element).ToArray());
    }

    /// <summary>Attempts to focus an eligible element programmatically.</summary>
    public bool TryFocus(FrameworkElement element) =>
        TryFocus(element, WclFocusNavigationMethod.Programmatic);

    /// <summary>Attempts to focus an eligible element using the specified navigation reason.</summary>
    public bool TryFocus(FrameworkElement element, WclFocusNavigationMethod method)
    {
        VerifyUsable();
        ArgumentNullException.ThrowIfNull(element);
        element.VerifyAccess();
        if (!Enum.IsDefined(method))
            throw new ArgumentOutOfRangeException(nameof(method));
        if (!IsEligibleTabStop(element))
            return false;
        if (ReferenceEquals(_focusedElement, element))
            return true;
        return TryFocusCore(element, method);
    }

    private bool TryFocusCore(FrameworkElement element, WclFocusNavigationMethod method)
    {
        if (_focusHost is not null && !_focusHost.TryFocus(element, method))
            return false;

        SetFocusedElement(element);
        return true;
    }

    private bool TryFocusFromNavigation(FrameworkElement candidate, WclFocusNavigationMethod method)
    {
        var destinationScope = FindNearestFocusScope(candidate);
        if (_focusedElement is not null && IsDescendantOrSelf(_focusedElement, destinationScope))
            return TryFocusCore(candidate, method);

        var remembered = GetFocusedElementForScope(destinationScope);
        if (remembered is null)
            return TryFocusCore(candidate, method);
        if (IsEligibleTabStop(remembered) &&
            !ReferenceEquals(remembered, _focusedElement) && TryFocusCore(remembered, method))
            return true;

        // A stale or host-rejected remembered target must not prevent entering the scope.
        foreach (var fallback in GetTabStops())
        {
            if (IsDescendantOrSelf(fallback, destinationScope) &&
                !ReferenceEquals(fallback, _focusedElement) &&
                !ReferenceEquals(fallback, remembered) &&
                TryFocusCore(fallback, method))
                return true;
        }

        return false;
    }

    /// <summary>Moves focus to the geometrically nearest eligible element in the requested direction.</summary>
    /// <remarks>Directional navigation requires valid arranged geometry. It maps RenderTransform and RenderTransformOrigin through ancestors, clips geometry against transformed ClipToBounds ancestors, and excludes fully covered candidates using the union of up to 32 front elements that explicitly declare fully opaque rectangular surfaces. When navigation enters a focus scope from outside, its remembered eligible descendant is restored; a scope without prior memory keeps the selected candidate. It does not wrap.</remarks>
    public bool MoveFocus(WclFocusNavigationDirection direction)
    {
        VerifyUsable();
        if (!Enum.IsDefined(direction))
            throw new ArgumentOutOfRangeException(nameof(direction));
        if (direction is WclFocusNavigationDirection.Next or WclFocusNavigationDirection.Previous)
            return MoveTabFocus(direction);
        if (_focusedElement is null || !_focusedElement.IsArrangeValid)
            return false;

        if (!TryGetVisibleGeometry(_focusedElement, out var origin))
            return false;
        var occluders = GetSpatialOccluders();
        if (IsFullyOccludedByFrontElement(_focusedElement, origin, occluders))
            return false;
        FrameworkElement? best = null;
        var bestBeam = false;
        var bestPrimary = double.PositiveInfinity;
        var bestSecondary = double.PositiveInfinity;
        foreach (var candidate in GetTabStops())
        {
            if (ReferenceEquals(candidate, _focusedElement) || !candidate.IsArrangeValid)
                continue;
            if (!TryGetVisibleGeometry(candidate, out var bounds) ||
                IsFullyOccludedByFrontElement(candidate, bounds, occluders))
                continue;
            var candidateBounds = bounds.Bounds;
            var originBounds = origin.Bounds;
            var dx = (candidateBounds.X + candidateBounds.Width / 2) - (originBounds.X + originBounds.Width / 2);
            var dy = (candidateBounds.Y + candidateBounds.Height / 2) - (originBounds.Y + originBounds.Height / 2);
            var inDirection = direction switch
            {
                WclFocusNavigationDirection.Left => dx < 0,
                WclFocusNavigationDirection.Right => dx > 0,
                WclFocusNavigationDirection.Up => dy < 0,
                WclFocusNavigationDirection.Down => dy > 0,
                _ => false
            };
            if (!inDirection) continue;

            var horizontal = direction is WclFocusNavigationDirection.Left or WclFocusNavigationDirection.Right;
            var primary = horizontal ? Math.Abs(dx) : Math.Abs(dy);
            var secondary = horizontal ? Math.Abs(dy) : Math.Abs(dx);
            var beam = horizontal
                ? candidateBounds.Y < originBounds.Y + originBounds.Height && candidateBounds.Y + candidateBounds.Height > originBounds.Y
                : candidateBounds.X < originBounds.X + originBounds.Width && candidateBounds.X + candidateBounds.Width > originBounds.X;
            if (best is null || (beam && !bestBeam) ||
                (beam == bestBeam && (primary < bestPrimary ||
                 (primary.Equals(bestPrimary) && secondary < bestSecondary))))
            {
                best = candidate; bestBeam = beam; bestPrimary = primary; bestSecondary = secondary;
            }
        }

        return best is not null && TryFocusFromNavigation(best, WclFocusNavigationMethod.Directional);
    }

    private bool MoveTabFocus(WclFocusNavigationDirection direction)
    {
        var tabStops = GetTabStops();
        if (tabStops.Count == 0) return false;
        var currentIndex = _focusedElement is null ? -1 : IndexOfReference(tabStops, _focusedElement);
        var step = direction == WclFocusNavigationDirection.Next ? 1 : -1;
        var startIndex = currentIndex >= 0 ? currentIndex : direction == WclFocusNavigationDirection.Next ? -1 : 0;
        for (var offset = 1; offset <= tabStops.Count; offset++)
        {
            var index = (startIndex + (step * offset)) % tabStops.Count;
            if (index < 0) index += tabStops.Count;
            var candidate = tabStops[index];
            if (ReferenceEquals(candidate, _focusedElement))
            {
                if (tabStops.Count == 1) return true;
                continue;
            }
            if (TryFocusFromNavigation(candidate, WclFocusNavigationMethod.Tab)) return true;
        }
        return false;
    }

    private readonly record struct FocusGeometry(WclRect Bounds, IReadOnlyList<WclPoint> Polygon);
    private readonly record struct FocusOccluder(FrameworkElement Element, FocusGeometry Geometry);

    private List<FocusOccluder> GetSpatialOccluders()
    {
        var result = new List<FocusOccluder>();
        foreach (var element in EnumerateSubtree())
        {
            if (!GetIsSpatialNavigationOccluder(element) || !IsEffectivelyOpaque(element) ||
                !element.IsArrangeValid || !TryGetVisibleGeometry(element, out var geometry))
                continue;
            result.Add(new FocusOccluder(element, geometry));
        }
        return result;
    }

    private static bool IsEffectivelyOpaque(FrameworkElement element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement framework &&
                (framework.Visibility != WclVisibility.Visible || framework.Opacity < 1d - 1e-8))
                return false;
        }
        return true;
    }

    private bool IsFullyOccludedByFrontElement(
        FrameworkElement candidate,
        FocusGeometry candidateGeometry,
        IReadOnlyList<FocusOccluder> occluders)
    {
        var candidateArea = Math.Abs(GetPolygonArea(candidateGeometry.Polygon));
        if (candidateArea < 1e-8)
            return true;

        var tolerance = Math.Max(1e-6, candidateArea * 1e-8);
        var coveragePolygons = new List<List<WclPoint>>();
        foreach (var occluder in occluders)
        {
            if (ReferenceEquals(candidate, occluder.Element) ||
                CompareVisualStackingOrder(occluder.Element, candidate) <= 0)
                continue;

            // Clip each opaque surface to the candidate before calculating union coverage.
            var intersection = ClipPolygon(occluder.Geometry.Polygon, candidateGeometry.Polygon);
            if (intersection.Count < 3)
                continue;

            var intersectionArea = Math.Abs(GetPolygonArea(intersection));
            if (candidateArea - intersectionArea <= tolerance)
                return true;
            if (intersectionArea > tolerance)
                coveragePolygons.Add(intersection);
        }

        if (coveragePolygons.Count < 2)
            return false;

        // The sweep arrangement is quadratic in the number of polygon edges. For unusually
        // dense scenes, keep navigation conservative rather than spending unbounded time here.
        const int maximumUnionPolygons = 32;
        if (coveragePolygons.Count > maximumUnionPolygons)
            return false;

        var coveredArea = GetPolygonUnionArea(coveragePolygons);
        return candidateArea - coveredArea <= tolerance;
    }

    private readonly record struct ScanlineInterval(
        WclPoint LowerStart,
        WclPoint LowerEnd,
        WclPoint UpperStart,
        WclPoint UpperEnd,
        double LowerAtMidpoint,
        double UpperAtMidpoint);

    /// <summary>
    /// Computes the exact planar union area for a small set of convex polygons using
    /// a vertical sweep. Vertex and edge-crossing x-coordinates partition the plane
    /// into slabs where every interval boundary is linear and its ordering is stable.
    /// </summary>
    private static double GetPolygonUnionArea(IReadOnlyList<List<WclPoint>> polygons)
    {
        var xCoordinates = new List<double>();
        var edges = new List<(int PolygonIndex, WclPoint Start, WclPoint End)>();
        for (var polygonIndex = 0; polygonIndex < polygons.Count; polygonIndex++)
        {
            var polygon = polygons[polygonIndex];
            for (var index = 0; index < polygon.Count; index++)
            {
                var start = polygon[index];
                var end = polygon[(index + 1) % polygon.Count];
                xCoordinates.Add(start.X);
                edges.Add((polygonIndex, start, end));
            }
        }

        for (var first = 0; first < edges.Count; first++)
        {
            for (var second = first + 1; second < edges.Count; second++)
            {
                if (edges[first].PolygonIndex == edges[second].PolygonIndex)
                    continue;
                if (TryGetSegmentIntersectionX(
                    edges[first].Start, edges[first].End,
                    edges[second].Start, edges[second].End, out var intersectionX))
                    xCoordinates.Add(intersectionX);
            }
        }

        xCoordinates.Sort();
        var uniqueX = new List<double>(xCoordinates.Count);
        foreach (var x in xCoordinates)
        {
            if (!double.IsFinite(x))
                continue;
            if (uniqueX.Count == 0 || Math.Abs(x - uniqueX[^1]) > Math.Max(1e-9, Math.Abs(x) * 1e-10))
                uniqueX.Add(x);
        }

        var unionArea = 0d;
        for (var slab = 0; slab + 1 < uniqueX.Count; slab++)
        {
            var left = uniqueX[slab];
            var right = uniqueX[slab + 1];
            var width = right - left;
            if (width <= Math.Max(1e-10, Math.Max(Math.Abs(left), Math.Abs(right)) * 1e-12))
                continue;

            var midpoint = left + (width / 2d);
            var intervals = new List<ScanlineInterval>(polygons.Count);
            foreach (var polygon in polygons)
            {
                if (TryGetScanlineInterval(polygon, midpoint, out var interval))
                    intervals.Add(interval);
            }
            if (intervals.Count == 0)
                continue;

            intervals.Sort((first, second) => first.LowerAtMidpoint.CompareTo(second.LowerAtMidpoint));
            var merged = new List<(ScanlineInterval Lower, ScanlineInterval Upper)>();
            var currentLower = intervals[0];
            var currentUpper = intervals[0];
            var currentUpperY = currentUpper.UpperAtMidpoint;
            for (var index = 1; index < intervals.Count; index++)
            {
                var next = intervals[index];
                if (next.LowerAtMidpoint <= currentUpperY + 1e-9)
                {
                    if (next.UpperAtMidpoint > currentUpperY)
                    {
                        currentUpper = next;
                        currentUpperY = next.UpperAtMidpoint;
                    }
                }
                else
                {
                    merged.Add((currentLower, currentUpper));
                    currentLower = next;
                    currentUpper = next;
                    currentUpperY = next.UpperAtMidpoint;
                }
            }
            merged.Add((currentLower, currentUpper));

            var leftLength = GetMergedScanlineLength(merged, left);
            var rightLength = GetMergedScanlineLength(merged, right);
            unionArea += (leftLength + rightLength) * 0.5d * width;
        }

        return Math.Max(0d, unionArea);
    }

    private static bool TryGetScanlineInterval(
        IReadOnlyList<WclPoint> polygon,
        double x,
        out ScanlineInterval interval)
    {
        var hasLower = false;
        var hasUpper = false;
        var lowerY = double.PositiveInfinity;
        var upperY = double.NegativeInfinity;
        WclPoint lowerStart = default, lowerEnd = default, upperStart = default, upperEnd = default;

        for (var index = 0; index < polygon.Count; index++)
        {
            var start = polygon[index];
            var end = polygon[(index + 1) % polygon.Count];
            var minX = Math.Min(start.X, end.X);
            var maxX = Math.Max(start.X, end.X);
            // Slab midpoints cannot coincide with polygon vertex x-coordinates, so vertical
            // edges are boundaries only and never become scanline interval functions.
            if (x <= minX || x >= maxX)
                continue;

            var dx = end.X - start.X;
            if (Math.Abs(dx) < 1e-14)
                continue;
            var y = start.Y + ((end.Y - start.Y) * ((x - start.X) / dx));
            if (!double.IsFinite(y))
                continue;

            if (y < lowerY)
            {
                lowerY = y;
                lowerStart = start;
                lowerEnd = end;
                hasLower = true;
            }
            if (y > upperY)
            {
                upperY = y;
                upperStart = start;
                upperEnd = end;
                hasUpper = true;
            }
        }

        if (!hasLower || !hasUpper || upperY - lowerY <= 1e-10)
        {
            interval = default;
            return false;
        }

        interval = new ScanlineInterval(lowerStart, lowerEnd, upperStart, upperEnd, lowerY, upperY);
        return true;
    }

    private static double GetMergedScanlineLength(
        IReadOnlyList<(ScanlineInterval Lower, ScanlineInterval Upper)> merged,
        double x)
    {
        var length = 0d;
        foreach (var interval in merged)
        {
            var lower = GetEdgeYAtX(interval.Lower.LowerStart, interval.Lower.LowerEnd, x);
            var upper = GetEdgeYAtX(interval.Upper.UpperStart, interval.Upper.UpperEnd, x);
            length += Math.Max(0d, upper - lower);
        }
        return length;
    }

    private static double GetEdgeYAtX(WclPoint start, WclPoint end, double x)
    {
        var dx = end.X - start.X;
        if (Math.Abs(dx) < 1e-14)
            return (start.Y + end.Y) / 2d;
        return start.Y + ((end.Y - start.Y) * ((x - start.X) / dx));
    }

    private static bool TryGetSegmentIntersectionX(
        WclPoint firstStart,
        WclPoint firstEnd,
        WclPoint secondStart,
        WclPoint secondEnd,
        out double intersectionX)
    {
        var firstDx = firstEnd.X - firstStart.X;
        var firstDy = firstEnd.Y - firstStart.Y;
        var secondDx = secondEnd.X - secondStart.X;
        var secondDy = secondEnd.Y - secondStart.Y;
        var denominator = Cross(firstDx, firstDy, secondDx, secondDy);
        if (Math.Abs(denominator) < 1e-12)
        {
            intersectionX = 0;
            return false;
        }

        var offsetX = secondStart.X - firstStart.X;
        var offsetY = secondStart.Y - firstStart.Y;
        var firstT = Cross(offsetX, offsetY, secondDx, secondDy) / denominator;
        var secondT = Cross(offsetX, offsetY, firstDx, firstDy) / denominator;
        if (firstT < -1e-10 || firstT > 1d + 1e-10 ||
            secondT < -1e-10 || secondT > 1d + 1e-10)
        {
            intersectionX = 0;
            return false;
        }

        intersectionX = firstStart.X + (firstT * firstDx);
        return double.IsFinite(intersectionX);
    }

    /// <summary>Returns a positive value when left is rendered above right.</summary>
    private int CompareVisualStackingOrder(UIElement left, UIElement right)
    {
        if (ReferenceEquals(left, right))
            return 0;

        var leftPath = GetPathFromRoot(left);
        var rightPath = GetPathFromRoot(right);
        var commonLength = 0;
        while (commonLength < leftPath.Count && commonLength < rightPath.Count &&
               ReferenceEquals(leftPath[commonLength], rightPath[commonLength]))
            commonLength++;

        if (commonLength == 0)
            return 0;

        // A descendant is drawn after its ancestor's own surface.
        if (commonLength == leftPath.Count)
            return -1;
        if (commonLength == rightPath.Count)
            return 1;

        var commonAncestor = leftPath[commonLength - 1];
        var leftBranch = leftPath[commonLength];
        var rightBranch = rightPath[commonLength];
        var zComparison = WclPanel.GetZIndex(leftBranch).CompareTo(WclPanel.GetZIndex(rightBranch));
        if (zComparison != 0)
            return zComparison;

        var children = commonAncestor.VisualChildren;
        return IndexOfReference(children, leftBranch).CompareTo(IndexOfReference(children, rightBranch));
    }

    private List<UIElement> GetPathFromRoot(UIElement element)
    {
        var path = new List<UIElement>();
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            path.Add(current);
            if (ReferenceEquals(current, _root))
                break;
        }
        path.Reverse();
        return path;
    }

    private static bool TryGetVisibleGeometry(FrameworkElement element, out FocusGeometry geometry)
    {
        var rect = element.ArrangedRect;
        var polygon = new List<WclPoint>
        {
            TransformToRoot(element, new WclPoint(0, 0)),
            TransformToRoot(element, new WclPoint(rect.Width, 0)),
            TransformToRoot(element, new WclPoint(rect.Width, rect.Height)),
            TransformToRoot(element, new WclPoint(0, rect.Height))
        };

        for (UIElement? ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor is not FrameworkElement { ClipToBounds: true } clipElement)
                continue;
            var clipRect = clipElement.ArrangedRect;
            var clipPolygon = new List<WclPoint>
            {
                TransformToRoot(clipElement, new WclPoint(0, 0)),
                TransformToRoot(clipElement, new WclPoint(clipRect.Width, 0)),
                TransformToRoot(clipElement, new WclPoint(clipRect.Width, clipRect.Height)),
                TransformToRoot(clipElement, new WclPoint(0, clipRect.Height))
            };
            polygon = ClipPolygon(polygon, clipPolygon);
            if (polygon.Count < 3 || Math.Abs(GetPolygonArea(polygon)) < 1e-8)
            {
                geometry = default;
                return false;
            }
        }

        var minX = polygon.Min(point => point.X);
        var minY = polygon.Min(point => point.Y);
        var maxX = polygon.Max(point => point.X);
        var maxY = polygon.Max(point => point.Y);
        geometry = new FocusGeometry(new WclRect(minX, minY, maxX - minX, maxY - minY), polygon);
        return true;
    }

    private static WclPoint TransformToRoot(FrameworkElement element, WclPoint point)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is not FrameworkElement framework)
                continue;
            var rect = framework.ArrangedRect;
            point = ApplyRenderTransform(framework, point);
            point = new WclPoint(point.X + rect.X, point.Y + rect.Y);
        }
        return point;
    }

    private static WclPoint ApplyRenderTransform(FrameworkElement element, WclPoint point)
    {
        if (element.RenderTransform is not { } transform)
            return point;
        var rect = element.ArrangedRect;
        var origin = new WclPoint(
            element.RenderTransformOrigin.X * rect.Width,
            element.RenderTransformOrigin.Y * rect.Height);
        return ApplyTransform(transform, point, origin);
    }

    private static WclPoint ApplyTransform(WclTransform transform, WclPoint point, WclPoint origin)
    {
        switch (transform)
        {
            case WclTranslateTransform translate:
                return new WclPoint(point.X + translate.X, point.Y + translate.Y);
            case WclScaleTransform scale:
                return new WclPoint(
                    origin.X + ((point.X - origin.X) * scale.ScaleX),
                    origin.Y + ((point.Y - origin.Y) * scale.ScaleY));
            case WclRotateTransform rotate:
                var radians = rotate.Angle * (Math.PI / 180d);
                var cos = Math.Cos(radians);
                var sin = Math.Sin(radians);
                var dx = point.X - origin.X;
                var dy = point.Y - origin.Y;
                return new WclPoint(
                    origin.X + (dx * cos) - (dy * sin),
                    origin.Y + (dx * sin) + (dy * cos));
            case WclTransformGroup group:
                foreach (var child in group.Children)
                    point = ApplyTransform(child, point, origin);
                return point;
            default:
                throw new InvalidOperationException($"Unsupported Runtime transform type '{transform.GetType().Name}'.");
        }
    }

    private static List<WclPoint> ClipPolygon(IReadOnlyList<WclPoint> subject, IReadOnlyList<WclPoint> clip)
    {
        var output = subject.ToList();
        var orientation = Math.Sign(GetPolygonArea(clip));
        if (orientation == 0) return new List<WclPoint>();
        for (var edgeIndex = 0; edgeIndex < clip.Count && output.Count > 0; edgeIndex++)
        {
            var edgeStart = clip[edgeIndex];
            var edgeEnd = clip[(edgeIndex + 1) % clip.Count];
            var input = output;
            output = new List<WclPoint>();
            var previous = input[^1];
            var previousInside = IsInsideClipEdge(previous, edgeStart, edgeEnd, orientation);
            foreach (var current in input)
            {
                var currentInside = IsInsideClipEdge(current, edgeStart, edgeEnd, orientation);
                if (currentInside)
                {
                    if (!previousInside)
                        output.Add(IntersectLines(previous, current, edgeStart, edgeEnd));
                    output.Add(current);
                }
                else if (previousInside)
                {
                    output.Add(IntersectLines(previous, current, edgeStart, edgeEnd));
                }
                previous = current;
                previousInside = currentInside;
            }
        }
        return output;
    }

    private static bool IsInsideClipEdge(WclPoint point, WclPoint edgeStart, WclPoint edgeEnd, int orientation) =>
        orientation * Cross(edgeEnd.X - edgeStart.X, edgeEnd.Y - edgeStart.Y,
            point.X - edgeStart.X, point.Y - edgeStart.Y) >= -1e-8;

    private static WclPoint IntersectLines(WclPoint start, WclPoint end, WclPoint clipStart, WclPoint clipEnd)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var clipDx = clipEnd.X - clipStart.X;
        var clipDy = clipEnd.Y - clipStart.Y;
        var denominator = Cross(dx, dy, clipDx, clipDy);
        if (Math.Abs(denominator) < 1e-12) return end;
        var t = Cross(clipStart.X - start.X, clipStart.Y - start.Y, clipDx, clipDy) / denominator;
        return new WclPoint(start.X + (t * dx), start.Y + (t * dy));
    }

    private static double Cross(double ax, double ay, double bx, double by) => (ax * by) - (ay * bx);

    private static double GetPolygonArea(IReadOnlyList<WclPoint> polygon)
    {
        var area = 0d;
        for (var index = 0; index < polygon.Count; index++)
        {
            var next = polygon[(index + 1) % polygon.Count];
            area += (polygon[index].X * next.Y) - (next.X * polygon[index].Y);
        }
        return area / 2d;
    }

    /// <summary>Clears the platform and Runtime focus state for the current element.</summary>
    public void ClearFocus()
    {
        VerifyUsable();
        try
        {
            _focusHost?.ClearFocus();
        }
        finally
        {
            SetFocusedElement(null);
        }
    }

    /// <summary>
    /// Mirrors a focus change reported by the presentation host. Pass null when
    /// the host reports that focus has left this Runtime subtree.
    /// </summary>
    public void NotifyFocusedElementChangedFromPlatform(FrameworkElement? element)
    {
        VerifyUsable();
        if (element is not null)
        {
            element.VerifyAccess();
            if (!_observed.Contains(element))
                throw new ArgumentException("The focused element is not part of this focus manager's Runtime subtree.", nameof(element));
            if (!IsEligibleTabStop(element))
            {
                element.SetFocusStateFromPlatform(false);
                ClearFocus();
                return;
            }
        }

        SetFocusedElement(element);
    }

    /// <summary>Releases Runtime subscriptions and clears the managed focus snapshot.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _root.VerifyAccess();
        _disposed = true;
        _root.LayoutInvalidated -= OnRootLayoutInvalidated;
        foreach (var element in _observed)
            element.StateChanged -= OnObservedElementStateChanged;
        _observed.Clear();
        _focusedElementsByScope.Clear();

        var previous = _focusedElement;
        _focusedElement = null;
        Exception? clearFocusFailure = null;
        if (previous is not null)
        {
            try { _focusHost?.ClearFocus(); }
            catch (Exception exception) { clearFocusFailure = exception; }
            finally
            {
                if (previous.IsFocused)
                    previous.SetFocusStateFromPlatform(false);
            }
        }

        var handlers = _focusedElementChanged;
        _focusedElementChanged = null;
        if (previous is not null)
            handlers?.Invoke(this, new WclFocusedElementChangedEventArgs(previous, null));
        if (clearFocusFailure is not null)
            throw new InvalidOperationException("The focus host failed to clear native focus while disposing the Runtime focus manager.", clearFocusFailure);
    }

    private void VerifyUsable()
    {
        _root.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    private void OnRootLayoutInvalidated(object? sender, WclLayoutInvalidatedEventArgs args)
    {
        if (_disposed) return;
        RefreshObservedElements();
        if (_focusedElement is not null && !IsEligibleTabStop(_focusedElement))
            ClearFocus();
    }

    private void OnObservedElementStateChanged(object? sender, EventArgs args)
    {
        if (_disposed || _synchronizingFocusState || sender is not FrameworkElement element)
            return;

        if (element.IsFocused)
        {
            if (!_observed.Contains(element) || !IsEligibleTabStop(element))
            {
                ClearFocus();
                if (element.IsFocused)
                    SetElementFocusState(element, false);
                return;
            }
            SetFocusedElement(element);
            return;
        }

        if (ReferenceEquals(_focusedElement, element))
            SetFocusedElement(null);

        if (!ReferenceEquals(element, _root) && !GetIsFocusScope(element))
            _focusedElementsByScope.Remove(element);
        if (_focusedElement is not null)
        {
            if (!IsEligibleTabStop(_focusedElement))
            {
                ClearFocus();
            }
            else
            {
                RememberFocusedElementInAncestorScopes(_focusedElement);
            }
        }
    }

    private void RefreshObservedElements()
    {
        var current = EnumerateSubtree().ToHashSet();
        foreach (var removed in _observed.Where(element => !current.Contains(element)).ToArray())
        {
            removed.StateChanged -= OnObservedElementStateChanged;
            _observed.Remove(removed);
        }
        foreach (var added in current)
        {
            if (_observed.Add(added))
                added.StateChanged += OnObservedElementStateChanged;
        }

        foreach (var scope in _focusedElementsByScope.Keys.ToArray())
        {
            var remembered = _focusedElementsByScope[scope];
            if (!current.Contains(scope) ||
                (!ReferenceEquals(scope, _root) && !GetIsFocusScope(scope)) ||
                !current.Contains(remembered) ||
                !IsDescendantOrSelf(remembered, scope))
                _focusedElementsByScope.Remove(scope);
        }
    }

    private void SynchronizeFromRuntimeState()
    {
        foreach (var element in EnumerateSubtree())
        {
            if (element.IsFocused && IsEligibleTabStop(element))
            {
                SetFocusedElement(element);
                return;
            }
        }
    }

    private IEnumerable<FrameworkElement> EnumerateSubtree()
    {
        var pending = new Stack<UIElement>();
        pending.Push(_root);
        while (pending.TryPop(out var current))
        {
            if (current is FrameworkElement frameworkElement)
                yield return frameworkElement;

            var children = current.VisualChildren;
            for (var index = children.Count - 1; index >= 0; index--)
                pending.Push(children[index]);
        }
    }

    private bool IsEligibleTabStop(FrameworkElement element)
    {
        if (!_observed.Contains(element))
            return false;
        if (element.TabIndex is < 0)
            return false;
        if (element.Focusable is { } focusable
            ? !focusable
            : !IsFocusableByDefault(element))
            return false;
        if (!element.IsEffectivelyEnabled)
            return false;

        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement && frameworkElement.Visibility != WclVisibility.Visible)
                return false;
        }

        return true;
    }

    private static bool IsFocusableByDefault(FrameworkElement element) =>
        element is WclButton or WclCheckBox or WclTextBox or WclComboBox or WclListView;

    private static int IndexOfReference(IReadOnlyList<FrameworkElement> elements, FrameworkElement target)
    {
        for (var index = 0; index < elements.Count; index++)
        {
            if (ReferenceEquals(elements[index], target))
                return index;
        }
        return -1;
    }

    private static int IndexOfReference(IReadOnlyList<UIElement> elements, UIElement target)
    {
        for (var index = 0; index < elements.Count; index++)
        {
            if (ReferenceEquals(elements[index], target))
                return index;
        }
        return -1;
    }

    private void SetFocusedElement(FrameworkElement? element)
    {
        if (ReferenceEquals(_focusedElement, element))
        {
            if (element is not null)
            {
                RememberFocusedElementInAncestorScopes(element);
                if (!element.IsFocused)
                    SetElementFocusState(element, true);
            }
            return;
        }

        var previous = _focusedElement;
        _focusedElement = element;
        if (element is not null)
            RememberFocusedElementInAncestorScopes(element);
        _synchronizingFocusState = true;
        try
        {
            if (previous is not null && previous.IsFocused)
                previous.SetFocusStateFromPlatform(false);
            if (element is not null && !element.IsFocused)
                element.SetFocusStateFromPlatform(true);
        }
        finally
        {
            _synchronizingFocusState = false;
        }

        _focusedElementChanged?.Invoke(this, new WclFocusedElementChangedEventArgs(previous, element));
    }

    private void ValidateFocusScope(FrameworkElement focusScope)
    {
        ArgumentNullException.ThrowIfNull(focusScope);
        focusScope.VerifyAccess();
        if (!_observed.Contains(focusScope))
            throw new ArgumentException("The focus scope is not part of this focus manager's Runtime subtree.", nameof(focusScope));
        if (!ReferenceEquals(focusScope, _root) && !GetIsFocusScope(focusScope))
            throw new ArgumentException("The element is not marked as a focus scope.", nameof(focusScope));
    }

    private FrameworkElement FindNearestFocusScope(FrameworkElement element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement &&
                (ReferenceEquals(frameworkElement, _root) || GetIsFocusScope(frameworkElement)))
                return frameworkElement;
            if (ReferenceEquals(current, _root))
                break;
        }
        return _root;
    }

    private void RememberFocusedElementInAncestorScopes(FrameworkElement element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement &&
                (ReferenceEquals(frameworkElement, _root) || GetIsFocusScope(frameworkElement)))
                _focusedElementsByScope[frameworkElement] = element;
            if (ReferenceEquals(current, _root))
                break;
        }
    }

    private static bool IsDescendantOrSelf(FrameworkElement element, FrameworkElement ancestor)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }
        return false;
    }

    private void SetElementFocusState(FrameworkElement element, bool isFocused)
    {
        _synchronizingFocusState = true;
        try { element.SetFocusStateFromPlatform(isFocused); }
        finally { _synchronizingFocusState = false; }
    }
}
