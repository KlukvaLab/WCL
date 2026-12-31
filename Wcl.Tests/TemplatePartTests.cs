using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class TemplatePartTests
{
    [WclTemplatePart("PART_Label", typeof(WclTextBlock), IsRequired = true)]
    [WclTemplatePart("PART_OptionalIcon", typeof(WclBorder))]
    private sealed class LabelControl : WclControl
    {
        public int ApplyCount { get; private set; }
        public bool? WasValidDuringApply { get; private set; }
        public WclTextBlock? Label { get; private set; }

        protected override void OnApplyTemplate()
        {
            ApplyCount++;
            WasValidDuringApply = TemplatePartValidationIssues.Count == 0;
            Label = GetTemplateChild<WclTextBlock>("PART_Label");
        }
    }

    [Fact]
    public void RequiredAndOptionalPartsValidateAfterNamescopeIsBuilt()
    {
        var control = new LabelControl();
        var label = new WclTextBlock { Name = "PART_Label", Text = "Ready" };
        var root = new WclStackPanel();
        root.AddChild(label);

        control.Template = new WclControlTemplate(_ => root);

        Assert.Empty(control.TemplatePartValidationIssues);
        Assert.True(control.WasValidDuringApply);
        Assert.Same(label, control.Label);
        Assert.Equal(1, control.ApplyCount);
    }

    [Fact]
    public void MissingRequiredPartProducesStructuredIssueButDoesNotAbortTemplateApplication()
    {
        var control = new LabelControl();
        control.Template = new WclControlTemplate(_ =>
            new WclTextBlock { Name = "PART_Unrelated" });

        var issue = Assert.Single(control.TemplatePartValidationIssues);
        Assert.Equal("PART_Label", issue.Name);
        Assert.Equal(typeof(WclTextBlock), issue.ExpectedType);
        Assert.Null(issue.ActualType);
        Assert.Equal(WclTemplatePartValidationIssueKind.MissingRequired, issue.Kind);
        Assert.Contains("was not found", issue.Message, StringComparison.Ordinal);
        var diagnostic = Assert.Single(control.TemplateDiagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.MissingRequiredTemplatePart, diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("PART_Label", diagnostic.Subject);
        Assert.False(control.WasValidDuringApply);
        Assert.Equal(1, control.ApplyCount);
    }

    [Fact]
    public void WrongPartTypeProducesStructuredIssue()
    {
        var control = new LabelControl();
        control.Template = new WclControlTemplate(_ =>
            new WclBorder { Name = "PART_Label" });

        var issue = Assert.Single(control.TemplatePartValidationIssues);
        Assert.Equal("PART_Label", issue.Name);
        Assert.Equal(typeof(WclTextBlock), issue.ExpectedType);
        Assert.Equal(typeof(WclBorder), issue.ActualType);
        Assert.Equal(WclTemplatePartValidationIssueKind.TypeMismatch, issue.Kind);
        var diagnostic = Assert.Single(control.TemplateDiagnostics);
        Assert.Equal(WclRuntimeDiagnosticCodes.TemplatePartTypeMismatch, diagnostic.Code);
        Assert.Equal(WclDiagnosticSeverity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void ClearingTemplateClearsValidationIssuesAndStillRunsApplyHook()
    {
        var control = new LabelControl();
        control.Template = new WclControlTemplate(_ => new WclTextBlock());
        Assert.Single(control.TemplatePartValidationIssues);

        control.Template = null;

        Assert.Empty(control.TemplatePartValidationIssues);
        Assert.Empty(control.TemplateDiagnostics);
        Assert.Equal(2, control.ApplyCount);
        Assert.True(control.WasValidDuringApply);
    }

    [Fact]
    public void ControlTemplateReplacementDuringContentTemplateFactoryWinsOverStaleContentResult()
    {
        var control = new LabelControl { Content = "data" };
        var finalRoot = new WclTextBlock { Name = "Final" };
        var finalTemplate = new WclControlTemplate(_ => finalRoot);
        var staleSource = new CountingTemplateSource();
        var staleContentRoot = new WclTextBlock { Name = "StaleContent", DataContext = staleSource };
        var contentTemplate = new WclDataTemplate(_ =>
        {
            _ = WclBindingExpression.Bind(staleContentRoot, "Value",
                value => staleContentRoot.Text = value?.ToString() ?? string.Empty);
            Assert.Equal(1, staleSource.ActiveSubscriptions);
            control.Template = finalTemplate;
            return staleContentRoot;
        });

        control.ContentTemplate = contentTemplate;

        Assert.Same(finalTemplate, control.Template);
        Assert.Same(finalRoot, control.PresentedContent);
        Assert.Same(finalRoot, control.FindTemplateName("Final"));
        Assert.Equal(1, control.ApplyCount);
        Assert.Null(control.FindTemplateName("StaleContent"));
        Assert.Null(staleContentRoot.Parent);
        Assert.Equal(0, staleSource.ActiveSubscriptions);
        Assert.Single(control.VisualChildren);
    }

    [Fact]
    public void RejectedControlTemplateRootKeepsPreviousVisualAndNamescope()
    {
        var control = new LabelControl();
        var originalRoot = new WclTextBlock { Name = "Original" };
        var originalTemplate = new WclControlTemplate(_ => originalRoot);
        control.Template = originalTemplate;
        var externalParent = new WclStackPanel();
        var externallyOwned = new WclTextBlock { Name = "External" };
        externalParent.AddChild(externallyOwned);
        var rejectedTemplate = new WclControlTemplate(_ => externallyOwned);

        Assert.Throws<InvalidOperationException>(() => control.Template = rejectedTemplate);

        Assert.Same(originalTemplate, control.Template);
        Assert.Same(originalRoot, control.PresentedContent);
        Assert.Same(originalRoot, control.FindTemplateName("Original"));
        Assert.Null(control.FindTemplateName("External"));
        Assert.Same(externalParent, externallyOwned.Parent);
        Assert.Same(control, originalRoot.Parent);
        Assert.Equal(1, control.ApplyCount);
        Assert.Same(originalRoot, Assert.Single(control.VisualChildren));
    }

    private sealed class CountingTemplateSource : System.ComponentModel.INotifyPropertyChanged
    {
        private System.ComponentModel.PropertyChangedEventHandler? _propertyChanged;
        public string Value => "value";
        public int ActiveSubscriptions => _propertyChanged?.GetInvocationList().Length ?? 0;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged
        {
            add => _propertyChanged += value;
            remove => _propertyChanged -= value;
        }
    }

    [Fact]
    public void TemplatePartAttributeRejectsNonVisualTypes()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            new WclTemplatePartAttribute("PART_Invalid", typeof(string)));

        Assert.Contains("derive from UIElement", exception.Message, StringComparison.Ordinal);
    }
}
