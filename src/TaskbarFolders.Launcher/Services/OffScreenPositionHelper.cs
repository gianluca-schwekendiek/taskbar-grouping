using System.Windows;
using TaskbarFolders.Shared.Models;

namespace TaskbarFolders.Launcher.Services;

/// <summary>
/// Places a window far outside every monitor. Used for the warm-up popup, because
/// <see cref="TaskbarPositionHelper"/> always clamps into the visible work area.
/// </summary>
public sealed class OffScreenPositionHelper : ITaskbarPositionHelper
{
    private const double OffScreen = -32000;

    /// <inheritdoc/>
    public PopupPlacement ComputePlacement(Size popupSize, PopupPositionPreference preference) =>
        new(OffScreen, OffScreen);
}
