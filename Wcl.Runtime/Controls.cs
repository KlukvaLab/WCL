using System.Reflection;

namespace Wcl.Runtime;

/// <summary>Backend-neutral base for controls whose visual tree is supplied by a ControlTemplate.</summary>
public class WclControl : WclContentControl
{
    public static readonly DependencyProperty<WclControlTemplate?> TemplateProperty =
        DependencyProperty<WclControlTemplate?>.Register<WclControl>(
            nameof(Template), new PropertyMetadata<WclControlTemplate?>(null, propertyChanged: OnTemplateChanged));

    public WclControlTemplate? Template { get => GetValue(TemplateProperty); set => SetValue(TemplateProperty, value); }

    private WclNameScope _templateNameScope = new();
    private int _templateGeneration;
    private bool _templateApplyPending;
    private int _presentedTemplateGeneration = -1;
    private (UIElement? Root, WclNameScope Scope, int Generation)? _pendingTemplateNameScope;
    private IReadOnlyList<WclTemplatePartValidationIssue> _templatePartValidationIssues =
        Array.Empty<WclTemplatePartValidationIssue>();
    private IReadOnlyList<WclRuntimeDiagnostic> _templateDiagnostics =
        Array.Empty<WclRuntimeDiagnostic>();

    /// <summary>Gets the isolated namescope for the currently instantiated ControlTemplate.</summary>
    public WclNameScope TemplateNameScope { get { VerifyAccess(); return _templateNameScope; } }

    /// <summary>Finds a named element in the current template instance, or null when absent.</summary>
    public UIElement? FindTemplateName(string name)
    {
        VerifyAccess();
        return _templateNameScope.FindName(name);
    }

    /// <summary>Gets the validation issues found in the current template instance.</summary>
    public IReadOnlyList<WclTemplatePartValidationIssue> TemplatePartValidationIssues
    {
        get { VerifyAccess(); return _templatePartValidationIssues; }
    }

    /// <summary>Gets stable runtime diagnostics for the currently applied template.</summary>
    public IReadOnlyList<WclRuntimeDiagnostic> TemplateDiagnostics
    {
        get { VerifyAccess(); return _templateDiagnostics; }
    }

    private EventHandler? _templateDiagnosticsChanged;

    /// <summary>Raised after the diagnostic snapshot for the current template changes.</summary>
    public event EventHandler? TemplateDiagnosticsChanged
    {
        add { VerifyAccess(); _templateDiagnosticsChanged += value; }
        remove { VerifyAccess(); _templateDiagnosticsChanged -= value; }
    }

    /// <summary>Gets a named child from the currently applied ControlTemplate.</summary>
    protected UIElement? GetTemplateChild(string childName) => _templateNameScope.FindName(childName);

    /// <summary>Gets a named child as the requested UIElement type.</summary>
    protected T? GetTemplateChild<T>(string childName) where T : UIElement =>
        GetTemplateChild(childName) as T;

    /// <summary>Called after a ControlTemplate has been instantiated and its namescope is ready.</summary>
    protected virtual void OnApplyTemplate() { }

    protected override UIElement? CreatePresentedContent()
    {
        var generation = _templateGeneration;
        var template = Template;
        if (template is null)
        {
            var content = base.CreatePresentedContent();
            if (generation == _templateGeneration && Template is null)
                _pendingTemplateNameScope = (content, new WclNameScope(), generation);
            return content;
        }

        var root = template.Build(this);
        if (generation == _templateGeneration && ReferenceEquals(template, Template))
        {
            var nameScope = WclNameScope.CreateFromVisualTree(root);
            if (generation == _templateGeneration && ReferenceEquals(template, Template))
                _pendingTemplateNameScope = (root, nameScope, generation);
        }
        return root;
    }

    internal override void OnPresentedContentAbandoned(UIElement? candidate)
    {
        if (_pendingTemplateNameScope is { } pending && ReferenceEquals(pending.Root, candidate))
            _pendingTemplateNameScope = null;
    }

    internal override void OnPresentedContentOwnershipChanged(UIElement? previous, UIElement? current)
    {
        if (_pendingTemplateNameScope is { } pending &&
            ReferenceEquals(pending.Root, current) && pending.Generation == _templateGeneration)
        {
            _templateNameScope = pending.Scope;
            _presentedTemplateGeneration = pending.Generation;
            _pendingTemplateNameScope = null;
        }
        else if (current is null && Template is null)
        {
            _templateNameScope = new WclNameScope();
            _presentedTemplateGeneration = _templateGeneration;
            _pendingTemplateNameScope = null;
        }
    }

    internal override void OnPresentedContentChanged(UIElement? previous, UIElement? current)
    {
        if (!_templateApplyPending || _presentedTemplateGeneration != _templateGeneration)
            return;

        _templateApplyPending = false;
        ValidateTemplateParts();
        if (_presentedTemplateGeneration == _templateGeneration)
            OnApplyTemplate();
    }

    protected override void OnContentTemplateChanged()
    {
        // ContentTemplate is ignored while a ControlTemplate supplies the visual tree.
        if (Template is null)
            base.OnContentTemplateChanged();
    }

    protected override void OnContentChanged()
    {
        if (Template is null)
        {
            base.OnContentChanged();
            return;
        }
        InvalidateMeasure();
        NotifyStateChanged();
    }

    private void ValidateTemplateParts()
    {
        if (Template is null)
        {
            SetTemplateDiagnostics(Array.Empty<WclTemplatePartValidationIssue>());
            return;
        }

        var issues = new List<WclTemplatePartValidationIssue>();
        foreach (var contract in GetType().GetCustomAttributes<WclTemplatePartAttribute>(inherit: true))
        {
            var part = GetTemplateChild(contract.Name);
            if (part is null)
            {
                if (contract.IsRequired)
                {
                    issues.Add(new WclTemplatePartValidationIssue(
                        contract.Name, contract.Type, null, WclTemplatePartValidationIssueKind.MissingRequired));
                }
                continue;
            }

            if (!contract.Type.IsInstanceOfType(part))
            {
                issues.Add(new WclTemplatePartValidationIssue(
                    contract.Name, contract.Type, part.GetType(), WclTemplatePartValidationIssueKind.TypeMismatch));
            }
        }

        SetTemplateDiagnostics(issues);
    }

    private void SetTemplateDiagnostics(IReadOnlyList<WclTemplatePartValidationIssue> issues)
    {
        VerifyAccess();
        _templatePartValidationIssues = Array.AsReadOnly(issues.ToArray());
        _templateDiagnostics = Array.AsReadOnly(issues.Select(issue => issue.ToDiagnostic()).ToArray());
        _templateDiagnosticsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void OnTemplateChanged(DependencyObject target, WclControlTemplate? oldValue, WclControlTemplate? newValue)
    {
        var control = (WclControl)target;
        var generation = ++control._templateGeneration;
        control._templateApplyPending = true;
        try
        {
            control.RefreshPresentedContent();
        }
        catch
        {
            if (generation == control._templateGeneration)
                control._templateApplyPending = false;
            throw;
        }
    }
}

/// <summary>Backend-neutral button state and routed Click event.</summary>
public class WclButton : WclControl
{
    /// <summary>Raised after the platform backend reports an activation.</summary>
    public static readonly WclRoutedEvent ClickEvent =
        WclRoutedEvent.Register<WclButton>("Click", WclRoutingStrategy.Bubble);

    /// <summary>Raises the WCL Click event.</summary>
    public void RaiseClick() => RaiseEvent(new WclRoutedEventArgs(ClickEvent));
}

/// <summary>Backend-neutral two-state checkbox with routed state-change events.</summary>
public class WclCheckBox : WclControl
{
    public static readonly WclRoutedEvent ClickEvent =
        WclRoutedEvent.Register<WclCheckBox>("Click", WclRoutingStrategy.Bubble);

    public void RaiseClick() => RaiseEvent(new WclRoutedEventArgs(ClickEvent));

    public static readonly DependencyProperty<bool?> IsCheckedProperty =
        DependencyProperty<bool?>.Register<WclCheckBox>(
            nameof(IsChecked), new PropertyMetadata<bool?>(false, propertyChanged: OnIsCheckedChanged));

    public static readonly DependencyProperty<bool> IsThreeStateProperty =
        DependencyProperty<bool>.Register<WclCheckBox>(nameof(IsThreeState),
            new PropertyMetadata<bool>(false, propertyChanged: OnIsThreeStateChanged));

    public static readonly WclRoutedEvent CheckedEvent =
        WclRoutedEvent.Register<WclCheckBox>("Checked", WclRoutingStrategy.Bubble);
    public static readonly WclRoutedEvent UncheckedEvent =
        WclRoutedEvent.Register<WclCheckBox>("Unchecked", WclRoutingStrategy.Bubble);

    /// <summary>Gets or sets the checked state; null represents indeterminate.</summary>
    public bool? IsChecked { get => GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }

    /// <summary>Gets or sets whether user interaction cycles through the indeterminate state.</summary>
    public bool IsThreeState { get => GetValue(IsThreeStateProperty); set => SetValue(IsThreeStateProperty, value); }

    public void UpdateIsCheckedFromPlatform(bool? value)
    {
        VerifyAccess();
        if (IsChecked == value) return;
        IsChecked = value;
        NotifyBindingTargetValueChanged(nameof(IsChecked), value);
    }

    private static void OnIsCheckedChanged(DependencyObject target, bool? oldValue, bool? newValue)
    {
        var checkBox = (WclCheckBox)target;
        if (newValue == true)
            checkBox.RaiseEvent(new WclRoutedEventArgs(CheckedEvent));
        else if (newValue == false)
            checkBox.RaiseEvent(new WclRoutedEventArgs(UncheckedEvent));
        checkBox.NotifyStateChanged();
    }

    private static void OnIsThreeStateChanged(DependencyObject target, bool oldValue, bool newValue) =>
        ((WclCheckBox)target).NotifyStateChanged();
}

/// <summary>One static item in the initial WCL ListView subset.</summary>
public sealed record WclListViewItemData(string Content, bool IsEnabled = true);

/// <summary>A backend-neutral ListView column.</summary>
public sealed record WclListViewColumn(string Header, string DisplayMemberPath, double? Width);

/// <summary>The supported selection interaction modes for a WCL ListView.</summary>
public enum WclListViewSelectionMode
{
    Single,
    Multiple,
    None,
    Extended
}

/// <summary>Event arguments for a WCL ListView selection change.</summary>
public sealed class WclListViewSelectionChangedEventArgs : WclRoutedEventArgs
{
    public WclListViewSelectionChangedEventArgs(
        int oldSelectedIndex,
        int newSelectedIndex,
        WclListViewItemData? oldSelectedItem,
        WclListViewItemData? newSelectedItem)
        : this(oldSelectedIndex, newSelectedIndex, oldSelectedItem, newSelectedItem,
            oldSelectedIndex >= 0 ? new[] { oldSelectedIndex } : Array.Empty<int>(),
            newSelectedIndex >= 0 ? new[] { newSelectedIndex } : Array.Empty<int>())
    {
    }

    public WclListViewSelectionChangedEventArgs(
        int oldSelectedIndex,
        int newSelectedIndex,
        WclListViewItemData? oldSelectedItem,
        WclListViewItemData? newSelectedItem,
        IReadOnlyList<int> oldSelectedIndices,
        IReadOnlyList<int> newSelectedIndices)
        : base(WclListView.SelectionChangedEvent)
    {
        OldSelectedIndex = oldSelectedIndex;
        NewSelectedIndex = newSelectedIndex;
        OldSelectedItem = oldSelectedItem;
        NewSelectedItem = newSelectedItem;
        SelectedIndices = Array.AsReadOnly(newSelectedIndices.ToArray());
        AddedIndices = Array.AsReadOnly(newSelectedIndices.Except(oldSelectedIndices).Order().ToArray());
        RemovedIndices = Array.AsReadOnly(oldSelectedIndices.Except(newSelectedIndices).Order().ToArray());
    }

    public int OldSelectedIndex { get; }
    public int NewSelectedIndex { get; }
    public WclListViewItemData? OldSelectedItem { get; }
    public WclListViewItemData? NewSelectedItem { get; }
    public IReadOnlyList<int> SelectedIndices { get; }
    public IReadOnlyList<int> AddedIndices { get; }
    public IReadOnlyList<int> RemovedIndices { get; }
}

/// <summary>Backend-neutral ListView with static items, live sources, and optional selection.</summary>
public class WclListView : WclControl
{
    public static readonly DependencyProperty<int> SelectedIndexProperty =
        DependencyProperty<int>.Register<WclListView>(
            nameof(SelectedIndex), new PropertyMetadata<int>(-1, value => value >= -1, OnSelectedIndexChanged));

    public static readonly WclRoutedEvent SelectionChangedEvent =
        WclRoutedEvent.Register<WclListView>("SelectionChanged", WclRoutingStrategy.Bubble);

    public WclListView(
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
    {
        _itemsView = new WclItemsSourceView(dispatcher, diagnosticSink, sourceLocation);
        _itemsView.Changed += OnItemsViewChanged;
        RegisterBinding(_itemsView);
    }

    private void OnItemsViewChanged(object? sender, WclItemsSourceViewChangedEventArgs args) => RefreshItemsSource(args);

    private IReadOnlyList<WclListViewItemData> _items = Array.AsReadOnly(Array.Empty<WclListViewItemData>());
    private IReadOnlyList<int> _selectedIndices = Array.AsReadOnly(Array.Empty<int>());
    private readonly WclItemsSourceView _itemsView;
    private WclDataTemplate? _itemTemplate;
    private IReadOnlyList<WclListViewColumn>? _gridView;
    private WclListViewSelectionMode _selectionMode = WclListViewSelectionMode.Single;
    private string _groupMemberPath = string.Empty;
    private bool _isVirtualizing = true;
    private bool _updatingSelectedIndices;
    private bool _settingStaticItems;
    private int? _pendingSelectedIndex;

    /// <summary>Gets or sets the backend-neutral GridView column model.</summary>
    public IReadOnlyList<WclListViewColumn>? GridView
    {
        get { VerifyAccess(); return _gridView; }
        set { VerifyAccess(); if (ReferenceEquals(_gridView, value)) return; _gridView = value; NotifyStateChanged(); }
    }

    /// <summary>Gets or sets the public property path used to group source items. Empty disables grouping.</summary>
    public string GroupMemberPath
    {
        get { VerifyAccess(); return _groupMemberPath; }
        set
        {
            VerifyAccess();
            value ??= string.Empty;
            var segments = value.Split('.');
            if (value.Length > 2_048 || segments.Length > 32 ||
                (value.Length > 0 && segments.Any(segment => segment.Length == 0)))
                throw new ArgumentException("GroupMemberPath must be a dotted public-property path of at most 2,048 characters and 32 segments.", nameof(value));
            if (string.Equals(_groupMemberPath, value, StringComparison.Ordinal)) return;
            _groupMemberPath = value;
            NotifyStateChanged();
        }
    }

    /// <summary>Gets or sets whether off-screen item containers are virtualized. Enabled by default.</summary>
    public bool IsVirtualizing
    {
        get { VerifyAccess(); return _isVirtualizing; }
        set
        {
            VerifyAccess();
            if (_isVirtualizing == value) return;
            _isVirtualizing = value;
            NotifyStateChanged();
        }
    }

    /// <summary>Gets or sets the ListView selection mode.</summary>
    public WclListViewSelectionMode SelectionMode
    {
        get { VerifyAccess(); return _selectionMode; }
        set
        {
            VerifyAccess();
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported ListView selection mode.");
            if (_selectionMode == value) return;
            var previousMode = _selectionMode;
            if (value == WclListViewSelectionMode.None)
            {
                if (_pendingSelectedIndex.HasValue)
                {
                    _pendingSelectedIndex = null;
                    if (SelectedIndex != -1)
                    {
                        _updatingSelectedIndices = true;
                        try { SetValue(SelectedIndexProperty, -1); }
                        finally { _updatingSelectedIndices = false; }
                    }
                }
                if (_selectedIndices.Count > 0)
                    ApplySelection(Array.Empty<int>(), notifyBinding: false, notifyStateChanged: false);
                _selectionMode = value;
                NotifyStateChanged();
                return;
            }

            _selectionMode = value;
            if (previousMode == WclListViewSelectionMode.None)
            {
                _updatingSelectedIndices = true;
                try { SetValue(SelectedIndexProperty, -1); }
                finally { _updatingSelectedIndices = false; }
            }
            if (value == WclListViewSelectionMode.Single && _selectedIndices.Count > 1)
                ApplySelection(_selectedIndices.Take(1).ToArray(), notifyBinding: false);
            else
                NotifyStateChanged();
        }
    }

    public WclDataTemplate? ItemTemplate
    {
        get { VerifyAccess(); return _itemTemplate; }
        set { VerifyAccess(); if (ReferenceEquals(_itemTemplate, value)) return; _itemTemplate = value; NotifyStateChanged(); }
    }

    public string DisplayMemberPath
    {
        get { VerifyAccess(); return _itemsView.DisplayMemberPath; }
        set { VerifyAccess(); _itemsView.DisplayMemberPath = value; }
    }

    public IReadOnlyList<object?> SourceItems { get { VerifyAccess(); return _itemsView.SourceItems; } }

    public System.Collections.IEnumerable? ItemsSource
    {
        get { VerifyAccess(); return _itemsView.ItemsSource; }
        set { VerifyAccess(); _itemsView.ItemsSource = value; }
    }

    /// <summary>Gets the immutable snapshot of the ListView's static items.</summary>
    public IReadOnlyList<WclListViewItemData> Items { get { VerifyAccess(); return _items; } }

    /// <summary>Gets or sets the primary selected index, or -1 when no item is selected.</summary>
    public bool HasPendingSelectedIndex
    {
        get { VerifyAccess(); return _pendingSelectedIndex.HasValue; }
    }

    public int SelectedIndex
    {
        get
        {
            VerifyAccess();
            return _selectionMode == WclListViewSelectionMode.None ? -1 : GetValue(SelectedIndexProperty);
        }
        set
        {
            VerifyAccess();
            if (_selectionMode == WclListViewSelectionMode.None && value != -1) return;
            SetValue(SelectedIndexProperty, value);
        }
    }

    /// <summary>Gets the immutable, ascending snapshot of all selected indices.</summary>
    public IReadOnlyList<int> SelectedIndices { get { VerifyAccess(); return _selectedIndices; } }

    /// <summary>Gets the original selected source objects in ascending item-index order.</summary>
    public IReadOnlyList<object?> SelectedItems => SelectedSourceItems;

    /// <summary>Gets the selected display records in ascending item-index order.</summary>
    public IReadOnlyList<WclListViewItemData> SelectedDisplayItems
    {
        get { VerifyAccess(); return Array.AsReadOnly(_selectedIndices.Select(GetItem).Where(item => item is not null).Cast<WclListViewItemData>().ToArray()); }
    }

    /// <summary>Gets the original source objects represented by the current selection.</summary>
    public IReadOnlyList<object?> SelectedSourceItems
    {
        get
        {
            VerifyAccess();
            var source = _itemsView.SourceItems;
            return Array.AsReadOnly(_selectedIndices.Where(index => index < source.Count).Select(index => source[index]).ToArray());
        }
    }

    /// <summary>Applies an application-origin selection snapshot without raising a platform write-back notification.</summary>
    public void SetSelectedIndices(IEnumerable<int> values)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(values);
        ApplySelection(NormalizeSelection(values), notifyBinding: false);
    }

    /// <summary>Applies an application-origin source-item selection snapshot without raising a platform write-back notification.</summary>
    public void SetSelectedItems(System.Collections.IEnumerable values)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(values);
        var source = _itemsView.SourceItems;
        var indices = values.Cast<object?>()
            .Select(item => FindSelectionIndex(source, item))
            .Where(index => index >= 0)
            .Distinct()
            .Order()
            .ToArray();
        ApplySelection(NormalizeSelection(indices), notifyBinding: false);
    }

    /// <summary>Updates the selection from native user interaction and notifies a TwoWay SelectedIndex binding.</summary>
    public void UpdateSelectedIndexFromPlatform(int value) =>
        UpdateSelectedIndicesFromPlatform(value < 0 ? Array.Empty<int>() : new[] { value });

    /// <summary>Updates the complete selection from native user interaction.</summary>
    public void UpdateSelectedIndicesFromPlatform(IEnumerable<int> values)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(values);
        var normalized = NormalizeSelection(values);
        ApplySelection(normalized, notifyBinding: true);
    }

    /// <summary>Gets the primary selected item, or null when no item is selected.</summary>
    public WclListViewItemData? SelectedItem
    {
        get { VerifyAccess(); return GetItem(SelectedIndex); }
    }

    /// <summary>Gets the original source object at the primary selected index.</summary>
    public object? SelectedSourceItem
    {
        get { VerifyAccess(); return SelectedIndex >= 0 && SelectedIndex < _itemsView.SourceItems.Count ? _itemsView.SourceItems[SelectedIndex] : null; }
    }

    /// <summary>Replaces all static items while retaining selected indices that remain valid.</summary>
    public void SetItems(IEnumerable<WclListViewItemData> items)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(items);
        var replacement = items.ToArray();
        if (replacement.Any(item => item is null))
            throw new ArgumentException("ListView items cannot contain null entries.", nameof(items));

        var retainedIndices = _selectedIndices.Where(index => index < replacement.Length).ToArray();
        _items = Array.AsReadOnly(replacement);
        _settingStaticItems = true;
        try
        {
            _itemsView.SetStaticItems(replacement);
        }
        finally
        {
            _settingStaticItems = false;
        }
        if (ApplyPendingSelectedIndexIfReady())
            return;
        if (_pendingSelectedIndex.HasValue)
        {
            NotifyStateChanged();
            return;
        }
        ApplySelection(retainedIndices, notifyBinding: false);
        NotifyStateChanged();
    }

    private void RefreshItemsSource(WclItemsSourceViewChangedEventArgs args)
    {
        VerifyAccess();
        if (_settingStaticItems) return;
        var previouslySelected = _selectedIndices
            .Where(index => index < args.PreviousItems.Count)
            .Select(index => args.PreviousItems[index])
            .Where(item => item is not null)
            .ToArray();
        var replacement = _itemsView.DisplayValues
            .Select((value, index) => new WclListViewItemData(value, _itemsView.SourceItems[index] is not null)).ToArray();
        _items = Array.AsReadOnly(replacement);
        if (ApplyPendingSelectedIndexIfReady())
            return;
        if (_pendingSelectedIndex.HasValue)
        {
            NotifyStateChanged();
            return;
        }
        var nextIndices = previouslySelected
            .Select(item => FindSelectionIndex(args.CurrentItems, item))
            .Where(index => index >= 0)
            .Distinct()
            .Order()
            .ToArray();
        ApplySelection(nextIndices, notifyBinding: false);
        NotifyStateChanged();
    }

    private bool ApplyPendingSelectedIndexIfReady()
    {
        if (_pendingSelectedIndex is not { } pending || pending < 0 || pending >= _items.Count)
            return false;

        _pendingSelectedIndex = null;
        if (_selectionMode == WclListViewSelectionMode.None)
        {
            _updatingSelectedIndices = true;
            try
            {
                if (SelectedIndex != -1) SetValue(SelectedIndexProperty, -1);
            }
            finally { _updatingSelectedIndices = false; }
            NotifyStateChanged();
            return true;
        }

        var previous = _selectedIndices;
        // SelectedIndex currently stores the pending request, not the effective
        // selection. The effective old selection is therefore empty here.
        const int oldIndex = -1;
        WclListViewItemData? oldItem = null;
        var next = NormalizeSelection(new[] { pending });
        _selectedIndices = Array.AsReadOnly(next);
        _updatingSelectedIndices = true;
        try
        {
            // SelectedIndex already stores the requested value; only publish the
            // effective selection now that the item exists.
            if (GetValue(SelectedIndexProperty) != pending)
                SetValue(SelectedIndexProperty, pending);
        }
        finally
        {
            _updatingSelectedIndices = false;
        }

        RaiseSelectionChanged(oldIndex, pending, oldItem, GetItem(pending), previous, _selectedIndices);
        NotifyStateChanged();
        return true;
    }

    private static int FindSelectionIndex(IReadOnlyList<object?> items, object? selected)
    {
        if (selected is null) return -1;
        for (var i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], selected)) return i;
        if (selected.GetType().IsValueType || selected is string)
        {
            var match = -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (!Equals(items[i], selected)) continue;
                if (match >= 0) return -1;
                match = i;
            }
            return match;
        }
        return -1;
    }

    private int[] NormalizeSelection(IEnumerable<int> values)
    {
        var selected = values.Distinct().Order().ToArray();
        foreach (var index in selected)
        {
            if (index < 0 || index >= _items.Count)
                throw new ArgumentOutOfRangeException(nameof(values), index,
                    "Selected indices must refer to existing ListView items.");
        }
        return _selectionMode switch
        {
            WclListViewSelectionMode.None => Array.Empty<int>(),
            WclListViewSelectionMode.Single => selected.Take(1).ToArray(),
            WclListViewSelectionMode.Multiple or WclListViewSelectionMode.Extended => selected,
            _ => throw new InvalidOperationException($"Unsupported ListView selection mode '{_selectionMode}'.")
        };
    }

    private void ApplySelection(IReadOnlyList<int> indices, bool notifyBinding, bool notifyStateChanged = true)
    {
        var normalized = NormalizeSelection(indices);
        var previous = _selectedIndices;
        if (previous.SequenceEqual(normalized)) return;

        var oldIndex = SelectedIndex;
        var oldItem = GetItem(oldIndex);
        var newIndex = normalized.Length == 0 ? -1 : normalized[0];
        _selectedIndices = Array.AsReadOnly(normalized);
        _updatingSelectedIndices = true;
        try
        {
            if (SelectedIndex != newIndex)
                SelectedIndex = newIndex;
        }
        finally
        {
            _updatingSelectedIndices = false;
        }

        RaiseSelectionChanged(oldIndex, newIndex, oldItem, GetItem(newIndex), previous, _selectedIndices);
        if (notifyBinding)
        {
            NotifyBindingTargetValueChanged(nameof(SelectedIndices), _selectedIndices);
            NotifyBindingTargetValueChanged(nameof(SelectedItems), SelectedItems);
            if (oldIndex != newIndex)
                NotifyBindingTargetValueChanged(nameof(SelectedIndex), newIndex);
        }
        if (notifyStateChanged)
            NotifyStateChanged();
    }

    private static void OnSelectedIndexChanged(DependencyObject target, int oldValue, int newValue)
    {
        var listView = (WclListView)target;
        if (newValue >= listView.Items.Count)
        {
            if (listView.Items.Count == 0 && newValue >= 0)
            {
                listView._pendingSelectedIndex = newValue;
                return;
            }
            throw new ArgumentOutOfRangeException(nameof(newValue), newValue,
                "SelectedIndex must be -1 or refer to an existing ListView item.");
        }
        listView._pendingSelectedIndex = null;
        if (listView._updatingSelectedIndices || listView._selectionMode == WclListViewSelectionMode.None) return;

        var previous = listView._selectedIndices;
        var next = newValue < 0 ? Array.Empty<int>() : new[] { newValue };
        listView._selectedIndices = Array.AsReadOnly(next);
        listView.RaiseSelectionChanged(oldValue, newValue,
            listView.GetItem(oldValue), listView.GetItem(newValue), previous, listView._selectedIndices);
        listView.NotifyStateChanged();
    }

    private WclListViewItemData? GetItem(int index) =>
        index >= 0 && index < _items.Count ? _items[index] : null;

    private void RaiseSelectionChanged(int oldIndex, int newIndex,
        WclListViewItemData? oldItem, WclListViewItemData? newItem,
        IReadOnlyList<int>? oldIndices = null, IReadOnlyList<int>? newIndices = null) =>
        RaiseEvent(new WclListViewSelectionChangedEventArgs(oldIndex, newIndex, oldItem, newItem,
            oldIndices ?? (oldIndex >= 0 ? new[] { oldIndex } : Array.Empty<int>()),
            newIndices ?? (newIndex >= 0 ? new[] { newIndex } : Array.Empty<int>())));
}

/// <summary>One static text item in the initial WCL ItemsControl subset.</summary>
public sealed record WclItemsControlItem(string Text);

/// <summary>Backend-neutral ItemsControl with a static list of text items.</summary>
public class WclItemsControl : WclControl
{
    private IReadOnlyList<WclItemsControlItem> _items = Array.AsReadOnly(Array.Empty<WclItemsControlItem>());
    private readonly WclItemsSourceView _itemsView;
    private WclDataTemplate? _itemTemplate;

    public WclItemsControl(
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
    {
        _itemsView = new WclItemsSourceView(dispatcher, diagnosticSink, sourceLocation);
        _itemsView.Changed += OnItemsViewChanged;
        RegisterBinding(_itemsView);
    }

    /// <summary>Gets or sets the template used to materialize each source item.</summary>
    public WclDataTemplate? ItemTemplate
    {
        get { VerifyAccess(); return _itemTemplate; }
        set { VerifyAccess(); if (ReferenceEquals(_itemTemplate, value)) return; _itemTemplate = value; NotifyStateChanged(); }
    }

    /// <summary>Gets or sets the property path used to display source items when no ItemTemplate is set.</summary>
    public string DisplayMemberPath
    {
        get { VerifyAccess(); return _itemsView.DisplayMemberPath; }
        set { VerifyAccess(); _itemsView.DisplayMemberPath = value; }
    }

    /// <summary>Gets the current source objects without converting them to display text.</summary>
    public IReadOnlyList<object?> SourceItems { get { VerifyAccess(); return _itemsView.SourceItems; } }

    /// <summary>Gets the immutable snapshot of the currently presented text items.</summary>
    public IReadOnlyList<WclItemsControlItem> Items { get { VerifyAccess(); return _items; } }

    /// <summary>Gets or sets the enumerable source. Observable collections are tracked for changes.</summary>
    public System.Collections.IEnumerable? ItemsSource
    {
        get { VerifyAccess(); return _itemsView.ItemsSource; }
        set { VerifyAccess(); _itemsView.ItemsSource = value; }
    }

    /// <summary>Replaces all static text items and clears any bound source.</summary>
    public void SetItems(IEnumerable<WclItemsControlItem> items)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(items);
        ItemsSource = null;
        var replacement = items.ToArray();
        _itemsView.SetStaticItems(replacement.Cast<object?>());
        SetSnapshot(replacement);
    }

    private void OnItemsViewChanged(object? sender, EventArgs args)
    {
        VerifyAccess();
        SetSnapshot(_itemsView.DisplayValues.Select(value => new WclItemsControlItem(value)));
    }

    private void SetSnapshot(IEnumerable<WclItemsControlItem> items)
    {
        VerifyAccess();
        var replacement = items.ToArray();
        if (replacement.Any(item => item is null))
            throw new ArgumentException("ItemsControl items cannot contain null entries.", nameof(items));
        _items = Array.AsReadOnly(replacement);
        NotifyStateChanged();
    }
}

/// <summary>One static item in the initial WCL ComboBox subset.</summary>
public sealed record WclComboBoxItemData(string Content, bool IsEnabled = true);

/// <summary>Event arguments describing a ComboBox selection change.</summary>
public sealed class WclSelectionChangedEventArgs : WclRoutedEventArgs
{
    public WclSelectionChangedEventArgs(
        int oldSelectedIndex,
        int newSelectedIndex,
        WclComboBoxItemData? oldSelectedItem,
        WclComboBoxItemData? newSelectedItem)
        : base(WclComboBox.SelectionChangedEvent)
    {
        OldSelectedIndex = oldSelectedIndex;
        NewSelectedIndex = newSelectedIndex;
        OldSelectedItem = oldSelectedItem;
        NewSelectedItem = newSelectedItem;
    }

    public int OldSelectedIndex { get; }
    public int NewSelectedIndex { get; }
    public WclComboBoxItemData? OldSelectedItem { get; }
    public WclComboBoxItemData? NewSelectedItem { get; }
}

/// <summary>Backend-neutral ComboBox with a static item collection and index-based selection.</summary>
public class WclComboBox : WclControl
{
    public static readonly DependencyProperty<int> SelectedIndexProperty =
        DependencyProperty<int>.Register<WclComboBox>(
            nameof(SelectedIndex), new PropertyMetadata<int>(-1, value => value >= -1, OnSelectedIndexChanged));

    public static readonly WclRoutedEvent SelectionChangedEvent =
        WclRoutedEvent.Register<WclComboBox>("SelectionChanged", WclRoutingStrategy.Bubble);

    public WclComboBox(
        IWclDispatcher? dispatcher = null,
        IWclRuntimeDiagnosticSink? diagnosticSink = null,
        string? sourceLocation = null)
    {
        _itemsView = new WclItemsSourceView(dispatcher, diagnosticSink, sourceLocation);
        _itemsView.Changed += OnItemsViewChanged;
        RegisterBinding(_itemsView);
    }

    private IReadOnlyList<WclComboBoxItemData> _items = Array.AsReadOnly(Array.Empty<WclComboBoxItemData>());
    private readonly WclItemsSourceView _itemsView;
    private WclDataTemplate? _itemTemplate;
    private bool _settingStaticItems;
    private int? _pendingSelectedIndex;

    public WclDataTemplate? ItemTemplate
    {
        get { VerifyAccess(); return _itemTemplate; }
        set { VerifyAccess(); if (ReferenceEquals(_itemTemplate, value)) return; _itemTemplate = value; NotifyStateChanged(); }
    }

    public string DisplayMemberPath
    {
        get { VerifyAccess(); return _itemsView.DisplayMemberPath; }
        set { VerifyAccess(); _itemsView.DisplayMemberPath = value; }
    }

    public IReadOnlyList<object?> SourceItems { get { VerifyAccess(); return _itemsView.SourceItems; } }

    public System.Collections.IEnumerable? ItemsSource
    {
        get { VerifyAccess(); return _itemsView.ItemsSource; }
        set { VerifyAccess(); _itemsView.ItemsSource = value; }
    }

    /// <summary>Gets the immutable display snapshot of ComboBox items.</summary>
    public IReadOnlyList<WclComboBoxItemData> Items { get { VerifyAccess(); return _items; } }

    /// <summary>Gets or sets the zero-based selected item index, or -1 when no item is selected.</summary>
    public int SelectedIndex { get => GetValue(SelectedIndexProperty); set => SetValue(SelectedIndexProperty, value); }

    /// <summary>Returns true while a requested selection index is waiting for ItemsSource data.</summary>
    public bool HasPendingSelectedIndex { get { VerifyAccess(); return _pendingSelectedIndex.HasValue; } }

    /// <summary>Updates the selection from native user interaction and notifies TwoWay bindings.</summary>
    public void UpdateSelectedIndexFromPlatform(int value)
    {
        VerifyAccess();
        if (SelectedIndex == value) return;
        SelectedIndex = value;
        NotifyBindingTargetValueChanged(nameof(SelectedIndex), value);
    }

    /// <summary>Gets the selected display item, or null when no item is selected.</summary>
    public WclComboBoxItemData? SelectedItem
    {
        get { VerifyAccess(); return SelectedIndex >= 0 && SelectedIndex < _items.Count ? _items[SelectedIndex] : null; }
    }

    /// <summary>Gets the original ItemsSource object at the selected index.</summary>
    public object? SelectedSourceItem
    {
        get { VerifyAccess(); return SelectedIndex >= 0 && SelectedIndex < _itemsView.SourceItems.Count ? _itemsView.SourceItems[SelectedIndex] : null; }
    }

    /// <summary>Replaces all static items while preserving a still-valid selected index.</summary>
    public void SetItems(IEnumerable<WclComboBoxItemData> items)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(items);
        var oldIndex = SelectedIndex;
        var oldItem = SelectedItem;
        var replacement = items.ToArray();
        if (replacement.Any(item => item is null))
            throw new ArgumentException("ComboBox items cannot contain null entries.", nameof(items));

        _settingStaticItems = true;
        try
        {
            _items = Array.AsReadOnly(replacement);
            _itemsView.SetStaticItems(replacement);
            if (!_pendingSelectedIndex.HasValue && oldIndex >= replacement.Length && oldIndex >= 0)
                SelectedIndex = -1;
        }
        finally
        {
            _settingStaticItems = false;
        }

        if (!ApplyPendingSelectedIndexIfReady())
        {
            if (!_pendingSelectedIndex.HasValue && oldIndex >= replacement.Length && oldIndex >= 0)
                RaiseSelectionChanged(oldIndex, -1, oldItem, null);
            else if (oldIndex >= 0 && !Equals(oldItem, SelectedItem))
                RaiseSelectionChanged(oldIndex, oldIndex, oldItem, SelectedItem);
            NotifyStateChanged();
        }
    }

    private void OnItemsViewChanged(object? sender, WclItemsSourceViewChangedEventArgs args)
    {
        VerifyAccess();
        if (_settingStaticItems) return;
        var selected = SelectedIndex >= 0 && SelectedIndex < args.PreviousItems.Count
            ? args.PreviousItems[SelectedIndex] : null;
        var replacement = _itemsView.DisplayValues
            .Select((value, index) => new WclComboBoxItemData(value, _itemsView.SourceItems[index] is not null)).ToArray();
        _items = Array.AsReadOnly(replacement);
        if (ApplyPendingSelectedIndexIfReady()) return;
        if (_pendingSelectedIndex.HasValue)
        {
            NotifyStateChanged();
            return;
        }
        var nextIndex = FindSelectionIndex(args.CurrentItems, selected);
        if (SelectedIndex != nextIndex) SelectedIndex = nextIndex;
        NotifyStateChanged();
    }

    private bool ApplyPendingSelectedIndexIfReady()
    {
        if (_pendingSelectedIndex is not { } pending || pending < 0 || pending >= _items.Count)
            return false;

        _pendingSelectedIndex = null;
        RaiseSelectionChanged(-1, pending, null, GetItem(pending));
        NotifyStateChanged();
        return true;
    }

    private static int FindSelectionIndex(IReadOnlyList<object?> items, object? selected)
    {
        if (selected is null) return -1;
        for (var i = 0; i < items.Count; i++)
            if (ReferenceEquals(items[i], selected)) return i;
        if (selected.GetType().IsValueType || selected is string)
        {
            var match = -1;
            for (var i = 0; i < items.Count; i++)
            {
                if (!Equals(items[i], selected)) continue;
                if (match >= 0) return -1;
                match = i;
            }
            return match;
        }
        return -1;
    }

    private static void OnSelectedIndexChanged(DependencyObject target, int oldValue, int newValue)
    {
        var comboBox = (WclComboBox)target;
        if (comboBox._settingStaticItems)
            return;
        if (newValue >= comboBox.Items.Count)
        {
            if (newValue >= 0 && (comboBox.ItemsSource is not null || comboBox.Items.Count == 0))
            {
                comboBox._pendingSelectedIndex = newValue;
                return;
            }
            throw new ArgumentOutOfRangeException(nameof(newValue), newValue,
                "SelectedIndex must be -1 or refer to an existing ComboBox item.");
        }
        comboBox._pendingSelectedIndex = null;
        comboBox.RaiseSelectionChanged(oldValue, newValue,
            comboBox.GetItem(oldValue), comboBox.GetItem(newValue));
        comboBox.NotifyStateChanged();
    }

    private WclComboBoxItemData? GetItem(int index) =>
        index >= 0 && index < _items.Count ? _items[index] : null;

    private void RaiseSelectionChanged(int oldIndex, int newIndex,
        WclComboBoxItemData? oldItem, WclComboBoxItemData? newItem) =>
        RaiseEvent(new WclSelectionChangedEventArgs(oldIndex, newIndex, oldItem, newItem));
}

/// <summary>Scrollbar visibility policy exposed by the initial WCL ScrollViewer subset.</summary>
public enum WclScrollBarVisibility
{
    Disabled,
    Auto,
    Hidden,
    Visible
}

/// <summary>Backend-neutral content container with scroll-bar visibility settings.</summary>
public class WclScrollViewer : WclControl
{
    public static readonly DependencyProperty<WclScrollBarVisibility> HorizontalScrollBarVisibilityProperty =
        DependencyProperty<WclScrollBarVisibility>.Register<WclScrollViewer>(
            nameof(HorizontalScrollBarVisibility), new PropertyMetadata<WclScrollBarVisibility>(
                WclScrollBarVisibility.Auto, Enum.IsDefined, OnScrollPropertyChanged));

    public static readonly DependencyProperty<WclScrollBarVisibility> VerticalScrollBarVisibilityProperty =
        DependencyProperty<WclScrollBarVisibility>.Register<WclScrollViewer>(
            nameof(VerticalScrollBarVisibility), new PropertyMetadata<WclScrollBarVisibility>(
                WclScrollBarVisibility.Auto, Enum.IsDefined, OnScrollPropertyChanged));

    public static readonly DependencyProperty<bool> BringIntoViewOnFocusChangeProperty =
        DependencyProperty<bool>.Register<WclScrollViewer>(
            nameof(BringIntoViewOnFocusChange), new PropertyMetadata<bool>(true, propertyChanged: OnScrollPropertyChanged));

    /// <summary>
    /// Optional override for whether scrollbars may hide while idle. Null preserves the backend's platform default.
    /// </summary>
    public static readonly DependencyProperty<bool?> AllowAutoHideProperty =
        DependencyProperty<bool?>.Register<WclScrollViewer>(
            nameof(AllowAutoHide), new PropertyMetadata<bool?>(null, propertyChanged: OnScrollPropertyChanged));

    /// <summary>Gets or sets the horizontal scrollbar visibility. Defaults to Auto.</summary>
    public WclScrollBarVisibility HorizontalScrollBarVisibility
    {
        get => GetValue(HorizontalScrollBarVisibilityProperty);
        set => SetValue(HorizontalScrollBarVisibilityProperty, value);
    }

    /// <summary>Gets or sets the vertical scrollbar visibility. Defaults to Auto.</summary>
    public WclScrollBarVisibility VerticalScrollBarVisibility
    {
        get => GetValue(VerticalScrollBarVisibilityProperty);
        set => SetValue(VerticalScrollBarVisibilityProperty, value);
    }

    /// <summary>Gets or sets whether the viewport scrolls to focused content. Defaults to true.</summary>
    public bool BringIntoViewOnFocusChange
    {
        get => GetValue(BringIntoViewOnFocusChangeProperty);
        set => SetValue(BringIntoViewOnFocusChangeProperty, value);
    }

    /// <summary>
    /// Gets or sets whether scrollbars may hide while idle. Null preserves the backend's platform default.
    /// </summary>
    public bool? AllowAutoHide
    {
        get => GetValue(AllowAutoHideProperty);
        set => SetValue(AllowAutoHideProperty, value);
    }

    private static void OnScrollPropertyChanged<T>(DependencyObject target, T oldValue, T newValue) =>
        ((WclScrollViewer)target).NotifyStateChanged();
}

/// <summary>Backend-neutral editable text state.</summary>
public class WclTextBox : FrameworkElement
{
    /// <summary>Raised when the Text property changes, whether from code or user editing.</summary>
    public static readonly WclRoutedEvent TextChangedEvent =
        WclRoutedEvent.Register<WclTextBox>("TextChanged", WclRoutingStrategy.Bubble);

    /// <summary>Dependency property backing <see cref="Text"/>.</summary>
    public static readonly DependencyProperty<string> TextProperty =
        DependencyProperty<string>.Register<WclTextBox>(
            nameof(Text), new PropertyMetadata<string>(string.Empty, propertyChanged: OnTextChanged));

    /// <summary>Dependency property backing <see cref="PlaceholderText"/>.</summary>
    public static readonly DependencyProperty<string> PlaceholderTextProperty =
        DependencyProperty<string>.Register<WclTextBox>(
            nameof(PlaceholderText), new PropertyMetadata<string>(string.Empty, propertyChanged: OnPlaceholderTextChanged));

    /// <summary>Dependency property backing <see cref="TextWrapping"/>.</summary>
    public static readonly DependencyProperty<WclTextWrapping> TextWrappingProperty =
        DependencyProperty<WclTextWrapping>.Register<WclTextBox>(
            nameof(TextWrapping), new PropertyMetadata<WclTextWrapping>(WclTextWrapping.NoWrap,
                value => Enum.IsDefined(value), OnTextWrappingChanged));

    /// <summary>Dependency property backing <see cref="AcceptsReturn"/>.</summary>
    public static readonly DependencyProperty<bool> AcceptsReturnProperty =
        DependencyProperty<bool>.Register<WclTextBox>(
            nameof(AcceptsReturn), new PropertyMetadata<bool>(false, propertyChanged: OnAcceptsReturnChanged));

    /// <summary>Dependency property backing <see cref="IsReadOnly"/>.</summary>
    public static readonly DependencyProperty<bool> IsReadOnlyProperty =
        DependencyProperty<bool>.Register<WclTextBox>(
            nameof(IsReadOnly), new PropertyMetadata<bool>(false, propertyChanged: OnIsReadOnlyChanged));

    /// <summary>Dependency property backing <see cref="MaxLength"/>.</summary>
    public static readonly DependencyProperty<int> MaxLengthProperty =
        DependencyProperty<int>.Register<WclTextBox>(
            nameof(MaxLength), new PropertyMetadata<int>(0, value => value >= 0, OnMaxLengthChanged));

    /// <summary>Gets or sets the editable text.</summary>
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value ?? string.Empty); }
    /// <summary>Gets or sets the prompt displayed while the text box is empty.</summary>
    public string PlaceholderText { get => GetValue(PlaceholderTextProperty); set => SetValue(PlaceholderTextProperty, value ?? string.Empty); }
    /// <summary>Gets or sets whether text wraps at the available line width.</summary>
    public WclTextWrapping TextWrapping { get => GetValue(TextWrappingProperty); set => SetValue(TextWrappingProperty, value); }
    /// <summary>Gets or sets whether the editor accepts newline characters.</summary>
    public bool AcceptsReturn { get => GetValue(AcceptsReturnProperty); set => SetValue(AcceptsReturnProperty, value); }
    /// <summary>Gets or sets whether the editor prevents user changes to its text.</summary>
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }
    /// <summary>Gets or sets the maximum number of text characters accepted by the editor; zero means unlimited.</summary>
    public int MaxLength { get => GetValue(MaxLengthProperty); set => SetValue(MaxLengthProperty, value); }

    private EventHandler? _textEdited;

    /// <summary>Updates text from a platform editing event without requiring backend-specific state.</summary>
    public event EventHandler? TextEdited
    {
        add { VerifyAccess(); _textEdited += value; }
        remove { VerifyAccess(); _textEdited -= value; }
    }

    public void UpdateTextFromPlatform(string? text)
    {
        var normalized = text ?? string.Empty;
        if (string.Equals(Text, normalized, StringComparison.Ordinal)) return;
        Text = normalized;
        NotifyBindingTargetValueChanged(nameof(Text), normalized);
        _textEdited?.Invoke(this, EventArgs.Empty);
    }

    private static void OnTextChanged(DependencyObject target, string oldValue, string newValue)
    {
        var textBox = (WclTextBox)target;
        textBox.InvalidateMeasure();
        textBox.NotifyStateChanged();
        textBox.RaiseEvent(new WclTextChangedEventArgs(TextChangedEvent, oldValue, newValue));
    }

    private static void OnPlaceholderTextChanged(DependencyObject target, string oldValue, string newValue) =>
        ((WclTextBox)target).NotifyStateChanged();

    private static void OnTextWrappingChanged(DependencyObject target, WclTextWrapping oldValue, WclTextWrapping newValue)
    {
        var textBox = (WclTextBox)target;
        textBox.InvalidateMeasure();
        textBox.NotifyStateChanged();
    }

    private static void OnAcceptsReturnChanged(DependencyObject target, bool oldValue, bool newValue)
    {
        var textBox = (WclTextBox)target;
        textBox.InvalidateMeasure();
        textBox.NotifyStateChanged();
    }

    private static void OnIsReadOnlyChanged(DependencyObject target, bool oldValue, bool newValue) =>
        ((WclTextBox)target).NotifyStateChanged();

    private static void OnMaxLengthChanged(DependencyObject target, int oldValue, int newValue) =>
        ((WclTextBox)target).NotifyStateChanged();
}

/// <summary>Supported text weights exposed by the backend-neutral text model.</summary>
public enum WclFontWeight
{
    Normal,
    Medium,
    SemiBold,
    Bold
}

/// <summary>Controls whether a text block wraps text at its available line width.</summary>
public enum WclTextWrapping
{
    /// <summary>Keep text on a single line and allow it to extend beyond the available width.</summary>
    NoWrap,
    /// <summary>Wrap text at the available line width.</summary>
    Wrap
}

/// <summary>Backend-neutral text display control.</summary>
public class WclTextBlock : FrameworkElement
{
    /// <summary>Dependency property backing <see cref="Text"/>.</summary>
    public static readonly DependencyProperty<string> TextProperty =
        DependencyProperty<string>.Register<WclTextBlock>(
            nameof(Text), new PropertyMetadata<string>(string.Empty, propertyChanged: OnTextChanged));

    /// <summary>Dependency property backing <see cref="TextWrapping"/>.</summary>
    public static readonly DependencyProperty<WclTextWrapping> TextWrappingProperty =
        DependencyProperty<WclTextWrapping>.Register<WclTextBlock>(
            nameof(TextWrapping), new PropertyMetadata<WclTextWrapping>(WclTextWrapping.NoWrap,
                value => Enum.IsDefined(value), OnTextWrappingChanged));

    /// <summary>Dependency property backing <see cref="FontSize"/>.</summary>
    public static readonly DependencyProperty<double> FontSizeProperty =
        DependencyProperty<double>.Register<WclTextBlock>(
            nameof(FontSize), new PropertyMetadata<double>(14,
                value => double.IsFinite(value) && value is >= 1 and <= 512, OnFontSizeChanged));

    /// <summary>Dependency property backing <see cref="LineHeight"/>.</summary>
    public static readonly DependencyProperty<double> LineHeightProperty =
        DependencyProperty<double>.Register<WclTextBlock>(
            nameof(LineHeight), new PropertyMetadata<double>(double.NaN,
                value => double.IsNaN(value) || (double.IsFinite(value) && value is >= 1 and <= 1024), OnLineHeightChanged));

    /// <summary>Dependency property backing <see cref="FontWeight"/>.</summary>
    public static readonly DependencyProperty<WclFontWeight> FontWeightProperty =
        DependencyProperty<WclFontWeight>.Register<WclTextBlock>(
            nameof(FontWeight), new PropertyMetadata<WclFontWeight>(WclFontWeight.Normal,
                value => Enum.IsDefined(value), OnFontWeightChanged));

    /// <summary>Gets or sets the displayed text.</summary>
    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value ?? string.Empty); }

    /// <summary>Gets or sets whether text wraps at the available line width. Defaults to NoWrap.</summary>
    public WclTextWrapping TextWrapping { get => GetValue(TextWrappingProperty); set => SetValue(TextWrappingProperty, value); }

    /// <summary>Gets or sets the font size in device-independent units. Defaults to 14.</summary>
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    /// <summary>Gets or sets the line height in device-independent units. NaN uses the font's natural line height.</summary>
    public double LineHeight { get => GetValue(LineHeightProperty); set => SetValue(LineHeightProperty, value); }

    /// <summary>Gets or sets the font weight. Defaults to Normal.</summary>
    public WclFontWeight FontWeight { get => GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    private static void OnTextChanged(DependencyObject target, string oldValue, string newValue)
    {
        var textBlock = (WclTextBlock)target;
        textBlock.InvalidateMeasure();
        textBlock.NotifyStateChanged();
    }

    private static void OnTextWrappingChanged(DependencyObject target, WclTextWrapping oldValue, WclTextWrapping newValue)
    {
        var textBlock = (WclTextBlock)target;
        textBlock.InvalidateMeasure();
        textBlock.NotifyStateChanged();
    }

    private static void OnFontSizeChanged(DependencyObject target, double oldValue, double newValue)
    {
        var textBlock = (WclTextBlock)target;
        textBlock.InvalidateMeasure();
        textBlock.NotifyStateChanged();
    }

    private static void OnFontWeightChanged(DependencyObject target, WclFontWeight oldValue, WclFontWeight newValue)
    {
        var textBlock = (WclTextBlock)target;
        textBlock.InvalidateMeasure();
        textBlock.NotifyStateChanged();
    }

    private static void OnLineHeightChanged(DependencyObject target, double oldValue, double newValue)
    {
        var textBlock = (WclTextBlock)target;
        textBlock.InvalidateMeasure();
        textBlock.NotifyStateChanged();
    }
}
