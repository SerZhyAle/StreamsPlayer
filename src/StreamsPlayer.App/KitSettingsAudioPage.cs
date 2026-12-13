using StreamsPlayer.Core;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0363: builds the Audio page on the <c>Sza.UiKit 0.6.0</c> settings shell
/// (asynchronously enumerated output device list and audio channel routing mode).
/// </summary>
internal static class KitSettingsAudioPage
{
    internal static SettingsPage Build(KitSettingsSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        return new SettingsPage
        {
            Groups =
            [
                KitSettingsSession.Group(
                    "audio.output",
                    LocalizationService.Get("AudioOutputDeviceLabel"),
                    session.AsyncChoiceRow(
                        "audio.output-device",
                        LocalizationService.Get("AudioOutputDeviceLabel"),
                        LocalizationService.Get("AudioOutputDeviceHint"),
                        () => BuildAudioDeviceChoices(session),
                        () => ReadAudioOutputDevice(session),
                        value => ApplyAudioOutputDeviceAsync(session, value),
                        helpAnchor: "e-audio-device",
                        enabledWhen: () => session.AudioDevicesLoaded && !session.IsVideoComponentsInstalling)),
                KitSettingsSession.Group(
                    "audio.channels",
                    LocalizationService.Get("AudioChannelModeLabel"),
                    session.AsyncChoiceRow(
                        "audio.channel-mode",
                        LocalizationService.Get("AudioChannelModeLabel"),
                        LocalizationService.Get("AudioChannelModeHint"),
                        BuildAudioChannelChoices,
                        () => session.State.AudioChannelMode.ToString(),
                        value => ApplyAudioChannelModeAsync(session, value),
                        helpAnchor: "e-audio-channels",
                        enabledWhen: () => !session.IsVideoComponentsInstalling))
            ]
        };
    }

    private static ChoiceItem[] BuildAudioDeviceChoices(KitSettingsSession session)
    {
        var devices = session.AudioDevices;
        var items = new ChoiceItem[devices.Count + 1];
        items[0] = new ChoiceItem(string.Empty, LocalizationService.Get("AudioDeviceDefault"));
        for (var i = 0; i < devices.Count; i++)
        {
            items[i + 1] = new ChoiceItem(devices[i].Value, devices[i].Label);
        }

        return items;
    }

    private static string ReadAudioOutputDevice(KitSettingsSession session)
    {
        var current = session.State.AudioOutputDevice ?? string.Empty;
        if (string.IsNullOrEmpty(current))
        {
            return string.Empty;
        }

        foreach (var device in session.AudioDevices)
        {
            if (string.Equals(device.Value, current, StringComparison.Ordinal))
            {
                return current;
            }
        }

        return string.Empty;
    }

    private static ChoiceItem[] BuildAudioChannelChoices() =>
    [
        new(nameof(AudioChannelMode.Stereo), LocalizationService.Get("AudioChannelStereo")),
        new(nameof(AudioChannelMode.Left), LocalizationService.Get("AudioChannelLeft")),
        new(nameof(AudioChannelMode.Right), LocalizationService.Get("AudioChannelRight")),
        new(nameof(AudioChannelMode.ReverseStereo), LocalizationService.Get("AudioChannelReverseStereo")),
        new(nameof(AudioChannelMode.DolbySurround), LocalizationService.Get("AudioChannelDolby"))
    ];

    private static async Task ApplyAudioOutputDeviceAsync(KitSettingsSession session, string value)
    {
        var deviceId = string.IsNullOrEmpty(value) ? null : value;
        await session.MainWindow.ApplyAudioOutputDeviceFromSettingsAsync(deviceId);
    }

    private static async Task ApplyAudioChannelModeAsync(KitSettingsSession session, string value)
    {
        if (Enum.TryParse<AudioChannelMode>(value, out var channelMode) && Enum.IsDefined(channelMode))
        {
            await session.MainWindow.ApplyAudioChannelModeFromSettingsAsync(channelMode);
        }
    }
}
