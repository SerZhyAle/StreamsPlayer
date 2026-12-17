using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0401: video picture controls (aspect ratio / fill, live deinterlace where supported, per-channel
/// local preference memory with quick reset) and the optional non-blocking corner Stream stats overlay.
/// </summary>
public partial class PlayerWindow
{
    private readonly Task<VideoPictureSettings>? _pictureRecall;
    private VideoPictureSettings _pictureSettings = VideoPictureSettings.Default;
    private bool _statsOverlayVisible;

    private async Task ApplyRememberedPictureAsync()
    {
        if (_pictureRecall is null)
        {
            return;
        }

        _pictureSettings = await _pictureRecall;
        if (_closing)
        {
            return;
        }

        ApplyPictureToBackend(_backend);
    }

    private void ApplyPictureToBackend(IVideoBackend backend)
    {
        backend.AspectMode = _pictureSettings.AspectMode;
        // STRWIN-0417 (S18-2): handed over even before the engine can switch - both callers run before the media is
        // opened, and the engine keeps the mode until it has a processor to apply it to.
        backend.DeinterlaceMode = _pictureSettings.DeinterlaceMode;
    }

    private void SetAspectMode(VideoAspectMode mode, bool showFeedback)
    {
        if (_closing)
        {
            return;
        }

        _pictureSettings = _pictureSettings with { AspectMode = mode };
        _backend.AspectMode = mode;
        _log.Event("PICTURE ASPECT", $"mode={mode}", $"engine={_backend.EngineName}", $"url={_channel.Url}");
        SavePicturePreferences();
        if (showFeedback)
        {
            ShowFrameToast(LocalizationService.Format("PlayerAspectChanged", AspectModeLabel(mode)));
        }
    }

    private void SetDeinterlaceMode(VideoDeinterlaceMode mode, bool showFeedback)
    {
        if (_closing)
        {
            return;
        }

        if (!_backend.CanSwitchDeinterlaceLive)
        {
            if (showFeedback)
            {
                ShowFrameToast(LocalizationService.Get("PlayerDeinterlaceUnavailable"));
            }

            return;
        }

        _pictureSettings = _pictureSettings with { DeinterlaceMode = mode };
        _backend.DeinterlaceMode = mode;
        _log.Event("PICTURE DEINTERLACE", $"mode={mode}", $"engine={_backend.EngineName}", $"url={_channel.Url}");
        SavePicturePreferences();
        if (showFeedback)
        {
            ShowFrameToast(LocalizationService.Format("PlayerDeinterlaceChanged", DeinterlaceModeLabel(mode)));
        }
    }

    private void ResetPictureSettings()
    {
        if (_closing)
        {
            return;
        }

        _pictureSettings = VideoPictureSettings.Default;
        ApplyPictureToBackend(_backend);
        _log.Event("PICTURE RESET", $"engine={_backend.EngineName}", $"url={_channel.Url}");
        SavePicturePreferences();
        ShowFrameToast(LocalizationService.Get("PlayerPictureResetDone"));
    }

    private void CycleAspectRatio() =>
        SetAspectMode(VideoPicturePreferences.CycleAspect(_pictureSettings.AspectMode), showFeedback: true);

    private void ToggleDeinterlace()
    {
        if (!_backend.CanSwitchDeinterlaceLive)
        {
            ShowFrameToast(LocalizationService.Get("PlayerDeinterlaceUnavailable"));
            return;
        }

        SetDeinterlaceMode(VideoPicturePreferences.ToggleDeinterlace(_pictureSettings.DeinterlaceMode), showFeedback: true);
    }

    private void ToggleStreamStats()
    {
        if (_closing)
        {
            return;
        }

        _statsOverlayVisible = !_statsOverlayVisible;
        StatsOverlay.Visibility = _statsOverlayVisible ? Visibility.Visible : Visibility.Collapsed;
        if (_statsOverlayVisible)
        {
            UpdateStatsOverlay();
        }
    }

    private void UpdateStatsOverlay()
    {
        if (!_statsOverlayVisible || _closing)
        {
            return;
        }

        var snapshot = _sleepTimerStopped || _failureShown ? null : _backend.ReadLiveStats();
        int? bufferPercent = _sleepTimerStopped || _failureShown
            ? null
            : Math.Clamp((int)Math.Round(BufferProgress.Value), 0, 100);
        var view = StreamStatsFormatter.Format(
            snapshot,
            _health.Evaluate(HealthNow),
            bufferPercent,
            LocalizationService.Get);

        StatsResolutionValue.Text = view.Resolution;
        StatsFrameRateValue.Text = view.FrameRate;
        StatsCodecValue.Text = view.Codec;
        StatsBitrateValue.Text = view.Bitrate;
        StatsBufferValue.Text = view.Buffer;
        StatsSignalValue.Text = view.Signal;
        StatsDroppedValue.Text = view.DroppedFrames;
    }

    private void RefreshStatsOverlayLocalization()
    {
        if (_statsOverlayVisible)
        {
            UpdateStatsOverlay();
        }
    }

    private MenuItem BuildAspectRatioMenu()
    {
        var parent = new MenuItem { Header = LocalizationService.Get("PlayerAspectRatio") };
        AddAspectOption(parent, VideoAspectMode.Default);
        AddAspectOption(parent, VideoAspectMode.Ratio16x9);
        AddAspectOption(parent, VideoAspectMode.Ratio4x3);
        AddAspectOption(parent, VideoAspectMode.Fill);

        if (!_pictureSettings.IsDefault)
        {
            parent.Items.Add(new Separator());
            var reset = new MenuItem { Header = LocalizationService.Get("PlayerPictureReset") };
            reset.Click += (_, _) => ResetPictureSettings();
            parent.Items.Add(reset);
        }

        return parent;
    }

    private void AddAspectOption(MenuItem parent, VideoAspectMode mode)
    {
        var item = new MenuItem
        {
            Header = AspectModeLabel(mode),
            IsCheckable = true,
            IsChecked = _pictureSettings.AspectMode == mode
        };
        item.Click += (_, _) => SetAspectMode(mode, showFeedback: false);
        parent.Items.Add(item);
    }

    private MenuItem BuildDeinterlaceMenu()
    {
        var parent = new MenuItem { Header = LocalizationService.Get("PlayerDeinterlace") };
        if (!_backend.CanSwitchDeinterlaceLive)
        {
            parent.Items.Add(new MenuItem
            {
                Header = LocalizationService.Get("PlayerDeinterlaceUnavailable"),
                IsEnabled = false
            });
            return parent;
        }

        AddDeinterlaceOption(parent, VideoDeinterlaceMode.Auto);
        AddDeinterlaceOption(parent, VideoDeinterlaceMode.Off);
        return parent;
    }

    private void AddDeinterlaceOption(MenuItem parent, VideoDeinterlaceMode mode)
    {
        var item = new MenuItem
        {
            Header = DeinterlaceModeLabel(mode),
            IsCheckable = true,
            IsChecked = _pictureSettings.DeinterlaceMode == mode
        };
        item.Click += (_, _) => SetDeinterlaceMode(mode, showFeedback: false);
        parent.Items.Add(item);
    }

    private MenuItem BuildStreamStatsMenuItem()
    {
        var item = new MenuItem
        {
            Header = LocalizationService.Get("PlayerStreamStats"),
            IsCheckable = true,
            IsChecked = _statsOverlayVisible
        };
        item.Click += (_, _) => ToggleStreamStats();
        return item;
    }

    private void SavePicturePreferences()
    {
        var url = _openedUrl;
        var settings = _pictureSettings;
        _ = Task.Run(async () =>
        {
            var written = await VideoPicturePreferencesFile.RecordAsync(url, settings, DateTimeOffset.UtcNow);
            if (!written)
            {
                _log.Event("PICTURE PREFS", "ok=false", $"url={url}");
            }
        });
    }

    private static string AspectModeLabel(VideoAspectMode mode) => mode switch
    {
        VideoAspectMode.Ratio16x9 => LocalizationService.Get("PlayerAspect16x9"),
        VideoAspectMode.Ratio4x3 => LocalizationService.Get("PlayerAspect4x3"),
        VideoAspectMode.Fill => LocalizationService.Get("PlayerAspectFill"),
        _ => LocalizationService.Get("PlayerAspectDefault")
    };

    private static string DeinterlaceModeLabel(VideoDeinterlaceMode mode) => mode switch
    {
        VideoDeinterlaceMode.Off => LocalizationService.Get("PlayerDeinterlaceOff"),
        _ => LocalizationService.Get("PlayerDeinterlaceAuto")
    };
}
