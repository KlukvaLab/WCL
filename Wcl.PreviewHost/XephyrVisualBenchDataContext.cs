using System.Collections.ObjectModel;
using Wcl.Runtime;

namespace Wcl.PreviewHost;

/// <summary>Fixed, side-effect-free sample data used only by the explicit --demo-data PreviewHost mode.</summary>
internal sealed class XephyrVisualBenchDataContext
{
    [WclBindingAccessible]
    public ObservableCollection<XephyrVisualBenchGridRow> GridRows { get; } =
    [
        new("Ada Lovelace", "Ready", "Analytical Engine notes and an intentionally long details column."),
        new("Grace Hopper", "Ready", "Compiler history and naval computing references."),
        new("Katherine Johnson", "Review", "Orbital mechanics calculations and mission support."),
        new("Edsger Dijkstra", "Disabled", "Structured programming and graph algorithms."),
        new("Barbara Liskov", "Ready", "Data abstraction, interfaces and substitutability."),
        new("Margaret Hamilton", "Archived", "Apollo flight software engineering and verification.")
    ];
}

internal sealed record XephyrVisualBenchGridRow(
    [property: WclBindingAccessible] string Name,
    [property: WclBindingAccessible] string Status,
    [property: WclBindingAccessible] string Details);
