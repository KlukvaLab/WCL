# Third-party notices

This file records third-party projects relevant to WCL. Keep this file with source and binary distributions that include the corresponding third-party software. Each package may bring additional transitive dependencies; their notices must also be retained when redistributing those packages. The package metadata and upstream notice files remain authoritative.

## Avalonia UI

WCL's rendering backend and Preview Host use Avalonia packages, currently version `12.2.2`:

- `Avalonia`
- `Avalonia.Desktop`
- `Avalonia.Headless`
- `Avalonia.Themes.Fluent`

Project: <https://github.com/AvaloniaUI/Avalonia>
License: MIT
Copyright (c) AvaloniaUI OÜ. All rights reserved.

The Avalonia framework is licensed under the MIT License. The copyright and permission notice below is reproduced so it can accompany distributions containing Avalonia.

```text
The MIT License (MIT)

Copyright (c) AvaloniaUI OÜ All Rights Reserved

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

Upstream license: <https://github.com/AvaloniaUI/Avalonia/blob/main/licence.md>
Upstream notices for code incorporated into Avalonia: <https://github.com/AvaloniaUI/Avalonia/blob/main/NOTICE.md>

## Microsoft WinUI / Windows UI Library

Compatibility reference: <https://github.com/microsoft/microsoft-ui-xaml>
License: MIT
Copyright (c) Microsoft Corporation. All rights reserved.

WCL does **not** link `Microsoft.UI.Xaml` or bundle the WinUI runtime. It adapts selected, platform-independent layout and template behavior from upstream WinUI source while keeping WCL's own framework-neutral runtime and Avalonia rendering backend. The upstream implementation files are not copied into the repository; the relevant behavior is independently expressed against WCL/Avalonia primitives.

Adapted source references (upstream commit `5864dd487cbbdad78e664bd109df0617b40651a0`):

- `WclStackPanel.ArrangeOverride` cross-axis child sizing, based on `CStackPanel::ArrangeOverride` in `dxaml/xcp/core/core/elements/StackPanel.cpp`, lines 83–132: <https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/StackPanel.cpp#L83-L132.
- `WclCheckBox` template geometry (20 px indicator, 120 px minimum width, 32 px minimum height and two-column layout), based on `CheckBox_themeresources.xaml`: [layout constants and setters, lines 270–293](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/CheckBox_themeresources.xaml#L270-L293); [indicator and content columns, lines 604–612](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/CheckBox_themeresources.xaml#L604-L612). WCL retains the 8 px left content gap but centers the caption vertically rather than preserving WinUI's 5 px top inset.
- `WclButton` content geometry and accent state model, based on `Button_themeresources.xaml`: [11/5/11/6 padding and DefaultButtonStyle, lines 152–232](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/Button_themeresources.xaml#L152-L232); [AccentButtonStyle, lines 235–293](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/Button_themeresources.xaml#L235-L293).
- `WclComboBox` popup and item geometry, based on `ComboBox_themeresources.xaml`: [item padding, popup content margin and corner radius resources, lines 321–345](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/ComboBox/ComboBox_themeresources.xaml#L321-L345); [native popup and item template structure, lines 570–625](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/ComboBox/ComboBox_themeresources.xaml#L570-L625). WCL keeps Avalonia's popup, scrolling and selection mechanics while adapting the source geometry to WCL theme metrics.
- `WclTextBox` content inset and focused-border geometry, based on `Common_themeresources.xaml` ([TextControl padding and focused thickness, lines 10–40](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/Common_themeresources.xaml#L10-L40)) and `TextBox_themeresources.xaml` ([default TextBox setters and state groups, lines 182–309](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/TextBox_themeresources.xaml#L182-L309); [BorderElement, ContentElement and placeholder structure, lines 335–340](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/TextBox_themeresources.xaml#L335-L340)). WCL keeps Avalonia's native editing template and only adapts the source geometry/state contract at its theme layer. Placeholder foreground is exposed as a live WCL semantic brush and maps the WinUI primary/secondary/disabled placeholder roles onto the active WCL palette.
- `WclTextBox` clear-button eligibility, based on WinUI `CTextBox::ArrangeOverride` and `CTextBox::CanInvokeDeleteButton` in `dxaml/xcp/core/native/text/Controls/TextBox.cpp`: [5em minimum width and delete action, lines 280–322](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/native/text/Controls/TextBox.cpp#L280-L322); [ButtonStates and focus/non-empty/editable/single-line conditions, lines 834–870](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/native/text/Controls/TextBox.cpp#L834-L870). WCL gates Avalonia's existing `clearButton` style class using the same portable conditions. The rendered inner button and `TextBox.Clear` command are reused from the pinned Avalonia Fluent 12.2.2 theme, `src/Avalonia.Themes.Fluent/Controls/TextBox.xaml`, [clear-button class and command template](https://github.com/AvaloniaUI/Avalonia/blob/12.2.2/src/Avalonia.Themes.Fluent/Controls/TextBox.xaml#L245-L325); no Avalonia source is copied into WCL.
- `WclListViewItem` geometry and CommonStates mapping, based on `ListViewItem_themeresources.xaml`: [theme metrics and state resources, lines 14–58](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/ListViewItem_themeresources.xaml#L14-L58); [DefaultListViewItemStyle geometry and template owner, lines 234–257](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/ListViewItem_themeresources.xaml#L234-L257); [Normal, PointerOver, Pressed, Selected and selected-interaction states, lines 283–375](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/controls/dev/CommonStyles/ListViewItem_themeresources.xaml#L283-L375). WCL maps those states onto its semantic palette and keeps Avalonia's collection, virtualization, focus and selection mechanics.
- `WclGrid` spanned-track minimum distribution, based on `CGrid::EnsureMinSizeInDefinitionRange` and its preferred/max ordering helpers in `Grid.cpp`: [span aggregation and registration, lines 350–420 and 474–505](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L350-L420); [three-stage span distribution, lines 514–710](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L514-L710); [stable preferred/max sorting, lines 1467–1560](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L1467-L1560). The WCL track's `PreferredSize` and monotonic effective-minimum update are based on `CDefinitionBase::GetPreferredSize` / `UpdateEffectiveMinSize` in [`GridDefinitions.h`, lines 87–99](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/inc/GridDefinitions.h#L87-L99). WCL expresses this algorithm as `WclGrid.SpanDistribution.cs`, using its own track model and preserving its Runtime thread/layout rules; the WinUI `CGrid`, dependency objects, and Windows services are not imported.
- `WclGrid` Arrange overflow redistribution, based on `CGrid::SetFinalSize` and `SortDefinitionsForOverflowSizeDistribution` in `Grid.cpp`: [final track sizing and residual-deficit redistribution, lines 1343–1456](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L1343-L1456); [stable ascending shrink-capacity sort, lines 1572–1594](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L1572-L1594). WCL adapts the ordered equal-deficit pass in `WclGrid.OverflowDistribution.cs`, applying it to its own `Track` objects after Star resolution and excluding RowSpacing / ColumnSpacing from the distributable track size. The fixed Pixel lower bound follows `CGrid::ValidateDefinitions` ([effective Pixel minimum, lines 173–220](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L173-L220)): WCL uses the clamped Pixel size as that track's effective minimum. Tracks never shrink below their effective minima; remaining overflow is retained when those minima themselves exceed the final viewport.
- `WclGrid` weighted Star allocation, based on `CGrid::ResolveStar`, `CGrid::DistributeStarSpace` and `SortDefinitionsForStarSizeDistribution` in `Grid.cpp`: [Star weight preparation, epsilon handling, max/weight ordering input and space distribution, lines 820–946](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L820-L946); [stable Star sort, lines 1597–1629](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/core/elements/Grid.cpp#L1597-L1629). The overflow-safe weight limit comes from [`Grid.h`, line 6](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/core/inc/Grid.h#L6), and the tiny-weight threshold from [`xcpmath.h`, line 83](https://github.com/microsoft/microsoft-ui-xaml/blob/5864dd487cbbdad78e664bd109df0617b40651a0/dxaml/xcp/pal/inc/xcpmath.h#L83). WCL implements the algorithm in `WclGrid.StarDistribution.cs`; it keeps WCL's double-based geometry and does not add WinUI's device-pixel layout rounding.

The WCL `ListView.View` / `GridView.Columns` subset is a **tabular ListView presentation** with sticky column headers and shared column widths. Its header retains WCL's established table-specific inset (`12,8`) to preserve alignment with the existing cells; the `40` epx header baseline is shared with the WinUI row baseline. It is not WinUI's tile-layout `GridView` / `GridViewItem`; the latter has a distinct template in `GridViewItem_themeresources.xaml` and is intentionally not claimed as ported by this change.

Preserve this attribution and the MIT license notice when distributing WCL.

Upstream license: <https://github.com/microsoft/microsoft-ui-xaml/blob/main/LICENSE>
Upstream third-party notices: <https://github.com/microsoft/microsoft-ui-xaml/blob/main/NOTICE.md>

The upstream WinUI repository's MIT license notice is reproduced here and applies to the adapted WinUI-derived behavior identified above.

```text
MIT License

Copyright (c) Microsoft Corporation. All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE
```

## Scope and maintenance

This is not yet a complete inventory of every dependency used by the whole `winui-kt` repository. WCL's direct NuGet package versions are declared in `Directory.Packages.props`. Before publishing a self-contained application or installer, generate and review a complete third-party license inventory for all direct and transitive runtime dependencies, and include each required notice in the published package.
