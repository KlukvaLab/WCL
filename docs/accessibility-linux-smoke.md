# Linux accessibility smoke test

**Date:** 2027-01-02
**Host:** Linux desktop, Cinnamon on X11 (X.Org)
**Preview:** `Wcl.PreviewHost/Samples/FocusAccessibility.xaml`
**Accessibility stack:** AT-SPI2 registry 2.60.4; Orca 50.3 installed (not started for this smoke).

## Observed AT-SPI tree

The running PreviewHost registered an `Avalonia Application` in the AT-SPI desktop tree. Its window was exposed as a `frame` named **WCL focus and accessibility**. The following WCL controls were exposed with native AT-SPI roles and accessible metadata:

| XAML control | AT-SPI role | Accessible name | Additional metadata / action |
|---|---|---|---|
| Save Button | `button` | Save document | HelpText: “Saves the document currently being edited”; action `click` |
| Disabled Button | `button` | Unavailable action | HelpText explains it is unavailable; `enabled=false`, `sensitive=false`; `click` action is rejected as “Element not enabled” |
| CheckBox | `check box` | Remember this choice | action `toggle`; Checked state changed false → true → false via `Action.do_action` |
| TextBox | `entry` | Document title input | HelpText: “Enter a title for the document”; EditableText interface available |
| ComboBox | `combo box` | Document type | action `expand or collapse`; Expanded state changed false → true → false |

The AT-SPI attributes included `toolkit=Avalonia` and `explicit-name=true` for controls with WCL-provided automation names. `AutomationProperties.AutomationId` is forwarded to Avalonia by WCL, but a corresponding AT-SPI attribute was not observed in this smoke; do not assume automation IDs are exposed to screen readers until that mapping is verified separately.

## Keyboard focus

Real X11-generated `Tab` input was sent to the active PreviewHost window while the AT-SPI tree was polled for `StateType.FOCUSED`. The observed forward order was:

1. Remember this choice (CheckBox, `TabIndex=0`)
2. Document title input (TextBox, `TabIndex=1`)
3. Save document (Button, `TabIndex=2`)
4. Document type (ComboBox, `TabIndex=3`)
5. Repeat from the first control

`Shift+Tab` was also observed to move backwards through the same controls. The disabled Button was never focused. A disabled CheckBox inside a disabled StackPanel was also skipped in the live test sequence.

The CheckBox and ComboBox accessible actions were invoked through AT-SPI itself, not just through application code. Both changed their exposed states and could be restored to the original state.

## Automated regression coverage

`Wcl.Tests/WclInputAccessibilityTests.cs` includes a shown-window regression for a locally disabled Button and a CheckBox disabled by an ancestor. It verifies:

- WCL `IsEffectivelyEnabled` propagates through the Runtime tree;
- native Avalonia effective-enabled state is false for the disabled descendant;
- `Tab` / `Shift+Tab` skips both disabled controls;
- focus and Runtime focus snapshots move to the enabled Button and TextBox only;
- accessible names remain available on disabled controls.

## Not yet accepted

- Orca speech output and announcement quality were **not** tested. Orca 50.3 is installed but was not started.
- Physical screen-reader navigation and speech interruption behavior remain open.
- `AutomationProperties.AutomationId` exposure through AT-SPI needs separate investigation.
- This is a Cinnamon X11 smoke, not a cross-desktop GNOME/KDE/MATE or Wayland acceptance matrix.
- Full roles/states for ListView selection, grouped rows, GridView headers, Flyout submenus and transient popup announcements still need review.
