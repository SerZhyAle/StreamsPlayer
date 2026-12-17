namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0417 (S08-1, S08-2): the kit builds a custom row's element once per row id and keeps it, so a guest row is
/// keyed by its account and its updater outlives a page rebuild.
/// </summary>
public sealed class ExchangeGuestRowSourceTests
{
    [Fact]
    public void GuestRowsAreKeyedByAccountAndTheirUpdatersSurviveARebuild()
    {
        var groups = Assert.Single(AppSourceFile.LoadAll("KitSettingsExchangePage.Groups.cs")).Masked;
        var session = Assert.Single(AppSourceFile.LoadAll("KitSettingsSession.Exchange.cs")).Masked;

        Assert.DoesNotContain("ClearExchangeGuestUpdaters", groups, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearExchangeGuestUpdaters", session, StringComparison.Ordinal);
        Assert.Contains("var rowId = KitSettingsSession.GuestRowId(entry);", groups, StringComparison.Ordinal);
        Assert.Contains("new CustomSetting(rowId,", groups, StringComparison.Ordinal);
        Assert.Contains("RegisterExchangeViewUpdater(rowId,", groups, StringComparison.Ordinal);
    }
}
