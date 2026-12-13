using System.Globalization;
using System.Text;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0342: text another device wrote, as a person is shown it before allowing it and when reading what ran.
/// A control, zero-width or bidirectional-formatting character would let the text on screen differ from the text that is
/// used, so each is written out as <c>&lt;U+XXXX&gt;</c>. The stored text is never changed.
/// </summary>
public static class VisibleText
{
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Any(IsHidden))
        {
            return text;
        }

        var shown = new StringBuilder(text.Length + 16);
        foreach (var character in text)
        {
            if (IsHidden(character))
            {
                shown.Append("<U+").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture)).Append('>');
            }
            else
            {
                shown.Append(character);
            }
        }

        return shown.ToString();
    }

    private static bool IsHidden(char character) =>
        (character != '\t' && char.IsControl(character))
        || character is '\u061C' or '\uFEFF'
            or (>= '\u200B' and <= '\u200F')
            or (>= '\u2028' and <= '\u202E')
            or (>= '\u2060' and <= '\u2069');
}
