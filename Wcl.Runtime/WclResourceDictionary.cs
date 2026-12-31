namespace Wcl.Runtime;

/// <summary>A backend-neutral keyed resource store with deterministic merged and theme lookup.</summary>
public sealed class WclResourceDictionary
{
    private static readonly object s_graphGate = new();
    private readonly object _gate = new();
    private readonly Dictionary<string, object> _entries = new(StringComparer.Ordinal);
    private readonly List<WclResourceDictionary> _merged = new();
    private readonly Dictionary<WclTheme, WclResourceDictionary> _themeDictionaries = new();

    /// <summary>Raised after an entry, merged dictionary, or theme dictionary changes.</summary>
    public event EventHandler? Changed;
    /// <summary>Gets the number of local keyed entries.</summary>
    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }
    /// <summary>Gets a stable snapshot of merged dictionaries in declaration order.</summary>
    public IReadOnlyList<WclResourceDictionary> MergedDictionaries
    {
        get { lock (_gate) return Array.AsReadOnly(_merged.ToArray()); }
    }
    /// <summary>Gets a stable snapshot of the theme dictionaries registered on this dictionary.</summary>
    public IReadOnlyDictionary<WclTheme, WclResourceDictionary> ThemeDictionaries
    {
        get
        {
            lock (_gate)
                return new System.Collections.ObjectModel.ReadOnlyDictionary<WclTheme, WclResourceDictionary>(
                    new Dictionary<WclTheme, WclResourceDictionary>(_themeDictionaries));
        }
    }

    /// <summary>Adds a new local resource. Duplicate keys are rejected.</summary>
    public void Add(string key, object value)
    {
        ValidateKeyAndValue(key, value);
        lock (_gate) _entries.Add(key, value);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds or replaces a local resource.</summary>
    public void Set(string key, object value)
    {
        ValidateKeyAndValue(key, value);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var current) && ReferenceEquals(current, value)) return;
            _entries[key] = value;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a local resource without modifying merged or theme dictionaries.</summary>
    public bool Remove(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            if (!_entries.Remove(key)) return false;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Looks up a key locally, then in merged dictionaries from last to first, without a theme.</summary>
    public bool TryGetValue(string key, out object? value) => TryGetValue(key, WclTheme.Default, out value);

    /// <summary>
    /// Looks up a key using local entries, the matching theme dictionary, the Default theme dictionary,
    /// and then merged dictionaries from last to first. The same theme is passed into nested dictionaries.
    /// </summary>
    public bool TryGetValue(string key, WclTheme theme, out object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));

        var pending = new Stack<(WclResourceDictionary Dictionary, WclTheme Theme)>();
        var visited = new HashSet<(WclResourceDictionary Dictionary, WclTheme Theme)>();
        pending.Push((this, theme));
        while (pending.TryPop(out var current))
        {
            var dictionary = current.Dictionary;
            if (!visited.Add((dictionary, current.Theme))) continue;

            WclResourceDictionary[] merged;
            WclResourceDictionary? fallback;
            WclResourceDictionary? themed = null;
            bool hasFallback;
            bool hasThemed;
            lock (dictionary._gate)
            {
                if (dictionary._entries.TryGetValue(key, out value)) return true;
                merged = dictionary._merged.ToArray();
                hasFallback = dictionary._themeDictionaries.TryGetValue(WclTheme.Default, out fallback);
                hasThemed = current.Theme != WclTheme.Default &&
                    dictionary._themeDictionaries.TryGetValue(current.Theme, out themed);
                if (!hasThemed) themed = null;
            }

            // Push in reverse lookup order so the stack preserves theme and merge precedence.
            for (var index = 0; index < merged.Length; index++)
                pending.Push((merged[index], current.Theme));

            if (hasFallback &&
                (current.Theme == WclTheme.Default || !hasThemed || !ReferenceEquals(fallback, themed)))
                pending.Push((fallback!, WclTheme.Default));

            if (hasThemed)
                pending.Push((themed!, current.Theme));
        }

        value = null;
        return false;
    }

    /// <summary>Looks up a resource or throws when the key is not present.</summary>
    public object Get(string key) =>
        TryGetValue(key, out var value) ? value! :
            throw new KeyNotFoundException($"Resource '{key}' was not found in this dictionary.");

    /// <summary>Looks up a theme-aware resource or throws when the key is not present.</summary>
    public object Get(string key, WclTheme theme) =>
        TryGetValue(key, theme, out var value) ? value! :
            throw new KeyNotFoundException($"Resource '{key}' was not found for theme '{theme}'.");

    /// <summary>Adds or replaces the dictionary for a theme. Default acts as the fallback theme.</summary>
    public void SetThemeDictionary(WclTheme theme, WclResourceDictionary dictionary)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        ArgumentNullException.ThrowIfNull(dictionary);
        lock (s_graphGate)
        {
            lock (_gate)
            {
                if (_themeDictionaries.TryGetValue(theme, out var current) && ReferenceEquals(current, dictionary)) return;
            }

            EnsureCanAttach(dictionary);
            WclResourceDictionary? previous;
            lock (_gate)
            {
                _themeDictionaries.TryGetValue(theme, out previous);
                _themeDictionaries[theme] = dictionary;
            }
            dictionary.Changed += OnNestedDictionaryChanged;
            if (previous is not null) previous.Changed -= OnNestedDictionaryChanged;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes the dictionary registered for a theme.</summary>
    public bool RemoveThemeDictionary(WclTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        WclResourceDictionary? dictionary;
        lock (s_graphGate)
        {
            lock (_gate)
            {
                if (!_themeDictionaries.Remove(theme, out dictionary)) return false;
            }
            dictionary.Changed -= OnNestedDictionaryChanged;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Adds a merged dictionary, rejecting duplicate instances, self-merges and cycles.</summary>
    public void AddMergedDictionary(WclResourceDictionary dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        lock (s_graphGate)
        {
            EnsureCanAttach(dictionary);
            lock (_gate) _merged.Add(dictionary);
            dictionary.Changed += OnNestedDictionaryChanged;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces the merged dictionary sequence in one observable change. Existing dictionaries
    /// may be retained in the replacement; duplicate instances and resource lookup cycles are rejected.
    /// </summary>
    public void ReplaceMergedDictionaries(IEnumerable<WclResourceDictionary> dictionaries)
    {
        ArgumentNullException.ThrowIfNull(dictionaries);
        var replacement = dictionaries.ToArray();
        if (replacement.Any(dictionary => dictionary is null))
            throw new ArgumentException("Merged dictionaries cannot contain null entries.", nameof(dictionaries));

        var unique = new HashSet<WclResourceDictionary>(ReferenceEqualityComparer.Instance);
        if (replacement.Any(dictionary => !unique.Add(dictionary)))
            throw new InvalidOperationException("The same resource dictionary cannot be attached more than once.");

        lock (s_graphGate)
        {
            foreach (var dictionary in replacement)
            {
                if (ReferenceEquals(dictionary, this) ||
                    dictionary.ContainsDictionary(this, new HashSet<WclResourceDictionary>(ReferenceEqualityComparer.Instance)))
                    throw new InvalidOperationException("Merging this dictionary would create a resource lookup cycle.");
            }

            WclResourceDictionary[] previous;
            lock (_gate)
            {
                if (replacement.Any(dictionary => _themeDictionaries.Values.Any(themeDictionary =>
                    ReferenceEquals(themeDictionary, dictionary))))
                    throw new InvalidOperationException("A theme dictionary cannot also be attached as a merged dictionary.");

                previous = _merged.ToArray();
                if (previous.SequenceEqual(replacement, ReferenceEqualityComparer.Instance)) return;
                _merged.Clear();
                _merged.AddRange(replacement);
            }

            foreach (var dictionary in previous)
                if (!unique.Contains(dictionary)) dictionary.Changed -= OnNestedDictionaryChanged;

            var previousSet = new HashSet<WclResourceDictionary>(previous, ReferenceEqualityComparer.Instance);
            foreach (var dictionary in replacement)
                if (!previousSet.Contains(dictionary)) dictionary.Changed += OnNestedDictionaryChanged;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Removes a merged dictionary instance.</summary>
    public bool RemoveMergedDictionary(WclResourceDictionary dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        lock (s_graphGate)
        {
            lock (_gate)
            {
                var index = _merged.FindIndex(candidate => ReferenceEquals(candidate, dictionary));
                if (index < 0) return false;
                _merged.RemoveAt(index);
            }
            dictionary.Changed -= OnNestedDictionaryChanged;
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void EnsureCanAttach(WclResourceDictionary dictionary)
    {
        if (ReferenceEquals(dictionary, this) ||
            dictionary.ContainsDictionary(this, new HashSet<WclResourceDictionary>(ReferenceEqualityComparer.Instance)))
            throw new InvalidOperationException("Merging this dictionary would create a resource lookup cycle.");
        lock (_gate)
        {
            if (_merged.Any(candidate => ReferenceEquals(candidate, dictionary)) ||
                _themeDictionaries.Values.Any(candidate => ReferenceEquals(candidate, dictionary)))
                throw new InvalidOperationException("The same resource dictionary cannot be attached more than once.");
        }
    }

    private bool ContainsDictionary(WclResourceDictionary target, HashSet<WclResourceDictionary> visited)
    {
        var pending = new Stack<WclResourceDictionary>();
        pending.Push(this);
        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current)) continue;
            if (ReferenceEquals(current, target)) return true;
            WclResourceDictionary[] merged;
            WclResourceDictionary[] themed;
            lock (current._gate)
            {
                merged = current._merged.ToArray();
                themed = current._themeDictionaries.Values.ToArray();
            }
            foreach (var nested in merged) pending.Push(nested);
            foreach (var nested in themed) pending.Push(nested);
        }
        return false;
    }

    private static void ValidateKeyAndValue(string key, object value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
    }

    private void OnNestedDictionaryChanged(object? sender, EventArgs args) =>
        Changed?.Invoke(this, EventArgs.Empty);
}

/// <summary>A backend-neutral solid brush resource represented by its source color value.</summary>
public sealed record WclSolidColorBrush(string Color);
