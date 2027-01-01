using Avalonia.Media;
using Tmds.DBus.Protocol;

namespace Wcl.Theme;

/// <summary>
/// Reads the optional system accent color from the XDG Desktop Portal Settings interface.
/// The portal is read-only and may be absent or may not expose an accent color.
/// </summary>
public sealed class WclSystemAccentColorProvider : IDisposable
{
    private const string PortalService = "org.freedesktop.portal.Desktop";
    private const string PortalPath = "/org/freedesktop/portal/desktop";
    private const string PortalInterface = "org.freedesktop.portal.Settings";
    private const string AppearanceNamespace = "org.freedesktop.appearance";
    private const string AccentColorKey = "accent-color";

    private readonly DBusConnection _connection;
    private IDisposable? _signalSubscription;
    private int _signalGeneration;
    private int _disposed;

    private WclSystemAccentColorProvider(DBusConnection connection) => _connection = connection;

    /// <summary>Gets the last accent color read from the portal, or null when unset/unsupported.</summary>
    public Color? CurrentAccentColor { get; private set; }

    /// <summary>Raised when the portal reports a new accent color. A null value means unset.</summary>
    public event Action<Color?>? AccentColorChanged;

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

            var generation = Volatile.Read(ref provider._signalGeneration);
            var initialColor = await provider.ReadAccentColorAsync(timeout.Token).ConfigureAwait(false);
            if (generation == Volatile.Read(ref provider._signalGeneration))
                provider.PublishAccentColor(initialColor);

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

    private async Task<Color?> ReadAccentColorAsync(CancellationToken cancellationToken)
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
            writer.WriteString(AccentColorKey);
            message = writer.CreateMessage();
        }

        var value = await _connection.CallMethodAsync(
            message,
            static (Message message, object? _) => message.GetBodyReader().ReadVariantValue())
            .WaitAsync(cancellationToken)
            .ConfigureAwait(false);

        return TryReadAccentColor(value);
    }

    private void OnSettingChanged(Notification<PortalSettingChange> notification)
    {
        if (!notification.HasValue || Volatile.Read(ref _disposed) != 0)
            return;

        var change = notification.Value;
        if (!string.Equals(change.Namespace, AppearanceNamespace, StringComparison.Ordinal) ||
            !string.Equals(change.Key, AccentColorKey, StringComparison.Ordinal) ||
            Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Interlocked.Increment(ref _signalGeneration);
        PublishAccentColor(TryReadAccentColor(change.Value));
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
