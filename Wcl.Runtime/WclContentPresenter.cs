using System.Runtime.ExceptionServices;

namespace Wcl.Runtime;

/// <summary>A backend-neutral factory for a templated control's visual tree.</summary>
public sealed class WclControlTemplate
{
    private readonly Func<WclControl, UIElement> _factory;

    public WclControlTemplate(Func<WclControl, UIElement> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    public UIElement Build(WclControl templatedParent)
    {
        ArgumentNullException.ThrowIfNull(templatedParent);
        templatedParent.VerifyAccess();
        using var guard = WclTemplateBuildGuard.Enter(this);
        var root = _factory(templatedParent);
        return root ?? throw new WclTemplateValidationException(new WclRuntimeDiagnostic(
            WclRuntimeDiagnosticCodes.MissingTemplateRoot,
            WclDiagnosticSeverity.Error,
            "A WCL control template must return a visual element."));
    }
}

/// <summary>A reusable backend-neutral factory for turning a data item into a visual element.</summary>
public sealed class WclDataTemplate
{
    private readonly Func<object?, UIElement> _factory;

    /// <summary>Creates a template from a factory that receives the content item.</summary>
    public WclDataTemplate(Func<object?, UIElement> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
    }

    /// <summary>Creates one visual instance for the supplied content item.</summary>
    public UIElement Build(object? content)
    {
        using var guard = WclTemplateBuildGuard.Enter(this);
        return _factory(content) ?? throw new InvalidOperationException("A WCL data template must return a visual element.");
    }
}

/// <summary>Presents arbitrary data or a visual element through an optional data template.</summary>
public class WclContentPresenter : FrameworkElement
{
    /// <summary>Identifies the data or visual content value.</summary>
    public static readonly DependencyProperty<object?> ContentProperty =
        DependencyProperty<object?>.Register<WclContentPresenter>(
            nameof(Content), new PropertyMetadata<object?>(null, propertyChanged: OnContentChanged));

    /// <summary>Identifies the optional data template used to create the presented visual.</summary>
    public static readonly DependencyProperty<WclDataTemplate?> ContentTemplateProperty =
        DependencyProperty<WclDataTemplate?>.Register<WclContentPresenter>(
            nameof(ContentTemplate), new PropertyMetadata<WclDataTemplate?>(null, propertyChanged: OnContentTemplateChanged));

    private UIElement? _presentedContent;
    private int _presentationGeneration;
    private bool _updatingPresentedContent;
    private bool _presentedContentUpdatePending;

    /// <summary>Gets or sets the arbitrary data item or direct visual content.</summary>
    public object? Content { get => GetValue(ContentProperty); set => SetValue(ContentProperty, value); }

    /// <summary>Gets or sets the optional template used to create the visual content.</summary>
    public WclDataTemplate? ContentTemplate
    {
        get => GetValue(ContentTemplateProperty);
        set => SetValue(ContentTemplateProperty, value);
    }

    /// <summary>Gets the visual element currently generated from Content and ContentTemplate.</summary>
    public UIElement? PresentedContent
    {
        get { VerifyAccess(); return _presentedContent; }
    }

    /// <inheritdoc />
    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        if (PresentedContent is not FrameworkElement child || child.Visibility == WclVisibility.Collapsed)
            return WclSize.Zero;

        child.Measure(availableSize);
        return child.DesiredSize;
    }

    /// <inheritdoc />
    protected override void ArrangeOverride(WclSize finalSize)
    {
        if (PresentedContent is not FrameworkElement child)
            return;

        child.Arrange(new WclRect(ContentRect.X, ContentRect.Y, finalSize.Width, finalSize.Height));
    }

    private static void OnContentChanged(DependencyObject target, object? oldValue, object? newValue) =>
        ((WclContentPresenter)target).OnContentChanged();

    protected virtual void OnContentChanged() => UpdatePresentedContent();

    private static void OnContentTemplateChanged(
        DependencyObject target, WclDataTemplate? oldValue, WclDataTemplate? newValue) =>
        ((WclContentPresenter)target).OnContentTemplateChanged();

    protected virtual void OnContentTemplateChanged() => UpdatePresentedContent();

    protected virtual UIElement? CreatePresentedContent() => ContentTemplate is not null
        ? ContentTemplate.Build(Content)
        : Content switch
        {
            null => null,
            UIElement visual => visual,
            _ => new WclTextBlock { Text = Content.ToString() ?? string.Empty }
        };

    protected void RefreshPresentedContent()
    {
        VerifyAccess();
        UpdatePresentedContent();
    }

    private void UpdatePresentedContent()
    {
        VerifyAccess();
        _presentationGeneration++;
        _presentedContentUpdatePending = true;
        if (_updatingPresentedContent) return;

        _updatingPresentedContent = true;
        ExceptionDispatchInfo? deferredFactoryFailure = null;
        try
        {
            var passes = 0;
            while (_presentedContentUpdatePending)
            {
                if (++passes > 32)
                    throw new InvalidOperationException("WCL presented content did not stabilize after 32 re-entrant updates.");

                _presentedContentUpdatePending = false;
                var generation = _presentationGeneration;
                UIElement? next;
                try
                {
                    next = CreatePresentedContent();
                }
                catch (Exception exception)
                {
                    if (generation != _presentationGeneration || _presentedContentUpdatePending)
                    {
                        deferredFactoryFailure ??= ExceptionDispatchInfo.Capture(exception);
                        continue;
                    }
                    throw;
                }

                // A factory can synchronously change Content / ContentTemplate / the
                // owning Control.Template. Its nested update is newer; discard this
                // candidate instead of publishing an obsolete visual tree.
                if (generation != _presentationGeneration || _presentedContentUpdatePending)
                {
                    DisposeAbandonedPresentedContent(next);
                    continue;
                }

                var previous = _presentedContent;
                if (!ReferenceEquals(previous, next))
                {
                    try
                    {
                        // The callback publishes _presentedContent before visual-parent
                        // notifications. Re-entrant requests are queued by this method,
                        // so ReplaceVisualChild always completes one structural mutation.
                        ReplaceVisualChild(previous, next, () =>
                        {
                            _presentedContent = next;
                            OnPresentedContentOwnershipChanged(previous, next);
                        });
                    }
                    catch
                    {
                        if (ReferenceEquals(_presentedContent, next))
                        {
                            if (previous is FrameworkElement committedPrevious)
                                committedPrevious.DisposeBindingsRecursively();
                        }
                        else
                        {
                            DisposeAbandonedPresentedContent(next);
                        }
                        throw;
                    }

                    if (previous is FrameworkElement previousContent)
                        previousContent.DisposeBindingsRecursively();
                }
                else
                {
                    OnPresentedContentOwnershipChanged(previous, next);
                }

                InvalidateMeasure();
                NotifyStateChanged();
                OnPresentedContentChanged(previous, next);
            }

            deferredFactoryFailure?.Throw();
        }
        finally
        {
            _updatingPresentedContent = false;
        }
    }

    private void DisposeAbandonedPresentedContent(UIElement? candidate)
    {
        OnPresentedContentAbandoned(candidate);
        if (candidate is FrameworkElement element &&
            !ReferenceEquals(candidate, _presentedContent) && candidate.Parent is null)
            element.DisposeBindingsRecursively();
    }

    internal virtual void OnPresentedContentAbandoned(UIElement? candidate) { }

    internal virtual void OnPresentedContentOwnershipChanged(UIElement? previous, UIElement? current) { }

    internal virtual void OnPresentedContentChanged(UIElement? previous, UIElement? current) { }
}


/// <summary>Detects recursive template factory invocation without relying on the call stack.</summary>
internal static class WclTemplateBuildGuard
{
    private const int MaximumBuildDepth = 128;
    private static readonly AsyncLocal<HashSet<object>?> ActiveTemplates = new();
    private static readonly AsyncLocal<int> BuildDepth = new();

    public static IDisposable Enter(object template)
    {
        var active = ActiveTemplates.Value ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (BuildDepth.Value >= MaximumBuildDepth || !active.Add(template))
            throw new InvalidOperationException("Recursive WCL template construction or maximum template depth exceeded.");
        BuildDepth.Value++;
        return new Scope(template, active);
    }

    private sealed class Scope(object template, HashSet<object> active) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            active.Remove(template);
            BuildDepth.Value--;
            if (BuildDepth.Value == 0) ActiveTemplates.Value = null;
        }
    }
}
