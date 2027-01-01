namespace Wcl.Runtime;

/// <summary>Mutable, single-owner collection of Grid row or column definitions.</summary>
public sealed class WclGridDefinitionCollection<T> : IReadOnlyList<T> where T : WclGridDefinition
{
    private readonly List<T> _items = new();
    private readonly Action _changed;
    private readonly Action _ensureMutable;
    private readonly Action _verifyAccess;
    internal WclGridDefinitionCollection(Action changed, Action ensureMutable, Action verifyAccess)
    {
        _changed = changed;
        _ensureMutable = ensureMutable;
        _verifyAccess = verifyAccess;
    }
    internal void VerifyAccess() => _verifyAccess();
    internal void EnsureCanMutate() => _ensureMutable();
    internal void NotifyChanged() => _changed();
    /// <summary>Gets the number of definitions in the collection.</summary>
    public int Count { get { VerifyAccess(); return _items.Count; } }
    /// <summary>Gets or replaces a definition at the specified index.</summary>
    public T this[int index]
    {
        get { VerifyAccess(); return _items[index]; }
        set
        {
            VerifyAccess();
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_items[index], value)) return;
            EnsureCanMutate();
            if (value.Owner is not null) throw new InvalidOperationException("A Grid definition can belong to only one collection.");
            _items[index].Owner = null;
            value.Owner = this;
            _items[index] = value;
            _changed();
        }
    }
    /// <summary>Adds a definition to the end of the collection.</summary>
    public void Add(T item)
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(item);
        if (item.Owner is not null) throw new InvalidOperationException("A Grid definition can belong to only one collection.");
        item.Owner = this;
        _items.Add(item);
        _changed();
    }
    /// <summary>Inserts a definition at the specified index.</summary>
    public void Insert(int index, T item)
    {
        EnsureCanMutate();
        ArgumentNullException.ThrowIfNull(item);
        if ((uint)index > (uint)_items.Count)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (item.Owner is not null) throw new InvalidOperationException("A Grid definition can belong to only one collection.");
        item.Owner = this;
        _items.Insert(index, item);
        _changed();
    }
    /// <summary>Removes a definition if it is present.</summary>
    public bool Remove(T item)
    {
        VerifyAccess();
        if (!_items.Contains(item)) return false;
        EnsureCanMutate();
        _items.Remove(item);
        item.Owner = null;
        _changed();
        return true;
    }
    /// <summary>Removes the definition at the specified index.</summary>
    public void RemoveAt(int index)
    {
        EnsureCanMutate();
        var item = _items[index];
        _items.RemoveAt(index);
        item.Owner = null;
        _changed();
    }
    /// <summary>Atomically replaces the complete track set without exposing an intermediate empty layout.</summary>
    internal void ReplaceAll(IReadOnlyList<T> definitions)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(definitions);
        var replacement = definitions.ToArray();
        if (replacement.Any(item => item is null))
            throw new ArgumentException("Grid definitions cannot contain null items.", nameof(definitions));
        if (replacement.Distinct(ReferenceEqualityComparer.Instance).Count() != replacement.Length)
            throw new ArgumentException("A Grid definition cannot appear more than once in a collection.", nameof(definitions));
        if (replacement.Any(item => item.Owner is not null))
            throw new InvalidOperationException("A Grid definition can belong to only one collection.");
        EnsureCanMutate();
        var previous = _items.ToArray();
        foreach (var item in previous) item.Owner = null;
        _items.Clear();
        foreach (var item in replacement)
        {
            item.Owner = this;
            _items.Add(item);
        }
        try
        {
            _changed();
        }
        catch
        {
            foreach (var item in replacement) item.Owner = null;
            _items.Clear();
            foreach (var item in previous)
            {
                item.Owner = this;
                _items.Add(item);
            }
            throw;
        }
    }

    /// <summary>Removes all definitions.</summary>
    public void Clear()
    {
        VerifyAccess();
        if (_items.Count == 0) return;
        EnsureCanMutate();
        foreach (var item in _items) item.Owner = null;
        _items.Clear();
        _changed();
    }
    /// <summary>Returns a snapshot enumerator so mutations cannot alter an active iteration.</summary>
    public IEnumerator<T> GetEnumerator()
    {
        VerifyAccess();
        return _items.ToArray().AsEnumerable().GetEnumerator();
    }
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
