using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclTemplateBindingLifecycleTests
{
    [Fact]
    public void FailedLiveApplyDoesNotEscapeAndLaterUpdatesCanRecover()
    {
        var source = new WclControl();
        var target = new WclTextBlock();
        var shouldThrow = false;
        var applyCalls = 0;
        using var binding = WclTemplateBindingExpression.Bind(source, target,
            nameof(FrameworkElement.Opacity), value =>
            {
                applyCalls++;
                if (shouldThrow) throw new InvalidOperationException("live template apply failed");
                target.Opacity = Assert.IsType<double>(value);
            });

        source.Opacity = 0.25;
        Assert.Equal(0.25, target.Opacity);

        shouldThrow = true;
        var exception = Record.Exception(() => source.Opacity = 0.5);
        Assert.Null(exception);
        Assert.Equal(0.25, target.Opacity);

        shouldThrow = false;
        source.Opacity = 0.75;
        Assert.Equal(0.75, target.Opacity);
        Assert.Equal(4, applyCalls);

        binding.Dispose();
        source.Opacity = 0.9;
        Assert.Equal(4, applyCalls);
    }

    [Fact]
    public void BindRejectsSourceOwnedByAnotherThreadBeforeSubscribing()
    {
        WclControl? source = null;
        var creation = new Thread(() => source = new WclControl());
        creation.Start();
        Assert.True(creation.Join(TimeSpan.FromSeconds(5)));

        var target = new WclTextBlock();
        var applyCalls = 0;
        Assert.Throws<InvalidOperationException>(() =>
            WclTemplateBindingExpression.Bind(source!, target,
                nameof(FrameworkElement.Opacity), _ => applyCalls++));

        Assert.Equal(0, applyCalls);
    }

    [Fact]
    public void BindRejectsTargetOwnedByAnotherThreadBeforeSubscribing()
    {
        WclTextBlock? target = null;
        var creation = new Thread(() => target = new WclTextBlock());
        creation.Start();
        Assert.True(creation.Join(TimeSpan.FromSeconds(5)));

        var source = new WclControl();
        var applyCalls = 0;
        Assert.Throws<InvalidOperationException>(() =>
            WclTemplateBindingExpression.Bind(source, target!,
                nameof(FrameworkElement.Opacity), _ => applyCalls++));

        Assert.Equal(0, applyCalls);
    }

    [Fact]
    public void FailedCrossThreadDisposeLeavesTemplateBindingIntact()
    {
        var source = new WclControl();
        var target = new WclTextBlock();
        var observed = new List<double>();
        var binding = WclTemplateBindingExpression.Bind(source, target,
            nameof(FrameworkElement.Opacity), value =>
            {
                var opacity = Assert.IsType<double>(value);
                observed.Add(opacity);
                target.Opacity = opacity;
            });

        Exception? disposeError = null;
        var dispose = new Thread(() =>
        {
            try { binding.Dispose(); }
            catch (Exception exception) { disposeError = exception; }
        });
        dispose.Start();
        Assert.True(dispose.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(disposeError);
        source.Opacity = 0.5;
        Assert.Equal(0.5, target.Opacity);
        Assert.Equal(new[] { 1.0, 0.5 }, observed);

        binding.Dispose();
        source.Opacity = 0.75;
        Assert.Equal(0.5, target.Opacity);
        Assert.Equal(new[] { 1.0, 0.5 }, observed);
    }

    [Fact]
    public void DisposeBindingsDuringInitialApplyDisposesTemplateBindingBeforeItCanEscape()
    {
        var source = new WclControl();
        var target = new WclTextBlock();
        var applyCalls = 0;

        var binding = WclTemplateBindingExpression.Bind(source, target,
            nameof(FrameworkElement.Opacity), value =>
            {
                applyCalls++;
                target.Opacity = Assert.IsType<double>(value);
                target.DisposeBindings();
            });

        Assert.Equal(1, applyCalls);
        source.Opacity = 0.5;
        Assert.Equal(1, applyCalls);
        Assert.Equal(1.0, target.Opacity);
        binding.Dispose();
    }

    [Fact]
    public void FailedInitialApplyDetachesSourceStateSubscription()
    {
        var source = new WclControl();
        var target = new WclTextBlock();
        var applyCalls = 0;

        var exception = Record.Exception(() =>
            WclTemplateBindingExpression.Bind(source, target, nameof(FrameworkElement.Opacity), _ =>
            {
                applyCalls++;
                throw new InvalidOperationException("initial template apply failed");
            }));

        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(1, applyCalls);

        var sourceChange = Record.Exception(() => source.Opacity = 0.5);

        Assert.Null(sourceChange);
        Assert.Equal(1, applyCalls);
    }
}
