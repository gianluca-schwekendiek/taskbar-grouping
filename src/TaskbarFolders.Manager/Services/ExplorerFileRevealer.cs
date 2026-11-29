using System;
using System.Diagnostics;

namespace TaskbarFolders.Manager.Services;

/// <summary>Default <see cref="IFileRevealer"/> backed by Windows Explorer.</summary>
public sealed class ExplorerFileRevealer : IFileRevealer
{
    /// <inheritdoc/>
    public void Reveal(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{filePath}\"",
            UseShellExecute = true,
        });
    }
}
