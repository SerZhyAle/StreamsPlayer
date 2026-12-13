using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0363: playback and audio session lifecycle for the <c>Sza.UiKit 0.6.0</c> settings shell -
/// close-time resume history cleanup, background audio-device enumeration, and cancellable FFmpeg
/// video-components download progress with bottom <see cref="StatusLine"/> reporting.
/// </summary>
internal sealed partial class KitSettingsSession
{
    private bool _initialResumePlaybackOnStartup;
    private IReadOnlyList<UiOption> _audioDevices = [];
    private bool _audioDevicesLoaded;
    private CancellationTokenSource? _audioDevicesCts;
    private int _audioDevicesGeneration;
    private CancellationTokenSource? _videoComponentsInstallCancellation;
    private FFmpegInstallProgress? _videoComponentsProgress;
    private string? _videoComponentsProgressText;

    internal IReadOnlyList<UiOption> AudioDevices => _audioDevices;

    internal bool AudioDevicesLoaded => _audioDevicesLoaded;

    internal bool IsVideoComponentsInstalling => _videoComponentsInstallCancellation is not null;

    internal bool CanCancelVideoComponentsInstall =>
        _videoComponentsInstallCancellation is { IsCancellationRequested: false };

    internal static bool IsVideoComponentsInstalled() =>
        FFmpegComponents.IsInstalled(FFmpegComponents.ResolveFolder(AppPaths.DataDirectory));

    internal CancellationToken BeginVideoComponentsInstall()
    {
        _videoComponentsInstallCancellation?.Dispose();
        _videoComponentsInstallCancellation = new CancellationTokenSource();
        _videoComponentsProgress = null;
        _videoComponentsProgressText = null;
        RefreshStatusBand();
        HandlerBoundary.Run(nameof(BeginVideoComponentsInstall), RefreshActivePageAsync);
        return _videoComponentsInstallCancellation.Token;
    }

    internal void ShowInstallProgress(FFmpegInstallProgress progress)
    {
        var window = ActiveWindow;
        if (window is not null && !window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.InvokeAsync(() => ShowInstallProgress(progress));
            return;
        }

        if (IsClosed || _videoComponentsInstallCancellation is null)
        {
            return;
        }

        var text = progress.Fraction is { } fraction
            ? LocalizationService.Format("VideoComponentsProgress", (int)(fraction * 100))
            : LocalizationService.Format("VideoComponentsProgressUnknown", progress.ReceivedBytes / (1024 * 1024));
        var textChanged = !string.Equals(_videoComponentsProgressText, text, StringComparison.Ordinal);
        _videoComponentsProgress = progress;
        _videoComponentsProgressText = text;
        RefreshStatusBand();
        if (textChanged)
        {
            HandlerBoundary.Run(nameof(ShowInstallProgress), RefreshActivePageAsync);
        }
    }

    internal void EndVideoComponentsInstall()
    {
        var window = ActiveWindow;
        if (window is not null && !window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.InvokeAsync(EndVideoComponentsInstall);
            return;
        }

        _videoComponentsInstallCancellation?.Dispose();
        _videoComponentsInstallCancellation = null;
        _videoComponentsProgress = null;
        _videoComponentsProgressText = null;
        RefreshStatusBand();
        if (!IsClosed)
        {
            HandlerBoundary.Run(nameof(EndVideoComponentsInstall), RefreshActivePageAsync);
        }
    }

    internal void CancelVideoComponentsInstall()
    {
        if (_videoComponentsInstallCancellation is { IsCancellationRequested: false } cts)
        {
            cts.Cancel();
            RefreshStatusBand();
            HandlerBoundary.Run(nameof(CancelVideoComponentsInstall), RefreshActivePageAsync);
        }
    }

    internal string VideoComponentsStatusText()
    {
        if (IsVideoComponentsInstalling)
        {
            return _videoComponentsProgressText ?? LocalizationService.Format("VideoComponentsProgress", 0);
        }

        return IsVideoComponentsInstalled()
            ? LocalizationService.Get("VideoComponentsInstalled")
            : LocalizationService.Format("VideoComponentsMissing", FFmpegComponentsInstaller.ApproximateDownloadMegabytes);
    }

    internal Tone VideoComponentsStatusTone()
    {
        if (IsVideoComponentsInstalling)
        {
            return Tone.Info;
        }

        return IsVideoComponentsInstalled() ? Tone.Ok : Tone.Neutral;
    }

    internal KitCommand CancelVideoComponentsCommand() =>
        Command(
            "playback.video-components.cancel.run",
            LocalizationService.Get("VideoComponentsCancel"),
            _ =>
            {
                CancelVideoComponentsInstall();
                return Task.CompletedTask;
            },
            glyph: "action.cancel",
            canRun: _ => CanCancelVideoComponentsInstall);

    internal StatusLine? CurrentStatusLine()
    {
        if (CurrentExchangeStatusLine() is { } exchangeStatus)
        {
            return exchangeStatus;
        }

        if (!IsVideoComponentsInstalling)
        {
            return new StatusLine
            {
                Text = LocalizationService.Get("ProductName") + " " + ProductInfo.Version,
                Tone = Tone.Neutral
            };
        }

        return new StatusLine
        {
            Text = VideoComponentsStatusText(),
            Tone = Tone.Info,
            Fraction = _videoComponentsProgress?.Fraction,
            Command = CancelVideoComponentsCommand()
        };
    }

    private void InitializeMedia()
    {
        _initialResumePlaybackOnStartup = State.ResumePlaybackOnStartup;
    }

    private void AttachMediaWindow(KitWindow window)
    {
        window.Loaded += OnMediaWindowLoaded;
    }

    private void OnMediaWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is KitWindow window)
        {
            window.Loaded -= OnMediaWindowLoaded;
        }

        HandlerBoundary.Run(nameof(LoadAudioDevicesAsync), LoadAudioDevicesAsync);
    }

    private async Task LoadAudioDevicesAsync()
    {
        _audioDevicesCts?.Cancel();
        _audioDevicesCts?.Dispose();
        var cts = new CancellationTokenSource();
        _audioDevicesCts = cts;
        var token = cts.Token;
        var generation = ++_audioDevicesGeneration;

        IReadOnlyList<UiOption> devices;
        try
        {
            devices = await Task.Run(AudioDeviceService.GetAvailableAudioDevices, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (IsClosed || token.IsCancellationRequested || generation != _audioDevicesGeneration)
        {
            return;
        }

        _audioDevices = devices;
        _audioDevicesLoaded = true;
        await RefreshActivePageAsync();
    }

    private bool TryCancelVideoComponentsOnClose()
    {
        if (_videoComponentsInstallCancellation is not { } cts)
        {
            return false;
        }

        if (!cts.IsCancellationRequested)
        {
            cts.Cancel();
        }

        return true;
    }

    private void OnMediaWindowClosing()
    {
        if (_initialResumePlaybackOnStartup && !State.ResumePlaybackOnStartup)
        {
            HandlerBoundary.Run(nameof(OnMediaWindowClosing), () => MainWindow.ClearResumeHistoryIfDisabledAsync());
        }
    }

    private void OnMediaWindowClosed(KitWindow window)
    {
        window.Loaded -= OnMediaWindowLoaded;
        _audioDevicesCts?.Cancel();
        _audioDevicesCts?.Dispose();
        _audioDevicesCts = null;

        if (_videoComponentsInstallCancellation is { } installCts)
        {
            if (!installCts.IsCancellationRequested)
            {
                installCts.Cancel();
            }

            installCts.Dispose();
            _videoComponentsInstallCancellation = null;
        }
    }

    private void RefreshStatusBand()
    {
        var window = ActiveWindow;
        if (window is null || IsClosed)
        {
            return;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.InvokeAsync(window.RefreshStatus);
            return;
        }

        window.RefreshStatus();
    }
}
