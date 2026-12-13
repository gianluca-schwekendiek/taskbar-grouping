using System;
using System.Runtime.InteropServices;

namespace TaskbarFolders.Launcher.Interop;

/// <summary>
/// P/Invoke entry points used by the popup positioning helper. Internal to satisfy CA1401
/// (do not expose P/Invoke methods on public types).
/// </summary>
internal static class NativeMethods
{
    // shell32
    [DllImport("shell32.dll", ExactSpelling = true)]
    public static extern IntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    public const uint ABM_GETTASKBARPOS = 0x5;

    public const uint ABE_LEFT = 0;
    public const uint ABE_TOP = 1;
    public const uint ABE_RIGHT = 2;
    public const uint ABE_BOTTOM = 3;

    // Sets the AppUserModelID for the current process. Must be called before any window is
    // shown so taskbar pinning identity locks to the expected tile.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SetCurrentProcessExplicitAppUserModelID(
        [MarshalAs(UnmanagedType.LPWStr)] string appId);

    // Reads back the AUMID Windows assigned to the current process. Returns 0 (S_OK) if set
    // and writes a CoTaskMem-allocated PWSTR to ppAppID (caller frees). Non-zero HRESULT
    // means no explicit AUMID is set; ppAppID is null. Used by the v0.4 AUMID-recovery
    // fallback when --group-id is absent (e.g. Windows launches the pinned-via-API tile
    // without preserving the original command line).
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetCurrentProcessExplicitAppUserModelID(out IntPtr ppAppID);

    /// <summary>
    /// Convenience wrapper around <see cref="GetCurrentProcessExplicitAppUserModelID"/> that
    /// marshals the returned PWSTR to a managed string and frees the CoTaskMem allocation.
    /// </summary>
    public static string? TryGetCurrentProcessAumid()
    {
        var hr = GetCurrentProcessExplicitAppUserModelID(out var ptr);
        if (hr != 0 || ptr == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            Marshal.FreeCoTaskMem(ptr);
        }
    }

    // user32
    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern IntPtr GetForegroundWindow();

    // userenv — the environment a new process of this user would get right now
    [DllImport("userenv.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CreateEnvironmentBlock(
        out IntPtr lpEnvironment,
        IntPtr hToken,
        [MarshalAs(UnmanagedType.Bool)] bool bInherit);

    [DllImport("userenv.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    public const uint MONITOR_DEFAULTTONEAREST = 0x2;

    // Effective DPI of a monitor (per-monitor scaling). Win 8.1+.
    [DllImport("shcore.dll", ExactSpelling = true)]
    public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    public const int MDT_EFFECTIVE_DPI = 0;

    // System DPI — used only for the GetCursorPos-failure fallback anchor where no
    // monitor handle is available yet. Win10 1607+.
    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern uint GetDpiForSystem();

    // DPI awareness is declared in app.manifest, never set from code: WPF fixes it before
    // App.OnStartup, and SetProcessDpiAwarenessContext after that fails silently. These two
    // only read it back so a process that is not per-monitor aware leaves a log line.
    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport("user32.dll", ExactSpelling = true)]
    public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr value);

    // DPI_AWARENESS_PER_MONITOR_AWARE — returned for both per-monitor V1 and V2 contexts.
    public const int DPI_AWARENESS_PER_MONITOR_AWARE = 2;

    // DwmSetWindowAttribute backdrop control moved to TaskbarFolders.Core.Interop.WindowBackdrop
    // — both Manager and Launcher consume that single helper.
}
