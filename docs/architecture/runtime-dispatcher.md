# Runtime dispatcher and thread ownership

## Status

Runtime dispatcher contract is used by ItemsSource snapshots, live bindings, and dynamic-resource refreshes. This is not a general Runtime thread-safety guarantee.

## Problem

`Wcl.Runtime.WclItemsSourceView` owns mutable snapshots and subscriptions. Collection and item notifications now refresh immediately when already on the dispatcher owner thread, or post one coalesced refresh when raised elsewhere. `Changed` notifications are delivered through a reentrancy-safe FIFO: if a subscriber changes `ItemsSource` or `DisplayMemberPath`, the resulting notification waits until all subscribers finish the current transition. Disposing the view during a notification stops delivery to remaining subscribers and drops queued notifications. Avalonia injects an adapter over `Dispatcher.UIThread` into the three Runtime item controls.

The dispatcher is injected into the Runtime model itself so snapshot replacement, observer subscription changes, and `Changed` callbacks happen on the same owner thread as the native backend. The proxy-level native synchronization remains a separate layer. Every Avalonia proxy now gates its `SyncToNative` path through a shared UI-thread scheduler, which coalesces pending work per proxy and reads the latest Runtime state when it runs. Presenter and proxy layout invalidations are also marshalled before calling Avalonia invalidation APIs. This is a backend safety boundary, not permission to mutate Runtime objects concurrently.

## Implemented contract

The backend-neutral dispatcher abstraction in `Wcl.Runtime` is `IWclDispatcher`:

- `CheckAccess()` reports whether the caller is on the dispatcher's owner thread.
- `Post(Action)` schedules work on that owner thread and returns immediately.
- Runtime code depends only on this interface; Avalonia implements it by adapting `Dispatcher.UIThread`.
- The default dispatcher for controls created without a host remains an inline/thread-affine implementation. It does not silently create a thread or claim thread safety.
- The dispatcher is injected into the Runtime control / `WclItemsSourceView` at construction by the host builder, rather than stored in a global static or inferred from ambient `SynchronizationContext`.

`WclItemsSourceView` routes collection and item notifications through this dispatcher before mutating its snapshots, subscriptions, or raising `Changed` when a thread hop is required. During owner-thread item subscription setup, synchronous notifications raised from custom event add accessors are deferred implicitly: the display projection is computed after all subscriptions finish, avoiding a reentrant snapshot refresh that could detach a handler before its add accessor completes. Worker-thread notifications are still posted normally. `WclBindingExpression` similarly dispatches external `INotifyPropertyChanged` callbacks before rebuilding path subscriptions or applying a value to the target. Dynamic-resource expressions dispatch resource-dictionary and theme notifications before resolving and applying the new resource. `WclItemsSourceView` coalesces queued refreshes and invalidates stale callbacks on source replacement or disposal. Each collection-source attachment also uses a distinct delegate identity: if a custom event remove accessor throws and leaves an old handler installed, that stale handler remains inert even when the same source instance is attached again. Live binding notifications now use the same lifecycle discipline: worker notifications coalesce into one pending refresh from the earliest changed path segment, owner-thread refreshes invalidate superseded queued work, and disposal invalidates pending callbacks. Binding refreshes also carry a generation through source resolution and property reads, so a reentrant DataContext/scope refresh supersedes an older in-progress refresh before it can apply a stale value. TwoWay write-back uses the same generation check across source resolution, path getters, access-policy evaluation, and the final value read; a reentrant context change therefore cancels the pending write before invoking a stale source setter. Nested target-value notifications raised by model setters are queued and processed serially after the current write-back completes, preventing recursive setter entry. Disposal clears pending write-backs. Each `FrameworkElement` can host multiple independent TwoWay expressions; each expression filters the shared target-interaction event by its configured target property and owns its own source subscriptions and pending-write queue. `DisposeBindings()` disposes every registered expression, detaching all target-interaction handlers so later platform changes cannot write back into disposed sources. Cleanup is reentrancy-guarded per element: if a custom subscription-removal callback creates a new binding on an element already being cleaned, registration immediately disposes that new expression instead of allowing it to survive the cleanup pass. Repeated or nested cleanup calls on the same element are no-ops while its current pass is active. Subscription cleanup first removes the entire old subscription set from its slots before invoking custom event remove accessors, preventing a reentrant refresh from having its newly installed subscriptions disposed by the outer cleanup. Dynamic-resource notifications now coalesce into one pending refresh. Owner-thread scope refreshes supersede queued notifications from the previous scope, and disposal invalidates pending callbacks. Resource lookup still happens at execution time, so the refresh observes the latest dictionary/theme state rather than a captured intermediate value. If `IWclDispatcher.Post` throws before accepting a callback, each notification path clears its pending marker (and the binding's pending path segment) for the same generation, allowing a later notification to retry. The posting exception is still propagated to the notifying caller; the dispatcher contract does not promise recovery or silently swallow host failures.

## Important limit: source collection synchronization

Dispatching the refresh callback does **not** make an arbitrary `ObservableCollection<T>` safe for concurrent reads and writes. In particular, a worker can mutate the source again while the UI thread enumerates it, or a Reset notification can require a full enumeration while another write is in progress.

The first implementation must therefore state a precise source contract:

1. Runtime view state and all `Changed` callbacks are owned by the injected dispatcher.
2. The source collection itself must not be concurrently mutated while WCL snapshots it. Callers must serialize source writes with snapshot reads, or use a future explicit collection-synchronization contract.
3. WCL does not promise that merely raising `CollectionChanged` from a worker thread makes concurrent collection mutation safe.
4. Item property getters used by `DisplayMemberPath` and binding source getters must be safe to read on the dispatcher thread.
5. Resource-dictionary mutations must be serialized with resource lookups. Dispatching `Changed` prevents a worker callback from applying a resource directly to the UI, but it does not make the dictionary storage itself safe for concurrent reads and writes.

If stronger support is needed later, add an explicit synchronization callback / lock contract similar in purpose to collection synchronization APIs, or accept immutable change records that can be applied without enumerating the source. Do not silently assume either policy.

## Lifecycle and ordering

- Source replacement increments a generation; queued work from an older generation is ignored.
- Disposal increments the generation, detaches observers, and makes queued work a no-op.
- Multiple notifications may collapse into one refresh, but the final snapshot must represent the latest stable source state.
- `ItemsSource`, `DisplayMemberPath`, `SetStaticItems`, and `Dispose` remain owner-thread operations. Cross-thread calls to these APIs are not implicitly marshalled in the first iteration.
- `Changed` is raised on the owner thread only.
- Runtime's dispatcher is independent of Avalonia's native-control sync scheduling. The backend may still coalesce native updates, but it must not be the only layer doing dispatch.

## Implementation sequence

1. [x] Add the Runtime interface and inline implementation; test owner-thread and posting semantics with a deterministic fake dispatcher.
2. [x] Inject an Avalonia adapter from `WclAvaloniaBuilder` into `ItemsControl`, `ListView`, and `ComboBox` Runtime models.
3. [x] Move collection/item notification refresh scheduling into `WclItemsSourceView`; add generation-based stale callback suppression and coalescing.
4. [x] Add deterministic tests for worker notifications, replacement-before-drain, disposal-before-drain, item notifications, and multiple queued notifications.
5. [x] Keep concurrent source mutation explicitly unsupported unless a separate synchronization mechanism is designed and tested.
6. [x] Route live binding source notifications through the Runtime dispatcher; add worker-thread, coalescing, and stale-callback regression tests.
7. [x] Route dynamic-resource dictionary/theme notifications through the Runtime dispatcher; add a worker-thread regression test.
8. [x] Gate all Avalonia proxy state-to-native synchronization through a shared UI-thread scheduler; verify worker-originated Runtime notifications are applied after the UI queue drains.

The end-to-end binding regression `WorkerPropertyNotificationUpdatesBoundNativeControlOnAvaloniaUiThread` exercises the complete path: a model raises `PropertyChanged` from a worker, the native TextBlock remains unchanged before the UI dispatcher is pumped, and the bound value is then applied on the Avalonia owner thread. Separate Runtime tests continue to verify that direct `RenderTransform` / `RenderTransformOrigin` mutation from a worker is rejected before Runtime state, notifications, or native state can change.

## Non-goals

- Making all of `Wcl.Runtime` thread-safe.
- Allowing dependency-property, visual-tree, routed-event, binding lifecycle, or resource-dictionary mutation to become generally thread-safe.
- Adding locks around every Runtime collection.
- Changing the ABI or exposing Avalonia types from `Wcl.Runtime`.

## Avalonia-to-Runtime callback audit

The Avalonia backend also has callbacks in the opposite direction: native Avalonia
controls report input and selection changes to their WCL proxy objects. The current
subscriptions in `WclAvaloniaPresenter.cs` are:

- Button and CheckBox `Click` events, forwarded to Runtime routed events.
- CheckBox `IsChecked` property changes, forwarded through
  `UpdateIsCheckedFromPlatform`.
- ComboBox and ListView `SelectionChanged`, forwarded through
  `UpdateSelectedIndexFromPlatform`.
- TextBox `Text` property changes, forwarded through `UpdateTextFromPlatform`.
- Pointer, focus, enabled-state, and visual-tree attachment notifications, which
  update proxy-local visual state or trigger a native synchronization.

These are Avalonia control/property/input notifications. Avalonia controls are
UI-thread-affine: their normal input, layout, visual-tree, and property mutation
lifecycles run on the owning UI thread. Consequently, these native-originated
callbacks are not arbitrary worker-thread ingress points, and the proxy callbacks
currently do not need to post every update back through `runtimeDispatcher`.
This is distinct from Runtime-originated notifications. Runtime state can be
mutated by application code or a binding source on another thread; those paths
must use the dispatcher before touching Avalonia controls. The existing
`EnsureUiThread` / `RunOnUiThread` guards and dispatcher-aware binding/resource
subscriptions cover those outbound paths.

The boundary does not make Runtime generally thread-safe. In particular:

- Application code must not mutate Avalonia native controls from worker threads.
- Application code must not mutate WCL Runtime visual state or raise Runtime
  routed events from worker threads unless that specific API documents a
  dispatcher-aware contract.
- `IWclEventHandlerResolver` handlers are invoked synchronously as part of the
  Runtime event route; the resolver does not itself provide thread marshalling.
- A custom Avalonia control or third-party integration that raises callbacks from
  a worker thread would violate the normal control-affinity assumption and must
  marshal at that integration boundary.

Audit result: no additional Avalonia-to-Runtime dispatcher hop is warranted for
these built-in control callbacks. Adding one unconditionally would only enqueue
work that already originates on the UI thread, changing event timing and possibly
ordering without adding thread-safety. The remaining requirement is to keep the
UI-thread-affinity contract explicit and avoid presenting the Runtime event system
as safe for arbitrary-thread invocation.

## Runtime state and event-system thread-safety audit

The Runtime audit confirms that the dispatcher is intentionally selective. It is
not a global synchronization mechanism, and most Runtime object graphs remain
single-owner-thread objects.

### Dependency properties

`DependencyObject` stores local, style, and visual-state values in ordinary
`Dictionary` instances. `GetValue`, `SetValue`, `ClearValue`, style operations,
visual-state operations, and their metadata callbacks are synchronous and do not
acquire locks. A property callback can immediately invalidate layout, raise
`StateChanged`, and cause the Avalonia adapter to schedule native synchronization.
The adapter's scheduling does not make the preceding dictionary access or callback
safe when multiple threads access the same object concurrently.

`DependencyPropertyRegistry` is different: registration is process-wide metadata
setup protected by a static lock. That makes registration-table mutation safe; it
does not make individual `DependencyObject` instances thread-safe.

### Visual tree and routed events

`UIElement` owns ordinary mutable child lists and per-instance handler dictionaries.
Parent/child changes, handler add/remove, layout invalidation, and `RaiseEvent`
walk and invoke the live object graph synchronously. A routed-event route is
materialized before delivery, and handler lists are copied for invocation, but
those details only support reentrant mutation on the owner thread; they do not
provide cross-thread safety.

`WclRoutedEvent` registration and class-handler registration use locks for their
static registry and class-handler table. Instance handlers and event delivery
remain owner-thread operations. `RaiseEvent` does not dispatch automatically.

### Other mutable Runtime state

- `FrameworkElement` data-context inheritance, binding lifecycle lists, theme
  propagation, and `StateChanged`/`DataContextChanged` subscriptions are
  owner-thread state.
- `WclResourceDictionary` entries, merged dictionaries, theme dictionaries, and
  their subscription graph use ordinary collections. Reads and mutations must be
  serialized with each other. Dispatching `Changed` subscribers does not protect
  the dictionary while it is being read or mutated.
- Grid definitions, control item wrappers, selection state, and visual-state
  groups/setters are mutable collections or fields and are owner-thread state.
- Layout `Measure`/`Arrange` and invalidation traverse the visual tree and must
  execute on the owner thread.
- Binding source notifications are the deliberate exception: arbitrary-thread
  `INotifyPropertyChanged` notifications are posted before the binding rebuilds
  subscriptions, reads the source path, and applies the target. Binding creation,
  disposal, DataContext changes, and other FrameworkElement lifecycle operations
  remain owner-thread operations. Source-path subscription setup is transactional:
  the subscription record is installed before invoking an event accessor, and a
  failed add triggers best-effort removal of every attempted handler. This also
  covers custom accessors that attach and then throw. Cleanup attempts each handler
  independently so one throwing remove accessor does not block later removals.
  An accessor that both leaves a handler attached and refuses its matching remove
  cannot be repaired by WCL; custom event accessors must provide a usable removal
  operation for deterministic cleanup.
- ItemsSource collection/item notifications are posted before snapshot refresh.
  Replacing the source, changing the display path, reading/refreshing snapshots,
  and disposing the view remain owner-thread operations. The underlying enumerable
  must not be concurrently modified while the snapshot is enumerated.
- Dynamic-resource change notifications are posted before resource lookup and
  target application. Resource dictionary mutation/lookup and dynamic-resource
  creation, scope changes, and disposal still require owner-thread serialization.

### Supported threading contract

For an object graph attached to an Avalonia window, the owner is the Avalonia UI
thread. Create and mutate the WCL visual tree, dependency properties, routed-event
handlers, resources, styles, visual states, bindings, and layout state on that
thread. Model objects may publish `INotifyPropertyChanged` from worker threads;
the binding dispatcher is responsible for moving the resulting binding refresh to
the owner thread. Observable item sources may publish collection/item notifications
from worker threads only when the collection implementation itself supports that
usage and does not race the snapshot enumeration; WCL moves the refresh, not the
collection's storage operations, to the owner thread.

For a Runtime-only host without a real dispatcher, `WclInlineDispatcher` executes
on the notifying thread. Such a host must serialize all Runtime operations itself.
It must not interpret the inline dispatcher as a worker-to-owner thread bridge.

### Enforcement decision

No implicit dispatcher was added to `DependencyObject` or `UIElement`. Their
synchronous mutation and event APIs remain synchronous and fail fast when called
from a foreign thread. `DependencyObject` captures its construction thread and
exposes `CheckAccess()` / `VerifyAccess()`; the Runtime ownership audit extended
those checks across the initial visual tree, dependency properties, layout,
routed-event registrations, namescopes, template/visual-state state, binding
lifecycle and item snapshots. The Avalonia builder rejects materialization away
from `Dispatcher.UIThread`, so the construction thread is the intended UI owner.

This is enforcement of thread affinity, not a transfer mechanism and not general
thread safety. An attached object graph cannot be moved to another UI thread;
worker results must arrive through a dispatcher-aware notification path or be
explicitly posted by the host before Runtime state is mutated.

Audit conclusion: the known asynchronous notification sources use the injected
dispatcher, and direct Runtime mutation/event delivery remains owner-thread-only.
The follow-up audit of foreign model event accessors, native callback entry points,
and Runtime Window teardown is recorded below.

## Runtime ownership lifecycle: current Avalonia host

An Avalonia-backed Runtime tree is created together with native Avalonia controls.
`BuildRuntimeWindow` requires `Dispatcher.UIThread`; each Runtime `DependencyObject`
then captures the thread on which it is constructed. Owner checks are enforced at
the audited mutation/read boundaries rather than inferred from the later
`AttachedToVisualTree` event. `IWclDispatcher` is used only for the specific
external-notification paths described above; it is not the owner registry for the
whole object graph.

Ownership does not depend on the later `AttachedToVisualTree` event. A root may
be built before its Window is shown, and a Window may be hidden or detached and
shown again; neither operation changes the Runtime tree's owner. Removing or
reparenting a Runtime child also does not transfer ownership: the whole object
graph remains UI-thread-affine. There is no supported transfer of an existing
Runtime tree to another dispatcher or UI thread.

The current fail-fast checks cover the initial Runtime object graph and its major
mutable subsystems. The subsequent audit of native callbacks and Runtime Window
shutdown ordering is complete for the current Avalonia Runtime path; see the
teardown contract below. Custom event accessors remain an external failure boundary:
WCL cannot force a source to release a delegate when its remove accessor throws.
Do not silently dispatch synchronous mutation APIs: that would change their
semantics, ordering and exception behavior.


## Avalonia callback ownership and Window teardown

The Runtime Window builder now gives every backend subscription an explicit Runtime owner. `WclAvaloniaRuntimeLifetime` records the matching unsubscribe operation on the owning `FrameworkElement`; registrations are removed in reverse order and disposal is idempotent. This applies to presenter state/layout notifications and proxy subscriptions for native button/check-box input, effective-enabled changes, focus, pointer capture, selection changes, TextBox text changes, and visual-tree attach/detach notifications.

When a Runtime Window closes, the builder calls `DisposeRuntimeTree` on the Runtime root. Teardown first disposes model bindings, then walks the WCL visual tree and, from descendants toward the root, cancels coalesced Avalonia Dispatcher callbacks, drops native-control lookup registrations, and detaches backend subscriptions. Template-generated visual roots are separately registered against their owning control so instances created by DataTemplate or ControlTemplate factories are included even when they are not children in the main WCL visual tree. Deferred `VisualTreeChanged` handlers are also tracked by their generated root. A cleanup failure is collected while teardown continues through the remaining backend subscriptions; the aggregate is reported after the cleanup pass.

The builder also removes Window-level `KeyDown` accelerator routing when the Window closes. Button Flyout teardown clears the native Flyout reference and detaches menu-item and radio-group Click handlers, so retaining an old menu-item reference does not keep invoking application handlers after the Window is closed. XAML-declared Runtime routed-event handlers are removed from their Runtime elements during the same teardown.

This is an explicit host-lifecycle contract, not automatic disposal on arbitrary visual detachment: controls may be detached and reattached during normal layout or template work. The Runtime Window owns its generated trees until close. Direct native-control access by application code after close is outside the live-window contract. Runtime mutations and disposal still require the Runtime owner's UI thread. If a custom model event remove accessor refuses to detach a previously attached handler, WCL can invalidate its own callback state but cannot force that external source to release the delegate.

Headless regression coverage verifies that close prevents late worker-originated binding application, native TextBox-to-Runtime synchronization, Runtime-to-native synchronization, native and Runtime button event forwarding, saved Flyout menu callbacks, and Window keyboard accelerator dispatch. The tests also verify idempotent cleanup through the close/finally path.


### Item DataTemplate instance ownership

`ItemsControl`, `ListView`, and `ComboBox` now keep a per-control registry of Runtime roots created by their inline XAML `ItemTemplate`. A generated root is registered as soon as its factory has built the Runtime tree and native-control lookup, before deferred resource/OneTime bindings are attached. When the Runtime item snapshot changes or the effective item-template configuration changes, the corresponding Avalonia proxy disposes all generated roots before synchronizing the native control. This also happens while the native control is detached; a later attach rebuilds the native item collection from the latest Runtime snapshot.

The current adapter clears and repopulates the complete native `Items` collection when a Runtime snapshot changes. The cleanup policy intentionally matches that replacement granularity: all old generated visuals are retired, even when some source objects remain in the collection; Avalonia may then request fresh visuals for the surviving items. The registry clears its instance list before disposal, continues through cleanup failures, and remains reusable for the next materialization cycle. Window teardown invokes the same registry cleanup through the owning control's lifetime registration. This is not a permanent cache of item visuals.

Headless regression tests cover `ItemsControl`, `ListView`, and `ComboBox`: item removal releases the removed item's generated binding; old generated visuals for surviving items are released during the full rebuild while their independent ItemsSource observer remains; replacing/clearing `ItemTemplate` releases current generated visuals; and closing the Window releases both template bindings and source-item observers. If native synchronization later becomes incremental rather than clear-and-repopulate, the registry should evolve to dispose only instances associated with removed/replaced containers and retain surviving instances.


## Legacy native `BuildWindow` callback ownership

`BuildWindow` is the older native-control path: it constructs Avalonia controls
without the WCL Runtime visual tree and does not participate in
`WclAvaloniaRuntimeLifetime`. It therefore uses a separate per-window
`LegacyBuildLifetime` while recursively building the native control tree.

When `WireEvents` resolves and attaches a supported XAML event handler, the
lifetime records the matching detach operation. The current legacy event subset
is Button `Click`, CheckBox `Click` / `Checked` / `Unchecked`, and ListView /
ComboBox `SelectionChanged`. Closing the Window disposes the owner; a failure
during partial construction disposes it in the catch path before the original
build exception is rethrown. Cleanup is idempotent, executes in reverse
registration order, attempts every detach even if one fails, and aggregates
cleanup errors.

The legacy path explicitly rejects WCL ControlTemplate/DataTemplate materialization;
template generation is available only through `BuildRuntimeWindow`. Avalonia's
own native control themes continue to own their internal template lifecycle.
This audit covers event delegates installed by WCL's legacy XAML event resolver;
it does not claim that retaining a closed native control reference makes that
control unusable, or that custom third-party event sources can be forced to
release delegates when their remove accessor refuses to detach them.

Regression coverage exercises all four event families and verifies that none
forward after Window close. A separate failing-build case verifies that the
partial-construction cleanup path is reached after an earlier child has already
resolved an event handler.
