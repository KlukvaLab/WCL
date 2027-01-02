using Avalonia;

namespace Wcl.PreviewHost;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        PreviewSessionLog? log = null;
        try
        {
            var options = PreviewOptions.Parse(args);
            log = PreviewSessionLog.Create();
            App.SessionLog = log;
            App.XamlPath = options.XamlPath;
            App.Theme = options.Theme;
            App.AllowDocumentEvents = options.AllowDocumentEvents;
            App.ForceHighContrast = options.ForceHighContrast;
            App.LayoutTrace = options.LayoutTrace;
            App.DemoData = options.DemoData;
            log.Write("INFO", options.LayoutTrace
                ? "Detailed WCL layout tracing is enabled. Expect high-volume Measure/Arrange/Grid records."
                : "WCL layout diagnostics mode: failures and suspicious results only.");
            AppDomain.CurrentDomain.UnhandledException += (_, eventArgs) =>
                log.Write("FATAL", $"Unhandled process exception (terminating: {eventArgs.IsTerminating}).", eventArgs.ExceptionObject as Exception);
            TaskScheduler.UnobservedTaskException += (_, eventArgs) =>
                log.Write("ERROR", "Unobserved task exception.", eventArgs.Exception);
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(Array.Empty<string>());
        }
        catch (ArgumentException exception)
        {
            Console.Error.WriteLine(exception.Message);
            log?.Write("ERROR", "Invalid command-line arguments.", exception);
            return 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Preview Host failed before the UI could start: {exception}");
            log?.Write("FATAL", "Preview Host failed before the UI could start.", exception);
            return 1;
        }
        finally
        {
            log?.Write("INFO", "Session ended.");
            log?.Dispose();
        }
    }

    private static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
