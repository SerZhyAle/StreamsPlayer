using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0231 (<c>BUTTONS</c> 2.4 section 3 rule 3 &amp; section 4 rule 3): reserves the widest known caption
/// width on stateful buttons (Mute/Unmute, Fullscreen/Exit, Stop/Resume, Sleep timer countdown) so state
/// transitions never shift neighbouring controls.
/// </summary>
internal static class ButtonStateWidth
{
    public static void Reserve(ButtonBase button, params string[] localizationKeys) =>
        Reserve(button, hasTrailingMarker: false, localizationKeys);

    public static void Reserve(ButtonBase button, bool hasTrailingMarker, params string[] localizationKeys)
    {
        var captions = localizationKeys.Select(LocalizationService.Get).ToArray();
        ReserveCaptions(button, hasTrailingMarker, captions);
    }

    public static void ReserveCaptions(ButtonBase button, bool hasTrailingMarker, params string[] captions)
    {
        var metrics = UiProfileService.Metrics;
        var typeface = new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch);
        var fontSize = button.FontSize > 0 ? button.FontSize : metrics.FontSize;
        var pixelsPerDip = VisualTreeHelper.GetDpi(button).PixelsPerDip;
        if (pixelsPerDip <= 0)
        {
            pixelsPerDip = 1.0;
        }

        double maxTextWidth = 0;
        foreach (var caption in captions)
        {
            if (string.IsNullOrEmpty(caption))
            {
                continue;
            }

            var formatted = new FormattedText(
                caption,
                CultureInfo.CurrentUICulture,
                button.FlowDirection,
                typeface,
                fontSize,
                Brushes.Transparent,
                pixelsPerDip);
            if (formatted.WidthIncludingTrailingWhitespace > maxTextWidth)
            {
                maxTextWidth = formatted.WidthIncludingTrailingWhitespace;
            }
        }

        var chromeWidth = metrics.ButtonPaddingX * 2
            + metrics.BorderWidth * 2
            + metrics.GlyphSize
            + (maxTextWidth > 0 ? metrics.GlyphGap : 0)
            + (hasTrailingMarker ? metrics.GlyphGap + metrics.MarkerSize : 0)
            + 2;

        button.MinWidth = Math.Ceiling(Math.Max(metrics.TargetHeight, chromeWidth + maxTextWidth));
    }
}
