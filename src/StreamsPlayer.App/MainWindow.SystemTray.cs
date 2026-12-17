using System.Globalization;
using System.Windows;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0398: optional Windows notification-area (system tray) icon, minimize-to-tray lifecycle,
/// background radio controls, and reliable multi-monitor restore.
/// </summary>
public partial class MainWindow
{
    private const uint TrayCmdToggleRadio = 1;
    private const uint TrayCmdPreviousStation = 2;
    private const uint TrayCmdNextStation = 3;
    private const uint TrayCmdRandomStation = 4;
    private const uint TrayCmdToggleMute = 5;
    private const uint TrayCmdShowCatalog = 6;
    private const uint TrayCmdQuit = 7;
    private const uint TrayCmdSleepCancel = 8;
    private const uint TrayCmdSleepPresetBase = 100;

    private SystemTrayIcon? _trayIcon;
    private bool _hiddenToTray;
    private WindowState _windowStateBeforeTray = WindowState.Normal;
    private bool _audioMuted;

    /// <summary>
    /// True whenever the catalog window is deliberately out of sight (collapsed to the compact panel or
    /// minimized to the notification area), so background failures and post-await offers do not interrupt
    /// other work with modal pop-ups.
    /// </summary>
    private bool IsCatalogHidden => IsCompact || _hiddenToTray;

    private int EffectiveAudioVolume(int volume) => _audioMuted ? 0 : volume;

    private void ApplyMinimizeToTraySetting()
    {
        if (_shuttingDown)
        {
            return;
        }

        if (_state.MinimizeToTray)
        {
            EnsureTrayIcon();
        }
        else
        {
            if (_hiddenToTray)
            {
                RestoreFromTray();
            }

            DisposeTrayIcon();
        }
    }

    private void EnsureTrayIcon()
    {
        if (_shuttingDown || !_state.MinimizeToTray)
        {
            return;
        }

        if (_trayIcon is { IsActive: true })
        {
            UpdateTrayTooltip();
            return;
        }

        DisposeTrayIcon();
        var icon = new SystemTrayIcon(
            BuildTrayMenu,
            HandleTrayCommand,
            OnTrayActivated,
            (tag, fields) => _log.Event(tag, fields));
        if (!icon.TryShow(FormatTrayTooltip()))
        {
            icon.Dispose();
            return;
        }

        _trayIcon = icon;
    }

    /// <summary>
    /// Removes the tray icon immediately. Safe to call repeatedly and from fatal-termination cleanup.
    /// </summary>
    internal void DisposeTrayIcon()
    {
        var icon = Interlocked.Exchange(ref _trayIcon, null);
        icon?.Dispose();
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (_shuttingDown)
        {
            return;
        }

        if (WindowState != WindowState.Minimized)
        {
            _windowStateBeforeTray = WindowState;
            return;
        }

        if (_state.MinimizeToTray && !IsCompact && !_hiddenToTray && _trayIcon is { IsActive: true })
        {
            HideToTray();
        }
    }

    private void HideToTray()
    {
        _hiddenToTray = true;
        Hide();
        ShowInTaskbar = false;
        UpdateTrayTooltip();
        _log.Event("TRAY", "state=hidden");
    }

    private void RestoreFromTray()
    {
        if (_shuttingDown || !_hiddenToTray)
        {
            return;
        }

        _hiddenToTray = false;
        ShowInTaskbar = true;
        Show();
        UnminimizeCatalog();
        EnsureCatalogOnActiveDisplay();
        _log.Event("TRAY", "state=restored");
        if (_dialogsAwaitingCatalog.Count > 0)
        {
            HandlerBoundary.Run(nameof(ShowDeferredDialogsAsync), ShowDeferredDialogsAsync);
        }
    }

    /// <summary>Brings a minimized catalog back to the state it had, before the caller re-fits it.</summary>
    /// <remarks>
    /// STRWIN-0446: assigned, never posted. SystemCommands.RestoreWindow only queues the restore, so
    /// <see cref="EnsureCatalogOnActiveDisplay"/> right after it still read Minimized and skipped the re-fit.
    /// </remarks>
    private void UnminimizeCatalog()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _windowStateBeforeTray == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        }
    }

    private void EnsureCatalogOnActiveDisplay()
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        var current = MonitorWorkArea.Placement(this);
        if (double.IsNaN(current.Left) || double.IsNaN(current.Top) || current.Width <= 0 || current.Height <= 0)
        {
            return;
        }

        var workArea = MonitorWorkArea.Around(current, this);
        var fit = ScreenPlacement.Fit(current, workArea, MinWidth, MinHeight);
        Left = fit.Left;
        Top = fit.Top;
        Width = fit.Width;
        Height = fit.Height;
    }

    private void OnTrayActivated()
    {
        if (_shuttingDown)
        {
            return;
        }

        BringApplicationToFront();
    }

    private void ShowCatalogFromTray()
    {
        if (_shuttingDown)
        {
            return;
        }

        if (IsCompact)
        {
            ExpandFromCompactPanel();
            EnsureCatalogOnActiveDisplay();
            ForegroundActivation.Bring(this);
            return;
        }

        BringApplicationToFront();
    }

    private void QuitFromTray()
    {
        if (_shuttingDown)
        {
            return;
        }

        DisposeTrayIcon();
        Close();
    }

    private void UpdateTrayTooltip()
    {
        if (_trayIcon is not { IsActive: true } icon)
        {
            return;
        }

        icon.SetTooltip(FormatTrayTooltip());
    }

    private string FormatTrayTooltip()
    {
        var stopped = LocalizationService.Format("TrayTooltipStopped", LocalizationService.Get("ProductName"));
        if (_playingAudio is not { } playing)
        {
            return TrayRadioTooltip.Format(stopped, stationTitle: null, trackTitle: null);
        }

        if (_nowPlayingResourceKey is "ConnectingAudio" or "ReconnectingAudioAttempt")
        {
            return TrayRadioTooltip.Format(stopped, stationTitle: null, trackTitle: null, statusOverride: NowPlayingText.Text);
        }

        return TrayRadioTooltip.Format(stopped, playing.DisplayTitle, _currentTrackText);
    }

    private TrayMenuSpec BuildTrayMenu()
    {
        var playing = _playingAudio is not null;
        var hasStation = playing || PausedAudioChannel is not null;
        var (canPrevious, canNext) = AudioNavAvailability();

        var sleepItems = new List<TrayMenuItem>();
        if (_sleepDeadline is { } deadline)
        {
            var activeLabel = LocalizationService.Format(
                "SleepTimerActiveTip",
                deadline.LocalDateTime.ToString("t", CultureInfo.CurrentUICulture));
            sleepItems.Add(new TrayMenuItem(0, activeLabel, IsEnabled: false));
            sleepItems.Add(new TrayMenuItem(0, string.Empty, IsSeparator: true));
        }

        for (var i = 0; i < SleepTimerPlan.PresetMinutes.Count; i++)
        {
            var minutes = SleepTimerPlan.PresetMinutes[i];
            sleepItems.Add(new TrayMenuItem(
                TrayCmdSleepPresetBase + (uint)i,
                LocalizationService.Format("SleepTimerMinutes", minutes)));
        }

        if (_sleepDeadline is not null)
        {
            sleepItems.Add(new TrayMenuItem(0, string.Empty, IsSeparator: true));
            sleepItems.Add(new TrayMenuItem(TrayCmdSleepCancel, LocalizationService.Get("SleepTimerCancel")));
        }

        var items = new List<TrayMenuItem>
        {
            new(
                TrayCmdToggleRadio,
                LocalizationService.Get(playing ? "TrayMenuStopRadio" : "TrayMenuResumeRadio"),
                IsEnabled: hasStation),
            new(
                TrayCmdPreviousStation,
                LocalizationService.Get("PrevStationTip"),
                IsEnabled: hasStation && canPrevious),
            new(
                TrayCmdNextStation,
                LocalizationService.Get("NextStationTip"),
                IsEnabled: hasStation && canNext),
            new(
                TrayCmdRandomStation,
                LocalizationService.Get("RandomStation"),
                IsEnabled: !_busy && !_shuttingDown),
            new(0, string.Empty, IsSeparator: true),
            new(
                TrayCmdToggleMute,
                LocalizationService.Get("Mute"),
                IsEnabled: !_shuttingDown,
                IsChecked: _audioMuted),
            new(
                0,
                LocalizationService.Get("SleepTimer"),
                IsEnabled: (hasStation || _sleepDeadline is not null) && !_shuttingDown,
                SubItems: sleepItems),
            new(0, string.Empty, IsSeparator: true),
            new(
                TrayCmdShowCatalog,
                LocalizationService.Get("TrayMenuShowCatalog"),
                IsEnabled: !_shuttingDown,
                IsDefault: true),
            new(
                TrayCmdQuit,
                LocalizationService.Get("TrayMenuQuit"),
                IsEnabled: !_shuttingDown)
        };

        var rtl = InterfaceLanguages.For(LocalizationService.CurrentLanguage).RightToLeft;
        return new TrayMenuSpec(items, rtl);
    }

    private void HandleTrayCommand(uint commandId)
    {
        if (_shuttingDown)
        {
            return;
        }

        switch (commandId)
        {
            case TrayCmdToggleRadio:
                ToggleAudioTransport();
                break;
            case TrayCmdPreviousStation:
                NavigateAudio(forward: false);
                break;
            case TrayCmdNextStation:
                NavigateAudio(forward: true);
                break;
            case TrayCmdRandomStation:
                HandlerBoundary.Run("TrayMenu.RandomStation", () => StartRandomStationHuntAsync());
                break;
            case TrayCmdToggleMute:
                ToggleAudioMute();
                break;
            case TrayCmdShowCatalog:
                ShowCatalogFromTray();
                break;
            case TrayCmdQuit:
                QuitFromTray();
                break;
            case TrayCmdSleepCancel:
                CancelSleepTimer(announce: true);
                break;
            default:
                if (commandId >= TrayCmdSleepPresetBase)
                {
                    var index = (int)(commandId - TrayCmdSleepPresetBase);
                    if (index >= 0 && index < SleepTimerPlan.PresetMinutes.Count &&
                        SleepTimerPlan.FromDuration(DateTimeOffset.Now, TimeSpan.FromMinutes(SleepTimerPlan.PresetMinutes[index])) is { } deadline)
                    {
                        StartSleepTimer(deadline);
                    }
                }

                break;
        }
    }

    private void ToggleAudioMute()
    {
        _audioMuted = !_audioMuted;
        ApplyEffectiveAudioVolume();
        _log.Event("TRAY", $"mute={_audioMuted}");
    }

    private void ApplyEffectiveAudioVolume()
    {
        var volume = (int)Math.Round(AudioVolumeSlider.Value);
        var effective = EffectiveAudioVolume(volume);
        _standardAudioPlayback.SetVolume(effective);
        _fastMediaSorterAudioPlayback?.SetVolume(effective);
    }
}
