using System.Xml.Linq;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0320 (WINDOWS-UI section 5, APP-SETTINGS rule 7): static contract gate over the desktop application's
// PerMonitorV2 manifest declaration and the video-player DPI re-alignment hook. Keeps Tests -> Core only by
// reading the App project file, manifest and PlayerWindow source as linked text data; live two-monitor visual
// confirmation remains a manual on-target check.
public sealed class PerMonitorDpiManifestTests
{
    private static string ReadAppSource(string fileName) =>
        File.ReadAllText(Path.Combine(AppSourceFile.Directory, fileName));

    [Fact]
    public void TheApplicationProjectEmbedsThePerMonitorV2Manifest()
    {
        var project = XDocument.Parse(ReadAppSource("StreamsPlayer.App.csproj"));
        var manifest = Assert.Single(project.Descendants("ApplicationManifest")).Value.Trim();

        Assert.Equal("app.manifest", manifest);
        Assert.DoesNotContain(project.Descendants("NoWin32Manifest"),
            element => string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TheApplicationManifestDeclaresPerMonitorV2AwarenessAndNonElevatedExecution()
    {
        var manifest = XDocument.Parse(ReadAppSource("app.manifest"));
        XNamespace smi2016 = "http://schemas.microsoft.com/SMI/2016/WindowsSettings";
        XNamespace smi2005 = "http://schemas.microsoft.com/SMI/2005/WindowsSettings";
        XNamespace asmv3 = "urn:schemas-microsoft-com:asm.v3";
        XNamespace compat = "urn:schemas-microsoft-com:compatibility.v1";

        var dpiAwareness = Assert.Single(manifest.Descendants(smi2016 + "dpiAwareness")).Value.Trim();
        var awarenessTokens = dpiAwareness.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.NotEmpty(awarenessTokens);
        Assert.Equal("PerMonitorV2", awarenessTokens[0]);

        var dpiAware = Assert.Single(manifest.Descendants(smi2005 + "dpiAware")).Value.Trim();
        Assert.Equal("true/pm", dpiAware);

        var executionLevel = Assert.Single(manifest.Descendants(asmv3 + "requestedExecutionLevel"));
        Assert.Equal("asInvoker", (string?)executionLevel.Attribute("level"));
        Assert.Equal("false", (string?)executionLevel.Attribute("uiAccess"));

        Assert.Contains(manifest.Descendants(compat + "supportedOS"),
            element => string.Equals((string?)element.Attribute("Id"), "{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PlayerWindowRealignsVideoHostOnDpiChange()
    {
        var source = AppSourceFile.Parse("PlayerWindow.Geometry.cs", ReadAppSource("PlayerWindow.Geometry.cs"));

        Assert.Contains("protected override void OnDpiChanged(DpiScale", source.Masked, StringComparison.Ordinal);
        Assert.NotEmpty(source.Invocations("VideoHost.UpdateLayout"));
    }
}
