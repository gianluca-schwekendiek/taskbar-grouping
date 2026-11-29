using System;
using System.IO;
using System.Threading;

namespace TaskbarFolders.Shared.Logging;

/// <summary>
/// Appends text to a log file that several processes may write to at the same time.
/// </summary>
/// <remarks>
/// <see cref="File.AppendAllText(string, string)"/> opens the file with
/// <see cref="FileShare.Read"/>, so two launchers logging at the same moment collide with a
/// sharing violation. Logging must never take a process down: an unhandled collision once
/// ended a launcher with exit code 3 before its popup opened.
/// </remarks>
public static class LogFileAppender
{
    private const int MaxAttempts = 4;

    private const int RetryDelayMilliseconds = 10;

    /// <summary>
    /// Appends <paramref name="text"/>, retrying briefly while another process holds the file.
    /// Never throws for I/O or access failures; the line is dropped instead.
    /// </summary>
    /// <param name="path">Full path of the log file. Its directory must already exist.</param>
    /// <param name="text">Text to append, including any trailing newline.</param>
    /// <returns><see langword="true"/> if the text was written.</returns>
    public static bool TryAppend(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.AppendAllText(path, text);
                return true;
            }
            catch (IOException) when (attempt < MaxAttempts)
            {
                Thread.Sleep(RetryDelayMilliseconds);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
