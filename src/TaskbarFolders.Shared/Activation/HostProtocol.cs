using System;
using System.Text;
using TaskbarFolders.Shared.Configuration;

namespace TaskbarFolders.Shared.Activation;

/// <summary>
/// Payload of the <c>WM_COPYDATA</c> message the activator sends to the resident host.
/// </summary>
/// <remarks>
/// The cursor position is deliberately not part of the message. The host reads it when the
/// message arrives, a few milliseconds after the click, so every coordinate used for
/// placement comes from one process with one DPI awareness.
/// </remarks>
public static class HostProtocol
{
    /// <summary>
    /// Identifies an open-group request and its version. Change it whenever the payload
    /// changes, so mismatched builds reject each other instead of misreading the data.
    /// </summary>
    public const int OpenGroupMessage = 0x54464701;

    /// <summary>Upper bound for an accepted payload in bytes.</summary>
    public const int MaxPayloadBytes = 512;

    /// <summary>Encodes a request to open <paramref name="groupId"/>.</summary>
    /// <param name="groupId">A valid group id.</param>
    /// <exception cref="ArgumentException">The group id is not valid.</exception>
    public static byte[] Encode(string groupId)
    {
        if (!AppDataPathProvider.IsValidGroupId(groupId))
        {
            throw new ArgumentException("Not a valid group id.", nameof(groupId));
        }

        return Encoding.UTF8.GetBytes(groupId);
    }

    /// <summary>Decodes a request. Any process can send one, so the contents are validated.</summary>
    /// <param name="message">Message identifier from <c>COPYDATASTRUCT.dwData</c>.</param>
    /// <param name="payload">Raw payload.</param>
    /// <param name="groupId">The requested group id on success.</param>
    /// <returns><see langword="true"/> if this is a valid open-group request.</returns>
    public static bool TryDecode(long message, ReadOnlySpan<byte> payload, out string groupId)
    {
        groupId = string.Empty;
        if (message != OpenGroupMessage || payload.IsEmpty || payload.Length > MaxPayloadBytes)
        {
            return false;
        }

        var candidate = Encoding.UTF8.GetString(payload);
        if (!AppDataPathProvider.IsValidGroupId(candidate))
        {
            return false;
        }

        groupId = candidate;
        return true;
    }
}
