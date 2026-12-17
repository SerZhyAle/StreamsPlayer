using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0417: static regression guards over App sources for the final audit's player, engine, TV guide and
/// small-window fixes. The schedule merger and the probe headers are covered directly by unit tests.
/// </summary>
public sealed class FinalAuditPlayerSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    /// <summary>The block of the first member matching the declaration, as masked and as written text.</summary>
    private static (string Masked, string Text) Body(string fileName, string declarationPattern)
    {
        var file = Source(fileName);
        var match = Regex.Match(file.Masked, declarationPattern);
        Assert.True(match.Success, $"{file.Name}: no declaration matches {declarationPattern}");

        var open = file.Masked.IndexOf('{', match.Index);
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
    public void S14_1_FlyleafKeepsTheDefaultBrowserIdentityForAChannelWithoutItsOwn()
    {
        var (_, constructor) = Body("FlyleafVideoBackend.cs", @"public\s+FlyleafVideoBackend\s*\(");
        var (_, play) = Body("FlyleafVideoBackend.cs", @"private\s+bool\s+PlayUnderGate\s*\(");

        Assert.Contains("TryGetValue(\"user_agent\", out _defaultUserAgent)", constructor, StringComparison.Ordinal);
        Assert.Contains("httpHeaders?.UserAgent ?? _defaultUserAgent", play, StringComparison.Ordinal);
    }

    [Fact]
    public void S14_4_FlyleafIsGivenTheEscapedAddress()
    {
        var (play, _) = Body("FlyleafVideoBackend.cs", @"private\s+bool\s+PlayUnderGate\s*\(");

        Assert.Contains("_lastUrl = url.AbsoluteUri;", play, StringComparison.Ordinal);
    }

    [Fact]
    public void S15_1_TheSleepTimerYieldsToAStandingVerdict()
    {
        var (expire, _) = Body("PlayerWindow.SleepTimer.cs", @"private\s+void\s+ExpireSleepTimer\s*\(");

        var guard = expire.IndexOf("if (_closing || _sleepTimerStopped || _failureShown)", StringComparison.Ordinal);
        var stop = expire.IndexOf("_sleepTimerStopped = true;", StringComparison.Ordinal);
        Assert.True(guard >= 0 && stop > guard, "the verdict must be checked before the sleep stop is entered");
    }

    [Fact]
    public void S15_2_ARecoveryThatWaitedThroughASleepStopDecidesNothing()
    {
        var (expire, _) = Body("PlayerWindow.SleepTimer.cs", @"private\s+void\s+ExpireSleepTimer\s*\(");
        var (recover, _) = Body("PlayerWindow.xaml.cs", @"private\s+async\s+Task\s+RecoverAsync\s*\(");

        Assert.Contains("_sleepStops++;", expire, StringComparison.Ordinal);
        Assert.Contains("var sleepStops = _sleepStops;", recover, StringComparison.Ordinal);
        // Every wait in the method is followed by the test before anything is decided from the old signal.
        var waits = Regex.Matches(recover, @"await (StreamReachabilityProbe|PlaybackStatusProbe|Task\.Delay)").Count;
        var tests = Regex.Matches(recover, @"_sleepStops != sleepStops").Count;
        Assert.Equal(3, waits);
        Assert.Equal(3, tests);
        var last = recover.LastIndexOf("_sleepStops != sleepStops", StringComparison.Ordinal);
        Assert.True(last > recover.IndexOf("await Task.Delay", StringComparison.Ordinal), "the backoff is a wait too");
        Assert.True(last < recover.IndexOf("await StartMediaOffUiThreadAsync", StringComparison.Ordinal));
    }

    [Fact]
    public void S18_2_ARememberedDeinterlaceModeReachesAnUnopenedEngineAndIsAppliedAtTheFirstPicture()
    {
        var (hand, _) = Body("PlayerWindow.PictureAndStats.cs", @"private\s+void\s+ApplyPictureToBackend\s*\(");
        var (filled, _) = Body("FlyleafVideoBackend.cs", @"private\s+void\s+OnBufferingCompleted\s*\(");

        Assert.Contains("backend.DeinterlaceMode = _pictureSettings.DeinterlaceMode;", hand, StringComparison.Ordinal);
        Assert.DoesNotContain("CanSwitchDeinterlaceLive", hand, StringComparison.Ordinal);
        Assert.Contains("ApplyDeinterlaceAtFirstPicture();", filled, StringComparison.Ordinal);
    }

    [Fact]
    public void S18_3_ThePlayerProbesSendTheChannelHeaders()
    {
        var (recover, _) = Body("PlayerWindow.xaml.cs", @"private\s+async\s+Task\s+RecoverAsync\s*\(");
        var (ladder, _) = Body("PlayerWindow.Quality.cs", @"private\s+async\s+Task\s+LoadQualityLadderAsync\s*\(");

        foreach (var body in new[] { recover, ladder })
        {
            Assert.Contains("StreamHttpHeaders.ForChannel(_channel)", body, StringComparison.Ordinal);
        }

        var (radio, _) = Body("MainWindow.AudioRecovery.cs", @"private\s+async\s+Task\s+RecoverAudioInFlightAsync\s*\(");
        Assert.Contains(
            "PlaybackStatusProbe.TryGetStatusAsync(channel.Url, cts.Token, StreamHttpHeaders.ForChannel(channel))",
            radio,
            StringComparison.Ordinal);
    }

    [Fact]
    public void S10_1_TheGuideRefreshReplacesItsRowsOnlyThroughTheComparingPath()
    {
        var (refresh, _) = Body("TvGuideWindow.xaml.cs", @"internal\s+void\s+RefreshView\s*\(");
        var (show, _) = Body("TvGuideWindow.xaml.cs", @"private\s+void\s+ShowRows\s*\(");

        Assert.Contains("ShowRows(rows);", refresh, StringComparison.Ordinal);
        Assert.DoesNotContain("ProgrammeList.ItemsSource = rows", refresh, StringComparison.Ordinal);
        Assert.Contains("ShowsSameAs", show, StringComparison.Ordinal);
        Assert.Contains("ProgrammeList.SelectedIndex = selected;", show, StringComparison.Ordinal);
        Assert.Contains("ScrollToVerticalOffset", show, StringComparison.Ordinal);
    }

    [Fact]
    public void S10_2_TheTrayIconIsRemovedBeforeItIsAddedAgain()
    {
        var (hook, _) = Body("SystemTrayIcon.cs", @"private\s+IntPtr\s+WndProc\s*\(");

        var delete = hook.IndexOf("DeleteIcon(_hwnd);", StringComparison.Ordinal);
        var add = hook.IndexOf("TryShow(_lastTooltip);", StringComparison.Ordinal);
        Assert.True(delete >= 0 && add > delete, "NIM_DELETE must precede the re-add");
    }

    [Fact]
    public void S06_5_TheLastPlayedColumnSortsByTimeNotByItsText()
    {
        var window = Source("ListeningHistoryWindow.xaml.cs").Masked;

        Assert.Contains("SortKey = row => row.PlayedOrder", window, StringComparison.Ordinal);
        Assert.Contains("PlayedOrder = rows.Count - index", window, StringComparison.Ordinal);
    }
}
