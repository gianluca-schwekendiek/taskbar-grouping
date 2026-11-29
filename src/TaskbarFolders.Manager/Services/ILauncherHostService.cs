using System.Threading;
using System.Threading.Tasks;

namespace TaskbarFolders.Manager.Services;

/// <summary>
/// Applies the user's choice of whether the launcher keeps running in the background.
/// </summary>
public interface ILauncherHostService
{
    /// <summary>
    /// Starts the background launcher now and at every sign-in, or stops it and removes it
    /// from sign-in. Failures are logged and never thrown, because tiles work either way.
    /// Does nothing in a development tree.
    /// </summary>
    /// <param name="keepRunning">Whether the launcher should keep running.</param>
    /// <param name="cancellationToken">Cancels waiting for the launcher to respond.</param>
    Task ApplyAsync(bool keepRunning, CancellationToken cancellationToken = default);
}
