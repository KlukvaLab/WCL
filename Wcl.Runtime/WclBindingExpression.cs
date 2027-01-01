using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Wcl.Runtime;

/// <summary>Marks a public model property as accessible to bindings from untrusted WCL documents.</summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class WclBindingAccessibleAttribute : Attribute { }

/// <summary>A binding to a restricted public property path and an explicit WCL source.</summary>
public sealed class WclBindingExpression : IDisposable
{
    private const int MaximumPathLength = 2_048;
    private const int MaximumPathSegments = 32;
    private const int MaximumReentrantWriteBackPasses = 32;
    private readonly FrameworkElement _target;
    private readonly IWclDispatcher _dispatcher;
    private readonly string[] _segments;
    private readonly Action<object?> _apply;
    private readonly Func<object?> _sourceResolver;
    private readonly WclNameScope? _nameScope;
    private readonly bool _trackVisualTree;
    private readonly object? _fallbackValue;
    private readonly bool _hasFallbackValue;
    private readonly object? _targetNullValue;
    private readonly bool _hasTargetNullValue;
    private readonly bool _twoWay;
    private readonly string? _twoWayTargetPropertyName;
    private readonly bool _oneTime;
    private readonly Func<PropertyInfo, bool>? _propertyAccessPolicy;
    private readonly IWclRuntimeDiagnosticSink? _diagnosticSink;
    private readonly string? _sourceLocation;
    private readonly List<SourceSubscription?> _subscriptions = new();
    private readonly object _dispatchGate = new();
    private volatile bool _disposed;
    private bool _refreshPending;
    private int _pendingRefreshSegment = int.MaxValue;
    private long _pendingRefreshRevision;
    private int _dispatchGeneration;
    private bool _writingBack;
    private readonly Queue<WclBindingTargetValueChangedEventArgs> _pendingWriteBacks = new();

    private WclBindingExpression(FrameworkElement target, string path, Action<object?> apply,
        Func<object?> sourceResolver, WclNameScope? nameScope = null, bool trackVisualTree = false,
        object? fallbackValue = null, bool hasFallbackValue = false, object? targetNullValue = null, bool hasTargetNullValue = false, bool twoWay = false, bool oneTime = false, string? twoWayTargetPropertyName = null, Func<PropertyInfo, bool>? propertyAccessPolicy = null, IWclDispatcher? dispatcher = null, IWclRuntimeDiagnosticSink? diagnosticSink = null, string? sourceLocation = null)
    {
        _target = target;
        _dispatcher = dispatcher ?? WclInlineDispatcher.Instance;
        Path = path;
        _segments = path.Split('.');
        _apply = apply;
        _sourceResolver = sourceResolver;
        _nameScope = nameScope;
        _trackVisualTree = trackVisualTree;
        _fallbackValue = fallbackValue;
        _hasFallbackValue = hasFallbackValue;
        _targetNullValue = targetNullValue;
        _hasTargetNullValue = hasTargetNullValue;
        _twoWay = twoWay;
        _twoWayTargetPropertyName = twoWayTargetPropertyName ?? (target is WclTextBox ? nameof(WclTextBox.Text) : null);
        _oneTime = oneTime;
        _propertyAccessPolicy = propertyAccessPolicy;
        _diagnosticSink = diagnosticSink;
        _sourceLocation = sourceLocation;
        if (twoWay && oneTime)
            throw new ArgumentException("OneTime and TwoWay binding modes are mutually exclusive.");
        if (ReferenceEquals(sourceResolver, null)) throw new ArgumentNullException(nameof(sourceResolver));
        if (twoWay && string.IsNullOrWhiteSpace(_twoWayTargetPropertyName))
            throw new ArgumentException("TwoWay binding requires an explicit target property name.", nameof(twoWayTargetPropertyName));
    }

    private void Initialize()
    {
        if (_disposed) return;

        try
        {
            // Register all owner-side subscriptions before the initial source read or
            // target apply. User getters / apply callbacks can re-enter DisposeBindings;
            // that cleanup must be able to see and dispose this expression.
            if (_twoWay)
                _target.BindingTargetValueChanged += OnTargetValueChanged;

            if (_oneTime)
            {
                ApplyOneTimeSnapshot();
                return;
            }

            if (_nameScope is not null) _nameScope.Changed += OnSourceScopeChanged;
            if (_trackVisualTree) _target.VisualTreeChanged += OnVisualTreeChanged;
            if (_nameScope is null && !_trackVisualTree) _target.DataContextChanged += OnDataContextChanged;
            RefreshPath(keepCurrentSubscriptionOnReadFailure: false);
        }
        catch
        {
            // Source accessors and the initial apply are application-controlled. Any
            // partial setup must be detached before the exception propagates.
            Dispose();
            throw;
        }
    }

    private static WclBindingExpression RegisterAndInitialize(
        FrameworkElement target,
        WclBindingExpression expression)
    {
        target.RegisterBinding(expression);
        expression.Initialize();
        return expression;
    }

    /// <summary>Gets the normalized property path used by this expression.</summary>
    public string Path { get; }

    /// <summary>Creates a binding to the target's effective DataContext.</summary>
    public static WclBindingExpression Bind(FrameworkElement target, string path, Action<object?> apply,
        object? fallbackValue = null, bool hasFallbackValue = false, object? targetNullValue = null, bool hasTargetNullValue = false, bool twoWay = false, bool oneTime = false, string? twoWayTargetPropertyName = null, Func<PropertyInfo, bool>? propertyAccessPolicy = null, IWclDispatcher? dispatcher = null, IWclRuntimeDiagnosticSink? diagnosticSink = null, string? sourceLocation = null)
    {
        ValidateArguments(target, path, apply);
        var expression = new WclBindingExpression(target, path, apply, () => target.DataContext, fallbackValue: fallbackValue, hasFallbackValue: hasFallbackValue, targetNullValue: targetNullValue, hasTargetNullValue: hasTargetNullValue, twoWay: twoWay, oneTime: oneTime, twoWayTargetPropertyName: twoWayTargetPropertyName, propertyAccessPolicy: propertyAccessPolicy, dispatcher: dispatcher, diagnosticSink: diagnosticSink, sourceLocation: sourceLocation);
        return RegisterAndInitialize(target, expression);
    }

    /// <summary>Creates a binding to an element resolved in the supplied namescope.</summary>
    public static WclBindingExpression BindElementName(FrameworkElement target, WclNameScope scope,
        string elementName, string path, Action<object?> apply,
        object? fallbackValue = null, bool hasFallbackValue = false, object? targetNullValue = null, bool hasTargetNullValue = false, bool twoWay = false, bool oneTime = false, string? twoWayTargetPropertyName = null, Func<PropertyInfo, bool>? propertyAccessPolicy = null, IWclDispatcher? dispatcher = null, IWclRuntimeDiagnosticSink? diagnosticSink = null, string? sourceLocation = null)
    {
        ValidateArguments(target, path, apply);
        ArgumentNullException.ThrowIfNull(scope);
        scope.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(elementName);
        var expression = new WclBindingExpression(target, path, apply, () => scope.FindName(elementName), scope, fallbackValue: fallbackValue, hasFallbackValue: hasFallbackValue, targetNullValue: targetNullValue, hasTargetNullValue: hasTargetNullValue, twoWay: twoWay, oneTime: oneTime, twoWayTargetPropertyName: twoWayTargetPropertyName, propertyAccessPolicy: propertyAccessPolicy, dispatcher: dispatcher, diagnosticSink: diagnosticSink, sourceLocation: sourceLocation);
        return RegisterAndInitialize(target, expression);
    }

    /// <summary>Creates a binding to the requested ancestor in the visual tree.</summary>
    public static WclBindingExpression BindRelativeSource(FrameworkElement target, string ancestorType,
        int ancestorLevel, string path, Action<object?> apply,
        object? fallbackValue = null, bool hasFallbackValue = false, object? targetNullValue = null, bool hasTargetNullValue = false, bool twoWay = false, bool oneTime = false, string? twoWayTargetPropertyName = null, Func<PropertyInfo, bool>? propertyAccessPolicy = null, IWclDispatcher? dispatcher = null, IWclRuntimeDiagnosticSink? diagnosticSink = null, string? sourceLocation = null)
    {
        ValidateArguments(target, path, apply);
        ArgumentException.ThrowIfNullOrWhiteSpace(ancestorType);
        if (ancestorLevel < 1) throw new ArgumentOutOfRangeException(nameof(ancestorLevel));
        var expression = new WclBindingExpression(target, path, apply,
            () => FindAncestor(target, ancestorType, ancestorLevel), trackVisualTree: true, fallbackValue: fallbackValue, hasFallbackValue: hasFallbackValue, targetNullValue: targetNullValue, hasTargetNullValue: hasTargetNullValue, twoWay: twoWay, oneTime: oneTime, twoWayTargetPropertyName: twoWayTargetPropertyName, propertyAccessPolicy: propertyAccessPolicy, dispatcher: dispatcher, diagnosticSink: diagnosticSink, sourceLocation: sourceLocation);
        return RegisterAndInitialize(target, expression);
    }

    /// <summary>Releases all source and target subscriptions.</summary>
    public void Dispose()
    {
        _target.VerifyAccess();
        lock (_dispatchGate)
        {
            if (_disposed) return;
            _disposed = true;
            _dispatchGeneration++;
            _refreshPending = false;
            _pendingRefreshSegment = int.MaxValue;
            _pendingWriteBacks.Clear();
        }
        _target.DataContextChanged -= OnDataContextChanged;
        if (_twoWay) _target.BindingTargetValueChanged -= OnTargetValueChanged;
        if (_nameScope is not null) _nameScope.Changed -= OnSourceScopeChanged;
        if (_trackVisualTree) _target.VisualTreeChanged -= OnVisualTreeChanged;
        ClearSubscriptions();
        _target.UnregisterBinding(this);
    }

    private static void ValidateArguments(FrameworkElement target, string path, Action<object?> apply)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.VerifyAccess();
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(apply);
        if (path.Length > MaximumPathLength || !IsValidPath(path))
            throw new ArgumentException("Binding paths must contain at most 32 dot-separated public property names and 2048 characters.", nameof(path));
    }

    private static bool IsValidPath(string path)
    {
        var segments = path.Split('.');
        return segments.Length <= MaximumPathSegments && segments.All(segment =>
            segment.Length > 0 && (char.IsLetter(segment[0]) || segment[0] == '_') &&
            segment.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_'));
    }

    private static PropertyInfo? FindReadableProperty(Type type, string name)
    {
        var property = WclReflectionPropertyResolver.FindPublicInstanceProperty(type, name);
        return property?.GetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0
            ? property
            : null;
    }

    private bool IsPropertyAllowed(PropertyInfo property)
    {
        if (_propertyAccessPolicy is null) return true;
        try
        {
            return _propertyAccessPolicy(property);
        }
        catch (Exception exception)
        {
            // Access policies are supplied by callers. A failing policy must fail closed.
            ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingAccessPolicyFailed,
                WclDiagnosticSeverity.Warning,
                "The binding access policy failed while evaluating a property; access was denied.",
                "AccessPolicy", property.Name, exception);
            return false;
        }
    }

    private PropertyInfo? FindAllowedReadableProperty(Type type, string name)
    {
        var property = FindReadableProperty(type, name);
        return property is not null && IsPropertyAllowed(property) ? property : null;
    }

    private static object? FindAncestor(FrameworkElement target, string ancestorType, int level)
    {
        for (UIElement? current = target.Parent; current is not null; current = current.Parent)
        {
            if (!MatchesAncestorType(current, ancestorType)) continue;
            if (--level == 0) return current;
        }
        return null;
    }

    private static bool MatchesAncestorType(UIElement element, string requested)
    {
        var name = requested[(requested.LastIndexOf('.') + 1)..];
        return name switch
        {
            "Grid" => element is WclGrid,
            "StackPanel" => element is WclStackPanel,
            "Border" => element is WclBorder,
            "TextBlock" => element is WclTextBlock,
            "TextBox" => element is WclTextBox,
            "Button" => element is WclButton,
            "ContentPresenter" => element is WclContentPresenter,
            "FrameworkElement" => element is FrameworkElement,
            "UIElement" => element is UIElement,
            _ => string.Equals(element.GetType().Name, name, StringComparison.Ordinal)
        };
    }

    private void OnTargetValueChanged(object? sender, WclBindingTargetValueChangedEventArgs args)
    {
        if (_disposed || !string.Equals(args.PropertyName, _twoWayTargetPropertyName, StringComparison.Ordinal))
            return;

        _pendingWriteBacks.Enqueue(args);
        if (_writingBack) return;

        _writingBack = true;
        try
        {
            var passes = 0;
            while (!_disposed && _pendingWriteBacks.TryDequeue(out var pending))
            {
                if (++passes > MaximumReentrantWriteBackPasses)
                {
                    _pendingWriteBacks.Clear();
                    var exception = new InvalidOperationException(
                        $"TwoWay binding '{Path}' did not stabilize after {MaximumReentrantWriteBackPasses} reentrant write-back passes.");
                    ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingWriteBackDidNotStabilize,
                        WclDiagnosticSeverity.Error, exception.Message,
                        "TwoWayWriteBack", Path, exception);
                    // A host diagnostic sink is application code and may itself re-enter
                    // the target. Do not leave any such event stranded in the queue.
                    _pendingWriteBacks.Clear();
                    break;
                }

                WriteTargetValueToSource(pending);
            }
        }
        finally
        {
            _writingBack = false;
            if (_disposed) _pendingWriteBacks.Clear();
        }
    }

    private void WriteTargetValueToSource(WclBindingTargetValueChangedEventArgs args)
    {
        int writeGeneration;
        lock (_dispatchGate)
        {
            if (_disposed) return;
            writeGeneration = _dispatchGeneration;
        }

        try
        {
            object? current = _sourceResolver();
            if (!IsRefreshCurrent(writeGeneration) || current is null) return;
            for (var index = 0; index < _segments.Length - 1; index++)
            {
                var property = FindAllowedReadableProperty(current.GetType(), _segments[index]);
                if (!IsRefreshCurrent(writeGeneration) || property is null) return;
                current = property.GetValue(current);
                if (!IsRefreshCurrent(writeGeneration) || current is null) return;
            }

            var finalProperty = WclReflectionPropertyResolver.FindPublicInstanceProperty(current.GetType(), _segments[^1]);
            if (!IsRefreshCurrent(writeGeneration) || finalProperty?.SetMethod is not { IsPublic: true } ||
                finalProperty.GetIndexParameters().Length != 0 || !IsPropertyAllowed(finalProperty) ||
                !IsRefreshCurrent(writeGeneration)) return;
            if (!TryConvertSourceValue(args.Value, finalProperty.PropertyType, writeGeneration, out var value))
            {
                if (!IsRefreshCurrent(writeGeneration)) return;
                ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingConversionFailed,
                    WclDiagnosticSeverity.Warning,
                    $"TwoWay binding '{Path}' could not convert the target value to '{finalProperty.PropertyType.Name}'.",
                    "TwoWayWriteBack", finalProperty.PropertyType.Name);
                return;
            }
            // Conversion can execute application code (for example an IEnumerable
            // enumerator or IConvertible implementation) and may dispose this binding.
            if (!IsRefreshCurrent(writeGeneration)) return;
            // A write-only property is a valid TwoWay target. Only perform the
            // redundant-write check when a public getter is available.
            if (finalProperty.GetMethod is { IsPublic: true })
            {
                var existingValue = finalProperty.GetValue(current);
                if (!IsRefreshCurrent(writeGeneration)) return;
                var valueChanged = !Equals(existingValue, value);
                // Equality is user code too; it may dispose the binding or replace its source.
                if (!IsRefreshCurrent(writeGeneration)) return;
                if (!valueChanged) return;
            }
            if (IsRefreshCurrent(writeGeneration))
                finalProperty.SetValue(current, value);
        }
        catch (Exception exception)
        {
            // Application model getters/setters are executable code. A failing model
            // must not escape through a UI input event or destabilize the dispatcher.
            if (!IsRefreshCurrent(writeGeneration)) return;
            ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingWriteBackFailed,
                WclDiagnosticSeverity.Warning,
                $"TwoWay binding '{Path}' failed while writing a value back to its source.",
                "TwoWayWriteBack", exception.GetType().Name, exception);
        }
    }

    private bool TryConvertSourceValue(object? value, Type targetType, int writeGeneration, out object? result)
    {
        if (!IsRefreshCurrent(writeGeneration))
        {
            result = null;
            return false;
        }

        var nullableType = Nullable.GetUnderlyingType(targetType);
        var effectiveType = nullableType ?? targetType;
        if (nullableType is not null && value is string emptyText && string.IsNullOrWhiteSpace(emptyText))
        {
            result = null;
            return true;
        }
        if (value is null)
        {
            result = null;
            return !targetType.IsValueType || nullableType is not null;
        }
        if (effectiveType.IsInstanceOfType(value))
        {
            result = value;
            return IsFiniteFloatingPointValue(effectiveType, value);
        }
        if (effectiveType == typeof(object))
        {
            result = value;
            return true;
        }
        if (value is IEnumerable enumerable && value is not string)
        {
            if (TryConvertCollectionValue(enumerable, effectiveType, writeGeneration, out result))
                return IsRefreshCurrent(writeGeneration);
            if (!IsRefreshCurrent(writeGeneration))
            {
                result = null;
                return false;
            }
        }
        try
        {
            if (effectiveType.IsEnum)
            {
                object enumValue;
                if (value is string text)
                {
                    enumValue = Enum.Parse(effectiveType, text, ignoreCase: true);
                }
                else if (IsNumericType(value.GetType()))
                {
                    var underlyingType = Enum.GetUnderlyingType(effectiveType);
                    var underlyingValue = Convert.ChangeType(value, underlyingType,
                        System.Globalization.CultureInfo.InvariantCulture)!;
                    if (!IsLosslessNumericConversion(value, underlyingValue, value.GetType()))
                    {
                        result = null;
                        return false;
                    }
                    enumValue = Enum.ToObject(effectiveType, underlyingValue);
                }
                else
                {
                    result = null;
                    return false;
                }

                if (!Enum.IsDefined(effectiveType, enumValue))
                {
                    result = null;
                    return false;
                }
                result = enumValue;
            }
            else if (IsNumericType(effectiveType) && value is string numericText)
            {
                if (!TryParseInvariantNumericText(numericText, effectiveType, out result))
                    return false;
            }
            else if (IsNumericType(effectiveType) && IsNumericType(value.GetType()))
            {
                result = Convert.ChangeType(value, effectiveType, System.Globalization.CultureInfo.InvariantCulture);
                if (!IsLosslessNumericConversion(value, result!, value.GetType()))
                    return false;
            }
            else
            {
                result = Convert.ChangeType(value, effectiveType, System.Globalization.CultureInfo.InvariantCulture);
            }
            if (!IsRefreshCurrent(writeGeneration))
            {
                result = null;
                return false;
            }
            return result is null || IsFiniteFloatingPointValue(effectiveType, result);
        }
        catch (Exception exception) when (exception is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            result = null;
            return false;
        }
    }

    private bool TryConvertCollectionValue(IEnumerable values, Type targetType, int writeGeneration, out object? result)
    {
        result = null;
        if (targetType.IsArray)
        {
            if (targetType.GetArrayRank() != 1 ||
                !TryReadCollectionValues(values, writeGeneration, out var arrayItems) ||
                !IsRefreshCurrent(writeGeneration))
                return false;

            var elementType = targetType.GetElementType()!;
            var array = Array.CreateInstance(elementType, arrayItems.Count);
            for (var index = 0; index < arrayItems.Count; index++)
            {
                var item = arrayItems[index];
                if (item is null ? elementType.IsValueType && Nullable.GetUnderlyingType(elementType) is null
                    : !elementType.IsInstanceOfType(item)) return false;
                array.SetValue(item, index);
            }
            result = array;
            return true;
        }

        var enumerableType = targetType.IsGenericType &&
            targetType.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? targetType
                : targetType.GetInterfaces().FirstOrDefault(type => type.IsGenericType &&
                    type.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        if (enumerableType is null ||
            !TryReadCollectionValues(values, writeGeneration, out var itemValues) ||
            !IsRefreshCurrent(writeGeneration))
            return false;

        var itemType = enumerableType.GetGenericArguments()[0];
        foreach (var item in itemValues)
        {
            if (item is null ? itemType.IsValueType && Nullable.GetUnderlyingType(itemType) is null
                : !itemType.IsInstanceOfType(item)) return false;
        }

        var listType = typeof(List<>).MakeGenericType(itemType);
        var typedList = (IList)Activator.CreateInstance(listType)!;
        foreach (var item in itemValues) typedList.Add(item);
        if (targetType.IsAssignableFrom(listType))
        {
            result = typedList;
            return true;
        }

        var observableType = typeof(ObservableCollection<>).MakeGenericType(itemType);
        if (targetType.IsAssignableFrom(observableType))
        {
            var observable = (IList)Activator.CreateInstance(observableType)!;
            foreach (var item in itemValues) observable.Add(item);
            result = observable;
            return true;
        }

        return false;
    }

    private bool TryReadCollectionValues(IEnumerable values, int writeGeneration, out List<object?> items)
    {
        items = new List<object?>();
        IEnumerator? enumerator = null;
        try
        {
            if (!IsRefreshCurrent(writeGeneration)) return false;
            enumerator = values.GetEnumerator();
            if (!IsRefreshCurrent(writeGeneration)) return false;

            while (true)
            {
                if (!IsRefreshCurrent(writeGeneration)) return false;
                var hasNext = enumerator.MoveNext();
                if (!IsRefreshCurrent(writeGeneration)) return false;
                if (!hasNext) return true;

                var item = enumerator.Current;
                if (!IsRefreshCurrent(writeGeneration)) return false;
                items.Add(item);
            }
        }
        finally
        {
            // Enumerator disposal is cleanup and must run even when a callback disposed
            // the binding while MoveNext / Current was executing.
            (enumerator as IDisposable)?.Dispose();
        }
    }

    private static bool IsNumericType(Type type) => Type.GetTypeCode(type) is
        TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or
        TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 or
        TypeCode.Single or TypeCode.Double or TypeCode.Decimal;

    private static bool TryParseInvariantNumericText(string text, Type targetType, out object? result)
    {
        const System.Globalization.NumberStyles integerStyles = System.Globalization.NumberStyles.Integer;
        const System.Globalization.NumberStyles floatingStyles = System.Globalization.NumberStyles.Float;
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        if (targetType == typeof(byte) && byte.TryParse(text, integerStyles, culture, out var byteValue))
            result = byteValue;
        else if (targetType == typeof(sbyte) && sbyte.TryParse(text, integerStyles, culture, out var sbyteValue))
            result = sbyteValue;
        else if (targetType == typeof(short) && short.TryParse(text, integerStyles, culture, out var shortValue))
            result = shortValue;
        else if (targetType == typeof(ushort) && ushort.TryParse(text, integerStyles, culture, out var ushortValue))
            result = ushortValue;
        else if (targetType == typeof(int) && int.TryParse(text, integerStyles, culture, out var intValue))
            result = intValue;
        else if (targetType == typeof(uint) && uint.TryParse(text, integerStyles, culture, out var uintValue))
            result = uintValue;
        else if (targetType == typeof(long) && long.TryParse(text, integerStyles, culture, out var longValue))
            result = longValue;
        else if (targetType == typeof(ulong) && ulong.TryParse(text, integerStyles, culture, out var ulongValue))
            result = ulongValue;
        else if (targetType == typeof(float) && float.TryParse(text, floatingStyles, culture, out var singleValue) &&
                 float.IsFinite(singleValue) && (singleValue != 0f || !HasNonZeroSignificand(text)))
            result = singleValue;
        else if (targetType == typeof(double) && double.TryParse(text, floatingStyles, culture, out var doubleValue) &&
                 double.IsFinite(doubleValue) && (doubleValue != 0d || !HasNonZeroSignificand(text)))
            result = doubleValue;
        else if (targetType == typeof(decimal) && decimal.TryParse(text, floatingStyles, culture, out var decimalValue) &&
                 (decimalValue != 0m || !HasNonZeroSignificand(text)))
            result = decimalValue;
        else
        {
            result = null;
            return false;
        }

        return true;
    }

    private static bool HasNonZeroSignificand(string text)
    {
        var exponentIndex = text.IndexOfAny(['e', 'E']);
        var significand = exponentIndex >= 0 ? text[..exponentIndex] : text;
        return significand.Any(character => character is >= '1' and <= '9');
    }

    private static bool IsLosslessNumericConversion(object originalValue, object convertedValue, Type originalType)
    {
        var roundTrip = Convert.ChangeType(convertedValue, originalType,
            System.Globalization.CultureInfo.InvariantCulture);
        return originalValue.Equals(roundTrip);
    }

    private static bool IsFiniteFloatingPointValue(Type effectiveType, object value) =>
        effectiveType == typeof(float) ? value is float single && float.IsFinite(single) :
        effectiveType == typeof(double) ? value is double number && double.IsFinite(number) :
        true;

    private void OnDataContextChanged(object? sender, WclDataContextChangedEventArgs args) => RefreshPath();
    private void OnSourceScopeChanged(object? sender, EventArgs args) => RefreshPath();
    private void OnVisualTreeChanged(object? sender, EventArgs args) => RefreshPath();

    private void OnSourcePropertyChanged(int index, PropertyChangedEventArgs args)
    {
        if (!string.IsNullOrEmpty(args.PropertyName) &&
            !string.Equals(args.PropertyName, _segments[index], StringComparison.Ordinal)) return;
        if (_target.CheckAccess() && _dispatcher.CheckAccess())
        {
            RefreshPath(index);
            return;
        }

        int generation;
        long postRevision;
        lock (_dispatchGate)
        {
            if (_disposed) return;
            _pendingRefreshSegment = Math.Min(_pendingRefreshSegment, index);
            postRevision = ++_pendingRefreshRevision;
            if (_refreshPending) return;
            _refreshPending = true;
            generation = _dispatchGeneration;
        }

        // PropertyChanged may be raised by arbitrary model threads. Coalesce pending
        // refreshes and always rebuild from the earliest changed path segment.
        PostPendingRefresh(generation, postRevision);
    }

    private void PostPendingRefresh(int generation, long postRevision)
    {
        Exception? firstFailure = null;
        while (true)
        {
            Exception? failure = null;
            try
            {
                _dispatcher.Post(() =>
                {
                    int segment;
                    lock (_dispatchGate)
                    {
                        if (_disposed || generation != _dispatchGeneration || !_refreshPending) return;
                        segment = _pendingRefreshSegment;
                    }
                    // Leave the pending segment in the shared slot until RefreshPath claims
                    // it under the same gate. A concurrent owner-thread or worker notification
                    // can then lower the segment instead of being erased in this gap.
                    RefreshPath(segment, generation);
                });
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            if (failure is null)
            {
                if (firstFailure is not null)
                    ExceptionDispatchInfo.Capture(firstFailure).Throw();
                return;
            }

            firstFailure ??= failure;
            var retry = false;
            lock (_dispatchGate)
            {
                if (generation == _dispatchGeneration && _refreshPending)
                {
                    // A notification arriving while Post was in flight joined its pending
                    // slot but did not make another Post call. Give that newer revision its
                    // own scheduling attempt before abandoning the coalesced work.
                    if (_pendingRefreshRevision != postRevision)
                    {
                        postRevision = _pendingRefreshRevision;
                        retry = true;
                    }
                    else
                    {
                        _refreshPending = false;
                        _pendingRefreshSegment = int.MaxValue;
                    }
                }
            }

            if (retry) continue;
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
            return;
        }
    }

    private void RefreshPath(int changedSegment = 0, int? expectedDispatchGeneration = null,
        bool keepCurrentSubscriptionOnReadFailure = true)
    {
        _target.VerifyAccess();
        int refreshGeneration;
        lock (_dispatchGate)
        {
            if (_disposed ||
                (expectedDispatchGeneration is int expected && expected != _dispatchGeneration))
                return;

            // A direct owner-thread refresh must not discard an earlier queued worker
            // change. Rebuild from the earliest segment observed by either notification.
            if (_refreshPending)
                changedSegment = Math.Min(changedSegment, _pendingRefreshSegment);

            // Claim any queued work atomically with advancing the generation. A worker
            // notification arriving after this point receives the new generation and
            // remains queued for a later pass instead of being invalidated by this one.
            refreshGeneration = ++_dispatchGeneration;
            _refreshPending = false;
            _pendingRefreshSegment = int.MaxValue;
        }
        ClearSubscriptionsFrom(changedSegment);
        if (!IsRefreshCurrent(refreshGeneration)) return;
        object? value;
        var cleanupStart = changedSegment;
        var failingSegment = changedSegment;
        var finalValueIsWriteOnly = false;
        try
        {
            object? current = changedSegment == 0 ? _sourceResolver() : GetValueAt(changedSegment - 1, refreshGeneration);
            if (!IsRefreshCurrent(refreshGeneration)) return;
            if (current is null) { ApplyFallbackIfCurrent(refreshGeneration); return; }
            for (var index = changedSegment; index < _segments.Length; index++)
            {
                failingSegment = index;
                if (!IsRefreshCurrent(refreshGeneration)) return;
                if (current is null) { ApplyFallbackIfCurrent(refreshGeneration); return; }
                var property = FindAllowedReadableProperty(current.GetType(), _segments[index]);
                if (property is null && _twoWay && index == _segments.Length - 1)
                {
                    var writeOnlyCandidate = WclReflectionPropertyResolver.FindPublicInstanceProperty(
                        current.GetType(), _segments[index]);
                    if (writeOnlyCandidate?.GetMethod is not { IsPublic: true } &&
                        writeOnlyCandidate?.SetMethod is { IsPublic: true } &&
                        writeOnlyCandidate.GetIndexParameters().Length == 0 && IsPropertyAllowed(writeOnlyCandidate))
                        property = writeOnlyCandidate;
                }
                if (!IsRefreshCurrent(refreshGeneration)) return;
                if (property is null) { ApplyFallbackIfCurrent(refreshGeneration); return; }

                // Check the requested member before attaching to the current object.
                // Custom event accessors are executable application code too; a denied
                // path must not be able to trigger them as a side effect.
                EnsureSubscriptionSlot(index);
                if (current is INotifyPropertyChanged notifying)
                {
                    var segmentIndex = index;
                    var subscription = SourceSubscription.ForNotify(notifying,
                        args => OnSourcePropertyChanged(segmentIndex, args));
                    _subscriptions[index] = subscription;
                    subscription.Attach();
                    if (!IsRefreshCurrent(refreshGeneration)) return;
                }
                else if (current is FrameworkElement frameworkElement)
                {
                    var segmentIndex = index;
                    EventHandler handler = (_, _) => RefreshPath(segmentIndex);
                    EventHandler<WclDataContextChangedEventArgs> dataContextHandler = (_, _) => RefreshPath(segmentIndex);
                    var subscription = SourceSubscription.ForFramework(frameworkElement, handler, dataContextHandler);
                    _subscriptions[index] = subscription;
                    subscription.Attach();
                    if (!IsRefreshCurrent(refreshGeneration)) return;
                }

                // Once the current object is successfully observed, keep that observer
                // if its property getter fails. It is the only notification that can
                // tell us when a transient getter failure has recovered. Later path
                // segments are still detached because they came from the failed read.
                cleanupStart = index + 1;
                if (_twoWay && index == _segments.Length - 1)
                {
                    if (property.SetMethod is not { IsPublic: true })
                        throw new InvalidOperationException($"TwoWay binding path '{Path}' must end in a public writable property.");
                    if (property.GetMethod is not { IsPublic: true })
                    {
                        // A write-only final member can still be a valid TwoWay target.
                        // Keep the source object subscribed, use the configured fallback
                        // for initial display, and let WriteTargetValueToSource call SetValue.
                        finalValueIsWriteOnly = true;
                        break;
                    }
                }
                current = property.GetValue(current);
                if (!IsRefreshCurrent(refreshGeneration)) return;
            }
            value = finalValueIsWriteOnly
                ? (_hasFallbackValue ? _fallbackValue : null)
                : current is null && _hasTargetNullValue ? _targetNullValue : current;
        }
        catch (InvalidOperationException exception) when (exception.Message.StartsWith("TwoWay binding path", StringComparison.Ordinal))
        {
            if (IsRefreshCurrent(refreshGeneration)) ClearSubscriptionsFrom(changedSegment);
            throw;
        }
        catch (Exception exception)
        {
            if (!IsRefreshCurrent(refreshGeneration)) return;
            ClearSubscriptionsFrom(keepCurrentSubscriptionOnReadFailure ? cleanupStart : changedSegment);
            if (!IsRefreshCurrent(refreshGeneration)) return;
            ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingSourceReadFailed,
                WclDiagnosticSeverity.Warning,
                $"Binding '{Path}' could not read its source; the configured fallback value was applied.",
                "SourceRefresh", _segments[Math.Min(failingSegment, _segments.Length - 1)], exception);
            ApplyFallbackIfCurrent(refreshGeneration);
            return;
        }
        if (!IsRefreshCurrent(refreshGeneration)) return;
        // Applying to the target is application-controlled and deliberately remains
        // observable to the caller; only source reflection failures are contained.
        _apply(value);
    }

    private void ApplyOneTimeSnapshot()
    {
        int refreshGeneration;
        lock (_dispatchGate)
        {
            if (_disposed) return;
            refreshGeneration = _dispatchGeneration;
        }

        object? value;
        try
        {
            object? current = _sourceResolver();
            if (!IsRefreshCurrent(refreshGeneration)) return;
            if (current is null)
            {
                ApplyFallbackIfCurrent(refreshGeneration);
                return;
            }

            for (var index = 0; index < _segments.Length; index++)
            {
                if (!IsRefreshCurrent(refreshGeneration)) return;
                if (current is null)
                {
                    ApplyFallbackIfCurrent(refreshGeneration);
                    return;
                }

                var property = FindAllowedReadableProperty(current.GetType(), _segments[index]);
                if (!IsRefreshCurrent(refreshGeneration)) return;
                if (property is null)
                {
                    ApplyFallbackIfCurrent(refreshGeneration);
                    return;
                }

                current = property.GetValue(current);
                if (!IsRefreshCurrent(refreshGeneration)) return;
                if (current is null && index < _segments.Length - 1)
                {
                    ApplyFallbackIfCurrent(refreshGeneration);
                    return;
                }
            }
            value = current is null && _hasTargetNullValue ? _targetNullValue : current;
        }
        catch (Exception exception)
        {
            if (!IsRefreshCurrent(refreshGeneration)) return;
            ReportDiagnostic(WclRuntimeDiagnosticCodes.BindingSourceReadFailed,
                WclDiagnosticSeverity.Warning,
                $"OneTime binding '{Path}' could not read its source; the configured fallback value was applied.",
                "OneTimeSnapshot", Path, exception);
            ApplyFallbackIfCurrent(refreshGeneration);
            return;
        }

        if (!IsRefreshCurrent(refreshGeneration)) return;
        _apply(value);
    }

    private void ReportDiagnostic(string code, WclDiagnosticSeverity severity, string message,
        string operation, string? subject, Exception? exception = null) =>
        WclRuntimeDiagnostics.ReportSafely(_diagnosticSink, new WclRuntimeDiagnostic(
            code, severity, message, subject, exception, operation, Path, _sourceLocation));

    private void ApplyFallback() => _apply(_hasFallbackValue ? _fallbackValue : null);

    private bool IsRefreshCurrent(int generation)
    {
        lock (_dispatchGate) return !_disposed && generation == _dispatchGeneration;
    }

    private void ApplyFallbackIfCurrent(int generation)
    {
        if (IsRefreshCurrent(generation)) _apply(_hasFallbackValue ? _fallbackValue : null);
    }

    private object? GetValueAt(int segmentIndex, int refreshGeneration)
    {
        if (!IsRefreshCurrent(refreshGeneration)) return null;
        object? current = _sourceResolver();
        if (!IsRefreshCurrent(refreshGeneration)) return null;

        for (var index = 0; index <= segmentIndex && current is not null; index++)
        {
            if (!IsRefreshCurrent(refreshGeneration)) return null;
            var property = FindAllowedReadableProperty(current.GetType(), _segments[index]);
            if (!IsRefreshCurrent(refreshGeneration) || property is null) return null;
            current = property.GetValue(current);
            if (!IsRefreshCurrent(refreshGeneration)) return null;
        }
        return current;
    }

    private void EnsureSubscriptionSlot(int index)
    { while (_subscriptions.Count <= index) _subscriptions.Add(null); }

    private void ClearSubscriptionsFrom(int index)
    {
        // Detach the complete old set from the slots before invoking any custom event
        // remove accessor. A remove accessor can reenter RefreshPath and install a new
        // subscription set; the outer cleanup must never consume those new entries.
        var detached = new List<SourceSubscription?>();
        for (var i = index; i < _subscriptions.Count; i++)
        {
            detached.Add(_subscriptions[i]);
            _subscriptions[i] = null;
        }

        foreach (var subscription in detached)
        {
            try
            {
                subscription?.Dispose();
            }
            catch
            {
                // Event accessors belong to application objects and may throw. Continue
                // releasing later path segments so one faulty source cannot prevent the
                // rest of the binding lifecycle from being cleaned up.
            }
        }
    }

    private void ClearSubscriptions()
    { ClearSubscriptionsFrom(0); _subscriptions.Clear(); }

    private sealed class SourceSubscription : IDisposable
    {
        private readonly INotifyPropertyChanged? _notifying;
        private readonly PropertyChangedEventHandler? _propertyHandler;
        private readonly Action<PropertyChangedEventArgs>? _propertyCallback;
        private readonly object _propertyGate = new();
        private readonly object _lifecycleGate = new();
        private bool _subscriptionDisposed;
        private bool _propertyAttaching;
        private bool _notificationDuringAttach;
        private readonly FrameworkElement? _framework;
        private readonly EventHandler? _stateHandler;
        private readonly EventHandler<WclDataContextChangedEventArgs>? _dataContextHandler;
        private bool _propertyAttachAttempted;
        private bool _stateAttachAttempted;
        private bool _dataContextAttachAttempted;

        private SourceSubscription(INotifyPropertyChanged source, Action<PropertyChangedEventArgs> callback)
        {
            _notifying = source;
            _propertyCallback = callback;
            _propertyHandler = OnPropertyChanged;
        }
        private SourceSubscription(FrameworkElement source, EventHandler handler,
            EventHandler<WclDataContextChangedEventArgs> dataContextHandler)
        { _framework = source; _stateHandler = handler; _dataContextHandler = dataContextHandler; }
        public static SourceSubscription ForNotify(INotifyPropertyChanged source, Action<PropertyChangedEventArgs> callback) => new(source, callback);
        public static SourceSubscription ForFramework(FrameworkElement source, EventHandler handler,
            EventHandler<WclDataContextChangedEventArgs> dataContextHandler) => new(source, handler, dataContextHandler);

        public void Attach()
        {
            try
            {
                if (_notifying is not null && _propertyHandler is not null)
                {
                    lock (_propertyGate) _propertyAttaching = true;
                    _propertyAttachAttempted = true;
                    _notifying.PropertyChanged += _propertyHandler;
                    bool refreshAfterAttach;
                    bool detachAfterAttach;
                    lock (_propertyGate)
                    {
                        _propertyAttaching = false;
                        refreshAfterAttach = _notificationDuringAttach;
                        _notificationDuringAttach = false;
                    }
                    lock (_lifecycleGate) detachAfterAttach = _subscriptionDisposed;
                    if (detachAfterAttach)
                    {
                        // Dispose may have attempted removal while the custom add
                        // accessor was still running. This is the post-add removal;
                        // clear the attempt first so a later Dispose cannot remove
                        // the same handler a second time.
                        _propertyAttachAttempted = false;
                        try { _notifying.PropertyChanged -= _propertyHandler; } catch { }
                        return;
                    }
                    if (refreshAfterAttach)
                        _propertyCallback?.Invoke(new PropertyChangedEventArgs(string.Empty));
                }
                if (_framework is not null && _stateHandler is not null)
                {
                    _stateAttachAttempted = true;
                    _framework.StateChanged += _stateHandler;
                }
                if (_framework is not null && _dataContextHandler is not null)
                {
                    _dataContextAttachAttempted = true;
                    _framework.DataContextChanged += _dataContextHandler;
                }
            }
            catch
            {
                lock (_propertyGate)
                {
                    _propertyAttaching = false;
                    _notificationDuringAttach = false;
                }
                // An event accessor may attach and then throw. Best-effort removal
                // of every attempted add handles both ordinary and partial failures.
                Dispose();
                throw;
            }
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
        {
            lock (_propertyGate)
            {
                if (_propertyAttaching)
                {
                    _notificationDuringAttach = true;
                    return;
                }
            }

            // A custom remove accessor may throw and leave this delegate physically
            // attached. Once this subscription is disposed it must become inert, just
            // like an old attachment token, even while the owning binding stays active.
            lock (_lifecycleGate)
            {
                if (_subscriptionDisposed) return;
            }

            _propertyCallback?.Invoke(args);
        }

        public void Dispose()
        {
            lock (_lifecycleGate) _subscriptionDisposed = true;
            if (_propertyAttachAttempted && _notifying is not null && _propertyHandler is not null)
            {
                _propertyAttachAttempted = false;
                try { _notifying.PropertyChanged -= _propertyHandler; } catch { }
            }
            if (_stateAttachAttempted && _framework is not null && _stateHandler is not null)
            {
                _stateAttachAttempted = false;
                try { _framework.StateChanged -= _stateHandler; } catch { }
            }
            if (_dataContextAttachAttempted && _framework is not null && _dataContextHandler is not null)
            {
                _dataContextAttachAttempted = false;
                try { _framework.DataContextChanged -= _dataContextHandler; } catch { }
            }
        }
    }
}
