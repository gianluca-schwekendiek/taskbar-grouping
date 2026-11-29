using System;
using System.Globalization;
using System.IO;
using System.Text;
using TaskbarFolders.Shared.Configuration;

namespace TaskbarFolders.Shared.Logging;

/// <summary>
/// Writes failures to today's launcher log without dependency injection. Used by the
/// activator, and by the WPF launcher before its container exists.
/// </summary>
public static class LauncherFailureLog
{
    /// <summary>Appends one error entry. Never throws.</summary>
    /// <param name="source">Component name shown in the log line.</param>
    /// <param name="message">Description of the failure, including any exit code.</param>
    /// <param name="exception">Original failure, if any; logged with its full stack.</param>
    public static void Write(string source, string message, Exception? exception = null)
    {
        try
        {
            var directory = new AppDataPathProvider().LogsDirectory;
            Directory.CreateDirectory(directory);

            var builder = new StringBuilder();
            builder.Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            builder.Append(" [Error] ").Append(source).Append(": ").Append(message);
            if (exception is not null)
            {
                builder.AppendLine();
                builder.Append(exception);
            }

            builder.AppendLine();

            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            LogFileAppender.TryAppend(Path.Combine(directory, $"launcher-{today}.log"), builder.ToString());
        }
        catch (Exception)
        {
            // Last-chance logging must not mask the original failure.
        }
    }
}
