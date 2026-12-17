using StreamsPlayer.Core;

namespace StreamsPlayer.Core.Tests;

// STRWIN-0417 (S07-1): a later copy started while the first one is still starting keeps sending until the pipe opens.
public sealed class ActivationHandoverTests
{
    [Fact]
    public void TheSendIsRepeatedUntilTheStartingCopyTakesIt()
    {
        var sends = 0;

        var outcome = ActivationHandover.Run(
            () => ++sends < 4 ? ActivationSendResult.Unanswered : ActivationSendResult.Delivered,
            _ => false,
            TimeSpan.FromSeconds(30));

        Assert.Equal(ActivationHandoverOutcome.Delivered, outcome);
        Assert.Equal(4, sends);
    }

    [Fact]
    public void AClosingCopyThatLetsTheLockGoMakesThisOneTheFirst()
    {
        var waits = 0;

        var outcome = ActivationHandover.Run(
            () => ActivationSendResult.Refused, _ => ++waits == 3, TimeSpan.FromSeconds(30));

        Assert.Equal(ActivationHandoverOutcome.BecameFirst, outcome);
        Assert.Equal(3, waits);
    }

    [Fact]
    public void TheBoundEndsItWithNoAnswer()
    {
        var sends = 0;

        var outcome = ActivationHandover.Run(
            () =>
            {
                sends++;
                return ActivationSendResult.Unanswered;
            },
            _ => false,
            TimeSpan.Zero);

        Assert.Equal(ActivationHandoverOutcome.NoAnswer, outcome);
        Assert.Equal(1, sends);
    }

    [Fact]
    public void AnUnopenableLockAndAnOversizedLaunchEndAtOnce()
    {
        Assert.Equal(ActivationHandoverOutcome.LockInaccessible, ActivationHandover.Run(
            () => ActivationSendResult.Unanswered, null, TimeSpan.FromSeconds(30)));
        Assert.Equal(ActivationHandoverOutcome.TooLarge, ActivationHandover.Run(
            () => ActivationSendResult.TooLarge, _ => throw new InvalidOperationException("must not wait"),
            TimeSpan.FromSeconds(30)));
    }
}
