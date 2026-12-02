using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Themes;

/// <summary>
/// Guards the popup's Light/Dark dictionaries against drifting apart. <c>LauncherThemeApplier.Apply</c>
/// merges whichever dictionary matches the resolved theme, so a key present in one file and
/// missing from the other leaves the popup with an unresolved brush or effect in exactly one
/// theme — and nothing in the headless suite renders the popup to catch it.
/// </summary>
public sealed class ThemeDictionaryTests
{
    private static readonly XNamespace _xamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void LightAndDark_DefineExactlyTheSameKeys()
    {
        var light = KeysIn("Light.xaml");
        var dark = KeysIn("Dark.xaml");

        dark.Except(light).Should().BeEmpty("every key in Dark.xaml needs a Light.xaml counterpart");
        light.Except(dark).Should().BeEmpty("every key in Light.xaml needs a Dark.xaml counterpart");
    }

    [Theory]
    [InlineData("Light.xaml")]
    [InlineData("Dark.xaml")]
    public void EveryThemeDictionary_DefinesTheKeysThePopupConsumes(string themeFile)
    {
        var defined = KeysIn(themeFile);
        var popup = Path.Combine(FindRepoRoot(), "src", "TaskbarFolders.Launcher", "Views", "PopupWindow.xaml");

        // A key the window defines in its own resources (the tile template it swaps when
        // animations are off) resolves there first and is not the theme's to provide.
        var referenced = DynamicResourceKeysIn(popup).Except(KeysDefinedIn(popup)).ToList();

        referenced.Should().NotBeEmpty("the popup is expected to resolve themed brushes");
        referenced.Except(defined).Should().BeEmpty($"{themeFile} must define every resource the popup resolves");
    }

    [Theory]
    [InlineData("Light.xaml")]
    [InlineData("Dark.xaml")]
    public void EveryThemeDictionary_DefinesTheLabelHalo(string themeFile)
    {
        // The popup is fully transparent, so the labels render onto the wallpaper. The halo
        // is what keeps them legible when the wallpaper's brightness matches the text.
        KeysIn(themeFile).Should().Contain("LabelShadow");
    }

    private static IReadOnlyCollection<string> KeysIn(string fileName) =>
        KeysDefinedIn(Path.Combine(FindRepoRoot(), "src", "TaskbarFolders.Launcher", "Themes", fileName));

    private static IReadOnlyCollection<string> KeysDefinedIn(string path) =>
        XDocument.Load(path)
            .Descendants()
            .Select(e => e.Attribute(_xamlNamespace + "Key")?.Value)
            .Where(v => v is not null)
            .Select(v => v!)
            .ToHashSet(StringComparer.Ordinal);

    private static IReadOnlyCollection<string> DynamicResourceKeysIn(string path) =>
        System.Text.RegularExpressions.Regex
            .Matches(File.ReadAllText(path), @"\{DynamicResource\s+([A-Za-z0-9_]+)\s*\}")
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TaskbarFolders.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName
            ?? throw new InvalidOperationException("Could not locate TaskbarFolders.sln above the test assembly.");
    }
}
