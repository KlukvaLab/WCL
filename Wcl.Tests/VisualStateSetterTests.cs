using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class VisualStateSetterTests
{
    [Fact]
    public void SwitchingStateAppliesNewValueAndRestoresLocalValue()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "local" };
        part.Text = "local";
        part.SetValue(WclTextBlock.TextProperty, "local");
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var hover = new WclVisualState("PointerOver");
        normal.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "normal"));
        hover.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "hover"));
        group.AddState(normal);
        group.AddState(hover);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Equal("normal", part.Text);
        Assert.True(WclVisualStateManager.GoToState(control, "PointerOver"));
        Assert.Equal("hover", part.Text);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Equal("normal", part.Text);
        Assert.True(part.HasLocalValue(WclTextBlock.TextProperty));
    }

    [Fact]
    public void IndependentGroupsSharingAPropertyUseLastAppliedOverlayAndRevealRemainingSource()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "base" };
        var common = new WclVisualStateGroup("CommonStates");
        var focus = new WclVisualStateGroup("FocusStates");

        var normal = new WclVisualState("Normal");
        var hover = new WclVisualState("PointerOver");
        var noSetter = new WclVisualState("NoSetter");
        normal.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "normal"));
        hover.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "hover"));
        common.AddState(normal);
        common.AddState(hover);
        common.AddState(noSetter);

        var unfocused = new WclVisualState("Unfocused");
        var focused = new WclVisualState("Focused");
        focused.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "focused"));
        focus.AddState(unfocused);
        focus.AddState(focused);

        var root = new WclStackPanel();
        root.AddChild(part);
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(common);
        groups.Add(focus);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "CommonStates", "Normal"));
        Assert.Equal("normal", part.Text);
        Assert.True(WclVisualStateManager.GoToState(control, "FocusStates", "Focused"));
        Assert.Equal("focused", part.Text);

        // Re-applying the common group promotes its source above the focused group.
        Assert.True(WclVisualStateManager.GoToState(control, "CommonStates", "PointerOver"));
        Assert.Equal("hover", part.Text);

        // Clearing the latest source reveals the still-active source from the other group.
        Assert.True(WclVisualStateManager.GoToState(control, "FocusStates", "Unfocused"));
        Assert.Equal("hover", part.Text);
        Assert.True(part.HasVisualStateValue(WclTextBlock.TextProperty, common));
        Assert.False(part.HasVisualStateValue(WclTextBlock.TextProperty, focus));

        // Clearing the remaining group finally reveals the local value.
        Assert.True(WclVisualStateManager.GoToState(control, "CommonStates", "Normal"));
        Assert.Equal("normal", part.Text);
        Assert.True(WclVisualStateManager.GoToState(control, "CommonStates", "NoSetter"));
        Assert.Equal("base", part.Text);
    }

    [Fact]
    public void CurrentStateChangedHandlerFailureDoesNotRollbackCommittedState()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "base" };
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var empty = new WclVisualState("Empty");
        normal.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "normal"));
        group.AddState(normal);
        group.AddState(empty);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        EventHandler<WclVisualStateChangedEventArgs> handler = (_, _) =>
            throw new InvalidOperationException("Post-commit listener failure.");
        group.CurrentStateChanged += handler;

        Assert.Throws<InvalidOperationException>(() =>
            WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Same(normal, group.CurrentState);
        Assert.Equal("normal", part.Text);
        Assert.True(part.HasVisualStateValue(WclTextBlock.TextProperty, group));

        group.CurrentStateChanged -= handler;
        Assert.True(WclVisualStateManager.GoToState(control, "Empty"));
        Assert.Same(empty, group.CurrentState);
        Assert.Equal("base", part.Text);
        Assert.False(part.HasVisualStateValue(WclTextBlock.TextProperty, group));
    }

    [Fact]
    public void LeavingStateWithoutSetterRestoresLatestLocalValue()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "initial" };
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var disabled = new WclVisualState("Disabled");
        normal.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "state"));
        group.AddState(normal);
        group.AddState(disabled);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        part.Text = "changed-local";
        Assert.Equal("state", part.Text);
        Assert.True(WclVisualStateManager.GoToState(control, "Disabled"));
        Assert.Equal("changed-local", part.Text);
    }

    [Fact]
    public void MissingOrWrongTargetDoesNotChangeCurrentStateOrOldValue()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "initial" };
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var bad = new WclVisualState("Bad");
        normal.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "normal"));
        bad.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Missing", WclTextBlock.TextProperty, "bad"));
        group.AddState(normal);
        group.AddState(bad);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);
        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));

        Assert.Throws<InvalidOperationException>(() => WclVisualStateManager.GoToState(control, "Bad"));
        Assert.Same(normal, group.CurrentState);
        Assert.Equal("normal", part.Text);
    }

    [Fact]
    public void VisualStateCollectionsAreStableSnapshotsAndConfigurationIsThreadAffine()
    {
        var state = new WclVisualState("Ready");
        state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "ready"));
        var settersSnapshot = state.Setters;
        state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, double>(
            "Label", FrameworkElement.OpacityProperty, 0.5));
        Assert.Single(settersSnapshot);
        Assert.Equal(2, state.Setters.Count);

        var group = new WclVisualStateGroup("CommonStates");
        group.AddState(state);
        var statesSnapshot = group.States;
        var disabled = new WclVisualState("Disabled");
        group.AddState(disabled);
        Assert.Single(statesSnapshot);
        Assert.Equal(2, group.States.Count);

        var root = new WclStackPanel();
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(group);
        var groupsSnapshot = groups.Groups;
        var focusGroup = new WclVisualStateGroup("FocusStates");
        groups.Add(focusGroup);
        Assert.Single(groupsSnapshot);
        Assert.Equal(2, groups.Groups.Count);

        Exception? stateError = null;
        Exception? groupError = null;
        Exception? collectionError = null;
        var worker = new Thread(() =>
        {
            try { state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, bool>(
                "Label", FrameworkElement.IsHitTestVisibleProperty, true)); }
            catch (Exception exception) { stateError = exception; }
            try { group.AddState(new WclVisualState("Worker")); }
            catch (Exception exception) { groupError = exception; }
            try { groups.Add(new WclVisualStateGroup("WorkerGroup")); }
            catch (Exception exception) { collectionError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(stateError);
        Assert.IsType<InvalidOperationException>(groupError);
        Assert.IsType<InvalidOperationException>(collectionError);
        Assert.Equal(2, state.Setters.Count);
        Assert.Equal(2, group.States.Count);
        Assert.Equal(2, groups.Groups.Count);
    }

    [Fact]
    public void VisualStateRejectsDuplicateSettersForTheSameTargetAndProperty()
    {
        var state = new WclVisualState("Duplicate");
        state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "First", WclTextBlock.TextProperty, "one"));

        Assert.Throws<InvalidOperationException>(() =>
            state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
                "First", WclTextBlock.TextProperty, "two")));

        // The same property on a different target and a different property on the same
        // target remain independent setters within one state.
        state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Second", WclTextBlock.TextProperty, "three"));
        state.AddSetter(WclVisualStateManager.Setter<WclTextBlock, double>(
            "First", FrameworkElement.OpacityProperty, 0.5));
        Assert.Equal(3, state.Setters.Count);
    }

    [Fact]
    public void PublicCreateFactoryProducesAUsableSetter()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label", Text = "initial" };
        var group = new WclVisualStateGroup("CommonStates");
        var state = new WclVisualState("Ready");
        state.AddSetter(WclVisualStateSetter.Create<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "from public factory"));
        group.AddState(state);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Ready"));
        Assert.Equal("from public factory", part.Text);
    }

    [Fact]
    public void NullableDependencyPropertyCanBeSetToNull()
    {
        var control = new WclButton();
        var presenter = new WclContentPresenter { Content = "initial" };
        var group = new WclVisualStateGroup("ContentStates");
        var clear = new WclVisualState("Clear");
        clear.AddSetter(WclVisualStateManager.Setter<WclContentPresenter, object?>(
            "Presenter", WclContentPresenter.ContentProperty, null));
        group.AddState(clear);
        var root = new WclStackPanel();
        presenter.Name = "Presenter";
        root.AddChild(presenter);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Clear"));
        Assert.Null(presenter.Content);
    }

    [Fact]
    public void MultiPropertyTransitionRollsBackEarlierSettersWhenLaterCallbackThrows()
    {
        var control = new WclButton();
        var part = new TransactionalStatePart { Name = "Part" };
        var group = new WclVisualStateGroup("CommonStates");
        var initial = new WclVisualState("Normal");
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "old-first"));
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.SecondProperty, "old-second"));

        var failing = new WclVisualState("PointerOver");
        failing.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "new-first"));
        failing.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.SecondProperty, "fail-apply"));

        group.AddState(initial);
        group.AddState(failing);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Throws<InvalidOperationException>(() => WclVisualStateManager.GoToState(control, "PointerOver"));

        Assert.Same(initial, group.CurrentState);
        Assert.Equal("old-first", part.GetValue(TransactionalStatePart.FirstProperty));
        Assert.Equal("old-second", part.GetValue(TransactionalStatePart.SecondProperty));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.FirstProperty, group));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.SecondProperty, group));
    }

    [Fact]
    public void MultiPropertyRollbackAggregatesRollbackCallbackFailuresAfterRestoringStorage()
    {
        var control = new WclButton();
        var part = new TransactionalStatePart { Name = "Part" };
        var group = new WclVisualStateGroup("CommonStates");
        var initial = new WclVisualState("Normal");
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "old-first"));
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.SecondProperty, "old-second"));
        var failing = new WclVisualState("PointerOver");
        failing.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "new-first"));
        failing.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.SecondProperty, "fail-apply"));
        group.AddState(initial);
        group.AddState(failing);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        TransactionalStatePart.ThrowWhenFirstRestored = true;
        try
        {
            var exception = Assert.Throws<AggregateException>(() =>
                WclVisualStateManager.GoToState(control, "PointerOver"));
            Assert.Equal(2, exception.InnerExceptions.Count);
        }
        finally
        {
            TransactionalStatePart.ThrowWhenFirstRestored = false;
        }

        Assert.Same(initial, group.CurrentState);
        Assert.Equal("old-first", part.GetValue(TransactionalStatePart.FirstProperty));
        Assert.Equal("old-second", part.GetValue(TransactionalStatePart.SecondProperty));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.FirstProperty, group));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.SecondProperty, group));
    }

    [Fact]
    public void MultiPropertyTransitionRollsBackWhenClearingPreviousStateThrows()
    {
        var control = new WclButton();
        var part = new TransactionalStatePart { Name = "Part" };
        var group = new WclVisualStateGroup("CommonStates");
        var initial = new WclVisualState("Normal");
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "old-first"));
        initial.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.SecondProperty, "old-second"));
        var next = new WclVisualState("Disabled");
        next.AddSetter(WclVisualStateManager.Setter<TransactionalStatePart, string>(
            "Part", TransactionalStatePart.FirstProperty, "new-first"));
        group.AddState(initial);
        group.AddState(next);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        TransactionalStatePart.ThrowWhenSecondCleared = true;
        try
        {
            Assert.Throws<InvalidOperationException>(() => WclVisualStateManager.GoToState(control, "Disabled"));
        }
        finally
        {
            TransactionalStatePart.ThrowWhenSecondCleared = false;
        }

        Assert.Same(initial, group.CurrentState);
        Assert.Equal("old-first", part.GetValue(TransactionalStatePart.FirstProperty));
        Assert.Equal("old-second", part.GetValue(TransactionalStatePart.SecondProperty));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.FirstProperty, group));
        Assert.True(part.HasVisualStateValue(TransactionalStatePart.SecondProperty, group));
    }

    [Fact]
    public void ReentrantTransitionFromPropertyChangedCallbackDoesNotLeakSecondOverlay()
    {
        var control = new WclButton();
        var part = new ReentrantStatePart { Name = "Part" };
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var pointerOver = new WclVisualState("PointerOver");
        normal.AddSetter(WclVisualStateManager.Setter<ReentrantStatePart, string>(
            "Part", ReentrantStatePart.PrimaryProperty, "normal"));
        pointerOver.AddSetter(WclVisualStateManager.Setter<ReentrantStatePart, string>(
            "Part", ReentrantStatePart.SecondaryProperty, "hover"));
        group.AddState(normal);
        group.AddState(pointerOver);
        var root = new WclStackPanel();
        root.AddChild(part);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        ReentrantStatePart.OnPrimaryChanged = () =>
            Assert.Throws<InvalidOperationException>(() =>
                WclVisualStateManager.GoToState(control, "PointerOver"));
        try
        {
            Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        }
        finally
        {
            ReentrantStatePart.OnPrimaryChanged = null;
        }

        Assert.Same(normal, group.CurrentState);
        Assert.Equal("normal", part.GetValue(ReentrantStatePart.PrimaryProperty));
        Assert.Equal("base-secondary", part.GetValue(ReentrantStatePart.SecondaryProperty));
        Assert.False(part.HasVisualStateValue(ReentrantStatePart.SecondaryProperty, group));
    }

    [Fact]
    public void IndependentGroupsCanSetDifferentProperties()
    {
        var control = new WclButton();
        var part = new WclTextBlock { Name = "Label" };
        var common = new WclVisualStateGroup("CommonStates");
        var focus = new WclVisualStateGroup("FocusStates");
        var hover = new WclVisualState("PointerOver");
        var focused = new WclVisualState("Focused");
        hover.AddSetter(WclVisualStateManager.Setter<WclTextBlock, string>(
            "Label", WclTextBlock.TextProperty, "hover"));
        focused.AddSetter(WclVisualStateManager.Setter<WclTextBlock, double>(
            "Label", FrameworkElement.OpacityProperty, 0.5));
        common.AddState(hover);
        focus.AddState(focused);
        var root = new WclStackPanel();
        root.AddChild(part);
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(common);
        groups.Add(focus);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "PointerOver"));
        Assert.True(WclVisualStateManager.GoToState(control, "Focused"));
        Assert.Equal("hover", part.Text);
        Assert.Equal(0.5, part.Opacity);
    }

    private sealed class ReentrantStatePart : FrameworkElement
    {
        public static Action? OnPrimaryChanged { get; set; }

        public static readonly DependencyProperty<string> PrimaryProperty =
            DependencyProperty<string>.Register<ReentrantStatePart>(
                "Primary", new PropertyMetadata<string>("base-primary", propertyChanged: (_, _, _) => OnPrimaryChanged?.Invoke()));

        public static readonly DependencyProperty<string> SecondaryProperty =
            DependencyProperty<string>.Register<ReentrantStatePart>(
                "Secondary", new PropertyMetadata<string>("base-secondary"));
    }

    private sealed class TransactionalStatePart : FrameworkElement
    {
        public static bool ThrowWhenFirstRestored { get; set; }
        public static bool ThrowWhenSecondCleared { get; set; }

        public static readonly DependencyProperty<string> FirstProperty =
            DependencyProperty<string>.Register<TransactionalStatePart>(
                "First",
                new PropertyMetadata<string>("base-first", propertyChanged: (_, _, newValue) =>
                {
                    if (ThrowWhenFirstRestored && newValue == "old-first")
                        throw new InvalidOperationException("Synthetic rollback callback failure.");
                }));

        public static readonly DependencyProperty<string> SecondProperty =
            DependencyProperty<string>.Register<TransactionalStatePart>(
                "Second",
                new PropertyMetadata<string>("base-second", propertyChanged: (_, _, newValue) =>
                {
                    if (newValue == "fail-apply" ||
                        (ThrowWhenSecondCleared && newValue == "base-second"))
                        throw new InvalidOperationException("Synthetic visual-state callback failure.");
                }));
    }
}
