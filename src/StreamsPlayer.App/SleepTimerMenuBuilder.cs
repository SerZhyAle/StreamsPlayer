using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0401: populates a sleep-timer menu (either a standalone <see cref="ContextMenu"/> or a submenu
/// <see cref="MenuItem"/>) with the same presets and inline clock-time entry used by the inline radio timer.
/// </summary>
internal static class SleepTimerMenuBuilder
{
    internal static void Populate(
        ItemCollection items,
        bool isActive,
        Action<DateTimeOffset> onSet,
        Action onInvalidTime,
        Action onCancel,
        Action closeMenu)
    {
        items.Clear();
        foreach (var minutes in SleepTimerPlan.PresetMinutes)
        {
            var presetMinutes = minutes;
            var item = new MenuItem { Header = LocalizationService.Format("SleepTimerMinutes", presetMinutes) };
            item.Click += (_, _) =>
            {
                if (SleepTimerPlan.FromDuration(DateTimeOffset.Now, TimeSpan.FromMinutes(presetMinutes)) is { } deadline)
                {
                    onSet(deadline);
                }
            };
            items.Add(item);
        }

        items.Add(new Separator());

        var timeBox = new TextBox { Width = 70, Margin = new Thickness(6, 0, 0, 0), MaxLength = 5 };
        timeBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
            {
                return;
            }

            e.Handled = true;
            if (SleepTimerPlan.ParseLocalTime(timeBox.Text) is not { } localTime)
            {
                onInvalidTime();
                return;
            }

            closeMenu();
            onSet(SleepTimerPlan.FromLocalTime(DateTimeOffset.Now, localTime, TimeZoneInfo.Local));
        };

        var timePanel = new StackPanel { Orientation = Orientation.Horizontal };
        timePanel.Children.Add(new TextBlock
        {
            Text = LocalizationService.Get("SleepTimerAtTime"),
            VerticalAlignment = VerticalAlignment.Center
        });
        timePanel.Children.Add(timeBox);
        items.Add(new MenuItem { Header = timePanel, StaysOpenOnClick = true });

        if (isActive)
        {
            items.Add(new Separator());
            var cancel = new MenuItem { Header = LocalizationService.Get("SleepTimerCancel") };
            cancel.Click += (_, _) => onCancel();
            items.Add(cancel);
        }
    }
}
