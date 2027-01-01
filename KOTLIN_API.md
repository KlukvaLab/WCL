# Kotlin-facing WCL API

## Goal

Kotlin/Native is the primary application implementation language, but WCL is the host. A compiled Kotlin shared library exports `startApp`; WCL loads it, initializes the Kotlin application through a versioned C ABI, and owns the Avalonia window, runtime tree and rendering. Kotlin supplies UI descriptions, state and callbacks; it does not load WCL into a Kotlin-owned window.

This is analogous to the *developer-facing workflow* of
[`compose-fluent/kotlin-winrt`](https://github.com/compose-fluent/kotlin-winrt):
Kotlin code and XAML are authored together and Kotlin controls the resulting
UI. It is not the same implementation pipeline. Kotlin/WinRT compiles XAML
through a customized Microsoft XamlCompiler into WinUI/XBF artifacts and
connects generated Kotlin declarations to native WinUI objects. WCL instead
accepts XAML as runtime input and renders its supported subset through Avalonia.
Do not copy WinRT projections, COM authoring, XBF, or WinUI SDK dependencies
into WCL.

## Required programming model

The Kotlin application exports `startApp` and optional lifecycle callbacks. WCL
loads the shared library, negotiates ABI compatibility, starts the Kotlin
application and provides a host function table. Kotlin submits an initial XAML
document, then sends bounded state updates and receives UI events through
registered callbacks. WCL owns the native window and all rendering.

The XAML document remains data. Event handlers cross the boundary as callback
IDs / typed values, never as executable XAML text, reflection paths, arbitrary
CLR type names, or serialized delegates. Unsupported XAML remains a structured
diagnostic.

## Architecture boundary

The current target is the WCL-hosted application model documented in [`docs/architecture/kotlin-application-host.md`](docs/architecture/kotlin-application-host.md). The earlier foreign-host surface-embedding discussion below is retained only as a fallback if a future requirement explicitly demands embedding inside a Kotlin-owned window; it is not a prerequisite for the initial architecture.

```text
WCL Runtime Host (.NET + Avalonia)
  ├─ loads Kotlin Linux shared library (.so)
  ├─ resolves and calls startApp(WclApplicationApi*)
  └─ owns window, UI thread and render loop
          │
          ▼
  Kotlin/Native application (C ABI exports + host callbacks)
          │
          ▼
  WCL UI ABI / application API
          │
          ▼
  WCL native facade / hostfxr or NativeAOT adapter
          │ opaque handles + versioned POD structs
          ▼
  Wcl.Api (.NET facade)
          │
          ▼
  Parser → IR → Compat → Runtime → Wcl.Render (Avalonia-backed)
          │
          ▼
  Avalonia native window owned by WCL
```

Keep the public ABI language-neutral and C-compatible: opaque handles, fixed
width integers, UTF-8 byte buffers with explicit lengths, caller-owned output
buffers or explicit release functions, and versioned structs. No CLR references,
GC pointers, C++ types, Kotlin object layouts, or exceptions cross the ABI.

The .NET hosting strategy is an implementation choice to validate, not an
assumption. Compare a small NativeAOT-exported facade with a `hostfxr`-based
native shim. NativeAOT is attractive for a C ABI but must be proven compatible
with the Avalonia backend and required runtime features. `hostfxr` preserves the
normal .NET runtime but adds deployment and lifetime complexity. Do not select
one until a minimal Linux prototype proves loading, rendering, callbacks, and
shutdown. Windows is outside the WCL product scope.

## Rendering and host integration

The Linux-only initial model is a WCL-owned top-level window rendered through Avalonia. The host contract
covers window creation, resize, DPI, visibility, focus, keyboard/pointer input,
clipboard, accessibility, popup ownership and teardown. Kotlin does not need to
embed an Avalonia surface into a Compose-owned window.

Foreign X11/Wayland surface embedding is deferred unless a concrete Linux product
requirement emerges. Real Linux desktop smoke tests are required for WCL-owned windows and input behavior.

## Initial API surface (proposal)

- `wcl_get_abi_version() -> version`
- `startApp(const WclApplicationApi* host)` exported by the Kotlin shared library
- `host.submit_xaml(bytes, length, options, out_view, out_diagnostics)`
- `host.update_data(view, value_record)`
- `host.register_event_handler(view, event_id, callback_id)`
- `host.log(level, bytes, length)` and `host.report_diagnostic(...)`
- optional Kotlin `stopApp(reason)` lifecycle export
- explicit release functions for returned buffers/handles.

The exact C signatures are not frozen. Prefer opaque handles, fixed-width
integers, UTF-8 buffers with explicit lengths and versioned function tables.
Do not mirror the entire WinUI object model across the ABI.

## Safety and lifecycle requirements

- Bound XAML size, nesting, collection counts, strings, callback counts and
  diagnostic output. Validate all pointers, lengths, enum values and handles.
- Never execute XAML-provided code or dynamically load arbitrary assemblies.
- Use allow-listed WCL types/properties/bindings; the ABI must not widen the
  untrusted XAML capability surface.
- Define thread affinity explicitly. UI mutations and disposal run on the WCL
  UI dispatcher; cross-thread calls either marshal safely or return a defined
  error. Never invoke Kotlin callbacks while holding internal WCL locks.
- Make destroy idempotent or return a stable invalid-handle status; prevent
  callbacks after destruction; define callback reentrancy and exception mapping.
- Ensure ownership of every buffer, handle, callback context and native surface
  is explicit and testable.

## Implementation order

1. **Application loading spike:** load a Kotlin/Native Linux `.so`, resolve `startApp`, negotiate ABI version and shut down safely.
2. **UI spike:** Kotlin submits XAML to a WCL-owned Avalonia window and receives structured diagnostics.
3. **Lifecycle and event spike:** one Button click callback, one data update, UI-thread dispatch and deterministic library/view disposal.
4. **Public `Wcl.Api` facade and generated Kotlin cinterop declarations.**
5. **Packaging:** Linux native library/runtime distribution for supported architectures, version
   compatibility, and clean-install smoke tests.

Keep the existing separate-process Preview Host for editor development. It is not the application-host contract. The initial application runtime is WCL-owned and loads Kotlin as a shared library.
