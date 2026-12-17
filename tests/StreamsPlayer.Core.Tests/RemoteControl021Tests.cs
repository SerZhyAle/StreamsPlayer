using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0371: REMOTE-CONTROL 0.21 local show --page external-control command and remote-view isolation.
// Not run between releases (RELEASE item).
public sealed class RemoteControl021Tests
{
    private static readonly AppCommandManifest Manifest = AppCommandManifest.Embedded;

    [Fact]
    public void ShowAcceptsPageExternalControlAndRefusesUnknownValues()
    {
        var bare = AppCommandLine.Parse(["show"], Manifest);
        Assert.Equal(AppCommandParseKind.Verb, bare.Kind);
        Assert.Equal("show", bare.Entry!.Name);
        Assert.Null(bare.Value(RemoteCommandArguments.PageOption));

        var externalControl = AppCommandLine.Parse(["show", "--page", "external-control"], Manifest);
        Assert.Equal(AppCommandParseKind.Verb, externalControl.Kind);
        Assert.Equal("show", externalControl.Entry!.Name);
        Assert.Equal("external-control", externalControl.Value(RemoteCommandArguments.PageOption));

        var unknown = AppCommandLine.Parse(["show", "--page", "settings"], Manifest);
        Assert.Equal(AppCommandParseKind.Refused, unknown.Kind);
        Assert.Equal(AppCommandReason.BadArgument, unknown.Reason);
        Assert.Equal(AppCommandExit.Usage, unknown.ToRefusal("req-1").ExitCode);
    }

    [Fact]
    public void ShowPageOptionIsLocalOnlyAndOmittedFromRemoteView()
    {
        var showEntry = Manifest.Find("show")!;
        var pageArg = showEntry.FindArgument(RemoteCommandArguments.PageOption);
        Assert.NotNull(pageArg);
        Assert.False(RemoteCommandArguments.IsRemote(pageArg!));

        var view = RemoteCommandArguments.RemoteView(AppCommandManifest.EmbeddedBytes.Span);
        var remoteManifest = AppCommandManifest.ParseRemoteView(Encoding.UTF8.GetBytes(view.ToJsonString()));
        var remoteShow = remoteManifest.Find("show")!;
        Assert.Null(remoteShow.FindArgument(RemoteCommandArguments.PageOption));

        using var doc = JsonDocument.Parse("""{"page":"external-control"}""");
        var words = RemoteCommandArguments.ToWords(showEntry, doc.RootElement, "req-2", out var refusal);
        Assert.Null(words);
        Assert.NotNull(refusal);
        Assert.Equal(AppCommandReason.BadArgument, refusal!.Reason);
    }

    [Fact]
    public void PanelModelKeepsShowAsOnePressButton()
    {
        var view = RemoteCommandArguments.RemoteView(
            AppCommandManifest.EmbeddedBytes.Span,
            offers: null,
            verb => AppCommandRemote.AccessAlways);
        var commands = AppCommandManifest.ParseRemoteView(Encoding.UTF8.GetBytes(view.ToJsonString())).Commands;

        var spec = RemoteControlPanelModel.Build(commands, powerCountdownActive: false);
        var programGroup = spec.Groups.Single(group => group.Group == RemotePanelGroup.Program);
        var showControl = programGroup.Controls.Single(control => control.Entry.Name == "show");
        Assert.Equal(RemotePanelControlKind.Button, showControl.Kind);
        Assert.Empty(showControl.PrimaryArgs);
        Assert.Empty(showControl.MoreArgs);
    }
}
