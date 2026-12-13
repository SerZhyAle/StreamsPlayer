namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0342 / <c>REMOTE-CONTROL</c> rule 6 (0.12): a path another device names as data to a verb that opens a file in
/// this program. The file is only ever read as a broadcast resource document; what is refused here is a path that would
/// make Windows do something else while opening it - reach a network share with the person's credentials, talk to a
/// device, open a hidden stream or follow a link somewhere the name does not say.
/// </summary>
public static class RemoteResourcePath
{
    public const string Extension = ".spres";

    public const int MaximumLength = 1024;

    public const string NotLocal = "The path must be a full path on a drive of this PC, such as C:\\Folder\\name.spres.";

    public const string NotResource = "Only a .spres broadcast resource file is opened from another device.";

    public const string Unsafe = "The path names a device, a stream, a reserved name or a link, which another device may not open.";

    public const string NotLocalDrive = "The path is on a network or unavailable drive; another device may open a file of this PC only.";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3"
    };

    /// <summary>The spelling alone: null when <paramref name="path"/> may be looked at. Nothing is read.</summary>
    public static string? Problem(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length is < 4 or > MaximumLength || path.Any(char.IsControl)
            || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/'))
        {
            return NotLocal;
        }

        if (path.IndexOf(':', 2) >= 0 || path.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0)
        {
            return Unsafe;
        }

        var segments = path[3..].Split(['\\', '/']);
        if (segments.Any(segment => segment.Length == 0 || segment.EndsWith(' ') || segment.EndsWith('.') || IsReserved(segment)))
        {
            return Unsafe;
        }

        var name = segments[^1];
        return name.Length > Extension.Length && name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? null : NotResource;
    }

    /// <summary>
    /// The file-system half, asked when the verb runs: the drive is one of this PC and no part of the path is a symbolic
    /// link or a junction. Reads attributes only. <paramref name="path"/> has passed <see cref="Problem"/>.
    /// </summary>
    public static string? LocationProblem(string path, Func<string, DriveType>? driveType = null)
    {
        try
        {
            var root = path[..3];
            var type = driveType is null ? new DriveInfo(root).DriveType : driveType(root);
            if (type is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
            {
                return NotLocalDrive;
            }

            var file = new FileInfo(path);
            if (file.LinkTarget is not null)
            {
                return Unsafe;
            }

            for (var folder = file.Directory; folder?.Parent is not null; folder = folder.Parent)
            {
                if (folder.LinkTarget is not null)
                {
                    return Unsafe;
                }
            }

            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
                                              or NotSupportedException or System.Security.SecurityException)
        {
            // A location that cannot be examined is not one to open on another device's word.
            return Unsafe;
        }
    }

    private static bool IsReserved(string segment)
    {
        var dot = segment.IndexOf('.');
        return ReservedNames.Contains((dot < 0 ? segment : segment[..dot]).TrimEnd(' '));
    }
}
