# WCL implementation plan

- **Status:** active roadmap; existing XAML/runtime milestones remain in progress. Kotlin/Native application hosting is a new architecture track, documented separately and not yet implemented.
- **Last reviewed:** 2026-12-31
- **Scope:** standalone WCL repository; Kotlin Designer remains a separate consumer through a versioned, language-neutral API.

## Product direction

WCL is a data-safe, WinUI-XAML-compatible runtime whose first rendering backend is Avalonia. The goal is to reproduce a useful subset of WinUI's XAML, object, property, layout, control, resource, binding, input, and visual semantics—not to reimplement DirectX/Windows composition or claim binary compatibility with arbitrary WinUI applications.

The runtime model must not depend on Avalonia. Avalonia-specific objects belong behind `Wcl.Avalonia`. The parser must not instantiate CLR types or execute markup extensions, event handlers, or arbitrary application code.

## Milestones

### Phase 0 — Stabilize the vertical slice

- [x] Keep parser, IR, compatibility registry, Avalonia builder, preview host, and headless tests in separate projects.
- [x] Verify Linux build and headless tests on B85M.
- [x] Verify an actual Preview Host launch and basic button interaction on a Linux desktop (user-confirmed).
- [x] Correct stale prototype notes and keep this plan linked from `ai/logics/`.

**Exit criteria:** documented current state; reproducible build/test commands; no claim of full WinUI compatibility.

### Phase 1 — Runtime foundation

- [x] Add `Wcl.Runtime`, with no Avalonia package or project reference.
- [x] Implement `DependencyObject`, `DependencyProperty`, metadata, validation, change callbacks, local values, defaults, and clear-value behavior.
- [x] Add owner/attached-property registration semantics and tests for them.
- [x] Document full property precedence and inheritance as deferred; retain a narrow local/visual-state overlay as a separate template prerequisite.
- [x] Document public API and invariants in `wcl/Wcl.Runtime/README.md`.

**Exit criteria:** Runtime builds independently; tests prove default/local/clear/validation/callback and attached-property behavior; dependency graph confirms no Avalonia reference.

### Phase 2 — XAML document semantics and layout

- [x] Extend IR to preserve property-element nodes and attached-property attributes without losing source locations.
- [x] Parse `Grid.RowDefinitions` / `Grid.ColumnDefinitions` and `RowDefinition` / `ColumnDefinition`.
- [x] Implement the initial Grid sizing (`Auto`, pixel, star), row/column placement and spans in the preview model/backend.
- [x] Map Grid definitions and attached placement to Avalonia Grid only in the backend.
- [x] Add parser, layout translation, and headless tests for multiple rows/columns, attached properties, and invalid definitions.

**Implementation criteria:** parser/backend tests cover the documented two-row layout and no attached property is silently ignored. **Manual check completed:** user confirmed the header and button appear in the intended two rows and the button receives clicks.

### Phase 3 — Framework element and visual tree

- [x] Define initial WCL `UIElement`, `FrameworkElement`, panel/content abstractions, parent ownership, cycle prevention, and namescope independent of Avalonia.
- [x] Add an initial backend-neutral `Measure` / `Arrange` contract and geometry types.
- [x] Define direct/tunnel/bubble routed-event dispatch, class-handler ordering, handled state, and handled-events-too semantics independent of Avalonia.
- [x] Implement initial vertical/horizontal StackPanel measure/arrange algorithms, spacing, collapsed-child exclusion, margin consumption, and alignment geometry.
- [x] Add TextBlock `NoWrap` / `Wrap` semantics and verify width-sensitive remeasurement in the Avalonia host.
- [x] Support Window `MinWidth` / `MinHeight` constraints and verify they reach the native Avalonia window.
- [x] Complete resize-focused layout validation across Grid track types, nested panels, min/max constraints, and small-window overflow/clipping behavior. Regression coverage includes zero/infinite constraints, Pixel/Auto/Star combinations, empty axes, spans, collapsed children, row/column spacing, repeated host-size Measure/Arrange passes, nested Grid/StackPanel remeasurement, narrow-window MinWidth overflow, and Avalonia presenter resize. The root presenter clips at the Window viewport; per-element ClipToBounds rendering and transformed nested clipping are separately covered by Skia/headless regressions.
- [x] Implement Grid measure/arrange algorithms and connect WCL runtime geometry to the Avalonia backend.
- [ ] Define focus, enabled-state inheritance, padding, clipping, and transforms behavior. `IsEnabled` now distinguishes the local value from backend-neutral `IsEffectivelyEnabled`, calculated through FrameworkElement ancestors; ancestor changes and subtree reparent/replace operations notify affected descendant proxies, including through non-FrameworkElement nodes. Focus now has a backend-neutral `WclFocusManager` for tab-stop discovery, `TabIndex` / visual ordering, wraparound Next / Previous navigation, programmatic focus and focus-state tracking. The top-level Avalonia presenter supplies the native focus host and routes Tab / Shift+Tab through the Runtime manager; nested presenters share that manager. Runtime `IsFocused` mirrors host focus notifications with routed-event source filtering and teardown. Nested logical focus scopes retain the last focused descendant per scope and restore it automatically when Tab or directional navigation enters a scope from outside; first-time entry preserves the navigation-selected target, and leaving a nested scope does not pull focus back into it. Alt-triggered underlined access-key cues are implemented for Button/CheckBox text in the active effective access-key scope. `IsAccessKeyScope` and `AccessKeyScopeOwner` provide independent and shared scopes. Avalonia now displays floating KeyTip badges with placement modes, offsets, target override, display-request/dismiss events and Escape dismissal. Access-key activation consumes layout/IME text input with current-culture matching, and AccessKey supports OneWay/OneTime Binding plus literal Style setters; resource-based localization and full focus/input parity remain open. Directional spatial navigation now maps RenderTransform / RenderTransformOrigin through ancestors and clips polygons against transformed ClipToBounds ancestors. `WclPanel.ZIndex` is an attached Runtime property mapped to Avalonia `Visual.ZIndex`; equal values preserve stable visual-child order. `FocusManager.IsSpatialNavigationOccluder=True` is an explicit caller contract that the element paints its entire arranged rectangle fully opaque. Directional navigation computes the union of up to 32 front-most declared occluders per candidate, preserves partially covered candidates and ignores occluders beneath a non-opaque ancestor. Exact paint coverage is deliberately not inferred from Background because many controls render through Avalonia templates. Union coverage by multiple occluders is implemented with a bounded vertical sweep over up to 32 intersecting opaque polygons per candidate; above that limit WCL conservatively avoids union-based exclusion. Partial-visible-area scoring, arbitrary non-rectangular clips/geometry, alpha sampling, and platform-specific XYFocus overrides remain open. `IsHitTestVisible` has Runtime, Avalonia, literal XAML, OneWay/OneTime Binding, TemplateBinding, literal Style setters and live Boolean DynamicResource support. The builder materializes keyed `x:Boolean` resources for the supported Boolean DynamicResource targets. `ClipToBounds` has Runtime, Avalonia, literal XAML, Binding, TemplateBinding, DynamicResource and Style support; Skia pixel clipping and transformed hit-testing through nested clipping ancestors are covered. Render transforms support translate/scale/rotate, groups and normalized origin, with Skia pixel and headless pointer checks. Whole-transform/origin Binding, TemplateBinding, typed Static/DynamicResource, resource-backed Style setters and VisualState transform/origin setters are implemented; Avalonia `TransformOperationsTransition` / `RelativePointTransition` provide generated property transitions. Transform component subproperties remain literal-only, VisualState transform setters currently require StaticResource, and full WinUI Storyboard/keyframe/Composition animation parity remains open. `FrameworkElement.Padding` is now one shared dependency property consumed by base Measure/Arrange, with `ContentRect` exposing the inner layout bounds. XAML literal values, Binding, TemplateBinding, Static/DynamicResource, Style and visual-state setters use that property rather than control-specific copies. Avalonia templated-control proxies forward padding to native controls to avoid double insets; generic/text proxies use WCL's content rectangle. Remaining advanced spatial navigation, keytip/layout-aware access-key behavior and full input parity, plus transform-component bindings and full Storyboard/Composition animation parity, keep this broader Phase 3 item open.

### Phase 4 — Resources, styles, and templates

- [x] Preserve element-level resource dictionary entries and `x:Key` in the parser IR.
- [x] Add backend-neutral runtime resource dictionaries, merged dictionaries, and visual-ancestor scoped lookup.
- [x] Parse the narrow `{StaticResource Key}` syntax into a typed, data-only IR reference without executing markup extensions.
- [x] Resolve a safe `StaticResource` subset for `Background` / `Foreground` in the Avalonia runtime builder, including local and parent scopes.
- [x] Add `Thickness` resource materialization and resolve `Padding` / `Margin` references.
- [x] Add finite non-negative `x:Double` resource materialization and resolve `Width`, `Height` and `Opacity` references.
- [x] Add backend-neutral theme dictionaries (Default/Light/Dark/HighContrast), inherited RequestedTheme / ActualTheme, visual-scope theme-aware lookup, and disposable typed DynamicResource expressions that refresh on dictionary, theme, and reparenting changes.
- [x] Parse typed XAML DynamicResource references and materialize the supported property subset as live Avalonia runtime bindings.
- [x] Inject application resources as the lowest-precedence scope and allow BuildRuntimeWindow to select the initial application theme for the runtime tree; changing the root RequestedTheme refreshes live theme resources.
- [x] Add an initial Style/Setter subset with implicit TargetType styles, explicit StaticResource style references, target/property validation, typed common setters, and dependency-property style-source precedence. Selectors, BasedOn, triggers, dynamic replacement and broad property coverage remain deferred.
- [x] Materialize typed DataTemplate IR for Button and ContentPresenter in the Avalonia runtime path, including inherited content DataContext and parent resource scopes.
- [x] Add an initial Button ControlTemplate path with one visual root, template replacement, and recursive binding cleanup.
- [x] Extend TemplateBinding to Content, Padding, Width, Height, Margin, alignments, Visibility, IsEnabled, Opacity, Focusable, TabIndex, and AutomationProperties.Name / HelpText / AutomationId, with live updates and target-property validation. The parser accepts simple dotted attached-property paths only.
- [x] Add per-instance ControlTemplate namescopes, runtime element names, duplicate-name validation, and scope replacement when a template is replaced.
- [x] Add protected template-part lookup and an `OnApplyTemplate` lifecycle hook invoked after replacement or clearing.
- [x] Add declarative `[WclTemplatePart]` contracts with required/optional part validation and structured diagnostics.
- [x] Add dependency-property value-source precedence for local and visual-state values.
- [x] Add backend-neutral visual-state groups, states, and manual/group-scoped `GoToState` against the current template root.
- [x] Implement typed setter target resolution, safe XAML materialization, and local-value restoration.
- [x] Define deterministic cross-group overlay precedence as a WCL policy; roll back individual value-source mutations when property-changed callbacks throw.
- [x] Drive Button CommonStates / FocusStates from Avalonia pointer, capture, focus and effective inherited enabled-state changes.
- [x] Enforce one-root ownership for visual-state groups, unique state names across each template collection, and group state-change notifications.
- [x] Retain values in both public typed Setter factories, validate values during template materialization, and support nullable dependency-property values.
- [x] Make multi-property state transitions transactional across callback failures, with reverse-order rollback and conflict tests.
- [x] Add structured runtime diagnostics for programmatic templates: stable codes/severity, immutable snapshots and change notifications for template-part warnings, plus typed validation exceptions for duplicate names and missing roots.
- [x] Add a bounded `VisualTransition` subset: one `GeneratedDuration` per group, applied to supported Avalonia opacity/layout setters; defer Storyboard/keyframe animation and automatic StateTriggers.
- [ ] Expand template support to additional owners, template resources, selectors, and full WinUI lifecycle semantics.
- [x] Add the first WCL-owned Button template with template-bound content/surface properties and WCL pointer-over, pressed, and disabled palette states. Add a WCL TextBox visual layer (surface, pointer-over surface/border, focus border, caret and selection palette) by styling Fluent template parts while retaining Avalonia's required TextPresenter/ScrollViewer editing pipeline; support TextWrapping and AcceptsReturn for multiline editing. A fully independent TextBox template remains deferred until parity can be demonstrated.

**Exit criteria:** a sample can define and resolve local resources/styles predictably; unsupported template features produce source-aware diagnostics.

### Phase 5 — Controls and input

- [x] Add CheckBox with a WCL-owned indicator template, nullable `IsChecked`, `IsThreeState`, and Click/Checked/Unchecked event paths. Three-state interaction and indeterminate visuals are supported; TwoWay `IsChecked` accepts writable Boolean or nullable-Boolean source properties. Complete focus/accessibility semantics remain deferred.
- [x] Add an initial ScrollViewer wrapper with single content, scrollbar visibility and bring-into-view settings, delegating viewport/offset/scrollbar mechanics to Avalonia.
- [x] Add an initial ComboBox subset with static ComboBoxItem strings, backend-neutral SelectedIndex, OneWay/TwoWay Binding and Style setters, and routed SelectionChanged; Avalonia supplies popup and keyboard interaction. Add WCL ComboBox and ComboBoxItem visual layers for palette, sizing, surface shape and pointer/focus/selected/disabled states without replacing the native popup template. Centralize light/dark semantic colors in WclPalette and publish them as application resources.
- [x] Add initial ItemsControl support and live `ItemsSource` OneWay binding to `IEnumerable`; sources implementing `INotifyCollectionChanged` refresh on collection changes and source replacement. Add inline `ItemTemplate`/`DataTemplate` support with one or more visual roots (multiple roots are wrapped in a vertical StackPanel) and data-context bindings against each original source object. `DisplayMemberPath` is also supported as a fallback text template when `ItemTemplate` is absent. Runtime snapshot mutation remains owner-thread-only; worker notifications are dispatched and coalesced. Typed containers, selection, grouping and virtualization remain deferred.
- [x] Add the initial ListView subset with static ListViewItem strings, backend-neutral single SelectedIndex, OneWay Binding/Style setters, and routed SelectionChanged. The current extension also supports live OneWay `ItemsSource`, observable collection refresh, `DisplayMemberPath`, inline `ItemTemplate`/`DataTemplate`, original source-item access and bidirectional native SelectedIndex synchronization. Multi-selection, grouping, virtualization and WinUI-specific accessibility semantics remain deferred.
- [x] Add a bounded Button.Flyout subset with static MenuFlyoutItem, ToggleMenuFlyoutItem, RadioMenuFlyoutItem, MenuFlyoutSubItem and MenuFlyoutSeparator entries. Literal Text, optional glyph Icon and IsEnabled, literal Boolean IsChecked, radio GroupName exclusivity, displayed key gesture metadata, actual `KeyboardAccelerator` dispatch, and explicit Click handler resolution are supported. Literal `KeyboardAccelerators` property elements accept `Key` and `Modifiers`; the Window routes matching key-down events to enabled menu items, and duplicate gestures within one Window are rejected. Avalonia native Flyout/MenuItem provide popup and checkable menu interaction; recursive submenus are limited to eight levels and dynamic collections remain deferred. Runtime builder only.
- [ ] Expand controls incrementally: NavigationView based on demand.
- [x] Add a keyboard/accessibility bridge: WCL dependency properties for Focusable, TabIndex and AutomationProperties Name/HelpText/AutomationId, supporting literals, OneWay/OneTime Binding and Style setters with local-over-style precedence. Native Avalonia controls retain keyboard/focus behavior; these properties are not TwoWay targets. Keep visible WCL focus indicators for Button and CheckBox.
- [ ] Verify assistive-technology exposure on supported desktop platforms and implement the remaining WinUI-specific focus/accessibility semantics. Native Tab / Shift+Tab traversal order is now covered by a shown-window headless integration test, including non-sequential TabIndex values.
- [ ] Keep control semantics in WCL and rendering details in the backend.

### Phase 6 — Binding and application integration

- [x] Add inherited runtime DataContext with local override/clear behavior and change notifications.
- [x] Parse a data-only single-property Binding path and resolve it for TextBlock.Text / TextBox.Text in the Avalonia runtime builder.
- [x] Add `Binding Mode=OneTime` as a deferred snapshot after initial tree/namescope/DataContext assembly, without source, DataContext, namescope or visual-tree subscriptions; preserve FallbackValue and TargetNullValue. It is materialized across the currently supported runtime binding targets.
- [x] Add binding disposal/error lifecycle guarantees: Dispose is idempotent, recursive subtree cleanup detaches every observable binding path and DynamicResource expression, ListView/ItemsControl/ComboBox dispose their ItemsSource collection and per-item property observers, successful generated-content replacement cleans its old subtree only after visual ownership validation; rejected reparent/cycle attempts preserve the previous subtree and bindings; a template that returns the same visual instance does not dispose that still-present subtree. Window close cleans the runtime root, and failed initial Binding/TemplateBinding path or target-apply operations roll back any subscriptions; later live TemplateBinding apply failures are contained and can recover on a subsequent source update. OneTime adds no source subscriptions.
- [x] Extend TwoWay Binding to `CheckBox.IsChecked`, `ComboBox.SelectedIndex`, and `ListView.SelectedIndex` through explicit platform-origin target changes, without binding-application echo loops. Regression coverage includes DataContext, ElementName and RelativeSource sources plus intermediate-object replacement. `TextBox.Text` retains scalar and nullable write-back behavior; all TwoWay paths require a public source setter.
- [ ] Extend Binding validation and target coverage further. Explicit/default OneWay, OneTime, scalar FallbackValue/TargetNullValue, and the current constrained TwoWay targets are materialized. OneWay targets include common FrameworkElement properties (Width, Height, Margin, alignments, IsEnabled, Opacity, Visibility), including panel and Border paths with native alignment synchronization. Added live OneWay bindings for TextBlock/TextBox.TextWrapping, TextBox.AcceptsReturn / IsReadOnly / MaxLength, CheckBox.IsThreeState, Button/TextBox.Padding, ScrollViewer scrollbar visibility / BringIntoViewOnFocusChange, and `Window.Title`. `TextBox.IsReadOnly` is a backend-neutral Runtime dependency property synchronized to Avalonia; it supports literal values, OneWay/OneTime Binding and literal Style setters, while TwoWay is rejected. `TextBox.MaxLength` is a non-negative Runtime integer property (zero means unlimited), synchronized to Avalonia and supported for literals, OneWay/OneTime Binding, `StaticResource` / `DynamicResource` backed by `x:Int32`, and literal or resource-backed Style setters; dynamic subscriptions follow Runtime visual lifetime, invalid values are rejected and TwoWay is unsupported. `TextBox.IsReadOnly` now supports `StaticResource` / `DynamicResource` backed by `x:Boolean` or Boolean resource values, including Style setters; dynamic subscriptions follow Runtime visual lifetime and TwoWay is unsupported. `TextBox.AcceptsReturn` supports Boolean StaticResource/DynamicResource values and Style setters; `TextBox.TextWrapping` supports typed `WclTextWrapping` StaticResource/DynamicResource values and Style setters. Both dynamic resource paths are detached with the Runtime visual lifetime. `CheckBox.IsThreeState` now supports Boolean `StaticResource` / `DynamicResource` values and resource-backed Style setters. `ScrollViewer.HorizontalScrollBarVisibility` and `VerticalScrollBarVisibility` support typed `WclScrollBarVisibility` resources, while `BringIntoViewOnFocusChange` supports Boolean resources; all three properties support resource-backed Style setters and detach dynamic subscriptions with the Runtime visual lifetime. Window title supports OneWay/OneTime DataContext and ElementName sources, is owned by the root Runtime visual, and is detached on close; TwoWay and bindings without a root visual are rejected. Framework Binding conversion now rejects malformed Boolean, enum, integer, size, thickness, point, transform and opacity values with source-aware `WclException`s instead of silently coercing them to `false`, enum zero, `-1`, `Auto`, zero thickness or opacity one. Opacity is range-checked before assignment; typed geometry values are validated before reaching dependency properties. Property-specific null defaults are retained. A failed live target conversion leaves the last valid target value intact, surfaces the source-aware exception to the notifying caller, and can recover on a later valid update. Remaining control-specific properties and parity outside this converted target set are open.
- [x] Add one-way `ElementName` bindings through active namescopes and `RelativeSource FindAncestor` with `AncestorType` / `AncestorLevel`; re-resolve on name registration and visual-tree reparenting. The current Avalonia builder materializes these sources for `TextBlock.Text`, `TextBox.Text`, and `Content` on Button, Border, and ContentPresenter.
- [ ] Research `x:Bind` separately; it requires compile-time code generation and is not part of the initial runtime subset.
- [ ] Keep the Designer ↔ WCL preview/update contract separate from the Kotlin application ABI; define it only as needed for editor integration.
- [ ] Keep Kotlin `xaml-core` authoritative for editing and round-trip preservation.

### Phase 7 — Composition, animation, and compatibility hardening

- [ ] Add a practical subset of transforms, opacity, clipping, transitions, and animations using Avalonia facilities. Opacity and `ClipToBounds` are implemented, including pixel-level clipping checks. `RenderTransform` supports translate/scale/rotate, nested groups and normalized origin; Skia verifies transformed pixels and Avalonia.Headless verifies translated/scaled/rotated pointer targeting, clipping and `IsHitTestVisible`. Whole-transform and origin Binding, TemplateBinding, typed Static/DynamicResource, resource-backed Style setters and VisualState setters are implemented. Generated Avalonia property transitions use `TransformOperationsTransition` and `RelativePointTransition`. Transform subcomponent values are still literal-only; VisualState RenderTransform setters currently require StaticResource (origin is literal), and full WinUI Storyboard/keyframe/Composition animation parity remains open.
- [ ] Evaluate effects and advanced composition features individually; do not promise full Microsoft.UI.Composition compatibility.
- [ ] Maintain a compatibility matrix for supported, partial, unsupported, and intentionally unsafe features.
- [ ] Implement WCL Runtime Host loading of Kotlin/Native shared libraries (`.so` on Linux; `.dll` on Windows) and the `wcl_app_start` Application ABI described in `docs/architecture/kotlin-application-host.md`. The proposed C header and Linux x86-64 Kotlin/Native export/struct proof of concept exist; host loading is not implemented.
- [ ] Implement the UI ABI for Kotlin-supplied XAML, state updates and callbacks.
- [ ] Implement the Host ABI for diagnostics, lifecycle, logging and negotiated capabilities.
- [ ] Prove WCL-owned Avalonia windows, event round-trips and deterministic shutdown on Linux and Windows. Foreign-window embedding is deferred.
- [ ] Add cross-platform CI and real desktop smoke tests where runners permit.

**Exit criteria:** documented feature matrix, reproducible CI, and clear compatibility claims.

## Deferred issue: lower content clipped in responsive layout

- **Status:** the automated 640×360 → 240×360 resize reproduction now passes with a real headless Window lifecycle and Skia pixel assertions. Keep manual desktop confirmation open until the Preview Host is rechecked against the user's original screenshot.
- **Observed:** the earlier desktop preview showed the upper paragraph wrapping while the lower content appeared as a thin horizontal strip. Earlier geometry-only headless tests did not catch it.
- **Current evidence:** `Wcl.SkiaTests` now shows the Window at 640×360, resizes it to 240×360, pumps the Avalonia dispatcher, and renders the actual presenter through Skia. The lower TextBlock has positive native desired geometry and produces visible pixels, including pixels in its bottom text band. The test also checks the actual 240×360 client size.
- **Required follow-up:** manually recheck the Preview Host at the same dimensions. If the desktop still clips, capture that exact frame and compare its lower Border/TextBlock bounds and effective clip region with the automated Skia frame. Extend the size matrix for intentionally short viewports; a Star row with no remaining space may legitimately collapse, so those cases need an explicit scroll/minimum-size policy rather than an arbitrary pixel assertion.
- **Acceptance criteria:** automated Skia pixel regression passes at the reported width-change scenario; desktop confirmation remains pending. Keep broader content-clipping and GridView pixel checks separate from this sample.
- **Product impact:** not yet established beyond the sample. Do not infer broad usability from one responsive layout.


## New product direction: WCL-hosted Kotlin applications

- **Status:** architecture proposal and proposed C ABI v0 header recorded; Linux x86-64 Kotlin/Native export/struct proof of concept passes. WCL host integration has not started.
- WCL is the host process and owns Avalonia, the native window, UI thread and rendering.
- Kotlin/Native is compiled as a shared library and exports `wcl_app_start` through a stable C ABI.
- Kotlin provides UI descriptions (initially XAML), application state and event callbacks. WCL parses and renders the UI and forwards input events to Kotlin.
- The contract is split into Application ABI (startup/lifecycle), UI ABI (XAML/state/events) and Host ABI (capabilities/diagnostics/services). The proposed window-management capability gives Kotlin opaque handles to WCL-owned windows and covers title, PNG icon, show/hide/close and close notifications.
- The initial design uses a WCL-owned top-level window. Embedding an Avalonia surface into a Kotlin-owned HWND/X11/Wayland window is explicitly deferred.
- Native libraries are trusted executable code; XAML remains untrusted data and cannot request arbitrary library loading.
- See [`docs/architecture/kotlin-application-host.md`](docs/architecture/kotlin-application-host.md) for ownership, shutdown order, security constraints and the minimal proof of concept.

## Engineering rules

1. `Wcl.IR` and `Wcl.Runtime` must not reference Avalonia or WinUI assemblies.
2. `Wcl.Parser` parses data only. It never performs type activation or executes XAML code.
3. Unsupported syntax/properties must fail with source-aware diagnostics; never silently drop semantics.
4. Add tests with each behavior. A project compiling is not proof of compatibility.
5. Keep each milestone small enough to review and revert independently.
6. Update this plan and the relevant `ai/logics` note in the same change that materially changes implementation status.
7. Do not modify existing Kotlin modules as part of WCL runtime work unless a separately reviewed integration milestone requires it.

## Runtime diagnostics and host error handling

WCL now has a backend-neutral Runtime diagnostic record and host-owned sink contract. Binding source-read, TwoWay conversion/write-back, and DynamicResource lookup/type/apply/re-entrancy failures can be reported with stable codes, severity, operation, path, exception details, and parsed-XAML source coordinates. Sink exceptions are contained. The Avalonia runtime builder now reports fatal `BuildRuntimeWindow` failures through the optional sink (`WCLBLD001`) and rethrows the original exception; source coordinates are retained for `WclException`. Parser failures happen before the builder boundary and remain source-aware `WclException` values. PreviewHost now catches XAML file-load, parse, and Runtime-build failures during Avalonia startup, writes full exception details to stderr, and opens a fallback error window. Command-line option errors remain stderr + exit code 2 before UI startup. PreviewHost now writes a per-session UTF-8 log (application directory → platform user-state directory → temp fallback; Linux follows XDG_STATE_HOME / ~/.local/state), routes Runtime diagnostics into it, and records Avalonia dispatcher, process-level, and unobserved-task exceptions. PreviewHost now atomically transitions to a fatal state on an unhandled Avalonia UI-dispatcher exception, replaces the preview with a fatal error window, and closes the potentially inconsistent preview window. Process-level unhandled exceptions remain log-only because the process may already be terminating.

Remaining implementation, before stabilizing the public ABI:

1. [x] Add backend-neutral Runtime diagnostic records and a host-owned `IWclRuntimeDiagnosticSink` contract. Keep diagnostic production separate from presentation and logging; Runtime assumes no writable log path.
2. [x] Report recoverable Binding and DynamicResource failures, preserving the existing fallback or failure behavior. Cover source getter failures, TwoWay conversion/write-back, resource type mismatch and reentrant refresh exhaustion.
3. [x] Add a PreviewHost startup error boundary and a controlled UI-update fatal boundary. File loading, parsing and Runtime construction show a fallback error window; unhandled UI-dispatcher callback exceptions atomically enter fatal state, replace the preview with a fatal error surface, and close the old preview window. Process-level unhandled exceptions are log-only.
4. [ ] Extend tests for startup failures, runtime callback failures, duplicate/noisy error suppression and deterministic shutdown. Builder-boundary tests verify source-aware fatal diagnostics, preservation of the original exception, and containment of a throwing sink. Headless tests now cover startup/fatal error-window content and session-log fallback to the next writable directory or stderr; full App startup/dispatcher-failure integration and actual desktop shutdown behavior still need dedicated coverage. The host lifecycle state machine has unit coverage for normal startup, fatal transition, stop, and concurrent duplicate fatal notifications.
5. [x] Add PreviewHost session logging with writable-path fallback and route Runtime diagnostics plus dispatcher/process/unobserved-task exceptions into it. Unhandled dispatcher exceptions are logged but not marked handled.
6. [x] Add a controlled fatal UI-update state and readable fatal error surface. The host does not attempt to recover or resume the potentially inconsistent Runtime tree; users must restart the preview.

## Current execution queue — foundation first, public API last

The order below is deliberate: later layers must consume stable semantics from earlier ones. Avoid expanding the external API or Kotlin host while these contracts are still moving.

1. **Dependency-property and state-source semantics.** Make Local / Style / VisualState precedence deterministic, preserve source priority across failed mutations and transitions, define callback/reentrancy rules, and cover duplicate setters and multi-property rollback. Current slice: explicit last-applied Style source ordering and rollback, duplicate VisualState setter rejection, and same-property callback mutation rejection.
2. **Runtime ownership and dispatch.** Initial enforcement captures each DependencyObject creation thread and guards DP, visual tree, layout results, routed events, namescopes, template state, bindings, item snapshots and Avalonia builder materialization. Resource entries are synchronized separately and external notifications enter through dispatchers. The `BuildRuntimeWindow` callback audit is complete: proxy/presenter subscriptions have explicit owners and unsubscribe actions; close cancels pending native synchronization, disposes binding subscriptions, removes Runtime routed-event handlers, tears down generated template roots and Flyout callbacks, and unregisters Window keyboard accelerators. The separate legacy native `BuildWindow` path now owns resolved Button/CheckBox/ListView/ComboBox handlers and detaches them in reverse order on Window close or partial-build failure. Regressions verify native events stop forwarding after close. Custom source event remove accessors that refuse to detach remain an external limitation. Do not make the Runtime appear generally thread-safe.
3. **Layout and invalidation foundation.** Generation-based Measure/Arrange validity preserves invalidation raised during callbacks, rejects same-element cross-phase reentrancy, and prevents Arrange from publishing geometry after an invalid Measure. Resize/constraint tests now cover available-size changes, parent propagation, Grid track types, nested panels and small viewport clipping. GridView backend conformance includes Skia pixels, Auto/shared-size alignment after resize, horizontal offset synchronization and viewport clipping. Keep layout rules backend-neutral; Avalonia should schedule and render, not silently own WCL semantics.
4. **Resource, binding and lifecycle contracts.** Finish deterministic apply/clear/replace behavior, owner-thread disposal, subscription rollback, DataContext/name/tree re-resolution and diagnostic consistency. Retain the restricted data-only parser boundary.
5. **Template and visual-state lifecycle.** Strengthen target/property uniqueness, template replacement, namescope ownership, state rollback and cleanup before adding more template features. Template resources, selectors and complete WinUI lifecycle semantics remain deferred.
6. **Control semantics.** Expand the already-started controls only after the Runtime contracts stabilize: selection, collections, GridView, focus, keyboard, accessibility and remaining documented WinUI behaviors. NavigationView remains demand-driven.
7. **Backend conformance.** Add Skia pixel tests for transforms, clipping, GridView overflow and short viewports; verify transformed pointer targeting and real desktop behavior. Avalonia remains the first backend, not the authority for WCL semantics.
8. **Compatibility and security evidence.** Build a supported/partial/unsupported/unsafe compatibility matrix; validate untrusted XAML behavior, diagnostics, teardown and Linux/Windows builds. Run the broader audits here, against a stable implementation.
9. **Public API and application hosting.** Only after the Runtime and feature boundaries settle: freeze the C# surface, implement the Kotlin/Native loader and Application/UI/Host ABI, then build the Designer ↔ WCL versioned bridge. The Linux ABI POC is not a loader implementation.

The responsive-layout 640×360 → 240×360 Skia regression already passes, but the original desktop Preview Host sample still needs manual confirmation. Kotlin/Native hosting remains a later integration milestone; foreign-window embedding is not planned.

## Verification commands

From `wcl/`:

```bash
dotnet restore Wcl.sln
dotnet build Wcl.sln
dotnet test Wcl.Tests/Wcl.Tests.csproj
```

On systems with a newer runtime but no .NET 10 runtime, use `DOTNET_ROLL_FORWARD=Major` for test execution if needed. Run the Preview Host from a graphical session:

```bash
dotnet run --project Wcl.PreviewHost
```

- [x] Add basic `MenuFlyoutSeparator` support to `Button.Flyout` with WCL theme styling.

- [x] Add literal glyph icons to `MenuFlyoutItem` without coupling WCL Runtime to Avalonia icon types.

- [x] Add `ToggleMenuFlyoutItem` with literal `IsChecked` initialization and Avalonia native checkbox toggle semantics; dynamic bindings remain deferred.

- [x] Add recursive `MenuFlyoutSubItem` materialization with nested items, separators and toggle entries; cap nesting at eight levels.

- [x] Add `RadioMenuFlyoutItem` with literal `IsChecked` and `GroupName`, enforcing exclusive selection among same-scope sibling items (including nested submenus).

- [x] Support literal `KeyboardAcceleratorTextOverride` as display metadata, separately from executable shortcuts.

- [x] Parse `MenuFlyoutItem.KeyboardAccelerators` property elements with literal `KeyboardAccelerator Key` / `Modifiers`, register them on the owning Window, dispatch to enabled menu items (including nested entries), and reject duplicate gestures in one Window.

- [x] Extend `ListView` with live OneWay `ItemsSource`, observable collection updates, `DisplayMemberPath` and inline `ItemTemplate` data bindings. Avalonia preserves original source objects in its item collection; the backend-neutral runtime exposes `SelectedSourceItem` for retrieving the original object by selected index while retaining `SelectedItem` as a display snapshot. SelectedIndex synchronizes from native selection. Multi-selection, grouping, virtualization and cross-thread dispatch remain deferred.

- [x] Extend `ComboBox` with live OneWay `ItemsSource`, observable collection refresh, `DisplayMemberPath`, inline `ItemTemplate`/`DataTemplate`, original source-item access through `SelectedSourceItem`, and bidirectional native `SelectedIndex` synchronization. Multi-selection and cross-thread collection dispatch remain deferred.


### Shared list-source model (implemented)

`Wcl.Runtime.WclItemsSourceView` now centralizes `ItemsSource` snapshots, `INotifyCollectionChanged` subscription lifecycle, source replacement, static-item snapshots, and dotted `DisplayMemberPath` projection. `ItemsControl`, `ListView`, and `ComboBox` consume this model while keeping control-specific item records, templates, and selection behavior. Selection in `ListView` and `ComboBox` is reconciled against previous/current source snapshots: reference-type items retain selection through insertion and move operations, while removal of the selected object clears selection. Collection and item-property notifications are routed through the injected Runtime dispatcher before snapshots/subscriptions are updated or `Changed` is raised; Avalonia native synchronization is a separate UI-dispatcher layer. Runtime snapshots remain owner-thread state, and concurrent mutation of the underlying enumerable while a snapshot is being read is unsupported.


### ListView GridView

- [x] Add backend-neutral GridView column definitions to Wcl.IR.
- [x] Parse and validate the restricted `ListView.View` / `GridView.Columns` structure, including Header, simple DisplayMemberBinding paths, and positive Width.
- [x] Add parser regression tests for valid columns and missing bindings.
- [x] Carry parsed GridView columns into the backend-neutral `Wcl.Runtime.WclListView` model and render data rows with one bound cell per column in Avalonia. Fixed pixel widths and Auto columns are represented in the native row grid; regression coverage verifies the model and generated row structure.
- [x] Render a sticky GridView header outside the selectable Items collection. Header and item rows use matching shared-size groups; the header stays above vertical scrolling and mirrors the item ScrollViewer horizontal offset. Headless integration coverage verifies the header cells, separate scroll viewers, and unchanged item selection/count.
- [x] Verify fixed-width header/data column alignment and horizontal scrolling under a constrained headless viewport. Integration coverage compares both column origins and verifies that changing the item ScrollViewer offset moves the header ScrollViewer to the same horizontal offset. The test applies FluentTheme because Avalonia's ScrollViewer template is theme-provided.
- [x] Verify that live observable ItemsSource additions continue to use the GridView row template and preserve original source objects; regression coverage checks the newly materialized row and its shared-size metadata.
- [x] Verify Auto/shared-size column geometry across multiple rows with different content widths and after resizing the host window. Headless integration coverage compares measured widths across header and both rows, then repeats the checks at a narrower window width.
- [x] Verify viewport clipping is enabled on both header and item ScrollContentPresenter instances under a constrained headless viewport. This checks clipping configuration, not pixel-level raster output.
- [ ] Verify final visual behavior in Skia and desktop rendering, including pixel-level clipping, scrollbar appearance, and Auto/shared-size columns under broader content and resize scenarios. Skia now verifies Auto/shared-size header and row alignment after window resize, horizontal scroll synchronization, and absence of text pixels beyond the clipped item viewport; native desktop scrollbar appearance still requires a graphical-session check.

- [x] Marshal `ListView`, `ComboBox`, and `ItemsControl` source notifications through the injected Runtime dispatcher, then coalesce native synchronization on Avalonia's UI dispatcher. Runtime snapshots stay owner-thread-only and concurrent mutation of the underlying collection remains unsupported. Dedicated worker-thread regressions cover collection/item notifications, detach/reattach, observer cleanup and end-to-end bound-control updates.


## Security and robustness audit

- [x] Enforce the single-thread ownership contract across the initial `Wcl.Runtime` object graph. `DependencyObject` captures its construction thread and fail-fast checks cover dependency-property access, visual-tree ownership, routed events, event subscriptions, layout, namescopes, template/visual-state state, binding lifecycle, item snapshots and Avalonia builder entry points. Resource-dictionary storage has its separate synchronized contract. Dispatcher-aware Binding, DynamicResource and ItemsSource notification ingress coalesces work and invalidates stale callbacks; this does not make arbitrary concurrent source-collection writes safe. The `BuildRuntimeWindow` and legacy `BuildWindow` callback/lifetime boundaries have now been audited separately. Custom event remove accessors that refuse to detach remain an external limitation.
- [x] Add XAML XML nesting-depth (128) and node-count (100,000) limits in a secure preflight pass; retain DTD/entity prohibition and document/file size caps. Continue auditing file loading and recursive conversion paths.
- [x] Add an opt-in `[WclBindingAccessible]` property allowlist for bindings created by `BuildUntrustedRuntimeWindow`; denied getters are not invoked and denied TwoWay setters are not called. Trusted builders retain existing public-property behavior. This is a capability filter, not an OS sandbox.
- [x] Finish the current binding/property reflection audit. Binding paths are capped at 32 segments / 2,048 characters; public instance getters are required, indexers are rejected, and `DisplayMemberPath` bounds path depth and contains throwing getters as empty display values. Untrusted documents cannot install `DisplayMemberPath`, because its native Avalonia template would bypass the binding allowlist. Access-policy exceptions fail closed, and every binding segment is checked before its getter or property-change subscription is used. TwoWay requires a public writable final property; conversion failures and throwing source getters/setters produce stable diagnostics and do not escape target input callbacks. Tests cover failed and recovering TwoWay getters, throwing setters, policy failures, denied subscriptions and depth limits.
- [x] Replace recursive resource-dictionary graph traversal and lookup with iterative, cycle-aware traversal; guard ControlTemplate/DataTemplate factory re-entry and cap nested template construction at 128 levels.
- [x] Iteratively validate the full IR graph before either Avalonia builder materializes controls: include visual children, property-element items and inline template roots; cap depth at 128 and materialized element occurrences at 100,000; reject cyclic IR graphs. Add deep-tree, large-tree and template-root regression tests.
- [x] Bound `ParseFile` while reading, not only through a pre-read `FileInfo.Length` check; enforce both 64 MiB raw bytes and 16 MiB decoded characters and preserve BOM-based encoding detection.
- [ ] Add remaining security-focused regression tests for reflection failures and concurrent notifications. The restricted binding allowlist has getter, TwoWay-write, throwing-policy, denied-subscription, and untrusted `DisplayMemberPath` regressions. Concurrent worker notifications are covered for Binding, DynamicResource, ItemsSource and the Avalonia binding path; stale queued work is tested against source replacement and disposal. Binding disposal continues across path segments when a custom event remove accessor throws, but a hostile source may still retain a handler. File growth is bounded during streaming reads; deterministic file-race regression coverage remains platform-dependent. Resource/template recursion and parser depth/node regressions are covered.
- [ ] Establish a clean `dotnet format` baseline and enable relevant .NET analyzers without introducing unrelated formatting churn.

### RenderTransform initial support (2026-12-30)

Added backend-neutral `FrameworkElement.RenderTransform` and immutable Runtime values for `TranslateTransform`, `ScaleTransform`, and `RotateTransform`. The compatibility registry accepts the `RenderTransform` property element; the Runtime builder validates one transform object and finite literal numeric values, then the Avalonia adapter maps the value to native media transforms. `TransformGroup`, `RenderTransformOrigin`, resources, and bindings remain unsupported. Added XAML/native-value regression coverage; `dotnet test Wcl.Tests/Wcl.Tests.csproj --no-restore -m:1` passes 468/468. Pixel-level rendering and hit-test parity still require separate Skia/desktop verification.

### Transform composition and origin (2026-12-30)

Extended `RenderTransform` with nested `TransformGroup` support (up to 32 levels) and `RenderTransformOrigin` as a normalized pair of finite literal coordinates, defaulting to `0.5,0.5`. Transform child order is preserved and mapped to Avalonia's native `TransformGroup`; the origin maps to Avalonia's relative origin. Added a regression test for group composition and origin. `dotnet test Wcl.Tests/Wcl.Tests.csproj --no-restore -m:1` passes 469/469. Bindings, resources, style setters and animation remain open. Runtime-to-native live property synchronization is now covered by a regression test; pixel-level rendering and transformed hit-test parity remain open.


## Runtime invariants and transformed input parity

### Dependency-property callback transaction safety (2026-12-30)

Dependency-property validation and property-changed callbacks now have a per-object/property reentrancy guard. A callback can read its property and update other properties, but a write/clear/style/visual-state mutation of that same property is rejected before touching any value-source dictionary. This prevents recursive notification and avoids an outer callback failure rolling back over a nested write. Added regressions for same-property rejection/rollback and permitted cross-property updates. Verification: DependencyProperty tests 12/12; full Wcl.Tests 475/475; Wcl.SkiaTests 1/1; `dotnet build Wcl.sln --no-restore -m:1` completed with 0 warnings and 0 errors.


- [x] Define explicit Runtime invariants for ownership, validity, invalidation, and failure.
- [x] Make transform descriptions immutable snapshots and reject non-finite values.
- [x] Reject visual-child replacement when the old child is not owned by the parent; detect parent/collection disagreement during removal.
- [x] Reject same-object/same-property mutation from validation and property-changed callbacks; preserve allowed cross-property callback updates.
- [x] Make Style source precedence explicit and transactional; reject duplicate target/property setters within one VisualState.
- [x] Capture `DependencyObject` construction-thread ownership and enforce owner access across the initial Runtime tree, DP, layout, bindings, item snapshots and visual states.
- [x] Keep `WclResourceDictionary` entry access synchronized and invoke change notifications outside internal locks.
- [x] Preserve Measure/Arrange invalidations raised during an active pass; reject same-element layout reentrancy and do not arrange from an invalid Measure result.
- [x] Audit foreign model event accessors, native callback entry points and host teardown boundaries for the `BuildRuntimeWindow` Runtime path. Custom source subscriptions are established/removed on the Runtime owner thread and use generation/inert-callback guards; Avalonia native callbacks are UI-thread-affine; Runtime proxy/presenter event subscriptions have explicit lifetime owners; Window close cancels pending Dispatcher work, disposes bindings and templates, removes routed/native callbacks, Flyout handlers and keyboard accelerator routing. A hostile event remove accessor may still retain its delegate; WCL documents this external limitation.
- [x] Audit the legacy native `BuildWindow` path separately. It constructs Avalonia controls without the WCL Runtime tree and therefore uses a dedicated `LegacyBuildLifetime`; resolved Button/CheckBox/ListView/ComboBox event handlers are detached in reverse order on Window close and partial-build failure. Headless regressions verify all four event families stop forwarding after close. WCL templates remain unsupported on this legacy path; Avalonia's native control templates stay within the native control ownership graph.
- [x] Add Skia integration coverage for transformed pixels, transform composition order and normalized origins.
- [x] Verify pointer targeting after translation, scale, and rotation, including negative, zero and near-singular scale cases.
- [x] Verify transformed hit testing together with `ClipToBounds` and `IsHitTestVisible`, including nested clipping ancestors.
- [x] Document the current boundary: Avalonia owns native pointer hit testing; WCL has no independent hit-test geometry engine. A zero-scale axis produces no visible pixels and no native click target in the tested backend.

Input compatibility foundation: WCL Runtime now exposes routed KeyDown/KeyUp/TextInput, pointer press/release/move/wheel/enter/exit/capture-lost, GotFocus/LostFocus and TextBox.TextChanged. The Avalonia presenter bridges TopLevel input, maps template sources back to Runtime owners, tracks hover ancestry per pointer and propagates WCL Handled. Remaining input gaps include exact native pointer cancellation ordering, transformed/clipped/z-ordered hit testing, root-leaf input hosting and full WinUI gesture/manipulation parity. Nested logical focus scopes, directional spatial navigation, duplicate-key cycling, Alt-triggered access-key underlines, configurable independent/shared access-key scopes and Avalonia floating KeyTip badges are implemented. Automatic localization metadata and broader input parity remain open.


### Nested logical focus scopes (2026-12-31)

Added the attached Runtime dependency property `WclFocusManager.IsFocusScopeProperty`, exposed in XAML as `FocusManager.IsFocusScope`. The Boolean flag is supported as a literal, OneWay/OneTime Binding, or literal Style setter. The existing top-level `WclFocusManager` remains the sole owner of native focus; it independently remembers the last focused descendant for every explicit scope ancestor and for its implicit root scope. `ActiveFocusScope` reports the innermost scope containing the focused element, `GetFocusedElementForScope` reads the saved descendant, and `TryFocusLastFocusedElement` restores it or falls back to the first currently eligible tab stop in that scope. Remembered descendants can remain disabled/hidden and are discarded when removed from the managed visual tree or when the scope flag is cleared. This does not trap or partition Tab navigation: the Runtime manager continues to own one global sequence. Tab and directional navigation automatically restore a remembered target when entering a scope from outside; if that target is no longer eligible, navigation falls back to the first eligible stop in the scope. First-time entry keeps the selected navigation target, direct programmatic/pointer focus remains explicit, and exiting a nested scope into an ancestor does not restore a descendant. Access-key dispatch and underline cues are implemented as documented below; keytip badges and advanced scope policies remain open. Directional spatial navigation is implemented as documented below.

Regression coverage exercises nested scopes at two levels, independent memory, active-scope reporting, explicit restoration, automatic Tab and directional restoration on scope entry, first-entry target preservation, disabled-target fallback, ancestor-scope exit without re-entry, host navigation reasons, native Avalonia Tab routing, global Tab order, scope argument validation, subtree removal and XAML attached-property materialization. Verification on 2026-12-31: `dotnet build Wcl.sln -m:1 --no-restore` completed with 0 warnings / 0 errors; `Wcl.Tests` 578/578; `Wcl.SkiaTests` 21/21; `git diff --check` passes.


### RenderTransform bindings, resources, styles and transitions (2026-12-31)

Extended the existing immutable Runtime transform model through the entire XAML expression path. `RenderTransform` and `RenderTransformOrigin` now accept Binding and TemplateBinding, typed StaticResource and live DynamicResource. Resource scopes materialize TranslateTransform, ScaleTransform, RotateTransform, TransformGroup and Point entries. Style Setter IR now retains StaticResource and DynamicResource references for these properties; styles can use typed resource setters, with literal normalized origin pairs. VisualState Setter IR accepts StaticResource for RenderTransform and literal origin values. VisualTransition `GeneratedDuration` installs native Avalonia `TransformOperationsTransition` and `RelativePointTransition`, so the whole transform/origin properties participate in transitions rather than being reduced to unrelated scalar properties. Compatibility metadata exposes RenderTransform across the supported FrameworkElement-based controls.

Regression coverage checks runtime and native transform/origin values for Binding, TemplateBinding, StaticResource, live DynamicResource, resource-backed Style setters, and VisualState changes with transition types/durations. Transform component subproperties (X/Y/ScaleX/ScaleY/Angle) remain literal-only; VisualState RenderTransform resource setters currently accept StaticResource only; Style Setter Binding/TemplateBinding is not added; full WinUI Storyboard/keyframes/composition animations remain out of scope. Verification on 2026-12-31: `dotnet build Wcl.sln -m:1 --no-restore` completed with 0 warnings / 0 errors; `Wcl.Tests` 546/546; `Wcl.SkiaTests` 21/21; `git diff --check` passes.


### Directional spatial focus navigation (2026-12-31)

Extended `WclFocusNavigationDirection` with Up, Down, Left and Right while retaining the existing wraparound Next / Previous behavior. `WclFocusManager.MoveFocus` now evaluates eligible arranged tab stops in the requested half-plane, prefers candidates whose bounds overlap the source on the perpendicular axis, and then compares primary and secondary center distances. Directional movement does not wrap and uses the `Directional` host reason. The Avalonia presenter routes unmodified arrow keys through the Runtime manager after routed KeyDown handlers; when no Runtime candidate is available, the native event is not marked handled. Directional geometry now maps each element and ancestor through its RenderTransform / RenderTransformOrigin (including transform groups) and intersects the candidate polygon with transformed ClipToBounds ancestor polygons. Occlusion/z-order handling now uses the Runtime visual stacking contract: attached `WclPanel.ZIndex` is copied into Avalonia `Visual.ZIndex`, and equal-Z siblings retain insertion order. A candidate is rejected when the union of front-most elements declaring `FocusManager.IsSpatialNavigationOccluder=True` covers its entire transformed/clipped visible polygon. A vertical sweep computes the polygon union area without double-counting overlaps; it is bounded to 32 intersecting occluders per candidate, after which WCL conservatively avoids union-based exclusion. This opt-in flag is a promise by the caller that the complete arranged rectangle is painted opaque; WCL does not infer opacity from templates or brushes. Partial overlap remains eligible. Shape/alpha-aware visibility, partial-visible-area scoring and platform-specific XYFocus overrides remain follow-up work; this is not full WinUI XYFocus parity. Regression coverage verifies transformed and clipped geometry, full/partial occlusion, multiple overlapping and rotated occluders, opacity ancestors, ZIndex ordering, equal-Z stable sibling ordering, vertical movement, reverse movement, no-wrap behavior, host reason and beam preference.


### Configurable access-key scopes and external owners (2026-12-31)

Added the attached Runtime properties `IsAccessKeyScope` and `AccessKeyScopeOwner`, exposed in XAML as those property names. `IsAccessKeyScope=True` declares an independent key scope. The nearest scope wins, so nested access-key scopes exclude their candidates from the enclosing scope. `AccessKeyScopeOwner` associates an element (and its descendants unless a nearer scope is declared) with a different scope owner, including an owner in another visual branch. The owner must have `IsAccessKeyScope=True`; clearing that flag makes the association inactive. Without either property, lookup retains the previous active logical `FocusManager.IsFocusScope` behavior.

`WclAccessKeyManager.GetActiveAccessKeyScope` resolves the current effective scope from focused ancestry; `GetAccessKeyScopeForElement` applies nearest-scope/owner precedence to candidates. `TryInvokeAccessKey` scans the managed Runtime tree and filters candidates by that effective owner, allowing popup/flyout branches to share the owner's duplicate-key cycle. The scope identity in `WclFocusManager` may be an external FrameworkElement outside its managed visual root. The Avalonia cue adapter uses the same resolution, so underlines are shown for eligible Button/CheckBox elements across associated branches and hidden for unrelated/nested scopes.

The builder accepts Boolean literal or OneWay/OneTime Binding for `IsAccessKeyScope`, and OneWay/OneTime Binding resolving to a WCL FrameworkElement or null for `AccessKeyScopeOwner`. Literal element references, StaticResource, DynamicResource and TemplateBinding are not supported for the owner property in this subset. Regression coverage verifies branch sharing, nested-scope exclusion, invalid owner rejection, clearing the owner flag, live owner Binding, activation order and cue filtering. Verification on 2026-12-31: `dotnet build Wcl.sln -m:1 --no-restore` completed with 0 warnings / 0 errors; `Wcl.Tests` 582/582; `Wcl.SkiaTests` 21/21; `git diff --check` passes.


### Access-key navigation (2026-12-31)

Added the Runtime access-key path: attached `AccessKeyManager.AccessKey`, routed `UIElement.AccessKeyInvoked`, and Avalonia `Alt+key` dispatch. Lookup uses the active effective access-key scope (documented below) and visual-tree order; button activation raises Click, check-box activation toggles state and raises Click, and other matching controls receive focus. Literal single-Unicode-text-element XAML values are supported. Duplicate keys cycle deterministically through currently eligible matches in visual-tree order. The cycle is owned by the Runtime focus manager, scoped to the effective access-key scope, and restarts when the key/scope changes or the previous target is no longer eligible.

Avalonia Button and CheckBox text content now uses `AccessText`: the first case-insensitive text-element match is underlined while LeftAlt/RightAlt is held, and the cue is hidden on release or presenter detach. Literal underscores are escaped for the native parser. Cues are limited to eligible controls in the active effective access-key scope; the attached property notifies the backend so changing its value after creation reformats the existing native content. Regression coverage verifies duplicate dispatch, Button/CheckBox presentation, underscore escaping, live key changes, Alt show/hide, and active-scope filtering.

Avalonia now renders floating keytip badges in a non-hit-testable overlay. Alt requests display; badges persist after Alt release, Escape dismisses them, and a matching key activates the next eligible target. Runtime adds routed `AccessKeyDisplayRequested` / `AccessKeyDisplayDismissed` events, `WclKeyTipPlacementMode` (Auto/Bottom/Top/Left/Right/Center/Hidden), `KeyTipTarget`, horizontal/vertical offsets and `ExitDisplayModeOnAccessKeyInvoked` (default true). `KeyTipTarget` supports OneWay/OneTime Binding to a WCL FrameworkElement or null; the other new properties currently accept literals. Per-invocation exit behavior uses the exact selected duplicate-key target. Regression coverage verifies badge creation/placement, Hidden, persistence after Alt release, activation, dismissal events and Escape. Access-key activation now consumes Avalonia text input (the character emitted by the active keyboard layout or IME), rather than comparing `KeyDown.Key` names; case-insensitive matching and keytip uppercasing use `CultureInfo.CurrentCulture`. Regression coverage verifies Cyrillic `й` activation even when the virtual key is `O`, case-insensitive matching under `tr-TR`, duplicate cycling after Alt release, and Escape/display behavior. `AccessKeyManager.AccessKey` supports literal values, OneWay/OneTime Binding, `StaticResource` and live `DynamicResource`, including resource-backed Style setters. `x:String` resource entries provide string values for localized mnemonics, and dynamic references reapply when the resource dictionary changes. `TemplateBinding` for AccessKey and automatic `x:Uid` localization have since been completed in the follow-up sections below; richer collision-aware Auto placement and parity across additional backends remain open. Verification on 2026-12-31: `dotnet build Wcl.sln -m:1 --no-restore` completed with 0 warnings / 0 errors; `Wcl.Tests` 585/585; `Wcl.SkiaTests` 21/21; `git diff --check` passes.


### Access-key resource localization (2026-12-31)

Extended the XAML resource subset with `x:String` dictionary entries. `AccessKeyManager.AccessKey` now resolves `StaticResource` values of type String and observes live `DynamicResource` values. Both forms work on the attached property and on Style setters, so an application can keep language-specific mnemonics in resource dictionaries and replace them at runtime without rebuilding the visual tree. Non-string StaticResource values are rejected with a use-site diagnostic; every applied value still passes the existing single-Unicode-text-element validation. `TemplateBinding` is supported inside `ControlTemplate` for the matching `AccessKeyManager.AccessKey` attached-property path and follows live changes on the templated parent. Automatic `x:Uid` key materialization is implemented in the follow-up section below; compiled PRI package generation/loading remains unsupported.

Regression coverage verifies direct StaticResource lookup, live direct DynamicResource replacement, StaticResource/DynamicResource Style setters, and live AccessKey TemplateBinding. Verification on 2026-12-31: `dotnet build Wcl.sln -m:1 --no-restore` completed with 0 warnings / 0 errors; `Wcl.Tests` 590/590; `Wcl.SkiaTests` 21/21; `git diff --check` passes.

### Access-key TemplateBinding (2026-12-31)

Added the attached-property path `AccessKeyManager.AccessKey` to the Runtime TemplateBinding expression reader. The Avalonia builder now materializes this reference only inside a ControlTemplate and requires the target property path to match. The existing source `StateChanged` subscription propagates changes from the templated Button/CheckBox/control to the template visual; normal access-key text-element validation still applies. Regression coverage verifies initial propagation, live key changes and clearing the key. `x:Uid`-based automatic localization is implemented in the follow-up section below; cross-backend adapter parity remains follow-up work.


### Automatic XAML localization through x:Uid (2026-12-31)

The parser and IR now preserve non-empty `x:Uid` metadata. The Avalonia `BuildRuntimeWindow` path uses `${Uid}.${PropertyPath}` string resources to localize Window.Title, Content on content controls without visual children, TextBlock/TextBox Text, AccessKeyManager.AccessKey, and AutomationProperties Name/HelpText. It uses ordinary Runtime resource lookup, including element/window/application precedence, themes and merged dictionaries. Live resource changes update the target; a missing/removed translation restores the authored XAML value (or the effective Style value when no literal was supplied). Explicit Binding, StaticResource, DynamicResource and TemplateBinding values take precedence. `AutomationProperties.AutomationId` remains stable and is not localized. Compiled PRI package loading, OS culture selection, automatic resource generation and the legacy `BuildWindow` path remain unsupported; direct `.resx` / `.resw` XML loading is implemented below.

Added `FrameworkElement.BindDynamicResourceWithFallback<T>` to support optional resources without weakening the existing required-resource semantics of `BindDynamicResource<T>`. Regression coverage verifies UID parsing/validation, fallback restoration after add/update/remove, local/window/application precedence, replacing a merged language dictionary, Window title plus text/content/access-key/automation metadata updates, Style fallback preservation, and localization inside ControlTemplate visuals. Verification on 2026-12-31: `dotnet build Wcl.sln --no-restore -m:1` completed with 0 warnings / 0 errors; `Wcl.Tests` 596/596; `Wcl.SkiaTests` 21/21; `git diff --check` passes.


### Application localization manager and RESX/RESW string loading (2026-12-31)

Added backend-neutral `WclLocalizationManager` with culture registration, exact-culture and parent-culture fallback, a configurable default-language chain, language selection/clear/removal, a stable `Resources` facade and `LanguageChanged` events. Merge `Resources` into application resources once; `SetLanguage` swaps its merged language dictionaries in place, so existing XAML `x:Uid` expressions and DynamicResource consumers receive one resource-graph change without rebuilding the Runtime tree. The manager does not mutate process/thread culture or infer language from the OS.

Added `WclResourceDictionary.ReplaceMergedDictionaries` to replace the merged sequence atomically, validate duplicate references and cycles before mutation, update subscriptions and emit one `Changed` notification. Added `WclLocalizationResourceLoader` and `AddLanguageFromResx` / `AddLanguageFromResw`; the XML loader accepts plain string `<data>/<value>` entries (and `System.String` declarations), ignores standard headers/metadata, rejects serialized object/mimetype entries and other resource types, prohibits DTD/external entity processing, and caps XML size at 4 MiB. This loads `.resx` / `.resw` XML directly; compiled PRI package loading is not included.

Regression coverage verifies culture and default fallback precedence, live registration/removal, failed selection, clear events, atomic merged-dictionary updates and subscription detach, valid string XML, DTD rejection, object-resource rejection and malformed/duplicate entries. Avalonia integration verifies changing the manager's language updates an already-built `x:Uid` TextBlock. Verification on 2026-12-31: `dotnet build Wcl.sln --no-restore -m:1` completed with 0 warnings / 0 errors; `Wcl.Tests` 607/607; `Wcl.SkiaTests` 21/21; `git diff --check` passes.
