using System;
using TaskbarFolders.Shared.Configuration;

namespace TaskbarFolders.Shared.Activation;

/// <summary>What the activator should do for one invocation.</summary>
public enum ActivationAction
{
    /// <summary>No usable group id was supplied.</summary>
    RejectMissingGroup,

    /// <summary>Do nothing, because Setup is replacing files or no host may be started.</summary>
    Ignore,

    /// <summary>Ask the running host to exit.</summary>
    StopHost,

    /// <summary>Run pin mode in the WPF launcher and return its exit code.</summary>
    RunPinMode,

    /// <summary>Start the host without showing a popup, unless it already runs.</summary>
    EnsureHost,

    /// <summary>Hand the click to the host, starting it if necessary.</summary>
    OpenInHost,

    /// <summary>Show the popup in a process that exits afterwards.</summary>
    OpenOnce,
}

/// <summary>
/// Pure decision logic of the activator, separate from its Win32 calls so it can be tested.
/// </summary>
/// <param name="Action">What to do.</param>
/// <param name="GroupId">Validated group id, or an empty string if the action needs none.</param>
public sealed record ActivationPlan(ActivationAction Action, string GroupId)
{
    /// <summary>Decides how to handle one activator invocation.</summary>
    /// <param name="args">Raw command-line arguments.</param>
    /// <param name="aumid">
    /// AppUserModelID Windows assigned to the process. Carries the group id when a tile is
    /// started without arguments.
    /// </param>
    /// <param name="isElevated">
    /// Whether the process runs with raised rights. Such a click must bypass the normal host,
    /// which would start apps without those rights, and must never create a host, which
    /// would start every later app with them.
    /// </param>
    /// <param name="isSetupRunning">Whether the installer is currently replacing files.</param>
    public static ActivationPlan Create(string[] args, string? aumid, bool isElevated, bool isSetupRunning)
    {
        ArgumentNullException.ThrowIfNull(args);

        // Setup itself uses this, so it must work while Setup is running.
        if (CommandLineParser.HasFlag(args, CommandLineParser.StopHostArg))
        {
            return new ActivationPlan(ActivationAction.StopHost, string.Empty);
        }

        if (isSetupRunning)
        {
            return new ActivationPlan(ActivationAction.Ignore, string.Empty);
        }

        var groupId = CommandLineParser.TryParseGroupId(args);
        if (groupId is null && GroupAumid.TryExtractGroupId(aumid, out var fromAumid))
        {
            groupId = fromAumid;
        }

        if (groupId is null && CommandLineParser.HasFlag(args, CommandLineParser.ResidentArg))
        {
            return new ActivationPlan(
                isElevated ? ActivationAction.Ignore : ActivationAction.EnsureHost,
                string.Empty);
        }

        if (groupId is null || !AppDataPathProvider.IsValidGroupId(groupId))
        {
            return new ActivationPlan(ActivationAction.RejectMissingGroup, string.Empty);
        }

        if (CommandLineParser.HasPinMode(args))
        {
            return new ActivationPlan(ActivationAction.RunPinMode, groupId);
        }

        return new ActivationPlan(
            isElevated ? ActivationAction.OpenOnce : ActivationAction.OpenInHost,
            groupId);
    }
}
