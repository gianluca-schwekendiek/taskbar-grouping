using System;
using System.Globalization;
using System.IO;

namespace TaskbarFolders.Shared.Activation;

/// <summary>
/// Names the resident launcher host uses to be found by the activator.
/// </summary>
/// <remarks>
/// Both names contain a hash of the host's path, so an installed copy and a portable copy
/// running side by side never answer each other's clicks.
/// </remarks>
/// <param name="WindowTitle">Title of the host's hidden top-level window.</param>
/// <param name="MutexName">Name of the per-session mutex that allows one host per copy.</param>
public sealed record HostEndpoint(string WindowTitle, string MutexName)
{
    /// <summary>File name of both the activator and the WPF launcher.</summary>
    public const string ExecutableName = "TaskbarFolders.Launcher.exe";

    /// <summary>Folder next to the activator that holds the WPF launcher.</summary>
    public const string HostFolderName = "Host";

    /// <summary>
    /// Mutex the installer and uninstaller hold while they replace or remove files. Nothing
    /// may start the host while it exists, or the host would lock those files. Must match
    /// <c>FileUpdateMutex</c> in <c>installer/setup.iss</c>. Inno Setup's own
    /// <c>SetupMutex</c> is not suitable: it exists as soon as the wizard opens, so a page
    /// left open would disable every tile.
    /// </summary>
    public const string FileUpdateMutexName = @"Global\TaskbarFoldersFileUpdate";

    private const string Prefix = "TaskbarFolders.LauncherHost.";

    /// <summary>Full path of the WPF launcher that belongs to an activator.</summary>
    /// <param name="activatorDirectory">Directory containing the activator.</param>
    public static string GetHostPath(string activatorDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activatorDirectory);

        return Path.GetFullPath(Path.Combine(activatorDirectory, HostFolderName, ExecutableName));
    }

    /// <summary>Builds the endpoint for the host at <paramref name="hostPath"/>.</summary>
    /// <param name="hostPath">Full path of the WPF launcher executable.</param>
    public static HostEndpoint For(string hostPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hostPath);

        // FNV-1a: must be identical in two separate processes, which string.GetHashCode is
        // not, and needs no cryptographic strength.
        var hash = 14695981039346656037UL;
        foreach (var ch in Path.GetFullPath(hostPath).ToUpperInvariant())
        {
            hash = unchecked((hash ^ ch) * 1099511628211UL);
        }

        var suffix = hash.ToString("X16", CultureInfo.InvariantCulture);
        return new HostEndpoint(Prefix + suffix, @"Local\" + Prefix + suffix);
    }
}
