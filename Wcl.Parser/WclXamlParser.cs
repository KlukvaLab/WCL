using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Wcl.IR;

namespace Wcl.Parser;

/// <summary>
/// Parses the deliberately small, data-only WCL XAML subset.
/// DTDs and external entity resolution are disabled; parsing never activates CLR types.
/// </summary>
public static class WclXamlParser
{
    public const string PresentationNamespace =
        "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public const string XamlLanguageNamespace =
        "http://schemas.microsoft.com/winfx/2006/xaml";

    private const long MaximumDocumentCharacters = 16 * 1024 * 1024;
    private const long MaximumFileBytes = 64 * 1024 * 1024;
    private const int MaximumXmlDepth = 128;
    private const int MaximumXmlNodes = 100_000;
    private static readonly HashSet<string> EventAttributes =
        new(StringComparer.Ordinal)
        {
            "Click", "TextChanged", "Checked", "Unchecked", "SelectionChanged",
            "KeyDown", "KeyUp", "TextInput", "AccessKeyInvoked",
            "PointerPressed", "PointerReleased", "PointerMoved", "PointerEntered", "PointerExited",
            "PointerCaptureLost", "PointerWheelChanged", "GotFocus", "LostFocus"
        };

    public static WclDocument ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("XAML file was not found.", fullPath);
        using var fileStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (fileStream.Length > MaximumFileBytes)
            throw new WclException("XAML file exceeds the maximum supported size.", WclSourceLocation.Unknown);

        var source = ReadBoundedFileText(fileStream);
        return Parse(source, fullPath);
    }

    private static string ReadBoundedFileText(Stream fileStream)
    {
        using var bytes = new MemoryStream();
        var byteBuffer = new byte[81_920];
        long totalBytes = 0;
        int bytesRead;
        while ((bytesRead = fileStream.Read(byteBuffer, 0, byteBuffer.Length)) > 0)
        {
            totalBytes += bytesRead;
            if (totalBytes > MaximumFileBytes)
                throw new WclException("XAML file exceeds the maximum supported size.", WclSourceLocation.Unknown);
            bytes.Write(byteBuffer, 0, bytesRead);
        }

        bytes.Position = 0;
        using var reader = new StreamReader(bytes, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = new StringBuilder();
        var charBuffer = new char[8_192];
        int charsRead;
        while ((charsRead = reader.Read(charBuffer, 0, charBuffer.Length)) > 0)
        {
            if (text.Length + charsRead > MaximumDocumentCharacters)
                throw new WclException("XAML input exceeds the maximum supported size.", WclSourceLocation.Unknown);
            text.Append(charBuffer, 0, charsRead);
        }
        return text.ToString();
    }

    public static WclDocument Parse(string source, string sourcePath = "<memory>")
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Length > MaximumDocumentCharacters)
            throw new WclException("XAML input exceeds the maximum supported size.", WclSourceLocation.Unknown);
        if (string.IsNullOrWhiteSpace(source))
            throw new WclException("XAML input is empty.", WclSourceLocation.Unknown);

        try
        {
            ValidateXmlLimits(source);
            using var stringReader = new StringReader(source);
            using var xmlReader = XmlReader.Create(stringReader, CreateSecureReaderSettings());
            var xml = XDocument.Load(
                xmlReader,
                LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);

            if (xml.Root is null)
                throw new WclException("XAML document has no root element.", WclSourceLocation.Unknown);

            var root = ParseElement(xml.Root);
            return new WclDocument(root, sourcePath, source);
        }
        catch (WclException)
        {
            throw;
        }
        catch (XmlException exception)
        {
            throw new WclException(
                $"Invalid XAML XML: {exception.Message}",
                new WclSourceLocation(exception.LineNumber, exception.LinePosition),
                exception);
        }
        catch (IOException exception)
        {
            throw new WclException(
                $"Unable to read XAML: {exception.Message}",
                WclSourceLocation.Unknown,
                exception);
        }
    }

    private static XmlReaderSettings CreateSecureReaderSettings() => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = MaximumDocumentCharacters,
        MaxCharactersFromEntities = 0,
        IgnoreComments = false,
        IgnoreWhitespace = false,
        CloseInput = true
    };

    private static void ValidateXmlLimits(string source)
    {
        using var stringReader = new StringReader(source);
        using var reader = XmlReader.Create(stringReader, CreateSecureReaderSettings());
        var nodeCount = 0;
        while (reader.Read())
        {
            if (++nodeCount > MaximumXmlNodes)
                throw new WclException("XAML document exceeds the maximum supported XML node count.",
                    new WclSourceLocation(reader is IXmlLineInfo lineInfo && lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0,
                        reader is IXmlLineInfo columnInfo && columnInfo.HasLineInfo() ? columnInfo.LinePosition : 0));
            if (reader.Depth > MaximumXmlDepth)
                throw new WclException("XAML document exceeds the maximum supported XML nesting depth.",
                    new WclSourceLocation(reader is IXmlLineInfo lineInfo && lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0,
                        reader is IXmlLineInfo columnInfo && columnInfo.HasLineInfo() ? columnInfo.LinePosition : 0));
        }
    }

    private static WclDataTemplateDefinition ParseDataTemplateDefinition(XElement templateElement, bool allowDataType)
    {
        var parsedTemplate = ParseElement(templateElement);
        var templateResourceDeclarations = parsedTemplate.PropertyElements
            .Where(property => property.Name == "Resources")
            .ToArray();
        if (templateResourceDeclarations.Length > 1)
            throw new WclException("DataTemplate.Resources can be declared only once.", parsedTemplate.Source);

        var dataTypeProperty = parsedTemplate.FindProperty("DataType");
        var dataType = dataTypeProperty?.Value.Trim();
        if (dataTypeProperty is not null &&
            (string.IsNullOrWhiteSpace(dataType) || dataType.Any(char.IsWhiteSpace) ||
             dataTypeProperty.BindingReference is not null || dataTypeProperty.StaticResourceReference is not null ||
             dataTypeProperty.DynamicResourceReference is not null || dataTypeProperty.TemplateBindingReference is not null))
            throw new WclException("DataTemplate.DataType must be a non-empty literal CLR type FullName.", dataTypeProperty.Source);
        if (!allowDataType && dataType is not null)
            throw new WclException("DataType is supported only inside DataTemplateSelector in this WCL subset.", dataTypeProperty!.Source);

        if (parsedTemplate.Properties.Any(property => property.Name != "DataType") ||
            parsedTemplate.PropertyElements.Any(property => property.Name != "Resources") ||
            parsedTemplate.Events.Count != 0 || parsedTemplate.Name is not null || parsedTemplate.ResourceKey is not null)
            throw new WclException(
                "DataTemplate attributes, events, and unsupported property elements remain unsupported; this subset accepts only a literal DataType (inside a selector) and Resources.",
                parsedTemplate.Source);
        if (parsedTemplate.Children.Count == 0)
            throw new WclException("DataTemplate must contain at least one root visual element.", parsedTemplate.Source);

        return new WclDataTemplateDefinition(parsedTemplate.Children, parsedTemplate.Source)
        {
            DataType = dataType,
            Resources = templateResourceDeclarations.Length == 0
                ? Array.Empty<WclElement>()
                : templateResourceDeclarations[0].Items
        };
    }

    private static WclElement ParseElement(XElement element, bool isResource = false)
    {
        var location = GetLocation(element);
        var isDoubleResource = isResource &&
            string.Equals(element.Name.NamespaceName, XamlLanguageNamespace, StringComparison.Ordinal) &&
            string.Equals(element.Name.LocalName, "Double", StringComparison.Ordinal);
        var isBooleanResource = isResource &&
            string.Equals(element.Name.NamespaceName, XamlLanguageNamespace, StringComparison.Ordinal) &&
            string.Equals(element.Name.LocalName, "Boolean", StringComparison.Ordinal);
        var isStringResource = isResource &&
            string.Equals(element.Name.NamespaceName, XamlLanguageNamespace, StringComparison.Ordinal) &&
            string.Equals(element.Name.LocalName, "String", StringComparison.Ordinal);
        var isInt32Resource = isResource &&
            string.Equals(element.Name.NamespaceName, XamlLanguageNamespace, StringComparison.Ordinal) &&
            string.Equals(element.Name.LocalName, "Int32", StringComparison.Ordinal);
        if (!isDoubleResource && !isBooleanResource && !isStringResource && !isInt32Resource &&
            !string.Equals(
                element.Name.NamespaceName,
                PresentationNamespace,
                StringComparison.Ordinal))
        {
            throw new WclException(
                $"Element '{element.Name}' is outside the supported presentation namespace.",
                location);
        }

        string? name = null;
        string? resourceKey = null;
        string? uid = null;
        var properties = new List<WclProperty>();
        var events = new List<WclEvent>();
        var propertyElements = new List<WclPropertyElement>();
        var declaredPropertyElements = new HashSet<string>(StringComparer.Ordinal);
        WclVisualStateGroupsDefinition? visualStateGroups = null;

        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
                continue;

            var attributeLocation = GetLocation(attribute);
            var namespaceUri = attribute.Name.NamespaceName;
            var localName = attribute.Name.LocalName;

            if (namespaceUri == XamlLanguageNamespace)
            {
                if (localName == "Name")
                {
                    if (name is not null)
                        throw new WclException("An element cannot declare x:Name more than once.", attributeLocation);
                    name = attribute.Value;
                    continue;
                }

                if (localName == "Key" && isResource)
                {
                    if (resourceKey is not null)
                        throw new WclException("A resource cannot declare x:Key more than once.", attributeLocation);
                    resourceKey = attribute.Value;
                    continue;
                }

                if (localName == "Uid")
                {
                    if (string.IsNullOrWhiteSpace(attribute.Value))
                        throw new WclException("x:Uid must be a non-empty localization identifier.", attributeLocation);
                    uid = attribute.Value.Trim();
                    continue;
                }

                throw new WclException(
                    $"XAML directive 'x:{localName}' is not supported in this context.",
                    attributeLocation);
            }

            if (!string.IsNullOrEmpty(namespaceUri))
            {
                throw new WclException(
                    $"Namespaced attribute '{attribute.Name}' is not supported.",
                    attributeLocation);
            }

            if (localName == "Name")
            {
                if (name is not null)
                    throw new WclException("Both Name and x:Name were specified.", attributeLocation);
                name = attribute.Value;
            }
            else if (EventAttributes.Contains(localName))
            {
                events.Add(new WclEvent(localName, attribute.Value, attributeLocation));
            }
            else
            {
                properties.Add(new WclProperty(
                    localName,
                    namespaceUri,
                    attribute.Value,
                    attributeLocation)
                {
                    StaticResourceReference = ParseStaticResourceReference(attribute.Value, attributeLocation),
                    DynamicResourceReference = ParseDynamicResourceReference(attribute.Value, attributeLocation),
                    BindingReference = ParseBindingReference(attribute.Value, attributeLocation),
                    TemplateBindingReference = ParseTemplateBindingReference(attribute.Value, attributeLocation)
                });
            }
        }

        var children = new List<WclElement>();
        foreach (var child in element.Elements())
        {
            var childName = child.Name.LocalName;
            var separator = childName.IndexOf('.');
            if (separator > 0)
            {
                var ownerType = childName[..separator];
                var propertyName = childName[(separator + 1)..];
                // These two property-element forms retain specialized validation so their
                // diagnostics can identify the owning declaration more precisely.
                var hasSpecializedDuplicateValidation =
                    (ownerType == "VisualStateManager" && propertyName == "VisualStateGroups") ||
                    (ownerType == "DataTemplate" && propertyName == "Resources");
                var propertyElementKey = $"{ownerType}\0{propertyName}";
                if (!hasSpecializedDuplicateValidation && !declaredPropertyElements.Add(propertyElementKey))
                    throw new WclException(
                        $"Property element '{ownerType}.{propertyName}' can be declared only once on '{element.Name.LocalName}'.",
                        GetLocation(child));
                if (!string.Equals(child.Name.NamespaceName, PresentationNamespace, StringComparison.Ordinal))
                    throw new WclException("Property elements must use the supported presentation namespace.", GetLocation(child));
                var isVisualStateGroups = ownerType == "VisualStateManager" && propertyName == "VisualStateGroups";
                if (!isVisualStateGroups &&
                    !string.Equals(ownerType, element.Name.LocalName, StringComparison.Ordinal))
                    throw new WclException(
                        $"Property element '{childName}' does not belong to '{element.Name.LocalName}'.",
                        GetLocation(child));
                if (string.IsNullOrWhiteSpace(propertyName))
                    throw new WclException("Property element name is empty.", GetLocation(child));
                if (child.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                    throw new WclException("Attributes on property elements are not supported in this WCL subset.", GetLocation(child));
                if (child.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                    throw new WclException("Text content inside property elements is not supported.", GetLocation(child));

                WclElement[] items;
                WclDataTemplateDefinition? dataTemplate = null;
                WclDataTemplateSelectorDefinition? dataTemplateSelector = null;
                WclControlTemplateDefinition? controlTemplate = null;
                WclVisualStateGroupsDefinition? parsedVisualStateGroups = null;
                WclGridViewDefinition? parsedGridView = null;
                if (isVisualStateGroups)
                {
                    if (visualStateGroups is not null)
                        throw new WclException("VisualStateManager.VisualStateGroups can be declared only once per element.", GetLocation(child));
                    parsedVisualStateGroups = ParseVisualStateGroups(child);
                    visualStateGroups = parsedVisualStateGroups;
                    items = Array.Empty<WclElement>();
                }
                else if (propertyName == "Resources")
                {
                    items = child.Elements().Select(item => ParseElement(item, isResource: true)).ToArray();
                    foreach (var item in items)
                    {
                        if (string.IsNullOrWhiteSpace(item.ResourceKey) && item.StyleDefinition is null)
                            throw new WclException(
                                $"Every item in '{ownerType}.Resources' must declare a non-empty x:Key unless it is an implicit Style.",
                                item.Source);
                    }
                }
                else if (propertyName == "View" && ownerType == "ListView")
                {
                    var views = child.Elements().ToArray();
                    if (views.Length != 1 || views[0].Name.LocalName != "GridView" ||
                        views[0].Name.NamespaceName != PresentationNamespace ||
                        views[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                        throw new WclException("ListView.View must contain exactly one empty GridView declaration.", GetLocation(child));
                    var columnProperties = views[0].Elements().ToArray();
                    if (columnProperties.Length != 1 || columnProperties[0].Name.LocalName != "GridView.Columns" ||
                        columnProperties[0].Name.NamespaceName != PresentationNamespace ||
                        columnProperties[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
                        throw new WclException("GridView must contain exactly one GridView.Columns property.", GetLocation(views[0]));
                    var columns = new List<WclGridViewColumnDefinition>();
                    foreach (var column in columnProperties[0].Elements())
                    {
                        if (column.Name.LocalName != "GridViewColumn" || column.Name.NamespaceName != PresentationNamespace ||
                            column.Elements().Any() || column.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration &&
                                attribute.Name.LocalName is not ("Header" or "DisplayMemberBinding" or "Width")))
                            throw new WclException("GridView.Columns supports only GridViewColumn elements with Header, DisplayMemberBinding, and Width.", GetLocation(column));
                        var header = (string?)column.Attribute("Header");
                        var binding = (string?)column.Attribute("DisplayMemberBinding");
                        if (string.IsNullOrWhiteSpace(header) || string.IsNullOrWhiteSpace(binding))
                            throw new WclException("GridViewColumn requires non-empty Header and DisplayMemberBinding attributes.", GetLocation(column));
                        const string bindingPrefix = "{Binding ";
                        if (!binding.StartsWith(bindingPrefix, StringComparison.Ordinal) || !binding.EndsWith('}'))
                            throw new WclException("GridViewColumn.DisplayMemberBinding must be a simple Binding path.", GetLocation(column));
                        var path = binding[bindingPrefix.Length..^1].Trim();
                        if (string.IsNullOrWhiteSpace(path) || path.Contains(' '))
                            throw new WclException("GridViewColumn binding path is invalid.", GetLocation(column));
                        double? width = null;
                        var widthText = (string?)column.Attribute("Width");
                        if (widthText is not null)
                        {
                            if (!double.TryParse(widthText, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedWidth) ||
                                !double.IsFinite(parsedWidth) || parsedWidth <= 0)
                                throw new WclException("GridViewColumn.Width must be a positive finite number.", GetLocation(column));
                            width = parsedWidth;
                        }
                        columns.Add(new WclGridViewColumnDefinition(header, path, width, GetLocation(column)));
                    }
                    if (columns.Count == 0) throw new WclException("GridView.Columns must contain at least one column.", GetLocation(columnProperties[0]));
                    parsedGridView = new WclGridViewDefinition(columns, GetLocation(views[0]));
                    items = Array.Empty<WclElement>();
                }
                else if (propertyName is "ContentTemplate" or "ItemTemplate")
                {
                    var isContentTemplate = propertyName == "ContentTemplate";
                    if (isContentTemplate && ownerType is not ("Button" or "ContentControl" or "ContentPresenter" or "Border" or "ScrollViewer") ||
                        !isContentTemplate && ownerType is not ("ItemsControl" or "ListView" or "ComboBox"))
                        throw new WclException($"{propertyName} is not supported on '{ownerType}'.", GetLocation(child));

                    var templateElements = child.Elements().ToArray();
                    if (templateElements.Length != 1 ||
                        templateElements[0].Name.LocalName != "DataTemplate" ||
                        templateElements[0].Name.NamespaceName != PresentationNamespace)
                        throw new WclException(
                            "Template property must contain exactly one DataTemplate element.",
                            GetLocation(child));

                    dataTemplate = ParseDataTemplateDefinition(templateElements[0], allowDataType: false);
                    items = Array.Empty<WclElement>();
                }
                else if (propertyName is "ContentTemplateSelector" or "ItemTemplateSelector")
                {
                    var isContentSelector = propertyName == "ContentTemplateSelector";
                    if (isContentSelector && ownerType is not ("Button" or "ContentControl" or "ContentPresenter" or "Border" or "ScrollViewer") ||
                        !isContentSelector && ownerType is not ("ItemsControl" or "ListView" or "ComboBox"))
                        throw new WclException($"{propertyName} is not supported on '{ownerType}'.", GetLocation(child));

                    var selectorElements = child.Elements().ToArray();
                    if (selectorElements.Length != 1 || selectorElements[0].Name.LocalName != "DataTemplateSelector" ||
                        selectorElements[0].Name.NamespaceName != PresentationNamespace ||
                        selectorElements[0].Attributes().Any(attribute => !attribute.IsNamespaceDeclaration) ||
                        selectorElements[0].Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                        throw new WclException(
                            $"{propertyName} must contain exactly one empty DataTemplateSelector element.",
                            GetLocation(child));

                    var templates = new List<WclDataTemplateDefinition>();
                    var dataTypes = new HashSet<string>(StringComparer.Ordinal);
                    var hasFallback = false;
                    foreach (var templateElement in selectorElements[0].Elements())
                    {
                        if (templateElement.Name.LocalName != "DataTemplate" || templateElement.Name.NamespaceName != PresentationNamespace)
                            throw new WclException("DataTemplateSelector supports only DataTemplate children.", GetLocation(templateElement));

                        var template = ParseDataTemplateDefinition(templateElement, allowDataType: true);
                        if (template.DataType is null)
                        {
                            if (hasFallback)
                                throw new WclException("DataTemplateSelector can declare only one fallback DataTemplate.", template.Source);
                            hasFallback = true;
                        }
                        else if (!dataTypes.Add(template.DataType))
                        {
                            throw new WclException($"DataTemplateSelector contains duplicate DataType '{template.DataType}'.", template.Source);
                        }
                        templates.Add(template);
                    }

                    if (templates.Count == 0 || dataTypes.Count == 0)
                        throw new WclException("DataTemplateSelector requires at least one DataTemplate with a DataType attribute.", GetLocation(selectorElements[0]));

                    dataTemplateSelector = new WclDataTemplateSelectorDefinition(templates, GetLocation(selectorElements[0]));
                    items = Array.Empty<WclElement>();
                }
                else if (propertyName == "Template")
                {
                    if (ownerType is not ("Button" or "CheckBox" or "ContentControl" or "ScrollViewer" or "ItemsControl" or "ListView"))
                        throw new WclException($"ControlTemplate is not supported on '{ownerType}' in this WCL subset.", GetLocation(child));
                    var templateElements = child.Elements().ToArray();
                    if (templateElements.Length != 1 || templateElements[0].Name.LocalName != "ControlTemplate" ||
                        templateElements[0].Name.NamespaceName != PresentationNamespace)
                        throw new WclException($"{ownerType}.Template must contain exactly one ControlTemplate element.", GetLocation(child));
                    var parsedTemplate = ParseElement(templateElements[0]);
                    if (parsedTemplate.Properties.Count != 0 || parsedTemplate.PropertyElements.Count != 0 ||
                        parsedTemplate.Events.Count != 0 || parsedTemplate.Name is not null || parsedTemplate.ResourceKey is not null)
                        throw new WclException("ControlTemplate attributes, resources, and events are not supported in this WCL subset.", parsedTemplate.Source);
                    if (parsedTemplate.Children.Count != 1)
                        throw new WclException("ControlTemplate must contain exactly one root visual element.", parsedTemplate.Source);
                    controlTemplate = new WclControlTemplateDefinition(parsedTemplate.Children[0], parsedTemplate.Source);
                    items = Array.Empty<WclElement>();
                }
                else
                {
                    items = child.Elements().Select(item => ParseElement(item)).ToArray();
                }

                propertyElements.Add(new WclPropertyElement(ownerType, propertyName, items, GetLocation(child))
                {
                    DataTemplate = dataTemplate,
                    DataTemplateSelector = dataTemplateSelector,
                    ControlTemplate = controlTemplate,
                    VisualStateGroups = parsedVisualStateGroups,
                    GridView = parsedGridView
                });
            }
            else
            {
                children.Add(ParseElement(child));
            }
        }

        var inlineText = string.Concat(
            element.Nodes()
                .OfType<XText>()
                .Where(text => !string.IsNullOrWhiteSpace(text.Value))
                .Select(text => text.Value));

        if (!string.IsNullOrWhiteSpace(inlineText))
        {
            var propertyName = element.Name.LocalName switch
            {
                "TextBlock" => "Text",
                "Button" => "Content",
                "Thickness" when isResource => "Value",
                "Double" when isDoubleResource => "Value",
                "Boolean" when isBooleanResource => "Value",
                "String" when isStringResource => "Value",
                "Int32" when isInt32Resource => "Value",
                _ => null
            };

            if (propertyName is null)
            {
                throw new WclException(
                    $"Inline text content is not supported for '{element.Name.LocalName}'.",
                    location);
            }

            if (properties.Any(property => property.Name == propertyName))
            {
                throw new WclException(
                    $"Specify either the '{propertyName}' attribute or inline text, not both.",
                    location);
            }

            properties.Add(new WclProperty(
                propertyName,
                string.Empty,
                inlineText,
                location));
        }

        WclStyleDefinition? styleDefinition = null;
        if (isResource && element.Name.LocalName == "Style")
        {
            if (!string.Equals(element.Name.NamespaceName, PresentationNamespace, StringComparison.Ordinal))
                throw new WclException("Style must use the WCL presentation namespace.", location);
            var targetTypeProperty = properties.SingleOrDefault(property => property.Name == "TargetType")
                ?? throw new WclException("Style requires a TargetType attribute.", location);
            if (properties.Any(property => property.Name != "TargetType"))
                throw new WclException("Style supports only the TargetType attribute in this subset.", properties.First(property => property.Name != "TargetType").Source);
            if (events.Count != 0 || propertyElements.Count != 0 || string.IsNullOrWhiteSpace(targetTypeProperty.Value))
                throw new WclException("Style attributes and property elements are not supported in this subset.", location);
            var setters = new List<WclStyleSetterDefinition>();
            var seenProperties = new HashSet<string>(StringComparer.Ordinal);
            foreach (var setter in children)
            {
                if (setter.NamespaceUri != PresentationNamespace || setter.TypeName != "Setter" ||
                    setter.Children.Count != 0 || setter.PropertyElements.Count != 0 || setter.Events.Count != 0)
                    throw new WclException("Style may contain only empty Setter elements.", setter.Source);
                var property = setter.FindProperty("Property") ?? throw new WclException("Style Setter requires Property.", setter.Source);
                var value = setter.FindProperty("Value") ?? throw new WclException("Style Setter requires Value.", setter.Source);
                if (setter.Properties.Count != 2)
                    throw new WclException("Style Setter supports only Property and Value attributes.", setter.Source);
                if (string.IsNullOrWhiteSpace(property.Value) || string.IsNullOrWhiteSpace(value.Value))
                    throw new WclException("Style Setter Property and Value must be non-empty.", setter.Source);
                var supportsResourceReference = property.Value is
                    "Background" or "Foreground" or "RenderTransform" or "RenderTransformOrigin" or "AccessKeyManager.AccessKey" or "PlaceholderText" or "AcceptsReturn" or "TextWrapping" or "FontSize" or "FontWeight" or "LineHeight" or "IsReadOnly" or "MaxLength" or "IsChecked" or "SelectedIndex" or "IsThreeState" or "HorizontalScrollBarVisibility" or "VerticalScrollBarVisibility" or "BringIntoViewOnFocusChange" or "AllowAutoHide" or "FocusManager.IsFocusScope";
                if (value.DynamicResourceReference is not null && !supportsResourceReference)
                    throw new WclException(
                        $"DynamicResource is not supported for Style Setter '{property.Value}'. Supported dynamic setters are Background / Foreground brushes, TextBlock typography (FontSize, FontWeight and LineHeight), RenderTransform, RenderTransformOrigin, AccessKeyManager.AccessKey, TextBox editing properties, CheckBox.IsChecked / IsThreeState, ComboBox/ListView.SelectedIndex, ScrollViewer properties and FocusManager.IsFocusScope.",
                        value.Source);
                if (value.StaticResourceReference is not null && !supportsResourceReference)
                    throw new WclException("Style Setter StaticResource references are supported only for Background / Foreground brushes, TextBlock typography (FontSize, FontWeight and LineHeight), RenderTransform, RenderTransformOrigin, AccessKeyManager.AccessKey, TextBox editing properties, CheckBox.IsChecked / IsThreeState, ComboBox/ListView.SelectedIndex, ScrollViewer properties and FocusManager.IsFocusScope in this WCL subset.", value.Source);
                if (value.BindingReference is not null || value.TemplateBindingReference is not null)
                    throw new WclException("Style Setter Binding and TemplateBinding values are not supported in this WCL subset.", value.Source);
                if (!seenProperties.Add(property.Value))
                    throw new WclException($"Style contains duplicate Setter for '{property.Value}'.", setter.Source);
                setters.Add(new WclStyleSetterDefinition(property.Value, value.Value, setter.Source)
                {
                    StaticResourceReference = value.StaticResourceReference,
                    DynamicResourceReference = value.DynamicResourceReference
                });
            }
            styleDefinition = new WclStyleDefinition(targetTypeProperty.Value.Trim(), setters, location);
        }

        return new WclElement(
            element.Name.LocalName,
            element.Name.NamespaceName,
            name,
            properties,
            events,
            children,
            location)
        {
            PropertyElements = propertyElements,
            VisualStateGroups = visualStateGroups,
            ResourceKey = resourceKey,
            Uid = uid,
            StyleDefinition = styleDefinition
        };
    }


    private static WclVisualStateGroupsDefinition ParseVisualStateGroups(XElement propertyElement)
    {
        var source = GetLocation(propertyElement);
        EnsurePropertyElementHasNoAttributesOrText(propertyElement, "VisualStateManager.VisualStateGroups");
        var groups = new List<WclVisualStateGroupDefinition>();
        var groupNames = new HashSet<string>(StringComparer.Ordinal);
        var stateNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var groupElement in propertyElement.Elements())
        {
            EnsurePresentationElement(groupElement, "VisualStateGroup");
            if (groupElement.Name.LocalName != "VisualStateGroup")
                throw new WclException("VisualStateManager.VisualStateGroups may contain only VisualStateGroup elements.", GetLocation(groupElement));
            var groupName = ReadRequiredXamlName(groupElement, "VisualStateGroup");
            if (!groupNames.Add(groupName))
                throw new WclException($"Visual state group '{groupName}' is duplicated.", GetLocation(groupElement));

            var states = new List<WclVisualStateDefinition>();
            TimeSpan? generatedDuration = null;
            var transitionsSeen = false;
            foreach (var stateElement in groupElement.Elements())
            {
                EnsurePresentationElement(stateElement, "VisualState or VisualStateGroup.Transitions");
                if (stateElement.Name.LocalName == "VisualStateGroup.Transitions")
                {
                    if (transitionsSeen)
                        throw new WclException("VisualStateGroup.Transitions can be declared only once.", GetLocation(stateElement));
                    transitionsSeen = true;
                    EnsurePropertyElementHasNoAttributesOrText(stateElement, "VisualStateGroup.Transitions");
                    var transitions = stateElement.Elements().ToArray();
                    if (transitions.Length != 1 || transitions[0].Name.NamespaceName != PresentationNamespace || transitions[0].Name.LocalName != "VisualTransition")
                        throw new WclException("VisualStateGroup.Transitions supports exactly one VisualTransition in this subset.", GetLocation(stateElement));
                    var transition = transitions[0];
                    var durationAttribute = transition.Attribute("GeneratedDuration");
                    if (durationAttribute is null)
                        throw new WclException("VisualTransition requires GeneratedDuration in this subset.", GetLocation(transition));
                    if (transition.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration &&
                            (attribute.Name.NamespaceName.Length != 0 || attribute.Name.LocalName != "GeneratedDuration")) ||
                        transition.Elements().Any() || transition.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                        throw new WclException("VisualTransition supports only the GeneratedDuration attribute.", GetLocation(transition));
                    if (!TimeSpan.TryParse(durationAttribute.Value, CultureInfo.InvariantCulture, out var duration) || duration < TimeSpan.Zero || duration > TimeSpan.FromMinutes(1))
                        throw new WclException("VisualTransition.GeneratedDuration must be a non-negative TimeSpan no greater than one minute.", GetLocation(durationAttribute));
                    generatedDuration = duration;
                    continue;
                }
                if (stateElement.Name.LocalName != "VisualState")
                    throw new WclException("VisualStateGroup may contain only VisualState and VisualStateGroup.Transitions elements in this subset.", GetLocation(stateElement));
                var stateName = ReadRequiredXamlName(stateElement, "VisualState");
                if (!stateNames.Add(stateName))
                    throw new WclException($"Visual state '{stateName}' is duplicated in this template.", GetLocation(stateElement));

                var setters = new List<WclVisualStateSetterDefinition>();
                var setterTargets = new HashSet<string>(StringComparer.Ordinal);
                WclAdaptiveTriggerDefinition? adaptiveTrigger = null;
                var stateTriggersSeen = false;
                var stateSettersSeen = false;
                foreach (var setterCollection in stateElement.Elements())
                {
                    EnsurePresentationElement(setterCollection, "VisualState.Setters or VisualState.StateTriggers");
                    if (setterCollection.Name.LocalName == "VisualState.StateTriggers")
                    {
                        if (stateTriggersSeen)
                            throw new WclException("VisualState.StateTriggers can be declared only once.", GetLocation(setterCollection));
                        stateTriggersSeen = true;
                        adaptiveTrigger = ParseAdaptiveTrigger(setterCollection);
                        continue;
                    }
                    if (setterCollection.Name.LocalName != "VisualState.Setters")
                        throw new WclException("VisualState supports only the VisualState.Setters and VisualState.StateTriggers property elements.", GetLocation(setterCollection));
                    if (stateSettersSeen)
                        throw new WclException("VisualState.Setters can be declared only once.", GetLocation(setterCollection));
                    stateSettersSeen = true;
                    EnsurePropertyElementHasNoAttributesOrText(setterCollection, "VisualState.Setters");
                    foreach (var setterElement in setterCollection.Elements())
                    {
                        EnsurePresentationElement(setterElement, "Setter");
                        if (setterElement.Name.LocalName != "Setter")
                            throw new WclException("VisualState.Setters may contain only Setter elements.", GetLocation(setterElement));
                        var target = ReadRequiredAttribute(setterElement, "Target");
                        var value = ReadSetterValueAttribute(setterElement, out var staticResourceReference);
                        if (staticResourceReference is not null &&
                            target[(target.LastIndexOf('.') + 1)..] != "RenderTransform")
                            throw new WclException("Visual-state Setter StaticResource is currently supported only for RenderTransform.", GetLocation(setterElement));
                        foreach (var attribute in setterElement.Attributes())
                        {
                            if (attribute.IsNamespaceDeclaration) continue;
                            if (attribute.Name.NamespaceName.Length != 0 ||
                                attribute.Name.LocalName is not ("Target" or "Value"))
                                throw new WclException($"Setter attribute '{attribute.Name}' is not supported.", GetLocation(attribute));
                        }
                        if (setterElement.Elements().Any() ||
                            setterElement.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                            throw new WclException("Setter must be empty and specify Target and Value as attributes.", GetLocation(setterElement));
                        ValidateSetterTarget(target, GetLocation(setterElement));
                        if (!setterTargets.Add(target))
                            throw new WclException($"Visual-state Setter target '{target}' is duplicated in state '{stateName}'.", GetLocation(setterElement));
                        setters.Add(new WclVisualStateSetterDefinition(target, value, GetLocation(setterElement))
                        {
                            StaticResourceReference = staticResourceReference
                        });
                    }
                }
                if (stateElement.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                    throw new WclException("VisualState cannot contain text.", GetLocation(stateElement));
                states.Add(new WclVisualStateDefinition(stateName, setters, GetLocation(stateElement))
                {
                    AdaptiveTrigger = adaptiveTrigger
                });
            }
            var adaptiveStates = states.Where(state => state.AdaptiveTrigger is not null).ToArray();
            if (adaptiveStates.Length > 0)
            {
                if (adaptiveStates.Select(state => state.AdaptiveTrigger!.IsContainerScope).Distinct().Count() > 1)
                    throw new WclException(
                        "A VisualStateGroup cannot mix Window-scoped and container-scoped AdaptiveTrigger declarations.",
                        adaptiveStates.First(state => state.AdaptiveTrigger!.IsContainerScope).Source);

                var isContainerScope = adaptiveStates[0].AdaptiveTrigger!.IsContainerScope;
                var fallbackStates = adaptiveStates.Where(state =>
                    state.AdaptiveTrigger!.MinWindowWidth == 0 && state.AdaptiveTrigger.MinWindowHeight == 0).ToArray();
                if (fallbackStates.Length != 1)
                {
                    var baseline = isContainerScope
                        ? "MinWidth=\"0\" and MinHeight=\"0\""
                        : "MinWindowWidth=\"0\" and MinWindowHeight=\"0\"";
                    throw new WclException(
                        $"A VisualStateGroup with AdaptiveTrigger requires exactly one baseline state with {baseline}.",
                        groupElement is null ? source : GetLocation(groupElement));
                }
                var duplicateTriggers = adaptiveStates
                    .GroupBy(state => (state.AdaptiveTrigger!.MinWindowWidth, state.AdaptiveTrigger.MinWindowHeight))
                    .FirstOrDefault(group => group.Count() > 1);
                if (duplicateTriggers is not null)
                    throw new WclException("AdaptiveTrigger minimum-size combinations must be unique within a VisualStateGroup.", duplicateTriggers.First().Source);
            }
            groups.Add(new WclVisualStateGroupDefinition(groupName, states, GetLocation(groupElement)) { GeneratedDuration = generatedDuration });
        }

        return new WclVisualStateGroupsDefinition(groups, source);
    }

    private static WclAdaptiveTriggerDefinition ParseAdaptiveTrigger(XElement propertyElement)
    {
        var source = GetLocation(propertyElement);
        EnsurePropertyElementHasNoAttributesOrText(propertyElement, "VisualState.StateTriggers");
        var triggers = propertyElement.Elements().ToArray();
        if (triggers.Length != 1 || triggers[0].Name.NamespaceName != PresentationNamespace ||
            triggers[0].Name.LocalName != "AdaptiveTrigger")
            throw new WclException("VisualState.StateTriggers supports exactly one AdaptiveTrigger in this WCL subset.", source);

        var trigger = triggers[0];
        double? minWidth = null;
        double? minHeight = null;
        var hasWindowScopeAttribute = false;
        var hasContainerScopeAttribute = false;
        foreach (var attribute in trigger.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) continue;
            if (attribute.Name.NamespaceName.Length != 0 ||
                attribute.Name.LocalName is not ("MinWindowWidth" or "MinWindowHeight" or "MinWidth" or "MinHeight"))
                throw new WclException(
                    $"AdaptiveTrigger attribute '{attribute.Name}' is not supported; use MinWindowWidth/MinWindowHeight or MinWidth/MinHeight.",
                    GetLocation(attribute));

            var isWindowAttribute = attribute.Name.LocalName.StartsWith("MinWindow", StringComparison.Ordinal);
            hasWindowScopeAttribute |= isWindowAttribute;
            hasContainerScopeAttribute |= !isWindowAttribute;
            if (!double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
                !double.IsFinite(value) || value < 0 || value > 32768)
                throw new WclException($"AdaptiveTrigger.{attribute.Name.LocalName} must be a finite value between 0 and 32768 epx.", GetLocation(attribute));

            if (attribute.Name.LocalName is "MinWindowWidth" or "MinWidth") minWidth = value;
            else minHeight = value;
        }
        if (hasWindowScopeAttribute && hasContainerScopeAttribute)
            throw new WclException(
                "AdaptiveTrigger cannot mix MinWindowWidth/MinWindowHeight with MinWidth/MinHeight.",
                GetLocation(trigger));
        if (minWidth is null && minHeight is null)
            throw new WclException(
                "AdaptiveTrigger requires MinWindowWidth/MinWindowHeight or MinWidth/MinHeight.",
                GetLocation(trigger));
        if (trigger.Elements().Any() || trigger.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new WclException("AdaptiveTrigger must be empty and specify minimum dimensions as attributes.", GetLocation(trigger));
        return new WclAdaptiveTriggerDefinition(minWidth ?? 0, minHeight ?? 0, GetLocation(trigger))
        {
            IsContainerScope = hasContainerScopeAttribute
        };
    }

    private static void EnsurePresentationElement(XElement element, string expected)
    {
        if (element.Name.NamespaceName != PresentationNamespace)
            throw new WclException($"'{expected}' must use the supported presentation namespace.", GetLocation(element));
    }

    private static void EnsurePropertyElementHasNoAttributesOrText(XElement element, string name)
    {
        if (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
            throw new WclException($"Attributes on '{name}' are not supported.", GetLocation(element));
        if (element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
            throw new WclException($"Text inside '{name}' is not supported.", GetLocation(element));
    }

    private static string ReadRequiredXamlName(XElement element, string kind)
    {
        string? name = null;
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration) continue;
            if ((attribute.Name.NamespaceName == XamlLanguageNamespace && attribute.Name.LocalName == "Name") ||
                (attribute.Name.NamespaceName.Length == 0 && attribute.Name.LocalName == "Name"))
            {
                if (name is not null)
                    throw new WclException($"{kind} cannot declare its name more than once.", GetLocation(attribute));
                name = attribute.Value;
            }
            else
                throw new WclException($"Attribute '{attribute.Name}' is not supported on {kind}.", GetLocation(attribute));
        }
        if (string.IsNullOrWhiteSpace(name))
            throw new WclException($"{kind} must declare a non-empty x:Name.", GetLocation(element));
        return name;
    }

    private static string ReadRequiredAttribute(XElement element, string name)
    {
        var attribute = element.Attribute(name);
        if (attribute is null || string.IsNullOrWhiteSpace(attribute.Value))
            throw new WclException($"Setter requires a non-empty '{name}' attribute.", GetLocation(element));
        return attribute.Value.Trim();
    }

    private static string ReadSetterValueAttribute(XElement element, out WclStaticResourceReference? staticResourceReference)
    {
        var attribute = element.Attribute("Value");
        if (attribute is null)
            throw new WclException("Setter requires a 'Value' attribute.", GetLocation(element));

        var value = attribute.Value;
        if (value.StartsWith("{}", StringComparison.Ordinal))
        {
            staticResourceReference = null;
            return value[2..];
        }
        staticResourceReference = ParseStaticResourceReference(value, GetLocation(attribute));
        if (staticResourceReference is not null)
            return value;
        if (value.StartsWith("{", StringComparison.Ordinal))
            throw new WclException("Visual-state Setter values must be literals, except that RenderTransform also supports StaticResource in this WCL subset.", GetLocation(attribute));
        return value;
    }

    private static void ValidateSetterTarget(string target, WclSourceLocation source)
    {
        var parts = target.Split('.');
        var isAttachedGridProperty = parts.Length == 3 && parts[1] == "Grid" &&
            parts[2] is "Row" or "Column" or "RowSpan" or "ColumnSpan";
        if ((!isAttachedGridProperty && parts.Length != 2) ||
            !IsIdentifier(parts[0]) || !IsIdentifier(parts[^1]))
            throw new WclException(
                "Setter Target must use 'ElementName.PropertyName' or 'ElementName.Grid.Row/Column/RowSpan/ColumnSpan'.",
                source);
    }

    private static bool IsIdentifier(string value) =>
        value.Length > 0 && (char.IsLetter(value[0]) || value[0] == '_') &&
        value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');

    private static WclStaticResourceReference? ParseStaticResourceReference(
        string value,
        WclSourceLocation source)
    {
        var expression = value.Trim();
        const string prefix = "{StaticResource";
        if (!expression.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        if (!expression.EndsWith("}", StringComparison.Ordinal))
            throw new WclException("StaticResource markup extension must end with '}'.", source);

        var body = expression[1..^1].Trim();
        const string extensionName = "StaticResource";
        if (!body.StartsWith(extensionName, StringComparison.Ordinal))
            return null;
        if (body.Length > extensionName.Length && !char.IsWhiteSpace(body[extensionName.Length]))
            return null;

        var key = body[extensionName.Length..].Trim();
        if (key.Length == 0 ||
            key.Any(char.IsWhiteSpace) ||
            key.Contains('{') ||
            key.Contains('}'))
        {
            throw new WclException(
                "StaticResource requires exactly one non-empty resource key.",
                source);
        }

        return new WclStaticResourceReference(key);
    }

    private static WclDynamicResourceReference? ParseDynamicResourceReference(
        string value,
        WclSourceLocation source)
    {
        var expression = value.Trim();
        const string prefix = "{DynamicResource";
        if (!expression.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        if (!expression.EndsWith("}", StringComparison.Ordinal))
            throw new WclException("DynamicResource markup extension must end with '}'.", source);

        var body = expression[1..^1].Trim();
        const string extensionName = "DynamicResource";
        if (body.Length > extensionName.Length && !char.IsWhiteSpace(body[extensionName.Length]))
            return null;
        var key = body[extensionName.Length..].Trim();
        if (key.Length == 0 || key.Any(char.IsWhiteSpace) || key.Contains('{') || key.Contains('}'))
            throw new WclException("DynamicResource requires exactly one non-empty resource key.", source);
        return new WclDynamicResourceReference(key);
    }

    private static WclBindingReference? ParseBindingReference(string value, WclSourceLocation source)
    {
        var expression = value.Trim();
        const string prefix = "{Binding";
        if (!expression.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (expression.Length > prefix.Length && !char.IsWhiteSpace(expression[prefix.Length]) && expression[prefix.Length] != '}') return null;
        if (!expression.EndsWith("}", StringComparison.Ordinal))
            throw new WclException("Binding markup extension must end with '}'.", source);

        var body = expression[1..^1].Trim()["Binding".Length..].Trim();
        var parts = SplitBindingArguments(body);
        if (parts.Count == 0)
            throw new WclException("Binding markup extension contains malformed nested options.", source);
        var path = parts[0].Trim();
        if (!IsBindingPath(path))
            throw new WclException("Binding supports dot-separated public property paths (for example {Binding Customer.Name}).", source);

        string? elementName = null;
        string? ancestorType = null;
        var mode = WclBindingMode.OneWay;
        var modeSpecified = false;
        string? fallbackValue = null;
        var hasFallbackValue = false;
        string? targetNullValue = null;
        var hasTargetNullValue = false;
        string? stringFormat = null;
        var ancestorLevel = 1;
        foreach (var part in parts.Skip(1))
        {
            var separator = part.IndexOf('=');
            if (separator <= 0) throw new WclException("Binding options must use Name=Value syntax.", source);
            var key = part[..separator].Trim();
            var option = part[(separator + 1)..].Trim();
            if (key == "Mode" && !modeSpecified && option is "OneTime" or "OneWay" or "TwoWay")
            {
                mode = option switch
                {
                    "OneTime" => WclBindingMode.OneTime,
                    "TwoWay" => WclBindingMode.TwoWay,
                    _ => WclBindingMode.OneWay
                };
                modeSpecified = true;
            }
            else if (key == "FallbackValue" && !hasFallbackValue && IsBindingScalar(option))
            {
                fallbackValue = option == "{x:Null}" ? null : option;
                hasFallbackValue = true;
            }
            else if (key == "TargetNullValue" && !hasTargetNullValue && IsBindingScalar(option))
            {
                targetNullValue = option == "{x:Null}" ? null : option;
                hasTargetNullValue = true;
            }
            else if (key == "StringFormat" && stringFormat is null && IsValidBindingStringFormat(option))
                stringFormat = option;
            else if (key == "ElementName" && elementName is null && IsSimpleIdentifier(option))
                elementName = option;
            else if (key == "RelativeSource" && ancestorType is null &&
                     option.StartsWith("{RelativeSource", StringComparison.Ordinal) && option.EndsWith("}", StringComparison.Ordinal))
            {
                var relativeBody = option[1..^1].Trim()["RelativeSource".Length..].Trim();
                var relativeParts = SplitBindingArguments(relativeBody);
                if (relativeParts.Count == 0 || relativeParts[0].Trim() != "FindAncestor")
                    throw new WclException("RelativeSource supports only FindAncestor.", source);
                foreach (var relativePart in relativeParts.Skip(1))
                {
                    var relativeSeparator = relativePart.IndexOf('=');
                    if (relativeSeparator <= 0) throw new WclException("RelativeSource options must use Name=Value syntax.", source);
                    var relativeKey = relativePart[..relativeSeparator].Trim();
                    var relativeValue = relativePart[(relativeSeparator + 1)..].Trim();
                    if (relativeKey == "AncestorType" && ancestorType is null && IsSimpleTypeName(relativeValue))
                        ancestorType = relativeValue;
                    else if (relativeKey == "AncestorLevel" && int.TryParse(relativeValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLevel) && parsedLevel > 0)
                        ancestorLevel = parsedLevel;
                    else throw new WclException($"Unsupported RelativeSource option '{relativeKey}'.", source);
                }
                if (ancestorType is null) throw new WclException("RelativeSource FindAncestor requires AncestorType.", source);
            }
            else throw new WclException($"Unsupported or duplicate Binding option '{key}'.", source);
        }
        if (elementName is not null && ancestorType is not null)
            throw new WclException("Binding cannot combine ElementName and RelativeSource.", source);
        return new WclBindingReference(path) { Mode = mode, ElementName = elementName, AncestorType = ancestorType, AncestorLevel = ancestorLevel, FallbackValue = fallbackValue, HasFallbackValue = hasFallbackValue, TargetNullValue = targetNullValue, HasTargetNullValue = hasTargetNullValue, StringFormat = stringFormat };
    }

    private static bool IsValidBindingStringFormat(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Contains('\n') || value.Contains('\r'))
            return false;
        try
        {
            _ = string.Format(CultureInfo.InvariantCulture, value, "value");
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsBindingScalar(string value) =>
        value == "{x:Null}" || (value.Length > 0 && !value.Contains('{') && !value.Contains('}') &&
        !value.StartsWith('=') && !value.EndsWith('='));

    private static List<string> SplitBindingArguments(string value)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '{') depth++;
            else if (value[index] == '}') depth--;
            else if (value[index] == ',' && depth == 0)
            { result.Add(value[start..index].Trim()); start = index + 1; }
            if (depth < 0) return new List<string>();
        }
        if (depth != 0) return new List<string>();
        result.Add(value[start..].Trim());
        return result;
    }

    private static bool IsBindingPath(string path) =>
        !string.IsNullOrEmpty(path) && !path.Any(char.IsWhiteSpace) && !path.Contains('[') && !path.Contains(']') &&
        path.Split('.').All(IsSimpleIdentifier);

    private static bool IsSimpleIdentifier(string value) =>
        value.Length > 0 && (char.IsLetter(value[0]) || value[0] == '_') &&
        value.Skip(1).All(character => char.IsLetterOrDigit(character) || character == '_');

    private static bool IsSimpleTypeName(string value) =>
        value.Length > 0 && value.Split('.').All(IsSimpleIdentifier);

    private static WclTemplateBindingReference? ParseTemplateBindingReference(string value, WclSourceLocation source)
    {
        var expression = value.Trim();
        const string prefix = "{TemplateBinding";
        if (!expression.StartsWith(prefix, StringComparison.Ordinal)) return null;
        if (expression.Length > prefix.Length && !char.IsWhiteSpace(expression[prefix.Length]) && expression[prefix.Length] != '}') return null;
        if (!expression.EndsWith("}", StringComparison.Ordinal))
            throw new WclException("TemplateBinding markup extension must end with '}'.", source);
        var path = expression[1..^1].Trim()["TemplateBinding".Length..].Trim();
        if (path.Length == 0 || path.Any(char.IsWhiteSpace) || path.Contains('{') || path.Contains('}') ||
            path.Split('.').Any(segment => segment.Length == 0 ||
                !(char.IsLetter(segment[0]) || segment[0] == '_') ||
                segment.Skip(1).Any(c => !(char.IsLetterOrDigit(c) || c == '_'))))
            throw new WclException("TemplateBinding supports a simple property path (for example {TemplateBinding Content} or {TemplateBinding AutomationProperties.Name}).", source);
        return new WclTemplateBindingReference(path);
    }

    private static WclSourceLocation GetLocation(XObject node)
    {
        if (node is IXmlLineInfo lineInfo && lineInfo.HasLineInfo())
            return new WclSourceLocation(lineInfo.LineNumber, lineInfo.LinePosition);

        return WclSourceLocation.Unknown;
    }
}
