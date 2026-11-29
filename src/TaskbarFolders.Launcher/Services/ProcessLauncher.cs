using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Default <see cref="IProcessLauncher"/>. Uses <see cref="Process.Start(ProcessStartInfo)"/>
/// with <c>UseShellExecute = true</c> so the OS resolves <c>.lnk</c> targets, applies
/// associations, and quotes paths correctly. The working directory is set to the
/// target's containing folder so apps that load resources by relative path work.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ProcessLauncher : IProcessLauncher
{
    private readonly ILogger<ProcessLauncher>? _logger;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="logger">Optional logger.</param>
    public ProcessLauncher(ILogger<ProcessLauncher>? logger = null)
    {
        _logger = logger;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A UAC prompt or an unreachable network path can block the shell for many seconds. On
    /// the UI thread that would stop a resident launcher from opening any other group. The
    /// shell needs an STA thread, so the thread pool is not an option. It is a foreground
    /// thread, so a launcher that is about to exit still finishes starting the app.
    /// </remarks>
    public Task<bool> LaunchAsync(string path, string? arguments)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(false);
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(Launch(path, arguments));
            }
            catch (Exception ex)
            {
                // Unhandled on this thread, it would end the process.
                _logger?.LogError(ex, "Unexpected failure while launching {Path}.", path);
                completion.SetResult(false);
            }
        })
        {
            Name = "App launch",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private bool Launch(string path, string? arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = path,
            Arguments = arguments ?? string.Empty,
            UseShellExecute = true,
            WorkingDirectory = SafeGetDirectoryName(path),
        };

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                _logger?.LogWarning("Process.Start returned null for {Path}.", path);
                return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            _logger?.LogWarning(ex, "Failed to launch {Path}.", path);
            return false;
        }
    }

    private static string SafeGetDirectoryName(string path)
    {
        try
        {
            return Path.GetDirectoryName(path) ?? string.Empty;
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }
}
