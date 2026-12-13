#if !STORE_BUILD
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace StreamsPlayer.Core;

/// <summary>
/// STRWIN-0342 / <c>REMOTE-CONTROL</c> rule 27: the one verb that runs text another device wrote. The rules it adds to
/// its manifest entry and the answers it gives are here; this file, the entry and the entry's class are absent from the
/// Microsoft Store build (rule 28). Nothing here starts a process.
/// </summary>
public static class RemoteExec
{
    public const string Verb = "device exec";
    public const string CommandOption = "command";
    public const string TimeoutOption = "timeout";
    public const string ExitMember = "exit";
    public const string OutputMember = "output";

    /// <summary>Rule 27: the bound of <c>--command</c> in bytes of UTF-8.</summary>
    public const int MaximumCommandBytes = 8192;

    public const int MinimumTimeoutSeconds = 10;
    public const int MaximumTimeoutSeconds = 600;
    public const int DefaultTimeoutSeconds = 120;

    /// <summary>The product's own reason token (<c>APP-COMMANDS</c> rule 12): the verb is not run for a caller on this PC.</summary>
    public const string RemoteOnlyReason = "remote-only";

    public const string RemoteOnly = "This command is asked from another device through External control; run it in a terminal on this PC.";

    public const string CommandEmpty = "The option --command needs the text of one command.";

    public const string CommandTooLong = "The value of --command is longer than 8192 bytes.";

    public const string CommandNotOneLine = "The value of --command is one command: it holds no line break and no NUL.";

    public const string TimeoutRange = "The option --timeout takes 10 to 600 seconds.";

    public const string Elevated = "This copy runs as administrator, so it runs no command for another device.";

    public const string RanToItsEnd = "The command ran.";

    public const string TimedOut = "The command did not end in time and was stopped.";

    public const string NoShell = "Windows did not start the command shell.";

    /// <summary>Why <paramref name="command"/> may not run, or null when it may.</summary>
    public static string? CommandProblem(string command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (string.IsNullOrWhiteSpace(command))
        {
            return CommandEmpty;
        }

        if (Encoding.UTF8.GetByteCount(command) > MaximumCommandBytes)
        {
            return CommandTooLong;
        }

        // A NUL would end the command line short of the text the log keeps.
        return command.IndexOfAny(['\r', '\n', '\0']) >= 0 ? CommandNotOneLine : null;
    }

    /// <summary>The seconds of <c>--timeout</c>; the default when it is absent, false outside its bound.</summary>
    public static bool TryTimeout(string? text, out int seconds)
    {
        seconds = DefaultTimeoutSeconds;
        return text is null
            || int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds)
            && seconds is >= MinimumTimeoutSeconds and <= MaximumTimeoutSeconds;
    }

    /// <summary>
    /// The arguments of <c>cmd.exe</c>: no AutoRun entries (<c>/d</c>), and the text between the outer quotes taken as it
    /// is written (<c>/s /c</c>).
    /// </summary>
    public static string ShellArguments(string command) => "/d /s /c \"" + command + "\"";

    /// <summary>The bounds the one strict parser holds, beyond what the manifest entry declares.</summary>
    public static AppPlaybackCommands.Violation? Check(AppCommandEntry entry, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        if (!string.Equals(entry.Name, Verb, StringComparison.Ordinal))
        {
            return null;
        }

        var problem = CommandProblem(AppPlaybackCommands.Last(options, CommandOption) ?? string.Empty)
            ?? (TryTimeout(AppPlaybackCommands.Last(options, TimeoutOption), out _) ? null : TimeoutRange);
        return problem is null ? null : new AppPlaybackCommands.Violation(AppCommandReason.BadArgument, problem);
    }

    /// <summary>
    /// The answer of a command that ran to its end, whatever it exited with: <c>done</c> with <c>data</c>
    /// <c>{"exit", "output"}</c>. The output is cut to the payload bound where the answer is sealed.
    /// </summary>
    public static AppCommandResponse Ran(string requestId, int exit, string output, bool truncated) =>
        AppCommandResponse.Done(requestId, RanToItsEnd, new JsonObject { [ExitMember] = exit, [OutputMember] = output })
            with { TrimmableData = OutputMember, Truncated = truncated };

    /// <summary>The command outlived <c>--timeout</c>: its outcome is not proven, and what it printed so far comes with it.</summary>
    public static AppCommandResponse Outlived(string requestId, string output, bool truncated) =>
        AppCommandResponse.Failed(requestId, AppCommandReason.Timeout, AppCommandExit.NotProven, TimedOut)
            with { Data = new JsonObject { [OutputMember] = output }, TrimmableData = OutputMember, Truncated = truncated };

    public static AppCommandResponse ShellRefused(string requestId) =>
        AppCommandResponse.Failed(requestId, AppCommandReason.Error, AppCommandExit.Failed, NoShell);

    public static AppCommandResponse RefusedElevated(string requestId) =>
        AppCommandResponse.Refused(requestId, AppCommandReason.Elevation, AppCommandExit.Permission, Elevated);

    public static AppCommandResponse RefusedLocalCaller(string requestId) =>
        AppCommandResponse.Refused(requestId, RemoteOnlyReason, AppCommandExit.Permission, RemoteOnly);
}
#endif
