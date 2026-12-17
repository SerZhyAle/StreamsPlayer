using System.Windows;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0342: the first instance's end of <c>window set</c>, <c>window full-screen</c> and <c>device screenshot</c>.
/// The window verbs move this program's own windows and nothing else; which video window a request means is Core's
/// decision (<see cref="AppWindowCommands"/>).
/// </summary>
public partial class MainWindow
{
    internal AppCommandResponse SetWindowForCommand(string requestId, AppCommandParse parse)
    {
        var state = parse.Value(AppWindowCommands.StateOption)!;
        var wanted = state switch
        {
            AppWindowCommands.Minimized => WindowState.Minimized,
            AppWindowCommands.Maximized => WindowState.Maximized,
            _ => WindowState.Normal
        };
        if (parse.Value(AppWindowCommands.IdOption) is { } text)
        {
            var open = OpenVideoWindowsForCommand();
            var choice = AppWindowCommands.Choose(requestId, open.Select(window => window.Channel.Id).ToArray(), Guid.Parse(text));
            if (choice.Refusal is { } missing)
            {
                return missing;
            }

            open[choice.Index].SetStateForCommand(wanted);
        }
        else
        {
            SetOwnWindowState(wanted);
        }

        _log.Event("COMMAND WINDOW", $"state={state}");
        return AppWindowCommands.StateSet(requestId, state);
    }

    internal AppCommandResponse SetFullScreenForCommand(string requestId, AppCommandParse parse)
    {
        var enabled = AppPlaybackCommands.IsTrue(parse.Options, AppWindowCommands.EnabledOption);
        Guid? id = parse.Value(AppWindowCommands.IdOption) is { } text ? Guid.Parse(text) : null;
        var open = OpenVideoWindowsForCommand();
        var choice = AppWindowCommands.Choose(requestId, open.Select(window => window.Channel.Id).ToArray(), id);
        if (choice.Refusal is { } refusal)
        {
            return refusal;
        }

        open[choice.Index].SetFullScreenForCommand(enabled);
        _log.Event("COMMAND WINDOW", $"full_screen={enabled}");
        return AppWindowCommands.FullScreenSet(requestId, enabled);
    }

    /// <summary>
    /// STRWIN-0342, <c>device screenshot</c>: the whole screen, saved where the person's choice for screenshots says
    /// (CAPTURE-OUTPUT rules 9 to 11). The choice is read here, so the verb waits for the saved preferences.
    /// </summary>
    internal Task<AppCommandResponse> ScreenshotForCommandAsync(string requestId, CancellationToken cancellationToken)
    {
        if (!_preferencesLoaded || _catalogStateUnreadable || _shuttingDown)
        {
            return Task.FromResult(AppCommandResponse.Busy(requestId, AppCommandMessages.Busy));
        }

        var chosen = CaptureFolderChoices.For(_stateCommitter?.Requested ?? _state, CaptureKind.Screenshot);
        return AppScreenCapture.SaveAsync(requestId, CaptureFolders.Chain(CaptureKind.Screenshot, chosen), _log, cancellationToken);
    }

    private PlayerWindow[] OpenVideoWindowsForCommand() =>
        _playerWindows.Where(candidate => !candidate.IsClosingForCommand).ToArray();

    /// <summary>
    /// The player's own window as the listener sees it: the compact panel while the catalog is collapsed into it (SP-0080
    /// keeps exactly one of the two on screen). The panel is a fixed strip, so maximizing opens the catalog again.
    /// </summary>
    private void SetOwnWindowState(WindowState state)
    {
        if (_compactPanel is { } panel)
        {
            if (state != WindowState.Maximized)
            {
                panel.WindowState = state;
                return;
            }

            ExpandFromCompactPanel();
        }

        if (_hiddenToTray)
        {
            if (state == WindowState.Minimized)
            {
                return; // already out of sight; showing it would leave a window the tray still counts as hidden
            }

            RestoreFromTray();
        }
        else if (!IsVisible)
        {
            Show();
        }

        WindowState = state;
    }
}
