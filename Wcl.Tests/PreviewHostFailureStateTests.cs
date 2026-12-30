using Wcl.PreviewHost;
using Xunit;

namespace Wcl.Tests;

public sealed class PreviewHostFailureStateTests
{
    [Fact]
    public void StateMovesFromStartingToRunning()
    {
        var state = new PreviewHostFailureState();

        Assert.Equal(PreviewHostState.Starting, state.State);
        Assert.True(state.TryMarkRunning());
        Assert.Equal(PreviewHostState.Running, state.State);
        Assert.False(state.TryMarkRunning());
    }

    [Fact]
    public void FatalTransitionIsOneWayAndRejectsFurtherRunningTransition()
    {
        var state = new PreviewHostFailureState();
        Assert.True(state.TryMarkRunning());

        Assert.True(state.TryEnterFatal());
        Assert.Equal(PreviewHostState.Fatal, state.State);
        Assert.False(state.TryEnterFatal());
        Assert.False(state.TryMarkRunning());
    }

    [Fact]
    public void StopIsTerminalAndIdempotent()
    {
        var state = new PreviewHostFailureState();

        Assert.True(state.TryStop());
        Assert.Equal(PreviewHostState.Stopped, state.State);
        Assert.False(state.TryStop());
        Assert.False(state.TryEnterFatal());
        Assert.False(state.TryMarkRunning());
    }

    [Fact]
    public async Task ConcurrentFatalTransitionsHaveExactlyOneWinner()
    {
        var state = new PreviewHostFailureState();
        state.TryMarkRunning();
        var results = await Task.WhenAll(Enumerable.Range(0, 32)
            .Select(_ => Task.Run(state.TryEnterFatal)));

        Assert.Single(results, result => result);
        Assert.Equal(PreviewHostState.Fatal, state.State);
    }
}
