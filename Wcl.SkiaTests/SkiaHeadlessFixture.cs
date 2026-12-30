using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using Avalonia.Themes.Fluent;
using Xunit;

namespace Wcl.SkiaTests;

public sealed class SkiaHeadlessFixture
{
    public SkiaHeadlessFixture()
    {
        AppBuilder.Configure<SkiaTestApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .UseSkia()
            .SetupWithoutStarting();
        Application.Current!.Styles.Add(new FluentTheme());
    }

    private sealed class SkiaTestApplication : Application;
}

[CollectionDefinition(Name)]
public sealed class SkiaHeadlessCollection : ICollectionFixture<SkiaHeadlessFixture>
{
    public const string Name = "Avalonia Skia headless";
}
