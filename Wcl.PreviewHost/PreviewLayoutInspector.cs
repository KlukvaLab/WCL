using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Wcl.PreviewHost;

/// <summary>PreviewHost-only visual-tree bounds and layout inspector, toggled with F12.</summary>
internal sealed class PreviewLayoutInspector
{
    private readonly Window _window;
    private readonly Control _content;
    private readonly Canvas _outlines = new() { IsHitTestVisible = false };
    private readonly Border _detailsSurface;
    private readonly TextBlock _details;
    private readonly List<(Control Target, Border Outline)> _entries = new();
    private OverlayLayer? _overlayLayer;
    private bool _enabled;
    private bool _closed;

    private PreviewLayoutInspector(Window window)
    {
        _window = window;
        _content = window.Content as Control
            ?? throw new InvalidOperationException("Preview window content must be a Control.");
        _details = new TextBlock
        {
            Foreground = Brushes.White,
            FontFamily = new FontFamily("monospace"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        };
        _detailsSurface = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(232, 24, 28, 36)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 110, 170, 240)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
            Margin = new Thickness(8),
            MaxWidth = 560,
            Child = _details,
            IsVisible = false,
            IsHitTestVisible = false
        };

        // Never replace Window.Content. WclRenderPresenter uses that identity to
        // distinguish the viewport root from nested presenters during Measure/Arrange.
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        window.PointerMoved += OnPointerMoved;
        window.LayoutUpdated += OnLayoutUpdated;
        window.SizeChanged += OnWindowSizeChanged;
        window.Opened += OnWindowOpened;
        window.Closed += OnWindowClosed;
    }

    public static PreviewLayoutInspector Attach(Window window) => new(window);

    internal bool IsEnabled => _enabled;
    internal int OutlineCount => _entries.Count;
    internal string DescribeForTesting(Control control) => Describe(control, default);

    internal void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        _outlines.IsVisible = enabled;
        _detailsSurface.IsVisible = enabled;
        if (enabled)
        {
            RefreshOutlines();
            PositionDetailsSurface();
        }
        else
            _details.Text = string.Empty;
    }

    private void OnWindowOpened(object? sender, EventArgs args)
    {
        AttachOverlayLayer();
    }

    private void AttachOverlayLayer()
    {
        if (_closed || _overlayLayer is not null)
            return;

        _overlayLayer = OverlayLayer.GetOverlayLayer(_window);
        if (_overlayLayer is null)
            return;

        _overlayLayer.Children.Add(_outlines);
        _overlayLayer.Children.Add(_detailsSurface);
        _outlines.IsVisible = _enabled;
        _detailsSurface.IsVisible = _enabled;
        if (_enabled)
            RefreshOutlines();
    }

    private void OnWindowClosed(object? sender, EventArgs args)
    {
        _closed = true;
        _window.Opened -= OnWindowOpened;
        _window.Closed -= OnWindowClosed;
        _window.PointerMoved -= OnPointerMoved;
        _window.LayoutUpdated -= OnLayoutUpdated;
        _window.SizeChanged -= OnWindowSizeChanged;
        if (_overlayLayer is not null)
        {
            _overlayLayer.Children.Remove(_outlines);
            _overlayLayer.Children.Remove(_detailsSurface);
            _overlayLayer = null;
        }
        _entries.Clear();
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.F12)
            return;

        SetEnabled(!_enabled);
        args.Handled = true;
    }

    private void OnLayoutUpdated(object? sender, EventArgs args)
    {
        // Retry only on a real layout pass. Never continuously enqueue dispatcher
        // work if a custom/headless Window template does not expose an OverlayLayer.
        if (_overlayLayer is null && !_closed)
            AttachOverlayLayer();
        if (_enabled)
            RefreshOutlines();
    }

    private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        if (_enabled)
        {
            RefreshOutlines();
            PositionDetailsSurface();
        }
    }

    private void RefreshOutlines()
    {
        var layer = _overlayLayer;
        if (!_enabled || layer is null || _closed)
            return;

        var controls = _content.GetVisualDescendants().OfType<Control>()
            .Prepend(_content)
            .Where(control => control.IsVisible && control.Bounds.Width > 0 && control.Bounds.Height > 0)
            .ToArray();

        if (controls.Length == _entries.Count && controls.Select((control, index) => ReferenceEquals(control, _entries[index].Target)).All(match => match))
        {
            foreach (var (target, outline) in _entries)
                PositionOutline(target, outline);
            return;
        }

        _outlines.Children.Clear();
        _entries.Clear();
        foreach (var control in controls)
        {
            var outline = new Border
            {
                BorderBrush = new SolidColorBrush(GetOutlineColor(control)),
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                IsHitTestVisible = false
            };
            _outlines.Children.Add(outline);
            _entries.Add((control, outline));
            PositionOutline(control, outline);
        }
    }

    private void PositionOutline(Control target, Border outline)
    {
        if (_overlayLayer is not { } layer)
            return;

        var origin = target.TranslatePoint(new Point(0, 0), layer);
        if (origin is null)
        {
            outline.IsVisible = false;
            return;
        }

        if (!outline.IsVisible)
            outline.IsVisible = true;
        if (!Canvas.GetLeft(outline).Equals(origin.Value.X))
            Canvas.SetLeft(outline, origin.Value.X);
        if (!Canvas.GetTop(outline).Equals(origin.Value.Y))
            Canvas.SetTop(outline, origin.Value.Y);
        if (!outline.Width.Equals(target.Bounds.Width))
            outline.Width = target.Bounds.Width;
        if (!outline.Height.Equals(target.Bounds.Height))
            outline.Height = target.Bounds.Height;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs args)
    {
        if (!_enabled || _overlayLayer is not { } layer)
            return;

        var point = args.GetPosition(layer);
        var hit = _entries
            .Where(entry => entry.Target.IsVisible)
            .Where(entry =>
            {
                var origin = entry.Target.TranslatePoint(new Point(0, 0), layer);
                return origin is not null && new Rect(origin.Value, entry.Target.Bounds.Size).Contains(point);
            })
            .OrderByDescending(entry => GetVisualDepth(entry.Target))
            .FirstOrDefault();

        _details.Text = hit.Target is null
            ? "No control under pointer"
            : Describe(hit.Target, point);
        PositionDetailsSurface();
    }

    private void PositionDetailsSurface()
    {
        if (_overlayLayer is not { } layer || !_enabled)
            return;

        var availableWidth = Math.Max(0, Math.Min(560, layer.Bounds.Width - 16));
        if (!_detailsSurface.Width.Equals(availableWidth))
            _detailsSurface.Width = availableWidth;
        _detailsSurface.Measure(new Size(availableWidth, double.PositiveInfinity));
        var left = 8d;
        var top = Math.Max(8, layer.Bounds.Height - _detailsSurface.DesiredSize.Height - 8);
        if (!Canvas.GetLeft(_detailsSurface).Equals(left))
            Canvas.SetLeft(_detailsSurface, left);
        if (!Canvas.GetTop(_detailsSurface).Equals(top))
            Canvas.SetTop(_detailsSurface, top);
    }

    private string Describe(Control control, Point layerPoint)
    {
        var origin = _overlayLayer is { } layer
            ? control.TranslatePoint(new Point(0, 0), layer) ?? default
            : default;
        // Both values are already in the overlay layer's coordinate system, so this
        // subtraction gives stable local coordinates without a second transform.
        var local = new Point(layerPoint.X - origin.X, layerPoint.Y - origin.Y);
        var parent = control.GetVisualParent();
        var builder = new StringBuilder();
        builder.AppendLine(control.GetType().FullName);
        builder.AppendLine($"Name: {(string.IsNullOrWhiteSpace(control.Name) ? "(none)" : control.Name)}");
        builder.AppendLine($"Bounds: X={origin.X:0.##}, Y={origin.Y:0.##}, W={control.Bounds.Width:0.##}, H={control.Bounds.Height:0.##}");
        builder.AppendLine($"Pointer local: X={local.X:0.##}, Y={local.Y:0.##}");
        builder.AppendLine($"DesiredSize: {control.DesiredSize.Width:0.##} × {control.DesiredSize.Height:0.##}");
        builder.AppendLine($"Width / Height: {FormatDimension(control.Width)} / {FormatDimension(control.Height)}");
        builder.AppendLine($"MinSize: {control.MinWidth:0.##} × {control.MinHeight:0.##}; MaxSize: {FormatDimension(control.MaxWidth)} × {FormatDimension(control.MaxHeight)}");
        builder.AppendLine($"Margin: {control.Margin}");
        if (control is TemplatedControl templated)
            builder.AppendLine($"Padding: {templated.Padding}");
        builder.AppendLine($"Parent: {parent?.GetType().Name ?? "(none)"}");
        if (control.Classes.Count > 0)
            builder.AppendLine($"Classes: {string.Join(' ', control.Classes)}");
        builder.Append($"Visible / Enabled: {control.IsVisible} / {control.IsEffectivelyEnabled}");
        return builder.ToString();
    }

    private static string FormatDimension(double value) =>
        double.IsNaN(value) ? "Auto" : double.IsPositiveInfinity(value) ? "∞" : value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static int GetVisualDepth(Visual visual)
    {
        var depth = 0;
        for (var parent = visual.GetVisualParent(); parent is not null; parent = parent.GetVisualParent())
            depth++;
        return depth;
    }

    private static Color GetOutlineColor(Control control)
    {
        if (!control.IsEffectivelyEnabled)
            return Color.FromRgb(235, 90, 90);
        return control is TemplatedControl
            ? Color.FromRgb(65, 190, 245)
            : Color.FromRgb(245, 180, 65);
    }
}
