# Kotlin application hosted by WCL

**Status:** architecture proposal; no runtime ABI or loader implementation is claimed yet.

## Core idea

WCL is the executable host. A Kotlin/Native application is compiled as a shared
library (a `.so` on Linux, a `.dll` on Windows) and exports a stable C ABI entry
point, initially named `startApp`. WCL starts its own Avalonia application and
window, loads the Kotlin library, resolves the entry point, and invokes it with
a versioned WCL host table. Kotlin does not load Avalonia or own the native
window in this model.

Kotlin supplies application logic and describes the UI. WCL owns XAML parsing,
validation, IR, runtime controls, layout, input, rendering and native window
lifecycle. The first prototype should use XAML strings/data passed through the
host API; a later build-time resource pipeline can be considered separately.

```text
Kotlin/Native shared library (.so on Linux; .dll on Windows)
  startApp(WclApplicationApi*)
       │  register app callbacks / provide initial UI description
       ▼
WCL Runtime Host (.NET + Avalonia)
  load library → resolve startApp → initialize application
       │
       ├─ UI description / state updates → WCL parser and runtime
       ├─ user input / UI events → Kotlin callbacks
       └─ stop / dispose ← application lifecycle
       ▼
Native desktop window owned by WCL
```

## Three contracts

### Application ABI

Defines `startApp`, optional shutdown entry point, ABI negotiation, startup
configuration and application lifecycle. WCL owns the loaded library handle
and must not unload it while callbacks or application objects remain alive.

### UI ABI

Defines how Kotlin supplies initial XAML, updates data/state, registers event
handlers and receives UI events. Use opaque handles and typed, length-delimited
records. XAML is untrusted data and must pass the existing WCL parser limits
and allowlists. No arbitrary reflection, executable markup, raw CLR objects or
serialized delegates cross the boundary.

### Host ABI

Defines capabilities exposed by WCL: logging, diagnostics, UI creation/update,
resource access, lifecycle notifications and window management. Capabilities
are explicitly versioned and negotiated; the Kotlin application cannot assume
a function is present just because a newer host might provide it.

#### Window management capability

WCL owns every native window. Kotlin receives opaque `WclWindowHandle` values
and requests operations through the Host ABI; it never creates or manipulates
HWND, X11 or Wayland objects directly. The initial public surface should cover:

- create a window from a bounded XAML document and receive its opaque handle;
- set or read the window title;
- set the window icon from a length-delimited image buffer (PNG as the
  portable baseline; WCL copies/decodes the bytes during the call, so Kotlin
  may release its buffer after the call returns);
- show, hide and close a window;
- receive a close-request / closed notification so Kotlin can release
  window-scoped state and callbacks.

The first window created by `startApp` is the primary window. Closing a
secondary window only closes that window. Closing the primary window requests
application shutdown; the host then closes remaining windows in a defined
order. If the application has no live windows, it terminates normally. A
window handle becomes invalid after its closed notification and must not be
reused. Handle validation must reject stale or cross-application handles.

Window operations are UI-thread-affine internally. Calls made from a Kotlin
callback already running on the WCL UI thread may complete synchronously;
other threads must use an explicit asynchronous enqueue operation rather than
blocking on the UI thread. Host callbacks into Kotlin must never run while
internal WCL locks are held. These operations are negotiated Host ABI
capabilities, not implicit functions in the base ABI.

## Ownership and threading

- WCL owns the Avalonia UI thread, native window, visual tree and render loop.
- Kotlin owns its application state and Kotlin-side allocations.
- Every cross-boundary object is represented by an opaque handle with explicit
  owner and release operation.
- UI calls are dispatched onto WCL's UI thread. The initial prototype may
  require calls from Kotlin callbacks to be synchronous only while invoked by
  WCL; asynchronous updates need an explicit enqueue operation.
- WCL never calls into Kotlin while holding WCL internal locks.
- Shutdown order: stop accepting events, notify Kotlin, detach callbacks,
  dispose WCL views, invoke Kotlin shutdown, then unload the library.
- Exceptions/panics never cross the C ABI. Both sides return status codes and
  bounded diagnostics.

## Native library loading

Use explicit application paths and platform loaders (`NativeLibrary` or a
small native shim), not ambient current-directory search. Validate ABI version
before calling `startApp`. Treat the library as trusted application code: a
native library executes with the host process privileges. XAML remains a
separate untrusted-input boundary and must not be allowed to load native code.

Kotlin/Native exports and calling conventions need a proof-of-concept on both
Linux and Windows. Confirm symbol visibility, entry-point signature, memory
ownership, runtime initialization and shutdown before freezing the ABI.

## Rendering model

The default model is **WCL-owned top-level windows**, not foreign-window
embedding. This avoids requiring Kotlin/Compose to host an Avalonia surface.
The Kotlin application asks WCL to create/update its UI; Avalonia renders it in
WCL-owned windows. Additional windows use the negotiated Window management
capability and opaque handles described above.

Foreign HWND/X11/Wayland surface embedding is not a prerequisite for this
architecture. Revisit it only if a concrete product requirement says a WCL view
must be embedded inside a window owned by another toolkit. Wayland embedding
and popup/input behavior must not be assumed equivalent to X11.

## Minimal proof of concept

1. Build a tiny Kotlin/Native shared library exporting `startApp` with a C ABI.
2. Build a WCL Host that loads the library by explicit path and checks ABI
   version before invoking the entry point.
3. Pass a host function table with one operation: submit initial XAML.
4. Display a `TextBlock` and `Button` in a WCL-owned Avalonia window.
5. Route Button click to one Kotlin callback; update a displayed value.
6. Close the window and prove deterministic shutdown/unload without callbacks
   after teardown.
7. Repeat on Linux and Windows before choosing NativeAOT versus hostfxr and
   before designing the full public ABI.

This prototype validates the hosting direction only. It does not imply that
Kotlin/Native can safely unload every runtime or that all WCL controls are
already exposed through the ABI.
