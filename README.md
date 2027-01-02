# WCL — WinUI XAML Compatibility Layer

WCL is a Linux desktop runtime prototype that interprets a deliberately limited,
WinUI-shaped XAML subset. Its rendering integration is provided by `Wcl.Render`,
which currently uses Avalonia as a third-party UI and rendering toolkit. WCL is
**not** WinUI 3, does not load Microsoft.UI.Xaml, and does not provide binary or
API compatibility with the full WinUI runtime. Windows and macOS are outside the
product scope.

## Licensing and attribution

WCL is a compatibility implementation, not a Microsoft WinUI distribution. It currently uses Avalonia UI as its rendering backend. Avalonia is licensed under MIT; its copyright and license notice, along with the WinUI compatibility-reference attribution and the current scope of that reference, are recorded in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Preserve the notices when redistributing builds that include Avalonia. This notice file is not yet a complete inventory of every transitive dependency; review package metadata and include all required notices when producing a distributable application.

## Architecture

```text
WinUI-shaped XAML
       |
       v
  Wcl.Parser -> Wcl.IR -> Wcl.Compat
                           |
                           v
                      Wcl.Runtime
                           |
                           v
                      Wcl.Render ---- Wcl.Controls
                           |                 |
                           +------ Avalonia (third-party)
                                      |
                                      v
                                Linux desktop

Wcl.PreviewHost -> Wcl.Parser + Wcl.Render + Wcl.Theme
```

- **Wcl.IR** — Avalonia-independent document, element, property, event and source-location records.
- **Wcl.Parser** — secure XML parsing into the IR. DTDs and external entity resolution are prohibited.
- **Wcl.Compat** — explicit element/property/event allow-list and WinUI-shaped type mapping.
- **Wcl.Runtime** — backend-neutral object/property, layout, resource, binding, event and template semantics.
- **Wcl.Render** — integrates the IR and Runtime with the Linux rendering stack. Its current implementation uses Avalonia.
- **Wcl.Controls** — WCL control specializations built on Avalonia controls for Button, CheckBox, TextBox, ComboBox, ItemsControl, ListView and the bounded flyout item set.
- **Wcl.Theme** — WCL light/dark theme tokens and baseline control styling built on Avalonia facilities.
- **Wcl.PreviewHost** — standalone Linux desktop preview executable.
- **Wcl.Tests / Wcl.SkiaTests** — parser, Runtime, renderer/host integration and headless rendering tests.

Avalonia is a third-party dependency, not a WCL module or implementation authored by WCL. `Wcl.Controls` and `Wcl.Theme` also depend on Avalonia directly today; the toolkit dependency is therefore not yet isolated to `Wcl.Render`.

The Kotlin xaml-core, designer-core and designer-app modules are not referenced by WCL. No Designer IPC is introduced in this first vertical slice.

## Supported subset

Presentation namespace:

    http://schemas.microsoft.com/winfx/2006/xaml/presentation

XAML language namespace:

    http://schemas.microsoft.com/winfx/2006/xaml

Elements: Window, Grid, StackPanel, Border, ContentPresenter, TextBlock, Button, CheckBox, TextBox, ScrollViewer, ComboBox, ComboBoxItem, ItemsControl, ListView and ListViewItem. `Button.Flyout` also accepts the documented MenuFlyout item subset.

Common properties where appropriate: Width, Height, Margin, Padding, Background,
Foreground, HorizontalAlignment, VerticalAlignment, Text, TextWrapping, Content; Window.Title,
StackPanel.Orientation and StackPanel.Spacing are also supported. TextBlock additionally
supports `FontSize` (1–512, default 14), `FontWeight` (`Normal`, `Medium`, `SemiBold`,
`Bold`; default `Normal`), and `LineHeight` (1–1024; omitted means natural line metrics).
LineHeight supports literals, OneWay/OneTime Binding, typed `x:Double` StaticResource,
live DynamicResource, and implicit/explicit Style setters. Grid supports
RowDefinitions, ColumnDefinitions, RowDefinition.Height / MinHeight / MaxHeight,
ColumnDefinition.Width / MinWidth / MaxWidth, RowSpacing, ColumnSpacing, and attached
Grid.Row, Grid.Column, Grid.RowSpan, and Grid.ColumnSpan on direct children.
Grid lengths support Auto, fixed pixel values, and weighted Star sizing. Numeric XAML
literals use invariant syntax (a period as the decimal separator, without thousands
separators) regardless of the host locale. Grid lengths are parsed identically by the
Runtime and legacy Avalonia builders. The legacy native `BuildWindow` API does not materialize
`Binding` or `DynamicResource` expressions: to preserve its historical behavior, it ignores
those values and reports `WCLBLD002` Warning through the optional `IWclRuntimeDiagnosticSink`.
Use `BuildRuntimeWindow` for live Runtime bindings and resources; unsupported expressions on a
Runtime target fail with a source-aware error rather than being silently dropped. Width / Height accept Auto or finite non-negative
numbers; Opacity is finite and constrained to 0..1. Thickness sides and their horizontal /
vertical totals must be finite and non-negative. Grid definition minimums are finite and
non-negative, while maximums additionally allow positive infinity. `x:Double` resources
accept any finite signed number; the target property applies its own constraints (dimensions
are non-negative, Opacity is in 0..1, and transform components may be negative). Dynamic
resource updates use the same property-specific validation and keep the last valid target
value when a replacement is rejected. x:Name and the
unqualified Name alias are retained as the element name.

Button.Click is represented in the IR. Executing code-behind is deliberately
not automatic: the Avalonia builder requires an explicit IWclEventHandlerResolver
before it can connect a handler. WCL Button, CheckBox and TextBox are backed by Avalonia
controls. Button pointer, pressed, capture-loss, focus and enabled-state changes
drive the supported CommonStates / FocusStates visual-state groups. CheckBox state
and Click / Checked / Unchecked events synchronize through the WCL runtime model.
CheckBox templates also update `CommonStates`, `FocusStates`, and `CheckStates`
(`Unchecked`, `Checked`, `Indeterminate`) from pointer, focus, enabled and nullable
checked-state changes.

ControlTemplate supports a single visual root on Button and CheckBox, per-instance
namescopes, template-part validation, and a bounded VisualStateManager subset.
TemplateBinding supports common layout/surface properties, Focusable, TabIndex,
and `AutomationProperties.Name`, `HelpText`, and `AutomationId`; attached-property
paths are accepted as simple dotted identifiers. Values update live without
rebuilding the template. A visual child cannot be combined with an explicit
ControlTemplate. XAML visual states support literal Setter targets from
an explicit property allow-list. Button interaction automatically updates
CommonStates and FocusStates. A bounded `VisualTransition` supports one
`VisualTransition` per group with `GeneratedDuration` from zero to one minute;
its Avalonia backend animates supported `Opacity`, `Width`, `Height`, `Margin`,
and `Padding` setters (where the native target exposes the corresponding property). `From`, `To`,
`Storyboard`, keyframes and trigger types other than the two scoped `AdaptiveTrigger` forms are not implemented.

When built through `BuildRuntimeWindow`, a visual root can declare
`VisualStateManager.VisualStateGroups` with a scoped `AdaptiveTrigger`. The two
attribute forms intentionally measure different rectangles:

```xml
<!-- Window content root only: the Window client size. -->
<AdaptiveTrigger MinWindowWidth="641" MinWindowHeight="400" />

<!-- Any nested element or template root: the slot assigned by its parent. -->
<AdaptiveTrigger MinWidth="320" MinHeight="180" />
```

Window-scoped triggers remain restricted to the Window content root. Container-scoped
triggers work on nested page elements and on ControlTemplate, ContentTemplate and
DataTemplate roots; every generated template instance gets its own independent state
selection based on the parent-assigned `LayoutSlot` width/height. The slot is measured
before the root's own Margin, alignment, Width and Height are applied, so a state setter
on the trigger root cannot feed its own rendered size back into the breakpoint. A group
cannot mix the two scopes. Each adaptive group must contain exactly one always-active
baseline with both dimensions set to zero, unique threshold pairs, and finite effective-
pixel values in the range 0–32768. On each size change, WCL selects the matching state
with the greatest minimum width (minimum height breaks ties). Container groups are
reevaluated only after a stable Arrange pass; subscriptions are released with their
owning Runtime/template lifetime.
The legacy direct Avalonia `BuildWindow` path does not evaluate adaptive triggers.

Page-root states can also reposition direct Grid children with `Element.Grid.Row`,
`Element.Grid.Column`, `Element.Grid.RowSpan` and `Element.Grid.ColumnSpan`. A named
`WclGrid` can replace its track axes with `GridName.RowDefinitions` and
`GridName.ColumnDefinitions`; values are comma-separated `Auto`, pixel, `*` or weighted
Star tracks (for example `Auto,*,2*`), and `None` clears the definitions to the implicit
single-track axis. Track layouts are immutable snapshots. The original declarative tracks,
including Min/Max constraints, are retained as local values and restored when the visual
state overlay is removed. Alternate state track strings currently specify lengths only;
they do not specify Min/Max constraints.

A responsive page can therefore switch from stacked rows to side-by-side columns without
rebuilding its visual tree. `ResponsiveReflow.xaml` demonstrates Window breakpoints at
641 and 1008 epx; a nested card or repeated data item can instead use its own `MinWidth` /
`MinHeight` thresholds. ThemeGallery uses its Window-root trigger only for gutter changes:
12 epx Compact, 24 epx Comfortable and 32 epx Spacious, with an additional 16 epx scrollbar
reserve. Its content layout remains gutter-only. Other trigger types and a complete WinUI
VisualStateManager are not implemented.

Unknown elements, properties, event names, namespaces and invalid property values
produce diagnostics with source line/column information when available. They are
not silently dropped. A property element may appear at most once for a given
owner/property pair (for example, two `Grid.RowDefinitions` declarations are
rejected); distinct properties such as `Grid.RowDefinitions` and
`Grid.ColumnDefinitions` remain independent. Duplicate declarations are rejected
with the location of the second declaration. The parser recognizes the narrow
`{StaticResource Key}` attribute syntax as a typed, data-only IR reference; it
does not resolve the key, execute the extension, or activate CLR types.

## Build and run

Requirements: Linux desktop session, .NET 10 SDK, and the native dependencies required by the Avalonia Linux platform backend.

From the repository root:

    dotnet test wcl/Wcl.Tests/Wcl.Tests.csproj
    dotnet test wcl/Wcl.SkiaTests/Wcl.SkiaTests.csproj
    dotnet run --project wcl/Wcl.PreviewHost/Wcl.PreviewHost.csproj

The Preview Host defaults to its bundled Samples/Hello.xaml file and the light theme. Custom XAML is treated as untrusted by default: document event handlers are disabled, Binding paths use the restricted property allow-list, and no application DataContext or application-specific resources are exposed. Enable the fixed PreviewHost demo handler only with the explicit `--allow-document-events` CLI option; it recognizes only `OnDemoButtonClick` and does not resolve arbitrary methods. This opt-in does not relax Binding restrictions or provide an application DataContext. It does make the public WCL typography and spacing tokens available as a narrow resource dictionary for the built-in ThemeGallery; it does not expose application services or private state. A visual-state sample demonstrates independent `CommonStates` and `FocusStates` on a templated Button and automatic three-state CheckBox transitions; run `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/VisualStates.xaml` from the repository root. A second sample demonstrates scoped `StaticResource` values: run `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/Resources.xaml` to preview it. The sample uses SolidColorBrush, Thickness and x:Double resources for brushes, layout spacing, button dimensions and opacity. It uses `BuildRuntimeWindow`, so Grid and StackPanel geometry is calculated by WCL Runtime. Button, CheckBox, TextBox and TextBlock have WCL-owned state models; Border uses a WCL content-control model with single-child ownership and Padding-aware layout; ContentPresenter owns and lays out one visual child without padding. Avalonia adapters synchronize those properties, propagate Button Click through WCL routed events, and synchronize TextBox edits back into the runtime model. Framework properties including IsEnabled, Opacity and Visibility are mirrored to native controls. Native Avalonia controls provide leaf rendering and intrinsic measurement.
A custom document and theme can be selected with:

    dotnet run --project wcl/Wcl.PreviewHost -- --xaml ./path/to/view.xaml --theme dark

You can also pass the XAML path as the first positional argument.

## Runtime diagnostics

Hosts can receive recoverable Runtime failures without coupling `Wcl.Runtime` to a logger or UI framework. Implement `IWclRuntimeDiagnosticSink` and pass it to `WclRenderBuilder` (or to `BuildUntrustedRuntimeWindow`). Diagnostics contain a stable code, severity, message, optional exception, operation, binding/resource path, and source coordinates when created from parsed XAML. Binding source-read, TwoWay conversion/write-back, and DynamicResource lookup/type/apply/re-entrancy failures are reported while retaining their existing fallback or failure behavior. Exceptions thrown by the host sink are contained and cannot escape through Runtime callbacks. The sink is invoked on the thread where the diagnostic is produced; a sink shared across threads must provide its own synchronization. This is a Runtime reporting contract, not yet a complete Preview Host logging or fatal-error presentation system.

## Explicit limitations

This Linux-only prototype does not implement full Microsoft.UI.Xaml, WinUI binary compatibility,
COM/WinRT, full DependencyProperty precedence/inheritance, a full binding engine, general markup-extension
execution, arbitrary resource instantiation/resolution, styles from XAML, attached properties beyond Grid placement and the initial AutomationProperties
name/help-text/automation-id subset, the full WinUI template lifecycle,
Composition, full VisualTransition/Storyboard/keyframe animation, Window-scoped
AdaptiveTrigger outside the Window content root, other trigger types, code-behind compilation,
navigation or arbitrary CLR
type activation. It does not execute markup extensions or instantiate types named by
untrusted XAML.

For documents received from users or remote peers, prefer
`BuildUntrustedRuntimeWindow(document)`. It creates a restricted builder that does
not resolve document event names, does not expose application resources, and does
not attach an application DataContext. The lower-level `allowDocumentEvents: false`
option is also available when constructing a builder manually. The default remains
enabled for trusted application XAML to preserve code-behind compatibility.

This restricted mode is a capability-reduction boundary, not an operating-system
sandbox: document-local resources and supported controls still render. Binding paths
created from the document can access only public properties explicitly marked with
`[WclBindingAccessible]`; every segment of a dotted path must be marked, and the rule
also applies to OneTime and TwoWay bindings (including write-back). Denied getters
are not invoked, and WCL checks access before attaching property-change subscriptions.
Trusted `BuildRuntimeWindow` bindings retain the normal public-property
behavior. If data must be shown, use a dedicated data-only projection with side-effect-free
getters and mark only the intended properties; never pass service containers,
filesystem/network clients, or other capability-bearing objects as DataContext.
The WCL Runtime object graph is thread-affine, not thread-safe: dependency-property
stores, visual-tree links, routed-event registrations, binding subscriptions, resource
scopes, and item-source snapshots are mutable without cross-thread synchronization.
Create and mutate a runtime tree, its DataContext objects, and observable source
collections on one owning UI thread. Avalonia adapters post native-control synchronization
to `Dispatcher.UIThread`, but this protects only native Avalonia controls; it does not
serialize Runtime mutations or make concurrent source writes safe. If background work
produces data, marshal the completed update to the owning UI thread before changing a
bound model or collection. XML escaping is not a security boundary and does not replace
these capability restrictions.

`BuildRuntimeWindow` accepts an optional `applicationTheme` argument (Light by default) to select the initial WCL theme inherited by the runtime visual tree. The runtime root's `RequestedTheme` can be changed later; theme-aware DynamicResource expressions refresh from the matching theme dictionaries. Resource lookup is depth-first at each dictionary: local values, the matching theme branch (including nested merges), the Default branch (including nested merges), then merged dictionaries in reverse declaration order, with the requested theme carried into nested dictionaries. Changes propagate through current nested merge/theme owners; replacing or removing a branch detaches its former notification path. This selects WCL resource variants and does not change Avalonia's native application theme. The parser preserves keyed entries inside element-level `Resources` property elements as IR data and represents the narrow `StaticResource` and `DynamicResource` reference syntaxes as typed IR values. The runtime builder resolves StaticResource values at build time and materializes DynamicResource as live typed expressions for Background, Foreground, Padding, Margin, Width, Height and Opacity; expressions are attached after the complete visual/resource scope is assembled and are disposed when the Window closes. The runtime Avalonia builder materializes keyed `SolidColorBrush`, `Thickness` and `x:Double` resources and resolves references for `Background`, `Foreground`, `Padding`, `Margin`, `Width`, `Height`, `Opacity` and `StackPanel.Spacing` within element and parent scopes. A `Spacing` resource must be a finite, non-negative `Double`; this is a build-time `StaticResource` in the current subset. Brush resources are validated when consumed: empty colors and invalid Avalonia brush syntax raise source-aware `WclException`s, and a rejected DynamicResource update leaves the last applied brush unchanged. `WclRenderBuilder` can also receive an application-level `WclResourceDictionary`; it is a fallback scope below Window resources and remains observable by programmatic DynamicResource expressions. Application resources are available while Window resources and their Style setters are materialized, so StaticResource references inside those styles can use the same fallback scope. The parser keeps the original source text and source coordinates, but it is not yet a lossless editing syntax tree. The Designer should continue to edit its authoritative
xaml-core model; a future bridge can exchange document text/diagnostics and explicit
IR edits over a versioned IPC protocol.


`TextBlock.TextWrapping` supports the `NoWrap` and `Wrap` values and defaults to
`NoWrap`, matching the WinUI default. `TextBlock.FontSize` accepts finite values from
1 to 512 device-independent units, while `FontWeight` accepts `Normal`, `Medium`,
`SemiBold` and `Bold`. `TextBlock.LineHeight` accepts finite values from 1 to 1024;
omitting it uses the native font metrics. FontSize, FontWeight and LineHeight support
literals, OneWay/OneTime Binding, typed StaticResource, live DynamicResource and
implicit/explicit TextBlock Style setters. `WclTheme` publishes the Windows-inspired
semantic ramp as `Wcl.TypeRamp.{Name}.{FontSize|LineHeight|FontWeight}` values.
Pass `WclTheme.RuntimeResources` to the `applicationResources` argument of
`WclRenderBuilder` to resolve these resources in trusted Runtime XAML. This is an
explicit host capability; untrusted PreviewHost documents do not receive it. FontFamily
in XAML, font stretch, inline text runs and TextBox line-height remain unsupported.
A responsive text layout should set
`TextWrapping="Wrap"` and place the TextBlock in a parent that measures it with a
finite width (for example, a Star-sized Grid column or a vertical StackPanel).


The `Window` subset supports `MinWidth` and `MinHeight`, which are forwarded to
Avalonia's native window constraints. Use these to define a practical lower bound
for a layout that cannot yet adapt below a certain size; they do not replace
responsive layout or text wrapping.


The runtime XAML path supports a restricted Style/Setter subset. Styles can be implicit
by `TargetType` or referenced explicitly with `Style="{StaticResource Key}"`. Literal
setters cover common FrameworkElement properties, TextBlock text/wrapping and Padding
on Button, Border and TextBox. Brush setters support literal colors plus typed
StaticResource / DynamicResource for Background and Foreground on native target types
that expose those properties. Other DynamicResource style setters are limited to
RenderTransform, RenderTransformOrigin, FocusManager.IsFocusScope, AccessKeyManager.AccessKey,
TextBox editing properties, CheckBox state, ComboBox/ListView SelectedIndex and ScrollViewer
properties. Unsupported DynamicResource setter combinations are rejected during style
validation instead of failing during control materialization. Background is supported for
Button, Border, ContentPresenter and supported templated controls; Foreground is supported
for TextBlock and supported templated controls. Target types and setter compatibility are validated;
local property values override style values, and visual-state overlays override both.
Selectors, BasedOn, triggers, dynamic style replacement and general object-valued setters
remain unsupported. Preview it with `wcl/Wcl.PreviewHost/Samples/Styles.xaml`.


`Wcl.Theme` supplies WCL-owned Button and CheckBox templates, a semantic `Card` surface backed by `WclCard : Border`, plus WCL visual layers for TextBox, ComboBox and ListView. Card defaults use 16×12 epx padding, an 8 epx radius, a 1 epx palette border and a restrained level-8 shadow; `Padding`, `Background`, `BorderBrush`, `BorderThickness` and one- or four-value `CornerRadius` can be overridden on an individual Card. Ordinary Border elements are not card-styled. `WclCheckBox` has a WCL surface container around its indicator and content presenter; its padding, border, radius and background are template-bound, with an 8 epx horizontal outer layout margin that moves the control and its hit-test area inside the parent row; the visual surface itself has no extra inset. Inner content padding remains independent. The control also has WCL hover, pressed, focus and disabled palette states; disabled rows keep the outer row outline transparent while the indicator retains its disabled border. Font-family changes are forwarded to selected ComboBox and ListView content presenters so already-selected labels update in place. Flyout menu entries share WCL item metrics and hover/pressed/selected/disabled/focus surfaces. Since WCL hosts these entries in a Flyout StackPanel rather than an Avalonia Menu, WCL owns ToggleMenuFlyoutItem Click toggling, radio-group exclusivity and dismissal after a leaf action, including actions in nested submenus. A submenu itself does not dismiss the root popup. The dismissal handler honors Avalonia's native `StaysOpenOnClick` value when set by host code, but that property is not exposed by the current WCL XAML subset. Popup placement, submenu popup mechanics and the native presenter remain Avalonia-owned. The `Button.Flyout` host is styled through a dedicated `FlyoutPresenter` class with a 1 px system-accent border, WCL surface, 4 px inner inset and an 8 px overlay corner radius; the menu items remain independently styled. ListView rows use the WinUI-derived 88×40 epx baseline, 16/0/12/0 epx content inset, 4 epx corners and selected/hover/pressed state mapping; the tabular GridView keeps its separate header inset to preserve shared-column alignment. ListView group headings and sticky GridView column headers use the same palette tokens, including an explicit header foreground. `WclPalette` centralizes semantic light/dark color tokens, including selection and a primary-button focus ring, while `WclTheme` derives contrasting hover/pressed button foregrounds and a selection foreground from the composited selection surface. Light/Dark border tokens are tuned to maintain at least 3:1 against the baseline, hover and pressed surfaces; normal text and primary accent text are checked against 4.5:1. Selected ComboBox/ListView items use the derived selection foreground rather than assuming the normal surface foreground. `WclMetrics` centralizes shared control geometry (minimum sizes, padding, 4 px control/item corners, 8 px overlay corners and normal/focus border thickness), plus the initial semantic spacing scale: PageInset 24, PageSection 16, ControlGroup 12, Control 8, Label 4, Inline 10 and CardContent 6 epx. `WclTheme.Apply` creates one WCL style group per Avalonia `Application`; its stable mutable palette brushes update existing controls and template-bound surfaces when switching Light/Dark, without rebuilding the visual tree or accumulating duplicate styles. An invalid variant is rejected before the Application is changed. The optional Linux `WclSystemAccentColorProvider` reads `org.freedesktop.appearance/accent-color` and `org.freedesktop.appearance/contrast` from the read-only XDG Desktop Portal Settings interface over the user session bus and observes `SettingChanged`; missing portals, missing keys, invalid values and unavailable buses fall back to the built-in WCL accent or normal contrast preference. Values are interpreted as normalized sRGB triples. `WclTheme.SetAccentColor` updates existing palette brushes in place, preserving current Light/Dark mode and style count; call it on Avalonia's UI thread. The primary Button and CheckBox indicator choose black or white foreground by relative luminance to maintain contrast. Cinnamon/MATE/Xfce may expose a GTK theme's `accent_color` through the XApp portal backend; WCL does not parse GTK theme files or require a particular desktop environment. Wallpaper sampling is not implemented, and Mica-like surfaces remain compositor-specific rather than a WCL-wide Linux promise. `WclButton` has a WCL `Border`/`ContentPresenter` template, template-bound content and surface properties, and WCL palette states for pointer-over, pressed and disabled. Its baseline minimum width is 80 epx, minimum height is 32 epx, and WinUI-derived content padding is 11/5/11/6 epx. The CheckBox indicator is 20×20 epx with a 12×12 check mark and 1.75 px stroke; the caption is centered vertically in a separate Grid column with an 8 epx gap and the row has a 120 epx minimum width. TextBox keeps the native Fluent editing template with a WinUI-derived 10/5/6/6 epx content inset, a focused 1/1/1/2 epx border and semantic placeholder colors. Its clear button appears only while focused and non-empty, and only when the arranged width exceeds 5em and the editor is editable, single-line and `NoWrap`; the existing Avalonia Fluent clear-button template and `TextBox.Clear` command are reused. The ComboBox's final selected-value `ContentPresenter` keeps its own 12×8 inset and left/center alignment, rather than relying only on outer ComboBox padding. The WCL theme prefers `Segoe UI Variable`, `Segoe UI`, `Source Sans 3`, `Open Sans`, `Noto Sans`, `Inter`, `IBM Plex Sans`, then generic sans-serif. Avalonia uses this comma-separated `FontFamily` list to try the next installed family when a preferred family is unavailable. On Linux Mint/Ubuntu, the optional system font packages are `fonts-adobe-sourcesans3`, `fonts-open-sans`, `fonts-inter`, and `fonts-ibm-plex`; install the desired candidates with `sudo apt install fonts-adobe-sourcesans3 fonts-open-sans fonts-inter fonts-ibm-plex`, then refresh Fontconfig with `fc-cache -f`. The application does not install or bundle them. TextBlock and WCL templated controls use a 14 px Regular baseline; section titles keep their local semibold display sizes, and ListView group/GridView column headings use 14 px Semibold. XAML-local font size and weight values remain more specific. No font files are bundled, so systems without Segoe UI Variable resolve through the fallback chain. `WclTextBox` deliberately retains Avalonia's native Fluent editing template and its required `TextPresenter` / `ScrollViewer` parts; WCL styles its surface, focus border, caret and selection palette through template-part selectors. `TextWrapping="Wrap"` is supported on both TextBlock and TextBox and is synchronized through the backend-neutral runtime property. For an editable multiline TextBox, set `AcceptsReturn="True"` as well; TextWrapping does not itself enable multiline editing. This preserves Avalonia's editing pipeline rather than replacing it with an incomplete template. Preview the Button and TextBox visuals with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ButtonTemplate.xaml` and `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/TextBox.xaml`. The ComboBox visual layer sets its WCL palette, sizing, item padding and pointer/focus/disabled states while retaining Avalonia's native ComboBox template and popup. Its native `PopupBorder` and popup `ScrollViewer` use the live WCL surface, neutral border, 8 epx radius, a 4 epx vertical content inset and a restrained level-16 shadow; placement, scrolling, filtering and keyboard navigation remain Avalonia-owned. ComboBoxItem containers use WinUI-derived 11/5/11/7 epx content padding and 5/2 epx outer spacing. WCL also styles their hover, selected and disabled states, deriving selected text foreground against the composited selection surface. Preview it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ComboBox.xaml`. For a cross-control Light/Dark review, launch `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ThemeGallery.xaml --theme light --allow-document-events` or use `--theme dark`. Add `--high-contrast` to force the high-contrast palette independently of the current desktop preference. The explicit PreviewHost opt-in is required for the gallery's host-owned font selector; it still enables only the fixed demo handler allow-list and does not relax the binding boundary. ThemeGallery lets you switch the font family for the whole preview, or restore WCL's automatic fallback chain. The list includes Pixelify Sans as a display-font comparison, alongside the Segoe UI and open-source candidates. ThemeGallery has a 360 px minimum width, uses stretch sizing for input and list controls rather than fixed 300/420 px fields, and keeps vertical scrolling enabled while disabling horizontal scrolling. Its Window-root AdaptiveTrigger changes the left page gutter from 12 epx below 641 epx to 24 epx from 641 epx and 32 epx from 1008 epx; the right padding includes an additional 16 epx scrollbar reserve. Headless regressions resize it across all three states (360, 720, 1100, 720 and 500 epx), check the exact padding, scroll to the Flyout trigger at the bottom, and verify that the content extent and viewport follow the window. This is an initial WCL visual baseline, not full WinUI visual or accessibility parity; the gallery uses only the currently supported XAML subset. The current headless contrast checks cover normal text, primary/hover/pressed accent text, key surface borders, focus-ring contrast and selection overlays. An initial high-contrast palette is available through `WclTheme.SetHighContrast(application, true)` and the XDG Portal `contrast=1` preference. It uses monochrome Light/Dark surfaces, a contrast-checked accent, opaque ListView selection and a matching TextBox selection foreground; `WclTheme.SetHighContrast(application, false)` returns to the ordinary palette. `PreviewHost --high-contrast` forces this mode for visual review. Disabled text is exempt from WCAG text-contrast requirements. Disabled WCL controls use explicit `Wcl.DisabledSurface` / `Wcl.DisabledForeground` palette brushes rather than lowering the opacity of the entire control; the CheckBox mark uses a separately contrasted disabled glyph. The full state/control contrast matrix, Windows forced-colors semantics, complete cross-control `:focus-visible` acceptance and real desktop/assistive-technology behavior are not yet fully audited. Headless keyboard-versus-pointer focus checks now cover WCL Button, CheckBox, ComboBox, ComboBoxItem, ListViewItem, TextBox and Flyout MenuItem. Shown-window Flyout popup tests exercise Tab/Shift+Tab plus directional Up/Down, Home/End, Right/Left and Escape navigation across nested levels, skipping disabled entries and verifying the keyboard-visible ring. A real Cinnamon Wayland/XWayland PreviewHost smoke also checked Light/Dark galleries, Flyout placement and styling, toggle-state persistence after reopening, leaf-action dismissal, Tab focus and Escape. Physical-DPI, Windows forced-colors parity, exhaustive control/state contrast coverage and assistive-technology acceptance remain open.

The `Wcl.Theme` project also exposes `WclTypography.TypeRamp` and `WclTheme.RuntimeResources`. The type ramp defines Caption 12/16, Text 14/20, Text Strong 14/20, Body Large 18/24, Body Large Strong 18/24, Subtitle 20/28, Title 28/36, Title Large 40/52 and Display 68/92 (font size / line height). TextBlock uses 14/20 Regular as its default. `RuntimeResources` also contains the invariant epx spacing tokens `Wcl.Spacing.PageInset`, `PageSection`, `ControlGroup`, `Control`, `Label`, `Inline` and `CardContent`; these do not change with text scaling. `WclTheme.Apply` publishes the same spacing values to Avalonia `Application.Resources`. The trusted ThemeGallery consumes the tokens for its section, group, label, inline-row and Card spacing. The untrusted PreviewHost path deliberately does not receive this application dictionary. `WclTheme.SetTextScale(application, 1.5)` scales WCL native control defaults and semantic text roles from 100% to 200%, updating existing and future controls; font sizes and TextBlock line heights scale together. Explicit local XAML font values and icon-size metrics are left unchanged. For trusted WCL Runtime XAML at the same scale, pass `WclTheme.CreateRuntimeResources(1.5)` to `new WclRenderBuilder(applicationResources: ...)`; the static `RuntimeResources` property remains the 100% baseline. This is an application-level text setting, not a DPI or OS text-scale detector. `WclTextBox` keeps Avalonia's native editing template and receives the semantic `Text` line-height through Avalonia's `TextBox.LineHeight` property, which the template forwards to its `TextPresenter`; the line-height scales with the font size. An explicit local TextBox line-height remains authoritative. Window-local resources override these shared theme tokens. The Flyout's Fluent template root surface now receives a restrained Avalonia `BoxShadow` as an approximation of the Windows level-32 elevation; Avalonia does not expose Windows ThemeShadow/Z-depth, so this is not pixel-identical compositor elevation. ToolTip now receives the shared WCL surface, foreground and border brushes, 8×4 padding, a 4 epx radius, body typography, and a restrained template shadow with a nominal level-16 metric. Existing ToolTips follow Light/Dark/High Contrast brush changes, application text scaling and explicit font-family overrides. The trusted ThemeGallery PreviewHost path attaches a sample tooltip to its primary action; untrusted documents do not receive host-owned tooltip behavior. Card surfaces use the separate `Card` / `WclCard` baseline described above; live compositor shadow appearance remains to be reviewed.

To install Pixelify Sans locally on Linux Mint (without administrator privileges), download the official Google Fonts TTF and its SIL Open Font License into the per-user font directory:

```bash
font_dir="$HOME/.local/share/fonts/PixelifySans"
mkdir -p "$font_dir"
curl -fL 'https://raw.githubusercontent.com/google/fonts/main/ofl/pixelifysans/PixelifySans%5Bwght%5D.ttf' -o "$font_dir/PixelifySans.ttf"
curl -fL 'https://raw.githubusercontent.com/google/fonts/main/ofl/pixelifysans/OFL.txt' -o "$font_dir/OFL.txt"
fc-cache -f
fc-list | grep -i 'Pixelify Sans'
```

Restart PreviewHost after installation, then choose `Pixelify Sans` in the Typography section. The upstream family provides Cyrillic and Latin glyph subsets and is distributed under the SIL Open Font License. WCL does not bundle or install the font itself.


`CheckBox` supports two-state and three-state operation. `IsChecked` is a nullable Boolean dependency property (`null` is indeterminate); `IsThreeState` enables native user interaction to cycle through the indeterminate state. Both properties accept literals and Style setters, and `IsChecked` supports OneWay/OneTime plus TwoWay Binding to writable Boolean or nullable-Boolean source properties. Platform and runtime values synchronize in both directions. `Click`, `Checked`, and `Unchecked` are routed through WCL; transitions to `true` raise `Checked`, transitions to `false` raise `Unchecked`, and transitions to or from `null` raise neither state event. WCL's indicator template renders a horizontal mark for indeterminate state. Command support and full WinUI focus/accessibility parity remain unsupported. Preview it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/CheckBox.xaml`.


`ScrollViewer` accepts a single content element and supports `HorizontalScrollBarVisibility`, `VerticalScrollBarVisibility` (`Disabled`, `Auto`, `Hidden`, `Visible`) and `BringIntoViewOnFocusChange`. WCL stores these values in its backend-neutral runtime model and applies them to the native Avalonia ScrollViewer; viewport measurement, extent/offset calculations, pointer/wheel scrolling and scrollbar interaction are delegated to Avalonia. Only the actual Window content root substitutes the client size for an initial infinite measure; presenters nested in a ScrollViewer retain the unbounded scrolling axis, allowing the full document height to contribute to the native `Extent` after layout and resize. The WCL theme applies asymmetric `ScrollViewer.Padding` (`12,10,28,10`) to keep content inset from the scrollbar side, and gives ListView a small outer inset; this is a content-spacing baseline, not a guarantee of a physically separate scrollbar track in every desktop theme. This first wrapper intentionally reuses Avalonia's ScrollViewer template rather than claiming a WCL-owned WinUI template. `Offset`, `Extent`, `Viewport`, `ViewChanged`, zoom, snap points and nested scroll chaining policies are not exposed by the current WCL API. Preview it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ScrollViewer.xaml`.


`ComboBox` supports statically declared `ComboBoxItem` children and live OneWay `ItemsSource` bindings to `IEnumerable`, including observable collection updates and source replacement. `DisplayMemberPath` and inline `ItemTemplate`/`DataTemplate` bindings are supported; native Avalonia items retain original source objects for data templates. The WCL runtime owns the display snapshot and selected-index state, exposes `SelectedSourceItem`, preserves selection by source-object identity when observable entries are inserted or moved, clears selection when the selected source object is removed, synchronizes selection with the native ComboBox, and raises the WCL routed `SelectionChanged` event. `SelectedIndex` supports OneWay Binding, Style setters and TwoWay Binding when the source property has a public setter. A non-negative index requested before its ItemsSource data arrives, or while the current bound snapshot is still too short, is retained until that index becomes available. `SetItems` preserves a valid selected index while replacing a bound source with static items. Editable text, `SelectedValue`, grouping and virtualization are not supported. Preview it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ComboBox.xaml`.


`ItemsControl` supports static `TextBlock` children and a live OneWay `ItemsSource` binding to `IEnumerable`; observable collections refresh the native item list on collection changes and source replacement. `ItemsControl.ItemTemplate` accepts one inline `DataTemplate` with one or more visual roots; multiple roots are hosted in a vertical WCL `StackPanel`. Bindings inside that template resolve against each source object as its data context, and object instances are preserved in Avalonia's native item collection rather than flattened through `ToString()`. When no `ItemTemplate` is supplied, `DisplayMemberPath` creates a native text template for the specified property path. The template is recreated for each item and uses the existing restricted WCL binding engine. Typed item-container customization, selection, grouping, virtualization and cross-thread collection dispatch are not implemented. Preview the static subset with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ItemsControl.xaml`.


`ListView` supports static `ListViewItem` children and live OneWay `ItemsSource` bindings to `IEnumerable`, including observable collection updates and source replacement. `DisplayMemberPath` and inline `ItemTemplate`/`DataTemplate` bindings resolve against original source objects. WCL Runtime owns immutable display and selection snapshots, exposes `SelectedSourceItem`, and preserves reference-type selection across observable insertions and moves. `SelectionMode` supports `None`, `Single`, `Multiple` (toggle on unmodified activation) and `Extended` (single activation, Ctrl toggle and Shift range); `SelectedIndex`, `SelectedIndices` and `SelectedItems` support OneWay/TwoWay Binding as documented in `Wcl.Runtime/README.md`. `GroupMemberPath` creates non-selectable group headings in first-seen key order while Runtime selection indexes continue to refer to the flat source collection. `IsVirtualizing` defaults to Avalonia's `VirtualizingStackPanel` and can be disabled with `false`; a finite viewport is required. Avalonia supplies item visuals and physical input handling. Group sorting/collapse, custom group templates, group-key property-change observation, and WinUI-specific selection/focus/accessibility semantics remain unsupported. Preview it with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/ListView.xaml`.


`Binding Mode="OneTime"` resolves a public property path once after the runtime visual tree, namescopes and initial DataContext have been assembled. The captured value is applied with the existing `FallbackValue` / `TargetNullValue` rules; it does not subscribe to source `PropertyChanged`, `DataContextChanged`, namescope changes or visual-tree reparenting. This mode is available on the current runtime binding targets, including text/content, common FrameworkElement properties, `CheckBox.IsChecked`, and list selection indices where those targets are already supported. Default and explicit `OneWay` remain live. In addition to text/content and common FrameworkElement properties, OneWay bindings cover `TextBlock.TextWrapping`, `TextBlock.FontSize`, `TextBlock.FontWeight`, `TextBlock.LineHeight`, `TextBox.TextWrapping`, `TextBox.AcceptsReturn`, `CheckBox.IsThreeState`, `Button`/`TextBox.Padding`, and `ScrollViewer` scrollbar visibility / `BringIntoViewOnFocusChange`, with changes synchronized to the native Avalonia controls. `TwoWay` is supported for `TextBox.Text`, `CheckBox.IsChecked`, `ComboBox.SelectedIndex`, and `ListView.SelectedIndex`, with platform-origin changes written back to a public source setter. The same source resolution modes (`DataContext`, `ElementName`, and `RelativeSource FindAncestor`) are supported for those targets; when an intermediate path object is replaced, subsequent writes use the new object.


### Keyboard focus and automation metadata

The initial input metadata subset accepts literal `Focusable` and `TabIndex` on supported controls and forwards them to Avalonia's native `InputElement`. A shown-window headless integration test exercises native Tab and Shift+Tab traversal across controls with non-sequential TabIndex values; this verifies the Avalonia backend's traversal behavior, not full WinUI focus-scope parity. It also accepts `AutomationProperties.Name`, `AutomationProperties.HelpText`, and `AutomationProperties.AutomationId`, which are attached to the corresponding native control. WCL's Button template renders a focus border; its CheckBox template highlights the indicator while focused; and WclTextBox applies a WCL focus border over Avalonia's native editing template. ComboBox and ListView retain Avalonia's native focus visuals and keyboard handling. `Focusable`, `TabIndex`, and `AutomationProperties.Name`/`HelpText`/`AutomationId` are WCL runtime dependency properties. They accept literal values, OneWay/OneTime Binding paths, and Style setters, so local values override style values and `ClearValue` reveals the style again. They are not TwoWay targets. This does not yet establish full WinUI focus-navigation parity or screen-reader behavior; those require platform-specific desktop and assistive-technology testing. Preview the sample with `dotnet run --project wcl/Wcl.PreviewHost -- --xaml wcl/Wcl.PreviewHost/Samples/FocusAccessibility.xaml`.


Grid's weighted Star tracks account for `RowSpacing` and `ColumnSpacing` during both Measure and Arrange; child measure constraints now match the corresponding final cell sizes. Regression cases cover zero and infinite available sizes, Pixel/Auto/Star mixtures, zero-weight and min/max-bounded Star tracks, empty axes, row and column spans, collapsed children, narrow host sizes and repeated resizes. Avalonia headless integration tests also exercise `Window.Show()`, window resize, automatic layout passes, nested presenter bounds, wrapped-text remeasurement, and Margin ownership using `ResponsiveLayout.xaml`. A nested presenter does not independently measure the WCL runtime root; the ancestor WCL panel owns that pass. WCL applies Margin during its own layout and clears it on native hosted controls to avoid a second inset. Headless tests do not establish platform-windowing, DPI, or pixel-rendering correctness. Per-element clipping and exact WinUI span/min-max prioritization are still outside the current compatibility claim.


Binding and source-observer lifecycle is explicitly disposable: `DisposeBindings()` walks a FrameworkElement subtree, detaches Binding and DynamicResource expressions plus `ItemsSource` collection/item-property observers, generated DataTemplate visuals are cleaned up after a replacement is successfully installed (a rejected visual-parent replacement keeps the old visual's bindings, and returning the same visual instance does not dispose it), and `BuildRuntimeWindow` disposes the runtime root when the native Window closes. DynamicResource changes raised reentrantly from an apply callback are coalesced and refreshed after that callback returns; a callback that keeps changing its own resource is stopped with an `InvalidOperationException` after 32 consecutive reentrant refreshes. A failed initial path read or target apply rolls back any subscriptions established while constructing the binding; TwoWay target-value subscriptions are added only after the initial source value succeeds; only explicit platform-origin changes write back to the source. Public instance path lookup resolves a hidden property from the most-derived declaring type toward its bases. A TwoWay path may end in a public write-only property: the initial target value uses `FallbackValue` (or null) because there is no readable source value, and platform-origin edits invoke the setter without a redundant-read comparison.

### Menu flyouts

The runtime builder supports a bounded `Button.Flyout` subset with static
`MenuFlyoutItem`, `ToggleMenuFlyoutItem`, `RadioMenuFlyoutItem`,
`MenuFlyoutSubItem` and `MenuFlyoutSeparator` entries. Menu entries accept
literal `KeyboardAcceleratorTextOverride` as display metadata. Executable
shortcuts use the separate `KeyboardAccelerators` property element with one or
more `KeyboardAccelerator` children, each declaring literal `Key` and optional
`Modifiers` (`Control`, `Shift`, `Menu`, `Windows`). The owning Window dispatches
matching key-down events to enabled menu entries, including nested submenu
entries. Duplicate key/modifier combinations in one Window are rejected with a
source-aware error. `KeyboardAcceleratorTextOverride` does not register a
shortcut by itself.
Items require literal `Text`, optionally accept a literal glyph through `Icon`
and `IsEnabled`, and may declare a `Click` handler resolved by the host.
`ToggleMenuFlyoutItem` additionally supports the literal Boolean `IsChecked`;
the native MenuItem supplies checkable visuals, but WCL registers the Click
transition explicitly because a Flyout StackPanel is not Avalonia's Menu interaction
host. WCL therefore owns checked-state changes rather than relying on Menu behavior. `RadioMenuFlyoutItem`
supports literal Boolean `IsChecked` and optional literal `GroupName`; radio
items with the same group name are mutually exclusive. `MenuFlyoutSubItem`
supports recursively nested static menu entries (up to eight submenu levels),
including separators and toggle entries. WCL supplies menu keyboard navigation
for the Flyout StackPanel host: Up/Down cycles enabled siblings and skips disabled
entries and separators; Home/End selects the first/last enabled sibling; Right
opens a submenu and focuses its first enabled entry; Left closes one submenu
level and returns to its owner; Escape closes the active submenu or dismisses the
root Flyout. Directional navigation uses the WCL keyboard focus ring, while
pointer focus does not. Tab/Shift+Tab retain native focus traversal. Nested submenu popup surfaces use the same WCL Surface, accent border, overlay radius and elevation as the root Flyout. Dynamic collections and standalone
flyouts are not supported. The feature is available
through `BuildRuntimeWindow`, not the legacy direct builder.

`ItemsControl.ItemsSource` supports a live OneWay binding to `IEnumerable`; when the source implements `INotifyCollectionChanged`, additions, removals, resets and source replacement refresh the presented item snapshot. `ItemsControl.ItemTemplate` supports an inline `DataTemplate` with one or more visual roots and item-level Binding paths; multiple roots are hosted in a vertical `StackPanel`. Typed item-container generation, selection, grouping, virtualization and cross-thread collection dispatch remain unsupported.


`ItemsControl`, `ListView`, and `ComboBox` share the backend-neutral `WclItemsSourceView` for source snapshots, observable collection and item-property subscriptions, and dotted `DisplayMemberPath` projection; each control retains its own item wrappers and selection semantics. The controls support live OneWay `ItemsSource` bindings to `IEnumerable`, observable collection refresh, `DisplayMemberPath` where applicable, and inline `ItemTemplate`/`DataTemplate` with item-level bindings. The Avalonia item collection retains original source objects when `ItemTemplate` or `DisplayMemberPath` is active. `ComboBox` and `ListView` expose `SelectedSourceItem` for the original object at the selected index; selection synchronizes with native Avalonia in both directions. A `SelectedIndex` requested before the first item snapshot, or beyond a currently partial bound snapshot, remains pending through subsequent updates and is applied once its index becomes available. `ListView` additionally supports multiple/extended selection, `GroupMemberPath` and optional virtualization. `ItemsControl` and `ComboBox` do not yet support grouping or virtualization. Source snapshots are bounded to 100,000 items; an oversized source or an enumerator failure retains the last valid snapshot and reports a warning through `IWclRuntimeDiagnosticSink` (`WCLITM001` / `WCLITM002`). Cross-thread source mutation is not supported; mutate the Runtime-owned object graph on its owning UI thread.


### ListView GridView parsing

The parser and backend-neutral IR recognize a restricted `ListView.View` / `GridView.Columns` declaration. Each `GridViewColumn` supports a literal `Header`, a simple `{Binding Path}` `DisplayMemberBinding`, and an optional positive numeric `Width`. The Avalonia ListView backend renders bound tabular rows and a sticky header outside the selectable item collection. Header and item rows share Auto column sizes, and the header follows the item's horizontal scroll offset. Headless/Skia tests cover alignment after resize and viewport clipping. Remaining checks include broader content/resize combinations and native desktop scrollbar appearance; the latter still requires a graphical desktop session.

### UI-thread synchronization for dynamic item controls

`ListView`, `ComboBox`, and `ItemsControl` marshal native Avalonia synchronization to `Dispatcher.UIThread` when their runtime state changes off the UI thread, coalescing bursts into a pending UI callback per control. The callback reads the latest state instead of capturing an older snapshot. While detached, both direct UI-thread synchronization and queued callbacks are skipped; reattaching the control requests a fresh synchronization. Headless integration regression cases cover worker-thread notifications while attached, queued-update suppression during detach, and latest-state synchronization on reattach for `ItemsControl`, `ComboBox`, and `ListView`. They also verify that `Window.Close()` detaches the collection observer and every per-item `INotifyPropertyChanged` observer. The tests use dedicated worker threads and explicitly pump the Avalonia UI dispatcher. This protects native Avalonia control mutation, but the notification has already reached the backend-neutral Runtime model: its snapshot, selection, and binding state are not protected by a dispatcher or locks. The supported contract is single-thread ownership of the complete Runtime object graph. Do not mutate a source collection or a bound model from a worker thread merely because the Avalonia adapter posts its native update; marshal the mutation itself to the owning UI thread.


### IR materialization limits

Before either Avalonia builder starts recursive control creation, it iteratively validates the complete reachable IR graph, including ordinary children, property-element items, and inline DataTemplate/ControlTemplate visual roots. Materialization is limited to 128 nested visual/template levels and 100,000 element occurrences. Cyclic IR graphs are rejected before materialization. This protects the backend from manually constructed or otherwise non-parser-produced IR that bypasses the parser's XML limits. Repeated references are counted for each materialization occurrence; normal parsed XAML is a tree and does not share nodes.


`WclXamlParser` rejects input above 16 MiB and element nesting deeper than 128 levels. `WclXamlParser.ParseFile` additionally checks the opened file length and enforces byte and decoded-character limits while reading. The bounded read prevents a file that grows or is replaced after an initial metadata check from bypassing the 64 MiB byte cap; BOM-based UTF encodings remain supported.


## Kotlin integration

The language-neutral Kotlin-facing API boundary and initial protocol proposal are documented in [KOTLIN_API.md](KOTLIN_API.md). The bridge is not implemented yet.


## Platform scope

Linux desktop is the only supported runtime target. CI builds on Ubuntu and runs the headless Runtime/integration and Skia rendering suites. These tests do not replace a graphical-session smoke test: release candidates must also be launched and exercised in a real Linux desktop session (window creation/close, resize, keyboard focus, text input/IME, clipboard, DPI/scaling and accessibility integration). Record the display session and distribution for manual results. Windows and macOS builds are not release gates and are not maintained.

`Wcl.Render` names WCL's rendering integration layer; it does not rename, wrap as WCL-owned code, or claim authorship of Avalonia. The `Avalonia.*` NuGet packages remain explicit third-party dependencies and are covered by `THIRD-PARTY-NOTICES.md`.


### PreviewHost layout inspector

Press **F12** in PreviewHost to toggle visual layout diagnostics. The inspector draws an outline around each visible control and shows details for the control under the pointer: type, XAML name, position and size, pointer-local coordinates, desired size, explicit width/height constraints, `Margin`, `Padding` (where supported), visual parent, style classes, visibility and enabled state. The overlay uses Avalonia's `OverlayLayer` and leaves the original `Window.Content` and WCL root presenter untouched. It is intended for visual/layout debugging and does not change the controls' own layout properties. Press F12 again to hide the overlays.

### Runtime layout diagnostics and Rider debugging

The Runtime reuses `IWclRuntimeDiagnosticSink` for layout diagnostics. PreviewHost always attaches a session to the built WCL visual-tree root:

- Default mode (`FailuresOnly`) records failed or invalid layout passes and warnings such as self-invalidated Measure/Arrange passes and Grid cell indexes that were clamped.
- `--layout-trace` enables high-volume per-pass tracing. Each `Measure` and `Arrange` record includes the element path, incoming constraint or final slot, desired/arranged/content geometry, validity state and elapsed time. Grid adds its Group 1–4 cell constraints, child DesiredSize, row/column and spans, plus the effective Auto/Pixel/Star track sizes, min/max limits and intermediate resolution checkpoints. The Avalonia bridge logs its incoming size, effective viewport constraint and Window ClientSize.

Example:

```bash
dotnet run --project Wcl.PreviewHost -- \
  --xaml Wcl.PreviewHost/Samples/ThemeGallery.xaml \
  --theme dark --allow-document-events --layout-trace
```

Each session writes a separate `wcl-preview-*.log`. The first writable location is `Wcl.PreviewHost`'s application output directory under `Logs/`; fallback locations are `$XDG_STATE_HOME/wcl/preview-host/logs`, `~/.local/state/wcl/preview-host/logs`, then the system temporary directory `WCL/PreviewHost/Logs`. From the repository, recent logs can be located with:

```bash
find Wcl.PreviewHost/bin ~/.local/state/wcl/preview-host/logs /tmp/WCL/PreviewHost/Logs \
  -type f -name 'wcl-preview-*.log' -printf '%T@ %p\n' 2>/dev/null | sort -nr | head
```

Stable layout diagnostic codes start with `WCLLAY`: `001`/`002` are Measure/Arrange failures; `003`/`004` identify invalidated or skipped passes; `005` adds Grid child-measure context; `006` reports a clamped cell index; `007` reports a clamped row/column span. Trace records use `101`–`104` for Measure, Arrange, Grid child/group and Grid track information. Every entry includes a monotonically increasing layout sequence and a visual-tree path; failures include the exception and the relevant input geometry.

In JetBrains Rider, useful breakpoint locations are `FrameworkElement.Measure`, `FrameworkElement.Arrange`, `WclGrid.MeasureCore`, `WclGrid.MeasureGroup`, `WclGrid.ArrangeCore`, and `WclRenderPresenter.MeasureOverride`. Use a conditional breakpoint for a named child or suspicious constraint, or a tracepoint with **Suspend** disabled to record values without stopping every layout pass. An exception breakpoint for `InvalidOperationException` is useful for re-entry and invalid desired-size failures. On Linux, rely on line/conditional/exception breakpoints and tracepoints rather than .NET data breakpoints.

For hosts other than PreviewHost, attach a session directly to a Runtime root with `WclLayoutDiagnostics.Attach(root, sink, WclLayoutDiagnosticMode.Trace)` and dispose the returned session when the visual tree is no longer active. The default mode is `FailuresOnly`; verbose tracing is opt-in because it can produce a large log and add measurable overhead.
