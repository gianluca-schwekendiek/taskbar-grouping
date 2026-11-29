using System;
using System.Runtime.InteropServices;

namespace TaskbarFolders.Activator;

/// <summary>
/// Detects whether this process was raised through UAC. Also compiled into the WPF launcher,
/// so the activator and the host always agree.
/// </summary>
internal static class ProcessElevation
{
    private const uint TokenQuery = 0x0008;

    private const int TokenElevationType = 18;

    private const int TokenElevationTypeFull = 2;

    /// <summary>
    /// Gets a value indicating whether the process holds a full token while the user also
    /// has a limited one. With UAC off there is only one token, so nothing can be
    /// escalated and a resident host is safe.
    /// </summary>
    /// <remarks>A failed query counts as elevated, which only costs speed.</remarks>
    public static bool IsElevated
    {
        get
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenQuery, out var token))
            {
                return true;
            }

            try
            {
                return !GetTokenInformation(token, TokenElevationType, out var type, sizeof(int), out _)
                    || type == TokenElevationTypeFull;
            }
            finally
            {
                CloseHandle(token);
            }
        }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr token, int informationClass, out int information, int length, out int returnLength);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
}
