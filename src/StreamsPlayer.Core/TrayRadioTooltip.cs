using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0398: formats and bounds the Windows notification-area tooltip text.
/// Windows <c>NOTIFYICONDATAW.szTip</c> holds 128 UTF-16 code units including the terminating NUL,
/// so every tooltip is normalized to one line and truncated on a text-element boundary to at most
/// <see cref="MaximumLength"/> code units.
/// </summary>
public static class TrayRadioTooltip
{
    public const int MaximumLength = 127;
    public const string Ellipsis = "..";

    /// <summary>
    /// Formats the tray tooltip from the current radio state.
    /// <paramref name="statusOverride"/> takes precedence when provided (connecting, reconnecting, paused);
    /// otherwise <paramref name="stationTitle"/> (with optional <paramref name="trackTitle"/>) is shown,
    /// falling back to <paramref name="stoppedText"/> when no radio session is active.
    /// </summary>
    public static string Format(
        string stoppedText,
        string? stationTitle,
        string? trackTitle,
        string? statusOverride = null)
    {
        ArgumentNullException.ThrowIfNull(stoppedText);

        var status = NormalizeLine(statusOverride);
        if (status.Length > 0)
        {
            return Clamp(status);
        }

        var station = NormalizeLine(stationTitle);
        if (station.Length > 0)
        {
            var track = NormalizeLine(trackTitle);
            var combined = track.Length > 0 ? $"{station} - {track}" : station;
            return Clamp(combined);
        }

        return Clamp(NormalizeLine(stoppedText));
    }

    /// <summary>
    /// Bounds <paramref name="text"/> to at most <paramref name="maxLength"/> UTF-16 code units,
    /// ending on a grapheme-cluster boundary and appending <see cref="Ellipsis"/> when truncated.
    /// </summary>
    public static string Clamp(string text, int maxLength = MaximumLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (maxLength <= 0)
        {
            return string.Empty;
        }

        var normalized = NormalizeLine(text);
        if (normalized.Length <= maxLength)
        {
            return normalized;
        }

        if (maxLength <= Ellipsis.Length)
        {
            return TextBoundary.Truncate(normalized, maxLength);
        }

        var prefix = TextBoundary.Truncate(normalized, maxLength - Ellipsis.Length).TrimEnd();
        return prefix + Ellipsis;
    }

    private static string NormalizeLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var previousSpace = false;
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (builder.Length > 0 && !previousSpace)
                {
                    builder.Append(' ');
                    previousSpace = true;
                }
            }
            else
            {
                builder.Append(ch);
                previousSpace = false;
            }
        }

        return builder.ToString().TrimEnd();
    }
}
