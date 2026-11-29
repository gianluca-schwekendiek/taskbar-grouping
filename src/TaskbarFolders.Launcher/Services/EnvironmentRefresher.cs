using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using TaskbarFolders.Launcher.Interop;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Keeps the environment of the resident launcher up to date, so the apps it starts do too.
/// </summary>
/// <remarks>
/// Explorer rebuilds its environment whenever the user changes a variable, and a launcher
/// started per click used to inherit that. A resident launcher would otherwise pass on the
/// <c>PATH</c> from sign-in until the next one.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class EnvironmentRefresher
{
    /// <summary>Compatibility mode that installers pass on; never meant for the user's apps.</summary>
    private const string CompatibilityLayerVariable = "__COMPAT_LAYER";

    private IReadOnlyDictionary<string, string>? _previous;

    /// <summary>Applies the user's current environment to this process.</summary>
    /// <exception cref="Win32Exception">Windows could not build the environment.</exception>
    public void Refresh()
    {
        var fresh = ReadUserEnvironment();

        foreach (var (name, value) in GetChanges(_previous, fresh))
        {
            Environment.SetEnvironmentVariable(name, value);
        }

        if (_previous is null)
        {
            Environment.SetEnvironmentVariable(CompatibilityLayerVariable, null);
        }

        _previous = fresh;
    }

    /// <summary>
    /// Lists the variables to set, or to remove when the value is <see langword="null"/>.
    /// Only removes variables an earlier refresh supplied, never session variables that
    /// Windows or Explorer added to this process.
    /// </summary>
    internal static IEnumerable<KeyValuePair<string, string?>> GetChanges(
        IReadOnlyDictionary<string, string>? previous,
        IReadOnlyDictionary<string, string> fresh)
    {
        foreach (var (name, value) in fresh)
        {
            yield return new KeyValuePair<string, string?>(name, value);
        }

        if (previous is null)
        {
            yield break;
        }

        foreach (var name in previous.Keys)
        {
            if (!fresh.ContainsKey(name))
            {
                yield return new KeyValuePair<string, string?>(name, null);
            }
        }
    }

    /// <summary>Parses a Windows environment block: <c>name=value</c> strings, each ending in a null.</summary>
    internal static Dictionary<string, string> ParseEntries(IEnumerable<string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            // Entries such as "=C:=C:\dir" record a drive's current directory. They start
            // with '=' and are not variables.
            var separator = entry.IndexOf('=', StringComparison.Ordinal);
            if (separator > 0)
            {
                result[entry[..separator]] = entry[(separator + 1)..];
            }
        }

        return result;
    }

    private static Dictionary<string, string> ReadUserEnvironment()
    {
        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query | TokenAccessLevels.Duplicate);
        if (!NativeMethods.CreateEnvironmentBlock(out var block, identity.Token, false))
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var entries = new List<string>();
            var position = block;
            while (Marshal.PtrToStringUni(position) is { Length: > 0 } entry)
            {
                entries.Add(entry);
                position += (entry.Length + 1) * sizeof(char);
            }

            return ParseEntries(entries);
        }
        finally
        {
            NativeMethods.DestroyEnvironmentBlock(block);
        }
    }
}
