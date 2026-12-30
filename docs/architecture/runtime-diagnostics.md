# Runtime diagnostics

## Boundary

`Wcl.Runtime` defines diagnostic data and the `IWclRuntimeDiagnosticSink` interface. It does not choose a logger, file path, console, UI surface, or platform service. The host owns the sink's lifetime and destination.

A host supplies a sink through `WclAvaloniaBuilder`:

```csharp
var window = new WclAvaloniaBuilder(diagnosticSink: sink)
    .BuildRuntimeWindow(document, dataContext);
```

The restricted builder path also accepts a sink:

```csharp
var window = new WclAvaloniaBuilder()
    .BuildUntrustedRuntimeWindow(document, diagnosticSink: sink);
```

A sink receives immutable `WclRuntimeDiagnostic` records with:

- stable code and severity;
- a human-readable message;
- optional logical subject, exception, operation and binding/resource path;
- optional source coordinates formatted at the Parser/IR-to-Runtime boundary.

Runtime deliberately has no dependency on `Wcl.IR`; source coordinates cross the boundary as an optional string.

## Current diagnostic coverage

- `WCLBND001`: a binding source path read failed; the configured fallback is applied.
- `WCLBND002`: a TwoWay target value could not be converted to the source property type; write-back is skipped.
- `WCLBND003`: a TwoWay source getter or setter failed; the exception is contained.
- `WCLBND004`: a caller-supplied property access policy threw; access fails closed and the policy exception is reported.
- `WCLBND004`: a caller-supplied property access policy threw; access fails closed and the policy exception is reported.
- `WCLRES001`: a DynamicResource lookup failed. A required initial lookup remains an error; a later missing value preserves the last applied value.
- `WCLRES002`: a DynamicResource value has the wrong type. Initial resolution fails; a later mismatch preserves the last applied value.
- `WCLRES003`: applying a DynamicResource value failed. The exception is reported and rethrown, and the cached value is not advanced.
- `WCLRES004`: a callback repeatedly mutates its own DynamicResource and exceeds the bounded reentrant-refresh limit.

Existing template-part diagnostics continue to be exposed through each control's immutable `TemplateDiagnostics` snapshot and `TemplateDiagnosticsChanged` event. They are not yet forwarded through the general sink.

## Sink failure and threading contract

`WclRuntimeDiagnostics.ReportSafely` contains exceptions thrown by the host sink. Diagnostic reporting must not replace the original Runtime operation's behavior or destabilize a UI callback.

The sink is called on the thread where the diagnostic is produced. Avalonia builder bindings use the Avalonia UI dispatcher for worker-originated notifications; direct Runtime bindings using `WclInlineDispatcher` execute on the notifying thread. A sink shared across threads must therefore synchronize its own state.

## Remaining work

- Route template-part diagnostics through the sink without breaking the existing snapshot/event API.
- Decide whether access-policy denials and missing binding segments should be silent, informational, or warnings; avoid leaking protected member details from untrusted documents.
- Add duplicate/noisy diagnostic suppression with a bounded policy.
- Add Preview Host logging, startup/build error boundaries, fatal-state handling and a fallback error surface. These are host features, not Runtime responsibilities.
- Keep arbitrary process-corrupting exceptions outside the promised recovery contract.
