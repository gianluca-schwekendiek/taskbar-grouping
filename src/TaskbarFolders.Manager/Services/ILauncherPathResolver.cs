namespace TaskbarFolders.Manager.Services;

/// <summary>
/// Locates the host <c>TaskbarFolders.Launcher.exe</c> binary that per-group shortcuts target.
/// Abstracted from the default filesystem resolver so unit tests can supply a fixture path.
/// </summary>
public interface ILauncherPathResolver
{
    /// <summary>
    /// Resolves an absolute path to the launcher executable, or <see langword="null"/> if it
    /// cannot be found. <see langword="null"/> is a non-fatal signal — the Manager surfaces an
    /// inline error rather than crashing the save flow.
    /// </summary>
    string? TryResolve();

    /// <summary>
    /// Finds the WPF launcher behind the activator. Only the shipped layout has one; in a
    /// development tree <see cref="TryResolve"/> already returns the WPF launcher.
    /// </summary>
    /// <returns>Full path of the WPF launcher, or <see langword="null"/> outside the shipped layout.</returns>
    string? TryResolveHost();
}
