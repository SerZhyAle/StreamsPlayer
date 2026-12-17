using System.Text.RegularExpressions;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0436, SIBLING-INVOCATION 0.1 rule 1: the installer writes the per-user record and removes it on uninstall;
// a copy or the MSIX build writes it at first start without taking it from a copy that still exists.
public sealed class InstallerSiblingRecordTests
{
    private const string Exe = @"C:\Apps\StreamsPlayer\StreamsPlayer.exe";

    private static string Script =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "installer", "StreamsPlayer.iss"));

    [Fact]
    public void Installer_WritesTheFourValuesUnderTheRecordKey()
    {
        var key = Regex.Escape(SiblingInstallRecord.KeyPath);
        foreach (var (name, data) in new[]
                 {
                     ("Exe", @"\{app\}\\StreamsPlayer\.exe"), ("Channel", "installer"),
                     ("Version", @"\{#Version\}"), ("ManifestVersion", @"\{#CliVersion\}"),
                 })
        {
            Assert.Matches(new Regex(
                $@"^Root: HKCU; Subkey: ""{key}""; ValueType: string; ValueName: ""{name}""; ValueData: ""{data}""\s*$",
                RegexOptions.Multiline), Script);
        }
    }

    [Fact]
    public void Uninstaller_RemovesTheRecordKey()
    {
        var key = Regex.Escape(SiblingInstallRecord.KeyPath);
        Assert.Matches(new Regex($@"^Root: HKCU; Subkey: ""{key}""; Flags: uninsdeletekey\s*$", RegexOptions.Multiline), Script);
    }

    [Fact]
    public void Copy_WithNoRecord_WritesChannelCopy()
    {
        var record = SiblingInstallRecord.ToWrite(null, false, Exe, packaged: false, "26.1217.1200", "1.7");

        Assert.Equal(new SiblingInstallRecord(Exe, "copy", "26.1217.1200", "1.7"), record);
    }

    [Fact]
    public void InstalledCopy_KeepsItsChannel_AndRefreshesOnlyWhatChanged()
    {
        var existing = new SiblingInstallRecord(Exe, "installer", "26.1201.1000", "1.6");

        Assert.Null(SiblingInstallRecord.ToWrite(existing with { Version = "26.1217.1200", ManifestVersion = "1.7" },
            true, Exe.ToUpperInvariant(), false, "26.1217.1200", "1.7"));
        Assert.Equal(existing with { Version = "26.1217.1200", ManifestVersion = "1.7" },
            SiblingInstallRecord.ToWrite(existing, true, Exe, false, "26.1217.1200", "1.7"));
    }

    [Fact]
    public void Copy_NeverTakesTheRecordFromAnotherCopyThatStillExists()
    {
        var installed = new SiblingInstallRecord(@"C:\Other\StreamsPlayer.exe", "installer", "26.1201.1000", "1.6");

        Assert.Null(SiblingInstallRecord.ToWrite(installed, true, Exe, false, "26.1217.1200", "1.7"));
        Assert.Equal("copy", SiblingInstallRecord.ToWrite(installed, false, Exe, false, "26.1217.1200", "1.7")?.Channel);
    }

    [Fact]
    public void Packaged_WritesChannelMsix()
    {
        Assert.Equal("msix", SiblingInstallRecord.ToWrite(null, false, Exe, packaged: true, "26.1217.1200", "1.7")?.Channel);
    }

    [Fact]
    public void InstalledCopyOfAnotherAccount_WritesChannelInstaller()
    {
        Assert.Equal("installer", SiblingInstallRecord.ToWrite(null, false, Exe, false, "26.1217.1200", "1.7", installed: true)?.Channel);
        var copyRecord = new SiblingInstallRecord(Exe, "copy", "26.1217.1200", "1.7");
        Assert.Equal("installer", SiblingInstallRecord.ToWrite(copyRecord, true, Exe, false, "26.1217.1200", "1.7", installed: true)?.Channel);
    }

    [Fact]
    public void RelativeExe_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => SiblingInstallRecord.ToWrite(null, false, "StreamsPlayer.exe", false, "1", "1.7"));
    }
}
