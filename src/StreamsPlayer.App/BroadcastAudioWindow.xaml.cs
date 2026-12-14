using System.Windows;
using System.Windows.Controls;
using StreamsPlayer.Core;
using Sza.UiKit.Lists;
using Sza.UiKit.Model;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0222 requirement 3: an audio-only incoming broadcast in a window of its own, with its own volume and its
/// own stop. A companion surface (APP-BEHAVIOUR rule 1): it stays open beside the main window and the other
/// broadcasts, it is not modal and not owned, and the close box, Escape and Close are the one path - they stop
/// this broadcast and nothing else. The volume is this window's for as long as it is open and is not saved: the
/// saved audio volume is the main window's station's, and a broadcast beside it must not move it.
/// </summary>
public partial class BroadcastAudioWindow : Window
{
    private readonly BroadcastAudioSession _session;
    private readonly string _title;
    private int _savedVolume;
    private bool _loading = true;

    internal BroadcastAudioWindow(StreamChannel channel, BroadcastAudioSession session, int volume)
    {
        InitializeComponent();
        KitDialogHelper.ApplyKitDialogSurface(this);
        TitleText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextPrimary");
        StateText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        RecordingText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        SleepNoticeText.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        VolumeSlider.SetResourceReference(FrameworkElement.StyleProperty, "Kit.Slider");
        _session = session;
        // After the session: the menu asks every command whether it can run while it is being built.
        ContextMenu = BuildAudioContextMenu();
        _title = StreamTitleFormatter.Display(channel.Title);
        Title = _title;
        TitleText.Text = _title;
        _savedVolume = Math.Clamp(volume, 0, 100);
        VolumeSlider.Value = _savedVolume;
        _loading = false;
        Channel = channel;
        _session.Changed += SessionChanged;
        _recordTimer.Tick += RecordTimer_Tick;
        _recordTimer.Start();
        Closed += (_, _) =>
        {
            _session.Changed -= SessionChanged;
            _closed = true;
            _recordTimer.Stop();
            _recordTimer.Tick -= RecordTimer_Tick;
            StopSleepTicker();
            _session.Dispose();
        };
        UpdateSleepTimerButton();
        Refresh();
    }

    internal StreamChannel Channel { get; }

    /// <summary>
    /// Several broadcasts open at once must not land on one another: each window takes a step down and to the
    /// right of the one before, so every title and its Stop stay in view. Called before the window is shown.
    /// </summary>
    internal void PlaceCascaded(int index)
    {
        const double Step = 32;
        var area = SystemParameters.WorkArea;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = area.Left + Math.Max(0, (area.Width - Width) / 2) + index * Step;
        Top = area.Top + 96 + index * Step;
    }

    internal BroadcastAudioSession Session => _session;

    /// <summary>Starts listening; the caller opens the window and then asks for the sound.</summary>
    internal void StartListening() => _session.Start();

    private void SessionChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
        {
            Dispatcher.BeginInvoke(Refresh);
        }
    }

    /// <summary>APP-SETTINGS rule 5: the state line is formatted in code, so a language switch re-renders it (SP-0247).</summary>
    internal void RefreshLocalization()
    {
        ContextMenu = BuildAudioContextMenu();
        RefreshSleepTimerLocalization();
        Refresh();
    }

    /// <summary>
    /// The kit asks <c>Visible</c> once, while it builds the menu, and <c>CanRun</c> at every opening, so a command whose
    /// turn comes and goes is always in the menu and is only dimmed.
    /// </summary>
    private ContextMenu BuildAudioContextMenu() =>
        KitMenus.Create(
        [
            new KitCommand("play", LocalizationService.Get("Play"), _ =>
            {
                _sleepStoppedNotice = false;
                ClearSleepNotice();
                _session.Start();
                return Task.CompletedTask;
            })
            {
                Glyph = "media.play",
                Rank = CommandRank.Primary,
                LiveCaption = () => LocalizationService.Get(
                    _session.State == BroadcastLegState.Ended ? "BroadcastReconnect" : "Play"),
                CanRun = _ => !_session.IsActive
            },
            new KitCommand("stop", LocalizationService.Get("Stop"), _ =>
            {
                _sleepStoppedNotice = false;
                ClearSleepNotice();
                CancelSleepTimer(announce: false);
                _session.Stop();
                return Task.CompletedTask;
            })
            {
                Glyph = "media.stop",
                CanRun = _ => _session.IsActive
            },
            new KitCommand("sleep-timer", LocalizationService.Get("SleepTimer"), _ =>
            {
                OpenSleepTimerMenu();
                return Task.CompletedTask;
            })
            {
                Glyph = "media.sleep-timer"
            },
            new KitCommand("record", LocalizationService.Get("Record"), _ =>
            {
                Record_Click(this, new RoutedEventArgs());
                return Task.CompletedTask;
            })
            {
                Glyph = "media.record",
                LiveCaption = () => LocalizationService.Get(_session.IsRecording ? "StopRecord" : "Record"),
                CanRun = _ => RecordButton.IsEnabled
            },
            new KitCommand("diagnose", LocalizationService.Get("ExchangeDiagnose"), _ =>
            {
                Diagnose_Click(this, new RoutedEventArgs());
                return Task.CompletedTask;
            })
            {
                Glyph = "app.settings",
                CanRun = _ => DiagnoseButton.Visibility == Visibility.Visible
            },
            new KitCommand("close", LocalizationService.Get("Close"), _ =>
            {
                Close();
                return Task.CompletedTask;
            })
            {
                Glyph = "action.cancel",
                StartsGroup = true
            }
        ]);

    private void Refresh()
    {
        var stateKey = _session.State switch
        {
            BroadcastLegState.Connecting => "BroadcastsStateConnecting",
            BroadcastLegState.Playing => "BroadcastsStatePlaying",
            BroadcastLegState.Reconnecting => "BroadcastsStateReconnecting",
            BroadcastLegState.Ended => "BroadcastsStateEnded",
            BroadcastLegState.Failed => "BroadcastsStateFailed",
            _ => "BroadcastsStateStopped"
        };
        var state = LocalizationService.Get(stateKey);
        StateText.Text = _session.MessageKey is { } key
            // SP-0250: the ended message is a sentence of its own ("The broadcast has ended."); it is not appended to the state word.
            ? key == IncomingBroadcastFailure.EndedKey ? LocalizationService.Get(key)
            : state + " " + (key == IncomingBroadcastFailure.BoundReachedKey
                ? LocalizationService.Format(key, IncomingBroadcastWindows.Default.Maximum)
                : LocalizationService.Format(key, _title))
            : state;
        var failureRow = _session.State == BroadcastLegState.Failed
            ? ExchangeFailurePresentation.BroadcastRow(_session.LastFailureReason)
                ?? (_session.MessageKey == IncomingBroadcastFailure.NoLongerAvailableKey ? ExchangeFailureRows.Unavailable : null) : null;
        if (failureRow is not null)
        {
            StateText.Text = ExchangeFailurePresentation.Text(failureRow);
            FailureCode.Text = LocalizationService.Format("ExchangeDiagnosisCodeLine", failureRow.Code);
        }
        FailureDetails.Visibility = failureRow is null ? Visibility.Collapsed : Visibility.Visible;
        // SP-0225: a leg that could not be kept offers the connection check - for the generic "no longer available"
        // line only; a refused password or a certificate that does not match already says what to do.
        DiagnoseButton.Visibility = _session is { State: BroadcastLegState.Failed, MessageKey: IncomingBroadcastFailure.NoLongerAvailableKey }
            && _session.DiagnosisTarget() is not null ? Visibility.Visible : Visibility.Collapsed;
        var active = _session.IsActive;
        if (active)
        {
            _sleepStoppedNotice = false;
        }
        else if (_sleepStoppedNotice && _session.State == BroadcastLegState.Stopped && _session.MessageKey is null)
        {
            StateText.Text = LocalizationService.Get("SleepTimerEnded");
        }

        StopButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.Visibility = active ? Visibility.Collapsed : Visibility.Visible;
        // SP-0250 requirement 6: an ended broadcast offers an explicit Reconnect, and nothing restarts by itself (1.2 amendment).
        PlayButton.SetResourceReference(System.Windows.Controls.ContentControl.ContentProperty,
            _session.State == BroadcastLegState.Ended ? "BroadcastReconnect" : "Play");
        RefreshRecording();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading)
        {
            return;
        }

        _savedVolume = (int)Math.Round(e.NewValue);
        ApplyVolume();
    }

    private void MuteBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            ApplyVolume();
        }
    }

    private void ApplyVolume() => _session.Volume = MuteOption.IsChecked == true ? 0 : _savedVolume;

    // A companion surface is not a dialog, so there is no cancel role to lean on: Escape, the close box and
    // Close are one path, written here once.
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
        {
            return;
        }

        if (e.Key == System.Windows.Input.Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == System.Windows.Input.Key.R && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None)
        {
            e.Handled = true;
            Record_Click(sender, e);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Diagnose_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_session.DiagnosisTarget() is { } target)
            {
                var request = new ExchangeDiagnosisRequest(ExchangeFailureRows.Unreachable,
                    IncomingBroadcastFailure.NoLongerAvailableKey, target.Host, target.Port, false, _title);
                new ExchangeDiagnosisWindow(request) { Owner = this }.ShowDialog();
            }
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report($"{nameof(BroadcastAudioWindow)}.{nameof(Diagnose_Click)}", exception);
        }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _sleepStoppedNotice = false;
            ClearSleepNotice();
            _session.Start();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report($"{nameof(BroadcastAudioWindow)}.{nameof(Play_Click)}", exception);
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _sleepStoppedNotice = false;
            ClearSleepNotice();
            CancelSleepTimer(announce: false);
            _session.Stop();
        }
        catch (Exception exception)
        {
            HandlerBoundary.Report($"{nameof(BroadcastAudioWindow)}.{nameof(Stop_Click)}", exception);
        }
    }
}
