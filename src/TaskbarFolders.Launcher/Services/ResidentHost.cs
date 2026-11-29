using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Interop;
using TaskbarFolders.Launcher.Interop;
using TaskbarFolders.Shared.Activation;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Receives requests from the activator while the launcher stays running.
/// </summary>
/// <remarks>
/// Uses a hidden top-level window. A message-only window would not receive the
/// <c>WM_SETTINGCHANGE</c> and end-of-session broadcasts. Nothing is processed inside a
/// window message, only queued: the sender is blocked until the handler returns, and COM
/// calls can fail while a sent message is being handled.
/// </remarks>
internal sealed class ResidentHost : IDisposable
{
    private const int WmClose = 0x0010;
    private const int WmEndSession = 0x0016;
    private const int WmSettingChange = 0x001A;
    private const int WmCopyData = 0x004A;

    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private readonly Mutex _mutex;
    private readonly HwndSource _window;
    private readonly Action<string> _openGroup;
    private readonly Action _environmentChanged;
    private readonly Action _stop;
    private bool _accepting = true;

    private ResidentHost(
        Mutex mutex,
        HostEndpoint endpoint,
        Action<string> openGroup,
        Action environmentChanged,
        Action stop)
    {
        _mutex = mutex;
        _openGroup = openGroup;
        _environmentChanged = environmentChanged;
        _stop = stop;

        // The default style contains WS_VISIBLE, so it has to be replaced, not extended.
        _window = new HwndSource(new HwndSourceParameters(endpoint.WindowTitle, 0, 0)
        {
            WindowStyle = WsPopup,
            ExtendedWindowStyle = WsExToolWindow | WsExNoActivate,
        });
        _window.AddHook(OnMessage);
    }

    /// <summary>Registers this process as the host of its installation.</summary>
    /// <param name="endpoint">Names the activator looks for.</param>
    /// <param name="openGroup">Called on the UI thread with the id of each requested group.</param>
    /// <param name="environmentChanged">Called on the UI thread when environment variables change.</param>
    /// <param name="stop">Called once on the UI thread when the host has to exit.</param>
    /// <returns>The host, or <see langword="null"/> if another process already is the host.</returns>
    public static ResidentHost? TryCreate(
        HostEndpoint endpoint,
        Action<string> openGroup,
        Action environmentChanged,
        Action stop)
    {
        ArgumentNullException.ThrowIfNull(endpoint);

        Mutex mutex;
        bool createdNew;
        try
        {
            // Its existence is what counts, so it is never owned and has no thread affinity.
            mutex = new Mutex(initiallyOwned: false, endpoint.MutexName, out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        if (!createdNew)
        {
            mutex.Dispose();
            return null;
        }

        try
        {
            return new ResidentHost(mutex, endpoint, openGroup, environmentChanged, stop);
        }
        catch
        {
            mutex.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // Window first: while the mutex exists without a window, the activator waits.
        _accepting = false;
        _window.Dispose();
        _mutex.Dispose();
    }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (message)
        {
            case WmCopyData:
                handled = true;
                return TryAccept(lParam) ? new IntPtr(1) : IntPtr.Zero;

            case WmSettingChange when Marshal.PtrToStringUni(lParam) == "Environment":
                _window.Dispatcher.BeginInvoke(_environmentChanged);
                break;

            case WmClose:
            case WmEndSession when wParam != IntPtr.Zero:
                handled = true;
                RequestStop();
                break;
        }

        return IntPtr.Zero;
    }

    private bool TryAccept(IntPtr lParam)
    {
        if (!_accepting || lParam == IntPtr.Zero)
        {
            return false;
        }

        var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
        if (data.lpData == IntPtr.Zero || data.cbData is <= 0 or > HostProtocol.MaxPayloadBytes)
        {
            return false;
        }

        // Copied now, because the memory is only valid while the message is handled.
        var payload = new byte[data.cbData];
        Marshal.Copy(data.lpData, payload, 0, payload.Length);
        if (!HostProtocol.TryDecode(data.dwData.ToInt64(), payload, out var groupId))
        {
            return false;
        }

        _window.Dispatcher.BeginInvoke(() =>
        {
            if (_accepting)
            {
                _openGroup(groupId);
            }
        });
        return true;
    }

    private void RequestStop()
    {
        if (!_accepting)
        {
            return;
        }

        _accepting = false;
        _window.Dispatcher.BeginInvoke(_stop);
    }
}
