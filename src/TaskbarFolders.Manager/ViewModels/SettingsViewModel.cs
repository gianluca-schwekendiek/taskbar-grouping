using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Manager.Services;
using TaskbarFolders.Shared.Configuration;
using TaskbarFolders.Shared.Models;

namespace TaskbarFolders.Manager.ViewModels;

/// <summary>
/// Backing view model for the Settings window. Loads the current <see cref="AppSettings"/>
/// and the registry-backed auto-start state, tracks unsaved edits, and reconciles both on
/// <see cref="SaveCommand"/>.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly IAppSettingsStore _store;
    private readonly IAutoStartService _autoStartService;
    private readonly IThemeService _themeService;
    private readonly ILauncherHostService _launcherHostService;
    private readonly ILogger<SettingsViewModel>? _logger;

    private bool _suppressDirtyTracking;

    /// <summary>Initializes a new instance.</summary>
    public SettingsViewModel(
        IAppSettingsStore store,
        IAutoStartService autoStart,
        IThemeService themeService,
        ILauncherHostService launcherHostService,
        ILogger<SettingsViewModel>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(autoStart);
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(launcherHostService);

        _store = store;
        _autoStartService = autoStart;
        _themeService = themeService;
        _launcherHostService = launcherHostService;
        _logger = logger;
    }

    [ObservableProperty]
    private ThemePreference _theme;

    [ObservableProperty]
    private bool _autoStart;

    [ObservableProperty]
    private bool _keepLauncherRunning = true;

    [ObservableProperty]
    private PopupPositionPreference _popupPosition;

    /// <summary>Whether any property has been mutated since the last load or save.</summary>
    [ObservableProperty]
    private bool _hasUnsavedChanges;

    /// <summary>Loads the current settings into the view model and resets the dirty flag.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _store.LoadAsync(cancellationToken).ConfigureAwait(true);

        _suppressDirtyTracking = true;
        try
        {
            Theme = settings.Theme;
            // The registry is the source of truth for auto-start — settings.AutoStart is
            // mirrored on Save, but if the user removed the run entry by hand the registry wins.
            AutoStart = _autoStartService.IsEnabled;
            KeepLauncherRunning = settings.KeepLauncherRunning;
            PopupPosition = settings.PopupPosition;
        }
        finally
        {
            _suppressDirtyTracking = false;
            HasUnsavedChanges = false;
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        var settings = new AppSettings
        {
            Theme = Theme,
            AutoStart = AutoStart,
            KeepLauncherRunning = KeepLauncherRunning,
            PopupPosition = PopupPosition,
        };

        await _store.SaveAsync(settings).ConfigureAwait(true);

        if (AutoStart)
        {
            _autoStartService.Enable();
        }
        else
        {
            _autoStartService.Disable();
        }

        _themeService.SetPreference(Theme);

        HasUnsavedChanges = false;
        await _launcherHostService.ApplyAsync(settings.KeepLauncherRunning).ConfigureAwait(true);
        _logger?.LogInformation("Settings saved. Theme={Theme} AutoStart={AutoStart} KeepLauncherRunning={KeepLauncherRunning} Position={Position}.",
            settings.Theme, settings.AutoStart, settings.KeepLauncherRunning, settings.PopupPosition);
    }

    partial void OnThemeChanged(ThemePreference value) => MarkDirty();
    partial void OnAutoStartChanged(bool value) => MarkDirty();
    partial void OnKeepLauncherRunningChanged(bool value) => MarkDirty();
    partial void OnPopupPositionChanged(PopupPositionPreference value) => MarkDirty();

    private void MarkDirty()
    {
        if (!_suppressDirtyTracking)
        {
            HasUnsavedChanges = true;
        }
    }
}
