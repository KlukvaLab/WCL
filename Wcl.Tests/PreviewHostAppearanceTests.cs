using Avalonia.Threading;
using Avalonia.Themes.Fluent;
using Wcl.PreviewHost;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class PreviewHostAppearanceTests
{
    public PreviewHostAppearanceTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void PortalContrastChangesUpdateTheLivePreviewOnTheUiDispatcher()
    {
        var previousForceHighContrast = App.ForceHighContrast;
        App.ForceHighContrast = false;
        var application = new App();

        try
        {
            application.Initialize();
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            InvokeFromWorker(() => application.ApplySystemHighContrastPreference(true));
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));
            Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            InvokeFromWorker(() => application.ApplySystemHighContrastPreference(false));
            Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            InvokeFromWorker(() => application.ApplySystemHighContrastPreference(null));
            Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            App.ForceHighContrast = true;
            Wcl.Theme.WclTheme.SetHighContrast(application, true);
            InvokeFromWorker(() => application.ApplySystemHighContrastPreference(false));
            Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            App.ForceHighContrast = false;
            InvokeFromWorker(() => application.ApplySystemHighContrastPreference(false));
            App.ForceHighContrast = true;
            Dispatcher.UIThread.RunJobs();
            Assert.True(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            App.ForceHighContrast = false;
            application.ApplySystemHighContrastPreference(false);
            Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));

            application.ApplySystemHighContrastPreference(true);
            application.StopSystemAccentMonitoring();
            Dispatcher.UIThread.RunJobs();
            Assert.False(Assert.IsType<bool>(application.Resources["Wcl.HighContrast"]));
        }
        finally
        {
            application.StopSystemAccentMonitoring();
            application.Styles.Clear();
            App.ForceHighContrast = previousForceHighContrast;
        }
    }

    private static void InvokeFromWorker(Action callback)
    {
        Exception? failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                callback();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        worker.Start();
        worker.Join();
        if (failure is not null)
            throw new InvalidOperationException("The simulated portal callback failed.", failure);
    }
}
