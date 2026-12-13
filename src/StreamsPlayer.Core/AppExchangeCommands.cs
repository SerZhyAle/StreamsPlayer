using System.Globalization;
using System.Text.Json.Nodes;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0359 / REMOTE-CONTROL 0.15 rule 29: sentences of the <c>exchange status</c> verb.
/// </summary>
public static class AppExchangeMessages
{
    public const string Connected = "Connected to the exchange server.";

    public const string Disconnected = "Not connected to an exchange server.";
}

/// <summary>
/// STRWIN-0359 / REMOTE-CONTROL 0.15 rules 6 and 29: the base <c>exchange status</c> verb.
/// </summary>
public static class AppExchangeCommands
{
    public const string StatusVerb = "exchange status";

    public static string? FormatServer(string? host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
        {
            return null;
        }

        var trimmed = host.Trim();
        var formattedHost = trimmed.Contains(':') && !trimmed.StartsWith('[') ? $"[{trimmed}]" : trimmed;
        return $"{formattedHost}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    public static IReadOnlyList<string> EnabledFunctions(
        bool exchangeActive, bool isGuest, bool broadcastAllowed, bool remoteListening, bool canCast)
    {
        var functions = new List<string>(4);
        if (exchangeActive)
        {
            functions.Add("receive");
        }

        if (exchangeActive && !isGuest && broadcastAllowed)
        {
            functions.Add("broadcast");
        }

        if (remoteListening)
        {
            functions.Add("remote-control");
        }

        if (exchangeActive && canCast)
        {
            functions.Add("cast");
        }

        return functions;
    }

    public static AppCommandResponse Status(
        string requestId, bool connected, string? server, DateTimeOffset? connectedSince, IReadOnlyList<string> functions)
    {
        ArgumentNullException.ThrowIfNull(functions);
        var data = new JsonObject
        {
            ["connected"] = connected,
            ["server"] = string.IsNullOrWhiteSpace(server) ? null : server,
            ["since"] = connected && connectedSince is { } at ? at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) : null,
            ["functions"] = new JsonArray(functions.Select(item => JsonValue.Create(item)).ToArray())
        };
        return AppCommandResponse.Done(requestId, connected ? AppExchangeMessages.Connected : AppExchangeMessages.Disconnected, data);
    }
}
