using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

public sealed class VideoPicturePreferencesTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Recall_ReturnsDefaultWhenAbsentOrEmpty()
    {
        Assert.Equal(VideoPictureSettings.Default, VideoPicturePreferences.Recall([], "https://example.test/live.m3u8"));
        Assert.Equal(VideoPictureSettings.Default, VideoPicturePreferences.Recall([], "   "));
    }

    [Fact]
    public void RecordAndRecall_NormalizeUrlAndPersistCustomSettings()
    {
        var custom = new VideoPictureSettings(VideoAspectMode.Ratio16x9, VideoDeinterlaceMode.Off);
        var entries = VideoPicturePreferences.Record([], "https://EXAMPLE.TEST/live.m3u8 ", custom, BaseTime);

        Assert.Single(entries);
        Assert.Equal(custom, VideoPicturePreferences.Recall(entries, "https://example.test/live.m3u8"));
    }

    [Fact]
    public void Record_ResettingToDefaultRemovesTheEntry()
    {
        var custom = new VideoPictureSettings(VideoAspectMode.Fill, VideoDeinterlaceMode.Auto);
        var saved = VideoPicturePreferences.Record([], "https://example.test/ch1.m3u8", custom, BaseTime);
        Assert.Single(saved);

        var cleared = VideoPicturePreferences.Record(saved, "https://example.test/ch1.m3u8", VideoPictureSettings.Default, BaseTime.AddMinutes(1));
        Assert.Empty(cleared);
        Assert.Equal(VideoPictureSettings.Default, VideoPicturePreferences.Recall(cleared, "https://example.test/ch1.m3u8"));
    }

    [Fact]
    public void Record_CapsAtMaxSourcesKeepingMostRecent()
    {
        var entries = new List<ChannelPicturePreference>();
        for (var i = 0; i < VideoPicturePreferences.MaxSources; i++)
        {
            entries.Add(new ChannelPicturePreference(
                $"https://example.test/ch{i}.m3u8",
                VideoAspectMode.Ratio4x3,
                VideoDeinterlaceMode.Auto,
                BaseTime.AddSeconds(i)));
        }

        var updated = VideoPicturePreferences.Record(
            entries,
            "https://example.test/newest.m3u8",
            new VideoPictureSettings(VideoAspectMode.Fill, VideoDeinterlaceMode.Off),
            BaseTime.AddHours(1));

        Assert.Equal(VideoPicturePreferences.MaxSources, updated.Count);
        Assert.Equal("https://example.test/newest.m3u8", updated[0].Url);
        Assert.Equal(VideoPictureSettings.Default, VideoPicturePreferences.Recall(updated, "https://example.test/ch0.m3u8"));
    }

    [Fact]
    public void CycleAspect_WalksMenuOrderAndWraps()
    {
        Assert.Equal(VideoAspectMode.Ratio16x9, VideoPicturePreferences.CycleAspect(VideoAspectMode.Default));
        Assert.Equal(VideoAspectMode.Ratio4x3, VideoPicturePreferences.CycleAspect(VideoAspectMode.Ratio16x9));
        Assert.Equal(VideoAspectMode.Fill, VideoPicturePreferences.CycleAspect(VideoAspectMode.Ratio4x3));
        Assert.Equal(VideoAspectMode.Default, VideoPicturePreferences.CycleAspect(VideoAspectMode.Fill));
    }

    [Fact]
    public void ToggleDeinterlace_SwitchesBetweenAutoAndOff()
    {
        Assert.Equal(VideoDeinterlaceMode.Off, VideoPicturePreferences.ToggleDeinterlace(VideoDeinterlaceMode.Auto));
        Assert.Equal(VideoDeinterlaceMode.Auto, VideoPicturePreferences.ToggleDeinterlace(VideoDeinterlaceMode.Off));
    }

    [Fact]
    public async Task Store_RoundTripsAndRefusesToOverwriteUnreadableFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sp_picprefs_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new VideoPicturePreferencesStore(dir);
            var initial = await store.LoadAsync();
            Assert.Empty(initial);

            var entries = VideoPicturePreferences.Record(
                initial,
                "https://example.test/stream.m3u8",
                new VideoPictureSettings(VideoAspectMode.Ratio4x3, VideoDeinterlaceMode.Off),
                BaseTime);
            Assert.True(await store.SaveAsync(entries));

            var reloaded = await store.LoadAsync();
            Assert.Equal(
                new VideoPictureSettings(VideoAspectMode.Ratio4x3, VideoDeinterlaceMode.Off),
                VideoPicturePreferences.Recall(reloaded, "https://example.test/stream.m3u8"));

            // Corrupt JSON must not be overwritten on a subsequent save.
            await File.WriteAllTextAsync(store.FilePath, "{broken");
            var corruptRead = await store.LoadAsync();
            Assert.Empty(corruptRead);
            Assert.False(await store.SaveAsync(entries));
            Assert.Equal("{broken", await File.ReadAllTextAsync(store.FilePath));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
