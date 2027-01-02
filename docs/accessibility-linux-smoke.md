# Linux accessibility smoke test

**Date:** 2027-01-02
**Host:** Linux desktop, Cinnamon on X11 (X.Org)
**Preview:** `Wcl.PreviewHost/Samples/FocusAccessibility.xaml`
**Accessibility stack:** AT-SPI2 registry 2.60.4; Orca 50.3 installed (not started for this smoke).

## Observed AT-SPI tree

The running PreviewHost registered an `Avalonia Application` in the AT-SPI desktop tree. Its window was exposed as a `frame` named **WCL focus and accessibility**. The following WCL controls were exposed with native AT-SPI roles and accessible metadata:

| XAML control | AT-SPI role | Accessible name | AccessibleId | Additional metadata / action |
|---|---|---|---|---|
| Save Button | `button` | Save document | `save-document` | HelpText: “Saves the document currently being edited”; action `click` |
| Disabled Button | `button` | Unavailable action | HelpText explains it is unavailable; `enabled=false`, `sensitive=false`; `click` action is rejected as “Element not enabled” |
| CheckBox | `check box` | Remember this choice | action `toggle`; Checked state changed false → true → false via `Action.do_action` |
| TextBox | `entry` | Document title input | HelpText: “Enter a title for the document”; EditableText interface available |
| ComboBox | `combo box` | Document type | action `expand or collapse`; Expanded state changed false → true → false |

The AT-SPI generic attribute dictionary included `toolkit=Avalonia` and `explicit-name=true` for controls with WCL-provided automation names. `AutomationProperties.AutomationId` is exposed separately through the AT-SPI `AccessibleId` property: PyAT-SPI's `get_accessible_id()` returned `save-document` for the Save Button. This value is not part of `get_attributes()` and is distinct from the AT-SPI object's integer `get_id()`; automation clients must query the AccessibleId field rather than search the generic attribute map.

## Reproducing the AutomationId check

With the `FocusAccessibility.xaml` PreviewHost window open on the same AT-SPI session, the following PyAT-SPI check finds the window and verifies the stable identifier:

```python
import pyatspi


def descendants(node):
    for index in range(node.childCount):
        child = node.getChildAtIndex(index)
        if child is None:
            continue
        yield child
        yield from descendants(child)


desktop = pyatspi.Registry.getDesktop(0)
window = next(
    node for node in descendants(desktop)
    if node.getRoleName() == "frame" and node.name == "WCL focus and accessibility"
)
save_button = next(
    node for node in descendants(window)
    if node.getRoleName() == "button" and node.name == "Save document"
)
assert save_button.get_accessible_id() == "save-document"
```

The check was run against the live Cinnamon X11 AT-SPI2 registry on 2027-01-02. It verifies the native accessibility bridge, not only WCL's Runtime or Avalonia attached-property values.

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
- Physical screen-reader navigation, live focus announcements and speech interruption behavior remain open; the AccessibleId check does not verify how a screen reader announces or uses the ID.
- This is a Cinnamon X11 smoke, not a cross-desktop GNOME/KDE/MATE or Wayland acceptance matrix.
- Full roles/states for ListView selection, grouped rows, GridView headers, Flyout submenus and transient popup announcements still need review.
