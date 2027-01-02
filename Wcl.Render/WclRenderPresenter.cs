using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Globalization;
using Wcl.Runtime;

namespace Wcl.Render;

internal static class WclAvaloniaRuntimeLifetime
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, Registration> Registrations = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, TemplateInstanceRegistry> TemplateInstances = new();

    public static void Subscribe<THandler>(
        FrameworkElement owner,
        THandler handler,
        Action<THandler> subscribe,
        Action<THandler> unsubscribe)
        where THandler : Delegate
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(subscribe);
        ArgumentNullException.ThrowIfNull(unsubscribe);
        owner.VerifyAccess();
        subscribe(handler);
        Track(owner, () => unsubscribe(handler));
    }

    public static void Track(FrameworkElement owner, Action unsubscribe)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(unsubscribe);
        owner.VerifyAccess();
        var registration = Registrations.GetValue(owner, static _ => new Registration());
        if (System.Threading.Volatile.Read(ref registration.IsDisposed) != 0)
        {
            unsubscribe();
            return;
        }
        registration.Unsubscribe.Add(unsubscribe);
    }

    public static bool IsDisposed(FrameworkElement owner) =>
        Registrations.TryGetValue(owner, out var registration) &&
        System.Threading.Volatile.Read(ref registration.IsDisposed) != 0;

    public static void RegisterTemplateInstance(FrameworkElement owner, FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(root);
        owner.VerifyAccess();
        root.VerifyAccess();
        if (IsDisposed(owner))
        {
            WclAvaloniaControlSync.DisposeRuntimeTree(root);
            return;
        }

        if (!TemplateInstances.TryGetValue(owner, out var instances))
        {
            instances = new TemplateInstanceRegistry();
            TemplateInstances.Add(owner, instances);
            Track(owner, instances.DisposeAll);
        }
        instances.Add(root);
    }

    public static void DisposeTemplateInstances(FrameworkElement owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        owner.VerifyAccess();
        if (TemplateInstances.TryGetValue(owner, out var instances))
            instances.DisposeAll();
    }

    public static void Dispose(FrameworkElement owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        owner.VerifyAccess();
        var registration = Registrations.GetValue(owner, static _ => new Registration());
        if (System.Threading.Interlocked.Exchange(ref registration.IsDisposed, 1) != 0)
            return;

        List<Exception>? errors = null;
        for (var index = registration.Unsubscribe.Count - 1; index >= 0; index--)
        {
            try { registration.Unsubscribe[index](); }
            catch (Exception exception) { (errors ??= new List<Exception>()).Add(exception); }
        }
        registration.Unsubscribe.Clear();
        if (errors is not null)
            throw new AggregateException("One or more WCL Avalonia event subscriptions could not be detached.", errors);
    }

    private sealed class TemplateInstanceRegistry
    {
        private readonly List<FrameworkElement> _instances = new();

        public void Add(FrameworkElement root) => _instances.Add(root);

        public void DisposeAll()
        {
            List<Exception>? errors = null;
            var snapshot = _instances.ToArray();
            _instances.Clear();
            for (var index = snapshot.Length - 1; index >= 0; index--)
            {
                try { WclAvaloniaControlSync.DisposeRuntimeTree(snapshot[index]); }
                catch (Exception exception) { (errors ??= new List<Exception>()).Add(exception); }
            }
            if (errors is not null)
                throw new AggregateException("One or more generated WCL item-template visuals could not be disposed.", errors);
        }
    }

    private sealed class Registration
    {
        public readonly List<Action> Unsubscribe = new();
        public int IsDisposed;
    }
}

/// <summary>
/// Avalonia host for a WCL-owned layout tree. Native Avalonia controls provide leaf
/// measurement and rendering; WCL panels decide the geometry and cell placement.
/// </summary>
public sealed class WclRenderPresenter : Panel
{
    private readonly WclPanel _runtimeRoot;
    private WclFocusManager? _runtimeFocusManager;
    private bool _showingRuntimeAccessKeyCues;
    private bool _showingRuntimeKeyTips;
    private readonly Canvas _runtimeKeyTipLayer = new() { IsHitTestVisible = false, ClipToBounds = false, ZIndex = int.MaxValue };
    private TopLevel? _focusEventRoot;
    private readonly Dictionary<long, HashSet<FrameworkElement>> _runtimePointerOverElementsById = new();

    internal WclRenderPresenter(WclPanel runtimeRoot, IReadOnlyList<Control> nativeControls)
    {
        _runtimeRoot = runtimeRoot ?? throw new ArgumentNullException(nameof(runtimeRoot));
        WclAvaloniaControlSync.RegisterNativeControl(_runtimeRoot, this);
        // The root presenter represents the Window content viewport. Child layout may
        // legitimately overflow (for example, a MinWidth track in a narrow window),
        // but pixels must not escape the window's client area.
        ClipToBounds = true;
        WclAvaloniaRuntimeLifetime.Subscribe(
            _runtimeRoot,
            (EventHandler<WclLayoutInvalidatedEventArgs>)OnRuntimeLayoutInvalidated,
            handler => _runtimeRoot.LayoutInvalidated += handler,
            handler => _runtimeRoot.LayoutInvalidated -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(
            _runtimeRoot,
            (EventHandler)((_, _) => WclAvaloniaControlSync.RunOnUiThread(this, () => WclAvaloniaControlSync.Sync(_runtimeRoot, this))),
            handler => _runtimeRoot.StateChanged += handler,
            handler => _runtimeRoot.StateChanged -= handler);
        WclAvaloniaControlSync.TrackFocusState(_runtimeRoot, this);
        WclAvaloniaRuntimeLifetime.Track(_runtimeRoot, () => WclAvaloniaControlSync.CancelPendingSync(this));
        WclAvaloniaControlSync.Sync(_runtimeRoot, this);
        foreach (var nativeControl in nativeControls)
            Children.Add(nativeControl);
    }

    /// <summary>Gets the backend-neutral layout root rendered by this presenter.</summary>
    public WclPanel RuntimeRoot => _runtimeRoot;

    /// <summary>Gets the Runtime-owned focus manager for the top-level WCL presenter.</summary>
    public WclFocusManager? RuntimeFocusManager => _runtimeFocusManager;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Parent is WclRenderPresenter || _runtimeFocusManager is not null)
            return;

        _focusEventRoot = TopLevel.GetTopLevel(this);
        _runtimeFocusManager = new WclFocusManager(_runtimeRoot, new WclAvaloniaFocusHost(_focusEventRoot));
        if (_focusEventRoot is { } inputRoot)
        {
            inputRoot.AddHandler(InputElement.KeyDownEvent, OnNativeKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.KeyUpEvent, OnNativeKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.TextInputEvent, OnNativeTextInput, RoutingStrategies.Tunnel, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.PointerPressedEvent, OnNativePointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.PointerReleasedEvent, OnNativePointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.PointerMovedEvent, OnNativePointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
            inputRoot.AddHandler(InputElement.PointerWheelChangedEvent, OnNativePointerWheelChanged, RoutingStrategies.Bubble, handledEventsToo: true);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SetRuntimeAccessKeyCuesVisible(false);
        DismissRuntimeKeyTips();
        if (_runtimeFocusManager is not null)
        {
            if (_focusEventRoot is { } inputRoot)
            {
                inputRoot.RemoveHandler(InputElement.KeyDownEvent, OnNativeKeyDown);
                inputRoot.RemoveHandler(InputElement.KeyUpEvent, OnNativeKeyUp);
                inputRoot.RemoveHandler(InputElement.TextInputEvent, OnNativeTextInput);
                inputRoot.RemoveHandler(InputElement.PointerPressedEvent, OnNativePointerPressed);
                inputRoot.RemoveHandler(InputElement.PointerReleasedEvent, OnNativePointerReleased);
                inputRoot.RemoveHandler(InputElement.PointerMovedEvent, OnNativePointerMoved);
                inputRoot.RemoveHandler(InputElement.PointerWheelChangedEvent, OnNativePointerWheelChanged);
            }
            _focusEventRoot = null;
            _runtimePointerOverElementsById.Clear();
            _runtimeFocusManager.Dispose();
            _runtimeFocusManager = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void OnNativeKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled) return;
        var target = WclAvaloniaControlSync.FindRuntimeElementFromNativeSource(args.Source)
            ?? _runtimeFocusManager?.FocusedElement;
        if (target is not null)
        {
            var routedArgs = new WclKeyEventArgs(
                UIElement.KeyDownEvent,
                args.Key.ToString(),
                WclAvaloniaControlSync.ToWclModifiers(args.KeyModifiers));
            target.RaiseEvent(routedArgs);
            if (routedArgs.Handled) args.Handled = true;
        }

        if (args.Handled || _runtimeFocusManager is null)
            return;

        if (args.Key is Key.LeftAlt or Key.RightAlt)
        {
            SetRuntimeAccessKeyCuesVisible(true);
            ShowRuntimeKeyTips();
            return;
        }

        if (args.Key == Key.Escape && _showingRuntimeKeyTips)
        {
            DismissRuntimeKeyTips();
            args.Handled = true;
            return;
        }

        var spatialDirection = args.Key switch
        {
            Key.Left => WclFocusNavigationDirection.Left,
            Key.Right => WclFocusNavigationDirection.Right,
            Key.Up => WclFocusNavigationDirection.Up,
            Key.Down => WclFocusNavigationDirection.Down,
            _ => (WclFocusNavigationDirection?)null
        };
        if (spatialDirection is { } spatialMoveDirection && args.KeyModifiers == KeyModifiers.None &&
            _runtimeFocusManager.MoveFocus(spatialMoveDirection))
        {
            args.Handled = true;
            return;
        }
        if (args.Key != Key.Tab) return;
        if (args.KeyModifiers != KeyModifiers.None && args.KeyModifiers != KeyModifiers.Shift)
            return;

        // Native popup/template descendants retain their own keyboard traversal.
        var nativeFocusedElement = _focusEventRoot?.FocusManager?.GetFocusedElement();
        if (nativeFocusedElement is not null)
        {
            var runtimeFocusedElement = _runtimeFocusManager.FocusedElement;
            var expectedNativeElement = runtimeFocusedElement is null
                ? null
                : WclAvaloniaControlSync.GetNativeFocusTarget(runtimeFocusedElement);
            if (!ReferenceEquals(nativeFocusedElement, expectedNativeElement)) return;
        }

        var direction = (args.KeyModifiers & KeyModifiers.Shift) != 0
            ? WclFocusNavigationDirection.Previous
            : WclFocusNavigationDirection.Next;
        if (_runtimeFocusManager.MoveFocus(direction)) args.Handled = true;
    }

    private void OnNativeKeyUp(object? sender, KeyEventArgs args)
    {
        if (!args.Handled)
        {
            var target = WclAvaloniaControlSync.FindRuntimeElementFromNativeSource(args.Source)
                ?? _runtimeFocusManager?.FocusedElement;
            if (target is not null)
            {
                var routedArgs = new WclKeyEventArgs(UIElement.KeyUpEvent, args.Key.ToString(),
                    WclAvaloniaControlSync.ToWclModifiers(args.KeyModifiers));
                target.RaiseEvent(routedArgs);
                if (routedArgs.Handled) args.Handled = true;
            }
        }

        if (args.Key is Key.LeftAlt or Key.RightAlt)
            SetRuntimeAccessKeyCuesVisible(false);
    }

    private void ShowRuntimeKeyTips()
    {
        if (_showingRuntimeKeyTips) return;
        _showingRuntimeKeyTips = true;
        if (!Children.Contains(_runtimeKeyTipLayer))
            Children.Add(_runtimeKeyTipLayer);
        _runtimeKeyTipLayer.Arrange(new Rect(0, 0, Bounds.Width, Bounds.Height));
        VisitAccessKeyTargets(target => target.RaiseEvent(new WclRoutedEventArgs(UIElement.AccessKeyDisplayRequestedEvent)));
        RefreshRuntimeKeyTips();
    }

    private void DismissRuntimeKeyTips()
    {
        if (!_showingRuntimeKeyTips) return;
        VisitAccessKeyTargets(target => target.RaiseEvent(new WclRoutedEventArgs(UIElement.AccessKeyDisplayDismissedEvent)));
        _showingRuntimeKeyTips = false;
        _runtimeKeyTipLayer.Children.Clear();
        Children.Remove(_runtimeKeyTipLayer);
    }

    private void VisitAccessKeyTargets(Action<FrameworkElement> action)
    {
        var focusManager = _runtimeFocusManager;
        if (focusManager is null) return;
        var activeFocusScope = focusManager.ActiveFocusScope ?? _runtimeRoot;
        var activeAccessKeyScope = WclAccessKeyManager.GetActiveAccessKeyScope(_runtimeRoot, focusManager);
        var tabStops = focusManager.GetTabStops().ToHashSet();
        Visit(_runtimeRoot);

        void Visit(UIElement element)
        {
            if (element is FrameworkElement candidate &&
                !string.IsNullOrEmpty(WclAccessKeyManager.GetAccessKey(candidate)) &&
                ReferenceEquals(WclAccessKeyManager.GetAccessKeyScopeForElement(candidate, activeFocusScope), activeAccessKeyScope) &&
                IsEligibleAccessKeyOwner(candidate) &&
                (candidate is WclButton or WclCheckBox || tabStops.Contains(candidate)))
                action(candidate);
            foreach (var child in element.VisualChildren)
                Visit(child);
        }
    }

    private void RefreshRuntimeKeyTips()
    {
        _runtimeKeyTipLayer.Children.Clear();
        if (!_showingRuntimeKeyTips) return;
        VisitAccessKeyTargets(owner =>
        {
            var placement = WclAccessKeyManager.GetKeyTipPlacementMode(owner);
            if (placement == WclKeyTipPlacementMode.Hidden) return;
            var targetElement = WclAccessKeyManager.GetKeyTipTarget(owner) ?? owner;
            var nativeTarget = WclAvaloniaControlSync.GetNativeFocusTarget(targetElement)
                ?? WclAvaloniaControlSync.GetNativeFocusTarget(owner);
            if (nativeTarget is null) return;
            var origin = nativeTarget.TranslatePoint(new Point(0, 0), this);
            if (origin is null && !ReferenceEquals(targetElement, owner))
            {
                nativeTarget = WclAvaloniaControlSync.GetNativeFocusTarget(owner);
                origin = nativeTarget?.TranslatePoint(new Point(0, 0), this);
            }
            if (nativeTarget is null || origin is null) return;
            var bounds = new Rect(origin.Value, nativeTarget.Bounds.Size);
            var badge = new Border
            {
                Background = Brushes.LightYellow,
                BorderBrush = Brushes.DarkSlateGray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(5, 2),
                Child = new TextBlock
                {
                    Text = WclAccessKeyManager.GetAccessKey(owner).ToUpper(CultureInfo.CurrentCulture),
                    FontSize = 12,
                    FontWeight = FontWeight.Bold,
                    Foreground = Brushes.Black
                }
            };
            badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var badgeSize = badge.DesiredSize;
            var left = placement switch
            {
                WclKeyTipPlacementMode.Left => bounds.Left - badgeSize.Width,
                WclKeyTipPlacementMode.Right => bounds.Right,
                WclKeyTipPlacementMode.Center => bounds.Left + (bounds.Width - badgeSize.Width) / 2,
                _ => bounds.Left + (bounds.Width - badgeSize.Width) / 2
            };
            var top = placement switch
            {
                WclKeyTipPlacementMode.Top => bounds.Top - badgeSize.Height,
                WclKeyTipPlacementMode.Left or WclKeyTipPlacementMode.Right or WclKeyTipPlacementMode.Center => bounds.Top + (bounds.Height - badgeSize.Height) / 2,
                _ => bounds.Bottom
            };
            left += WclAccessKeyManager.GetKeyTipHorizontalOffset(owner);
            top += WclAccessKeyManager.GetKeyTipVerticalOffset(owner);
            _runtimeKeyTipLayer.Children.Add(badge);
            Canvas.SetLeft(badge, left);
            Canvas.SetTop(badge, top);
        });
    }

    private void SetRuntimeAccessKeyCuesVisible(bool visible)
    {
        _showingRuntimeAccessKeyCues = visible;
        var focusManager = _runtimeFocusManager;
        var activeScope = focusManager is null
            ? _runtimeRoot
            : WclAccessKeyManager.GetActiveAccessKeyScope(_runtimeRoot, focusManager);
        var activeFocusScope = focusManager?.ActiveFocusScope ?? _runtimeRoot;
        foreach (var accessText in this.GetVisualDescendants().OfType<global::Avalonia.Controls.Primitives.AccessText>())
        {
            var runtimeText = WclAvaloniaControlSync.FindRuntimeElementFromNativeSource(accessText);
            var accessKeyOwner = FindAccessKeyOwner(runtimeText);
            var elementScope = accessKeyOwner is null
                ? null
                : WclAccessKeyManager.GetAccessKeyScopeForElement(accessKeyOwner, activeFocusScope);
            var isInActiveScope = accessKeyOwner is not null && ReferenceEquals(elementScope, activeScope);
            accessText.ShowAccessKey = visible && isInActiveScope &&
                accessKeyOwner is not null && IsEligibleAccessKeyOwner(accessKeyOwner);
        }
    }

    private static FrameworkElement? FindAccessKeyOwner(FrameworkElement? element)
    {
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is WclButton or WclCheckBox &&
                current is FrameworkElement frameworkElement &&
                !string.IsNullOrEmpty(WclAccessKeyManager.GetAccessKey(frameworkElement)))
                return frameworkElement;
        }
        return null;
    }

    private static bool IsEligibleAccessKeyOwner(FrameworkElement element)
    {
        if (string.IsNullOrEmpty(WclAccessKeyManager.GetAccessKey(element)))
            return false;
        for (UIElement? current = element; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement &&
                (!frameworkElement.IsEnabled || frameworkElement.Visibility != WclVisibility.Visible))
                return false;
        }
        return true;
    }

    private void OnNativeTextInput(object? sender, TextInputEventArgs args)
    {
        if (args.Handled) return;

        // TextInput carries the character produced by the active keyboard layout or IME.
        // KeyDown.Key is a virtual-key identity and may not match the character shown in a KeyTip.
        if (_showingRuntimeKeyTips && _runtimeFocusManager is { } focusManager &&
            WclAccessKeyManager.TryInvokeAccessKey(_runtimeRoot, args.Text ?? string.Empty, focusManager, out var invokedTarget))
        {
            args.Handled = true;
            if (invokedTarget is null || WclAccessKeyManager.GetExitDisplayModeOnAccessKeyInvoked(invokedTarget))
                DismissRuntimeKeyTips();
            else
                RefreshRuntimeKeyTips();
            return;
        }

        var target = WclAvaloniaControlSync.FindRuntimeElementFromNativeSource(args.Source)
            ?? _runtimeFocusManager?.FocusedElement;
        if (target is null) return;
        var routedArgs = new WclTextInputEventArgs(UIElement.TextInputEvent, args.Text ?? string.Empty);
        target.RaiseEvent(routedArgs);
        if (routedArgs.Handled) args.Handled = true;
    }

    private void OnNativePointerPressed(object? sender, PointerPressedEventArgs args) =>
        RouteNativePointerEvent(UIElement.PointerPressedEvent, args);

    private void OnNativePointerReleased(object? sender, PointerReleasedEventArgs args) =>
        RouteNativePointerEvent(UIElement.PointerReleasedEvent, args);

    private void OnNativePointerMoved(object? sender, PointerEventArgs args) =>
        RouteNativePointerEvent(UIElement.PointerMovedEvent, args);

    private void OnNativePointerWheelChanged(object? sender, PointerWheelEventArgs args) =>
        RouteNativePointerEvent(UIElement.PointerWheelChangedEvent, args);

    private FrameworkElement? FindRuntimeElementAtPointer(PointerEventArgs args)
    {
        FrameworkElement? best = null;
        var bestDepth = -1;
        var bestArea = double.PositiveInfinity;

        void Visit(UIElement element, int depth)
        {
            if (element is FrameworkElement frameworkElement &&
                WclAvaloniaControlSync.GetNativeControl(frameworkElement) is { } native &&
                native.IsVisible && native.Bounds.Width > 0 && native.Bounds.Height > 0 &&
                native.GetVisualParent() is { } nativeParent)
            {
                var localPoint = args.GetPosition(nativeParent);
                if (native.Bounds.Contains(localPoint))
                {
                    var area = native.Bounds.Width * native.Bounds.Height;
                    if (depth > bestDepth || depth == bestDepth && area <= bestArea)
                    {
                        best = frameworkElement;
                        bestDepth = depth;
                        bestArea = area;
                    }
                }
            }

            foreach (var child in element.VisualChildren)
                Visit(child, depth + 1);
        }

        Visit(_runtimeRoot, 0);
        return best;
    }

    private void UpdateRuntimePointerOver(FrameworkElement? target, PointerEventArgs args)
    {
        var pointerId = args.Pointer.Id;
        _runtimePointerOverElementsById.TryGetValue(pointerId, out var previousSet);
        previousSet ??= new HashSet<FrameworkElement>();
        var current = new List<FrameworkElement>();
        for (UIElement? element = target; element is not null; element = element.Parent)
        {
            if (element is FrameworkElement frameworkElement)
                current.Add(frameworkElement);
        }
        var currentSet = current.ToHashSet();

        // PointerEntered / PointerExited are direct events. Each element whose
        // bounds changes hover state gets its own notification, including parents
        // such as a Button when the hit target is its content TextBlock. Track each
        // active pointer independently so simultaneous touch/mouse pointers do not
        // overwrite one another's hover/capture state.
        foreach (var previous in previousSet.Where(element => !currentSet.Contains(element)).ToArray())
            RaiseRuntimeDirectPointerEvent(previous, UIElement.PointerExitedEvent, args);
        foreach (var element in current.AsEnumerable().Reverse())
        {
            if (!previousSet.Contains(element))
                RaiseRuntimeDirectPointerEvent(element, UIElement.PointerEnteredEvent, args);
        }

        if (currentSet.Count == 0)
            _runtimePointerOverElementsById.Remove(pointerId);
        else
            _runtimePointerOverElementsById[pointerId] = currentSet;
    }

    private void RaiseRuntimeDirectPointerEvent(FrameworkElement target, WclRoutedEvent routedEvent, PointerEventArgs args)
    {
        if (_focusEventRoot is null) return;
        var nativeTarget = WclAvaloniaControlSync.GetNativeControl(target) ?? _focusEventRoot;
        var position = args.GetPosition(nativeTarget);
        var routedArgs = new WclPointerEventArgs(
            routedEvent,
            new WclPoint(position.X, position.Y),
            args.Pointer.Id,
            WclAvaloniaControlSync.ToWclPointerButton(args),
            WclAvaloniaControlSync.ToWclModifiers(args.KeyModifiers),
            isPrimary: args.Pointer.IsPrimary);
        target.RaiseEvent(routedArgs);
        if (routedArgs.Handled) args.Handled = true;
    }

    private void RouteNativePointerEvent(WclRoutedEvent routedEvent, PointerEventArgs args)
    {
        // Pointer events bubble after native controls have processed them. Runtime
        // handlers still need their own route even when Avalonia already marked the
        // native event handled; handledEventsToo is intentional on the TopLevel hook.
        if (_focusEventRoot is null) return;
        var target = WclAvaloniaControlSync.FindRuntimeElementFromNativeSource(args.Source)
            ?? FindRuntimeElementAtPointer(args);
        if (routedEvent == UIElement.PointerMovedEvent)
            UpdateRuntimePointerOver(target, args);
        if (target is null) return;
        var nativeTarget = WclAvaloniaControlSync.GetNativeControl(target) ?? _focusEventRoot;
        var position = args.GetPosition(nativeTarget);
        var wheelDelta = args is PointerWheelEventArgs wheel
            ? new WclPoint(wheel.Delta.X, wheel.Delta.Y)
            : default;
        var routedArgs = new WclPointerEventArgs(
            routedEvent,
            new WclPoint(position.X, position.Y),
            args.Pointer.Id,
            WclAvaloniaControlSync.ToWclPointerButton(args),
            WclAvaloniaControlSync.ToWclModifiers(args.KeyModifiers),
            wheelDelta,
            args.Pointer.IsPrimary);
        target.RaiseEvent(routedArgs);
        if (routedArgs.Handled) args.Handled = true;
    }

    private void OnRuntimeLayoutInvalidated(object? sender, WclLayoutInvalidatedEventArgs args)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            WclAvaloniaControlSync.RunOnUiThread(this, () => OnRuntimeLayoutInvalidated(sender, args));
            return;
        }
        if (WclAvaloniaRuntimeLifetime.IsDisposed(_runtimeRoot)) return;
        if (args.Kind == WclLayoutInvalidationKind.Measure)
            InvalidateMeasure();
        else
            InvalidateArrange();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var traceLayout = WclLayoutDiagnostics.IsTraceEnabledFor(_runtimeRoot);
        var incomingSize = availableSize;
        // A nested presenter is only the native visual host for a panel already
        // measured by its ancestor's WCL layout tree. Measuring its RuntimeRoot
        // again from Avalonia can overwrite the correct width constraint with a
        // stale native constraint and undo text wrapping after a window resize.
        if (Parent is WclRenderPresenter)
        {
            var nestedResult = new Size(_runtimeRoot.DesiredSize.Width, _runtimeRoot.DesiredSize.Height);
            if (traceLayout)
                WclLayoutDiagnostics.Report(_runtimeRoot, WclRuntimeDiagnosticCodes.LayoutMeasureTrace,
                    WclDiagnosticSeverity.Info, "WclRenderPresenter.MeasureOverride",
                    $"Nested native presenter keeps RuntimeRoot desired size. AvaloniaAvailable={incomingSize}; " +
                    $"RuntimeDesired={WclLayoutDiagnostics.FormatSize(_runtimeRoot.DesiredSize)}; " +
                    $"RuntimeMeasureValid={_runtimeRoot.IsMeasureValid}.");
            return nestedResult;
        }

        // Avalonia may measure Window content with an infinite constraint before
        // arranging it to the actual client area. WCL Grid must see the viewport
        // width during Measure so Auto rows can measure wrapped text at the width
        // that will actually be arranged. Otherwise the Star row is treated as Auto
        // during Measure and its stale track sizes can consume the lower viewport.
        // Only the Window's actual content root should replace an initial infinite
        // measure with the client size. A presenter inside ScrollViewer must keep
        // the infinite scrolling axis so its full document contributes to Extent.
        if (TopLevel.GetTopLevel(this) is Window window && ReferenceEquals(window.Content, this))
        {
            var clientSize = window.ClientSize;
            availableSize = new Size(
                double.IsPositiveInfinity(availableSize.Width) && clientSize.Width > 0
                    ? clientSize.Width : availableSize.Width,
                double.IsPositiveInfinity(availableSize.Height) && clientSize.Height > 0
                    ? clientSize.Height : availableSize.Height);
        }

        _runtimeRoot.Measure(new WclSize(availableSize.Width, availableSize.Height));
        var result = new Size(_runtimeRoot.DesiredSize.Width, _runtimeRoot.DesiredSize.Height);
        if (traceLayout)
        {
            var clientSizeText = TopLevel.GetTopLevel(this) is Window owner
                ? owner.ClientSize.ToString()
                : "(unavailable)";
            WclLayoutDiagnostics.Report(_runtimeRoot, WclRuntimeDiagnosticCodes.LayoutMeasureTrace,
                WclDiagnosticSeverity.Info, "WclRenderPresenter.MeasureOverride",
                $"Root native presenter constraint bridge. AvaloniaIncoming={incomingSize}; " +
                $"EffectiveConstraint={availableSize}; WindowClient={clientSizeText}; " +
                $"RuntimeDesired={WclLayoutDiagnostics.FormatSize(_runtimeRoot.DesiredSize)}; " +
                $"RuntimeMeasureValid={_runtimeRoot.IsMeasureValid}.");
        }
        return result;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var traceLayout = WclLayoutDiagnostics.IsTraceEnabledFor(_runtimeRoot);
        var isRootPresenter = Parent is not WclRenderPresenter;
        // A nested presenter is a native host for a WCL panel that its parent has
        // already arranged. Keep nested presenters in the same viewport coordinate
        // space as the WCL tree; arranging the runtime root again here would reset
        // its child coordinates and apply the panel's margin a second time.
        if (Parent is not WclRenderPresenter)
            _runtimeRoot.Arrange(new WclRect(0, 0, finalSize.Width, finalSize.Height));

        foreach (var child in _runtimeRoot.VisualChildren.OfType<FrameworkElement>())
        {
            if (WclAvaloniaControlSync.TryGetRegisteredNativeControl(child) is WclRenderPresenter nestedPresenter)
                nestedPresenter.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        }
        if (_showingRuntimeKeyTips)
        {
            _runtimeKeyTipLayer.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
            RefreshRuntimeKeyTips();
        }

        if (traceLayout)
            WclLayoutDiagnostics.Report(_runtimeRoot, WclRuntimeDiagnosticCodes.LayoutArrangeTrace,
                WclDiagnosticSeverity.Info, "WclRenderPresenter.ArrangeOverride",
                $"{(isRootPresenter ? "Root" : "Nested")} native presenter arrange. FinalSize={finalSize}; " +
                $"RuntimeSlot={WclLayoutDiagnostics.FormatRect(_runtimeRoot.LayoutSlot)}; " +
                $"RuntimeArranged={WclLayoutDiagnostics.FormatRect(_runtimeRoot.ArrangedRect)}; " +
                $"RuntimeArrangeValid={_runtimeRoot.IsArrangeValid}.");
        return finalSize;
    }
}

internal sealed class WclAvaloniaElementProxy : FrameworkElement, IWclAvaloniaRuntimeControl
{
    public WclAvaloniaElementProxy(Control nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
    }

    public Control NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }
}



internal sealed class WclAvaloniaFocusHost(TopLevel? topLevel) : IWclFocusHost
{
    public bool TryFocus(FrameworkElement element, WclFocusNavigationMethod method)
    {
        var nativeControl = WclAvaloniaControlSync.GetNativeFocusTarget(element);
        var nativeMethod = method switch
        {
            WclFocusNavigationMethod.Tab => NavigationMethod.Tab,
            WclFocusNavigationMethod.Directional => NavigationMethod.Directional,
            WclFocusNavigationMethod.Pointer => NavigationMethod.Pointer,
            _ => NavigationMethod.Unspecified
        };
        return nativeControl?.Focus(nativeMethod, KeyModifiers.None) == true && nativeControl.IsFocused;
    }

    public void ClearFocus()
    {
        topLevel?.FocusManager?.Focus(null!, NavigationMethod.Unspecified, KeyModifiers.None);
    }
}

public interface IWclAvaloniaRuntimeControl
{
    /// <summary>Gets the native Avalonia control hosted by this runtime proxy.</summary>
    Control NativeControl { get; }
}

internal sealed class WclAvaloniaButtonProxy : WclButton, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    private bool _isPointerOver;
    private bool _isPressed;

    public WclAvaloniaButtonProxy(Wcl.Controls.WclButton nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => { SyncToNative(); UpdatePlatformVisualStates(); }),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<global::Avalonia.Interactivity.RoutedEventArgs>)((_, _) => RaiseClick()),
            handler => NativeControl.Click += handler, handler => NativeControl.Click -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<AvaloniaPropertyChangedEventArgs>)((_, args) =>
            {
                if (args.Property == InputElement.IsEffectivelyEnabledProperty)
                    UpdatePlatformVisualStates();
            }),
            handler => NativeControl.PropertyChanged += handler, handler => NativeControl.PropertyChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { _isPointerOver = true; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerEntered += handler, handler => NativeControl.PointerEntered -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { _isPointerOver = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerExited += handler, handler => NativeControl.PointerExited -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { if (IsEnabled) _isPressed = true; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerPressed += handler, handler => NativeControl.PointerPressed -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerReleasedEventArgs>)((_, _) => { _isPressed = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerReleased += handler, handler => NativeControl.PointerReleased -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerCaptureLostEventArgs>)((_, _) => { _isPressed = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerCaptureLost += handler, handler => NativeControl.PointerCaptureLost -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (!ReferenceEquals(args.NewFocusedElement, NativeControl)) return;
                SetFocusStateFromPlatform(true);
            }),
            handler => NativeControl.GotFocus += handler, handler => NativeControl.GotFocus -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (!ReferenceEquals(args.OldFocusedElement, NativeControl)) return;
                SetFocusStateFromPlatform(false);
            }),
            handler => NativeControl.LostFocus += handler, handler => NativeControl.LostFocus -= handler);
        SyncToNative();
        UpdatePlatformVisualStates();
    }

    public Wcl.Controls.WclButton NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent, this);
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }

    private void UpdatePlatformVisualStates()
    {
        var commonState = !NativeControl.IsEffectivelyEnabled ? "Disabled"
            : _isPressed ? "Pressed"
            : _isPointerOver ? "PointerOver"
            : "Normal";
        WclVisualStateManager.GoToState(this, "CommonStates", commonState);
        WclVisualStateManager.GoToState(this, "FocusStates", IsFocused ? "Focused" : "Unfocused");
    }
}

internal sealed class WclAvaloniaCheckBoxProxy : WclCheckBox, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    private bool _isPointerOver;
    private bool _isPressed;

    public WclAvaloniaCheckBoxProxy(global::Wcl.Controls.WclCheckBox nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => { SyncToNative(); UpdatePlatformVisualStates(); }),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<AvaloniaPropertyChangedEventArgs>)((_, args) =>
            {
                if (args.Property == global::Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty)
                    UpdateIsCheckedFromPlatform(NativeControl.IsChecked);
                else if (args.Property == InputElement.IsEffectivelyEnabledProperty)
                    UpdatePlatformVisualStates();
            }),
            handler => NativeControl.PropertyChanged += handler, handler => NativeControl.PropertyChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { _isPointerOver = true; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerEntered += handler, handler => NativeControl.PointerEntered -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { _isPointerOver = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerExited += handler, handler => NativeControl.PointerExited -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerEventArgs>)((_, _) => { if (NativeControl.IsEffectivelyEnabled) _isPressed = true; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerPressed += handler, handler => NativeControl.PointerPressed -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerReleasedEventArgs>)((_, _) => { _isPressed = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerReleased += handler, handler => NativeControl.PointerReleased -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<PointerCaptureLostEventArgs>)((_, _) => { _isPressed = false; UpdatePlatformVisualStates(); }),
            handler => NativeControl.PointerCaptureLost += handler, handler => NativeControl.PointerCaptureLost -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<global::Avalonia.Interactivity.RoutedEventArgs>)((_, _) => RaiseClick()),
            handler => NativeControl.Click += handler, handler => NativeControl.Click -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (!ReferenceEquals(args.NewFocusedElement, NativeControl)) return;
                SetFocusStateFromPlatform(true);
            }),
            handler => NativeControl.GotFocus += handler, handler => NativeControl.GotFocus -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (!ReferenceEquals(args.OldFocusedElement, NativeControl)) return;
                SetFocusStateFromPlatform(false);
            }),
            handler => NativeControl.LostFocus += handler, handler => NativeControl.LostFocus -= handler);
        SyncToNative();
        UpdatePlatformVisualStates();
    }

    public global::Wcl.Controls.WclCheckBox NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdatePlatformVisualStates();
    }

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void UpdatePlatformVisualStates()
    {
        var commonState = !NativeControl.IsEffectivelyEnabled ? "Disabled"
            : _isPressed ? "Pressed"
            : _isPointerOver ? "PointerOver"
            : "Normal";
        var checkState = IsChecked switch
        {
            true => "Checked",
            null => "Indeterminate",
            _ => "Unchecked"
        };
        WclVisualStateManager.GoToState(this, "CommonStates", commonState);
        WclVisualStateManager.GoToState(this, "FocusStates", IsFocused ? "Focused" : "Unfocused");
        WclVisualStateManager.GoToState(this, "CheckStates", checkState);
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.IsThreeState = IsThreeState;
        NativeControl.IsChecked = IsChecked;
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent, this);
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaComboBoxProxy : Wcl.Runtime.WclComboBox, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;

    private IReadOnlyList<WclComboBoxItemData>? _nativeItemsSnapshot;
    private WclDataTemplate? _nativeTemplateSnapshot;
    private string? _nativeDisplayMemberPathSnapshot;
    private bool _syncing;
    private bool _isDetached;

    public WclAvaloniaComboBoxProxy(
        global::Wcl.Controls.WclComboBox nativeControl,
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
        : base(dispatcher, diagnosticSink, sourceLocation)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => _isDetached = true),
            handler => NativeControl.DetachedFromVisualTree += handler, handler => NativeControl.DetachedFromVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => { _isDetached = false; SyncToNative(); }),
            handler => NativeControl.AttachedToVisualTree += handler, handler => NativeControl.AttachedToVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<SelectionChangedEventArgs>)((_, _) =>
            {
                if (!_syncing) UpdateSelectedIndexFromPlatform(NativeControl.SelectedIndex);
            }),
            handler => NativeControl.SelectionChanged += handler, handler => NativeControl.SelectionChanged -= handler);
        SyncToNative();
    }

    public global::Wcl.Controls.WclComboBox NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        var itemsChanged = !ReferenceEquals(_nativeItemsSnapshot, Items);
        var templateChanged = !ReferenceEquals(_nativeTemplateSnapshot, ItemTemplate) ||
            _nativeDisplayMemberPathSnapshot != DisplayMemberPath;
        if (itemsChanged || templateChanged)
            WclAvaloniaRuntimeLifetime.DisposeTemplateInstances(this);
        if (_isDetached) return;
        _syncing = true;
        try
        {
            if (itemsChanged)
            {
                NativeControl.Items.Clear();
                if ((ItemTemplate is not null || !string.IsNullOrWhiteSpace(DisplayMemberPath)) && ItemsSource is not null)
                {
                    foreach (var item in SourceItems) NativeControl.Items.Add(item);
                }
                else
                {
                    foreach (var item in Items)
                        NativeControl.Items.Add(new global::Wcl.Controls.WclComboBoxItem { Content = item.Content, IsEnabled = item.IsEnabled });
                }
                _nativeItemsSnapshot = Items;
            }
            if (templateChanged)
            {
                NativeControl.ItemTemplate = ItemTemplate is not null
                    ? new FuncDataTemplate<object?>((item, _) =>
                    {
                        var built = ItemTemplate.Build(item);
                        return built is FrameworkElement runtimeElement ? WclAvaloniaControlSync.GetNativeContent(runtimeElement) : null;
                    }, supportsRecycling: false)
                    : string.IsNullOrWhiteSpace(DisplayMemberPath) ? null
                    : new FuncDataTemplate<object?>((_, _) => new TextBlock { [!TextBlock.TextProperty] = new Binding(DisplayMemberPath) }, supportsRecycling: false);
                _nativeTemplateSnapshot = ItemTemplate;
                _nativeDisplayMemberPathSnapshot = DisplayMemberPath;
            }
            NativeControl.SelectedIndex = HasPendingSelectedIndex ? -1 : SelectedIndex;
            WclAvaloniaControlSync.Sync(this, NativeControl);
        }
        finally { _syncing = false; }
    }
}

internal sealed class WclAvaloniaItemsControlProxy : Wcl.Runtime.WclItemsControl, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;

    private IReadOnlyList<WclItemsControlItem>? _nativeItemsSnapshot;
    private WclDataTemplate? _nativeTemplateSnapshot;
    private string? _nativeDisplayMemberPathSnapshot;
    private WclControlTemplate? _nativeControlTemplateSnapshot;
    private bool _isDetached;

    public WclAvaloniaItemsControlProxy(
        global::Wcl.Controls.WclItemsControl nativeControl,
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
        : base(dispatcher, diagnosticSink, sourceLocation)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => _isDetached = true),
            handler => NativeControl.DetachedFromVisualTree += handler, handler => NativeControl.DetachedFromVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => { _isDetached = false; SyncToNative(); }),
            handler => NativeControl.AttachedToVisualTree += handler, handler => NativeControl.AttachedToVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        SyncToNative();
    }

    public global::Wcl.Controls.WclItemsControl NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        var itemsChanged = !ReferenceEquals(_nativeItemsSnapshot, Items);
        var templateChanged = !ReferenceEquals(_nativeTemplateSnapshot, ItemTemplate) ||
            _nativeDisplayMemberPathSnapshot != DisplayMemberPath;
        var controlTemplateChanged = !ReferenceEquals(_nativeControlTemplateSnapshot, Template);
        if (itemsChanged || templateChanged || controlTemplateChanged)
            WclAvaloniaRuntimeLifetime.DisposeTemplateInstances(this);
        if (_isDetached) return;
        if (itemsChanged)
        {
            NativeControl.Items.Clear();
            if ((ItemTemplate is not null || !string.IsNullOrWhiteSpace(DisplayMemberPath)) && ItemsSource is not null)
            {
                foreach (var item in SourceItems)
                    NativeControl.Items.Add(item);
            }
            else
            {
                foreach (var item in Items)
                    NativeControl.Items.Add(item.Text);
            }
            _nativeItemsSnapshot = Items;
        }
        if (templateChanged)
        {
            NativeControl.ItemTemplate = ItemTemplate is not null
                ? new FuncDataTemplate<object?>((item, _) =>
                {
                    var built = ItemTemplate.Build(item);
                    return built is FrameworkElement runtimeElement
                        ? WclAvaloniaControlSync.GetNativeContent(runtimeElement)
                        : null;
                }, supportsRecycling: false)
                : string.IsNullOrWhiteSpace(DisplayMemberPath) ? null
                : new FuncDataTemplate<object?>((_, _) =>
                    new TextBlock { [!TextBlock.TextProperty] = new Binding(DisplayMemberPath) }, supportsRecycling: false);
            _nativeTemplateSnapshot = ItemTemplate;
            _nativeDisplayMemberPathSnapshot = DisplayMemberPath;
        }
        if (controlTemplateChanged)
        {
            if (Template is null)
            {
                NativeControl.ClearValue(global::Avalonia.Controls.Primitives.TemplatedControl.TemplateProperty);
            }
            else
            {
                NativeControl.Template = new FuncControlTemplate<global::Avalonia.Controls.ItemsControl>((_, nameScope) =>
                {
                    var itemsPresenter = WclAvaloniaControlSync.GetNativeContent(FindTemplateName("PART_ItemsPresenter"))
                        as global::Avalonia.Controls.Presenters.ItemsPresenter
                        ?? throw new InvalidOperationException("ItemsControl ControlTemplate did not produce its PART_ItemsPresenter native part.");
                    nameScope.Register("PART_ItemsPresenter", itemsPresenter);
                    itemsPresenter.ItemsPanel = NativeControl.ItemsPanel;
                    return WclAvaloniaControlSync.GetNativeContent(PresentedContent)
                        ?? throw new InvalidOperationException("ItemsControl ControlTemplate did not produce a native visual root.");
                });
            }
            _nativeControlTemplateSnapshot = Template;
        }
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaListViewProxy : Wcl.Runtime.WclListView, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;

    private IReadOnlyList<WclListViewItemData>? _nativeItemsSnapshot;
    private WclDataTemplate? _nativeTemplateSnapshot;
    private string? _nativeDisplayMemberPathSnapshot;
    private string? _nativeGroupMemberPathSnapshot;
    private IReadOnlyList<WclListViewColumn>? _nativeGridViewSnapshot;
    private WclControlTemplate? _nativeControlTemplateSnapshot;
    private bool _syncing;
    private bool _isDetached;

    public WclAvaloniaListViewProxy(
        global::Wcl.Controls.WclListView nativeControl,
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
        : base(dispatcher, diagnosticSink, sourceLocation)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        Grid.SetIsSharedSizeScope(NativeControl, true);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => _isDetached = true),
            handler => NativeControl.DetachedFromVisualTree += handler, handler => NativeControl.DetachedFromVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<VisualTreeAttachmentEventArgs>)((_, _) => { _isDetached = false; SyncToNative(); }),
            handler => NativeControl.AttachedToVisualTree += handler, handler => NativeControl.AttachedToVisualTree -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<SelectionChangedEventArgs>)((_, _) =>
            {
                if (_syncing) return;
                if (SelectionMode is WclListViewSelectionMode.Multiple or WclListViewSelectionMode.Extended)
                    UpdateSelectedIndicesFromPlatform(NativeControl.SelectedSourceIndices);
                else
                    UpdateSelectedIndexFromPlatform(NativeControl.SelectedSourceIndex);
            }),
            handler => NativeControl.SelectionChanged += handler, handler => NativeControl.SelectionChanged -= handler);
        SyncToNative();
    }

    public global::Wcl.Controls.WclListView NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private static IDataTemplate CreateGridViewItemTemplate(IReadOnlyList<WclListViewColumn> definition) =>
        new FuncDataTemplate<object?>((_, _) =>
        {
            var grid = new Grid { ColumnSpacing = 12 };
            foreach (var column in definition)
            {
                var definition = column.Width is { } width
                    ? new ColumnDefinition(new GridLength(width, GridUnitType.Pixel))
                    : new ColumnDefinition(GridLength.Auto);
                if (column.Width is null)
                    definition.SharedSizeGroup = $"WclListViewColumn{grid.ColumnDefinitions.Count}";
                grid.ColumnDefinitions.Add(definition);
                var text = new TextBlock
                {
                    [!TextBlock.TextProperty] = new Binding(column.DisplayMemberPath),
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center
                };
                Grid.SetColumn(text, grid.ColumnDefinitions.Count - 1);
                grid.Children.Add(text);
            }
            return grid;
        }, supportsRecycling: false);

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        var itemsChanged = !ReferenceEquals(_nativeItemsSnapshot, Items) ||
            !string.Equals(_nativeGroupMemberPathSnapshot, GroupMemberPath, StringComparison.Ordinal);
        var templateChanged = !ReferenceEquals(_nativeTemplateSnapshot, ItemTemplate) ||
            _nativeDisplayMemberPathSnapshot != DisplayMemberPath ||
            !ReferenceEquals(_nativeGridViewSnapshot, GridView);
        var controlTemplateChanged = !ReferenceEquals(_nativeControlTemplateSnapshot, Template);
        if (itemsChanged || templateChanged || controlTemplateChanged)
            WclAvaloniaRuntimeLifetime.DisposeTemplateInstances(this);
        if (_isDetached) return;
        _syncing = true;
        try
        {
            NativeControl.GroupMemberPath = GroupMemberPath;
            NativeControl.SetItemAutomationNamePath(
                GridView is { Count: > 0 } ? GridView[0].DisplayMemberPath : DisplayMemberPath);
            NativeControl.IsVirtualizing = IsVirtualizing;
            if (FindTemplateName("PART_ItemsPresenter") is { } presenterElement &&
                WclAvaloniaControlSync.GetNativeContent(presenterElement) is global::Avalonia.Controls.Presenters.ItemsPresenter itemsPresenter)
            {
                itemsPresenter.ItemsPanel = NativeControl.ItemsPanel;
            }
            if (itemsChanged)
            {
                IEnumerable<object?> sourceItems =
                    (GridView is not null || ItemTemplate is not null || !string.IsNullOrWhiteSpace(DisplayMemberPath)) && ItemsSource is not null
                        ? SourceItems
                        : Items.Select(item => (object?)new global::Wcl.Controls.WclListViewItem { Content = item.Content, IsEnabled = item.IsEnabled });
                NativeControl.SetSourceItems(sourceItems);
                _nativeItemsSnapshot = Items;
                _nativeGroupMemberPathSnapshot = GroupMemberPath;
            }

            if (templateChanged)
            {
                if (GridView is not null)
                    NativeControl.SetGridViewColumns(GridView.Select(column => (column.Header, column.Width)).ToArray());
                else
                    NativeControl.SetGridViewColumns(Array.Empty<(string Header, double? Width)>());

                NativeControl.ItemTemplate = GridView is not null
                    ? CreateGridViewItemTemplate(GridView)
                    : ItemTemplate is not null
                        ? new FuncDataTemplate<object?>((item, _) =>
                        {
                            var built = ItemTemplate.Build(item);
                            return built is FrameworkElement runtimeElement ? WclAvaloniaControlSync.GetNativeContent(runtimeElement) : null;
                        }, supportsRecycling: false)
                        : string.IsNullOrWhiteSpace(DisplayMemberPath) ? null
                        : new FuncDataTemplate<object?>((_, _) => new TextBlock { [!TextBlock.TextProperty] = new Binding(DisplayMemberPath) }, supportsRecycling: false);
                _nativeTemplateSnapshot = ItemTemplate;
                _nativeDisplayMemberPathSnapshot = DisplayMemberPath;
                _nativeGridViewSnapshot = GridView;
            }
            NativeControl.IsSelectionEnabled = SelectionMode != WclListViewSelectionMode.None;
            NativeControl.SelectionMode = SelectionMode switch
            {
                WclListViewSelectionMode.Multiple => global::Avalonia.Controls.SelectionMode.Multiple | global::Avalonia.Controls.SelectionMode.Toggle,
                WclListViewSelectionMode.Extended => global::Avalonia.Controls.SelectionMode.Multiple,
                _ => global::Avalonia.Controls.SelectionMode.Single
            };
            if (SelectionMode is WclListViewSelectionMode.Multiple or WclListViewSelectionMode.Extended)
            {
                NativeControl.Selection.Clear();
                foreach (var sourceIndex in SelectedIndices)
                {
                    var nativeIndex = NativeControl.NativeIndexForSourceIndex(sourceIndex);
                    if (nativeIndex >= 0) NativeControl.Selection.Select(nativeIndex);
                }
            }
            else
            {
                NativeControl.SelectedSourceIndex = SelectionMode == WclListViewSelectionMode.None || HasPendingSelectedIndex
                    ? -1
                    : SelectedIndex;
            }
            if (Template is not null && (controlTemplateChanged || templateChanged))
            {
                // GridView setup also writes NativeControl.Template. Re-apply the
                // WCL template after any item-template change so the outer control
                // template continues to own the ItemsPresenter slot.
                NativeControl.Template = new FuncControlTemplate<global::Wcl.Controls.WclListView>((_, nameScope) =>
                {
                    var itemsPresenter = WclAvaloniaControlSync.GetNativeContent(FindTemplateName("PART_ItemsPresenter"))
                        as global::Avalonia.Controls.Presenters.ItemsPresenter
                        ?? throw new InvalidOperationException("ListView ControlTemplate did not produce its PART_ItemsPresenter native part.");
                    nameScope.Register("PART_ItemsPresenter", itemsPresenter);
                    itemsPresenter.ItemsPanel = NativeControl.ItemsPanel;
                    var visualRoot = WclAvaloniaControlSync.GetNativeContent(PresentedContent) as Control
                        ?? throw new InvalidOperationException("ListView ControlTemplate did not produce a native control visual root.");
                    if (GridView is not { Count: > 0 })
                        return visualRoot;

                    var itemsScroll = WclAvaloniaControlSync.GetNativeContent(FindTemplateName("PART_ScrollViewer"))
                        as global::Avalonia.Controls.ScrollViewer
                        ?? throw new InvalidOperationException("ListView ControlTemplate with GridView must contain a ScrollViewer named 'PART_ScrollViewer'.");
                    var header = NativeControl.CreateGridViewHeader(
                        GridView.Select(column => (column.Header, column.Width)).ToArray(), itemsScroll);
                    var layout = new global::Avalonia.Controls.Grid
                    {
                        RowDefinitions = new global::Avalonia.Controls.RowDefinitions("Auto,*")
                    };
                    global::Avalonia.Controls.Grid.SetIsSharedSizeScope(layout, true);
                    global::Avalonia.Controls.Grid.SetRow(header, 0);
                    global::Avalonia.Controls.Grid.SetRow(visualRoot, 1);
                    layout.Children.Add(header);
                    layout.Children.Add(visualRoot);
                    return layout;
                });
            }
            else if (controlTemplateChanged && Template is null && _nativeControlTemplateSnapshot is not null)
            {
                NativeControl.SetGridViewColumns(GridView is null
                    ? Array.Empty<(string Header, double? Width)>()
                    : GridView.Select(column => (column.Header, column.Width)).ToArray());
            }
            if (controlTemplateChanged)
                _nativeControlTemplateSnapshot = Template;
            WclAvaloniaControlSync.Sync(this, NativeControl);
        }
        finally
        {
            _syncing = false;
        }
    }
}

internal sealed class WclAvaloniaScrollViewerProxy : WclScrollViewer, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;

    public WclAvaloniaScrollViewerProxy(global::Wcl.Controls.WclScrollViewer nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        SyncToNative();
    }

    public global::Wcl.Controls.WclScrollViewer NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        // Measure the WCL content first so its nested WclRenderPresenter exposes
        // the complete desired extent to Avalonia's native ScrollViewer. Measuring
        // the native host first would see a stale (often viewport-sized) content
        // presenter and truncate vertical scrolling after initial layout / resize.
        _ = base.MeasureOverride(availableSize);
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private static global::Avalonia.Controls.Primitives.ScrollBarVisibility ToAvaloniaVisibility(WclScrollBarVisibility value) => value switch
    {
        WclScrollBarVisibility.Disabled => global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        WclScrollBarVisibility.Auto => global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        WclScrollBarVisibility.Hidden => global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
        WclScrollBarVisibility.Visible => global::Avalonia.Controls.Primitives.ScrollBarVisibility.Visible,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.HorizontalScrollBarVisibility = ToAvaloniaVisibility(HorizontalScrollBarVisibility);
        NativeControl.VerticalScrollBarVisibility = ToAvaloniaVisibility(VerticalScrollBarVisibility);
        NativeControl.BringIntoViewOnFocusChange = BringIntoViewOnFocusChange;
        if (AllowAutoHide is bool allowAutoHide)
            global::Avalonia.Controls.ScrollViewer.SetAllowAutoHide(NativeControl, allowAutoHide);
        else
            NativeControl.ClearValue(global::Avalonia.Controls.ScrollViewer.AllowAutoHideProperty);
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaTextBoxProxy : WclTextBox, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    public WclAvaloniaTextBoxProxy(Wcl.Controls.WclTextBox nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<AvaloniaPropertyChangedEventArgs>)((_, args) =>
            {
                if (args.Property == TextBox.TextProperty)
                    UpdateTextFromPlatform(NativeControl.Text);
            }),
            handler => NativeControl.PropertyChanged += handler, handler => NativeControl.PropertyChanged -= handler);
        SyncToNative();
    }

    public Wcl.Controls.WclTextBox NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize) =>
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        if (NativeControl.Text != Text) NativeControl.Text = Text;
        NativeControl.PlaceholderText = PlaceholderText;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.TextWrapping = TextWrapping == WclTextWrapping.Wrap
            ? global::Avalonia.Media.TextWrapping.Wrap
            : global::Avalonia.Media.TextWrapping.NoWrap;
        NativeControl.AcceptsReturn = AcceptsReturn;
        NativeControl.IsReadOnly = IsReadOnly;
        NativeControl.MaxLength = MaxLength;
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaTextBlockProxy : WclTextBlock, IWclAvaloniaRuntimeControl
{
    public WclAvaloniaTextBlockProxy(TextBlock nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        SyncToNative();
    }

    public TextBlock NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize) =>
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Text = Text;
        NativeControl.TextWrapping = TextWrapping == WclTextWrapping.Wrap
            ? global::Avalonia.Media.TextWrapping.Wrap
            : global::Avalonia.Media.TextWrapping.NoWrap;
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaBorderProxy : WclBorder, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    public WclAvaloniaBorderProxy(Border nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<WclLayoutInvalidatedEventArgs>)((_, args) =>
            {
                void Invalidate()
                {
                    if (WclAvaloniaRuntimeLifetime.IsDisposed(this)) return;
                    if (args.Kind == WclLayoutInvalidationKind.Measure) NativeControl.InvalidateMeasure();
                    else NativeControl.InvalidateArrange();
                }
                if (!Dispatcher.UIThread.CheckAccess()) WclAvaloniaControlSync.RunOnUiThread(this, Invalidate);
                else Invalidate();
            }),
            handler => LayoutInvalidated += handler, handler => LayoutInvalidated -= handler);
        SyncToNative();
    }

    public Border NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));

        // The native Border can arrange a nested presenter before the presenter's
        // parent chain has published its final bounds. If it receives the same size
        // again, Avalonia may skip ArrangeOverride and retain that early clipped state.
        // Request one final arrange after the Border has completed its own arrange.
        if (NativeControl.Child is WclRenderPresenter nestedPresenter)
            nestedPresenter.InvalidateArrange();
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.Child = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaContentControlProxy : WclControl, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    public WclAvaloniaContentControlProxy(ContentControl nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<WclLayoutInvalidatedEventArgs>)((_, args) =>
            {
                void Invalidate()
                {
                    if (WclAvaloniaRuntimeLifetime.IsDisposed(this)) return;
                    if (args.Kind == WclLayoutInvalidationKind.Measure) NativeControl.InvalidateMeasure();
                    else NativeControl.InvalidateArrange();
                }
                if (!Dispatcher.UIThread.CheckAccess()) WclAvaloniaControlSync.RunOnUiThread(this, Invalidate);
                else Invalidate();
            }),
            handler => LayoutInvalidated += handler, handler => LayoutInvalidated -= handler);
        SyncToNative();
    }

    public ContentControl NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaContentPresenterProxy : WclContentPresenter, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;
    public WclAvaloniaContentPresenterProxy(Border nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler)((_, _) => SyncToNative()),
            handler => StateChanged += handler, handler => StateChanged -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(this,
            (EventHandler<WclLayoutInvalidatedEventArgs>)((_, args) =>
            {
                void Invalidate()
                {
                    if (WclAvaloniaRuntimeLifetime.IsDisposed(this)) return;
                    if (args.Kind == WclLayoutInvalidationKind.Measure) NativeControl.InvalidateMeasure();
                    else NativeControl.InvalidateArrange();
                }
                if (!Dispatcher.UIThread.CheckAccess()) WclAvaloniaControlSync.RunOnUiThread(this, Invalidate);
                else Invalidate();
            }),
            handler => LayoutInvalidated += handler, handler => LayoutInvalidated -= handler);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }

    public Border NativeControl { get; }
    Control IWclAvaloniaRuntimeControl.NativeControl => NativeControl;

    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
        return new WclSize(NativeControl.DesiredSize.Width, NativeControl.DesiredSize.Height);
    }

    protected override void ArrangeOverride(WclSize finalSize)
    {
        base.ArrangeOverride(finalSize);
        NativeControl.Arrange(new Rect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.Child = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal static class WclAvaloniaControlSync
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, NativeControlHolder> NativeControls = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, RuntimeElementHolder> RuntimeElements = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, PendingUiSync> PendingUiSyncs = new();

    /// <summary>
    /// Runs immediately on Avalonia's UI thread or coalesces a pending callback per
    /// owner. The callback must read current Runtime state when it executes.
    /// </summary>
    public static bool EnsureUiThread(object owner, Action action)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(action);
        if (owner is FrameworkElement frameworkElement && WclAvaloniaRuntimeLifetime.IsDisposed(frameworkElement)) return false;
        if (Dispatcher.UIThread.CheckAccess()) return true;

        PostCoalesced(owner, action);
        return false;
    }

    public static void RunOnUiThread(object owner, Action action)
    {
        if (owner is FrameworkElement frameworkElement && WclAvaloniaRuntimeLifetime.IsDisposed(frameworkElement)) return;
        if (Dispatcher.UIThread.CheckAccess()) action();
        else PostCoalesced(owner, action);
    }

    private static void PostCoalesced(object owner, Action action)
    {
        var pending = PendingUiSyncs.GetValue(owner, static _ => new PendingUiSync());
        if (System.Threading.Volatile.Read(ref pending.IsDisposed) != 0) return;
        if (System.Threading.Interlocked.Exchange(ref pending.IsPending, 1) == 0)
        {
            try
            {
                Dispatcher.UIThread.Post(() =>
                {
                    System.Threading.Interlocked.Exchange(ref pending.IsPending, 0);
                    if (System.Threading.Volatile.Read(ref pending.IsDisposed) == 0)
                        action();
                });
            }
            catch
            {
                System.Threading.Interlocked.Exchange(ref pending.IsPending, 0);
                throw;
            }
        }
    }

    public static void CancelPendingSync(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        if (!PendingUiSyncs.TryGetValue(owner, out var pending)) return;
        System.Threading.Interlocked.Exchange(ref pending.IsDisposed, 1);
        System.Threading.Interlocked.Exchange(ref pending.IsPending, 0);
    }

    public static void DisposeRuntimeTree(FrameworkElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        List<Exception>? errors = null;
        try { root.DisposeBindings(); }
        catch (Exception exception) { (errors ??= new List<Exception>()).Add(exception); }

        var ordered = new List<FrameworkElement>();
        var pending = new Stack<FrameworkElement>();
        var visited = new HashSet<FrameworkElement>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current)) continue;
            ordered.Add(current);
            foreach (var child in current.VisualChildren.OfType<FrameworkElement>())
                pending.Push(child);
        }

        for (var index = ordered.Count - 1; index >= 0; index--)
        {
            var element = ordered[index];
            CancelPendingSync(element);
            if (NativeControls.TryGetValue(element, out var nativeHolder))
            {
                if (RuntimeElements.TryGetValue(nativeHolder.Control, out var runtimeHolder) && ReferenceEquals(runtimeHolder.Element, element))
                    RuntimeElements.Remove(nativeHolder.Control);
                NativeControls.Remove(element);
            }
            try { WclAvaloniaRuntimeLifetime.Dispose(element); }
            catch (Exception exception) { (errors ??= new List<Exception>()).Add(exception); }
        }
        if (errors is not null)
            throw new AggregateException("WCL Runtime window teardown encountered one or more cleanup failures.", errors);
    }

    private sealed class PendingUiSync
    {
        public int IsPending;
        public int IsDisposed;
    }

    public static void TrackFocusState(FrameworkElement source, Control target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        WclAvaloniaRuntimeLifetime.Subscribe(source,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (ReferenceEquals(args.NewFocusedElement, target))
                    source.SetFocusStateFromPlatform(true);
            }),
            handler => target.GotFocus += handler,
            handler => target.GotFocus -= handler);
        WclAvaloniaRuntimeLifetime.Subscribe(source,
            (EventHandler<FocusChangedEventArgs>)((_, args) =>
            {
                if (ReferenceEquals(args.OldFocusedElement, target))
                    source.SetFocusStateFromPlatform(false);
            }),
            handler => target.LostFocus += handler,
            handler => target.LostFocus -= handler);
    }

    public static void RegisterNativeControl(UIElement source, Control target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (NativeControls.TryGetValue(source, out var existing) && ReferenceEquals(existing.Control, target))
            return;

        if (NativeControls.TryGetValue(source, out existing))
        {
            if (RuntimeElements.TryGetValue(existing.Control, out var oldRuntime) && ReferenceEquals(oldRuntime.Element, source))
                RuntimeElements.Remove(existing.Control);
            NativeControls.Remove(source);
        }
        if (RuntimeElements.TryGetValue(target, out var replaced))
        {
            if (NativeControls.TryGetValue(replaced.Element, out var oldNative) && ReferenceEquals(oldNative.Control, target))
                NativeControls.Remove(replaced.Element);
            RuntimeElements.Remove(target);
        }

        NativeControls.Add(source, new NativeControlHolder(target));
        RuntimeElements.Add(target, new RuntimeElementHolder(source));
        if (source is FrameworkElement owner)
        {
            target.ZIndex = WclPanel.GetZIndex(owner);
            WclAvaloniaRuntimeLifetime.Subscribe(owner,
                (EventHandler)((_, _) => RunOnUiThread(owner, () => target.ZIndex = WclPanel.GetZIndex(owner))),
                handler => owner.StateChanged += handler,
                handler => owner.StateChanged -= handler);
            TrackDirectPointerEvents(owner, target);
        }
    }

    private static void TrackDirectPointerEvents(FrameworkElement owner, Control target)
    {
        WclAvaloniaRuntimeLifetime.Subscribe(owner,
            (EventHandler<PointerCaptureLostEventArgs>)((_, _) =>
                owner.RaiseEvent(new WclPointerEventArgs(UIElement.PointerCaptureLostEvent, default, 0,
                    WclPointerButton.None, WclKeyModifiers.None))),
            handler => target.PointerCaptureLost += handler,
            handler => target.PointerCaptureLost -= handler);
    }

    public static Control? TryGetRegisteredNativeControl(UIElement source) =>
        NativeControls.TryGetValue(source, out var holder) ? holder.Control : null;

    public static Control? GetNativeControl(UIElement source) => TryGetRegisteredNativeControl(source);

    public static FrameworkElement? FindRuntimeElementFromNativeSource(object? source)
    {
        if (source is not Visual visual) return null;
        for (Visual? current = visual; current is not null; current = current.GetVisualParent())
        {
            if (current is Control control && RuntimeElements.TryGetValue(control, out var holder) &&
                holder.Element is FrameworkElement frameworkElement)
                return frameworkElement;
        }
        return null;
    }

    public static WclKeyModifiers ToWclModifiers(KeyModifiers modifiers)
    {
        var result = WclKeyModifiers.None;
        if ((modifiers & KeyModifiers.Shift) != 0) result |= WclKeyModifiers.Shift;
        if ((modifiers & KeyModifiers.Control) != 0) result |= WclKeyModifiers.Control;
        if ((modifiers & KeyModifiers.Alt) != 0) result |= WclKeyModifiers.Alt;
        if ((modifiers & KeyModifiers.Meta) != 0) result |= WclKeyModifiers.Meta;
        return result;
    }

    public static WclPointerButton ToWclPointerButton(PointerEventArgs args)
    {
        if (args is PointerReleasedEventArgs released)
            return released.InitialPressMouseButton switch
            {
                MouseButton.Left => WclPointerButton.Left,
                MouseButton.Right => WclPointerButton.Right,
                MouseButton.Middle => WclPointerButton.Middle,
                MouseButton.XButton1 => WclPointerButton.XButton1,
                MouseButton.XButton2 => WclPointerButton.XButton2,
                _ => WclPointerButton.None
            };
        var properties = args.Properties;
        if (properties.IsLeftButtonPressed) return WclPointerButton.Left;
        if (properties.IsRightButtonPressed) return WclPointerButton.Right;
        if (properties.IsMiddleButtonPressed) return WclPointerButton.Middle;
        if (properties.IsXButton1Pressed) return WclPointerButton.XButton1;
        if (properties.IsXButton2Pressed) return WclPointerButton.XButton2;
        return WclPointerButton.None;
    }

    public static Control? GetNativeFocusTarget(FrameworkElement source) =>
        source is IWclAvaloniaRuntimeControl runtimeControl
            ? runtimeControl.NativeControl
            : TryGetRegisteredNativeControl(source);

    public static Control? GetNativeContent(UIElement? source, FrameworkElement? accessKeyOwner = null)
    {
        if (source is null)
            return null;
        if (source is IWclAvaloniaRuntimeControl runtimeControl)
            return runtimeControl.NativeControl;
        if (NativeControls.TryGetValue(source, out var holder))
        {
            if (source is WclTextBlock cachedTextBlock &&
                accessKeyOwner is not null &&
                !string.IsNullOrEmpty(WclAccessKeyManager.GetAccessKey(accessKeyOwner)) &&
                holder.Control is not global::Avalonia.Controls.Primitives.AccessText)
            {
                // Attached XAML properties are applied after the initial native proxy is
                // constructed. Upgrade an already materialized plain TextBlock once a key
                // is assigned, while leaving controls without keys unchanged.
                var accessText = new global::Avalonia.Controls.Primitives.AccessText
                {
                    Text = FormatAccessKeyText(cachedTextBlock.Text, WclAccessKeyManager.GetAccessKey(accessKeyOwner))
                };
                Sync(cachedTextBlock, accessText);
                TrackFocusState(cachedTextBlock, accessText);
                WclAvaloniaRuntimeLifetime.Subscribe(cachedTextBlock,
                    (EventHandler)((_, _) => RunOnUiThread(cachedTextBlock, () =>
                    {
                        accessText.Text = FormatAccessKeyText(
                            cachedTextBlock.Text,
                            WclAccessKeyManager.GetAccessKey(accessKeyOwner));
                        Sync(cachedTextBlock, accessText);
                    })),
                    handler => cachedTextBlock.StateChanged += handler,
                    handler => cachedTextBlock.StateChanged -= handler);
                RegisterNativeControl(cachedTextBlock, accessText);
                return accessText;
            }

            UpdateAccessText(source, holder.Control, accessKeyOwner);
            return holder.Control;
        }

        if (source is WclTextBlock textBlock)
        {
            var accessKey = accessKeyOwner is null
                ? string.Empty
                : WclAccessKeyManager.GetAccessKey(accessKeyOwner);
            TextBlock nativeText = string.IsNullOrEmpty(accessKey)
                ? new TextBlock()
                : new global::Avalonia.Controls.Primitives.AccessText();
            nativeText.Text = nativeText is global::Avalonia.Controls.Primitives.AccessText
                ? FormatAccessKeyText(textBlock.Text, accessKey)
                : textBlock.Text;
            Sync(textBlock, nativeText);
            TrackFocusState(textBlock, nativeText);
            WclAvaloniaRuntimeLifetime.Subscribe(textBlock,
                (EventHandler)((_, _) => RunOnUiThread(textBlock, () =>
                {
                    var currentAccessKey = accessKeyOwner is null
                        ? string.Empty
                        : WclAccessKeyManager.GetAccessKey(accessKeyOwner);
                    nativeText.Text = nativeText is global::Avalonia.Controls.Primitives.AccessText
                        ? FormatAccessKeyText(textBlock.Text, currentAccessKey)
                        : textBlock.Text;
                    Sync(textBlock, nativeText);
                })),
                handler => textBlock.StateChanged += handler,
                handler => textBlock.StateChanged -= handler);
            RegisterNativeControl(textBlock, nativeText);
            return nativeText;
        }

        return null;
    }

    private static void UpdateAccessText(UIElement source, Control nativeControl, FrameworkElement? accessKeyOwner)
    {
        if (source is WclTextBlock textBlock && nativeControl is global::Avalonia.Controls.Primitives.AccessText accessText && accessKeyOwner is not null)
        {
            accessText.Text = FormatAccessKeyText(
                textBlock.Text,
                WclAccessKeyManager.GetAccessKey(accessKeyOwner));
        }
    }

    private static string FormatAccessKeyText(string text, string accessKey)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        var starts = System.Globalization.StringInfo.ParseCombiningCharacters(text);
        var matchingIndex = -1;
        if (!string.IsNullOrEmpty(accessKey))
        {
            for (var index = 0; index < starts.Length; index++)
            {
                var length = (index + 1 < starts.Length ? starts[index + 1] : text.Length) - starts[index];
                if (string.Equals(text.Substring(starts[index], length), accessKey, StringComparison.CurrentCultureIgnoreCase))
                {
                    matchingIndex = index;
                    break;
                }
            }
        }

        var builder = new System.Text.StringBuilder(text.Length + 2);
        for (var index = 0; index < starts.Length; index++)
        {
            var length = (index + 1 < starts.Length ? starts[index + 1] : text.Length) - starts[index];
            var textElement = text.Substring(starts[index], length);
            if (index == matchingIndex)
                builder.Append('_');
            // AccessText uses a doubled underscore to represent a literal underscore.
            builder.Append(textElement.Replace("_", "__", StringComparison.Ordinal));
        }
        return builder.ToString();
    }

    private static Transform ToAvaloniaTransform(WclTransform transform)
    {
        if (transform is WclTransformGroup group)
        {
            var nativeGroup = new TransformGroup();
            foreach (var child in group.Children)
                nativeGroup.Children.Add(ToAvaloniaTransform(child));
            return nativeGroup;
        }

        return transform switch
        {
            WclTranslateTransform translate => new TranslateTransform(translate.X, translate.Y),
            WclScaleTransform scale => new ScaleTransform(scale.ScaleX, scale.ScaleY),
            WclRotateTransform rotate => new RotateTransform(rotate.Angle),
            _ => throw new InvalidOperationException($"Unsupported WCL render transform '{transform.GetType().Name}'.")
        };
    }

    public static void Sync(FrameworkElement source, Control target)
    {
        target.ZIndex = WclPanel.GetZIndex(source);
        if (source is WclTextBlock textSource && target is TextBlock textTarget)
        {
            // A WCL theme owns the implicit TextBlock typography through application
            // styles. Do not project metadata defaults as local Avalonia values, or they
            // would mask live theme text scaling. Explicit Runtime/XAML/style values keep
            // their normal local precedence.
            var hasWclThemeTypography = Application.Current?.Resources.ContainsKey("Wcl.TextScale") == true;
            if (textSource.HasValueSource(WclTextBlock.FontSizeProperty) || !hasWclThemeTypography)
                textTarget.FontSize = textSource.FontSize;
            else
                textTarget.ClearValue(TextBlock.FontSizeProperty);

            if (textSource.HasValueSource(WclTextBlock.FontWeightProperty) || !hasWclThemeTypography)
                textTarget.FontWeight = ToAvaloniaFontWeight(textSource.FontWeight);
            else
                textTarget.ClearValue(TextBlock.FontWeightProperty);

            if (textSource.HasValueSource(WclTextBlock.LineHeightProperty) && !double.IsNaN(textSource.LineHeight))
                textTarget.LineHeight = textSource.LineHeight;
            else
                textTarget.ClearValue(TextBlock.LineHeightProperty);
        }
        target.IsEnabled = source.IsEnabled;
        target.IsHitTestVisible = source.IsHitTestVisible;
        // The root presenter is the window content viewport and must always clip
        // overflow, independently of the root Runtime element's own clip setting.
        target.ClipToBounds = target is WclRenderPresenter || source.ClipToBounds;
        target.Opacity = source.Opacity;
        target.RenderTransform = source.RenderTransform is null ? null : ToAvaloniaTransform(source.RenderTransform);
        target.RenderTransformOrigin = new RelativePoint(source.RenderTransformOrigin.X, source.RenderTransformOrigin.Y, RelativeUnit.Relative);
        if (source.Focusable is { } focusable) target.Focusable = focusable;
        else target.ClearValue(InputElement.FocusableProperty);
        if (source.TabIndex is { } tabIndex) target.TabIndex = tabIndex;
        else target.ClearValue(InputElement.TabIndexProperty);
        if (source.AutomationName is { } automationName) AutomationProperties.SetName(target, automationName);
        else target.ClearValue(AutomationProperties.NameProperty);
        if (source.AutomationHelpText is { } automationHelpText) AutomationProperties.SetHelpText(target, automationHelpText);
        else target.ClearValue(AutomationProperties.HelpTextProperty);
        if (source.AutomationId is { } automationId) AutomationProperties.SetAutomationId(target, automationId);
        else target.ClearValue(AutomationProperties.AutomationIdProperty);
        target.IsVisible = source.Visibility == WclVisibility.Visible;
        target.Width = source.Width;
        target.Height = source.Height;
        // WCL Runtime owns Margin and has already incorporated it into ArrangedRect.
        // Copying it to the native control would make Avalonia apply the same inset again.
        target.Margin = default;
        target.HorizontalAlignment = source.HorizontalAlignment switch
        {
            WclHorizontalAlignment.Left => HorizontalAlignment.Left,
            WclHorizontalAlignment.Center => HorizontalAlignment.Center,
            WclHorizontalAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Stretch
        };
        target.VerticalAlignment = source.VerticalAlignment switch
        {
            WclVerticalAlignment.Top => VerticalAlignment.Top,
            WclVerticalAlignment.Center => VerticalAlignment.Center,
            WclVerticalAlignment.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Stretch
        };
    }

    private static FontWeight ToAvaloniaFontWeight(WclFontWeight weight) => weight switch
    {
        WclFontWeight.Normal => FontWeight.Normal,
        WclFontWeight.Medium => FontWeight.Medium,
        WclFontWeight.SemiBold => FontWeight.SemiBold,
        WclFontWeight.Bold => FontWeight.Bold,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Unsupported WCL font weight.")
    };

    private sealed record NativeControlHolder(Control Control);
    private sealed record RuntimeElementHolder(UIElement Element);
}
