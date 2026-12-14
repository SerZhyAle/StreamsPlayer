using System.Globalization;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

internal static class RemoteControlText
{
    internal static string ClassName(string risk) => LocalizationService.Get(risk switch
    {
        RemoteRiskClass.ReadsUserData => "RemoteClassReadsUserData",
        RemoteRiskClass.WritesUserData => "RemoteClassWritesUserData",
        RemoteRiskClass.LeavesMachine => "RemoteClassLeavesMachine",
        RemoteRiskClass.DevicePower => "RemoteClassDevicePower",
#if !STORE_BUILD
        RemoteRiskClass.RunsCode => "RemoteClassRunsCode",
#endif
        _ => "RemoteClassSafe"
    });

    /// <summary>
    /// STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.17/0.20): controller-side confirmation risk line without "this device".
    /// </summary>
    internal static string ControllerClassName(string risk) => LocalizationService.Get(risk switch
    {
        RemoteRiskClass.ReadsUserData => "RemoteClassReadsUserData",
        RemoteRiskClass.WritesUserData => "RemoteClassWritesUserData",
        RemoteRiskClass.LeavesMachine => "RemoteSendClassLeavesMachine",
        RemoteRiskClass.DevicePower => "RemoteSendClassDevicePower",
#if !STORE_BUILD
        RemoteRiskClass.RunsCode => "RemoteSendClassRunsCode",
#endif
        _ => "RemoteClassSafe"
    });

    /// <summary>C2 group heading in <c>WINDOW.md</c> section 4/6; the Program group uses the target's program name.</summary>
    internal static string GroupTitle(RemotePanelGroup group, string targetProgramName) => group switch
    {
        RemotePanelGroup.Sound => LocalizationService.Get("RemoteGroupSound"),
        RemotePanelGroup.Screen => LocalizationService.Get("RemoteGroupScreen"),
        RemotePanelGroup.Power => LocalizationService.Get("RemoteGroupPower"),
        RemotePanelGroup.Find => LocalizationService.Get("RemoteGroupFind"),
        RemotePanelGroup.Program => string.IsNullOrWhiteSpace(targetProgramName)
            ? LocalizationService.Get("ProductName")
            : targetProgramName,
        RemotePanelGroup.Broadcasts => LocalizationService.Get("RemoteGroupBroadcasts"),
        RemotePanelGroup.Shares => LocalizationService.Get("RemoteGroupShares"),
        RemotePanelGroup.Schedule => LocalizationService.Get("RemoteGroupSchedule"),
        RemotePanelGroup.Terminal => LocalizationService.Get("RemoteGroupTerminal"),
        _ => string.Empty
    };

    /// <summary>
    /// C2 caption for a command button: standardized <c>WINDOW.md</c> section 6 caption, else target <c>remote.title</c>,
    /// else the single-line first sentence of <c>summary</c> (never the controller's own local summary or raw verb name).
    /// </summary>
    internal static string VerbCaption(AppCommandEntry entry)
    {
        var standardizedKey = entry.Name switch
        {
            "device screen-off" => "RemoteDoScreenOff",
            "device keep-awake" => "RemoteDoKeepAwake",
            "device flashlight" => "RemoteDoFlashlight",
            "device power-cancel" => "RemoteDoPowerCancel",
            "device lock" => "RemoteDoLock",
            "device sleep" => "RemoteDoSleep",
            "device hibernate" => "RemoteDoHibernate",
            "device restart" => "RemoteDoRestart",
            "device shutdown" => "RemoteDoShutdown",
            "device ring" => "RemoteDoRing",
            "device notify" => "RemoteDoNotify",
            "device screenshot" => "RemoteDoScreenshot",
            "device dnd-set" => "RemoteDoDnd",
            "show" => "RemoteDoShow",
            "quit" => "RemoteDoQuit",
            "broadcast list" or "share list" or "schedule list" => "RemoteDoListShow",
            "broadcast stop" => "RemoteDoBroadcastStop",
            "share add" => "RemoteDoShareAdd",
            "share remove" => "RemoteDoShareRemove",
            "schedule history" => "RemoteDoScheduleHistory",
            "schedule add" => "RemoteDoScheduleAdd",
            "schedule run" => "RemoteDoScheduleRun",
            "schedule remove" => "RemoteDoScheduleRemove",
            "resource list" => "RemoteDoResourceList",
#if !STORE_BUILD
            RemoteExec.Verb => "RemoteDoExec",
#endif
            "device volume-set" => "RemoteDoVolume",
            "device brightness-set" => "RemoteDoBrightness",
            "device media-control" => "RemoteDoMediaPause",
            _ => null
        };
        if (standardizedKey is not null)
        {
            return LocalizationService.Get(standardizedKey);
        }

        if (!string.IsNullOrWhiteSpace(entry.Remote?.Title))
        {
            return entry.Remote.Title.Trim();
        }

        var fallback = RemoteControlPanelModel.FirstSentence(entry.Summary);
        return fallback.Length > 0 ? fallback : entry.Name;
    }

    /// <summary>C2 plain-word field label: section 6 table, else target <c>arg.title</c>, else humanized name without <c>--</c>.</summary>
    internal static string ArgCaption(AppCommandArgument argument)
    {
        var standardizedKey = argument.Name switch
        {
            "title" => "RemoteArgTitle",
            "text" => "RemoteArgText",
            "minutes" => "RemoteArgMinutes",
            "seconds" => "RemoteArgSeconds",
            "delay-seconds" => "RemoteArgDelaySeconds",
            "folder" => "RemoteArgFolder",
            "for" => "RemoteArgFor",
            "command" => "RemoteArgCommand",
            _ => null
        };
        if (standardizedKey is not null)
        {
            return LocalizationService.Get(standardizedKey);
        }

        if (!string.IsNullOrWhiteSpace(argument.Title))
        {
            return argument.Title.Trim();
        }

        var words = argument.Name.Replace('-', ' ').Trim();
        return words.Length == 0 ? argument.Name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    /// <summary>Target-side <c>remote.title</c> localized for <c>commands --lang</c>.</summary>
    internal static string? TargetTitle(AppLanguage language, string verb)
    {
        var key = verb switch
        {
            "play" => "RemoteTitlePlay",
            "playback stop" => "RemoteTitlePlaybackStop",
            "playback pause" => "RemoteTitlePlaybackPause",
            "playback resume" => "RemoteTitlePlaybackResume",
            "playback toggle" => "RemoteTitlePlaybackToggle",
            "playback next" => "RemoteTitlePlaybackNext",
            "playback previous" => "RemoteTitlePlaybackPrevious",
            "volume set" => "RemoteTitleVolumeSet",
            "broadcast start" => "RemoteTitleBroadcastStart",
            "open file" => "RemoteTitleOpenFile",
            "window set" => "RemoteTitleWindowSet",
            "window full-screen" => "RemoteTitleWindowFullScreen",
            _ => null
        };
        return key is null ? null : LocalizationService.GetForLanguage(language, key);
    }

    /// <summary>Target-side argument <c>title</c> localized for <c>commands --lang</c>.</summary>
    internal static string? TargetArgTitle(AppLanguage language, string verb, string argName)
    {
        var key = (verb, argName) switch
        {
            (_, "title") => "RemoteArgTitle",
            (_, "text") => "RemoteArgText",
            (_, "minutes") => "RemoteArgMinutes",
            (_, "seconds") => "RemoteArgSeconds",
            (_, "delay-seconds") => "RemoteArgDelaySeconds",
            (_, "folder") => "RemoteArgFolder",
            (_, "for") => "RemoteArgFor",
            (_, "command") => "RemoteArgCommand",
            ("play" or "playback stop", "id") => "RemoteArgChannelId",
            ("window set" or "window full-screen", "id") => "RemoteArgWindowId",
            (_, "url") => "RemoteArgStreamUrl",
            (_, "background") => "RemoteArgBackground",
            (_, "all") => "RemoteArgStopAll",
            (_, "level") => "RemoteArgLevel",
            (_, "target") => "RemoteArgTarget",
            (_, "source") => "RemoteArgSource",
            (_, "path") => "RemoteArgFilePath",
            (_, "state") => "RemoteArgWindowState",
            (_, "enabled") when verb == "window full-screen" => "RemoteArgFullScreen",
            (_, "enabled") when verb == "device keep-awake" => "RemoteDoKeepAwake",
            (_, "sound") => "RemoteArgSound",
            (_, "timeout") => "RemoteArgTimeout",
            (_, "stop") => "RemoteArgStopRinging",
            (_, "mute") => "RemoteDoMute",
            _ => null
        };
        return key is null ? null : LocalizationService.GetForLanguage(language, key);
    }

    /// <summary>Formats the C1 auto-probed state line under the device picker.</summary>
    internal static string FormatDeviceState(RemoteDeviceStateInfo info) =>
        RemoteControlPanelModel.FormatDeviceState(info, GetStateLabel, FormatStateValue);

    private static string GetStateLabel(string key) => key switch
    {
        "RemoteStateRunning" => LocalizationService.Get("RemoteStateRunning"),
        "RemoteStateLocked" => LocalizationService.Get("RemoteStateLocked"),
        "RemoteStateScreenOn" => LocalizationService.Get("RemoteStateScreenOn"),
        "RemoteStateScreenOff" => LocalizationService.Get("RemoteStateScreenOff"),
        "RemoteStateMuted" => LocalizationService.Get("RemoteStateMuted"),
        _ => LocalizationService.Get(key)
    };

    private static string FormatStateValue(string key, object[] args) => key switch
    {
        "RemoteStateConnectedTo" => LocalizationService.Format("RemoteStateConnectedTo", args[0]),
        "RemoteStateBattery" => LocalizationService.Format("RemoteStateBattery", args[0]),
        "RemoteStateVolume" => LocalizationService.Format("RemoteStateVolume", args[0]),
        _ => LocalizationService.Format(key, args)
    };

    /// <summary>Controller refusal message in the words of <c>DEVICE-EXCHANGE</c> item GE (never raw <c>answer.Message</c>).</summary>
    internal static string Refusal(string? reason) => LocalizationService.Get(reason switch
    {
        "unavailable" => "RemoteRefusalUnavailable",
        "unsupported" => "RemoteRefusalUnsupported",
        "not-permitted" => "RemoteRefusalNotPermitted",
        "declined" => "RemoteRefusalDeclined",
        "expired" => "RemoteRefusalExpired",
        _ => "RemoteRefusalTimeout"
    });

    internal static string Program(string? product) => product switch
    {
        "fms-android" => "Fast Media Sorter & Organizer for Android",
        "fms-wear" => "Fast Media Sorter for Wear OS",
        "fms-windows" => "Fast Media Sorter & Sharing for Windows",
        "fms-web" => "FastMediaSorter for Web",
        "streamsplayer-windows" => "STREAMS Player for Windows",
        "streamsplayer-android" => "STREAMS Player for Android",
        "streamsplayer-wear" => "STREAMS Player for Wear OS",
        "cyrflip-windows" => "CyrFlip",
        _ => product ?? string.Empty
    };

    internal static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    internal static string Title(RemoteConsentQuestion question) =>
        LocalizationService.Format("RemotePromptTitle",
            string.IsNullOrWhiteSpace(question.DeviceName)
                ? LocalizationService.Get("RemoteUnknownDevice")
                : VisibleText.Escape(question.DeviceName),
            LocalizationService.Get("ProductName"));

    /// <summary>
    /// The verb's summary and its arguments, every hidden character written out. A terminal command is shown apart
    /// (<see cref="TerminalText(RemoteConsentQuestion)"/>).
    /// </summary>
    internal static string Command(RemoteConsentQuestion question)
    {
        var lines = new List<string> { Summary(question.Command) };
        for (var index = 0; index < question.Words.Count; index += 2)
        {
            var name = question.Words[index];
            if (IsTerminalText(question.Command, name[2..]))
            {
                continue;
            }

            var sensitive = question.Command.FindArgument(name[2..])?.Sensitive == true;
            lines.Add(sensitive ? name : $"{name} {VisibleText.Escape(question.Words[index + 1])}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// STRWIN-0342: the command another device asks this PC to run, as it would run, with every hidden character written
    /// out; null for any other verb.
    /// </summary>
    internal static string? TerminalText(RemoteConsentQuestion question)
    {
        for (var index = 0; index < question.Words.Count; index += 2)
        {
            if (IsTerminalText(question.Command, question.Words[index][2..]))
            {
                return VisibleText.Escape(question.Words[index + 1]);
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="option"/> is the command text of the terminal verb; never in the Store build.</summary>
    internal static bool IsTerminalText(AppCommandEntry command, string option) =>
#if !STORE_BUILD
        command.Name == RemoteExec.Verb && option == RemoteExec.CommandOption;
#else
        false;
#endif

    // REMOTE-CONTROL WINDOW section 6: the manifest's English summary is the fallback for a verb with no translation.
    internal static string Summary(AppCommandEntry command) => Summary(command.Name, command.Summary);

    internal static string Summary(string verb, string fallback)
    {
        if (string.IsNullOrWhiteSpace(verb))
        {
            return fallback;
        }

        var key = "RemoteSummary" + string.Concat(verb
            .Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
        var text = LocalizationService.Get(key);
        return text == key ? fallback : text;
    }

    internal static string Kind(RemoteConsentQuestion question) =>
        LocalizationService.Format("RemotePromptKind", ClassName(question.Command.Risk));

    internal static string Countdown(RemoteConsentQuestion question) =>
        LocalizationService.Format("RemotePromptCountdown", question.SecondsLeft);

    internal static string Outcome(string outcome) => LocalizationService.Get(outcome switch
    {
        AppCommandStatus.Done => "RemoteOutcomeDone",
        AppCommandStatus.Accepted => "RemoteOutcomeAccepted",
        AppCommandStatus.Busy => "RemoteOutcomeBusy",
        RemoteCommandReason.Declined => "RemoteOutcomeDeclined",
        RemoteCommandReason.NotPermitted => "RemoteOutcomeNotPermitted",
        RemoteCommandReason.Expired => "RemoteOutcomeExpired",
        AppCommandReason.UnknownVerb => "RemoteOutcomeUnknownVerb",
        AppCommandReason.BadArgument => "RemoteOutcomeBadArgument",
        RemoteCommandLog.SealedFailed => "RemoteOutcomeSealedFailed",
        RemoteCommandLog.Repeated => "RemoteOutcomeRepeated",
        RemoteCommandReason.PowerCancelled => "RemoteOutcomePowerCancelled",
        "timeout" => "RemoteOutcomeTimeout",
        _ => "RemoteOutcomeFailed"
    });
}
