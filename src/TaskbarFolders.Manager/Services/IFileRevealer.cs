namespace TaskbarFolders.Manager.Services;

/// <summary>
/// Shows a file to the user in the system file manager.
/// </summary>
/// <remarks>
/// Kept behind an interface so unit tests never open real windows. Three pin tests used to
/// start Explorer for a temporary file they deleted straight away, and each full test run
/// left three Explorer windows open on the developer's desktop.
/// </remarks>
public interface IFileRevealer
{
    /// <summary>Opens the folder containing <paramref name="filePath"/> with the file selected.</summary>
    /// <param name="filePath">Full path of an existing file. Callers validate it first.</param>
    void Reveal(string filePath);
}
