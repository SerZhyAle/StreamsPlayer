using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0398: pure-Core unit tests for <see cref="TrayRadioTooltip"/> and the <see cref="CatalogState.MinimizeToTray"/> default.
/// </summary>
public sealed class TrayRadioTooltipTests
{
    [Fact]
    public void CatalogState_defaults_MinimizeToTray_to_false()
    {
        var state = new CatalogState();

        Assert.False(state.MinimizeToTray);
    }

    [Fact]
    public void Format_returns_stopped_text_when_no_station_is_playing()
    {
        var result = TrayRadioTooltip.Format("STREAMS Player - Stopped", stationTitle: null, trackTitle: null);

        Assert.Equal("STREAMS Player - Stopped", result);
    }

    [Fact]
    public void Format_returns_station_name_when_track_is_absent()
    {
        var result = TrayRadioTooltip.Format("STREAMS Player - Stopped", "Jazz FM", trackTitle: null);

        Assert.Equal("Jazz FM", result);
    }

    [Fact]
    public void Format_combines_station_and_track_with_plain_hyphen()
    {
        var result = TrayRadioTooltip.Format("STREAMS Player - Stopped", "Jazz FM", "Miles Davis - So What");

        Assert.Equal("Jazz FM - Miles Davis - So What", result);
    }

    [Fact]
    public void Format_prefers_status_override_when_reconnecting_or_connecting()
    {
        var result = TrayRadioTooltip.Format(
            "STREAMS Player - Stopped",
            "Jazz FM",
            "Miles Davis - So What",
            statusOverride: "Reconnecting to Jazz FM.. (attempt 1 of 3)");

        Assert.Equal("Reconnecting to Jazz FM.. (attempt 1 of 3)", result);
    }

    [Fact]
    public void Format_collapses_control_characters_and_multiline_whitespace()
    {
        var result = TrayRadioTooltip.Format("STREAMS Player - Stopped", "Jazz\r\nFM\tLive", "Track\nTitle");

        Assert.Equal("Jazz FM Live - Track Title", result);
    }

    [Fact]
    public void Clamp_enforces_NotifyIconData_127_char_limit_with_two_dot_ellipsis()
    {
        var longText = new string('A', 200);

        var result = TrayRadioTooltip.Clamp(longText);

        Assert.True(result.Length <= TrayRadioTooltip.MaximumLength);
        Assert.EndsWith(TrayRadioTooltip.Ellipsis, result, StringComparison.Ordinal);
        Assert.DoesNotContain("...", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Clamp_never_splits_a_surrogate_pair()
    {
        // 124 ASCII chars + 2-code-unit emoji (126 total) + more text => limit is 125 before "..",
        // so the emoji starting at index 124 must be dropped whole rather than leaving a lone high surrogate.
        var text = new string('x', 124) + "\U0001F3B5" + " trailing song title";

        var result = TrayRadioTooltip.Clamp(text);

        Assert.True(result.Length <= TrayRadioTooltip.MaximumLength);
        Assert.EndsWith(TrayRadioTooltip.Ellipsis, result, StringComparison.Ordinal);
        Assert.DoesNotContain(result, char.IsSurrogate);
    }
}
