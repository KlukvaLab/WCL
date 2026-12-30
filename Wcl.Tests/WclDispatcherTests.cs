using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclDispatcherTests
{
    [Fact]
    public void InlineDispatcherExecutesPostedActionImmediately()
    {
        var dispatcher = WclInlineDispatcher.Instance;
        var invoked = false;

        Assert.True(dispatcher.CheckAccess());
        dispatcher.Post(() => invoked = true);

        Assert.True(invoked);
    }

    [Fact]
    public void InlineDispatcherRejectsNullAction()
    {
        Assert.Throws<ArgumentNullException>(() => WclInlineDispatcher.Instance.Post(null!));
    }

    [Fact]
    public void FakeDispatcherQueuesActionsUntilExplicitDrainAndPreservesOrder()
    {
        var dispatcher = new FakeDispatcher();
        var calls = new List<int>();

        dispatcher.Post(() => calls.Add(1));
        dispatcher.Post(() => calls.Add(2));

        Assert.Empty(calls);
        Assert.Equal(2, dispatcher.PendingCount);
        Assert.True(dispatcher.CheckAccess());

        dispatcher.Drain();

        Assert.Equal(new[] { 1, 2 }, calls);
        Assert.Equal(0, dispatcher.PendingCount);
    }

    [Fact]
    public void FakeDispatcherDrainExecutesOnlyActionsPresentAtStartOfDrain()
    {
        var dispatcher = new FakeDispatcher();
        var calls = new List<int>();
        dispatcher.Post(() =>
        {
            calls.Add(1);
            dispatcher.Post(() => calls.Add(3));
        });
        dispatcher.Post(() => calls.Add(2));

        dispatcher.Drain();

        Assert.Equal(new[] { 1, 2 }, calls);
        Assert.Equal(1, dispatcher.PendingCount);

        dispatcher.Drain();
        Assert.Equal(new[] { 1, 2, 3 }, calls);
    }

    private sealed class FakeDispatcher : IWclDispatcher
    {
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly Queue<Action> _pending = new();

        public int PendingCount => _pending.Count;

        public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;

        public void Post(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);
            _pending.Enqueue(action);
        }

        public void Drain()
        {
            Assert.True(CheckAccess());
            var count = _pending.Count;
            for (var index = 0; index < count; index++)
                _pending.Dequeue()();
        }
    }
}
