using System.IO;
using System.Security;
using Microsoft.Win32;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0436, SIBLING-INVOCATION 0.1 rule 1: the first-start half of the install record. The installer writes the
/// record for its own copy; this covers a hand-copied copy and the MSIX build, whose execution alias is the path a
/// finder can start. <see cref="SiblingInstallRecord.ToWrite"/> decides; this class only reads and writes HKCU.
/// </summary>
internal static class SiblingInstallRecordWriter
{
    private const string AliasName = "StreamsPlayer.exe";

    /// <summary>Inno Setup's uninstaller in the install folder (the script sets no UninstallFilesDir).</summary>
    private const string InnoUninstallerName = "unins000.exe";

    /// <summary>Writes the record when it is owed and logs that it was, or why it could not be; silent when nothing changed.</summary>
    public static void Ensure(CurrentLog log)
    {
        // A relocated profile is a test or smoke instance, not the user's copy; it never claims the record.
        if (AppPaths.IsRelocated)
        {
            return;
        }

        try
        {
            var packaged = StreamShortcutService.IsPackagedProcess;
            var exe = packaged
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", AliasName)
                : Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !Path.IsPathFullyQualified(exe))
            {
                return;
            }

            using var key = Registry.CurrentUser.CreateSubKey(SiblingInstallRecord.KeyPath, writable: true);
            var existing = Read(key);
            var record = SiblingInstallRecord.ToWrite(
                existing, existing is not null && File.Exists(existing.Exe), exe, packaged,
                ProductInfo.Version, AppCommandManifest.Embedded.CliVersion,
                installed: !packaged && File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, InnoUninstallerName)));
            if (record is null)
            {
                return;
            }

            key.SetValue("Exe", record.Exe, RegistryValueKind.String);
            key.SetValue("Channel", record.Channel, RegistryValueKind.String);
            key.SetValue("Version", record.Version, RegistryValueKind.String);
            key.SetValue("ManifestVersion", record.ManifestVersion, RegistryValueKind.String);
            log.Information($"install record written: channel={record.Channel} version={record.Version} manifest={record.ManifestVersion}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            log.Information($"install record not written: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static SiblingInstallRecord? Read(RegistryKey key)
    {
        if (key.GetValue("Exe") is string exe && key.GetValue("Channel") is string channel
            && key.GetValue("Version") is string version && key.GetValue("ManifestVersion") is string manifestVersion
            && Path.IsPathFullyQualified(exe))
        {
            return new SiblingInstallRecord(exe, channel, version, manifestVersion);
        }

        return null;
    }
}
