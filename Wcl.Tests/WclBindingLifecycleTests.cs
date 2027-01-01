using System.ComponentModel;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclBindingLifecycleTests
{
    [Fact]
    public void DisposeDetachesEveryObservableSegmentAndStopsUpdates()
    {
        var nested = new ObservableValue("first");
        var source = new ObservablePath(nested);
        var target = new WclTextBlock { DataContext = source };
        var applied = new List<string?>();
        var binding = WclBindingExpression.Bind(target, "Nested.Value", value =>
        {
            var text = value?.ToString();
            applied.Add(text);
            target.Text = text ?? string.Empty;
        });

        Assert.Equal("first", target.Text);
        Assert.Equal(1, source.ActiveSubscriptions);
        Assert.Equal(1, nested.ActiveSubscriptions);

        binding.Dispose();
        binding.Dispose();

        Assert.Equal(0, source.ActiveSubscriptions);
        Assert.Equal(0, nested.ActiveSubscriptions);
        nested.Value = "after-dispose";
        source.Nested = new ObservableValue("replacement");
        target.DataContext = new ObservablePath(new ObservableValue("new-context"));

        Assert.Equal("first", target.Text);
        Assert.Equal(new[] { "first" }, applied);
    }

    [Fact]
    public void BindingCreationAndDisposalRequireTheTargetOwnerThread()
    {
        var source = new ObservableValue("before");
        var target = new WclTextBlock { DataContext = source };
        WclBindingExpression? binding = null;
        Exception? creationError = null;
        var creationWorker = new Thread(() =>
        {
            try
            {
                binding = WclBindingExpression.Bind(target, "Value",
                    value => target.Text = value?.ToString() ?? string.Empty);
            }
            catch (Exception exception) { creationError = exception; }
        });
        creationWorker.Start();
        Assert.True(creationWorker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(creationError);
        Assert.Null(binding);
        Assert.Equal(0, source.ActiveSubscriptions);

        binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty);
        Exception? disposalError = null;
        var disposalWorker = new Thread(() =>
        {
            try { binding.Dispose(); }
            catch (Exception exception) { disposalError = exception; }
        });
        disposalWorker.Start();
        Assert.True(disposalWorker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(disposalError);
        Assert.Equal(1, source.ActiveSubscriptions);
        source.Value = "still-bound";
        Assert.Equal("still-bound", target.Text);
        binding.Dispose();
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void ElementNameBindingRejectsForeignNamescopeBeforeSubscribing()
    {
        var target = new WclTextBlock();
        WclNameScope? foreignScope = null;
        var creator = new Thread(() => foreignScope = new WclNameScope());
        creator.Start();
        Assert.True(creator.Join(TimeSpan.FromSeconds(5)));

        Assert.Throws<InvalidOperationException>(() =>
        {
            _ = WclBindingExpression.BindElementName(target, foreignScope!, "Source", "Value", _ => { });
        });
    }

    [Fact]
    public void SourcePropertyNotificationsAreDispatchedToTheRuntimeOwnerThread()
    {
        var dispatcher = new QueuedBindingDispatcher();
        var source = new ObservableValue("before");
        var target = new WclTextBlock { DataContext = source };
        var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        var worker = new Thread(() => source.Value = "after");
        worker.Start();
        worker.Join();

        Assert.Equal("before", target.Text);
        Assert.Equal(1, dispatcher.PendingCount);

        dispatcher.Drain();

        Assert.Equal("after", target.Text);
        binding.Dispose();
    }

    [Fact]
    public void WorkerNotificationsAreCoalescedAndRefreshFromEarliestChangedSegment()
    {
        var dispatcher = new QueuedBindingDispatcher();
        var nested = new ObservableValue("before");
        var source = new ObservablePath(nested);
        var target = new WclTextBlock { DataContext = source };
        var binding = WclBindingExpression.Bind(target, "Nested.Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        var firstWorker = new Thread(() => nested.Value = "first");
        firstWorker.Start();
        firstWorker.Join();
        var secondWorker = new Thread(() => source.Nested = new ObservableValue("latest"));
        secondWorker.Start();
        secondWorker.Join();

        Assert.Equal(1, dispatcher.PendingCount);
        Assert.Equal("before", target.Text);

        dispatcher.Drain();

        Assert.Equal("latest", target.Text);
        binding.Dispose();
    }

    [Fact]
    public void OwnerThreadRefreshInvalidatesQueuedWorkerNotification()
    {
        var dispatcher = new QueuedBindingDispatcher();
        var oldSource = new ObservableValue("old");
        var target = new WclTextBlock { DataContext = oldSource };
        var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        var worker = new Thread(() => oldSource.Value = "stale");
        worker.Start();
        worker.Join();
        target.DataContext = new ObservableValue("current");

        Assert.Equal("current", target.Text);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();
        Assert.Equal("current", target.Text);
        binding.Dispose();
    }

    [Fact]
    public void OwnerThreadPartialRefreshPreservesEarlierQueuedWorkerSegment()
    {
        var dispatcher = new OwnerThreadQueuedBindingDispatcher();
        var oldLeaf = new ObservableValue("old");
        var oldNode = new ObservablePath(oldLeaf);
        var root = new ObservableBindingRoot(oldNode);
        var target = new WclTextBlock { DataContext = root };
        using var binding = WclBindingExpression.Bind(target, "Node.Nested.Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        var replacementLeaf = new ObservableValue("replacement");
        var replacementNode = new ObservablePath(replacementLeaf);
        var worker = new Thread(() => root.Node = replacementNode);
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.PendingCount);

        // This notification comes from the old leaf on the owner thread. Its partial
        // refresh must also consume the queued root replacement, not keep oldNode bound.
        oldLeaf.Value = "owner-thread-change";
        Assert.Equal("replacement", target.Text);

        var finalLeaf = new ObservableValue("final");
        replacementNode.Nested = finalLeaf;
        Assert.Equal("final", target.Text);

        dispatcher.Drain();
        Assert.Equal("final", target.Text);
    }

    [Fact]
    public void BindingRecoversAfterIntermediateGetterFailureUsingRetainedSubscription()
    {
        var oldLeaf = new ObservableValue("initial");
        var oldNode = new ObservablePath(oldLeaf);
        var source = new ObservableBindingRoot(oldNode);
        var target = new WclTextBlock { DataContext = source };
        var diagnostics = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Node.Nested.Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "fallback", hasFallbackValue: true,
            diagnosticSink: diagnostics);

        source.ThrowOnNodeGet = true;
        source.NotifyNodeChanged();

        Assert.Equal("fallback", target.Text);
        Assert.Equal(1, source.ActiveSubscriptions);
        Assert.Equal(0, oldNode.ActiveSubscriptions);
        Assert.Equal(0, oldLeaf.ActiveSubscriptions);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingSourceReadFailed,
            Assert.Single(diagnostics.Diagnostics).Code);

        var recoveredLeaf = new ObservableValue("recovered");
        source.ThrowOnNodeGet = false;
        source.Node = new ObservablePath(recoveredLeaf);

        Assert.Equal("recovered", target.Text);
        Assert.Equal(1, source.ActiveSubscriptions);
        Assert.Equal(1, recoveredLeaf.ActiveSubscriptions);
        Assert.Equal(0, oldLeaf.ActiveSubscriptions);
    }

    [Fact]
    public void DisposeInvalidatesQueuedWorkerNotification()
    {
        var dispatcher = new QueuedBindingDispatcher();
        var source = new ObservableValue("before");
        var target = new WclTextBlock { DataContext = source };
        var appliedValues = new List<string?>();
        var binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        }, dispatcher: dispatcher);

        var worker = new Thread(() => source.Value = "queued");
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.PendingCount);

        binding.Dispose();
        dispatcher.Drain();

        Assert.Equal(new[] { "before" }, appliedValues);
        Assert.Equal("before", target.Text);
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void InheritedDataContextBindingTracksParentChangesAndVisualReparenting()
    {
        var firstSource = new ObservableValue("first");
        var replacementSource = new ObservableValue("replacement");
        var secondTreeSource = new ObservableValue("second-tree");
        var finalSource = new ObservableValue("final");
        var firstRoot = new TestPanel { DataContext = firstSource };
        var secondRoot = new TestPanel { DataContext = secondTreeSource };
        var target = new WclTextBlock();
        firstRoot.AddChild(target);

        using var binding = WclBindingExpression.Bind(target, "Value", value =>
            target.Text = value?.ToString() ?? string.Empty);

        Assert.Equal("first", target.Text);
        Assert.Equal(1, firstSource.ActiveSubscriptions);

        firstRoot.DataContext = replacementSource;
        Assert.Equal("replacement", target.Text);
        Assert.Equal(0, firstSource.ActiveSubscriptions);
        Assert.Equal(1, replacementSource.ActiveSubscriptions);

        firstRoot.RemoveChild(target);
        secondRoot.AddChild(target);
        Assert.Equal("second-tree", target.Text);
        Assert.Equal(0, replacementSource.ActiveSubscriptions);
        Assert.Equal(1, secondTreeSource.ActiveSubscriptions);

        firstRoot.DataContext = new ObservableValue("detached-parent-update");
        Assert.Equal("second-tree", target.Text);
        Assert.Equal(0, replacementSource.ActiveSubscriptions);

        secondRoot.DataContext = finalSource;
        Assert.Equal("final", target.Text);
        Assert.Equal(0, secondTreeSource.ActiveSubscriptions);
        Assert.Equal(1, finalSource.ActiveSubscriptions);

        binding.Dispose();
        Assert.Equal(0, finalSource.ActiveSubscriptions);
        secondRoot.DataContext = new ObservableValue("after-dispose");
        Assert.Equal("final", target.Text);
    }

    [Fact]
    public void RepeatedDataContextReplacementKeepsOnlyCurrentSourceSubscribed()
    {
        var first = new ObservableValue("first");
        var target = new WclTextBlock { DataContext = first };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty);

        var current = first;
        for (var index = 0; index < 20; index++)
        {
            var replacement = new ObservableValue($"value-{index}");
            target.DataContext = replacement;
            Assert.Equal(0, current.ActiveSubscriptions);
            Assert.Equal(1, replacement.ActiveSubscriptions);
            current.Value = "stale";
            Assert.Equal($"value-{index}", target.Text);
            current = replacement;
        }

        Assert.Equal(1, current.ActiveSubscriptions);
    }

    [Fact]
    public void RepeatedElementNameReplacementDetachesOldElementDataContext()
    {
        var scope = new WclNameScope();
        var first = new WclTextBlock { DataContext = new ObservableValue("first") };
        scope.Register("Source", first);
        var target = new WclTextBlock();
        using var binding = WclBindingExpression.BindElementName(target, scope, "Source", "DataContext.Value",
            value => target.Text = value?.ToString() ?? string.Empty);

        var current = first;
        for (var index = 0; index < 20; index++)
        {
            var replacement = new WclTextBlock { DataContext = new ObservableValue($"value-{index}") };
            Assert.True(scope.Unregister("Source", current));
            scope.Register("Source", replacement);
            current.DataContext = new ObservableValue("stale");
            Assert.Equal($"value-{index}", target.Text);
            current = replacement;
        }

        ((ObservableValue)current.DataContext!).Value = "latest";
        Assert.Equal("latest", target.Text);
    }

    [Fact]
    public void RepeatedRelativeSourceReparentingTracksOnlyCurrentAncestor()
    {
        var target = new WclTextBlock();
        var subtree = new TestPanel();
        subtree.AddChild(target);
        var current = new WclGrid { Opacity = 0.1 };
        current.AddChild(subtree);
        using var binding = WclBindingExpression.BindRelativeSource(target, "Grid", 1, "Opacity",
            value => target.Text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

        for (var index = 2; index <= 20; index++)
        {
            var previous = current;
            var replacement = new WclGrid { Opacity = index / 100.0 };
            previous.RemoveChild(subtree);
            replacement.AddChild(subtree);
            previous.Opacity = 0.99;
            Assert.Equal(index / 100.0, double.Parse(target.Text, System.Globalization.CultureInfo.InvariantCulture));
            current = replacement;
        }

        current.Opacity = 0.42;
        Assert.Equal("0.42", target.Text);
    }

    [Fact]
    public void FailedDispatcherPostCanBeRetriedByLaterSourceNotification()
    {
        var dispatcher = new ThrowOnceBindingDispatcher();
        var source = new ObservableValue("before");
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        var firstWorker = new Thread(() => Assert.Throws<InvalidOperationException>(() => source.Value = "failed"));
        firstWorker.Start();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, dispatcher.PendingCount);

        var secondWorker = new Thread(() => source.Value = "recovered");
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal("recovered", target.Text);
    }

    [Fact]
    public void NotificationCoalescedDuringFailedPostIsRetried()
    {
        var dispatcher = new BlockFirstThrowBindingDispatcher();
        var source = new ObservableValue("before");
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            dispatcher: dispatcher);

        Exception? firstFailure = null;
        var firstWorker = new Thread(() =>
        {
            try { source.Value = "first"; }
            catch (Exception exception) { firstFailure = exception; }
        });
        firstWorker.Start();
        Assert.True(dispatcher.FirstPostEntered.Wait(TimeSpan.FromSeconds(5)));

        var secondWorker = new Thread(() => source.Value = "latest");
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal("before", target.Text);

        dispatcher.ReleaseFirstPost.Set();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.IsType<InvalidOperationException>(firstFailure);
        Assert.Equal(1, dispatcher.PendingCount);

        dispatcher.Drain();
        Assert.Equal("latest", target.Text);
    }

    private sealed class BlockFirstThrowBindingDispatcher : IWclDispatcher
    {
        private readonly Queue<Action> _pending = new();
        private int _postCount;
        public ManualResetEventSlim FirstPostEntered { get; } = new();
        public ManualResetEventSlim ReleaseFirstPost { get; } = new();
        public int PendingCount
        {
            get { lock (_pending) return _pending.Count; }
        }
        public bool CheckAccess() => false;
        public void Post(Action action)
        {
            if (Interlocked.Increment(ref _postCount) == 1)
            {
                FirstPostEntered.Set();
                if (!ReleaseFirstPost.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("The test did not release the first dispatcher post.");
                throw new InvalidOperationException("Dispatcher unavailable.");
            }
            lock (_pending) _pending.Enqueue(action);
        }
        public void Drain()
        {
            Action[] actions;
            lock (_pending) { actions = _pending.ToArray(); _pending.Clear(); }
            foreach (var action in actions) action();
        }
    }

    private sealed class ThrowOnceBindingDispatcher : IWclDispatcher
    {
        private readonly Queue<Action> _pending = new();
        private int _postCount;
        public int PendingCount => _pending.Count;
        public bool CheckAccess() => false;
        public void Post(Action action)
        {
            if (Interlocked.Increment(ref _postCount) == 1)
                throw new InvalidOperationException("Dispatcher unavailable.");
            lock (_pending) _pending.Enqueue(action);
        }
        public void Drain()
        {
            Action[] actions;
            lock (_pending) { actions = _pending.ToArray(); _pending.Clear(); }
            foreach (var action in actions) action();
        }
    }

    [Fact]
    public void ConcurrentWorkerNotificationsAreCoalescedIntoOneOwnerRefresh()
    {
        var dispatcher = new QueuedBindingDispatcher();
        var source = new ConcurrentNotificationModel();
        var target = new WclTextBlock { DataContext = source };
        var applyCount = 0;
        using var binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            Interlocked.Increment(ref applyCount);
            target.Text = value?.ToString() ?? string.Empty;
        }, dispatcher: dispatcher);

        Parallel.For(0, 64, _ => source.NotifyValueChanged());

        Assert.Equal(1, dispatcher.PendingCount);
        Assert.Equal(1, applyCount);
        dispatcher.Drain();
        Assert.Equal(2, applyCount);
        Assert.Equal("stable", target.Text);
    }

    [Fact]
    public void DisposeDuringSourceGetterStopsRefreshAndDetachesSubscriptions()
    {
        var source = new ReentrantDisposeGetterModel();
        var target = new WclTextBlock { DataContext = source };
        var appliedValues = new List<string?>();
        WclBindingExpression? binding = null;
        binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        });

        source.OnRead = () => binding!.Dispose();
        source.NotifyValueChanged();

        Assert.Equal(new[] { "initial" }, appliedValues);
        Assert.Equal("initial", target.Text);
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void ReentrantDataContextChangeDuringRemovePreservesNewPathSubscriptions()
    {
        var oldNested = new ObservableValue("old");
        var target = new WclTextBlock { DataContext = new ReentrantRemovalPath(oldNested) };
        var finalNested = new ObservableValue("final");
        var finalSource = new ObservablePath(finalNested);
        var appliedValues = new List<string?>();
        using var binding = WclBindingExpression.Bind(target, "Nested.Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        });
        var intermediateSource = new ObservablePath(new ObservableValue("intermediate"));
        ((ReentrantRemovalPath)target.DataContext!).OnRemove = () => target.DataContext = finalSource;

        target.DataContext = intermediateSource;

        Assert.Equal("final", target.Text);
        Assert.Equal(1, finalNested.ActiveSubscriptions);
        finalNested.Value = "updated";
        Assert.Equal("updated", target.Text);
        Assert.Equal(0, oldNested.ActiveSubscriptions);
    }

    [Fact]
    public void ReentrantDataContextChangeStopsResolvingStaleIntermediatePath()
    {
        var oldLeaf = new NestedBindingLeaf("old");
        var oldMiddle = new NestedBindingMiddle(oldLeaf);
        var oldRoot = new NestedBindingRoot(oldMiddle);
        var target = new WclTextBlock { DataContext = oldRoot };
        var newRoot = new NestedBindingRoot(new NestedBindingMiddle(new NestedBindingLeaf("new")));
        using var binding = WclBindingExpression.Bind(target, "First.Second.Value",
            value => target.Text = value?.ToString() ?? string.Empty);
        var staleReadsBeforeNotification = oldMiddle.SecondReads;
        oldRoot.OnFirstRead = () => target.DataContext = newRoot;

        oldLeaf.NotifyValueChanged();

        Assert.Equal("new", target.Text);
        Assert.Equal(staleReadsBeforeNotification, oldMiddle.SecondReads);
    }

    [Fact]
    public void ReentrantDataContextChangeDuringGetterPreventsStaleOuterApply()
    {
        var source = new ReentrantDataContextGetterModel("stale");
        var target = new WclTextBlock { DataContext = source };
        var appliedValues = new List<string?>();
        using var binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        });
        source.OnRead = () => target.DataContext = new ObservableValue("current");

        source.NotifyValueChanged();

        Assert.Equal("current", target.Text);
        Assert.Equal(new[] { "stale", "current" }, appliedValues);
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void DisposeDuringCustomEventAddDetachesHandlerAfterAddCompletes()
    {
        var initial = new ObservableValue("initial");
        var target = new WclTextBlock { DataContext = initial };
        var appliedValues = new List<string?>();
        WclBindingExpression? binding = null;
        binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        });
        var replacement = new DisposeDuringAddModel(() => binding!.Dispose());

        target.DataContext = replacement;

        Assert.Equal(new[] { "initial" }, appliedValues);
        Assert.Equal("initial", target.Text);
        Assert.Equal(0, initial.ActiveSubscriptions);
        Assert.Equal(0, replacement.ActiveSubscriptions);
        Assert.Equal(2, replacement.RemoveCalls);
        binding!.Dispose();
        Assert.Equal(2, replacement.RemoveCalls);
        replacement.NotifyValueChanged();
        Assert.Equal(new[] { "initial" }, appliedValues);
    }

    [Fact]
    public void ReentrantNotificationDuringEventAddDoesNotLeakSubscription()
    {
        var source = new ReentrantAddModel();
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value", value =>
            target.Text = value?.ToString() ?? "fallback");

        Assert.Equal("value", target.Text);
        Assert.Equal(2, source.AddCalls);
        Assert.Equal(1, source.ActiveSubscriptions);

        source.NotifyValueChanged();
        Assert.Equal("value", target.Text);

        binding.Dispose();
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void EventAddThatAttachesThenThrowsIsRolledBack()
    {
        var source = new AttachThenThrowModel();
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value", value =>
            target.Text = value?.ToString() ?? "fallback");

        Assert.Equal("fallback", target.Text);
        Assert.Equal(0, source.ActiveSubscriptions);

        source.NotifyValueChanged();
        Assert.Equal("fallback", target.Text);
    }

    [Fact]
    public void StaleNotificationFromSubscriptionWithRejectedRemovalIsIgnored()
    {
        var oldNested = new ThrowingRemoveObservableValue("old");
        var root = new ObservableNestedRoot(oldNested);
        var target = new WclTextBlock { DataContext = root };
        var appliedValues = new List<string?>();
        using var binding = WclBindingExpression.Bind(target, "Nested.Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        });

        var replacement = new ObservableValue("new");
        root.Nested = replacement;
        Assert.Equal("new", target.Text);
        Assert.Equal(1, oldNested.ActiveSubscriptions); // Its custom remove accessor rejected removal.

        var readsAfterReplacement = root.NestedReads;
        var appliesAfterReplacement = appliedValues.Count;
        oldNested.NotifyValueChanged();

        Assert.Equal(readsAfterReplacement, root.NestedReads);
        Assert.Equal(appliesAfterReplacement, appliedValues.Count);
        Assert.Equal("new", target.Text);

        replacement.Value = "updated";
        Assert.Equal("updated", target.Text);
        Assert.Equal("updated", appliedValues[^1]);
    }

    [Fact]
    public void ThrowingSubscriptionRemovalDoesNotPreventLaterPathCleanup()
    {
        var nested = new ObservableValue("value");
        var source = new ThrowingRemovePath(nested);
        var target = new WclTextBlock { DataContext = source };
        var binding = WclBindingExpression.Bind(target, "Nested.Value", value =>
            target.Text = value?.ToString() ?? string.Empty);

        Assert.Equal("value", target.Text);
        Assert.Equal(1, nested.ActiveSubscriptions);

        var exception = Record.Exception(binding.Dispose);

        Assert.Null(exception);
        Assert.Equal(0, nested.ActiveSubscriptions);
        binding.Dispose();
    }

    [Fact]
    public void DisposeBindingsAlsoDisposesBindingsRegisteredReentrantlyDuringCleanup()
    {
        var replacement = new ObservableValue("replacement");
        var target = new WclTextBlock();
        var source = new DisposeDuringRemoveModel(() =>
            _ = WclBindingExpression.Bind(target, "Value", value =>
                target.Text = value?.ToString() ?? string.Empty));
        target.DataContext = source;
        _ = WclBindingExpression.Bind(target, "Value", value =>
            target.Text = value?.ToString() ?? string.Empty);

        // The remove accessor creates a fresh binding while the original is being disposed.
        source.OnRemove = () =>
        {
            target.DataContext = replacement;
            _ = WclBindingExpression.Bind(target, "Value", value =>
                target.Text = value?.ToString() ?? string.Empty);
        };

        target.DisposeBindings();

        Assert.Equal(0, replacement.ActiveSubscriptions);
    }

    [Fact]
    public void DisposeBindingsRecursivelyReleasesDescendantBindings()
    {
        var root = new TestPanel();
        var child = new WclTextBlock();
        var source = new ObservableValue("attached");
        child.DataContext = source;
        root.AddChild(child);
        _ = WclBindingExpression.Bind(child, "Value", value => child.Text = value?.ToString() ?? string.Empty);

        Assert.Equal("attached", child.Text);
        Assert.Equal(1, source.ActiveSubscriptions);

        root.DisposeBindings();
        Assert.Equal(0, source.ActiveSubscriptions);

        source.Value = "detached";
        Assert.Equal("attached", child.Text);
    }

    [Fact]
    public void DisposeDetachesElementNameAndVisualTreeResolutionSubscriptions()
    {
        var scope = new WclNameScope();
        var source = new WclTextBlock { DataContext = new BindingData("first") };
        scope.Register("Source", source);
        var target = new WclTextBlock();
        var binding = WclBindingExpression.BindElementName(target, scope, "Source", "DataContext.Title",
            value => target.Text = value?.ToString() ?? string.Empty);

        Assert.Equal("first", target.Text);
        binding.Dispose();
        source.DataContext = new BindingData("after-dispose");
        scope.Unregister("Source", source);
        scope.Register("Source", new WclTextBlock { DataContext = new BindingData("replacement") });
        Assert.Equal("first", target.Text);

        var firstGrid = new WclGrid { Opacity = 0.25 };
        var secondGrid = new WclGrid { Opacity = 0.75 };
        var subtree = new TestPanel();
        var relativeTarget = new WclTextBlock();
        subtree.AddChild(relativeTarget);
        firstGrid.AddChild(subtree);
        var relative = WclBindingExpression.BindRelativeSource(relativeTarget, "Grid", 1, "Opacity",
            value => relativeTarget.Text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty);

        Assert.Equal("0.25", relativeTarget.Text);
        relative.Dispose();
        firstGrid.RemoveChild(subtree);
        secondGrid.AddChild(subtree);
        secondGrid.Opacity = 0.9;
        Assert.Equal("0.25", relativeTarget.Text);
    }

    [Fact]
    public void ElementNameAndRelativeSourceBindingsApplyRestrictedPropertyPolicy()
    {
        var scope = new WclNameScope();
        var source = new WclTextBlock { DataContext = new BindingData("secret") };
        scope.Register("Source", source);
        var elementTarget = new WclTextBlock();
        _ = WclBindingExpression.BindElementName(elementTarget, scope, "Source", "DataContext.Title",
            value => elementTarget.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "blocked", hasFallbackValue: true,
            propertyAccessPolicy: property => property.Name == "DataContext");

        Assert.Equal("blocked", elementTarget.Text);

        var grid = new WclGrid { Opacity = 0.4 };
        var panel = new TestPanel();
        var relativeTarget = new WclTextBlock();
        panel.AddChild(relativeTarget);
        grid.AddChild(panel);
        _ = WclBindingExpression.BindRelativeSource(relativeTarget, "Grid", 1, "Opacity",
            value => relativeTarget.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "blocked", hasFallbackValue: true,
            propertyAccessPolicy: _ => false);

        Assert.Equal("blocked", relativeTarget.Text);
    }

    [Fact]
    public void FailedVisualContentReplacementKeepsPreviousBindingsAlive()
    {
        var source = new ObservableValue("before");
        var previousVisual = new WclTextBlock { DataContext = source };
        _ = WclBindingExpression.Bind(previousVisual, "Value",
            value => previousVisual.Text = value?.ToString() ?? string.Empty);
        var presenter = new WclContentPresenter { Content = previousVisual };
        var otherParent = new TestPanel();
        var alreadyParentedVisual = new WclTextBlock();
        otherParent.AddChild(alreadyParentedVisual);

        Assert.Equal("before", previousVisual.Text);
        Assert.Equal(1, source.ActiveSubscriptions);
        Assert.Throws<InvalidOperationException>(() => presenter.Content = alreadyParentedVisual);

        Assert.Same(previousVisual, presenter.PresentedContent);
        Assert.Equal(1, source.ActiveSubscriptions);
        source.Value = "after-failed-replacement";
        Assert.Equal("after-failed-replacement", previousVisual.Text);
    }

    [Fact]
    public void ReusingSamePresentedVisualKeepsItsBindingsAlive()
    {
        var source = new ObservableValue("before");
        var visual = new WclTextBlock { DataContext = source };
        var presenter = new WclContentPresenter
        {
            ContentTemplate = new WclDataTemplate(_ => visual)
        };
        _ = WclBindingExpression.Bind(visual, "Value",
            value => visual.Text = value?.ToString() ?? string.Empty);

        Assert.Equal(1, source.ActiveSubscriptions);
        presenter.Content = new object();

        Assert.Same(visual, presenter.PresentedContent);
        Assert.Equal(1, source.ActiveSubscriptions);
        source.Value = "after-reuse";
        Assert.Equal("after-reuse", visual.Text);
    }

    [Fact]
    public void ReplacingDataTemplateContentDisposesBindingsFromPreviousVisual()
    {
        var template = new WclDataTemplate(item =>
        {
            var text = new WclTextBlock { DataContext = item };
            _ = WclBindingExpression.Bind(text, "Value", value => text.Text = value?.ToString() ?? string.Empty);
            return text;
        });
        var presenter = new WclContentPresenter { ContentTemplate = template };
        var first = new ObservableValue("first item");
        var second = new ObservableValue("second item");

        presenter.Content = first;
        var firstVisual = Assert.IsType<WclTextBlock>(presenter.PresentedContent);
        Assert.Equal("first item", firstVisual.Text);
        Assert.Equal(1, first.ActiveSubscriptions);

        presenter.Content = second;
        var secondVisual = Assert.IsType<WclTextBlock>(presenter.PresentedContent);
        Assert.Equal("second item", secondVisual.Text);
        Assert.Equal(0, first.ActiveSubscriptions);
        Assert.Equal(1, second.ActiveSubscriptions);

        first.Value = "detached update";
        Assert.Equal("first item", firstVisual.Text);
        Assert.Equal("second item", secondVisual.Text);
    }

    [Fact]
    public void DisposeDetachesGenericTwoWayTargetValueSubscription()
    {
        var source = new ObservableBoolean(true);
        var target = new WclCheckBox { DataContext = source };
        var binding = WclBindingExpression.Bind(target, "Value",
            value => target.IsChecked = value is true,
            twoWay: true,
            twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));

        Assert.True(target.IsChecked);
        Assert.Equal(1, source.ActiveSubscriptions);

        target.UpdateIsCheckedFromPlatform(false);
        Assert.False(source.Value);
        Assert.False(target.IsChecked);

        binding.Dispose();
        Assert.Equal(0, source.ActiveSubscriptions);
        target.UpdateIsCheckedFromPlatform(true);
        Assert.False(source.Value);
    }

    [Fact]
    public void MultipleTwoWayBindingsOnOneTargetReceiveTheSameUserChange()
    {
        var source = new MultiTwoWayModel();
        var target = new WclCheckBox { DataContext = source };
        using var firstBinding = WclBindingExpression.Bind(target, nameof(MultiTwoWayModel.First),
            value => target.IsChecked = value is true,
            twoWay: true,
            twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));
        using var secondBinding = WclBindingExpression.Bind(target, nameof(MultiTwoWayModel.Second),
            value => target.IsChecked = value is true,
            twoWay: true,
            twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));

        target.UpdateIsCheckedFromPlatform(true);

        Assert.True(source.First);
        Assert.True(source.Second);
    }

    [Fact]
    public void DisposeBindingsDetachesAllTwoWayTargetHandlers()
    {
        var source = new MultiTwoWayModel();
        var target = new WclCheckBox { DataContext = source };
        _ = WclBindingExpression.Bind(target, nameof(MultiTwoWayModel.First),
            value => target.IsChecked = value is true,
            twoWay: true,
            twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));
        _ = WclBindingExpression.Bind(target, nameof(MultiTwoWayModel.Second),
            value => target.IsChecked = value is true,
            twoWay: true,
            twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));

        target.DisposeBindings();
        target.UpdateIsCheckedFromPlatform(true);

        Assert.False(source.First);
        Assert.False(source.Second);
    }

    [Fact]
    public void OneTimeBindingDoesNotSubscribeToObservableSource()
    {
        var source = new ObservableValue("snapshot");
        var target = new WclTextBlock { DataContext = source };
        var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, oneTime: true);

        Assert.Equal("snapshot", target.Text);
        Assert.Equal(0, source.ActiveSubscriptions);
        source.Value = "later";
        Assert.Equal("snapshot", target.Text);

        binding.Dispose();
    }

    [Fact]
    public void RejectsBindingPathsWithExcessiveDepth()
    {
        var target = new WclTextBlock();
        var path = string.Join('.', Enumerable.Repeat("Value", 33));

        Assert.Throws<ArgumentException>(() =>
            WclBindingExpression.Bind(target, path, _ => { }));
    }

    [Fact]
    public void FailedTwoWayInitializationCleansUpTargetAndSourceSubscriptions()
    {
        var source = new ThrowingGetterModel();
        var target = new WclTextBox { DataContext = source };

        var binding = WclBindingExpression.Bind(target, "Value", value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);

        Assert.Equal(string.Empty, target.Text);
        Assert.Equal(0, source.ActiveSubscriptions);
        var exception = Record.Exception(() => target.UpdateTextFromPlatform("must-not-write"));
        Assert.Null(exception);
        Assert.Equal("initial", source.StoredValue);
        binding.Dispose();
    }

    [Fact]
    public void BindingSelectsTheMostDerivedHiddenProperty()
    {
        var source = new HiddenPropertyDerivedModel();
        var target = new WclTextBox { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty);

        Assert.Equal("derived", target.Text);
    }

    [Fact]
    public void TwoWayBindingCanWriteToAWriteOnlyFinalProperty()
    {
        var source = new WriteOnlyBindingModel();
        var target = new WclTextBox { DataContext = source };
        using var binding = WclBindingExpression.Bind(
            target,
            "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true);

        target.UpdateTextFromPlatform("written without getter");

        Assert.Equal("written without getter", source.StoredValue);
    }

    [Fact]
    public void TwoWayGetterChangingDataContextPreventsWriteToStaleSource()
    {
        var oldSource = new ReentrantTwoWayModel("old");
        var newSource = new ReentrantTwoWayModel("new");
        var target = new WclTextBox { DataContext = oldSource };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);
        oldSource.OnRead = () => target.DataContext = newSource;

        target.UpdateTextFromPlatform("user input");

        Assert.Equal("old", oldSource.StoredValue);
        Assert.Equal("new", newSource.StoredValue);
        Assert.Equal("new", target.Text);
    }

    [Fact]
    public void TwoWayWriteBackDoesNotInvokeSourceSetterAfterEqualityDisposesBinding()
    {
        var target = new WclTextBox();
        var source = new EqualityWriteBackModel(() => target.DisposeBindings());
        target.DataContext = source;
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);

        target.UpdateTextFromPlatform("replacement");

        Assert.Equal(0, source.SetterCalls);
        Assert.Equal("prior", source.Value.ToString());
        binding.Dispose();
    }

    [Fact]
    public void TwoWayWriteBackDoesNotReadSourceAfterCollectionConversionDisposesBinding()
    {
        var target = new NumericPayloadTextBox();
        var source = new CollectionWriteBackModel();
        target.DataContext = source;
        using var binding = WclBindingExpression.Bind(target, "Value", _ => { },
            twoWay: true, twoWayTargetPropertyName: nameof(WclTextBox.Text));

        target.EmitTargetValue(new ReentrantEnumerable(() => target.DisposeBindings()));

        Assert.Equal(1, source.GetterCalls);
        Assert.Equal(0, source.SetterCalls);
    }

    [Fact]
    public void TwoWayWriteBackDoesNotReadSourceAfterConvertibleDisposesBinding()
    {
        var target = new NumericPayloadTextBox();
        var source = new ConvertibleWriteBackModel();
        target.DataContext = source;
        using var binding = WclBindingExpression.Bind(target, "Value", _ => { },
            twoWay: true, twoWayTargetPropertyName: nameof(WclTextBox.Text));

        target.EmitTargetValue(new DisposingConvertible(() => target.DisposeBindings()));

        Assert.Equal(1, source.GetterCalls);
        Assert.Equal(0, source.SetterCalls);
    }

    [Fact]
    public void ReentrantTargetValueChangesAreSerializedDuringTwoWayWriteBack()
    {
        var source = new ReentrantTwoWayModel("initial");
        var target = new WclTextBox { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);
        var nestedRaised = false;
        source.OnSet = () =>
        {
            if (nestedRaised) return;
            nestedRaised = true;
            target.UpdateTextFromPlatform("second");
        };

        target.UpdateTextFromPlatform("first");

        Assert.Equal("second", source.StoredValue);
        Assert.Equal("second", target.Text);
        Assert.Equal(1, source.MaximumSetterDepth);
    }

    [Fact]
    public void ReentrantTwoWayWriteBackCycleStopsAtConfiguredPassLimit()
    {
        var source = new ReentrantTwoWayModel("initial");
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);
        var callbacks = 0;
        void QueueAnotherWriteBack()
        {
            callbacks++;
            source.OnSet = QueueAnotherWriteBack;
            target.UpdateTextFromPlatform($"loop-{callbacks}");
        }
        source.OnSet = QueueAnotherWriteBack;

        target.UpdateTextFromPlatform("first");

        Assert.Equal(32, callbacks);
        Assert.Equal(1, source.MaximumSetterDepth);
        Assert.Equal("loop-31", source.StoredValue);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingWriteBackDidNotStabilize, diagnostic.Code);
        Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
        Assert.Equal("Value", diagnostic.Path);
        Assert.Equal(WclDiagnosticSeverity.Error, diagnostic.Severity);
        Assert.IsType<InvalidOperationException>(diagnostic.Exception);
    }

    [Fact]
    public void ThrowingTwoWayGetterEmitsDiagnosticAndLaterWriteBackCanRecover()
    {
        var source = new ToggleThrowingTwoWayGetterModel();
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        Assert.Equal("initial", target.Text);
        source.ThrowOnGet = true;
        var exception = Record.Exception(() => target.UpdateTextFromPlatform("rejected"));

        Assert.Null(exception);
        Assert.Equal("initial", source.StoredValue);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingWriteBackFailed, diagnostic.Code);
        Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
        Assert.Equal("Value", diagnostic.Path);
        Assert.IsType<System.Reflection.TargetInvocationException>(diagnostic.Exception);

        source.ThrowOnGet = false;
        target.UpdateTextFromPlatform("recovered");
        Assert.Equal("recovered", source.StoredValue);
        Assert.Single(sink.Diagnostics);
    }

    [Fact]
    public void ThrowingTwoWaySetterDoesNotEscapeTargetInputEvent()
    {
        var source = new ThrowingSetterModel();
        var target = new WclTextBox { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);

        var exception = Record.Exception(() => target.UpdateTextFromPlatform("new value"));

        Assert.Null(exception);
        Assert.Equal("initial", source.StoredValue);
    }

    [Fact]
    public void TwoWayEnumConversionAcceptsNamesAndIgnoresInvalidText()
    {
        var source = new EnumBindingModel();
        var target = new WclTextBox { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty, twoWay: true);

        Assert.Equal(nameof(BindingMode.Idle), target.Text);

        target.UpdateTextFromPlatform("rUnNiNg");
        Assert.Equal(BindingMode.Running, source.Value);
        Assert.Equal(nameof(BindingMode.Running), target.Text);

        target.UpdateTextFromPlatform("not-an-enum-member");
        Assert.Equal(BindingMode.Running, source.Value);

        target.UpdateTextFromPlatform("42");
        Assert.Equal(BindingMode.Running, source.Value);

        target.UpdateTextFromPlatform("0");
        Assert.Equal(BindingMode.Idle, source.Value);
    }

    [Fact]
    public void TwoWayTypedNumericEnumConversionRejectsRoundingAndAcceptsExactValues()
    {
        var source = new EnumBindingModel();
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value", _ => { },
            twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(1d);
        Assert.Equal(BindingMode.Running, source.Value);

        target.EmitTargetValue(1.4d);
        Assert.Equal(BindingMode.Running, source.Value);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(sink.Diagnostics).Code);

        target.EmitTargetValue(ulong.MaxValue);
        Assert.Equal(BindingMode.Running, source.Value);
        Assert.Equal(2, sink.Diagnostics.Count);
    }

    [Fact]
    public void TwoWayNumericBindingCoversEverySupportedSourceAndTargetTypePair()
    {
        var numericInputs = new (string Name, object Value)[]
        {
            (nameof(NumericMatrixWriteBackModel.ByteValue), (byte)42),
            (nameof(NumericMatrixWriteBackModel.SByteValue), (sbyte)42),
            (nameof(NumericMatrixWriteBackModel.Int16Value), (short)42),
            (nameof(NumericMatrixWriteBackModel.UInt16Value), (ushort)42),
            (nameof(NumericMatrixWriteBackModel.Int32Value), 42),
            (nameof(NumericMatrixWriteBackModel.UInt32Value), 42u),
            (nameof(NumericMatrixWriteBackModel.Int64Value), 42L),
            (nameof(NumericMatrixWriteBackModel.UInt64Value), 42ul),
            (nameof(NumericMatrixWriteBackModel.SingleValue), 42f),
            (nameof(NumericMatrixWriteBackModel.DoubleValue), 42d),
            (nameof(NumericMatrixWriteBackModel.DecimalValue), 42m)
        };
        var invariantCulture = System.Globalization.CultureInfo.InvariantCulture;

        foreach (var targetType in numericInputs)
        {
            var source = new NumericMatrixWriteBackModel();
            var target = new NumericPayloadTextBox { DataContext = source };
            var sink = new RecordingDiagnosticSink();
            using var binding = WclBindingExpression.Bind(target, targetType.Name, _ => { },
                twoWay: true, diagnosticSink: sink);
            var sourceProperty = typeof(NumericMatrixWriteBackModel).GetProperty(targetType.Name)!;

            foreach (var input in numericInputs)
            {
                target.EmitTargetValue(input.Value);
                var expected = Convert.ChangeType(input.Value, sourceProperty.PropertyType, invariantCulture);
                Assert.Equal(expected, sourceProperty.GetValue(source));
            }

            Assert.Empty(sink.Diagnostics);
        }
    }

    [Fact]
    public void TwoWayNullableDecimalAcceptsWhitespaceAsNullAndRejectsOverflow()
    {
        var source = new NullableDecimalWriteBackModel { Amount = 12.5m };
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Amount",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        target.UpdateTextFromPlatform(" 	 ");
        Assert.Null(source.Amount);
        Assert.Empty(sink.Diagnostics);

        target.UpdateTextFromPlatform("79228162514264337593543950335");
        Assert.Equal(decimal.MaxValue, source.Amount);

        target.UpdateTextFromPlatform("79228162514264337593543950336");
        Assert.Equal(decimal.MaxValue, source.Amount);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code);
        Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
    }

    [Fact]
    public void TwoWayFloatingPointWriteBackRejectsNonFiniteOverflow()
    {
        var source = new FloatingPointWriteBackModel { Value = 1.25d };
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        target.UpdateTextFromPlatform("2.5");
        Assert.Equal(2.5d, source.Value);

        target.UpdateTextFromPlatform("1e9999");
        Assert.Equal(2.5d, source.Value);
        target.UpdateTextFromPlatform("1e-9999");
        Assert.Equal(2.5d, source.Value);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
        {
            Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code);
            Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
        });
    }

    [Fact]
    public void TwoWaySinglePrecisionWriteBackRejectsNonFiniteOverflow()
    {
        var source = new SinglePrecisionWriteBackModel { Value = 1.25f };
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        target.UpdateTextFromPlatform("3.5");
        Assert.Equal(3.5f, source.Value);

        target.UpdateTextFromPlatform("1e999");
        Assert.Equal(3.5f, source.Value);
        target.UpdateTextFromPlatform("1e-999");
        Assert.Equal(3.5f, source.Value);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
            Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code));
    }

    [Fact]
    public void TwoWayNumericTextUsesInvariantDecimalSyntaxRegardlessOfCurrentCulture()
    {
        var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("ru-RU");
            var source = new NullableDecimalWriteBackModel { Amount = 12.5m };
            var target = new WclTextBox { DataContext = source };
            var sink = new RecordingDiagnosticSink();
            using var binding = WclBindingExpression.Bind(target, "Amount",
                value => target.Text = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                twoWay: true, diagnosticSink: sink);

            target.UpdateTextFromPlatform("1,5");
            Assert.Equal(12.5m, source.Amount);
            Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, Assert.Single(sink.Diagnostics).Code);

            target.UpdateTextFromPlatform("1e-1000");
            Assert.Equal(12.5m, source.Amount);
            Assert.Equal(2, sink.Diagnostics.Count);

            target.UpdateTextFromPlatform("1,234.5");
            Assert.Equal(12.5m, source.Amount);
            Assert.Equal(3, sink.Diagnostics.Count);

            target.UpdateTextFromPlatform("1.5");
            Assert.Equal(1.5m, source.Amount);
            Assert.Equal(3, sink.Diagnostics.Count);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void TwoWayTypedNumericConversionRejectsPrecisionLossButAcceptsExactValues()
    {
        var source = new NullableDecimalWriteBackModel { Amount = 0m };
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Amount", _ => { },
            twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(0.1d);
        Assert.Equal(0.1m, source.Amount);

        target.EmitTargetValue(0.12345678901234567d);
        Assert.Equal(0.1m, source.Amount);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWayTypedDecimalToDoubleRejectsUnrepresentablePrecision()
    {
        var source = new FloatingPointWriteBackModel { Value = 0d };
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value", _ => { },
            twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(0.1m);
        Assert.Equal(0.1d, source.Value);

        target.EmitTargetValue(0.1234567890123456789012345678m);
        Assert.Equal(0.1d, source.Value);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWayIntegralToFloatingPointWriteBackRejectsValuesBeyondBinaryPrecision()
    {
        var source = new NumericBoundaryWriteBackModel();
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, nameof(NumericBoundaryWriteBackModel.DoubleValue),
            _ => { }, twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(9_007_199_254_740_992L);
        Assert.Equal(9_007_199_254_740_992d, source.DoubleValue);

        target.EmitTargetValue(9_007_199_254_740_993L);
        Assert.Equal(9_007_199_254_740_992d, source.DoubleValue);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(sink.Diagnostics).Code);

        var unsignedSource = new NumericBoundaryWriteBackModel();
        var unsignedTarget = new NumericPayloadTextBox { DataContext = unsignedSource };
        var unsignedSink = new RecordingDiagnosticSink();
        using var unsignedBinding = WclBindingExpression.Bind(unsignedTarget,
            nameof(NumericBoundaryWriteBackModel.DoubleValue), _ => { },
            twoWay: true, diagnosticSink: unsignedSink);

        unsignedTarget.EmitTargetValue(9_007_199_254_740_993UL);
        Assert.Equal(0d, unsignedSource.DoubleValue);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(unsignedSink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWaySinglePrecisionWriteBackRejectsValuesBeyondBinaryPrecision()
    {
        var source = new SinglePrecisionWriteBackModel { Value = 0f };
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, nameof(SinglePrecisionWriteBackModel.Value),
            _ => { }, twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(16_777_216d);
        Assert.Equal(16_777_216f, source.Value);

        target.EmitTargetValue(16_777_217d);
        Assert.Equal(16_777_216f, source.Value);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWayIntegerWriteBackRejectsFractionalAndOutOfRangeValues()
    {
        var source = new NumericWriteBackModel { Count = 7 };
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, nameof(NumericWriteBackModel.Count),
            _ => { }, twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(12d);
        Assert.Equal(12, source.Count);

        target.EmitTargetValue(12.5d);
        Assert.Equal(12, source.Count);

        target.EmitTargetValue(ulong.MaxValue);
        Assert.Equal(12, source.Count);
        Assert.Equal(2, sink.Diagnostics.Count);
        Assert.All(sink.Diagnostics, diagnostic =>
            Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code));
    }

    [Fact]
    public void TwoWayUnsignedIntegerWriteBackRejectsNegativeSignedInput()
    {
        var source = new UnsignedIntegerWriteBackModel { Count = 5 };
        var target = new NumericPayloadTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, nameof(UnsignedIntegerWriteBackModel.Count),
            _ => { }, twoWay: true, diagnosticSink: sink);

        target.EmitTargetValue(-1L);

        Assert.Equal(5UL, source.Count);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWayDecimalAndDoubleWriteBackRejectsOverflowAtTypeBoundaries()
    {
        var decimalSource = new NullableDecimalWriteBackModel { Amount = 0m };
        var decimalTarget = new NumericPayloadTextBox { DataContext = decimalSource };
        var decimalSink = new RecordingDiagnosticSink();
        using var decimalBinding = WclBindingExpression.Bind(decimalTarget, nameof(NullableDecimalWriteBackModel.Amount),
            _ => { }, twoWay: true, diagnosticSink: decimalSink);

        decimalTarget.EmitTargetValue(1e29d);
        Assert.Equal(0m, decimalSource.Amount);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(decimalSink.Diagnostics).Code);

        var doubleSource = new FloatingPointWriteBackModel { Value = 0d };
        var doubleTarget = new NumericPayloadTextBox { DataContext = doubleSource };
        var doubleSink = new RecordingDiagnosticSink();
        using var doubleBinding = WclBindingExpression.Bind(doubleTarget, nameof(FloatingPointWriteBackModel.Value),
            _ => { }, twoWay: true, diagnosticSink: doubleSink);

        doubleTarget.EmitTargetValue(decimal.MaxValue);
        Assert.Equal(0d, doubleSource.Value);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed,
            Assert.Single(doubleSink.Diagnostics).Code);
    }

    [Fact]
    public void TwoWaySetterFailureEmitsDiagnosticAndDoesNotEscapeInputCallback()
    {
        var source = new ThrowingSetterModel();
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        var exception = Record.Exception(() => target.UpdateTextFromPlatform("new value"));

        Assert.Null(exception);
        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingWriteBackFailed, diagnostic.Code);
        Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
        Assert.Equal("Value", diagnostic.Path);
        Assert.IsType<System.Reflection.TargetInvocationException>(diagnostic.Exception);
        Assert.Equal("initial", source.StoredValue);
    }

    [Fact]
    public void ThrowingBindingAccessPolicyEmitsDiagnosticAndFailsClosed()
    {
        var source = new NumericWriteBackModel();
        var target = new WclTextBlock { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Count",
            value => target.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "restricted", hasFallbackValue: true,
            propertyAccessPolicy: _ => throw new InvalidOperationException("policy failed"),
            diagnosticSink: sink);

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingAccessPolicyFailed, diagnostic.Code);
        Assert.Equal("AccessPolicy", diagnostic.Operation);
        Assert.Equal("Count", diagnostic.Path);
        Assert.Equal("restricted", target.Text);
        Assert.Equal(7, source.Count);
    }

    [Fact]
    public void BindingSourceReadFailureEmitsStructuredDiagnosticAndAppliesFallback()
    {
        var source = new ToggleThrowingGetterModel();
        var target = new WclTextBlock { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "fallback", hasFallbackValue: true, diagnosticSink: sink);

        source.Throw = true;
        source.NotifyValueChanged();

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingSourceReadFailed, diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("SourceRefresh", diagnostic.Operation);
        Assert.Equal("Value", diagnostic.Path);
        Assert.IsType<System.Reflection.TargetInvocationException>(diagnostic.Exception);
        Assert.Equal("fallback", target.Text);
    }

    [Fact]
    public void TwoWayConversionFailureEmitsDiagnosticWithoutChangingSource()
    {
        var source = new NumericWriteBackModel();
        var target = new WclTextBox { DataContext = source };
        var sink = new RecordingDiagnosticSink();
        using var binding = WclBindingExpression.Bind(target, "Count",
            value => target.Text = value?.ToString() ?? string.Empty,
            twoWay: true, diagnosticSink: sink);

        target.UpdateTextFromPlatform("not-a-number");

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.BindingConversionFailed, diagnostic.Code);
        Assert.Equal("TwoWayWriteBack", diagnostic.Operation);
        Assert.Equal("Count", diagnostic.Path);
        Assert.Equal(7, source.Count);
    }

    [Fact]
    public void ThrowingDiagnosticSinkCannotBreakBindingFallback()
    {
        var source = new ToggleThrowingGetterModel();
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value",
            value => target.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "fallback", hasFallbackValue: true,
            diagnosticSink: new ThrowingDiagnosticSink());

        source.Throw = true;
        var exception = Record.Exception(source.NotifyValueChanged);

        Assert.Null(exception);
        Assert.Equal("fallback", target.Text);
    }

    [Fact]
    public void ThrowingGetterDuringNotificationFallsBackWithoutEscapingEvent()
    {
        var source = new ToggleThrowingGetterModel();
        var target = new WclTextBlock { DataContext = source };
        using var binding = WclBindingExpression.Bind(target, "Value", value => target.Text = value?.ToString() ?? "fallback");
        Assert.Equal("ok", target.Text);
        source.Throw = true;
        var exception = Record.Exception(() => source.NotifyValueChanged());
        Assert.Null(exception);
        Assert.Equal("fallback", target.Text);
    }

    [Fact]
    public void DisposeBindingsDuringInitialApplyDisposesSourceAndTwoWaySubscriptions()
    {
        var source = new ObservableBoolean(true);
        var target = new WclCheckBox { DataContext = source };

        var binding = WclBindingExpression.Bind(target, "Value", value =>
        {
            target.IsChecked = value is true;
            target.DisposeBindings();
        }, twoWay: true, twoWayTargetPropertyName: nameof(WclCheckBox.IsChecked));

        Assert.True(target.IsChecked);
        Assert.Equal(0, source.ActiveSubscriptions);

        target.UpdateIsCheckedFromPlatform(false);
        Assert.True(source.Value);
        binding.Dispose();
        Assert.Equal(0, source.ActiveSubscriptions);
    }

    [Fact]
    public void OneTimeBindingDoesNotApplyAfterGetterDisposesItself()
    {
        var source = new ReentrantDisposeGetterModel();
        var target = new WclTextBlock { DataContext = source };
        var appliedValues = new List<string?>();
        source.OnRead = target.DisposeBindings;

        _ = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        }, oneTime: true);

        Assert.Empty(appliedValues);
        Assert.Equal(string.Empty, target.Text);
    }

    [Fact]
    public void OneTimeFallbackIsNotAppliedWhenDiagnosticSinkDisposesBinding()
    {
        var source = new ToggleThrowingGetterModel { Throw = true };
        var target = new WclTextBlock { DataContext = source };
        var appliedValues = new List<string?>();

        _ = WclBindingExpression.Bind(target, "Value", value =>
        {
            var text = value?.ToString();
            appliedValues.Add(text);
            target.Text = text ?? string.Empty;
        }, fallbackValue: "fallback", hasFallbackValue: true, oneTime: true,
            diagnosticSink: new CallbackDiagnosticSink(target.DisposeBindings));

        Assert.Empty(appliedValues);
        Assert.Equal(string.Empty, target.Text);
    }

    [Fact]
    public void FailedInitialApplyCleansUpSourceSubscription()
    {
        var source = new ObservableValue("initial");
        var target = new WclTextBlock { DataContext = source };

        Assert.Throws<InvalidOperationException>(() =>
            WclBindingExpression.Bind(target, "Value", _ => throw new InvalidOperationException("target apply failed")));

        Assert.Equal(0, source.ActiveSubscriptions);
        source.Value = "after-failure";
    }

    private enum BindingMode
    {
        Idle,
        Running
    }

    private sealed class EnumBindingModel : INotifyPropertyChanged
    {
        private BindingMode _value = BindingMode.Idle;
        public BindingMode Value
        {
            get => _value;
            set
            {
                if (_value == value) return;
                _value = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class RecordingDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public List<WclRuntimeDiagnostic> Diagnostics { get; } = new();
        public void Report(WclRuntimeDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    private sealed class CallbackDiagnosticSink(Action callback) : IWclRuntimeDiagnosticSink
    {
        public void Report(WclRuntimeDiagnostic diagnostic) => callback();
    }

    private sealed class ThrowingDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public void Report(WclRuntimeDiagnostic diagnostic) => throw new InvalidOperationException("sink failed");
    }

    private class HiddenPropertyBaseModel
    {
        public string Value => "base";
    }

    private sealed class HiddenPropertyDerivedModel : HiddenPropertyBaseModel
    {
        public new string Value => "derived";
    }

    private sealed class WriteOnlyBindingModel
    {
        public string StoredValue { get; private set; } = string.Empty;
        public string Value { set => StoredValue = value; }
    }

    private sealed class NumericWriteBackModel
    {
        public int Count { get; set; } = 7;
    }

    private sealed class NumericBoundaryWriteBackModel
    {
        public double DoubleValue { get; set; }
    }

    private sealed class NumericMatrixWriteBackModel
    {
        public byte ByteValue { get; set; }
        public sbyte SByteValue { get; set; }
        public short Int16Value { get; set; }
        public ushort UInt16Value { get; set; }
        public int Int32Value { get; set; }
        public uint UInt32Value { get; set; }
        public long Int64Value { get; set; }
        public ulong UInt64Value { get; set; }
        public float SingleValue { get; set; }
        public double DoubleValue { get; set; }
        public decimal DecimalValue { get; set; }
    }

    private sealed class UnsignedIntegerWriteBackModel
    {
        public ulong Count { get; set; }
    }

    private sealed class NumericPayloadTextBox : WclTextBox
    {
        public void EmitTargetValue(object? value) => NotifyBindingTargetValueChanged(nameof(Text), value);
    }

    private sealed class NullableDecimalWriteBackModel
    {
        public decimal? Amount { get; set; }
    }

    private sealed class FloatingPointWriteBackModel
    {
        public double Value { get; set; }
    }

    private sealed class SinglePrecisionWriteBackModel
    {
        public float Value { get; set; }
    }

    private sealed class ToggleThrowingTwoWayGetterModel
    {
        public bool ThrowOnGet { get; set; }
        public int SetterCalls { get; private set; }
        public string StoredValue { get; private set; } = "initial";

        public string Value
        {
            get => ThrowOnGet ? throw new InvalidOperationException("TwoWay getter failed") : StoredValue;
            set
            {
                SetterCalls++;
                StoredValue = value;
            }
        }
    }

    private sealed class ThrowingSetterModel
    {
        public string StoredValue { get; private set; } = "initial";
        public string Value
        {
            get => StoredValue;
            set => throw new InvalidOperationException("setter failed");
        }
    }

    private sealed class ToggleThrowingGetterModel : INotifyPropertyChanged
    {
        public bool Throw { get; set; }
        public string Value => Throw ? throw new InvalidOperationException("getter failed") : "ok";
        public event PropertyChangedEventHandler? PropertyChanged;
        public void NotifyValueChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class ObservableValue(string value) : INotifyPropertyChanged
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

    private sealed class ConcurrentNotificationModel : INotifyPropertyChanged
    {
        public string Value => "stable";
        public event PropertyChangedEventHandler? PropertyChanged;
        public void NotifyValueChanged() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class ReentrantDisposeGetterModel : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public Action? OnRead { get; set; }
        public int ActiveSubscriptions => _propertyChanged?.GetInvocationList().Length ?? 0;
        public string Value
        {
            get
            {
                if (OnRead is null) return "initial";
                OnRead();
                return "updated";
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => _propertyChanged -= value;
        }
        public void NotifyValueChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class NestedBindingRoot(NestedBindingMiddle middle) : INotifyPropertyChanged
    {
        public Action? OnFirstRead { get; set; }
        public NestedBindingMiddle First
        {
            get
            {
                var callback = OnFirstRead;
                OnFirstRead = null;
                callback?.Invoke();
                return middle;
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class NestedBindingMiddle(NestedBindingLeaf leaf) : INotifyPropertyChanged
    {
        public int SecondReads { get; private set; }
        public NestedBindingLeaf Second
        {
            get
            {
                SecondReads++;
                return leaf;
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }
    }

    private sealed class NestedBindingLeaf(string value) : INotifyPropertyChanged
    {
        public string Value => value;
        public event PropertyChangedEventHandler? PropertyChanged;
        public void NotifyValueChanged() =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class CollectionWriteBackModel
    {
        private IEnumerable<int> _value = new[] { 1 };
        public int GetterCalls { get; private set; }
        public int SetterCalls { get; private set; }
        public IEnumerable<int> Value
        {
            get
            {
                GetterCalls++;
                return _value;
            }
            set
            {
                SetterCalls++;
                _value = value;
            }
        }
    }

    private sealed class ReentrantEnumerable(Action onFirstMove) : System.Collections.IEnumerable
    {
        public System.Collections.IEnumerator GetEnumerator() => new ReentrantEnumerator(onFirstMove);
    }

    private sealed class ReentrantEnumerator(Action onFirstMove) : System.Collections.IEnumerator, IDisposable
    {
        private bool _yielded;
        public object Current => 2;
        public bool MoveNext()
        {
            if (_yielded) return false;
            _yielded = true;
            onFirstMove();
            return true;
        }
        public void Reset() => _yielded = false;
        public void Dispose() { }
    }

    private sealed class ConvertibleWriteBackModel
    {
        private ConvertibleWriteBackValue _value = new();
        public int GetterCalls { get; private set; }
        public int SetterCalls { get; private set; }
        public ConvertibleWriteBackValue Value
        {
            get
            {
                GetterCalls++;
                return _value;
            }
            set
            {
                SetterCalls++;
                _value = value;
            }
        }
    }

    private sealed class ConvertibleWriteBackValue { }

    private sealed class DisposingConvertible(Action onConvert) : IConvertible
    {
        public TypeCode GetTypeCode() => TypeCode.Object;
        public bool ToBoolean(IFormatProvider? provider) => throw new InvalidCastException();
        public byte ToByte(IFormatProvider? provider) => throw new InvalidCastException();
        public char ToChar(IFormatProvider? provider) => throw new InvalidCastException();
        public DateTime ToDateTime(IFormatProvider? provider) => throw new InvalidCastException();
        public decimal ToDecimal(IFormatProvider? provider) => throw new InvalidCastException();
        public double ToDouble(IFormatProvider? provider) => throw new InvalidCastException();
        public short ToInt16(IFormatProvider? provider) => throw new InvalidCastException();
        public int ToInt32(IFormatProvider? provider) => throw new InvalidCastException();
        public long ToInt64(IFormatProvider? provider) => throw new InvalidCastException();
        public sbyte ToSByte(IFormatProvider? provider) => throw new InvalidCastException();
        public float ToSingle(IFormatProvider? provider) => throw new InvalidCastException();
        public string ToString(IFormatProvider? provider) => throw new InvalidCastException();
        public object ToType(Type conversionType, IFormatProvider? provider)
        {
            onConvert();
            if (conversionType != typeof(ConvertibleWriteBackValue)) throw new InvalidCastException();
            return new ConvertibleWriteBackValue();
        }
        public ushort ToUInt16(IFormatProvider? provider) => throw new InvalidCastException();
        public uint ToUInt32(IFormatProvider? provider) => throw new InvalidCastException();
        public ulong ToUInt64(IFormatProvider? provider) => throw new InvalidCastException();
    }

    private sealed class MultiTwoWayModel : INotifyPropertyChanged
    {
        private bool _first;
        private bool _second;
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool First
        {
            get => _first;
            set { if (_first == value) return; _first = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(First))); }
        }
        public bool Second
        {
            get => _second;
            set { if (_second == value) return; _second = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Second))); }
        }
    }

    private sealed class EqualityWriteBackModel(Action onEquals)
    {
        private object _value = new EqualityWriteBackValue(onEquals);
        public int SetterCalls { get; private set; }
        public object Value
        {
            get => _value;
            set
            {
                SetterCalls++;
                _value = value;
            }
        }
    }

    private sealed class EqualityWriteBackValue(Action onEquals)
    {
        public override bool Equals(object? obj)
        {
            onEquals();
            return false;
        }

        public override int GetHashCode() => 0;
        public override string ToString() => "prior";
    }

    private sealed class ReentrantTwoWayModel(string value) : INotifyPropertyChanged
    {
        private string _value = value;
        private PropertyChangedEventHandler? _propertyChanged;
        public Action? OnRead { get; set; }
        public Action? OnSet { get; set; }
        public int MaximumSetterDepth { get; private set; }
        private int _setterDepth;
        public string StoredValue => _value;
        public string Value
        {
            get
            {
                var callback = OnRead;
                OnRead = null;
                callback?.Invoke();
                return _value;
            }
            set
            {
                _setterDepth++;
                MaximumSetterDepth = Math.Max(MaximumSetterDepth, _setterDepth);
                try
                {
                    _value = value;
                    _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
                    var callback = OnSet;
                    OnSet = null;
                    callback?.Invoke();
                }
                finally
                {
                    _setterDepth--;
                }
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => _propertyChanged -= value;
        }
    }

    private sealed class ReentrantRemovalPath(ObservableValue nested) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public Action? OnRemove { get; set; }
        public ObservableValue Nested { get; } = nested;
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove
            {
                _propertyChanged -= value;
                var callback = OnRemove;
                OnRemove = null;
                callback?.Invoke();
            }
        }
    }

    private sealed class ReentrantDataContextGetterModel(string value) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public Action? OnRead { get; set; }
        public int ActiveSubscriptions => _propertyChanged?.GetInvocationList().Length ?? 0;
        public string Value
        {
            get
            {
                var callback = OnRead;
                OnRead = null;
                callback?.Invoke();
                return value;
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => _propertyChanged -= value;
        }
        public void NotifyValueChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class DisposeDuringAddModel(Action onAdd) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions => _propertyChanged?.GetInvocationList().Length ?? 0;
        public int RemoveCalls { get; private set; }
        public string Value => "replacement";
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                onAdd();
                _propertyChanged += value;
            }
            remove
            {
                RemoveCalls++;
                _propertyChanged -= value;
            }
        }
        public void NotifyValueChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class ReentrantAddModel : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int AddCalls { get; private set; }
        public int ActiveSubscriptions { get; private set; }
        public string Value => "value";
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                AddCalls++;
                if (AddCalls == 1)
                    value?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
                _propertyChanged += value;
                ActiveSubscriptions++;
            }
            remove
            {
                _propertyChanged -= value;
                ActiveSubscriptions--;
            }
        }
        public void NotifyValueChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class AttachThenThrowModel : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions { get; private set; }
        public string Value => "value";
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                _propertyChanged += value;
                ActiveSubscriptions++;
                throw new InvalidOperationException("event add failed after attaching");
            }
            remove
            {
                _propertyChanged -= value;
                ActiveSubscriptions--;
            }
        }
        public void NotifyValueChanged() => _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class ObservableNestedRoot(INotifyPropertyChanged nested) : INotifyPropertyChanged
    {
        private INotifyPropertyChanged _nested = nested;
        public int NestedReads { get; private set; }
        public INotifyPropertyChanged Nested
        {
            get { NestedReads++; return _nested; }
            set
            {
                if (ReferenceEquals(_nested, value)) return;
                _nested = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Nested)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private sealed class ThrowingRemoveObservableValue(string value) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions => _propertyChanged?.GetInvocationList().Length ?? 0;
        public string Value => value;
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => throw new InvalidOperationException("custom event remove failed");
        }
        public void NotifyValueChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
    }

    private sealed class ThrowingRemovePath(ObservableValue nested) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public ObservableValue Nested { get; } = nested;
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => throw new InvalidOperationException("custom event remove failed");
        }
    }

    private sealed class ObservableBindingRoot(ObservablePath node) : INotifyPropertyChanged
    {
        private ObservablePath _node = node;
        private PropertyChangedEventHandler? _propertyChanged;
        public bool ThrowOnNodeGet { get; set; }
        public int ActiveSubscriptions { get; private set; }

        public ObservablePath Node
        {
            get => ThrowOnNodeGet ? throw new InvalidOperationException("Node getter failed.") : _node;
            set
            {
                if (ReferenceEquals(_node, value)) return;
                _node = value;
                NotifyNodeChanged();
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

        public void NotifyNodeChanged() =>
            _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Node)));
    }

    private sealed class ObservablePath(ObservableValue nested) : INotifyPropertyChanged
    {
        private ObservableValue _nested = nested;
        private PropertyChangedEventHandler? _propertyChanged;

        public int ActiveSubscriptions { get; private set; }

        public ObservableValue Nested
        {
            get => _nested;
            set
            {
                if (ReferenceEquals(_nested, value)) return;
                _nested = value;
                _propertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Nested)));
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

    private sealed class ObservableBoolean(bool value) : INotifyPropertyChanged
    {
        private bool _value = value;
        private PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions { get; private set; }
        public bool Value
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
            add { _propertyChanged += value; ActiveSubscriptions++; }
            remove { _propertyChanged -= value; ActiveSubscriptions--; }
        }
    }

    private sealed class ThrowingGetterModel : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions { get; private set; }
        public string StoredValue { get; private set; } = "initial";
        public string Value
        {
            get => throw new InvalidOperationException("getter failed");
            set => StoredValue = value;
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


    [Fact]
    public void RestrictedBindingPolicyOnlyInvokesExplicitlyAllowedProperties()
    {
        var source = new RestrictedBindingModel();
        var target = new WclTextBlock { DataContext = source };
        _ = WclBindingExpression.Bind(target, "Allowed", value => target.Text = value?.ToString() ?? string.Empty,
            propertyAccessPolicy: property => Attribute.IsDefined(property, typeof(WclBindingAccessibleAttribute), inherit: true));

        Assert.Equal("safe", target.Text);
        Assert.Equal(1, source.AllowedReads);

        var deniedTarget = new WclTextBlock { DataContext = source };
        _ = WclBindingExpression.Bind(deniedTarget, "Secret", value => deniedTarget.Text = value?.ToString() ?? "fallback",
            fallbackValue: "blocked", hasFallbackValue: true,
            propertyAccessPolicy: property => Attribute.IsDefined(property, typeof(WclBindingAccessibleAttribute), inherit: true));

        Assert.Equal("blocked", deniedTarget.Text);
        Assert.Equal(0, source.SecretReads);
    }

    [Fact]
    public void ThrowingBindingAccessPolicyFailsClosedWithoutInvokingGetter()
    {
        var source = new RestrictedBindingModel();
        var target = new WclTextBlock { DataContext = source };

        _ = WclBindingExpression.Bind(target, "Allowed",
            value => target.Text = value?.ToString() ?? string.Empty,
            fallbackValue: "policy-denied", hasFallbackValue: true,
            propertyAccessPolicy: _ => throw new InvalidOperationException("policy failed"));

        Assert.Equal("policy-denied", target.Text);
        Assert.Equal(0, source.AllowedReads);
    }

    [Fact]
    public void RestrictedBindingPolicyDoesNotSubscribeBeforeDenyingProperty()
    {
        var source = new RestrictedBindingModel();
        var target = new WclTextBlock { DataContext = source };

        _ = WclBindingExpression.Bind(target, "Secret", _ => { },
            propertyAccessPolicy: property => Attribute.IsDefined(property, typeof(WclBindingAccessibleAttribute), inherit: true));

        Assert.Equal(0, source.PropertyChangedAddCalls);
        Assert.Equal(0, source.SecretReads);
    }

    [Fact]
    public void RestrictedBindingPolicyAlsoBlocksTwoWayWrites()
    {
        var source = new RestrictedBindingModel();
        var target = new WclTextBox { DataContext = source };
        _ = WclBindingExpression.Bind(target, "Secret", _ => { }, twoWay: true,
            propertyAccessPolicy: property => Attribute.IsDefined(property, typeof(WclBindingAccessibleAttribute), inherit: true));

        target.Text = "attempted";
        Assert.Equal("unchanged", source.Secret);
    }

    private sealed class OwnerThreadQueuedBindingDispatcher : IWclDispatcher
    {
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly Queue<Action> _pending = new();
        public int PendingCount
        {
            get { lock (_pending) return _pending.Count; }
        }
        public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;
        public void Post(Action action)
        {
            lock (_pending) _pending.Enqueue(action);
        }
        public void Drain()
        {
            if (!CheckAccess()) throw new InvalidOperationException("Drain must run on the owner thread.");
            Action[] actions;
            lock (_pending)
            {
                actions = _pending.ToArray();
                _pending.Clear();
            }
            foreach (var action in actions) action();
        }
    }

    private sealed class QueuedBindingDispatcher : IWclDispatcher
    {
        private readonly Queue<Action> _pending = new();
        public int PendingCount => _pending.Count;
        public bool CheckAccess() => false;
        public void Post(Action action)
        {
            lock (_pending) _pending.Enqueue(action);
        }
        public void Drain()
        {
            Action[] actions;
            lock (_pending)
            {
                actions = _pending.ToArray();
                _pending.Clear();
            }
            foreach (var action in actions) action();
        }
    }

    private sealed class RestrictedBindingModel : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public int PropertyChangedAddCalls { get; private set; }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add { PropertyChangedAddCalls++; _propertyChanged += value; }
            remove { _propertyChanged -= value; }
        }
        public int AllowedReads { get; private set; }
        public int SecretReads { get; private set; }
        [WclBindingAccessible]
        public string Allowed { get { AllowedReads++; return "safe"; } }
        private string _secret = "unchanged";
        public string Secret { get { SecretReads++; return _secret; } set => _secret = value; }
    }

    private sealed record BindingData(string Title);

    private sealed class DisposeDuringRemoveModel(Action onRemove) : INotifyPropertyChanged
    {
        private PropertyChangedEventHandler? _propertyChanged;
        private Action? _onRemove = onRemove;
        public Action? OnRemove { get => _onRemove; set => _onRemove = value; }
        public string Value => "initial";
        public event PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove
            {
                _propertyChanged -= value;
                var callback = _onRemove;
                _onRemove = null;
                callback?.Invoke();
            }
        }
    }

    private sealed class TestPanel : WclPanel { }
}
