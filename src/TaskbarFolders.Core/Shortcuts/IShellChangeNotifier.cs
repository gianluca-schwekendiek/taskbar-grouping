namespace TaskbarFolders.Core.Shortcuts;

/// <summary>
/// Notifies the Windows Shell that a file system entry has changed so dependent indexes
/// (notably the AppsFolder index consulted by <c>TaskbarManager.RequestPinCurrentAppAsync</c>)
/// pick the entry up immediately instead of racing the background indexer.
/// </summary>
/// <remarks>
/// Wraps the unmanaged <c>SHChangeNotify</c> Shell API so the call site stays testable
/// without executing P/Invoke in unit tests. The default implementation is wired up via DI;
/// tests substitute a recording stub.
/// </remarks>
public interface IShellChangeNotifier
{
    /// <summary>
    /// Tells the Shell that a new file was created at <paramref name="path"/>. Uses
    /// <c>SHCNE_CREATE</c> with <c>SHCNF_FLUSH</c> so the call blocks until pending shell
    /// notifications have been delivered.
    /// </summary>
    /// <param name="path">Absolute path of the newly created file.</param>
    void NotifyCreate(string path);

    /// <summary>
    /// Tells the Shell that the icon file at <paramref name="iconPath"/> was rewritten, so
    /// everything showing it, the pinned taskbar tile included, loads it again at once.
    /// </summary>
    /// <remarks>
    /// The taskbar keeps a pinned tile's picture under the icon path it loaded it from and
    /// does not look at the file again on its own: no change notification for the icon, the
    /// shortcut or the pinned shortcut makes it reload. Only <c>SHUpdateImage</c> for that
    /// path does, immediately.
    /// </remarks>
    /// <param name="iconPath">Absolute path of the rewritten icon file, or of an executable whose icon a tile shows; icon index 0.</param>
    void NotifyImageChanged(string iconPath);
}
