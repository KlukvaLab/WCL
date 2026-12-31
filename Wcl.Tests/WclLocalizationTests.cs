using System.Text;
using System.Xml;
using Wcl.Runtime;
using Xunit;

namespace Wcl.Tests;

public sealed class WclLocalizationTests
{
    [Fact]
    public void ResolvesExactCultureThenParentAndConfiguredDefault()
    {
        var manager = new WclLocalizationManager("en-US");
        var english = new WclResourceDictionary();
        english.Add("Greeting", "Hello");
        english.Add("EnglishOnly", "English fallback");
        var french = new WclResourceDictionary();
        french.Add("Greeting", "Bonjour");
        french.Add("FrenchOnly", "Français");
        var canadianFrench = new WclResourceDictionary();
        canadianFrench.Add("Greeting", "Allô");

        manager.AddLanguage("en", english);
        manager.AddLanguage("fr", french);
        manager.AddLanguage("fr-CA", canadianFrench);

        var changes = new List<(string? Previous, string? Current)>();
        manager.LanguageChanged += (_, args) => changes.Add((args.PreviousLanguage, args.CurrentLanguage));

        manager.SetLanguage("fr-CA");
        Assert.Equal("fr-CA", manager.CurrentLanguage);
        Assert.Equal("Allô", manager.Resources.Get("Greeting"));
        Assert.Equal("Français", manager.Resources.Get("FrenchOnly"));
        Assert.Equal("English fallback", manager.Resources.Get("EnglishOnly"));
        Assert.Equal(new[] { english, french, canadianFrench }, manager.Resources.MergedDictionaries);

        manager.SetLanguage("fr-FR");
        Assert.Equal("fr-FR", manager.CurrentLanguage);
        Assert.Equal("Bonjour", manager.Resources.Get("Greeting"));
        (string? Previous, string? Current)[] expectedChanges = [(null, "fr-CA"), ("fr-CA", "fr-FR")];
        Assert.Equal(expectedChanges, changes);
    }

    [Fact]
    public void AddingAndRemovingLanguagesRefreshesTheActiveFallbackChain()
    {
        var manager = new WclLocalizationManager("en");
        var english = new WclResourceDictionary();
        english.Add("Greeting", "Hello");
        var french = new WclResourceDictionary();
        french.Add("Greeting", "Bonjour");
        var canadianFrench = new WclResourceDictionary();
        canadianFrench.Add("Greeting", "Allô");

        manager.AddLanguage("en", english);
        manager.AddLanguage("fr", french);
        manager.SetLanguage("fr-CA");
        Assert.Equal("Bonjour", manager.Resources.Get("Greeting"));

        manager.AddLanguage("fr-CA", canadianFrench);
        Assert.Equal("Allô", manager.Resources.Get("Greeting"));

        Assert.True(manager.RemoveLanguage("fr-CA"));
        Assert.Equal("Bonjour", manager.Resources.Get("Greeting"));
        Assert.Equal("fr-CA", manager.CurrentLanguage);

        Assert.True(manager.RemoveLanguage("fr"));
        Assert.Equal("Hello", manager.Resources.Get("Greeting"));

        Assert.True(manager.RemoveLanguage("en"));
        Assert.Null(manager.CurrentLanguage);
        Assert.Empty(manager.Resources.MergedDictionaries);
        Assert.False(manager.RemoveLanguage("de"));
    }

    [Fact]
    public void FailedActiveLanguageRegistrationIsTransactional()
    {
        var manager = new WclLocalizationManager("en");
        var english = new WclResourceDictionary();
        english.Add("Greeting", "Hello");
        var french = new WclResourceDictionary();
        french.Add("Greeting", "Bonjour");
        manager.AddLanguage("en", english);
        manager.AddLanguage("fr", french);
        manager.SetLanguage("fr-CA");

        var cyclic = new WclResourceDictionary();
        cyclic.AddMergedDictionary(manager.Resources);
        Assert.Throws<InvalidOperationException>(() => manager.AddLanguage("fr-CA", cyclic));

        Assert.Equal(new[] { "en", "fr" }, manager.Languages);
        Assert.Equal("fr-CA", manager.CurrentLanguage);
        Assert.Equal(new[] { english, french }, manager.Resources.MergedDictionaries);
        Assert.Equal("Bonjour", manager.Resources.Get("Greeting"));
    }

    [Fact]
    public void FailedLanguageSelectionDoesNotChangeCurrentLanguage()
    {
        var manager = new WclLocalizationManager();
        manager.AddLanguage("en", new WclResourceDictionary());
        manager.SetLanguage("en");

        Assert.Throws<KeyNotFoundException>(() => manager.SetLanguage("de-DE"));
        Assert.Equal("en", manager.CurrentLanguage);
        Assert.Single(manager.Resources.MergedDictionaries);
        Assert.Throws<ArgumentException>(() => manager.SetLanguage("not a culture tag"));
        Assert.Throws<ArgumentException>(() => manager.AddLanguage("", new WclResourceDictionary()));
        Assert.Throws<ArgumentException>(() => manager.AddLanguage("en", new WclResourceDictionary()));
    }

    [Fact]
    public void ClearLanguageDetachesActiveDictionariesAndRaisesChange()
    {
        var manager = new WclLocalizationManager();
        var english = new WclResourceDictionary();
        english.Add("Greeting", "Hello");
        manager.AddLanguage("en", english);
        manager.SetLanguage("en");
        var events = 0;
        manager.LanguageChanged += (_, _) => events++;

        manager.ClearLanguage();
        manager.ClearLanguage();

        Assert.Null(manager.CurrentLanguage);
        Assert.Empty(manager.Resources.MergedDictionaries);
        Assert.Equal(1, events);
    }

    [Fact]
    public void LoadsStringEntriesFromResxAndReswXml()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <root>
              <resheader name="resmimetype"><value>text/microsoft-resx</value></resheader>
              <assembly alias="System.Private.CoreLib" name="System.Private.CoreLib" />
              <data name="MainWindow.Title"><value>Settings</value></data>
              <data name="Button.Save" xml:space="preserve"><value> Save changes </value></data>
              <data name="Empty" type="System.String, System.Private.CoreLib"><value /></data>
              <metadata name="Designer"><value>ignored</value></metadata>
            </root>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var resources = WclLocalizationResourceLoader.LoadXml(stream);

        Assert.Equal("Settings", resources.Get("MainWindow.Title"));
        Assert.Equal(" Save changes ", resources.Get("Button.Save"));
        Assert.Equal(string.Empty, resources.Get("Empty"));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void ManagerLoadsResxAndReswFilesFromDisk()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"wcl-localization-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var resxPath = Path.Combine(directory, "Strings.en.resx");
        var reswPath = Path.Combine(directory, "Strings.ru.resw");
        File.WriteAllText(resxPath, "<root><data name=\"Greeting.Text\"><value>Hello</value></data></root>", Encoding.UTF8);
        File.WriteAllText(reswPath, "<root><data name=\"Greeting.Text\"><value>Привет</value></data></root>", Encoding.UTF8);
        try
        {
            var manager = new WclLocalizationManager();
            manager.AddLanguageFromResx("en", resxPath);
            manager.AddLanguageFromResw("ru", reswPath);
            manager.SetLanguage("en");
            Assert.Equal("Hello", manager.Resources.Get("Greeting.Text"));
            manager.SetLanguage("ru");
            Assert.Equal("Привет", manager.Resources.Get("Greeting.Text"));
            Assert.Throws<ArgumentException>(() => manager.AddLanguage("en", manager.Resources));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RejectsExternalEntitiesAndSerializedResourceObjects()
    {
        const string dtd = """
            <!DOCTYPE root [<!ENTITY secret SYSTEM "file:///etc/passwd">]>
            <root><data name="Unsafe"><value>&secret;</value></data></root>
            """;
        using var dtdStream = new MemoryStream(Encoding.UTF8.GetBytes(dtd));
        Assert.Throws<XmlException>(() => WclLocalizationResourceLoader.LoadXml(dtdStream));

        const string typed = """
            <root><data name="Object" type="System.Drawing.Bitmap, System.Drawing"><value>payload</value></data></root>
            """;
        using var typedStream = new MemoryStream(Encoding.UTF8.GetBytes(typed));
        Assert.Throws<NotSupportedException>(() => WclLocalizationResourceLoader.LoadXml(typedStream));

        const string serialized = """
            <root><data name="Object" mimetype="application/x-microsoft.net.object.binary.base64"><value>AA==</value></data></root>
            """;
        using var serializedStream = new MemoryStream(Encoding.UTF8.GetBytes(serialized));
        Assert.Throws<NotSupportedException>(() => WclLocalizationResourceLoader.LoadXml(serializedStream));
    }

    [Fact]
    public void RejectsInvalidAndDuplicateStringResourceEntries()
    {
        const string duplicate = """
            <root>
              <data name="Greeting"><value>Hello</value></data>
              <data name="Greeting"><value>Bonjour</value></data>
            </root>
            """;
        using var duplicateStream = new MemoryStream(Encoding.UTF8.GetBytes(duplicate));
        Assert.Throws<InvalidDataException>(() => WclLocalizationResourceLoader.LoadXml(duplicateStream));

        const string missingValue = "<root><data name=\"Greeting\" /></root>";
        using var missingValueStream = new MemoryStream(Encoding.UTF8.GetBytes(missingValue));
        Assert.Throws<InvalidDataException>(() => WclLocalizationResourceLoader.LoadXml(missingValueStream));

        const string invalidRoot = "<resources />";
        using var invalidRootStream = new MemoryStream(Encoding.UTF8.GetBytes(invalidRoot));
        Assert.Throws<InvalidDataException>(() => WclLocalizationResourceLoader.LoadXml(invalidRootStream));
    }
}
