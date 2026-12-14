using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0401: video player sleep timer. Uses the same absolute-deadline rules (<see cref="SleepTimerPlan"/>)
/// and presets as inline radio. Shows a subtle top-right remaining-time indicator and, on expiry, stops
/// playback cleanly while keeping the window open with a localized explanation notice.
/// </summary>
public partial class PlayerWindow
{
    private DateTimeOffset? _sleepDeadline;
    private DispatcherTimer? _sleepTicker;
    private bool _sleepTimerStopped;

    private MenuItem BuildSleepTimerMenuItem(ContextMenu ownerMenu)
    {
        var header = _sleepDeadline is { } deadline
            ? LocalizationService.Format(
                "PlayerSleepTimerMenuActive",
                SleepTimerPlan.FormatRemaining(SleepTimerPlan.Remaining(DateTimeOffset.Now, deadline)))
            : LocalizationService.Get("SleepTimer");

        var parent = new MenuItem { Header = header };
        SleepTimerMenuBuilder.Populate(
            parent.Items,
            isActive: _sleepDeadline is not null,
            onSet: StartSleepTimer,
            onInvalidTime: () => ShowFrameToast(LocalizationService.Get("SleepTimerInvalidTime")),
            onCancel: () => CancelSleepTimer(announce: true),
            closeMenu: () => ownerMenu.IsOpen = false);
        return parent;
    }

    private void StartSleepTimer(DateTimeOffset deadline)
    {
        if (_closing)
        {
            return;
        }

        _sleepDeadline = deadline;
        _sleepTicker ??= CreateSleepTicker();
        _sleepTicker.Start();
        UpdateSleepTimerBadge();
        _log.Event("SLEEP TIMER SET", $"deadline={deadline:HH:mm}", $"url={_channel.Url}");
        ShowFrameToast(LocalizationService.Format(
            "SleepTimerSet",
            deadline.LocalDateTime.ToString("t", CultureInfo.CurrentUICulture)));
    }

    private void CancelSleepTimer(bool announce)
    {
        var wasSet = _sleepDeadline is not null;
        _sleepDeadline = null;
        _sleepTicker?.Stop();
        UpdateSleepTimerBadge();
        if (announce && wasSet && !_closing)
        {
            _log.Event("SLEEP TIMER CANCEL", $"url={_channel.Url}");
            ShowFrameToast(LocalizationService.Get("SleepTimerCancelled"));
        }
    }

    private void StopSleepTicker()
    {
        _sleepTicker?.Stop();
        if (_sleepTicker is not null)
        {
            _sleepTicker.Tick -= SleepTicker_Tick;
        }
    }

    private DispatcherTimer CreateSleepTicker()
    {
        var ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        ticker.Tick += SleepTicker_Tick;
        return ticker;
    }

    private void SleepTicker_Tick(object? sender, EventArgs e)
    {
        if (_closing || _sleepDeadline is not { } deadline)
        {
            _sleepTicker?.Stop();
            return;
        }

        if (SleepTimerPlan.HasExpired(DateTimeOffset.Now, deadline))
        {
            ExpireSleepTimer();
            return;
        }

        UpdateSleepTimerBadge();
    }

    private void ExpireSleepTimer()
    {
        CancelSleepTimer(announce: false);
        if (_closing || _sleepTimerStopped)
        {
            return;
        }

        _sleepTimerStopped = true;
        _recovering = false;
        _reachedLive = false;
        _buffering = false;
        _isStalled = false;
        _watchdogTimer.Stop();
        StopFollowingBroadcast();
        _wake?.Dispose();
        _wake = null;
        RetireAttempt();
        ClearNowPlaying();
        NotifyPictureLive(); // clears any interruption blackout caption so the sleep notice stands alone

        var stopTask = _backend.StopPlaybackAsync();
        EndRecordingAfterSleepTimer(stopTask);

        _sessionOutcome = "sleep_timer";
        _log.Event("SLEEP TIMER EXPIRED", $"url={_channel.Url}");
        SetWaitTextResource("SleepTimerEnded");
        SleepStoppedText.Text = LocalizationService.Get("SleepTimerEnded");
        SleepStoppedPanel.Visibility = Visibility.Visible;
        UpdateStatsOverlay();
    }

    private void SleepResume_Click(object sender, RoutedEventArgs e) =>
        HandlerBoundary.Run(nameof(SleepResume_Click), ResumeAfterSleepTimerAsync);

    private async Task ResumeAfterSleepTimerAsync()
    {
        if (_closing || !_sleepTimerStopped)
        {
            return;
        }

        SleepStoppedPanel.Visibility = Visibility.Collapsed;
        _sleepTimerStopped = false;
        _failureShown = false;
        _recovery.Reset();
        _recovering = false;
        _wake ??= WakeGuard.Acquire(keepDisplayOn: true);
        _watchdogTimer.Start();
        StartFollowingBroadcast();
        NotifyInterrupted(PlaybackInterruptionKind.Connecting);
        SetWaitTextResource("Buffering");
        await StartMediaOffUiThreadAsync("sleep_resume", QualityCeiling);
    }

    private void UpdateSleepTimerBadge()
    {
        if (_sleepDeadline is { } deadline)
        {
            SleepTimerBadgeText.Text = SleepTimerPlan.FormatRemaining(
                SleepTimerPlan.Remaining(DateTimeOffset.Now, deadline));
            SleepTimerBadge.ToolTip = LocalizationService.Format(
                "SleepTimerActiveTip",
                deadline.LocalDateTime.ToString("t", CultureInfo.CurrentUICulture));
            SleepTimerBadge.Visibility = Visibility.Visible;
        }
        else
        {
            SleepTimerBadge.Visibility = Visibility.Collapsed;
            SleepTimerBadgeText.Text = string.Empty;
        }
    }

    private void RefreshSleepTimerLocalization()
    {
        if (_sleepDeadline is not null)
        {
            UpdateSleepTimerBadge();
        }

        if (_sleepTimerStopped)
        {
            SleepStoppedText.Text = LocalizationService.Get("SleepTimerEnded");
        }
    }
}
