# Kotlin-facing WCL API

## Goal

Kotlin/Native is the primary consumer. Kotlin supplies XAML and data/context to
WCL; WCL parses and builds the runtime tree, owns the Avalonia controls, and
renders the result. Kotlin must not recreate the visual tree in Compose and
must not need to understand WCL's internal .NET object model.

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

The eventual Kotlin API should feel like a UI toolkit, not like a remote preview
service. A Kotlin caller should be able to:

1. initialize WCL once for the process/application;
2. create a WCL view from an XAML string (or a document handle);
3. provide a constrained data context and event callback bridge;
4. attach the view to a native host/container and set its available size;
5. update data/context and receive UI events;
6. dispose the view and release all native/.NET resources.

The XAML document remains data. Event handlers and bindings cross the boundary
as registered callback IDs / typed values, never as executable XAML text,
reflection paths, arbitrary CLR type names, or serialized delegates. Unsupported
XAML remains a structured diagnostic.

## Architecture boundary

```text
Kotlin/Native application
  ├─ XAML source + typed data/event callbacks
  └─ WCL Kotlin bindings (cinterop over a stable C ABI)
          │
          ▼
  WCL native facade / hostfxr or NativeAOT adapter
          │ opaque handles + versioned POD structs
          ▼
  Wcl.Api (.NET facade)
          │
          ▼
  Parser → IR → Compat → Runtime → Avalonia backend
          │
          ▼
  Native render surface hosted by the Kotlin application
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
one until a minimal Linux and Windows prototype proves loading, rendering,
callbacks, and shutdown.

## Rendering and host integration

A C ABI only solves calls into WCL; it does not automatically make Avalonia's
rendered UI embeddable in a Kotlin-owned window. This is a first-class part of
the API and must be prototyped before the ABI is frozen.

The host contract needs to cover:

- creating/attaching a render surface to a platform-native parent or supplying
  a host-owned surface;
- resize, scale factor, DPI, visibility, focus and activation;
- pointer, keyboard, text input, clipboard and accessibility forwarding;
- rendering/presentation synchronization and UI-thread ownership;
- native child windows/popups (ComboBox/Flyout), z-order and teardown.

On Windows, validate HWND hosting and input/focus handoff. On Linux, do not
assume X11 and Wayland have the same embedding mechanism; validate the intended
backend/session separately. If Avalonia cannot render into a foreign host with
the required behavior, the fallback is a WCL-owned top-level window or a
platform-specific host adapter—not silently reverting to a JSON preview
process while claiming in-process embedding.

## Initial API surface (proposal)

- `wcl_initialize(config) -> status`
- `wcl_get_abi_version() -> version`
- `wcl_view_create(xaml_utf8, length, options, out_view, out_diagnostics)`
- `wcl_view_set_data(view, value_handle)`
- `wcl_view_set_size(view, width, height, scale_factor)`
- `wcl_view_attach(view, host_descriptor)` / `wcl_view_detach(view)`
- `wcl_view_set_event_callback(view, callback_id, callback, user_data)`
- `wcl_view_dispatch_input(view, input_event)` (only if host forwarding is
  required by the chosen Avalonia embedding path)
- `wcl_view_destroy(view)`
- explicit release functions for returned buffers/diagnostics.

This list is illustrative, not a frozen ABI. Prefer a small opaque-handle API
and typed value/event records over a large mirrored WinUI object API. Kotlin
should not be required to manipulate individual WCL controls unless a concrete
use case proves that necessary; the XAML is the UI description.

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

1. **Host feasibility spike:** one static XAML view, one real Avalonia control,
   attach to a foreign native host on Windows and Linux, resize/input/close.
2. **ABI spike:** create/destroy view and retrieve diagnostics using opaque
   handles from a tiny Kotlin/Native `cinterop` consumer.
3. **Lifecycle and event spike:** one Button click callback, one data update,
   background-thread rejection/marshalling and deterministic disposal.
4. **Public `Wcl.Api` facade and generated Kotlin cinterop declarations.**
5. **Packaging:** native library/runtime distribution per OS/architecture,
   version compatibility, signing where relevant, and clean-machine smoke tests.

Keep a separate-process preview host for editor development if useful, but it
is not the primary runtime contract for the Kotlin application.
