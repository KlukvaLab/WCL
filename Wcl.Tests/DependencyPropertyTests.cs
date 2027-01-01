using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class DependencyPropertyTests
{
    [Fact]
    public void ReturnsDefaultThenLocalValueAndCanClearIt()
    {
        var owner = new SampleOwner();

        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
        Assert.False(owner.HasLocalValue(SampleOwner.CountProperty));

        owner.SetValue(SampleOwner.CountProperty, 24);
        Assert.Equal(24, owner.GetValue(SampleOwner.CountProperty));
        Assert.True(owner.HasLocalValue(SampleOwner.CountProperty));

        owner.ClearValue(SampleOwner.CountProperty);
        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
        Assert.False(owner.HasLocalValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void HasValueSourceDistinguishesMetadataDefaultsFromStoredValues()
    {
        var owner = new SampleOwner();
        var style = new object();
        var state = new object();

        Assert.False(owner.HasValueSource(SampleOwner.CountProperty));

        owner.SetValueFromStyle(SampleOwner.CountProperty, style, 18);
        Assert.True(owner.HasValueSource(SampleOwner.CountProperty));
        Assert.False(owner.HasLocalValue(SampleOwner.CountProperty));

        owner.ClearValueFromStyle(SampleOwner.CountProperty, style);
        Assert.False(owner.HasValueSource(SampleOwner.CountProperty));

        owner.SetValue(SampleOwner.CountProperty, 24);
        Assert.True(owner.HasValueSource(SampleOwner.CountProperty));
        owner.SetValueFromVisualState(SampleOwner.CountProperty, state, 30);
        Assert.True(owner.HasValueSource(SampleOwner.CountProperty));
        owner.ClearValueFromVisualState(SampleOwner.CountProperty, state);
        Assert.True(owner.HasValueSource(SampleOwner.CountProperty));

        owner.ClearValue(SampleOwner.CountProperty);
        Assert.False(owner.HasValueSource(SampleOwner.CountProperty));
    }

    [Fact]
    public void ValidatesValuesAndInvokesChangeCallback()
    {
        var owner = new SampleOwner();
        owner.SetValue(SampleOwner.CountProperty, 5);

        Assert.Equal((12, 5), owner.LastChange);
        Assert.Throws<ArgumentException>(() => owner.SetValue(SampleOwner.CountProperty, -1));
        Assert.Equal(5, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void AttachedPropertyCanBeSetOnUnrelatedDependencyObject()
    {
        var target = new OtherObject();

        Assert.Equal(0, target.GetValue(SampleOwner.RowProperty));
        target.SetValue(SampleOwner.RowProperty, 3);

        Assert.Equal(3, target.GetValue(SampleOwner.RowProperty));
        Assert.True(target.HasLocalValue(SampleOwner.RowProperty));
    }

    [Fact]
    public void NonAttachedPropertyRejectsWrongOwnerType()
    {
        var target = new OtherObject();

        Assert.Throws<InvalidOperationException>(() =>
            target.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void VisualStateValueOverridesLocalValueAndRevealsLatestLocalValueWhenCleared()
    {
        var owner = new SampleOwner();
        var group = new object();
        owner.SetValue(SampleOwner.CountProperty, 5);

        owner.SetValueFromVisualState(SampleOwner.CountProperty, group, 20);
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));
        Assert.True(owner.HasLocalValue(SampleOwner.CountProperty));
        Assert.True(owner.HasVisualStateValue(SampleOwner.CountProperty, group));
        Assert.Equal((5, 20), owner.LastChange);

        owner.SetValue(SampleOwner.CountProperty, 15);
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));
        Assert.Equal((5, 20), owner.LastChange);

        Assert.True(owner.ClearValueFromVisualState(SampleOwner.CountProperty, group));
        Assert.Equal(15, owner.GetValue(SampleOwner.CountProperty));
        Assert.False(owner.HasVisualStateValue(SampleOwner.CountProperty, group));
        Assert.Equal((20, 15), owner.LastChange);
    }

    [Fact]
    public void StyleValueIsBelowLocalValueAndVisualStateAndCanBeCleared()
    {
        var owner = new SampleOwner();
        var style = new object();
        var group = new object();

        owner.SetValueFromStyle(SampleOwner.CountProperty, style, 18);
        Assert.Equal(18, owner.GetValue(SampleOwner.CountProperty));
        Assert.True(owner.HasStyleValue(SampleOwner.CountProperty, style));

        owner.SetValue(SampleOwner.CountProperty, 24);
        Assert.Equal(24, owner.GetValue(SampleOwner.CountProperty));
        owner.SetValueFromVisualState(SampleOwner.CountProperty, group, 30);
        Assert.Equal(30, owner.GetValue(SampleOwner.CountProperty));

        owner.ClearValueFromVisualState(SampleOwner.CountProperty, group);
        Assert.Equal(24, owner.GetValue(SampleOwner.CountProperty));
        owner.ClearValue(SampleOwner.CountProperty);
        Assert.Equal(18, owner.GetValue(SampleOwner.CountProperty));
        Assert.True(owner.ClearValueFromStyle(SampleOwner.CountProperty, style));
        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void MostRecentlyAppliedStyleSourceWinsAndReapplicationPromotesIt()
    {
        var owner = new SampleOwner();
        var firstStyle = new object();
        var secondStyle = new object();

        owner.SetValueFromStyle(SampleOwner.CountProperty, firstStyle, 10);
        owner.SetValueFromStyle(SampleOwner.CountProperty, secondStyle, 20);
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));

        owner.SetValueFromStyle(SampleOwner.CountProperty, firstStyle, 30);
        Assert.Equal(30, owner.GetValue(SampleOwner.CountProperty));

        Assert.True(owner.ClearValueFromStyle(SampleOwner.CountProperty, firstStyle));
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void FailedStyleSourceUpdateRestoresItsPreviousPrecedence()
    {
        var owner = new ThrowingOwner();
        var firstStyle = new object();
        var secondStyle = new object();

        owner.SetValueFromStyle(ThrowingOwner.ValueProperty, firstStyle, 4);
        owner.SetValueFromStyle(ThrowingOwner.ValueProperty, secondStyle, 6);
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));

        Assert.Throws<InvalidOperationException>(() =>
            owner.SetValueFromStyle(ThrowingOwner.ValueProperty, firstStyle, 9));
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));

        Assert.Throws<InvalidOperationException>(() =>
            owner.ClearValueFromStyle(ThrowingOwner.ValueProperty, secondStyle));
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));
        Assert.True(owner.HasStyleValue(ThrowingOwner.ValueProperty, secondStyle));

        owner.SetValueFromStyle(ThrowingOwner.ValueProperty, firstStyle, 5);
        Assert.Equal(5, owner.GetValue(ThrowingOwner.ValueProperty));
        Assert.True(owner.ClearValueFromStyle(ThrowingOwner.ValueProperty, firstStyle));
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));
    }

    [Fact]
    public void ClearingLocalValueWhileVisualStateIsActiveRevealsMetadataDefaultAfterOverlayEnds()
    {
        var owner = new SampleOwner();
        var group = new object();
        owner.SetValue(SampleOwner.CountProperty, 7);
        owner.SetValueFromVisualState(SampleOwner.CountProperty, group, 30);

        owner.ClearValue(SampleOwner.CountProperty);
        Assert.Equal(30, owner.GetValue(SampleOwner.CountProperty));
        Assert.False(owner.HasLocalValue(SampleOwner.CountProperty));

        owner.ClearValueFromVisualState(SampleOwner.CountProperty, group);
        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void MultipleVisualStateSourcesUseMostRecentlyAppliedOverlay()
    {
        var owner = new SampleOwner();
        var firstGroup = new object();
        var secondGroup = new object();
        owner.SetValueFromVisualState(SampleOwner.CountProperty, firstGroup, 10);
        owner.SetValueFromVisualState(SampleOwner.CountProperty, secondGroup, 20);
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));

        owner.SetValueFromVisualState(SampleOwner.CountProperty, firstGroup, 15);
        Assert.Equal(15, owner.GetValue(SampleOwner.CountProperty));

        owner.ClearValueFromVisualState(SampleOwner.CountProperty, firstGroup);
        Assert.Equal(20, owner.GetValue(SampleOwner.CountProperty));
        owner.ClearValueFromVisualState(SampleOwner.CountProperty, secondGroup);
        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void InvalidVisualStateValueIsRejectedWithoutCreatingAnOverlay()
    {
        var owner = new SampleOwner();
        var group = new object();

        Assert.Throws<ArgumentException>(() =>
            owner.SetValueFromVisualState(SampleOwner.CountProperty, group, -1));

        Assert.False(owner.HasVisualStateValue(SampleOwner.CountProperty, group));
        Assert.Equal(12, owner.GetValue(SampleOwner.CountProperty));
    }

    [Fact]
    public void ThrowingPropertyChangedCallbackRollsBackValueSourceMutation()
    {
        var owner = new ThrowingOwner();
        var group = new object();

        Assert.Throws<InvalidOperationException>(() => owner.SetValue(ThrowingOwner.ValueProperty, 9));
        Assert.Equal(0, owner.GetValue(ThrowingOwner.ValueProperty));
        Assert.False(owner.HasLocalValue(ThrowingOwner.ValueProperty));

        owner.SetValue(ThrowingOwner.ValueProperty, 4);
        Assert.Throws<InvalidOperationException>(() => owner.ClearValue(ThrowingOwner.ValueProperty));
        Assert.Equal(4, owner.GetValue(ThrowingOwner.ValueProperty));

        Assert.Throws<InvalidOperationException>(() =>
            owner.SetValueFromVisualState(ThrowingOwner.ValueProperty, group, 9));
        Assert.False(owner.HasVisualStateValue(ThrowingOwner.ValueProperty, group));
        Assert.Equal(4, owner.GetValue(ThrowingOwner.ValueProperty));

        var invalidStyleOwner = new ThrowingOwner();
        Assert.Throws<InvalidOperationException>(() =>
            invalidStyleOwner.SetValueFromStyle(ThrowingOwner.ValueProperty, group, 9));
        Assert.False(invalidStyleOwner.HasStyleValue(ThrowingOwner.ValueProperty, group));
        Assert.Equal(0, invalidStyleOwner.GetValue(ThrowingOwner.ValueProperty));

        var styleOwner = new ThrowingOwner();
        styleOwner.SetValue(ThrowingOwner.ValueProperty, 4);
        styleOwner.SetValueFromStyle(ThrowingOwner.ValueProperty, group, 6);
        styleOwner.ClearValue(ThrowingOwner.ValueProperty);
        Assert.Equal(6, styleOwner.GetValue(ThrowingOwner.ValueProperty));
        Assert.Throws<InvalidOperationException>(() =>
            styleOwner.ClearValueFromStyle(ThrowingOwner.ValueProperty, group));
        Assert.True(styleOwner.HasStyleValue(ThrowingOwner.ValueProperty, group));
        Assert.Equal(6, styleOwner.GetValue(ThrowingOwner.ValueProperty));

        owner.SetValueFromVisualState(ThrowingOwner.ValueProperty, group, 6);
        Assert.Throws<InvalidOperationException>(() =>
            owner.ClearValueFromVisualState(ThrowingOwner.ValueProperty, group));
        Assert.True(owner.HasVisualStateValue(ThrowingOwner.ValueProperty, group));
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));
    }

    [Fact]
    public void FailedVisualStateUpdateRestoresThePreviousValueAndPrecedence()
    {
        var owner = new ThrowingOwner();
        var firstGroup = new object();
        var secondGroup = new object();

        owner.SetValueFromVisualState(ThrowingOwner.ValueProperty, firstGroup, 6);
        owner.SetValueFromVisualState(ThrowingOwner.ValueProperty, secondGroup, 7);
        Assert.Equal(7, owner.GetValue(ThrowingOwner.ValueProperty));

        Assert.Throws<InvalidOperationException>(() =>
            owner.SetValueFromVisualState(ThrowingOwner.ValueProperty, firstGroup, 9));

        Assert.True(owner.HasVisualStateValue(ThrowingOwner.ValueProperty, firstGroup));
        Assert.True(owner.HasVisualStateValue(ThrowingOwner.ValueProperty, secondGroup));
        Assert.Equal(7, owner.GetValue(ThrowingOwner.ValueProperty));

        owner.ClearValueFromVisualState(ThrowingOwner.ValueProperty, secondGroup);
        Assert.Equal(6, owner.GetValue(ThrowingOwner.ValueProperty));
    }

    [Fact]
    public void PropertyChangedCallbackCannotReenterMutationOfTheSameProperty()
    {
        var owner = new ReentrantOwner();

        var exception = Assert.Throws<InvalidOperationException>(() =>
            owner.SetValue(ReentrantOwner.ValueProperty, 1));

        Assert.Contains("cannot be mutated from its own validation/change callback", exception.Message);
        Assert.Equal(0, owner.GetValue(ReentrantOwner.ValueProperty));
        Assert.False(owner.HasLocalValue(ReentrantOwner.ValueProperty));
    }

    [Fact]
    public void FailedOuterCallbackRollsBackOnlyItsPropertyAndKeepsCompletedCrossPropertyMutation()
    {
        var owner = new ThrowingCascadeOwner();

        Assert.Throws<InvalidOperationException>(() =>
            owner.SetValue(ThrowingCascadeOwner.SourceProperty, 4));

        Assert.Equal(0, owner.GetValue(ThrowingCascadeOwner.SourceProperty));
        Assert.False(owner.HasLocalValue(ThrowingCascadeOwner.SourceProperty));
        Assert.Equal(5, owner.GetValue(ThrowingCascadeOwner.DerivedProperty));
        Assert.True(owner.HasLocalValue(ThrowingCascadeOwner.DerivedProperty));
    }

    [Fact]
    public void PropertyChangedCallbackCanMutateADifferentProperty()
    {
        var owner = new CascadingOwner();

        owner.SetValue(CascadingOwner.SourceProperty, 4);

        Assert.Equal(4, owner.GetValue(CascadingOwner.SourceProperty));
        Assert.Equal(5, owner.GetValue(CascadingOwner.DerivedProperty));
    }

    private sealed class ReentrantOwner : DependencyObject
    {
        public static readonly DependencyProperty<int> ValueProperty =
            DependencyProperty<int>.Register<ReentrantOwner>(
                "Value",
                new PropertyMetadata<int>(0, propertyChanged: OnValueChanged));

        private static void OnValueChanged(DependencyObject owner, int _, int newValue) =>
            ((ReentrantOwner)owner).SetValue(ValueProperty, newValue + 1);
    }

    private sealed class ThrowingCascadeOwner : DependencyObject
    {
        public static readonly DependencyProperty<int> SourceProperty =
            DependencyProperty<int>.Register<ThrowingCascadeOwner>(
                "Source",
                new PropertyMetadata<int>(0, propertyChanged: OnSourceChanged));

        public static readonly DependencyProperty<int> DerivedProperty =
            DependencyProperty<int>.Register<ThrowingCascadeOwner>("Derived", new PropertyMetadata<int>());

        private static void OnSourceChanged(DependencyObject owner, int _, int newValue)
        {
            ((ThrowingCascadeOwner)owner).SetValue(DerivedProperty, newValue + 1);
            throw new InvalidOperationException("Outer callback failed after updating a different property.");
        }
    }

    private sealed class CascadingOwner : DependencyObject
    {
        public static readonly DependencyProperty<int> SourceProperty =
            DependencyProperty<int>.Register<CascadingOwner>(
                "Source",
                new PropertyMetadata<int>(0, propertyChanged: OnSourceChanged));

        public static readonly DependencyProperty<int> DerivedProperty =
            DependencyProperty<int>.Register<CascadingOwner>("Derived", new PropertyMetadata<int>());

        private static void OnSourceChanged(DependencyObject owner, int _, int newValue) =>
            ((CascadingOwner)owner).SetValue(DerivedProperty, newValue + 1);
    }

    private sealed class ThrowingOwner : DependencyObject
    {
        public static readonly DependencyProperty<int> ValueProperty =
            DependencyProperty<int>.Register<ThrowingOwner>(
                "Value",
                new PropertyMetadata<int>(0, propertyChanged: (_, oldValue, newValue) =>
                {
                    if (newValue is 0 or 9 || (oldValue == 6 && newValue == 4))
                        throw new InvalidOperationException("Synthetic callback failure.");
                }));
    }

    private sealed class SampleOwner : DependencyObject
    {
        public (int OldValue, int NewValue)? LastChange { get; private set; }

        public static readonly DependencyProperty<int> CountProperty =
            DependencyProperty<int>.Register<SampleOwner>(
                "Count",
                new PropertyMetadata<int>(12, value => value >= 0,
                    (owner, oldValue, newValue) =>
                        ((SampleOwner)owner).LastChange = (oldValue, newValue)));

        public static readonly DependencyProperty<int> RowProperty =
            DependencyProperty<int>.RegisterAttached<SampleOwner>(
                "Row",
                new PropertyMetadata<int>(0, value => value >= 0));
    }

    private sealed class OtherObject : DependencyObject { }
}
