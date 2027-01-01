using System.Collections.ObjectModel;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclItemsSourceViewTests
{
    [Fact]
    public void ViewSnapshotsObservableSourceAndResolvesNestedDisplayMemberPath()
    {
        var first = new ObservableCollection<Person>
        {
            new(new Details("Ada")),
            new(new Details("Grace"))
        };
        var view = new WclItemsSourceView { DisplayMemberPath = "Details.Name", ItemsSource = first };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        Assert.Equal(new[] { "Ada", "Grace" }, view.DisplayValues);
        Assert.Same(first[0], view.SourceItems[0]);

        first.Add(new Person(new Details("Linus")));
        Assert.Equal(new[] { "Ada", "Grace", "Linus" }, view.DisplayValues);
        Assert.Equal(1, changes);

        view.DisplayMemberPath = "Details.Missing";
        Assert.Equal(new[] { "", "", "" }, view.DisplayValues);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ViewDetachesPreviousObservableSourceWhenReplacedOrMadeStatic()
    {
        var first = new ObservableCollection<string> { "first" };
        var second = new ObservableCollection<string> { "second" };
        var view = new WclItemsSourceView { ItemsSource = first };

        view.ItemsSource = second;
        first.Add("ignored");
        Assert.Equal(new[] { "second" }, view.DisplayValues);

        view.SetStaticItems(new object?[] { "static" });
        second.Add("ignored too");
        Assert.Equal(new object?[] { "static" }, view.SourceItems);
        Assert.Equal(new[] { "static" }, view.DisplayValues);
    }


    [Fact]
    public void DisposeDetachesCollectionAndSourceItemNotifications()
    {
        var person = new TrackingPerson("Ada");
        var source = new TrackingCollection(person);
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = source };

        Assert.Equal(1, source.ActiveSubscriptions);
        Assert.Equal(1, person.ActiveSubscriptions);

        view.Dispose();
        view.Dispose();

        Assert.Equal(0, source.ActiveSubscriptions);
        Assert.Equal(0, person.ActiveSubscriptions);
        Assert.Empty(view.SourceItems);
        Assert.Empty(view.DisplayValues);
        Assert.Throws<ObjectDisposedException>(() => view.ItemsSource = source);
        Assert.Throws<ObjectDisposedException>(() => view.SetStaticItems(Array.Empty<object?>()));
    }

    [Fact]
    public void ThrowingItemSubscriptionAccessorDoesNotAbortTheSnapshot()
    {
        var view = new WclItemsSourceView
        {
            DisplayMemberPath = "Name",
            ItemsSource = new object?[] { new ThrowingSubscriptionModel("Ada") }
        };

        Assert.Equal(new[] { "Ada" }, view.DisplayValues);
        view.Dispose();
    }

    [Fact]
    public void ReentrantItemNotificationDuringSubscriptionAddDoesNotDuplicateHandler()
    {
        var item = new ReentrantItemSubscriptionModel("Ada");
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = new object?[] { item } };

        Assert.Equal("Ada", Assert.Single(view.DisplayValues));
        Assert.Equal(1, item.AddCalls);
        Assert.Equal(1, item.ActiveSubscriptions);
        Assert.Equal(1, item.HandlerCount);

        view.ItemsSource = new object?[] { item };

        Assert.Equal(2, item.AddCalls);
        Assert.Equal(1, item.ActiveSubscriptions);
        Assert.Equal(1, item.HandlerCount);
        view.Dispose();
        Assert.Equal(0, item.ActiveSubscriptions);
        Assert.Equal(0, item.HandlerCount);
    }

    [Fact]
    public void ReentrantItemNotificationDuringSubscriptionRemovalDoesNotDuplicateHandler()
    {
        var item = new ReentrantItemRemovalModel("Ada");
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = new object?[] { item } };
        Assert.Equal(1, item.ActiveSubscriptions);
        Assert.Equal(1, item.HandlerCount);

        item.RaiseNotificationOnNextRemove = true;
        view.ItemsSource = new object?[] { item };

        Assert.Equal("Ada", Assert.Single(view.DisplayValues));
        Assert.Equal(1, item.ActiveSubscriptions);
        Assert.Equal(1, item.HandlerCount);

        view.Dispose();
        Assert.Equal(0, item.ActiveSubscriptions);
        Assert.Equal(0, item.HandlerCount);
    }

    [Fact]
    public void ThrowingCollectionSubscriptionAccessorKeepsEnumerableSnapshotUsable()
    {
        var source = new ThrowingCollectionSubscription("first", "second");
        var view = new WclItemsSourceView { ItemsSource = source };

        Assert.Equal(new object?[] { "first", "second" }, view.SourceItems);
        Assert.Equal(new[] { "first", "second" }, view.DisplayValues);
        view.Dispose();
    }

    [Fact]
    public void ThrowingCollectionRemoveCannotReactivateStaleHandlerWhenSourceIsReattached()
    {
        var source = new ThrowingRemoveCollection("first");
        var other = new TrackingCollection("other");
        var view = new WclItemsSourceView { ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        view.ItemsSource = other;
        view.ItemsSource = source;
        var beforeNotification = changes;

        source.RaiseChanged();

        Assert.Equal(beforeNotification + 1, changes);
        Assert.Equal(new[] { "first" }, view.DisplayValues);
        Assert.Equal(2, source.HandlerCount); // Old delegate remains, but is inert.
        view.Dispose();
    }

    [Fact]
    public void ReentrantItemsSourceReplacementFromDisplayGetterIsSerialized()
    {
        var view = new WclItemsSourceView { DisplayMemberPath = "Name" };
        var replacement = new object?[] { new DisplayModel("replacement") };
        var model = new ReentrantDisplayGetter(() => view.SetStaticItems(replacement), "outer");
        var transitions = new List<(string[] Previous, string[] Current)>();
        view.Changed += (_, args) => transitions.Add((
            args.PreviousItems.Select(item => item?.ToString() ?? "(null)").ToArray(),
            args.CurrentItems.Select(item => item?.ToString() ?? "(null)").ToArray()));

        view.ItemsSource = new object?[] { model };

        Assert.Equal("replacement", Assert.Single(view.SourceItems)?.ToString());
        Assert.Equal(new[] { "replacement" }, view.DisplayValues);
        Assert.Equal(2, transitions.Count);
        Assert.Equal(new[] { "outer" }, transitions[0].Current);
        Assert.Equal(new[] { "outer" }, transitions[1].Previous);
        Assert.Equal(new[] { "replacement" }, transitions[1].Current);
        view.Dispose();
    }

    [Fact]
    public void ReentrantSnapshotRefreshLoopIsBoundedAndViewCanRecover()
    {
        var view = new WclItemsSourceView { DisplayMemberPath = "Name" };
        AlwaysReentrantDisplayGetter? model = null;
        model = new AlwaysReentrantDisplayGetter(
            () => view.SetStaticItems(new object?[] { model! }), "cycle");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            view.ItemsSource = new object?[] { model });

        Assert.Contains("did not stabilize after 32 reentrant refreshes", exception.Message);
        Assert.Equal(32, model.ReadCount);

        view.SetStaticItems(new object?[] { new DisplayModel("recovered") });
        Assert.Equal("recovered", Assert.Single(view.DisplayValues));
        view.Dispose();
    }

    [Fact]
    public void DisposeFromDisplayGetterDoesNotPublishAStaleSnapshot()
    {
        var view = new WclItemsSourceView { DisplayMemberPath = "Name" };
        var model = new ReentrantDisplayGetter(view.Dispose, "outer");

        view.ItemsSource = new object?[] { model };

        Assert.Empty(view.SourceItems);
        Assert.Empty(view.DisplayValues);
    }

    [Fact]
    public void DisposeDuringItemSubscriptionAddDetachesTheInFlightHandler()
    {
        var view = new WclItemsSourceView { DisplayMemberPath = "Name" };
        var item = new DisposeDuringSubscriptionAddModel(view.Dispose, "Ada");

        view.ItemsSource = new object?[] { item };

        Assert.Empty(view.SourceItems);
        Assert.Empty(view.DisplayValues);
        Assert.Equal(0, item.ActiveSubscriptions);
        Assert.Equal(0, item.HandlerCount);
    }

    [Fact]
    public void DisposeDuringCollectionSubscriptionAddDetachesTheInFlightHandler()
    {
        var view = new WclItemsSourceView();
        var source = new DisposeDuringCollectionAddSource(view.Dispose, "Ada");

        view.ItemsSource = source;

        Assert.Empty(view.SourceItems);
        Assert.Equal(0, source.HandlerCount);
    }

    [Fact]
    public void ReentrantItemsSourceReplacementDuringCollectionSubscriptionAddDetachesOldHandler()
    {
        var view = new WclItemsSourceView();
        var replacement = new ObservableCollection<string> { "replacement" };
        var source = new DisposeDuringCollectionAddSource(() => view.ItemsSource = replacement, "outer");

        view.ItemsSource = source;

        Assert.Same(replacement, view.ItemsSource);
        Assert.Equal(0, source.HandlerCount);
        Assert.Equal(new[] { "replacement" }, view.DisplayValues);
        replacement.Add("next");
        Assert.Equal(new[] { "replacement", "next" }, view.DisplayValues);
        view.Dispose();
    }

    [Fact]
    public void ReentrantSourceReplacementDuringCollectionSubscriptionRemoveWins()
    {
        var view = new WclItemsSourceView();
        var replacement = new ObservableCollection<string> { "replacement" };
        var source = new ReentrantCollectionRemoveSource("initial");
        view.ItemsSource = source;
        source.ReplaceOnNextRemove = () => view.ItemsSource = replacement;

        view.ItemsSource = new ObservableCollection<string> { "outer" };

        Assert.Same(replacement, view.ItemsSource);
        Assert.Equal(0, source.HandlerCount);
        Assert.Equal(new[] { "replacement" }, view.DisplayValues);
        replacement.Add("next");
        Assert.Equal(new[] { "replacement", "next" }, view.DisplayValues);
        view.Dispose();
    }

    [Fact]
    public void ReentrantChangedRefreshIsQueuedUntilCurrentSubscribersFinish()
    {
        var view = new WclItemsSourceView
        {
            DisplayMemberPath = "AlternateName",
            ItemsSource = new object?[] { new ReentrantDisplayModel("Ada", "Grace") }
        };
        var calls = new List<string>();
        var depth = 0;
        var maximumDepth = 0;
        var changedPath = false;
        view.Changed += (_, _) =>
        {
            depth++;
            maximumDepth = Math.Max(maximumDepth, depth);
            calls.Add("first");
            if (!changedPath)
            {
                changedPath = true;
                view.DisplayMemberPath = "AlternateName";
            }
            depth--;
        };
        view.Changed += (_, _) => calls.Add("second");

        view.DisplayMemberPath = "Name"; // First transition; handler queues a second transition.

        Assert.Equal(new[] { "first", "second", "first", "second" }, calls);
        Assert.Equal(1, maximumDepth);
        Assert.Equal("Grace", Assert.Single(view.DisplayValues));
    }

    [Fact]
    public void ReentrantItemsSourceReplacementQueuesSecondChangedNotification()
    {
        var view = new WclItemsSourceView { ItemsSource = new object?[] { "initial" } };
        var calls = new List<string>();
        var depth = 0;
        var maximumDepth = 0;
        var replaced = false;
        view.Changed += (_, _) =>
        {
            depth++;
            maximumDepth = Math.Max(maximumDepth, depth);
            calls.Add("first");
            if (!replaced)
            {
                replaced = true;
                view.ItemsSource = new object?[] { "replacement" };
            }
            depth--;
        };
        view.Changed += (_, _) => calls.Add("second");

        view.ItemsSource = new object?[] { "outer" };

        Assert.Equal(new[] { "first", "second", "first", "second" }, calls);
        Assert.Equal(1, maximumDepth);
        Assert.Equal(new[] { "replacement" }, view.DisplayValues);
    }

    [Fact]
    public void DisposeDuringChangedStopsRemainingSubscribersAndDropsQueuedNotifications()
    {
        var view = new WclItemsSourceView { ItemsSource = new object?[] { "initial" } };
        var calls = new List<string>();
        view.Changed += (_, _) =>
        {
            calls.Add("dispose");
            view.Dispose();
        };
        view.Changed += (_, _) => calls.Add("must-not-run");

        view.ItemsSource = new object?[] { "replacement" };

        Assert.Equal(new[] { "dispose" }, calls);
        Assert.Empty(view.SourceItems);
        Assert.Empty(view.DisplayValues);
    }

    [Fact]
    public void ViewRefreshesDisplayValuesWhenSourceItemPropertiesChange()
    {
        var first = new ObservableCollection<MutablePerson> { new("Ada") };
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = first };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        first[0].Name = "Grace";

        Assert.Equal(new[] { "Grace" }, view.DisplayValues);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void ViewDetachesItemObserversOnRemovalReadditionSourceReplacementAndStaticSnapshot()
    {
        var removed = new TrackingPerson("removed");
        var retained = new TrackingPerson("retained");
        var source = new ObservableCollection<TrackingPerson> { removed, retained };
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        Assert.Equal(1, removed.ActiveSubscriptions);
        Assert.Equal(1, retained.ActiveSubscriptions);

        source.Remove(removed);
        Assert.Equal(0, removed.ActiveSubscriptions);
        Assert.Equal(1, retained.ActiveSubscriptions);
        var afterRemoval = changes;
        removed.RaiseChanged();
        Assert.Equal(afterRemoval, changes);

        source.Add(removed);
        Assert.Equal(1, removed.ActiveSubscriptions);
        var afterReaddition = changes;
        removed.RaiseChanged();
        Assert.Equal(afterReaddition + 1, changes);

        var replacement = new TrackingPerson("replacement");
        view.ItemsSource = new[] { replacement };
        Assert.Equal(0, removed.ActiveSubscriptions);
        Assert.Equal(0, retained.ActiveSubscriptions);
        Assert.Equal(1, replacement.ActiveSubscriptions);
        var afterSourceReplacement = changes;
        removed.RaiseChanged();
        retained.RaiseChanged();
        Assert.Equal(afterSourceReplacement, changes);

        view.SetStaticItems(new object?[] { "static" });
        Assert.Equal(0, replacement.ActiveSubscriptions);
        var afterStaticSnapshot = changes;
        replacement.RaiseChanged();
        Assert.Equal(afterStaticSnapshot, changes);
        view.Dispose();
    }

    [Fact]
    public void RejectedItemObserverRemovalLeavesOnlyInertStaleSubscriptions()
    {
        var item = new ThrowingRemovePerson("Ada");
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = new object?[] { item } };
        var changes = 0;
        view.Changed += (_, _) => changes++;
        Assert.Equal(1, item.HandlerCount);

        view.ItemsSource = new object?[] { "replacement" };
        Assert.Equal(1, item.HandlerCount); // The event accessor refused removal.
        var afterReplacement = changes;
        item.RaiseChanged();
        Assert.Equal(afterReplacement, changes);

        view.ItemsSource = new object?[] { item };
        Assert.Equal(2, item.HandlerCount); // Old token remains inert; the new token is active.
        var afterReaddition = changes;
        item.RaiseChanged();
        Assert.Equal(afterReaddition + 1, changes);

        view.Dispose();
        var afterDispose = changes;
        item.RaiseChanged();
        Assert.Equal(afterDispose, changes);
    }

    [Fact]
    public void ViewDetachesItemPropertyNotificationsWhenItemsLeaveTheSource()
    {
        var person = new MutablePerson("Ada");
        var source = new ObservableCollection<MutablePerson> { person };
        var view = new WclItemsSourceView { DisplayMemberPath = "Name", ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        source.Clear();
        Assert.Empty(view.SourceItems);
        var afterRemoval = changes;
        person.Name = "Grace";

        Assert.Equal(afterRemoval, changes);
        Assert.Empty(view.DisplayValues);
    }
    [Fact]
    public void DisplayMemberPathRejectsIndexersAndContainsThrowingGetters()
    {
        var view = new WclItemsSourceView
        {
            DisplayMemberPath = "Item",
            ItemsSource = new object?[] { new IndexedModel(), new ThrowingDisplayModel() }
        };

        Assert.Equal(new[] { "", "" }, view.DisplayValues);

        view.DisplayMemberPath = "ThrowingValue";
        view.SetStaticItems(new object?[] { new ThrowingDisplayModel() });
        Assert.Equal(new[] { "" }, view.DisplayValues);
    }

    [Fact]
    public void DisplayMemberPathUsesTheMostDerivedHiddenProperty()
    {
        var view = new WclItemsSourceView
        {
            DisplayMemberPath = "Name",
            ItemsSource = new object?[] { new HiddenDisplayDerived("derived") }
        };

        Assert.Equal(new[] { "derived" }, view.DisplayValues);
    }

    [Fact]
    public void ViewContainsThrowingToStringAndRejectsOversizedOrThrowingEnumerables()
    {
        var diagnostics = new RecordingItemsSourceDiagnosticSink();
        var view = new WclItemsSourceView(
            diagnosticSink: diagnostics,
            sourceLocation: "items.xaml:4")
        { ItemsSource = new object?[] { new ThrowingToStringModel() } };
        Assert.Equal(new[] { string.Empty }, view.DisplayValues);
        var previous = view.SourceItems;
        view.ItemsSource = new ThrowingEnumerable();
        Assert.Same(previous, view.SourceItems);
        var failedEnumeration = Assert.Single(diagnostics.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.ItemsSourceEnumerationFailed, failedEnumeration.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, failedEnumeration.Severity);
        Assert.IsType<InvalidOperationException>(failedEnumeration.Exception);
        Assert.Equal("items.xaml:4", failedEnumeration.SourceLocation);

        view.ItemsSource = Enumerable.Range(0, 100_001);
        Assert.Same(previous, view.SourceItems);
        var oversized = Assert.Single(diagnostics.Diagnostics.Skip(1));
        Assert.Equal(WclRuntimeDiagnosticCodes.ItemsSourceSnapshotTooLarge, oversized.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, oversized.Severity);
        Assert.Equal("items.xaml:4", oversized.SourceLocation);
    }


    [Fact]
    public void InlineDispatcherDoesNotAllowWorkerNotificationToMutateTheViewSnapshot()
    {
        var source = new ObservableCollection<string> { "initial" };
        var view = new WclItemsSourceView { ItemsSource = source };
        Exception? workerError = null;

        var worker = new Thread(() =>
        {
            try { source.Add("worker"); }
            catch (Exception exception) { workerError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(workerError);
        Assert.Equal(new[] { "initial" }, view.DisplayValues);

        source.Add("owner");
        Assert.Equal(new[] { "initial", "worker", "owner" }, view.DisplayValues);
        view.Dispose();
    }

    [Fact]
    public void ViewReadsAndDisposalRequireTheViewOwnerThread()
    {
        var view = new WclItemsSourceView { ItemsSource = new[] { "initial" } };
        Exception? readError = null;
        Exception? disposeError = null;
        var worker = new Thread(() =>
        {
            try { _ = view.SourceItems; }
            catch (Exception exception) { readError = exception; }
            try { view.Dispose(); }
            catch (Exception exception) { disposeError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(readError);
        Assert.IsType<InvalidOperationException>(disposeError);
        Assert.Equal(new object?[] { "initial" }, view.SourceItems);
        view.Dispose();
    }

    [Fact]
    public void WorkerCollectionNotificationsAreDispatchedAndCoalesced()
    {
        var dispatcher = new FakeDispatcher();
        var source = new ObservableCollection<string> { "initial" };
        var view = new WclItemsSourceView(dispatcher) { ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        var worker = new Thread(() =>
        {
            source.Add("second");
            source.Add("third");
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.Equal(new[] { "initial" }, view.DisplayValues);
        Assert.Equal(1, dispatcher.PendingCount);
        Assert.Equal(0, changes);

        dispatcher.Drain();

        Assert.Equal(new[] { "initial", "second", "third" }, view.DisplayValues);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void WorkerItemNotificationsAreDispatchedToOwnerThread()
    {
        var dispatcher = new FakeDispatcher();
        var person = new MutablePerson("Ada");
        var view = new WclItemsSourceView(dispatcher)
        {
            DisplayMemberPath = "Name",
            ItemsSource = new[] { person }
        };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        var worker = new Thread(() => person.Name = "Grace");
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.Equal(new[] { "Ada" }, view.DisplayValues);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal(new[] { "Grace" }, view.DisplayValues);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void QueuedRefreshIsIgnoredAfterSourceReplacement()
    {
        var dispatcher = new FakeDispatcher();
        var source = new ObservableCollection<string> { "first" };
        var view = new WclItemsSourceView(dispatcher) { ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        var worker = new Thread(() => source.Add("stale"));
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        view.ItemsSource = new[] { "replacement" };
        var changesAfterReplacement = changes;
        dispatcher.Drain();

        Assert.Equal(new[] { "replacement" }, view.DisplayValues);
        Assert.Equal(changesAfterReplacement, changes);
    }

    [Fact]
    public void QueuedRefreshIsIgnoredAfterDispose()
    {
        var dispatcher = new FakeDispatcher();
        var source = new ObservableCollection<string> { "first" };
        var view = new WclItemsSourceView(dispatcher) { ItemsSource = source };
        var changes = 0;
        view.Changed += (_, _) => changes++;

        var worker = new Thread(() => source.Add("queued"));
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        view.Dispose();
        dispatcher.Drain();

        Assert.Empty(view.SourceItems);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void QueuedRefreshIsIgnoredAfterStaticSnapshotReplacement()
    {
        var dispatcher = new FakeDispatcher();
        var source = new ObservableCollection<string> { "first" };
        var view = new WclItemsSourceView(dispatcher) { ItemsSource = source };

        var worker = new Thread(() => source.Add("stale"));
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
        view.SetStaticItems(new object?[] { "static" });
        dispatcher.Drain();

        Assert.Equal(new object?[] { "static" }, view.SourceItems);
    }

    [Fact]
    public void FailedDispatcherPostDoesNotLeaveRefreshPermanentlyPending()
    {
        var dispatcher = new ThrowOnceDispatcher();
        var source = new ObservableCollection<string> { "first" };
        var view = new WclItemsSourceView(dispatcher) { ItemsSource = source };

        var firstWorker = new Thread(() => Assert.Throws<InvalidOperationException>(() => source.Add("failed")));
        firstWorker.Start();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, dispatcher.PendingCount);

        var secondWorker = new Thread(() => source.Add("second"));
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal(new[] { "first", "failed", "second" }, view.DisplayValues);
    }

    [Fact]
    public void ItemNotificationCoalescedDuringFailedPostIsRetried()
    {
        var dispatcher = new BlockFirstThrowDispatcher();
        var firstPerson = new MutablePerson("first");
        var secondPerson = new MutablePerson("second");
        using var view = new WclItemsSourceView(dispatcher)
        {
            DisplayMemberPath = "Name",
            ItemsSource = new[] { firstPerson, secondPerson }
        };

        Exception? firstFailure = null;
        var firstWorker = new Thread(() =>
        {
            try { firstPerson.Name = "first-updated"; }
            catch (Exception exception) { firstFailure = exception; }
        });
        firstWorker.Start();
        Assert.True(dispatcher.FirstPostEntered.Wait(TimeSpan.FromSeconds(5)));

        var secondWorker = new Thread(() => secondPerson.Name = "latest");
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { "first", "second" }, view.DisplayValues);

        dispatcher.ReleaseFirstPost.Set();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.IsType<InvalidOperationException>(firstFailure);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal(new[] { "first-updated", "latest" }, view.DisplayValues);
    }

    private sealed class BlockFirstThrowDispatcher : IWclDispatcher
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

    private sealed class ThrowOnceDispatcher : IWclDispatcher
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
            lock (_pending)
            {
                actions = _pending.ToArray();
                _pending.Clear();
            }
            foreach (var action in actions) action();
        }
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
            lock (_pending) _pending.Enqueue(action);
        }

        public void Drain()
        {
            Assert.True(CheckAccess());
            Action[] actions;
            lock (_pending)
            {
                actions = _pending.ToArray();
                _pending.Clear();
            }
            foreach (var action in actions) action();
        }
    }

    private sealed class DisposeDuringCollectionAddSource(Action onAdd, string item) : System.Collections.IEnumerable, System.Collections.Specialized.INotifyCollectionChanged
    {
        private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _collectionChanged;
        public int HandlerCount => _collectionChanged?.GetInvocationList().Length ?? 0;
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add
            {
                onAdd();
                _collectionChanged += value;
            }
            remove => _collectionChanged -= value;
        }
        public System.Collections.IEnumerator GetEnumerator() => new object?[] { item }.GetEnumerator();
    }

    private sealed class ReentrantCollectionRemoveSource(params object?[] items) : System.Collections.IEnumerable, System.Collections.Specialized.INotifyCollectionChanged
    {
        private readonly object?[] _items = items;
        private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _collectionChanged;
        public int HandlerCount => _collectionChanged?.GetInvocationList().Length ?? 0;
        public Action? ReplaceOnNextRemove { get; set; }
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add => _collectionChanged += value;
            remove
            {
                _collectionChanged -= value;
                var callback = ReplaceOnNextRemove;
                ReplaceOnNextRemove = null;
                callback?.Invoke();
            }
        }
        public System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
    }

    private sealed class TrackingCollection(params object?[] items) : System.Collections.IEnumerable, System.Collections.Specialized.INotifyCollectionChanged
    {
        private readonly List<object?> _items = [.. items];
        private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _collectionChanged;
        public int ActiveSubscriptions { get; private set; }
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add { _collectionChanged += value; ActiveSubscriptions++; }
            remove { _collectionChanged -= value; ActiveSubscriptions--; }
        }
        public System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
    }

    private sealed class TrackingPerson(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public int ActiveSubscriptions { get; private set; }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add { _propertyChanged += value; ActiveSubscriptions++; }
            remove { _propertyChanged -= value; ActiveSubscriptions--; }
        }
        public string Name { get; } = name;
        public void RaiseChanged() => _propertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
    }

    private sealed class ThrowingRemovePerson(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public string Name { get; } = name;
        public int HandlerCount => _propertyChanged?.GetInvocationList().Length ?? 0;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => throw new InvalidOperationException("item event accessor refuses removal");
        }
        public void RaiseChanged() => _propertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
    }

    private sealed class ReentrantItemSubscriptionModel(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public int AddCalls { get; private set; }
        public int ActiveSubscriptions { get; private set; }
        public int HandlerCount => _propertyChanged?.GetInvocationList().Length ?? 0;
        public string Name { get; } = name;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                AddCalls++;
                if (AddCalls == 1)
                    value?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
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

    private sealed class DisposeDuringSubscriptionAddModel(Action onAdd, string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public string Name { get; } = name;
        public int HandlerCount => _propertyChanged?.GetInvocationList().Length ?? 0;
        public int ActiveSubscriptions => HandlerCount;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add
            {
                onAdd();
                _propertyChanged += value;
            }
            remove => _propertyChanged -= value;
        }
    }

    private sealed class ReentrantItemRemovalModel(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public bool RaiseNotificationOnNextRemove { get; set; }
        public int ActiveSubscriptions { get; private set; }
        public int HandlerCount => _propertyChanged?.GetInvocationList().Length ?? 0;
        public string Name { get; } = name;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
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
                if (RaiseNotificationOnNextRemove)
                {
                    RaiseNotificationOnNextRemove = false;
                    value?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
                }
            }
        }
    }

    private sealed record ReentrantDisplayModel(string Name, string AlternateName);

    private sealed class DisplayModel
    {
        private readonly string _name;
        public DisplayModel(string name) => _name = name;
        public string Name => _name;
        public override string ToString() => _name;
    }

    private sealed class AlwaysReentrantDisplayGetter(Action onGet, string value)
    {
        public int ReadCount { get; private set; }
        public string Name
        {
            get
            {
                ReadCount++;
                onGet();
                return value;
            }
        }
    }

    private sealed class ReentrantDisplayGetter(Action onGet, string value)
    {
        private bool _invoked;
        public string Name
        {
            get
            {
                if (!_invoked)
                {
                    _invoked = true;
                    onGet();
                }
                return value;
            }
        }

        public override string ToString() => value;
    }

    private sealed class ThrowingRemoveCollection(params object?[] items) : System.Collections.IEnumerable, System.Collections.Specialized.INotifyCollectionChanged
    {
        private readonly object?[] _items = items;
        private System.Collections.Specialized.NotifyCollectionChangedEventHandler? _collectionChanged;
        public int HandlerCount => _collectionChanged?.GetInvocationList().Length ?? 0;
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add => _collectionChanged += value;
            remove => throw new InvalidOperationException("custom collection refuses event removal");
        }
        public System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
        public void RaiseChanged() => _collectionChanged?.Invoke(this,
            new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
    }

    private sealed class ThrowingCollectionSubscription(params object?[] items) : System.Collections.IEnumerable, System.Collections.Specialized.INotifyCollectionChanged
    {
        private readonly object?[] _items = items;
        public event System.Collections.Specialized.NotifyCollectionChangedEventHandler? CollectionChanged
        {
            add => throw new InvalidOperationException("custom collection event add failed");
            remove => throw new InvalidOperationException("custom collection event remove failed");
        }
        public System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
    }

    private sealed class ThrowingSubscriptionModel(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add => throw new InvalidOperationException("custom event add failed");
            remove => throw new InvalidOperationException("custom event remove failed");
        }
        public string Name { get; } = name;
    }

    private sealed class RecordingItemsSourceDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public List<WclRuntimeDiagnostic> Diagnostics { get; } = new();
        public void Report(WclRuntimeDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    private class HiddenDisplayBase
    {
        public string Name => "base";
    }

    private sealed class HiddenDisplayDerived(string name) : HiddenDisplayBase
    {
        public new string Name { get; } = name;
    }

    private sealed class ThrowingToStringModel
    {
        public override string ToString() => throw new InvalidOperationException("ToString failed");
    }

    private sealed class ThrowingEnumerable : System.Collections.IEnumerable
    {
        public System.Collections.IEnumerator GetEnumerator() => throw new InvalidOperationException("enumeration failed");
    }

    private sealed class IndexedModel
    {
        public string this[int index] => index.ToString();
    }

    private sealed class ThrowingDisplayModel
    {
        public string ThrowingValue => throw new InvalidOperationException("getter failed");
    }

    private sealed record Person(Details Details);
    private sealed record Details(string Name);

    private sealed class MutablePerson(string name) : System.ComponentModel.INotifyPropertyChanged
    {
        private string _name = name;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public string Name
        {
            get => _name;
            set
            {
                if (_name == value) return;
                _name = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Name)));
            }
        }
    }
}
