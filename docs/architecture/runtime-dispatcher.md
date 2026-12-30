# Runtime dispatcher and thread ownership

## Status

Runtime dispatcher contract is used by ItemsSource snapshots, live bindings, and dynamic-resource refreshes. This is not a general Runtime thread-safety guarantee.

## Problem

`Wcl.Runtime.WclItemsSourceView` owns mutable snapshots and subscriptions. Collection and item notifications now refresh immediately when already on the dispatcher owner thread, or post one coalesced refresh when raised elsewhere. Avalonia injects an adapter over `Dispatcher.UIThread` into the three Runtime item controls.

The dispatcher is injected into the Runtime model itself so snapshot replacement, observer subscription changes, and `Changed` callbacks happen on the same owner thread as the native backend. The proxy-level native synchronization remains a separate layer. Every Avalonia proxy now gates its `SyncToNative` path through a shared UI-thread scheduler, which coalesces pending work per proxy and reads the latest Runtime state when it runs. Presenter and proxy layout invalidations are also marshalled before calling Avalonia invalidation APIs. This is a backend safety boundary, not permission to mutate Runtime objects concurrently.

## Implemented contract

The backend-neutral dispatcher abstraction in `Wcl.Runtime` is `IWclDispatcher`:

- `CheckAccess()` reports whether the caller is on the dispatcher's owner thread.
- `Post(Action)` schedules work on that owner thread and returns immediately.
- Runtime code depends only on this interface; Avalonia implements it by adapting `Dispatcher.UIThread`.
- The default dispatcher for controls created without a host remains an inline/thread-affine implementation. It does not silently create a thread or claim thread safety.
- The dispatcher is injected into the Runtime control / `WclItemsSourceView` at construction by the host builder, rather than stored in a global static or inferred from ambient `SynchronizationContext`.

`WclItemsSourceView` routes collection and item notifications through this dispatcher before mutating its snapshots, subscriptions, or raising `Changed` when a thread hop is required. `WclBindingExpression` similarly dispatches external `INotifyPropertyChanged` callbacks before rebuilding path subscriptions or applying a value to the target. Dynamic-resource expressions dispatch resource-dictionary and theme notifications before resolving and applying the new resource. `WclItemsSourceView` coalesces queued refreshes and invalidates stale callbacks on source replacement or disposal; binding and dynamic-resource callbacks currently post independently and check disposal before applying.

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
6. [x] Route live binding source notifications through the Runtime dispatcher; add a worker-thread regression test.
7. [x] Route dynamic-resource dictionary/theme notifications through the Runtime dispatcher; add a worker-thread regression test.
8. [x] Gate all Avalonia proxy state-to-native synchronization through a shared UI-thread scheduler; verify a worker-thread Runtime property change is applied after the UI queue drains.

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
