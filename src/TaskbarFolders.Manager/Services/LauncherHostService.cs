using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Shared.Activation;

namespace TaskbarFolders.Manager.Services;

/// <summary>
/// Default <see cref="ILauncherHostService"/>. Controls the background launcher through the
/// activator, which knows how to find, start and stop it.
/// </summary>
public sealed class LauncherHostService : ILauncherHostService
{
    /// <summary>Name of the sign-in entry. <c>installer/setup.iss</c> removes the same name.</summary>
    public const string RunEntryName = "TaskbarFoldersLauncher";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    private readonly ILauncherPathResolver _resolver;
    private readonly IRunKey _runKey;
    private readonly IProcessRunner _runner;
    private readonly ILogger<LauncherHostService>? _logger;

    /// <summary>Initializes a new instance.</summary>
    public LauncherHostService(
        ILauncherPathResolver resolver,
        IRunKey runKey,
        IProcessRunner runner,
        ILogger<LauncherHostService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(runKey);
        ArgumentNullException.ThrowIfNull(runner);

        _resolver = resolver;
        _runKey = runKey;
        _runner = runner;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task ApplyAsync(bool keepRunning, CancellationToken cancellationToken = default)
    {
        // Only the shipped layout has a separate host. In a development tree this would lock
        // build output and point the user's sign-in entry at a build folder.
        var activator = _resolver.TryResolve();
        if (activator is null || _resolver.TryResolveHost() is null)
        {
            return;
        }

        try
        {
            if (keepRunning)
            {
                _runKey.Set(RunEntryName, $"\"{activator}\" {CommandLineParser.ResidentArg}");
            }
            else
            {
                _runKey.Delete(RunEntryName);
            }

            var command = new ProcessStartInfo
            {
                FileName = activator,
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(activator) ?? string.Empty,
            };
            command.ArgumentList.Add(keepRunning ? CommandLineParser.ResidentArg : CommandLineParser.StopHostArg);

            var exitCode = await _runner.RunAndWaitAsync(command, _timeout, cancellationToken).ConfigureAwait(false);
            if (exitCode != 0)
            {
                _logger?.LogWarning(
                    "The launcher returned {ExitCode} when asked to set KeepRunning={KeepRunning}.",
                    exitCode,
                    keepRunning);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Could not set KeepRunning={KeepRunning} for the launcher.", keepRunning);
        }
    }
}
