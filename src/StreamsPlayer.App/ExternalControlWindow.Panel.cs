using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

public partial class ExternalControlWindow
{
    private readonly Dictionary<RemotePanelGroup, GroupView> _groupViews = [];
    private Border? _activeInlineForm;
    private string? _activeInlineVerb;
    private Slider? _volumeSlider;
    private TextBlock? _volumeLabel;
    private Button? _muteButton;
    private bool _volumeMuted;
    private bool _syncingVolume;

    private sealed class GroupView
    {
        internal GroupView(StackPanel underArea, StackPanel formHost, StackPanel rowsHost, TextBlock statusText, TextBox printedBox)
        {
            UnderArea = underArea;
            FormHost = formHost;
            RowsHost = rowsHost;
            StatusText = statusText;
            PrintedBox = printedBox;
        }

        internal StackPanel UnderArea { get; }
        internal StackPanel FormHost { get; }
        internal StackPanel RowsHost { get; }
        internal TextBlock StatusText { get; }
        internal TextBox PrintedBox { get; }
    }

    /// <summary>
    /// Builds the groups of the chosen device. With <paramref name="keepAnswers"/> each group keeps the area under its
    /// buttons - the open form, the rows and the text of an answer, shown or still awaited - and the volume it showed.
    /// </summary>
    private void RenderPanel(bool keepAnswers = false)
    {
        if (_currentDevice is not { } device)
        {
            return;
        }

        Dictionary<RemotePanelGroup, GroupView> kept = keepAnswers ? new(_groupViews) : [];
        var shownVolume = keepAnswers ? _volumeSlider?.Value : null;
        if (!keepAnswers)
        {
            _activeInlineForm = null;
            _activeInlineVerb = null;
        }

        _groupViews.Clear();
        _volumeSlider = null;
        _volumeLabel = null;
        _muteButton = null;
        PanelGroupsHost.Children.Clear();
        NotAllowedList.Children.Clear();

        var powerActive = Controller.HasActivePowerCountdown(device.DeviceId);
        var spec = RemoteControlPanelModel.Build(_currentVerbs, powerActive);
        var targetProgram = RemoteControlText.Program(device.Product);

        foreach (var section in spec.Groups)
        {
            PanelGroupsHost.Children.Add(BuildGroupRow(device, section, targetProgram, kept.GetValueOrDefault(section.Group)));
        }

        if (shownVolume is { } volume)
        {
            ShowVolume((int)Math.Round(volume));
            UpdateMuteButtonVisual();
        }

        if (spec.NotAllowed.Count > 0)
        {
            NotAllowedHeader.Text = LocalizationService.Format("RemoteNotAllowedThere", spec.NotAllowed.Count);
            foreach (var denied in spec.NotAllowed)
            {
                var caption = RemoteControlText.VerbCaption(denied);
                var hasArgs = denied.Args.Any(RemoteCommandArguments.IsRemote);
                var button = new Button
                {
                    Content = hasArgs && !caption.EndsWith("..", StringComparison.Ordinal) ? caption + ".." : caption,
                    IsEnabled = false,
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(10, 5, 10, 5)
                };
                AutomationProperties.SetAutomationId(button, $"do.{denied.Name.Replace(' ', '-')}");
                NotAllowedList.Children.Add(button);
            }

            NotAllowedSection.Visibility = Visibility.Visible;
        }
        else
        {
            NotAllowedSection.Visibility = Visibility.Collapsed;
        }
    }

    private UIElement BuildGroupRow(ExchangeDeviceRecord device, RemotePanelGroupSection section, string targetProgram,
        GroupView? keptView)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new TextBlock
        {
            Text = RemoteControlText.GroupTitle(section.Group, targetProgram),
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 6, 10, 0)
        };
        heading.SetResourceReference(TextBlock.ForegroundProperty, KitApp.Host is not null ? "Theme.TextMuted" : "MutedBrush");
        if (GroupAutomationId(section.Group) is { } groupId)
        {
            AutomationProperties.SetAutomationId(heading, groupId);
        }

        Grid.SetColumn(heading, 0);
        Grid.SetRow(heading, 0);
        grid.Children.Add(heading);

        var controlsWrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(controlsWrap, 1);
        Grid.SetRow(controlsWrap, 0);
        grid.Children.Add(controlsWrap);

        var groupView = keptView ?? CreateGroupView();
        (groupView.UnderArea.Parent as Panel)?.Children.Remove(groupView.UnderArea);
        Grid.SetColumn(groupView.UnderArea, 1);
        Grid.SetRow(groupView.UnderArea, 1);
        grid.Children.Add(groupView.UnderArea);
        _groupViews[section.Group] = groupView;

        foreach (var control in section.Controls)
        {
            AddControlToWrap(device, control, controlsWrap, groupView);
        }

        return new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 6, 0, 0),
            Child = grid
        }.WithDynamicBorder();
    }

    private GroupView CreateGroupView()
    {
        var formHost = new StackPanel();
        var rowsHost = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        var statusText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetLiveSetting(statusText, AutomationLiveSetting.Polite);
        var printedBox = ReadOnlyText("RemoteTerminalOutput");

        var underArea = new StackPanel();
        underArea.Children.Add(formHost);
        underArea.Children.Add(rowsHost);
        underArea.Children.Add(statusText);
        underArea.Children.Add(printedBox);
        return new GroupView(underArea, formHost, rowsHost, statusText, printedBox);
    }

    private void AddControlToWrap(
        ExchangeDeviceRecord device, RemotePanelControl control, WrapPanel wrap, GroupView groupView)
    {
        switch (control.Kind)
        {
            case RemotePanelControlKind.MediaButtons:
                AddMediaButtons(device, control.Entry, wrap, groupView);
                break;
            case RemotePanelControlKind.VolumeSlider:
                wrap.Children.Add(BuildVolumeControl(device, control.Entry, groupView));
                break;
            case RemotePanelControlKind.BrightnessSlider:
                wrap.Children.Add(BuildBrightnessControl(device, control.Entry, groupView));
                break;
            case RemotePanelControlKind.ListButton:
                wrap.Children.Add(BuildAsyncActionButton(
                    RemoteControlText.VerbCaption(control.Entry),
                    $"do.{control.Entry.Name.Replace(' ', '-')}",
                    nameof(SendPanelCommandAsync),
                    () => SendPanelCommandAsync(
                        device, control.Entry, RemoteControlText.VerbCaption(control.Entry),
                        new JsonObject(), 0, groupView, control.Entry.Name)));
                break;
            case RemotePanelControlKind.FormButton:
                var formCaption = RemoteControlText.VerbCaption(control.Entry);
                var label = formCaption.EndsWith("..", StringComparison.Ordinal) ? formCaption : formCaption + "..";
                wrap.Children.Add(BuildActionButton(
                    label,
                    $"do.{control.Entry.Name.Replace(' ', '-')}",
                    () => ToggleInlineForm(device, control, formCaption, groupView)));
                break;
            default:
                var caption = RemoteControlText.VerbCaption(control.Entry);
                wrap.Children.Add(BuildAsyncActionButton(
                    caption,
                    $"do.{control.Entry.Name.Replace(' ', '-')}",
                    nameof(SendPanelCommandAsync),
                    () => SendPanelCommandAsync(
                        device, control.Entry, caption, new JsonObject(), 0, groupView)));
                break;
        }
    }

    private void AddMediaButtons(ExchangeDeviceRecord device, AppCommandEntry entry, WrapPanel wrap, GroupView groupView)
    {
        (string Key, string Value)[] items =
        [
            ("RemoteDoMediaPrevious", "previous"),
            ("RemoteDoMediaPause", "play-pause"),
            ("RemoteDoMediaNext", "next"),
            ("RemoteDoMediaStop", "stop")
        ];
        foreach (var (key, actionValue) in items)
        {
            var caption = LocalizationService.Get(key);
            wrap.Children.Add(BuildAsyncActionButton(
                caption,
                $"do.device-media-control.{actionValue}",
                nameof(SendPanelCommandAsync),
                () => SendPanelCommandAsync(
                    device, entry, caption, new JsonObject { ["action"] = actionValue }, 0, groupView)));
        }
    }

    private UIElement BuildVolumeControl(ExchangeDeviceRecord device, AppCommandEntry entry, GroupView groupView)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center };
        var muteCaption = LocalizationService.Get("RemoteDoMute");
        var muteButton = BuildAsyncActionButton(
            muteCaption,
            "do.device-volume-set.mute",
            nameof(SendPanelCommandAsync),
            async () =>
            {
                var nextMute = !_volumeMuted;
                var outcome = await SendPanelCommandAsync(
                    device, entry, muteCaption, new JsonObject { ["mute"] = nextMute }, 0, groupView);
                if (!_closed
                    && string.Equals(_currentDevice?.DeviceId, device.DeviceId, StringComparison.Ordinal)
                    && outcome?.Answer is { Status: AppCommandStatus.Done } answer)
                {
                    if (answer.Data.ValueKind == JsonValueKind.Object
                        && answer.Data.TryGetProperty("muted", out var mutedProp)
                        && mutedProp.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        _volumeMuted = mutedProp.GetBoolean();
                    }
                    else
                    {
                        _volumeMuted = nextMute;
                    }

                    if (answer.Data.ValueKind == JsonValueKind.Object
                        && answer.Data.TryGetProperty("level", out var levelProp)
                        && levelProp.ValueKind == JsonValueKind.Number
                        && levelProp.TryGetInt32(out var returnedLevel))
                    {
                        ShowVolume(returnedLevel);
                    }

                    UpdateMuteButtonVisual();
                }
            });
        muteButton.Margin = new Thickness(0, 0, 8, 0);
        row.Children.Add(muteButton);

        var volumeTitle = LocalizationService.Get("RemoteDoVolume");
        var titleText = new TextBlock { Text = volumeTitle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var valueText = new TextBlock { Text = "50 %", MinWidth = 38, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        valueText.SetResourceReference(TextBlock.ForegroundProperty, KitApp.Host is not null ? "Theme.TextMuted" : "MutedBrush");
        var slider = CreatePercentSlider(volumeTitle, "do.device-volume-set", 50, valueText, level =>
            HandlerBoundary.Run(nameof(SendPanelCommandAsync), () => SendPanelCommandAsync(
                device, entry, $"{volumeTitle} {level}%", new JsonObject { ["level"] = level }, 0, groupView)));

        _muteButton = muteButton;
        _volumeSlider = slider;
        _volumeLabel = valueText;

        row.Children.Add(titleText);
        row.Children.Add(slider);
        row.Children.Add(valueText);
        return row;
    }

    private UIElement BuildBrightnessControl(ExchangeDeviceRecord device, AppCommandEntry entry, GroupView groupView)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 6), VerticalAlignment = VerticalAlignment.Center };
        var title = LocalizationService.Get("RemoteDoBrightness");
        var titleText = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var valueText = new TextBlock { Text = "70 %", MinWidth = 38, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
        valueText.SetResourceReference(TextBlock.ForegroundProperty, KitApp.Host is not null ? "Theme.TextMuted" : "MutedBrush");
        var slider = CreatePercentSlider(title, "do.device-brightness-set", 70, valueText, level =>
            HandlerBoundary.Run(nameof(SendPanelCommandAsync), () => SendPanelCommandAsync(
                device, entry, $"{title} {level}%", new JsonObject { ["level"] = level }, 0, groupView)));

        row.Children.Add(titleText);
        row.Children.Add(slider);
        row.Children.Add(valueText);
        return row;
    }

    private Slider CreatePercentSlider(string name, string automationId, int initialValue, TextBlock valueText, Action<int> commit)
    {
        var slider = new Slider
        {
            Minimum = 0,
            Maximum = 100,
            Value = initialValue,
            Width = 130,
            TickFrequency = 1,
            IsSnapToTickEnabled = true,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (KitApp.Host is not null)
        {
            slider.SetResourceReference(FrameworkElement.StyleProperty, "Kit.Slider");
        }

        AutomationProperties.SetName(slider, name);
        AutomationProperties.SetAutomationId(slider, automationId);
        var lastCommitted = initialValue;
        var dragging = false;

        slider.ValueChanged += (_, e) =>
        {
            var level = (int)Math.Round(e.NewValue);
            valueText.Text = string.Create(CultureInfo.InvariantCulture, $"{level} %");
            if (_syncingVolume)
            {
                lastCommitted = level;
            }
        };
        slider.PreviewMouseLeftButtonDown += (_, _) => dragging = true;
        slider.LostMouseCapture += (_, _) => dragging = false;
        slider.PreviewMouseLeftButtonUp += (_, _) =>
        {
            dragging = false;
            if (_syncingVolume)
            {
                return;
            }

            var level = (int)Math.Round(slider.Value);
            if (level != lastCommitted)
            {
                lastCommitted = level;
                commit(level);
            }
        };
        slider.KeyUp += (_, e) =>
        {
            if (_syncingVolume || dragging)
            {
                return;
            }

            if (e.Key is Key.Enter or Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
            {
                var level = (int)Math.Round(slider.Value);
                if (level != lastCommitted)
                {
                    lastCommitted = level;
                    commit(level);
                }
            }
        };
        return slider;
    }

    private void ApplyProbedVolume(RemoteDeviceStateInfo state)
    {
        if (state.Muted is { } muted)
        {
            _volumeMuted = muted;
            UpdateMuteButtonVisual();
        }

        if (state.VolumeLevel is { } level)
        {
            ShowVolume(level);
        }
    }

    private void ShowVolume(int level)
    {
        if (_volumeSlider is null || _volumeLabel is null)
        {
            return;
        }

        _syncingVolume = true;
        try
        {
            _volumeSlider.Value = Math.Clamp(level, 0, 100);
            _volumeLabel.Text = string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(level, 0, 100)} %");
        }
        finally
        {
            _syncingVolume = false;
        }
    }

    private void UpdateMuteButtonVisual()
    {
        if (_muteButton is not null)
        {
            _muteButton.FontWeight = _volumeMuted ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void ToggleInlineForm(ExchangeDeviceRecord device, RemotePanelControl control, string actionCaption, GroupView groupView)
    {
        var wasSame = string.Equals(_activeInlineVerb, control.Entry.Name, StringComparison.Ordinal);
        CloseActiveInlineForm();
        if (wasSame)
        {
            return;
        }

        var formStack = new StackPanel();
        var fieldsWrap = new WrapPanel();
        var inputs = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        FrameworkElement? firstInput = null;

        void AddField(AppCommandArgument argument, Panel host)
        {
            var fieldPanel = new StackPanel { Margin = new Thickness(0, 0, 10, 6), MinWidth = 140 };
            var label = new TextBlock { Text = RemoteControlText.ArgCaption(argument), Margin = new Thickness(0, 0, 0, 2) };
            label.SetResourceReference(TextBlock.ForegroundProperty, KitApp.Host is not null ? "Theme.TextMuted" : "MutedBrush");
            fieldPanel.Children.Add(label);

            FrameworkElement editor = CreateArgEditor(control.Entry, argument);
            AutomationProperties.SetName(editor, label.Text);
            AutomationProperties.SetAutomationId(editor, $"arg.{control.Entry.Name.Replace(' ', '-')}.{argument.Name}");
            firstInput ??= editor;
            inputs[argument.Name] = editor;
            fieldPanel.Children.Add(editor);
            host.Children.Add(fieldPanel);
        }

        foreach (var arg in control.PrimaryArgs)
        {
            AddField(arg, fieldsWrap);
        }

        formStack.Children.Add(fieldsWrap);

        if (control.MoreArgs.Count > 0)
        {
            var moreWrap = new WrapPanel { Visibility = Visibility.Collapsed };
            foreach (var arg in control.MoreArgs)
            {
                AddField(arg, moreWrap);
            }

            var moreButton = new LinkButton
            {
                Content = LocalizationService.Get("RemoteMore"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 6)
            };
            moreButton.SetResourceReference(FrameworkElement.StyleProperty, "SettingsLinkButton");
            AutomationProperties.SetAutomationId(moreButton, "more");
            moreButton.Click += (_, _) =>
                moreWrap.Visibility = moreWrap.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            formStack.Children.Add(moreButton);
            formStack.Children.Add(moreWrap);
        }

        var sendButton = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 2, 0, 0)
        };
        sendButton.SetResourceReference(FrameworkElement.StyleProperty, "ConfirmAnswerGlyphButton");
        sendButton.SetResourceReference(ContentControl.ContentProperty, "RemoteSend");
        AutomationProperties.SetAutomationId(sendButton, "send");
        var submitting = false;
        void TriggerSubmit()
        {
            if (submitting || !sendButton.IsEnabled)
            {
                return;
            }

            HandlerBoundary.Run(nameof(SubmitInlineFormAsync), async () =>
            {
                submitting = true;
                sendButton.IsEnabled = false;
                try
                {
                    await SubmitInlineFormAsync(device, control.Entry, actionCaption, inputs, groupView);
                }
                finally
                {
                    submitting = false;
                    sendButton.IsEnabled = true;
                }
            });
        }

        sendButton.Click += (_, _) => TriggerSubmit();
        formStack.Children.Add(sendButton);

        foreach (var editor in inputs.Values.OfType<TextBox>())
        {
            editor.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    TriggerSubmit();
                }
            };
        }

        var card = new Border
        {
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 4, 0, 4),
            Child = formStack
        }.WithDynamicCard();

        groupView.FormHost.Children.Add(card);
        _activeInlineForm = card;
        _activeInlineVerb = control.Entry.Name;
        firstInput?.Focus();
    }

    private void CloseActiveInlineForm()
    {
        if (_activeInlineForm is { Parent: Panel parent })
        {
            parent.Children.Remove(_activeInlineForm);
        }

        _activeInlineForm = null;
        _activeInlineVerb = null;
    }

    private static FrameworkElement CreateArgEditor(AppCommandEntry entry, AppCommandArgument argument)
    {
        if (argument.Kind == "enum" && argument.Values.Count > 0)
        {
            var combo = new ComboBox { MinWidth = 140 };
            if (KitApp.Host is not null)
            {
                combo.SetResourceReference(FrameworkElement.StyleProperty, "Kit.ComboBox");
            }

            combo.Items.Add(string.Empty);
            foreach (var value in argument.Values)
            {
                combo.Items.Add(value);
            }

            combo.SelectedIndex = argument.Required && argument.Values.Count > 0 ? 1 : 0;
            return combo;
        }

        if (argument.Kind == "bool")
        {
            var check = new CheckBox { IsThreeState = !argument.Required, IsChecked = argument.Required ? false : null };
            if (KitApp.Host is not null)
            {
                check.SetResourceReference(FrameworkElement.StyleProperty, "Kit.CheckBox");
            }

            return check;
        }

        var box = new TextBox { MinWidth = 180, MaxWidth = 360 };
        if (KitApp.Host is not null)
        {
            box.SetResourceReference(FrameworkElement.StyleProperty, "Kit.TextBox");
        }

        if (RemoteControlText.IsTerminalText(entry, argument.Name))
        {
            box.Width = 340;
            box.FlowDirection = System.Windows.FlowDirection.LeftToRight;
        }

        return box;
    }

    private Task SubmitInlineFormAsync(
        ExchangeDeviceRecord device,
        AppCommandEntry entry,
        string actionCaption,
        Dictionary<string, FrameworkElement> inputs,
        GroupView groupView)
    {
        var args = new JsonObject();
        var invalid = false;
        foreach (var (name, editor) in inputs)
        {
            var argDef = entry.FindArgument(name);
            switch (editor)
            {
                case ComboBox combo when combo.SelectedItem is string s && s.Length > 0:
                    args[name] = s;
                    break;
                case CheckBox check when check.IsChecked is { } flag:
                    args[name] = flag;
                    break;
                case TextBox box:
                    var text = box.Text.Trim();
                    if (text.Length == 0)
                    {
                        break;
                    }

                    if (argDef?.Kind == "int")
                    {
                        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                        {
                            args[name] = number;
                        }
                        else
                        {
                            invalid = true;
                        }
                    }
                    else
                    {
                        args[name] = text;
                    }

                    break;
            }
        }

        if (invalid)
        {
            groupView.StatusText.Visibility = Visibility.Visible;
            groupView.StatusText.Text = LocalizationService.Get("RemoteOutcomeBadArgument");
            AutomationProperties.SetAutomationId(groupView.StatusText, $"answer.{entry.Name.Replace(' ', '-')}");
            AnnounceStatus(groupView.StatusText);
            return Task.CompletedTask;
        }

        var delay = args.TryGetPropertyValue("delay-seconds", out var delayNode) && delayNode is JsonValue dv && dv.TryGetValue<int>(out var ds)
            ? ds
            : 0;
        return SendPanelCommandAsync(device, entry, actionCaption, args, delay, groupView);
    }

    private void RenderListRows(ExchangeDeviceRecord device, string listVerb, JsonElement data, GroupView groupView)
    {
        groupView.RowsHost.Children.Clear();
        var rows = RemoteControlPanelModel.ExtractListRows(listVerb, data);
        if (rows.Count == 0)
        {
            var empty = new TextBlock
            {
                Text = LocalizationService.Get("RemoteListEmpty"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2)
            };
            empty.SetResourceReference(TextBlock.ForegroundProperty, KitApp.Host is not null ? "Theme.TextMuted" : "MutedBrush");
            groupView.RowsHost.Children.Add(empty);
            return;
        }

        var spec = RemoteControlPanelModel.Build(_currentVerbs, Controller.HasActivePowerCountdown(device.DeviceId));
        var control = spec.Groups.SelectMany(g => g.Controls).FirstOrDefault(c => c.Entry.Name == listVerb);
        var actions = control?.RowActions ?? [];

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var rowGrid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelText = string.IsNullOrWhiteSpace(row.Secondary) ? row.Label : $"{row.Label} ({row.Secondary})";
            var label = new TextBlock { Text = labelText, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(label, 0);
            rowGrid.Children.Add(label);

            var actionWrap = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var action in actions)
            {
                var actionCaption = RemoteControlText.VerbCaption(action);
                var btn = BuildAsyncActionButton(
                    actionCaption,
                    $"do.{action.Name.Replace(' ', '-')}.{i + 1}",
                    nameof(SendPanelCommandAsync),
                    () => SendPanelCommandAsync(
                        device, action, $"{actionCaption} - {row.Label}",
                        new JsonObject { [row.ActionArgName] = row.ActionArgValue }, 0, groupView));
                btn.Margin = new Thickness(6, 0, 0, 0);
                actionWrap.Children.Add(btn);
            }

            Grid.SetColumn(actionWrap, 1);
            rowGrid.Children.Add(actionWrap);
            groupView.RowsHost.Children.Add(rowGrid);
        }
    }

    private static Button CreateActionButton(string caption, string automationId)
    {
        var button = new Button
        {
            Content = caption,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(10, 5, 10, 5),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        AutomationProperties.SetName(button, caption);
        AutomationProperties.SetAutomationId(button, automationId);
        return button;
    }

    private static Button BuildActionButton(string caption, string automationId, Action onClick)
    {
        var button = CreateActionButton(caption, automationId);
        button.Click += (_, _) => onClick();
        return button;
    }

    private static Button BuildAsyncActionButton(
        string caption, string automationId, string handlerName, Func<Task> onClickAsync)
    {
        var button = CreateActionButton(caption, automationId);
        var inFlight = false;
        button.Click += (_, _) =>
        {
            if (inFlight || !button.IsEnabled)
            {
                return;
            }

            HandlerBoundary.Run(handlerName, async () =>
            {
                inFlight = true;
                button.IsEnabled = false;
                try
                {
                    await onClickAsync();
                }
                finally
                {
                    inFlight = false;
                    button.IsEnabled = true;
                }
            });
        };
        return button;
    }

    private static string? GroupAutomationId(RemotePanelGroup group) => group switch
    {
        RemotePanelGroup.Sound => "g-sound",
        RemotePanelGroup.Screen => "g-screen",
        RemotePanelGroup.Power => "g-power",
        RemotePanelGroup.Find => "g-find",
        RemotePanelGroup.Broadcasts => "g-broadcasts",
        RemotePanelGroup.Shares => "g-shares",
        RemotePanelGroup.Schedule => "g-schedule",
        RemotePanelGroup.Terminal => "g-terminal",
        _ => null
    };
}

file static class PanelBorderExtensions
{
    internal static Border WithDynamicBorder(this Border border)
    {
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        return border;
    }

    internal static Border WithDynamicCard(this Border border)
    {
        border.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        return border;
    }
}
