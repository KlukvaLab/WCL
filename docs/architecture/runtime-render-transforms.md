# Runtime render transforms

WCL Runtime exposes an optional `FrameworkElement.RenderTransform` value. It is
render-only: it does not change `Measure`, `Arrange`, layout slots, or hit-test
geometry maintained by the Runtime.

The initial supported XAML property-element forms are:

```xml
<Button Content="Move">
    <Button.RenderTransform>
        <TranslateTransform X="12" Y="-4" />
    </Button.RenderTransform>
</Button>
```

Supported transform objects:

- `TranslateTransform`: `X` and `Y`, defaulting to `0`.
- `ScaleTransform`: `ScaleX` and `ScaleY`, defaulting to `1`.
- `RotateTransform`: `Angle` in degrees, defaulting to `0`.

Values must be finite numeric literals. Exactly one transform object is
accepted in `RenderTransform`. Bindings, resources, nested transform objects,
`TransformGroup`, and `RenderTransformOrigin` are not implemented yet.

The Runtime stores backend-neutral immutable transform descriptions. The
Avalonia adapter maps them to Avalonia media transforms when synchronizing a
native control. The property is registered as a Runtime dependency property
and changes raise the regular presentation-state notification.

The current automated coverage verifies XAML materialization and the native
Avalonia transform values. Pixel-level rendering and hit-testing parity still
need separate Skia/headless visual verification.
