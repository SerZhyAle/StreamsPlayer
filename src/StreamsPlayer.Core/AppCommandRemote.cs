using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0303: the manifest member <c>remote</c> of <c>REMOTE-CONTROL</c> rule 7 - <c>confirm</c> (<c>grant</c>: the
/// target's grants decide; <c>device</c>: the person confirms every request on this device) and the optional
/// <c>since</c>, the <c>cliVersion</c> that made the command remote.
/// </summary>
public sealed record AppCommandRemote(string Confirm, string? Since)
{
    public const string ConfirmGrant = "grant";
    public const string ConfirmDevice = "device";
    public const string AccessNoAccess = "no-access";
    public const string AccessAsk = "ask";
    public const string AccessAlways = "always";
    public const string ReturnsByItself = "by-itself";
    public const string ReturnsAfterSignIn = "after-sign-in";
    public const int MaximumTitleLength = 40;

    /// <summary>STRWIN-0370 (0.20 rule 7): controller-facing caption (at most 40 chars, starts with a verb).</summary>
    public string? Title { get; init; }

    /// <summary>STRWIN-0370 (0.20 rule 7): live access level for the requesting controller (<c>no-access</c>, <c>ask</c>, <c>always</c>).</summary>
    public string? Access { get; init; }

    /// <summary>0.17 rule 7/22: restart return state (<c>by-itself</c> or <c>after-sign-in</c>).</summary>
    public string? Returns { get; init; }

    public bool ConfirmsOnDevice => string.Equals(Confirm, ConfirmDevice, StringComparison.Ordinal);

    /// <summary>The member of <paramref name="command"/>, or null when it has none. A malformed member breaks the manifest.</summary>
    internal static AppCommandRemote? Read(JsonElement command, string name)
    {
        if (!command.TryGetProperty("remote", out var remote))
        {
            return null;
        }

        if (remote.ValueKind != JsonValueKind.Object
            || !remote.TryGetProperty("confirm", out var confirm) || confirm.ValueKind != JsonValueKind.String
            || confirm.GetString() is not (ConfirmGrant or ConfirmDevice))
        {
            throw new FormatException($"'{name}' has a remote member without confirm 'grant' or 'device'.");
        }

        var since = remote.TryGetProperty("since", out var sinceElement) && sinceElement.ValueKind == JsonValueKind.String
            ? sinceElement.GetString()
            : null;
        var title = remote.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
            ? titleElement.GetString()
            : null;
        var access = remote.TryGetProperty("access", out var accessElement) && accessElement.ValueKind == JsonValueKind.String
            ? accessElement.GetString()
            : null;
        var returns = remote.TryGetProperty("returns", out var returnsElement) && returnsElement.ValueKind == JsonValueKind.String
            ? returnsElement.GetString()
            : null;
        return new AppCommandRemote(confirm.GetString()!, since)
        {
            Title = title,
            Access = access,
            Returns = returns
        };
    }
}

/// <summary>
/// STRWIN-0303: what another device may pass and see. An option of kind <c>path</c> is a remote argument only when the
/// manifest marks it <c>remoteData</c> - a file the program opens itself, named as data (rule 6, STRWIN-0342); every
/// other path stays local. <c>json</c> shapes a console's output and means nothing in a sealed answer.
/// </summary>
public static class RemoteCommandArguments
{
    public const string PathKind = "path";
    public const string JsonOption = "json";
    public const string ResultOption = "result";
    public const string DeveloperOption = "developer";
    public const string PageOption = "page";
    private const string RemoteDataMember = "remoteData";

    private static readonly HashSet<string> LocalOnlyOptions = new(StringComparer.Ordinal)
        { JsonOption, ResultOption, DeveloperOption, PageOption };

    public static bool IsRemote(AppCommandArgument argument) =>
        (!string.Equals(argument.Kind, PathKind, StringComparison.Ordinal) || argument.RemoteData)
        && !LocalOnlyOptions.Contains(argument.Name);

    /// <summary>
    /// STRWIN-0342: what can be judged before the person is asked - a value outside a verb's own bound, a path another
    /// device may not name, options the verb refuses together. Null when the words may run. Nothing is read from the disk.
    /// </summary>
    public static AppCommandResponse? Refusal(
        string requestId, AppCommandEntry entry, IReadOnlyList<string> words, AppCommandManifest manifest)
    {
        for (var index = 0; index + 1 < words.Count; index += 2)
        {
            var argument = entry.FindArgument(words[index][2..]);
            if (argument is { RemoteData: true } && RemoteResourcePath.Problem(words[index + 1]) is { } unsafePath)
            {
                return BadArgument(requestId, unsafePath);
            }

#if !STORE_BUILD
            // Judged before the strict parser, whose own bound per argument would name a long command differently.
            if (entry.Name == RemoteExec.Verb && argument?.Name == RemoteExec.CommandOption
                && RemoteExec.CommandProblem(words[index + 1]) is { } unfit)
            {
                return BadArgument(requestId, unfit);
            }
#endif
        }

        var parse = AppCommandLine.Parse([.. entry.Name.Split(' '), .. words], manifest);
        return parse.Kind == AppCommandParseKind.Verb ? null : parse.ToRefusal(requestId);
    }

    private static AppCommandResponse BadArgument(string requestId, string message) =>
        AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage, message);

    /// <summary>
    /// The command-line words of <paramref name="args"/> (one member per manifest option, named and typed as it declares),
    /// which <see cref="AppCommandLine.Parse"/> then checks like any other caller's. Null with <paramref name="refusal"/>
    /// set for a member the entry does not take remotely or a value of the wrong JSON type: <c>bad-argument</c>, and
    /// nothing runs (section 3, "an unknown member of a request is never ignored").
    /// </summary>
    public static IReadOnlyList<string>? ToWords(
        AppCommandEntry entry, JsonElement args, string requestId, out AppCommandResponse? refusal)
    {
        refusal = null;
        var words = new List<string>();
        if (args.ValueKind != JsonValueKind.Object)
        {
            return words;
        }

        foreach (var member in args.EnumerateObject())
        {
            var argument = entry.Args.FirstOrDefault(candidate => string.Equals(candidate.Name, member.Name, StringComparison.Ordinal));
            var value = argument is not null && IsRemote(argument) ? ValueOf(argument, member.Value) : null;
            if (value is null)
            {
                refusal = AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument, AppCommandExit.Usage,
                    AppCommandMessages.UnknownOption(member.Name, entry.Name));
                return null;
            }

            words.Add("--" + argument!.Name);
            words.Add(value);
        }

        return words;
    }

    /// <summary>
    /// The answer of <c>commands</c> asked from another device: the shipped manifest with only the entries that carry
    /// <c>remote</c> and that <paramref name="offers"/> accepts (every one when it is null), each without the options it
    /// does not take remotely (rules 7 and 20).
    /// </summary>
    public static JsonObject RemoteView(ReadOnlySpan<byte> manifestJson, Func<string, bool>? offers = null) =>
        RemoteView(manifestJson, offers, accessForVerb: null);

    /// <summary>
    /// STRWIN-0370 (<c>REMOTE-CONTROL</c> 0.20 rule 7): extends the remote <c>commands</c> answer with live per-controller
    /// <c>remote.access</c>, localized <c>remote.title</c>, and localized argument <c>title</c> fields, while omitting
    /// local-only options (<c>json</c>, <c>result</c>, <c>developer</c>, and non-<c>remoteData</c> <c>path</c> options).
    /// </summary>
    public static JsonObject RemoteView(
        ReadOnlySpan<byte> manifestJson,
        Func<string, bool>? offers,
        Func<string, string?>? accessForVerb,
        Func<string, string?>? titleForVerb = null,
        Func<string, string, string?>? titleForArgument = null)
    {
        ReadOnlySpan<byte> byteOrderMark = [0xEF, 0xBB, 0xBF];
        var root = JsonNode.Parse(manifestJson.StartsWith(byteOrderMark) ? manifestJson[3..] : manifestJson)!.AsObject();
        var kept = new JsonArray();
        foreach (var command in root["commands"]!.AsArray().OfType<JsonObject>())
        {
            var verb = command["name"]?.GetValue<string>();
            if (verb is null || command["remote"] is not JsonObject || offers is not null && !offers(verb))
            {
                continue;
            }

            var copy = command.DeepClone().AsObject();
            var remoteNode = copy["remote"]!.AsObject();
            if (accessForVerb?.Invoke(verb) is { Length: > 0 } access)
            {
                remoteNode["access"] = access;
            }

            if (titleForVerb?.Invoke(verb) is { Length: > 0 } title)
            {
                remoteNode["title"] = CapTitle(title);
            }
            else if (remoteNode["title"] is JsonValue existingTitle
                && existingTitle.TryGetValue<string>(out var rawTitle) && rawTitle.Length > AppCommandRemote.MaximumTitleLength)
            {
                remoteNode["title"] = CapTitle(rawTitle);
            }

            if (copy["args"] is JsonArray argsArray)
            {
                var remoteArgs = new JsonArray();
                foreach (var argument in argsArray.OfType<JsonObject>())
                {
                    var kind = argument["kind"]?.GetValue<string>();
                    var name = argument["name"]?.GetValue<string>();
                    var localPath = string.Equals(kind, PathKind, StringComparison.Ordinal)
                        && argument[RemoteDataMember]?.GetValue<bool>() != true;
                    if (!localPath && (name is null || !LocalOnlyOptions.Contains(name)))
                    {
                        var argCopy = argument.DeepClone().AsObject();
                        if (name is not null && titleForArgument?.Invoke(verb, name) is { Length: > 0 } argTitle)
                        {
                            argCopy["title"] = CapTitle(argTitle);
                        }

                        remoteArgs.Add(argCopy);
                    }
                }

                copy["args"] = remoteArgs;
            }

            kept.Add(copy);
        }

        root["commands"] = kept;
        return root;
    }

    private static string CapTitle(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length <= AppCommandRemote.MaximumTitleLength
            ? trimmed
            : trimmed[..(AppCommandRemote.MaximumTitleLength - 2)].TrimEnd() + "..";
    }

    private static string? ValueOf(AppCommandArgument argument, JsonElement value) => argument.Kind switch
    {
        "bool" => value.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        },
        "int" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number.ToString(CultureInfo.InvariantCulture)
            : null,
        _ => value.ValueKind == JsonValueKind.String ? value.GetString() : null
    };
}
