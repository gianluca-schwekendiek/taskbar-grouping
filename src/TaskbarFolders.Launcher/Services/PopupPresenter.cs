using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Core.Icons;
using TaskbarFolders.Launcher.Configuration;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Launcher.ViewModels;
using TaskbarFolders.Launcher.Views;
using TaskbarFolders.Shared.Configuration;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Opens popups, one at a time. Must be used from the UI thread.
/// </summary>
/// <remarks>
/// Everything that belongs to one click (group, settings, theme, cursor position, view model
/// and window) is created per call. A resident launcher serves many clicks, and sharing any
/// of these would show outdated data or place one popup using another click's position.
/// </remarks>
public sealed class PopupPresenter
{
    private readonly IGroupConfigStore _groupStore;
    private readonly IAppSettingsStore _settingsStore;
    private readonly IIconExtractor _iconExtractor;
    private readonly IIconCache _iconCache;
    private readonly IProcessLauncher _processLauncher;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PopupPresenter> _logger;

    private PopupWindow? _current;
    private int _latestRequest;

    /// <summary>Initializes a new instance.</summary>
    public PopupPresenter(
        IGroupConfigStore groupStore,
        IAppSettingsStore settingsStore,
        IIconExtractor iconExtractor,
        IIconCache iconCache,
        IProcessLauncher processLauncher,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(groupStore);
        ArgumentNullException.ThrowIfNull(settingsStore);
        ArgumentNullException.ThrowIfNull(iconExtractor);
        ArgumentNullException.ThrowIfNull(iconCache);
        ArgumentNullException.ThrowIfNull(processLauncher);
        ArgumentNullException.ThrowIfNull(loggerFactory);

        _groupStore = groupStore;
        _settingsStore = settingsStore;
        _iconExtractor = iconExtractor;
        _iconCache = iconCache;
        _processLauncher = processLauncher;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<PopupPresenter>();
    }

    /// <summary>Opens the popup of a group and closes any other one.</summary>
    /// <param name="groupId">Group to show.</param>
    /// <param name="anchor">Click position in device pixels; see <see cref="ICursorAnchor"/>.</param>
    /// <returns>The shown window, or <see langword="null"/> if a newer request replaced this one.</returns>
    public async Task<PopupWindow?> OpenAsync(string groupId, Point anchor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);

        var started = Stopwatch.GetTimestamp();
        var request = ++_latestRequest;

        var settings = await _settingsStore.LoadAsync().ConfigureAwait(true);
        var settingsMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        var viewModel = CreateViewModel(groupId);
        await viewModel.LoadAsync().ConfigureAwait(true);
        var groupMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        if (request != _latestRequest)
        {
            viewModel.Dispose();
            return null;
        }

        // Before the window is built, so its first frame uses the right brushes.
        if (Application.Current is { } application)
        {
            LauncherThemeApplier.Apply(application, settings.Theme);
        }

        _current?.Dismiss();

        var cursor = new LauncherCursorAnchor();
        cursor.Seed(anchor);
        var popup = new PopupWindow(viewModel, new TaskbarPositionHelper(cursor), settings);
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(_current, popup))
            {
                _current = null;
            }
        };
        popup.ContentRendered += (_, _) => LogOpened(popup, groupId, started, settingsMs, groupMs);
        _current = popup;

        popup.Show();

        // Show() alone does not reliably take the foreground from Explorer, and closing on
        // focus loss only works once the popup has been active.
        popup.Activate();

        // Cached icons are assigned synchronously, so they are part of the first frame.
        viewModel.StartIconLoad();
        return popup;
    }

    /// <summary>
    /// Shows and closes one popup off-screen without activating it, so the first real click
    /// does not pay for loading WPF. Does nothing if there is no group to show or a click
    /// has already been served.
    /// </summary>
    public async Task WarmUpAsync()
    {
        var groups = await _groupStore.LoadAllAsync().ConfigureAwait(true);
        var group = groups.FirstOrDefault(candidate => candidate.Apps.Count > 0);
        if (group is null)
        {
            return;
        }

        var settings = await _settingsStore.LoadAsync().ConfigureAwait(true);
        var viewModel = CreateViewModel(group.Id);
        await viewModel.LoadAsync().ConfigureAwait(true);

        if (_latestRequest != 0)
        {
            viewModel.Dispose();
            return;
        }

        if (Application.Current is { } application)
        {
            LauncherThemeApplier.Apply(application, settings.Theme);
        }

        var popup = new PopupWindow(viewModel, new OffScreenPositionHelper(), settings)
        {
            ShowActivated = false,
        };
        try
        {
            popup.Show();
            viewModel.StartIconLoad();

            // Runs after layout and rendering, so both have been exercised by then.
            await popup.Dispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
        }
        finally
        {
            popup.Dismiss();
        }
    }

    private PopupViewModel CreateViewModel(string groupId) => new(
        _groupStore,
        _iconExtractor,
        _iconCache,
        _processLauncher,
        new LauncherOptions(groupId),
        _loggerFactory.CreateLogger<PopupViewModel>());

    private void LogOpened(PopupWindow popup, string groupId, long started, double settingsMs, double groupMs)
    {
        var renderedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        var isForeground = NativeMethods.GetForegroundWindow() == new WindowInteropHelper(popup).Handle;
        _logger.LogInformation(
            "Popup for group {GroupId} rendered (ms from request): settings={Settings:F0} group={Group:F0} rendered={Rendered:F0} foreground={Foreground}",
            groupId,
            settingsMs,
            groupMs,
            renderedMs,
            isForeground);

        if (!isForeground)
        {
            _logger.LogWarning(
                "The popup for group {GroupId} opened without focus. It closes by itself after a few seconds instead of on an outside click.",
                groupId);
        }
    }
}
