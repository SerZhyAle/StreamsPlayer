using System.Text.RegularExpressions;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0385: source and localization gates for Settings actions, persistence, and kit string localization
/// (findings S07-7, S09-1..S09-4, S19-2, S19-4, S19-5, S20-6, L2).
/// </summary>
public sealed class KitSettingsStateSourceTests
{
    private static AppSourceFile Source(string fileName) => Assert.Single(AppSourceFile.LoadAll(fileName));

    [Fact]
    public void S07_7_KitStringsAreLocalizedThroughLocalizationService()
    {
        var file = Source("StreamsPlayerKitStrings.cs");
        var nonKeyLiterals = file.Literals.Values.Where(v => v != "{0} / {1}").ToArray();
        var getCalls = file.Invocations("LocalizationService.Get");
        var formatCalls = file.Invocations("LocalizationService.Format");

        var english = LocalizationDictionary.LoadAll().Single(d => d.Code == "en").Values;
        var localizedKeys = new List<string>();
        foreach (var call in getCalls.Concat(formatCalls))
        {
            var key = Assert.Single(file.LiteralsIn(call.Arguments[0]));
            Assert.True(english.ContainsKey(key), $"Missing key in Localization.en.xaml: {key}");
            localizedKeys.Add(key);
        }

        Assert.True(nonKeyLiterals.All(english.ContainsKey),
            "Unexpected non-localized literal(s) in StreamsPlayerKitStrings.cs: " +
            string.Join(", ", nonKeyLiterals.Except(english.Keys)));
        Assert.Contains("KitLoading", localizedKeys);
        Assert.Contains("KitStepOf", localizedKeys);
        Assert.Contains("KitSecretTooShort", localizedKeys);
    }

    [Fact]
    public void L2_AllDictionariesUseTwoDotsInsteadOfTypographicOrThreeDotEllipsis()
    {
        var problems = new List<string>();
        foreach (var dictionary in LocalizationDictionary.LoadAll())
        {
            foreach (var (key, value) in dictionary.Values)
            {
                if (value.Contains('\u2026') || value.Contains("...", StringComparison.Ordinal))
                {
                    problems.Add($"[{dictionary.Code}] {key}: {value}");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void S09_1_ExchangeBusyIncludesRunningToolsActionsAndGatesAllCommands()
    {
        var exchange = Source("KitSettingsSession.Exchange.cs");
        Assert.Contains("internal bool IsExchangeBusy => _exchangeBusy || IsActionRunning;", exchange.Text, StringComparison.Ordinal);

        var actions = Source("KitSettingsSession.ExchangeActions.cs");
        Assert.DoesNotContain("if (_exchangeBusy)", actions.Masked, StringComparison.Ordinal);
        Assert.DoesNotContain("if (_exchangeBusy ||", actions.Masked, StringComparison.Ordinal);

        var page = Source("KitSettingsExchangePage.cs");
        Assert.Contains("\"exchange.trust.run\"", page.Text, StringComparison.Ordinal);
        Assert.Matches(@"""exchange\.trust\.run""[\s\S]*?canRun:\s*_\s*=>\s*!session\.IsExchangeBusy", page.Text);
        Assert.Contains("session.IsExchangeBusy ? LocalizationService.Get(\"ExchangeBusy\")",
            Regex.Replace(page.Text, @"\s+", " "), StringComparison.Ordinal);

        var session = Source("KitSettingsSession.cs");
        Assert.Contains("RefreshExchangeViewUpdaters();", session.Masked, StringComparison.Ordinal);
    }

    [Fact]
    public void S09_2_PageSubscriptionsGuardDisposeByOwnershipAndKeyUpdaters()
    {
        var exchange = Source("KitSettingsSession.Exchange.cs");
        Assert.Contains("Dictionary<string, Action> _exchangeViewUpdaters", exchange.Masked, StringComparison.Ordinal);
        Assert.Matches(@"if\s*\(!ReferenceEquals\(_exchangePageRefresh,\s*refresh\)\)\s*\{\s*return;\s*\}", exchange.Masked);

        var broadcast = Source("KitSettingsSession.Broadcast.cs");
        Assert.Matches(@"if\s*\(!ReferenceEquals\(_broadcastPageRefresh,\s*refresh\)\)\s*\{\s*return;\s*\}", broadcast.Masked);
    }

    [Fact]
    public void S09_3_ShowModalDetachesLookAndSessionInFinally()
    {
        var shell = Source("KitSettingsShell.cs");
        Assert.Contains("look = KitSettingsLook.Attach(window);", shell.Masked, StringComparison.Ordinal);
        Assert.Contains("look?.Dispose();", shell.Masked, StringComparison.Ordinal);
        Assert.Contains("session.Detach();", shell.Masked, StringComparison.Ordinal);
        Assert.Contains("finally", shell.Masked, StringComparison.Ordinal);

        var look = Source("KitSettingsLook.cs");
        Assert.Contains("internal static IDisposable Attach(KitWindow window)", look.Masked, StringComparison.Ordinal);
    }

    [Fact]
    public void S09_4_AsyncRowsRefreshActivePageInFinally()
    {
        var session = Source("KitSettingsSession.cs");
        Assert.Equal(2, Regex.Matches(session.Masked, @"try\s*\{\s*await writeAsync\(value\);\s*\}\s*finally").Count);
    }

    [Fact]
    public void S19_2_AudioSettingsApplyCommittedStateAfterPersist()
    {
        var settings = Source("MainWindow.Settings.cs").Masked;
        Assert.Contains("var committed = _state.AudioOutputDevice;", settings, StringComparison.Ordinal);
        Assert.Contains("var committed = _state.AudioChannelMode;", settings, StringComparison.Ordinal);
    }

    [Fact]
    public void S19_4_OpenFolderCreatesMissingCaptureDirectoryBeforeOpening()
    {
        var filesPage = Source("KitSettingsFilesPage.cs").Masked;
        Assert.Contains("TryEnsureDirectory(folder)", filesPage, StringComparison.Ordinal);
        Assert.Contains("Directory.CreateDirectory(folder)", filesPage, StringComparison.Ordinal);
        Assert.Contains("CaptureFolders.IsFolderRefusal(exception)", filesPage, StringComparison.Ordinal);
    }

    [Fact]
    public void S19_5_TvScheduleAddressDraftIsPersistedThroughSettingsUiBridge()
    {
        var session = Source("KitSettingsSession.cs").Masked;
        Assert.Contains("LoadTvScheduleAddressDraft()", session, StringComparison.Ordinal);
        Assert.Contains("SaveTvScheduleAddressDraft(draft)", session, StringComparison.Ordinal);

        var tv = Source("MainWindow.TvSchedule.cs").Masked;
        Assert.Equal(2, Regex.Matches(tv, @"SaveTvScheduleAddressDraft\(null\)").Count);
    }

    [Fact]
    public void S20_6_StandardSettingsApplyAudioVolumeAndOpenPlayerVolumeWithoutRePersisting()
    {
        var standard = Source("MainWindow.StandardSettings.cs").Masked;
        Assert.Contains("after.AudioVolume != before.AudioVolume", standard, StringComparison.Ordinal);
        Assert.Contains("AudioVolumeSlider.Value = after.AudioVolume;", standard, StringComparison.Ordinal);
        Assert.Contains("_suppressAudioVolumeSave = true;", standard, StringComparison.Ordinal);
        Assert.Contains("after.VideoVolume != before.VideoVolume || after.VideoMuted != before.VideoMuted", standard, StringComparison.Ordinal);
        Assert.Contains("player.ApplyVolumeFromCommand(after.VideoVolume, after.VideoMuted, persist: false);", standard, StringComparison.Ordinal);

        var player = Source("PlayerWindow.Commands.cs").Masked;
        Assert.Contains("internal void ApplyVolumeFromCommand(int level, bool muted, bool persist = true)", player, StringComparison.Ordinal);
        Assert.Contains("_suppressVolumeSave = true;", player, StringComparison.Ordinal);
    }
}
