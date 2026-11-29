using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TaskbarFolders.Shared.Activation;

namespace TaskbarFolders.Activator;

/// <summary>Finds, starts, messages and stops the WPF launcher.</summary>
internal sealed class HostClient
{
    /// <summary>How long to wait for a host that has started but is not listening yet.</summary>
    private const int StartingHostTimeoutMs = 1500;

    /// <summary>
    /// How long the host may take to accept a request. It only queues the request, so a
    /// longer wait means it is stuck and a fresh process serves the click sooner.
    /// </summary>
    private const uint RequestTimeoutMs = 400;

    private const int PollIntervalMs = 10;

    private readonly string _hostPath;
    private readonly HostEndpoint _endpoint;
    private readonly Action<string> _log;

    public HostClient(string hostPath, Action<string> log)
    {
        _hostPath = hostPath;
        _endpoint = HostEndpoint.For(hostPath);
        _log = log;
    }

    /// <summary>Returns whether a named mutex exists, including one this process may not open.</summary>
    public static bool MutexExists(string name)
    {
        var handle = NativeMethods.OpenMutexW(NativeMethods.Synchronize, false, name);
        if (handle == 0)
        {
            return Marshal.GetLastPInvokeError() != NativeMethods.ErrorFileNotFound;
        }

        NativeMethods.CloseHandle(handle);
        return true;
    }

    /// <summary>Returns whether a host is running or starting.</summary>
    public bool IsRunning() => MutexExists(_endpoint.MutexName);

    /// <summary>Passes the click to a running host.</summary>
    /// <returns><see langword="true"/> if the host accepted it.</returns>
    public unsafe bool TryOpen(string groupId)
    {
        var window = WaitForWindow();
        if (window == 0)
        {
            return false;
        }

        // Windows lets the process it just started for the click take the foreground.
        // Passing that right on is the only way the host's popup can become active, and
        // without activation the popup cannot close when the user clicks elsewhere.
        _ = NativeMethods.GetWindowThreadProcessId(window, out var processId);
        GrantForeground(processId);

        var payload = HostProtocol.Encode(groupId);
        fixed (byte* pointer = payload)
        {
            var data = new NativeMethods.CopyDataStruct
            {
                Data = HostProtocol.OpenGroupMessage,
                Size = payload.Length,
                Pointer = pointer,
            };

            // A request that times out before the host starts handling it is cancelled, so
            // falling back afterwards cannot open the group twice.
            var sent = NativeMethods.SendMessageTimeoutW(
                window,
                NativeMethods.WmCopyData,
                0,
                &data,
                NativeMethods.SmtoAbortIfHung,
                RequestTimeoutMs,
                out var accepted);

            if (sent == 0 || accepted == 0)
            {
                _log($"The running launcher did not accept the request (sent={sent}, accepted={accepted}); starting a new process.");
                return false;
            }
        }

        return true;
    }

    /// <summary>Starts the WPF launcher.</summary>
    /// <param name="arguments">Command-line arguments; must not need quoting.</param>
    /// <param name="waitForExit">Whether to wait and return the exit code.</param>
    /// <returns>The exit code, or 0 when not waiting.</returns>
    public int Start(string arguments, bool waitForExit = false)
    {
        var startup = new NativeMethods.StartupInfo { Size = Marshal.SizeOf<NativeMethods.StartupInfo>() };
        var commandLine = $"\"{_hostPath}\" {arguments}\0".ToCharArray();

        // Not the install folder: a long-lived process would keep its working directory, and
        // pass it on to the apps it starts, which would block moving or removing that folder.
        var workingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (!NativeMethods.CreateProcessW(
            _hostPath,
            commandLine,
            0,
            0,
            inheritHandles: false,
            NativeMethods.CreateSuspended,
            0,
            string.IsNullOrEmpty(workingDirectory) ? null : workingDirectory,
            in startup,
            out var process))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            // Granted while suspended, so the process cannot show its window first.
            GrantForeground(process.ProcessId);
            _ = NativeMethods.ResumeThread(process.Thread);

            if (!waitForExit)
            {
                return 0;
            }

            _ = NativeMethods.WaitForSingleObject(process.Process, NativeMethods.Infinite);
            return NativeMethods.GetExitCodeProcess(process.Process, out var exitCode)
                ? unchecked((int)exitCode)
                : throw new Win32Exception(Marshal.GetLastPInvokeError());
        }
        finally
        {
            NativeMethods.CloseHandle(process.Thread);
            NativeMethods.CloseHandle(process.Process);
        }
    }

    /// <summary>Asks the host to exit and waits for it.</summary>
    /// <returns><see langword="true"/> if no host is left running.</returns>
    public bool Stop(TimeSpan timeout)
    {
        var window = WaitForWindow();
        if (window == 0)
        {
            return !IsRunning();
        }

        _ = NativeMethods.GetWindowThreadProcessId(window, out var processId);

        // Opened before the close request so a fast exit cannot be missed. The wait covers
        // the whole process, not just its window, because its files stay locked until then.
        var process = NativeMethods.OpenProcess(NativeMethods.Synchronize, false, processId);
        try
        {
            if (!NativeMethods.PostMessageW(window, NativeMethods.WmClose, 0, 0))
            {
                return false;
            }

            return process != 0
                && NativeMethods.WaitForSingleObject(process, (uint)timeout.TotalMilliseconds) == NativeMethods.WaitObject0;
        }
        finally
        {
            if (process != 0)
            {
                NativeMethods.CloseHandle(process);
            }
        }
    }

    /// <summary>
    /// Finds the host window. If a host has only just started, waits briefly for it instead
    /// of starting a second process for a double click.
    /// </summary>
    private nint WaitForWindow()
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var window = NativeMethods.FindWindowW(null, _endpoint.WindowTitle);
            if (window != 0 || !IsRunning() || waited.ElapsedMilliseconds > StartingHostTimeoutMs)
            {
                return window;
            }

            Thread.Sleep(PollIntervalMs);
        }
    }

    private void GrantForeground(uint processId)
    {
        if (!NativeMethods.AllowSetForegroundWindow(processId))
        {
            _log($"AllowSetForegroundWindow failed with error {Marshal.GetLastPInvokeError()}; the popup may open without focus.");
        }
    }
}
