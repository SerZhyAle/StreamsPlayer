namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0436, SIBLING-INVOCATION 0.1 rule 1: the per-user record another portfolio program reads to find this one.
/// The installer writes it and its uninstaller removes it; a hand-copied copy or the MSIX build (which declares an
/// execution alias) writes it at first start. This type decides what the running copy writes; the App does the I/O.
/// </summary>
public sealed record SiblingInstallRecord(string Exe, string Channel, string Version, string ManifestVersion)
{
    /// <summary>Under HKCU. The product id is the frozen winget <c>PackageIdentifier</c>, as rule 1 names it.</summary>
    public const string KeyPath = @"Software\SZA\Programs\SerZhyAle.StreamsPlayer";

    public const string ChannelInstaller = "installer";
    public const string ChannelMsix = "msix";
    public const string ChannelCopy = "copy";

    /// <summary>
    /// The record to write, or null when the present one is already right or belongs to another copy that still
    /// exists - a portable copy started once never takes the record away from an installed one.
    /// </summary>
    /// <param name="existing">The record as read, or null when there is none or it is incomplete.</param>
    /// <param name="existingExeExists">Whether the file <paramref name="existing"/> names is on disk.</param>
    /// <param name="exe">This copy's absolute executable path (for MSIX, its execution alias).</param>
    /// <param name="installed">
    /// Whether the installer's uninstaller sits beside <paramref name="exe"/>. An all-users install writes the record only
    /// for the elevating account, so every other account's first start writes it with the installer channel (STRWIN-0441).
    /// </param>
    public static SiblingInstallRecord? ToWrite(
        SiblingInstallRecord? existing, bool existingExeExists, string exe, bool packaged, string version, string manifestVersion,
        bool installed = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exe);
        if (!Path.IsPathFullyQualified(exe))
        {
            throw new ArgumentException("The executable path must be absolute.", nameof(exe));
        }

        var channel = packaged ? ChannelMsix : installed ? ChannelInstaller : ChannelCopy;
        if (existing is not null && string.Equals(existing.Exe, exe, StringComparison.OrdinalIgnoreCase))
        {
            // The installer's own record keeps its channel; the running copy only refreshes what an update changed.
            var current = existing with { Channel = packaged || installed ? channel : existing.Channel, Version = version, ManifestVersion = manifestVersion };
            return current == existing ? null : current;
        }

        if (existing is not null && existingExeExists)
        {
            return null;
        }

        return new SiblingInstallRecord(exe, channel, version, manifestVersion);
    }
}
