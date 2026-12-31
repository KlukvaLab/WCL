namespace Wcl.Runtime;

/// <summary>Describes a change to an element's effective data context.</summary>
public sealed class WclDataContextChangedEventArgs(object? oldValue, object? newValue) : EventArgs
{
    public object? OldValue { get; } = oldValue;
    public object? NewValue { get; } = newValue;
}

/// <summary>
/// Base object for elements that participate in the WCL visual tree. Visual-tree mutation,
/// routed-event registration, and event delivery are thread-affine and must occur on the
/// owning UI thread; this runtime type does not provide cross-thread synchronization.
/// </summary>
public class UIElement : DependencyObject
{
    private readonly List<UIElement> _visualChildren = new();
    private readonly VisualChildrenCollection _readOnlyVisualChildren;
    private readonly Dictionary<WclRoutedEvent, List<InstanceHandlerRegistration>> _eventHandlers = new();
    private EventHandler<WclLayoutInvalidatedEventArgs>? _layoutInvalidated;
    private EventHandler? _visualTreeChanged;
    private UIElement? _parent;

    /// <summary>Initializes an element with an empty visual-child collection.</summary>
    public UIElement()
    {
        _readOnlyVisualChildren = new VisualChildrenCollection(this);
    }

    /// <summary>Raised when a key is pressed; bubbles from the focused element to the root.</summary>
    public static readonly WclRoutedEvent KeyDownEvent = WclRoutedEvent.Register<UIElement>("KeyDown", WclRoutingStrategy.Bubble);
    /// <summary>Raised when an access key activates this element; bubbles to the root.</summary>
    public static readonly WclRoutedEvent AccessKeyInvokedEvent = WclRoutedEvent.Register<UIElement>("AccessKeyInvoked", WclRoutingStrategy.Bubble);
    /// <summary>Raised when access-key keytips should be displayed; bubbles to the root.</summary>
    public static readonly WclRoutedEvent AccessKeyDisplayRequestedEvent = WclRoutedEvent.Register<UIElement>("AccessKeyDisplayRequested", WclRoutingStrategy.Bubble);
    /// <summary>Raised when access-key keytips should be dismissed; bubbles to the root.</summary>
    public static readonly WclRoutedEvent AccessKeyDisplayDismissedEvent = WclRoutedEvent.Register<UIElement>("AccessKeyDisplayDismissed", WclRoutingStrategy.Bubble);
    /// <summary>Raised when a key is released; bubbles from the focused element to the root.</summary>
    public static readonly WclRoutedEvent KeyUpEvent = WclRoutedEvent.Register<UIElement>("KeyUp", WclRoutingStrategy.Bubble);
    /// <summary>Raised when the input system commits text; bubbles from the focused element.</summary>
    public static readonly WclRoutedEvent TextInputEvent = WclRoutedEvent.Register<UIElement>("TextInput", WclRoutingStrategy.Bubble);
    /// <summary>Raised when a pointer presses a button; bubbles from the hit element to the root.</summary>
    public static readonly WclRoutedEvent PointerPressedEvent = WclRoutedEvent.Register<UIElement>("PointerPressed", WclRoutingStrategy.Bubble);
    /// <summary>Raised when a pointer releases a button; bubbles from the hit element to the root.</summary>
    public static readonly WclRoutedEvent PointerReleasedEvent = WclRoutedEvent.Register<UIElement>("PointerReleased", WclRoutingStrategy.Bubble);
    /// <summary>Raised when a pointer moves; bubbles from the hit element to the root.</summary>
    public static readonly WclRoutedEvent PointerMovedEvent = WclRoutedEvent.Register<UIElement>("PointerMoved", WclRoutingStrategy.Bubble);
    /// <summary>Raised when a pointer enters an element; this event is direct.</summary>
    public static readonly WclRoutedEvent PointerEnteredEvent = WclRoutedEvent.Register<UIElement>("PointerEntered", WclRoutingStrategy.Direct);
    /// <summary>Raised when a pointer leaves an element; this event is direct.</summary>
    public static readonly WclRoutedEvent PointerExitedEvent = WclRoutedEvent.Register<UIElement>("PointerExited", WclRoutingStrategy.Direct);
    /// <summary>Raised when a pointer capture is lost; this event is direct.</summary>
    public static readonly WclRoutedEvent PointerCaptureLostEvent = WclRoutedEvent.Register<UIElement>("PointerCaptureLost", WclRoutingStrategy.Direct);
    /// <summary>Raised when the pointer wheel changes; bubbles to the root.</summary>
    public static readonly WclRoutedEvent PointerWheelChangedEvent = WclRoutedEvent.Register<UIElement>("PointerWheelChanged", WclRoutingStrategy.Bubble);
    /// <summary>Raised when an element receives focus; bubbles to the root.</summary>
    public static readonly WclRoutedEvent GotFocusEvent = WclRoutedEvent.Register<UIElement>("GotFocus", WclRoutingStrategy.Bubble);
    /// <summary>Raised when an element loses focus; bubbles to the root.</summary>
    public static readonly WclRoutedEvent LostFocusEvent = WclRoutedEvent.Register<UIElement>("LostFocus", WclRoutingStrategy.Bubble);

    /// <summary>Gets the visual parent, or null when this element is detached.</summary>
    public UIElement? Parent
    {
        get { VerifyAccess(); return _parent; }
        private set => _parent = value;
    }

    /// <summary>Raised when this element or one of its descendants invalidates layout.</summary>
    public event EventHandler<WclLayoutInvalidatedEventArgs>? LayoutInvalidated
    {
        add { VerifyAccess(); _layoutInvalidated += value; }
        remove { VerifyAccess(); _layoutInvalidated -= value; }
    }

    /// <summary>Raised on an element and its descendants when an ancestor relationship changes.</summary>
    public event EventHandler? VisualTreeChanged
    {
        add { VerifyAccess(); _visualTreeChanged += value; }
        remove { VerifyAccess(); _visualTreeChanged -= value; }
    }

    /// <summary>Marks this element's measure and arrange results as stale.</summary>
    public void InvalidateMeasure()
    {
        VerifyAccess();
        if (this is FrameworkElement element)
            element.MarkMeasureInvalid();
        _layoutInvalidated?.Invoke(this, new WclLayoutInvalidatedEventArgs(WclLayoutInvalidationKind.Measure));
        if (Parent is FrameworkElement parent)
            parent.InvalidateMeasure();
    }

    /// <summary>Marks this element's arrange result as stale.</summary>
    public void InvalidateArrange()
    {
        VerifyAccess();
        if (this is FrameworkElement element)
            element.MarkArrangeInvalid();
        _layoutInvalidated?.Invoke(this, new WclLayoutInvalidatedEventArgs(WclLayoutInvalidationKind.Arrange));
        if (Parent is FrameworkElement parent)
            parent.InvalidateArrange();
    }

    /// <summary>Gets the read-only list of visual children owned by this element.</summary>
    public IReadOnlyList<UIElement> VisualChildren
    {
        get { VerifyAccess(); return _readOnlyVisualChildren; }
    }

    /// <summary>Adds a visual child, enforcing single-parent ownership and acyclic trees.</summary>
    protected void AddVisualChild(UIElement child)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(child);
        child.VerifyAccess();
        if (ReferenceEquals(child, this))
            throw new InvalidOperationException("An element cannot be its own visual child.");
        if (child.Parent is not null)
            throw new InvalidOperationException("The visual child already has a parent.");

        for (UIElement? ancestor = this; ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ReferenceEquals(ancestor, child))
                throw new InvalidOperationException("Adding this child would create a visual-tree cycle.");
        }

        child.Parent = this;
        _visualChildren.Add(child);
        child.OnVisualParentChanged();
        NotifyEffectiveEnabledStateChangedRecursively(child);
        child.NotifyVisualTreeChangedRecursively();
        OnVisualChildrenChanged();
    }

    /// <summary>Removes a visual child and clears its parent link.</summary>
    protected bool RemoveVisualChild(UIElement child)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(child);
        child.VerifyAccess();
        var childIndex = _visualChildren.IndexOf(child);
        if (childIndex < 0)
        {
            if (ReferenceEquals(child.Parent, this))
                throw new InvalidOperationException("The visual child references this parent but is missing from its child collection.");
            return false;
        }
        if (!ReferenceEquals(child.Parent, this))
            throw new InvalidOperationException("The visual child collection and parent link are inconsistent.");

        _visualChildren.RemoveAt(childIndex);
        child.Parent = null;
        child.OnVisualParentChanged();
        NotifyEffectiveEnabledStateChangedRecursively(child);
        child.NotifyVisualTreeChangedRecursively();
        OnVisualChildrenChanged();
        return true;
    }

    /// <summary>Atomically replaces a visual child while maintaining parent links.</summary>
    protected void ReplaceVisualChild(UIElement? oldChild, UIElement? newChild) =>
        ReplaceVisualChild(oldChild, newChild, onOwnershipChanged: null);

    private protected void ReplaceVisualChild(UIElement? oldChild, UIElement? newChild, Action? onOwnershipChanged)
    {
        VerifyAccess();
        oldChild?.VerifyAccess();
        newChild?.VerifyAccess();
        if (ReferenceEquals(oldChild, newChild))
            return;

        if (oldChild is not null &&
            (!ReferenceEquals(oldChild.Parent, this) || !_visualChildren.Contains(oldChild)))
            throw new InvalidOperationException("The old visual child is not owned by this parent.");

        if (newChild is not null)
        {
            if (ReferenceEquals(newChild, this))
                throw new InvalidOperationException("An element cannot be its own visual child.");
            if (newChild.Parent is not null)
                throw new InvalidOperationException("The visual child already has a parent.");
            for (UIElement? ancestor = this; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ReferenceEquals(ancestor, newChild))
                    throw new InvalidOperationException("Adding this child would create a visual-tree cycle.");
            }
        }

        if (oldChild is not null)
        {
            _visualChildren.Remove(oldChild);
            oldChild.Parent = null;
        }

        if (newChild is not null)
        {
            _visualChildren.Add(newChild);
            newChild.Parent = this;
        }

        // Publish the owner's current-child pointer before parent-change callbacks.
        // Those callbacks are application-observable and may request another update.
        onOwnershipChanged?.Invoke();

        oldChild?.OnVisualParentChanged();
        if (oldChild is not null)
            NotifyEffectiveEnabledStateChangedRecursively(oldChild);
        oldChild?.NotifyVisualTreeChangedRecursively();
        newChild?.OnVisualParentChanged();
        if (newChild is not null)
            NotifyEffectiveEnabledStateChangedRecursively(newChild);
        newChild?.NotifyVisualTreeChangedRecursively();
        OnVisualChildrenChanged();
    }

    /// <summary>Adds an instance handler for a routed event.</summary>
    public void AddHandler(WclRoutedEvent routedEvent, EventHandler<WclRoutedEventArgs> handler, bool handledEventsToo = false)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(routedEvent);
        ArgumentNullException.ThrowIfNull(handler);
        if (!_eventHandlers.TryGetValue(routedEvent, out var handlers))
            _eventHandlers.Add(routedEvent, handlers = new List<InstanceHandlerRegistration>());
        handlers.Add(new InstanceHandlerRegistration(handler, handledEventsToo));
    }

    /// <summary>Removes the first matching instance handler for a routed event.</summary>
    public bool RemoveHandler(WclRoutedEvent routedEvent, EventHandler<WclRoutedEventArgs> handler)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(routedEvent);
        ArgumentNullException.ThrowIfNull(handler);
        if (!_eventHandlers.TryGetValue(routedEvent, out var handlers))
            return false;

        var index = handlers.FindIndex(registration => registration.Handler == handler);
        if (index < 0)
            return false;
        handlers.RemoveAt(index);
        if (handlers.Count == 0)
            _eventHandlers.Remove(routedEvent);
        return true;
    }

    /// <summary>Raises a routed event and invokes class and instance handlers along the visual route.</summary>
    public void RaiseEvent(WclRoutedEventArgs args)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(args);
        var routedEvent = args.RoutedEvent ?? throw new ArgumentException("RoutedEvent must be set before raising.", nameof(args));
        if (!routedEvent.OwnerType.IsInstanceOfType(this))
            throw new InvalidOperationException($"Event '{routedEvent.Name}' cannot be raised by '{GetType().Name}'.");

        args.OriginalSource ??= this;
        args.Source ??= this;
        var route = new List<UIElement>();
        for (UIElement? current = this; current is not null; current = current.Parent)
            route.Add(current);

        switch (routedEvent.RoutingStrategy)
        {
            case WclRoutingStrategy.Direct:
                InvokeHandlers(this, routedEvent, args);
                break;
            case WclRoutingStrategy.Bubble:
                foreach (var target in route)
                    InvokeHandlers(target, routedEvent, args);
                break;
            case WclRoutingStrategy.Tunnel:
                for (var index = route.Count - 1; index >= 0; index--)
                    InvokeHandlers(route[index], routedEvent, args);
                break;
            default:
                throw new InvalidOperationException($"Unknown routing strategy '{routedEvent.RoutingStrategy}'.");
        }
    }

    private static void InvokeHandlers(UIElement target, WclRoutedEvent routedEvent, WclRoutedEventArgs args)
    {
        args.Source = target;
        routedEvent.InvokeClassHandlers(target, args);
        if (!target._eventHandlers.TryGetValue(routedEvent, out var handlers))
            return;

        foreach (var registration in handlers.ToArray())
        {
            if (!args.Handled || registration.HandledEventsToo)
                registration.Handler(target, args);
        }
    }

    protected virtual void OnVisualParentChanged() { }

    internal static void NotifyEffectiveEnabledStateChangedRecursively(UIElement root)
    {
        var pending = new Stack<UIElement>();
        pending.Push(root);
        while (pending.TryPop(out var current))
        {
            if (current is FrameworkElement frameworkElement)
                frameworkElement.NotifyInheritedEnabledStateChanged();
            foreach (var child in current.VisualChildren)
                pending.Push(child);
        }
    }

    private void NotifyVisualTreeChangedRecursively()
    {
        VerifyAccess();
        _visualTreeChanged?.Invoke(this, EventArgs.Empty);
        foreach (var child in _visualChildren.ToArray())
            child.NotifyVisualTreeChangedRecursively();
    }

    /// <summary>Called after this element's visual-child collection changes.</summary>
    protected virtual void OnVisualChildrenChanged()
    {
        InvalidateMeasure();
    }

    private sealed class VisualChildrenCollection(UIElement owner) : IReadOnlyList<UIElement>
    {
        public int Count
        {
            get { owner.VerifyAccess(); return owner._visualChildren.Count; }
        }

        public UIElement this[int index]
        {
            get { owner.VerifyAccess(); return owner._visualChildren[index]; }
        }

        public IEnumerator<UIElement> GetEnumerator()
        {
            owner.VerifyAccess();
            // Iteration receives a stable immutable snapshot. The collection itself
            // remains owner-thread-affine, but an already-created enumerator cannot
            // race a later visual-tree mutation.
            return owner._visualChildren.ToArray().AsEnumerable().GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed record InstanceHandlerRegistration(
        EventHandler<WclRoutedEventArgs> Handler,
        bool HandledEventsToo);
}

/// <summary>Describes a value changed by native platform/user interaction.</summary>
public sealed class WclBindingTargetValueChangedEventArgs(string propertyName, object? value) : EventArgs
{
    public string PropertyName { get; } = propertyName;
    public object? Value { get; } = value;
}

/// <summary>Base for WCL elements with shared layout and presentation properties.</summary>
public partial class FrameworkElement : UIElement
{
    private EventHandler? _stateChanged;
    private EventHandler<WclBindingTargetValueChangedEventArgs>? _bindingTargetValueChanged;
    private EventHandler<WclDataContextChangedEventArgs>? _dataContextChanged;

    /// <summary>Raised when a framework property changes and a backend should refresh its native element.</summary>
    public event EventHandler? StateChanged
    {
        add { VerifyAccess(); _stateChanged += value; }
        remove { VerifyAccess(); _stateChanged -= value; }
    }

    /// <summary>Raised only for values changed by user/platform interaction, not by binding application.</summary>
    public event EventHandler<WclBindingTargetValueChangedEventArgs>? BindingTargetValueChanged
    {
        add { VerifyAccess(); _bindingTargetValueChanged += value; }
        remove { VerifyAccess(); _bindingTargetValueChanged -= value; }
    }

    private FrameworkElement? _dataContextParent;
    private object? _localDataContext;
    private object? _lastEffectiveDataContext;
    private bool _hasLocalDataContext;
    private readonly List<IDisposable> _bindings = new();
    private bool _disposingBindings;
    public event EventHandler<WclDataContextChangedEventArgs>? DataContextChanged
    {
        add { VerifyAccess(); _dataContextChanged += value; }
        remove { VerifyAccess(); _dataContextChanged -= value; }
    }
    /// <summary>Gets or sets the local data context, or the value inherited from the visual parent.</summary>
    public object? DataContext
    {
        get { VerifyAccess(); return _hasLocalDataContext ? _localDataContext : _dataContextParent?.DataContext; }
        set { VerifyAccess(); _localDataContext = value; _hasLocalDataContext = true; RaiseDataContextChanged(DataContext); }
    }
    /// <summary>Clears the local value and resumes inheritance from the visual parent.</summary>
    public void ClearDataContext()
    {
        VerifyAccess();
        if (!_hasLocalDataContext) return;
        _localDataContext = null;
        _hasLocalDataContext = false;
        RaiseDataContextChanged(DataContext);
    }
    /// <summary>Gets or sets the XAML name of this element within its owning namescope.</summary>
    private string? _name;
    public string? Name
    {
        get { VerifyAccess(); return _name; }
        set { VerifyAccess(); _name = value; }
    }

    /// <summary>Gets the resources declared directly on this element.</summary>
    public WclResourceDictionary Resources { get; } = new();

    /// <summary>Searches this element's resources and then each visual ancestor's resources.</summary>
    public bool TryFindResource(string key, out object? value)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        for (UIElement? current = this; current is not null; current = current.Parent)
        {
            if (current is FrameworkElement frameworkElement &&
                frameworkElement.Resources.TryGetValue(key, ActualTheme, out value))
                return true;
        }

        value = null;
        return false;
    }

    /// <summary>Finds a resource in this element or its ancestors, or throws when it is missing.</summary>
    public object FindResource(string key) =>
        TryFindResource(key, out var value)
            ? value!
            : throw new KeyNotFoundException($"Resource '{key}' was not found in the element resource scope.");

    /// <summary>Notifies backend adapters that framework state changed.</summary>
    protected void NotifyStateChanged()
    {
        VerifyAccess();
        _stateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reports a value changed by platform/user interaction to active TwoWay bindings.</summary>
    protected internal void NotifyBindingTargetValueChanged(string propertyName, object? value)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);
        _bindingTargetValueChanged?.Invoke(this, new WclBindingTargetValueChangedEventArgs(propertyName, value));
    }
    protected override void OnVisualParentChanged()
    {
        if (_dataContextParent is not null) _dataContextParent.DataContextChanged -= OnDataContextParentChanged;
        _dataContextParent = Parent as FrameworkElement;
        if (_dataContextParent is not null) _dataContextParent.DataContextChanged += OnDataContextParentChanged;
        RaiseDataContextChanged(DataContext);
        OnThemeVisualParentChanged();
        OnWclResourceParentChanged();
    }
    private void OnDataContextParentChanged(object? sender, WclDataContextChangedEventArgs args) => RaiseDataContextChanged(DataContext);
    private void RaiseDataContextChanged(object? value)
    {
        var old = _lastEffectiveDataContext;
        _lastEffectiveDataContext = value;
        if (!ReferenceEquals(old, value)) _dataContextChanged?.Invoke(this, new WclDataContextChangedEventArgs(old, value));
    }

    internal void RegisterBinding(IDisposable binding)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(binding);
        if (_disposingBindings)
        {
            // A cleanup callback may synchronously create another expression on this
            // element. Do not let it escape the cleanup pass with live subscriptions.
            binding.Dispose();
            return;
        }

        _bindings.Add(binding);
    }
    internal void UnregisterBinding(IDisposable binding)
    {
        VerifyAccess();
        _bindings.Remove(binding);
    }

    /// <summary>Disposes bindings and data-source subscriptions on this element and all descendants.</summary>
    public void DisposeBindings() => DisposeBindingsRecursively();

    internal void DisposeBindingsRecursively()
    {
        VerifyAccess();
        if (_disposingBindings) return;

        _disposingBindings = true;
        try
        {
            foreach (var child in VisualChildren.OfType<FrameworkElement>().ToArray())
                child.DisposeBindingsRecursively();

            foreach (var binding in _bindings.ToArray())
                binding.Dispose();
        }
        finally
        {
            _disposingBindings = false;
        }
    }

    /// <summary>Identifies the Width dependency property.</summary>
    public static readonly DependencyProperty<double> WidthProperty =
        DependencyProperty<double>.Register<FrameworkElement>(
            "Width", new PropertyMetadata<double>(double.NaN, IsValidDimension, OnMeasurePropertyChanged));

    /// <summary>Identifies the Height dependency property.</summary>
    public static readonly DependencyProperty<double> HeightProperty =
        DependencyProperty<double>.Register<FrameworkElement>(
            "Height", new PropertyMetadata<double>(double.NaN, IsValidDimension, OnMeasurePropertyChanged));

    /// <summary>Identifies the Margin dependency property.</summary>
    public static readonly DependencyProperty<WclThickness> MarginProperty =
        DependencyProperty<WclThickness>.Register<FrameworkElement>(
            "Margin", new PropertyMetadata<WclThickness>(default, IsValidThickness, OnMeasurePropertyChanged));

    /// <summary>Identifies the inner padding dependency property shared by all framework elements.</summary>
    public static readonly DependencyProperty<WclThickness> PaddingProperty =
        DependencyProperty<WclThickness>.Register<FrameworkElement>(
            nameof(Padding), new PropertyMetadata<WclThickness>(default, IsValidThickness, OnMeasurePropertyChanged));

    /// <summary>Identifies the horizontal alignment dependency property.</summary>
    public static readonly DependencyProperty<WclHorizontalAlignment> HorizontalAlignmentProperty =
        DependencyProperty<WclHorizontalAlignment>.Register<FrameworkElement>(
            "HorizontalAlignment", new PropertyMetadata<WclHorizontalAlignment>(WclHorizontalAlignment.Stretch, Enum.IsDefined, OnArrangePropertyChanged));

    /// <summary>Identifies the vertical alignment dependency property.</summary>
    public static readonly DependencyProperty<WclVerticalAlignment> VerticalAlignmentProperty =
        DependencyProperty<WclVerticalAlignment>.Register<FrameworkElement>(
            "VerticalAlignment", new PropertyMetadata<WclVerticalAlignment>(WclVerticalAlignment.Stretch, Enum.IsDefined, OnArrangePropertyChanged));

    /// <summary>Identifies the visibility dependency property.</summary>
    public static readonly DependencyProperty<WclVisibility> VisibilityProperty =
        DependencyProperty<WclVisibility>.Register<FrameworkElement>(
            "Visibility", new PropertyMetadata<WclVisibility>(WclVisibility.Visible, Enum.IsDefined, OnMeasurePropertyChanged));

    /// <summary>Identifies the enabled-state dependency property.</summary>
    public static readonly DependencyProperty<bool> IsEnabledProperty =
        DependencyProperty<bool>.Register<FrameworkElement>(
            "IsEnabled", new PropertyMetadata<bool>(true, propertyChanged: OnIsEnabledChanged));

    /// <summary>Identifies the opacity dependency property.</summary>
    public static readonly DependencyProperty<double> OpacityProperty =
        DependencyProperty<double>.Register<FrameworkElement>(
            "Opacity", new PropertyMetadata<double>(1d, value => double.IsFinite(value) && value is >= 0 and <= 1, OnPresentationPropertyChanged));

    /// <summary>Identifies whether the element participates in pointer hit testing.</summary>
    public static readonly DependencyProperty<bool> IsHitTestVisibleProperty =
        DependencyProperty<bool>.Register<FrameworkElement>(
            nameof(IsHitTestVisible), new PropertyMetadata<bool>(true, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the normalized origin used by RenderTransform.</summary>
    public static readonly DependencyProperty<WclPoint> RenderTransformOriginProperty =
        DependencyProperty<WclPoint>.Register<FrameworkElement>(nameof(RenderTransformOrigin),
            new PropertyMetadata<WclPoint>(new WclPoint(0.5, 0.5), WclTransformValidation.IsFinite, OnPresentationPropertyChanged));

    /// <summary>Identifies the optional render transform applied after layout.</summary>
    public static readonly DependencyProperty<WclTransform?> RenderTransformProperty =
        DependencyProperty<WclTransform?>.Register<FrameworkElement>(nameof(RenderTransform),
            new PropertyMetadata<WclTransform?>(null, WclTransformValidation.IsSupported, OnPresentationPropertyChanged));

    /// <summary>Identifies whether the element clips its visual content to its bounds.</summary>
    public static readonly DependencyProperty<bool> ClipToBoundsProperty =
        DependencyProperty<bool>.Register<FrameworkElement>(
            nameof(ClipToBounds), new PropertyMetadata<bool>(false, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the optional focusability override.</summary>
    public static readonly DependencyProperty<bool?> FocusableProperty =
        DependencyProperty<bool?>.Register<FrameworkElement>(nameof(Focusable), new PropertyMetadata<bool?>(null, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the optional tab-order override.</summary>
    public static readonly DependencyProperty<int?> TabIndexProperty =
        DependencyProperty<int?>.Register<FrameworkElement>(nameof(TabIndex), new PropertyMetadata<int?>(null, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the UI Automation name.</summary>
    public static readonly DependencyProperty<string?> AutomationNameProperty =
        DependencyProperty<string?>.Register<FrameworkElement>(nameof(AutomationName), new PropertyMetadata<string?>(null, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the UI Automation help text.</summary>
    public static readonly DependencyProperty<string?> AutomationHelpTextProperty =
        DependencyProperty<string?>.Register<FrameworkElement>(nameof(AutomationHelpText), new PropertyMetadata<string?>(null, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Identifies the UI Automation identifier.</summary>
    public static readonly DependencyProperty<string?> AutomationIdProperty =
        DependencyProperty<string?>.Register<FrameworkElement>(nameof(AutomationId), new PropertyMetadata<string?>(null, propertyChanged: OnPresentationPropertyChanged));

    /// <summary>Gets or sets the requested width; NaN means automatic sizing.</summary>
    public double Width { get => GetValue(WidthProperty); set => SetValue(WidthProperty, value); }
    /// <summary>Gets or sets the requested height; NaN means automatic sizing.</summary>
    public double Height { get => GetValue(HeightProperty); set => SetValue(HeightProperty, value); }
    /// <summary>Gets or sets the outer margin.</summary>
    public WclThickness Margin { get => GetValue(MarginProperty); set => SetValue(MarginProperty, value); }
    /// <summary>Gets or sets the inner space between this element's bounds and its layout content.</summary>
    public WclThickness Padding { get => GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    /// <summary>Gets or sets horizontal alignment.</summary>
    public WclHorizontalAlignment HorizontalAlignment { get => GetValue(HorizontalAlignmentProperty); set => SetValue(HorizontalAlignmentProperty, value); }
    /// <summary>Gets or sets vertical alignment.</summary>
    public WclVerticalAlignment VerticalAlignment { get => GetValue(VerticalAlignmentProperty); set => SetValue(VerticalAlignmentProperty, value); }
    /// <summary>Gets or sets visibility.</summary>
    public WclVisibility Visibility { get => GetValue(VisibilityProperty); set => SetValue(VisibilityProperty, value); }
    /// <summary>Gets or sets the element's local enabled-state value.</summary>
    public bool IsEnabled { get => GetValue(IsEnabledProperty); set => SetValue(IsEnabledProperty, value); }
    /// <summary>
    /// Gets whether this element and every FrameworkElement ancestor are enabled.
    /// This is the effective state; <see cref="IsEnabled"/> remains the local value.
    /// </summary>
    public bool IsEffectivelyEnabled
    {
        get
        {
            VerifyAccess();
            for (UIElement? current = this; current is not null; current = current.Parent)
            {
                if (current is FrameworkElement frameworkElement && !frameworkElement.IsEnabled)
                    return false;
            }
            return true;
        }
    }
    /// <summary>Gets or sets opacity in the inclusive range from zero to one.</summary>
    public double Opacity { get => GetValue(OpacityProperty); set => SetValue(OpacityProperty, value); }
    /// <summary>Gets or sets whether the element can be a pointer hit-test target.</summary>
    public bool IsHitTestVisible { get => GetValue(IsHitTestVisibleProperty); set => SetValue(IsHitTestVisibleProperty, value); }
    /// <summary>Gets or sets whether visual content is clipped to the element's bounds.</summary>
    public bool ClipToBounds { get => GetValue(ClipToBoundsProperty); set => SetValue(ClipToBoundsProperty, value); }
    /// <summary>Gets or sets the render-only transform; it does not affect layout measurement.</summary>
    public WclTransform? RenderTransform { get => GetValue(RenderTransformProperty); set => SetValue(RenderTransformProperty, value); }
    /// <summary>Gets or sets the normalized origin about which the render transform is applied.</summary>
    public WclPoint RenderTransformOrigin { get => GetValue(RenderTransformOriginProperty); set => SetValue(RenderTransformOriginProperty, value); }

    /// <summary>Gets or sets an optional native focusability override.</summary>
    public bool? Focusable { get => GetValue(FocusableProperty); set => SetValue(FocusableProperty, value); }
    /// <summary>Gets or sets an optional native tab-order override.</summary>
    public int? TabIndex { get => GetValue(TabIndexProperty); set => SetValue(TabIndexProperty, value); }
    /// <summary>Gets whether the presentation host currently reports this element as focused.</summary>
    public bool IsFocused
    {
        get { VerifyAccess(); return _isFocused; }
    }

    private bool _isFocused;

    /// <summary>
    /// Updates the focus snapshot from the presentation host. Focus traversal remains
    /// owned by the host; this method only mirrors its actual focus notifications.
    /// </summary>
    public void SetFocusStateFromPlatform(bool isFocused)
    {
        VerifyAccess();
        if (_isFocused == isFocused) return;
        _isFocused = isFocused;
        NotifyStateChanged();
        RaiseEvent(new WclFocusRoutedEventArgs(
            isFocused ? UIElement.GotFocusEvent : UIElement.LostFocusEvent,
            isFocused ? null : this,
            isFocused ? this : null));
    }
    /// <summary>Gets or sets the UI Automation name.</summary>
    public string? AutomationName { get => GetValue(AutomationNameProperty); set => SetValue(AutomationNameProperty, value); }
    /// <summary>Gets or sets the UI Automation help text.</summary>
    public string? AutomationHelpText { get => GetValue(AutomationHelpTextProperty); set => SetValue(AutomationHelpTextProperty, value); }
    /// <summary>Gets or sets the UI Automation identifier.</summary>
    public string? AutomationId { get => GetValue(AutomationIdProperty); set => SetValue(AutomationIdProperty, value); }

    private static void OnMeasurePropertyChanged<T>(DependencyObject target, T oldValue, T newValue)
    {
        var element = (FrameworkElement)target;
        element.InvalidateMeasure();
        element.NotifyStateChanged();
    }

    private static void OnArrangePropertyChanged<T>(DependencyObject target, T oldValue, T newValue)
    {
        var element = (FrameworkElement)target;
        element.InvalidateArrange();
        element.NotifyStateChanged();
    }

    private static void OnIsEnabledChanged(DependencyObject target, bool oldValue, bool newValue) =>
        UIElement.NotifyEffectiveEnabledStateChangedRecursively((FrameworkElement)target);

    internal void NotifyInheritedEnabledStateChanged() => NotifyStateChanged();
    internal void NotifyFocusScopeChanged() => NotifyStateChanged();
    internal void NotifyPresentationStateChanged() => NotifyStateChanged();

    private static void OnPresentationPropertyChanged<T>(DependencyObject target, T oldValue, T newValue) =>
        ((FrameworkElement)target).NotifyStateChanged();

    private static bool IsValidDimension(double value) =>
        double.IsNaN(value) || (double.IsFinite(value) && value >= 0);

    private static bool IsValidThickness(WclThickness value) => value.IsValid;
}

/// <summary>Base for elements that own an ordered collection of visual children.</summary>
public abstract class WclPanel : FrameworkElement
{
    /// <summary>Identifies the attached sibling-rendering order property.</summary>
    public static readonly DependencyProperty<int> ZIndexProperty =
        DependencyProperty<int>.RegisterAttached<WclPanel>(
            "ZIndex", new PropertyMetadata<int>(0, propertyChanged: OnZIndexChanged));

    /// <summary>Gets the attached rendering order of an element; larger values render in front.</summary>
    public static int GetZIndex(UIElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(ZIndexProperty);
    }

    /// <summary>Sets the attached rendering order of an element; larger values render in front.</summary>
    public static void SetZIndex(UIElement element, int value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ZIndexProperty, value);
    }

    private static void OnZIndexChanged(DependencyObject target, int oldValue, int newValue)
    {
        if (target is FrameworkElement element)
            element.NotifyPresentationStateChanged();
    }

    /// <summary>Gets the panel's ordered visual children.</summary>
    public IReadOnlyList<UIElement> Children => VisualChildren;

    /// <summary>Adds a child and establishes its single visual parent.</summary>
    public void AddChild(UIElement child) => AddVisualChild(child);

    /// <summary>Removes a child and clears its visual parent.</summary>
    public bool RemoveChild(UIElement child) => RemoveVisualChild(child);
}

/// <summary>Base for elements that own at most one visual content element.</summary>
public class WclContentControl : WclContentPresenter
{
    /// <inheritdoc />
    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        if (PresentedContent is not FrameworkElement child || child.Visibility == WclVisibility.Collapsed)
            return WclSize.Zero;

        child.Measure(availableSize);
        return child.DesiredSize;
    }
}

/// <summary>A single-child container with backend-neutral content ownership and layout.</summary>
public class WclBorder : WclContentControl
{
}

/// <summary>A scoped name registry for resolving named elements.</summary>
public sealed class WclNameScope
{
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly Dictionary<string, UIElement> _elements = new(StringComparer.Ordinal);
    private EventHandler? _changed;

    internal void VerifyAccess()
    {
        if (!ReferenceEquals(Thread.CurrentThread, _ownerThread))
            throw new InvalidOperationException("A WCL namescope can only be accessed from the thread that created it.");
    }

    /// <summary>Raised whenever a name becomes available or is removed.</summary>
    public event EventHandler? Changed
    {
        add { VerifyAccess(); _changed += value; }
        remove { VerifyAccess(); _changed -= value; }
    }

    /// <summary>Registers a name. Duplicate names are rejected.</summary>
    public void Register(string name, UIElement element)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(element);
        element.VerifyAccess();
        if (!_elements.TryAdd(name, element))
            throw new WclTemplateValidationException(new WclRuntimeDiagnostic(
                WclRuntimeDiagnosticCodes.DuplicateTemplateName,
                WclDiagnosticSeverity.Error,
                $"An element named '{name}' is already registered in this namescope.",
                name));
        _changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Creates a namescope containing every named FrameworkElement in a visual subtree.</summary>
    public static WclNameScope CreateFromVisualTree(UIElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        var scope = new WclNameScope();
        var pending = new Stack<UIElement>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current is FrameworkElement { Name: { Length: > 0 } name } frameworkElement)
                scope.Register(name, frameworkElement);

            for (var index = current.VisualChildren.Count - 1; index >= 0; index--)
                pending.Push(current.VisualChildren[index]);
        }

        return scope;
    }

    /// <summary>Finds a previously registered element, or null if the name is unknown.</summary>
    public UIElement? FindName(string name)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _elements.GetValueOrDefault(name);
    }

    /// <summary>Unregisters a name only when it currently refers to the supplied element.</summary>
    public bool Unregister(string name, UIElement element)
    {
        VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(element);
        element.VerifyAccess();
        return _elements.TryGetValue(name, out var current) &&
               ReferenceEquals(current, element) && RemoveRegisteredName(name);
    }

    private bool RemoveRegisteredName(string name)
    {
        var removed = _elements.Remove(name);
        if (removed) _changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }
}

/// <summary>Four-sided thickness independent of any rendering framework.</summary>
public readonly record struct WclThickness(double Left, double Top, double Right, double Bottom)
{
    /// <summary>Creates a thickness with the same value on all four sides.</summary>
    public WclThickness(double uniform) : this(uniform, uniform, uniform, uniform) { }
    /// <summary>Creates a thickness with horizontal and vertical values shared by opposite sides.</summary>
    public WclThickness(double horizontal, double vertical) : this(horizontal, vertical, horizontal, vertical) { }

    /// <summary>Returns true when every side and the horizontal/vertical totals are finite and non-negative.</summary>
    public bool IsValid => double.IsFinite(Left) && double.IsFinite(Top) &&
        double.IsFinite(Right) && double.IsFinite(Bottom) &&
        Left >= 0 && Top >= 0 && Right >= 0 && Bottom >= 0 &&
        double.IsFinite(Left + Right) && double.IsFinite(Top + Bottom);
}

/// <summary>Horizontal alignment values used by the WCL framework model.</summary>
public enum WclHorizontalAlignment
{
    /// <summary>Aligns to the left edge.</summary>
    Left,
    /// <summary>Centers horizontally.</summary>
    Center,
    /// <summary>Aligns to the right edge.</summary>
    Right,
    /// <summary>Fills the available horizontal space.</summary>
    Stretch
}

/// <summary>Vertical alignment values used by the WCL framework model.</summary>
public enum WclVerticalAlignment
{
    /// <summary>Aligns to the top edge.</summary>
    Top,
    /// <summary>Centers vertically.</summary>
    Center,
    /// <summary>Aligns to the bottom edge.</summary>
    Bottom,
    /// <summary>Fills the available vertical space.</summary>
    Stretch
}

/// <summary>Visibility values used by the WCL framework model.</summary>
public enum WclVisibility
{
    /// <summary>Participates in layout and is rendered.</summary>
    Visible,
    /// <summary>Participates in layout but is not rendered.</summary>
    Hidden,
    /// <summary>Does not participate in layout or rendering.</summary>
    Collapsed
}
