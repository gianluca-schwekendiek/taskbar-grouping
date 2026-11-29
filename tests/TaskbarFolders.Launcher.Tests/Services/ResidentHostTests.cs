using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using FluentAssertions;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Shared.Activation;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Services;

/// <summary>
/// Sends the same window messages the activator and Windows send. A mock could not show
/// whether the host window can be found or which messages reach it. The window is never
/// visible, and each test uses its own endpoint, so a real host is never contacted.
/// </summary>
public sealed class ResidentHostTests
{
    private const uint WmClose = 0x0010;
    private const uint WmSettingChange = 0x001A;
    private const uint WmCopyData = 0x004A;

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public void ValidRequest_IsAcceptedAndOpensTheGroup()
    {
        using var host = new RunningHost();

        host.Send(HostProtocol.OpenGroupMessage, HostProtocol.Encode("abc-123")).Should().Be(1);

        host.WaitForIdle();
        host.Opened.Should().Equal("abc-123");
    }

    [Fact]
    public void UnknownOrInvalidRequests_AreRejected()
    {
        using var host = new RunningHost();

        host.Send(HostProtocol.OpenGroupMessage + 1, HostProtocol.Encode("abc-123")).Should().Be(0);
        host.Send(HostProtocol.OpenGroupMessage, "a b"u8.ToArray()).Should().Be(0);

        host.WaitForIdle();
        host.Opened.Should().BeEmpty();
    }

    [Fact]
    public void SecondHostForTheSameInstallation_IsRefused()
    {
        using var host = new RunningHost();

        ResidentHost.TryCreate(host.Endpoint, _ => { }, () => { }, () => { }).Should().BeNull();
    }

    [Fact]
    public void CloseMessage_RequestsStopOnceAndRejectsLaterClicks()
    {
        using var host = new RunningHost();

        host.SendMessage(WmClose);
        host.SendMessage(WmClose);

        // A rejected click makes the activator start a new process instead of being lost.
        host.Send(HostProtocol.OpenGroupMessage, HostProtocol.Encode("abc-123")).Should().Be(0);
        host.WaitForIdle();
        host.StopRequests.Should().Be(1);
        host.Opened.Should().BeEmpty();
    }

    [Fact]
    public void EnvironmentChange_IsReported_OtherSettingChangesAreNot()
    {
        using var host = new RunningHost();

        host.SendMessage(WmSettingChange, "Policy");
        host.SendMessage(WmSettingChange, "Environment");

        host.WaitForIdle();
        host.EnvironmentChanges.Should().Be(1);
    }

    [Fact]
    public void Dispose_ReleasesTheEndpointForANewHost()
    {
        var host = new RunningHost();
        var endpoint = host.Endpoint;
        host.Dispose();

        FindWindowW(null, endpoint.WindowTitle).Should().Be(IntPtr.Zero);
        using var mutex = new Mutex(false, endpoint.MutexName, out var createdNew);
        createdNew.Should().BeTrue();
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string windowName);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr SendMessageTimeoutW(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public IntPtr Data;
        public int Size;
        public IntPtr Pointer;
    }

    /// <summary>Runs a host on its own STA thread with a message loop, as the launcher does.</summary>
    private sealed class RunningHost : IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private readonly IntPtr _window;
        private ResidentHost? _host;

        public RunningHost()
        {
            Endpoint = HostEndpoint.For($@"C:\Test\{Guid.NewGuid():N}\host.exe");

            using var ready = new ManualResetEventSlim();
            Dispatcher? dispatcher = null;
            _thread = new Thread(() =>
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                _host = ResidentHost.TryCreate(
                    Endpoint, Opened.Add, () => EnvironmentChanges++, () => StopRequests++);
                ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true,
            };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.Wait(_timeout).Should().BeTrue();

            _dispatcher = dispatcher!;
            _host.Should().NotBeNull();
            _window = FindWindowW(null, Endpoint.WindowTitle);
            _window.Should().NotBe(IntPtr.Zero, "the activator finds the host by this title");
        }

        public HostEndpoint Endpoint { get; }

        public List<string> Opened { get; } = [];

        public int EnvironmentChanges { get; private set; }

        public int StopRequests { get; private set; }

        public long Send(int message, byte[] payload)
        {
            var pinned = GCHandle.Alloc(payload, GCHandleType.Pinned);
            var data = new CopyData
            {
                Data = message,
                Size = payload.Length,
                Pointer = pinned.AddrOfPinnedObject(),
            };
            var pinnedData = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                return Send(WmCopyData, pinnedData.AddrOfPinnedObject());
            }
            finally
            {
                pinnedData.Free();
                pinned.Free();
            }
        }

        public void SendMessage(uint message, string? text = null)
        {
            var pointer = text is null ? IntPtr.Zero : Marshal.StringToHGlobalUni(text);
            try
            {
                Send(message, pointer);
            }
            finally
            {
                Marshal.FreeHGlobal(pointer);
            }
        }

        /// <summary>Waits until the host has run everything its messages queued.</summary>
        public void WaitForIdle() =>
            _dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle, CancellationToken.None, _timeout);

        public void Dispose()
        {
            _dispatcher.Invoke(() => _host?.Dispose());
            _dispatcher.InvokeShutdown();
            _thread.Join(_timeout).Should().BeTrue();
        }

        private long Send(uint message, IntPtr lParam)
        {
            var sent = SendMessageTimeoutW(
                _window, message, IntPtr.Zero, lParam, 0, (uint)_timeout.TotalMilliseconds, out var result);
            sent.Should().NotBe(IntPtr.Zero, "the host has to answer");
            return result.ToInt64();
        }
    }
}
