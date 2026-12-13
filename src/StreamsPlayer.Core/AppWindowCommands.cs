using System.Text.Json.Nodes;

namespace StreamsPlayer.Core;

/// <summary>The video window a window verb acts on, as an index into the open ones, or the refusal when none is meant.</summary>
public sealed record AppWindowChoice(int Index, AppCommandResponse? Refusal);

/// <summary>
/// STRWIN-0342: the window verbs of the player - the state of its window, and the full screen of a video window. The
/// App moves the windows; which window a request means and what it answers is decided here.
/// </summary>
public static class AppWindowCommands
{
    public const string SetVerb = "window set";
    public const string FullScreenVerb = "window full-screen";

    public const string StateOption = "state";
    public const string EnabledOption = "enabled";
    public const string IdOption = "id";

    public const string Normal = "normal";
    public const string Minimized = "minimized";
    public const string Maximized = "maximized";

    public const string NoVideoWindow = "No video window is open for this request.";

    public const string ChooseWindow = "Several video windows are open; add --id <channel id>.";

    /// <summary>
    /// The video window of channel <paramref name="id"/>, or - with no id - the only one open. Several and no id is
    /// refused, never guessed (<c>APP-COMMANDS</c> rule 4).
    /// </summary>
    public static AppWindowChoice Choose(string requestId, IReadOnlyList<Guid> openChannels, Guid? id)
    {
        ArgumentNullException.ThrowIfNull(openChannels);
        if (id is { } wanted)
        {
            for (var index = 0; index < openChannels.Count; index++)
            {
                if (openChannels[index] == wanted)
                {
                    return new AppWindowChoice(index, null);
                }
            }

            return Missing(requestId);
        }

        return openChannels.Count switch
        {
            1 => new AppWindowChoice(0, null),
            0 => Missing(requestId),
            _ => new AppWindowChoice(-1, AppCommandResponse.Refused(requestId, AppCommandReason.BadArgument,
                AppCommandExit.Usage, ChooseWindow))
        };
    }

    public static AppCommandResponse StateSet(string requestId, string state) =>
        AppCommandResponse.Done(requestId, $"The window is {state}.", new JsonObject { [StateOption] = state });

    public static AppCommandResponse FullScreenSet(string requestId, bool enabled) =>
        AppCommandResponse.Done(requestId,
            enabled ? "The video window is in full screen." : "The video window is out of full screen.",
            new JsonObject { ["fullScreen"] = enabled });

    private static AppWindowChoice Missing(string requestId) =>
        new(-1, AppCommandResponse.Failed(requestId, AppCommandReason.TargetMissing, AppCommandExit.NotReady, NoVideoWindow));
}
