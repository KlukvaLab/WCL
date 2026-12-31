using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclFocusManagerTests
{
    [Fact]
    public void TabStopsUseTabIndexThenStableVisualOrderAndWrapInBothDirections()
    {
        var root = new WclStackPanel();
        var defaultIndexButton = new WclButton();
        var secondIndexButton = new WclButton { TabIndex = 2 };
        var zeroIndexButton = new WclButton { TabIndex = 0 };
        var firstIndexLabel = new WclTextBlock { Focusable = true, TabIndex = 1 };
        root.AddChild(defaultIndexButton);
        root.AddChild(secondIndexButton);
        root.AddChild(zeroIndexButton);
        root.AddChild(firstIndexLabel);

        using var focusManager = new WclFocusManager(root);
        Assert.Equal(
            new FrameworkElement[] { defaultIndexButton, zeroIndexButton, firstIndexLabel, secondIndexButton },
            focusManager.GetTabStops());

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(defaultIndexButton, focusManager.FocusedElement);
        Assert.True(defaultIndexButton.IsFocused);

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(zeroIndexButton, focusManager.FocusedElement);
        Assert.False(defaultIndexButton.IsFocused);
        Assert.True(zeroIndexButton.IsFocused);

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(firstIndexLabel, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Previous));
        Assert.Same(zeroIndexButton, focusManager.FocusedElement);

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Previous));
        Assert.Same(defaultIndexButton, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Previous));
        Assert.Same(secondIndexButton, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(defaultIndexButton, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationMovesToNearestElementByDirectionWithoutWrapping()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Vertical };
        var first = new WclButton { Height = 20, Width = 40 };
        var second = new WclButton { Height = 20, Width = 40 };
        var third = new WclButton { Height = 20, Width = 40 };
        root.AddChild(first);
        root.AddChild(second);
        root.AddChild(third);
        root.Measure(new WclSize(100, 100));
        root.Arrange(new WclRect(0, 0, 100, 100));

        var host = new AcceptingFocusHost();
        using var focusManager = new WclFocusManager(root, host);
        Assert.True(focusManager.TryFocus(first));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(second, focusManager.FocusedElement);
        Assert.Equal(WclFocusNavigationMethod.Directional, host.Methods[^1]);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(third, focusManager.FocusedElement);
        Assert.False(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(third, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Up));
        Assert.Same(second, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationUsesNestedRenderTransformsAndTransformGroups()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Vertical };
        var first = new WclButton { Width = 40, Height = 20 };
        var transformed = new WclButton
        {
            Width = 40,
            Height = 20,
            RenderTransform = new WclTransformGroup(new WclTransform[]
            {
                new WclScaleTransform(1.5, 1.5),
                new WclTranslateTransform(0, -50)
            })
        };
        root.AddChild(first);
        root.AddChild(transformed);
        root.Measure(new WclSize(100, 100));
        root.Arrange(new WclRect(0, 0, 100, 100));
        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(first));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Up));
        Assert.Same(transformed, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(first, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationExcludesElementsFullyOutsideTransformedClipAncestors()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Vertical };
        var first = new WclButton { Width = 40, Height = 20 };
        var clipped = new WclButton
        {
            Width = 40,
            Height = 20,
            RenderTransform = new WclTranslateTransform(0, 100)
        };
        var clipHost = new WclBorder
        {
            Width = 50,
            Height = 20,
            ClipToBounds = true,
            Content = clipped
        };
        var visible = new WclButton { Width = 40, Height = 20 };
        root.AddChild(first);
        root.AddChild(clipHost);
        root.AddChild(visible);
        root.Measure(new WclSize(100, 120));
        root.Arrange(new WclRect(0, 0, 100, 120));
        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(first));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(visible, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationSupportsLeftAndRight()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Horizontal };
        var first = new WclButton { Width = 20, Height = 40 };
        var second = new WclButton { Width = 20, Height = 40 };
        var third = new WclButton { Width = 20, Height = 40 };
        root.AddChild(first); root.AddChild(second); root.AddChild(third);
        root.Measure(new WclSize(100, 100));
        root.Arrange(new WclRect(0, 0, 100, 100));
        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(third));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Left));
        Assert.Same(second, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Left));
        Assert.Same(first, focusManager.FocusedElement);
        Assert.False(focusManager.MoveFocus(WclFocusNavigationDirection.Left));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(second, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationPrefersOverlappingBeamThenNearestCandidate()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Vertical };
        var start = new WclButton { Width = 40, Height = 20 };
        var nearOffAxis = new WclButton { Width = 40, Height = 20, Margin = new WclThickness(60, 0, 0, 0) };
        var aligned = new WclButton { Width = 40, Height = 20 };
        root.AddChild(start);
        root.AddChild(nearOffAxis);
        root.AddChild(aligned);
        root.Measure(new WclSize(200, 100));
        root.Arrange(new WclRect(0, 0, 200, 100));

        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(start));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Down));
        Assert.Same(aligned, focusManager.FocusedElement);
    }

    [Fact]
    public void TabStopsExcludeNegativeIndexDisabledAndNonVisibleElementsIncludingAncestors()
    {
        var root = new WclStackPanel();
        var visible = new WclButton();
        var negativeIndex = new WclButton { TabIndex = -1 };
        var explicitlyNotFocusable = new WclButton { Focusable = false };
        var hidden = new WclButton { Visibility = WclVisibility.Hidden };
        var collapsed = new WclButton { Visibility = WclVisibility.Collapsed };
        var disabledParent = new WclStackPanel { IsEnabled = false };
        var disabledChild = new WclButton();
        var hiddenParent = new WclStackPanel { Visibility = WclVisibility.Hidden };
        var hiddenDescendant = new WclButton();
        disabledParent.AddChild(disabledChild);
        hiddenParent.AddChild(hiddenDescendant);

        root.AddChild(visible);
        root.AddChild(negativeIndex);
        root.AddChild(explicitlyNotFocusable);
        root.AddChild(hidden);
        root.AddChild(collapsed);
        root.AddChild(disabledParent);
        root.AddChild(hiddenParent);

        using var focusManager = new WclFocusManager(root);
        Assert.Equal(new FrameworkElement[] { visible }, focusManager.GetTabStops());
        Assert.False(focusManager.TryFocus(disabledChild));
        Assert.False(focusManager.TryFocus(hiddenDescendant));
        Assert.False(focusManager.TryFocus(hidden));
        Assert.False(focusManager.TryFocus(collapsed));
        Assert.False(focusManager.TryFocus(negativeIndex));
        Assert.False(focusManager.TryFocus(explicitlyNotFocusable));
        Assert.True(focusManager.TryFocus(visible));

        disabledParent.IsEnabled = true;
        hiddenParent.Visibility = WclVisibility.Visible;
        Assert.Contains(disabledChild, focusManager.GetTabStops());
        Assert.Contains(hiddenDescendant, focusManager.GetTabStops());
    }

    [Fact]
    public void FocusManagerTracksTreeMutationAndClearsFocusWhenFocusedElementLeavesScope()
    {
        var root = new WclStackPanel();
        var first = new WclButton();
        var second = new WclButton();
        root.AddChild(first);
        using var focusManager = new WclFocusManager(root);
        var changes = new List<WclFocusedElementChangedEventArgs>();
        focusManager.FocusedElementChanged += (_, args) => changes.Add(args);

        Assert.True(focusManager.TryFocus(first));
        Assert.Same(first, focusManager.FocusedElement);
        Assert.True(root.RemoveChild(first));
        Assert.Null(focusManager.FocusedElement);
        Assert.False(first.IsFocused);
        Assert.Empty(focusManager.GetTabStops());

        root.AddChild(second);
        Assert.Equal(new FrameworkElement[] { second }, focusManager.GetTabStops());
        Assert.True(focusManager.TryFocus(second));
        Assert.Same(second, focusManager.FocusedElement);
        Assert.Equal(3, changes.Count);
        Assert.Same(first, changes[0].NewElement);
        Assert.Same(first, changes[1].OldElement);
        Assert.Null(changes[1].NewElement);
        Assert.Same(second, changes[2].NewElement);
    }

    [Fact]
    public void FocusManagerPassesFocusReasonToPlatformHostAndReordersLiveTabIndexChanges()
    {
        var root = new WclStackPanel();
        var first = new WclButton();
        var second = new WclButton();
        root.AddChild(first);
        root.AddChild(second);
        var host = new AcceptingFocusHost();
        using var focusManager = new WclFocusManager(root, host);

        Assert.Equal(new FrameworkElement[] { first, second }, focusManager.GetTabStops());
        Assert.True(focusManager.TryFocus(first));
        Assert.Equal(WclFocusNavigationMethod.Programmatic, host.Methods[^1]);

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(second, focusManager.FocusedElement);
        Assert.Equal(WclFocusNavigationMethod.Tab, host.Methods[^1]);

        Assert.True(focusManager.TryFocus(first, WclFocusNavigationMethod.Directional));
        Assert.Equal(WclFocusNavigationMethod.Directional, host.Methods[^1]);
        Assert.True(focusManager.TryFocus(second, WclFocusNavigationMethod.Pointer));
        Assert.Equal(WclFocusNavigationMethod.Pointer, host.Methods[^1]);

        first.TabIndex = 0;
        second.TabIndex = -1;
        Assert.Equal(new FrameworkElement[] { first }, focusManager.GetTabStops());
        Assert.Null(focusManager.FocusedElement);
    }

    [Fact]
    public void FocusManagerClearsFocusWhenFocusableEnabledOrVisibilityChangesMakeTargetIneligible()
    {
        var root = new WclStackPanel();
        var button = new WclButton();
        root.AddChild(button);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(button));
        button.Focusable = false;
        Assert.Null(focusManager.FocusedElement);
        Assert.False(button.IsFocused);
        Assert.Empty(focusManager.GetTabStops());

        button.Focusable = true;
        Assert.Contains(button, focusManager.GetTabStops());
        Assert.True(focusManager.TryFocus(button));
        root.IsEnabled = false;
        Assert.Null(focusManager.FocusedElement);
        Assert.False(button.IsFocused);
        Assert.Empty(focusManager.GetTabStops());

        root.IsEnabled = true;
        Assert.True(focusManager.TryFocus(button));
        root.Visibility = WclVisibility.Collapsed;
        Assert.Null(focusManager.FocusedElement);
        Assert.False(button.IsFocused);
        Assert.Empty(focusManager.GetTabStops());
    }

    [Fact]
    public void FocusManagerRejectsTargetsOutsideItsScopeAndHonorsHostFailure()
    {
        var root = new WclStackPanel();
        var button = new WclButton();
        var outside = new WclButton();
        root.AddChild(button);
        var host = new RejectingFocusHost();
        using var focusManager = new WclFocusManager(root, host);

        Assert.False(focusManager.TryFocus(outside));
        Assert.False(button.IsFocused);
        Assert.False(focusManager.TryFocus(button));
        Assert.Null(focusManager.FocusedElement);
        Assert.Equal(1, host.FocusAttempts);

        focusManager.ClearFocus();
        Assert.Equal(1, host.ClearAttempts);
        Assert.Throws<ArgumentException>(() => focusManager.NotifyFocusedElementChangedFromPlatform(outside));
    }

    [Fact]
    public void FocusManagerMirrorsPlatformFocusAndReleasesSubscriptionsOnDispose()
    {
        var root = new WclStackPanel();
        var first = new WclButton();
        var second = new WclButton();
        root.AddChild(first);
        root.AddChild(second);
        var host = new AcceptingFocusHost();
        var focusManager = new WclFocusManager(root, host);

        focusManager.NotifyFocusedElementChangedFromPlatform(first);
        Assert.Same(first, focusManager.FocusedElement);
        Assert.True(first.IsFocused);
        focusManager.NotifyFocusedElementChangedFromPlatform(second);
        Assert.False(first.IsFocused);
        Assert.True(second.IsFocused);
        Assert.Same(second, focusManager.FocusedElement);

        focusManager.Dispose();
        Assert.False(second.IsFocused);
        Assert.Equal(1, host.ClearAttempts);
        Assert.Throws<ObjectDisposedException>(() => focusManager.GetTabStops());

        var third = new WclButton();
        root.AddChild(third);
        Assert.False(third.IsFocused);
    }

    [Fact]
    public void RepeatedDisposeStillRequiresTheFocusManagerOwnerThread()
    {
        var root = new WclStackPanel();
        var focusManager = new WclFocusManager(root);
        focusManager.Dispose();

        Exception? disposeError = null;
        var worker = new Thread(() =>
        {
            try { focusManager.Dispose(); }
            catch (Exception exception) { disposeError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(disposeError);
        Assert.Throws<ObjectDisposedException>(() => focusManager.GetTabStops());

        // Idempotence is retained on the owning thread.
        focusManager.Dispose();
    }

    [Fact]
    public void NestedFocusScopesRememberTheirLastFocusedDescendantsAndCanRestoreThem()
    {
        var root = new WclStackPanel();
        var outerScope = new WclStackPanel();
        var innerScope = new WclStackPanel();
        var innerFirst = new WclButton();
        var innerSecond = new WclButton();
        var outerButton = new WclButton();
        var outsideButton = new WclButton();
        WclFocusManager.SetIsFocusScope(outerScope, true);
        WclFocusManager.SetIsFocusScope(innerScope, true);
        innerScope.AddChild(innerFirst);
        innerScope.AddChild(innerSecond);
        outerScope.AddChild(innerScope);
        outerScope.AddChild(outerButton);
        root.AddChild(outerScope);
        root.AddChild(outsideButton);

        using var focusManager = new WclFocusManager(root);
        Assert.Null(focusManager.ActiveFocusScope);
        Assert.True(focusManager.TryFocus(innerFirst));
        Assert.Same(innerScope, focusManager.ActiveFocusScope);
        Assert.Same(innerFirst, focusManager.GetFocusedElementForScope(innerScope));
        Assert.Same(innerFirst, focusManager.GetFocusedElementForScope(outerScope));
        Assert.Same(innerFirst, focusManager.GetFocusedElementForScope(root));

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(innerSecond, focusManager.FocusedElement);
        Assert.Same(innerSecond, focusManager.GetFocusedElementForScope(innerScope));

        Assert.True(focusManager.TryFocus(outsideButton));
        Assert.Same(root, focusManager.ActiveFocusScope);
        Assert.Same(outsideButton, focusManager.GetFocusedElementForScope(root));
        Assert.Same(innerSecond, focusManager.GetFocusedElementForScope(outerScope));
        Assert.Same(innerSecond, focusManager.GetFocusedElementForScope(innerScope));

        Assert.True(focusManager.TryFocusLastFocusedElement(outerScope));
        Assert.Same(innerSecond, focusManager.FocusedElement);
        Assert.Same(innerScope, focusManager.ActiveFocusScope);
        Assert.True(focusManager.TryFocusLastFocusedElement(innerScope));
        Assert.Same(innerSecond, focusManager.FocusedElement);

        // Focus scopes remember focus but do not trap the shared Tab sequence.
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(outerButton, focusManager.FocusedElement);
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(outsideButton, focusManager.FocusedElement);
    }

    [Fact]
    public void FocusScopeRestorationFallsBackWhenRememberedElementIsNoLongerEligible()
    {
        var root = new WclStackPanel();
        var scope = new WclStackPanel();
        var first = new WclButton();
        var second = new WclButton();
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(first);
        scope.AddChild(second);
        root.AddChild(scope);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(second));
        second.IsEnabled = false;

        // The scope retains its logical last target even though it is temporarily disabled.
        Assert.Same(second, focusManager.GetFocusedElementForScope(scope));
        Assert.True(focusManager.TryFocusLastFocusedElement(scope));
        Assert.Same(first, focusManager.FocusedElement);

        Assert.Throws<ArgumentException>(() => focusManager.GetFocusedElementForScope(first));
        Assert.Throws<ArgumentException>(() => focusManager.GetFocusedElementForScope(new WclStackPanel()));

        WclFocusManager.SetIsFocusScope(scope, false);
        Assert.Throws<ArgumentException>(() => focusManager.TryFocusLastFocusedElement(scope));
    }

    [Fact]
    public void TabNavigationRestoresRememberedElementWhenEnteringFocusScope()
    {
        var root = new WclStackPanel();
        var beforeScope = new WclButton();
        var scope = new WclStackPanel();
        var first = new WclButton();
        var remembered = new WclButton();
        var afterScope = new WclButton();
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(first);
        scope.AddChild(remembered);
        root.AddChild(beforeScope);
        root.AddChild(scope);
        root.AddChild(afterScope);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(remembered));
        Assert.True(focusManager.TryFocus(beforeScope));

        // The first stop is the entry point, but the scope restores its prior target.
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(remembered, focusManager.FocusedElement);
        Assert.Same(scope, focusManager.ActiveFocusScope);

        // Focus scopes do not trap Tab: navigation continues after the restored target.
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(afterScope, focusManager.FocusedElement);
    }

    [Fact]
    public void TabNavigationUsesFirstEligibleStopWhenRememberedScopeTargetIsDisabled()
    {
        var root = new WclStackPanel();
        var beforeScope = new WclButton();
        var scope = new WclStackPanel();
        var first = new WclButton();
        var remembered = new WclButton();
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(first);
        scope.AddChild(remembered);
        root.AddChild(beforeScope);
        root.AddChild(scope);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(remembered));
        Assert.True(focusManager.TryFocus(beforeScope));
        remembered.IsEnabled = false;

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(first, focusManager.FocusedElement);
    }

    [Fact]
    public void LeavingNestedFocusScopeDoesNotRestoreItsDescendantFromParentScope()
    {
        var root = new WclStackPanel();
        var outerScope = new WclStackPanel();
        var innerScope = new WclStackPanel();
        var innerButton = new WclButton();
        var outerButton = new WclButton();
        WclFocusManager.SetIsFocusScope(outerScope, true);
        WclFocusManager.SetIsFocusScope(innerScope, true);
        innerScope.AddChild(innerButton);
        outerScope.AddChild(innerScope);
        outerScope.AddChild(outerButton);
        root.AddChild(outerScope);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(innerButton));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Next));
        Assert.Same(outerButton, focusManager.FocusedElement);
        Assert.Same(outerScope, focusManager.ActiveFocusScope);
    }

    [Fact]
    public void DirectionalNavigationKeepsGeometricTargetOnFirstEntryIntoFocusScope()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Horizontal };
        var beforeScope = new WclButton { Width = 20, Height = 20 };
        var scope = new WclStackPanel { Orientation = WclOrientation.Horizontal };
        var nearest = new WclButton { Width = 20, Height = 20, TabIndex = 2 };
        var later = new WclButton { Width = 20, Height = 20, TabIndex = 1 };
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(nearest);
        scope.AddChild(later);
        root.AddChild(beforeScope);
        root.AddChild(scope);
        root.Measure(new WclSize(100, 40));
        root.Arrange(new WclRect(0, 0, 100, 40));
        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(beforeScope));

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(nearest, focusManager.FocusedElement);
    }

    [Fact]
    public void DirectionalNavigationRestoresRememberedElementWhenEnteringFocusScope()
    {
        var root = new WclStackPanel { Orientation = WclOrientation.Horizontal };
        var beforeScope = new WclButton { Width = 20, Height = 20 };
        var scope = new WclStackPanel { Orientation = WclOrientation.Horizontal };
        var first = new WclButton { Width = 20, Height = 20 };
        var remembered = new WclButton { Width = 20, Height = 20 };
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(first);
        scope.AddChild(remembered);
        root.AddChild(beforeScope);
        root.AddChild(scope);
        root.Measure(new WclSize(100, 40));
        root.Arrange(new WclRect(0, 0, 100, 40));
        var host = new AcceptingFocusHost();
        using var focusManager = new WclFocusManager(root, host);

        Assert.True(focusManager.TryFocus(remembered));
        Assert.True(focusManager.TryFocus(beforeScope));

        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(remembered, focusManager.FocusedElement);
        Assert.Equal(WclFocusNavigationMethod.Directional, host.Methods[^1]);
    }

    [Fact]
    public void FocusScopeMemoryIsPrunedWhenItsVisualSubtreeIsRemoved()
    {
        var root = new WclStackPanel();
        var scope = new WclStackPanel();
        var button = new WclButton();
        WclFocusManager.SetIsFocusScope(scope, true);
        scope.AddChild(button);
        root.AddChild(scope);
        using var focusManager = new WclFocusManager(root);

        Assert.True(focusManager.TryFocus(button));
        Assert.Same(button, focusManager.GetFocusedElementForScope(scope));
        Assert.True(root.RemoveChild(scope));
        Assert.Null(focusManager.FocusedElement);
        Assert.Throws<ArgumentException>(() => focusManager.GetFocusedElementForScope(scope));
    }

    [Fact]
    public void AccessKeyInvokesButtonAndRaisesRoutedNotification()
    {
        var root = new WclStackPanel();
        var button = new WclButton();
        WclAccessKeyManager.SetAccessKey(button, "o");
        root.AddChild(button);
        using var focusManager = new WclFocusManager(root);
        var clicks = 0;
        var accessKeyInvocations = 0;
        button.AddHandler(WclButton.ClickEvent, (_, _) => clicks++);
        root.AddHandler(UIElement.AccessKeyInvokedEvent, (_, _) => accessKeyInvocations++);

        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "O", focusManager));
        Assert.Equal(1, clicks);
        Assert.Equal(1, accessKeyInvocations);
    }

    [Fact]
    public void AccessKeyComparisonUsesCurrentCultureCaseRules()
    {
        var root = new WclStackPanel();
        var button = new WclButton();
        WclAccessKeyManager.SetAccessKey(button, "ı");
        root.AddChild(button);
        using var focusManager = new WclFocusManager(root);
        var clicks = 0;
        button.AddHandler(WclButton.ClickEvent, (_, _) => clicks++);
        var previousCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "I", focusManager));
            Assert.Equal(1, clicks);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void AccessKeyTogglesCheckBoxAndHonorsActiveNestedFocusScope()
    {
        var root = new WclStackPanel();
        var outside = new WclButton();
        var scope = new WclStackPanel();
        var checkBox = new WclCheckBox();
        WclFocusManager.SetIsFocusScope(scope, true);
        WclAccessKeyManager.SetAccessKey(outside, "x");
        WclAccessKeyManager.SetAccessKey(checkBox, "x");
        scope.AddChild(checkBox);
        root.AddChild(outside);
        root.AddChild(scope);
        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(checkBox));

        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        Assert.True(checkBox.IsChecked);
        Assert.False(WclAccessKeyManager.TryInvokeAccessKey(root, "y", focusManager));
        Assert.False(outside.IsFocused);
    }

    [Fact]
    public void AccessKeyCyclesDuplicateMatchesInVisualOrderAndRestartsForDifferentKeys()
    {
        var root = new WclStackPanel();
        var first = new WclButton();
        var second = new WclButton();
        var third = new WclButton();
        WclAccessKeyManager.SetAccessKey(first, "x");
        WclAccessKeyManager.SetAccessKey(second, "x");
        WclAccessKeyManager.SetAccessKey(third, "y");
        root.AddChild(first);
        root.AddChild(second);
        root.AddChild(third);
        using var focusManager = new WclFocusManager(root);
        var activations = new List<string>();
        first.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("first"));
        second.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("second"));
        third.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("third"));

        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "X", focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "y", focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));

        Assert.Equal(new[] { "first", "second", "first", "third", "first" }, activations);
    }

    [Fact]
    public void AccessKeyCyclingUsesActiveScopeAndRebuildsEligibleMatches()
    {
        var root = new WclStackPanel();
        var outside = new WclButton();
        var scope = new WclStackPanel();
        var first = new WclButton { IsEnabled = false };
        var second = new WclButton();
        WclFocusManager.SetIsFocusScope(scope, true);
        WclAccessKeyManager.SetAccessKey(outside, "x");
        WclAccessKeyManager.SetAccessKey(first, "x");
        WclAccessKeyManager.SetAccessKey(second, "x");
        scope.AddChild(first);
        scope.AddChild(second);
        root.AddChild(outside);
        root.AddChild(scope);
        using var focusManager = new WclFocusManager(root);
        var activations = new List<string>();
        outside.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("outside"));
        first.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("first"));
        second.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("second"));
        Assert.True(focusManager.TryFocus(second));

        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        first.IsEnabled = true;
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        Assert.True(focusManager.TryFocus(outside));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));

        Assert.Equal(new[] { "second", "first", "outside" }, activations);
    }

    [Fact]
    public void AccessKeyScopeOwnerSharesKeysAcrossBranchesAndExcludesNestedScopes()
    {
        var root = new WclStackPanel();
        var sharedScopeOwner = new WclStackPanel();
        var firstBranch = new WclStackPanel();
        var popupBranch = new WclStackPanel();
        var nestedScope = new WclStackPanel();
        var first = new WclButton();
        var popup = new WclButton();
        var nested = new WclButton();
        var outside = new WclButton();

        WclAccessKeyManager.SetIsAccessKeyScope(sharedScopeOwner, true);
        WclAccessKeyManager.SetIsAccessKeyScope(nestedScope, true);
        WclAccessKeyManager.SetAccessKey(first, "x");
        WclAccessKeyManager.SetAccessKey(popup, "x");
        WclAccessKeyManager.SetAccessKey(nested, "x");
        WclAccessKeyManager.SetAccessKey(outside, "x");
        WclAccessKeyManager.SetAccessKeyScopeOwner(firstBranch, sharedScopeOwner);
        WclAccessKeyManager.SetAccessKeyScopeOwner(popupBranch, sharedScopeOwner);
        firstBranch.AddChild(first);
        popupBranch.AddChild(popup);
        nestedScope.AddChild(nested);
        root.AddChild(firstBranch);
        root.AddChild(popupBranch);
        root.AddChild(nestedScope);
        root.AddChild(outside);

        using var focusManager = new WclFocusManager(root);
        var activations = new List<string>();
        first.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("scope"));
        popup.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("popup"));
        nested.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("nested"));
        outside.AddHandler(WclButton.ClickEvent, (_, _) => activations.Add("outside"));

        Assert.True(focusManager.TryFocus(popup));
        Assert.Same(sharedScopeOwner, WclAccessKeyManager.GetActiveAccessKeyScope(root, focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));
        Assert.True(WclAccessKeyManager.TryInvokeAccessKey(root, "x", focusManager));

        Assert.Equal(new[] { "scope", "popup" }, activations);
        Assert.Same(root, WclAccessKeyManager.GetAccessKeyScopeForElement(outside, root));
    }

    [Fact]
    public void AccessKeyScopeOwnerRequiresAnExplicitScopeAndStopsApplyingWhenOwnerFlagIsCleared()
    {
        var element = new WclStackPanel();
        var owner = new WclStackPanel();
        Assert.Throws<ArgumentException>(() => WclAccessKeyManager.SetAccessKeyScopeOwner(element, owner));

        WclAccessKeyManager.SetIsAccessKeyScope(owner, true);
        WclAccessKeyManager.SetAccessKeyScopeOwner(element, owner);
        Assert.Same(owner, WclAccessKeyManager.GetAccessKeyScopeOwner(element));

        WclAccessKeyManager.SetIsAccessKeyScope(owner, false);
        Assert.Null(WclAccessKeyManager.GetAccessKeyScopeOwner(element));
    }

    [Fact]
    public void AccessKeyRejectsInvalidValuesAndSkipsDisabledAncestors()
    {
        var root = new WclStackPanel { IsEnabled = false };
        var button = new WclButton();
        root.AddChild(button);
        using var focusManager = new WclFocusManager(root);
        Assert.Throws<ArgumentException>(() => WclAccessKeyManager.SetAccessKey(button, "abc"));
        WclAccessKeyManager.SetAccessKey(button, "b");
        Assert.False(WclAccessKeyManager.TryInvokeAccessKey(root, "b", focusManager));
        Assert.Equal(string.Empty, WclAccessKeyManager.GetAccessKey(new WclButton()));
        WclAccessKeyManager.SetAccessKey(button, "e\u0301");
        Assert.Equal("e\u0301", WclAccessKeyManager.GetAccessKey(button));
        WclAccessKeyManager.SetAccessKey(button, "🧭");
        Assert.Equal("🧭", WclAccessKeyManager.GetAccessKey(button));
    }

    [Fact]
    public void SpatialNavigationSkipsFullyOccludedCandidatesUsingZIndexAndStableSiblingOrder()
    {
        var root = new SpatialOverlayPanel();
        var origin = new WclButton { Width = 20, Height = 20 };
        var near = new WclButton { Width = 20, Height = 20 };
        var far = new WclButton { Width = 20, Height = 20 };
        var overlay = new WclBorder
        {
            Width = 20,
            Height = 20,
            RenderTransform = new WclTranslateTransform(-5, 0)
        };
        WclFocusManager.SetIsSpatialNavigationOccluder(overlay, true);
        root.AddPlaced(origin, new WclRect(0, 0, 20, 20));
        root.AddPlaced(near, new WclRect(40, 0, 20, 20));
        root.AddPlaced(far, new WclRect(100, 0, 20, 20));
        // Its translated rectangle covers the candidate; equal ZIndex puts the later sibling on top.
        root.AddPlaced(overlay, new WclRect(45, 0, 20, 20));
        root.Measure(new WclSize(140, 30));
        root.Arrange(new WclRect(0, 0, 140, 30));

        using var focusManager = new WclFocusManager(root);
        Assert.Equal(new FrameworkElement[] { origin, near, far }, focusManager.GetTabStops());
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(far, focusManager.FocusedElement);

        // A larger ZIndex brings the candidate above the later overlay immediately.
        WclPanel.SetZIndex(near, 1);
        Assert.Equal(new FrameworkElement[] { origin, near, far }, focusManager.GetTabStops());
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(near, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationCombinesOverlappingOccludersToDetectFullCoverage()
    {
        var root = new SpatialOverlayPanel();
        var origin = new WclButton { Width = 20, Height = 20 };
        var near = new WclButton { Width = 20, Height = 20 };
        var far = new WclButton { Width = 20, Height = 20 };
        var left = new WclBorder { Width = 12, Height = 20 };
        var right = new WclBorder { Width = 12, Height = 20 };
        WclFocusManager.SetIsSpatialNavigationOccluder(left, true);
        WclFocusManager.SetIsSpatialNavigationOccluder(right, true);
        root.AddPlaced(origin, new WclRect(0, 0, 20, 20));
        root.AddPlaced(near, new WclRect(40, 0, 20, 20));
        root.AddPlaced(far, new WclRect(100, 0, 20, 20));
        root.AddPlaced(left, new WclRect(40, 0, 12, 20));
        root.AddPlaced(right, new WclRect(48, 0, 12, 20));
        root.Measure(new WclSize(140, 30));
        root.Arrange(new WclRect(0, 0, 140, 30));

        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(far, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationDoesNotTreatOverlappingPartialOccludersAsFullCoverage()
    {
        var root = new SpatialOverlayPanel();
        var origin = new WclButton { Width = 20, Height = 20 };
        var near = new WclButton { Width = 20, Height = 20 };
        var far = new WclButton { Width = 20, Height = 20 };
        var left = new WclBorder { Width = 9, Height = 20 };
        var right = new WclBorder { Width = 9, Height = 20 };
        WclFocusManager.SetIsSpatialNavigationOccluder(left, true);
        WclFocusManager.SetIsSpatialNavigationOccluder(right, true);
        root.AddPlaced(origin, new WclRect(0, 0, 20, 20));
        root.AddPlaced(near, new WclRect(40, 0, 20, 20));
        root.AddPlaced(far, new WclRect(100, 0, 20, 20));
        root.AddPlaced(left, new WclRect(40, 0, 9, 20));
        root.AddPlaced(right, new WclRect(51, 0, 9, 20));
        root.Measure(new WclSize(140, 30));
        root.Arrange(new WclRect(0, 0, 140, 30));

        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(near, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationDoesNotDoubleCountOverlappingTransformedOccluderAreas()
    {
        var root = new SpatialOverlayPanel();
        var origin = new WclButton { Width = 20, Height = 20 };
        var near = new WclButton { Width = 20, Height = 20 };
        var far = new WclButton { Width = 20, Height = 20 };
        var rising = new WclBorder
        {
            Width = 20,
            Height = 20,
            RenderTransform = new WclRotateTransform(30)
        };
        var falling = new WclBorder
        {
            Width = 20,
            Height = 20,
            RenderTransform = new WclRotateTransform(-30)
        };
        WclFocusManager.SetIsSpatialNavigationOccluder(rising, true);
        WclFocusManager.SetIsSpatialNavigationOccluder(falling, true);
        root.AddPlaced(origin, new WclRect(0, 0, 20, 20));
        root.AddPlaced(near, new WclRect(40, 0, 20, 20));
        root.AddPlaced(far, new WclRect(100, 0, 20, 20));
        root.AddPlaced(rising, new WclRect(40, 0, 20, 20));
        root.AddPlaced(falling, new WclRect(40, 0, 20, 20));
        root.Measure(new WclSize(140, 30));
        root.Arrange(new WclRect(0, 0, 140, 30));

        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(near, focusManager.FocusedElement);
    }

    [Fact]
    public void SpatialNavigationKeepsPartiallyCoveredCandidatesAndIgnoresTransparentOccluders()
    {
        var root = new SpatialOverlayPanel();
        var origin = new WclButton { Width = 20, Height = 20 };
        var near = new WclButton { Width = 20, Height = 20 };
        var overlay = new WclBorder { Width = 10, Height = 20 };
        WclFocusManager.SetIsSpatialNavigationOccluder(overlay, true);
        root.AddPlaced(origin, new WclRect(0, 0, 20, 20));
        root.AddPlaced(near, new WclRect(40, 0, 20, 20));
        root.AddPlaced(overlay, new WclRect(40, 0, 10, 20));
        root.Measure(new WclSize(80, 30));
        root.Arrange(new WclRect(0, 0, 80, 30));

        using var focusManager = new WclFocusManager(root);
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(near, focusManager.FocusedElement);

        root.Opacity = 0.5;
        Assert.True(focusManager.TryFocus(origin));
        Assert.True(focusManager.MoveFocus(WclFocusNavigationDirection.Right));
        Assert.Same(near, focusManager.FocusedElement);
    }

    private sealed class SpatialOverlayPanel : WclPanel
    {
        private readonly Dictionary<FrameworkElement, WclRect> _placements = new();

        public void AddPlaced(FrameworkElement element, WclRect rect)
        {
            AddChild(element);
            _placements.Add(element, rect);
        }

        protected override WclSize MeasureOverride(WclSize availableSize)
        {
            foreach (var child in Children.OfType<FrameworkElement>())
                child.Measure(availableSize);
            return availableSize;
        }

        protected override void ArrangeOverride(WclSize finalSize)
        {
            foreach (var child in Children.OfType<FrameworkElement>())
                child.Arrange(_placements[child]);
        }
    }

    private sealed class AcceptingFocusHost : IWclFocusHost
    {
        public List<WclFocusNavigationMethod> Methods { get; } = new();
        public int ClearAttempts { get; private set; }

        public bool TryFocus(FrameworkElement element, WclFocusNavigationMethod method)
        {
            Methods.Add(method);
            return true;
        }

        public void ClearFocus() => ClearAttempts++;
    }

    private sealed class RejectingFocusHost : IWclFocusHost
    {
        public int FocusAttempts { get; private set; }
        public int ClearAttempts { get; private set; }

        public bool TryFocus(FrameworkElement element, WclFocusNavigationMethod method)
        {
            FocusAttempts++;
            return false;
        }

        public void ClearFocus() => ClearAttempts++;
    }
}
