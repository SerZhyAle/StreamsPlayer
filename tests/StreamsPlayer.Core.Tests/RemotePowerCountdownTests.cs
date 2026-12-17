using System.Text.Json;
using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

/// <summary>
/// STRWIN-0382: regression coverage for power countdown input filtering (S05-18), localized power-cancel toast
/// action and single-popup updates (S05-17, S07-6), unpackaged toast icon registration (L4), late Windows
/// shutdown ordering (L3), and the local 600 s completion-bound exit 2 declaration on delayed power verbs (X1-12).
/// </summary>
public sealed class RemotePowerCountdownTests
{
    [Fact]
    public void InputGuardDoesNotCancelWhenInputTickIsUnchanged()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        Assert.False(session.HasGenuineInput(1_000));
        Assert.False(session.HasGenuineInput(1_000));
    }

    [Fact]
    public void InputGuardCancelsImmediatelyOnGenuineUserInput()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        Assert.True(session.HasGenuineInput(1_500));
    }

    [Fact]
    public void InputGuardIgnoresSyntheticMediaKeyTickAdvance()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        guard.RecordSynthetic(beforeInput: 1_000, afterInput: 2_000, beforeTick: 1_999, afterTick: 2_001);

        Assert.False(session.HasGenuineInput(2_000));
        Assert.False(session.HasGenuineInput(2_000));
    }

    [Fact]
    public void InputGuardIgnoresMultipleSyntheticMediaKeysInOnePollInterval()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        guard.RecordSynthetic(beforeInput: 1_000, afterInput: 1_400, beforeTick: 1_399, afterTick: 1_401);
        guard.RecordSynthetic(beforeInput: 1_400, afterInput: 1_750, beforeTick: 1_749, afterTick: 1_751);

        Assert.False(session.HasGenuineInput(1_750));
    }

    [Fact]
    public void InputGuardStillCancelsWhenGenuineInputHappenedBeforeSyntheticMediaKey()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        // User moved the mouse at 1_300 before device media-control injected a key at 1_600.
        guard.RecordSynthetic(beforeInput: 1_300, afterInput: 1_600, beforeTick: 1_599, afterTick: 1_601);

        Assert.True(session.HasGenuineInput(1_600));
    }

    [Fact]
    public void InputGuardStillCancelsWhenGenuineInputHappenedBetweenSyntheticMediaKeys()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        guard.RecordSynthetic(beforeInput: 1_000, afterInput: 1_400, beforeTick: 1_399, afterTick: 1_401);
        guard.RecordSynthetic(beforeInput: 1_550, afterInput: 1_750, beforeTick: 1_749, afterTick: 1_751);

        Assert.True(session.HasGenuineInput(1_750));
    }

    [Fact]
    public void InputGuardStillCancelsWhenGenuineInputHappensAfterSyntheticMediaKey()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        guard.RecordSynthetic(beforeInput: 1_000, afterInput: 1_400, beforeTick: 1_399, afterTick: 1_401);

        Assert.True(session.HasGenuineInput(1_600));
    }

    [Fact]
    public void InputGuardAllowsDelayedSyntheticKeyUpWithinSettleWindowAcrossRollover()
    {
        var guard = new RemotePowerInputGuard(settleToleranceMs: 32);
        var session = guard.StartSession(baselineInput: uint.MaxValue - 100);

        guard.RecordSynthetic(
            beforeInput: uint.MaxValue - 100,
            afterInput: uint.MaxValue - 100,
            beforeTick: uint.MaxValue - 5,
            afterTick: 4);

        Assert.False(session.HasGenuineInput(10));
        Assert.True(session.HasGenuineInput(200));
    }

    [Fact]
    public void InputGuardDoesNotFalseCancelWhenLastInputApiReturnsNull()
    {
        var guard = new RemotePowerInputGuard();
        var session = guard.StartSession(baselineInput: 1_000);

        Assert.False(session.HasGenuineInput(null));
        Assert.False(session.HasGenuineInput(1_000));
    }

    // STRWIN-0417 (S06-2): once the countdown ends no cancel is reported as having stopped the action.
    [Fact]
    public void ACommittedPowerWaitCannotBeCancelled()
    {
        var wait = new RemotePowerWait(fromAnotherDevice: true);

        Assert.True(wait.TryCommit());
        Assert.False(wait.TryCancel());
        Assert.False(wait.Cancelled);
        Assert.True(wait.Committed);
    }

    [Fact]
    public void ACancelBeforeTheCountdownEndsKeepsTheActionFromRunning()
    {
        var wait = new RemotePowerWait(fromAnotherDevice: false);

        Assert.True(wait.TryCancel());
        Assert.False(wait.TryCommit());
        Assert.False(wait.Committed);
    }

    // STRWIN-0417 (S06-3, S07-3): the session ending settles the wait of a submitted shutdown, and only of a submitted one.
    [Fact]
    public async Task TheSessionEndSettlesOnlyAShutdownThatWasAskedFor()
    {
        var wait = new RemotePowerWait(fromAnotherDevice: true);
        Assert.False(wait.NoteSessionEnd(ended: true));

        var sessionEnd = wait.SessionEnd();
        Assert.False(sessionEnd.IsCompleted);

        Assert.True(wait.NoteSessionEnd(ended: true));
        Assert.True(await sessionEnd);
        Assert.False(wait.NoteSessionEnd(ended: false));
    }

    [Fact]
    public void PowerCancelToastStringMatchesWindowContractInAuthoredLocales()
    {
        var dictionaries = LocalizationDictionary.LoadAll().ToDictionary(item => item.Code, item => item.Values);

        Assert.Equal("Cancel", dictionaries["en"]["RemotePowerCancel"]);
        Assert.Equal("Отменить", dictionaries["ru"]["RemotePowerCancel"]);
        Assert.Equal("Скасувати", dictionaries["uk"]["RemotePowerCancel"]);
        Assert.All(dictionaries.Values, values => Assert.False(string.IsNullOrWhiteSpace(values["RemotePowerCancel"])));
    }

    [Fact]
    public void AppToastUsesLocalizedPowerCancelSinglePopupUpdatesAndUnpackagedIconUri()
    {
        var source = Assert.Single(AppSourceFile.LoadAll("AppToast.cs")).Text;

        Assert.Contains("LocalizationService.Get(\"RemotePowerCancel\")", source, StringComparison.Ordinal);
        Assert.Contains("notifier.Update(new NotificationData(fields, nextSequence), PowerTag)", source, StringComparison.Ordinal);
        Assert.Contains("SuppressPopup = isUpdate", source, StringComparison.Ordinal);
        Assert.Contains("key.SetValue(\"IconUri\", iconPath)", source, StringComparison.Ordinal);
        Assert.Contains("product-96.png", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ShutdownOrderSetsLastApplicationRangeAtStartupAndBeforeExitWindowsEx()
    {
        var interop = Assert.Single(AppSourceFile.LoadAll("AppDeviceInterop.cs")).Text;
        var app = Assert.Single(AppSourceFile.LoadAll("App.xaml.cs")).Text;
        var coordinator = Assert.Single(AppSourceFile.LoadAll("RemotePowerCoordinator.cs")).Text;

        Assert.Contains("SetProcessShutdownParameters", interop, StringComparison.Ordinal);
        Assert.Contains("LateShutdownLevel = 0x100", interop, StringComparison.Ordinal);
        Assert.Contains("SetLateShutdownOrder();", interop, StringComparison.Ordinal);
        Assert.Contains("AppDeviceInterop.SetLateShutdownOrder();", app, StringComparison.Ordinal);
        Assert.Contains("AppDeviceInterop.StartPowerInputSession();", coordinator, StringComparison.Ordinal);
        Assert.Contains("return PowerInputGuard.StartSession(LastInputTime());", interop, StringComparison.Ordinal);
    }

    [Fact]
    public void DelayedPowerVerbsDocumentExit2Beside600SecondLocalTimeoutAnd600SecondDelay()
    {
        using var document = JsonDocument.Parse(AppCommandManifest.EmbeddedBytes.ToArray());
        var byName = document.RootElement.GetProperty("commands").EnumerateArray()
            .ToDictionary(item => item.GetProperty("name").GetString()!, item => item, StringComparer.Ordinal);

        foreach (var verb in new[] { "device sleep", "device hibernate", "device restart", "device shutdown" })
        {
            var entry = byName[verb];
            Assert.Equal(AppCommandLimits.MaximumTimeoutMs, entry.GetProperty("timeoutMs").GetInt32());
            Assert.Contains("0-600", entry.GetProperty("synopsis").GetString()!, StringComparison.Ordinal);
            var codes = entry.GetProperty("exitCodes").EnumerateArray()
                .Select(item => item.GetProperty("code").GetInt32())
                .ToArray();
            Assert.Contains(2, codes);
        }
    }
}
