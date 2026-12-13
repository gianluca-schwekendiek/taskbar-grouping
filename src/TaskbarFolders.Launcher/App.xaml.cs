using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Activator;
using TaskbarFolders.Core.Icons;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Shared.Activation;
using TaskbarFolders.Shared.Configuration;
using TaskbarFolders.Shared.Logging;
using TaskbarFolders.Shared.Models;

namespace TaskbarFolders.Launcher;

/// <summary>
/// Application entry point for the TaskbarFolders Launcher.
/// </summary>
/// <remarks>
/// Three modes:
/// <list type="bullet">
///   <item><b>Popup mode</b> (default) — show one group's popup and exit when it closes.</item>
///   <item><b>Resident mode</b> (<c>--resident</c>, passed only by the activator) — like popup
///   mode, but keep running so later clicks open almost instantly.</item>
///   <item><b>Pin mode</b> (<c>--pin-mode</c>) — Manager asked us to pin the group to the
///   taskbar via <see cref="Windows.UI.Shell.TaskbarManager"/>. Shows the system permission
///   dialog and exits with a status code the Manager interprets.</item>
/// </list>
/// Exit codes (popup/startup paths): <c>1</c> = no group id resolvable, <c>3</c> = startup
/// threw, <c>4</c> = unhandled dispatcher exception after startup. Pin mode reports its own
/// runner outcome codes via <see cref="TaskbarPinRunner"/> (the Manager maps those; only a
/// pin-mode process that dies before the runner reuses 1/3/4 with the meanings above).
/// Every failure path writes to the launcher file log via
/// <see cref="StartupFailureLogger"/> — Trace-only diagnostics are invisible in published
/// builds and are forbidden here.
/// </remarks>
public partial class App : Application
{
    /// <summary>
    /// Long enough for a series of clicks to finish before unused memory is released.
    /// </summary>
    private static readonly TimeSpan _memoryTrimDelay = TimeSpan.FromSeconds(5);

    private ServiceProvider? _services;
    private ResidentHost? _host;
    private DispatcherTimer? _memoryTrimTimer;

    /// <summary>
    /// Gets the application service provider once <see cref="OnStartup"/> has completed.
    /// </summary>
    public IServiceProvider? Services => _services;

    /// <inheritdoc/>
    protected override async void OnStartup(StartupEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        // The popup is one small, static, layered window. Creating a Direct3D device for it
        // costs about 100 ms per start and buys nothing. Must be set before any window exists.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // Last-chance handlers so no failure can end the process without a log line.
        // AppDomain.UnhandledException covers non-dispatcher threads (process dies after
        // the handler); DispatcherUnhandledException covers UI-thread throws outside the
        // OnStartup try below (e.g. deferred dispatcher callbacks).
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            StartupFailureLogger.Log(
                "Unhandled exception; process is terminating.",
                args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            StartupFailureLogger.Log(
                "Unhandled dispatcher exception; shutting down with exit code 4.",
                args.Exception);
            args.Handled = true;
            Shutdown(4);
        };

        var (groupId, fromAumid) = ResolveGroupId(e.Args);
        if (groupId is null && !CommandLineParser.HasFlag(e.Args, CommandLineParser.ResidentArg))
        {
            StartupFailureLogger.Log(
                $"Launcher started without {CommandLineParser.GroupIdArg} argument and no AUMID fallback available; shutting down with exit code 1.");
            Shutdown(1);
            return;
        }

        // Any unhandled exception inside the async branches would otherwise crash the
        // process via async-void with an unobservable exit code; the Manager would map
        // the resulting random exit code to PinResult.Error. Wrap so we always shutdown
        // with a documented exit code.
        try
        {
            if (groupId is not null && CommandLineParser.HasPinMode(e.Args))
            {
                await RunPinModeAsync(groupId, fromAumid).ConfigureAwait(true);
                return;
            }

            await RunPopupModeAsync(e, groupId, fromAumid).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            StartupFailureLogger.Log("Launcher OnStartup threw; shutting down with exit code 3.", ex);
            Shutdown(3);
        }
    }

    /// <summary>
    /// Resolves the target group id from either the explicit <c>--group-id</c> argument
    /// (Manager-spawned + .lnk-pinned paths) or the AUMID Windows already assigned to the
    /// process (TaskbarManager-pinned tile paths where the original command line is not
    /// preserved). Returns a tuple of the id and whether it was recovered from the AUMID;
    /// callers use the latter to decide whether to re-stamp the AUMID (re-stamping an
    /// inherited AUMID can cause identity drift if Windows normalised the string).
    /// </summary>
    private static (string? GroupId, bool FromAumid) ResolveGroupId(string[] args)
    {
        var fromArgs = CommandLineParser.TryParseGroupId(args);
        if (fromArgs is not null)
        {
            return (fromArgs, false);
        }

        var assignedAumid = Interop.NativeMethods.TryGetCurrentProcessAumid();
        if (assignedAumid is not null && GroupAumid.TryExtractGroupId(assignedAumid, out var fromAumid))
        {
            return (fromAumid, true);
        }

        return (null, false);
    }

    /// <summary>
    /// Pin-mode entry point. Stamps AUMID, builds a minimal DI scope, shows the off-screen
    /// host window so the WinRT pin dialog has a foreground parent, awaits the pin runner,
    /// shuts down with the runner's exit code so the Manager can react to the outcome.
    /// </summary>
    private async Task RunPinModeAsync(string groupId, bool aumidAlreadyInherited)
    {
        // AUMID must match GroupAumid.For(groupId) before the WinRT call so
        // RequestPinCurrentAppAsync pins the right identity. Skip the stamp when Windows
        // already gave us the AUMID via process activation — re-stamping the inherited
        // string could drift the identity if Windows normalised the case or trimmed
        // whitespace differently from our For() formatter.
        var aumid = GroupAumid.For(groupId);
        if (!aumidAlreadyInherited)
        {
            var stampHr = Interop.NativeMethods.SetCurrentProcessExplicitAppUserModelID(aumid);
            if (stampHr != 0)
            {
                StartupFailureLogger.Log(
                    $"SetCurrentProcessExplicitAppUserModelID('{aumid}') failed with HRESULT 0x{stampHr:X8}; " +
                    "the pin would target the wrong identity.");
            }
        }

        var paths = new AppDataPathProvider();
        _services = BuildServices(paths);

        var logger = _services.GetRequiredService<ILogger<App>>();
        logger.LogInformation("Launcher pin-mode starting for group {GroupId}.", groupId);

        var host = _services.GetRequiredService<Views.PinHostWindow>();
        MainWindow = host;
        host.Show();
        host.Activate();

        var runner = _services.GetRequiredService<TaskbarPinRunner>();
        var exitCode = await runner.RunAsync(host, aumid).ConfigureAwait(true);

        logger.LogInformation("Pin runner exit code {ExitCode} for group {GroupId}.", exitCode, groupId);

        host.Close();
        Shutdown(exitCode);
    }

    /// <summary>
    /// Shows the requested popup. With <c>--resident</c> the process also becomes the host
    /// that serves later clicks, provided it may (see <see cref="TryBecomeHost"/>).
    /// </summary>
    private async Task RunPopupModeAsync(StartupEventArgs e, string? groupId, bool aumidAlreadyInherited)
    {
        // Captured before any slow work, while the cursor is still on the clicked tile.
        // Device pixels, because app.manifest makes the process per-monitor DPI aware.
        var anchor = GetClickPosition();

        var paths = new AppDataPathProvider();
        var settings = await new JsonAppSettingsStore(paths).LoadAsync().ConfigureAwait(true);
        _services = BuildServices(paths);
        var logger = _services.GetRequiredService<ILogger<App>>();
        WarnIfNotPerMonitorDpiAware(logger);

        if (CommandLineParser.HasFlag(e.Args, CommandLineParser.ResidentArg))
        {
            TryBecomeHost(settings, logger);
        }

        if (_host is null)
        {
            if (groupId is null)
            {
                logger.LogInformation("Nothing to show and not running as host; exiting.");
                Shutdown(0);
                return;
            }

            // Must happen before any window exists so Windows matches the popup to its tile.
            // Skipped when Windows already assigned the AUMID; see RunPinModeAsync. A host
            // serves every group, so it must not take on the identity of one of them.
            if (!aumidAlreadyInherited)
            {
                _ = Interop.NativeMethods.SetCurrentProcessExplicitAppUserModelID(GroupAumid.For(groupId));
            }
        }

        if (groupId is null)
        {
            await WarmUpAsync(logger).ConfigureAwait(true);
            return;
        }

        var opened = _host is null
            ? await OpenGroupAsync(groupId, anchor, logger).ConfigureAwait(true)
            : await OpenGroupInHostAsync(groupId, anchor, logger).ConfigureAwait(true);

        // Only for a process started by a click. Covers runtime start-up, which nothing else
        // here can see, but not time before Windows creates the process, such as a virus
        // scan of the executable.
        if (opened)
        {
            using var process = Process.GetCurrentProcess();
            logger.LogInformation(
                "Cold start: popup opened {ProcessAge:F0} ms after Windows created the process.",
                (DateTime.Now - process.StartTime).TotalMilliseconds);
        }

        base.OnStartup(e);
    }

    private static ServiceProvider BuildServices(AppDataPathProvider paths)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddTaskbarFoldersFileLogging(paths.LogsDirectory, "launcher"));
        services.AddTaskbarFoldersLauncher(paths);
#if DEBUG
        return services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
#else
        return services.BuildServiceProvider();
#endif
    }

    /// <summary>
    /// Registers this process as the resident host. Leaves <see cref="_host"/> unset if the
    /// user turned that off, another host is running, or this process is elevated. An
    /// elevated host would start every app of every group with administrator rights.
    /// </summary>
    private void TryBecomeHost(AppSettings settings, ILogger<App> logger)
    {
        if (!settings.KeepLauncherRunning || ProcessElevation.IsElevated)
        {
            return;
        }

        _host = ResidentHost.TryCreate(
            HostEndpoint.For(Environment.ProcessPath!),
            openGroup: id => _ = OpenGroupInHostAsync(id, GetClickPosition(), logger),
            environmentChanged: () => RefreshEnvironment(logger),
            stop: () =>
            {
                logger.LogInformation("Resident launcher stopping.");
                _host?.Dispose();
                Shutdown(0);
            });

        if (_host is null)
        {
            return;
        }

        // Otherwise WPF would exit as soon as the first popup closes.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // .NET keeps the memory of closed popups to reuse it, and on a CPU with a large cache
        // that can double this idle process. Nothing needs it between clicks. Runs off the UI
        // thread, so the only possible delay to a click is the collection's short pause.
        _memoryTrimTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _memoryTrimDelay };
        _memoryTrimTimer.Tick += (_, _) =>
        {
            _memoryTrimTimer.Stop();
            _ = Task.Run(static () => GC.Collect(
                GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true));
        };

        RefreshEnvironment(logger);
        logger.LogInformation("Resident launcher started (process {ProcessId}).", Environment.ProcessId);
    }

    /// <returns><see langword="false"/> if a newer click replaced this one.</returns>
    private async Task<bool> OpenGroupAsync(string groupId, Point anchor, ILogger<App> logger)
    {
        logger.LogInformation("Opening group {GroupId}.", groupId);

        var popup = await _services!.GetRequiredService<PopupPresenter>()
            .OpenAsync(groupId, anchor).ConfigureAwait(true);
        if (popup is not null && _memoryTrimTimer is not null)
        {
            _memoryTrimTimer.Stop();
            popup.Closed += (_, _) =>
            {
                _memoryTrimTimer.Stop();
                _memoryTrimTimer.Start();
            };
        }

        // After the popup is visible, so the clean-up never delays it. Repeated per click
        // because a resident launcher can run for weeks; both sweeps are cheap.
        _services!.GetRequiredService<IIconCache>().StartBackgroundPrune();
        _services!.GetServices<ILoggerProvider>()
            .OfType<FileLoggerProvider>()
            .FirstOrDefault()?.StartBackgroundPrune();
        return popup is not null;
    }

    /// <summary>
    /// Opens a group without letting a failure, such as one damaged config file, end the
    /// host. Nothing awaits host requests, so an unhandled exception would go unnoticed.
    /// </summary>
    /// <returns><see langword="true"/> if the popup opened.</returns>
    private async Task<bool> OpenGroupInHostAsync(string groupId, Point anchor, ILogger<App> logger)
    {
        try
        {
            return await OpenGroupAsync(groupId, anchor, logger).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Group {GroupId} could not be opened; the resident launcher keeps running.", groupId);
            return false;
        }
    }

    private async Task WarmUpAsync(ILogger<App> logger)
    {
        try
        {
            await _services!.GetRequiredService<PopupPresenter>().WarmUpAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Warm-up failed; the first click will be slower.");
        }
    }

    private void RefreshEnvironment(ILogger<App> logger)
    {
        try
        {
            _services!.GetRequiredService<EnvironmentRefresher>().Refresh();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Environment variables could not be refreshed; started apps may see older values.");
        }
    }

    /// <summary>
    /// Logs a warning when the process is not per-monitor DPI aware. Placement then mixes
    /// physical and scaled pixels and the popup lands away from the taskbar, which nothing
    /// else would record.
    /// </summary>
    private static void WarnIfNotPerMonitorDpiAware(ILogger logger)
    {
        var awareness = Interop.NativeMethods.GetAwarenessFromDpiAwarenessContext(
            Interop.NativeMethods.GetThreadDpiAwarenessContext());
        if (awareness != Interop.NativeMethods.DPI_AWARENESS_PER_MONITOR_AWARE)
        {
            logger.LogWarning(
                "Launcher is not per-monitor DPI aware (awareness {Awareness}); the popup may open away from the taskbar. Check the manifest embedded in the executable.",
                awareness);
        }
    }

    /// <summary>
    /// Reads the cursor position in device pixels. Falls back to the screen centre, because
    /// a failed <c>GetCursorPos</c> reports (0, 0) and would put the popup in a corner.
    /// </summary>
    private static Point GetClickPosition()
    {
        if (Interop.NativeMethods.GetCursorPos(out var position))
        {
            return new Point(position.X, position.Y);
        }

        var systemScale = Interop.NativeMethods.GetDpiForSystem() / 96.0;
        return new Point(
            SystemParameters.PrimaryScreenWidth / 2 * systemScale,
            SystemParameters.PrimaryScreenHeight / 2 * systemScale);
    }

    /// <inheritdoc/>
    protected override void OnExit(ExitEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        _host?.Dispose();
        _host = null;
        _services?.Dispose();
        _services = null;

        base.OnExit(e);
    }
}
