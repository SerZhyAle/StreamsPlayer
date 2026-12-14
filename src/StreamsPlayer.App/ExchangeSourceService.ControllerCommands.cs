using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

// STRWIN-0341 / DEVICE-EXCHANGE 1.18 item GC, the controller half of a command: seal the request to the one
// target alone, post the frame, match the answer by requestId and fromDeviceId, open the box with the result
// context, and end the wait at the rule-13 budget. What a command means is RemoteCommandController's; the
// server is transport only and keeps nothing (rule 3).
internal sealed partial class ExchangeSourceService
{
    /// <summary>
    /// One command's outcome as the controller reads it: the target's opened answer, or one of the six display
    /// reasons of item GE - the server's three clear ones, the controller's own <c>timeout</c> (rule 13: the
    /// outcome is not proven, never done), or a local refusal no request ever left with. Exactly one of the two.
    /// </summary>
    internal sealed record ExchangeCommandOutcome(string? Reason, RemoteCommandReply? Answer)
    {
        public static ExchangeCommandOutcome RefusedLocally(string reason) => new(reason, null);

        public static ExchangeCommandOutcome Timeout() => new("timeout", null);
    }

    private readonly ConcurrentDictionary<string, PendingCommand> _commandAnswers = [];

    /// <summary>A request whose answer is out. The relay keeps nothing (item GC); this map is the controller's own.</summary>
    private sealed record PendingCommand(string DeviceId, TaskCompletionSource<ExchangeCommandResultFrame> Answer);

    /// <summary>Item GC: a controller sends these frames only when the server lists both <c>command</c> and <c>sealed</c>.</summary>
    internal bool ServerCarriesCommands =>
        Features.Contains("command", StringComparer.Ordinal) && Features.Contains("sealed", StringComparer.Ordinal);

    /// <summary>
    /// STRWIN-0341 / REMOTE-CONTROL rule 14: the devices of the account that declare <c>command-v1</c> - the one
    /// gate C1 lists by. This product builds no Drive command packet (DEVICE-EXCHANGE item CU), so every device
    /// it lists is reached through the exchange server.
    /// </summary>
    internal IReadOnlyList<ExchangeDeviceRecord> CommandTargets() =>
        Directory?.Devices.Where(device => device.TakesCommands).ToArray() ?? [];

    /// <summary>
    /// Sends one verb to one device (rules 5 and 13). Refuses locally - with no request leaving - when the server
    /// carries no commands, the account is a guest, the device declares no <c>command-v1</c> or its key is not
    /// trusted; the answer's box is opened with the result context, and a wait that ends at the rule-13 budget is
    /// <c>timeout</c>: failed, exit 2, the outcome not proven.
    /// </summary>
    internal async Task<ExchangeCommandOutcome> SendCommandAsync(
        string deviceId, AppCommandEntry entry, JsonObject args, int ttlSeconds, int delaySeconds,
        CancellationToken cancellationToken)
    {
        if (!ServerCarriesCommands)
        {
            return ExchangeCommandOutcome.RefusedLocally("unavailable");
        }

        if (Account.Guest)
        {
            return ExchangeCommandOutcome.RefusedLocally("not-permitted");
        }

        var device = Directory?.Devices.FirstOrDefault(candidate =>
            string.Equals(candidate.DeviceId, deviceId, StringComparison.Ordinal) && candidate.TakesCommands);
        if (device is null)
        {
            return ExchangeCommandOutcome.RefusedLocally("unsupported");
        }

        var trusted = Trust.TrustedDevice(deviceId);
        if (trusted is null || ExchangeRecipients.Classify(device, Trust) != ExchangeSealedState.None)
        {
            return ExchangeCommandOutcome.RefusedLocally("unavailable");
        }

        var requestId = Guid.NewGuid().ToString("N");
        var payload = RemoteCommandOutgoing.Build(entry.Name, args, ttlSeconds);
        ExchangeSealedBox box;
        using (var self = OwnE2eKey())
        {
            if (self is null)
            {
                return ExchangeCommandOutcome.RefusedLocally("unavailable");
            }

            box = ExchangeSealedBoxes.Seal(payload, ExchangeSealedContext.Command(requestId), Account.DeviceId,
                self, [new ExchangeSealedRecipient(deviceId, trusted)]);
        }

        var pending = new TaskCompletionSource<ExchangeCommandResultFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        _commandAnswers[requestId] = new PendingCommand(deviceId, pending);
        try
        {
            var posted = await PostControlEnvelopeCoreAsync(
                ExchangeCommandFrames.Request(deviceId, requestId, box), cancellationToken).ConfigureAwait(false);
            if (posted == ControlPostResult.Cancelled)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ExchangeCommandOutcome.Timeout();
            }

            if (posted != ControlPostResult.Sent)
            {
                return ExchangeCommandOutcome.RefusedLocally("unavailable");
            }

            var devicePower = string.Equals(entry.Risk, RemoteRiskClass.DevicePower, StringComparison.Ordinal);
            var budget = RemoteCommandWaits.ControllerWait(entry.TimeoutMs, delaySeconds, devicePower);
            ExchangeCommandResultFrame frame;
            try
            {
                frame = await pending.Task.WaitAsync(budget, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // Rule 13: no answer within the budget - not proven, never done (failed, exit 2).
                return ExchangeCommandOutcome.Timeout();
            }

            if (frame.Reason is { } reason)
            {
                return ExchangeCommandOutcome.RefusedLocally(reason);
            }

            return await OpenCommandAnswerAsync(frame, requestId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _commandAnswers.TryRemove(requestId, out _);
        }
    }

    /// <summary>
    /// Opens the target's sealed answer with the result context and this controller's key. A box that does not
    /// open is rule 4's: no answer exists, and the wait's own end is what the person sees (timeout).
    /// </summary>
    private async Task<ExchangeCommandOutcome> OpenCommandAnswerAsync(
        ExchangeCommandResultFrame frame, string requestId, CancellationToken cancellationToken)
    {
        using var self = OwnE2eKey();
        if (self is null || Trust.TrustedDevice(frame.FromDeviceId) is not { } sender)
        {
            return ExchangeCommandOutcome.Timeout();
        }

        var opening = ExchangeSealedBoxes.Open(frame.Box!, ExchangeSealedContext.CommandResult(requestId),
            Account.DeviceId, self, sender);
        if (opening.Payload is null
            || !RemoteCommandReply.TryParse(opening.Payload, out var reply, out _) || reply is null)
        {
            return ExchangeCommandOutcome.Timeout();
        }

        return new ExchangeCommandOutcome(null, reply);
    }

    /// <summary>
    /// Item GC: a result is matched by <c>requestId</c> and <c>fromDeviceId</c>; one with no request waiting is
    /// dropped with no answer. Called on the read loop's thread; the wait ends on its own task.
    /// </summary>
    private void HandleCommandResult(JsonElement root)
    {
        if (ExchangeCommandFrames.ReadResult(root) is not { } frame
            || !_commandAnswers.TryGetValue(frame.RequestId, out var pending)
            || !string.Equals(pending.DeviceId, frame.FromDeviceId, StringComparison.Ordinal))
        {
            return;
        }

        pending.Answer.TrySetResult(frame);
    }
}
