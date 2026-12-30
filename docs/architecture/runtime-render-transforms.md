# Runtime render transforms

WCL Runtime exposes an optional `FrameworkElement.RenderTransform` value. It is
render-only: it does not change `Measure`, `Arrange`, or layout slots. WCL does
not currently maintain an independent hit-test geometry engine; native pointer
hit testing is delegated to Avalonia, and transformed input parity still needs
integration verification.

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
`TransformGroup` and `RenderTransformOrigin` are supported in the next implementation slice described below.

The Runtime stores backend-neutral immutable transform descriptions. The
Avalonia adapter maps them to Avalonia media transforms when synchronizing a
native control. The property is registered as a Runtime dependency property
and changes raise the regular presentation-state notification.

The current automated coverage verifies XAML materialization and native
Avalonia transform values. Pixel-level rendering and transformed pointer
targeting still need separate Skia/headless integration verification. Runtime
transform values are immutable and validated at construction; see
[Runtime invariants](runtime-invariants.md).


## Composition and origin

`TransformGroup` accepts one or more transform child elements, preserving their
declaration order. Groups may be nested up to 32 levels. `RenderTransformOrigin`
accepts a pair of finite normalized coordinates in the form `x,y`; `(0,0)` is
the top-left and `(1,1)` the bottom-right. The default is `(0.5,0.5)`. The
Avalonia adapter maps the group to an Avalonia `TransformGroup` and the origin
to a relative `RenderTransformOrigin`. Values outside the 0–1 range are not
clamped, matching relative-origin semantics.

Transform values and origin are currently literal-only. Bindings, resources,
style setters, and animated transforms remain unsupported.
