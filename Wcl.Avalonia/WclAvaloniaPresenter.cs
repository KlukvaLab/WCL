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
using Wcl.Runtime;

namespace Wcl.Avalonia;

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
public sealed class WclAvaloniaPresenter : Panel
{
    private readonly WclPanel _runtimeRoot;
    private WclFocusManager? _runtimeFocusManager;
    private TopLevel? _focusEventRoot;

    internal WclAvaloniaPresenter(WclPanel runtimeRoot, IReadOnlyList<Control> nativeControls)
    {
        _runtimeRoot = runtimeRoot ?? throw new ArgumentNullException(nameof(runtimeRoot));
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
        if (Parent is WclAvaloniaPresenter || _runtimeFocusManager is not null)
            return;

        _focusEventRoot = TopLevel.GetTopLevel(this);
        _runtimeFocusManager = new WclFocusManager(_runtimeRoot, new WclAvaloniaFocusHost(_focusEventRoot));
        _focusEventRoot?.AddHandler(InputElement.KeyDownEvent, OnFocusNavigationKeyDown, RoutingStrategies.Tunnel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_runtimeFocusManager is not null)
        {
            _focusEventRoot?.RemoveHandler(InputElement.KeyDownEvent, OnFocusNavigationKeyDown);
            _focusEventRoot = null;
            _runtimeFocusManager.Dispose();
            _runtimeFocusManager = null;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void OnFocusNavigationKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Handled || args.Key != Key.Tab || _runtimeFocusManager is null)
            return;
        if (args.KeyModifiers != KeyModifiers.None && args.KeyModifiers != KeyModifiers.Shift)
            return;

        // Do not steal Tab from native popup/template descendants that do not
        // correspond to the Runtime element currently reported as focused.
        var nativeFocusedElement = _focusEventRoot?.FocusManager?.GetFocusedElement();
        if (nativeFocusedElement is not null)
        {
            var runtimeFocusedElement = _runtimeFocusManager.FocusedElement;
            var expectedNativeElement = runtimeFocusedElement is null
                ? null
                : WclAvaloniaControlSync.GetNativeFocusTarget(runtimeFocusedElement);
            if (!ReferenceEquals(nativeFocusedElement, expectedNativeElement))
                return;
        }

        var direction = (args.KeyModifiers & KeyModifiers.Shift) != 0
            ? WclFocusNavigationDirection.Previous
            : WclFocusNavigationDirection.Next;
        if (_runtimeFocusManager.MoveFocus(direction))
            args.Handled = true;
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
        // A nested presenter is only the native visual host for a panel already
        // measured by its ancestor's WCL layout tree. Measuring its RuntimeRoot
        // again from Avalonia can overwrite the correct width constraint with a
        // stale native constraint and undo text wrapping after a window resize.
        if (Parent is WclAvaloniaPresenter)
            return availableSize;

        // Avalonia may measure Window content with an infinite constraint before
        // arranging it to the actual client area. WCL Grid must see the viewport
        // width during Measure so Auto rows can measure wrapped text at the width
        // that will actually be arranged. Otherwise the Star row is treated as Auto
        // during Measure and its stale track sizes can consume the lower viewport.
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            var clientSize = window.ClientSize;
            availableSize = new Size(
                double.IsPositiveInfinity(availableSize.Width) && clientSize.Width > 0
                    ? clientSize.Width : availableSize.Width,
                double.IsPositiveInfinity(availableSize.Height) && clientSize.Height > 0
                    ? clientSize.Height : availableSize.Height);
        }

        _runtimeRoot.Measure(new WclSize(availableSize.Width, availableSize.Height));
        return new Size(_runtimeRoot.DesiredSize.Width, _runtimeRoot.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // A nested presenter is a native host for a WCL panel that its parent has
        // already arranged. Keep nested presenters in the same viewport coordinate
        // space as the WCL tree; arranging the runtime root again here would reset
        // its child coordinates and apply the panel's margin a second time.
        if (Parent is not WclAvaloniaPresenter)
            _runtimeRoot.Arrange(new WclRect(0, 0, finalSize.Width, finalSize.Height));

        foreach (var child in _runtimeRoot.VisualChildren.OfType<FrameworkElement>())
        {
            if (WclAvaloniaControlSync.TryGetRegisteredNativeControl(child) is WclAvaloniaPresenter nestedPresenter)
                nestedPresenter.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        }

        return finalSize;
    }
}

internal sealed class WclAvaloniaElementProxy : FrameworkElement
{
    public WclAvaloniaElementProxy(Control nativeControl)
    {
        NativeControl = nativeControl ?? throw new ArgumentNullException(nameof(nativeControl));
        WclAvaloniaControlSync.TrackFocusState(this, NativeControl);
    }

    public Control NativeControl { get; }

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
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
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
        NativeControl.Content = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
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

    public WclAvaloniaComboBoxProxy(global::Wcl.Controls.WclComboBox nativeControl, IWclDispatcher? dispatcher = null)
        : base(dispatcher)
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
            NativeControl.SelectedIndex = SelectedIndex;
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
    private bool _isDetached;

    public WclAvaloniaItemsControlProxy(global::Wcl.Controls.WclItemsControl nativeControl, IWclDispatcher? dispatcher = null)
        : base(dispatcher)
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
        if (itemsChanged || templateChanged)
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
        WclAvaloniaControlSync.Sync(this, NativeControl);
    }
}

internal sealed class WclAvaloniaListViewProxy : Wcl.Runtime.WclListView, IWclAvaloniaRuntimeControl
{
    protected override bool PaddingHandledByPlatform => true;

    private IReadOnlyList<WclListViewItemData>? _nativeItemsSnapshot;
    private WclDataTemplate? _nativeTemplateSnapshot;
    private string? _nativeDisplayMemberPathSnapshot;
    private IReadOnlyList<WclListViewColumn>? _nativeGridViewSnapshot;
    private bool _syncing;
    private bool _isDetached;

    public WclAvaloniaListViewProxy(global::Wcl.Controls.WclListView nativeControl, IWclDispatcher? dispatcher = null)
        : base(dispatcher)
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
                if (!_syncing) UpdateSelectedIndexFromPlatform(NativeControl.SelectedIndex);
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
        var itemsChanged = !ReferenceEquals(_nativeItemsSnapshot, Items);
        var templateChanged = !ReferenceEquals(_nativeTemplateSnapshot, ItemTemplate) ||
            _nativeDisplayMemberPathSnapshot != DisplayMemberPath ||
            !ReferenceEquals(_nativeGridViewSnapshot, GridView);
        if (itemsChanged || templateChanged)
            WclAvaloniaRuntimeLifetime.DisposeTemplateInstances(this);
        if (_isDetached) return;
        _syncing = true;
        try
        {
            if (itemsChanged)
            {
                NativeControl.Items.Clear();
                if ((GridView is not null || ItemTemplate is not null || !string.IsNullOrWhiteSpace(DisplayMemberPath)) && ItemsSource is not null)
                {
                    foreach (var item in SourceItems) NativeControl.Items.Add(item);
                }
                else
                {
                    foreach (var item in Items)
                        NativeControl.Items.Add(new global::Wcl.Controls.WclListViewItem { Content = item.Content, IsEnabled = item.IsEnabled });
                }
                _nativeItemsSnapshot = Items;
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
            NativeControl.SelectedIndex = SelectedIndex;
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
        NativeControl.Measure(new Size(availableSize.Width, availableSize.Height));
        _ = base.MeasureOverride(availableSize);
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
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.TextWrapping = TextWrapping == WclTextWrapping.Wrap
            ? global::Avalonia.Media.TextWrapping.Wrap
            : global::Avalonia.Media.TextWrapping.NoWrap;
        NativeControl.AcceptsReturn = AcceptsReturn;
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
    }

    private void SyncToNative()
    {
        if (!WclAvaloniaControlSync.EnsureUiThread(this, SyncToNative)) return;
        NativeControl.Padding = new Thickness(Padding.Left, Padding.Top, Padding.Right, Padding.Bottom);
        NativeControl.Child = WclAvaloniaControlSync.GetNativeContent(PresentedContent);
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
            NativeControls.Remove(element);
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
        NativeControls.Remove(source);
        NativeControls.Add(source, new NativeControlHolder(target));
    }

    public static Control? TryGetRegisteredNativeControl(UIElement source) =>
        NativeControls.TryGetValue(source, out var holder) ? holder.Control : null;

    public static Control? GetNativeFocusTarget(FrameworkElement source) =>
        source is IWclAvaloniaRuntimeControl runtimeControl
            ? runtimeControl.NativeControl
            : TryGetRegisteredNativeControl(source);

    public static Control? GetNativeContent(UIElement? source)
    {
        if (source is null)
            return null;
        if (source is IWclAvaloniaRuntimeControl runtimeControl)
            return runtimeControl.NativeControl;
        if (NativeControls.TryGetValue(source, out var holder))
            return holder.Control;

        if (source is WclTextBlock textBlock)
        {
            var nativeText = new TextBlock { Text = textBlock.Text };
            Sync(textBlock, nativeText);
            TrackFocusState(textBlock, nativeText);
            WclAvaloniaRuntimeLifetime.Subscribe(textBlock,
                (EventHandler)((_, _) => RunOnUiThread(textBlock, () =>
                {
                    nativeText.Text = textBlock.Text;
                    Sync(textBlock, nativeText);
                })),
                handler => textBlock.StateChanged += handler,
                handler => textBlock.StateChanged -= handler);
            RegisterNativeControl(textBlock, nativeText);
            return nativeText;
        }

        return null;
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
        target.IsEnabled = source.IsEnabled;
        target.IsHitTestVisible = source.IsHitTestVisible;
        // The root presenter is the window content viewport and must always clip
        // overflow, independently of the root Runtime element's own clip setting.
        target.ClipToBounds = target is WclAvaloniaPresenter || source.ClipToBounds;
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

    private sealed record NativeControlHolder(Control Control);
}
