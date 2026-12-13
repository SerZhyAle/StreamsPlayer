using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// Per-entry status reported in the pre-send diagnostic review (DIAGNOSTIC-REPORT 0.16 invariant 1).
/// </summary>
public enum DiagnosticArchiveEntryStatus
{
    Included,
    Truncated,
    Omitted,
    Unreadable
}

/// <summary>
/// One entry listed in the pre-send review inventory for a diagnostic archive.
/// </summary>
public sealed record DiagnosticArchiveEntryInfo(
    string Name,
    long UncompressedBytes,
    DiagnosticArchiveEntryStatus Status,
    string? Reason = null);

/// <summary>
/// A staged diagnostic archive together with the metadata shown in pre-send review before any mail handoff.
/// </summary>
public sealed record DiagnosticArchivePackage(
    string ArchivePath,
    string FileName,
    long ByteSize,
    IReadOnlyList<DiagnosticArchiveEntryInfo> Entries);

/// <summary>
/// Bounded text preview read directly from an already-redacted archive entry.
/// </summary>
public sealed record DiagnosticEntryPreview(
    string Text,
    bool Truncated,
    int ShownCharacters);

/// <summary>
/// Reads redacted entries back out of a generated diagnostic archive for pre-send inspection
/// (DIAGNOSTIC-REPORT 0.16 invariant 1). Reading from the packed archive ensures preview shows
/// only text that has already passed mandatory redaction.
/// </summary>
public static class DiagnosticArchiveInspector
{
    public const int DefaultPreviewMaxCharacters = 32_768;

    public static DiagnosticEntryPreview ReadEntryPreview(
        string archivePath,
        string entryName,
        int maxCharacters = DefaultPreviewMaxCharacters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryName);
        if (maxCharacters <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCharacters));
        }

        using var archive = ZipFile.OpenRead(archivePath);
        var entry = archive.GetEntry(entryName);
        if (entry is null)
        {
            return new DiagnosticEntryPreview(string.Empty, Truncated: false, ShownCharacters: 0);
        }

        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxCharacters];
        var total = 0;
        while (total < maxCharacters)
        {
            var read = reader.Read(buffer, total, maxCharacters - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        var truncated = reader.Peek() >= 0;
        return new DiagnosticEntryPreview(new string(buffer, 0, total), truncated, total);
    }

    public static string FormatByteSize(long bytes, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var exact = bytes.ToString("N0", culture);
        if (bytes < 1024)
        {
            return $"{exact} B";
        }

        if (bytes < 1024L * 1024)
        {
            var kb = bytes / 1024.0;
            return $"{kb.ToString("0.0", culture)} KB ({exact} B)";
        }

        var mb = bytes / (1024.0 * 1024.0);
        return $"{mb.ToString("0.00", culture)} MB ({exact} B)";
    }
}
