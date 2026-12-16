using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0387 (S08-8, S12-2, S12-3, S12-5, S14-2):
/// static regression guards over App sources for playback, recording, geometry, startup and command-watch fixes.
/// Core fixes (S11-3, X1-7) are covered directly by unit tests in <see cref="AppRecordCommandsTests"/> and
/// <see cref="AppPlaybackCommandsTests"/>.
/// </summary>
public sealed class PlaybackLifecycleAuditTests
{
    private static AppSourceFile AppSource(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    private static (string Masked, string Text) Body(AppSourceFile file, string declarationPattern)
    {
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");

        var open = file.Masked.IndexOf('{', match.Index);
        var arrow = file.Masked.IndexOf("=>", match.Index, StringComparison.Ordinal);
        if (arrow >= 0 && (open < 0 || arrow < open))
        {
            var end = file.Masked.IndexOf(';', arrow);
            return (file.Masked[arrow..end], file.Text[arrow..end]);
        }

        var depth = 0;
        for (var position = open; position < file.Masked.Length; position++)
        {
            depth += file.Masked[position] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                return (file.Masked[open..(position + 1)], file.Text[open..(position + 1)]);
            }
        }

        throw new InvalidOperationException($"{file.Name}: unbalanced braces after {declarationPattern}");
    }

    [Fact]
    public void S08_8_FlyleafVideoBackendSetsRtspTransportForBothStatesPerLeg()
    {
        var file = AppSource("FlyleafVideoBackend.cs");
        var (masked, text) = Body(file, @"private\s+bool\s+PlayUnderGate\s*\(");

        Assert.Contains("_config.Demuxer.FormatOpt[\"rtsp_transport\"] = rtspOverTcp ? \"tcp\" : \"udp\";", text, StringComparison.Ordinal);
        Assert.DoesNotContain("if (rtspOverTcp)", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void S12_2_FinishRecordingOnCloseAwaitsInFlightEndAndEngineRelease()
    {
        var file = AppSource("PlayerWindow.Recording.cs");
        var (endMasked, _) = Body(file, @"private\s+Task<IReadOnlyList<SegmentResult>\?>\s+EndRecordingSessionAsync\s*\(");
        var (runMasked, _) = Body(file, @"private\s+async\s+Task<IReadOnlyList<SegmentResult>\?>\s+RunEndRecordingSessionAsync\s*\(");
        var (closeMasked, _) = Body(file, @"private\s+void\s+FinishRecordingOnClose\s*\(");

        Assert.Contains("_recordingEndTask = task;", endMasked, StringComparison.Ordinal);
        Assert.Contains("_recordingEndTask = null;", runMasked, StringComparison.Ordinal);
        Assert.DoesNotContain("CloseRecordingFinish = session.CompleteAsync();", closeMasked, StringComparison.Ordinal);
        Assert.Contains("JoinInFlightEndAsync(inFlight, engineReleased, session)", closeMasked, StringComparison.Ordinal);
        Assert.Contains("await inFlight.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);", closeMasked, StringComparison.Ordinal);
        Assert.Contains("await released.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);", closeMasked, StringComparison.Ordinal);
        Assert.Contains("await activeSession.CompleteAsync().ConfigureAwait(false);", closeMasked, StringComparison.Ordinal);
    }

    [Fact]
    public void S12_3_UiShowcaseRequiresIsolatedRelocatedProfileBeforeRunning()
    {
        var program = AppSource("Program.cs");
        var (mainMasked, _) = Body(program, @"private\s+static\s+int\s+Main\s*\(");
        Assert.Contains("args is [UiShowcaseWindow.Argument] && UiShowcaseWindow.HasIsolatedProfile()", mainMasked, StringComparison.Ordinal);

        var showcase = AppSource("UiShowcaseWindow.xaml.cs");
        var (isolatedMasked, _) = Body(showcase, @"internal\s+static\s+bool\s+HasIsolatedProfile\s*\(");
        Assert.Contains("AppDataProfile.IsRelocated", isolatedMasked, StringComparison.Ordinal);
        Assert.Contains("Path.TrimEndingDirectorySeparator(AppDataProfile.DataDirectory)", isolatedMasked, StringComparison.Ordinal);
        Assert.Contains("Path.TrimEndingDirectorySeparator(AppDataProfile.DefaultDirectory)", isolatedMasked, StringComparison.Ordinal);
        Assert.Contains("StringComparison.OrdinalIgnoreCase", isolatedMasked, StringComparison.Ordinal);
    }

    [Fact]
    public void S12_5_PlayerWindowKeysGeometryAndQualityMemoryByOpenedUrl()
    {
        var main = AppSource("PlayerWindow.xaml.cs");
        Assert.Contains("private readonly string _openedUrl;", main.Masked, StringComparison.Ordinal);
        var (ctorMasked, _) = Body(main, @"internal\s+PlayerWindow\s*\(");
        Assert.Contains("_openedUrl = channel.Url;", ctorMasked, StringComparison.Ordinal);
        Assert.Contains("QualityMemoryFile.RecallAsync(_openedUrl,", ctorMasked, StringComparison.Ordinal);

        var geometry = AppSource("PlayerWindow.Geometry.cs");
        var (recallMasked, _) = Body(geometry, @"internal\s+void\s+ApplyRememberedPlacement\s*\(");
        var (closingMasked, _) = Body(geometry, @"protected\s+override\s+void\s+OnClosing\s*\(");
        Assert.Contains("PlayerGeometryFile.Recall(_openedUrl)", recallMasked, StringComparison.Ordinal);
        Assert.DoesNotContain("_channel.Url", recallMasked, StringComparison.Ordinal);
        Assert.Contains("PlayerGeometryFile.RecordAsync(_openedUrl,", closingMasked, StringComparison.Ordinal);
        Assert.DoesNotContain("_channel.Url", closingMasked, StringComparison.Ordinal);

        var quality = AppSource("PlayerWindow.Quality.cs");
        var (syncMasked, _) = Body(quality, @"private\s+void\s+SyncQualityMemory\s*\(");
        Assert.Contains("var url = _openedUrl;", syncMasked, StringComparison.Ordinal);
        Assert.DoesNotContain("_channel.Url", syncMasked, StringComparison.Ordinal);
    }

    [Fact]
    public void S14_2_MainWindowCommandPlaybackTracksWatchesPerChannel()
    {
        var file = AppSource("MainWindow.CommandPlayback.cs");
        Assert.DoesNotContain("_commandWatch;", file.Masked, StringComparison.Ordinal);
        Assert.Contains("Dictionary<Guid, List<CommandPlaybackWatch>> _commandWatches", file.Masked, StringComparison.Ordinal);

        var (playMasked, _) = Body(file, @"private\s+async\s+Task<AppCommandResponse>\s+PlayAndWaitAsync\s*\(");
        Assert.Contains("AddCommandWatch(watch);", playMasked, StringComparison.Ordinal);
        Assert.Contains("RemoveCommandWatch(watch);", playMasked, StringComparison.Ordinal);

        var (settleMasked, _) = Body(file, @"private\s+void\s+SettleCommandWatch\s*\(");
        Assert.Contains("lock (_commandWatchesGate)", settleMasked, StringComparison.Ordinal);
        Assert.Contains("watch.Settled.TrySetResult(settlement);", settleMasked, StringComparison.Ordinal);
    }

    [Fact]
    public void STRWIN_0404_PlayerWindowPaintsStaticVideoHostBlackOnCtlColorStatic()
    {
        var geometry = AppSource("PlayerWindow.Geometry.cs");
        Assert.Contains("private const int WmCtlColorStatic = 0x0138;", geometry.Masked, StringComparison.Ordinal);
        Assert.Contains("private const int BlackBrush = 4;", geometry.Masked, StringComparison.Ordinal);

        var (initMasked, _) = Body(geometry, @"protected\s+override\s+void\s+OnSourceInitialized\s*\(");
        var addHookAt = initMasked.IndexOf("source.AddHook(StaticHostBackgroundHook);", StringComparison.Ordinal);
        var memoryGuardAt = initMasked.IndexOf("if (!_placedFromMemory)", StringComparison.Ordinal);
        Assert.True(addHookAt >= 0, "OnSourceInitialized must attach StaticHostBackgroundHook.");
        Assert.True(memoryGuardAt > addHookAt, "StaticHostBackgroundHook must attach before the _placedFromMemory early return.");

        var (closedMasked, _) = Body(geometry, @"protected\s+override\s+void\s+OnClosed\s*\(");
        Assert.Contains("source.RemoveHook(StaticHostBackgroundHook);", closedMasked, StringComparison.Ordinal);

        var (hookMasked, _) = Body(geometry, @"private\s+static\s+IntPtr\s+StaticHostBackgroundHook\s*\(");
        Assert.Contains("message == WmCtlColorStatic", hookMasked, StringComparison.Ordinal);
        Assert.Contains("GetStockObject(BlackBrush)", hookMasked, StringComparison.Ordinal);
        Assert.Contains("SetBkColor(wParam, 0)", hookMasked, StringComparison.Ordinal);
        Assert.Contains("handled = true;", hookMasked, StringComparison.Ordinal);
    }
}
