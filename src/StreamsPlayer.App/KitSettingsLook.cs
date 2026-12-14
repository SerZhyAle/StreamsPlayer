using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using StreamsPlayer.Core;
using Sza.UiKit.Glyphs;
using Sza.UiKit.Shell;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0368: the parts of the settings window's look that <c>Sza.UiKit 0.6.0</c> does not draw by itself:
/// the identity inks of the rail, a button row without the caption its own button repeats, even gaps between the
/// buttons of a wrapped row, an app-drawn field beside its caption, and drop-down lists of one width.
/// </summary>
/// <remarks>
/// The kit declares <c>PageNode.IdentityInk</c> but its rail ignores it, and its rows have no switch for the rest,
/// so this class corrects the drawn tree after each layout pass. Every change is idempotent, and a part that
/// a later kit renames is skipped: the window then looks as the kit draws it, and nothing breaks.
/// </remarks>
internal sealed class KitSettingsLook
{
    private const string ChoiceStyleKey = "Kit.ComboBox";
    private const string RailItemType = "NavRailItem";
    private const string RowType = "SettingRow";
    private const string CommandStripType = "RowCommandStrip";

    /// <summary>
    /// The <see cref="FrameworkElement.Tag"/> of a field a custom row draws itself. The kit puts every custom editor
    /// under its caption; a marked one goes beside it, into the column where the kit's own fields stand.
    /// </summary>
    internal static readonly object BesideCaption = new();

    private readonly KitWindow _window;
    private bool _detached;

    private KitSettingsLook(KitWindow window) => _window = window;

    internal static IDisposable Attach(KitWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.TryFindResource(ChoiceStyleKey) is Style { TargetType: { } target } kitStyle && target == typeof(ComboBox))
        {
            var evenWidth = new Style(typeof(ComboBox), kitStyle);
            evenWidth.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, new DynamicResourceExtension("Metric.EditorMaxWidth")));
            window.Resources[ChoiceStyleKey] = evenWidth;
        }

        var look = new KitSettingsLook(window);
        window.LayoutUpdated += look.OnLayoutUpdated;
        window.Closed += look.OnClosed;
        return new Attachment(look.Detach);
    }

    private void OnLayoutUpdated(object? sender, EventArgs e) => Visit(_window);

    private void OnClosed(object? sender, EventArgs e) => Detach();

    private void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        _window.LayoutUpdated -= OnLayoutUpdated;
        _window.Closed -= OnClosed;
    }

    private sealed class Attachment(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }

    private static void Visit(DependencyObject node)
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            switch (child)
            {
                case UIElement { Visibility: Visibility.Collapsed }:
                    break;
                case ListBoxItem item when item.GetType().Name == RailItemType:
                    InkDestination(item);
                    break;
                case Control row when row.GetType().Name == RowType:
                    TidyRow(row);
                    break;
                default:
                    Visit(child);
                    break;
            }
        }
    }

    private static void InkDestination(ListBoxItem item)
    {
        if (FindDescendant<KitGlyph>(item, static _ => true) is not { } glyph
            || KitSettingsShell.Pages.FirstOrDefault(page => page.Glyph == glyph.GlyphId) is not { } page)
        {
            return;
        }

        if (ThemeService.IsHighContrast || !ThemeService.TryGetCurrentColor(page.IdentityInk, out var identity))
        {
            glyph.ClearValue(KitGlyph.InkProperty);
            return;
        }

        var own = OpaqueColor(item.Background);
        var selection = ResourceColor(item, "Theme.SelectionFill");
        var selected = own is not null && own == selection;
        InkColor[] fills = selected
            ? [ToInk(selection!.Value)]
            : [.. new[] { SurfaceBehind(item), ResourceColor(item, "Theme.ControlHover") }.OfType<Color>().Select(ToInk)];
        var text = ResourceColor(item, selected ? "Theme.SelectionInk" : "Theme.TextPrimary") ?? identity;
        var ink = InkContrast.Readable(ToInk(identity), ToInk(text), fills);
        var color = Color.FromRgb(ink.R, ink.G, ink.B);
        if (glyph.Ink is SolidColorBrush current && current.Color == color)
        {
            return;
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        glyph.Ink = brush;
    }

    private static void TidyRow(Control row)
    {
        if (row.Template is not { } template
            || template.FindName("PART_Editor", row) is not FrameworkElement editor
            || template.FindName("PART_Caption", row) is not TextBlock caption
            || template.FindName("PART_CaptionGap", row) is not FrameworkElement captionGap
            || template.FindName("PART_EditorLine", row) is not FrameworkElement line)
        {
            return;
        }

        if (FindDescendant<WrapPanel>(editor, static panel => panel.GetType().Name == CommandStripType) is { } strip)
        {
            SpaceButtons(strip);
            HideRepeatedCaption(strip, caption, captionGap, line);
        }
        else if (FindDescendant<FrameworkElement>(editor, static element => ReferenceEquals(element.Tag, BesideCaption)) is not null)
        {
            PutBesideCaption(caption, captionGap, line);
        }
    }

    private static void PutBesideCaption(TextBlock caption, FrameworkElement captionGap, FrameworkElement line)
    {
        if (Grid.GetRow(line) == Grid.GetRow(caption) && Grid.GetColumnSpan(caption) == 1)
        {
            return;
        }

        Grid.SetColumnSpan(caption, 1);
        caption.VerticalAlignment = VerticalAlignment.Center;
        captionGap.Visibility = Visibility.Visible;
        Grid.SetRow(line, Grid.GetRow(caption));
        Grid.SetColumn(line, 2);
        Grid.SetColumnSpan(line, 1);
    }

    private static void HideRepeatedCaption(
        WrapPanel strip, TextBlock caption, FrameworkElement captionGap, FrameworkElement line)
    {
        // The model keeps the caption: the settings search shows it as the title of a hit.
        var repeated = !string.IsNullOrEmpty(caption.Text)
            && strip.Children.OfType<Button>().Any(button =>
                string.Equals(AutomationProperties.GetName(button), caption.Text, StringComparison.Ordinal));
        var hidden = caption.ReadLocalValue(UIElement.VisibilityProperty) is Visibility.Collapsed;
        if (repeated == hidden)
        {
            return;
        }

        if (repeated)
        {
            caption.Visibility = Visibility.Collapsed;
            captionGap.Visibility = Visibility.Collapsed;
            Grid.SetColumn(line, 0);
            Grid.SetColumnSpan(line, 3);
            return;
        }

        caption.ClearValue(UIElement.VisibilityProperty);
        captionGap.ClearValue(UIElement.VisibilityProperty);
        line.ClearValue(Grid.ColumnProperty);
        line.ClearValue(Grid.ColumnSpanProperty);
    }

    /// <summary>
    /// The kit separates buttons with spacer elements, so a wrapped line starts with one and lines touch each other.
    /// The gap goes to the buttons instead; the strip gives the last line's gap back, so a single line keeps its height.
    /// </summary>
    private static void SpaceButtons(WrapPanel strip)
    {
        var gap = KitDialogHelper.MetricGap();
        var lineGap = gap / 2.0;
        var buttonMargin = new Thickness(0, 0, gap, lineGap);
        foreach (UIElement child in strip.Children)
        {
            if (child is Button button)
            {
                if (button.Margin != buttonMargin)
                {
                    button.Margin = buttonMargin;
                }
            }
            else if (child is Border { IsHitTestVisible: false, Visibility: not Visibility.Collapsed } spacer)
            {
                spacer.Visibility = Visibility.Collapsed;
            }
        }

        var stripMargin = new Thickness(0, 0, 0, -lineGap);
        if (strip.Margin != stripMargin)
        {
            strip.Margin = stripMargin;
        }
    }

    private static T? FindDescendant<T>(DependencyObject node, Func<T, bool> matches)
        where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is T candidate && matches(candidate))
            {
                return candidate;
            }

            if (FindDescendant(child, matches) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static Color? SurfaceBehind(DependencyObject element)
    {
        for (var node = VisualTreeHelper.GetParent(element); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            var background = node switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                Control control => control.Background,
                _ => null
            };
            if (OpaqueColor(background) is { } color)
            {
                return color;
            }
        }

        return null;
    }

    private static Color? ResourceColor(FrameworkElement element, string key) =>
        OpaqueColor(element.TryFindResource(key) as Brush);

    private static Color? OpaqueColor(Brush? brush) =>
        brush is SolidColorBrush { Color: { A: 255 } color } ? color : null;

    private static InkColor ToInk(Color color) => new(color.R, color.G, color.B);
}
