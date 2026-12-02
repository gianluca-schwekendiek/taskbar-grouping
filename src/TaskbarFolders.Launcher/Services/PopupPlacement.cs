using System.Windows;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Computed target placement for the popup window expressed in screen (device-independent) pixels.
/// </summary>
/// <param name="Left">Left coordinate on the virtual desktop.</param>
/// <param name="Top">Top coordinate on the virtual desktop.</param>
public readonly record struct PopupPlacement(double Left, double Top)
{
    /// <summary>
    /// Gets the point the popup grows out of when it opens, relative to its own size:
    /// (0, 0) is the top-left corner, (1, 1) the bottom-right. It lies on the edge that faces
    /// the taskbar, level with the click. Defaults to the middle of the bottom edge.
    /// </summary>
    public Point Origin { get; init; } = new(0.5, 1.0);
}
