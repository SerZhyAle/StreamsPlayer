using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>STRWIN-0368: the rail's identity inks stay at 3:1 or better on every fill they are drawn on.</summary>
public sealed class InkContrastTests
{
    private static readonly InkColor White = new(255, 255, 255);
    private static readonly InkColor Black = new(0, 0, 0);

    [Fact]
    public void RatioSpansTheWholeScaleAndIgnoresTheOrder()
    {
        Assert.Equal(21.0, InkContrast.Ratio(White, Black), 3);
        Assert.Equal(InkContrast.Ratio(White, Black), InkContrast.Ratio(Black, White), 6);
        Assert.Equal(1.0, InkContrast.Ratio(White, White), 6);
    }

    [Fact]
    public void AnInkThatIsAlreadyReadableIsReturnedUnchanged()
    {
        var ink = new InkColor(120, 189, 255);
        Assert.Equal(ink, InkContrast.Readable(ink, White, [new InkColor(16, 24, 34)]));
    }

    [Fact]
    public void AnInkTooCloseToTheFillMovesTowardTheTextOnlyAsFarAsNeeded()
    {
        var ink = new InkColor(255, 118, 118);
        var fill = new InkColor(72, 111, 160);
        Assert.True(InkContrast.Ratio(ink, fill) < InkContrast.GlyphMinimum);

        var readable = InkContrast.Readable(ink, White, [fill]);

        Assert.True(InkContrast.Ratio(readable, fill) >= InkContrast.GlyphMinimum);
        Assert.NotEqual(White, readable);
        Assert.True(readable.R > readable.G, "The adjusted ink no longer carries the hue of its page.");
    }

    [Fact]
    public void TheTextInkIsTheLastResort()
    {
        var fill = new InkColor(119, 119, 119);
        Assert.Equal(fill, InkContrast.Readable(fill, fill, [fill]));
    }
}
