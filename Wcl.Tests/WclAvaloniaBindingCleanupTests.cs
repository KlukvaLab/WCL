using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Threading;
using Wcl.Avalonia;
using Wcl.Parser;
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
}
