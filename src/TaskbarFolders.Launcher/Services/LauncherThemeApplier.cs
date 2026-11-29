using System;
using System.Runtime.Versioning;
using System.Windows;
using Microsoft.Win32;
using TaskbarFolders.Shared.Models;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Applies the theme to the launcher process before each popup is built. A popup lives
/// briefly, so there is no need for a live theme-change listener like the Manager has.
/// </summary>
[SupportedOSPlatform("windows")]
public static class LauncherThemeApplier
{
    private const string LightDictionaryUri = "/TaskbarFolders.Launcher;component/Themes/Light.xaml";
    private const string DarkDictionaryUri = "/TaskbarFolders.Launcher;component/Themes/Dark.xaml";

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";

    /// <summary>Merges the chosen theme dictionary into <see cref="Application.Resources"/>.</summary>
    public static void Apply(Application app, ThemePreference preference)
    {
        ArgumentNullException.ThrowIfNull(app);

        var effective = Resolve(preference);
        var uri = effective == ThemePreference.Dark
            ? new Uri(DarkDictionaryUri, UriKind.Relative)
            : new Uri(LightDictionaryUri, UriKind.Relative);

        Replace(app.Resources, new ResourceDictionary { Source = uri });
    }

    /// <summary>
    /// Makes <paramref name="theme"/> the only theme. A resident launcher applies one per
    /// click, and WPF uses the last merged dictionary that defines a key. Inserting new ones
    /// in front would keep the first theme active and leak one dictionary per click.
    /// </summary>
    internal static void Replace(ResourceDictionary resources, ResourceDictionary theme)
    {
        resources.MergedDictionaries.Clear();
        resources.MergedDictionaries.Add(theme);
    }

    /// <summary>
    /// Resolves <see cref="ThemePreference.System"/> against the current Windows setting.
    /// Light/Dark return verbatim. Defaults to Light if the registry key is missing.
    /// </summary>
    public static ThemePreference Resolve(ThemePreference preference)
    {
        if (preference != ThemePreference.System)
        {
            return preference;
        }

        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: false);
        return key?.GetValue(AppsUseLightThemeValue) is int value && value == 0
            ? ThemePreference.Dark
            : ThemePreference.Light;
    }
}
