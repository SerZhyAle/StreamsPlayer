using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

public sealed class StreamPreferencesTests
{
    [Fact]
    public void MusicAndOtherPreferenceTopicsCoverKnownTopicsWithoutOverlapOrGeneral()
    {
        var known = CatalogTopics.All.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.NotEmpty(CatalogTopics.MusicTopics);
        Assert.NotEmpty(CatalogTopics.OtherPreferenceTopics);
        Assert.All(CatalogTopics.MusicTopics, topic => Assert.Contains(topic, known));
        Assert.All(CatalogTopics.OtherPreferenceTopics, topic => Assert.Contains(topic, known));
        Assert.Empty(CatalogTopics.MusicTopics.Intersect(CatalogTopics.OtherPreferenceTopics, StringComparer.OrdinalIgnoreCase));
        Assert.DoesNotContain(CatalogTopics.General, CatalogTopics.MusicTopics, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(CatalogTopics.General, CatalogTopics.OtherPreferenceTopics, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Test", CatalogTopics.MusicTopics, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Test", CatalogTopics.OtherPreferenceTopics, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void NormalizeTrimsDeduplicatesAndPreservesOrder()
    {
        var prefs = new StreamPreferences
        {
            PreferredTopics = ["  Rock ", "", "   ", "jazz & blues", "ROCK", "Pop"],
            PromptCompleted = true
        };

        var normalized = prefs.Normalize();
        Assert.Equal(["Rock", "jazz & blues", "Pop"], normalized.PreferredTopics);
        Assert.True(normalized.PromptCompleted);
    }

    [Fact]
    public async Task StoreLoadsDefaultWhenMissingAndRoundTripsSavedPreferences()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sp-prefs-{Guid.NewGuid():N}");
        try
        {
            var store = new StreamPreferencesStore(directory);
            var initial = await store.LoadAsync();
            Assert.False(initial.PromptCompleted);
            Assert.Empty(initial.PreferredTopics);
            Assert.False(store.IsUnreadable);

            await store.SaveAsync(new StreamPreferences
            {
                PreferredTopics = ["Rock", "Electronic", "rock"],
                PromptCompleted = true
            });

            var reloaded = await store.LoadAsync();
            Assert.True(reloaded.PromptCompleted);
            Assert.Equal(["Rock", "Electronic"], reloaded.PreferredTopics);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public async Task StorePreservesCorruptFileAndRefusesOverwrite()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sp-prefs-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var store = new StreamPreferencesStore(directory);
            const string corrupt = "{ not valid json";
            await File.WriteAllTextAsync(store.PreferencesPath, corrupt);

            var loaded = await store.LoadAsync();
            Assert.True(store.IsUnreadable);
            Assert.Empty(loaded.PreferredTopics);
            Assert.False(loaded.PromptCompleted);

            await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(new StreamPreferences
            {
                PreferredTopics = ["Pop"],
                PromptCompleted = true
            }));
            Assert.Equal(corrupt, await File.ReadAllTextAsync(store.PreferencesPath));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void SorterOrdersPreferredTopicsFirstInRankOrderAndBreaksTiesByTitle()
    {
        var channels = new[]
        {
            Channel("Alpha News", "News"),
            Channel("Zeta Rock", "Rock"),
            Channel("Beta Rock", "rock"),
            Channel("Gamma Jazz", "Jazz & Blues"),
            Channel("Delta Untyped", null)
        };

        var sorted = StreamPreferenceSorter.Sort(channels, ["Jazz & Blues", "Rock"]).Select(c => c.Title).ToArray();
        Assert.Equal(["Gamma Jazz", "Beta Rock", "Zeta Rock", "Alpha News", "Delta Untyped"], sorted);
    }

    [Fact]
    public void SorterFallsBackToTitleOrderWhenPreferencesEmpty()
    {
        var channels = new[]
        {
            Channel("Zeta", "Rock"),
            Channel("Alpha", "Pop"),
            Channel("Middle", null)
        };

        var sorted = StreamPreferenceSorter.Sort(channels, []).Select(c => c.Title).ToArray();
        Assert.Equal(["Alpha", "Middle", "Zeta"], sorted);
    }

    private static StreamChannel Channel(string title, string? topic) => new()
    {
        Id = Guid.NewGuid(),
        Url = $"https://example.invalid/{title.ToLowerInvariant().Replace(' ', '-')}",
        Title = title,
        MediaKind = MediaKind.Audio,
        SourceOrigin = SourceOrigin.Catalog,
        AddedAt = DateTimeOffset.UtcNow,
        Topic = topic
    };
}
