using System.Windows;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

public partial class MainWindow
{
    public double GridTileWidth => _state.TileSize switch
    {
        StreamTileSize.VerySmall => 120,
        StreamTileSize.Small => 240,
        StreamTileSize.Large => 400,
        _ => 320
    };

    public double GridTileHeight => GridTileWidth * 9 / 16;
    public bool IsVerySmallTile => _state.TileSize == StreamTileSize.VerySmall;

    internal CatalogState State => _state;

    // release audit 26.1117.1644 (S4-1): set the moment the person turns the switch off, before the save is attempted, and cleared
    // only once the committed state agrees. PersistAsync ignores a failed write and leaves the state as it was.
    private bool _restrictedCommandsRevoked;

    // Counts the person's toggles of that switch, so a write that finishes late cannot clear a revocation a newer toggle has set.
    private int _restrictedCommandsRequest;

    /// <summary>The guard for commands above risk <c>safe</c>: the committed setting, unless the person has just turned it off.</summary>
    internal bool AcceptsRestrictedCommands => _state.AcceptsRestrictedCommands && !_restrictedCommandsRevoked;

    /// <summary>
    /// Deliberately not gated on <c>_preferencesLoaded</c> (SP-0050). The interface language moved in
    /// here from the header, and it has to stay reachable when the catalog load fails: on a failed load
    /// <see cref="PersistAsync"/> discards the write, but <c>LocalizationService.Apply</c> still runs, so
    /// the language changes for the session. That was the header button's behaviour and the ticket's
    /// first constraint requires keeping it.
    /// </summary>
    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        OpenSettings();

    internal void OpenSettings(int? initialPage = null, ExchangeConnectionString? exchangeConnection = null,
        bool focusExchangeSignIn = false)
    {
        try
        {
            KitSettingsShell.ShowModal(
                this,
                RunToolsActionAsync,
                () => _tvSchedule,
                initialPage,
                exchangeConnection,
                focusExchangeSignIn);
            if (_externalControlAfterSettings is { } showControllers)
            {
                _externalControlAfterSettings = null;
                HandlerBoundary.Run(nameof(OpenExternalControlAsync), () => OpenExternalControlAsync(showControllers));
            }

            if (_broadcastWindowAfterSettings)
            {
                _broadcastWindowAfterSettings = false;
                OpenBroadcastWindow();
            }
        }
        catch (Exception exception)
        {
            _broadcastWindowAfterSettings = false;
            _externalControlAfterSettings = null;
            HandlerBoundary.Report(nameof(OpenSettings), exception);
        }
    }

    // SP-0252: Settings is modal, so a window opened from it would stay unreachable until it closed. The link on the
    // Broadcasting page therefore closes Settings first and opens the broadcast window once it is gone.
    private bool _broadcastWindowAfterSettings;

    internal void RequestBroadcastWindowAfterSettings(Window settings)
    {
        _broadcastWindowAfterSettings = true;
        settings.Close();
        if (settings.IsVisible)
        {
            // The close was refused (an operation is running in Settings): nothing is opened later behind the person's back.
            _broadcastWindowAfterSettings = false;
        }
    }

    internal async Task ChangeLanguageFromSettingsAsync(AppLanguage language)
    {
        await PersistAsync(state => state with { Language = language });
        LocalizationService.Apply(language);
        RefreshLocalizedInterface();
    }

    internal async Task ApplyThemeFromSettingsAsync(AppTheme theme)
    {
        await PersistAsync(state => state with { Theme = theme });
        ThemeService.Apply(_state.Theme);
    }

    internal async Task ApplyTileSizeFromSettingsAsync(StreamTileSize tileSize)
    {
        var changed = tileSize != _state.TileSize;
        await PersistAsync(state => state with { TileSize = tileSize });
        if (changed)
        {
            OnTileSizeChanged();
        }
    }

    private void OnTileSizeChanged()
    {
        PropertyChanged?.Invoke(this, new(nameof(GridTileWidth)));
        PropertyChanged?.Invoke(this, new(nameof(GridTileHeight)));
        PropertyChanged?.Invoke(this, new(nameof(IsVerySmallTile)));
        _catalogColumns = 0;
        UpdateCatalogColumns();
    }

    internal async Task ApplyHideAdultContentFromSettingsAsync(bool hide)
    {
        var changed = hide != _state.HideAdultContent;
        await PersistAsync(state => state with { HideAdultContent = hide });
        if (changed)
        {
            PopulateFacets();
            ApplyFilter();
        }
    }

    internal async Task ApplyUpdatePreviewsFromSettingsAsync(bool update)
    {
        var changed = update != _state.UpdateStreamPreviews;
        await PersistAsync(state => state with { UpdateStreamPreviews = update });
        if (changed)
        {
            await ApplyPreviewPreferenceAsync();
        }
    }

    internal async Task ApplyAnimatedBackdropFromSettingsAsync(bool animated)
    {
        var changed = animated != _state.AnimatedBackdrop;
        await PersistAsync(state => state with { AnimatedBackdrop = animated });
        if (changed)
        {
            ApplyBackdrop();
        }
    }

    internal async Task ApplyMinimizeToTrayFromSettingsAsync(bool enabled)
    {
        await PersistAsync(state => state with { MinimizeToTray = enabled });
        ApplyMinimizeToTraySetting();
    }

    /// <summary>
    /// SP-0271, <c>APP-COMMANDS</c> rule 13: the person's one switch for commands above risk <c>safe</c>. Only this
    /// Settings row changes it; no command does.
    /// </summary>
    internal async Task ApplyAcceptsRestrictedCommandsFromSettingsAsync(bool accepts)
    {
        // Fail closed: turning the switch off is seen by a command that arrives during the write, and by one after a failed write.
        var request = ++_restrictedCommandsRequest;
        _restrictedCommandsRevoked = !accepts;
        await PersistAsync(state => state with { AcceptsRestrictedCommands = accepts });
        var saved = _state.AcceptsRestrictedCommands == accepts;
        if (saved && request == _restrictedCommandsRequest)
        {
            // Only the newest toggle may clear the revocation: an earlier write that lands while a later off-toggle is still
            // pending describes a state the person has already left (re-audit RA-B-1).
            _restrictedCommandsRevoked = false;
        }

        _log.Event("COMMANDS SETTING", $"accepts_restricted={AcceptsRestrictedCommands}", $"saved={saved}");
    }

    internal async Task ApplyKeepAwakeFromSettingsAsync(bool keepAwake)
    {
        await PersistAsync(state => state with { KeepAwakeDuringPlayback = keepAwake });
        WakeGuard.Enabled = _state.KeepAwakeDuringPlayback;
    }

    internal async Task ApplySystemMediaControlsFromSettingsAsync(bool smtc)
    {
        var changed = smtc != _state.SystemMediaControls;
        await PersistAsync(state => state with { SystemMediaControls = smtc });
        if (changed)
        {
            ApplySystemMediaControlsSetting();
        }
    }

    internal async Task ApplyResumePlaybackFromSettingsAsync(bool resume)
    {
        await PersistAsync(state => state with { ResumePlaybackOnStartup = resume });
    }

    internal async Task ClearResumeHistoryIfDisabledAsync()
    {
        if (!_state.ResumePlaybackOnStartup && _state.ResumeChannelIds.Count > 0)
        {
            await PersistAsync(state => state with { ResumeChannelIds = [] });
        }
    }

    internal async Task ApplyVideoBackendFromSettingsAsync(MediaBackend backend)
    {
        await PersistAsync(state => state with { VideoBackend = backend });
    }

    internal async Task ApplyAudioOutputDeviceFromSettingsAsync(string? deviceId)
    {
        var previous = _state.AudioOutputDevice;
        await PersistAsync(state => state with { AudioOutputDevice = deviceId });
        var committed = _state.AudioOutputDevice;
        if (!string.Equals(committed, previous, StringComparison.Ordinal))
        {
            _standardAudioPlayback.AudioOutputDevice = committed;
            if (_fastMediaSorterAudioPlayback is { } broadcast)
            {
                broadcast.AudioOutputDevice = committed;
            }

            foreach (var player in _playerWindows)
            {
                player.ApplyAudioOutputSettings(committed, _state.AudioChannelMode);
            }
        }
    }

    internal async Task ApplyAudioChannelModeFromSettingsAsync(AudioChannelMode channelMode)
    {
        var previous = _state.AudioChannelMode;
        await PersistAsync(state => state with { AudioChannelMode = channelMode });
        var committed = _state.AudioChannelMode;
        if (committed != previous)
        {
            _standardAudioPlayback.AudioChannelMode = committed;
            if (_fastMediaSorterAudioPlayback is { } broadcast)
            {
                broadcast.AudioChannelMode = committed;
            }

            foreach (var player in _playerWindows)
            {
                player.ApplyAudioOutputSettings(_state.AudioOutputDevice, committed);
            }
        }
    }

    internal async Task ApplyCaptureFolderFromSettingsAsync(CaptureKind kind, string? folder)
    {
        await PersistAsync(state => kind switch
        {
            CaptureKind.StreamVideo => state with { VideoRecordingFolder = folder, CaptureFoldersSchema = CaptureFolderChoices.CurrentSchema },
            CaptureKind.StreamAudio => state with { AudioRecordingFolder = folder, CaptureFoldersSchema = CaptureFolderChoices.CurrentSchema },
            CaptureKind.Screenshot => state with { ScreenshotFolder = folder, CaptureFoldersSchema = CaptureFolderChoices.CurrentSchema },
            _ => state with { FrameFolder = folder, CaptureFoldersSchema = CaptureFolderChoices.CurrentSchema }
        });
    }

    private async Task ApplyPreviewPreferenceAsync()
    {
        // The coordinator keeps running to show stored thumbnails; the toggle only changes whether blanks are captured.
        if (_previewCoordinator is null || !IsGridMode || !_windowActive)
        {
            return;
        }

        await StartPreviewsAsync();
        await QueueVisibleSafelyAsync(force: false);
    }
}
