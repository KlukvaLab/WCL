using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class VisualStateManagerTests
{
    private sealed class TestControl : WclControl
    {
        public int ApplyCount { get; private set; }
        protected override void OnApplyTemplate() => ApplyCount++;
    }

    [Fact]
    public void GroupsAreAttachedToTemplateRootAndStateNameSelectsState()
    {
        var control = new TestControl();
        var root = new WclStackPanel();
        var common = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var pointerOver = new WclVisualState("PointerOver");
        common.AddState(normal);
        common.AddState(pointerOver);
        WclVisualStateManager.GetVisualStateGroups(root).Add(common);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "PointerOver"));
        Assert.Same(pointerOver, common.CurrentState);
        Assert.Same(normal, common.States[0]);
        Assert.Equal(1, control.ApplyCount);
    }

    [Fact]
    public void AdaptiveStatesCanTargetAnOrdinaryPageRootAndChooseHighestMatchingBreakpoint()
    {
        var root = new WclGrid();
        var content = new WclTextBlock { Name = "Content" };
        root.AddChild(content);
        var group = new WclVisualStateGroup("WindowWidthStates");
        var compact = new WclVisualState("Compact", new WclAdaptiveTrigger(0, 0));
        compact.AddSetter(WclVisualStateManager.Setter<FrameworkElement, double>(
            "Content", FrameworkElement.WidthProperty, 240));
        var medium = new WclVisualState("Medium", new WclAdaptiveTrigger(641, 0));
        medium.AddSetter(WclVisualStateManager.Setter<FrameworkElement, double>(
            "Content", FrameworkElement.WidthProperty, 480));
        var large = new WclVisualState("Large", new WclAdaptiveTrigger(1008, 0));
        large.AddSetter(WclVisualStateManager.Setter<FrameworkElement, double>(
            "Content", FrameworkElement.WidthProperty, 900));
        group.AddState(compact);
        group.AddState(medium);
        group.AddState(large);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);

        WclVisualStateManager.UpdateAdaptiveStates(root, 640, 800);
        Assert.Same(compact, group.CurrentState);
        Assert.Equal(240, content.Width);

        WclVisualStateManager.UpdateAdaptiveStates(root, 900, 800);
        Assert.Same(medium, group.CurrentState);
        Assert.Equal(480, content.Width);

        WclVisualStateManager.UpdateAdaptiveStates(root, 1280, 800);
        Assert.Same(large, group.CurrentState);
        Assert.Equal(900, content.Width);

        WclVisualStateManager.UpdateAdaptiveStates(root, 500, 800);
        Assert.Same(compact, group.CurrentState);
        Assert.Equal(240, content.Width);
    }

    [Fact]
    public void AdaptiveTriggerRequiresBothMinimumDimensionsWhenBothAreSpecified()
    {
        var root = new WclGrid();
        var content = new WclTextBlock { Name = "Content" };
        root.AddChild(content);
        var group = new WclVisualStateGroup("WindowSizeStates");
        var baseline = new WclVisualState("Baseline", new WclAdaptiveTrigger(0, 0));
        var tablet = new WclVisualState("Tablet", new WclAdaptiveTrigger(641, 600));
        group.AddState(baseline);
        group.AddState(tablet);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);

        WclVisualStateManager.UpdateAdaptiveStates(root, 900, 599);
        Assert.Same(baseline, group.CurrentState);
        WclVisualStateManager.UpdateAdaptiveStates(root, 900, 600);
        Assert.Same(tablet, group.CurrentState);
    }

    [Fact]
    public void WindowAndContainerAdaptiveUpdatesEvaluateOnlyTheirOwnScope()
    {
        var root = new WclGrid();
        var windowGroup = new WclVisualStateGroup("WindowWidthStates");
        var windowCompact = new WclVisualState("WindowCompact",
            new WclAdaptiveTrigger(0, 0, WclAdaptiveTriggerScope.Window));
        var windowExpanded = new WclVisualState("WindowExpanded",
            new WclAdaptiveTrigger(641, 0, WclAdaptiveTriggerScope.Window));
        windowGroup.AddState(windowCompact);
        windowGroup.AddState(windowExpanded);

        var containerGroup = new WclVisualStateGroup("ContainerWidthStates");
        var containerCompact = new WclVisualState("ContainerCompact",
            new WclAdaptiveTrigger(0, 0, WclAdaptiveTriggerScope.Container));
        var containerExpanded = new WclVisualState("ContainerExpanded",
            new WclAdaptiveTrigger(320, 180, WclAdaptiveTriggerScope.Container));
        containerGroup.AddState(containerCompact);
        containerGroup.AddState(containerExpanded);

        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(windowGroup);
        groups.Add(containerGroup);

        WclVisualStateManager.UpdateContainerAdaptiveStates(root, 0, 0);
        WclVisualStateManager.UpdateAdaptiveStates(root, 800, 600);
        Assert.Same(windowExpanded, windowGroup.CurrentState);
        Assert.Same(containerCompact, containerGroup.CurrentState);

        WclVisualStateManager.UpdateContainerAdaptiveStates(root, 400, 200);
        Assert.Same(containerExpanded, containerGroup.CurrentState);
        WclVisualStateManager.UpdateAdaptiveStates(root, 500, 600);
        Assert.Same(windowCompact, windowGroup.CurrentState);
        Assert.Same(containerExpanded, containerGroup.CurrentState);

        WclVisualStateManager.UpdateContainerAdaptiveStates(root, 300, 200);
        Assert.Same(containerCompact, containerGroup.CurrentState);
    }

    [Fact]
    public void GeneratedDurationIsStoredAndRejectsOutOfRangeValues()
    {
        var group = new WclVisualStateGroup("CommonStates");
        group.GeneratedDuration = TimeSpan.FromMilliseconds(250);

        Assert.Equal(TimeSpan.FromMilliseconds(250), group.GeneratedDuration);
        Assert.Throws<ArgumentOutOfRangeException>(() => group.GeneratedDuration = TimeSpan.FromMinutes(2));
        Assert.Throws<ArgumentOutOfRangeException>(() => group.GeneratedDuration = TimeSpan.FromMilliseconds(-1));
    }

    [Fact]
    public void IndependentGroupsCanHoldStatesAtTheSameTime()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var common = new WclVisualStateGroup("CommonStates");
        var focused = new WclVisualStateGroup("FocusStates");
        var pointerOver = new WclVisualState("PointerOver");
        var focusedState = new WclVisualState("Focused");
        common.AddState(pointerOver);
        focused.AddState(focusedState);
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(common);
        groups.Add(focused);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "PointerOver"));
        Assert.True(WclVisualStateManager.GoToState(control, "Focused"));

        Assert.Same(pointerOver, common.CurrentState);
        Assert.Same(focusedState, focused.CurrentState);
    }

    [Fact]
    public void UnknownStateReturnsFalseWithoutChangingCurrentState()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        group.AddState(normal);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);
        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));

        Assert.False(WclVisualStateManager.GoToState(control, "Missing"));
        Assert.Same(normal, group.CurrentState);
    }

    [Fact]
    public void StateChangeDoesNotReapplyOrReplaceTemplate()
    {
        var control = new TestControl();
        var root = new WclTextBlock { Text = "root" };
        var group = new WclVisualStateGroup("CommonStates");
        group.AddState(new WclVisualState("Normal"));
        group.AddState(new WclVisualState("Disabled"));
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);
        var applyCount = control.ApplyCount;

        Assert.True(WclVisualStateManager.GoToState(control, "Disabled"));

        Assert.Equal(applyCount, control.ApplyCount);
        Assert.Same(root, control.PresentedContent);
        Assert.Equal("root", root.Text);
    }

    [Fact]
    public void GroupScopedTransitionOnlyChangesTheRequestedGroup()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var common = new WclVisualStateGroup("CommonStates");
        var focus = new WclVisualStateGroup("FocusStates");
        var commonNormal = new WclVisualState("Normal");
        var unfocused = new WclVisualState("Unfocused");
        var focused = new WclVisualState("Focused");
        common.AddState(commonNormal);
        focus.AddState(unfocused);
        focus.AddState(focused);
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(common);
        groups.Add(focus);
        control.Template = new WclControlTemplate(_ => root);

        Assert.True(WclVisualStateManager.GoToState(control, "CommonStates", "Normal"));
        Assert.True(WclVisualStateManager.GoToState(control, "FocusStates", "Unfocused"));
        Assert.True(WclVisualStateManager.GoToState(control, "FocusStates", "Focused"));

        Assert.Same(commonNormal, common.CurrentState);
        Assert.Same(focused, focus.CurrentState);
        Assert.False(WclVisualStateManager.GoToState(control, "MissingGroup", "Normal"));
    }

    [Fact]
    public void DuplicateGroupAndStateNamesAreRejectedWithinTheirCollections()
    {
        var root = new WclTextBlock();
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        groups.Add(new WclVisualStateGroup("CommonStates"));
        Assert.Throws<InvalidOperationException>(() => groups.Add(new WclVisualStateGroup("CommonStates")));

        var group = new WclVisualStateGroup("FocusStates");
        group.AddState(new WclVisualState("Focused"));
        Assert.Throws<InvalidOperationException>(() => group.AddState(new WclVisualState("Focused")));
    }

    [Fact]
    public void GroupCannotBeAttachedToTwoTemplateRoots()
    {
        var firstRoot = new WclTextBlock();
        var secondRoot = new WclTextBlock();
        var group = new WclVisualStateGroup("CommonStates");
        group.AddState(new WclVisualState("Normal"));
        WclVisualStateManager.GetVisualStateGroups(firstRoot).Add(group);

        Assert.Throws<InvalidOperationException>(() =>
            WclVisualStateManager.GetVisualStateGroups(secondRoot).Add(group));
    }

    [Fact]
    public void StateNamesMustBeUniqueAcrossGroupsOnOneRoot()
    {
        var root = new WclTextBlock();
        var groups = WclVisualStateManager.GetVisualStateGroups(root);
        var first = new WclVisualStateGroup("CommonStates");
        first.AddState(new WclVisualState("Normal"));
        groups.Add(first);

        var second = new WclVisualStateGroup("FocusStates");
        second.AddState(new WclVisualState("Normal"));
        Assert.Throws<InvalidOperationException>(() => groups.Add(second));
    }

    [Fact]
    public void StateChangesRaiseChangingAndChangedEventsInOrder()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var hover = new WclVisualState("PointerOver");
        group.AddState(normal);
        group.AddState(hover);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        var events = new List<string>();
        group.CurrentStateChanging += (_, args) =>
        {
            events.Add("changing");
            Assert.Null(args.OldState);
            Assert.Same(normal, args.NewState);
        };
        group.CurrentStateChanged += (_, args) =>
        {
            events.Add("changed");
            Assert.Same(normal, args.NewState);
            Assert.Same(normal, group.CurrentState);
        };

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Equal(new[] { "changing", "changed" }, events);
    }

    [Fact]
    public void CurrentStateChangingCannotStartNestedTransitionButChangedCan()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var group = new WclVisualStateGroup("CommonStates");
        var normal = new WclVisualState("Normal");
        var pointerOver = new WclVisualState("PointerOver");
        group.AddState(normal);
        group.AddState(pointerOver);
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Template = new WclControlTemplate(_ => root);

        EventHandler<WclVisualStateChangedEventArgs>? changing = null;
        changing = (_, _) => WclVisualStateManager.GoToState(control, "PointerOver");
        group.CurrentStateChanging += changing;
        Assert.Throws<InvalidOperationException>(() => WclVisualStateManager.GoToState(control, "Normal"));
        group.CurrentStateChanging -= changing;
        Assert.Null(group.CurrentState);

        group.CurrentStateChanged += (_, args) =>
        {
            if (ReferenceEquals(args.NewState, normal))
                Assert.True(WclVisualStateManager.GoToState(control, "PointerOver"));
        };

        Assert.True(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Same(pointerOver, group.CurrentState);
    }

    [Fact]
    public void ContentWithoutControlTemplateCannotExposeVisualStates()
    {
        var control = new TestControl();
        var root = new WclTextBlock();
        var group = new WclVisualStateGroup("CommonStates");
        group.AddState(new WclVisualState("Normal"));
        WclVisualStateManager.GetVisualStateGroups(root).Add(group);
        control.Content = root;

        Assert.False(WclVisualStateManager.GoToState(control, "Normal"));
        Assert.Null(group.CurrentState);
    }

    [Fact]
    public void MissingTemplateOrGroupsReturnsFalse()
    {
        var control = new TestControl();
        Assert.False(WclVisualStateManager.GoToState(control, "Normal"));

        control.Template = new WclControlTemplate(_ => new WclTextBlock());
        Assert.False(WclVisualStateManager.GoToState(control, "Normal"));
    }
}
