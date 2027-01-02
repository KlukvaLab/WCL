using Avalonia.Media;
using Tmds.DBus.Protocol;

namespace Wcl.Theme;

/// <summary>
/// Reads the optional system accent color and contrast preference from the XDG Desktop Portal Settings interface.
/// The portal is read-only; individual appearance keys may be absent on older backends.
/// </summary>
public sealed class WclSystemAccentColorProvider : IDisposable
{
    private const string PortalService = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string PortalInterface = "org.freedesktop.portal.Settings";
    private const string AppearanceNamespace = "org.freedesktop.appearance";
    private const string AccentColorKey = "accent-color";
    private const string ContrastKey = "contrast";

    private readonly DBusConnection _connection;
    private IDisposable? _signalSubscription;
    private int _accentSignalGeneration;
    private int _contrastSignalGeneration;
    private int _disposed;

    private WclSystemAccentColorProvider(DBusConnection connection) => _connection = connection;

    /// <summary>Gets the last accent color read from the portal, or null when unset/unsupported.</summary>
    public Color? CurrentAccentColor { get; private set; }

    /// <summary>Gets the host's high-contrast preference, or null when the portal does not expose it.</summary>
    public bool? CurrentHighContrastPreference { get; private set; }

    /// <summary>Raised when the portal reports a new accent color. A null value means unset.</summary>
    public event Action<Color?>? AccentColorChanged;

    /// <summary>Raised when the portal reports a new contrast preference. Null means unavailable.</summary>
    public event Action<bool?>? HighContrastPreferenceChanged;

    /// <summary>
    /// Connects to the user session bus, subscribes to portal setting changes, and reads the
    /// current value. Returns null when the session bus or Settings portal is unavailable.
    /// </summary>
    public static async Task<WclSystemAccentColorProvider?> TryConnectAsync(
        CancellationToken cancellationToken = default)
    {
        var address = DBusAddress.Session;
        if (string.IsNullOrWhiteSpace(address))
            return null;

        var connection = new DBusConnection(address);
        WclSystemAccentColorProvider? provider = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await connection.ConnectAsync().AsTask().WaitAsync(timeout.Token).ConfigureAwait(false);
            provider = new WclSystemAccentColorProvider(connection);
            provider._signalSubscription = await connection.WatchSignalAsync(
                sender: PortalService,
                path: PortalPath,
                @interface: PortalInterface,
                signal: "SettingChanged",
                reader: static (Message message, object? _) =>
                {
                    var body = message.GetBodyReader();
                    return new PortalSettingChange(
                        body.ReadString(),
                        body.ReadString(),
                        body.ReadVariantValue());
                },
                handler: provider.OnSettingChanged,
                synchronizationContext: null,
                flags: ObserverFlags.None,
                state: null).ConfigureAwait(false);

            var accentGeneration = Volatile.Read(ref provider._accentSignalGeneration);
            var initialColor = await provider.ReadAccentColorAsync(timeout.Token).ConfigureAwait(false);
            if (accentGeneration == Volatile.Read(ref provider._accentSignalGeneration))
                provider.PublishAccentColor(initialColor);

            var contrastGeneration = Volatile.Read(ref provider._contrastSignalGeneration);
            var initialContrast = await provider.ReadHighContrastPreferenceAsync(timeout.Token).ConfigureAwait(false);
            if (contrastGeneration == Volatile.Read(ref provider._contrastSignalGeneration))
                provider.PublishHighContrastPreference(initialContrast);

            return provider;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (provider is not null)
                provider.Dispose();
            else
                connection.Dispose();
            throw;
        }
        catch
        {
            if (provider is not null)
                provider.Dispose();
            else
                connection.Dispose();
            return null;
        }
    }

    /// <summary>Stops observing portal settings and releases the session-bus connection.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Interlocked.Exchange(ref _signalSubscription, null)?.Dispose();
        _connection.Dispose();
    }

    /// <summary>Validates an XDG portal sRGB triple and converts it to an opaque Avalonia color.</summary>
    public static bool TryCreateColor(double red, double green, double blue, out Color color)
    {
        if (!IsUnitInterval(red) || !IsUnitInterval(green) || !IsUnitInterval(blue))
        {
            color = default;
            return false;
        }

        color = Color.FromArgb(255, ToByte(red), ToByte(green), ToByte(blue));
        return true;
    }

    private Task<Color?> ReadAccentColorAsync(CancellationToken cancellationToken) =>
        ReadOptionalSettingAsync<Color?>(
            async token => TryReadAccentColor(await ReadPortalSettingAsync(AccentColorKey, token).ConfigureAwait(false)),
            fallback: null,
            cancellationToken);

    private Task<bool?> ReadHighContrastPreferenceAsync(CancellationToken cancellationToken) =>
        ReadOptionalSettingAsync<bool?>(
            async token => TryReadHighContrastPreference(await ReadPortalSettingAsync(ContrastKey, token).ConfigureAwait(false)),
            fallback: null,
            cancellationToken);

    /// <summary>
    /// Reads one independently optional portal key. A missing or malformed key falls back to
    /// null, but cancellation (including the shared connection timeout) always propagates.
    /// </summary>
    internal static async Task<T> ReadOptionalSettingAsync<T>(
        Func<CancellationToken, Task<T>> read,
        T fallback,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        try
        {
            return await read(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return fallback;
        }
    }

    private async Task<VariantValue> ReadPortalSettingAsync(
        string key,
        CancellationToken cancellationToken)
    {
        MessageBuffer message;
        using (var writer = _connection.GetMessageWriter())
        {
            writer.WriteMethodCallHeader(
                destination: PortalService,
                path: PortalPath,
                @interface: PortalInterface,
                signature: "ss",
                member: "Read");
            writer.WriteString(AppearanceNamespace);
            writer.WriteString(key);
            message = writer.CreateMessage();
        }

        return await _connection.CallMethodAsync(
            message,
            static (Message message, object? _) => message.GetBodyReader().ReadVariantValue())
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private void OnSettingChanged(Notification<PortalSettingChange> notification)
    {
        if (!notification.HasValue || Volatile.Read(ref _disposed) != 0)
            return;

        var change = notification.Value;
        if (!string.Equals(change.Namespace, AppearanceNamespace, StringComparison.Ordinal) ||
            Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        if (string.Equals(change.Key, AccentColorKey, StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _accentSignalGeneration);
            PublishAccentColor(TryReadAccentColor(change.Value));
        }
        else if (string.Equals(change.Key, ContrastKey, StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _contrastSignalGeneration);
            PublishHighContrastPreference(TryReadHighContrastPreference(change.Value));
        }
    }

    private void PublishAccentColor(Color? color)
    {
        if (Volatile.Read(ref _disposed) != 0 || CurrentAccentColor == color)
            return;

        CurrentAccentColor = color;
        var handlers = AccentColorChanged;
        if (handlers is null)
            return;

        foreach (Action<Color?> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(color);
            }
            catch
            {
                // A consumer callback must not disconnect the D-Bus signal observer.
            }
        }
    }

    private void PublishHighContrastPreference(bool? preference)
    {
        if (Volatile.Read(ref _disposed) != 0 || CurrentHighContrastPreference == preference)
            return;

        CurrentHighContrastPreference = preference;
        var handlers = HighContrastPreferenceChanged;
        if (handlers is null)
            return;

        foreach (Action<bool?> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(preference);
            }
            catch
            {
                // A consumer callback must not disconnect the D-Bus signal observer.
            }
        }
    }

    /// <summary>Maps the XDG contrast enum to its supported high-contrast preference.</summary>
    /// <remarks>Per the portal specification, unknown values are treated as no preference.</remarks>
    public static bool IsHighContrastPreference(uint value) => value == 1u;

    private static bool? TryReadHighContrastPreference(VariantValue value)
    {
        if (value.Type == VariantValueType.Variant)
            value = value.GetVariantValue();

        return value.Type == VariantValueType.UInt32
            ? IsHighContrastPreference(value.GetUInt32())
            : null;
    }

    private static Color? TryReadAccentColor(VariantValue value)
    {
        if (value.Type == VariantValueType.Variant)
            value = value.GetVariantValue();

        if (value.Type != VariantValueType.Struct || value.Count != 3)
            return null;

        var red = value.GetItem(0);
        var green = value.GetItem(1);
        var blue = value.GetItem(2);
        if (red.Type != VariantValueType.Double ||
            green.Type != VariantValueType.Double ||
            blue.Type != VariantValueType.Double ||
            !TryCreateColor(red.GetDouble(), green.GetDouble(), blue.GetDouble(), out var color))
        {
            return null;
        }

        return color;
    }

    private static bool IsUnitInterval(double value) =>
        double.IsFinite(value) && value is >= 0d and <= 1d;

    private static byte ToByte(double value) =>
        (byte)Math.Round(value * byte.MaxValue, MidpointRounding.AwayFromZero);

    private readonly record struct PortalSettingChange(string Namespace, string Key, VariantValue Value);
}
