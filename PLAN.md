# WCL implementation plan

- **Status:** active roadmap; existing XAML/runtime milestones remain in progress. Kotlin/Native application hosting is a new architecture track, documented separately and not yet implemented.
- **Last reviewed:** 2026-12-30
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
- [ ] Complete resize-focused layout validation across Grid track types, nested panels, min/max constraints, and small-window overflow/clipping behavior. Regression coverage now includes zero/infinite constraints, Pixel/Auto/Star combinations, empty axes, spans, collapsed children, row/column spacing and repeated host-size Measure/Arrange passes. Nested Grid/StackPanel remeasurement, narrow-window MinWidth overflow and Avalonia presenter resize are also covered; the root presenter clips overflow at the Window content viewport; per-element clipping parity remains open.
- [x] Implement Grid measure/arrange algorithms and connect WCL runtime geometry to the Avalonia backend.
- [ ] Define focus, enabled-state inheritance, padding, clipping, and transforms behavior.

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
- [x] Add initial ItemsControl support and live `ItemsSource` OneWay binding to `IEnumerable`; sources implementing `INotifyCollectionChanged` refresh on collection changes and source replacement. Add inline `ItemTemplate`/`DataTemplate` support with one or more visual roots (multiple roots are wrapped in a vertical StackPanel) and data-context bindings against each original source object. `DisplayMemberPath` is also supported as a fallback text template when `ItemTemplate` is absent. Typed containers, selection, grouping, virtualization and cross-thread collection dispatch remain deferred.
- [x] Add an initial ListView subset with static ListViewItem strings, backend-neutral single SelectedIndex, OneWay Binding/Style setters, routed SelectionChanged, and native Avalonia ListBox interaction. ItemsSource, templates, multi-selection and WinUI-specific accessibility semantics remain deferred.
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
- [ ] Extend Binding validation and target coverage further. Explicit/default OneWay, OneTime, scalar FallbackValue/TargetNullValue, and the current constrained TwoWay targets are materialized. OneWay targets include common FrameworkElement properties (Width, Height, Margin, alignments, IsEnabled, Opacity, Visibility), including panel and Border paths with native alignment synchronization. Added live OneWay bindings for TextBlock/TextBox.TextWrapping, TextBox.AcceptsReturn, CheckBox.IsThreeState, Button/TextBox.Padding, and ScrollViewer scrollbar visibility / BringIntoViewOnFocusChange; remaining control-specific properties and conversion/error-policy parity are open.
- [x] Add one-way `ElementName` bindings through active namescopes and `RelativeSource FindAncestor` with `AncestorType` / `AncestorLevel`; re-resolve on name registration and visual-tree reparenting. The current Avalonia builder materializes these sources for `TextBlock.Text`, `TextBox.Text`, and `Content` on Button, Border, and ContentPresenter.
- [ ] Research `x:Bind` separately; it requires compile-time code generation and is not part of the initial runtime subset.
- [ ] Keep the Designer ↔ WCL preview/update contract separate from the Kotlin application ABI; define it only as needed for editor integration.
- [ ] Keep Kotlin `xaml-core` authoritative for editing and round-trip preservation.

### Phase 7 — Composition, animation, and compatibility hardening

- [ ] Add a practical subset of transforms, opacity, clipping, transitions, and animations using Avalonia facilities.
- [ ] Evaluate effects and advanced composition features individually; do not promise full Microsoft.UI.Composition compatibility.
- [ ] Maintain a compatibility matrix for supported, partial, unsupported, and intentionally unsafe features.
- [ ] Implement WCL Runtime Host loading of Kotlin/Native shared libraries (`.so` / `.dll`) and the `startApp` Application ABI described in `docs/architecture/kotlin-application-host.md`.
- [ ] Implement the UI ABI for Kotlin-supplied XAML, state updates and callbacks.
- [ ] Implement the Host ABI for diagnostics, lifecycle, logging and negotiated capabilities.
- [ ] Prove WCL-owned Avalonia windows, event round-trips and deterministic shutdown on Linux and Windows. Foreign-window embedding is deferred.
- [ ] Add cross-platform CI and real desktop smoke tests where runners permit.

**Exit criteria:** documented feature matrix, reproducible CI, and clear compatibility claims.

## Deferred issue: lower content clipped in responsive layout

- **Status:** open; investigate after the current unrelated runtime/control work. Do not mark the responsive-layout milestone complete yet.
- **Observed:** in the desktop `ResponsiveLayout.xaml` preview, narrowing the window now allows the upper paragraph to wrap correctly, but the lower content is still visibly cut off to a thin horizontal strip. The issue is therefore not resolved by the nested-presenter measure ownership fix in `11813d6`.
- **Current evidence:** earlier headless geometry assertions passed while the user's screenshot still showed clipping. A subsequent Skia-enabled diagnostic run found a lower `TextBlock` with zero native `Bounds.Height` / `DesiredSize` at a short viewport even though its containing lower `Border` and WCL Grid row had positive geometry. This is a lead, not yet a proven root cause.
- **Required investigation:** capture deterministic Skia frames at the original and narrow sizes; inspect lower `Border`, child `TextBlock`, WCL `LayoutSlot` / `ArrangedRect`, native `Bounds`, coordinate transforms and effective clip regions. Determine whether the lost content comes from measure, arrange, child ownership, clipping, or render invalidation.
- **Acceptance criteria:** a regression test must demonstrate visible lower-content pixels in the rendered frame at the reproducing size and verify that clipping occurs only where the intended viewport / element clip requires it. Also retain geometry assertions and manually recheck the Preview Host on desktop.
- **Product impact:** severity is not yet established. The current sample proves a visible defect, but it does not yet show whether common application layouts will encounter it. Keep this item separate from general Grid support and do not infer broad usability from headless geometry tests alone.


## New product direction: WCL-hosted Kotlin applications

- **Status:** architecture proposal recorded; implementation has not started.
- WCL is the host process and owns Avalonia, the native window, UI thread and rendering.
- Kotlin/Native is compiled as a shared library and exports `startApp` through a stable C ABI.
- Kotlin provides UI descriptions (initially XAML), application state and event callbacks. WCL parses and renders the UI and forwards input events to Kotlin.
- The contract is split into Application ABI (startup/lifecycle), UI ABI (XAML/state/events) and Host ABI (capabilities/diagnostics/services).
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

WCL currently has no application-wide diagnostics pipeline or controlled fatal-error presentation. The Preview Host reports startup failures to stderr/console only; it does not create a log beside the executable and does not render an error view. Exceptions raised later by Runtime operations do not pass through a unified host boundary and may become unhandled depending on the event/dispatcher context.

Planned implementation, before stabilizing the public ABI:

1. Add backend-neutral Runtime diagnostic records with stable code, severity, message, optional source location, exception details and operation/context metadata. Keep diagnostic production separate from presentation and logging.
2. Define a host-owned diagnostics sink/handler contract. The host chooses destinations and lifetime: console/stderr for development, a platform-appropriate log file or system log for packaged applications, and an application callback for embedding scenarios. Runtime must not assume a writable directory beside the EXE/ELF.
3. Add an Avalonia host error boundary for startup/build and controlled UI-update operations. Recoverable binding/resource errors should produce diagnostics and preserve documented fallback behavior; failures that may leave the Runtime tree inconsistent should transition the host to a fatal state rather than blindly continue.
4. Add tests for diagnostic propagation, sink failures, startup failures, runtime callback failures, duplicate/noisy error suppression and deterministic shutdown. Verify that diagnostics themselves never destabilize the UI thread.
5. Add a readable fallback error surface in the host for fatal startup/build failures, while retaining stderr/log output for cases where no window can be created. Do not promise that arbitrary process-corrupting exceptions can be recovered in-process.

## Current execution queue

1. Continue general responsive layout hardening, but defer the specific lower-content clipping defect to the investigation recorded above. Preserve it as an open release blocker for responsive-layout confidence; do not let unrelated Grid tests close it.
2. Extend WCL-owned templates beyond Button. CheckBox now accepts the same bounded one-root ControlTemplate path and TemplateBinding subset, and its CommonStates / FocusStates / three-value CheckStates update from native input and runtime state. TemplateBinding now also carries focus order and UI Automation metadata to template visuals. Template resources, selectors, and full WinUI lifecycle semantics remain deferred. TextBox now has WCL base, pointer-over, focus and disabled visual styling over Avalonia's native editing template; a fully independent template remains deferred until the complete editing interaction contract can be preserved and tested.
3. Validate assistive-technology exposure in real desktop sessions. Basic Focusable, TabIndex and AutomationProperties mapping exists, and native Tab / Shift+Tab traversal order is covered by a shown-window integration test; full WinUI focus and accessibility parity remains open.
4. Finish the Binding lifecycle and reflection audit: verify reentrant/custom event accessors, source replacement and disposal while notifications are queued, TwoWay conversion/setter edge cases, and consistent failure semantics. The untrusted-document path requires `[WclBindingAccessible]` on every source property, including intermediate segments; trusted builder behavior remains unchanged. Live OneWay bindings cover the currently supported text, padding, checkbox and ScrollViewer properties. Existing tests cover OneTime snapshots, transactional initialization, restricted reflection, worker dispatch, repeated source replacement, and reentrant disposal during source getters/custom event attachment. DynamicResource lifecycle coverage also verifies disposal from inside the apply callback, coalescing of reentrant resource changes, and bounded failure for callbacks that continually mutate their own resource. Binding disposal remains owner-thread-affine; cross-thread concurrent disposal is not promised to be safe. Record binding failures through the planned Runtime Diagnostics pipeline instead of silently swallowing all operational errors.


5. Finish `ListView.GridView`: header and row geometry plus horizontal overflow synchronization are now covered by constrained-viewport headless integration tests; remaining work is clipping and desktop/Skia visual verification.
6. Prototype WCL-hosted Kotlin/Native applications only after the current runtime logic track has a usable vertical slice: shared-library `startApp`, versioned Application/UI/Host ABI, one TextBlock + Button, event round-trip and deterministic shutdown. Do not start with foreign-window embedding.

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

`Wcl.Runtime.WclItemsSourceView` now centralizes `ItemsSource` snapshots, `INotifyCollectionChanged` subscription lifecycle, source replacement, static-item snapshots, and dotted `DisplayMemberPath` projection. `ItemsControl`, `ListView`, and `ComboBox` consume this model while keeping control-specific item records, templates, and selection behavior. Selection in `ListView` and `ComboBox` is reconciled against previous/current source snapshots: reference-type items retain selection through insertion and move operations, while removal of the selected object clears selection. native UI-thread dispatch for collection and item-property notifications exists in the Avalonia adapter; Runtime snapshots and notifications remain thread-affine and are not synchronized.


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
- [ ] Verify final visual behavior in Skia and desktop rendering, including pixel-level clipping, scrollbar appearance, and Auto/shared-size columns under broader content and resize scenarios.

- [x] Marshal native `ListView`, `ComboBox`, and `ItemsControl` synchronization through Avalonia's UI dispatcher when item-source or item-property notifications arrive from a worker thread. Runtime collection mutation/snapshot creation is still not generally thread-safe; callers must serialize source writes on the owning UI thread. A dedicated worker-thread dispatcher regression test remains open.


## Security and robustness audit

- [ ] Enforce the single-thread ownership contract across `Wcl.Runtime` (currently documented, not runtime-checked). Audit collection snapshots, subscriptions, dependency-property stores, visual-tree links, routed events, and binding lifecycle. A backend-neutral dispatcher design for `WclItemsSourceView` is recorded in [`docs/architecture/runtime-dispatcher.md`](docs/architecture/runtime-dispatcher.md): inject an owner-thread dispatcher, marshal notification processing and `Changed` callbacks in Runtime, coalesce queued refreshes, and invalidate stale callbacks on source replacement/disposal. This does not make arbitrary concurrent source-collection writes safe; callers must serialize source mutation with snapshot reads unless a separate synchronization contract is added. Existing Avalonia adapters still coalesce native UI sync callbacks, suppress synchronization while detached, and resync on reattachment; headless regressions cover worker notifications, reattachment, and observer cleanup.
- [x] Add XAML XML nesting-depth (128) and node-count (100,000) limits in a secure preflight pass; retain DTD/entity prohibition and document/file size caps. Continue auditing file loading and recursive conversion paths.
- [x] Add an opt-in `[WclBindingAccessible]` property allowlist for bindings created by `BuildUntrustedRuntimeWindow`; denied getters are not invoked and denied TwoWay setters are not called. Trusted builders retain existing public-property behavior. This is a capability filter, not an OS sandbox.
- [ ] Finish binding/property reflection audit. Binding paths are capped at 32 segments / 2,048 characters; `DisplayMemberPath` rejects indexers, invalid depth, and contains throwing getters as empty display values. Untrusted documents cannot install `DisplayMemberPath`, because its native Avalonia template would bypass the binding allowlist. Access-policy exceptions fail closed, and binding segments are checked before property-change subscriptions are attached. TwoWay binding setter/getter failure semantics still need a deliberate diagnostic policy.
- [x] Replace recursive resource-dictionary graph traversal and lookup with iterative, cycle-aware traversal; guard ControlTemplate/DataTemplate factory re-entry and cap nested template construction at 128 levels.
- [x] Iteratively validate the full IR graph before either Avalonia builder materializes controls: include visual children, property-element items and inline template roots; cap depth at 128 and materialized element occurrences at 100,000; reject cyclic IR graphs. Add deep-tree, large-tree and template-root regression tests.
- [x] Bound `ParseFile` while reading, not only through a pre-read `FileInfo.Length` check; enforce both 64 MiB raw bytes and 16 MiB decoded characters and preserve BOM-based encoding detection.
- [ ] Add remaining security-focused regression tests for reflection failures and concurrent notifications. The restricted binding allowlist has getter, TwoWay-write, throwing-policy, denied-subscription, and untrusted `DisplayMemberPath` regressions. Binding disposal now continues across path segments when a custom event remove accessor throws; the throwing source may still retain its handler. File growth is bounded during streaming reads; deterministic file-race regression coverage remains platform-dependent. Resource/template recursion regressions are covered. Parser depth/node and binding-path/display-reflection regressions are covered.
- [ ] Establish a clean `dotnet format` baseline and enable relevant .NET analyzers without introducing unrelated formatting churn.
