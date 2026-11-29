using System;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace TaskbarFolders.Manager.Services;

/// <summary>Default <see cref="IRunKey"/>, backed by the per-user Run key in the registry.</summary>
[SupportedOSPlatform("windows")]
public sealed class RegistryRunKey : IRunKey
{
    /// <inheritdoc/>
    public void Set(string name, string command)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);

        using var key = Registry.CurrentUser.CreateSubKey(RegistryAutoStartService.RunKey, writable: true);
        key.SetValue(name, command);
    }

    /// <inheritdoc/>
    public void Delete(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        using var key = Registry.CurrentUser.OpenSubKey(RegistryAutoStartService.RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}
