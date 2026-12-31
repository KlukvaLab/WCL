using System.Xml;
using System.Xml.Linq;

namespace Wcl.Runtime;

/// <summary>Loads string-only RESX/RESW XML without deserializing arbitrary resource objects.</summary>
public static class WclLocalizationResourceLoader
{
    /// <summary>Maximum accepted XML size for a localization file.</summary>
    public const long MaximumFileCharacters = 4 * 1024 * 1024;

    /// <summary>Loads string entries from a RESX file.</summary>
    public static WclResourceDictionary LoadResx(string path) => LoadFile(path);

    /// <summary>Loads string entries from a RESW file.</summary>
    public static WclResourceDictionary LoadResw(string path) => LoadFile(path);

    /// <summary>Loads string entries from a RESX/RESW XML stream without taking ownership of the stream.</summary>
    public static WclResourceDictionary LoadXml(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumFileCharacters,
            MaxCharactersFromEntities = 0,
            CloseInput = false
        };

        using var reader = XmlReader.Create(stream, settings);
        var document = XDocument.Load(reader, LoadOptions.None);
        if (document.Root?.Name != "root")
            throw new InvalidDataException("A RESX/RESW document must have a <root> element.");

        var resources = new WclResourceDictionary();
        foreach (var element in document.Root.Elements())
        {
            if (element.Name == XName.Get("resheader") || element.Name == XName.Get("metadata") ||
                element.Name == XName.Get("assembly")) continue;
            if (element.Name != "data")
                throw new InvalidDataException($"Unsupported RESX/RESW element '{element.Name.LocalName}'.");

            var key = (string?)element.Attribute("name");
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidDataException("A RESX/RESW <data> entry must have a non-empty name attribute.");

            if (element.Attribute("mimetype") is not null)
                throw new NotSupportedException($"Resource '{key}' uses a serialized mimetype; only string resources are supported.");
            if (element.Attribute("type") is { } typeAttribute &&
                !string.Equals(typeAttribute.Value.Split(',')[0].Trim(), "System.String", StringComparison.Ordinal))
                throw new NotSupportedException($"Resource '{key}' has type '{typeAttribute.Value}'; only System.String resources are supported.");

            var values = element.Elements().Where(child => child.Name == "value").ToArray();
            if (values.Length != 1 || values[0].HasElements)
                throw new InvalidDataException($"Resource '{key}' must contain exactly one plain-text <value> element.");

            try
            {
                resources.Add(key, values[0].Value);
            }
            catch (ArgumentException exception)
            {
                throw new InvalidDataException($"Resource key '{key}' is duplicated or invalid.", exception);
            }
        }

        return resources;
    }

    private static WclResourceDictionary LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return LoadXml(stream);
    }
}
