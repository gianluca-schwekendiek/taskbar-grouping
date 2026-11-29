using System;
using System.Runtime.InteropServices;

namespace TaskbarFolders.Activator;

/// <summary>
/// Detects whether this process has more rights than the user's desktop. Also compiled into
/// the WPF launcher, so the activator and the host always agree.
/// </summary>
internal static class ProcessElevation
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    private const uint TokenQuery = 0x0008;

    private const int TokenElevation = 20;

    /// <summary>
    /// Gets a value indicating whether apps started from here would get rights that apps
    /// started from the desktop do not get.
    /// </summary>
    /// <remarks>
    /// Compares this process with Explorer instead of checking how its token was raised. The
    /// built-in Administrator account is elevated without UAC raising it, so checking only
    /// for UAC would miss it. With UAC off, Explorer itself is elevated, so a resident
    /// launcher adds no rights and is allowed.
    /// </remarks>
    public static bool IsElevated => HasMoreRights(IsProcessElevated(GetCurrentProcess()), IsShellElevated);

    /// <summary>Decides <see cref="IsElevated"/>. <see langword="null"/> means a query failed.</summary>
    /// <remarks>If in doubt, the process counts as elevated, which only costs speed.</remarks>
    internal static bool HasMoreRights(bool? process, Func<bool?> shell) =>
        process != false && (process is null || shell() != true);

    private static bool? IsShellElevated()
    {
        var window = GetShellWindow();
        if (window == 0)
        {
            return null;
        }

        _ = GetWindowThreadProcessId(window, out var processId);
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            return IsProcessElevated(process);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static bool? IsProcessElevated(nint process)
    {
        if (!OpenProcessToken(process, TokenQuery, out var token))
        {
            return null;
        }

        try
        {
            return GetTokenInformation(token, TokenElevation, out var elevated, sizeof(int), out _)
                ? elevated != 0
                : null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(nint process, uint access, out nint token);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        nint token, int informationClass, out int information, int length, out int returnLength);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}
