using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Wcl.Avalonia;
using Wcl.IR;
using Wcl.Parser;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

[Collection(AvaloniaHeadlessCollection.Name)]
public sealed class WclAvaloniaBindingCleanupTests
{
    public WclAvaloniaBindingCleanupTests(AvaloniaHeadlessFixture fixture) => _ = fixture;

    [Fact]
    public void ClosingRuntimeWindowDisposesSourceBindings()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding Value}" />
            </Window>
            """;
        var source = new ObservableModel("before close");
        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), source);
        var text = Assert.IsType<TextBlock>(window.Content);

        Assert.Equal("before close", text.Text);
        Assert.Equal(1, source.ActiveSubscriptions);
        source.Value = "live update";
        Assert.Equal("live update", text.Text);

        window.Close();
        Assert.Equal(0, source.ActiveSubscriptions);
        source.Value = "after close";
        Assert.Equal("live update", text.Text);
    }

    [Fact]
    public void ClosingRuntimeWindowDetachesNativeAndPresenterSubscriptions()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <StackPanel>
                    <Button Content="press" Click="OnPress">
                        <Button.Flyout><MenuFlyoutItem Text="action" Click="OnMenu" /></Button.Flyout>
                    </Button>
                    <TextBox Text="initial" />
                </StackPanel>
            </Window>
            """;
        var resolver = new RecordingRuntimeEventResolver();
        var window = new WclAvaloniaBuilder(resolver).BuildRuntimeWindow(WclXamlParser.Parse(xaml));
        var presenter = Assert.IsType<WclAvaloniaPresenter>(window.Content);
        var runtimeRoot = Assert.IsType<WclStackPanel>(presenter.RuntimeRoot);
        var runtimeButton = Assert.IsAssignableFrom<WclButton>(runtimeRoot.VisualChildren[0]);
        var runtimeText = Assert.IsAssignableFrom<WclTextBox>(runtimeRoot.VisualChildren[1]);
        var nativeButton = Assert.IsType<Wcl.Controls.WclButton>(
            Assert.IsAssignableFrom<IWclAvaloniaRuntimeControl>(runtimeButton).NativeControl);
        var nativeText = Assert.IsType<Wcl.Controls.WclTextBox>(
            Assert.IsAssignableFrom<IWclAvaloniaRuntimeControl>(runtimeText).NativeControl);
        var menuFlyout = Assert.IsType<Flyout>(nativeButton.Flyout);
        var menuPanel = Assert.IsType<StackPanel>(menuFlyout.Content);
        var menuItem = Assert.IsAssignableFrom<MenuItem>(Assert.Single(menuPanel.Children));
        Assert.NotNull(nativeButton.Flyout);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            nativeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            runtimeButton.RaiseClick();
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(3, resolver.InvocationCount);

            runtimeRoot.Opacity = 0.65;
            Assert.Equal(0.65, presenter.Opacity);

            window.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.Null(nativeButton.Flyout);
            menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Equal(3, resolver.InvocationCount);

            nativeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            runtimeButton.RaiseClick();
            Assert.Equal(3, resolver.InvocationCount);

            nativeText.Text = "native after close";
            Assert.Equal("initial", runtimeText.Text);

            runtimeText.Text = "runtime after close";
            Assert.Equal("native after close", nativeText.Text);

            runtimeRoot.Opacity = 0.25;
            Assert.Equal(0.65, presenter.Opacity);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void ClosingRuntimeWindowCancelsPendingWorkerBindingUpdate()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding Value}" />
            </Window>
            """;
        var source = new ObservableModel("before close");
        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), source);
        var text = Assert.IsType<TextBlock>(window.Content);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("before close", text.Text);
            Assert.Equal(1, source.ActiveSubscriptions);

            Exception? workerError = null;
            var worker = new Thread(() =>
            {
                try { source.Value = "queued update"; }
                catch (Exception exception) { workerError = exception; }
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The model notification worker did not finish.");
            Assert.Null(workerError);
            Assert.Equal("before close", text.Text);

            window.Close();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("before close", text.Text);
            Assert.Equal(0, source.ActiveSubscriptions);
        }
        finally
        {
            if (window.IsVisible) window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Fact]
    public void WorkerPropertyNotificationUpdatesBoundNativeControlOnAvaloniaUiThread()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <TextBlock Text="{Binding Value}" />
            </Window>
            """;
        var source = new ObservableModel("before worker update");
        var window = new WclAvaloniaBuilder().BuildRuntimeWindow(WclXamlParser.Parse(xaml), source);
        var text = Assert.IsType<TextBlock>(window.Content);
        var ownerThreadId = Environment.CurrentManagedThreadId;
        Exception? workerError = null;

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("before worker update", text.Text);
            Assert.Equal(1, source.ActiveSubscriptions);

            var worker = new Thread(() =>
            {
                try { source.Value = "after worker update"; }
                catch (Exception exception) { workerError = exception; }
            });
            worker.Start();
            Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The model notification worker did not finish.");

            Assert.Null(workerError);
            Assert.Equal("before worker update", text.Text);

            Dispatcher.UIThread.RunJobs();

            Assert.Equal("after worker update", text.Text);
            Assert.Equal(ownerThreadId, Environment.CurrentManagedThreadId);
            Assert.Equal(1, source.ActiveSubscriptions);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(0, source.ActiveSubscriptions);
    }

    private sealed class ObservableModel(string value) : INotifyPropertyChanged
    {
        private string _value = value;
        private PropertyChangedEventHandler? _propertyChanged;

        public int ActiveSubscriptions { get; private set; }

        public string Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _propertyChanged += value;
                ActiveSubscriptions++;
            }
            remove
            {
                _propertyChanged -= value;
                ActiveSubscriptions--;
            }
        }
    }
    private sealed class RecordingRuntimeEventResolver : IWclEventHandlerResolver
    {
        public int InvocationCount { get; private set; }

        public EventHandler<RoutedEventArgs> ResolveClick(string handlerName, WclElement source) =>
            (_, _) => InvocationCount++;
    }

}
