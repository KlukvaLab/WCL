# WCL Preview Host

Run the preview host with a sample XAML document from the repository root:

```bash
dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/VisualStates.xaml
```

Or, from this project directory:

```bash
dotnet run -- --xaml Samples/VisualStates.xaml
```

## Isolated Xephyr visual bench

Run the dedicated visual acceptance screen in a nested X11 server without replacing or restarting the current desktop session:

```bash
./scripts/run-xephyr-visual-bench.sh
```

The script starts Xephyr on `:93`, creates a temporary MIT-MAGIC-COOKIE-1 authority file, waits for the nested display, launches `Wcl.PreviewHost/Samples/XephyrVisualBench.xaml` with the explicit `--demo-data` flag, and shuts down only that Xephyr process when PreviewHost exits. It resolves the parent display from `WCL_PARENT_DISPLAY` (default `:0`) and its Xauthority file from `WCL_PARENT_XAUTHORITY` (default `~/.Xauthority`). It does not use `-ac` or listen for TCP X11 connections.

Useful overrides:

```bash
WCL_THEME=dark ./scripts/run-xephyr-visual-bench.sh
WCL_XEPHYR_SCREEN=1280x900 WCL_XEPHYR_DISPLAY=:94 ./scripts/run-xephyr-visual-bench.sh
WCL_LAYOUT_TRACE=1 ./scripts/run-xephyr-visual-bench.sh
```

The screen is intended for first-paint Card checks (including a nested Card), Margin/Padding and scrollbar-inset inspection, control pointer/focus/disabled states, ListView row geometry, and a data-bound tabular GridView with sticky-header synchronization under horizontal scrolling. `--demo-data` attaches only a fixed, side-effect-free model to this built-in sample; it does not enable document events or expose application resources. Resize the nested window to compact, comfortable and spacious widths; launch Light and Dark separately.

## Trust boundary for custom XAML

PreviewHost treats a supplied XAML file as untrusted by default. Document event
handlers are not resolved or attached; the builder also uses its restricted
Binding-property allow-list and supplies neither an application DataContext nor
a WCL application resource dictionary. The sole exception is the built-in
`XephyrVisualBench.xaml` when launched with the explicit `--demo-data` flag: it
receives a fixed side-effect-free sample model whose collection property is
marked with `WclBindingAccessible`. The flag is rejected for other XAML files
and cannot be combined with document event wiring.

To explicitly opt in to document event wiring, pass
`--allow-document-events`:

```bash
dotnet run --project wcl/Wcl.PreviewHost -- --xaml ./path/to/view.xaml --allow-document-events
```

This switch does not enable arbitrary code execution. PreviewHost still uses
its fixed resolver, which only recognizes `OnDemoButtonClick`; it does not load
assemblies or resolve arbitrary method names. Binding restrictions, the null
DataContext, and the absence of WCL application resources remain in force. Only use
the switch when you trust the document and intend to enable the PreviewHost demo
handler.

## Startup errors

XAML file loading, parsing, and Runtime window construction happen inside the
Avalonia application startup boundary. If any of these steps fails, PreviewHost
writes the full exception (including stack trace and inner exception details) to
stderr and opens a small fallback window with the main error message. This keeps
an invalid or unsupported document from terminating the preview before the user
can see why it failed. Command-line argument errors still print usage/error text
to stderr and exit with code 2 because Avalonia has not started yet.

## Visual states sample

`Samples/VisualStates.xaml` demonstrates automatic input-state integration for a templated Button and CheckBox:

- `CommonStates`: `Normal`, `PointerOver`, `Pressed`, and `Disabled`.
- `FocusStates`: `Unfocused` and `Focused`.
- State setters update a template-local TextBlock and Border opacity. The sample animates opacity only so the label remains anchored while its text changes.
- Common and focus groups remain independent, so each can hold a state simultaneously.
- A second, intentionally disabled Button makes the `Disabled` state visible at startup without disabling the interactive example.

The current implementation wires Avalonia pointer and focus events for Button proxies. `GeneratedDuration` is mapped to Avalonia transitions for the supported opacity and layout properties; the sample intentionally animates opacity only. Storyboards, keyframes and general trigger declarations are not implemented.


## Responsive layout sample

`Samples/ResponsiveLayout.xaml` demonstrates a resizable Window with Auto and Star
Grid rows, a vertical StackPanel, and TextBlocks that explicitly set
`TextWrapping="Wrap"`. Resize the preview window to check that text reflows within
the available width and that the Star row uses the remaining height. The runtime
now resolves Star columns before measuring Auto-row content, so wrapped text is
measured at the actual viewport width and the Auto row grows accordingly.
TextBlock retains WinUI's `NoWrap` default; wrapping must be requested explicitly.
The runtime layout tests also cover a narrow 80px viewport where a Grid column's
`MinWidth="120"` intentionally overflows its viewport: the track keeps its
minimum width and the root presenter clips the rendered content to the window.
`Samples/ResponsiveReflow.xaml` is a separate adaptive-layout example. It uses a
Window-root `AdaptiveTrigger` and Grid VisualState setters to switch three content
sections between stacked rows below 641 epx, two columns from 641 epx, and three
columns from 1008 epx. The states replace `RowDefinitions` / `ColumnDefinitions`
and adjust `Grid.Row`, `Grid.Column` and `Grid.ColumnSpan` without rebuilding controls.

For local component breakpoints, use `AdaptiveTrigger MinWidth="..." MinHeight="..."`
in a nested element's own VisualState group. Those dimensions come from the parent-assigned
`LayoutSlot` rather than the root's final rendered size. The root's own Width, Height,
Margin or alignment setters therefore do not feed back into its selected breakpoint.
This form is supported on ordinary nested page elements and on ControlTemplate /
ContentTemplate / DataTemplate roots, including separate state selection for multiple
generated item instances. `MinWindowWidth` / `MinWindowHeight` retain Window-only
semantics and still belong on the Window content root.

`Samples/ContainerAdaptiveLayout.xaml` demonstrates a fixed 220 epx navigation rail and
a workspace that switches its Activity and Storage cards between stacked and adjacent
columns at a 480 epx workspace width. Resize the Window: the trigger follows the remaining
workspace width, not the Window width. Preview it with:

    dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ContainerAdaptiveLayout.xaml
ThemeGallery uses the same three width classes for page gutters: 12 epx at Compact,
24 epx at Comfortable, and 32 epx at Spacious (plus a 16 epx scrollbar reserve on
the right). Preview the reflow sample with:

    dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ResponsiveReflow.xaml

The headless integration test opens this exact sample and resizes it through both
states. The underlying track snapshot also follows ordinary definition-collection
mutations made when no state overlay is active, so a later transition restores the
updated local layout rather than an old build-time copy.

The Avalonia headless integration suite also opens this exact sample in a real
`Window`, resizes it through the window API, and checks nested presenter bounds,
wrapped-text remeasurement, shared-coordinate non-overlap, and single application
of Margin. A nested presenter is only a native visual host: its parent WCL layout
tree owns measurement, so the nested presenter must not independently remeasure
its runtime root with a stale Avalonia constraint. WCL owns Margin and passes
already-inset geometry to Avalonia, so native hosted controls must not apply the
same Margin a second time. Headless layout checks do not replace desktop checks
for platform windowing, DPI, or rendered pixels.


## Styles sample

`Samples/Styles.xaml` demonstrates an implicit `Button` style selected by `TargetType`,
an explicit keyed `TextBlock` style, common framework setters, and local-property
precedence. Run it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml
wcl/Wcl.PreviewHost/Samples/Styles.xaml`. This is a deliberately bounded subset:
style setters must be literals, setters are limited to the documented property set,
and selectors, BasedOn, triggers, and dynamic style replacement are not implemented.


## CheckBox sample

`Samples/CheckBox.xaml` demonstrates unchecked, checked, disabled, disabled-checked, and three-state CheckBox controls. `IsChecked` is a nullable Boolean (`null` means indeterminate), and `IsThreeState` enables the native three-state interaction cycle. `IsChecked` supports literals, Style setters, OneWay/OneTime and TwoWay Binding to writable Boolean or nullable-Boolean source properties. `Checked` and `Unchecked` are raised only when the new value is `true` or `false`; transitions involving `null` raise neither state event. `Click`, `Checked`, and `Unchecked` handlers require an explicit event resolver.


## ScrollViewer sample

`Samples/ScrollViewer.xaml` demonstrates a bounded vertical viewport around a taller Grid/StackPanel. Right-aligned beginning/end markers make the reserved content inset visible beside the vertical scrollbar. The WCL theme supplies asymmetric `ScrollViewer.Padding` (`12,10,28,10`) to keep content away from overlay-style scrollbar tracks; the native ScrollViewer still owns actual viewport measurement, offsets, wheel/touch input and scrollbar interaction. The sample is a visual aid, not a claim that every desktop theme uses the same overlay/non-overlay scrollbar geometry.


## ComboBox sample

`Samples/ComboBox.xaml` demonstrates static `ComboBoxItem` children, an initial `SelectedIndex`, and a disabled item. The initial subset requires each item to have a literal `Content` string. `SelectedIndex` is a WCL runtime property and supports OneWay Binding and Style setters. The WCL visual layer supplies the palette, sizing, padding, corner radius and pointer/focus/disabled states. The native Avalonia ComboBox template continues to provide popup placement, keyboard navigation and selection mechanics. WCL styles item containers with hover, selected and disabled states. Light and dark colors are sourced from the shared `WclPalette` semantic tokens rather than being independently defined in each control style. Control dimensions, padding, corner radii and border thicknesses come from the shared `WclMetrics.Default` geometry set and are published as typed `Wcl.*` application resources.


## ItemsControl sample

`Samples/ItemsControl.xaml` demonstrates a static list of `TextBlock` entries. In this initial subset each child must contain only one literal `Text` value; WCL snapshots those strings into its runtime item model and projects them into Avalonia's native `ItemsControl`. Avalonia supplies the default vertical item presentation. Per-item properties, visual child controls, `ItemsSource`, data templates, item bindings, selection and virtualization are not implemented yet.


## ListView sample

`Samples/ListView.xaml` demonstrates static `ListViewItem` entries, a disabled item and an initial `SelectedIndex`. Each item currently requires literal string `Content`; `IsEnabled` is optional. Selection state and routed `SelectionChanged` are stored by WCL Runtime, while Avalonia's native ListBox supplies the list visuals, keyboard navigation and interaction.


## Focus and accessibility sample

`Samples/FocusAccessibility.xaml` demonstrates `Focusable`, `TabIndex`, and `AutomationProperties` values from Style setters and local properties. The local Name overrides the style value; clearing it at runtime reveals the style value again. WCL forwards the effective WCL dependency-property values to Avalonia's native controls. Button, CheckBox and TextBox have WCL focus indicators; selection controls keep Avalonia's native keyboard-focus visuals. The sample is useful for manual Tab / Shift+Tab checks in a desktop session.


## TextBox visual layer

`Samples/TextBox.xaml` demonstrates the WCL TextBox palette, pointer-over and focus surface states, caret/selection colors, disabled state and a multiline editor. `TextWrapping="Wrap"` is applied to both the editable TextBox and the explanatory TextBlock. The TextBox also sets `AcceptsReturn="True"`, because wrapping an editable control requires multiline input to be enabled; `TextWrapping` alone does not turn a single-line editor into a multiline editor. The visual layer targets only `WclTextBox` instances and styles the native Fluent template's `PART_BorderElement`; it does not replace Avalonia's `PART_TextPresenter` or scrolling/editing behavior.


## MenuFlyout sample

`Samples/MenuFlyout.xaml` demonstrates a `Button.Flyout` property element with
static `MenuFlyoutItem`, `ToggleMenuFlyoutItem`, `RadioMenuFlyoutItem`,
`MenuFlyoutSubItem` and `MenuFlyoutSeparator` entries. The renderer uses Avalonia native `MenuItem` controls for these entries.
`Text` must be a literal string; `Icon` is an optional literal text glyph;
`IsEnabled` is optional. Toggle items additionally accept literal Boolean
`IsChecked` and use Avalonia's native checkbox toggle mode. Menu entries also
accept literal `KeyboardAcceleratorTextOverride` as display metadata. Executable
shortcuts are declared separately with `MenuFlyoutItem.KeyboardAccelerators` and
`KeyboardAccelerator Key="O" Modifiers="Control"`. The owning Window dispatches
matching key-down events to enabled menu entries, including entries inside nested
submenus. Duplicate key/modifier combinations in one Window are rejected.
`MenuFlyoutSubItem` can contain nested static menu entries, including further
submenus, separators and toggle items; nesting is limited to eight levels. `Click` handlers can be
resolved through the explicit event resolver. Dynamic item collections and
standalone flyouts are not implemented. Flyouts are currently
materialized by `BuildRuntimeWindow`; the legacy direct `BuildWindow` path does
not create them.

## Session diagnostics

Each run creates a UTF-8 session log. PreviewHost first tries `Logs` beside the
application. On Linux it then uses `$XDG_STATE_HOME/wcl/preview-host/logs` when
`XDG_STATE_HOME` is an absolute path, otherwise
`~/.local/state/wcl/preview-host/logs`. The system temporary directory is the
final file fallback. If none is writable, it continues with stderr only. The
log includes startup failures, Runtime diagnostics (including stable WCL codes,
operation/path/source metadata), unhandled Avalonia dispatcher exceptions,
and process-level unhandled exceptions. Unobserved task exceptions are logged
without being marked observed.

## Fatal runtime callback failures

The host lifecycle is `Starting → Running → Fatal → Stopped` (startup errors
remain on the fallback window path). An unhandled Avalonia UI-dispatcher exception
atomically enters `Fatal` once. The host logs the exception, replaces the preview
window with a fatal error surface, and closes the old preview window so no further
user interaction can reach the potentially inconsistent Runtime tree. The fatal
window remains available until the user closes it. This is containment, not
recovery: the preview must be restarted. Process-level unhandled exceptions are
still only logged because the process may be terminating and a UI transition is
not safe there.


## Platform target

The Preview Host is a Linux desktop application. It uses Avalonia as a third-party windowing and rendering toolkit through WCL's `Wcl.Render` integration project. Windows and macOS are not supported targets. Headless tests cover Runtime integration; manual validation in a real Linux graphical session remains necessary for windowing, input, scaling and accessibility behavior.

## Linux system appearance integration

On Linux, PreviewHost optionally reads the system accent and increased-contrast preference from the read-only XDG Desktop Portal Settings interface. It listens for `SettingChanged` and applies palette updates on Avalonia's UI dispatcher. The `contrast=1` preference selects WCL's initial High Contrast palette; missing or unsupported values leave the normal palette active. Pass `--high-contrast` to force the mode for preview independent of the portal preference. A forced mode takes precedence over queued portal changes. Portal availability depends on the active desktop/session and is not required for PreviewHost startup.
