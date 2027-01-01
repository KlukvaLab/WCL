namespace Wcl.Runtime;

/// <summary>Framework-independent Grid with WinUI-oriented cell grouping and track sizing.</summary>
public sealed class WclGrid : WclPanel
{
    private List<Track> _measuredRows = new();
    private List<Track> _measuredColumns = new();
    private double _rowSpacing;
    private double _columnSpacing;
    private bool _isLayoutPass;
    private bool _isApplyingRowDefinitions;
    private bool _isApplyingColumnDefinitions;
    private readonly WclGridDefinitionCollection<WclRowDefinition> _rowDefinitions;
    private readonly WclGridDefinitionCollection<WclColumnDefinition> _columnDefinitions;

    /// <summary>Dependency property used by typed visual-state setters to replace row tracks.</summary>
    public static readonly DependencyProperty<WclGridTrackLayout?> RowDefinitionsProperty =
        DependencyProperty<WclGridTrackLayout?>.Register<WclGrid>(
            "RowDefinitions",
            new PropertyMetadata<WclGridTrackLayout?>(null, propertyChanged: OnRowDefinitionsChanged));

    /// <summary>Dependency property used by typed visual-state setters to replace column tracks.</summary>
    public static readonly DependencyProperty<WclGridTrackLayout?> ColumnDefinitionsProperty =
        DependencyProperty<WclGridTrackLayout?>.Register<WclGrid>(
            "ColumnDefinitions",
            new PropertyMetadata<WclGridTrackLayout?>(null, propertyChanged: OnColumnDefinitionsChanged));

    private static void OnRowDefinitionsChanged(DependencyObject target, WclGridTrackLayout? _, WclGridTrackLayout? layout) =>
        ((WclGrid)target).ApplyRowDefinitions(layout);

    private static void OnColumnDefinitionsChanged(DependencyObject target, WclGridTrackLayout? _, WclGridTrackLayout? layout) =>
        ((WclGrid)target).ApplyColumnDefinitions(layout);

    /// <summary>Creates an empty Grid with implicit single-cell behavior.</summary>
    public WclGrid()
    {
        _rowDefinitions = new WclGridDefinitionCollection<WclRowDefinition>(OnRowDefinitionsCollectionChanged, EnsureDefinitionsMutable, VerifyAccess);
        _columnDefinitions = new WclGridDefinitionCollection<WclColumnDefinition>(OnColumnDefinitionsCollectionChanged, EnsureDefinitionsMutable, VerifyAccess);
    }

    /// <summary>Gets the ordered row definitions. An empty axis has one implicit Star track.</summary>
    public WclGridDefinitionCollection<WclRowDefinition> RowDefinitions
    {
        get { VerifyAccess(); return _rowDefinitions; }
    }
    /// <summary>Gets the ordered column definitions. An empty axis has one implicit Star track.</summary>
    public WclGridDefinitionCollection<WclColumnDefinition> ColumnDefinitions
    {
        get { VerifyAccess(); return _columnDefinitions; }
    }

    private void ApplyRowDefinitions(WclGridTrackLayout? layout)
    {
        VerifyAccess();
        if (RowDefinitionsMatch(layout)) return;
        var replacement = layout?.Select(track => track.CreateRowDefinition()).ToArray()
            ?? Array.Empty<WclRowDefinition>();
        _isApplyingRowDefinitions = true;
        try { _rowDefinitions.ReplaceAll(replacement); }
        finally { _isApplyingRowDefinitions = false; }
    }

    private void ApplyColumnDefinitions(WclGridTrackLayout? layout)
    {
        VerifyAccess();
        if (ColumnDefinitionsMatch(layout)) return;
        var replacement = layout?.Select(track => track.CreateColumnDefinition()).ToArray()
            ?? Array.Empty<WclColumnDefinition>();
        _isApplyingColumnDefinitions = true;
        try { _columnDefinitions.ReplaceAll(replacement); }
        finally { _isApplyingColumnDefinitions = false; }
    }

    private void OnRowDefinitionsCollectionChanged()
    {
        InvalidateMeasure();
        if (!_isApplyingRowDefinitions)
            UpdateLocalValueFromMutableCollection(RowDefinitionsProperty, WclGridTrackLayout.FromRows(_rowDefinitions));
    }

    private void OnColumnDefinitionsCollectionChanged()
    {
        InvalidateMeasure();
        if (!_isApplyingColumnDefinitions)
            UpdateLocalValueFromMutableCollection(ColumnDefinitionsProperty, WclGridTrackLayout.FromColumns(_columnDefinitions));
    }

    private bool RowDefinitionsMatch(WclGridTrackLayout? layout) =>
        layout is null
            ? _rowDefinitions.Count == 0
            : layout.SequenceEqual(_rowDefinitions.Select(WclGridTrackDefinition.From));

    private bool ColumnDefinitionsMatch(WclGridTrackLayout? layout) =>
        layout is null
            ? _columnDefinitions.Count == 0
            : layout.SequenceEqual(_columnDefinitions.Select(WclGridTrackDefinition.From));

    /// <summary>Gets or sets the gap between adjacent rows.</summary>
    public double RowSpacing
    {
        get { VerifyAccess(); return _rowSpacing; }
        set => SetSpacing(ref _rowSpacing, value);
    }

    /// <summary>Gets or sets the gap between adjacent columns.</summary>
    public double ColumnSpacing
    {
        get { VerifyAccess(); return _columnSpacing; }
        set => SetSpacing(ref _columnSpacing, value);
    }

    /// <inheritdoc />
    protected override WclSize MeasureOverride(WclSize availableSize)
    {
        if (_isLayoutPass) throw new InvalidOperationException("Grid layout cannot be re-entered.");
        _isLayoutPass = true;
        try { return MeasureCore(availableSize); }
        finally { _isLayoutPass = false; }
    }

    private WclSize MeasureCore(WclSize availableSize)
    {
        var traceEnabled = WclLayoutDiagnostics.IsTraceEnabledFor(this);
        if (traceEnabled)
            TraceGrid($"MeasureCore start. Available={WclLayoutDiagnostics.FormatSize(availableSize)}; " +
                $"Rows={RowDefinitions.Count}; Columns={ColumnDefinitions.Count}; Children={Children.Count}; " +
                $"RowSpacing={WclLayoutDiagnostics.FormatNumber(RowSpacing)}; ColumnSpacing={WclLayoutDiagnostics.FormatNumber(ColumnSpacing)}.");
        var implicitOverlay = RowDefinitions.Count == 0 && ColumnDefinitions.Count == 0;
        var rows = CreateTracks(RowDefinitions.Cast<WclGridDefinition>(), availableSize.Height);
        var columns = CreateTracks(ColumnDefinitions.Cast<WclGridDefinition>(), availableSize.Width);
        if (implicitOverlay)
        {
            var desiredWidth = 0d;
            var desiredHeight = 0d;
            foreach (var child in Children.OfType<FrameworkElement>())
            {
                child.Measure(availableSize);
                if (child.Visibility == WclVisibility.Collapsed) continue;
                desiredWidth = Math.Max(desiredWidth, child.DesiredSize.Width);
                desiredHeight = Math.Max(desiredHeight, child.DesiredSize.Height);
            }
            _measuredRows = rows;
            _measuredColumns = columns;
            var desired = new WclSize(desiredWidth, desiredHeight);
            if (traceEnabled)
                TraceGrid($"Implicit overlay result. Desired={WclLayoutDiagnostics.FormatSize(desired)}; " + DescribeTracks("rows", rows) + "; " + DescribeTracks("columns", columns));
            return desired;
        }

        var cells = Children.OfType<FrameworkElement>()
            .Select(child => CreateCell(child, rows, columns, "Measure"))
            .ToArray();
        var group1 = cells.Where(x => x.Group == CellGroup.One).ToArray();
        var group2 = cells.Where(x => x.Group == CellGroup.Two).ToArray();
        var group3 = cells.Where(x => x.Group == CellGroup.Three).ToArray();
        var group4 = cells.Where(x => x.Group == CellGroup.Four).ToArray();

        MeasureGroup(group1, rows, columns);
        if (traceEnabled)
            TraceGrid("After Group 1. " + DescribeTracks("rows", rows) + "; " + DescribeTracks("columns", columns));
        var hasAutoRowStarColumnDependency = group2.Length > 0 && group3.Length > 0;
        if (hasAutoRowStarColumnDependency)
        {
            // WinUI's bounded cycle break: first measure Group 2 with an infinite row constraint.
            MeasureGroup(group2, rows, columns, forceRowToInfinity: true, ignoreRowContribution: true);
            ResolveStars(columns, availableSize.Width - ColumnSpacing * Math.Max(0, columns.Count - 1));
            if (traceEnabled)
                TraceGrid("After Group 2 infinite-row prepass + column stars. " + DescribeTracks("columns", columns));
            MeasureGroup(group3, rows, columns);
            ResolveStars(rows, availableSize.Height - RowSpacing * Math.Max(0, rows.Count - 1));
            if (traceEnabled)
                TraceGrid("After Group 3 + row stars. " + DescribeTracks("rows", rows));
            // The second Group 2 pass contributes row requirements, but not additional column width.
            MeasureGroup(group2, rows, columns, ignoreColumnContribution: true);
        }
        else
        {
            // Group 2 contains Auto-row / Star-column children. Resolve the Star
            // columns first so width-sensitive content (for example wrapped text)
            // is measured against the actual viewport width and can contribute its
            // correct height to the Auto row. Group 3 then sees the resolved rows.
            ResolveStars(columns, availableSize.Width - ColumnSpacing * Math.Max(0, columns.Count - 1));
            if (traceEnabled)
                TraceGrid("After initial column-star resolution. " + DescribeTracks("columns", columns));
            MeasureGroup(group2, rows, columns);
            ResolveStars(rows, availableSize.Height - RowSpacing * Math.Max(0, rows.Count - 1));
            if (traceEnabled)
                TraceGrid("After Group 2 + row-star resolution. " + DescribeTracks("rows", rows));
            MeasureGroup(group3, rows, columns);
        }

        ResolveStars(columns, availableSize.Width - ColumnSpacing * Math.Max(0, columns.Count - 1));
        ResolveStars(rows, availableSize.Height - RowSpacing * Math.Max(0, rows.Count - 1));
        MeasureGroup(group4, rows, columns);
        ResolveStars(columns, availableSize.Width - ColumnSpacing * Math.Max(0, columns.Count - 1));
        ResolveStars(rows, availableSize.Height - RowSpacing * Math.Max(0, rows.Count - 1));

        _measuredRows = rows;
        _measuredColumns = columns;
        var result = new WclSize(TotalSize(columns, ColumnSpacing), TotalSize(rows, RowSpacing));
        if (traceEnabled)
            TraceGrid($"MeasureCore result={WclLayoutDiagnostics.FormatSize(result)}; " + DescribeTracks("rows", rows) + "; " + DescribeTracks("columns", columns));
        return result;
    }

    /// <inheritdoc />
    protected override void ArrangeOverride(WclSize finalSize)
    {
        if (_isLayoutPass) throw new InvalidOperationException("Grid layout cannot be re-entered.");
        _isLayoutPass = true;
        try { ArrangeCore(finalSize); }
        finally { _isLayoutPass = false; }
    }

    private void ArrangeCore(WclSize finalSize)
    {
        var traceEnabled = WclLayoutDiagnostics.IsTraceEnabledFor(this);
        if (traceEnabled)
            TraceGrid($"ArrangeCore start. FinalSize={WclLayoutDiagnostics.FormatSize(finalSize)}; " +
                $"MeasuredRows={_measuredRows.Count}; MeasuredColumns={_measuredColumns.Count}.");
        var rows = CreateTracks(RowDefinitions.Cast<WclGridDefinition>(), finalSize.Height);
        var columns = CreateTracks(ColumnDefinitions.Cast<WclGridDefinition>(), finalSize.Width);
        if (RowDefinitions.Count == 0 && ColumnDefinitions.Count == 0)
        {
            foreach (var child in Children.OfType<FrameworkElement>()) child.Arrange(ContentRect);
            return;
        }

        RestoreMeasuredTrackState(columns, _measuredColumns);
        RestoreMeasuredTrackState(rows, _measuredRows);
        ResolveStars(columns, finalSize.Width - ColumnSpacing * Math.Max(0, columns.Count - 1));
        ResolveStars(rows, finalSize.Height - RowSpacing * Math.Max(0, rows.Count - 1));
        SetActualSizes(rows, columns);
        if (traceEnabled)
            TraceGrid("Arrange track resolution. " + DescribeTracks("rows", rows) + "; " + DescribeTracks("columns", columns));

        var columnOffsets = BuildOffsets(columns, ColumnSpacing);
        var rowOffsets = BuildOffsets(rows, RowSpacing);
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            if (child.Visibility == WclVisibility.Collapsed)
            {
                child.Arrange(new WclRect(ContentRect.X, ContentRect.Y, 0, 0));
                continue;
            }

            var cell = CreateCell(child, rows, columns, "Arrange");
            var width = RangeSize(columns, cell.Column, cell.ColumnSpan) + ColumnSpacing * (cell.ColumnSpan - 1);
            var height = RangeSize(rows, cell.Row, cell.RowSpan) + RowSpacing * (cell.RowSpan - 1);
            var childSlot = new WclRect(
                ContentRect.X + columnOffsets[cell.Column],
                ContentRect.Y + rowOffsets[cell.Row], width, height);
            try
            {
                child.Arrange(childSlot);
            }
            catch (Exception exception)
            {
                WclLayoutDiagnostics.Report(this, WclRuntimeDiagnosticCodes.LayoutArrangeFailed,
                    WclDiagnosticSeverity.Error, "Grid.ArrangeChild",
                    $"Grid failed arranging child {WclLayoutDiagnostics.GetElementPath(child)} at row={cell.Row}, column={cell.Column}, " +
                    $"rowSpan={cell.RowSpan}, columnSpan={cell.ColumnSpan}; slot={WclLayoutDiagnostics.FormatRect(childSlot)}.", exception);
                throw;
            }
            if (traceEnabled)
                TraceGrid($"Arranged child {WclLayoutDiagnostics.GetElementPath(child)}; row={cell.Row}; column={cell.Column}; " +
                    $"rowSpan={cell.RowSpan}; columnSpan={cell.ColumnSpan}; slot={WclLayoutDiagnostics.FormatRect(childSlot)}; " +
                    $"arranged={WclLayoutDiagnostics.FormatRect(child.ArrangedRect)}.");
        }
    }

    private void MeasureGroup(Cell[] cells, List<Track> rows, List<Track> columns,
        bool forceRowToInfinity = false, bool ignoreRowContribution = false, bool ignoreColumnContribution = false)
    {
        var traceEnabled = WclLayoutDiagnostics.IsTraceEnabledFor(this);
        if (traceEnabled)
        {
            var groupName = cells.Length == 0 ? "(empty)" : cells[0].Group.ToString();
            TraceGrid($"MeasureGroup {groupName} start; cells={cells.Length}; forceRowToInfinity={forceRowToInfinity}; " +
                $"ignoreRowContribution={ignoreRowContribution}; ignoreColumnContribution={ignoreColumnContribution}.");
        }

        foreach (var cell in cells)
        {
            if (cell.Child.Visibility == WclVisibility.Collapsed) continue;
            var width = GetAxisConstraint(columns, cell.Column, cell.ColumnSpan, ColumnSpacing);
            var height = forceRowToInfinity
                ? double.PositiveInfinity
                : GetAxisConstraint(rows, cell.Row, cell.RowSpan, RowSpacing);
            var constraint = new WclSize(width, height);
            var childPath = WclLayoutDiagnostics.GetElementPath(cell.Child);
            try
            {
                cell.Child.Measure(constraint);
            }
            catch (Exception exception)
            {
                WclLayoutDiagnostics.Report(this, WclRuntimeDiagnosticCodes.GridChildMeasureFailed,
                    WclDiagnosticSeverity.Error, "Grid.MeasureGroup",
                    $"Grid cell measurement failed. Group={cell.Group}; Child={childPath}; row={cell.Row}; column={cell.Column}; " +
                    $"rowSpan={cell.RowSpan}; columnSpan={cell.ColumnSpan}; constraint={WclLayoutDiagnostics.FormatSize(constraint)}; " +
                    $"ignoreRowContribution={ignoreRowContribution}; ignoreColumnContribution={ignoreColumnContribution}.",
                    exception, $"{WclLayoutDiagnostics.GetElementPath(this)} -> {childPath}");
                throw;
            }

            if (traceEnabled)
            {
                WclLayoutDiagnostics.Report(this, WclRuntimeDiagnosticCodes.GridMeasureGroupTrace,
                    WclDiagnosticSeverity.Info, "Grid.MeasureGroup",
                    $"Group={cell.Group}; child={childPath}; row={cell.Row}; column={cell.Column}; " +
                    $"rowSpan={cell.RowSpan}; columnSpan={cell.ColumnSpan}; constraint={WclLayoutDiagnostics.FormatSize(constraint)}; " +
                    $"desired={WclLayoutDiagnostics.FormatSize(cell.Child.DesiredSize)}; " +
                    $"ignoreRowContribution={ignoreRowContribution}; ignoreColumnContribution={ignoreColumnContribution}.",
                    subjectOverride: $"{WclLayoutDiagnostics.GetElementPath(this)} -> {childPath}");
            }

            if (cell.ColumnSpan == 1 && !ignoreColumnContribution)
                AccumulateSingleTrack(columns[cell.Column], cell.Child.DesiredSize.Width);
            if (cell.RowSpan == 1 && !ignoreRowContribution)
                AccumulateSingleTrack(rows[cell.Row], cell.Child.DesiredSize.Height);
        }

        if (!ignoreColumnContribution || !ignoreRowContribution)
            ApplySpanRequirements(cells, rows, columns, RowSpacing, ColumnSpacing,
                ignoreRowContribution, ignoreColumnContribution);
        if (traceEnabled)
            TraceGrid($"MeasureGroup completed. " + DescribeTracks("rows", rows) + "; " + DescribeTracks("columns", columns));
    }

    private static void ApplySpanRequirements(Cell[] cells, List<Track> rows, List<Track> columns,
        double rowSpacing, double columnSpacing, bool ignoreRows = false, bool ignoreColumns = false)
    {
        if (!ignoreColumns)
        {
            var spans = cells.Where(x => x.ColumnSpan > 1 && x.Child.Visibility != WclVisibility.Collapsed)
                .GroupBy(x => (x.Column, x.ColumnSpan))
                .Select(g => (g.Key.Column, g.Key.ColumnSpan, Desired: g.Max(x => x.Child.DesiredSize.Width)))
                .OrderBy(x => x.ColumnSpan).ThenBy(x => x.Column);
            foreach (var span in spans)
                DistributeSpan(columns, span.Column, span.ColumnSpan,
                    Math.Max(0, span.Desired - columnSpacing * (span.ColumnSpan - 1)));
        }
        if (!ignoreRows)
        {
            var spans = cells.Where(x => x.RowSpan > 1 && x.Child.Visibility != WclVisibility.Collapsed)
                .GroupBy(x => (x.Row, x.RowSpan))
                .Select(g => (g.Key.Row, g.Key.RowSpan, Desired: g.Max(x => x.Child.DesiredSize.Height)))
                .OrderBy(x => x.RowSpan).ThenBy(x => x.Row);
            foreach (var span in spans)
                DistributeSpan(rows, span.Row, span.RowSpan,
                    Math.Max(0, span.Desired - rowSpacing * (span.RowSpan - 1)));
        }
    }

    private static void DistributeSpan(List<Track> tracks, int start, int span, double desired)
    {
        var range = tracks.Skip(start).Take(span).ToArray();
        var deficit = desired - range.Sum(x => x.Size);
        if (deficit <= 0) return;

        // WinUI prefers non-Auto definitions for span deficits. The current WCL subset
        // models this with available Max capacity; exact preferred-size ordering is deferred.
        var nonAuto = range.Where(x => x.EffectiveType != WclGridUnitType.Auto).ToArray();
        deficit = GrowTracks(nonAuto, deficit);
        if (deficit <= 0) return;

        var autos = range.Where(x => x.EffectiveType == WclGridUnitType.Auto).ToArray();
        GrowTracks(autos, deficit);
    }

    private static double GrowTracks(Track[] candidates, double deficit)
    {
        var active = candidates.Where(x => x.Maximum > x.Size).ToList();
        while (deficit > 1e-9 && active.Count > 0)
        {
            var share = deficit / active.Count;
            var consumed = 0d;
            foreach (var track in active.ToArray())
            {
                var increase = Math.Min(share, track.Maximum - track.Size);
                if (double.IsPositiveInfinity(increase)) increase = share;
                track.Size += increase;
                if (track.EffectiveType == WclGridUnitType.Star ||
                    (track.EffectiveType == WclGridUnitType.Auto && track.Length.UnitType == WclGridUnitType.Star))
                    track.Minimum = Math.Max(track.Minimum, track.Size);
                consumed += increase;
                if (track.Size >= track.Maximum - 1e-9) active.Remove(track);
            }
            if (consumed <= 1e-9) break;
            deficit -= consumed;
        }
        return Math.Max(0, deficit);
    }

    private static void AccumulateSingleTrack(Track track, double desired)
    {
        if (track.EffectiveType == WclGridUnitType.Auto)
        {
            track.Size = Math.Clamp(Math.Max(track.Size, desired), track.Minimum, track.Maximum);
            if (track.Length.UnitType == WclGridUnitType.Star)
                track.Minimum = Math.Max(track.Minimum, track.Size);
        }
    }

    private static Cell CreateCell(FrameworkElement child, List<Track> rows, List<Track> columns, string phase)
    {
        var requestedRow = child.GetValue(WclGridProperties.RowProperty);
        var requestedColumn = child.GetValue(WclGridProperties.ColumnProperty);
        var row = Math.Min(requestedRow, rows.Count - 1);
        var column = Math.Min(requestedColumn, columns.Count - 1);
        if (row != requestedRow || column != requestedColumn)
        {
            WclLayoutDiagnostics.Report(child, WclRuntimeDiagnosticCodes.GridCellIndexClamped,
                WclDiagnosticSeverity.Warning, $"Grid.{phase}.CreateCell",
                $"Grid child cell index was clamped during {phase}. Requested row={requestedRow}, column={requestedColumn}; " +
                $"effective row={row}, column={column}; row tracks={rows.Count}, column tracks={columns.Count}.");
        }
        var requestedRowSpan = child.GetValue(WclGridProperties.RowSpanProperty);
        var requestedColumnSpan = child.GetValue(WclGridProperties.ColumnSpanProperty);
        var rowSpan = Math.Min(requestedRowSpan, rows.Count - row);
        var columnSpan = Math.Min(requestedColumnSpan, columns.Count - column);
        if (rowSpan != requestedRowSpan || columnSpan != requestedColumnSpan)
        {
            WclLayoutDiagnostics.Report(child, WclRuntimeDiagnosticCodes.GridCellSpanClamped,
                WclDiagnosticSeverity.Warning, $"Grid.{phase}.CreateCell",
                $"Grid child cell span was clamped during {phase}. Requested rowSpan={requestedRowSpan}, columnSpan={requestedColumnSpan}; " +
                $"effective rowSpan={rowSpan}, columnSpan={columnSpan}; row tracks remaining={rows.Count - row}, " +
                $"column tracks remaining={columns.Count - column}.");
        }
        var rowHasStar = Contains(rows, row, rowSpan, WclGridUnitType.Star);
        var columnHasStar = Contains(columns, column, columnSpan, WclGridUnitType.Star);
        var rowHasAuto = Contains(rows, row, rowSpan, WclGridUnitType.Auto);
        var columnHasAuto = Contains(columns, column, columnSpan, WclGridUnitType.Auto);
        var group = !rowHasStar && !columnHasStar ? CellGroup.One
            : rowHasStar && columnHasAuto && !columnHasStar ? CellGroup.Two
            : rowHasAuto && !rowHasStar && columnHasStar ? CellGroup.Three
            : CellGroup.Four;
        return new Cell(child, row, column, rowSpan, columnSpan, group);
    }

    private static bool Contains(List<Track> tracks, int start, int span, WclGridUnitType type) =>
        tracks.Skip(start).Take(span).Any(x => x.EffectiveType == type);

    private static double GetAxisConstraint(List<Track> tracks, int start, int span, double spacing)
    {
        var range = tracks.Skip(start).Take(span).ToArray();
        if (range.Any(x => x.EffectiveType == WclGridUnitType.Auto) &&
            range.All(x => x.EffectiveType != WclGridUnitType.Star))
            return double.PositiveInfinity;
        return range.Sum(x => x.Size) + spacing * Math.Max(0, span - 1);
    }

    private static List<Track> CreateTracks(IEnumerable<WclGridDefinition> definitions, double available)
    {
        var items = definitions.ToArray();
        if (items.Length == 0)
            return [new Track(WclGridLength.Star(),
                double.IsPositiveInfinity(available) ? WclGridUnitType.Auto : WclGridUnitType.Star,
                0, 0, double.PositiveInfinity)];

        return items.Select(definition =>
        {
            var length = definition.Length;
            var effectiveType = double.IsPositiveInfinity(available) && length.UnitType == WclGridUnitType.Star
                ? WclGridUnitType.Auto : length.UnitType;
            var effectiveMaximum = Math.Max(definition.Maximum, definition.Minimum);
            var initialSize = length.UnitType == WclGridUnitType.Pixel
                ? Math.Clamp(length.Value, definition.Minimum, effectiveMaximum)
                : definition.Minimum;
            return new Track(length, effectiveType, initialSize, definition.Minimum, effectiveMaximum);
        }).ToList();
    }

    private static void ResolveStars(List<Track> tracks, double available)
    {
        if (double.IsPositiveInfinity(available)) return;
        var stars = tracks.Where(x => x.EffectiveType == WclGridUnitType.Star).ToArray();
        if (stars.Length == 0) return;
        var fixedSize = tracks.Where(x => x.EffectiveType != WclGridUnitType.Star).Sum(x => x.Size);
        var remaining = Math.Max(0, available - fixedSize);
        var active = stars.ToList();
        var assigned = new Dictionary<Track, double>();

        while (active.Count > 0)
        {
            var weight = active.Sum(x => x.Length.Value);
            if (weight <= 0)
            {
                foreach (var track in active) assigned[track] = track.Minimum;
                break;
            }

            var changed = false;
            foreach (var track in active.ToArray())
            {
                var proposed = remaining * track.Length.Value / weight;
                if (proposed < track.Minimum)
                {
                    assigned[track] = track.Minimum;
                    remaining = Math.Max(0, remaining - track.Minimum);
                    active.Remove(track);
                    changed = true;
                }
                else if (proposed > track.Maximum)
                {
                    assigned[track] = track.Maximum;
                    remaining = Math.Max(0, remaining - track.Maximum);
                    active.Remove(track);
                    changed = true;
                }
            }
            if (changed) continue;
            foreach (var track in active)
                assigned[track] = Math.Clamp(remaining * track.Length.Value / weight, track.Minimum, track.Maximum);
            break;
        }

        foreach (var track in stars)
            track.Size = assigned.GetValueOrDefault(track, track.Minimum);
    }

    private static void RestoreMeasuredTrackState(List<Track> arranged, List<Track> measured)
    {
        for (var i = 0; i < Math.Min(arranged.Count, measured.Count); i++)
        {
            if (arranged[i].EffectiveType == WclGridUnitType.Auto ||
                arranged[i].EffectiveType == WclGridUnitType.Pixel)
                arranged[i].Size = measured[i].Size;
            if (arranged[i].EffectiveType == WclGridUnitType.Star)
                arranged[i].Minimum = measured[i].Minimum;
        }
    }

    private void SetActualSizes(List<Track> rows, List<Track> columns)
    {
        for (var i = 0; i < ColumnDefinitions.Count; i++) ColumnDefinitions[i].SetActualSize(columns[i].Size);
        for (var i = 0; i < RowDefinitions.Count; i++) RowDefinitions[i].SetActualSize(rows[i].Size);
    }

    private static double TotalSize(List<Track> tracks, double spacing) =>
        tracks.Sum(x => x.Size) + spacing * Math.Max(0, tracks.Count - 1);

    private static double RangeSize(List<Track> tracks, int start, int span) =>
        tracks.Skip(start).Take(span).Sum(x => x.Size);

    private static double[] BuildOffsets(List<Track> tracks, double spacing)
    {
        var offsets = new double[tracks.Count];
        var offset = 0d;
        for (var i = 0; i < tracks.Count; i++)
        {
            offsets[i] = offset;
            offset += tracks[i].Size + spacing;
        }
        return offsets;
    }

    private void TraceGrid(string message)
    {
        WclLayoutDiagnostics.Report(this, WclRuntimeDiagnosticCodes.GridTrackTrace,
            WclDiagnosticSeverity.Info, "Grid", message);
    }

    private static string DescribeTracks(string axis, List<Track> tracks) =>
        $"{axis}=[{string.Join("; ", tracks.Select((track, index) =>
            $"{index}:{track.EffectiveType}({track.Length.UnitType} {WclLayoutDiagnostics.FormatNumber(track.Length.Value)}) " +
            $"size={WclLayoutDiagnostics.FormatNumber(track.Size)} min={WclLayoutDiagnostics.FormatNumber(track.Minimum)} " +
            $"max={WclLayoutDiagnostics.FormatNumber(track.Maximum)}"))}]";

    private void EnsureDefinitionsMutable()
    {
        VerifyAccess();
        if (_isLayoutPass)
            throw new InvalidOperationException("Grid definitions cannot be modified during Measure or Arrange.");
    }

    private void SetSpacing(ref double field, double value)
    {
        VerifyAccess();
        if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
        if (field == value) return;
        field = value;
        InvalidateMeasure();
    }

    private enum CellGroup { One, Two, Three, Four }
    private sealed record Cell(FrameworkElement Child, int Row, int Column, int RowSpan, int ColumnSpan, CellGroup Group);

    private sealed class Track(WclGridLength length, WclGridUnitType effectiveType, double size,
        double minimum, double maximum)
    {
        public WclGridLength Length { get; } = length;
        public WclGridUnitType EffectiveType { get; } = effectiveType;
        public double Size { get; set; } = size;
        public double Minimum { get; set; } = minimum;
        public double Maximum { get; } = maximum;
    }
}
