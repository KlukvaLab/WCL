# WCL Runtime invariants

WCL uses explicit runtime contracts to prevent invalid states from silently
crossing subsystem boundaries. This is inspired by the *goal* of Rust's borrow
checker—make invalid operations difficult or impossible—but it is not a Rust
borrow checker and does not claim compile-time ownership or lifetime proofs.

## Contract model

Every subsystem must document four things:

1. **Ownership** — which subsystem owns mutable state and which thread may touch it.
2. **Validity** — conditions that must hold before a value or operation is accepted.
3. **Invalidation** — which derived state becomes stale after a mutation.
4. **Failure** — whether invalid input is rejected, diagnosed, or explicitly unsupported.

A subsystem must not silently assume guarantees that another subsystem has not
provided. When a guarantee is not implemented, it must be marked as a limitation
rather than inferred from the presence of a corresponding native Avalonia object.

## Current invariants

### Runtime object graph

- A visual element has at most one visual parent.
- A parent link and the parent's child collection must agree; detach/replace operations reject inconsistent ownership before mutation.
- The visual tree is acyclic.
- Visual-tree mutation, dependency-property mutation, binding delivery, and
  routed-event delivery are UI-owner-thread operations.
- `VisualChildren` is a read-only view; ownership remains with the parent.
- Cross-thread notifications must be dispatched to the owning thread before
  mutating Runtime state.

### Thread ownership and external notifications

- Every `DependencyObject` captures its construction `Thread`. `CheckAccess()`
  compares the current thread with that owner; `VerifyAccess()` rejects access
  from any other thread. Dependency-property reads are guarded as well as writes.
- Visual-tree operations verify both the parent and child owners before changing
  ownership. An element constructed on a different thread cannot be adopted,
  even when it is detached.
- Runtime event subscription/delivery, routed-event registration/delivery,
  layout entry points and layout-result reads, DataContext/name lookup,
  template/visual-state mutations, control item snapshots, and binding
  expression construction/disposal are owner-thread work.
- `WclStackPanel.Orientation` and `Spacing` are ordinary CLR properties, so
  they explicitly verify owner access and invalidate Measure after an effective
  value change. `PresentedContent` reads and template factory entry points are
  guarded before executing user-provided factories.
- Avalonia's WCL builders create native controls and Runtime elements only on
  `Dispatcher.UIThread`, so newly created objects have the same owner as the
  presented tree.
- Runtime mutations are not automatically posted to a dispatcher. The caller
  must enter Runtime APIs on the owning thread. WCL is not generally thread-safe.
- `IWclDispatcher` is an ingress mechanism for external notifications such as
  `INotifyPropertyChanged`, `INotifyCollectionChanged`, item-property changes,
  and DynamicResource refreshes. Delivery must still be checked against the
  actual Runtime target's owner. `WclInlineDispatcher` executes inline and does
  not marshal; using it for worker-thread notifications causes the owner guard
  to reject the attempted Runtime update rather than corrupt the tree.
- `WclItemsSourceView` owns its immutable source/display snapshots on its
  creation thread. Its source enumerable must not be concurrently mutated while
  the view enumerates it; change notifications are dispatched after mutation.
- `WclResourceDictionary` is a distinct synchronized data store. Entry reads
  and writes use an internal lock; merged/theme graph changes are serialized by
  a graph lock; `Changed` is raised after locks are released. DynamicResource
  expressions remain owner-thread-bound even when a dictionary changes on a
  worker thread.
- Public collection views are stable snapshots or guarded views. Holding a
  previously obtained collection reference cannot expose a mutable backing
  list to a worker thread.

### Dependency-property callbacks and value-source mutation

- Dependency-property stores belong to one Runtime object and are mutated only
  on its owner thread.
- Effective-value change callbacks run only when the effective value changes.
  They may read the current property and may mutate a different property.
- Within the Style layer, the most recently applied source wins. Reapplying an
  existing source promotes it; a failed callback restores the exact previous
  entry and precedence. VisualState overlays use the same explicit sequence
  model, but remain a higher-priority layer than Local and Style values.
- One VisualState cannot contain duplicate setters for the same target-name and
  dependency-property identity. This removes order-dependent overwrites and
  keeps the transition snapshot model one-entry-per-target/property.
- A validation or property-changed callback cannot mutate the same
  object/property pair while it is active. WCL rejects this with
  `InvalidOperationException` before the nested mutation changes a value source.
- This restriction prevents recursive same-property notification and avoids an
  outer failed mutation rolling back over a nested write. It is a deliberate WCL
  policy, not a claim of exact WinUI reentrancy parity.
- If a property-changed callback throws, the initiating value-source mutation
  is rolled back before the exception propagates. Changes the callback made to
  other properties or external objects are not implicitly part of that
  transaction. Multi-property visual-state transitions have their own snapshot
  and reverse-rollback boundary.

### Transform descriptions

- Transform values are immutable after construction.
- Translation, scale, and rotation components must be finite numbers.
- A transform group must have at least one child and cannot contain nulls.
- A group takes a defensive snapshot of its input collection; later mutation
  of the caller's collection cannot change the Runtime transform.
- Nested groups are limited to 32 levels.
- `RenderTransformOrigin` components must be finite. Values outside 0–1 are
  permitted and are not clamped.
- A zero scale is currently valid as a render transform. It can produce a
  non-invertible matrix; any future Runtime-owned hit-test implementation must
  define this case explicitly rather than assume an inverse exists.

### Measure/Arrange invalidation and reentrancy

- Each element tracks independent Measure and Arrange invalidation generations.
  A Measure pass marks the previous Arrange result stale and captures the current
  Measure generation. Its `IsMeasureValid` result becomes true only if no new
  Measure invalidation was raised while `MeasureOverride` ran.
- Arrange uses both generations. `IsArrangeValid` becomes true only if the
  element remained Measure-valid and neither generation changed during the
  arrange pass. A child invalidating its parent during arrangement therefore
  leaves the parent invalid for a later pass.
- If Arrange has to invoke Measure and that Measure is invalidated before it
  completes, Arrange stops before changing `LayoutSlot` or invoking
  `ArrangeOverride`; stale `DesiredSize` is not used to publish geometry.
- Same-element layout reentrancy is rejected across both phases, including
  Measure-from-MeasureOverride, Arrange-from-MeasureOverride,
  Arrange-from-ArrangeOverride, and Measure-from-ArrangeOverride. Per-pass flags
  are restored in `finally`, so failed passes can be retried.
- An invalidation generation is distinct from the `Is*Valid` flag: callbacks may
  raise another invalidation while the current pass is already marked invalid.
  The monotonically advancing generation prevents the outer pass from erasing
  that newer request when it returns.

### Layout, rendering, and input are separate contracts

- `RenderTransform` is applied after layout and does not change measure, arrange,
  or the layout slot.
- Avalonia currently owns native pointer hit testing for the presented control
  tree. WCL forwards native properties such as `IsHitTestVisible`, clipping,
  and render transforms.
- WCL does **not** currently implement an independent transformed hit-test
  geometry engine. Therefore, a native Avalonia transform being present is not
  by itself proof of WCL-level input parity.
- Pixel-level rendering, transformed pointer targeting, clipping interactions,
  and transform composition order require dedicated integration tests.

## Enforcement strategy

Use the strongest practical enforcement at each boundary:

1. Immutable types and constructors for values that can be validated locally.
2. Dependency-property validators for values entering through Runtime APIs.
3. Build-time validation with source locations for XAML declarations.
4. Owner-thread dispatch for cross-thread notifications.
5. Regression tests for every invariant and for invalid input.
6. Diagnostics for unsupported behavior; never silently claim parity.
7. Validate both sides of ownership relationships before changing either side.

C# cannot statically prove the full ownership/lifetime model of the Runtime.
Where compile-time enforcement is unavailable, the Runtime must keep mutable
state encapsulated, expose read-only views, validate transitions, and test the
contract. Future APIs should prefer handles or scoped operations over exposing
mutable internal collections.

## Adding a feature

A feature is not considered complete merely because its native Avalonia property
is assigned. Its implementation must state which invariants it relies on, which
state it invalidates, and which behavior is delegated to Avalonia. Tests must
cover both the WCL-facing contract and the native integration boundary.
