namespace StreamsPlayer.Core;

/// <summary>An opaque sRGB colour, kept free of any UI framework type.</summary>
public readonly record struct InkColor(byte R, byte G, byte B);

/// <summary>
/// STRWIN-0368: keeps an identity ink readable on the fills it is really drawn on
/// (<c>SETTINGS-NAVIGATION</c> section 2 rule 3: at least 3:1 on normal, hover and selected fills).
/// </summary>
public static class InkContrast
{
    /// <summary>The least contrast of a glyph that carries meaning against its fill.</summary>
    public const double GlyphMinimum = 3.0;

    private const int BlendSteps = 20;

    public static double Ratio(InkColor first, InkColor second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// The identity ink itself when it already reaches <paramref name="minimum"/> on every fill; otherwise the
    /// nearest blend of it toward <paramref name="text"/>, the role the caption beside it is drawn in.
    /// </summary>
    public static InkColor Readable(InkColor ink, InkColor text, IReadOnlyCollection<InkColor> fills, double minimum = GlyphMinimum)
    {
        ArgumentNullException.ThrowIfNull(fills);
        for (var step = 0; step < BlendSteps; step++)
        {
            var candidate = Blend(ink, text, (double)step / BlendSteps);
            if (fills.All(fill => Ratio(candidate, fill) >= minimum))
            {
                return candidate;
            }
        }

        return text;
    }

    private static InkColor Blend(InkColor from, InkColor to, double share) =>
        new(Channel(from.R, to.R, share), Channel(from.G, to.G, share), Channel(from.B, to.B, share));

    private static byte Channel(byte from, byte to, double share) =>
        (byte)Math.Round(from + ((to - from) * share), MidpointRounding.AwayFromZero);

    private static double Luminance(InkColor color) =>
        (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

    private static double Linear(byte channel)
    {
        var value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }
}
