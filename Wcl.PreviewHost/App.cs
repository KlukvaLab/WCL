using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Wcl.Avalonia;
using Wcl.Parser;
using Wcl.Theme;

namespace Wcl.PreviewHost;

internal sealed class App : Application
{
    public static string XamlPath { get; set; } = string.Empty;
    public static WclThemeVariant Theme { get; set; } = WclThemeVariant.Light;
    public static PreviewSessionLog? SessionLog { get; set; }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        WclTheme.Apply(this, Theme);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += (_, eventArgs) =>
            SessionLog?.Write("FATAL", "Unhandled exception on the Avalonia UI dispatcher. The host is not marking it handled.", eventArgs.Exception);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                SessionLog?.Write("INFO", $"Loading XAML: {XamlPath}");
                var document = WclXamlParser.ParseFile(XamlPath);
                desktop.MainWindow = new WclAvaloniaBuilder(
                        new PreviewEventHandlerResolver(), diagnosticSink: SessionLog)
                    .BuildRuntimeWindow(document);
            }
            catch (Exception exception)
            {
                ReportStartupFailure(exception);
                desktop.MainWindow = CreateStartupErrorWindow(exception);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ReportStartupFailure(Exception exception)
    {
        SessionLog?.Write("FATAL", $"WCL Preview startup failed for '{XamlPath}'.", exception);
        Console.Error.WriteLine($"WCL Preview startup failed for '{XamlPath}':");
        Console.Error.WriteLine(exception);
    }

    private static Window CreateStartupErrorWindow(Exception exception)
    {
        var message = exception is FileNotFoundException
            ? $"The XAML file could not be found:\n{XamlPath}"
            : exception.Message;

        return new Window
        {
            Title = "WCL Preview — startup error",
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
                        Text = "Unable to open XAML preview",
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
                        Text = "Detailed exception information was written to stderr.",
                        Opacity = 0.7,
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            }
        };
    }
}
