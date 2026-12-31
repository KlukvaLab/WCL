using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class ResourceDictionaryTests
{
    [Fact]
    public void StoresOrdinalKeysAndRejectsDuplicateEntries()
    {
        var resources = new WclResourceDictionary();
        var value = new object();
        resources.Add("Accent", value);
        Assert.Same(value, resources.Get("Accent"));
        Assert.Throws<ArgumentException>(() => resources.Add("Accent", new object()));
        Assert.False(resources.TryGetValue("accent", out _));
    }

    [Fact]
    public void SetReplacesAndRemoveDeletesLocalEntries()
    {
        var resources = new WclResourceDictionary();
        var first = new object();
        var second = new object();
        resources.Add("Item", first);
        resources.Set("Item", second);
        Assert.Same(second, resources.Get("Item"));
        Assert.True(resources.Remove("Item"));
        Assert.False(resources.Remove("Item"));
        Assert.False(resources.TryGetValue("Item", out _));
    }

    [Fact]
    public void MergedDictionariesUseReverseDeclarationPrecedenceAndLocalWins()
    {
        var first = new WclResourceDictionary();
        var second = new WclResourceDictionary();
        var local = new WclResourceDictionary();
        var firstValue = new object();
        var secondValue = new object();
        var localValue = new object();
        first.Add("Shared", firstValue);
        second.Add("Shared", secondValue);
        local.AddMergedDictionary(first);
        local.AddMergedDictionary(second);
        Assert.Same(secondValue, local.Get("Shared"));
        local.Add("Shared", localValue);
        Assert.Same(localValue, local.Get("Shared"));
    }

    [Fact]
    public void RejectsAddingTheSameMergedDictionaryTwice()
    {
        var merged = new WclResourceDictionary();
        var owner = new WclResourceDictionary();
        owner.AddMergedDictionary(merged);

        Assert.Throws<InvalidOperationException>(() => owner.AddMergedDictionary(merged));
        Assert.Single(owner.MergedDictionaries);
    }

    [Fact]
    public void MergedDictionaryChangesPropagateAndCanBeDetached()
    {
        var merged = new WclResourceDictionary();
        var owner = new WclResourceDictionary();
        owner.AddMergedDictionary(merged);
        var changes = 0;
        owner.Changed += (_, _) => changes++;
        merged.Add("Later", new object());
        Assert.Equal(1, changes);
        Assert.True(owner.TryGetValue("Later", out _));
        Assert.True(owner.RemoveMergedDictionary(merged));
        merged.Add("Detached", new object());
        Assert.Equal(2, changes);
        Assert.False(owner.TryGetValue("Detached", out _));
    }

    [Fact]
    public void ReplacingMergedDictionariesRaisesOneChangeAndDetachesOldEntries()
    {
        var oldDictionary = new WclResourceDictionary();
        oldDictionary.Add("Active", "old");
        var newDictionary = new WclResourceDictionary();
        newDictionary.Add("Active", "new");
        var owner = new WclResourceDictionary();
        owner.AddMergedDictionary(oldDictionary);
        var changes = 0;
        owner.Changed += (_, _) => changes++;

        owner.ReplaceMergedDictionaries(new[] { newDictionary });

        Assert.Equal(1, changes);
        Assert.Equal("new", owner.Get("Active"));
        oldDictionary.Set("Detached", "ignored");
        Assert.Equal(1, changes);
        newDictionary.Set("Active", "updated");
        Assert.Equal(2, changes);
        Assert.Equal("updated", owner.Get("Active"));
    }

    [Fact]
    public void ReplacingMergedDictionariesValidatesBeforeMutatingTheGraph()
    {
        var owner = new WclResourceDictionary();
        var existing = new WclResourceDictionary();
        existing.Add("Value", "existing");
        owner.AddMergedDictionary(existing);
        var cyclic = new WclResourceDictionary();
        cyclic.AddMergedDictionary(owner);

        Assert.Throws<InvalidOperationException>(() => owner.ReplaceMergedDictionaries(new[] { cyclic }));
        Assert.Throws<InvalidOperationException>(() => owner.ReplaceMergedDictionaries(new[] { existing, existing }));
        Assert.Same(existing, Assert.Single(owner.MergedDictionaries));
        Assert.Equal("existing", owner.Get("Value"));
    }

    [Fact]
    public void RejectsMergedDictionaryCycles()
    {
        var first = new WclResourceDictionary();
        var second = new WclResourceDictionary();
        first.AddMergedDictionary(second);
        Assert.Throws<InvalidOperationException>(() => second.AddMergedDictionary(first));
        Assert.Throws<InvalidOperationException>(() => first.AddMergedDictionary(first));
    }

    [Fact]
    public void DeepMergedDictionaryLookupAndCycleValidationDoNotRecurse()
    {
        var root = new WclResourceDictionary();
        var current = root;
        for (var index = 0; index < 2_000; index++)
        {
            var next = new WclResourceDictionary();
            current.AddMergedDictionary(next);
            current = next;
        }
        current.Add("Deep", "found");

        Assert.Equal("found", root.Get("Deep"));
        Assert.Throws<InvalidOperationException>(() => current.AddMergedDictionary(root));
    }

    [Fact]
    public void ElementLookupWalksVisualAncestorsAndHonorsNearestScope()
    {
        var root = new WclStackPanel();
        var nested = new WclStackPanel();
        var child = new WclTextBlock();
        var rootValue = new object();
        var nestedValue = new object();
        root.Resources.Add("Accent", rootValue);
        nested.Resources.Add("Accent", nestedValue);
        root.AddChild(nested);
        nested.AddChild(child);
        Assert.Same(nestedValue, child.FindResource("Accent"));
        Assert.Same(rootValue, root.FindResource("Accent"));
        Assert.False(child.TryFindResource("Missing", out _));
        var detached = new WclTextBlock();
        Assert.Throws<KeyNotFoundException>(() => detached.FindResource("Accent"));
    }
}


public sealed class ThemeResourceTests
{
    [Fact]
    public void ThemeDictionaryOverridesDefaultAndLocalEntryOverridesBoth()
    {
        var resources = new WclResourceDictionary(); var defaults = new WclResourceDictionary(); var dark = new WclResourceDictionary();
        defaults.Add("Accent", "default"); dark.Add("Accent", "dark");
        resources.SetThemeDictionary(WclTheme.Default, defaults); resources.SetThemeDictionary(WclTheme.Dark, dark);
        Assert.Equal("dark", resources.Get("Accent", WclTheme.Dark));
        Assert.Equal("default", resources.Get("Accent", WclTheme.Light));
        resources.Add("Accent", "local"); Assert.Equal("local", resources.Get("Accent", WclTheme.Dark));
    }

    [Fact]
    public void ThemeDictionaryChangesPropagateAndRejectCycles()
    {
        var theme = new WclResourceDictionary(); var owner = new WclResourceDictionary(); owner.SetThemeDictionary(WclTheme.Dark, theme);
        var changes = 0; owner.Changed += (_, _) => changes++;
        theme.Add("Accent", "dark"); Assert.Equal(1, changes);
        Assert.Throws<InvalidOperationException>(() => theme.AddMergedDictionary(owner));
        Assert.True(owner.RemoveThemeDictionary(WclTheme.Dark)); theme.Set("Accent", "updated"); Assert.Equal(2, changes);
    }

    [Fact]
    public void RequestedThemeIsInheritedAndCanBeOverriddenLocally()
    {
        var root = new WclStackPanel { RequestedTheme = WclTheme.Dark }; var child = new WclTextBlock(); root.AddChild(child);
        Assert.Equal(WclTheme.Dark, child.ActualTheme);
        child.RequestedTheme = WclTheme.Light; Assert.Equal(WclTheme.Light, child.ActualTheme);
        root.RequestedTheme = WclTheme.Light; Assert.Equal(WclTheme.Light, child.ActualTheme);
        child.RequestedTheme = WclTheme.Default; Assert.Equal(WclTheme.Light, child.ActualTheme);
    }

    [Fact]
    public void DynamicResourceWithFallbackTracksValuesAndRestoresFallbackWhenMissing()
    {
        var root = new WclStackPanel();
        var observed = new List<string>();
        using var binding = root.BindDynamicResourceWithFallback("Localized.Content", "Default", observed.Add);

        Assert.Equal(new[] { "Default" }, observed);

        root.Resources.Set("Localized.Content", 42);
        Assert.Equal("Default", observed[^1]);

        root.Resources.Set("Localized.Content", "Translated");
        Assert.Equal(new[] { "Default", "Translated" }, observed);

        root.Resources.Set("Localized.Content", "Localized again");
        root.Resources.Remove("Localized.Content");
        Assert.Equal(new[] { "Default", "Translated", "Localized again", "Default" }, observed);
    }

    [Fact]
    public void DynamicResourceUpdatesOnDictionaryMutationAndThemeChange()
    {
        var root = new WclStackPanel(); var child = new WclTextBlock(); var light = new WclResourceDictionary(); var dark = new WclResourceDictionary();
        light.Add("Accent", "light-1"); dark.Add("Accent", "dark-1");
        root.Resources.SetThemeDictionary(WclTheme.Light, light); root.Resources.SetThemeDictionary(WclTheme.Dark, dark); root.AddChild(child);
        var observed = new List<string>(); using var binding = child.BindDynamicResource<string>("Accent", observed.Add);
        light.Set("Accent", "light-2"); root.RequestedTheme = WclTheme.Dark; dark.Set("Accent", "dark-2");
        Assert.Equal(new[] { "light-1", "light-2", "dark-1", "dark-2" }, observed);
    }

    [Fact]
    public void DynamicResourceNotificationsAreDispatchedBeforeApplyingToRuntimeTarget()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "before");
        var dispatcher = new QueuedResourceDispatcher();
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        var worker = new Thread(() => root.Resources.Set("Accent", "after"));
        worker.Start();
        worker.Join();

        Assert.Equal(new[] { "before" }, observed);
        Assert.Equal(1, dispatcher.PendingCount);

        dispatcher.Drain();

        Assert.Equal(new[] { "before", "after" }, observed);
    }

    [Fact]
    public void ConcurrentResourceReadsAndEntryUpdatesRemainConsistent()
    {
        var dictionary = new WclResourceDictionary();
        dictionary.Set("Counter", 0);
        Exception? writerError = null;
        Exception? readerError = null;
        using var start = new ManualResetEventSlim(false);

        var writer = new Thread(() =>
        {
            try
            {
                start.Wait();
                for (var index = 1; index <= 10_000; index++)
                    dictionary.Set("Counter", index);
            }
            catch (Exception exception) { writerError = exception; }
        });
        var reader = new Thread(() =>
        {
            try
            {
                start.Wait();
                for (var index = 0; index < 10_000; index++)
                {
                    Assert.True(dictionary.TryGetValue("Counter", out var value));
                    Assert.IsType<int>(value);
                    Assert.IsType<int>(dictionary.Get("Counter"));
                }
            }
            catch (Exception exception) { readerError = exception; }
        });

        writer.Start();
        reader.Start();
        start.Set();
        Assert.True(writer.Join(TimeSpan.FromSeconds(10)));
        Assert.True(reader.Join(TimeSpan.FromSeconds(10)));

        Assert.Null(writerError);
        Assert.Null(readerError);
        Assert.Equal(10_000, dictionary.Get("Counter"));
    }

    [Fact]
    public void MergedAndThemeDictionaryCollectionsAreStableSnapshots()
    {
        var root = new WclResourceDictionary();
        var firstMerged = new WclResourceDictionary();
        var secondMerged = new WclResourceDictionary();
        root.AddMergedDictionary(firstMerged);
        var mergedSnapshot = root.MergedDictionaries;
        root.AddMergedDictionary(secondMerged);
        Assert.Single(mergedSnapshot);
        Assert.Equal(2, root.MergedDictionaries.Count);

        var firstTheme = new WclResourceDictionary();
        var secondTheme = new WclResourceDictionary();
        root.SetThemeDictionary(WclTheme.Light, firstTheme);
        var themeSnapshot = root.ThemeDictionaries;
        root.SetThemeDictionary(WclTheme.Dark, secondTheme);
        Assert.Single(themeSnapshot);
        Assert.Equal(2, root.ThemeDictionaries.Count);
    }

    [Fact]
    public void DynamicResourceWorkerNotificationsAreCoalesced()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "before");
        var dispatcher = new QueuedResourceDispatcher();
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        var firstWorker = new Thread(() => root.Resources.Set("Accent", "middle"));
        firstWorker.Start();
        firstWorker.Join();
        var secondWorker = new Thread(() => root.Resources.Set("Accent", "after"));
        secondWorker.Start();
        secondWorker.Join();

        Assert.Equal(1, dispatcher.PendingCount);
        Assert.Equal(new[] { "before" }, observed);

        dispatcher.Drain();

        Assert.Equal(new[] { "before", "after" }, observed);
    }

    [Fact]
    public void DynamicResourceOwnerThreadRefreshInvalidatesQueuedWorkerNotification()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        var dispatcher = new QueuedResourceDispatcher();
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        var worker = new Thread(() => root.Resources.Set("Accent", "stale"));
        worker.Start();
        worker.Join();
        root.Resources.Set("Accent", "current");

        Assert.Equal(new[] { "initial", "current" }, observed);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();
        Assert.Equal(new[] { "initial", "current" }, observed);
    }

    [Fact]
    public void DisposingDynamicResourceInvalidatesQueuedWorkerNotification()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "before");
        var dispatcher = new QueuedResourceDispatcher();
        var observed = new List<string>();
        var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        var worker = new Thread(() => root.Resources.Set("Accent", "after"));
        worker.Start();
        worker.Join();
        binding.Dispose();
        dispatcher.Drain();

        Assert.Equal(new[] { "before" }, observed);
    }

    [Fact]
    public void DynamicResourceRebindsWhenElementIsReparented()
    {
        var firstRoot = new WclStackPanel(); var secondRoot = new WclStackPanel(); var child = new WclTextBlock();
        firstRoot.Resources.Add("Accent", "first"); secondRoot.Resources.Add("Accent", "second"); firstRoot.AddChild(child);
        var observed = new List<string>(); using var binding = child.BindDynamicResource<string>("Accent", observed.Add);
        Assert.Equal("first", observed[^1]); firstRoot.RemoveChild(child); secondRoot.AddChild(child); Assert.Equal("second", observed[^1]);
    }
    [Fact]
    public void ThemeDictionariesExposeOnlyAReadOnlyView()
    {
        var resources = new WclResourceDictionary();
        var dictionary = new WclResourceDictionary();

        Assert.IsNotType<Dictionary<WclTheme, WclResourceDictionary>>(resources.ThemeDictionaries);
        Assert.Throws<NotSupportedException>(() =>
            ((IDictionary<WclTheme, WclResourceDictionary>)resources.ThemeDictionaries)
                .Add(WclTheme.Dark, dictionary));
        Assert.False(resources.TryGetValue("Missing", WclTheme.Dark, out _));
    }

    [Fact]
    public void RepeatedDynamicResourceReparentingDetachesEveryPreviousScope()
    {
        var roots = Enumerable.Range(0, 4).Select(index => new WclStackPanel()).ToArray();
        var child = new WclTextBlock();
        for (var index = 0; index < roots.Length; index++)
            roots[index].Resources.Add("Accent", $"root-{index}");

        roots[0].AddChild(child);
        var observed = new List<string>();
        using var binding = child.BindDynamicResource<string>("Accent", observed.Add);

        for (var index = 1; index < roots.Length; index++)
        {
            roots[index - 1].RemoveChild(child);
            roots[index].AddChild(child);
            Assert.Equal($"root-{index}", observed[^1]);

            roots[index - 1].Resources.Set("Accent", $"stale-{index - 1}");
            Assert.Equal($"root-{index}", observed[^1]);

            roots[index].Resources.Set("Accent", $"current-{index}");
            Assert.Equal($"current-{index}", observed[^1]);
        }

        Assert.Equal(new[] { "root-0", "root-1", "current-1", "root-2", "current-2", "root-3", "current-3" }, observed);
    }

    [Fact]
    public void DynamicResourceDescendantsRefreshWhenAnAncestorSubtreeIsReparented()
    {
        var firstRoot = new WclStackPanel();
        var secondRoot = new WclStackPanel();
        var subtree = new WclStackPanel();
        var child = new WclTextBlock();
        firstRoot.Resources.Add("Accent", "first");
        secondRoot.Resources.Add("Accent", "second");
        subtree.AddChild(child);
        firstRoot.AddChild(subtree);

        var observed = new List<string>();
        using var binding = child.BindDynamicResource<string>("Accent", observed.Add);
        Assert.Equal("first", observed[^1]);

        firstRoot.RemoveChild(subtree);
        secondRoot.AddChild(subtree);

        Assert.Equal("second", observed[^1]);
        Assert.Equal(new[] { "first", "second" }, observed);
    }

    [Fact]
    public void DynamicResourceRetriesSameResolvedValueAfterApplyCallbackThrows()
    {
        var root = new WclStackPanel();
        var resources = root.Resources;
        resources.Add("Accent", "initial");
        var attempts = 0;
        var observed = new List<string>();
        var sink = new RecordingResourceDiagnosticSink();
        using var binding = root.BindDynamicResource<string>("Accent", value =>
        {
            attempts++;
            if (value == "next" && attempts == 2)
                throw new InvalidOperationException("Synthetic apply failure.");
            observed.Add(value);
        }, diagnosticSink: sink);

        Assert.Throws<InvalidOperationException>(() => resources.Set("Accent", new string("next".ToCharArray())));
        resources.Set("Accent", new string("next".ToCharArray()));

        Assert.Equal(3, attempts);
        Assert.Equal(new[] { "initial", "next" }, observed);
        Assert.Equal(WclRuntimeDiagnosticCodes.DynamicResourceApplyFailed, Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void DisposingDynamicResourceInsideApplyCallbackStopsFurtherRefreshes()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        IDisposable? binding = null;
        var observed = new List<string>();
        binding = root.BindDynamicResource<string>("Accent", value =>
        {
            observed.Add(value);
            if (value == "dispose") binding!.Dispose();
        });

        root.Resources.Set("Accent", "dispose");
        root.Resources.Set("Accent", "after-dispose");

        Assert.Equal(new[] { "initial", "dispose" }, observed);
        binding.Dispose();
    }

    [Fact]
    public void DynamicResourceCoalescesReentrantChangesAndAppliesLatestValue()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", value =>
        {
            observed.Add(value);
            if (value == "trigger")
                root.Resources.Set("Accent", "updated");
        });

        root.Resources.Set("Accent", "trigger");

        Assert.Equal(new[] { "initial", "trigger", "updated" }, observed);
    }

    [Fact]
    public void DynamicResourceTypeMismatchIsReportedAndKeepsLastAppliedValue()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        var observed = new List<string>();
        var sink = new RecordingResourceDiagnosticSink();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, diagnosticSink: sink);

        root.Resources.Set("Accent", 42);

        var diagnostic = Assert.Single(sink.Diagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.DynamicResourceTypeMismatch, diagnostic.Code);
        Assert.Equal("Accent", diagnostic.Path);
        Assert.Equal("initial", Assert.Single(observed));
    }

    [Fact]
    public void DynamicResourceDoesNotApplyFallbackAfterDiagnosticSinkDisposesExpression()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        var observed = new List<string>();
        IDisposable? binding = null;
        var sink = new CallbackResourceDiagnosticSink(() => binding!.Dispose());
        binding = root.BindDynamicResourceWithFallback("Accent", "fallback", observed.Add, diagnosticSink: sink);

        root.Resources.Set("Accent", 42);

        Assert.Equal(new[] { "initial" }, observed);
        binding.Dispose();
    }

    [Fact]
    public void DynamicResourceStopsNonStabilizingReentrantRefreshCycle()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "initial");
        var applications = 0;
        var sink = new RecordingResourceDiagnosticSink();
        using var binding = root.BindDynamicResource<string>("Accent", value =>
        {
            applications++;
            if (value is "left" or "right")
                root.Resources.Set("Accent", value == "left" ? "right" : "left");
        }, diagnosticSink: sink);

        var exception = Assert.Throws<InvalidOperationException>(() => root.Resources.Set("Accent", "left"));

        Assert.Contains("did not stabilize", exception.Message);
        Assert.Equal(33, applications);
        Assert.Equal(WclRuntimeDiagnosticCodes.DynamicResourceDidNotStabilize, Assert.Single(sink.Diagnostics).Code);
    }

    [Fact]
    public void DynamicResourceNotificationCoalescedDuringFailedPostIsRetried()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "before");
        var dispatcher = new BlockFirstThrowResourceDispatcher();
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        Exception? firstFailure = null;
        var firstWorker = new Thread(() =>
        {
            try { root.Resources.Set("Accent", "first"); }
            catch (Exception exception) { firstFailure = exception; }
        });
        firstWorker.Start();
        Assert.True(dispatcher.FirstPostEntered.Wait(TimeSpan.FromSeconds(5)));

        var secondWorker = new Thread(() => root.Resources.Set("Accent", "latest"));
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(new[] { "before" }, observed);

        dispatcher.ReleaseFirstPost.Set();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.IsType<InvalidOperationException>(firstFailure);
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal(new[] { "before", "latest" }, observed);
    }

    private sealed class BlockFirstThrowResourceDispatcher : IWclDispatcher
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

    [Fact]
    public void FailedDynamicResourceDispatcherPostCanBeRetried()
    {
        var root = new WclStackPanel();
        root.Resources.Add("Accent", "before");
        var dispatcher = new ThrowOnceResourceDispatcher();
        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add, dispatcher);

        var firstWorker = new Thread(() => Assert.Throws<InvalidOperationException>(() => root.Resources.Set("Accent", "failed")));
        firstWorker.Start();
        Assert.True(firstWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, dispatcher.PendingCount);

        var secondWorker = new Thread(() => root.Resources.Set("Accent", "recovered"));
        secondWorker.Start();
        Assert.True(secondWorker.Join(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, dispatcher.PendingCount);
        dispatcher.Drain();

        Assert.Equal(new[] { "before", "recovered" }, observed);
    }

    private sealed class CallbackResourceDiagnosticSink(Action callback) : IWclRuntimeDiagnosticSink
    {
        public void Report(WclRuntimeDiagnostic diagnostic) => callback();
    }

    private sealed class RecordingResourceDiagnosticSink : IWclRuntimeDiagnosticSink
    {
        public List<WclRuntimeDiagnostic> Diagnostics { get; } = new();
        public void Report(WclRuntimeDiagnostic diagnostic) => Diagnostics.Add(diagnostic);
    }

    private sealed class ThrowOnceResourceDispatcher : IWclDispatcher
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

    private sealed class QueuedResourceDispatcher : IWclDispatcher
    {
        private readonly int _ownerThreadId = Environment.CurrentManagedThreadId;
        private readonly Queue<Action> _pending = new();
        public int PendingCount => _pending.Count;
        public bool CheckAccess() => Environment.CurrentManagedThreadId == _ownerThreadId;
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
}

public sealed class ThemeLookupRegressionTests
{
    [Fact]
    public void ThemeLookupUsesLocalThenMatchingThemeThenDefaultThenMerged()
    {
        var resources = new WclResourceDictionary();
        var merged = new WclResourceDictionary();
        var light = new WclResourceDictionary();
        var dark = new WclResourceDictionary();
        var fallback = new WclResourceDictionary();
        var mergedValue = new object();
        var lightValue = new object();
        var darkValue = new object();
        var fallbackValue = new object();
        var localValue = new object();

        merged.Add("Shared", mergedValue);
        light.Add("Shared", lightValue);
        dark.Add("Shared", darkValue);
        fallback.Add("FallbackOnly", fallbackValue);
        resources.AddMergedDictionary(merged);
        resources.SetThemeDictionary(WclTheme.Light, light);
        resources.SetThemeDictionary(WclTheme.Dark, dark);
        resources.SetThemeDictionary(WclTheme.Default, fallback);

        Assert.Same(lightValue, resources.Get("Shared", WclTheme.Light));
        Assert.Same(darkValue, resources.Get("Shared", WclTheme.Dark));
        Assert.Same(fallbackValue, resources.Get("FallbackOnly", WclTheme.Dark));
        Assert.Same(mergedValue, resources.Get("Shared", WclTheme.Default));

        resources.Add("Shared", localValue);
        Assert.Same(localValue, resources.Get("Shared", WclTheme.Dark));
    }

    [Fact]
    public void ThemeDictionaryChangesPropagateAndCanBeDetached()
    {
        var theme = new WclResourceDictionary();
        var owner = new WclResourceDictionary();
        owner.SetThemeDictionary(WclTheme.Dark, theme);
        var changes = 0;
        owner.Changed += (_, _) => changes++;

        theme.Add("Accent", new object());
        Assert.Equal(1, changes);
        Assert.True(owner.TryGetValue("Accent", WclTheme.Dark, out _));

        Assert.True(owner.RemoveThemeDictionary(WclTheme.Dark));
        theme.Add("Detached", new object());
        Assert.Equal(2, changes);
        Assert.False(owner.TryGetValue("Detached", WclTheme.Dark, out _));
    }

    [Fact]
    public void ThemeDictionariesRejectDuplicateInstancesAndCycles()
    {
        var owner = new WclResourceDictionary();
        var nested = new WclResourceDictionary();
        owner.SetThemeDictionary(WclTheme.Dark, nested);
        Assert.Throws<InvalidOperationException>(() => owner.AddMergedDictionary(nested));
        Assert.Throws<InvalidOperationException>(() => nested.SetThemeDictionary(WclTheme.Light, owner));
    }

    [Fact]
    public void FrameworkElementsInheritThemeAndUseItForResourceLookup()
    {
        var root = new WclStackPanel();
        var child = new WclTextBlock();
        var dark = new WclResourceDictionary();
        var light = new WclResourceDictionary();
        var darkValue = new object();
        var lightValue = new object();
        dark.Add("Accent", darkValue);
        light.Add("Accent", lightValue);
        root.Resources.SetThemeDictionary(WclTheme.Dark, dark);
        root.Resources.SetThemeDictionary(WclTheme.Light, light);
        root.RequestedTheme = WclTheme.Dark;
        root.AddChild(child);

        Assert.Equal(WclTheme.Dark, child.ActualTheme);
        Assert.Same(darkValue, child.FindResource("Accent"));

        child.RequestedTheme = WclTheme.Light;
        Assert.Equal(WclTheme.Light, child.ActualTheme);
        Assert.Same(lightValue, child.FindResource("Accent"));

        child.RequestedTheme = WclTheme.Default;
        root.RequestedTheme = WclTheme.Light;
        Assert.Equal(WclTheme.Light, child.ActualTheme);
        Assert.Same(lightValue, child.FindResource("Accent"));

        root.RemoveChild(child);
        Assert.Equal(WclTheme.Light, child.ActualTheme);
    }

}

public sealed class ResourceGraphRegressionTests
{
    [Fact]
    public void NestedThemeAndDefaultBranchesKeepTheirPrecedenceOverOuterMergedDictionaries()
    {
        var root = new WclResourceDictionary();
        var dark = new WclResourceDictionary();
        var darkMerged = new WclResourceDictionary();
        var defaults = new WclResourceDictionary();
        var outerMerged = new WclResourceDictionary();

        dark.AddMergedDictionary(darkMerged);
        root.SetThemeDictionary(WclTheme.Dark, dark);
        root.SetThemeDictionary(WclTheme.Default, defaults);
        root.AddMergedDictionary(outerMerged);

        darkMerged.Add("Accent", "dark-merged");
        defaults.Add("Accent", "default");
        outerMerged.Add("Accent", "outer-merged");

        Assert.Equal("dark-merged", root.Get("Accent", WclTheme.Dark));

        dark.RemoveMergedDictionary(darkMerged);
        Assert.Equal("default", root.Get("Accent", WclTheme.Dark));

        root.RemoveThemeDictionary(WclTheme.Default);
        Assert.Equal("outer-merged", root.Get("Accent", WclTheme.Dark));
    }

    [Fact]
    public void DynamicResourceTracksNestedMergedReplacementAndDetachesRemovedBranches()
    {
        var root = new WclStackPanel();
        var fallback = new WclResourceDictionary();
        var branch = new WclResourceDictionary();
        var initial = new WclResourceDictionary();
        var replacement = new WclResourceDictionary();
        fallback.Add("Accent", "fallback-1");
        initial.Add("Accent", "nested-1");
        replacement.Add("Accent", "nested-2");
        branch.AddMergedDictionary(initial);
        root.Resources.AddMergedDictionary(fallback);
        root.Resources.AddMergedDictionary(branch);

        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add);
        Assert.Equal(new[] { "nested-1" }, observed);

        branch.ReplaceMergedDictionaries(new[] { replacement });
        Assert.Equal(new[] { "nested-1", "nested-2" }, observed);

        initial.Set("Accent", "stale-initial");
        Assert.Equal("nested-2", observed[^1]);
        replacement.Set("Accent", "nested-3");
        Assert.Equal("nested-3", observed[^1]);

        Assert.True(branch.RemoveMergedDictionary(replacement));
        Assert.Equal("fallback-1", observed[^1]);
        replacement.Set("Accent", "stale-replacement");
        Assert.Equal("fallback-1", observed[^1]);

        fallback.Set("Accent", "fallback-2");
        Assert.Equal("fallback-2", observed[^1]);
        Assert.True(root.Resources.RemoveMergedDictionary(branch));
        branch.AddMergedDictionary(new WclResourceDictionary());
        Assert.Equal("fallback-2", observed[^1]);

        Assert.True(root.Resources.RemoveMergedDictionary(fallback));
        fallback.Set("Accent", "stale-fallback");
        Assert.Equal("fallback-2", observed[^1]);
    }

    [Fact]
    public void DynamicResourceTracksThemeDictionaryReplacementRemovalAndFallback()
    {
        var root = new WclStackPanel { RequestedTheme = WclTheme.Dark };
        var defaults = new WclResourceDictionary();
        var firstDark = new WclResourceDictionary();
        var firstDarkNested = new WclResourceDictionary();
        var replacementDark = new WclResourceDictionary();
        var replacementDarkNested = new WclResourceDictionary();
        defaults.Add("Accent", "default-1");
        firstDark.AddMergedDictionary(firstDarkNested);
        replacementDark.AddMergedDictionary(replacementDarkNested);
        firstDarkNested.Add("Accent", "dark-1");
        replacementDarkNested.Add("Accent", "dark-2");
        root.Resources.SetThemeDictionary(WclTheme.Default, defaults);
        root.Resources.SetThemeDictionary(WclTheme.Dark, firstDark);

        var observed = new List<string>();
        using var binding = root.BindDynamicResource<string>("Accent", observed.Add);
        Assert.Equal(new[] { "dark-1" }, observed);

        root.Resources.SetThemeDictionary(WclTheme.Dark, replacementDark);
        Assert.Equal("dark-2", observed[^1]);
        firstDarkNested.Set("Accent", "stale-dark-1");
        Assert.Equal("dark-2", observed[^1]);
        replacementDarkNested.Set("Accent", "dark-3");
        Assert.Equal("dark-3", observed[^1]);

        Assert.True(root.Resources.RemoveThemeDictionary(WclTheme.Dark));
        Assert.Equal("default-1", observed[^1]);
        replacementDarkNested.Set("Accent", "stale-dark-3");
        Assert.Equal("default-1", observed[^1]);
        defaults.Set("Accent", "default-2");
        Assert.Equal("default-2", observed[^1]);

        Assert.True(root.Resources.RemoveThemeDictionary(WclTheme.Default));
        defaults.Set("Accent", "stale-default");
        Assert.Equal("default-2", observed[^1]);
        Assert.Equal(new[] { "dark-1", "dark-2", "dark-3", "default-1", "default-2" }, observed);
    }
}
