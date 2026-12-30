# Linux Kotlin/Native ABI proof of concept

This small executable proof checks the proposed C ABI boundary only. It does
not load Avalonia or create a WCL window.

Requirements:

- Kotlin/Native 2.4.0 (`kotlinc-native` and `cinterop` on `PATH`);
- a C compiler and the Linux dynamic-loader library.

Run:

```sh
./build-and-run.sh
```

The script builds a Kotlin/Native `.so`, resolves `wcl_app_start` from a C
host with `dlopen`/`dlsym`, passes C structs to Kotlin through generated
cinterop declarations, and checks startup, callback-table capacity, ABI-major
rejection and undersized-output rejection. It intentionally does not call
`dlclose`: unloading a Kotlin/Native runtime from a long-lived host has not
been established as safe.

The header in `../wcl-application-abi-v0.h` is the single source of truth.
This POC validates Linux x86-64 only. It does not establish Windows calling
conventions, cross-architecture layout, hostfxr/NativeAOT choices, UI-thread
marshalling, event delivery or runtime shutdown semantics.
