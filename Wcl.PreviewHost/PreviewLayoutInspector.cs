using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Wcl.PreviewHost;

/// <summary>PreviewHost-only visual-tree bounds and layout inspector, toggled with F12.</summary>
internal sealed class PreviewLayoutInspector
{
    private readonly Grid _host;
    private readonly Control _content;
    private readonly Canvas _outlines = new() { IsHitTestVisible = false };
    private readonly Border _detailsSurface;
    private readonly TextBlock _details;
    private readonly List<(Control Target, Border Outline)> _entries = new();
    private bool _enabled;

    private PreviewLayoutInspector(Window window)
    {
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
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8),
            MaxWidth = 560,
            Child = _details,
            IsVisible = false,
            IsHitTestVisible = false
        };
        _host = new Grid();
        _host.Children.Add(_content);
        _host.Children.Add(_outlines);
        _host.Children.Add(_detailsSurface);
        window.Content = _host;
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        window.PointerMoved += OnPointerMoved;
        window.LayoutUpdated += OnLayoutUpdated;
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
            RefreshOutlines();
        else
            _details.Text = string.Empty;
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
        if (_enabled)
            RefreshOutlines();
    }

    private void RefreshOutlines()
    {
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
        var origin = target.TranslatePoint(new Point(0, 0), _host);
        if (origin is null)
        {
            outline.IsVisible = false;
            return;
        }

        outline.IsVisible = true;
        Canvas.SetLeft(outline, origin.Value.X);
        Canvas.SetTop(outline, origin.Value.Y);
        outline.Width = target.Bounds.Width;
        outline.Height = target.Bounds.Height;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs args)
    {
        if (!_enabled)
            return;

        var point = args.GetPosition(_host);
        var hit = _entries
            .Where(entry => entry.Target.IsVisible)
            .Where(entry =>
            {
                var origin = entry.Target.TranslatePoint(new Point(0, 0), _host);
                return origin is not null && new Rect(origin.Value, entry.Target.Bounds.Size).Contains(point);
            })
            .OrderByDescending(entry => GetVisualDepth(entry.Target))
            .FirstOrDefault();

        if (hit.Target is null)
        {
            _details.Text = "No control under pointer";
            return;
        }

        _details.Text = Describe(hit.Target, point);
    }

    private string Describe(Control control, Point hostPoint)
    {
        var origin = control.TranslatePoint(new Point(0, 0), _host) ?? default;
        var local = _host.TranslatePoint(hostPoint, control) ?? default;
        var parent = control.GetVisualParent();
        var builder = new System.Text.StringBuilder();
        builder.AppendLine(control.GetType().FullName);
        builder.AppendLine($"Name: {(string.IsNullOrWhiteSpace(control.Name) ? "(none)" : control.Name)}");
        builder.AppendLine($"Bounds: X={origin.X:0.##}, Y={origin.Y:0.##}, W={control.Bounds.Width:0.##}, H={control.Bounds.Height:0.##}");
        builder.AppendLine($"Pointer local: X={local.X:0.##}, Y={local.Y:0.##}");
        builder.AppendLine($"DesiredSize: {control.DesiredSize.Width:0.##} × {control.DesiredSize.Height:0.##}");
        builder.AppendLine($"Width / Height: {control.Width:0.##} / {control.Height:0.##}");
        builder.AppendLine($"MinSize: {control.MinWidth:0.##} × {control.MinHeight:0.##}; MaxSize: {control.MaxWidth:0.##} × {control.MaxHeight:0.##}");
        builder.AppendLine($"Margin: {control.Margin}");
        if (control is TemplatedControl templated)
            builder.AppendLine($"Padding: {templated.Padding}");
        builder.AppendLine($"Parent: {parent?.GetType().Name ?? "(none)"}");
        if (control.Classes.Count > 0)
            builder.AppendLine($"Classes: {string.Join(' ', control.Classes)}");
        builder.Append($"Visible / Enabled: {control.IsVisible} / {control.IsEffectivelyEnabled}");
        return builder.ToString();
    }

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
