namespace Wcl.Runtime;

/// <summary>A width/height pair used by the platform-independent layout contract.</summary>
public readonly record struct WclSize(double Width, double Height)
{
    /// <summary>A zero-by-zero size.</summary>
    public static WclSize Zero => new(0, 0);
}

/// <summary>A rectangle in WCL layout coordinates.</summary>
public readonly record struct WclRect(double X, double Y, double Width, double Height);

/// <summary>The layout phase invalidated by a visual-tree change.</summary>
public enum WclLayoutInvalidationKind
{
    /// <summary>Only the final geometry must be recalculated.</summary>
    Arrange,
    /// <summary>Desired sizes and final geometry must be recalculated.</summary>
    Measure
}

/// <summary>Describes a WCL layout invalidation notification.</summary>
public sealed class WclLayoutInvalidatedEventArgs(WclLayoutInvalidationKind kind) : EventArgs
{
    /// <summary>Gets the invalidated layout phase.</summary>
    public WclLayoutInvalidationKind Kind { get; } = kind;
}

/// <summary>Describes a change to an element's effective arranged size.</summary>
public sealed class WclArrangedSizeChangedEventArgs(WclSize oldSize, WclSize newSize) : EventArgs
{
    /// <summary>Gets the size from the previous completed arrange pass.</summary>
    public WclSize OldSize { get; } = oldSize;

    /// <summary>Gets the size from the newly completed arrange pass.</summary>
    public WclSize NewSize { get; } = newSize;
}

/// <summary>Base measure/arrange contract. Backend adapters translate these calls to their layout engine.</summary>
public partial class FrameworkElement
{
    private WclSize _desiredSize;
    private WclRect _layoutSlot;
    private WclRect _arrangedRect;
    private bool _isMeasureValid;
    private bool _isArrangeValid;
    private bool _isMeasuring;
    private bool _isArranging;
    private long _measureInvalidationVersion;
    private long _arrangeInvalidationVersion;
    private EventHandler<WclArrangedSizeChangedEventArgs>? _arrangedSizeChanged;
    private EventHandler<WclArrangedSizeChangedEventArgs>? _layoutSlotSizeChanged;
    private WclSize _lastStableArrangedSize;
    private WclSize _lastStableLayoutSlotSize;

    internal WclLayoutDiagnosticSession? LayoutDiagnosticSession { get; set; }

    /// <summary>
    /// Gets whether the presentation backend applies <see cref="FrameworkElement.Padding"/>
    /// inside its native control. Runtime-only elements use the default WCL layout inset.
    /// </summary>
    protected virtual bool PaddingHandledByPlatform => false;

    /// <summary>Gets the inner rectangle remaining after WCL applies padding.</summary>
    public WclRect ContentRect
    {
        get { VerifyAccess(); return _contentRect; }
        private set => _contentRect = value;
    }

    private WclRect _contentRect;

    private WclThickness LayoutPadding => PaddingHandledByPlatform ? default : Padding;

    /// <summary>Gets the most recently calculated desired size.</summary>
    public WclSize DesiredSize
    {
        get { VerifyAccess(); return _desiredSize; }
        private set => _desiredSize = value;
    }

    /// <summary>Gets the outer slot assigned by the parent panel.</summary>
    public WclRect LayoutSlot
    {
        get { VerifyAccess(); return _layoutSlot; }
        private set => _layoutSlot = value;
    }

    /// <summary>Gets the outer element rectangle after margin and alignment have been applied, before padding.</summary>
    public WclRect ArrangedRect
    {
        get { VerifyAccess(); return _arrangedRect; }
        private set => _arrangedRect = value;
    }

    /// <summary>
    /// Raised after a completed arrange pass changes this element's effective width or height.
    /// Position-only changes do not raise this event. Handlers run after the element leaves its
    /// arrange phase, so they may safely invalidate layout for a subsequent pass.
    /// </summary>
    public event EventHandler<WclArrangedSizeChangedEventArgs>? ArrangedSizeChanged
    {
        add { VerifyAccess(); _arrangedSizeChanged += value; }
        remove { VerifyAccess(); _arrangedSizeChanged -= value; }
    }

    /// <summary>
    /// Raised after a completed arrange pass changes the size of the slot assigned by the parent.
    /// Unlike <see cref="ArrangedSizeChanged"/>, this ignores the element's own Margin, alignment,
    /// Width and Height. Position-only changes do not raise this event.
    /// </summary>
    public event EventHandler<WclArrangedSizeChangedEventArgs>? LayoutSlotSizeChanged
    {
        add { VerifyAccess(); _layoutSlotSizeChanged += value; }
        remove { VerifyAccess(); _layoutSlotSizeChanged -= value; }
    }

    /// <summary>Whether the most recent Measure result is current.</summary>
    public bool IsMeasureValid
    {
        get { VerifyAccess(); return _isMeasureValid; }
        private set => _isMeasureValid = value;
    }

    /// <summary>Whether the most recent Arrange result is current.</summary>
    public bool IsArrangeValid
    {
        get { VerifyAccess(); return _isArrangeValid; }
        private set => _isArrangeValid = value;
    }

    internal void MarkMeasureInvalid()
    {
        VerifyAccess();
        _measureInvalidationVersion++;
        _arrangeInvalidationVersion++;
        IsMeasureValid = false;
        IsArrangeValid = false;
    }

    internal void MarkArrangeInvalid()
    {
        VerifyAccess();
        _arrangeInvalidationVersion++;
        IsArrangeValid = false;
    }

    /// <summary>Measures this element against an available size.</summary>
    public void Measure(WclSize availableSize)
    {
        VerifyAccess();
        var diagnostics = WclLayoutDiagnostics.Find(this);
        try
        {
            ValidateConstraint(availableSize);
            if (_isMeasuring || _isArranging)
                throw new InvalidOperationException("Layout cannot be re-entered for the same element.");
        }
        catch (Exception exception)
        {
            diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutMeasureFailed,
                WclDiagnosticSeverity.Error, nameof(Measure),
                $"Measure rejected. Available={WclLayoutDiagnostics.FormatSize(availableSize)}; " +
                $"IsMeasuring={_isMeasuring}; IsArranging={_isArranging}.", exception);
            throw;
        }

        var traceEnabled = diagnostics?.IsTraceEnabled == true;
        var started = traceEnabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var completed = false;
        _isMeasuring = true;
        IsMeasureValid = false;
        MarkArrangeInvalid();
        var invalidationVersion = _measureInvalidationVersion;
        try
        {
            if (Visibility == WclVisibility.Collapsed)
            {
                DesiredSize = WclSize.Zero;
                IsMeasureValid = _measureInvalidationVersion == invalidationVersion;
                completed = true;
                return;
            }

            var margin = Margin;
            var availableWidth = SubtractFinite(availableSize.Width, margin.Left + margin.Right);
            var availableHeight = SubtractFinite(availableSize.Height, margin.Top + margin.Bottom);
            var widthConstraint = double.IsNaN(Width) ? availableWidth : Math.Min(Width, availableWidth);
            var heightConstraint = double.IsNaN(Height) ? availableHeight : Math.Min(Height, availableHeight);
            var padding = LayoutPadding;
            var contentWidthConstraint = SubtractFinite(widthConstraint, padding.Left + padding.Right);
            var contentHeightConstraint = SubtractFinite(heightConstraint, padding.Top + padding.Bottom);
            var contentConstraint = new WclSize(contentWidthConstraint, contentHeightConstraint);
            var measuredContent = MeasureOverride(contentConstraint);
            if (!IsValidDesiredSize(measuredContent))
                throw new InvalidOperationException(
                    $"MeasureOverride returned invalid desired size {WclLayoutDiagnostics.FormatSize(measuredContent)}.");

            var desired = new WclSize(
                measuredContent.Width + padding.Left + padding.Right,
                measuredContent.Height + padding.Top + padding.Bottom);
            var desiredWidth = Math.Min(Math.Max(desired.Width, double.IsNaN(Width) ? 0 : Width), widthConstraint) + margin.Left + margin.Right;
            var desiredHeight = Math.Min(Math.Max(desired.Height, double.IsNaN(Height) ? 0 : Height), heightConstraint) + margin.Top + margin.Bottom;
            var desiredSize = new WclSize(desiredWidth, desiredHeight);
            if (!IsValidDesiredSize(desiredSize))
                throw new InvalidOperationException(
                    $"Padding or margin caused invalid desired size {WclLayoutDiagnostics.FormatSize(desiredSize)}.");
            DesiredSize = desiredSize;
            // An invalidation raised from inside MeasureOverride belongs to a later
            // layout pass. Do not let the outer pass overwrite that invalid state.
            IsMeasureValid = _measureInvalidationVersion == invalidationVersion;
            completed = true;

            if (!IsMeasureValid)
            {
                diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutMeasureInvalidated,
                    WclDiagnosticSeverity.Warning, nameof(Measure),
                    $"Measure completed but was invalidated before stabilization. Available={WclLayoutDiagnostics.FormatSize(availableSize)}; " +
                    $"ContentConstraint={WclLayoutDiagnostics.FormatSize(contentConstraint)}; " +
                    $"MeasuredContent={WclLayoutDiagnostics.FormatSize(measuredContent)}; Desired={WclLayoutDiagnostics.FormatSize(DesiredSize)}.");
            }
        }
        catch (Exception exception)
        {
            diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutMeasureFailed,
                WclDiagnosticSeverity.Error, nameof(Measure),
                $"Measure failed. Available={WclLayoutDiagnostics.FormatSize(availableSize)}; " +
                $"PreviousDesired={WclLayoutDiagnostics.FormatSize(DesiredSize)}; " +
                $"Margin={Margin}; Padding={Padding}; Width={WclLayoutDiagnostics.FormatNumber(Width)}; " +
                $"Height={WclLayoutDiagnostics.FormatNumber(Height)}.", exception);
            throw;
        }
        finally
        {
            _isMeasuring = false;
            if (traceEnabled)
            {
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                diagnostics!.Report(this, WclRuntimeDiagnosticCodes.LayoutMeasureTrace,
                    WclDiagnosticSeverity.Info, nameof(Measure),
                    $"Measure {(completed ? "completed" : "aborted")}. Available={WclLayoutDiagnostics.FormatSize(availableSize)}; " +
                    $"Desired={WclLayoutDiagnostics.FormatSize(DesiredSize)}; Valid={IsMeasureValid}; " +
                    $"Elapsed={elapsed.TotalMilliseconds:0.###} ms.");
            }
        }
    }

    /// <summary>Arranges this element inside the supplied layout slot.</summary>
    public void Arrange(WclRect finalRect)
    {
        VerifyAccess();
        var diagnostics = WclLayoutDiagnostics.Find(this);
        try
        {
            if (!double.IsFinite(finalRect.X) || !double.IsFinite(finalRect.Y) ||
                !double.IsFinite(finalRect.Width) || !double.IsFinite(finalRect.Height) ||
                finalRect.Width < 0 || finalRect.Height < 0)
                throw new ArgumentOutOfRangeException(nameof(finalRect),
                    "Layout slot coordinates and dimensions must be finite; dimensions cannot be negative.");
            if (_isArranging || _isMeasuring)
                throw new InvalidOperationException("Layout cannot be re-entered for the same element.");
        }
        catch (Exception exception)
        {
            diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeFailed,
                WclDiagnosticSeverity.Error, nameof(Arrange),
                $"Arrange rejected. Slot={WclLayoutDiagnostics.FormatRect(finalRect)}; " +
                $"IsMeasuring={_isMeasuring}; IsArranging={_isArranging}.", exception);
            throw;
        }

        if (!IsMeasureValid)
        {
            Measure(new WclSize(finalRect.Width, finalRect.Height));
            // Measure can be invalidated from inside MeasureOverride. Do not arrange
            // from a desired size that the Runtime has already marked as stale.
            if (!IsMeasureValid)
            {
                diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeInvalidated,
                    WclDiagnosticSeverity.Warning, nameof(Arrange),
                    $"Arrange skipped because Measure is still invalid after re-measuring. Slot={WclLayoutDiagnostics.FormatRect(finalRect)}; " +
                    $"Desired={WclLayoutDiagnostics.FormatSize(DesiredSize)}.");
                return;
            }
        }

        var traceEnabled = diagnostics?.IsTraceEnabled == true;
        var started = traceEnabled ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var completed = false;
        _isArranging = true;
        IsArrangeValid = false;
        try
        {
            var measureVersion = _measureInvalidationVersion;
            var arrangeVersion = _arrangeInvalidationVersion;
            LayoutSlot = finalRect;
            if (Visibility == WclVisibility.Collapsed)
            {
                ArrangedRect = new WclRect(finalRect.X, finalRect.Y, 0, 0);
                ContentRect = ArrangedRect;
                ArrangeOverride(WclSize.Zero);
            }
            else
            {
                var margin = Margin;
                var availableWidth = Math.Max(0, finalRect.Width - margin.Left - margin.Right);
                var availableHeight = Math.Max(0, finalRect.Height - margin.Top - margin.Bottom);
                var desiredWidth = Math.Max(0, DesiredSize.Width - margin.Left - margin.Right);
                var desiredHeight = Math.Max(0, DesiredSize.Height - margin.Top - margin.Bottom);
                var width = ResolveAlignedSize(availableWidth, desiredWidth, Width, HorizontalAlignment == WclHorizontalAlignment.Stretch);
                var height = ResolveAlignedSize(availableHeight, desiredHeight, Height, VerticalAlignment == WclVerticalAlignment.Stretch);
                var x = finalRect.X + margin.Left + AlignmentOffset(availableWidth - width, HorizontalAlignment);
                var y = finalRect.Y + margin.Top + AlignmentOffset(availableHeight - height, VerticalAlignment);
                ArrangedRect = new WclRect(x, y, width, height);
                var padding = LayoutPadding;
                var contentWidth = Math.Max(0, width - padding.Left - padding.Right);
                var contentHeight = Math.Max(0, height - padding.Top - padding.Bottom);
                ContentRect = new WclRect(
                    x + padding.Left,
                    y + padding.Top,
                    contentWidth,
                    contentHeight);
                ArrangeOverride(new WclSize(contentWidth, contentHeight));
            }

            // Invalidation raised by an ArrangeOverride (or by a child while it is
            // being arranged) must survive this pass and schedule another one.
            IsArrangeValid = IsMeasureValid &&
                _measureInvalidationVersion == measureVersion &&
                _arrangeInvalidationVersion == arrangeVersion;
            completed = true;
        }
        catch (Exception exception)
        {
            diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeFailed,
                WclDiagnosticSeverity.Error, nameof(Arrange),
                $"Arrange failed. Slot={WclLayoutDiagnostics.FormatRect(finalRect)}; " +
                $"Desired={WclLayoutDiagnostics.FormatSize(DesiredSize)}; " +
                $"Arranged={WclLayoutDiagnostics.FormatRect(ArrangedRect)}; " +
                $"Content={WclLayoutDiagnostics.FormatRect(ContentRect)}.", exception);
            throw;
        }
        finally
        {
            _isArranging = false;
            if (completed && !IsArrangeValid)
            {
                diagnostics?.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeInvalidated,
                    WclDiagnosticSeverity.Warning, nameof(Arrange),
                    $"Arrange completed but was invalidated before stabilization. Slot={WclLayoutDiagnostics.FormatRect(finalRect)}; " +
                    $"Arranged={WclLayoutDiagnostics.FormatRect(ArrangedRect)}; Desired={WclLayoutDiagnostics.FormatSize(DesiredSize)}.");
            }
            if (traceEnabled)
            {
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
                diagnostics!.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeTrace,
                    WclDiagnosticSeverity.Info, nameof(Arrange),
                    $"Arrange {(completed ? "completed" : "aborted")}. Slot={WclLayoutDiagnostics.FormatRect(finalRect)}; " +
                    $"Arranged={WclLayoutDiagnostics.FormatRect(ArrangedRect)}; Content={WclLayoutDiagnostics.FormatRect(ContentRect)}; " +
                    $"MeasureValid={IsMeasureValid}; ArrangeValid={IsArrangeValid}; Elapsed={elapsed.TotalMilliseconds:0.###} ms.");
            }
        }

        var newArrangedSize = new WclSize(_arrangedRect.Width, _arrangedRect.Height);
        var newLayoutSlotSize = new WclSize(_layoutSlot.Width, _layoutSlot.Height);
        // Compare with the last stable sizes, not the last attempted Arrange: an
        // invalidated pass may publish provisional geometry that is never observed.
        if (IsArrangeValid)
        {
            var oldStableLayoutSlotSize = _lastStableLayoutSlotSize;
            _lastStableLayoutSlotSize = newLayoutSlotSize;
            if (newLayoutSlotSize != oldStableLayoutSlotSize)
                _layoutSlotSizeChanged?.Invoke(this,
                    new WclArrangedSizeChangedEventArgs(oldStableLayoutSlotSize, newLayoutSlotSize));

            var oldStableArrangedSize = _lastStableArrangedSize;
            _lastStableArrangedSize = newArrangedSize;
            if (newArrangedSize != oldStableArrangedSize)
                _arrangedSizeChanged?.Invoke(this,
                    new WclArrangedSizeChangedEventArgs(oldStableArrangedSize, newArrangedSize));
        }
    }

    /// <summary>Calculates the desired size for the supplied constraint.</summary>
    protected virtual WclSize MeasureOverride(WclSize availableSize) => WclSize.Zero;

    /// <summary>Arranges visual children within the supplied final size.</summary>
    protected virtual void ArrangeOverride(WclSize finalSize) { }

    private static void ValidateConstraint(WclSize size)
    {
        static bool IsValid(double value) =>
            value >= 0 && !double.IsNaN(value) && !double.IsNegativeInfinity(value);
        if (!IsValid(size.Width) || !IsValid(size.Height))
            throw new ArgumentOutOfRangeException(nameof(size), "Measure constraints must be non-negative and cannot be NaN or negative infinity.");
    }

    private static double SubtractFinite(double value, double amount) =>
        double.IsPositiveInfinity(value) ? value : Math.Max(0, value - amount);

    private static double ResolveAlignedSize(double available, double desired, double explicitSize, bool stretch) =>
        !double.IsNaN(explicitSize) ? Math.Min(explicitSize, available) :
        stretch ? available : Math.Min(desired, available);

    private static double AlignmentOffset(double remaining, WclHorizontalAlignment alignment) => alignment switch
    {
        WclHorizontalAlignment.Center => remaining / 2,
        WclHorizontalAlignment.Right => remaining,
        _ => 0
    };

    private static double AlignmentOffset(double remaining, WclVerticalAlignment alignment) => alignment switch
    {
        WclVerticalAlignment.Center => remaining / 2,
        WclVerticalAlignment.Bottom => remaining,
        _ => 0
    };

    private static bool IsValidDesiredSize(WclSize size) =>
        double.IsFinite(size.Width) && double.IsFinite(size.Height) && size.Width >= 0 && size.Height >= 0;
}
