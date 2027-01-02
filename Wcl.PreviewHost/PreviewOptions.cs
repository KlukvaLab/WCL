using Wcl.Theme;

namespace Wcl.PreviewHost;

internal sealed record PreviewOptions(string XamlPath, WclThemeVariant Theme, bool AllowDocumentEvents, bool ForceHighContrast, bool LayoutTrace, bool DemoData)
{
    public static PreviewOptions Parse(IReadOnlyList<string> args)
    {
        string? path = null;
        var theme = WclThemeVariant.Light;
        var allowDocumentEvents = false;
        var forceHighContrast = false;
        var layoutTrace = false;
        var demoData = false;

        for (var index = 0; index < args.Count; index++)
        {
            switch (args[index])
            {
                case "--xaml":
                    if (++index >= args.Count)
                        throw new ArgumentException("Expected a file path after --xaml.");
                    path = args[index];
                    break;

                case "--allow-document-events":
                    allowDocumentEvents = true;
                    break;

                case "--high-contrast":
                    forceHighContrast = true;
                    break;

                case "--layout-trace":
                    layoutTrace = true;
                    break;

                case "--demo-data":
                    demoData = true;
                    break;

                case "--theme":
                    if (++index >= args.Count)
                        throw new ArgumentException("Expected light or dark after --theme.");
                    theme = args[index].ToLowerInvariant() switch
                    {
                        "light" => WclThemeVariant.Light,
                        "dark" => WclThemeVariant.Dark,
                        _ => throw new ArgumentException("Theme must be either light or dark.")
                    };
                    break;

                case "--help":
                case "-h":
                    throw new ArgumentException(
                        "Usage: Wcl.PreviewHost [--xaml file.xaml] [--theme light|dark] [--allow-document-events] [--high-contrast] [--layout-trace] [--demo-data]");

                default:
                    if (args[index].StartsWith("-", StringComparison.Ordinal))
                        throw new ArgumentException($"Unknown option '{args[index]}'.");
                    if (path is not null)
                        throw new ArgumentException("Specify only one XAML file.");
                    path = args[index];
                    break;
            }
        }

        path ??= Path.Combine(AppContext.BaseDirectory, "Samples", "Hello.xaml");
        var fullPath = Path.GetFullPath(path);
        if (demoData && (allowDocumentEvents ||
            !string.Equals(Path.GetFileName(fullPath), "XephyrVisualBench.xaml", StringComparison.Ordinal)))
        {
            throw new ArgumentException("--demo-data is limited to the built-in XephyrVisualBench.xaml sample and cannot enable document events.");
        }

        return new PreviewOptions(fullPath, theme, allowDocumentEvents, forceHighContrast, layoutTrace, demoData);
    }
}
