using Avalonia.Controls;
using Wcl.PreviewHost;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class PreviewHostErrorWindowTests
{
    public PreviewHostErrorWindowTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void StartupErrorWindowShowsMissingXamlPath()
    {
        App.XamlPath = "/tmp/missing-preview.xaml";

        var window = App.CreateStartupErrorWindow(new FileNotFoundException());

        Assert.Contains("Unable to open XAML preview", window.Title, StringComparison.Ordinal);
        var panel = Assert.IsType<StackPanel>(window.Content);
        var message = Assert.IsType<TextBlock>(panel.Children[1]);
        Assert.Contains(App.XamlPath, message.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupErrorWindowDisplaysParserOrBuildFailureMessage()
    {
        const string message = "Property 'Width' has an invalid value.";

        var window = App.CreateStartupErrorWindow(new InvalidOperationException(message));

        var panel = Assert.IsType<StackPanel>(window.Content);
        Assert.Equal(message, Assert.IsType<TextBlock>(panel.Children[1]).Text);
    }

    [Fact]
    public void FatalErrorWindowExplainsThatPreviewMustBeRestarted()
    {
        var window = App.CreateFatalErrorWindow();

        Assert.Contains("Preview stopped", window.Title, StringComparison.Ordinal);
        var panel = Assert.IsType<StackPanel>(window.Content);
        var message = Assert.IsType<TextBlock>(panel.Children[1]);
        Assert.Contains("restart the preview", message.Text, StringComparison.Ordinal);
    }
}
