using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FluentAssertions;
using Xunit;

namespace TaskbarFolders.Launcher.Tests;

/// <summary>
/// Reads the manifest embedded in the launcher executable that ships, not the source file,
/// because only the embedded one decides the process's DPI awareness.
/// </summary>
/// <remarks>
/// The launcher must be per-monitor DPI aware from the first instruction. Setting it from
/// code is too late: WPF has already made the process system aware by the time
/// <c>OnStartup</c> runs, so <c>SetProcessDpiAwarenessContext</c> fails without an error.
/// A system-aware process keeps the DPI that was current when it started, and the resident
/// launcher runs for days, so after a scaling change it placed the popup far from the
/// taskbar (472 px at 100 % for a host started at 150 %).
/// </remarks>
public class LauncherManifestTests
{
    private const uint LoadLibraryAsDatafile = 0x00000002;
    private const uint LoadLibraryAsImageResource = 0x00000020;
    private static readonly IntPtr _rtManifest = new(24);
    private static readonly IntPtr _applicationManifestId = new(1);

    [Fact]
    public void EmbeddedManifest_DeclaresPerMonitorV2DpiAwareness()
    {
        var manifest = ReadEmbeddedManifest(Path.Combine(AppContext.BaseDirectory, "TaskbarFolders.Launcher.exe"));

        manifest.Should().Contain(">PerMonitorV2<", "the popup is placed in device pixels of the monitor it opens on");
        manifest.Should().Contain(">true/pm<", "dpiAware is the fallback for Windows builds that ignore dpiAwareness");
    }

    private static string ReadEmbeddedManifest(string exePath)
    {
        File.Exists(exePath).Should().BeTrue($"the launcher executable is copied next to the tests ({exePath})");

        var module = LoadLibraryEx(exePath, IntPtr.Zero, LoadLibraryAsDatafile | LoadLibraryAsImageResource);
        module.Should().NotBe(IntPtr.Zero, "the executable must load as a resource file");

        try
        {
            var resource = FindResource(module, _applicationManifestId, _rtManifest);
            resource.Should().NotBe(IntPtr.Zero, "the executable must carry an application manifest");

            var size = (int)SizeofResource(module, resource);
            var data = LockResource(LoadResource(module, resource));
            var bytes = new byte[size];
            Marshal.Copy(data, bytes, 0, size);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            FreeLibrary(module);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LoadResource(IntPtr module, IntPtr resource);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LockResource(IntPtr resourceData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SizeofResource(IntPtr module, IntPtr resource);
}
