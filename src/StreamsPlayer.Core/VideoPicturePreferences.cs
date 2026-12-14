namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0401: aspect ratio and fill modes offered in the video player.
/// </summary>
public enum VideoAspectMode
{
    Default,
    Ratio16x9,
    Ratio4x3,
    Fill
}

/// <summary>
/// STRWIN-0401: live deinterlacing toggle modes for engines that support switching without restart.
/// </summary>
public enum VideoDeinterlaceMode
{
    Auto,
    Off
}

/// <summary>
/// The per-channel picture preferences remembered locally for a video stream.
/// </summary>
public readonly record struct VideoPictureSettings(
    VideoAspectMode AspectMode,
    VideoDeinterlaceMode DeinterlaceMode)
{
    public static VideoPictureSettings Default { get; } = new(VideoAspectMode.Default, VideoDeinterlaceMode.Auto);

    public bool IsDefault =>
        AspectMode == VideoAspectMode.Default && DeinterlaceMode == VideoDeinterlaceMode.Auto;
}

/// <summary>
/// One persisted per-channel picture preference entry, keyed by normalized stream URL.
/// </summary>
public sealed record ChannelPicturePreference(
    string Url,
    VideoAspectMode AspectMode,
    VideoDeinterlaceMode DeinterlaceMode,
    DateTimeOffset UpdatedAt);

/// <summary>
/// STRWIN-0401: pure rules for per-channel local picture preferences and quick cycling.
/// Stored in a sibling file beside <c>quality-memory.json</c> so catalog refreshes never lose
/// channels and preference writes never rewrite the full catalog document.
/// </summary>
public static class VideoPicturePreferences
{
    /// <summary>Maximum number of channels remembered locally, most-recently-updated first.</summary>
    public const int MaxSources = 500;

    /// <summary>Recalls the saved picture settings for <paramref name="url"/>, or <see cref="VideoPictureSettings.Default"/>.</summary>
    public static VideoPictureSettings Recall(IEnumerable<ChannelPicturePreference> entries, string url)
    {
        var identity = CatalogUrlIdentity.Normalize(url);
        if (identity.Length == 0)
        {
            return VideoPictureSettings.Default;
        }

        var entry = entries.FirstOrDefault(item =>
            string.Equals(CatalogUrlIdentity.Normalize(item.Url), identity, StringComparison.Ordinal));
        return entry is null
            ? VideoPictureSettings.Default
            : new VideoPictureSettings(entry.AspectMode, entry.DeinterlaceMode);
    }

    /// <summary>
    /// Updates <paramref name="entries"/> for <paramref name="url"/>. Saving <see cref="VideoPictureSettings.Default"/>
    /// removes the channel's entry so resetting to Default leaves no stale record behind.
    /// </summary>
    public static IReadOnlyList<ChannelPicturePreference> Record(
        IEnumerable<ChannelPicturePreference> entries,
        string url,
        VideoPictureSettings settings,
        DateTimeOffset now)
    {
        var identity = CatalogUrlIdentity.Normalize(url);
        var kept = entries
            .Where(entry => identity.Length == 0
                || !string.Equals(CatalogUrlIdentity.Normalize(entry.Url), identity, StringComparison.Ordinal))
            .ToList();

        if (identity.Length > 0 && !settings.IsDefault)
        {
            kept.Add(new ChannelPicturePreference(identity, settings.AspectMode, settings.DeinterlaceMode, now));
        }

        return kept
            .OrderByDescending(entry => entry.UpdatedAt)
            .Take(MaxSources)
            .ToArray();
    }

    /// <summary>Advances to the next aspect mode in menu order: Default -&gt; 16:9 -&gt; 4:3 -&gt; Fill -&gt; Default.</summary>
    public static VideoAspectMode CycleAspect(VideoAspectMode current) => current switch
    {
        VideoAspectMode.Default => VideoAspectMode.Ratio16x9,
        VideoAspectMode.Ratio16x9 => VideoAspectMode.Ratio4x3,
        VideoAspectMode.Ratio4x3 => VideoAspectMode.Fill,
        _ => VideoAspectMode.Default
    };

    /// <summary>Toggles deinterlacing between Auto and Off.</summary>
    public static VideoDeinterlaceMode ToggleDeinterlace(VideoDeinterlaceMode current) =>
        current == VideoDeinterlaceMode.Off ? VideoDeinterlaceMode.Auto : VideoDeinterlaceMode.Off;
}
