using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class RuntimeControlTests
{
    [Fact]
    public void ButtonAndTextBoxExposeBackendNeutralDependencyProperties()
    {
        var button = new WclButton();
        var textBox = new WclTextBox();
        var buttonChanges = 0;
        var textChanges = 0;
        button.StateChanged += (_, _) => buttonChanges++;
        textBox.StateChanged += (_, _) => textChanges++;

        button.Content = "Run";
        button.Padding = new WclThickness(4);
        textBox.Text = "Initial";
        textBox.Padding = new WclThickness(2);
        textBox.UpdateTextFromPlatform("Edited");

        Assert.Equal("Run", button.Content);
        Assert.Equal(new WclThickness(4), button.Padding);
        Assert.Equal("Edited", textBox.Text);
        Assert.Equal(new WclThickness(2), textBox.Padding);
        Assert.Equal(2, buttonChanges);
        Assert.Equal(3, textChanges);
    }

    [Fact]
    public void TextBlockExposesBackendNeutralTextAndFrameworkState()
    {
        var textBlock = new WclTextBlock();
        var changes = 0;
        textBlock.StateChanged += (_, _) => changes++;

        textBlock.Text = "Runtime text";
        textBlock.IsEnabled = false;
        textBlock.Opacity = 0.4;
        textBlock.Visibility = WclVisibility.Hidden;

        Assert.Equal("Runtime text", textBlock.Text);
        Assert.False(textBlock.IsEnabled);
        Assert.Equal(0.4, textBlock.Opacity);
        Assert.Equal(WclVisibility.Hidden, textBlock.Visibility);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void ButtonContentAcceptsVisualElementsAndArbitraryData()
    {
        var button = new WclButton();
        var visual = new WclTextBlock { Text = "Child" };
        button.Content = visual;
        Assert.Same(button, visual.Parent);

        button.Content = 17;
        Assert.Null(visual.Parent);
        Assert.Equal("17", Assert.IsType<WclTextBlock>(button.PresentedContent).Text);

        button.ContentTemplate = new WclDataTemplate(value =>
            new WclTextBlock { Text = $"value={value}" });
        button.Content = "templated";
        Assert.Equal("value=templated", Assert.IsType<WclTextBlock>(button.PresentedContent).Text);
    }

    [Fact]
    public void DependencyObjectRejectsCrossThreadReadsAndWritesWithoutChangingValue()
    {
        var button = new WclButton { Content = "before" };
        Assert.True(button.CheckAccess());

        Exception? readError = null;
        Exception? writeError = null;
        var worker = new Thread(() =>
        {
            Assert.False(button.CheckAccess());
            try { _ = button.Content; }
            catch (Exception exception) { readError = exception; }
            try { button.Content = "after"; }
            catch (Exception exception) { writeError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The DependencyObject access worker did not finish.");

        Assert.IsType<InvalidOperationException>(readError);
        Assert.IsType<InvalidOperationException>(writeError);
        Assert.Equal("before", button.Content);
    }

    [Fact]
    public void VisualTreeRejectsCrossThreadMutationBeforeChangingOwnership()
    {
        var parent = new WclStackPanel();
        var existingChild = new WclTextBlock();
        var proposedChild = new WclTextBlock();
        parent.AddChild(existingChild);
        Exception? workerError = null;

        var worker = new Thread(() =>
        {
            try { parent.AddChild(proposedChild); }
            catch (Exception exception) { workerError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The visual-tree access worker did not finish.");

        Assert.IsType<InvalidOperationException>(workerError);
        Assert.Same(parent, existingChild.Parent);
        Assert.Null(proposedChild.Parent);
        Assert.Equal(new UIElement[] { existingChild }, parent.VisualChildren);
    }

    [Fact]
    public void VisualTreeRejectsAdoptingAnElementCreatedOnAnotherThread()
    {
        var parent = new WclStackPanel();
        UIElement? foreignChild = null;
        var creator = new Thread(() => foreignChild = new WclTextBlock());
        creator.Start();
        Assert.True(creator.Join(TimeSpan.FromSeconds(5)), "The foreign element creator did not finish.");

        Assert.Throws<InvalidOperationException>(() => { parent.AddChild(foreignChild!); });
        Assert.Empty(parent.VisualChildren);
    }

    [Fact]
    public void GridDefinitionCollectionsEnforceTheirOwningGridThread()
    {
        var grid = new WclGrid();
        grid.RowDefinitions.Add(new WclRowDefinition(WclGridLength.Auto));
        var rows = grid.RowDefinitions;
        Exception? collectionError = null;
        Exception? definitionError = null;
        var foreignDefinition = new WclRowDefinition(WclGridLength.Star());
        var worker = new Thread(() =>
        {
            try { rows.Add(foreignDefinition); }
            catch (Exception exception) { collectionError = exception; }
            try { _ = rows.Count; }
            catch (Exception exception) { definitionError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(collectionError);
        Assert.IsType<InvalidOperationException>(definitionError);
        Assert.Single(rows);
        Assert.NotSame(foreignDefinition, rows[0]);
    }

    [Fact]
    public void RuntimeObjectEventSubscriptionsRequireTheOwnerThread()
    {
        var element = new WclTextBox();
        var scope = new WclNameScope();
        var view = new WclItemsSourceView();
        var stateGroup = new WclVisualStateGroup("CommonStates");
        var errors = new Exception?[6];
        var worker = new Thread(() =>
        {
            try { element.LayoutInvalidated += (_, _) => { }; }
            catch (Exception exception) { errors[0] = exception; }
            try { element.StateChanged += (_, _) => { }; }
            catch (Exception exception) { errors[1] = exception; }
            try { element.ActualThemeChanged += (_, _) => { }; }
            catch (Exception exception) { errors[2] = exception; }
            try { element.TextEdited += (_, _) => { }; }
            catch (Exception exception) { errors[3] = exception; }
            try { scope.Changed += (_, _) => { }; }
            catch (Exception exception) { errors[4] = exception; }
            try { view.Changed += (_, _) => { }; }
            catch (Exception exception) { errors[5] = exception; }
            try { stateGroup.CurrentStateChanged += (_, _) => { }; }
            catch (Exception exception) { errors[5] ??= exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.All(errors, error => Assert.IsType<InvalidOperationException>(error));
        view.Dispose();
    }

    [Fact]
    public void StackPanelClrLayoutPropertiesEnforceOwnershipAndInvalidateMeasure()
    {
        var panel = new WclStackPanel();
        panel.Measure(new WclSize(100, 100));
        Assert.True(panel.IsMeasureValid);
        Exception? orientationError = null;
        Exception? spacingError = null;
        Exception? readError = null;
        var worker = new Thread(() =>
        {
            try { panel.Orientation = WclOrientation.Horizontal; }
            catch (Exception exception) { orientationError = exception; }
            try { panel.Spacing = 12; }
            catch (Exception exception) { spacingError = exception; }
            try { _ = panel.Spacing; }
            catch (Exception exception) { readError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(orientationError);
        Assert.IsType<InvalidOperationException>(spacingError);
        Assert.IsType<InvalidOperationException>(readError);
        Assert.Equal(WclOrientation.Vertical, panel.Orientation);
        Assert.Equal(0, panel.Spacing);
        Assert.True(panel.IsMeasureValid);

        panel.Orientation = WclOrientation.Horizontal;
        Assert.False(panel.IsMeasureValid);
    }

    [Fact]
    public void ContentPresenterAndControlTemplateEntryPointsEnforceOwnerThread()
    {
        var presenter = new ExposedContentPresenter { Content = "value" };
        Assert.NotNull(presenter.PresentedContent);
        Exception? readError = null;
        Exception? refreshError = null;
        var worker = new Thread(() =>
        {
            try { _ = presenter.PresentedContent; }
            catch (Exception exception) { readError = exception; }
            try { presenter.RefreshForTest(); }
            catch (Exception exception) { refreshError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(readError);
        Assert.IsType<InvalidOperationException>(refreshError);
    }

    private sealed class ExposedContentPresenter : WclContentPresenter
    {
        public void RefreshForTest() => RefreshPresentedContent();
    }

    [Fact]
    public void DynamicResourceAndThemeMutationRequireTheElementOwnerThread()
    {
        var element = new WclTextBlock();
        Exception? resourceError = null;
        Exception? themeError = null;
        var worker = new Thread(() =>
        {
            try { _ = element.BindDynamicResource<string>("Text", value => element.Text = value); }
            catch (Exception exception) { resourceError = exception; }
            try { element.RequestedTheme = WclTheme.Dark; }
            catch (Exception exception) { themeError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)));

        Assert.IsType<InvalidOperationException>(resourceError);
        Assert.IsType<InvalidOperationException>(themeError);
        Assert.Equal(WclTheme.Light, element.ActualTheme);
        Assert.Equal("", element.Text);
    }

    [Fact]
    public void FailedGridDefinitionInsertDoesNotClaimDefinitionOwnership()
    {
        var firstGrid = new WclGrid();
        var secondGrid = new WclGrid();
        var row = new WclRowDefinition(WclGridLength.Auto);

        Assert.Throws<ArgumentOutOfRangeException>(() => firstGrid.RowDefinitions.Insert(1, row));
        Assert.Empty(firstGrid.RowDefinitions);

        secondGrid.RowDefinitions.Add(row);
        Assert.Same(row, secondGrid.RowDefinitions[0]);
    }

    [Fact]
    public void LayoutAndRoutedEventEntryPointsEnforceThreadOwnership()
    {
        var button = new WclButton();
        Exception? measureError = null;
        Exception? eventError = null;
        var worker = new Thread(() =>
        {
            try { button.Measure(new WclSize(100, 40)); }
            catch (Exception exception) { measureError = exception; }
            try { button.RaiseClick(); }
            catch (Exception exception) { eventError = exception; }
        });
        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(5)), "The layout/event access worker did not finish.");

        Assert.IsType<InvalidOperationException>(measureError);
        Assert.IsType<InvalidOperationException>(eventError);
        Assert.False(button.IsMeasureValid);
    }

    [Fact]
    public void TransformGroupTakesAnImmutableSnapshotOfItsChildren()
    {
        var children = new List<WclTransform>
        {
            new WclTranslateTransform(4, 8),
            new WclRotateTransform(90)
        };
        var group = new WclTransformGroup(children);
        children.Clear();

        Assert.Equal(2, group.Children.Count);
        Assert.IsType<WclTranslateTransform>(group.Children[0]);
        Assert.IsType<WclRotateTransform>(group.Children[1]);
        Assert.Throws<NotSupportedException>(() => ((IList<WclTransform>)group.Children).Add(new WclScaleTransform(2, 2)));
    }

    [Fact]
    public void TransformDescriptionsRejectNonFiniteValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WclTranslateTransform(double.NaN, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WclScaleTransform(1, double.PositiveInfinity));
        Assert.Throws<ArgumentOutOfRangeException>(() => new WclRotateTransform(double.NegativeInfinity));

        var element = new WclButton();
        Assert.Throws<ArgumentException>(() => element.RenderTransformOrigin = new WclPoint(double.NaN, 0.5));
        Assert.Equal(new WclPoint(0.5, 0.5), element.RenderTransformOrigin);

        var supported = new WclTranslateTransform(2, 4);
        element.RenderTransform = supported;
        Assert.Throws<ArgumentException>(() => element.RenderTransform = new UnsupportedRuntimeTransform());
        Assert.Same(supported, element.RenderTransform);
        var unsupportedGroup = new WclTransformGroup(new WclTransform[]
        {
            new WclScaleTransform(1.5, 1.5),
            new UnsupportedRuntimeTransform()
        });
        Assert.Throws<ArgumentException>(() => element.RenderTransform = unsupportedGroup);
        Assert.Same(supported, element.RenderTransform);
    }

    private sealed record UnsupportedRuntimeTransform : WclTransform;

    [Fact]
    public void TransformGroupRejectsEmptyChildren()
    {
        Assert.Throws<ArgumentException>(() => new WclTransformGroup(Array.Empty<WclTransform>()));
    }

    [Fact]
    public void ButtonClickBubblesToAnyUiElementAncestor()
    {
        var root = new WclStackPanel();
        var button = new WclButton();
        root.AddChild(button);
        WclRoutedEventArgs? received = null;
        root.AddHandler(WclButton.ClickEvent, (_, args) => received = args);

        button.RaiseClick();

        Assert.NotNull(received);
        Assert.Same(button, received!.OriginalSource);
        Assert.Same(root, received.Source);
    }
}
