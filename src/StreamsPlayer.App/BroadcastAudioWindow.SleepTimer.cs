using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0401: sleep timer for an incoming live audio broadcast window. Offers the same presets and
/// local clock-time entry as inline radio via <see cref="SleepTimerMenuBuilder"/>, shows the remaining
/// countdown on <see cref="SleepTimerButton"/>, and stops the broadcast cleanly on expiry with a
/// localized notice while keeping the window open.
/// </summary>
public partial class BroadcastAudioWindow
{
    private DateTimeOffset? _sleepDeadline;
    private DispatcherTimer? _sleepTicker;
    private bool _sleepStoppedNotice;
    private Func<string>? _renderSleepNotice;

    private void SleepTimer_Click(object sender, RoutedEventArgs e) => OpenSleepTimerMenu();

    private void OpenSleepTimerMenu()
    {
        var menu = new ContextMenu
        {
            PlacementTarget = SleepTimerButton,
            Placement = PlacementMode.Top
        };
        SleepTimerMenuBuilder.Populate(
            menu.Items,
            isActive: _sleepDeadline is not null,
            onSet: StartSleepTimer,
            onInvalidTime: () => SetSleepNotice(() => LocalizationService.Get("SleepTimerInvalidTime")),
            onCancel: () => CancelSleepTimer(announce: true),
            closeMenu: () => menu.IsOpen = false);
        SleepTimerButton.ContextMenu = menu;
        // STRWIN-0445 (S04-5): the menu lives only while open, or a right click reopens it stale.
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(SleepTimerButton.ContextMenu, menu))
            {
                SleepTimerButton.ContextMenu = null;
            }
        };
        menu.IsOpen = true;
    }

    private void StartSleepTimer(DateTimeOffset deadline)
    {
        if (_closed)
        {
            return;
        }

        _sleepStoppedNotice = false;
        _sleepDeadline = deadline;
        _sleepTicker ??= CreateSleepTicker();
        _sleepTicker.Start();
        UpdateSleepTimerButton();
        SetSleepNotice(() => LocalizationService.Format(
            "SleepTimerSet",
            deadline.LocalDateTime.ToString("t", CultureInfo.CurrentUICulture)));
    }

    private void CancelSleepTimer(bool announce)
    {
        var wasSet = _sleepDeadline is not null;
        _sleepDeadline = null;
        _sleepTicker?.Stop();
        UpdateSleepTimerButton();
        if (announce && wasSet && !_closed)
        {
            SetSleepNotice(() => LocalizationService.Get("SleepTimerCancelled"));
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
        if (_closed || _sleepDeadline is not { } deadline)
        {
            _sleepTicker?.Stop();
            return;
        }

        if (SleepTimerPlan.HasExpired(DateTimeOffset.Now, deadline))
        {
            CancelSleepTimer(announce: false);
            ClearSleepNotice();
            _sleepStoppedNotice = true;
            if (_session.IsActive)
            {
                _session.Stop();
            }
            else
            {
                Refresh();
            }

            return;
        }

        UpdateSleepTimerButton();
    }

    private void UpdateSleepTimerButton()
    {
        if (_sleepDeadline is { } deadline)
        {
            SleepTimerButton.Content = SleepTimerPlan.FormatRemaining(
                SleepTimerPlan.Remaining(DateTimeOffset.Now, deadline));
            SleepTimerButton.ToolTip = LocalizationService.Format(
                "SleepTimerActiveTip",
                deadline.LocalDateTime.ToString("t", CultureInfo.CurrentUICulture));
        }
        else
        {
            SleepTimerButton.Content = string.Empty;
            SleepTimerButton.ToolTip = LocalizationService.Get("PlayerSleepTimerTip");
        }
    }

    private void SetSleepNotice(Func<string> render)
    {
        _renderSleepNotice = render;
        SleepNoticeText.Text = render();
        SleepNoticeText.Visibility = Visibility.Visible;
    }

    private void ClearSleepNotice()
    {
        _renderSleepNotice = null;
        SleepNoticeText.Text = string.Empty;
        SleepNoticeText.Visibility = Visibility.Collapsed;
    }

    private void RefreshSleepTimerLocalization()
    {
        UpdateSleepTimerButton();
        if (_renderSleepNotice is { } render)
        {
            SleepNoticeText.Text = render();
        }
    }
}
