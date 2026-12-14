using System.Buffers;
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
        var span = text.AsSpan();
        var index = 0;
        var needsEscape = false;
        while (index < span.Length)
        {
            if (Rune.DecodeFromUtf16(span[index..], out var rune, out var consumed) != OperationStatus.Done || IsHidden(rune))
            {
                needsEscape = true;
                break;
            }

            index += consumed;
        }

        if (!needsEscape)
        {
            return text;
        }

        var shown = new StringBuilder(text.Length + 16);
        shown.Append(span[..index]);
        while (index < span.Length)
        {
            if (Rune.DecodeFromUtf16(span[index..], out var rune, out var consumed) == OperationStatus.Done)
            {
                if (IsHidden(rune))
                {
                    shown.Append("<U+").Append(rune.Value.ToString("X4", CultureInfo.InvariantCulture)).Append('>');
                }
                else
                {
                    shown.Append(span.Slice(index, consumed));
                }

                index += consumed;
            }
            else
            {
                shown.Append("<U+").Append(((int)span[index]).ToString("X4", CultureInfo.InvariantCulture)).Append('>');
                index++;
            }
        }

        return shown.ToString();
    }

    private static bool IsHidden(Rune rune)
    {
        if (rune.Value == '\t')
        {
            return false;
        }

        var category = Rune.GetUnicodeCategory(rune);
        if (category is UnicodeCategory.Control
            or UnicodeCategory.Format
            or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.PrivateUse
            or UnicodeCategory.Surrogate
            or UnicodeCategory.OtherNotAssigned)
        {
            return true;
        }

        return rune.Value is 0x034F
            or 0x115F
            or 0x1160
            or 0x17B4
            or 0x17B5
            or (>= 0x180B and <= 0x180F)
            or 0x2800
            or 0x3164
            or (>= 0xFE00 and <= 0xFE0F)
            or 0xFFA0
            or (>= 0xE0000 and <= 0xE0FFF);
    }
}
