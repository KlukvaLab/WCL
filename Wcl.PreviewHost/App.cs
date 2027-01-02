using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Wcl.Render;
using Wcl.Parser;
using Wcl.Theme;
using WclLayoutDiagnosticMode = Wcl.Runtime.WclLayoutDiagnosticMode;

namespace Wcl.PreviewHost;

internal sealed class App : Application
{
    public static string XamlPath { get; set; } = string.Empty;
    public static WclThemeVariant Theme { get; set; } = WclThemeVariant.Light;
    public static bool AllowDocumentEvents { get; set; }
    public static bool ForceHighContrast { get; set; }
    public static bool LayoutTrace { get; set; }
    public static bool DemoData { get; set; }
    public static PreviewSessionLog? SessionLog { get; set; }
    private readonly PreviewHostFailureState _failureState = new();
    private readonly CancellationTokenSource _accentLifetime = new();
    private WclSystemAccentColorProvider? _systemAccentProvider;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        WclTheme.Apply(this, Theme);
        if (ForceHighContrast)
            WclTheme.SetHighContrast(this, true);
        LogThemePaletteState("after application initialization");
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += (_, eventArgs) =>
        {
            if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
                return;

            if (!_failureState.TryEnterFatal())
            {
                eventArgs.Handled = true;
                return;
            }

            SessionLog?.Write("FATAL", "Preview session entered the fatal state after an unhandled UI callback exception.", eventArgs.Exception);
            Console.Error.WriteLine($"WCL Preview entered fatal state: {eventArgs.Exception}");

            // Stop executing the potentially inconsistent Runtime tree. Mark the exception
            // handled before attempting UI replacement; if replacement itself fails, shut down.
            eventArgs.Handled = true;
            try
            {
                var previousWindow = desktop.MainWindow;
                var fatalWindow = CreateFatalErrorWindow();
                desktop.MainWindow = fatalWindow;
                fatalWindow.Show();
                previousWindow?.Close();
            }
            catch (Exception transitionError)
            {
                SessionLog?.Write("FATAL", "Could not display the fatal error window; shutting down PreviewHost.", transitionError);
                try { desktop.Shutdown(1); }
                catch (Exception shutdownError)
                {
                    SessionLog?.Write("FATAL", "PreviewHost shutdown after fatal UI failure also failed.", shutdownError);
                }
            }
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Exit += (_, _) =>
            {
                _failureState.TryStop();
                StopSystemAccentMonitoring();
            };
            try
            {
                SessionLog?.Write("INFO", $"Loading XAML: {XamlPath}");
                var document = WclXamlParser.ParseFile(XamlPath);
                if (DemoData && AllowDocumentEvents)
                    throw new ArgumentException("--demo-data cannot be combined with --allow-document-events.");

                var previewDataContext = DemoData ? new XephyrVisualBenchDataContext() : null;
                if (DemoData)
                    SessionLog?.Write("INFO", "Using the fixed Xephyr visual-bench data model with the restricted binding allow-list.");

                desktop.MainWindow = BuildPreviewWindow(
                    document, Theme, AllowDocumentEvents, SessionLog, previewDataContext);
                _ = PreviewLayoutInspector.Attach(desktop.MainWindow);
                _failureState.TryMarkRunning();
                _ = StartSystemAccentMonitoringAsync();
            }
            catch (Exception exception)
            {
                ReportStartupFailure(exception);
                desktop.MainWindow = CreateStartupErrorWindow(exception);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartSystemAccentMonitoringAsync()
    {
        try
        {
            var provider = await WclSystemAccentColorProvider.TryConnectAsync(_accentLifetime.Token);
            if (provider is null || _accentLifetime.IsCancellationRequested)
            {
                provider?.Dispose();
                SessionLog?.Write("INFO", "System accent portal is unavailable; using the built-in WCL accent.");
                return;
            }

            _systemAccentProvider = provider;
            provider.AccentColorChanged += ApplySystemAccent;
            WclTheme.SetAccentColor(this, provider.CurrentAccentColor);
            LogThemePaletteState("after initial system accent");
            SessionLog?.Write("INFO", provider.CurrentAccentColor is null
                ? "System accent portal has no accent-color value; using the built-in WCL accent."
                : $"Using system accent color {provider.CurrentAccentColor.Value} from the XDG Desktop Portal.");

            if (ForceHighContrast)
            {
                SessionLog?.Write("INFO", "High-contrast mode is forced by the PreviewHost --high-contrast option.");
            }
            else
            {
                provider.HighContrastPreferenceChanged += ApplySystemHighContrastPreference;
                var highContrast = provider.CurrentHighContrastPreference == true;
                WclTheme.SetHighContrast(this, highContrast);
                SessionLog?.Write("INFO", $"XDG Desktop Portal contrast preference: {(highContrast ? "higher contrast" : "no higher-contrast preference")}.");
            }
        }
        catch (OperationCanceledException) when (_accentLifetime.IsCancellationRequested)
        {
            // Normal PreviewHost shutdown while the portal connection is starting.
        }
        catch (Exception exception)
        {
            SessionLog?.Write("WARN", "Could not initialize the system accent portal; using the built-in WCL accent.", exception);
        }
    }

    private void LogThemePaletteState(string stage)
    {
        var highContrast = Resources["Wcl.HighContrast"];
        var selection = (SolidColorBrush)Resources["Wcl.Selection"]!;
        var selectionForeground = (SolidColorBrush)Resources["Wcl.SelectionForeground"]!;
        SessionLog?.Write(
            "INFO",
            $"WCL palette {stage}: HighContrast={highContrast}; Selection={selection.Color}; SelectionForeground={selectionForeground.Color}.");
    }

    internal void ApplySystemHighContrastPreference(bool? preference)
    {
        if (ForceHighContrast || _accentLifetime.IsCancellationRequested)
            return;

        Dispatcher.UIThread.Post(() =>
        {
            if (_accentLifetime.IsCancellationRequested || ForceHighContrast)
                return;

            WclTheme.SetHighContrast(this, preference == true);
            LogThemePaletteState("after portal contrast update");
        });
    }

    internal void StopSystemAccentMonitoring()
    {
        _accentLifetime.Cancel();
        _systemAccentProvider?.Dispose();
        _systemAccentProvider = null;
    }

    private void ApplySystemAccent(Avalonia.Media.Color? color)
    {
        if (_accentLifetime.IsCancellationRequested)
            return;

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (!_accentLifetime.IsCancellationRequested)
                WclTheme.SetAccentColor(this, color);
        });
    }

    internal static Window BuildPreviewWindow(
        Wcl.IR.WclDocument document,
        WclThemeVariant theme,
        bool allowDocumentEvents,
        Wcl.Runtime.IWclRuntimeDiagnosticSink? diagnosticSink = null,
        object? previewDataContext = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!Enum.IsDefined(theme))
            throw new ArgumentOutOfRangeException(nameof(theme));

        var runtimeTheme = theme == WclThemeVariant.Dark
            ? Wcl.Runtime.WclTheme.Dark
            : Wcl.Runtime.WclTheme.Light;

        if (!allowDocumentEvents)
        {
            if (previewDataContext is null)
            {
                return new WclRenderBuilder(
                        diagnosticSink: diagnosticSink,
                        layoutDiagnosticMode: LayoutTrace ? WclLayoutDiagnosticMode.Trace : WclLayoutDiagnosticMode.FailuresOnly)
                    .BuildUntrustedRuntimeWindow(document, runtimeTheme, diagnosticSink);
            }

            var demoWindow = new WclRenderBuilder(
                    eventHandlerResolver: null,
                    applicationResources: null,
                    allowDocumentEvents: false,
                    restrictBindingProperties: true,
                    diagnosticSink: diagnosticSink,
                    layoutDiagnosticMode: LayoutTrace ? WclLayoutDiagnosticMode.Trace : WclLayoutDiagnosticMode.FailuresOnly)
                .BuildRuntimeWindow(document, dataContext: previewDataContext, applicationTheme: runtimeTheme);
            demoWindow.Opened += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                var pageScrollViewer = demoWindow.GetVisualDescendants()
                    .OfType<ScrollViewer>()
                    .FirstOrDefault(viewer => viewer.Name == "BenchScrollViewer");
                if (pageScrollViewer is not null)
                    pageScrollViewer.Offset = new Vector(0, 0);
            });
            return demoWindow;
        }

        if (previewDataContext is not null)
            throw new ArgumentException("A PreviewHost DataContext is only supported with document events disabled.", nameof(previewDataContext));

        // The opt-in only enables PreviewHost's fixed, allowlisted demo resolver.
        // Binding access remains restricted and no application DataContext is supplied.
        // The explicit demo opt-in exposes only WCL's public typography and spacing tokens.
        // It does not expose an application DataContext, services or private resource dictionaries.
        var window = new WclRenderBuilder(
                applicationResources: WclTheme.RuntimeResources,
                eventHandlerResolver: new PreviewEventHandlerResolver(),
                allowDocumentEvents: true,
                restrictBindingProperties: true,
                diagnosticSink: diagnosticSink,
                layoutDiagnosticMode: LayoutTrace ? WclLayoutDiagnosticMode.Trace : WclLayoutDiagnosticMode.FailuresOnly)
            .BuildRuntimeWindow(document, dataContext: null, applicationTheme: runtimeTheme);
        window.Opened += (_, _) => Dispatcher.UIThread.Post(() => AttachThemeGalleryFontSelector(window));
        return window;
    }

    private static void AttachThemeGalleryFontSelector(Window window)
    {
        var selector = window.GetVisualDescendants()
            .OfType<ComboBox>()
            .FirstOrDefault(comboBox => comboBox.Name == "FontFamilySelector");
        if (selector is null)
            return;

        var primaryAction = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Name == "PrimaryAction");
        if (primaryAction is not null)
            ToolTip.SetTip(primaryAction, "Example tooltip styled by WCL.");

        EventHandler<SelectionChangedEventArgs> handler = (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (Application.Current is not { } application)
                    return;

                // Avalonia can raise SelectionChanged before SelectedItem has finished
                // propagating through the selector. Read the settled item on the next UI
                // turn and resolve by its label so reordering the gallery choices is safe.
                var selectedLabel = (selector.SelectedItem as ComboBoxItem)?.Content?.ToString();
                var useAutomaticFallback = selectedLabel == "WCL automatic fallback";
                string? familyName = selectedLabel switch
                {
                    "Segoe UI Variable" => "Segoe UI Variable",
                    "Segoe UI" => "Segoe UI",
                    "Source Sans 3" => "Source Sans 3",
                    "Open Sans" => "Open Sans",
                    "Noto Sans" => "Noto Sans",
                    "Inter" => "Inter",
                    "IBM Plex Sans" => "IBM Plex Sans",
                    "Pixelify Sans" => "Pixelify Sans",
                    _ => null
                };

                // Do not change the process theme if a different XAML document happens
                // to reuse this control name with an unrelated list of choices.
                if (!useAutomaticFallback && familyName is null)
                    return;

                WclTheme.SetFontFamily(
                    application,
                    useAutomaticFallback ? null : FontFamily.Parse(familyName!));
            });
        selector.SelectionChanged += handler;
        window.Closed += (_, _) => selector.SelectionChanged -= handler;
    }

    private static void ReportStartupFailure(Exception exception)
    {
        SessionLog?.Write("FATAL", $"WCL Preview startup failed for '{XamlPath}'.", exception);
        Console.Error.WriteLine($"WCL Preview startup failed for '{XamlPath}':");
        Console.Error.WriteLine(exception);
    }

    internal static Window CreateFatalErrorWindow()
    {
        return CreateErrorWindow(
            "Preview stopped after a runtime error",
            "The preview was stopped because an unhandled UI callback failed. The current UI state may be inconsistent. Close this window and restart the preview.");
    }

    internal static Window CreateStartupErrorWindow(Exception exception)
    {
        var message = exception is FileNotFoundException
            ? $"The XAML file could not be found:\n{XamlPath}"
            : exception.Message;

        return CreateErrorWindow("Unable to open XAML preview", message);
    }

    private static Window CreateErrorWindow(string title, string message)
    {
        return new Window
        {
            Title = $"WCL Preview — {title}",
            Width = 620,
            Height = 320,
            MinWidth = 420,
            MinHeight = 220,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new Thickness(28),
                Spacing = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        FontSize = 22,
                        FontWeight = FontWeight.SemiBold,
                        TextWrapping = TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = message,
                        FontSize = 14,
                        TextWrapping = TextWrapping.Wrap
                    },
                    new TextBlock
                    {
                        Text = $"Details: {SessionLog?.Path ?? "stderr"}",
                        Opacity = 0.7,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            }
        };
    }
}
