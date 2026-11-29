using System;

namespace TaskbarFolders.Shared.Activation;

/// <summary>
/// Parses launcher command-line arguments into strongly typed options.
/// </summary>
public static class CommandLineParser
{
    /// <summary>
    /// Name of the argument that carries the target group identifier.
    /// </summary>
    public const string GroupIdArg = "--group-id";

    /// <summary>
    /// Flag that routes the launcher into pin-to-taskbar mode instead of opening the popup.
    /// </summary>
    public const string PinModeArg = "--pin-mode";

    /// <summary>
    /// Flag that lets the launcher keep running after its popup closes, so later clicks open
    /// almost instantly. Only the activator passes it; a plain development run never stays
    /// resident.
    /// </summary>
    public const string ResidentArg = "--resident";

    /// <summary>Activator flag that asks the resident launcher to exit and waits for it.</summary>
    public const string StopHostArg = "--stop-host";

    /// <summary>Returns <see langword="true"/> if <paramref name="flag"/> appears in <paramref name="args"/>.</summary>
    /// <param name="args">Raw command-line arguments.</param>
    /// <param name="flag">Flag to look for, compared without regard to case.</param>
    public static bool HasFlag(string[] args, string flag)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentException.ThrowIfNullOrWhiteSpace(flag);

        return Array.Exists(args, arg => string.Equals(arg, flag, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns <see langword="true"/> if <see cref="PinModeArg"/> appears in the argument vector.
    /// </summary>
    /// <param name="args">Raw arguments as received from <c>StartupEventArgs.Args</c>.</param>
    public static bool HasPinMode(string[] args)
    {
        return HasFlag(args, PinModeArg);
    }

    /// <summary>
    /// Attempts to extract the group identifier from the supplied argument vector.
    /// </summary>
    /// <param name="args">Raw arguments as received from <c>StartupEventArgs.Args</c>.</param>
    /// <returns>The group identifier or <see langword="null"/> if absent or empty.</returns>
    public static string? TryParseGroupId(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], GroupIdArg, StringComparison.OrdinalIgnoreCase))
            {
                var value = args[i + 1];
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
    }
}
