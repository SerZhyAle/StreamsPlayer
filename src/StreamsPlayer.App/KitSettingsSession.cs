using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using StreamsPlayer.Core;
using Sza.UiKit.Model;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0361: shared state, lifecycle guard, action runner, and <c>SettingGroup</c>/<c>SettingBase</c>
/// factories consumed by the kit settings page slices (<c>STRWIN-0362</c>..<c>STRWIN-0365</c>).
/// </summary>
internal sealed partial class KitSettingsSession
{
    private static readonly ConditionalWeakTable<Window, KitSettingsSession> ByWindow = [];

    private readonly Func<ToolsAction, Window, Task> _runAction;
    private readonly Func<TvScheduleIndex> _tvSchedule;
    private readonly List<Func<bool>> _cancelHooks = [];
    private readonly List<Action> _closingHooks = [];
    private readonly List<Action> _closedHooks = [];
    private string _tvScheduleAddress;
    private bool _closeByRunningAction;
    private bool _detached;

    internal KitSettingsSession(
        MainWindow mainWindow,
        Func<ToolsAction, Window, Task> runAction,
        Func<TvScheduleIndex> tvSchedule,
        ExchangeConnectionString? initialExchangeConnection = null,
        bool focusExchangeSignIn = false)
    {
        MainWindow = mainWindow ?? throw new ArgumentNullException(nameof(mainWindow));
        _runAction = runAction ?? throw new ArgumentNullException(nameof(runAction));
        _tvSchedule = tvSchedule ?? throw new ArgumentNullException(nameof(tvSchedule));
        _tvScheduleAddress = StreamsPlayerKitBootstrap.Ensure().LoadTvScheduleAddressDraft()
            ?? FormatSavedTvScheduleAddresses(_tvSchedule().Document);
        InitialExchangeConnection = initialExchangeConnection;
        FocusExchangeSignIn = focusExchangeSignIn;
        InitializeMedia();
        InitializeExchange();
        InitializeBroadcast();
    }

    internal MainWindow MainWindow { get; }
    internal CatalogState State => MainWindow.State;
    internal TvScheduleIndex TvSchedule() => _tvSchedule();
    internal KitWindow? ActiveWindow { get; private set; }
    internal double WindowScale { get; set; } = UiProfileService.Metrics.Scale;

    internal string TvScheduleAddress
    {
        get => _tvScheduleAddress;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_tvScheduleAddress, next, StringComparison.Ordinal))
            {
                return;
            }

            _tvScheduleAddress = next;
            var trimmed = next.Trim();
            var saved = FormatSavedTvScheduleAddresses(_tvSchedule().Document);
            var draft = string.IsNullOrEmpty(trimmed) || string.Equals(NormalizeLines(trimmed), NormalizeLines(saved), StringComparison.Ordinal)
                ? null
                : trimmed;
            StreamsPlayerKitBootstrap.Ensure().SaveTvScheduleAddressDraft(draft);
        }
    }

    private static string FormatSavedTvScheduleAddresses(TvScheduleDocument? document) =>
        document is null ? string.Empty : string.Join(Environment.NewLine, document.EffectiveSourceUrls);

    private static string NormalizeLines(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var lines = new List<string>();
        using var reader = new System.IO.StringReader(value);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                lines.Add(trimmed);
            }
        }

        return string.Join("\n", lines);
    }

    internal string TrimmedTvScheduleAddress => _tvScheduleAddress.Trim();
    internal ExchangeConnectionString? InitialExchangeConnection { get; }
    internal bool FocusExchangeSignIn { get; }
    internal bool IsActionRunning { get; private set; }
    internal bool IsClosed { get; private set; }

    internal static KitSettingsSession? ForWindow(Window? window) =>
        window is not null && ByWindow.TryGetValue(window, out var session) ? session : null;

    internal void AttachWindow(KitWindow window)
    {
        ActiveWindow = window ?? throw new ArgumentNullException(nameof(window));
        WindowScale = UiProfileService.Metrics.Scale;
        ByWindow.AddOrUpdate(window, this);
        window.Closing += OnWindowClosing;
        window.Closed += OnWindowClosed;
        AttachMediaWindow(window);
        AttachExchangeWindow(window);
        AttachBroadcastWindow(window);
    }

    internal void RegisterCancelHook(Func<bool> tryCancel)
    {
        ArgumentNullException.ThrowIfNull(tryCancel);
        _cancelHooks.Add(tryCancel);
    }

    internal void RegisterClosingHook(Action onClosing)
    {
        ArgumentNullException.ThrowIfNull(onClosing);
        _closingHooks.Add(onClosing);
    }

    internal void RegisterClosedHook(Action onClosed)
    {
        ArgumentNullException.ThrowIfNull(onClosed);
        _closedHooks.Add(onClosed);
    }

    internal bool CanClose()
    {
        if (!IsActionRunning || _closeByRunningAction)
        {
            return true;
        }

        foreach (var cancelHook in _cancelHooks)
        {
            if (cancelHook())
            {
                return false;
            }
        }

        if (TryCancelVideoComponentsOnClose())
        {
            return true;
        }

        KitDialogHelper.ShowQuestion(
            ActiveWindow ?? (Window)MainWindow,
            "settings.busy-close",
            LocalizationService.Get("SettingsWindowTitle"),
            LocalizationService.Get("SettingsWindowBusyClose"),
            Tone.Info,
            [new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Cancel) { IsDefault = true }]);
        return false;
    }

    internal void CloseForRunningAction()
    {
        _closeByRunningAction = true;
        ActiveWindow?.Close();
    }

    internal async Task RunToolsActionAsync(ToolsAction action, bool lockWindow = true)
    {
        if (IsActionRunning)
        {
            return;
        }

        IsActionRunning = true;
        var window = ActiveWindow;
        if (lockWindow && window is not null)
        {
            window.IsEnabled = false;
        }
        else if (!lockWindow)
        {
            RefreshExchangeViewUpdaters();
        }

        try
        {
            await _runAction(action, window ?? (Window)MainWindow);
        }
        finally
        {
            if (lockWindow && window is not null && !IsClosed)
            {
                window.IsEnabled = true;
            }

            IsActionRunning = false;
            RefreshExchangeViewUpdaters();
            await RefreshActivePageAsync();
        }
    }

    internal KitCommand ToolsActionCommand(
        string id,
        string caption,
        ToolsAction action,
        string? glyph = null,
        CommandRank rank = CommandRank.Normal,
        Func<CommandContext, bool>? canRun = null,
        string? hint = null,
        string? helpAnchor = null,
        bool lockWindow = true) =>
        Command(
            id, caption,
            async _ =>
            {
                try { await RunToolsActionAsync(action, lockWindow); }
                catch (Exception exception) { HandlerBoundary.Report(id, exception); }
            },
            glyph: glyph, rank: rank,
            canRun: context => !IsActionRunning && (canRun is null || canRun(context)),
            hint: hint, helpAnchor: helpAnchor);

    internal Task RefreshActivePageAsync()
    {
        var window = ActiveWindow;
        if (window is null || IsClosed)
        {
            return Task.CompletedTask;
        }

        if (!window.Dispatcher.CheckAccess())
        {
            return window.Dispatcher.InvokeAsync(() => window.Session.RefreshAsync()).Task.Unwrap();
        }

        return window.Session.RefreshAsync();
    }

    internal static SettingGroup Group(string id, string caption, params SettingBase[] rows) =>
        new(id, caption)
        {
            Collapsible = true,
            InitiallyOpen = true,
            Rows = rows
        };

    internal static SettingGroup Group(string id, string caption, KitCommand[] headerCommands, params SettingBase[] rows) =>
        new(id, caption)
        {
            Collapsible = true,
            InitiallyOpen = true,
            HeaderCommands = headerCommands,
            Rows = rows
        };

    internal static SettingGroup StaticGroup(string id, string caption, params SettingBase[] rows) =>
        new(id, caption)
        {
            Collapsible = false,
            InitiallyOpen = true,
            Rows = rows
        };

    internal static BoolSetting BoolRow(
        string id,
        string caption,
        string? description,
        Func<bool> read,
        Action<bool> write,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? enabledWhen = null,
        Func<string>? disabledReason = null,
        Func<bool>? visibleWhen = null) =>
        new(id, caption)
        {
            Description = description,
            Apply = ApplyMode.AtOnce,
            Read = read,
            Write = write,
            HelpAnchor = helpAnchor,
            Keywords = keywords,
            EnabledWhen = enabledWhen,
            DisabledReason = disabledReason,
            VisibleWhen = visibleWhen
        };

    internal BoolSetting AsyncBoolRow(
        string id,
        string caption,
        string? description,
        Func<bool> read,
        Func<bool, Task> writeAsync,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? enabledWhen = null,
        Func<string>? disabledReason = null,
        Func<bool>? visibleWhen = null) =>
        BoolRow(
            id,
            caption,
            description,
            read,
            value => HandlerBoundary.Run(id, async () =>
            {
                try
                {
                    await writeAsync(value);
                }
                finally
                {
                    try
                    {
                        await RefreshActivePageAsync();
                    }
                    catch (Exception refreshException)
                    {
                        HandlerBoundary.Report(id + ".refresh", refreshException, notifyUser: false);
                    }
                }
            }),
            helpAnchor,
            keywords,
            enabledWhen,
            disabledReason,
            visibleWhen);

    internal static ChoiceSetting ChoiceRow(
        string id,
        string caption,
        string? description,
        Func<ChoiceItem[]> choices,
        Func<string> read,
        Action<string> write,
        string? glyph = null,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? enabledWhen = null,
        Func<string>? disabledReason = null,
        Func<bool>? visibleWhen = null) =>
        new(id, caption)
        {
            Description = description,
            Choices = choices,
            Style = ChoiceStyle.DropDown,
            Apply = ApplyMode.AtOnce,
            Read = read,
            Write = write,
            Glyph = glyph,
            HelpAnchor = helpAnchor,
            Keywords = keywords,
            EnabledWhen = enabledWhen,
            DisabledReason = disabledReason,
            VisibleWhen = visibleWhen
        };

    internal ChoiceSetting AsyncChoiceRow(
        string id,
        string caption,
        string? description,
        Func<ChoiceItem[]> choices,
        Func<string> read,
        Func<string, Task> writeAsync,
        string? glyph = null,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? enabledWhen = null,
        Func<string>? disabledReason = null,
        Func<bool>? visibleWhen = null) =>
        ChoiceRow(
            id,
            caption,
            description,
            choices,
            read,
            value => HandlerBoundary.Run(id, async () =>
            {
                try
                {
                    await writeAsync(value);
                }
                finally
                {
                    try
                    {
                        await RefreshActivePageAsync();
                    }
                    catch (Exception refreshException)
                    {
                        HandlerBoundary.Report(id + ".refresh", refreshException, notifyUser: false);
                    }
                }
            }),
            glyph,
            helpAnchor,
            keywords,
            enabledWhen,
            disabledReason,
            visibleWhen);

    internal static ActionSetting ActionRow(
        string id,
        string caption,
        string? description,
        KitCommand[] commands,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? visibleWhen = null) =>
        new(id, caption)
        {
            Description = description,
            Commands = commands,
            HelpAnchor = helpAnchor,
            Keywords = keywords,
            VisibleWhen = visibleWhen
        };

    internal static InfoSetting InfoRow(
        string id,
        string caption,
        Func<string> value,
        string? description = null,
        bool isData = false,
        bool ltrValue = false,
        bool monospace = false,
        Func<Tone>? tone = null,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? visibleWhen = null) =>
        new(id, caption)
        {
            Description = description,
            Value = value,
            IsData = isData,
            LtrValue = ltrValue,
            Monospace = monospace,
            Tone = tone,
            HelpAnchor = helpAnchor,
            Keywords = keywords,
            VisibleWhen = visibleWhen
        };

    internal static TextSetting TextRow(
        string id,
        string caption,
        string? description,
        Func<string> read,
        Action<string> write,
        string? placeholder = null,
        bool ltrValue = false,
        string? helpAnchor = null,
        string[]? keywords = null,
        Func<bool>? visibleWhen = null,
        Func<bool>? enabledWhen = null,
        int lines = 1) =>
        new(id, caption)
        {
            Description = description,
            Placeholder = placeholder,
            LtrValue = ltrValue,
            Lines = lines,
            Apply = ApplyMode.AtOnce,
            Read = read,
            Write = write,
            HelpAnchor = helpAnchor,
            Keywords = keywords,
            VisibleWhen = visibleWhen,
            EnabledWhen = enabledWhen
        };

    internal static KitCommand Command(
        string id,
        string caption,
        Func<CommandContext, Task> run,
        string? glyph = null,
        CommandRank rank = CommandRank.Normal,
        Func<CommandContext, bool>? canRun = null,
        Func<CommandContext, string>? disabledReason = null,
        Func<bool>? visible = null,
        string? hint = null,
        string? helpAnchor = null) =>
        new(id, caption, run)
        {
            Glyph = glyph,
            Rank = rank,
            CanRun = canRun,
            DisabledReason = disabledReason,
            Visible = visible,
            Hint = hint,
            HelpAnchor = helpAnchor
        };

    internal KitCommand GuideCommand(string id, GuideSection section) =>
        new(
            id,
            LocalizationService.Get("Documentation"),
            _ =>
            {
                OpenExternalUrl(ProductInfo.GuideUrl(LocalizationService.CurrentLanguage, section));
                return Task.CompletedTask;
            })
        {
            Glyph = "nav.open-external",
            Hint = LocalizationService.Get("DocumentationTip")
        };

    internal void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            KitDialogHelper.ShowQuestion(
                ActiveWindow ?? (Window)MainWindow,
                "settings.link-failed",
                LocalizationService.Get("SettingsOpenLinkFailedTitle"),
                LocalizationService.Get("SettingsOpenLinkFailed"),
                Tone.Warning,
                [new DialogAnswer("ok", KitApp.Host?.Strings.Ok ?? "OK", AnswerRole.Cancel) { IsDefault = true }]);
        }
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (e.Cancel)
        {
            return;
        }

        foreach (var closingHook in _closingHooks)
        {
            closingHook();
        }

        OnMediaWindowClosing();
    }

    private void OnWindowClosed(object? sender, EventArgs e) => Detach();

    internal void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        IsClosed = true;
        if (ActiveWindow is { } window)
        {
            ByWindow.Remove(window);
            window.Closing -= OnWindowClosing;
            window.Closed -= OnWindowClosed;
            OnMediaWindowClosed(window);
            OnExchangeWindowClosed(window);
            ActiveWindow = null;
        }

        foreach (var closedHook in _closedHooks)
        {
            closedHook();
        }
    }
}
