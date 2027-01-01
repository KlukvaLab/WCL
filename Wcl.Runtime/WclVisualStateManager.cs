namespace Wcl.Runtime;

/// <summary>Identifies the geometry source used by an adaptive visual-state trigger.</summary>
public enum WclAdaptiveTriggerScope
{
    /// <summary>Uses the top-level Window client size.</summary>
    Window,
    /// <summary>Uses the visual-state root's effective arranged size.</summary>
    Container
}

/// <summary>Minimum dimensions required to activate an adaptive visual state.</summary>
public sealed record WclAdaptiveTrigger
{
    public WclAdaptiveTrigger(
        double minWindowWidth = 0,
        double minWindowHeight = 0,
        WclAdaptiveTriggerScope scope = WclAdaptiveTriggerScope.Window)
    {
        if (!double.IsFinite(minWindowWidth) || minWindowWidth is < 0 or > 32768)
            throw new ArgumentOutOfRangeException(nameof(minWindowWidth));
        if (!double.IsFinite(minWindowHeight) || minWindowHeight is < 0 or > 32768)
            throw new ArgumentOutOfRangeException(nameof(minWindowHeight));
        if (!Enum.IsDefined(scope))
            throw new ArgumentOutOfRangeException(nameof(scope));
        MinWindowWidth = minWindowWidth;
        MinWindowHeight = minWindowHeight;
        Scope = scope;
    }

    /// <summary>Gets the minimum width threshold (legacy Window-scoped API name).</summary>
    public double MinWindowWidth { get; }
    /// <summary>Gets the minimum height threshold (legacy Window-scoped API name).</summary>
    public double MinWindowHeight { get; }
    /// <summary>Gets the minimum width threshold independent of geometry scope.</summary>
    public double MinWidth => MinWindowWidth;
    /// <summary>Gets the minimum height threshold independent of geometry scope.</summary>
    public double MinHeight => MinWindowHeight;
    /// <summary>Gets the geometry source for these thresholds.</summary>
    public WclAdaptiveTriggerScope Scope { get; }

    /// <summary>Creates a trigger measured against an element's arranged size.</summary>
    public static WclAdaptiveTrigger ForContainer(double minWidth = 0, double minHeight = 0) =>
        new(minWidth, minHeight, WclAdaptiveTriggerScope.Container);

    public bool IsActive(double width, double height) =>
        width >= MinWindowWidth && height >= MinWindowHeight;
}

/// <summary>A named visual state with optional adaptive trigger and dependency-property setters.</summary>
public sealed class WclVisualState
{
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly List<WclVisualStateSetter> _setters = new();

    public WclVisualState(string name, WclAdaptiveTrigger? adaptiveTrigger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        AdaptiveTrigger = adaptiveTrigger;
    }

    public string Name { get; }
    public WclAdaptiveTrigger? AdaptiveTrigger { get; }
    public IReadOnlyList<WclVisualStateSetter> Setters
    {
        get { VerifyAccess(); return Array.AsReadOnly(_setters.ToArray()); }
    }

    internal void VerifyAccess()
    {
        if (!ReferenceEquals(Thread.CurrentThread, _ownerThread))
            throw new InvalidOperationException($"Visual state '{Name}' can only be accessed from its owning thread.");
    }

    public void AddSetter(WclVisualStateSetter setter)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(setter);
        if (_setters.Any(existing =>
            string.Equals(existing.TargetName, setter.TargetName, StringComparison.Ordinal) &&
            ReferenceEquals(existing.PropertyIdentity, setter.PropertyIdentity)))
            throw new InvalidOperationException(
                $"Visual state '{Name}' already sets the same dependency property on target '{setter.TargetName}'.");
        _setters.Add(setter);
    }
}

/// <summary>A typed, allow-listed setter targeting a named element in the active template.</summary>
public sealed class WclVisualStateSetter
{
    private readonly Type _targetType;
    private readonly Action<object?> _validateValue;
    private readonly object _propertyIdentity;
    private readonly Action<UIElement, object, object?> _apply;
    private readonly Action<UIElement, object> _clear;
    private readonly Func<UIElement, object, object> _capture;
    private readonly Action<UIElement, object, object> _restore;

    private WclVisualStateSetter(
        string targetName,
        Type targetType,
        object propertyIdentity,
        object? value,
        Action<object?> validateValue,
        Action<UIElement, object, object?> apply,
        Action<UIElement, object> clear,
        Func<UIElement, object, object> capture,
        Action<UIElement, object, object> restore)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetName);
        TargetName = targetName;
        _targetType = targetType;
        _propertyIdentity = propertyIdentity;
        Value = value;
        _validateValue = validateValue;
        _apply = apply;
        _clear = clear;
        _capture = capture;
        _restore = restore;
    }

    public string TargetName { get; }
    internal object PropertyIdentity => _propertyIdentity;
    internal object? Value { get; }

    /// <summary>Creates a setter whose target type and dependency property are fixed at construction.</summary>
    public static WclVisualStateSetter Create<TTarget, TValue>(
        string targetName,
        DependencyProperty<TValue> property,
        TValue value)
        where TTarget : UIElement
    {
        ArgumentNullException.ThrowIfNull(property);
        if (!property.IsAttached && !property.OwnerType.IsAssignableFrom(typeof(TTarget)))
            throw new ArgumentException(
                $"Dependency property '{property.OwnerType.Name}.{property.Name}' is not valid for '{typeof(TTarget).Name}'.",
                nameof(property));

        void ValidateValue(object? boxedValue)
        {
            if (boxedValue is null)
            {
                if (typeof(TValue).IsValueType && Nullable.GetUnderlyingType(typeof(TValue)) is null)
                    throw new ArgumentException($"Null is not valid for dependency property '{property.Name}'.");
            }
            else if (boxedValue is not TValue)
            {
                throw new ArgumentException($"Setter value for '{property.Name}' has an invalid type.");
            }

            var typedValue = (TValue)boxedValue!;
            if (property.Metadata.ValidateValue is not null && !property.Metadata.ValidateValue(typedValue))
                throw new ArgumentException($"Value is invalid for dependency property '{property.Name}'.");
        }

        ValidateValue(value);
        return new WclVisualStateSetter(
            targetName,
            typeof(TTarget),
            property,
            value,
            ValidateValue,
            (element, source, boxedValue) =>
            {
                var target = (TTarget)element;
                target.SetValueFromVisualState(property, source, (TValue)boxedValue!);
            },
            (element, source) =>
            {
                if (element is TTarget target)
                    target.ClearValueFromVisualState(property, source);
            },
            (element, source) => ((TTarget)element).CaptureVisualStateValue(property, source),
            (element, source, snapshot) => ((TTarget)element).RestoreVisualStateValue(property, source, snapshot));
    }

    internal void Validate(UIElement target)
    {
        if (!_targetType.IsInstanceOfType(target))
            throw new InvalidOperationException(
                $"Visual-state target '{TargetName}' must be a '{_targetType.Name}', not '{target.GetType().Name}'.");
        _validateValue(Value);
    }

    internal void Apply(UIElement target, object source) => _apply(target, source, Value);

    internal void Clear(UIElement target, object source) => _clear(target, source);

    internal object Capture(UIElement target, object source) => _capture(target, source);

    internal void Restore(UIElement target, object source, object snapshot) =>
        _restore(target, source, snapshot);
}

/// <summary>Reports the previous and requested state for a group transition.</summary>
public sealed class WclVisualStateChangedEventArgs(
    WclVisualState? oldState,
    WclVisualState newState) : EventArgs
{
    public WclVisualState? OldState { get; } = oldState;
    public WclVisualState NewState { get; } = newState;
}

/// <summary>A mutually-exclusive collection of visual states with one optional current state.</summary>
public sealed class WclVisualStateGroup
{
    private readonly Thread _ownerThread = Thread.CurrentThread;
    private readonly List<WclVisualState> _states = new();
    private readonly Dictionary<WclVisualState, List<(UIElement Target, WclVisualStateSetter Setter)>> _applied = new();
    private WclVisualStateGroupCollection? _owner;

    public WclVisualStateGroup(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    public string Name { get; }
    public IReadOnlyList<WclVisualState> States
    {
        get { VerifyAccess(); return Array.AsReadOnly(_states.ToArray()); }
    }

    internal void VerifyAccess()
    {
        if (!ReferenceEquals(Thread.CurrentThread, _ownerThread))
            throw new InvalidOperationException($"Visual state group '{Name}' can only be accessed from its owning thread.");
        _owner?.VerifyAccess();
    }
    /// <summary>Optional duration for backend-supported property transitions in this group.</summary>
    public TimeSpan? GeneratedDuration
    {
        get { VerifyAccess(); return _generatedDuration; }
        set
        {
            VerifyAccess();
            if (value is { } duration && (duration < TimeSpan.Zero || duration > TimeSpan.FromMinutes(1)))
                throw new ArgumentOutOfRangeException(nameof(value), "Transition duration must be between zero and one minute.");
            _generatedDuration = value;
        }
    }
    private TimeSpan? _generatedDuration;
    private WclVisualState? _currentState;
    private bool _isTransitioning;
    public WclVisualState? CurrentState
    {
        get { VerifyAccess(); return _currentState; }
        private set => _currentState = value;
    }
    private EventHandler<WclVisualStateChangedEventArgs>? _currentStateChanging;
    private EventHandler<WclVisualStateChangedEventArgs>? _currentStateChanged;

    public event EventHandler<WclVisualStateChangedEventArgs>? CurrentStateChanging
    {
        add { VerifyAccess(); _currentStateChanging += value; }
        remove { VerifyAccess(); _currentStateChanging -= value; }
    }

    public event EventHandler<WclVisualStateChangedEventArgs>? CurrentStateChanged
    {
        add { VerifyAccess(); _currentStateChanged += value; }
        remove { VerifyAccess(); _currentStateChanged -= value; }
    }

    public void AddState(WclVisualState state)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(state);
        state.VerifyAccess();
        if (_states.Any(existing => string.Equals(existing.Name, state.Name, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Visual state '{state.Name}' is already present in group '{Name}'.");
        _owner?.ValidateStateName(this, state.Name);
        _states.Add(state);
    }

    internal void AttachTo(WclVisualStateGroupCollection collection)
    {
        VerifyAccess();
        collection.VerifyAccess();
        if (_owner is not null && !ReferenceEquals(_owner, collection))
            throw new InvalidOperationException($"Visual state group '{Name}' is already attached to another template root.");
        _owner = collection;
    }

    internal WclVisualState? SelectAdaptiveState(
        double width,
        double height,
        WclAdaptiveTriggerScope scope)
    {
        VerifyAccess();
        return _states
            .Where(state => state.AdaptiveTrigger is { } trigger &&
                trigger.Scope == scope && trigger.IsActive(width, height))
            .OrderByDescending(state => state.AdaptiveTrigger!.MinWindowWidth)
            .ThenByDescending(state => state.AdaptiveTrigger!.MinWindowHeight)
            .FirstOrDefault();
    }

    internal void SetCurrentState(WclVisualState state)
    {
        VerifyAccess();
        state.VerifyAccess();
        var root = _owner?.Root ?? throw new InvalidOperationException("Visual state group must be attached to a visual root before changing state.");
        root.VerifyAccess();
        if (_isTransitioning)
            throw new InvalidOperationException(
                $"Visual state group '{Name}' cannot start a nested transition while another transition is in progress.");
        if (!_states.Contains(state))
            throw new InvalidOperationException("The state does not belong to this group.");
        if (ReferenceEquals(CurrentState, state))
            return;

        var transition = new WclVisualStateChangedEventArgs(CurrentState, state);
        _isTransitioning = true;
        try
        {
            var resolved = new List<(UIElement Target, WclVisualStateSetter Setter)>();
            foreach (var setter in state.Setters)
            {
                var target = WclVisualStateManager.FindNamedElement(root, setter.TargetName) ??
                    throw new InvalidOperationException($"Visual-state target '{setter.TargetName}' was not found.");
                setter.Validate(target);
                resolved.Add((target, setter));
            }

            var previous = CurrentState is not null && _applied.TryGetValue(CurrentState, out var applied)
                ? applied
                : null;
            var snapshots = new List<(UIElement Target, WclVisualStateSetter Setter, object Snapshot)>();
            var capturedProperties = new Dictionary<UIElement, HashSet<object>>(ReferenceEqualityComparer.Instance);

            void CaptureValueSource(UIElement target, WclVisualStateSetter setter)
            {
                if (!capturedProperties.TryGetValue(target, out var properties))
                {
                    properties = new HashSet<object>(ReferenceEqualityComparer.Instance);
                    capturedProperties.Add(target, properties);
                }

                if (properties.Add(setter.PropertyIdentity))
                    snapshots.Add((target, setter, setter.Capture(target, this)));
            }

            if (previous is not null)
            {
                foreach (var item in previous)
                    CaptureValueSource(item.Target, item.Setter);
            }
            foreach (var item in resolved)
                CaptureValueSource(item.Target, item.Setter);

            // Re-entrant state requests from validators, transition listeners, or
            // dependency-property callbacks would invalidate the snapshots above.
            _currentStateChanging?.Invoke(this, transition);

            try
            {
                if (previous is not null)
                {
                    foreach (var item in previous)
                        item.Setter.Clear(item.Target, this);
                }

                foreach (var item in resolved)
                    item.Setter.Apply(item.Target, this);
            }
            catch (Exception transitionError)
            {
                var rollbackErrors = new List<Exception>();
                for (var index = snapshots.Count - 1; index >= 0; index--)
                {
                    var snapshot = snapshots[index];
                    try
                    {
                        snapshot.Setter.Restore(snapshot.Target, this, snapshot.Snapshot);
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add(rollbackError);
                    }
                }

                if (rollbackErrors.Count > 0)
                {
                    rollbackErrors.Insert(0, transitionError);
                    throw new AggregateException(
                        "The visual-state transition failed and one or more property callbacks also failed during rollback.",
                        rollbackErrors);
                }

                throw;
            }

            if (CurrentState is not null)
                _applied.Remove(CurrentState);
            _applied[state] = resolved;
            CurrentState = state;
        }
        finally
        {
            _isTransitioning = false;
        }

        // Changed is post-commit: listeners may intentionally initiate a new transition.
        _currentStateChanged?.Invoke(this, transition);
    }
}

/// <summary>Ordered visual-state groups attached to one template visual root.</summary>
public sealed class WclVisualStateGroupCollection
{
    private readonly UIElement _root;
    private readonly List<WclVisualStateGroup> _groups = new();

    internal WclVisualStateGroupCollection(UIElement root)
    {
        _root = root ?? throw new ArgumentNullException(nameof(root));
        _root.VerifyAccess();
    }

    internal void VerifyAccess() => _root.VerifyAccess();
    internal UIElement Root => _root;

    public IReadOnlyList<WclVisualStateGroup> Groups
    {
        get { VerifyAccess(); return Array.AsReadOnly(_groups.ToArray()); }
    }

    public void Add(WclVisualStateGroup group)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(group);
        group.VerifyAccess();
        if (_groups.Any(existing => string.Equals(existing.Name, group.Name, StringComparison.Ordinal)))
            throw new InvalidOperationException($"Visual state group '{group.Name}' is already present on this root.");
        foreach (var state in group.States)
            ValidateStateName(group, state.Name);
        group.AttachTo(this);
        _groups.Add(group);
    }

    internal void ValidateStateName(WclVisualStateGroup owner, string stateName)
    {
        VerifyAccess();
        owner.VerifyAccess();
        if (_groups.Any(group => !ReferenceEquals(group, owner) &&
            group.States.Any(state => string.Equals(state.Name, stateName, StringComparison.Ordinal))))
            throw new InvalidOperationException($"Visual state '{stateName}' is duplicated in this template.");
    }
}

/// <summary>Attaches backend-neutral visual-state groups to a template root and performs manual state changes.</summary>
public static class WclVisualStateManager
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, WclVisualStateGroupCollection> GroupsByRoot = new();

    public static WclVisualStateGroupCollection GetVisualStateGroups(UIElement root)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        return GroupsByRoot.GetValue(root, static element => new WclVisualStateGroupCollection(element));
    }

    /// <summary>Creates a typed setter and stores its immutable value.</summary>
    public static WclVisualStateSetter Setter<TTarget, TValue>(
        string targetName, DependencyProperty<TValue> property, TValue value)
        where TTarget : UIElement
    {
        return WclVisualStateSetter.Create<TTarget, TValue>(targetName, property, value);
    }

    internal static UIElement? FindNamedElement(UIElement root, string name)
    {
        if (root is FrameworkElement element && string.Equals(element.Name, name, StringComparison.Ordinal))
            return root;
        foreach (var child in root.VisualChildren)
        {
            var found = FindNamedElement(child, name);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>Changes the first matching state name, preserving the original WCL convenience API.</summary>
    public static bool GoToState(WclControl control, string stateName)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        if (control.Template is null || control.PresentedContent is not { } root ||
            !GroupsByRoot.TryGetValue(root, out var collection))
            return false;

        foreach (var group in collection.Groups)
        {
            if (TryGoToState(group, stateName))
                return true;
        }
        return false;
    }

    /// <summary>Changes a state only within the named group, avoiding collisions between groups.</summary>
    public static bool GoToState(WclControl control, string groupName, string stateName)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(groupName);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        if (control.Template is null || control.PresentedContent is not { } root ||
            !GroupsByRoot.TryGetValue(root, out var collection))
            return false;

        var group = collection.Groups.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, groupName, StringComparison.Ordinal));
        return group is not null && TryGoToState(group, stateName);
    }

    private static bool TryGoToState(WclVisualStateGroup group, string stateName)
    {
        var state = group.States.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, stateName, StringComparison.Ordinal));
        if (state is null)
            return false;
        group.SetCurrentState(state);
        return true;
    }

    /// <summary>Changes a named state on any runtime visual root, including page-level layout containers.</summary>
    public static bool GoToState(UIElement root, string groupName, string stateName)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(groupName);
        ArgumentException.ThrowIfNullOrWhiteSpace(stateName);
        if (!GroupsByRoot.TryGetValue(root, out var collection))
            return false;
        var group = collection.Groups.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, groupName, StringComparison.Ordinal));
        if (group is null) return false;
        var state = group.States.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, stateName, StringComparison.Ordinal));
        if (state is null) return false;
        group.SetCurrentState(state);
        return true;
    }

    /// <summary>Re-evaluates all AdaptiveTrigger states attached to a root using the available Window client size.</summary>
    public static void UpdateAdaptiveStates(UIElement root, double windowWidth, double windowHeight)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        if (!double.IsFinite(windowWidth) || windowWidth < 0)
            throw new ArgumentOutOfRangeException(nameof(windowWidth));
        if (!double.IsFinite(windowHeight) || windowHeight < 0)
            throw new ArgumentOutOfRangeException(nameof(windowHeight));
        if (!GroupsByRoot.TryGetValue(root, out var collection))
            return;

        UpdateAdaptiveStatesForScope(collection, windowWidth, windowHeight, WclAdaptiveTriggerScope.Window);
    }

    /// <summary>Re-evaluates container-scoped AdaptiveTrigger states using the root's arranged dimensions.</summary>
    public static void UpdateContainerAdaptiveStates(UIElement root, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(root);
        root.VerifyAccess();
        if (!double.IsFinite(width) || width < 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (!double.IsFinite(height) || height < 0)
            throw new ArgumentOutOfRangeException(nameof(height));
        if (!GroupsByRoot.TryGetValue(root, out var collection))
            return;

        UpdateAdaptiveStatesForScope(collection, width, height, WclAdaptiveTriggerScope.Container);
    }

    private static void UpdateAdaptiveStatesForScope(
        WclVisualStateGroupCollection collection,
        double width,
        double height,
        WclAdaptiveTriggerScope scope)
    {
        foreach (var group in collection.Groups)
        {
            var state = group.SelectAdaptiveState(width, height, scope);
            if (state is not null)
                group.SetCurrentState(state);
        }
    }

}
