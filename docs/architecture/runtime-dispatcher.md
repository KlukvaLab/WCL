# Runtime dispatcher and thread ownership

## Status

Design decision in progress. No public threading guarantee is added by this note.

## Problem

`Wcl.Runtime.WclItemsSourceView` owns mutable snapshots and subscriptions. Its collection and item notification handlers currently call `Refresh()` on the thread that raised the event. The Avalonia proxies separately post native-control synchronization to `Dispatcher.UIThread`.

That split protects Avalonia controls from direct worker-thread mutation, but it does not serialize Runtime snapshot replacement, observer subscription changes, or `Changed` callbacks. A backend-specific dispatcher in the proxy is too late to protect those operations.

## Proposed contract

Introduce a small backend-neutral dispatcher abstraction in `Wcl.Runtime`:

- `CheckAccess()` reports whether the caller is on the dispatcher's owner thread.
- `Post(Action)` schedules work on that owner thread and returns immediately.
- Runtime code depends only on this interface; Avalonia implements it by adapting `Dispatcher.UIThread`.
- The default dispatcher for controls created without a host remains an inline/thread-affine implementation. It does not silently create a thread or claim thread safety.
- The dispatcher is injected into the Runtime control / `WclItemsSourceView` at construction by the host builder, rather than stored in a global static or inferred from ambient `SynchronizationContext`.

`WclItemsSourceView` will route collection and item notifications through this dispatcher before mutating its snapshots, subscriptions, or raising `Changed`. A single pending-refresh flag may coalesce bursts; the callback reads the latest source state, not captured stale event args. Source replacement and disposal must invalidate queued callbacks so they cannot refresh a replaced or disposed view.

## Important limit: source collection synchronization

Dispatching the refresh callback does **not** make an arbitrary `ObservableCollection<T>` safe for concurrent reads and writes. In particular, a worker can mutate the source again while the UI thread enumerates it, or a Reset notification can require a full enumeration while another write is in progress.

The first implementation must therefore state a precise source contract:

1. Runtime view state and all `Changed` callbacks are owned by the injected dispatcher.
2. The source collection itself must not be concurrently mutated while WCL snapshots it. Callers must serialize source writes with snapshot reads, or use a future explicit collection-synchronization contract.
3. WCL does not promise that merely raising `CollectionChanged` from a worker thread makes concurrent collection mutation safe.
4. Item property getters used by `DisplayMemberPath` must be safe to read on the dispatcher thread.

If stronger support is needed later, add an explicit synchronization callback / lock contract similar in purpose to collection synchronization APIs, or accept immutable change records that can be applied without enumerating the source. Do not silently assume either policy.

## Lifecycle and ordering

- Source replacement increments a generation; queued work from an older generation is ignored.
- Disposal increments the generation, detaches observers, and makes queued work a no-op.
- Multiple notifications may collapse into one refresh, but the final snapshot must represent the latest stable source state.
- `ItemsSource`, `DisplayMemberPath`, `SetStaticItems`, and `Dispose` remain owner-thread operations. Cross-thread calls to these APIs are not implicitly marshalled in the first iteration.
- `Changed` is raised on the owner thread only.
- Runtime's dispatcher is independent of Avalonia's native-control sync scheduling. The backend may still coalesce native updates, but it must not be the only layer doing dispatch.

## Implementation sequence

1. Add the Runtime interface and an inline implementation; test owner-thread and posting semantics with a deterministic fake dispatcher.
2. Inject an Avalonia adapter from `WclAvaloniaBuilder` into `ItemsControl`, `ListView`, and `ComboBox` Runtime models.
3. Move collection/item notification refresh scheduling into `WclItemsSourceView`; add generation-based stale callback suppression and coalescing.
4. Add deterministic tests for worker notifications, replacement-before-drain, disposal-before-drain, item notifications, and multiple queued notifications.
5. Keep concurrent source mutation explicitly unsupported unless a separate synchronization mechanism is designed and tested.

## Non-goals

- Making all of `Wcl.Runtime` thread-safe.
- Allowing dependency-property, visual-tree, routed-event, or binding lifecycle mutation from arbitrary threads.
- Adding locks around every Runtime collection.
- Changing the ABI or exposing Avalonia types from `Wcl.Runtime`.
