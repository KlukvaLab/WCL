namespace Wcl.Runtime;

/// <summary>Unit used by a WCL Grid track.</summary>
public enum WclGridUnitType
{
    /// <summary>Fixed effective-pixel size.</summary>
    Pixel,
    /// <summary>Size determined by content.</summary>
    Auto,
    /// <summary>Weighted share of remaining finite space.</summary>
    Star
}

/// <summary>A validated Grid track length independent of any UI backend.</summary>
public readonly record struct WclGridLength
{
    private WclGridLength(double value, WclGridUnitType unitType)
    {
        Value = value;
        UnitType = unitType;
    }

    /// <summary>Numeric pixel value or Star weight. Auto always reports zero.</summary>
    public double Value { get; }

    /// <summary>Track sizing mode.</summary>
    public WclGridUnitType UnitType { get; }

    /// <summary>Content-sized track.</summary>
    public static WclGridLength Auto => new(0, WclGridUnitType.Auto);

    /// <summary>Creates a fixed pixel track.</summary>
    public static WclGridLength Pixel(double value) => Create(value, WclGridUnitType.Pixel);

    /// <summary>Creates a weighted Star track; zero weight is retained for later WinUI-oracle validation.</summary>
    public static WclGridLength Star(double weight = 1) => Create(weight, WclGridUnitType.Star);

    private static WclGridLength Create(double value, WclGridUnitType unitType)
    {
        if (!double.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Grid length values must be finite and non-negative.");
        return new WclGridLength(value, unitType);
    }

    /// <inheritdoc />
    public override string ToString() => UnitType switch
    {
        WclGridUnitType.Auto => "Auto",
        WclGridUnitType.Pixel => Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        WclGridUnitType.Star => $"{Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}*",
        _ => throw new InvalidOperationException("Unknown Grid unit type.")
    };
}

/// <summary>Base definition for a row or column track.</summary>
public abstract class WclGridDefinition
{
    private WclGridLength _length;
    private double _minimum;
    private double _maximum = double.PositiveInfinity;

    /// <summary>Creates a definition with the supplied initial length.</summary>
    protected WclGridDefinition(WclGridLength length) => _length = ValidateLength(length);

    /// <summary>Gets the calculated size after the owning Grid's most recent Arrange.</summary>
    public double ActualSize
    {
        get
        {
            if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.VerifyAccess();
            else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.VerifyAccess();
            return _actualSize;
        }
        private set => _actualSize = value;
    }
    private double _actualSize;
    internal double Minimum { get { VerifyOwnerAccess(); return _minimum; } }
    internal double Maximum { get { VerifyOwnerAccess(); return Math.Max(_maximum, _minimum); } }

    private object? _owner;
    internal object? Owner
    {
        get { VerifyOwnerThread(_owner); return _owner; }
        set
        {
            VerifyOwnerThread(_owner);
            VerifyOwnerThread(value);
            _owner = value;
        }
    }

    internal void SetActualSize(double value)
    {
        VerifyOwnerAccess();
        ActualSize = value;
    }

    private void VerifyOwnerAccess() => VerifyOwnerThread(_owner);

    private static void VerifyOwnerThread(object? owner)
    {
        if (owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.VerifyAccess();
        else if (owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.VerifyAccess();
    }

    /// <summary>Gets or sets the declared track length and invalidates its owning Grid on change.</summary>
    public WclGridLength Length
    {
        get
        {
            if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.VerifyAccess();
            else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.VerifyAccess();
            return _length;
        }
        set
        {
            VerifyOwnerAccess();
            value = ValidateLength(value);
            if (_length == value) return;
            EnsureOwnerCanMutate();
            _length = value;
            NotifyOwner();
        }
    }

    /// <summary>Gets or sets the minimum size of this definition.</summary>
    protected double MinimumSize
    {
        get
        {
            if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.VerifyAccess();
            else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.VerifyAccess();
            return _minimum;
        }
        set
        {
            VerifyOwnerAccess();
            if (!double.IsFinite(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Minimum track size must be finite and non-negative.");
            if (_minimum == value) return;
            EnsureOwnerCanMutate();
            _minimum = value;
            NotifyOwner();
        }
    }

    /// <summary>Gets or sets the maximum size of this definition.</summary>
    protected double MaximumSize
    {
        get
        {
            if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.VerifyAccess();
            else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.VerifyAccess();
            return _maximum;
        }
        set
        {
            VerifyOwnerAccess();
            if (double.IsNaN(value) || double.IsNegativeInfinity(value) || value < 0)
                throw new ArgumentOutOfRangeException(nameof(value), "Maximum track size must be non-negative and finite or positive infinity.");
            if (_maximum == value) return;
            EnsureOwnerCanMutate();
            _maximum = value;
            NotifyOwner();
        }
    }

    private void EnsureOwnerCanMutate()
    {
        if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.EnsureCanMutate();
        else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.EnsureCanMutate();
    }

    private void NotifyOwner()
    {
        if (Owner is WclGridDefinitionCollection<WclRowDefinition> rows) rows.NotifyChanged();
        else if (Owner is WclGridDefinitionCollection<WclColumnDefinition> columns) columns.NotifyChanged();
    }

    private static WclGridLength ValidateLength(WclGridLength value)
    {
        if (!Enum.IsDefined(value.UnitType) || !double.IsFinite(value.Value) || value.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(value));
        return value;
    }
}

/// <summary>Defines one row in a WCL Grid.</summary>
public sealed class WclRowDefinition : WclGridDefinition
{
    /// <summary>Creates a row with Star sizing by default.</summary>
    public WclRowDefinition() : this(WclGridLength.Star()) { }

    /// <summary>Creates a row with the supplied height.</summary>
    public WclRowDefinition(WclGridLength height) : base(height) { }

    /// <summary>Gets or sets the row height.</summary>
    public WclGridLength Height { get => Length; set => Length = value; }
    /// <summary>Gets or sets the minimum row height.</summary>
    public double MinHeight { get => MinimumSize; set => MinimumSize = value; }
    /// <summary>Gets or sets the maximum row height.</summary>
    public double MaxHeight { get => MaximumSize; set => MaximumSize = value; }
    /// <summary>Gets the calculated row height after Arrange.</summary>
    public double ActualHeight => ActualSize;
}

/// <summary>Defines one column in a WCL Grid.</summary>
public sealed class WclColumnDefinition : WclGridDefinition
{
    /// <summary>Creates a column with Star sizing by default.</summary>
    public WclColumnDefinition() : this(WclGridLength.Star()) { }

    /// <summary>Creates a column with the supplied width.</summary>
    public WclColumnDefinition(WclGridLength width) : base(width) { }

    /// <summary>Gets or sets the column width.</summary>
    public WclGridLength Width { get => Length; set => Length = value; }
    /// <summary>Gets or sets the minimum column width.</summary>
    public double MinWidth { get => MinimumSize; set => MinimumSize = value; }
    /// <summary>Gets or sets the maximum column width.</summary>
    public double MaxWidth { get => MaximumSize; set => MaximumSize = value; }
    /// <summary>Gets the calculated column width after Arrange.</summary>
    public double ActualWidth => ActualSize;
}


/// <summary>Immutable description of one responsive Grid track, including its size constraints.</summary>
public sealed record WclGridTrackDefinition
{
    public WclGridTrackDefinition(WclGridLength length, double minimumSize = 0, double maximumSize = double.PositiveInfinity)
    {
        if (!Enum.IsDefined(length.UnitType) || !double.IsFinite(length.Value) || length.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(length));
        if (!double.IsFinite(minimumSize) || minimumSize < 0)
            throw new ArgumentOutOfRangeException(nameof(minimumSize));
        if (double.IsNaN(maximumSize) || double.IsNegativeInfinity(maximumSize) || maximumSize < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumSize));
        Length = length;
        MinimumSize = minimumSize;
        MaximumSize = maximumSize;
    }

    public WclGridLength Length { get; }
    public double MinimumSize { get; }
    public double MaximumSize { get; }

    internal WclRowDefinition CreateRowDefinition()
    {
        var definition = new WclRowDefinition(Length) { MinHeight = MinimumSize, MaxHeight = MaximumSize };
        return definition;
    }

    internal WclColumnDefinition CreateColumnDefinition()
    {
        var definition = new WclColumnDefinition(Length) { MinWidth = MinimumSize, MaxWidth = MaximumSize };
        return definition;
    }

    internal static WclGridTrackDefinition From(WclRowDefinition definition) =>
        new(definition.Height, definition.MinHeight, definition.MaxHeight);

    internal static WclGridTrackDefinition From(WclColumnDefinition definition) =>
        new(definition.Width, definition.MinWidth, definition.MaxWidth);
}

/// <summary>Immutable, reusable row or column track set for adaptive Grid visual states.</summary>
public sealed class WclGridTrackLayout : IReadOnlyList<WclGridTrackDefinition>
{
    private readonly WclGridTrackDefinition[] _tracks;

    public WclGridTrackLayout(IEnumerable<WclGridTrackDefinition> tracks)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        _tracks = tracks.ToArray();
        if (_tracks.Any(track => track is null))
            throw new ArgumentException("Grid track layouts cannot contain null definitions.", nameof(tracks));
    }

    public static WclGridTrackLayout Empty { get; } = new(Array.Empty<WclGridTrackDefinition>());
    public int Count => _tracks.Length;
    public WclGridTrackDefinition this[int index] => _tracks[index];
    public IEnumerator<WclGridTrackDefinition> GetEnumerator() => ((IEnumerable<WclGridTrackDefinition>)_tracks).GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _tracks.GetEnumerator();

    public static WclGridTrackLayout FromRows(IEnumerable<WclRowDefinition> definitions) =>
        new(definitions.Select(WclGridTrackDefinition.From));

    public static WclGridTrackLayout FromColumns(IEnumerable<WclColumnDefinition> definitions) =>
        new(definitions.Select(WclGridTrackDefinition.From));
}

/// <summary>Attached placement properties interpreted by a parent Grid.</summary>
public sealed class WclGridProperties : DependencyObject
{
    private WclGridProperties() { }
    /// <summary>Identifies the zero-based row index attached property.</summary>
    public static readonly DependencyProperty<int> RowProperty = RegisterIndex("Row", 0);
    /// <summary>Identifies the zero-based column index attached property.</summary>
    public static readonly DependencyProperty<int> ColumnProperty = RegisterIndex("Column", 0);
    /// <summary>Identifies the positive row span attached property.</summary>
    public static readonly DependencyProperty<int> RowSpanProperty = RegisterSpan("RowSpan", 1);
    /// <summary>Identifies the positive column span attached property.</summary>
    public static readonly DependencyProperty<int> ColumnSpanProperty = RegisterSpan("ColumnSpan", 1);
    private static void OnPlacementChanged(DependencyObject target, int oldValue, int newValue)
    {
        if (target is UIElement element) element.InvalidateMeasure();
    }

    private static DependencyProperty<int> RegisterIndex(string name, int defaultValue) =>
        DependencyProperty<int>.RegisterAttached<WclGridProperties>(
            name, new PropertyMetadata<int>(defaultValue, value => value >= 0, OnPlacementChanged));

    private static DependencyProperty<int> RegisterSpan(string name, int defaultValue) =>
        DependencyProperty<int>.RegisterAttached<WclGridProperties>(
            name, new PropertyMetadata<int>(defaultValue, value => value > 0, OnPlacementChanged));
}
