using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Sza.UiKit.Dialogs;
using Sza.UiKit.Model;
using Sza.UiKit.Rows;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0354: shared modal dialog bridge between StreamsPlayer callers and <c>Sza.UiKit 0.6.0</c>
/// (<see cref="KitDialogs"/>, modal <see cref="KitWindow"/> canvas shells, and kit surface tokens).
/// </summary>
internal static class KitDialogHelper
{
    internal static IntPtr OwnerHandle(Window? owner) =>
        owner is { IsVisible: true, WindowState: not WindowState.Minimized }
            ? new WindowInteropHelper(owner).Handle
            : IntPtr.Zero;

    internal static DialogOutcome ShowDialog(Window? owner, DialogSpec spec)
    {
        StreamsPlayerKitBootstrap.Ensure();
        return KitDialogs.Show(OwnerHandle(owner), spec);
    }

    internal static DialogOutcome ShowQuestion(
        Window? owner,
        string id,
        string title,
        string message,
        Tone severity,
        DialogAnswer[] answers,
        string? detail = null,
        Func<IReadOnlyList<string>>? details = null,
        string? helpSurface = null)
    {
        var spec = new QuestionDialog(id, title, message)
        {
            Severity = severity,
            Detail = detail,
            Details = details,
            HelpSurface = helpSurface,
            Answers = answers
        };
        return ShowDialog(owner, spec);
    }

    internal static object? ShowModalCanvas(
        Window? owner,
        string id,
        string title,
        int defaultWidth,
        int defaultHeight,
        int minWidth,
        int minHeight,
        Func<IPageSession, FrameworkElement> createBody,
        string? helpSurface = null,
        Func<bool>? mayClose = null,
        Action? onClosed = null,
        Func<StatusLine?>? statusLine = null)
    {
        StreamsPlayerKitBootstrap.Ensure();
        var spec = new WindowSpec(
            id,
            () => title,
            () => NavTree.Single(new PageNode(id, title, string.Empty)
            {
                Content = () => new CustomPage
                {
                    Create = createBody,
                    Subscribe = onClosed is null ? null : _ => new ActionDisposable(onClosed)
                }
            }))
        {
            Kind = WindowKind.Canvas,
            Modal = true,
            Searchable = false,
            DefaultWidth = defaultWidth,
            DefaultHeight = defaultHeight,
            MinWidth = minWidth,
            MinHeight = minHeight,
            HelpSurface = helpSurface,
            MayClose = mayClose,
            StatusLine = statusLine
        };

        return KitApp.OpenModal(spec, OwnerHandle(owner));
    }

    internal static Button CreateLinkButton(string caption, string? toolTip, Action onClick)
    {
        var button = new LinkButton
        {
            Content = caption,
            ToolTip = toolTip,
            VerticalAlignment = VerticalAlignment.Center
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, "SettingsLinkButton");
        AutomationProperties.SetName(button, caption);
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>
    /// A password box of a settings row as the kit draws its own: the kit style, at the editor width of the text
    /// fields around it. Without a width a custom row gives the box only the few pixels its empty content needs.
    /// </summary>
    internal static FrameworkElement AsSettingsEditor(PasswordBox box)
    {
        box.SetResourceReference(FrameworkElement.StyleProperty, "Kit.PasswordBox");
        var editor = new CappedWidth { Child = box, VerticalAlignment = VerticalAlignment.Center, Tag = KitSettingsLook.BesideCaption };
        editor.SetResourceReference(CappedWidth.LimitProperty, "Metric.EditorMaxWidth");
        return editor;
    }

    internal static Thickness DialogPadding()
    {
        var pad = KitApp.Host?.Metrics().DialogPad ?? 16.0;
        return new Thickness(pad);
    }

    internal static double MetricGap() => KitApp.Host?.Metrics().Gap ?? 8.0;

    internal static double MetricGroupGap() => KitApp.Host?.Metrics().GroupGap ?? 12.0;

    internal static void ApplyKitDialogSurface(Window window)
    {
        StreamsPlayerKitBootstrap.Ensure();
        WindowTitleBar.Follow(window);
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        window.Language = XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag);
        window.SetResourceReference(Control.BackgroundProperty, "Theme.SurfaceWindow");
        window.SetResourceReference(Control.ForegroundProperty, "Theme.TextPrimary");
        window.SetResourceReference(Control.FontSizeProperty, "Metric.Text");
    }

    private sealed class ActionDisposable(Action onDispose) : IDisposable
    {
        private Action? _onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
