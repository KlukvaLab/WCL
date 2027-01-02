using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Compat;
using Wcl.Controls;
using Wcl.IR;
using Wcl.Runtime;

namespace Wcl.Render;

/// <summary>Resolves code-behind event names. Parsing itself never compiles or invokes code.</summary>
public interface IWclEventHandlerResolver
{
    EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source);

    EventHandler<RoutedEventArgs> ResolveChecked(string handlerName, WclElement source) =>
        ResolveClick(handlerName, source);

    EventHandler<RoutedEventArgs> ResolveUnchecked(string handlerName, WclElement source) =>
        ResolveClick(handlerName, source);

    EventHandler<RoutedEventArgs> ResolveSelectionChanged(string handlerName, WclElement source) =>
        ResolveClick(handlerName, source);

    /// <summary>Resolves a handler for a backend-neutral routed input event.</summary>
    EventHandler<WclRoutedEventArgs> ResolveRoutedInputEvent(
        string eventName, string handlerName, WclElement source) =>
        throw new NotSupportedException(
            $"The event resolver does not implement routed input event '{eventName}' ('{handlerName}').");
}

/// <summary>
/// Converts the WCL IR into public Avalonia controls. Unsupported properties and events
/// are errors rather than silently ignored values.
/// </summary>
public sealed class WclRenderBuilder
{
    private readonly IWclEventHandlerResolver? eventHandlerResolver;
    private readonly IWclDispatcher runtimeDispatcher = new AvaloniaWclDispatcher();
    private readonly bool allowDocumentEvents;
    private readonly bool restrictBindingProperties;
    private readonly WclResourceDictionary? applicationResources;
    private readonly IWclRuntimeDiagnosticSink? diagnosticSink;
    private readonly WclLayoutDiagnosticMode layoutDiagnosticMode;
    private readonly Stack<WclResourceDictionary> resourceScopes = new();
    private readonly Stack<WclControl> templateParents = new();
    private readonly Stack<WclNameScope> bindingNameScopes = new();
    private readonly List<Action> pendingDynamicResourceBindings = new();
    private readonly List<Action> pendingOneTimeBindings = new();
    private readonly List<(KeyGesture Gesture, MenuItem Item, WclSourceLocation Source)> pendingKeyboardAccelerators = new();

    public WclRenderBuilder(
        IWclEventHandlerResolver? eventHandlerResolver = null,
        WclResourceDictionary? applicationResources = null,
        bool allowDocumentEvents = true,
        bool restrictBindingProperties = false,
        IWclRuntimeDiagnosticSink? diagnosticSink = null)
        : this(eventHandlerResolver, applicationResources, allowDocumentEvents,
            restrictBindingProperties, diagnosticSink, WclLayoutDiagnosticMode.FailuresOnly)
    {
    }

    /// <summary>Builds Runtime controls with an explicit layout-diagnostic detail level.</summary>
    public WclRenderBuilder(IWclRuntimeDiagnosticSink? diagnosticSink, WclLayoutDiagnosticMode layoutDiagnosticMode)
        : this(null, null, allowDocumentEvents: true, restrictBindingProperties: false, diagnosticSink, layoutDiagnosticMode)
    {
    }

    /// <summary>Builds Runtime controls with explicit event, resource, security and diagnostic settings.</summary>
    public WclRenderBuilder(
        IWclEventHandlerResolver? eventHandlerResolver,
        WclResourceDictionary? applicationResources,
        bool allowDocumentEvents,
        bool restrictBindingProperties,
        IWclRuntimeDiagnosticSink? diagnosticSink,
        WclLayoutDiagnosticMode layoutDiagnosticMode)
    {
        this.eventHandlerResolver = eventHandlerResolver;
        this.applicationResources = applicationResources;
        this.allowDocumentEvents = allowDocumentEvents;
        this.restrictBindingProperties = restrictBindingProperties;
        this.diagnosticSink = diagnosticSink;
        if (!Enum.IsDefined(layoutDiagnosticMode))
            throw new ArgumentOutOfRangeException(nameof(layoutDiagnosticMode));
        this.layoutDiagnosticMode = layoutDiagnosticMode;
    }

    public Window BuildWindow(WclDocument document)
    {
        VerifyAvaloniaUiThread();
        ArgumentNullException.ThrowIfNull(document);
        WclBuildTreeValidator.Validate(document.Root);

        var root = document.Root;
        var descriptor = WclCompatibilityRegistry.Resolve(root);
        if (descriptor.Kind != WclControlKind.Window)
        {
            throw new WclException(
                $"The document root must be Window, not '{root.TypeName}'.",
                root.Source);
        }

        RejectGridAttachedPropertiesOutsideGrid(root, "Window root");

        var window = new Window();
        var lifetime = new LegacyBuildLifetime();
        try
        {
            if (!string.IsNullOrWhiteSpace(root.Name))
                window.Name = root.Name;

            ApplyProperties(window, root, isLegacyBuild: true);

            var contentProperty = root.FindProperty("Content");
            if (root.Children.Count > 1)
                throw new WclException("Window can contain only one root visual element.", root.Source);

            if (root.Children.Count == 1 && contentProperty is not null)
            {
                throw new WclException(
                    "Window Content cannot be set both as an attribute and as a child element.",
                    contentProperty.Source);
            }

            if (root.Children.Count == 1)
                window.Content = BuildControl(root.Children[0], child => BuildControl(child, lifetime), lifetime, isLegacyBuild: true);

            EventHandler closed = null!;
            closed = (_, _) =>
            {
                window.Closed -= closed;
                lifetime.Dispose();
            };
            window.Closed += closed;
            return window;
        }
        catch (Exception buildException)
        {
            try
            {
                lifetime.Dispose();
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException(
                    "Legacy Avalonia Window construction failed and its event handlers could not all be detached.",
                    buildException,
                    cleanupException);
            }
            throw;
        }
    }

    /// <summary>Builds a Window whose Grid and StackPanel layout is calculated by WCL Runtime.</summary>
    /// <summary>Builds a runtime Window using the requested application theme for its root visual tree.</summary>
    /// <param name="document">Parsed WCL document.</param>
    /// <param name="dataContext">Optional initial data context for the root visual element.</param>
    /// <param name="applicationTheme">Initial effective theme inherited by elements that do not override it.</param>
    /// <summary>
    /// Builds a document in the restricted mode intended for XAML received from an
    /// untrusted source. Document event handlers are disabled, no application resource
    /// dictionary is exposed, and no application DataContext is attached.
    /// </summary>
    public Window BuildUntrustedRuntimeWindow(
        WclDocument document,
        WclTheme applicationTheme = WclTheme.Light,
        IWclRuntimeDiagnosticSink? diagnosticSink = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return new WclRenderBuilder(eventHandlerResolver: null, applicationResources: null,
                allowDocumentEvents: false, restrictBindingProperties: true,
                diagnosticSink: diagnosticSink ?? this.diagnosticSink,
                layoutDiagnosticMode: layoutDiagnosticMode)
            .BuildRuntimeWindow(document, dataContext: null, applicationTheme);
    }

    public Window BuildRuntimeWindow(
        WclDocument document,
        object? dataContext = null,
        WclTheme applicationTheme = WclTheme.Light)
    {
        ArgumentNullException.ThrowIfNull(document);
        try
        {
            return BuildRuntimeWindowCore(document, dataContext, applicationTheme);
        }
        catch (Exception exception)
        {
            var sourceLocation = exception is WclException wclException && wclException.Location.Line > 0
                ? wclException.Location.ToString()
                : null;
            WclRuntimeDiagnostics.ReportSafely(diagnosticSink, new WclRuntimeDiagnostic(
                WclRuntimeDiagnosticCodes.RuntimeBuildFailed,
                WclDiagnosticSeverity.Error,
                exception.Message,
                Exception: exception,
                Operation: nameof(BuildRuntimeWindow),
                SourceLocation: sourceLocation));
            throw;
        }
    }

    private Window BuildRuntimeWindowCore(
        WclDocument document,
        object? dataContext,
        WclTheme applicationTheme)
    {
        VerifyAvaloniaUiThread();
        ArgumentNullException.ThrowIfNull(document);
        WclBuildTreeValidator.Validate(document.Root);
        if (!Enum.IsDefined(applicationTheme))
            throw new ArgumentOutOfRangeException(nameof(applicationTheme));
        var root = document.Root;
        var descriptor = WclCompatibilityRegistry.Resolve(root);
        if (descriptor.Kind != WclControlKind.Window)
            throw new WclException($"The document root must be Window, not '{root.TypeName}'.", root.Source);

        RejectGridAttachedPropertiesOutsideGrid(root, "Window root");
        pendingDynamicResourceBindings.Clear();
        pendingOneTimeBindings.Clear();
        pendingKeyboardAccelerators.Clear();
        var window = new Window();
        if (!string.IsNullOrWhiteSpace(root.Name)) window.Name = root.Name;

        FrameworkElement? runtimeRootForCleanup = null;
        if (applicationResources is not null)
            resourceScopes.Push(applicationResources);

        ResourceScope rootResources;
        try
        {
            // Application resources are the fallback scope for StaticResource values
            // materialized while Window.Resources (including Styles) is being created.
            rootResources = CreateResourceScope(root);
        }
        catch
        {
            if (applicationResources is not null)
                resourceScopes.Pop();
            throw;
        }
        resourceScopes.Push(rootResources.Dictionary);
        try
        {
            if (root.Properties.Any(property => property.DynamicResourceReference is not null))
            {
                var unsupported = root.Properties.First(property => property.DynamicResourceReference is not null);
                throw new WclException("DynamicResource is not supported on the Window root; apply it to a child FrameworkElement instead.", unsupported.Source);
            }
            if (root.FindProperty("Title") is { TemplateBindingReference: not null } templateBoundTitle)
                throw new WclException("Window.Title does not support TemplateBinding.", templateBoundTitle.Source);
            ApplyProperties(window, root, allowWindowTitleBinding: true);
            if (root.Children.Count > 1)
                throw new WclException("Window can contain only one root visual element.", root.Source);
            if (root.Children.Count == 0 && root.FindProperty("Title") is { BindingReference: not null } titleBindingProperty)
                throw new WclException("Window.Title Binding requires a Runtime root visual element.", titleBindingProperty.Source);
            if (root.Children.Count == 1 && root.FindProperty("Content") is not null)
                throw new WclException("Window Content cannot be set both as an attribute and as a child element.", root.FindProperty("Content")!.Source);
            if (root.Children.Count == 1)
            {
                EnsureAdaptiveVisualStatesOnlyOnWindowRoot(root.Children[0]);
                if (!string.IsNullOrWhiteSpace(root.Name) && ContainsElementNameBinding(root.Children[0], root.Name))
                    throw new WclException($"ElementName binding cannot target the Window root '{root.Name}' because Window is not part of the WCL runtime visual tree.", root.Source);
                bindingNameScopes.Push(new WclNameScope());
                object builtRoot;
                try
                {
                    builtRoot = BuildRuntimeControl(root.Children[0]);
                    if (GetRuntimeElement(builtRoot) is { } builtRuntimeRoot)
                        runtimeRootForCleanup = builtRuntimeRoot;
                    if (dataContext is not null && runtimeRootForCleanup is { } dataContextRoot)
                        dataContextRoot.DataContext = dataContext;

                    if (root.FindProperty("Title") is { BindingReference: { } titleBinding } titleProperty)
                    {
                        if (titleBinding.AncestorType is not null)
                            throw new WclException("Window.Title Binding supports DataContext or ElementName sources, not RelativeSource FindAncestor.", titleProperty.Source);
                        if (titleBinding.ElementName is { } titleElementName &&
                            !string.IsNullOrWhiteSpace(root.Name) &&
                            string.Equals(titleElementName, root.Name, StringComparison.Ordinal))
                            throw new WclException($"ElementName binding cannot target the Window root '{root.Name}' because Window is not part of the WCL runtime visual tree.", titleProperty.Source);

                        var bindingTarget = runtimeRootForCleanup
                            ?? throw new WclException("Window.Title Binding requires a Runtime root visual element.", titleProperty.Source);
                        BindRuntimeValue(bindingTarget, titleProperty, titleBinding,
                            value => window.Title = BindingString(value) ?? string.Empty);
                    }
                }
                finally { bindingNameScopes.Pop(); }
                window.Content = GetNativeControl(builtRoot);
                if (runtimeRootForCleanup is { } runtimeRoot)
                {
                    runtimeRoot.RequestedTheme = applicationTheme;
                    // Merged dictionaries are searched from last to first: window resources
                    // override application resources while application resources remain fallback.
                    if (applicationResources is not null)
                        runtimeRoot.Resources.AddMergedDictionary(applicationResources);
                    if (rootResources.Dictionary.Count > 0)
                        runtimeRoot.Resources.AddMergedDictionary(rootResources.Dictionary);
                    QueueRuntimeWindowLocalization(runtimeRoot, window, root);
                    if (HasWindowAdaptiveTriggers(root.Children[0]))
                        AttachAdaptiveWindowTriggers(window, runtimeRoot);

                    // Runtime proxies and presenter callbacks are owned by this tree. Close
                    // detaches both model bindings and every native/backend subscription.
                    EventHandler closed = null!;
                    closed = (_, _) =>
                    {
                        window.Closed -= closed;
                        WclAvaloniaControlSync.DisposeRuntimeTree(runtimeRoot);
                    };
                    window.Closed += closed;
                }
            }
            RegisterKeyboardAccelerators(window);
            foreach (var bind in pendingDynamicResourceBindings.ToArray())
                bind();
            pendingDynamicResourceBindings.Clear();
            foreach (var bind in pendingOneTimeBindings.ToArray())
                bind();
            pendingOneTimeBindings.Clear();
            if (diagnosticSink is not null && runtimeRootForCleanup is { } diagnosticRoot)
            {
                var layoutSession = WclLayoutDiagnostics.Attach(diagnosticRoot, diagnosticSink, layoutDiagnosticMode);
                EventHandler closed = null!;
                closed = (_, _) =>
                {
                    window.Closed -= closed;
                    layoutSession.Dispose();
                };
                window.Closed += closed;
            }
            return window;
        }
        catch (Exception buildException)
        {
            if (runtimeRootForCleanup is not null)
            {
                try
                {
                    WclAvaloniaControlSync.DisposeRuntimeTree(runtimeRootForCleanup);
                }
                catch (Exception cleanupException)
                {
                    throw new AggregateException(
                        "Runtime Window construction failed and its partially built tree could not be fully disposed.",
                        buildException,
                        cleanupException);
                }
            }
            throw;
        }
        finally
        {
            pendingDynamicResourceBindings.Clear();
            pendingOneTimeBindings.Clear();
            pendingKeyboardAccelerators.Clear();
            resourceScopes.Pop();
            if (applicationResources is not null)
                resourceScopes.Pop();
        }
    }

    private static bool ContainsElementNameBinding(WclElement element, string name) =>
        element.Properties.Any(property => string.Equals(property.BindingReference?.ElementName, name, StringComparison.Ordinal)) ||
        element.Children.Any(child => ContainsElementNameBinding(child, name));

    private object BuildRuntimeControl(WclElement element)
    {
        var localResources = CreateResourceScope(element);
        resourceScopes.Push(localResources.Dictionary);
        try
        {
            var built = BuildRuntimeControlCore(element);
            if (GetRuntimeElement(built) is { } runtimeElement)
            {
                WireRuntimeInputEvents(runtimeElement, element);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeElement, GetNativeControl(built));
                runtimeElement.Name = element.Name;
                if (!string.IsNullOrWhiteSpace(element.Name) && bindingNameScopes.TryPeek(out var bindingScope))
                    bindingScope.Register(element.Name, runtimeElement);
                foreach (var entry in localResources.Entries)
                    runtimeElement.Resources.Add(entry.Key, entry.Value);
                QueueRuntimeLocalization(runtimeElement, element);
                if (element.VisualStateGroups is not null)
                {
                    ApplyRuntimeVisualStateGroups(runtimeElement, element);
                    AttachAdaptiveContainerTriggers(runtimeElement, element);
                }
            }
            return built;
        }
        finally
        {
            resourceScopes.Pop();
        }
    }

    private void QueueRuntimeLocalization(FrameworkElement runtimeElement, WclElement element)
    {
        if (string.IsNullOrWhiteSpace(element.Uid)) return;

        void Queue(string propertyName, string fallback, Action<string> apply)
        {
            var property = element.FindProperty(propertyName);
            // Explicit expressions are stronger than automatic x:Uid localization.
            if (property is not null &&
                (property.BindingReference is not null || property.StaticResourceReference is not null ||
                 property.DynamicResourceReference is not null || property.TemplateBindingReference is not null))
                return;
            var key = $"{element.Uid}.{propertyName}";
            pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResourceWithFallback(
                key, fallback, apply, runtimeDispatcher, diagnosticSink, element.Source.ToString()));
        }

        if (runtimeElement is WclContentPresenter contentPresenter && element.Children.Count == 0)
        {
            var content = element.FindProperty("Content");
            Queue("Content", content?.Value ??
                Convert.ToString(contentPresenter.Content, CultureInfo.InvariantCulture) ?? string.Empty,
                value => contentPresenter.Content = value);
        }

        if (runtimeElement is WclTextBlock textBlock)
        {
            var text = element.FindProperty("Text") ?? element.FindProperty("Content");
            if (text is null || (text.BindingReference is null && text.StaticResourceReference is null &&
                text.DynamicResourceReference is null && text.TemplateBindingReference is null))
                Queue("Text", text?.Value ?? textBlock.Text, value => textBlock.Text = value);
        }
        else if (runtimeElement is Wcl.Runtime.WclTextBox textBox)
        {
            var text = element.FindProperty("Text");
            if (text is null || (text.BindingReference is null && text.StaticResourceReference is null &&
                text.DynamicResourceReference is null && text.TemplateBindingReference is null))
                Queue("Text", text?.Value ?? textBox.Text, value => textBox.Text = value);

            var placeholder = element.FindProperty("PlaceholderText");
            Queue("PlaceholderText", placeholder?.Value ?? textBox.PlaceholderText,
                value => textBox.PlaceholderText = value);
        }

        var accessKey = element.FindProperty("AccessKeyManager.AccessKey");
        if (accessKey is null || (accessKey.BindingReference is null && accessKey.StaticResourceReference is null &&
            accessKey.DynamicResourceReference is null && accessKey.TemplateBindingReference is null))
        {
            var fallback = accessKey?.Value ?? WclAccessKeyManager.GetAccessKey(runtimeElement);
            Queue("AccessKeyManager.AccessKey", fallback, value =>
            {
                try { WclAccessKeyManager.SetAccessKey(runtimeElement, value); }
                catch (ArgumentException exception)
                {
                    throw new WclException(
                        "Localized AccessKeyManager.AccessKey must contain exactly one Unicode text element or be empty.",
                        accessKey?.Source ?? element.Source, exception);
                }
            });
        }

        Queue("AutomationProperties.Name", element.FindProperty("AutomationProperties.Name")?.Value ??
            runtimeElement.AutomationName ?? string.Empty, value => runtimeElement.AutomationName = value);
        Queue("AutomationProperties.HelpText", element.FindProperty("AutomationProperties.HelpText")?.Value ??
            runtimeElement.AutomationHelpText ?? string.Empty, value => runtimeElement.AutomationHelpText = value);
    }

    private void QueueRuntimeWindowLocalization(FrameworkElement runtimeRoot, Window window, WclElement root)
    {
        if (string.IsNullOrWhiteSpace(root.Uid)) return;

        var title = root.FindProperty("Title");
        if (title is not null &&
            (title.BindingReference is not null || title.StaticResourceReference is not null ||
             title.DynamicResourceReference is not null || title.TemplateBindingReference is not null))
            return;

        var fallback = title?.Value ?? window.Title ?? string.Empty;
        pendingDynamicResourceBindings.Add(() => runtimeRoot.BindDynamicResourceWithFallback(
            $"{root.Uid}.Title", fallback, value => window.Title = value,
            runtimeDispatcher, diagnosticSink, root.Source.ToString()));
    }

    private object BuildRuntimeControlCore(WclElement element)
    {
        var descriptor = WclCompatibilityRegistry.Resolve(element);
        if (descriptor.Kind == WclControlKind.Button)
        {
            var runtimeButton = new WclAvaloniaButtonProxy(new Wcl.Controls.WclButton());
            ApplyElementStyle(runtimeButton, element);
            // Apply the WinUI baseline only when neither a local value nor a Style
            // setter supplied Padding. Setting it before ApplyElementStyle would turn
            // the default into a local value and incorrectly mask an explicit setter.
            if (!runtimeButton.HasValueSource(FrameworkElement.PaddingProperty))
            {
                var buttonPadding = Wcl.Controls.WclButton.DefaultPadding;
                runtimeButton.Padding = new WclThickness(buttonPadding.Left, buttonPadding.Top,
                    buttonPadding.Right, buttonPadding.Bottom);
            }
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeButton.NativeControl.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("Button can contain at most one child element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("Button Content cannot be set both as an attribute and as a child element.", element.Source);

            var dataTemplate = CreateRuntimeDataTemplate(element, runtimeButton);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (dataTemplate is not null && controlTemplate is not null)
                throw new WclException("Button cannot declare both ContentTemplate and ControlTemplate in this WCL subset.", element.Source);
            if ((dataTemplate is not null || controlTemplate is not null) && element.Children.Count == 1)
                throw new WclException("Button cannot combine a visual child with a template in this WCL subset.", element.Source);
            ApplyRuntimeLeafProperties(runtimeButton, element);
            if (dataTemplate is not null) runtimeButton.ContentTemplate = dataTemplate;
            if (controlTemplate is not null) runtimeButton.Template = controlTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimeButton.Content = runtimeChild;
            }
            WireRuntimeEvents(runtimeButton, element);
            ApplyRuntimeButtonFlyout(runtimeButton, element);
            return runtimeButton;
        }
        if (descriptor.Kind == WclControlKind.CheckBox)
        {
            // Reserve the same default outer gutter as the native WCL CheckBox style.
            // Explicit XAML Margin, applied below, remains the caller's override.
            var inset = Wcl.Controls.WclCheckBox.DefaultHorizontalInset;
            var runtimeCheckBox = new WclAvaloniaCheckBoxProxy(new Wcl.Controls.WclCheckBox())
            {
                Margin = new WclThickness(inset, 0, inset, 0)
            };
            ApplyElementStyle(runtimeCheckBox, element);
            // The runtime proxy forwards Padding to native Avalonia. Use the same
            // default content gap as WCL's CheckBox template, without masking Style
            // setters or a local XAML Padding value.
            if (!runtimeCheckBox.HasValueSource(FrameworkElement.PaddingProperty))
                runtimeCheckBox.Padding = new WclThickness(Wcl.Controls.WclCheckBox.DefaultContentSpacing, 0, 0, 0);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeCheckBox.NativeControl.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("CheckBox can contain at most one content element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("CheckBox Content cannot be set both as an attribute and as a child element.", element.Source);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (controlTemplate is not null && element.Children.Count == 1)
                throw new WclException("CheckBox cannot combine a visual child with a ControlTemplate in this WCL subset.", element.Source);
            ApplyRuntimeLeafProperties(runtimeCheckBox, element);
            if (controlTemplate is not null) runtimeCheckBox.Template = controlTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimeCheckBox.Content = runtimeChild;
            }
            WireRuntimeEvents(runtimeCheckBox, element);
            return runtimeCheckBox;
        }
        if (descriptor.Kind == WclControlKind.ItemsPresenter)
        {
            if (templateParents.Count == 0 || templateParents.Peek() is not (Wcl.Runtime.WclItemsControl or Wcl.Runtime.WclListView))
                throw new WclException("ItemsPresenter is supported only inside an ItemsControl or ListView ControlTemplate.", element.Source);
            if (element.Children.Count != 0 || element.PropertyElements.Count != 0 || element.Events.Count != 0)
                throw new WclException("ItemsPresenter cannot contain children, property elements or events in this WCL subset.", element.Source);
            var nativeItemsPresenter = new global::Avalonia.Controls.Presenters.ItemsPresenter();
            if (!string.IsNullOrWhiteSpace(element.Name)) nativeItemsPresenter.Name = element.Name;
            var runtimeItemsPresenter = new WclAvaloniaElementProxy(nativeItemsPresenter);
            ApplyElementStyle(runtimeItemsPresenter, element);
            ApplyRuntimeLeafProperties(runtimeItemsPresenter, element);
            return runtimeItemsPresenter;
        }
        if (descriptor.Kind == WclControlKind.ListView)
        {
            var items = ParseRuntimeListViewItems(element);
            var runtimeListView = new WclAvaloniaListViewProxy(
                new Wcl.Controls.WclListView(), runtimeDispatcher, diagnosticSink, element.Source.ToString());
            runtimeListView.SetItems(items);
            var itemTemplate = CreateRuntimeDataTemplate(element, runtimeListView, "ItemTemplate", trackItemInstances: true);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (itemTemplate is not null) runtimeListView.ItemTemplate = itemTemplate;
            if (controlTemplate is not null) runtimeListView.Template = controlTemplate;
            var viewElement = element.PropertyElements.FirstOrDefault(property => property.Name == "View");
            if (viewElement?.GridView is not null)
                runtimeListView.GridView = viewElement.GridView.Columns
                    .Select(column => new WclListViewColumn(column.Header, column.DisplayMemberPath, column.Width)).ToArray();
            WireRuntimeEvents(runtimeListView, element);
            ApplyElementStyle(runtimeListView, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeListView.NativeControl.Name = element.Name;
            ApplyRuntimeLeafProperties(runtimeListView, element);
            return runtimeListView;
        }
        if (descriptor.Kind == WclControlKind.ItemsControl)
        {
            var items = ParseRuntimeItemsControlItems(element);
            var runtimeItemsControl = new WclAvaloniaItemsControlProxy(
                new Wcl.Controls.WclItemsControl(), runtimeDispatcher, diagnosticSink, element.Source.ToString());
            runtimeItemsControl.SetItems(items);
            var itemTemplate = CreateRuntimeDataTemplate(element, runtimeItemsControl, "ItemTemplate", trackItemInstances: true);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (itemTemplate is not null) runtimeItemsControl.ItemTemplate = itemTemplate;
            if (controlTemplate is not null) runtimeItemsControl.Template = controlTemplate;
            ApplyElementStyle(runtimeItemsControl, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeItemsControl.NativeControl.Name = element.Name;
            ApplyRuntimeLeafProperties(runtimeItemsControl, element);
            return runtimeItemsControl;
        }
        if (descriptor.Kind == WclControlKind.ComboBox)
        {
            var items = ParseRuntimeComboBoxItems(element);
            var runtimeComboBox = new WclAvaloniaComboBoxProxy(
                new Wcl.Controls.WclComboBox(), runtimeDispatcher, diagnosticSink, element.Source.ToString());
            runtimeComboBox.SetItems(items);
            var itemTemplate = CreateRuntimeDataTemplate(element, runtimeComboBox, "ItemTemplate", trackItemInstances: true);
            if (itemTemplate is not null) runtimeComboBox.ItemTemplate = itemTemplate;
            WireRuntimeEvents(runtimeComboBox, element);
            ApplyElementStyle(runtimeComboBox, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeComboBox.NativeControl.Name = element.Name;
            ApplyRuntimeLeafProperties(runtimeComboBox, element);
            return runtimeComboBox;
        }
        if (descriptor.Kind == WclControlKind.ScrollViewer)
        {
            var runtimeScrollViewer = new WclAvaloniaScrollViewerProxy(new Wcl.Controls.WclScrollViewer());
            ApplyElementStyle(runtimeScrollViewer, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeScrollViewer.NativeControl.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("ScrollViewer can contain at most one content element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("ScrollViewer Content cannot be set both as an attribute and as a child element.", element.Source);
            var dataTemplate = CreateRuntimeDataTemplate(element, runtimeScrollViewer);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (dataTemplate is not null && controlTemplate is not null)
                throw new WclException("ScrollViewer cannot declare both ContentTemplate and ControlTemplate in this WCL subset.", element.Source);
            if ((dataTemplate is not null || controlTemplate is not null) && element.Children.Count == 1)
                throw new WclException("ScrollViewer cannot combine visual child content with a template in this WCL subset.", element.Source);
            ApplyRuntimeLeafProperties(runtimeScrollViewer, element);
            if (dataTemplate is not null) runtimeScrollViewer.ContentTemplate = dataTemplate;
            if (controlTemplate is not null) runtimeScrollViewer.Template = controlTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimeScrollViewer.Content = runtimeChild;
            }
            return runtimeScrollViewer;
        }
        if (descriptor.Kind == WclControlKind.TextBox)
        {
            var runtimeTextBox = new WclAvaloniaTextBoxProxy(new Wcl.Controls.WclTextBox());
            ApplyElementStyle(runtimeTextBox, element);
            // Apply the WinUI TextBox padding as a fallback only. A local XAML value
            // or Style setter keeps precedence over the native control's theme default.
            if (!runtimeTextBox.HasValueSource(FrameworkElement.PaddingProperty))
            {
                var padding = Wcl.Controls.WclTextBox.DefaultPadding;
                runtimeTextBox.Padding = new WclThickness(padding.Left, padding.Top,
                    padding.Right, padding.Bottom);
            }
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeTextBox.NativeControl.Name = element.Name;
            ApplyRuntimeLeafProperties(runtimeTextBox, element);
            return runtimeTextBox;
        }
        if (descriptor.Kind == WclControlKind.TextBlock)
        {
            var runtimeTextBlock = new WclAvaloniaTextBlockProxy(new TextBlock());
            ApplyElementStyle(runtimeTextBlock, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeTextBlock.NativeControl.Name = element.Name;
            ApplyRuntimeLeafProperties(runtimeTextBlock, element);
            return runtimeTextBlock;
        }
        if (descriptor.Kind == WclControlKind.Border)
        {
            var isCard = element.TypeName == "Card";
            var nativeBorder = isCard ? new WclCard() : new Border();
            var runtimeBorder = new WclAvaloniaBorderProxy(nativeBorder);
            if (isCard)
            {
                var padding = WclCard.DefaultPadding;
                runtimeBorder.Padding = new Wcl.Runtime.WclThickness(
                    padding.Left, padding.Top, padding.Right, padding.Bottom);
            }
            ApplyElementStyle(runtimeBorder, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) nativeBorder.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("Border can contain only one child element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("Border Content cannot be set both as an attribute and as a child element.", element.Source);
            var dataTemplate = CreateRuntimeDataTemplate(element, runtimeBorder);
            if (dataTemplate is not null && element.Children.Count == 1)
                throw new WclException("Border cannot combine visual child content with ContentTemplate in this WCL subset.", element.Source);

            // Border has a dedicated Runtime construction path, so apply the shared
            // FrameworkElement transform parser explicitly before its property loop.
            ApplyRuntimeRenderTransform(runtimeBorder, element);

            foreach (var property in element.Properties)
            {
                if (property.Name == "Style") continue;
                var value = property.Value.Trim();
                if (TryApplyRuntimeStackingProperty(runtimeBorder, property) || TryApplyRuntimeFocusScopeProperty(runtimeBorder, property) || TryApplyRuntimeAccessKeyProperty(runtimeBorder, property))
                    continue;
                EnsureStaticResourcePropertySupported(property);
                if (TryQueueDynamicResource(runtimeBorder, property))
                    continue;
                if (TryApplyRuntimeTemplateBinding(runtimeBorder, element, property))
                    continue;
                if (property.BindingReference is not null && property.Name != "Content")
                {
                    ApplyRuntimeFrameworkBinding(runtimeBorder, element, property);
                    continue;
                }
                if (property.Name == "Content" && property.BindingReference is { } binding)
                {
                    Action<object?> apply = content => runtimeBorder.Content = content;
                    BindRuntimeValue(runtimeBorder, property, binding, apply);
                    continue;
                }
                try
                {
                    switch (property.Name)
                    {
                        case "Padding":
                            runtimeBorder.Padding = ParseRuntimeThicknessProperty(property);
                            break;
                        case "RenderTransform":
                            runtimeBorder.RenderTransform = ParseRuntimeTransformProperty(property);
                            break;
                        case "RenderTransformOrigin":
                            runtimeBorder.RenderTransformOrigin = ParseRuntimePointProperty(property);
                            break;
                        case "Background":
                            nativeBorder.Background = ParseBrushProperty(property);
                            break;
                        case "BorderBrush":
                            nativeBorder.BorderBrush = ParseBrushProperty(property);
                            break;
                        case "BorderThickness":
                            nativeBorder.BorderThickness = ParseThicknessProperty(property);
                            break;
                        case "CornerRadius":
                            nativeBorder.CornerRadius = ParseCornerRadiusValue(value, property.Source);
                            break;
                        case "Content":
                            runtimeBorder.Content = property.StaticResourceReference is null
                                ? property.Value
                                : ResolveResourceValue(property);
                            break;
                        case "Width": runtimeBorder.Width = ParseSize(value); break;
                        case "Height": runtimeBorder.Height = ParseSize(value); break;
                        case "Margin": runtimeBorder.Margin = ParseRuntimeThicknessProperty(property); break;
                        case "HorizontalAlignment": runtimeBorder.HorizontalAlignment = Enum.Parse<WclHorizontalAlignment>(value, true); break;
                        case "VerticalAlignment": runtimeBorder.VerticalAlignment = Enum.Parse<WclVerticalAlignment>(value, true); break;
                        case "IsEnabled": runtimeBorder.IsEnabled = bool.Parse(value); break;
                        case "IsHitTestVisible": runtimeBorder.IsHitTestVisible = bool.Parse(value); break;
                        case "ClipToBounds": runtimeBorder.ClipToBounds = bool.Parse(value); break;
                        case "Opacity": runtimeBorder.Opacity = ParseOpacity(value); break;
                        case "Visibility": runtimeBorder.Visibility = Enum.Parse<WclVisibility>(value, true); break;
                        case "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan":
                            // Grid owns attached-property placement; the parent Grid applies it
                            // after the child has been constructed.
                            break;
                        default: throw new WclException($"The WCL Runtime Border does not support property '{property.Name}'.", property.Source);
                    }
                }
                catch (WclException) { throw; }
                catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
                {
                    throw new WclException($"Invalid value '{property.Value}' for property '{property.Name}'.", property.Source, exception);
                }
            }

            if (dataTemplate is not null) runtimeBorder.ContentTemplate = dataTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimeBorder.Content = runtimeChild;
            }
            return runtimeBorder;
        }
        if (descriptor.Kind == WclControlKind.ContentControl)
        {
            var runtimeContentControl = new WclAvaloniaContentControlProxy(new global::Avalonia.Controls.ContentControl());
            ApplyElementStyle(runtimeContentControl, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) runtimeContentControl.NativeControl.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("ContentControl can contain only one child element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("ContentControl Content cannot be set both as an attribute and as a child element.", element.Source);

            var dataTemplate = CreateRuntimeDataTemplate(element, runtimeContentControl);
            var controlTemplate = CreateRuntimeControlTemplate(element);
            if (dataTemplate is not null && controlTemplate is not null)
                throw new WclException("ContentControl cannot declare both ContentTemplate and ControlTemplate in this WCL subset.", element.Source);
            if ((dataTemplate is not null || controlTemplate is not null) && element.Children.Count == 1)
                throw new WclException("ContentControl cannot combine visual child content and a template in this WCL subset.", element.Source);
            ApplyRuntimeLeafProperties(runtimeContentControl, element);
            if (dataTemplate is not null) runtimeContentControl.ContentTemplate = dataTemplate;
            if (controlTemplate is not null) runtimeContentControl.Template = controlTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimeContentControl.Content = runtimeChild;
            }
            return runtimeContentControl;
        }
        if (descriptor.Kind == WclControlKind.ContentPresenter)
        {
            var nativeHost = new Border();
            var runtimePresenter = new WclAvaloniaContentPresenterProxy(nativeHost);
            ApplyElementStyle(runtimePresenter, element);
            if (!string.IsNullOrWhiteSpace(element.Name)) nativeHost.Name = element.Name;
            if (element.Children.Count > 1)
                throw new WclException("ContentPresenter can contain only one child element.", element.Source);
            if (element.Children.Count == 1 && element.FindProperty("Content") is not null)
                throw new WclException("ContentPresenter Content cannot be set both as an attribute and as a child element.", element.Source);

            var dataTemplate = CreateRuntimeDataTemplate(element, runtimePresenter);
            if (dataTemplate is not null && element.Children.Count == 1)
                throw new WclException("ContentPresenter cannot combine visual child content and ContentTemplate in this WCL subset.", element.Source);
            ApplyRuntimeLeafProperties(runtimePresenter, element);
            if (dataTemplate is not null) runtimePresenter.ContentTemplate = dataTemplate;
            if (element.Children.Count == 1)
            {
                var runtimeChild = BuildRuntimeChild(element.Children[0], out var nativeChild);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeChild);
                runtimePresenter.Content = runtimeChild;
            }
            return runtimePresenter;
        }

        if (descriptor.Kind is not (WclControlKind.Grid or WclControlKind.StackPanel))
            return BuildControl(element, BuildControl);

        var presenter = BuildRuntimePresenter(element, descriptor.Kind);
        ApplyElementStyle(presenter.RuntimeRoot, element);
        if (!string.IsNullOrWhiteSpace(element.Name)) presenter.Name = element.Name;
        ApplyRuntimeFrameworkProperties(presenter.RuntimeRoot, element);
        ApplyProperties(presenter, element);
        return presenter;
    }

    private void ApplyRuntimeButtonFlyout(WclAvaloniaButtonProxy button, WclElement element)
    {
        var declarations = element.PropertyElements.Where(item => item.Name == "Flyout").ToArray();
        if (declarations.Length > 1)
            throw new WclException("Button can declare Flyout only once.", element.Source);
        if (declarations.Length == 0) return;

        var declaration = declarations[0];
        if (declaration.Items.Count == 0)
            throw new WclException("Button.Flyout must contain at least one menu entry.", declaration.Source);

        var menu = new StackPanel { Spacing = 2 };
        var flyout = new Flyout { Content = menu };
        foreach (var item in declaration.Items)
            menu.Children.Add(BuildRuntimeFlyoutItem(item, 0, button));
        ConfigureRadioMenuGroups(menu.Children.OfType<MenuItem>(), button);
        ConfigureFlyoutItemDismissal(menu.Children.OfType<MenuItem>(), flyout, button);
        ConfigureFlyoutKeyboardNavigation(menu.Children.OfType<MenuItem>(), flyout, button, parent: null);

        flyout.FlyoutPresenterClasses.Add("wcl-flyout-presenter");
        button.NativeControl.Flyout = flyout;
        WclAvaloniaRuntimeLifetime.Track(button, () =>
        {
            if (ReferenceEquals(button.NativeControl.Flyout, flyout))
                button.NativeControl.Flyout = null;
        });
    }

    private Control BuildRuntimeFlyoutItem(WclElement item, int depth, WclAvaloniaButtonProxy lifetimeOwner)
    {
        const int maxSubmenuDepth = 8;
        if (depth > maxSubmenuDepth)
            throw new WclException($"MenuFlyoutSubItem nesting cannot exceed {maxSubmenuDepth} levels.", item.Source);

        var descriptor = WclCompatibilityRegistry.Resolve(item);
        var acceleratorDeclarations = item.PropertyElements.Where(property => property.Name == "KeyboardAccelerators").ToArray();
        if (item.PropertyElements.Any(property => property.Name != "KeyboardAccelerators"))
            throw new WclException("Menu flyout entries support only the KeyboardAccelerators property element.", item.Source);
        if (acceleratorDeclarations.Length > 1)
            throw new WclException($"{item.TypeName}.KeyboardAccelerators can be declared only once.", acceleratorDeclarations[1].Source);

        if (descriptor.Kind == WclControlKind.MenuFlyoutSeparator)
        {
            if (item.Properties.Count != 0 || item.Events.Count != 0 || item.Children.Count != 0)
                throw new WclException("MenuFlyoutSeparator does not accept properties, children or events.", item.Source);
            return new Wcl.Controls.WclMenuFlyoutSeparator();
        }

        var isToggleItem = descriptor.Kind == WclControlKind.ToggleMenuFlyoutItem;
        var isRadioItem = descriptor.Kind == WclControlKind.RadioMenuFlyoutItem;
        var isSubItem = descriptor.Kind == WclControlKind.MenuFlyoutSubItem;
        if (descriptor.Kind != WclControlKind.MenuFlyoutItem && !isToggleItem && !isRadioItem && !isSubItem)
            throw new WclException("Flyouts can contain only MenuFlyoutItem, ToggleMenuFlyoutItem, RadioMenuFlyoutItem, MenuFlyoutSubItem and MenuFlyoutSeparator elements.", item.Source);
        if (!isSubItem && item.Children.Count != 0)
            throw new WclException($"{item.TypeName} cannot contain child elements.", item.Source);
        if (isSubItem && item.Children.Count == 0)
            throw new WclException("MenuFlyoutSubItem must contain at least one menu entry.", item.Source);
        if (item.Events.Count > 1)
            throw new WclException($"{item.TypeName} can declare at most one event.", item.Source);

        var text = item.FindProperty("Text")
            ?? throw new WclException($"{item.TypeName} requires a Text attribute.", item.Source);
        if (text.BindingReference is not null || text.StaticResourceReference is not null || text.DynamicResourceReference is not null)
            throw new WclException($"{item.TypeName} Text must be a literal string in this WCL subset.", text.Source);

        MenuItem nativeItem = isSubItem
            ? new Wcl.Controls.WclMenuFlyoutSubItem()
            : isToggleItem
                ? new Wcl.Controls.WclToggleMenuFlyoutItem()
                : isRadioItem
                    ? new Wcl.Controls.WclRadioMenuFlyoutItem()
                    : new Wcl.Controls.WclMenuFlyoutItem();
        var icon = item.FindProperty("Icon");
        if (icon is not null && (icon.BindingReference is not null || icon.StaticResourceReference is not null || icon.DynamicResourceReference is not null))
            throw new WclException($"{item.TypeName} Icon must be a literal text glyph in this WCL subset.", icon.Source);
        if (icon is null)
        {
            nativeItem.Header = text.Value;
        }
        else
        {
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(new TextBlock
            {
                Text = icon.Value,
                MinWidth = 18,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "wcl-menu-flyout-icon" }
            });
            header.Children.Add(new TextBlock
            {
                Text = text.Value,
                VerticalAlignment = VerticalAlignment.Center
            });
            nativeItem.Header = header;
        }

        if (item.FindProperty("IsEnabled") is { } enabled)
        {
            if (!bool.TryParse(enabled.Value, out var isEnabled))
                throw new WclException($"{item.TypeName} IsEnabled must be a Boolean.", enabled.Source);
            nativeItem.IsEnabled = isEnabled;
        }
        KeyGesture? firstAcceleratorGesture = null;
        foreach (var declaration in acceleratorDeclarations)
        {
            if (declaration.Items.Count == 0)
                throw new WclException("KeyboardAccelerators must contain at least one KeyboardAccelerator.", declaration.Source);
            foreach (var accelerator in declaration.Items)
            {
                if (accelerator.TypeName != "KeyboardAccelerator" || accelerator.NamespaceUri != "http://schemas.microsoft.com/winfx/2006/xaml/presentation")
                    throw new WclException("KeyboardAccelerators may contain only KeyboardAccelerator elements.", accelerator.Source);
                if (accelerator.Children.Count != 0 || accelerator.PropertyElements.Count != 0 || accelerator.Events.Count != 0)
                    throw new WclException("KeyboardAccelerator must be an empty element without events or property elements.", accelerator.Source);
                if (accelerator.Properties.Any(property => property.Name is not ("Key" or "Modifiers")))
                    throw new WclException("KeyboardAccelerator supports only Key and Modifiers attributes.", accelerator.Source);
                var key = accelerator.FindProperty("Key")
                    ?? throw new WclException("KeyboardAccelerator requires a Key attribute.", accelerator.Source);
                if (key.BindingReference is not null || key.StaticResourceReference is not null || key.DynamicResourceReference is not null)
                    throw new WclException("KeyboardAccelerator Key must be a literal value.", key.Source);
                var modifierText = accelerator.FindProperty("Modifiers");
                if (modifierText is not null && (modifierText.BindingReference is not null || modifierText.StaticResourceReference is not null || modifierText.DynamicResourceReference is not null))
                    throw new WclException("KeyboardAccelerator Modifiers must be a literal value.", modifierText.Source);
                var gestureText = BuildKeyboardGestureText(key.Value, modifierText?.Value, accelerator.Source);
                try
                {
                    var gesture = KeyGesture.Parse(gestureText);
                    firstAcceleratorGesture ??= gesture;
                    pendingKeyboardAccelerators.Add((gesture, nativeItem, accelerator.Source));
                }
                catch (FormatException exception)
                {
                    throw new WclException($"KeyboardAccelerator is invalid: {exception.Message}", accelerator.Source);
                }
            }
        }
        if (firstAcceleratorGesture is not null && item.FindProperty("KeyboardAcceleratorTextOverride") is null)
            nativeItem.InputGesture = firstAcceleratorGesture;
        if (item.FindProperty("KeyboardAcceleratorTextOverride") is { } acceleratorText)
        {
            if (acceleratorText.BindingReference is not null || acceleratorText.StaticResourceReference is not null || acceleratorText.DynamicResourceReference is not null)
                throw new WclException($"{item.TypeName} KeyboardAcceleratorTextOverride must be a literal string in this WCL subset.", acceleratorText.Source);
            try
            {
                nativeItem.InputGesture = KeyGesture.Parse(acceleratorText.Value);
            }
            catch (FormatException exception)
            {
                throw new WclException($"{item.TypeName} KeyboardAcceleratorTextOverride is not a valid key gesture: {exception.Message}", acceleratorText.Source);
            }
        }
        if ((isToggleItem || isRadioItem) && item.FindProperty("IsChecked") is { } checkedProperty)
        {
            if (!bool.TryParse(checkedProperty.Value, out var isChecked))
                throw new WclException($"{item.TypeName} IsChecked must be a Boolean.", checkedProperty.Source);
            nativeItem.IsChecked = isChecked;
        }
        if (isToggleItem)
        {
            // These MenuItems live in a Flyout/StackPanel, not in Avalonia's Menu
            // interaction host, so WCL owns the check-state transition on Click.
            EventHandler<RoutedEventArgs> toggleHandler = (_, _) => nativeItem.IsChecked = !nativeItem.IsChecked;
            nativeItem.Click += toggleHandler;
            WclAvaloniaRuntimeLifetime.Track(lifetimeOwner, () => nativeItem.Click -= toggleHandler);
        }
        if (isRadioItem && item.FindProperty("GroupName") is { } groupName)
        {
            if (groupName.BindingReference is not null || groupName.StaticResourceReference is not null || groupName.DynamicResourceReference is not null)
                throw new WclException("RadioMenuFlyoutItem GroupName must be a literal string in this WCL subset.", groupName.Source);
            nativeItem.GroupName = groupName.Value;
        }
        foreach (var xamlEvent in item.Events)
        {
            if (!allowDocumentEvents) continue;
            if (xamlEvent.Name != "Click")
                throw new WclException($"Event '{xamlEvent.Name}' is not supported on {item.TypeName}.", xamlEvent.Source);
            if (eventHandlerResolver is null)
                throw new WclException($"Click handler '{xamlEvent.HandlerName}' requires an event resolver.", xamlEvent.Source);
            var handler = eventHandlerResolver.ResolveClick(xamlEvent.HandlerName, item);
            EventHandler<RoutedEventArgs> clickHandler = (_, args) => handler(nativeItem, args);
            nativeItem.Click += clickHandler;
            WclAvaloniaRuntimeLifetime.Track(lifetimeOwner, () => nativeItem.Click -= clickHandler);
        }

        if (isSubItem)
        {
            foreach (var child in item.Children)
                nativeItem.Items.Add(BuildRuntimeFlyoutItem(child, depth + 1, lifetimeOwner));
            ConfigureRadioMenuGroups(nativeItem.Items.OfType<MenuItem>(), lifetimeOwner);
        }
        return nativeItem;
    }


    private static string BuildKeyboardGestureText(string key, string? modifiers, WclSourceLocation source)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new WclException("KeyboardAccelerator Key must be non-empty.", source);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(modifiers))
        {
            foreach (var modifier in modifiers.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var normalized = modifier switch
                {
                    "Control" => "Ctrl",
                    "Menu" => "Alt",
                    "Windows" => "Meta",
                    "Shift" => "Shift",
                    _ => throw new WclException($"KeyboardAccelerator modifier '{modifier}' is not supported.", source)
                };
                if (parts.Contains(normalized, StringComparer.Ordinal))
                    throw new WclException($"KeyboardAccelerator modifier '{modifier}' is duplicated.", source);
                parts.Add(normalized);
            }
        }
        parts.Add(key.Trim());
        return string.Join("+", parts);
    }

    private void RegisterKeyboardAccelerators(Window window)
    {
        var duplicate = pendingKeyboardAccelerators
            .GroupBy(entry => (entry.Gesture.Key, entry.Gesture.KeyModifiers))
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            var second = duplicate.Skip(1).First();
            throw new WclException($"Keyboard accelerator '{second.Gesture}' is assigned to more than one menu item in this Window.", second.Source);
        }

        if (pendingKeyboardAccelerators.Count == 0)
            return;

        var accelerators = pendingKeyboardAccelerators.ToArray();
        EventHandler<KeyEventArgs> keyDown = (_, args) =>
        {
            var match = accelerators.FirstOrDefault(entry =>
                entry.Gesture.Key == args.Key && entry.Gesture.KeyModifiers == args.KeyModifiers);
            if (match.Item is null || !match.Item.IsEffectivelyEnabled)
                return;
            args.Handled = true;
            match.Item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        };
        EventHandler closed = null!;
        closed = (_, _) =>
        {
            window.KeyDown -= keyDown;
            window.Closed -= closed;
        };
        window.KeyDown += keyDown;
        window.Closed += closed;
    }

    private static void ConfigureFlyoutItemDismissal(
        IEnumerable<MenuItem> items,
        Flyout flyout,
        FrameworkElement lifetimeOwner)
    {
        foreach (var item in items)
        {
            // A submenu can also contain separators; don't mistake a submenu
            // with no immediate MenuItem children for a clickable leaf.
            if (item.Items.Count > 0)
            {
                ConfigureFlyoutItemDismissal(item.Items.OfType<MenuItem>(), flyout, lifetimeOwner);
                continue;
            }

            EventHandler<RoutedEventArgs> clickHandler = (_, _) =>
            {
                if (!item.StaysOpenOnClick)
                    flyout.Hide();
            };
            item.Click += clickHandler;
            WclAvaloniaRuntimeLifetime.Track(lifetimeOwner, () => item.Click -= clickHandler);
        }
    }

    private static void ConfigureFlyoutKeyboardNavigation(
        IEnumerable<MenuItem> items,
        Flyout flyout,
        FrameworkElement lifetimeOwner,
        MenuItem? parent)
    {
        var siblings = items.ToArray();
        foreach (var item in siblings)
        {
            var childItems = item.Items.OfType<MenuItem>().ToArray();
            if (childItems.Length > 0)
                ConfigureFlyoutKeyboardNavigation(childItems, flyout, lifetimeOwner, item);

            EventHandler<KeyEventArgs> keyDownHandler = (_, args) =>
            {
                if (!item.IsFocused)
                    return;

                var selectableItems = siblings
                    .Where(candidate => candidate.Focusable && candidate.IsEffectivelyEnabled)
                    .ToArray();

                switch (args.Key)
                {
                    case Key.Down:
                        if (FocusFlyoutSibling(selectableItems, item, 1))
                            args.Handled = true;
                        break;

                    case Key.Up:
                        if (FocusFlyoutSibling(selectableItems, item, -1))
                            args.Handled = true;
                        break;

                    case Key.Home:
                        if (selectableItems.Length > 0 &&
                            FocusFlyoutItemDirectionally(selectableItems[0]))
                            args.Handled = true;
                        break;

                    case Key.End:
                        if (selectableItems.Length > 0 &&
                            FocusFlyoutItemDirectionally(selectableItems[^1]))
                            args.Handled = true;
                        break;

                    case Key.Right:
                    {
                        var firstChild = childItems.FirstOrDefault(
                            candidate => candidate.Focusable && candidate.IsEffectivelyEnabled);
                        if (firstChild is not null)
                        {
                            item.Open();
                            FocusFlyoutItemDirectionally(firstChild);
                            args.Handled = true;
                        }
                        break;
                    }

                    case Key.Left:
                        if (parent is not null)
                        {
                            parent.Close();
                            FocusFlyoutItemDirectionally(parent);
                            args.Handled = true;
                        }
                        break;

                    case Key.Escape:
                        if (item.IsSubMenuOpen)
                        {
                            item.Close();
                            FocusFlyoutItemDirectionally(item);
                            args.Handled = true;
                        }
                        else if (parent is not null)
                        {
                            parent.Close();
                            FocusFlyoutItemDirectionally(parent);
                            args.Handled = true;
                        }
                        else
                        {
                            flyout.Hide();
                            args.Handled = true;
                        }
                        break;
                }
            };

            EventHandler<AvaloniaPropertyChangedEventArgs> submenuStateChangedHandler = (_, args) =>
            {
                if (args.Property != MenuItem.IsSubMenuOpenProperty || !item.IsSubMenuOpen)
                    return;

                ApplyFlyoutSubmenuPresenterClass(item);
                // MenuItem sets IsSubMenuOpen before its Popup has necessarily
                // attached/opened. Apply once more on the dispatcher after the
                // popup transition so the actual child Border is always tagged.
                Dispatcher.UIThread.Post(() => ApplyFlyoutSubmenuPresenterClass(item));
            };
            item.PropertyChanged += submenuStateChangedHandler;
            WclAvaloniaRuntimeLifetime.Track(
                lifetimeOwner,
                () => item.PropertyChanged -= submenuStateChangedHandler);

            EventHandler<FocusChangedEventArgs> lostFocusHandler = (_, args) =>
            {
                if (ReferenceEquals(args.OldFocusedElement, item))
                    item.Classes.Remove("wcl-keyboard-focus");
            };
            item.LostFocus += lostFocusHandler;
            WclAvaloniaRuntimeLifetime.Track(lifetimeOwner, () =>
            {
                item.LostFocus -= lostFocusHandler;
                item.Classes.Remove("wcl-keyboard-focus");
            });

            // Avalonia's MenuItem handles selection keys through its IMenuElement
            // parent contract. WCL Flyout uses a StackPanel, so provide the same
            // sibling and submenu navigation without changing the popup host.
            item.AddHandler(
                InputElement.KeyDownEvent,
                keyDownHandler,
                RoutingStrategies.Tunnel,
                handledEventsToo: true);
            WclAvaloniaRuntimeLifetime.Track(
                lifetimeOwner,
                () => item.RemoveHandler(InputElement.KeyDownEvent, keyDownHandler));
        }
    }

    private static bool FocusFlyoutSibling(MenuItem[] selectableItems, MenuItem current, int direction)
    {
        if (selectableItems.Length == 0)
            return false;

        var currentIndex = Array.IndexOf(selectableItems, current);
        if (currentIndex < 0)
            return false;

        var nextIndex = (currentIndex + direction + selectableItems.Length) % selectableItems.Length;
        return FocusFlyoutItemDirectionally(selectableItems[nextIndex]);
    }

    private static bool FocusFlyoutItemDirectionally(MenuItem item)
    {
        if (!item.Focus(NavigationMethod.Directional))
            return false;

        // Avalonia's :focus-visible tracks Tab navigation here, but a direct
        // Directional focus request does not set that pseudo-class. Keep the
        // same WCL keyboard ring for arrow-key navigation with an owned class.
        item.Classes.Add("wcl-keyboard-focus");
        return true;
    }

    private static void ApplyFlyoutSubmenuPresenterClass(MenuItem item)
    {
        foreach (var popup in item.GetVisualDescendants().OfType<Popup>())
        {
            if (popup.IsOpen && popup.Child is Border submenuSurface)
                submenuSurface.Classes.Add("wcl-menu-submenu-presenter");
        }
    }

    private static void ConfigureRadioMenuGroups(IEnumerable<MenuItem> items, FrameworkElement lifetimeOwner)
    {
        var radioItems = items.OfType<Wcl.Controls.WclRadioMenuFlyoutItem>().ToArray();
        foreach (var radioItem in radioItems)
        {
            EventHandler<RoutedEventArgs> clickHandler = (_, _) =>
            {
                foreach (var sibling in radioItems)
                {
                    if (!ReferenceEquals(sibling, radioItem) &&
                        string.Equals(sibling.GroupName, radioItem.GroupName, StringComparison.Ordinal))
                        sibling.IsChecked = false;
                }
                radioItem.IsChecked = true;
            };
            radioItem.Click += clickHandler;
            WclAvaloniaRuntimeLifetime.Track(lifetimeOwner, () => radioItem.Click -= clickHandler);
        }
    }

    private static IReadOnlyList<WclListViewItemData> ParseRuntimeListViewItems(WclElement listView)
    {
        var items = new List<WclListViewItemData>(listView.Children.Count);
        foreach (var child in listView.Children)
        {
            var descriptor = WclCompatibilityRegistry.Resolve(child);
            if (descriptor.Kind != WclControlKind.ListViewItem)
                throw new WclException("ListView can contain only ListViewItem elements in this WCL subset.", child.Source);
            if (child.Children.Count != 0 || child.PropertyElements.Count != 0 || child.Events.Count != 0)
                throw new WclException("ListViewItem must be a leaf without property elements or events.", child.Source);
            var content = child.FindProperty("Content")
                ?? throw new WclException("ListViewItem requires a Content attribute in this WCL subset.", child.Source);
            if (content.BindingReference is not null || content.StaticResourceReference is not null || content.DynamicResourceReference is not null)
                throw new WclException("ListViewItem Content must be a literal string in this WCL subset.", content.Source);
            var isEnabled = true;
            if (child.FindProperty("IsEnabled") is { } enabledProperty && !bool.TryParse(enabledProperty.Value, out isEnabled))
                throw new WclException("ListViewItem IsEnabled must be a Boolean.", enabledProperty.Source);
            items.Add(new WclListViewItemData(content.Value, isEnabled));
        }
        return items.AsReadOnly();
    }

    private static IReadOnlyList<WclItemsControlItem> ParseRuntimeItemsControlItems(WclElement itemsControl)
    {
        var items = new List<WclItemsControlItem>(itemsControl.Children.Count);
        foreach (var child in itemsControl.Children)
        {
            var descriptor = WclCompatibilityRegistry.Resolve(child);
            if (descriptor.Kind != WclControlKind.TextBlock)
                throw new WclException("ItemsControl can contain only TextBlock items in this WCL subset.", child.Source);
            if (child.Children.Count != 0 || child.PropertyElements.Count != 0 || child.Events.Count != 0)
                throw new WclException("ItemsControl TextBlock items must be leaves without property elements or events.", child.Source);
            var unsupported = child.Properties.FirstOrDefault(property => property.Name != "Text");
            if (unsupported is not null)
                throw new WclException($"ItemsControl TextBlock item property '{unsupported.Name}' is not supported in this WCL subset.", unsupported.Source);
            var text = child.FindProperty("Text")
                ?? throw new WclException("ItemsControl TextBlock items require a literal Text attribute.", child.Source);
            if (text.BindingReference is not null || text.StaticResourceReference is not null || text.DynamicResourceReference is not null)
                throw new WclException("ItemsControl TextBlock item text must be a literal string in this WCL subset.", text.Source);
            items.Add(new WclItemsControlItem(text.Value));
        }
        return items.AsReadOnly();
    }

    private static IReadOnlyList<WclComboBoxItemData> ParseRuntimeComboBoxItems(WclElement comboBox)
    {
        if (comboBox.FindProperty("Content") is not null)
            throw new WclException("ComboBox does not accept a Content attribute; declare ComboBoxItem children.", comboBox.FindProperty("Content")!.Source);

        var items = new List<WclComboBoxItemData>(comboBox.Children.Count);
        foreach (var child in comboBox.Children)
        {
            var descriptor = WclCompatibilityRegistry.Resolve(child);
            if (descriptor.Kind != WclControlKind.ComboBoxItem)
                throw new WclException("ComboBox can contain only ComboBoxItem elements in this WCL subset.", child.Source);
            if (child.Children.Count != 0 || child.PropertyElements.Count != 0 || child.Events.Count != 0)
                throw new WclException("ComboBoxItem must be a leaf with no property elements or events.", child.Source);
            var content = child.FindProperty("Content")
                ?? throw new WclException("ComboBoxItem requires a Content attribute in this WCL subset.", child.Source);
            if (content.BindingReference is not null || content.StaticResourceReference is not null || content.DynamicResourceReference is not null)
                throw new WclException("ComboBoxItem Content must be a literal string in this WCL subset.", content.Source);
            var enabled = true;
            if (child.FindProperty("IsEnabled") is { } isEnabled && !bool.TryParse(isEnabled.Value, out enabled))
                throw new WclException("ComboBoxItem IsEnabled must be a Boolean.", isEnabled.Source);
            items.Add(new WclComboBoxItemData(content.Value, enabled));
        }
        return items.AsReadOnly();
    }

    private WclRenderPresenter BuildRuntimePresenter(WclElement element, WclControlKind kind)
    {
        WclPanel runtimeRoot = kind switch
        {
            WclControlKind.Grid => new WclGrid(),
            WclControlKind.StackPanel => new WclStackPanel(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        if (runtimeRoot is WclGrid grid)
            ApplyRuntimeGridDefinitions(grid, element);

        var nativeControls = new List<Control>();
        foreach (var childElement in element.Children)
        {
            if (kind != WclControlKind.Grid)
                RejectGridAttachedPropertiesOutsideGrid(childElement, element.TypeName);

            var builtChild = BuildRuntimeControl(childElement);
            var nativeControl = GetNativeControl(builtChild);
            FrameworkElement runtimeChild = builtChild switch
            {
                WclRenderPresenter nestedPresenter => nestedPresenter.RuntimeRoot,
                IWclAvaloniaRuntimeControl runtimeControl => (FrameworkElement)runtimeControl,
                _ => new WclAvaloniaElementProxy(nativeControl)
            };
            WclAvaloniaControlSync.RegisterNativeControl(runtimeChild, nativeControl);
            nativeControls.Add(nativeControl);

            if (runtimeRoot is WclGrid)
            {
                runtimeChild.SetValue(WclGridProperties.RowProperty, ReadGridIndex(childElement, "Grid.Row", 0));
                runtimeChild.SetValue(WclGridProperties.ColumnProperty, ReadGridIndex(childElement, "Grid.Column", 0));
                runtimeChild.SetValue(WclGridProperties.RowSpanProperty, ReadGridIndex(childElement, "Grid.RowSpan", 1));
                runtimeChild.SetValue(WclGridProperties.ColumnSpanProperty, ReadGridIndex(childElement, "Grid.ColumnSpan", 1));
            }
            runtimeRoot.AddChild(runtimeChild);
        }

        var presenter = new WclRenderPresenter(runtimeRoot, nativeControls);
        WclAvaloniaControlSync.RegisterNativeControl(runtimeRoot, presenter);
        return presenter;
    }

    private static FrameworkElement? GetRuntimeElement(object builtControl) => builtControl switch
    {
        WclRenderPresenter presenter => presenter.RuntimeRoot,
        FrameworkElement frameworkElement => frameworkElement,
        _ => null
    };

    private WclDataTemplate? CreateRuntimeDataTemplate(
        WclElement owner,
        FrameworkElement runtimeOwner,
        string propertyName = "ContentTemplate",
        bool trackItemInstances = false)
    {
        var declarations = owner.PropertyElements.Where(property => property.Name == propertyName).ToArray();
        var selectorPropertyName = propertyName == "ItemTemplate" ? "ItemTemplateSelector" : "ContentTemplateSelector";
        var selectorDeclarations = owner.PropertyElements
            .Where(property => property.Name == selectorPropertyName)
            .ToArray();

        if (declarations.Length > 0 && selectorDeclarations.Length > 0)
            throw new WclException($"'{propertyName}' and '{selectorPropertyName}' cannot both be declared.", owner.Source);
        if (declarations.Length == 0 && selectorDeclarations.Length == 0)
            return null;

        if (declarations.Length > 1 || selectorDeclarations.Length > 1)
            throw new WclException($"Only one '{propertyName}' or '{selectorPropertyName}' declaration is supported.", owner.Source);

        if (declarations.Length == 1)
        {
            var declaration = declarations[0]!;
            if (declaration.DataTemplate is null)
                throw new WclException($"{propertyName} requires exactly one supported DataTemplate.", declaration.Source);
            return CreateRuntimeDataTemplate(declaration.DataTemplate, runtimeOwner, trackItemInstances);
        }

        var selectorDeclaration = selectorDeclarations[0]!;
        var selector = selectorDeclaration.DataTemplateSelector
            ?? throw new WclException($"{selectorPropertyName} requires a supported DataTemplateSelector.", selectorDeclaration.Source);
        var templatesByType = new Dictionary<string, WclDataTemplate>(StringComparer.Ordinal);
        WclDataTemplate? fallbackTemplate = null;
        foreach (var definition in selector.Templates)
        {
            var template = CreateRuntimeDataTemplate(definition, runtimeOwner, trackItemInstances);
            if (definition.DataType is null)
                fallbackTemplate = template;
            else if (!templatesByType.TryAdd(definition.DataType, template))
                throw new WclException($"{selectorPropertyName} contains duplicate DataType '{definition.DataType}'.", definition.Source);
        }

        return new WclDataTemplate(content =>
        {
            // A selector may be installed before Content / ItemsSource produces a value.
            // A null item has no CLR type; represent it as empty content until a value arrives.
            if (content is null)
                return new WclTextBlock();

            var runtimeType = content.GetType();
            var selectedTemplate = SelectAssignableDataTemplate(
                runtimeType, templatesByType, selectorPropertyName, selector.Source);
            if (selectedTemplate is not null)
                return selectedTemplate.Build(content);
            if (fallbackTemplate is not null)
                return fallbackTemplate.Build(content);

            var unmatchedType = runtimeType.FullName ?? runtimeType.Name;
            throw new WclException(
                $"{selectorPropertyName} has no DataTemplate assignable to runtime type '{unmatchedType}' and no fallback template.",
                selector.Source);
        });
    }

    private static WclDataTemplate? SelectAssignableDataTemplate(
        Type runtimeType,
        IReadOnlyDictionary<string, WclDataTemplate> templatesByType,
        string selectorPropertyName,
        WclSourceLocation source)
    {
        // Match only against types already present in the runtime object's CLR
        // inheritance/interface graph. DataType strings are never resolved into
        // Types and no assemblies or application classes are loaded or activated.
        var assignableTypes = new List<Type>();
        for (var current = runtimeType; current is not null; current = current.BaseType)
            assignableTypes.Add(current);
        assignableTypes.AddRange(runtimeType.GetInterfaces());

        var matches = assignableTypes
            .Select(type => (Type: type, Name: type.FullName))
            .Where(candidate => candidate.Name is not null && templatesByType.ContainsKey(candidate.Name))
            .GroupBy(candidate => candidate.Name!, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray();

        if (matches.Length == 0)
            return null;

        // Keep only maximal types under CLR assignability. A derived class/interface
        // therefore shadows its assignable base; incomparable matches are ambiguous.
        var mostSpecific = matches
            .Where(candidate => !matches.Any(other =>
                candidate.Type != other.Type && candidate.Type.IsAssignableFrom(other.Type)))
            .ToArray();

        if (mostSpecific.Length == 1)
            return templatesByType[mostSpecific[0].Name!];

        var ambiguousTypes = string.Join(", ", mostSpecific
            .Select(candidate => candidate.Name!)
            .OrderBy(name => name, StringComparer.Ordinal));
        var runtimeTypeName = runtimeType.FullName ?? runtimeType.Name;
        throw new WclException(
            $"{selectorPropertyName} has ambiguous DataTemplate matches for runtime type '{runtimeTypeName}': {ambiguousTypes}.",
            source);
    }

    private WclDataTemplate CreateRuntimeDataTemplate(
        WclDataTemplateDefinition definition,
        FrameworkElement runtimeOwner,
        bool trackItemInstances)
    {
        var visualRoots = definition.VisualRoots;
        var visualRoot = visualRoots.Count == 1 ? visualRoots[0] : new WclElement(
            "StackPanel", visualRoots[0].NamespaceUri, null, Array.Empty<WclProperty>(),
            Array.Empty<WclEvent>(), visualRoots, definition.Source);
        var inheritedScopes = resourceScopes.ToArray();
        var templateResourceOwner = new WclElement(
            "DataTemplate", visualRoot.NamespaceUri, null, Array.Empty<WclProperty>(),
            Array.Empty<WclEvent>(), Array.Empty<WclElement>(), definition.Source)
        {
            PropertyElements = definition.Resources.Count == 0
                ? Array.Empty<WclPropertyElement>()
                : new[]
                {
                    new WclPropertyElement(
                        "DataTemplate", "Resources", definition.Resources, definition.Source)
                }
        };
        var templateResources = CreateResourceScope(templateResourceOwner).Dictionary;
        return new WclDataTemplate(content =>
        {
            var bindingStart = pendingDynamicResourceBindings.Count;
            var oneTimeBindingStart = pendingOneTimeBindings.Count;
            var pushedScopes = 0;
            try
            {
                for (var index = inheritedScopes.Length - 1; index >= 0; index--)
                {
                    resourceScopes.Push(inheritedScopes[index]);
                    pushedScopes++;
                }
                resourceScopes.Push(templateResources);
                pushedScopes++;
                bindingNameScopes.Push(new WclNameScope());
                object built;
                try { built = BuildRuntimeControl(visualRoot); }
                finally { bindingNameScopes.Pop(); }
                var runtimeRoot = GetRuntimeElement(built)
                    ?? throw new WclException("The DataTemplate visual root did not produce a WCL FrameworkElement.", visualRoot.Source);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeRoot, GetNativeControl(built));
                if (templateResources.Count > 0)
                    runtimeRoot.Resources.AddMergedDictionary(templateResources);
                runtimeRoot.DataContext = content;
                if (trackItemInstances)
                    WclAvaloniaRuntimeLifetime.RegisterTemplateInstance(runtimeOwner, runtimeRoot);
                else
                    WclAvaloniaRuntimeLifetime.Track(runtimeOwner,
                        () => WclAvaloniaControlSync.DisposeRuntimeTree(runtimeRoot));
                if (WclAvaloniaRuntimeLifetime.IsDisposed(runtimeOwner))
                    return runtimeRoot;
                DeferDynamicResourceBindingsUntilParented(runtimeRoot, bindingStart);
                DeferOneTimeBindingsUntilParented(runtimeRoot, oneTimeBindingStart);
                return runtimeRoot;
            }
            finally
            {
                while (pushedScopes > 0) { resourceScopes.Pop(); pushedScopes--; }
            }
        });
    }

    private static IReadOnlyList<WclElement> FindTemplateElements(WclElement root, string typeName)
    {
        var pending = new Stack<WclElement>();
        var matches = new List<WclElement>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (string.Equals(current.TypeName, typeName, StringComparison.Ordinal))
                matches.Add(current);
            for (var index = current.Children.Count - 1; index >= 0; index--)
                pending.Push(current.Children[index]);
        }
        return matches;
    }

    private WclControlTemplate? CreateRuntimeControlTemplate(WclElement owner)
    {
        var declarations = owner.PropertyElements.Where(property => property.Name == "Template").ToArray();
        if (declarations.Length == 0) return null;
        if (declarations.Length != 1)
            throw new WclException("Template requires exactly one supported ControlTemplate.", owner.Source);
        var declaration = declarations[0]!;
        if (declaration.ControlTemplate is null)
            throw new WclException("Template requires exactly one supported ControlTemplate.", declaration.Source);

        var visualRoot = declaration.ControlTemplate.VisualRoot;
        ValidateTemplateNames(visualRoot);
        if (owner.TypeName is "ItemsControl" or "ListView")
        {
            var itemsPresenterElements = FindTemplateElements(visualRoot, "ItemsPresenter");
            if (itemsPresenterElements.Count != 1)
                throw new WclException(
                    $"{owner.TypeName}.ControlTemplate must contain exactly one ItemsPresenter; found {itemsPresenterElements.Count}.",
                    visualRoot.Source);
            if (!string.Equals(itemsPresenterElements[0].Name, "PART_ItemsPresenter", StringComparison.Ordinal))
                throw new WclException(
                    $"{owner.TypeName}.ControlTemplate ItemsPresenter must be named 'PART_ItemsPresenter' so Avalonia can attach the native ItemsPanel.",
                    itemsPresenterElements[0].Source);

            var hasGridView = owner.TypeName == "ListView" &&
                owner.PropertyElements.Any(property => property.Name == "View" && property.GridView is not null);
            if (hasGridView)
            {
                var scrollViewers = FindTemplateElements(visualRoot, "ScrollViewer");
                if (scrollViewers.Count != 1 || !string.Equals(scrollViewers[0].Name, "PART_ScrollViewer", StringComparison.Ordinal))
                    throw new WclException(
                        "ListView.ControlTemplate with GridView must contain exactly one ScrollViewer named 'PART_ScrollViewer' so the sticky column header can track horizontal scrolling.",
                        scrollViewers.FirstOrDefault()?.Source ?? visualRoot.Source);
            }
        }
        var inheritedScopes = resourceScopes.ToArray();
        return new WclControlTemplate(templatedParent =>
        {
            var bindingStart = pendingDynamicResourceBindings.Count;
            var oneTimeBindingStart = pendingOneTimeBindings.Count;
            var pushedScopes = 0;
            templateParents.Push(templatedParent);
            try
            {
                for (var index = inheritedScopes.Length - 1; index >= 0; index--)
                {
                    resourceScopes.Push(inheritedScopes[index]);
                    pushedScopes++;
                }
                bindingNameScopes.Push(new WclNameScope());
                object built;
                try { built = BuildRuntimeControl(visualRoot); }
                finally { bindingNameScopes.Pop(); }
                var runtimeRoot = GetRuntimeElement(built)
                    ?? throw new WclException("The ControlTemplate visual root did not produce a WCL FrameworkElement.", visualRoot.Source);
                WclAvaloniaControlSync.RegisterNativeControl(runtimeRoot, GetNativeControl(built));
                WclAvaloniaRuntimeLifetime.Track(templatedParent,
                    () => WclAvaloniaControlSync.DisposeRuntimeTree(runtimeRoot));
                if (WclAvaloniaRuntimeLifetime.IsDisposed(templatedParent))
                    return runtimeRoot;
                DeferDynamicResourceBindingsUntilParented(runtimeRoot, bindingStart);
                DeferOneTimeBindingsUntilParented(runtimeRoot, oneTimeBindingStart);
                return runtimeRoot;
            }
            finally
            {
                templateParents.Pop();
                while (pushedScopes > 0) { resourceScopes.Pop(); pushedScopes--; }
            }
        });
    }


    private void DeferOneTimeBindingsUntilParented(FrameworkElement runtimeRoot, int bindingStart)
    {
        var count = pendingOneTimeBindings.Count - bindingStart;
        if (count <= 0) return;
        var bindings = pendingOneTimeBindings.GetRange(bindingStart, count);
        pendingOneTimeBindings.RemoveRange(bindingStart, count);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (runtimeRoot.Parent is null) return;
            runtimeRoot.VisualTreeChanged -= handler;
            try
            {
                foreach (var bind in bindings) bind();
            }
            catch
            {
                runtimeRoot.DisposeBindings();
                throw;
            }
        };
        runtimeRoot.VisualTreeChanged += handler;
        WclAvaloniaRuntimeLifetime.Track(runtimeRoot, () => runtimeRoot.VisualTreeChanged -= handler);
        if (runtimeRoot.Parent is not null)
            handler(runtimeRoot, EventArgs.Empty);
    }

    private void DeferDynamicResourceBindingsUntilParented(FrameworkElement runtimeRoot, int bindingStart)
    {
        var count = pendingDynamicResourceBindings.Count - bindingStart;
        if (count <= 0) return;
        var bindings = pendingDynamicResourceBindings.GetRange(bindingStart, count);
        pendingDynamicResourceBindings.RemoveRange(bindingStart, count);
        EventHandler? handler = null;
        handler = (_, _) =>
        {
            if (runtimeRoot.Parent is null) return;
            runtimeRoot.VisualTreeChanged -= handler;
            try
            {
                foreach (var bind in bindings) bind();
            }
            catch
            {
                runtimeRoot.DisposeBindings();
                throw;
            }
        };
        runtimeRoot.VisualTreeChanged += handler;
        WclAvaloniaRuntimeLifetime.Track(runtimeRoot, () => runtimeRoot.VisualTreeChanged -= handler);
        // A template host may have parented the root before the subscription was attached.
        if (runtimeRoot.Parent is not null)
            handler(runtimeRoot, EventArgs.Empty);
    }

    private static void EnsureAdaptiveVisualStatesOnlyOnWindowRoot(WclElement pageRoot)
    {
        var visited = new HashSet<WclElement>(ReferenceEqualityComparer.Instance);
        Visit(pageRoot, isWindowContentRoot: true);

        void Visit(WclElement element, bool isWindowContentRoot)
        {
            if (!visited.Add(element))
                return;

            var windowScopedAdaptiveGroups = element.VisualStateGroups?.Groups
                .Where(group => group.States.Any(state =>
                    state.AdaptiveTrigger is { IsContainerScope: false }))
                .ToArray() ?? Array.Empty<WclVisualStateGroupDefinition>();
            if (!isWindowContentRoot && windowScopedAdaptiveGroups.Length > 0)
            {
                throw new WclException(
                    "Window-scoped AdaptiveTrigger is supported only on the Window content root; use MinWidth/MinHeight for a nested container scope.",
                    windowScopedAdaptiveGroups[0].Source);
            }

            foreach (var child in element.Children)
                Visit(child, isWindowContentRoot: false);

            foreach (var propertyElement in element.PropertyElements)
            {
                foreach (var item in propertyElement.Items)
                    Visit(item, isWindowContentRoot: false);

                if (propertyElement.ControlTemplate is { } controlTemplate)
                    Visit(controlTemplate.VisualRoot, isWindowContentRoot: false);

                if (propertyElement.DataTemplate is { } dataTemplate)
                {
                    foreach (var visualRoot in dataTemplate.VisualRoots)
                        Visit(visualRoot, isWindowContentRoot: false);
                    foreach (var resource in dataTemplate.Resources)
                        Visit(resource, isWindowContentRoot: false);
                }

                if (propertyElement.DataTemplateSelector is { } selector)
                {
                    foreach (var template in selector.Templates)
                    {
                        foreach (var visualRoot in template.VisualRoots)
                            Visit(visualRoot, isWindowContentRoot: false);
                        foreach (var resource in template.Resources)
                            Visit(resource, isWindowContentRoot: false);
                    }
                }
            }
        }
    }

    private void ApplyRuntimeVisualStateGroups(UIElement root, WclElement definition)
    {
        if (definition.VisualStateGroups is not { } groupsDefinition)
            return;

        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        var transitionsByTarget = new Dictionary<(Control Target, AvaloniaProperty Property), TransitionBase>();
        foreach (var groupDefinition in groupsDefinition.Groups)
        {
            var group = new WclVisualStateGroup(groupDefinition.Name)
            {
                GeneratedDuration = groupDefinition.GeneratedDuration
            };
            foreach (var stateDefinition in groupDefinition.States)
            {
                var adaptiveTrigger = stateDefinition.AdaptiveTrigger is { } trigger
                    ? new WclAdaptiveTrigger(
                        trigger.MinWindowWidth,
                        trigger.MinWindowHeight,
                        trigger.IsContainerScope ? WclAdaptiveTriggerScope.Container : WclAdaptiveTriggerScope.Window)
                    : null;
                var state = new WclVisualState(stateDefinition.Name, adaptiveTrigger);
                foreach (var setterDefinition in stateDefinition.Setters)
                    state.AddSetter(CreateRuntimeVisualStateSetter(setterDefinition));
                group.AddState(state);
            }
            groups.Add(group);
            if (group.GeneratedDuration is { } duration)
            {
                var transitionTargets = groupDefinition.States
                    .SelectMany(state => state.Setters)
                    .Select(setter => (setter.Target[..setter.Target.LastIndexOf('.')], setter.Target[(setter.Target.LastIndexOf('.') + 1)..]))
                    .Where(item => item.Item2 is "Opacity" or "Width" or "Height" or "Margin" or "Padding" or "RenderTransform" or "RenderTransformOrigin")
                    .Distinct();
                foreach (var (targetName, propertyName) in transitionTargets)
                {
                    var target = FindRuntimeNamedElement(root, targetName);
                    if (target is null || WclAvaloniaControlSync.GetNativeContent(target) is not Control nativeTarget)
                        throw new WclException($"Visual-transition target '{targetName}' was not found or has no Avalonia control.", groupDefinition.Source);
                    var transition = CreateAvaloniaTransition(nativeTarget, propertyName, duration);
                    if (transition is null)
                        continue;
                    var property = transition.Property ??
                        throw new WclException($"Visual-transition target '{targetName}' does not expose a transition property.", groupDefinition.Source);
                    var key = (nativeTarget, property);
                    if (!transitionsByTarget.TryGetValue(key, out var sharedTransition))
                    {
                        sharedTransition = transition;
                        transitionsByTarget.Add(key, sharedTransition);
                        nativeTarget.Transitions ??= new Transitions();
                        nativeTarget.Transitions.Add(sharedTransition);
                    }

                    // Avalonia permits one transition per property. Each WCL group
                    // selects its own duration immediately before applying its setters.
                    var groupTransition = sharedTransition;
                    EventHandler<WclVisualStateChangedEventArgs> stateChanging = (_, _) => groupTransition.Duration = duration;
                    group.CurrentStateChanging += stateChanging;
                    if (root is FrameworkElement lifetimeOwner)
                        WclAvaloniaRuntimeLifetime.Track(lifetimeOwner,
                            () => group.CurrentStateChanging -= stateChanging);
                }
            }
        }
    }

    private static bool HasWindowAdaptiveTriggers(WclElement definition) =>
        definition.VisualStateGroups?.Groups.Any(group => group.States.Any(state =>
            state.AdaptiveTrigger is { IsContainerScope: false })) == true;

    private static void AttachAdaptiveContainerTriggers(FrameworkElement runtimeRoot, WclElement definition)
    {
        if (definition.VisualStateGroups?.Groups.Any(group => group.States.Any(state =>
                state.AdaptiveTrigger is { IsContainerScope: true })) != true)
            return;

        EventHandler<WclArrangedSizeChangedEventArgs> sizeChanged = (_, args) =>
            WclVisualStateManager.UpdateContainerAdaptiveStates(
                runtimeRoot, args.NewSize.Width, args.NewSize.Height);
        runtimeRoot.LayoutSlotSizeChanged += sizeChanged;
        WclAvaloniaRuntimeLifetime.Track(runtimeRoot, () => runtimeRoot.LayoutSlotSizeChanged -= sizeChanged);

        // Measure the parent-assigned slot, not the root's final rendered size. State
        // setters on the root (Width, Height, Margin or alignment) must not feed their
        // own result back into the breakpoint they just selected.
        var initialSize = runtimeRoot.IsArrangeValid
            ? new WclSize(runtimeRoot.LayoutSlot.Width, runtimeRoot.LayoutSlot.Height)
            : WclSize.Zero;
        WclVisualStateManager.UpdateContainerAdaptiveStates(runtimeRoot, initialSize.Width, initialSize.Height);
    }

    private static void AttachAdaptiveWindowTriggers(Window window, FrameworkElement runtimeRoot)
    {
        EventHandler<SizeChangedEventArgs> sizeChanged = (_, _) =>
        {
            var clientSize = window.ClientSize;
            if (clientSize.Width <= 0 || clientSize.Height <= 0)
                return;
            WclVisualStateManager.UpdateAdaptiveStates(runtimeRoot, clientSize.Width, clientSize.Height);
        };

        window.SizeChanged += sizeChanged;
        WclAvaloniaRuntimeLifetime.Track(runtimeRoot, () => window.SizeChanged -= sizeChanged);

        // The window can have a non-zero client size before the first event when hosted
        // by another top-level. Normal newly-created windows are evaluated on first layout.
        var initialSize = window.ClientSize;
        if (initialSize.Width > 0 && initialSize.Height > 0)
            WclVisualStateManager.UpdateAdaptiveStates(runtimeRoot, initialSize.Width, initialSize.Height);
    }

    private static TransitionBase? CreateAvaloniaTransition(Control target, string propertyName, TimeSpan duration)
    {
        return propertyName switch
        {
            "Opacity" => new DoubleTransition { Property = global::Avalonia.Visual.OpacityProperty, Duration = duration },
            "Width" => new DoubleTransition { Property = Layoutable.WidthProperty, Duration = duration },
            "Height" => new DoubleTransition { Property = Layoutable.HeightProperty, Duration = duration },
            "Margin" => new ThicknessTransition { Property = Layoutable.MarginProperty, Duration = duration },
            "Padding" when target is Decorator => new ThicknessTransition { Property = Decorator.PaddingProperty, Duration = duration },
            "Padding" when target is TemplatedControl => new ThicknessTransition { Property = TemplatedControl.PaddingProperty, Duration = duration },
            "Padding" => null,
            "RenderTransform" => new TransformOperationsTransition
            {
                Property = global::Avalonia.Visual.RenderTransformProperty,
                Duration = duration
            },
            "RenderTransformOrigin" => new RelativePointTransition
            {
                Property = global::Avalonia.Visual.RenderTransformOriginProperty,
                Duration = duration
            },
            _ => null
        };
    }

    private static UIElement? FindRuntimeNamedElement(UIElement root, string name)
    {
        if (root is FrameworkElement element && string.Equals(element.Name, name, StringComparison.Ordinal))
            return root;
        foreach (var child in root.VisualChildren)
            if (FindRuntimeNamedElement(child, name) is { } found)
                return found;
        return null;
    }

    private WclVisualStateSetter CreateRuntimeVisualStateSetter(
        WclVisualStateSetterDefinition definition)
    {
        var parts = definition.Target.Split('.');
        var targetName = parts[0];
        var isAttachedGridProperty = parts.Length == 3 && parts[1] == "Grid";
        var propertyName = parts[^1];
        try
        {
            return propertyName switch
            {
                "Row" when isAttachedGridProperty => WclVisualStateManager.Setter<FrameworkElement, int>(
                    targetName, WclGridProperties.RowProperty, ParseSetterGridIndex(definition, allowZero: true)),
                "Column" when isAttachedGridProperty => WclVisualStateManager.Setter<FrameworkElement, int>(
                    targetName, WclGridProperties.ColumnProperty, ParseSetterGridIndex(definition, allowZero: true)),
                "RowSpan" when isAttachedGridProperty => WclVisualStateManager.Setter<FrameworkElement, int>(
                    targetName, WclGridProperties.RowSpanProperty, ParseSetterGridIndex(definition, allowZero: false)),
                "ColumnSpan" when isAttachedGridProperty => WclVisualStateManager.Setter<FrameworkElement, int>(
                    targetName, WclGridProperties.ColumnSpanProperty, ParseSetterGridIndex(definition, allowZero: false)),
                "RowDefinitions" when !isAttachedGridProperty => WclVisualStateManager.Setter<WclGrid, WclGridTrackLayout?>(
                    targetName, WclGrid.RowDefinitionsProperty, ParseSetterGridTrackLayout(definition)),
                "ColumnDefinitions" when !isAttachedGridProperty => WclVisualStateManager.Setter<WclGrid, WclGridTrackLayout?>(
                    targetName, WclGrid.ColumnDefinitionsProperty, ParseSetterGridTrackLayout(definition)),
                "Width" => WclVisualStateManager.Setter<FrameworkElement, double>(
                    targetName, FrameworkElement.WidthProperty, ParseSetterSize(definition)),
                "Height" => WclVisualStateManager.Setter<FrameworkElement, double>(
                    targetName, FrameworkElement.HeightProperty, ParseSetterSize(definition)),
                "Margin" => WclVisualStateManager.Setter<FrameworkElement, WclThickness>(
                    targetName, FrameworkElement.MarginProperty, ParseSetterThickness(definition)),
                "HorizontalAlignment" => WclVisualStateManager.Setter<FrameworkElement, WclHorizontalAlignment>(
                    targetName, FrameworkElement.HorizontalAlignmentProperty,
                    Enum.Parse<WclHorizontalAlignment>(definition.Value, true)),
                "VerticalAlignment" => WclVisualStateManager.Setter<FrameworkElement, WclVerticalAlignment>(
                    targetName, FrameworkElement.VerticalAlignmentProperty,
                    Enum.Parse<WclVerticalAlignment>(definition.Value, true)),
                "Visibility" => WclVisualStateManager.Setter<FrameworkElement, WclVisibility>(
                    targetName, FrameworkElement.VisibilityProperty,
                    Enum.Parse<WclVisibility>(definition.Value, true)),
                "IsEnabled" => WclVisualStateManager.Setter<FrameworkElement, bool>(
                    targetName, FrameworkElement.IsEnabledProperty, bool.Parse(definition.Value)),
                "Opacity" => WclVisualStateManager.Setter<FrameworkElement, double>(
                    targetName, FrameworkElement.OpacityProperty, ParseSetterDouble(definition)),
                "Text" => WclVisualStateManager.Setter<WclTextBlock, string>(
                    targetName, WclTextBlock.TextProperty, definition.Value),
                "Padding" => CreatePaddingSetter(targetName, definition),
                "RenderTransform" => CreateVisualStateTransformSetter(targetName, definition),
                "RenderTransformOrigin" => WclVisualStateManager.Setter<FrameworkElement, WclPoint>(
                    targetName, FrameworkElement.RenderTransformOriginProperty,
                    ParseRuntimePointValue(definition.Value, definition.Source)),
                _ => throw new WclException(
                    $"Visual-state Setter property '{propertyName}' is not supported in this WCL subset.",
                    definition.Source)
            };
        }
        catch (WclException)
        {
            throw;
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException(
                $"Invalid value '{definition.Value}' for visual-state Setter target '{definition.Target}'.",
                definition.Source,
                exception);
        }
    }

    private WclVisualStateSetter CreateVisualStateTransformSetter(string targetName, WclVisualStateSetterDefinition definition)
    {
        var resource = definition.StaticResourceReference
            ?? throw new WclException("Visual-state RenderTransform Setter must use a StaticResource transform.", definition.Source);
        var value = ResolveResourceValue(resource.Key, definition.Source);
        if (value is not WclTransform transform)
            throw new WclException($"StaticResource '{resource.Key}' is not a transform.", definition.Source);
        transform = ValidateTransformResourceValue(transform, "RenderTransform", definition.Source);
        return WclVisualStateManager.Setter<FrameworkElement, WclTransform?>(
            targetName, FrameworkElement.RenderTransformProperty, transform);
    }

    private static WclVisualStateSetter CreatePaddingSetter(string targetName, WclVisualStateSetterDefinition definition)
    {
        var value = ParseSetterThickness(definition);
        return WclVisualStateManager.Setter<FrameworkElement, WclThickness>(
            targetName, FrameworkElement.PaddingProperty, value);
    }

    private static int ParseSetterGridIndex(WclVisualStateSetterDefinition definition, bool allowZero)
    {
        if (!int.TryParse(definition.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ||
            value < (allowZero ? 0 : 1))
            throw new FormatException(allowZero
                ? "Grid row and column indices must be non-negative integers."
                : "Grid row and column spans must be positive integers.");
        return value;
    }

    private static WclGridTrackLayout ParseSetterGridTrackLayout(WclVisualStateSetterDefinition definition)
    {
        var value = definition.Value.Trim();
        if (string.Equals(value, "None", StringComparison.OrdinalIgnoreCase))
            return WclGridTrackLayout.Empty;
        if (value.Length == 0)
            throw new FormatException("Grid track layout must contain at least one track or the value 'None'.");

        var tracks = value.Split(',', StringSplitOptions.TrimEntries);
        if (tracks.Any(track => track.Length == 0))
            throw new FormatException("Grid track layout contains an empty track entry.");
        return new WclGridTrackLayout(tracks.Select(track =>
            new WclGridTrackDefinition(ParseWclGridLength(track, definition.Source))));
    }

    private static double ParseSetterDouble(WclVisualStateSetterDefinition definition)
    {
        if (!double.TryParse(definition.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new FormatException("Value must be a finite number.");
        return value;
    }

    private static double ParseSetterSize(WclVisualStateSetterDefinition definition)
    {
        if (string.Equals(definition.Value, "Auto", StringComparison.OrdinalIgnoreCase))
            return double.NaN;
        var value = ParseSetterDouble(definition);
        if (value < 0)
            throw new FormatException("Size cannot be negative.");
        return value;
    }

    private static WclThickness ParseSetterThickness(WclVisualStateSetterDefinition definition)
    {
        var value = ParseThickness(definition.Value, definition.Source);
        return new WclThickness(value.Left, value.Top, value.Right, value.Bottom);
    }

    private static void ValidateTemplateNames(WclElement root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var stateNames = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<WclElement>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!string.IsNullOrWhiteSpace(current.Name) && !names.Add(current.Name))
                throw new WclException(
                    $"The ControlTemplate contains duplicate name '{current.Name}'. Names must be unique within one template instance.",
                    current.Source);

            if (current.VisualStateGroups is { } groups)
            {
                foreach (var state in groups.Groups.SelectMany(group => group.States))
                {
                    if (!stateNames.Add(state.Name))
                        throw new WclException(
                            $"Visual state '{state.Name}' is duplicated in the ControlTemplate.",
                            state.Source);
                }
            }

            for (var index = current.Children.Count - 1; index >= 0; index--)
                pending.Push(current.Children[index]);
        }
    }

    private FrameworkElement BuildRuntimeChild(WclElement element, out Control nativeControl)
    {
        var builtChild = BuildRuntimeControl(element);
        nativeControl = GetNativeControl(builtChild);
        return builtChild switch
        {
            WclRenderPresenter nestedPresenter => nestedPresenter.RuntimeRoot,
            FrameworkElement frameworkElement => frameworkElement,
            _ => new WclAvaloniaElementProxy(nativeControl)
        };
    }

    private static Control GetNativeControl(object builtControl) => builtControl switch
    {
        IWclAvaloniaRuntimeControl runtimeControl => runtimeControl.NativeControl,
        Control control => control,
        _ => throw new InvalidOperationException($"Unsupported runtime control object '{builtControl.GetType().FullName}'.")
    };

    private bool TryApplyRuntimeTemplateBinding(FrameworkElement runtimeElement, WclElement element, WclProperty property)
    {
        if (property.TemplateBindingReference is not { } templateBinding)
            return false;

        if (templateParents.Count == 0)
            throw new WclException("TemplateBinding can be used only inside a ControlTemplate.", property.Source);

        var templatedParent = templateParents.Peek();
        if (property.Name != templateBinding.Path)
            throw new WclException(
                $"TemplateBinding path '{templateBinding.Path}' must match target property '{property.Name}' in this WCL subset.",
                property.Source);

        switch (property.Name)
        {
            case "Content" when runtimeElement is WclContentPresenter contentPresenter:
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => contentPresenter.Content = value);
                return true;
            case "IsChecked" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => checkBox.IsChecked = (bool?)value);
                return true;
            case "IsThreeState" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => checkBox.IsThreeState = (bool)value!);
                return true;
            case "Padding":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Padding = (WclThickness)value!);
                return true;
            case "RenderTransform":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.RenderTransform = (WclTransform?)value);
                return true;
            case "RenderTransformOrigin":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.RenderTransformOrigin = (WclPoint)value!);
                return true;
            case "Width":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Width = (double)value!);
                return true;
            case "Height":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Height = (double)value!);
                return true;
            case "Margin":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Margin = (WclThickness)value!);
                return true;
            case "HorizontalAlignment":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.HorizontalAlignment = (WclHorizontalAlignment)value!);
                return true;
            case "VerticalAlignment":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.VerticalAlignment = (WclVerticalAlignment)value!);
                return true;
            case "Visibility":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Visibility = (WclVisibility)value!);
                return true;
            case "IsEnabled":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.IsEnabled = (bool)value!);
                return true;
            case "IsHitTestVisible":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.IsHitTestVisible = (bool)value!);
                return true;
            case "ClipToBounds":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.ClipToBounds = (bool)value!);
                return true;
            case "Opacity":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Opacity = (double)value!);
                return true;
            case "Focusable":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.Focusable = (bool?)value);
                return true;
            case "TabIndex":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.TabIndex = (int?)value);
                return true;
            case "AutomationProperties.Name":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.AutomationName = (string?)value);
                return true;
            case "AutomationProperties.HelpText":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.AutomationHelpText = (string?)value);
                return true;
            case "AutomationProperties.AutomationId":
                _ = WclTemplateBindingExpression.Bind(templatedParent, runtimeElement, templateBinding.Path,
                    value => runtimeElement.AutomationId = (string?)value);
                return true;
            default:
                throw new WclException(
                    $"TemplateBinding '{templateBinding.Path}' is not supported for property '{property.Name}' on '{element.TypeName}'.",
                    property.Source);
        }
    }

    private static bool SupportsTwoWayBindingTarget(FrameworkElement target, string propertyName) =>
        (propertyName == "Text" && target is Wcl.Runtime.WclTextBox) ||
        (propertyName == "IsChecked" && target is Wcl.Runtime.WclCheckBox) ||
        (propertyName == "SelectedIndex" && target is Wcl.Runtime.WclComboBox) ||
        (propertyName == "SelectedIndex" && target is Wcl.Runtime.WclListView) ||
        (propertyName is "SelectedIndices" or "SelectedItems" && target is Wcl.Runtime.WclListView);

    private void BindRuntimeValue(
        FrameworkElement runtimeElement,
        WclProperty property,
        WclBindingReference binding,
        Action<object?> apply)
    {
        if (binding.Mode == WclBindingMode.TwoWay && !SupportsTwoWayBindingTarget(runtimeElement, property.Name))
            throw new WclException($"TwoWay binding is not supported for target property '{property.Name}' on '{runtimeElement.GetType().Name}'.", property.Source);

        if (binding.StringFormat is not null && binding.Mode == WclBindingMode.TwoWay)
            throw new WclException(
                "StringFormat cannot be used with TwoWay Binding because formatted text has no defined reverse conversion.",
                property.Source);

        if (binding.StringFormat is { } format)
        {
            var textualTarget = property.Name == "Text" && runtimeElement is WclTextBlock or Wcl.Runtime.WclTextBox;
            if (!textualTarget)
                throw new WclException($"StringFormat is supported only for textual binding targets; '{property.Name}' on '{runtimeElement.GetType().Name}' is not textual.", property.Source);
            var unformattedApply = apply;
            apply = value => unformattedApply(string.Format(CultureInfo.CurrentCulture, format, value));
        }

        WclNameScope? nameScope = null;
        if (binding.ElementName is { } elementName && !bindingNameScopes.TryPeek(out nameScope))
            throw new WclException("ElementName binding requires an active XAML namescope.", property.Source);

        void CreateBinding()
        {
            var twoWay = binding.Mode == WclBindingMode.TwoWay;
            var oneTime = binding.Mode == WclBindingMode.OneTime;
            Func<System.Reflection.PropertyInfo, bool>? propertyAccessPolicy = restrictBindingProperties
                ? property => Attribute.IsDefined(property, typeof(WclBindingAccessibleAttribute), inherit: true)
                : null;
            if (binding.ElementName is { } name)
            {
                _ = WclBindingExpression.BindElementName(runtimeElement, nameScope!, name, binding.Path, apply,
                    binding.FallbackValue, binding.HasFallbackValue, binding.TargetNullValue, binding.HasTargetNullValue,
                    twoWay, oneTime, twoWay ? property.Name : null, propertyAccessPolicy, runtimeDispatcher, diagnosticSink, property.Source.ToString());
            }
            else if (binding.AncestorType is { } ancestorType)
            {
                _ = WclBindingExpression.BindRelativeSource(runtimeElement, ancestorType, binding.AncestorLevel, binding.Path, apply,
                    binding.FallbackValue, binding.HasFallbackValue, binding.TargetNullValue, binding.HasTargetNullValue,
                    twoWay, oneTime, twoWay ? property.Name : null, propertyAccessPolicy, runtimeDispatcher, diagnosticSink, property.Source.ToString());
            }
            else
            {
                _ = WclBindingExpression.Bind(runtimeElement, binding.Path, apply,
                    binding.FallbackValue, binding.HasFallbackValue, binding.TargetNullValue, binding.HasTargetNullValue,
                    twoWay, oneTime, twoWay ? property.Name : null, propertyAccessPolicy, runtimeDispatcher, diagnosticSink, property.Source.ToString());
            }
        }

        if (binding.Mode == WclBindingMode.OneTime)
            pendingOneTimeBindings.Add(CreateBinding);
        else
            CreateBinding();
    }

    private void ApplyRuntimeFrameworkBinding(FrameworkElement runtimeElement, WclElement element, WclProperty property)
    {
        var binding = property.BindingReference ?? throw new InvalidOperationException("Binding reference is missing.");
        Action<object?> apply = property.Name switch
        {
            "Width" => x => runtimeElement.Width = BindingSize(x, property),
            "Height" => x => runtimeElement.Height = BindingSize(x, property),
            "Margin" => x => runtimeElement.Margin = BindingThickness(x, property),
            "Padding" => x => runtimeElement.Padding = BindingThickness(x, property),
            "RenderTransform" => x => runtimeElement.RenderTransform = BindingTransform(x, property),
            "RenderTransformOrigin" => x => runtimeElement.RenderTransformOrigin = BindingPoint(x, property),
            "HorizontalAlignment" => x => runtimeElement.HorizontalAlignment = BindingEnum<WclHorizontalAlignment>(x, property),
            "VerticalAlignment" => x => runtimeElement.VerticalAlignment = BindingEnum<WclVerticalAlignment>(x, property),
            "IsEnabled" => x => runtimeElement.IsEnabled = BindingBoolean(x, property),
            "IsHitTestVisible" => x => runtimeElement.IsHitTestVisible = BindingBoolean(x, property),
            "ClipToBounds" => x => runtimeElement.ClipToBounds = BindingBoolean(x, property),
            "Opacity" => x => runtimeElement.Opacity = BindingDouble(x, property),
            "Visibility" => x => runtimeElement.Visibility = BindingEnum<WclVisibility>(x, property),
            _ => throw new WclException($"Binding is not supported for property '{property.Name}' on '{element.TypeName}'.", property.Source)
        };
        BindRuntimeValue(runtimeElement, property, binding, apply);
    }

    private void ApplyRuntimeRenderTransform(FrameworkElement runtimeElement, WclElement element)
    {
        var declarations = element.PropertyElements.Where(property => property.Name == "RenderTransform").ToArray();
        if (declarations.Length > 1)
            throw new WclException("RenderTransform can be declared only once.", declarations[1].Source);
        if (declarations.Length == 0)
            return;

        var declaration = declarations[0];
        if (declaration.Items.Count != 1)
            throw new WclException("RenderTransform must contain exactly one transform element.", declaration.Source);

        // Validate the entire declaration before creating any source subscriptions.
        // A bad later component must not leave an earlier component's Binding alive.
        ValidateRuntimeTransformNode(declaration.Items[0], 0);

        // Transform records are immutable. Rebuild the affected leaf and each parent
        // TransformGroup when a component binding changes, then publish one new root.
        // The initialization guard prevents an immediate Binding refresh from being
        // overwritten by the initially parsed transform when this method returns.
        var initialized = false;
        WclTransform? latest = null;
        var parsed = BuildRuntimeTransformNode(declaration.Items[0], 0, runtimeElement, updated =>
        {
            latest = updated;
            if (initialized)
                runtimeElement.RenderTransform = updated;
        });
        runtimeElement.RenderTransform = latest ?? parsed;
        initialized = true;
    }

    private void ValidateRuntimeTransformNode(WclElement transform, int depth)
    {
        if (depth > WclTransformGroup.MaximumDepth)
            throw new WclException($"TransformGroup nesting exceeds the maximum depth of {WclTransformGroup.MaximumDepth}.", transform.Source);
        if (transform.Events.Count != 0 || transform.PropertyElements.Count != 0)
            throw new WclException("Transform declarations cannot contain events or property elements.", transform.Source);

        void ValidateComponent(string name, double fallback)
        {
            var property = transform.FindProperty(name);
            _ = ReadRuntimeTransformComponent(property, fallback);
            if (property?.BindingReference?.Mode == WclBindingMode.TwoWay)
                throw new WclException(
                    $"TwoWay Binding is not supported for transform component property '{property.Name}'; use OneWay or OneTime.",
                    property.Source);
        }

        switch (transform.TypeName)
        {
            case "TranslateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "X" or "Y"):
                ValidateComponent("X", 0);
                ValidateComponent("Y", 0);
                return;
            case "ScaleTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "ScaleX" or "ScaleY"):
                ValidateComponent("ScaleX", 1);
                ValidateComponent("ScaleY", 1);
                return;
            case "RotateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name == "Angle"):
                ValidateComponent("Angle", 0);
                return;
            case "TransformGroup" when transform.Properties.Count == 0:
                if (transform.Children.Count == 0)
                    throw new WclException("TransformGroup must contain at least one transform.", transform.Source);
                foreach (var child in transform.Children)
                    ValidateRuntimeTransformNode(child, depth + 1);
                return;
            case "TranslateTransform" or "ScaleTransform" or "RotateTransform" or "TransformGroup":
                throw new WclException($"Transform '{transform.TypeName}' contains unsupported properties or children.", transform.Source);
            default:
                throw new WclException($"RenderTransform type '{transform.TypeName}' is not supported. Supported types: TranslateTransform, ScaleTransform, RotateTransform, TransformGroup.", transform.Source);
        }
    }

    private WclTransform BuildRuntimeTransformNode(
        WclElement transform,
        int depth,
        FrameworkElement bindingOwner,
        Action<WclTransform> changed)
    {
        if (depth > WclTransformGroup.MaximumDepth)
            throw new WclException($"TransformGroup nesting exceeds the maximum depth of {WclTransformGroup.MaximumDepth}.", transform.Source);
        if (transform.Events.Count != 0 || transform.PropertyElements.Count != 0)
            throw new WclException("Transform declarations cannot contain events or property elements.", transform.Source);

        switch (transform.TypeName)
        {
            case "TranslateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "X" or "Y"):
            {
                var xProperty = transform.FindProperty("X");
                var yProperty = transform.FindProperty("Y");
                var x = ReadRuntimeTransformComponent(xProperty, 0);
                var y = ReadRuntimeTransformComponent(yProperty, 0);
                void Update() => changed(new WclTranslateTransform(x, y));
                BindRuntimeTransformComponent(bindingOwner, xProperty, value => { x = BindingTransformComponent(value, xProperty!); Update(); });
                BindRuntimeTransformComponent(bindingOwner, yProperty, value => { y = BindingTransformComponent(value, yProperty!); Update(); });
                QueueDynamicTransformComponent(bindingOwner, xProperty, value => { x = value; Update(); });
                QueueDynamicTransformComponent(bindingOwner, yProperty, value => { y = value; Update(); });
                return new WclTranslateTransform(x, y);
            }
            case "ScaleTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "ScaleX" or "ScaleY"):
            {
                var xProperty = transform.FindProperty("ScaleX");
                var yProperty = transform.FindProperty("ScaleY");
                var x = ReadRuntimeTransformComponent(xProperty, 1);
                var y = ReadRuntimeTransformComponent(yProperty, 1);
                void Update() => changed(new WclScaleTransform(x, y));
                BindRuntimeTransformComponent(bindingOwner, xProperty, value => { x = BindingTransformComponent(value, xProperty!); Update(); });
                BindRuntimeTransformComponent(bindingOwner, yProperty, value => { y = BindingTransformComponent(value, yProperty!); Update(); });
                QueueDynamicTransformComponent(bindingOwner, xProperty, value => { x = value; Update(); });
                QueueDynamicTransformComponent(bindingOwner, yProperty, value => { y = value; Update(); });
                return new WclScaleTransform(x, y);
            }
            case "RotateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name == "Angle"):
            {
                var angleProperty = transform.FindProperty("Angle");
                var angle = ReadRuntimeTransformComponent(angleProperty, 0);
                BindRuntimeTransformComponent(bindingOwner, angleProperty, value =>
                {
                    angle = BindingTransformComponent(value, angleProperty!);
                    changed(new WclRotateTransform(angle));
                });
                QueueDynamicTransformComponent(bindingOwner, angleProperty, value =>
                {
                    angle = value;
                    changed(new WclRotateTransform(angle));
                });
                return new WclRotateTransform(angle);
            }
            case "TransformGroup" when transform.Properties.Count == 0:
            {
                if (transform.Children.Count == 0)
                    throw new WclException("TransformGroup must contain at least one transform.", transform.Source);

                var children = new WclTransform[transform.Children.Count];
                var initialized = false;
                for (var index = 0; index < transform.Children.Count; index++)
                {
                    var childIndex = index;
                    var child = BuildRuntimeTransformNode(transform.Children[index], depth + 1, bindingOwner, updated =>
                    {
                        children[childIndex] = updated;
                        if (initialized)
                            changed(new WclTransformGroup(children));
                    });
                    children[index] = child;
                }

                initialized = true;
                return new WclTransformGroup(children);
            }
            case "TranslateTransform" or "ScaleTransform" or "RotateTransform" or "TransformGroup":
                throw new WclException($"Transform '{transform.TypeName}' contains unsupported properties or children.", transform.Source);
            default:
                throw new WclException($"RenderTransform type '{transform.TypeName}' is not supported. Supported types: TranslateTransform, ScaleTransform, RotateTransform, TransformGroup.", transform.Source);
        }
    }

    private double ReadRuntimeTransformComponent(WclProperty? property, double fallback)
    {
        if (property is null)
            return fallback;
        if (property.BindingReference is not null)
            return fallback;
        if (property.StaticResourceReference is { } staticResource)
            return ReadTransformResourceComponent(ResolveResourceValue(staticResource.Key, property.Source), property);
        if (property.DynamicResourceReference is not null)
            return fallback;
        if (property.TemplateBindingReference is not null)
            throw new WclException(
                $"Transform component property '{property.Name}' does not support TemplateBinding in this WCL subset.",
                property.Source);
        if (!double.TryParse(property.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new WclException($"Transform component property '{property.Name}' must be a finite number.", property.Source);
        return value;
    }

    private void QueueDynamicTransformComponent(
        FrameworkElement bindingOwner,
        WclProperty? property,
        Action<double> apply)
    {
        if (property?.DynamicResourceReference is not { } resource)
            return;

        pendingDynamicResourceBindings.Add(() => bindingOwner.BindDynamicResource<double>(
            resource.Key,
            value => apply(ReadTransformResourceComponent(value, property)),
            runtimeDispatcher,
            diagnosticSink,
            property.Source.ToString()));
    }

    private static double ReadTransformResourceComponent(object? value, WclProperty property)
    {
        if (value is double number && double.IsFinite(number))
            return number;
        if (value is float single && float.IsFinite(single))
            return single;
        if (value is int integer)
            return integer;
        throw new WclException(
            $"Transform component resource for property '{property.Name}' must contain a finite number.",
            property.Source);
    }

    private void BindRuntimeTransformComponent(
        FrameworkElement bindingOwner,
        WclProperty? property,
        Action<object?> apply)
    {
        if (property?.BindingReference is not { } binding)
            return;
        if (binding.Mode == WclBindingMode.TwoWay)
            throw new WclException(
                $"TwoWay Binding is not supported for transform component property '{property.Name}'; use OneWay or OneTime.",
                property.Source);
        BindRuntimeValue(bindingOwner, property, binding, apply);
    }

    private static double BindingTransformComponent(object? value, WclProperty property)
    {
        if (value is null)
            return 0;
        if (TryConvertBindingDouble(value, out var number) && double.IsFinite(number))
            return number;
        throw InvalidBindingValue(property, "a finite number");
    }

    private static WclTransform ParseRuntimeTransform(WclElement transform, int depth)
    {
        if (depth > WclTransformGroup.MaximumDepth)
            throw new WclException($"TransformGroup nesting exceeds the maximum depth of {WclTransformGroup.MaximumDepth}.", transform.Source);
        if (transform.Events.Count != 0 || transform.PropertyElements.Count != 0)
            throw new WclException("Transform declarations cannot contain events or property elements.", transform.Source);

        static double Read(WclElement item, string propertyName, double fallback)
        {
            var property = item.FindProperty(propertyName);
            if (property is null) return fallback;
            if (property.BindingReference is not null || property.StaticResourceReference is not null ||
                property.DynamicResourceReference is not null || property.TemplateBindingReference is not null)
                throw new WclException($"Transform component property '{propertyName}' must be a literal number in this WCL subset.", property.Source);
            if (!double.TryParse(property.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                throw new WclException($"Transform component property '{propertyName}' must be a finite number.", property.Source);
            return value;
        }

        switch (transform.TypeName)
        {
            case "TranslateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "X" or "Y"):
                return new WclTranslateTransform(Read(transform, "X", 0), Read(transform, "Y", 0));
            case "ScaleTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name is "ScaleX" or "ScaleY"):
                return new WclScaleTransform(Read(transform, "ScaleX", 1), Read(transform, "ScaleY", 1));
            case "RotateTransform" when transform.Children.Count == 0 && transform.Properties.All(property => property.Name == "Angle"):
                return new WclRotateTransform(Read(transform, "Angle", 0));
            case "TransformGroup" when transform.Properties.Count == 0:
                if (transform.Children.Count == 0)
                    throw new WclException("TransformGroup must contain at least one transform.", transform.Source);
                return new WclTransformGroup(transform.Children.Select(child => ParseRuntimeTransform(child, depth + 1)).ToArray());
            case "TranslateTransform" or "ScaleTransform" or "RotateTransform" or "TransformGroup":
                throw new WclException($"Transform '{transform.TypeName}' contains unsupported properties or children.", transform.Source);
            default:
                throw new WclException($"RenderTransform type '{transform.TypeName}' is not supported. Supported types: TranslateTransform, ScaleTransform, RotateTransform, TransformGroup.", transform.Source);
        }
    }

    private static WclPoint ParseRuntimePoint(WclElement point)
    {
        if (point.TypeName != "Point" || point.Children.Count != 0 || point.PropertyElements.Count != 0 || point.Events.Count != 0)
            throw new WclException("Point resources must be leaf Point elements.", point.Source);
        var unsupported = point.Properties.FirstOrDefault(property => property.Name is not ("X" or "Y"));
        if (unsupported is not null)
            throw new WclException($"Point resource property '{unsupported.Name}' is not supported.", unsupported.Source);
        var x = ParseTransformCoordinate(point.FindProperty("X"), 0);
        var y = ParseTransformCoordinate(point.FindProperty("Y"), 0);
        return new WclPoint(x, y);
    }

    private static double ParseTransformCoordinate(WclProperty? property, double fallback)
    {
        if (property is null) return fallback;
        if (property.BindingReference is not null || property.StaticResourceReference is not null ||
            property.DynamicResourceReference is not null || property.TemplateBindingReference is not null ||
            !double.TryParse(property.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new WclException("Transform coordinates must be finite literal numbers.", property.Source);
        return value;
    }

    private WclTransform? ParseRuntimeTransformProperty(WclProperty property)
    {
        if (property.StaticResourceReference is { } reference)
            return ResolveResourceValue(reference.Key, property.Source) is WclTransform transform
                ? ValidateTransformResourceValue(transform, property.Name, property.Source)
                : throw new WclException($"StaticResource '{reference.Key}' is not a transform.", property.Source);
        throw new WclException("RenderTransform must use a transform property element or a typed resource/binding reference.", property.Source);
    }

    private WclPoint ParseRuntimePointProperty(WclProperty property)
    {
        if (property.StaticResourceReference is { } reference)
            return ResolveResourceValue(reference.Key, property.Source) is WclPoint point
                ? ValidatePointResourceValue(point, property)
                : throw new WclException($"StaticResource '{reference.Key}' is not a Point.", property.Source);

        var parts = property.Value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !double.IsFinite(x) || !double.IsFinite(y))
            throw new WclException("RenderTransformOrigin must be two finite normalized numbers, for example '0.5,0.5'.", property.Source);
        return new WclPoint(x, y);
    }

    private bool TryApplyRuntimeAccessKeyProperty(FrameworkElement runtimeElement, WclProperty property)
    {
        void ApplyAccessKeyValue(string? value, string errorMessage)
        {
            try
            {
                WclAccessKeyManager.SetAccessKey(runtimeElement, value ?? string.Empty);
            }
            catch (ArgumentException exception)
            {
                throw new WclException(errorMessage, property.Source, exception);
            }
        }

        switch (property.Name)
        {
            case "AccessKeyManager.AccessKey":
                if (property.BindingReference is { } accessKeyBinding)
                {
                    BindRuntimeValue(runtimeElement, property, accessKeyBinding, value =>
                        ApplyAccessKeyValue(BindingString(value),
                            "AccessKeyManager.AccessKey binding must resolve to one Unicode text element or null/empty."));
                    return true;
                }
                if (property.StaticResourceReference is { } staticAccessKey)
                {
                    if (ResolveResourceValue(staticAccessKey.Key, property.Source) is not string accessKey)
                        throw new WclException(
                            $"StaticResource '{staticAccessKey.Key}' must resolve to a String for AccessKeyManager.AccessKey.",
                            property.Source);
                    ApplyAccessKeyValue(accessKey,
                        "AccessKeyManager.AccessKey StaticResource must contain exactly one Unicode text element or be empty.");
                    return true;
                }
                if (property.DynamicResourceReference is { } dynamicAccessKey)
                {
                    pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<string>(
                        dynamicAccessKey.Key,
                        value => ApplyAccessKeyValue(value,
                            "AccessKeyManager.AccessKey DynamicResource must contain exactly one Unicode text element or be empty."),
                        runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                    return true;
                }
                if (property.TemplateBindingReference is { } templateAccessKey)
                {
                    if (templateParents.Count == 0)
                        throw new WclException("TemplateBinding can be used only inside a ControlTemplate.", property.Source);
                    if (property.Name != templateAccessKey.Path)
                        throw new WclException(
                            $"TemplateBinding path '{templateAccessKey.Path}' must match target property '{property.Name}' in this WCL subset.",
                            property.Source);
                    _ = WclTemplateBindingExpression.Bind(
                        templateParents.Peek(), runtimeElement, templateAccessKey.Path,
                        value => ApplyAccessKeyValue((string?)value,
                            "AccessKeyManager.AccessKey TemplateBinding must contain exactly one Unicode text element or be empty."));
                    return true;
                }
                ApplyAccessKeyValue(property.Value,
                    "AccessKeyManager.AccessKey must contain exactly one Unicode text element or be empty.");
                return true;

            case "IsAccessKeyScope":
                if (property.BindingReference is { } scopeBinding)
                {
                    BindRuntimeValue(runtimeElement, property, scopeBinding,
                        value => WclAccessKeyManager.SetIsAccessKeyScope(runtimeElement, BindingBoolean(value, property)));
                    return true;
                }
                if (property.StaticResourceReference is not null || property.DynamicResourceReference is not null ||
                    property.TemplateBindingReference is not null || !bool.TryParse(property.Value.Trim(), out var isScope))
                    throw new WclException("IsAccessKeyScope supports a Boolean literal or OneWay/OneTime Binding in this WCL subset.", property.Source);
                WclAccessKeyManager.SetIsAccessKeyScope(runtimeElement, isScope);
                return true;

            case "AccessKeyScopeOwner":
                if (property.BindingReference is not { } ownerBinding ||
                    property.StaticResourceReference is not null || property.DynamicResourceReference is not null ||
                    property.TemplateBindingReference is not null)
                    throw new WclException("AccessKeyScopeOwner requires a OneWay/OneTime Binding that resolves to a FrameworkElement access-key scope.", property.Source);
                BindRuntimeValue(runtimeElement, property, ownerBinding, value =>
                {
                    if (value is not null && value is not FrameworkElement)
                        throw new WclException("AccessKeyScopeOwner binding must resolve to a FrameworkElement or null.", property.Source);
                    try
                    {
                        WclAccessKeyManager.SetAccessKeyScopeOwner(runtimeElement, (FrameworkElement?)value);
                    }
                    catch (ArgumentException exception)
                    {
                        throw new WclException("AccessKeyScopeOwner must reference an element with IsAccessKeyScope=True.", property.Source, exception);
                    }
                });
                return true;

            case "KeyTipPlacementMode":
                if (property.BindingReference is not null || property.StaticResourceReference is not null ||
                    property.DynamicResourceReference is not null || property.TemplateBindingReference is not null ||
                    !Enum.TryParse<WclKeyTipPlacementMode>(property.Value.Trim(), true, out var placement) ||
                    !Enum.IsDefined(placement))
                    throw new WclException("KeyTipPlacementMode must be Auto, Bottom, Top, Left, Right, Center or Hidden.", property.Source);
                WclAccessKeyManager.SetKeyTipPlacementMode(runtimeElement, placement);
                return true;

            case "KeyTipHorizontalOffset":
            case "KeyTipVerticalOffset":
                if (property.BindingReference is not null || property.StaticResourceReference is not null ||
                    property.DynamicResourceReference is not null || property.TemplateBindingReference is not null ||
                    !double.TryParse(property.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var offset) ||
                    !double.IsFinite(offset))
                    throw new WclException($"{property.Name} must be a finite numeric literal in this WCL subset.", property.Source);
                if (property.Name == "KeyTipHorizontalOffset")
                    WclAccessKeyManager.SetKeyTipHorizontalOffset(runtimeElement, offset);
                else
                    WclAccessKeyManager.SetKeyTipVerticalOffset(runtimeElement, offset);
                return true;

            case "ExitDisplayModeOnAccessKeyInvoked":
                if (property.BindingReference is not null || property.StaticResourceReference is not null ||
                    property.DynamicResourceReference is not null || property.TemplateBindingReference is not null ||
                    !bool.TryParse(property.Value.Trim(), out var exitDisplayMode))
                    throw new WclException("ExitDisplayModeOnAccessKeyInvoked must be a Boolean literal in this WCL subset.", property.Source);
                WclAccessKeyManager.SetExitDisplayModeOnAccessKeyInvoked(runtimeElement, exitDisplayMode);
                return true;

            case "KeyTipTarget":
                if (property.BindingReference is not { } targetBinding ||
                    property.StaticResourceReference is not null || property.DynamicResourceReference is not null ||
                    property.TemplateBindingReference is not null)
                    throw new WclException("KeyTipTarget requires a OneWay/OneTime Binding to a FrameworkElement in this WCL subset.", property.Source);
                BindRuntimeValue(runtimeElement, property, targetBinding, value =>
                {
                    if (value is not null && value is not FrameworkElement)
                        throw new WclException("KeyTipTarget binding must resolve to a FrameworkElement or null.", property.Source);
                    WclAccessKeyManager.SetKeyTipTarget(runtimeElement, (FrameworkElement?)value);
                });
                return true;

            default:
                return false;
        }
    }

    private bool TryApplyRuntimeStackingProperty(FrameworkElement runtimeElement, WclProperty property)
    {
        if (property.Name == "WclPanel.ZIndex")
        {
            if (property.BindingReference is not null || property.StaticResourceReference is not null ||
                property.DynamicResourceReference is not null || property.TemplateBindingReference is not null ||
                !int.TryParse(property.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var zIndex))
                throw new WclException("WclPanel.ZIndex accepts a literal 32-bit integer in this WCL subset.", property.Source);
            WclPanel.SetZIndex(runtimeElement, zIndex);
            return true;
        }

        if (property.Name == "FocusManager.IsSpatialNavigationOccluder")
        {
            if (property.BindingReference is { } binding)
            {
                BindRuntimeValue(runtimeElement, property, binding,
                    value => WclFocusManager.SetIsSpatialNavigationOccluder(runtimeElement, BindingBoolean(value, property)));
                return true;
            }
            if (property.StaticResourceReference is not null || property.DynamicResourceReference is not null ||
                property.TemplateBindingReference is not null || !bool.TryParse(property.Value.Trim(), out var isOccluder))
                throw new WclException("FocusManager.IsSpatialNavigationOccluder accepts a Boolean literal or OneWay/OneTime Binding in this WCL subset.", property.Source);
            WclFocusManager.SetIsSpatialNavigationOccluder(runtimeElement, isOccluder);
            return true;
        }

        return false;
    }

    private bool TryApplyRuntimeFocusScopeProperty(FrameworkElement runtimeElement, WclProperty property)
    {
        if (property.Name != "FocusManager.IsFocusScope")
            return false;

        if (property.BindingReference is { } binding)
        {
            BindRuntimeValue(runtimeElement, property, binding,
                value => WclFocusManager.SetIsFocusScope(runtimeElement, BindingBoolean(value, property)));
            return true;
        }

        if (property.StaticResourceReference is { } staticResource)
        {
            var resource = ResolveResourceValue(staticResource.Key, property.Source);
            if (resource is not bool staticValue)
                throw new WclException($"StaticResource '{staticResource.Key}' must resolve to a Boolean for FocusManager.IsFocusScope.", property.Source);
            WclFocusManager.SetIsFocusScope(runtimeElement, staticValue);
            return true;
        }

        if (property.DynamicResourceReference is { } dynamicResource)
        {
            pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                dynamicResource.Key,
                value => WclFocusManager.SetIsFocusScope(runtimeElement, value),
                runtimeDispatcher, diagnosticSink, property.Source.ToString()));
            return true;
        }

        if (property.TemplateBindingReference is not null)
            throw new WclException(
                "FocusManager.IsFocusScope supports a Boolean literal, resource or OneWay/OneTime Binding in this WCL subset.",
                property.Source);

        if (!bool.TryParse(property.Value.Trim(), out var isFocusScope))
            throw new WclException("FocusManager.IsFocusScope must be a Boolean value.", property.Source);
        WclFocusManager.SetIsFocusScope(runtimeElement, isFocusScope);
        return true;
    }

    private void ApplyRuntimeFrameworkProperties(FrameworkElement runtimeElement, WclElement element)
    {
        ApplyRuntimeRenderTransform(runtimeElement, element);
        foreach (var property in element.Properties)
        {
            var value = property.Value.Trim();
            if (property.Name == "Style") continue;
            if (TryApplyRuntimeStackingProperty(runtimeElement, property) || TryApplyRuntimeFocusScopeProperty(runtimeElement, property) || TryApplyRuntimeAccessKeyProperty(runtimeElement, property))
                continue;
            EnsureStaticResourcePropertySupported(property);
            if (TryQueueDynamicResource(runtimeElement, property))
                continue;
            if (TryApplyRuntimeTemplateBinding(runtimeElement, element, property))
                continue;
            if (TryApplyRuntimeAccessibilityBinding(runtimeElement, property))
                continue;
            if (property.BindingReference is not null)
            {
                ApplyRuntimeFrameworkBinding(runtimeElement, element, property);
                continue;
            }
            try
            {
                switch (property.Name)
                {
                    case "Width": runtimeElement.Width = ParseSizeProperty(property); break;
                    case "Height": runtimeElement.Height = ParseSizeProperty(property); break;
                    case "Margin": runtimeElement.Margin = ParseRuntimeThicknessProperty(property); break;
                    case "RenderTransform": runtimeElement.RenderTransform = ParseRuntimeTransformProperty(property); break;
                    case "RenderTransformOrigin": runtimeElement.RenderTransformOrigin = ParseRuntimePointProperty(property); break;
                    case "HorizontalAlignment": runtimeElement.HorizontalAlignment = Enum.Parse<WclHorizontalAlignment>(value, true); break;
                    case "VerticalAlignment": runtimeElement.VerticalAlignment = Enum.Parse<WclVerticalAlignment>(value, true); break;
                    case "IsEnabled": runtimeElement.IsEnabled = bool.Parse(value); break;
                    case "IsHitTestVisible": runtimeElement.IsHitTestVisible = bool.Parse(value); break;
                    case "ClipToBounds": runtimeElement.ClipToBounds = bool.Parse(value); break;
                    case "Opacity": runtimeElement.Opacity = ParseDoubleProperty(property); break;
                    case "Visibility": runtimeElement.Visibility = Enum.Parse<WclVisibility>(value, true); break;
                }
            }
            catch (WclException) { throw; }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                throw new WclException($"Invalid value '{property.Value}' for property '{property.Name}'.", property.Source, exception);
            }
        }
    }

    private static WclException InvalidBindingValue(WclProperty property, string expected, Exception? inner = null) =>
        new($"Binding value for '{property.Name}' must be {expected}.", property.Source, inner);

    private static double BindingSize(object? value, WclProperty property)
    {
        if (value is null) return double.NaN;

        double size;
        if (value is string text && string.Equals(text.Trim(), "Auto", StringComparison.OrdinalIgnoreCase))
            size = double.NaN;
        else if (!TryConvertBindingDouble(value, out size))
            throw InvalidBindingValue(property, "Auto or a finite non-negative number");

        if (double.IsNaN(size) || (double.IsFinite(size) && size >= 0))
            return size;
        throw InvalidBindingValue(property, "Auto or a finite non-negative number");
    }

    private static WclThickness BindingThickness(object? value, WclProperty property)
    {
        if (value is null) return default;

        WclThickness thickness;
        if (value is WclThickness typed)
        {
            thickness = typed;
        }
        else
        {
            try
            {
                thickness = ParseRuntimeThickness(
                    Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
                    property.Source);
            }
            catch (WclException) { throw; }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                throw InvalidBindingValue(property, "a WclThickness or one, two, or four non-negative numbers", exception);
            }
        }

        if (thickness.IsValid) return thickness;
        throw InvalidBindingValue(property, "a WclThickness with finite non-negative sides");
    }

    private static WclTransform? BindingTransform(object? value, WclProperty property) => value switch
    {
        null => null,
        WclTransform transform => transform,
        _ => throw InvalidBindingValue(property, "a WCL transform or null")
    };

    private static WclPoint BindingPoint(object? value, WclProperty property)
    {
        if (value is null) return new WclPoint(0.5, 0.5);
        if (value is WclPoint point)
            return double.IsFinite(point.X) && double.IsFinite(point.Y)
                ? point
                : throw InvalidBindingValue(property, "a WclPoint with finite coordinates");

        if (value is string text)
        {
            var parts = text.Split(',', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) &&
                double.IsFinite(x) && double.IsFinite(y))
                return new WclPoint(x, y);
        }

        throw InvalidBindingValue(property, "a WclPoint or two finite comma-separated numbers");
    }

    private static double BindingDouble(object? value, WclProperty property)
    {
        // Preserve the established null-to-zero conversion while rejecting malformed,
        // non-finite, and out-of-range values before they reach the dependency property.
        if (value is null) return 0d;
        if (TryConvertBindingDouble(value, out var number) &&
            double.IsFinite(number) && number is >= 0 and <= 1)
            return number;
        throw InvalidBindingValue(property, "a finite number between zero and one");
    }

    private static double BindingTextBlockFontSize(object? value, WclProperty property)
    {
        // Runtime bindings are initialized before the Window's DataContext is assigned.
        // Keep the TextBlock default until the DataContext notification supplies a value.
        if (value is null) return 14d;
        if (TryConvertBindingDouble(value, out var number) &&
            double.IsFinite(number) && number is >= 1 and <= 512)
            return number;
        throw InvalidBindingValue(property, "a finite font size between 1 and 512");
    }

    private static double BindingTextBlockLineHeight(object? value, WclProperty property)
    {
        // Preserve natural font metrics until the initial DataContext is attached.
        if (value is null) return double.NaN;
        if (TryConvertBindingDouble(value, out var number) &&
            double.IsFinite(number) && number is >= 1 and <= 1024)
            return number;
        throw InvalidBindingValue(property, "a finite line height between 1 and 1024");
    }

    private static bool TryConvertBindingDouble(object value, out double result)
    {
        switch (value)
        {
            case double number: result = number; return true;
            case float number: result = number; return true;
            case decimal number: result = (double)number; return true;
            case byte number: result = number; return true;
            case sbyte number: result = number; return true;
            case short number: result = number; return true;
            case ushort number: result = number; return true;
            case int number: result = number; return true;
            case uint number: result = number; return true;
            case long number: result = number; return true;
            case ulong number: result = number; return true;
            case string text:
                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
            default:
                result = default;
                return false;
        }
    }

    private static int BindingInteger(object? value, WclProperty property)
    {
        if (value is null) return -1;
        if (value is int integer) return integer;
        if (int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        throw InvalidBindingValue(property, "an integer");
    }

    private static int BindingMaxLength(object? value, WclProperty property)
    {
        if (value is null) return 0;
        if (value is int integer) return ParseTextBoxMaxLength(integer, property.Source);
        if (value is string text && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return ParseTextBoxMaxLength(parsed, property.Source);
        throw InvalidBindingValue(property, "a non-negative integer");
    }

    private static int ParseTextBoxMaxLength(string value, WclSourceLocation source)
    {
        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxLength))
            return ParseTextBoxMaxLength(maxLength, source);
        throw new WclException("TextBox.MaxLength must be a non-negative integer (zero means unlimited).", source);
    }

    private static int ParseTextBoxMaxLength(int value, WclSourceLocation source) =>
        value >= 0
            ? value
            : throw new WclException("TextBox.MaxLength must be a non-negative integer (zero means unlimited).", source);

    private static bool? BindingNullableBoolean(object? value, WclProperty property)
    {
        if (value is null) return null;
        if (value is bool boolean) return boolean;
        if (value is string text && bool.TryParse(text, out var parsed)) return parsed;
        throw InvalidBindingValue(property, "Boolean or null");
    }

    private static bool BindingBoolean(object? value, WclProperty property)
    {
        if (value is null) return false;
        if (value is bool boolean) return boolean;
        if (value is string text && bool.TryParse(text, out var parsed)) return parsed;
        throw InvalidBindingValue(property, "a Boolean value");
    }

    private static TEnum BindingEnum<TEnum>(object? value, WclProperty property) where TEnum : struct, Enum
    {
        if (value is null) return default;
        if (value is TEnum typed && Enum.IsDefined(typed)) return typed;
        if (value is string text &&
            Enum.TryParse<TEnum>(text, true, out var parsed) && Enum.IsDefined(parsed))
            return parsed;
        throw InvalidBindingValue(property, $"a defined {typeof(TEnum).Name} value");
    }

    private void ApplyRuntimeLeafProperties(FrameworkElement runtimeElement, WclElement element)
    {
        ApplyRuntimeRenderTransform(runtimeElement, element);
        foreach (var property in element.Properties)
        {
            var value = property.Value.Trim();
            if (property.Name == "Style") continue;
            if (TryApplyRuntimeStackingProperty(runtimeElement, property) || TryApplyRuntimeFocusScopeProperty(runtimeElement, property) || TryApplyRuntimeAccessKeyProperty(runtimeElement, property))
                continue;
            EnsureStaticResourcePropertySupported(property);
            if (TryQueueDynamicResource(runtimeElement, property))
                continue;
            if (TryApplyRuntimeTemplateBinding(runtimeElement, element, property))
                continue;
            if (TryApplyRuntimeAccessibilityBinding(runtimeElement, property))
                continue;
            if (property.BindingReference is { } binding)
            {
                Action<object?>? apply = property.Name switch
                {
                    "Text" when runtimeElement is WclTextBlock textBlock => x => textBlock.Text = Convert.ToString(x, CultureInfo.InvariantCulture) ?? string.Empty,
                    "Text" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.Text = Convert.ToString(x, CultureInfo.InvariantCulture) ?? string.Empty,
                    "PlaceholderText" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.PlaceholderText = BindingString(x) ?? string.Empty,
                    "TextWrapping" when runtimeElement is WclTextBlock textBlock => x => textBlock.TextWrapping = BindingEnum<WclTextWrapping>(x, property),
                    "FontSize" when runtimeElement is WclTextBlock textBlock => x => textBlock.FontSize = BindingTextBlockFontSize(x, property),
                    "FontWeight" when runtimeElement is WclTextBlock textBlock => x => textBlock.FontWeight = BindingEnum<WclFontWeight>(x, property),
                    "LineHeight" when runtimeElement is WclTextBlock textBlock => x => textBlock.LineHeight = BindingTextBlockLineHeight(x, property),
                    "TextWrapping" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.TextWrapping = BindingEnum<WclTextWrapping>(x, property),
                    "AcceptsReturn" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.AcceptsReturn = BindingBoolean(x, property),
                    "IsReadOnly" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.IsReadOnly = BindingBoolean(x, property),
                    "MaxLength" when runtimeElement is Wcl.Runtime.WclTextBox textBox => x => textBox.MaxLength = BindingMaxLength(x, property),
                    "HorizontalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer => x => scrollViewer.HorizontalScrollBarVisibility = BindingEnum<WclScrollBarVisibility>(x, property),
                    "VerticalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer => x => scrollViewer.VerticalScrollBarVisibility = BindingEnum<WclScrollBarVisibility>(x, property),
                    "BringIntoViewOnFocusChange" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer => x => scrollViewer.BringIntoViewOnFocusChange = BindingBoolean(x, property),
                    "AllowAutoHide" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer => x => scrollViewer.AllowAutoHide = BindingBoolean(x, property),
                    "IsThreeState" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox => x => checkBox.IsThreeState = BindingBoolean(x, property),
                    "ItemsSource" when runtimeElement is Wcl.Runtime.WclItemsControl itemsControl => x => itemsControl.ItemsSource = x as System.Collections.IEnumerable ?? (x is null ? null : throw new WclException("ItemsSource binding must resolve to an IEnumerable.", property.Source)),
                    "ItemsSource" when runtimeElement is Wcl.Runtime.WclListView listView => x => listView.ItemsSource = x as System.Collections.IEnumerable ?? (x is null ? null : throw new WclException("ItemsSource binding must resolve to an IEnumerable.", property.Source)),
                    "IsVirtualizing" when runtimeElement is Wcl.Runtime.WclListView listView => x => listView.IsVirtualizing = BindingBoolean(x, property),
                    "ItemsSource" when runtimeElement is Wcl.Runtime.WclComboBox comboBox => x => comboBox.ItemsSource = x as System.Collections.IEnumerable ?? (x is null ? null : throw new WclException("ItemsSource binding must resolve to an IEnumerable.", property.Source)),
                    "Content" when runtimeElement is WclContentPresenter contentPresenter => x => contentPresenter.Content = x,
                    "IsChecked" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox => x => checkBox.IsChecked = BindingNullableBoolean(x, property),
                    "SelectedIndex" when runtimeElement is Wcl.Runtime.WclComboBox comboBox => x =>
                    {
                        var index = BindingInteger(x, property);
                        comboBox.SelectedIndex = index;
                    },
                    "SelectedIndex" when runtimeElement is Wcl.Runtime.WclListView listView => x =>
                    {
                        var index = BindingInteger(x, property);
                        listView.SelectedIndex = index;
                    },
                    "SelectedIndices" when runtimeElement is Wcl.Runtime.WclListView listView => x =>
                    {
                        if (x is null) listView.SetSelectedIndices(Array.Empty<int>());
                        else if (x is IEnumerable<int> indices) listView.SetSelectedIndices(indices);
                        else throw new WclException("ListView.SelectedIndices Binding must resolve to an integer sequence.", property.Source);
                    },
                    "SelectedItems" when runtimeElement is Wcl.Runtime.WclListView listView => x =>
                    {
                        if (x is null) listView.SetSelectedItems(Array.Empty<object>());
                        else if (x is System.Collections.IEnumerable items && x is not string) listView.SetSelectedItems(items);
                        else throw new WclException("ListView.SelectedItems Binding must resolve to an item sequence.", property.Source);
                    },
                    "Width" => x => runtimeElement.Width = BindingSize(x, property),
                    "Height" => x => runtimeElement.Height = BindingSize(x, property),
                    "Margin" => x => runtimeElement.Margin = BindingThickness(x, property),
                    "Padding" => x => runtimeElement.Padding = BindingThickness(x, property),
                    "RenderTransform" => x => runtimeElement.RenderTransform = BindingTransform(x, property),
                    "RenderTransformOrigin" => x => runtimeElement.RenderTransformOrigin = BindingPoint(x, property),
                    "HorizontalAlignment" => x => runtimeElement.HorizontalAlignment = BindingEnum<WclHorizontalAlignment>(x, property),
                    "VerticalAlignment" => x => runtimeElement.VerticalAlignment = BindingEnum<WclVerticalAlignment>(x, property),
                    "IsEnabled" => x => runtimeElement.IsEnabled = BindingBoolean(x, property),
                    "Opacity" => x => runtimeElement.Opacity = BindingDouble(x, property),
                    "Visibility" => x => runtimeElement.Visibility = BindingEnum<WclVisibility>(x, property),
                    _ => null
                };
                if (apply is null)
                    throw new WclException($"Binding is not supported for property '{property.Name}' on '{element.TypeName}'.", property.Source);
                BindRuntimeValue(runtimeElement, property, binding, apply);
                continue;
            }
            // These paths are evaluated by the native Avalonia item projection. Do not
            // let untrusted documents install reflective getters on application objects.
            if (restrictBindingProperties && property.Name is "DisplayMemberPath" or "GroupMemberPath")
                continue;

            try
            {
                switch (property.Name)
                {
                    case "DisplayMemberPath" when runtimeElement is Wcl.Runtime.WclItemsControl itemsControl:
                        itemsControl.DisplayMemberPath = property.Value;
                        break;
                    case "DisplayMemberPath" when runtimeElement is Wcl.Runtime.WclListView listView:
                        listView.DisplayMemberPath = property.Value;
                        break;
                    case "GroupMemberPath" when runtimeElement is Wcl.Runtime.WclListView listView:
                        listView.GroupMemberPath = property.Value;
                        break;
                    case "IsVirtualizing" when runtimeElement is Wcl.Runtime.WclListView listView:
                        listView.IsVirtualizing = bool.Parse(value);
                        break;
                    case "DisplayMemberPath" when runtimeElement is Wcl.Runtime.WclComboBox comboBox:
                        comboBox.DisplayMemberPath = property.Value;
                        break;
                    case "Content" when runtimeElement is WclContentPresenter contentPresenter:
                        contentPresenter.Content = property.StaticResourceReference is null
                            ? property.Value
                            : ResolveResourceValue(property);
                        break;
                    case "Text" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.Text = property.Value;
                        break;
                    case "PlaceholderText" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.PlaceholderText = property.StaticResourceReference is null
                            ? property.Value
                            : ResolveResourceValue(property) as string
                                ?? throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a String for PlaceholderText.", property.Source);
                        break;
                    case "TextWrapping" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.TextWrapping = property.StaticResourceReference is null
                            ? Enum.Parse<WclTextWrapping>(value, true)
                            : ResolveResourceValue(property) is WclTextWrapping wrapping
                                ? wrapping
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to WclTextWrapping for TextBox.TextWrapping.", property.Source);
                        break;
                    case "AcceptsReturn" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.AcceptsReturn = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool acceptsReturn
                                ? acceptsReturn
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean for TextBox.AcceptsReturn.", property.Source);
                        break;
                    case "IsReadOnly" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.IsReadOnly = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool isReadOnly
                                ? isReadOnly
                                : throw new WclException(
                                    $"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean for TextBox.IsReadOnly.",
                                    property.Source);
                        break;
                    case "MaxLength" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                        textBox.MaxLength = property.StaticResourceReference is null
                            ? ParseTextBoxMaxLength(value, property.Source)
                            : ResolveResourceValue(property) is int maxLength
                                ? ParseTextBoxMaxLength(maxLength, property.Source)
                                : throw new WclException(
                                    $"StaticResource '{property.StaticResourceReference.Key}' must resolve to an Int32 for TextBox.MaxLength.",
                                    property.Source);
                        break;
                    case "IsChecked" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                        checkBox.IsChecked = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool isChecked
                                ? isChecked
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean for CheckBox.IsChecked.", property.Source);
                        break;
                    case "IsThreeState" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                        checkBox.IsThreeState = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool isThreeState
                                ? isThreeState
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean for CheckBox.IsThreeState.", property.Source);
                        break;
                    case "SelectionMode" when runtimeElement is Wcl.Runtime.WclListView listView:
                        if (!Enum.TryParse<WclListViewSelectionMode>(value, true, out var selectionMode) ||
                            !Enum.IsDefined(selectionMode))
                            throw new WclException($"Unsupported ListView.SelectionMode value '{value}'. Supported values are None, Single, Multiple and Extended.", property.Source);
                        listView.SelectionMode = selectionMode;
                        break;
                    case "SelectedIndex" when runtimeElement is Wcl.Runtime.WclComboBox comboBox:
                        comboBox.SelectedIndex = property.StaticResourceReference is null
                            ? int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture)
                            : ResolveResourceValue(property) is int comboIndex
                                ? comboIndex
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to an Int32 for ComboBox.SelectedIndex.", property.Source);
                        break;
                    case "SelectedIndex" when runtimeElement is Wcl.Runtime.WclListView listView:
                        listView.SelectedIndex = property.StaticResourceReference is null
                            ? int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture)
                            : ResolveResourceValue(property) is int listIndex
                                ? listIndex
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to an Int32 for ListView.SelectedIndex.", property.Source);
                        break;
                    case "HorizontalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer:
                        scrollViewer.HorizontalScrollBarVisibility = property.StaticResourceReference is null
                            ? Enum.Parse<WclScrollBarVisibility>(value, true)
                            : ResolveResourceValue(property) is WclScrollBarVisibility horizontalVisibility
                                ? horizontalVisibility
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to WclScrollBarVisibility.", property.Source);
                        break;
                    case "VerticalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer:
                        scrollViewer.VerticalScrollBarVisibility = property.StaticResourceReference is null
                            ? Enum.Parse<WclScrollBarVisibility>(value, true)
                            : ResolveResourceValue(property) is WclScrollBarVisibility verticalVisibility
                                ? verticalVisibility
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to WclScrollBarVisibility.", property.Source);
                        break;
                    case "BringIntoViewOnFocusChange" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer:
                        scrollViewer.BringIntoViewOnFocusChange = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool bringIntoView
                                ? bringIntoView
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean.", property.Source);
                        break;
                    case "AllowAutoHide" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer:
                        scrollViewer.AllowAutoHide = property.StaticResourceReference is null
                            ? bool.Parse(value)
                            : ResolveResourceValue(property) is bool allowAutoHide
                                ? allowAutoHide
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to a Boolean.", property.Source);
                        break;
                    case "Text" when runtimeElement is WclTextBlock textBlock:
                        textBlock.Text = property.Value;
                        break;
                    case "Content" when runtimeElement is WclTextBlock textBlock:
                        textBlock.Text = property.Value;
                        break;
                    case "TextWrapping" when runtimeElement is WclTextBlock textBlock:
                        textBlock.TextWrapping = Enum.Parse<WclTextWrapping>(value, true);
                        break;
                    case "FontSize" when runtimeElement is WclTextBlock textBlock:
                        textBlock.FontSize = property.StaticResourceReference is null
                            ? ParseTextBlockFontSize(value, property.Source)
                            : ResolveResourceValue(property) is double fontSize
                                ? ValidateTextBlockFontSize(fontSize, property.Source)
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to an x:Double for TextBlock.FontSize.", property.Source);
                        break;
                    case "FontWeight" when runtimeElement is WclTextBlock textBlock:
                        textBlock.FontWeight = property.StaticResourceReference is null
                            ? ParseStyleEnum<WclFontWeight>(value)
                            : ResolveResourceValue(property) is string fontWeight
                                ? ParseStyleEnum<WclFontWeight>(fontWeight)
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to an x:String font weight for TextBlock.FontWeight.", property.Source);
                        break;
                    case "LineHeight" when runtimeElement is WclTextBlock textBlock:
                        textBlock.LineHeight = property.StaticResourceReference is null
                            ? ParseTextBlockLineHeight(value, property.Source)
                            : ResolveResourceValue(property) is double lineHeight
                                ? ValidateTextBlockLineHeight(lineHeight, property.Source)
                                : throw new WclException($"StaticResource '{property.StaticResourceReference.Key}' must resolve to an x:Double for TextBlock.LineHeight.", property.Source);
                        break;
                    case "Background":
                        SetBackground(GetNativeControl(runtimeElement), ParseBrushProperty(property), property.Source);
                        break;
                    case "Foreground":
                        SetForeground(GetNativeControl(runtimeElement), ParseBrushProperty(property), property.Source);
                        break;
                    case "Padding": runtimeElement.Padding = ParseRuntimeThicknessProperty(property); break;
                    case "Width": runtimeElement.Width = ParseSizeProperty(property); break;
                    case "Height": runtimeElement.Height = ParseSizeProperty(property); break;
                    case "Margin": runtimeElement.Margin = ParseRuntimeThicknessProperty(property); break;
                    case "RenderTransform": runtimeElement.RenderTransform = ParseRuntimeTransformProperty(property); break;
                    case "RenderTransformOrigin": runtimeElement.RenderTransformOrigin = ParseRuntimePointProperty(property); break;
                    case "HorizontalAlignment": runtimeElement.HorizontalAlignment = Enum.Parse<WclHorizontalAlignment>(value, true); break;
                    case "VerticalAlignment": runtimeElement.VerticalAlignment = Enum.Parse<WclVerticalAlignment>(value, true); break;
                    case "IsEnabled": runtimeElement.IsEnabled = bool.Parse(value); break;
                    case "IsHitTestVisible": runtimeElement.IsHitTestVisible = bool.Parse(value); break;
                    case "ClipToBounds": runtimeElement.ClipToBounds = bool.Parse(value); break;
                    case "Opacity": runtimeElement.Opacity = ParseDoubleProperty(property); break;
                    case "Visibility": runtimeElement.Visibility = Enum.Parse<WclVisibility>(value, true); break;
                    case "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan": break;
                    default: throw new WclException($"The WCL Runtime control does not support property '{property.Name}' on '{element.TypeName}'.", property.Source);
                }
            }
            catch (WclException) { throw; }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                throw new WclException($"Invalid value '{property.Value}' for property '{property.Name}'.", property.Source, exception);
            }
        }
    }

    private static WclThickness ParseRuntimeThickness(string value, WclSourceLocation source)
    {
        var thickness = ParseThickness(value, source);
        return new WclThickness(thickness.Left, thickness.Top, thickness.Right, thickness.Bottom);
    }

    private static bool IsRuntimeInputEvent(string eventName) => eventName is
        "KeyDown" or "KeyUp" or "TextInput" or "AccessKeyInvoked" or "AccessKeyDisplayRequested" or "AccessKeyDisplayDismissed" or "PointerPressed" or "PointerReleased" or
        "PointerMoved" or "PointerEntered" or "PointerExited" or "PointerCaptureLost" or
        "PointerWheelChanged" or "GotFocus" or "LostFocus" or "TextChanged";

    private void WireRuntimeInputEvents(FrameworkElement owner, WclElement element)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents || !IsRuntimeInputEvent(xamlEvent.Name))
                continue;
            if (eventHandlerResolver is null)
                throw new WclException(
                    $"{xamlEvent.Name} handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.",
                    xamlEvent.Source);

            var routedEvent = xamlEvent.Name switch
            {
                "KeyDown" => UIElement.KeyDownEvent,
                "KeyUp" => UIElement.KeyUpEvent,
                "TextInput" => UIElement.TextInputEvent,
                "AccessKeyInvoked" => UIElement.AccessKeyInvokedEvent,
                "AccessKeyDisplayRequested" => UIElement.AccessKeyDisplayRequestedEvent,
                "AccessKeyDisplayDismissed" => UIElement.AccessKeyDisplayDismissedEvent,
                "PointerPressed" => UIElement.PointerPressedEvent,
                "PointerReleased" => UIElement.PointerReleasedEvent,
                "PointerMoved" => UIElement.PointerMovedEvent,
                "PointerEntered" => UIElement.PointerEnteredEvent,
                "PointerExited" => UIElement.PointerExitedEvent,
                "PointerCaptureLost" => UIElement.PointerCaptureLostEvent,
                "PointerWheelChanged" => UIElement.PointerWheelChangedEvent,
                "GotFocus" => UIElement.GotFocusEvent,
                "LostFocus" => UIElement.LostFocusEvent,
                "TextChanged" when owner is Wcl.Runtime.WclTextBox => Wcl.Runtime.WclTextBox.TextChangedEvent,
                "TextChanged" => throw new WclException("TextChanged is supported only on TextBox.", xamlEvent.Source),
                _ => throw new WclException($"Routed input event '{xamlEvent.Name}' is not supported.", xamlEvent.Source)
            };
            var handler = eventHandlerResolver.ResolveRoutedInputEvent(xamlEvent.Name, xamlEvent.HandlerName, element);
            AddRuntimeEventHandler(owner, routedEvent, handler);
        }
    }

    private void WireRuntimeEvents(WclAvaloniaCheckBoxProxy checkBox, WclElement element)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents || IsRuntimeInputEvent(xamlEvent.Name)) continue;
            if (eventHandlerResolver is null)
                throw new WclException($"{xamlEvent.Name} handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);

            switch (xamlEvent.Name)
            {
                case "Click":
                    var clickHandler = eventHandlerResolver.ResolveClick(xamlEvent.HandlerName, element);
                    AddRuntimeEventHandler(checkBox, Wcl.Runtime.WclCheckBox.ClickEvent,
                        (_, _) => clickHandler(checkBox.NativeControl, new RoutedEventArgs()));
                    break;
                case "Checked":
                    var checkedHandler = eventHandlerResolver.ResolveChecked(xamlEvent.HandlerName, element);
                    AddRuntimeEventHandler(checkBox, Wcl.Runtime.WclCheckBox.CheckedEvent,
                        (_, _) => checkedHandler(checkBox.NativeControl, new RoutedEventArgs()));
                    break;
                case "Unchecked":
                    var uncheckedHandler = eventHandlerResolver.ResolveUnchecked(xamlEvent.HandlerName, element);
                    AddRuntimeEventHandler(checkBox, Wcl.Runtime.WclCheckBox.UncheckedEvent,
                        (_, _) => uncheckedHandler(checkBox.NativeControl, new RoutedEventArgs()));
                    break;
                default:
                    throw new WclException($"The WCL Runtime CheckBox does not implement event '{xamlEvent.Name}'.", xamlEvent.Source);
            }
        }
    }

    private void WireRuntimeEvents(WclAvaloniaListViewProxy listView, WclElement element)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents || IsRuntimeInputEvent(xamlEvent.Name)) continue;
            if (xamlEvent.Name != "SelectionChanged")
                throw new WclException($"The WCL Runtime ListView does not implement event '{xamlEvent.Name}'.", xamlEvent.Source);
            if (eventHandlerResolver is null)
                throw new WclException($"SelectionChanged handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
            var handler = eventHandlerResolver.ResolveSelectionChanged(xamlEvent.HandlerName, element);
            AddRuntimeEventHandler(listView, Wcl.Runtime.WclListView.SelectionChangedEvent,
                (_, _) => handler(listView.NativeControl, new RoutedEventArgs()));
        }
    }

    private void WireRuntimeEvents(WclAvaloniaComboBoxProxy comboBox, WclElement element)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents || IsRuntimeInputEvent(xamlEvent.Name)) continue;
            if (xamlEvent.Name != "SelectionChanged")
                throw new WclException($"The WCL Runtime ComboBox does not implement event '{xamlEvent.Name}'.", xamlEvent.Source);
            if (eventHandlerResolver is null)
                throw new WclException($"SelectionChanged handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
            var handler = eventHandlerResolver.ResolveSelectionChanged(xamlEvent.HandlerName, element);
            AddRuntimeEventHandler(comboBox, Wcl.Runtime.WclComboBox.SelectionChangedEvent,
                (_, _) => handler(comboBox.NativeControl, new RoutedEventArgs()));
        }
    }

    private void WireRuntimeEvents(WclAvaloniaButtonProxy button, WclElement element)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents || IsRuntimeInputEvent(xamlEvent.Name)) continue;
            if (xamlEvent.Name != "Click")
                throw new WclException($"The WCL Runtime control does not implement event '{xamlEvent.Name}'.", xamlEvent.Source);
            if (eventHandlerResolver is null)
                throw new WclException($"Click handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
            var handler = eventHandlerResolver.ResolveClick(xamlEvent.HandlerName, element);
            AddRuntimeEventHandler(button, Wcl.Runtime.WclButton.ClickEvent,
                (_, _) => handler(button.NativeControl, new RoutedEventArgs()));
        }
    }

    private static void AddRuntimeEventHandler(
        FrameworkElement owner,
        WclRoutedEvent routedEvent,
        EventHandler<WclRoutedEventArgs> handler)
    {
        owner.AddHandler(routedEvent, handler);
        WclAvaloniaRuntimeLifetime.Track(owner, () => owner.RemoveHandler(routedEvent, handler));
    }

    private static void ApplyRuntimeGridDefinitions(WclGrid grid, WclElement element)
    {
        var rowDefinitions = element.PropertyElements.Where(x => x.Name == "RowDefinitions").ToArray();
        var columnDefinitions = element.PropertyElements.Where(x => x.Name == "ColumnDefinitions").ToArray();
        if (rowDefinitions.Length > 1 || columnDefinitions.Length > 1)
            throw new WclException("Grid can declare each definitions collection only once.", element.Source);

        if (rowDefinitions.Length == 1)
        {
            foreach (var definition in rowDefinitions[0].Items)
            {
                if (definition.TypeName != "RowDefinition" || definition.Children.Count != 0 || definition.PropertyElements.Count != 0)
                    throw new WclException("Grid.RowDefinitions may contain only empty RowDefinition elements.", definition.Source);
                EnsureOnlyDefinitionProperties(definition, "Height", "MinHeight", "MaxHeight");
                var row = new WclRowDefinition(ParseWclGridLength(definition.FindProperty("Height")?.Value ?? "*", definition.Source));
                if (definition.FindProperty("MinHeight") is { } min) row.MinHeight = ParseDefinitionConstraint(min.Value, min.Source, allowPositiveInfinity: false);
                if (definition.FindProperty("MaxHeight") is { } max) row.MaxHeight = ParseDefinitionConstraint(max.Value, max.Source, allowPositiveInfinity: true);
                grid.RowDefinitions.Add(row);
            }
        }

        if (columnDefinitions.Length == 1)
        {
            foreach (var definition in columnDefinitions[0].Items)
            {
                if (definition.TypeName != "ColumnDefinition" || definition.Children.Count != 0 || definition.PropertyElements.Count != 0)
                    throw new WclException("Grid.ColumnDefinitions may contain only empty ColumnDefinition elements.", definition.Source);
                EnsureOnlyDefinitionProperties(definition, "Width", "MinWidth", "MaxWidth");
                var column = new WclColumnDefinition(ParseWclGridLength(definition.FindProperty("Width")?.Value ?? "*", definition.Source));
                if (definition.FindProperty("MinWidth") is { } min) column.MinWidth = ParseDefinitionConstraint(min.Value, min.Source, allowPositiveInfinity: false);
                if (definition.FindProperty("MaxWidth") is { } max) column.MaxWidth = ParseDefinitionConstraint(max.Value, max.Source, allowPositiveInfinity: true);
                grid.ColumnDefinitions.Add(column);
            }
        }

        // Keep the declarative track set as the local DP value so adaptive overlays can
        // replace it and reveal the exact original definitions (including Min/Max) later.
        grid.SetValue(WclGrid.RowDefinitionsProperty,
            WclGridTrackLayout.FromRows(grid.RowDefinitions));
        grid.SetValue(WclGrid.ColumnDefinitionsProperty,
            WclGridTrackLayout.FromColumns(grid.ColumnDefinitions));
    }

    private static WclGridLength ParseWclGridLength(string value, WclSourceLocation source)
    {
        try
        {
            var parsed = ParseInvariantGridLength(value);
            if (parsed.IsAuto) return WclGridLength.Auto;
            if (parsed.IsStar) return WclGridLength.Star(parsed.Value);
            return WclGridLength.Pixel(parsed.Value);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException($"Invalid Grid length '{value}'.", source, exception);
        }
    }

    private static double ParseDefinitionConstraint(
        string value,
        WclSourceLocation source,
        bool allowPositiveInfinity)
    {
        try
        {
            var parsed = double.Parse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
            if (double.IsNaN(parsed) || parsed < 0 ||
                (!double.IsFinite(parsed) && !(allowPositiveInfinity && double.IsPositiveInfinity(parsed))))
            {
                var expected = allowPositiveInfinity
                    ? "non-negative and finite or positive infinity"
                    : "finite and non-negative";
                throw new FormatException($"A definition constraint must be {expected}.");
            }
            return parsed;
        }
        catch (Exception exception) when (exception is FormatException or OverflowException)
        {
            throw new WclException($"Invalid Grid definition constraint '{value}'.", source, exception);
        }
    }

    private static void EnsureOnlyDefinitionProperties(WclElement definition, params string[] allowedProperties)
    {
        var unsupported = definition.Properties.FirstOrDefault(property => !allowedProperties.Contains(property.Name, StringComparer.Ordinal));
        if (unsupported is not null)
            throw new WclException($"Property '{unsupported.Name}' is not supported on '{definition.TypeName}'.", unsupported.Source);
    }

    private Control BuildControl(WclElement element) =>
        BuildControl(element, BuildControl, lifetime: null, isLegacyBuild: false);

    private Control BuildControl(WclElement element, Func<WclElement, Control> buildChild) =>
        BuildControl(element, buildChild, lifetime: null, isLegacyBuild: false);

    private Control BuildControl(WclElement element, LegacyBuildLifetime lifetime) =>
        BuildControl(element, child => BuildControl(child, lifetime), lifetime, isLegacyBuild: true);

    private Control BuildControl(
        WclElement element,
        Func<WclElement, Control> buildChild,
        LegacyBuildLifetime? lifetime,
        bool isLegacyBuild = false)
    {
        var descriptor = WclCompatibilityRegistry.Resolve(element);
        if (descriptor.Kind == WclControlKind.ItemsPresenter)
            throw new WclException("ItemsPresenter is available only in a runtime ItemsControl or ListView ControlTemplate.", element.Source);
        var templateBinding = element.Properties.FirstOrDefault(property => property.TemplateBindingReference is not null);
        if (templateBinding is not null)
            throw new WclException("TemplateBinding is available only in the WCL runtime ControlTemplate path.", templateBinding.Source);
        var unsupportedTemplate = element.PropertyElements.FirstOrDefault(property => property.Name is "ContentTemplate" or "ContentTemplateSelector" or "ItemTemplate" or "ItemTemplateSelector" or "Template");
        if (unsupportedTemplate is not null)
            throw new WclException("Template rendering is available only through BuildRuntimeWindow in this WCL subset.", unsupportedTemplate.Source);

        Control control = descriptor.Kind switch
        {
            WclControlKind.Grid => new Grid(),
            WclControlKind.StackPanel => new StackPanel(),
            WclControlKind.Border => element.TypeName == "Card" ? new WclCard() : new Border(),
            WclControlKind.ContentPresenter => new ContentControl(),
            WclControlKind.ContentControl => new ContentControl(),
            WclControlKind.TextBlock => new TextBlock(),
            WclControlKind.Button => new Wcl.Controls.WclButton(),
            WclControlKind.CheckBox => new Wcl.Controls.WclCheckBox(),
            WclControlKind.ComboBox => new Wcl.Controls.WclComboBox(),
            WclControlKind.ComboBoxItem => new Wcl.Controls.WclComboBoxItem(),
            WclControlKind.ItemsControl => new Wcl.Controls.WclItemsControl(),
            WclControlKind.ListView => new Wcl.Controls.WclListView(),
            WclControlKind.ListViewItem => new Wcl.Controls.WclListViewItem(),
            WclControlKind.ScrollViewer => new Wcl.Controls.WclScrollViewer(),
            WclControlKind.TextBox => new Wcl.Controls.WclTextBox(),
            WclControlKind.Window => throw new WclException(
                "A Window cannot be nested inside another control.",
                element.Source),
            _ => throw new WclException(
                $"No Avalonia backend exists for '{element.TypeName}'.",
                element.Source)
        };

        if (!string.IsNullOrWhiteSpace(element.Name))
            control.Name = element.Name;

        if (descriptor.Kind is WclControlKind.ComboBox or WclControlKind.ListView)
        {
            ApplyChildren(control, element, descriptor.Kind, buildChild);
            ApplyProperties(control, element, isLegacyBuild: isLegacyBuild);
        }
        else
        {
            ApplyProperties(control, element, isLegacyBuild: isLegacyBuild);
            ApplyChildren(control, element, descriptor.Kind, buildChild);
        }
        WireEvents(control, element, descriptor.Kind, lifetime);
        return control;
    }

    private void ApplyChildren(Control control, WclElement element, WclControlKind kind,
        Func<WclElement, Control> buildChild)
    {
        if (kind != WclControlKind.Grid)
        {
            foreach (var childElement in element.Children)
                RejectGridAttachedPropertiesOutsideGrid(childElement, element.TypeName);
        }

        switch (kind)
        {
            case WclControlKind.Grid:
                var grid = (Grid)control;
                ApplyGridDefinitions(grid, element);
                foreach (var childElement in element.Children)
                {
                    var child = buildChild(childElement);
                    Grid.SetRow(child, ReadGridIndex(childElement, "Grid.Row", 0));
                    Grid.SetColumn(child, ReadGridIndex(childElement, "Grid.Column", 0));
                    Grid.SetRowSpan(child, ReadGridIndex(childElement, "Grid.RowSpan", 1));
                    Grid.SetColumnSpan(child, ReadGridIndex(childElement, "Grid.ColumnSpan", 1));
                    grid.Children.Add(child);
                }
                break;

            case WclControlKind.StackPanel:
                var stackPanel = (StackPanel)control;
                foreach (var childElement in element.Children)
                    stackPanel.Children.Add(buildChild(childElement));
                break;

            case WclControlKind.Border:
                if (element.Children.Count > 1)
                    throw new WclException("Border can contain at most one child element.", element.Source);
                if (element.Children.Count == 1)
                    ((Border)control).Child = buildChild(element.Children[0]);
                break;

            case WclControlKind.ContentPresenter:
            case WclControlKind.ContentControl:
                if (element.Children.Count > 1)
                    throw new WclException($"{element.TypeName} can contain only one child element.", element.Source);
                if (element.Children.Count == 1)
                {
                    if (element.FindProperty("Content") is not null)
                        throw new WclException($"{element.TypeName} Content cannot be set both as an attribute and as a child element.", element.Source);
                    ((ContentControl)control).Content = buildChild(element.Children[0]);
                }
                break;

            case WclControlKind.ListView:
                var listView = (Wcl.Controls.WclListView)control;
                listView.SetSourceItems(ParseRuntimeListViewItems(element)
                    .Select(item => (object?)new Wcl.Controls.WclListViewItem
                    {
                        Content = item.Content,
                        IsEnabled = item.IsEnabled
                    }));
                break;

            case WclControlKind.ListViewItem:
                if (element.Children.Count != 0)
                    throw new WclException("ListViewItem cannot contain child controls in this WCL subset.", element.Source);
                break;

            case WclControlKind.ItemsControl:
                var itemsControl = (ItemsControl)control;
                foreach (var item in ParseRuntimeItemsControlItems(element))
                    itemsControl.Items.Add(item.Text);
                break;

            case WclControlKind.ComboBox:
                var comboBox = (ComboBox)control;
                if (element.FindProperty("Content") is not null)
                    throw new WclException("ComboBox does not accept a Content attribute; declare ComboBoxItem children.", element.FindProperty("Content")!.Source);
                foreach (var itemElement in element.Children)
                {
                    var itemDescriptor = WclCompatibilityRegistry.Resolve(itemElement);
                    if (itemDescriptor.Kind != WclControlKind.ComboBoxItem)
                        throw new WclException("ComboBox can contain only ComboBoxItem elements in this WCL subset.", itemElement.Source);
                    if (itemElement.Children.Count != 0 || itemElement.PropertyElements.Count != 0 || itemElement.Events.Count != 0 || itemElement.FindProperty("Content") is null)
                        throw new WclException("ComboBoxItem must be a leaf with a Content attribute in this WCL subset.", itemElement.Source);
                    comboBox.Items.Add(buildChild(itemElement));
                }
                break;

            case WclControlKind.ComboBoxItem:
                if (element.Children.Count != 0)
                    throw new WclException("ComboBoxItem cannot contain child controls in this WCL subset.", element.Source);
                break;

            case WclControlKind.Button:
            case WclControlKind.CheckBox:
            case WclControlKind.ScrollViewer:
                if (element.Children.Count > 1)
                    throw new WclException($"{element.TypeName} can contain at most one child element.", element.Source);
                if (element.Children.Count == 1)
                {
                    if (element.FindProperty("Content") is not null)
                        throw new WclException(
                            $"{element.TypeName} Content cannot be set both as an attribute and as a child element.",
                            element.Source);
                    ((ContentControl)control).Content = buildChild(element.Children[0]);
                }
                break;

            case WclControlKind.TextBlock:
            case WclControlKind.TextBox:
                if (element.Children.Count > 0)
                    throw new WclException(
                        $"{element.TypeName} cannot contain child controls in the current WCL subset.",
                        element.Source);
                break;
        }
    }

    private void ApplyProperties(Control control, WclElement element, bool allowWindowTitleBinding = false, bool isLegacyBuild = false)
    {
        foreach (var property in element.Properties)
        {
            if (control is WclRenderPresenter && property.Name is
                "Width" or "Height" or "Margin" or "HorizontalAlignment" or "VerticalAlignment" or
                "IsEnabled" or "Opacity" or "Visibility")
                continue; // The WCL runtime root owns layout and common framework properties.

            if (control is WclRenderPresenter && property.Name is
                "FocusManager.IsFocusScope" or "IsAccessKeyScope" or "AccessKeyScopeOwner")
                continue; // Already applied to the Runtime root by its FrameworkElement property pass.

            if (property.Name == "Style")
            {
                if (control is WclRenderPresenter) continue;
                throw new WclException("Style is supported only through BuildRuntimeWindow in this WCL subset.", property.Source);
            }
            var value = property.Value.Trim();
            EnsureStaticResourcePropertySupported(property);
            if (TryApplyInputAccessibilityProperty(control, property))
                continue;
            if (property.DynamicResourceReference is not null || property.BindingReference is not null)
            {
                // Runtime presenters have already processed their FrameworkElement
                // properties through the backend-neutral property pass. Window.Title
                // is the only Window binding handled later by BuildRuntimeWindowCore.
                if (control is WclRenderPresenter)
                    continue;
                if (control is Window && allowWindowTitleBinding && property.Name == "Title" &&
                    property.BindingReference is not null)
                    continue;

                var valueKind = property.DynamicResourceReference is not null ? "DynamicResource" : "Binding";
                if (isLegacyBuild)
                {
                    WclRuntimeDiagnostics.ReportSafely(diagnosticSink, new WclRuntimeDiagnostic(
                        WclRuntimeDiagnosticCodes.LegacyMarkupExtensionIgnored,
                        WclDiagnosticSeverity.Warning,
                        $"{valueKind} for property '{property.Name}' is not supported by the legacy BuildWindow path and was ignored; use BuildRuntimeWindow for runtime bindings and resources.",
                        Subject: $"{element.TypeName}.{property.Name}",
                        Operation: nameof(BuildWindow),
                        Path: property.BindingReference?.Path ?? property.DynamicResourceReference?.Key,
                        SourceLocation: property.Source.Line > 0 ? property.Source.ToString() : null));
                    continue;
                }
                if (control is Window && allowWindowTitleBinding)
                {
                    throw new WclException(
                        $"{valueKind} for root Window property '{property.Name}' is not supported in the runtime builder path; only a Title Binding is supported on the root Window.",
                        property.Source);
                }
                throw new WclException(
                    $"{valueKind} for property '{property.Name}' is not supported in the runtime Avalonia builder path; use a supported Runtime property target.",
                    property.Source);
            }

            try
            {
                switch (property.Name)
                {
                    case "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan":
                        // Attached values are applied by the containing Grid, not to the child control.
                        break;
                    case "WclPanel.ZIndex":
                        control.ZIndex = int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        break;
                    case "FocusManager.IsSpatialNavigationOccluder":
                        // Occlusion metadata is consumed by the WCL Runtime focus manager only.
                        break;
                    case "Title" when control is Window window:
                        window.Title = property.Value;
                        break;
                    case "Content":
                        SetContent(control, property.Value, property.Source);
                        break;
                    case "BorderBrush" when control is Border border:
                        border.BorderBrush = ParseBrushProperty(property);
                        break;
                    case "BorderThickness" when control is Border border:
                        border.BorderThickness = ParseThicknessProperty(property);
                        break;
                    case "CornerRadius" when control is Border border:
                        border.CornerRadius = ParseCornerRadiusValue(value, property.Source);
                        break;
                    case "Width":
                        control.Width = ParseSize(value);
                        break;
                    case "Height":
                        control.Height = ParseSize(value);
                        break;
                    case "MinWidth" when control is Window window:
                        window.MinWidth = ParseNonNegativeFiniteMetric(value);
                        break;
                    case "MinHeight" when control is Window window:
                        window.MinHeight = ParseNonNegativeFiniteMetric(value);
                        break;
                    case "IsChecked" when control is CheckBox checkBox:
                        checkBox.IsChecked = bool.Parse(value);
                        break;
                    case "IsThreeState" when control is CheckBox checkBox:
                        checkBox.IsThreeState = bool.Parse(value);
                        break;
                    case "IsReadOnly" when control is TextBox textBox:
                        textBox.IsReadOnly = bool.Parse(value);
                        break;
                    case "MaxLength" when control is TextBox textBox:
                        textBox.MaxLength = ParseTextBoxMaxLength(value, property.Source);
                        break;
                    case "SelectedIndex" when control is ComboBox comboBox:
                        comboBox.SelectedIndex = int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        break;
                    case "SelectedIndex" when control is Wcl.Controls.WclListView listView:
                        listView.SelectedSourceIndex = int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        break;
                    case "SelectedIndex" when control is ListBox listView:
                        listView.SelectedIndex = int.Parse(value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                        break;
                    case "GroupMemberPath" when control is Wcl.Controls.WclListView listView:
                        listView.GroupMemberPath = value;
                        break;
                    case "IsVirtualizing" when control is Wcl.Controls.WclListView listView:
                        listView.IsVirtualizing = bool.Parse(value);
                        break;
                    case "SelectionMode" when control is ListBox listView:
                        if (!Enum.TryParse<WclListViewSelectionMode>(value, true, out var selectionMode) ||
                            !Enum.IsDefined(selectionMode))
                            throw new WclException($"Unsupported ListView.SelectionMode value '{value}'. Supported values are None, Single, Multiple and Extended.", property.Source);
                        listView.SelectionMode = selectionMode switch
                        {
                            WclListViewSelectionMode.Multiple => global::Avalonia.Controls.SelectionMode.Multiple | global::Avalonia.Controls.SelectionMode.Toggle,
                            WclListViewSelectionMode.Extended => global::Avalonia.Controls.SelectionMode.Multiple,
                            _ => global::Avalonia.Controls.SelectionMode.Single
                        };
                        if (listView is Wcl.Controls.WclListView wclListView)
                            wclListView.IsSelectionEnabled = selectionMode != WclListViewSelectionMode.None;
                        break;
                    case "HorizontalScrollBarVisibility" when control is global::Avalonia.Controls.ScrollViewer scrollViewer:
                        scrollViewer.HorizontalScrollBarVisibility = Enum.Parse<global::Avalonia.Controls.Primitives.ScrollBarVisibility>(value, true);
                        break;
                    case "VerticalScrollBarVisibility" when control is global::Avalonia.Controls.ScrollViewer scrollViewer:
                        scrollViewer.VerticalScrollBarVisibility = Enum.Parse<global::Avalonia.Controls.Primitives.ScrollBarVisibility>(value, true);
                        break;
                    case "BringIntoViewOnFocusChange" when control is global::Avalonia.Controls.ScrollViewer scrollViewer:
                        scrollViewer.BringIntoViewOnFocusChange = bool.Parse(value);
                        break;
                    case "AllowAutoHide" when control is global::Avalonia.Controls.ScrollViewer scrollViewer:
                        global::Avalonia.Controls.ScrollViewer.SetAllowAutoHide(scrollViewer, bool.Parse(value));
                        break;
                    case "IsEnabled":
                        control.IsEnabled = bool.Parse(value);
                        break;
                    case "Opacity":
                        control.Opacity = ParseOpacity(value);
                        break;
                    case "Visibility":
                        control.IsVisible = Enum.Parse<WclVisibility>(value, ignoreCase: true) == WclVisibility.Visible;
                        break;
                    case "Margin":
                        control.Margin = ParseThicknessProperty(property);
                        break;
                    case "Padding":
                        SetPadding(control, ParseThicknessProperty(property), property.Source);
                        break;
                    case "Background":
                        SetBackground(control, ParseBrushProperty(property), property.Source);
                        break;
                    case "Foreground":
                        SetForeground(control, ParseBrushProperty(property), property.Source);
                        break;
                    case "HorizontalAlignment":
                        control.HorizontalAlignment =
                            Enum.Parse<HorizontalAlignment>(value, ignoreCase: true);
                        break;
                    case "VerticalAlignment":
                        control.VerticalAlignment =
                            Enum.Parse<VerticalAlignment>(value, ignoreCase: true);
                        break;
                    case "Text":
                        SetText(control, property.Value, property.Source);
                        break;
                    case "TextWrapping" when control is TextBlock textBlock:
                        textBlock.TextWrapping = Enum.Parse<global::Avalonia.Media.TextWrapping>(value, ignoreCase: true);
                        break;
                    case "FontSize" when control is TextBlock textBlock:
                        textBlock.FontSize = ParseTextBlockFontSize(value, property.Source);
                        break;
                    case "FontWeight" when control is TextBlock textBlock:
                        textBlock.FontWeight = ToAvaloniaFontWeight(ParseStyleEnum<WclFontWeight>(value));
                        break;
                    case "LineHeight" when control is TextBlock textBlock:
                        textBlock.LineHeight = ParseTextBlockLineHeight(value, property.Source);
                        break;
                    case "Orientation" when control is StackPanel stackPanel:
                        stackPanel.Orientation = Enum.Parse<Orientation>(value, ignoreCase: true);
                        break;
                    case "Spacing" when control is StackPanel stackPanel:
                        stackPanel.Spacing = property.StaticResourceReference is null
                            ? ParseNonNegativeFiniteMetric(value)
                            : ParseDoubleProperty(property);
                        break;
                    case "RowSpacing" when control is Grid grid:
                        grid.RowSpacing = ParseNonNegativeFiniteMetric(value);
                        break;
                    case "ColumnSpacing" when control is Grid grid:
                        grid.ColumnSpacing = ParseNonNegativeFiniteMetric(value);
                        break;
                    case "Orientation" when control is WclRenderPresenter presenter && presenter.RuntimeRoot is WclStackPanel runtimeStack:
                        runtimeStack.Orientation = Enum.Parse<WclOrientation>(value, ignoreCase: true);
                        break;
                    case "Spacing" when control is WclRenderPresenter presenter && presenter.RuntimeRoot is WclStackPanel runtimeStack:
                        runtimeStack.Spacing = property.StaticResourceReference is null
                            ? ParseNonNegativeFiniteMetric(value)
                            : ParseDoubleProperty(property);
                        break;
                    case "RowSpacing" when control is WclRenderPresenter presenter && presenter.RuntimeRoot is WclGrid runtimeGrid:
                        runtimeGrid.RowSpacing = ParseNonNegativeFiniteMetric(value);
                        break;
                    case "ColumnSpacing" when control is WclRenderPresenter presenter && presenter.RuntimeRoot is WclGrid runtimeGrid:
                        runtimeGrid.ColumnSpacing = ParseNonNegativeFiniteMetric(value);
                        break;
                    // RuntimeRoot synchronization already applies this normalized origin
                    // to the presenter. Do not try to interpret it as a native Grid property.
                    case "RenderTransformOrigin" when control is WclRenderPresenter:
                        break;
                    default:
                        throw new WclException(
                            $"The Avalonia backend cannot apply property '{property.Name}' to '{element.TypeName}'.",
                            property.Source);
                }
            }
            catch (WclException)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is FormatException or ArgumentException or OverflowException)
            {
                throw new WclException(
                    $"Invalid value '{property.Value}' for property '{property.Name}'.",
                    property.Source,
                    exception);
            }
        }
    }


    private static void ApplyGridDefinitions(Grid grid, WclElement element)
    {
        var rowDefinitions = element.PropertyElements
            .Where(property => property.Name == "RowDefinitions")
            .ToArray();
        var columnDefinitions = element.PropertyElements
            .Where(property => property.Name == "ColumnDefinitions")
            .ToArray();

        if (rowDefinitions.Length > 1 || columnDefinitions.Length > 1)
            throw new WclException("Grid can declare each definitions collection only once.", element.Source);

        if (rowDefinitions.Length == 1)
        {
            foreach (var definition in rowDefinitions[0].Items)
            {
                if (definition.TypeName != "RowDefinition" || definition.Children.Count != 0 || definition.PropertyElements.Count != 0)
                    throw new WclException("Grid.RowDefinitions may contain only empty RowDefinition elements.", definition.Source);
                var height = definition.FindProperty("Height");
                EnsureOnlyDefinitionProperties(definition, "Height", "MinHeight", "MaxHeight");
                var row = new RowDefinition(ParseGridLength(height?.Value ?? "*", height?.Source ?? definition.Source));
                if (definition.FindProperty("MinHeight") is { } min) row.MinHeight = ParseDefinitionConstraint(min.Value, min.Source, allowPositiveInfinity: false);
                if (definition.FindProperty("MaxHeight") is { } max) row.MaxHeight = ParseDefinitionConstraint(max.Value, max.Source, allowPositiveInfinity: true);
                grid.RowDefinitions.Add(row);
            }
        }

        if (columnDefinitions.Length == 1)
        {
            foreach (var definition in columnDefinitions[0].Items)
            {
                if (definition.TypeName != "ColumnDefinition" || definition.Children.Count != 0 || definition.PropertyElements.Count != 0)
                    throw new WclException("Grid.ColumnDefinitions may contain only empty ColumnDefinition elements.", definition.Source);
                var width = definition.FindProperty("Width");
                EnsureOnlyDefinitionProperties(definition, "Width", "MinWidth", "MaxWidth");
                var column = new ColumnDefinition(ParseGridLength(width?.Value ?? "*", width?.Source ?? definition.Source));
                if (definition.FindProperty("MinWidth") is { } min) column.MinWidth = ParseDefinitionConstraint(min.Value, min.Source, allowPositiveInfinity: false);
                if (definition.FindProperty("MaxWidth") is { } max) column.MaxWidth = ParseDefinitionConstraint(max.Value, max.Source, allowPositiveInfinity: true);
                grid.ColumnDefinitions.Add(column);
            }
        }
    }


    private static GridLength ParseGridLength(string value, WclSourceLocation source)
    {
        try
        {
            return ParseInvariantGridLength(value);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException($"Invalid Grid length '{value}'.", source, exception);
        }
    }

    private static GridLength ParseInvariantGridLength(string value)
    {
        var text = value.Trim();
        if (string.Equals(text, "Auto", StringComparison.OrdinalIgnoreCase))
            return new GridLength(1, GridUnitType.Auto);

        var isStar = text.EndsWith('*');
        var numericText = isStar ? text[..^1].Trim() : text;
        if (isStar && numericText.Length == 0)
            return new GridLength(1, GridUnitType.Star);

        if (!double.TryParse(numericText, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number) || number < 0)
            throw new FormatException("Grid length must be Auto or a finite non-negative invariant number, optionally followed by '*'.");

        return new GridLength(number, isStar ? GridUnitType.Star : GridUnitType.Pixel);
    }

    private static int ReadGridIndex(WclElement child, string propertyName, int defaultValue)
    {
        var property = child.FindProperty(propertyName);
        if (property is null)
            return defaultValue;

        if (!int.TryParse(property.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
            throw new WclException($"'{propertyName}' must be a non-negative integer.", property.Source);
        if (propertyName.EndsWith("Span", StringComparison.Ordinal) && value == 0)
            throw new WclException($"'{propertyName}' must be greater than zero.", property.Source);
        return value;
    }

    private static void RejectGridAttachedPropertiesOutsideGrid(WclElement child, string parentType)
    {
        var attached = child.Properties.FirstOrDefault(property =>
            property.Name is "Grid.Row" or "Grid.Column" or "Grid.RowSpan" or "Grid.ColumnSpan");
        if (attached is not null)
            throw new WclException(
                $"'{attached.Name}' can only be used on a direct child of Grid, not '{parentType}'.",
                attached.Source);
    }

    private void WireEvents(
        Control control,
        WclElement element,
        WclControlKind kind,
        LegacyBuildLifetime? lifetime = null)
    {
        foreach (var xamlEvent in element.Events)
        {
            if (!allowDocumentEvents) continue;
            if (xamlEvent.Name == "Click" && kind == WclControlKind.Button)
            {
                if (eventHandlerResolver is null)
                {
                    throw new WclException(
                        $"Click handler '{xamlEvent.HandlerName}' is retained in the IR, " +
                        "but no code-behind event resolver was supplied.",
                        xamlEvent.Source);
                }

                var button = (Button)control;
                var handler = eventHandlerResolver.ResolveClick(xamlEvent.HandlerName, element);
                button.Click += handler;
                lifetime?.Add(() => button.Click -= handler);
                continue;
            }

            if (kind == WclControlKind.ListView && control is ListBox listView)
            {
                if (xamlEvent.Name != "SelectionChanged")
                    throw new WclException($"The Avalonia backend does not implement ListView event '{xamlEvent.Name}'.", xamlEvent.Source);
                if (eventHandlerResolver is null)
                    throw new WclException($"SelectionChanged handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
                var handler = eventHandlerResolver.ResolveSelectionChanged(xamlEvent.HandlerName, element);
                listView.SelectionChanged += handler;
                lifetime?.Add(() => listView.SelectionChanged -= handler);
                continue;
            }

            if (kind == WclControlKind.ComboBox && control is ComboBox comboBox)
            {
                if (xamlEvent.Name != "SelectionChanged")
                    throw new WclException($"The Avalonia backend does not implement ComboBox event '{xamlEvent.Name}'.", xamlEvent.Source);
                if (eventHandlerResolver is null)
                    throw new WclException($"SelectionChanged handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
                var handler = eventHandlerResolver.ResolveSelectionChanged(xamlEvent.HandlerName, element);
                comboBox.SelectionChanged += handler;
                lifetime?.Add(() => comboBox.SelectionChanged -= handler);
                continue;
            }

            if (kind == WclControlKind.CheckBox && control is CheckBox checkBox)
            {
                if (eventHandlerResolver is null)
                    throw new WclException($"{xamlEvent.Name} handler '{xamlEvent.HandlerName}' is retained in the IR, but no code-behind event resolver was supplied.", xamlEvent.Source);
                switch (xamlEvent.Name)
                {
                    case "Click":
                        var clickHandler = eventHandlerResolver.ResolveClick(xamlEvent.HandlerName, element);
                        checkBox.Click += clickHandler;
                        lifetime?.Add(() => checkBox.Click -= clickHandler);
                        break;
                    case "Checked":
                        var checkedHandler = eventHandlerResolver.ResolveChecked(xamlEvent.HandlerName, element);
                        EventHandler<RoutedEventArgs> checkedCallback = (sender, args) =>
                        {
                            if (checkBox.IsChecked == true) checkedHandler(sender, args);
                        };
                        checkBox.AddHandler(ToggleButton.IsCheckedChangedEvent, checkedCallback);
                        lifetime?.Add(() => checkBox.RemoveHandler(ToggleButton.IsCheckedChangedEvent, checkedCallback));
                        break;
                    case "Unchecked":
                        var uncheckedHandler = eventHandlerResolver.ResolveUnchecked(xamlEvent.HandlerName, element);
                        EventHandler<RoutedEventArgs> uncheckedCallback = (sender, args) =>
                        {
                            if (checkBox.IsChecked != true) uncheckedHandler(sender, args);
                        };
                        checkBox.AddHandler(ToggleButton.IsCheckedChangedEvent, uncheckedCallback);
                        lifetime?.Add(() => checkBox.RemoveHandler(ToggleButton.IsCheckedChangedEvent, uncheckedCallback));
                        break;
                    default:
                        throw new WclException($"The Avalonia backend does not implement CheckBox event '{xamlEvent.Name}'.", xamlEvent.Source);
                }
                continue;
            }

            throw new WclException(
                $"The Avalonia backend does not implement event '{xamlEvent.Name}'.",
                xamlEvent.Source);
        }
    }

    private sealed class LegacyBuildLifetime
    {
        private readonly List<Action> detachActions = new();
        private bool disposed;

        public void Add(Action detach)
        {
            ArgumentNullException.ThrowIfNull(detach);
            if (disposed)
            {
                detach();
                return;
            }
            detachActions.Add(detach);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            var actions = detachActions.ToArray();
            detachActions.Clear();
            List<Exception>? failures = null;
            for (var index = actions.Length - 1; index >= 0; index--)
            {
                try { actions[index](); }
                catch (Exception exception) { (failures ??= new()).Add(exception); }
            }
            if (failures is not null)
                throw new AggregateException("One or more legacy Avalonia event handlers could not be detached.", failures);
        }
    }

    private bool TryApplyRuntimeAccessibilityBinding(FrameworkElement runtimeElement, WclProperty property)
    {
        var name = property.Name;
        if (name is not ("Focusable" or "TabIndex" or "AutomationProperties.Name" or
            "AutomationProperties.HelpText" or "AutomationProperties.AutomationId"))
            return false;

        Action<object?> apply = name switch
        {
            "Focusable" => value => runtimeElement.Focusable = value is null ? null : BindingBoolean(value, property),
            "TabIndex" => value => runtimeElement.TabIndex = value is null ? null : BindingInteger(value, property),
            "AutomationProperties.Name" => value => runtimeElement.AutomationName = BindingString(value),
            "AutomationProperties.HelpText" => value => runtimeElement.AutomationHelpText = BindingString(value),
            "AutomationProperties.AutomationId" => value => runtimeElement.AutomationId = BindingString(value),
            _ => throw new InvalidOperationException()
        };

        if (property.BindingReference is { } binding)
        {
            BindRuntimeValue(runtimeElement, property, binding, apply);
            return true;
        }

        if (property.StaticResourceReference is not null || property.DynamicResourceReference is not null ||
            property.TemplateBindingReference is not null)
            return false;

        try
        {
            switch (name)
            {
                case "Focusable": runtimeElement.Focusable = bool.Parse(property.Value); break;
                case "TabIndex": runtimeElement.TabIndex = int.Parse(property.Value, NumberStyles.Integer, CultureInfo.InvariantCulture); break;
                case "AutomationProperties.Name": runtimeElement.AutomationName = property.Value; break;
                case "AutomationProperties.HelpText": runtimeElement.AutomationHelpText = property.Value; break;
                case "AutomationProperties.AutomationId": runtimeElement.AutomationId = property.Value; break;
            }
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException($"Invalid value '{property.Value}' for property '{name}'.", property.Source, exception);
        }
        return true;
    }

    private static string? BindingString(object? value) =>
        value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static bool TryApplyInputAccessibilityProperty(Control control, WclProperty property)
    {
        if (property.BindingReference is not null || property.StaticResourceReference is not null ||
            property.DynamicResourceReference is not null || property.TemplateBindingReference is not null)
            return false;

        try
        {
            switch (property.Name)
            {
                case "Focusable":
                    control.Focusable = bool.Parse(property.Value);
                    return true;
                case "TabIndex":
                    control.TabIndex = int.Parse(property.Value, NumberStyles.Integer, CultureInfo.InvariantCulture);
                    return true;
                case "AutomationProperties.Name":
                    AutomationProperties.SetName(control, property.Value);
                    return true;
                case "AutomationProperties.HelpText":
                    AutomationProperties.SetHelpText(control, property.Value);
                    return true;
                case "AutomationProperties.AutomationId":
                    AutomationProperties.SetAutomationId(control, property.Value);
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException($"Invalid value '{property.Value}' for property '{property.Name}'.", property.Source, exception);
        }
    }

    private static void SetContent(Control control, string value, WclSourceLocation source)
    {
        switch (control)
        {
            case Window window:
                window.Content = value;
                break;
            case ContentControl contentControl:
                contentControl.Content = value;
                break;
            case TextBlock textBlock:
                textBlock.Text = value;
                break;
            default:
                throw new WclException(
                    $"Content is not valid for '{control.GetType().Name}'.",
                    source);
        }
    }

    private static void SetText(Control control, string value, WclSourceLocation source)
    {
        switch (control)
        {
            case TextBlock textBlock:
                textBlock.Text = value;
                break;
            case TextBox textBox:
                textBox.Text = value;
                break;
            default:
                throw new WclException(
                    $"Text is not valid for '{control.GetType().Name}'.",
                    source);
        }
    }

    private static void SetBackground(Control control, IBrush brush, WclSourceLocation source)
    {
        switch (control)
        {
            case Window window:
                window.Background = brush;
                break;
            case Panel panel:
                panel.Background = brush;
                break;
            case Border border:
                border.Background = brush;
                break;
            case TemplatedControl templatedControl:
                templatedControl.Background = brush;
                break;
            default:
                throw new WclException(
                    $"Background is not implemented for '{control.GetType().Name}'.",
                    source);
        }
    }

    private static void SetForeground(Control control, IBrush brush, WclSourceLocation source)
    {
        switch (control)
        {
            case TextBlock textBlock:
                textBlock.Foreground = brush;
                break;
            case TemplatedControl templatedControl:
                templatedControl.Foreground = brush;
                break;
            default:
                throw new WclException(
                    $"Foreground is not implemented for '{control.GetType().Name}'.",
                    source);
        }
    }

    private static void SetPadding(Control control, Thickness padding, WclSourceLocation source)
    {
        switch (control)
        {
            case Border border:
                border.Padding = padding;
                break;
            case TemplatedControl templatedControl:
                templatedControl.Padding = padding;
                break;
            default:
                throw new WclException(
                    $"Padding is not implemented for '{control.GetType().Name}'.",
                    source);
        }
    }

    private static string ImplicitStyleKey(string targetType) => $"__wcl_implicit_style__:{targetType}";

    private static void ValidateStyleTargetAndProperties(WclStyleDefinition definition)
    {
        var allowed = definition.TargetType switch
        {
            "FrameworkElement" => new[] { "Width", "Height", "Margin", "Padding", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "Grid" or "StackPanel" => new[] { "Width", "Height", "Margin", "Padding", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "ContentPresenter" => new[] { "Width", "Height", "Margin", "Padding", "Background", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "Button" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "Border" => new[] { "Width", "Height", "Margin", "Padding", "Background", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "TextBox" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "TextWrapping", "AcceptsReturn", "PlaceholderText", "IsReadOnly", "MaxLength", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "CheckBox" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "IsChecked", "IsThreeState", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "ComboBox" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "SelectedIndex", "ItemsSource", "DisplayMemberPath", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "ItemsControl" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "ItemsSource", "DisplayMemberPath", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "ListView" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "SelectedIndex", "ItemsSource", "DisplayMemberPath", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "ScrollViewer" => new[] { "Width", "Height", "Margin", "Padding", "Background", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "HorizontalScrollBarVisibility", "VerticalScrollBarVisibility", "BringIntoViewOnFocusChange", "AllowAutoHide", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            "TextBlock" => new[] { "Width", "Height", "Margin", "Padding", "Foreground", "RenderTransform", "RenderTransformOrigin", "HorizontalAlignment", "VerticalAlignment", "Visibility", "IsEnabled", "IsHitTestVisible", "ClipToBounds", "Opacity", "Text", "TextWrapping", "FontSize", "FontWeight", "LineHeight", "Focusable", "TabIndex", "FocusManager.IsFocusScope", "AutomationProperties.Name", "AutomationProperties.HelpText", "AutomationProperties.AutomationId" },
            _ => throw new WclException($"Style TargetType '{definition.TargetType}' is not supported.", definition.Source)
        };
        foreach (var setter in definition.Setters)
        {
            if (!allowed.Contains(setter.Property, StringComparer.Ordinal) &&
                setter.Property != "AccessKeyManager.AccessKey")
                throw new WclException($"Style Setter property '{setter.Property}' is not supported for TargetType '{definition.TargetType}'.", setter.Source);
            if (setter.DynamicResourceReference is not null &&
                !SupportsDynamicResourceStyleSetter(definition.TargetType, setter.Property))
                throw new WclException(
                    $"DynamicResource is not supported for Style Setter '{setter.Property}' on TargetType '{definition.TargetType}'. Use a literal or StaticResource value, or choose a supported dynamic setter.",
                    setter.Source);
        }
    }

    private static bool SupportsDynamicResourceStyleSetter(string targetType, string propertyName)
    {
        if (propertyName is "RenderTransform" or "RenderTransformOrigin" or
            "FocusManager.IsFocusScope" or "AccessKeyManager.AccessKey")
            return true;

        return propertyName switch
        {
            "Background" or "Foreground" => true,
            "FontSize" or "FontWeight" or "LineHeight" => targetType == "TextBlock",
            "AcceptsReturn" or "TextWrapping" or "PlaceholderText" or "IsReadOnly" or "MaxLength"
                => targetType == "TextBox",
            "IsChecked" or "IsThreeState" => targetType == "CheckBox",
            "SelectedIndex" => targetType is "ComboBox" or "ListView",
            "BringIntoViewOnFocusChange" or "AllowAutoHide" or "HorizontalScrollBarVisibility" or "VerticalScrollBarVisibility"
                => targetType == "ScrollViewer",
            _ => false
        };
    }

    private WclStyle CreateRuntimeStyle(WclStyleDefinition definition, WclResourceDictionary localResources)
    {
        ValidateStyleTargetAndProperties(definition);
        var setters = new List<WclStyleSetter>();
        foreach (var setter in definition.Setters)
        {
            object value;
            try
            {
                if (setter.StaticResourceReference is { } staticResource)
                {
                    var resource = ResolveResourceValue(staticResource.Key, setter.Source, localResources);
                    value = setter.Property switch
                    {
                        "Background" or "Foreground" when resource is WclSolidColorBrush brush =>
                            ParseBrushResourceValue(brush, setter.Property, setter.Source),
                        "RenderTransform" when resource is WclTransform transform =>
                            ValidateTransformResourceValue(transform, setter.Property, setter.Source),
                        "RenderTransformOrigin" when resource is WclPoint point =>
                            ValidatePointResourceValue(point, setter.Property, setter.Source),
                        "AccessKeyManager.AccessKey" when resource is string accessKey => accessKey.Trim(),
                        "PlaceholderText" when resource is string placeholderText => placeholderText,
                        "MaxLength" when resource is int maxLength => ParseTextBoxMaxLength(maxLength, setter.Source),
                        "IsReadOnly" when resource is bool isReadOnly => isReadOnly,
                        "AcceptsReturn" when resource is bool acceptsReturn => acceptsReturn,
                        "TextWrapping" when resource is WclTextWrapping wrapping => wrapping,
                        "FontSize" when resource is double fontSize => ValidateTextBlockFontSize(fontSize, setter.Source),
                        "FontWeight" when resource is string fontWeight => ParseStyleEnum<WclFontWeight>(fontWeight),
                        "LineHeight" when resource is double lineHeight => ValidateTextBlockLineHeight(lineHeight, setter.Source),
                        "IsChecked" when resource is bool isChecked => isChecked,
                        "SelectedIndex" when resource is int selectedIndex => selectedIndex,
                        "IsThreeState" when resource is bool isThreeState => isThreeState,
                        "BringIntoViewOnFocusChange" when resource is bool bringIntoView => bringIntoView,
                        "AllowAutoHide" when resource is bool allowAutoHide => allowAutoHide,
                        "FocusManager.IsFocusScope" when resource is bool isFocusScope => isFocusScope,
                        "HorizontalScrollBarVisibility" or "VerticalScrollBarVisibility" when resource is WclScrollBarVisibility scrollVisibility => scrollVisibility,
                        _ => throw new WclException($"StaticResource '{staticResource.Key}' has an incompatible type for Style Setter '{setter.Property}'.", setter.Source)
                    };
                }
                else if (setter.DynamicResourceReference is { } dynamicResource)
                {
                    value = dynamicResource;
                }
                else
                {
                    value = setter.Property switch
                    {
                        "Width" or "Height" => ParseStyleSize(setter.Value),
                        "Margin" or "Padding" => ParseRuntimeThickness(setter.Value, setter.Source),
                        "HorizontalAlignment" => ParseStyleEnum<WclHorizontalAlignment>(setter.Value),
                        "VerticalAlignment" => ParseStyleEnum<WclVerticalAlignment>(setter.Value),
                        "Visibility" => ParseStyleEnum<WclVisibility>(setter.Value),
                        "IsEnabled" or "IsHitTestVisible" or "IsReadOnly" or "AcceptsReturn" => bool.Parse(setter.Value),
                        "MaxLength" => ParseTextBoxMaxLength(setter.Value, setter.Source),
                        "IsChecked" or "IsThreeState" => bool.Parse(setter.Value),
                        "SelectedIndex" => int.Parse(setter.Value, NumberStyles.Integer, CultureInfo.InvariantCulture),
                        "HorizontalScrollBarVisibility" or "VerticalScrollBarVisibility" => ParseStyleEnum<WclScrollBarVisibility>(setter.Value),
                        "BringIntoViewOnFocusChange" or "AllowAutoHide" => bool.Parse(setter.Value),
                        "Opacity" => ParseStyleOpacity(setter.Value),
                        "Focusable" => bool.Parse(setter.Value),
                        "TabIndex" => int.Parse(setter.Value, NumberStyles.Integer, CultureInfo.InvariantCulture),
                        "FocusManager.IsFocusScope" => bool.Parse(setter.Value),
                        "AutomationProperties.Name" or "AutomationProperties.HelpText" or "AutomationProperties.AutomationId" => setter.Value,
                        "Background" or "Foreground" => ParseBrush(setter.Value.Trim(), setter.Source),
                        "AccessKeyManager.AccessKey" => setter.Value.Trim(),
                        "Text" => setter.Value,
                        "PlaceholderText" => setter.Value,
                        "TextWrapping" => ParseStyleEnum<WclTextWrapping>(setter.Value),
                        "FontSize" => ParseTextBlockFontSize(setter.Value, setter.Source),
                        "FontWeight" => ParseStyleEnum<WclFontWeight>(setter.Value),
                        "LineHeight" => ParseTextBlockLineHeight(setter.Value, setter.Source),
                        "RenderTransformOrigin" => ParseRuntimePointValue(setter.Value, setter.Source),
                        "RenderTransform" => throw new WclException("Style Setter RenderTransform must use a StaticResource or DynamicResource transform value.", setter.Source),
                        _ => throw new WclException($"Style Setter property '{setter.Property}' is not supported.", setter.Source)
                    };
                }
            }
            catch (WclException) { throw; }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                throw new WclException($"Invalid Style Setter value '{setter.Value}' for '{setter.Property}'.", setter.Source, exception);
            }
            setters.Add(new WclStyleSetter(setter.Property, value, setter.Source.Line, setter.Source.Column));
        }
        return new WclStyle(definition.TargetType, setters, definition.Source.Line, definition.Source.Column);
    }

    private static WclPoint ParseRuntimePointValue(string value, WclSourceLocation source)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y) ||
            !double.IsFinite(x) || !double.IsFinite(y))
            throw new WclException("RenderTransformOrigin must be two finite normalized numbers, for example '0.5,0.5'.", source);
        return new WclPoint(x, y);
    }

    private static CornerRadius ParseCornerRadiusValue(string value, WclSourceLocation source)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is not (1 or 4))
            throw new WclException("CornerRadius must contain one value or four comma-separated values.", source);

        var values = new double[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]) ||
                !double.IsFinite(values[index]) || values[index] < 0)
                throw new WclException("CornerRadius values must be finite and non-negative.", source);
        }

        return parts.Length == 1
            ? new CornerRadius(values[0])
            : new CornerRadius(values[0], values[1], values[2], values[3]);
    }

    private static double ParseStyleSize(string value)
    {
        var size = ParseSize(value.Trim());
        if (!double.IsNaN(size) && !double.IsFinite(size))
            throw new FormatException("Style dimensions must be finite or Auto.");
        return size;
    }

    private static TEnum ParseStyleEnum<TEnum>(string value) where TEnum : struct, Enum
    {
        var parsed = Enum.Parse<TEnum>(value.Trim(), ignoreCase: true);
        if (!Enum.IsDefined(parsed))
            throw new FormatException($"'{value}' is not a defined {typeof(TEnum).Name} value.");
        return parsed;
    }

    private static double ParseStyleOpacity(string value) => ParseOpacity(value.Trim());

    private static double ParseTextBlockFontSize(string value, WclSourceLocation source)
    {
        if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
            throw new WclException($"Invalid TextBlock.FontSize value '{value}'.", source);
        return ValidateTextBlockFontSize(size, source);
    }

    private static double ValidateTextBlockFontSize(double size, WclSourceLocation source)
    {
        if (!double.IsFinite(size) || size is < 1 or > 512)
            throw new WclException("TextBlock.FontSize must be finite and between 1 and 512.", source);
        return size;
    }

    private static double ParseTextBlockLineHeight(string value, WclSourceLocation source)
    {
        if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lineHeight))
            throw new WclException($"Invalid TextBlock.LineHeight value '{value}'.", source);
        return ValidateTextBlockLineHeight(lineHeight, source);
    }

    private static double ValidateTextBlockLineHeight(double lineHeight, WclSourceLocation source)
    {
        if (!double.IsFinite(lineHeight) || lineHeight is < 1 or > 1024)
            throw new WclException("TextBlock.LineHeight must be finite and between 1 and 1024.", source);
        return lineHeight;
    }

    private void ApplyElementStyle(FrameworkElement target, WclElement element)
    {
        WclStyle? style = null;
        var explicitStyle = element.FindProperty("Style");
        if (explicitStyle is not null)
        {
            var key = explicitStyle.StaticResourceReference?.Key
                ?? throw new WclException("Style must use a StaticResource reference in this WCL subset.", explicitStyle.Source);
            foreach (var scope in resourceScopes)
            {
                if (scope.TryGetValue(key, target.ActualTheme, out var resource))
                {
                    style = resource as WclStyle
                        ?? throw new WclException($"Resource '{key}' is not a Style.", explicitStyle.Source);
                    break;
                }
            }
            if (style is null)
                throw new WclException($"Style resource '{key}' was not found.", explicitStyle.Source);
        }
        else
        {
            foreach (var scope in resourceScopes)
            {
                if (!scope.TryGetValue(ImplicitStyleKey(element.TypeName), target.ActualTheme, out var resource)) continue;
                style = resource as WclStyle
                    ?? throw new WclException($"Implicit style resource for '{element.TypeName}' has an invalid value.", element.Source);
                break;
            }
            if (style is null)
            {
                foreach (var scope in resourceScopes)
                {
                    if (!scope.TryGetValue(ImplicitStyleKey("FrameworkElement"), target.ActualTheme, out var resource)) continue;
                    style = resource as WclStyle
                        ?? throw new WclException("Implicit FrameworkElement style has an invalid value.", element.Source);
                    break;
                }
            }
        }

        if (style is null) return;
        var styleSource = new WclSourceLocation(style.SourceLine, style.SourceColumn);
        if (!string.Equals(style.TargetType, element.TypeName, StringComparison.Ordinal) && style.TargetType != "FrameworkElement")
            throw new WclException($"Style TargetType '{style.TargetType}' does not match element type '{element.TypeName}'.", explicitStyle?.Source ?? styleSource);
        foreach (var setter in style.Setters)
            ApplyStyleSetter(target, setter, new WclSourceLocation(setter.SourceLine, setter.SourceColumn));
    }

    private void ApplyStyleSetter(FrameworkElement target, WclStyleSetter setter, WclSourceLocation source)
    {
        try
        {
            switch (setter.PropertyName)
            {
                case "Background" when setter.Value is IBrush backgroundBrush:
                    SetBackground(GetNativeControl(target), backgroundBrush, source); break;
                case "Foreground" when setter.Value is IBrush foregroundBrush:
                    SetForeground(GetNativeControl(target), foregroundBrush, source); break;
                case "Background" when setter.Value is WclDynamicResourceReference backgroundResource:
                {
                    var nativeTarget = GetNativeControl(target);
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclSolidColorBrush>(
                        backgroundResource.Key,
                        value => SetBackground(nativeTarget, ParseBrushResourceValue(value, setter.PropertyName, source), source),
                        runtimeDispatcher, diagnosticSink, source.ToString()));
                    break;
                }
                case "Foreground" when setter.Value is WclDynamicResourceReference foregroundResource:
                {
                    var nativeTarget = GetNativeControl(target);
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclSolidColorBrush>(
                        foregroundResource.Key,
                        value => SetForeground(nativeTarget, ParseBrushResourceValue(value, setter.PropertyName, source), source),
                        runtimeDispatcher, diagnosticSink, source.ToString()));
                    break;
                }
                case "FontSize" when setter.Value is double fontSize && target is WclTextBlock fontSizeTextBlock:
                    fontSizeTextBlock.SetValueFromStyle(WclTextBlock.FontSizeProperty, setter,
                        ValidateTextBlockFontSize(fontSize, source)); break;
                case "FontSize" when setter.Value is WclDynamicResourceReference fontSizeResource && target is WclTextBlock dynamicFontSizeTextBlock:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<double>(
                        fontSizeResource.Key,
                        value => dynamicFontSizeTextBlock.SetValueFromStyle(WclTextBlock.FontSizeProperty, setter,
                            ValidateTextBlockFontSize(value, source)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "FontWeight" when setter.Value is WclFontWeight fontWeight && target is WclTextBlock fontWeightTextBlock:
                    fontWeightTextBlock.SetValueFromStyle(WclTextBlock.FontWeightProperty, setter, fontWeight); break;
                case "LineHeight" when setter.Value is double lineHeight && target is WclTextBlock lineHeightTextBlock:
                    lineHeightTextBlock.SetValueFromStyle(WclTextBlock.LineHeightProperty, setter,
                        ValidateTextBlockLineHeight(lineHeight, source)); break;
                case "LineHeight" when setter.Value is WclDynamicResourceReference lineHeightResource && target is WclTextBlock dynamicLineHeightTextBlock:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<double>(
                        lineHeightResource.Key,
                        value => dynamicLineHeightTextBlock.SetValueFromStyle(WclTextBlock.LineHeightProperty, setter,
                            ValidateTextBlockLineHeight(value, source)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "FontWeight" when setter.Value is WclDynamicResourceReference fontWeightResource && target is WclTextBlock dynamicFontWeightTextBlock:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<string>(
                        fontWeightResource.Key,
                        value => dynamicFontWeightTextBlock.SetValueFromStyle(WclTextBlock.FontWeightProperty, setter,
                            ParseStyleEnum<WclFontWeight>(value)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "Width" when setter.Value is double width:
                    target.SetValueFromStyle(FrameworkElement.WidthProperty, setter, width); break;
                case "Height" when setter.Value is double height:
                    target.SetValueFromStyle(FrameworkElement.HeightProperty, setter, height); break;
                case "Margin" when setter.Value is WclThickness margin:
                    target.SetValueFromStyle(FrameworkElement.MarginProperty, setter, margin); break;
                case "Padding" when setter.Value is WclThickness padding:
                    target.SetValueFromStyle(FrameworkElement.PaddingProperty, setter, padding); break;
                case "RenderTransform" when setter.Value is WclTransform transform:
                    target.SetValueFromStyle(FrameworkElement.RenderTransformProperty, setter,
                        ValidateTransformResourceValue(transform, setter.PropertyName, source)); break;
                case "RenderTransformOrigin" when setter.Value is WclPoint transformOrigin:
                    target.SetValueFromStyle(FrameworkElement.RenderTransformOriginProperty, setter,
                        ValidatePointResourceValue(transformOrigin, setter.PropertyName, source)); break;
                case "RenderTransform" when setter.Value is WclDynamicResourceReference transformResource:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclTransform>(
                        transformResource.Key,
                        value => target.SetValueFromStyle(FrameworkElement.RenderTransformProperty, setter,
                            ValidateTransformResourceValue(value, setter.PropertyName, source)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "RenderTransformOrigin" when setter.Value is WclDynamicResourceReference originResource:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclPoint>(
                        originResource.Key,
                        value => target.SetValueFromStyle(FrameworkElement.RenderTransformOriginProperty, setter,
                            ValidatePointResourceValue(value, setter.PropertyName, source)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "AccessKeyManager.AccessKey" when setter.Value is WclDynamicResourceReference accessKeyResource:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<string>(
                        accessKeyResource.Key,
                        value => target.SetValueFromStyle(WclAccessKeyManager.AccessKeyProperty, setter, value.Trim()),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "AcceptsReturn" when setter.Value is WclDynamicResourceReference acceptsReturnResource && target is Wcl.Runtime.WclTextBox dynamicAcceptsReturnTextBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        acceptsReturnResource.Key,
                        value => dynamicAcceptsReturnTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.AcceptsReturnProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "TextWrapping" when setter.Value is WclDynamicResourceReference wrappingResource && target is Wcl.Runtime.WclTextBox dynamicWrappingTextBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclTextWrapping>(
                        wrappingResource.Key,
                        value => dynamicWrappingTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.TextWrappingProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "PlaceholderText" when setter.Value is WclDynamicResourceReference placeholderResource && target is Wcl.Runtime.WclTextBox dynamicTextBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<string>(
                        placeholderResource.Key,
                        value => dynamicTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.PlaceholderTextProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "IsReadOnly" when setter.Value is WclDynamicResourceReference readOnlyResource && target is Wcl.Runtime.WclTextBox dynamicReadOnlyTextBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        readOnlyResource.Key,
                        value => dynamicReadOnlyTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.IsReadOnlyProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "MaxLength" when setter.Value is WclDynamicResourceReference maxLengthResource && target is Wcl.Runtime.WclTextBox dynamicMaxLengthTextBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<int>(
                        maxLengthResource.Key,
                        value => dynamicMaxLengthTextBox.SetValueFromStyle(
                            Wcl.Runtime.WclTextBox.MaxLengthProperty, setter, ParseTextBoxMaxLength(value, source)),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "IsChecked" when setter.Value is WclDynamicResourceReference isCheckedResource && target is Wcl.Runtime.WclCheckBox dynamicIsCheckedBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        isCheckedResource.Key,
                        value => dynamicIsCheckedBox.SetValueFromStyle(Wcl.Runtime.WclCheckBox.IsCheckedProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "SelectedIndex" when setter.Value is WclDynamicResourceReference comboIndexResource && target is Wcl.Runtime.WclComboBox dynamicComboBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<int>(
                        comboIndexResource.Key,
                        value => dynamicComboBox.SetValueFromStyle(Wcl.Runtime.WclComboBox.SelectedIndexProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "SelectedIndex" when setter.Value is WclDynamicResourceReference listIndexResource && target is Wcl.Runtime.WclListView dynamicListView:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<int>(
                        listIndexResource.Key,
                        value => dynamicListView.SetValueFromStyle(Wcl.Runtime.WclListView.SelectedIndexProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "IsThreeState" when setter.Value is WclDynamicResourceReference threeStateResource && target is Wcl.Runtime.WclCheckBox dynamicCheckBox:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        threeStateResource.Key,
                        value => dynamicCheckBox.SetValueFromStyle(Wcl.Runtime.WclCheckBox.IsThreeStateProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "BringIntoViewOnFocusChange" when setter.Value is WclDynamicResourceReference bringIntoViewResource && target is Wcl.Runtime.WclScrollViewer dynamicScrollViewer:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        bringIntoViewResource.Key,
                        value => dynamicScrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.BringIntoViewOnFocusChangeProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "AllowAutoHide" when setter.Value is WclDynamicResourceReference allowAutoHideResource && target is Wcl.Runtime.WclScrollViewer dynamicAutoHideScrollViewer:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        allowAutoHideResource.Key,
                        value => dynamicAutoHideScrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.AllowAutoHideProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "HorizontalScrollBarVisibility" when setter.Value is WclDynamicResourceReference horizontalVisibilityResource && target is Wcl.Runtime.WclScrollViewer horizontalScrollViewer:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclScrollBarVisibility>(
                        horizontalVisibilityResource.Key,
                        value => horizontalScrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.HorizontalScrollBarVisibilityProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "VerticalScrollBarVisibility" when setter.Value is WclDynamicResourceReference verticalVisibilityResource && target is Wcl.Runtime.WclScrollViewer verticalScrollViewer:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<WclScrollBarVisibility>(
                        verticalVisibilityResource.Key,
                        value => verticalScrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.VerticalScrollBarVisibilityProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "HorizontalAlignment" when setter.Value is WclHorizontalAlignment horizontal:
                    target.SetValueFromStyle(FrameworkElement.HorizontalAlignmentProperty, setter, horizontal); break;
                case "VerticalAlignment" when setter.Value is WclVerticalAlignment vertical:
                    target.SetValueFromStyle(FrameworkElement.VerticalAlignmentProperty, setter, vertical); break;
                case "Visibility" when setter.Value is WclVisibility visibility:
                    target.SetValueFromStyle(FrameworkElement.VisibilityProperty, setter, visibility); break;
                case "IsEnabled" when setter.Value is bool enabled:
                    target.SetValueFromStyle(FrameworkElement.IsEnabledProperty, setter, enabled); break;
                case "IsHitTestVisible" when setter.Value is bool hitTestVisible:
                    target.SetValueFromStyle(FrameworkElement.IsHitTestVisibleProperty, setter, hitTestVisible); break;
                case "Opacity" when setter.Value is double opacity:
                    target.SetValueFromStyle(FrameworkElement.OpacityProperty, setter, opacity); break;
                case "Focusable" when setter.Value is bool focusable:
                    target.SetValueFromStyle(FrameworkElement.FocusableProperty, setter, focusable); break;
                case "TabIndex" when setter.Value is int tabIndex:
                    target.SetValueFromStyle(FrameworkElement.TabIndexProperty, setter, tabIndex); break;
                case "FocusManager.IsFocusScope" when setter.Value is WclDynamicResourceReference focusScopeResource:
                    pendingDynamicResourceBindings.Add(() => target.BindDynamicResource<bool>(
                        focusScopeResource.Key,
                        value => target.SetValueFromStyle(WclFocusManager.IsFocusScopeProperty, setter, value),
                        runtimeDispatcher, diagnosticSink, source.ToString())); break;
                case "FocusManager.IsFocusScope" when setter.Value is bool isFocusScope:
                    target.SetValueFromStyle(WclFocusManager.IsFocusScopeProperty, setter, isFocusScope); break;
                case "AccessKeyManager.AccessKey" when setter.Value is string accessKey:
                    target.SetValueFromStyle(WclAccessKeyManager.AccessKeyProperty, setter, accessKey); break;
                case "AutomationProperties.Name" when setter.Value is string automationName:
                    target.SetValueFromStyle(FrameworkElement.AutomationNameProperty, setter, automationName); break;
                case "AutomationProperties.HelpText" when setter.Value is string automationHelpText:
                    target.SetValueFromStyle(FrameworkElement.AutomationHelpTextProperty, setter, automationHelpText); break;
                case "AutomationProperties.AutomationId" when setter.Value is string automationId:
                    target.SetValueFromStyle(FrameworkElement.AutomationIdProperty, setter, automationId); break;
                case "IsChecked" when setter.Value is bool isChecked && target is Wcl.Runtime.WclCheckBox checkBox:
                    checkBox.SetValueFromStyle(Wcl.Runtime.WclCheckBox.IsCheckedProperty, setter, isChecked); break;
                case "IsThreeState" when setter.Value is bool isThreeState && target is Wcl.Runtime.WclCheckBox checkBox:
                    checkBox.SetValueFromStyle(Wcl.Runtime.WclCheckBox.IsThreeStateProperty, setter, isThreeState); break;
                case "SelectedIndex" when setter.Value is int selectedIndex && target is Wcl.Runtime.WclComboBox comboBox:
                    comboBox.SetValueFromStyle(Wcl.Runtime.WclComboBox.SelectedIndexProperty, setter, selectedIndex); break;
                case "SelectedIndex" when setter.Value is int selectedIndex && target is Wcl.Runtime.WclListView listView:
                    listView.SetValueFromStyle(Wcl.Runtime.WclListView.SelectedIndexProperty, setter, selectedIndex); break;
                case "HorizontalScrollBarVisibility" when setter.Value is WclScrollBarVisibility horizontalVisibility && target is Wcl.Runtime.WclScrollViewer horizontalViewer:
                    horizontalViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.HorizontalScrollBarVisibilityProperty, setter, horizontalVisibility); break;
                case "VerticalScrollBarVisibility" when setter.Value is WclScrollBarVisibility verticalVisibility && target is Wcl.Runtime.WclScrollViewer verticalViewer:
                    verticalViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.VerticalScrollBarVisibilityProperty, setter, verticalVisibility); break;
                case "BringIntoViewOnFocusChange" when setter.Value is bool bringIntoView && target is Wcl.Runtime.WclScrollViewer scrollViewer:
                    scrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.BringIntoViewOnFocusChangeProperty, setter, bringIntoView); break;
                case "AllowAutoHide" when setter.Value is bool allowAutoHide && target is Wcl.Runtime.WclScrollViewer autoHideScrollViewer:
                    autoHideScrollViewer.SetValueFromStyle(Wcl.Runtime.WclScrollViewer.AllowAutoHideProperty, setter, allowAutoHide); break;
                case "AcceptsReturn" when setter.Value is bool acceptsReturn && target is Wcl.Runtime.WclTextBox acceptsReturnTextBox:
                    acceptsReturnTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.AcceptsReturnProperty, setter, acceptsReturn); break;
                case "TextWrapping" when setter.Value is WclTextWrapping wrapping && target is Wcl.Runtime.WclTextBox textBox:
                    textBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.TextWrappingProperty, setter, wrapping); break;
                case "PlaceholderText" when setter.Value is string placeholderText && target is Wcl.Runtime.WclTextBox placeholderTextBox:
                    placeholderTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.PlaceholderTextProperty, setter, placeholderText); break;
                case "IsReadOnly" when setter.Value is bool isReadOnly && target is Wcl.Runtime.WclTextBox readOnlyTextBox:
                    readOnlyTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.IsReadOnlyProperty, setter, isReadOnly); break;
                case "MaxLength" when setter.Value is int maxLength && target is Wcl.Runtime.WclTextBox maxLengthTextBox:
                    maxLengthTextBox.SetValueFromStyle(Wcl.Runtime.WclTextBox.MaxLengthProperty, setter, maxLength); break;
                case "Text" when setter.Value is string text && target is WclTextBlock textBlock:
                    textBlock.SetValueFromStyle(WclTextBlock.TextProperty, setter, text); break;
                case "TextWrapping" when setter.Value is WclTextWrapping wrapping && target is WclTextBlock textBlock:
                    textBlock.SetValueFromStyle(WclTextBlock.TextWrappingProperty, setter, wrapping); break;
                default: throw new WclException($"Style Setter '{setter.PropertyName}' cannot be applied to '{target.GetType().Name}'.", source);
            }
        }
        catch (WclException) { throw; }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            throw new WclException($"Invalid Style Setter value for '{setter.PropertyName}'.", source, exception);
        }
    }

    private sealed record ResourceScope(
        WclResourceDictionary Dictionary,
        IReadOnlyList<KeyValuePair<string, object>> Entries);

    private ResourceScope CreateResourceScope(WclElement element)
    {
        var resourceElements = element.PropertyElements
            .Where(property => property.Name == "Resources")
            .ToArray();
        if (resourceElements.Length > 1)
            throw new WclException("An element can declare Resources only once in this WCL subset.", element.Source);

        var dictionary = new WclResourceDictionary();
        var entries = new List<KeyValuePair<string, object>>();
        if (resourceElements.Length == 0)
            return new ResourceScope(dictionary, entries);

        foreach (var resource in resourceElements[0].Items)
        {
            object value;
            switch (resource.TypeName)
            {
                case "TranslateTransform":
                case "ScaleTransform":
                case "RotateTransform":
                case "TransformGroup":
                    value = ParseRuntimeTransform(resource, 0);
                    break;
                case "Point":
                    value = ParseRuntimePoint(resource);
                    break;
                case "Style":
                {
                    var definition = resource.StyleDefinition
                        ?? throw new WclException("Style resource was not parsed into a supported definition.", resource.Source);
                    value = CreateRuntimeStyle(definition, dictionary);
                    var styleKey = resource.ResourceKey ?? ImplicitStyleKey(definition.TargetType);
                    if (dictionary.TryGetValue(styleKey, out _))
                        throw new WclException($"Duplicate resource key '{styleKey}'.", resource.Source);
                    dictionary.Add(styleKey, value);
                    entries.Add(new KeyValuePair<string, object>(styleKey, value));
                    continue;
                }
                case "Int32":
                {
                    if (!string.Equals(resource.NamespaceUri, "http://schemas.microsoft.com/winfx/2006/xaml", StringComparison.Ordinal))
                        throw new WclException("Int32 resources must use the XAML language namespace (x:Int32).", resource.Source);
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("Int32 resources cannot contain child or property elements.", resource.Source);
                    if (resource.Properties.Any(property => property.Name != "Value"))
                        throw new WclException("Int32 resources support only inline integer text.", resource.Source);
                    var number = resource.FindProperty("Value");
                    if (number is null || string.IsNullOrWhiteSpace(number.Value))
                        throw new WclException("Int32 resources require a non-empty integer value.", resource.Source);
                    if (number.StaticResourceReference is not null)
                        throw new WclException("An Int32 resource cannot itself use StaticResource.", number.Source);
                    if (!int.TryParse(number.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                        throw new WclException($"Invalid Int32 resource value '{number.Value}'.", number.Source);
                    value = parsed;
                    break;
                }
                case "String":
                {
                    if (!string.Equals(resource.NamespaceUri, "http://schemas.microsoft.com/winfx/2006/xaml", StringComparison.Ordinal))
                        throw new WclException("String resources must use the XAML language namespace (x:String).", resource.Source);
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("String resources cannot contain child or property elements.", resource.Source);
                    if (resource.Properties.Any(property => property.Name != "Value"))
                        throw new WclException("String resources support only inline String text.", resource.Source);
                    value = resource.FindProperty("Value")?.Value ?? string.Empty;
                    break;
                }
                case "SolidColorBrush":
                {
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("SolidColorBrush resources cannot contain child or property elements.", resource.Source);

                    var unsupported = resource.Properties.FirstOrDefault(property => property.Name != "Color");
                    if (unsupported is not null)
                        throw new WclException(
                            $"Property '{unsupported.Name}' is not supported on SolidColorBrush resources.",
                            unsupported.Source);

                    var color = resource.FindProperty("Color");
                    if (color is null || string.IsNullOrWhiteSpace(color.Value))
                        throw new WclException("SolidColorBrush resources require a non-empty Color property.", resource.Source);
                    if (color.StaticResourceReference is not null)
                        throw new WclException("A SolidColorBrush Color cannot itself use StaticResource in this subset.", color.Source);

                    _ = ParseBrush(color.Value.Trim(), color.Source);
                    value = new WclSolidColorBrush(color.Value.Trim());
                    break;
                }
                case "Boolean":
                {
                    if (!string.Equals(resource.NamespaceUri, "http://schemas.microsoft.com/winfx/2006/xaml", StringComparison.Ordinal))
                        throw new WclException("Boolean resources must use the XAML language namespace (x:Boolean).", resource.Source);
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("Boolean resources cannot contain child or property elements.", resource.Source);
                    if (resource.Properties.Any(property => property.Name != "Value"))
                        throw new WclException("Boolean resources support only inline Boolean text.", resource.Source);
                    var boolean = resource.FindProperty("Value");
                    if (boolean is null || string.IsNullOrWhiteSpace(boolean.Value))
                        throw new WclException("Boolean resources require a non-empty Boolean value.", resource.Source);
                    if (boolean.StaticResourceReference is not null)
                        throw new WclException("A Boolean resource cannot itself use StaticResource in this subset.", boolean.Source);
                    if (!bool.TryParse(boolean.Value.Trim(), out var parsed))
                        throw new WclException($"Invalid Boolean resource value '{boolean.Value}'.", boolean.Source);
                    value = parsed;
                    break;
                }
                case "Double":
                {
                    if (!string.Equals(resource.NamespaceUri, "http://schemas.microsoft.com/winfx/2006/xaml", StringComparison.Ordinal))
                        throw new WclException("Double resources must use the XAML language namespace (x:Double).", resource.Source);
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("Double resources cannot contain child or property elements.", resource.Source);
                    if (resource.Properties.Any(property => property.Name != "Value"))
                        throw new WclException("Double resources support only inline numeric text.", resource.Source);
                    var number = resource.FindProperty("Value");
                    if (number is null || string.IsNullOrWhiteSpace(number.Value))
                        throw new WclException("Double resources require a non-empty numeric value.", resource.Source);
                    if (number.StaticResourceReference is not null)
                        throw new WclException("A Double resource cannot itself use StaticResource in this subset.", number.Source);
                    if (!double.TryParse(number.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                        !double.IsFinite(parsed))
                        throw new WclException($"Invalid Double resource value '{number.Value}'. Values must be finite.", number.Source);
                    value = parsed;
                    break;
                }
                case "Thickness":
                {
                    if (resource.Children.Count != 0 || resource.PropertyElements.Count != 0)
                        throw new WclException("Thickness resources cannot contain child or property elements.", resource.Source);

                    var unsupported = resource.Properties.FirstOrDefault(property => property.Name != "Value");
                    if (unsupported is not null)
                        throw new WclException(
                            $"Property '{unsupported.Name}' is not supported on Thickness resources.",
                            unsupported.Source);

                    var thickness = resource.FindProperty("Value");
                    if (thickness is null || string.IsNullOrWhiteSpace(thickness.Value))
                        throw new WclException("Thickness resources require a non-empty text value.", resource.Source);
                    if (thickness.StaticResourceReference is not null)
                        throw new WclException("A Thickness value cannot itself use StaticResource in this subset.", thickness.Source);

                    try
                    {
                        value = ParseRuntimeThickness(thickness.Value.Trim(), thickness.Source);
                    }
                    catch (WclException) { throw; }
                    catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
                    {
                        throw new WclException(
                            $"Invalid Thickness resource value '{thickness.Value}'.",
                            thickness.Source,
                            exception);
                    }
                    if (value is WclThickness parsedThickness && !parsedThickness.IsValid)
                        throw new WclException("Thickness resource values must be valid and non-negative.", thickness.Source);
                    break;
                }
                default:
                    throw new WclException(
                        $"Resource type '{resource.TypeName}' is not supported. The current allow-list contains x:String, x:Int32, SolidColorBrush, Thickness, x:Boolean and x:Double.",
                        resource.Source);
            }

            try
            {
                dictionary.Add(resource.ResourceKey!, value);
            }
            catch (ArgumentException exception)
            {
                throw new WclException(
                    $"Resource key '{resource.ResourceKey}' is declared more than once in this dictionary.",
                    resource.Source,
                    exception);
            }
            entries.Add(new KeyValuePair<string, object>(resource.ResourceKey!, value));
        }

        return new ResourceScope(dictionary, entries);
    }

    private bool TryQueueDynamicResource(FrameworkElement runtimeElement, WclProperty property)
    {
        if (property.DynamicResourceReference is not { } reference)
            return false;

        var key = reference.Key;
        switch (property.Name)
        {
            case "Background":
            case "Foreground":
            {
                var isBackground = property.Name == "Background";
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclSolidColorBrush>(key, brush =>
                {
                    var native = WclAvaloniaControlSync.GetNativeContent(runtimeElement)
                        ?? throw new WclException($"No Avalonia control is registered for '{runtimeElement.GetType().Name}'.", property.Source);
                    var parsed = ParseBrushResourceValue(brush, property.Name, property.Source);
                    if (isBackground) SetBackground(native, parsed, property.Source);
                    else SetForeground(native, parsed, property.Source);
                }, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            }
            case "Content" when runtimeElement is WclContentPresenter contentPresenter:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<object>(
                    key, value => contentPresenter.Content = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "Padding":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclThickness>(
                    key, value => runtimeElement.Padding = ValidateThicknessResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "AcceptsReturn" when runtimeElement is Wcl.Runtime.WclTextBox acceptsReturnTextBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => acceptsReturnTextBox.AcceptsReturn = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "FontSize" when runtimeElement is WclTextBlock fontSizeTextBlock:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<double>(
                    key, value => fontSizeTextBlock.FontSize = ValidateTextBlockFontSize(value, property.Source),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "FontWeight" when runtimeElement is WclTextBlock fontWeightTextBlock:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<string>(
                    key, value => fontWeightTextBlock.FontWeight = ParseStyleEnum<WclFontWeight>(value),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "LineHeight" when runtimeElement is WclTextBlock lineHeightTextBlock:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<double>(
                    key, value => lineHeightTextBlock.LineHeight = ValidateTextBlockLineHeight(value, property.Source),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "TextWrapping" when runtimeElement is Wcl.Runtime.WclTextBox wrappingTextBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclTextWrapping>(
                    key, value => wrappingTextBox.TextWrapping = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "PlaceholderText" when runtimeElement is Wcl.Runtime.WclTextBox textBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<string>(
                    key, value => textBox.PlaceholderText = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "IsReadOnly" when runtimeElement is Wcl.Runtime.WclTextBox readOnlyTextBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => readOnlyTextBox.IsReadOnly = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "MaxLength" when runtimeElement is Wcl.Runtime.WclTextBox maxLengthTextBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<int>(
                    key, value => maxLengthTextBox.MaxLength = ParseTextBoxMaxLength(value, property.Source),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "IsChecked" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => checkBox.IsChecked = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "SelectedIndex" when runtimeElement is Wcl.Runtime.WclComboBox comboBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<int>(
                    key, value => comboBox.SelectedIndex = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "SelectedIndex" when runtimeElement is Wcl.Runtime.WclListView listView:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<int>(
                    key, value => listView.SelectedIndex = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "IsThreeState" when runtimeElement is Wcl.Runtime.WclCheckBox checkBox:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => checkBox.IsThreeState = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "BringIntoViewOnFocusChange" when runtimeElement is Wcl.Runtime.WclScrollViewer scrollViewer:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => scrollViewer.BringIntoViewOnFocusChange = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "AllowAutoHide" when runtimeElement is Wcl.Runtime.WclScrollViewer autoHideScrollViewer:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(
                    key, value => autoHideScrollViewer.AllowAutoHide = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "HorizontalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer horizontalScrollViewer:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclScrollBarVisibility>(
                    key, value => horizontalScrollViewer.HorizontalScrollBarVisibility = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "VerticalScrollBarVisibility" when runtimeElement is Wcl.Runtime.WclScrollViewer verticalScrollViewer:
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclScrollBarVisibility>(
                    key, value => verticalScrollViewer.VerticalScrollBarVisibility = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "RenderTransform":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclTransform>(
                    key, value => runtimeElement.RenderTransform =
                        ValidateTransformResourceValue(value, property.Name, property.Source),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "RenderTransformOrigin":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclPoint>(
                    key, value => runtimeElement.RenderTransformOrigin = ValidatePointResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "Margin":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<WclThickness>(key,
                    value => runtimeElement.Margin = ValidateThicknessResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "Width":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<double>(key,
                    value => runtimeElement.Width = ValidateNumericResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "Height":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<double>(key,
                    value => runtimeElement.Height = ValidateNumericResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "Opacity":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<double>(key,
                    value => runtimeElement.Opacity = ValidateNumericResourceValue(value, property),
                    runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "IsHitTestVisible":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(key, value => runtimeElement.IsHitTestVisible = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            case "ClipToBounds":
                pendingDynamicResourceBindings.Add(() => runtimeElement.BindDynamicResource<bool>(key, value => runtimeElement.ClipToBounds = value, runtimeDispatcher, diagnosticSink, property.Source.ToString()));
                return true;
            default:
                throw new WclException(
                    $"DynamicResource is currently supported only for Background, Foreground, Content, Padding, PlaceholderText, AcceptsReturn, TextWrapping, FontSize, FontWeight, LineHeight, IsReadOnly, MaxLength, IsChecked, SelectedIndex, IsThreeState, HorizontalScrollBarVisibility, VerticalScrollBarVisibility, BringIntoViewOnFocusChange, AllowAutoHide, Margin, Width, Height, Opacity, IsHitTestVisible and ClipToBounds, not '{property.Name}'.",
                    property.Source);
        }
    }

    private double ParseDoubleProperty(WclProperty property)
    {
        if (property.StaticResourceReference is null)
        {
            if (!double.TryParse(property.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ||
                !double.IsFinite(parsed))
                throw new WclException($"Invalid numeric value '{property.Value}' for '{property.Name}'.", property.Source);
            if (property.Name == "Opacity" && !IsValidOpacity(parsed))
                throw new WclException("Opacity must be finite and between zero and one.", property.Source);
            return parsed;
        }

        if (ResolveResourceValue(property) is not double number)
            throw new WclException(
                $"StaticResource '{property.StaticResourceReference.Key}' has a value type that is not Double, but property '{property.Name}' requires Double.",
                property.Source);
        return ValidateNumericResourceValue(number, property);
    }

    private static double ValidateNumericResourceValue(double number, WclProperty property)
    {
        if (!double.IsFinite(number))
            throw new WclException(
                $"Resource value for '{property.Name}' must contain a finite Double value.",
                property.Source);
        if ((property.Name is "Width" or "Height" or "Spacing") && number < 0)
            throw new WclException(
                $"Resource value for '{property.Name}' must be non-negative.",
                property.Source);
        if (property.Name == "Opacity" && !IsValidOpacity(number))
            throw new WclException(
                "Opacity resource values must be between zero and one.",
                property.Source);
        return number;
    }

    private static WclThickness ValidateThicknessResourceValue(WclThickness value, WclProperty property)
    {
        if (!value.IsValid)
            throw new WclException(
                $"Resource value for '{property.Name}' must contain finite, non-negative Thickness sides and finite horizontal / vertical totals.",
                property.Source);
        return value;
    }

    private static WclTransform ValidateTransformResourceValue(
        WclTransform value,
        string propertyName,
        WclSourceLocation source)
    {
        switch (value)
        {
            case WclTranslateTransform:
            case WclScaleTransform:
            case WclRotateTransform:
                break;
            case WclTransformGroup group:
                foreach (var child in group.Children)
                    ValidateTransformResourceValue(child, propertyName, source);
                break;
            default:
                throw new WclException(
                    $"Resource value for '{propertyName}' contains unsupported transform type '{value.GetType().Name}'. Supported types are TranslateTransform, ScaleTransform, RotateTransform and TransformGroup.",
                    source);
        }
        return value;
    }

    private static WclPoint ValidatePointResourceValue(WclPoint value, WclProperty property) =>
        ValidatePointResourceValue(value, property.Name, property.Source);

    private static WclPoint ValidatePointResourceValue(
        WclPoint value,
        string propertyName,
        WclSourceLocation source)
    {
        if (!double.IsFinite(value.X) || !double.IsFinite(value.Y))
            throw new WclException(
                $"Resource value for '{propertyName}' must contain finite Point coordinates.",
                source);
        return value;
    }

    private double ParseSizeProperty(WclProperty property)
    {
        if (property.StaticResourceReference is null)
            return ParseSize(property.Value.Trim());

        return ParseDoubleProperty(property);
    }

    private object ResolveResourceValue(WclProperty property)
    {
        var key = property.StaticResourceReference?.Key
            ?? throw new ArgumentException("The property does not contain a StaticResource reference.", nameof(property));
        return ResolveResourceValue(key, property.Source);
    }

    private object ResolveResourceValue(string key, WclSourceLocation source) =>
        ResolveResourceValue(key, source, localResources: null);

    private object ResolveResourceValue(string key, WclSourceLocation source, WclResourceDictionary? localResources)
    {
        if (localResources?.TryGetValue(key, out var localValue) == true)
            return localValue!;
        foreach (var scope in resourceScopes)
        {
            if (scope.TryGetValue(key, out var value))
                return value!;
        }

        throw new WclException(
            $"StaticResource '{key}' was not found in the current element or any parent resource scope.",
            source);
    }

    private IBrush ParseBrushProperty(WclProperty property)
    {
        if (property.StaticResourceReference is null)
            return ParseBrush(property.Value.Trim(), property.Source);

        var resource = ResolveResourceValue(property);
        if (resource is not WclSolidColorBrush solidColorBrush)
        {
            var actualType = resource.GetType().Name;
            throw new WclException(
                $"StaticResource '{property.StaticResourceReference.Key}' has type '{actualType}', but property '{property.Name}' requires a brush.",
                property.Source);
        }
        return ParseBrushResourceValue(solidColorBrush, property.Name, property.Source);
    }

    private static IBrush ParseBrushResourceValue(
        WclSolidColorBrush brush,
        string propertyName,
        WclSourceLocation source)
    {
        if (string.IsNullOrWhiteSpace(brush.Color))
            throw new WclException(
                $"Resource value for '{propertyName}' must contain a non-empty brush color.",
                source);
        return ParseBrush(brush.Color.Trim(), source);
    }

    private WclThickness ParseRuntimeThicknessProperty(WclProperty property)
    {
        if (property.StaticResourceReference is null)
            return ParseRuntimeThickness(property.Value.Trim(), property.Source);

        if (ResolveResourceValue(property) is not WclThickness thickness)
            throw new WclException(
                $"StaticResource '{property.StaticResourceReference.Key}' has a value type that is not Thickness, but property '{property.Name}' requires Thickness.",
                property.Source);
        if (!thickness.IsValid)
            throw new WclException(
                $"StaticResource '{property.StaticResourceReference.Key}' contains an invalid Thickness value.",
                property.Source);
        return thickness;
    }

    private Thickness ParseThicknessProperty(WclProperty property)
    {
        if (property.StaticResourceReference is null)
            return ParseThickness(property.Value.Trim(), property.Source);

        var thickness = ParseRuntimeThicknessProperty(property);
        return new Thickness(thickness.Left, thickness.Top, thickness.Right, thickness.Bottom);
    }

    private static void EnsureStaticResourcePropertySupported(WclProperty property)
    {
        if (property.StaticResourceReference is not null &&
            property.Name is not ("Background" or "Foreground" or "Content" or "Padding" or "PlaceholderText" or "AcceptsReturn" or "TextWrapping" or "IsReadOnly" or "MaxLength" or "IsChecked" or "SelectedIndex" or "IsThreeState" or "HorizontalScrollBarVisibility" or "VerticalScrollBarVisibility" or "BringIntoViewOnFocusChange" or "AllowAutoHide" or "FocusManager.IsFocusScope" or "Margin" or "Width" or "Height" or "Opacity" or "Spacing" or "FontSize" or "FontWeight" or "LineHeight" or "RenderTransform" or "RenderTransformOrigin" or "Style"))
        {
            throw new WclException(
                $"StaticResource is currently supported only for Background, Foreground, Padding, PlaceholderText, AcceptsReturn, TextWrapping, IsReadOnly, MaxLength, IsChecked, SelectedIndex, IsThreeState, HorizontalScrollBarVisibility, VerticalScrollBarVisibility, BringIntoViewOnFocusChange, AllowAutoHide, Margin, Width, Height, Opacity, Spacing, FontSize, FontWeight and LineHeight, or Style, not '{property.Name}'.",
                property.Source);
        }
    }

    private static IBrush ParseBrush(string value, WclSourceLocation source)
    {
        try
        {
            return Brush.Parse(value);
        }
        catch (Exception exception) when (
            exception is FormatException or ArgumentException)
        {
            throw new WclException($"Invalid color or brush '{value}'.", source, exception);
        }
    }

    private static double ParseSize(string value)
    {
        if (string.Equals(value, "Auto", StringComparison.OrdinalIgnoreCase))
            return double.NaN;

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) ||
            !double.IsFinite(size) || size < 0)
            throw new FormatException("Size must be Auto or a finite non-negative number.");
        return size;
    }

    private static double ParseNonNegativeFiniteMetric(string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var metric) ||
            !double.IsFinite(metric) || metric < 0)
            throw new FormatException("Value must be a finite non-negative number.");
        return metric;
    }

    private static FontWeight ToAvaloniaFontWeight(WclFontWeight weight) => weight switch
    {
        WclFontWeight.Normal => FontWeight.Normal,
        WclFontWeight.Medium => FontWeight.Medium,
        WclFontWeight.SemiBold => FontWeight.SemiBold,
        WclFontWeight.Bold => FontWeight.Bold,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Unsupported WCL font weight.")
    };

    private static double ParseOpacity(string value)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var opacity) ||
            !IsValidOpacity(opacity))
            throw new FormatException("Opacity must be finite and between zero and one.");
        return opacity;
    }

    private static bool IsValidOpacity(double value) =>
        double.IsFinite(value) && value is >= 0 and <= 1;

    private static Thickness ParseThickness(string value, WclSourceLocation source)
    {
        var pieces = value.Split(
            new[] { ',', ' ' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var numbers = pieces
            .Select(piece => double.Parse(piece, NumberStyles.Float, CultureInfo.InvariantCulture))
            .ToArray();

        var thickness = numbers.Length switch
        {
            1 => new Thickness(numbers[0]),
            2 => new Thickness(numbers[0], numbers[1]),
            4 => new Thickness(numbers[0], numbers[1], numbers[2], numbers[3]),
            _ => throw new WclException(
                $"Thickness '{value}' must contain 1, 2, or 4 numbers.",
                source)
        };

        var runtimeThickness = new WclThickness(
            thickness.Left, thickness.Top, thickness.Right, thickness.Bottom);
        if (!runtimeThickness.IsValid)
            throw new FormatException("Thickness values and their horizontal/vertical totals must be finite and non-negative.");
        return thickness;
    }
    private static void VerifyAvaloniaUiThread()
    {
        if (!Dispatcher.UIThread.CheckAccess())
            throw new InvalidOperationException(
                "WCL XAML must be materialized on the Avalonia UI thread that will own the resulting Runtime tree.");
    }

    private sealed class AvaloniaWclDispatcher : IWclDispatcher
    {
        public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

        public void Post(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            Dispatcher.UIThread.Post(action);
        }
    }

}
