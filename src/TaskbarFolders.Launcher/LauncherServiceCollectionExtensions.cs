using System.Runtime.Versioning;
using Microsoft.Extensions.DependencyInjection;
using TaskbarFolders.Core.Icons;
using TaskbarFolders.Core.Shortcuts;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Launcher.Views;
using TaskbarFolders.Shared.Configuration;

namespace TaskbarFolders.Launcher;

/// <summary>
/// Centralised service-registration helper. Extracted from <see cref="App.OnStartup"/> so
/// the same registration graph can be exercised by composition tests without parsing CLI
/// args or spawning real processes.
/// </summary>
/// <remarks>
/// Annotation bumped from <c>"windows"</c> to <c>"windows10.0.19041.0"</c> in v0.4 because
/// <see cref="TaskbarPinRunner"/> uses WinRT TaskbarManager which requires Win10 1903+.
/// The project TFM <c>net8.0-windows10.0.19041.0</c> enforces this anyway; the explicit
/// attribute lets CA1416 verify it.
/// </remarks>
[SupportedOSPlatform("windows10.0.19041.0")]
public static class LauncherServiceCollectionExtensions
{
    /// <summary>
    /// Registers every Launcher-side service, view model, and view used by the running app.
    /// Caller supplies <paramref name="paths"/> so production (<c>%APPDATA%</c>) and tests
    /// (a temporary folder) share the same registration list.
    /// </summary>
    /// <remarks>
    /// Nothing that belongs to a single click is registered here. <see cref="PopupPresenter"/>
    /// creates it per popup, because a resident launcher serves many clicks from one container.
    /// </remarks>
    public static IServiceCollection AddTaskbarFoldersLauncher(
        this IServiceCollection services,
        IAppDataPathProvider paths)
    {
        services.AddSingleton(paths);

        // Persistence — the launcher is read-only against group configs and settings.
        services.AddSingleton<IGroupConfigStore, JsonGroupConfigStore>();
        services.AddSingleton<IAppSettingsStore, JsonAppSettingsStore>();

        // Icon engine — needed for the popup tiles.
        services.AddSingleton<IIconExtractor, ShellIconExtractor>();
        services.AddSingleton<IIconCache, FileSystemIconCache>();

        // Launcher-only services.
        services.AddSingleton<IProcessLauncher, ProcessLauncher>();
        services.AddSingleton<PopupPresenter>();
        services.AddSingleton<EnvironmentRefresher>();
        services.AddSingleton<IShortcutReader, ShortcutReader>();
        services.AddSingleton<PinVerifier>();
        services.AddSingleton<TaskbarPinRunner>();

        services.AddTransient<PinHostWindow>();

        return services;
    }
}
