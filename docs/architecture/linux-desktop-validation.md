# Linux desktop platform and validation contract

- **Status:** product target and validation plan
- **Last reviewed:** 2027-01-01

## Supported platform

WCL targets Linux desktop only. Windows and macOS are outside the product scope; they are not deferred release targets. The input format is a deliberately limited WinUI-shaped XAML dialect, not the WinUI runtime, and WCL does not load Microsoft.UI.Xaml or promise source/API/binary compatibility with WinUI.

`Wcl.Render` is the WCL rendering integration module. It currently uses Avalonia as a third-party Linux desktop windowing, control and rendering toolkit. `Wcl.Controls` and `Wcl.Theme` also contain Avalonia-facing implementation, so the dependency is not currently isolated to the renderer project. Avalonia's code and packages remain third-party dependencies with their own license and attribution notices.

## Automated Linux CI

The GitHub Actions workflow runs on `ubuntu-24.04` with the .NET 10 SDK and must:

1. Restore `Wcl.sln`.
2. Build the complete solution in Release configuration.
3. Run `Wcl.Tests` for parser, Runtime, renderer integration and Preview Host behavior.
4. Run `Wcl.SkiaTests` for pixel/rendering regressions.

Headless and Skia tests are required on every change. They do not prove that native desktop windowing, platform input or accessibility work in a graphical session.

## Graphical-session acceptance

Before calling a Linux desktop release candidate ready, launch the Preview Host in a real logged-in Linux graphical session and record the distribution, desktop environment, display protocol/session and scaling configuration. Check:

- window creation, activation, resize, minimize/maximize and deterministic close;
- pointer input, Tab/Shift+Tab, directional navigation and keyboard accelerators;
- text input, keyboard layouts, IME composition, clipboard copy/paste;
- fonts, font fallback, DPI/scaling, clipping, scrolling and multi-monitor movement;
- accessibility tree exposure and interaction with the assistive technologies available in the tested environment;
- startup/runtime error presentation and log location/permissions.

X11 and Wayland are separate test environments; passing headless tests or one graphical session must not be reported as proof of the other. The supported session list should be based on actual manual or automated results rather than inferred from the Avalonia package reference.

## Distribution

Before distributing a standalone application, validate the .NET runtime deployment mode and the native shared-library dependencies on a clean Linux installation. Include third-party notices for Avalonia and all transitive dependencies as required by their licenses. Do not assume that a successful developer-machine launch proves the package is self-contained.
