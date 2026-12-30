# Kotlin integration API (design notes)

WCL is implemented in .NET and uses Avalonia for rendering. `kotlin-winrt` is a
separate Kotlin/Native WinRT binding project; it is not a build target or a
platform module of WCL. WCL must expose a documented, versioned integration API
that Kotlin code can consume without taking a dependency on WCL implementation
assemblies or on WinUI SDK binaries.

## Boundary requirements

- Keep the core parser, IR, compatibility registry, runtime and Avalonia backend
  in this repository. Do not put Kotlin/WinRT bindings here.
- Define a stable language-neutral contract for loading XAML, receiving
  diagnostics, describing supported capabilities, and requesting preview
  lifecycle operations.
- Do not expose CLR object graphs, reflection handles, arbitrary type names,
  delegates, or unrestricted Binding paths across the boundary.
- Version every request/response and make failures structured and bounded.
- Treat XAML and all data received from the editor as untrusted input. Reuse the
  parser and compatibility allow-lists; never add a second permissive parser.

## Candidate implementation

Start with a small `Wcl.Api` facade over existing public parser/builder APIs.
The first integration transport should be a local JSON-RPC-style protocol over
stdio or a private local socket, with explicit request IDs, protocol version,
message-size limits, cancellation, and structured diagnostics. This is
callable from Kotlin/JVM and Kotlin/Native without requiring either runtime to
+load the other directly. The preview process owns Avalonia's UI thread and
returns lifecycle/session identifiers rather than serializing native controls.

Keep the transport behind an interface so a later Windows-only C ABI/NativeAOT
adapter or an in-process bridge can be evaluated independently. A C ABI alone
does not make Avalonia controls embeddable in Compose; embedding and event/input
handoff need a separate platform-host contract.

## First contract slice

1. `hello`: protocol version, WCL version, supported operations/capabilities.
2. `document.validate`: XAML text + source label -> diagnostics and document ID.
3. `preview.open`: document ID + theme + bounded options -> session ID.
4. `preview.close`: session ID -> idempotent close result.
5. `session.event`: bounded preview events and diagnostics, if needed by editor.

The exact transport and whether Kotlin needs an embedded native surface or only
document/preview services must be decided before promising an in-process ABI.
+EOF
# Remove accidental leading plus signs from heredoc patch-style lines
sed -i 's/^+//' KOTLIN_API.md
git add .github/workflows/ci.yml KOTLIN_API.md && git commit -m "docs: define Kotlin integration API boundary" && git push origin main
