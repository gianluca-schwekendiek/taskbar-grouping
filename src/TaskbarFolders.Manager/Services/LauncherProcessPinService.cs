using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Core.Shortcuts;

namespace TaskbarFolders.Manager.Services;

/// <summary>
/// Default <see cref="IPinToTaskbarService"/>. Resolves the launcher executable via
/// <see cref="ILauncherPathResolver"/>, spawns it with <c>--pin-mode --group-id &lt;id&gt;</c>,
/// and maps the exit code to a <see cref="PinResult"/>.
/// </summary>
public sealed class LauncherProcessPinService : IPinToTaskbarService
{
    /// <summary>
    /// Hard cap on how long the launcher pin process may run. Generous because the user is
    /// staring at a system Yes/No dialog — alt-tabbing, reading, phone call: 30 s is too
    /// tight; 2 minutes is a comfortable upper bound that still catches stuck processes.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How long Explorer gets to create the new tile before it is told to load its picture
    /// again. Told sooner, it has nothing to refresh yet and the tile stays blank.
    /// </summary>
    public static readonly TimeSpan TileSettleDelay = TimeSpan.FromMilliseconds(500);

    private readonly ILauncherPathResolver _resolver;
    private readonly IProcessRunner _runner;
    private readonly IShellChangeNotifier _shellChangeNotifier;
    private readonly ILogger<LauncherProcessPinService>? _logger;

    /// <summary>Initializes a new instance.</summary>
    public LauncherProcessPinService(
        ILauncherPathResolver resolver,
        IProcessRunner runner,
        IShellChangeNotifier shellChangeNotifier,
        ILogger<LauncherProcessPinService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(shellChangeNotifier);

        _resolver = resolver;
        _runner = runner;
        _shellChangeNotifier = shellChangeNotifier;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<PinResult> PinAsync(string groupId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);

        // Start the WPF launcher directly, not through the activator. Windows only shows its
        // consent dialog for a foreground process, and each extra process in between
        // risks losing that right.
        var launcher = _resolver.TryResolveHost() ?? _resolver.TryResolve();
        if (launcher is null)
        {
            _logger?.LogError("Launcher binary could not be resolved; cannot invoke pin-mode.");
            return PinResult.Error;
        }

        var psi = new ProcessStartInfo
        {
            FileName = launcher,
            // UseShellExecute=false is required to observe the child exit code.
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(launcher) ?? string.Empty,
        };
        // ArgumentList avoids manual quoting issues with the group id.
        psi.ArgumentList.Add("--pin-mode");
        psi.ArgumentList.Add("--group-id");
        psi.ArgumentList.Add(groupId);

        try
        {
            var exitCode = await _runner.RunAndWaitAsync(psi, DefaultTimeout, cancellationToken).ConfigureAwait(false);
            _logger?.LogInformation("Pin-mode launcher exit code {ExitCode} for group {GroupId}.", exitCode, groupId);

            if (exitCode == 0)
            {
                await RefreshPinnedTileAsync(launcher, cancellationToken).ConfigureAwait(false);
            }

            return exitCode switch
            {
                0 => PinResult.Success,
                1 => PinResult.UserDenied,
                2 => PinResult.Unsupported,
                5 => PinResult.NotVerified,
                _ => PinResult.Error,
            };
        }
        catch (TimeoutException ex)
        {
            _logger?.LogError(ex, "Pin-mode launcher timed out for group {GroupId}.", groupId);
            return PinResult.Error;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Pin-mode launcher failed for group {GroupId}.", groupId);
            return PinResult.Error;
        }
    }

    /// <summary>
    /// A tile pinned through <c>RequestPinCurrentAppAsync</c> takes its first picture from
    /// the executable of the process that pinned it, which has no icon of its own, so the
    /// tile shows a blank page. Telling the Shell that the launcher executables changed makes
    /// it load the tile again, from the group's icon. Measured by hand on Windows 11.
    /// </summary>
    private async Task RefreshPinnedTileAsync(string pinningLauncher, CancellationToken cancellationToken)
    {
        await Task.Delay(TileSettleDelay, cancellationToken).ConfigureAwait(false);

        _shellChangeNotifier.NotifyImageChanged(pinningLauncher);

        // The shortcut's own target, which is the activator in the shipped layout.
        var activator = _resolver.TryResolve();
        if (activator is not null && !string.Equals(activator, pinningLauncher, StringComparison.OrdinalIgnoreCase))
        {
            _shellChangeNotifier.NotifyImageChanged(activator);
        }
    }
}
