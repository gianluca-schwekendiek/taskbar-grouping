using System;
using System.IO;
using System.Runtime.InteropServices;
using TaskbarFolders.Shared.Activation;
using TaskbarFolders.Shared.Logging;

namespace TaskbarFolders.Activator;

/// <summary>
/// Entry point of the small executable every pinned tile starts. It passes the click to the
/// resident WPF launcher and exits, or starts that launcher if it is not running.
/// </summary>
/// <remarks>
/// Exit codes: <c>0</c> = handled, <c>1</c> = no usable group id, <c>3</c> = unexpected
/// failure, <c>6</c> = the host could not be stopped. Pin mode returns the WPF launcher's
/// own exit code. Every failure is written to the launcher log.
/// </remarks>
internal static class Program
{
    private const string LogSource = "TaskbarFolders.Activator";

    private static readonly TimeSpan _stopTimeout = TimeSpan.FromSeconds(5);

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            LauncherFailureLog.Write(LogSource, "Activator failed; exiting with code 3.", ex);
            return 3;
        }
    }

    private static int Run(string[] args)
    {
        var plan = ActivationPlan.Create(
            args,
            TryGetProcessAumid(),
            ProcessElevation.IsElevated,
            HostClient.MutexExists(HostEndpoint.FileUpdateMutexName));

        var hostPath = HostEndpoint.GetHostPath(AppContext.BaseDirectory);
        var host = new HostClient(hostPath, message => LauncherFailureLog.Write(LogSource, message));

        switch (plan.Action)
        {
            case ActivationAction.Ignore:
                LauncherFailureLog.Write(
                    LogSource,
                    "Request ignored: Setup is replacing files, or a background launcher was requested with administrator rights.");
                return 0;

            case ActivationAction.RejectMissingGroup:
                LauncherFailureLog.Write(LogSource, "No usable group id in the arguments or the AUMID; exiting with code 1.");
                return 1;

            case ActivationAction.StopHost:
                if (host.Stop(_stopTimeout))
                {
                    return 0;
                }

                LauncherFailureLog.Write(LogSource, "The running launcher did not exit in time; exiting with code 6.");
                return 6;
        }

        if (!File.Exists(hostPath))
        {
            LauncherFailureLog.Write(LogSource, $"The launcher is missing at '{hostPath}'; exiting with code 3. Reinstall TaskbarFolders.");
            return 3;
        }

        var openGroup = $"{CommandLineParser.GroupIdArg} {plan.GroupId}";
        switch (plan.Action)
        {
            case ActivationAction.RunPinMode:
                return host.Start($"{CommandLineParser.PinModeArg} {openGroup}", waitForExit: true);

            case ActivationAction.EnsureHost:
                return host.IsRunning() ? 0 : host.Start(CommandLineParser.ResidentArg);

            case ActivationAction.OpenOnce:
                return host.Start(openGroup);

            case ActivationAction.OpenInHost:
                return host.TryOpen(plan.GroupId)
                    ? 0
                    : host.Start($"{CommandLineParser.ResidentArg} {openGroup}");

            default:
                throw new InvalidOperationException($"Unhandled action {plan.Action}.");
        }
    }

    private static string? TryGetProcessAumid()
    {
        if (NativeMethods.GetCurrentProcessExplicitAppUserModelID(out var pointer) != 0 || pointer == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(pointer);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pointer);
        }
    }
}
