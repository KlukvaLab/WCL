# Kotlin application hosted by WCL

**Status:** architecture proposal; no runtime ABI or loader implementation is claimed yet.

## Core idea

WCL is the executable host. A Kotlin/Native application is compiled as a shared
library (a `.so` on Linux, a `.dll` on Windows) and exports a stable C ABI entry
point, initially named `wcl_app_start`. WCL starts its own Avalonia application and
window, loads the Kotlin library, resolves the entry point, and invokes it with
a versioned WCL host table. Kotlin does not load Avalonia or own the native
window in this model.

Kotlin supplies application logic and describes the UI. WCL owns XAML parsing,
validation, IR, runtime controls, layout, input, rendering and native window
lifecycle. The first prototype should use XAML strings/data passed through the
host API; a later build-time resource pipeline can be considered separately.

```text
Kotlin/Native shared library (.so on Linux; .dll on Windows)
  wcl_app_start(WclHostApi*, WclApplicationCallbacks*)
       │  register app callbacks / provide initial UI description
       ▼
WCL Runtime Host (.NET + Avalonia)
  load library → resolve wcl_app_start → initialize application
       │
       ├─ UI description / state updates → WCL parser and runtime
       ├─ user input / UI events → Kotlin callbacks
       └─ stop / dispose ← application lifecycle
       ▼
Native desktop window owned by WCL
```

## Three contracts

### Application ABI

Defines `wcl_app_start`, ABI negotiation, startup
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
- set the window title;
- set the window icon from a length-delimited image buffer (PNG as the
  portable baseline; WCL copies/decodes the bytes during the call, so Kotlin
  may release its buffer after the call returns);
- show, hide and close a window;
- receive a close-request / closed notification so Kotlin can release
  window-scoped state and callbacks.

The first window created during `wcl_app_start` is the primary window. Closing a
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

## Proposed C ABI v0 shape

The first C header lives at `docs/abi/wcl-application-abi-v0.h`. It is a
versioned design artifact, not a frozen compatibility promise. The initial
entry point is `wcl_app_start(const WclHostApi*, WclApplicationCallbacks*)`.
The host passes a function table and a caller-owned output buffer for the
application callback table. `WclStatus` is a fixed-width `int32_t`; handles are
`uint64_t` tokens with zero reserved as invalid. Structs use natural C layout,
fixed-width scalar fields, and a leading `struct_size`; do not use `#pragma
pack` or assume a fixed total size across 32-bit and 64-bit targets.

All strings are UTF-8 byte spans with explicit lengths; no NUL terminator is
required. All input spans are borrowed only for the duration of the call. The
host copies XAML and PNG data before returning. No memory allocated by one
runtime is freed by the other, and no Kotlin object pointer is exposed as a
public handle. `host_context` and `application_context` are opaque context tokens that must
only be passed back to their owner; the other side must never dereference them.
Kotlin may use a `StableRef` behind `application_context`, but it must release
that reference during `on_shutdown` after callbacks have stopped.

The host initializes `out_callbacks.struct_size` with the output buffer
capacity before calling `wcl_app_start`. Kotlin must check that capacity before
writing and then set it to the number of bytes initialized. The host initializes
`host_api.struct_size` to its available table size. An application checks that
the required prefix is present and may ignore unknown trailing fields. A major
version mismatch is rejected; minor versions are additive only when guarded
by `struct_size`, capability bits and non-null function pointers. Reserved
fields must be zero from the producer and ignored by the consumer. Host-to-Kotlin
callbacks return `WclStatus` as well; Kotlin callback wrappers must catch their
own exceptions and return an error status instead of unwinding through C.

The initial window calls are synchronous and UI-thread-only. They return
`WCL_E_WRONG_THREAD` when called from another thread; a later ABI revision can
add explicit asynchronous enqueue calls rather than making synchronous calls
block on the UI thread. `window_create` returns a hidden window; on failure it
must leave `out_window` set to zero. `window_close` initiates closure;
`on_window_closed` is delivered after the handle has become invalid and is not
called inline from the initiating host function. A primary window close
initiates application shutdown. The window-management capability bit is set
only when its required function pointers are present. A missing capability
must be treated as unsupported rather than as a null-callable function.

`docs/abi/poc-linux` contains a Kotlin/Native 2.4.0 Linux x86-64 proof of
concept. It compiles the header through cinterop, exports `wcl_app_start` with
`@CName`, loads the resulting `.so` from a C host, and validates struct
capacity and version rejection. This proves the basic symbol and struct
boundary on Linux x86-64 only; it does not prove runtime unloading or Windows
compatibility.

## Ownership and threading

- WCL owns the Avalonia UI thread, native window, visual tree and render loop.
- Kotlin owns its application state and Kotlin-side allocations.
- Every cross-boundary object is represented by an opaque handle with explicit
  owner and release operation.
- UI calls are dispatched onto WCL's UI thread. The initial prototype may
  require calls from Kotlin callbacks to be synchronous only while invoked by
  WCL; asynchronous updates need an explicit enqueue operation.
- WCL never calls into Kotlin while holding WCL internal locks.
- Shutdown order: stop accepting new events, invoke the Kotlin `on_shutdown`
  callback once, detach all callbacks, dispose WCL views, then unload the
  library only if the runtime's unload safety has been established.
- Exceptions/panics never cross the C ABI. Host functions and Kotlin callbacks
  return status codes; Kotlin callback wrappers catch exceptions and translate
  them to a failure status. Detailed diagnostics use a separate host logging
  operation in a later capability revision.

## Native library loading

Use explicit application paths and platform loaders (`NativeLibrary` or a
small native shim), not ambient current-directory search. Validate ABI version
before calling `wcl_app_start`. Treat the library as trusted application code: a
native library executes with the host process privileges. XAML remains a
separate untrusted-input boundary and must not be allowed to load native code.

The Linux x86-64 export and C-struct boundary now have a minimal proof of
concept. Windows export/calling-convention behavior, cross-architecture layout,
runtime initialization and shutdown still need independent validation before
the ABI can be frozen.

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

1. Build a tiny Kotlin/Native shared library exporting `wcl_app_start` with a C ABI.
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
