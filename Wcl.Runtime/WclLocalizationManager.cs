using System.Globalization;

namespace Wcl.Runtime;

/// <summary>Manages language-specific resource dictionaries for live XAML localization.</summary>
/// <remarks>
/// Merge <see cref="Resources"/> into the application's resource dictionary once. Changing the
/// language atomically replaces its merged dictionaries, so existing DynamicResource expressions
/// and <c>x:Uid</c> localization bindings update without rebuilding the visual tree.
/// </remarks>
public sealed class WclLocalizationManager
{
    private readonly object _gate = new();
    private readonly Dictionary<string, WclResourceDictionary> _languages = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _defaultLanguage;
    private string? _currentLanguage;

    /// <summary>Creates a localization manager with an optional final fallback language.</summary>
    public WclLocalizationManager(string? defaultLanguage = null)
    {
        _defaultLanguage = defaultLanguage is null ? null : NormalizeLanguage(defaultLanguage);
    }

    /// <summary>Gets the stable resource dictionary to merge into application resources.</summary>
    public WclResourceDictionary Resources { get; } = new();

    /// <summary>Gets the requested active BCP-47/.NET culture name, or null before a language is selected.</summary>
    public string? CurrentLanguage
    {
        get { lock (_gate) return _currentLanguage; }
    }

    /// <summary>Gets the configured final fallback language, if any.</summary>
    public string? DefaultLanguage => _defaultLanguage;

    /// <summary>Gets a sorted snapshot of registered language names.</summary>
    public IReadOnlyList<string> Languages
    {
        get
        {
            lock (_gate)
                return Array.AsReadOnly(_languages.Keys.OrderBy(language => language, StringComparer.OrdinalIgnoreCase).ToArray());
        }
    }

    /// <summary>Raised after the active language changes and the resource graph has been updated.</summary>
    public event EventHandler<WclLanguageChangedEventArgs>? LanguageChanged;

    /// <summary>Registers a resource dictionary for a culture such as <c>en</c> or <c>fr-CA</c>.</summary>
    public void AddLanguage(string language, WclResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        if (ReferenceEquals(resources, Resources))
            throw new ArgumentException("The manager's own Resources dictionary cannot be registered as a language.", nameof(resources));
        var normalized = NormalizeLanguage(language);
        lock (_gate)
        {
            if (_languages.ContainsKey(normalized))
                throw new ArgumentException($"Language '{normalized}' is already registered.", nameof(language));
            _languages.Add(normalized, resources);
            try
            {
                if (_currentLanguage is not null)
                    Resources.ReplaceMergedDictionaries(ResolveFallbackDictionaries(_currentLanguage));
            }
            catch
            {
                _languages.Remove(normalized);
                throw;
            }
        }
    }

    /// <summary>Loads a string-only RESX file and registers it under the supplied culture name.</summary>
    public void AddLanguageFromResx(string language, string path) =>
        AddLanguage(language, WclLocalizationResourceLoader.LoadResx(path));

    /// <summary>Loads a string-only RESW file and registers it under the supplied culture name.</summary>
    public void AddLanguageFromResw(string language, string path) =>
        AddLanguage(language, WclLocalizationResourceLoader.LoadResw(path));

    /// <summary>Removes a registered language and refreshes the active fallback chain when necessary.</summary>
    public bool RemoveLanguage(string language)
    {
        var normalized = NormalizeLanguage(language);
        WclLanguageChangedEventArgs? changed = null;
        lock (_gate)
        {
            if (!_languages.Remove(normalized, out var removed)) return false;
            try
            {
                if (_currentLanguage is not null)
                {
                    var fallback = ResolveFallbackDictionaries(_currentLanguage);
                    Resources.ReplaceMergedDictionaries(fallback);
                    if (fallback.Count == 0)
                    {
                        var previous = _currentLanguage;
                        _currentLanguage = null;
                        changed = new WclLanguageChangedEventArgs(previous, null);
                    }
                }
            }
            catch
            {
                _languages.Add(normalized, removed);
                throw;
            }
        }

        if (changed is not null) LanguageChanged?.Invoke(this, changed);
        return true;
    }

    /// <summary>
    /// Selects a language. Exact culture resources override parent-culture resources, followed by
    /// the configured default language. Throws without changing the active language when no
    /// dictionary matches the requested culture or fallback chain.
    /// </summary>
    public void SetLanguage(string language)
    {
        var normalized = NormalizeLanguage(language);
        WclLanguageChangedEventArgs? changed = null;
        lock (_gate)
        {
            var fallback = ResolveFallbackDictionaries(normalized);
            if (fallback.Count == 0)
                throw new KeyNotFoundException($"No resources are registered for language '{normalized}' or its fallback chain.");

            var previous = _currentLanguage;
            Resources.ReplaceMergedDictionaries(fallback);
            if (!string.Equals(previous, normalized, StringComparison.OrdinalIgnoreCase))
            {
                _currentLanguage = normalized;
                changed = new WclLanguageChangedEventArgs(previous, normalized);
            }
        }

        if (changed is not null) LanguageChanged?.Invoke(this, changed);
    }

    /// <summary>Clears the active language and removes all language dictionaries from <see cref="Resources"/>.</summary>
    public void ClearLanguage()
    {
        WclLanguageChangedEventArgs? changed;
        lock (_gate)
        {
            if (_currentLanguage is null && Resources.MergedDictionaries.Count == 0) return;
            var previous = _currentLanguage;
            Resources.ReplaceMergedDictionaries(Array.Empty<WclResourceDictionary>());
            _currentLanguage = null;
            changed = previous is null ? null : new WclLanguageChangedEventArgs(previous, null);
        }

        if (changed is not null) LanguageChanged?.Invoke(this, changed);
    }

    private IReadOnlyList<WclResourceDictionary> ResolveFallbackDictionaries(string language)
    {
        var candidates = new List<string>();
        AddCultureParents(language, candidates);
        if (_defaultLanguage is not null)
            AddCultureParents(_defaultLanguage, candidates);

        var resolved = new List<WclResourceDictionary>();
        var seen = new HashSet<WclResourceDictionary>(ReferenceEqualityComparer.Instance);
        // Merged lookup gives precedence to the last declared dictionary.
        foreach (var candidate in candidates.AsEnumerable().Reverse())
            if (_languages.TryGetValue(candidate, out var dictionary) && seen.Add(dictionary))
                resolved.Add(dictionary);
        return resolved;
    }

    private static void AddCultureParents(string language, List<string> candidates)
    {
        var culture = CultureInfo.GetCultureInfo(language);
        while (!string.IsNullOrEmpty(culture.Name))
        {
            if (!candidates.Contains(culture.Name, StringComparer.OrdinalIgnoreCase))
                candidates.Add(culture.Name);
            culture = culture.Parent;
        }
    }

    private static string NormalizeLanguage(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        try
        {
            var normalized = CultureInfo.GetCultureInfo(language.Trim()).Name;
            if (string.IsNullOrEmpty(normalized))
                throw new ArgumentException("The invariant culture is not a selectable language.", nameof(language));
            return normalized;
        }
        catch (CultureNotFoundException exception)
        {
            throw new ArgumentException($"'{language}' is not a valid culture name.", nameof(language), exception);
        }
    }
}

/// <summary>Describes a completed language selection.</summary>
public sealed class WclLanguageChangedEventArgs(string? previousLanguage, string? currentLanguage) : EventArgs
{
    /// <summary>Gets the previously selected language, if any.</summary>
    public string? PreviousLanguage { get; } = previousLanguage;

    /// <summary>Gets the newly selected language, or null when the selection was cleared.</summary>
    public string? CurrentLanguage { get; } = currentLanguage;
}
