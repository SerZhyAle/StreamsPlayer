using System;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0341: the local toast notifications of <c>REMOTE-CONTROL</c> rule 19 (<c>device notify</c>) and rule 22 /
/// WINDOW.md section 5b (the power countdown) - a toast of the product's own, topmost, that does not take the focus
/// from the program a person is typing in. When the platform shows none (notifications are off) the caller is told so:
/// a power countdown that cannot be shown cannot be cancelled either, and the action is not taken.
/// </summary>
internal static class AppToast
{
    /// <summary>
    /// The id the copies without a package (the setup, the portable archive, winget) show their notifications under.
    /// Windows drops a notification of an id it does not know and reports no error, so <see cref="Register"/> names it
    /// in the person's own registry first; the setup removes the key with the product.
    /// </summary>
    private const string UnpackagedAppUserModelId = "SZA.StreamsPlayer";

    private const string CountdownField = "countdown";
    private const string PowerTag = "streamsplayer-power";
    private static ToastNotification? _power;
    private static Action? _powerCancel;

    private static ToastNotifier? Notifier()
    {
        try
        {
            return Enabled(ToastNotificationManager.GetDefault().CreateToastNotifier());
        }
        catch (Exception)
        {
            // A copy without a package has no identity of its own; it uses the id it registers.
            try
            {
                Register();
                return Enabled(ToastNotificationManager.CreateToastNotifier(UnpackagedAppUserModelId));
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>The notifier when the person lets this program notify; otherwise none, because <c>Show</c> reports nothing.</summary>
    private static ToastNotifier? Enabled(ToastNotifier notifier)
    {
        try
        {
            return notifier.Setting == NotificationSetting.Enabled ? notifier : null;
        }
        catch (Exception)
        {
            // Windows learns an id without a package from its first notification and has no setting for it before that.
            return notifier;
        }
    }

    private static void Register()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
            @"Software\Classes\AppUserModelId\" + UnpackagedAppUserModelId);
        key.SetValue("DisplayName", AppCommandMessages.Product);
    }

    /// <summary>Shows one plain toast (rule 19, <c>device notify</c>); silent without
    /// <paramref name="sound"/>; false when the platform shows none.</summary>
    internal static bool ShowText(string title, string body, bool sound)
    {
        var notifier = Notifier();
        if (notifier is null)
        {
            return false;
        }

        try
        {
            var document = new XmlDocument();
            document.LoadXml($"<toast><visual><binding template=\"ToastGeneric\"><text>{Escape(title)}</text>"
                + $"<text>{Escape(body)}</text></binding></visual>"
                + (sound ? string.Empty : "<audio silent=\"true\"/>") + "</toast>");
            notifier.Show(new ToastNotification(document) { Tag = "streamsplayer-notify" });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Shows the power countdown toast (section 5b): <paramref name="title"/> is <c>power-title</c>,
    /// <paramref name="body"/> is <c>power-countdown</c>, and the one <c>power-cancel</c> action invokes
    /// <paramref name="cancel"/>. A later call with the same tag replaces the line's text (the seconds count down).
    /// False when the platform shows none - the caller must then refuse the action.
    /// </summary>
    internal static bool ShowPowerCountdown(string title, string body, Action cancel)
    {
        var notifier = Notifier();
        if (notifier is null)
        {
            return false;
        }

        try
        {
            // The seconds change inside the toast that is already there; it is shown again only when it is gone.
            var fields = new Dictionary<string, string> { [CountdownField] = body };
            if (_power is not null
                && notifier.Update(new NotificationData(fields), PowerTag) == NotificationUpdateResult.Succeeded)
            {
                return true;
            }

            var document = new XmlDocument();
            document.LoadXml("<toast scenario=\"reminder\"><visual><binding template=\"ToastGeneric\">"
                + $"<text>{Escape(title)}</text><text>{{{CountdownField}}}</text></binding></visual>"
                + $"<actions><action content=\"{Escape(LocalizationService.Get("Cancel"))}\" arguments=\"power-cancel\" "
                + "activationType=\"foreground\"/></actions></toast>");
            var notification = new ToastNotification(document) { Tag = PowerTag, Data = new NotificationData(fields) };
            _powerCancel = cancel;
            notification.Activated += (_, arguments) =>
            {
                if ((arguments as ToastActivatedEventArgs)?.Arguments == "power-cancel")
                {
                    _powerCancel?.Invoke();
                }
            };
            if (_power is { } previous)
            {
                notifier.Hide(previous);
            }

            _power = notification;
            notifier.Show(notification);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Hides the power countdown toast - its window ended without a cancel.</summary>
    internal static void HidePower()
    {
        if (_power is { } shown && Notifier() is { } notifier)
        {
            try
            {
                notifier.Hide(shown);
            }
            catch (Exception)
            {
                // The toast is gone already; the countdown ends either way.
            }
        }

        _power = null;
        _powerCancel = null;
    }

    private static string Escape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal);
}
