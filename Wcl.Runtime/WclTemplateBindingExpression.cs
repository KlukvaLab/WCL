namespace Wcl.Runtime;

/// <summary>A one-way, allow-listed binding from a templated control to its template visual.</summary>
public sealed class WclTemplateBindingExpression : IDisposable
{
    private readonly WclControl _source;
    private readonly FrameworkElement _target;
    private readonly Func<object?> _read;
    private readonly Action<object?> _apply;
    private bool _disposed;

    private WclTemplateBindingExpression(
        WclControl source,
        FrameworkElement target,
        Func<object?> read,
        Action<object?> apply)
    {
        _source = source;
        _target = target;
        _read = read;
        _apply = apply;
    }

    private void Initialize()
    {
        if (_disposed) return;

        try
        {
            _source.StateChanged += OnSourceChanged;
            UpdateTarget();
        }
        catch
        {
            // Initial apply may invoke application code that fails or re-enters
            // DisposeBindings. The expression is already registered with its target,
            // so the normal idempotent cleanup releases every subscription.
            Dispose();
            throw;
        }
    }

    public static WclTemplateBindingExpression Bind(
        WclControl source, FrameworkElement target, string path, Action<object?> apply)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        source.VerifyAccess();
        target.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(apply);

        Func<object?> read = path switch
        {
            nameof(WclContentPresenter.Content) => () => source.Content,
            nameof(WclCheckBox.IsChecked) when source is WclCheckBox checkBox => () => checkBox.IsChecked,
            nameof(WclCheckBox.IsThreeState) when source is WclCheckBox checkBox => () => checkBox.IsThreeState,
            nameof(FrameworkElement.Padding) => () => source.Padding,
            nameof(FrameworkElement.RenderTransform) => () => source.RenderTransform,
            nameof(FrameworkElement.RenderTransformOrigin) => () => source.RenderTransformOrigin,
            nameof(FrameworkElement.Width) => () => source.Width,
            nameof(FrameworkElement.Height) => () => source.Height,
            nameof(FrameworkElement.Margin) => () => source.Margin,
            nameof(FrameworkElement.HorizontalAlignment) => () => source.HorizontalAlignment,
            nameof(FrameworkElement.VerticalAlignment) => () => source.VerticalAlignment,
            nameof(FrameworkElement.Visibility) => () => source.Visibility,
            nameof(FrameworkElement.IsEnabled) => () => source.IsEnabled,
            nameof(FrameworkElement.IsHitTestVisible) => () => source.IsHitTestVisible,
            nameof(FrameworkElement.ClipToBounds) => () => source.ClipToBounds,
            nameof(FrameworkElement.Opacity) => () => source.Opacity,
            nameof(FrameworkElement.Focusable) => () => source.Focusable,
            nameof(FrameworkElement.TabIndex) => () => source.TabIndex,
            "AccessKeyManager.AccessKey" => () => WclAccessKeyManager.GetAccessKey(source),
            "AutomationProperties.Name" => () => source.AutomationName,
            "AutomationProperties.HelpText" => () => source.AutomationHelpText,
            "AutomationProperties.AutomationId" => () => source.AutomationId,
            _ => throw new ArgumentException(
                $"TemplateBinding to '{path}' is not supported in this WCL subset.", nameof(path))
        };

        var expression = new WclTemplateBindingExpression(source, target, read, apply);
        target.RegisterBinding(expression);
        expression.Initialize();
        return expression;
    }

    public void Dispose()
    {
        _source.VerifyAccess();
        _target.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        _source.StateChanged -= OnSourceChanged;
        _target.UnregisterBinding(this);
    }

    private void OnSourceChanged(object? sender, EventArgs args)
    {
        try
        {
            UpdateTarget();
        }
        catch (Exception)
        {
            // Template targets may execute application-defined callbacks. A failed
            // live apply must not escape through the source control's property setter;
            // keep the expression subscribed so a later valid value can recover it.
        }
    }

    private void UpdateTarget()
    {
        if (!_disposed) _apply(_read());
    }
}
