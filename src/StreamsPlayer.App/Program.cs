using System.Diagnostics;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// SP-0271, <c>APP-COMMANDS</c> rule 6: the entry point. A second process decides its role here, before the WPF
/// application, its resource dictionaries, the log, the settings or any worker exist - so a command is a pipe round
/// trip and an exit, and <c>commands</c> and <c>version</c> never load the interface at all.
/// </summary>
/// <remarks>
/// <para>
/// Two things reach <see cref="App"/> directly: a bare start (<c>""</c> legacy alias of <c>show</c>, <c>APP-COMMANDS</c>
/// 0.4 item AA) when nothing is running or the running copy did not answer <c>done</c>, which hands <see cref="App"/> the
/// single-instance lock it already took; and a fallback launch when the manifest is broken or launch arguments exceed bounds.
/// Every answering <c>coldStart: start</c> call (<c>show</c>, <c>play</c>, <c>channel add</c>) takes the waiting client
/// hand-off of <c>APP-COMMANDS</c> 0.4 item AC: it launches a detached resident first instance, waits for its pipe listener,
/// forwards the canonical request, reports the answer, and exits while the resident instance stays running. A launch
/// spelling of <c>play</c> (a shortcut, a double-clicked file) is not such a call: it returns no answer and may ask the
/// person (items AB and AC), so it becomes the first instance itself, or reaches a running one as the launch line.
/// </para>
/// <para>A broken manifest never stops the player starting: every argument then takes the path it had before.</para>
/// </remarks>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is [HelpWindowCapture.Argument] &&
            Environment.GetEnvironmentVariable(HelpWindowCapture.DirectoryVariable) is { Length: > 0 } capture)
        {
            return HelpWindowCapture.Run(capture);
        }

        if (args is [UiShowcaseWindow.Argument] && UiShowcaseWindow.HasIsolatedProfile())
        {
            return UiShowcaseWindow.RunStandalone();
        }

        var startup = Decide(args);
        if (startup.ExitCode is { } exitCode)
        {
            return exitCode;
        }

        var app = new App { HandedLock = startup.Lock, HandedArguments = startup.Arguments };
        app.InitializeComponent();
        return app.Run();
    }

    private static Startup Decide(string[] args)
    {
        AppCommandManifest manifest;
        try
        {
            manifest = AppCommandManifest.Embedded;
        }
        catch (Exception exception) when (exception is FormatException or InvalidOperationException)
        {
            return Startup.RunApp(null);
        }

        var parse = AppCommandLine.Parse(args, manifest);
        return parse.Kind switch
        {
            AppCommandParseKind.Launch => Startup.RunApp(null),
            AppCommandParseKind.Alias => BareStart(parse.Entry!),
            AppCommandParseKind.Refused => Finish(parse.ToRefusal(NewRequestId()),
                args.Any(argument => string.Equals(argument, "--json", StringComparison.OrdinalIgnoreCase)), resultPath: null),
            _ => RunVerb(parse, manifest)
        };
    }

    /// <summary>
    /// The no-argument start, the alias <c>""</c> of <c>show</c>. Anything but <c>done</c> from a running copy - busy,
    /// an older copy, no answer - falls back to the hand-over <see cref="App"/> has always made, so a double-click
    /// behaves as it did (SP-0271 Assumed 2).
    /// </summary>
    private static Startup BareStart(AppCommandEntry show)
    {
        var identity = Identity();
        if (SingleInstanceLock.TryAcquire(identity.MutexName, TimeSpan.Zero, out var held) == SingleInstanceLockResult.Acquired)
        {
            return Startup.RunApp(held);
        }

        ForegroundActivation.AllowAnyProcessToTakeForeground();
        var exchange = AppCommandClient.Send(identity.PipeName, Request(show, [], NewRequestId()),
            AppCommandClient.DeliveryBound, AppCommandPolicy.CompletionBound(show));
        // Only an answer to this request counts (item I.3); the manifest says the bare start "answers": false (item E).
        return exchange is { Delivery: AppCommandDelivery.Answered, Response.Status: AppCommandStatus.Done }
            ? Startup.Exit(AppCommandExit.Done)
            : Startup.RunApp(null);
    }

    private static Startup RunVerb(AppCommandParse parse, AppCommandManifest manifest)
    {
        var entry = parse.Entry!;
        var json = parse.Has("json");
        var resultPath = parse.Value("result");
        var requestId = NewRequestId();
        switch (entry.Name)
        {
            case "commands":
                PrintCommands(manifest, json);
                return Startup.Exit(AppCommandExit.Done);
            case "version":
                return Finish(AppCommandCaller.VersionResponse(requestId, manifest, ProductInfo.Version), json, resultPath);
        }

        var identity = Identity();
        var lockResult = SingleInstanceLock.TryAcquire(identity.MutexName, TimeSpan.Zero, out var held);
        if (parse.FromLaunchSpelling)
        {
            return LaunchLine(identity, parse, held);
        }

        if (lockResult == SingleInstanceLockResult.Acquired)
        {
            // Released first: the invoked process holds no single-instance claim (rule 10, 0.4 item AC).
            held!.Dispose();
            switch (AppCommandPolicy.ColdStartOf(entry))
            {
                case AppCommandColdStart.Start:
                    return ColdStartVerb(identity, entry, parse, requestId, json, resultPath);
                case AppCommandColdStart.Oneshot:
                    return Finish(AppCommandCaller.Oneshot(requestId, entry), json, resultPath);
                default:
                    return Finish(AppCommandPolicy.NotRunning(requestId), json, resultPath);
            }
        }

        // A command that brings the window forward is the one process that may ask Windows to let it (the same call a
        // forwarded launch made before): "show", and "play" unless it was told to stay in the background.
        if (BringsWindowForward(entry, parse))
        {
            ForegroundActivation.AllowAnyProcessToTakeForeground();
        }

        var request = Request(entry, parse.ArgumentsAfterVerb, requestId);
        if (request.Serialize().Length - 1 > AppCommandLimits.MaximumRequestBytes)
        {
            return Finish(AppCommandResponse.Refused(requestId, AppCommandReason.TooLarge, AppCommandExit.Usage,
                AppCommandMessages.TooLarge), json, resultPath);
        }

        var bound = AppCommandPolicy.CompletionBound(entry);
        var clock = Stopwatch.StartNew();
        var exchange = AppCommandClient.Send(identity.PipeName, request, AppCommandClient.DeliveryBound, bound);

        // SP-0275: the mapping is the one the console companion uses (AppCommandCaller), so a command is answered alike by both.
        var response = AppCommandCaller.Interpret(exchange, lockResult, requestId,
            () => OlderFirstInstance(identity, entry, requestId));

        if (entry.Name == "quit" && response.Status == AppCommandStatus.Done)
        {
            response = AppCommandCaller.AwaitClose(identity, requestId, bound - clock.Elapsed);
        }

        return Finish(response, json, resultPath);
    }

    /// <summary>
    /// A shortcut or a double-clicked file (items AB and AC). With nothing running this process becomes the first
    /// instance and <see cref="App"/> plays its own arguments, asking what it has to. A running copy gets the launch
    /// line it always took, a relative file made absolute first; one that does not take it - closing or still starting
    /// - is waited for by <see cref="App"/> (SP-0170).
    /// </summary>
    private static Startup LaunchLine(SingleInstanceIdentity identity, AppCommandParse parse, SingleInstanceLock? held)
    {
        if (held is not null)
        {
            return Startup.RunApp(held);
        }

        ForegroundActivation.AllowAnyProcessToTakeForeground();
        var arguments = AppPlaybackCommands.LaunchArguments(parse.Options, Environment.CurrentDirectory);
        var sent = ActivationPipeClient.TrySend(identity.PipeName, arguments, ActivationPipeClient.ConnectTimeout);
        // The later hand-over gets the same absolute line: the running copy has another working folder.
        return sent == ActivationSendResult.Delivered
            ? Startup.Exit(AppCommandExit.Done)
            : Startup.RunApp(null) with { Arguments = arguments };
    }

    /// <summary>
    /// STRWIN-0394, <c>APP-COMMANDS</c> 0.4 item AC: waiting client hand-off for answering <c>coldStart: start</c>
    /// verbs. Starts a detached resident copy, waits for its pipe listener within <c>timeoutMs</c>, forwards the
    /// canonical request once, reports the answer, and exits while the resident instance stays running.
    /// </summary>
    private static Startup ColdStartVerb(
        SingleInstanceIdentity identity, AppCommandEntry entry, AppCommandParse parse, string requestId, bool json, string? resultPath)
    {
        if (BringsWindowForward(entry, parse))
        {
            ForegroundActivation.AllowAnyProcessToTakeForeground();
        }

        var request = Request(entry, parse.ArgumentsAfterVerb, requestId);
        var response = AppCommandColdStartHandoff.Run(
            entry,
            request,
            identity,
            DetachedProcessLauncher.LaunchSelfBare,
            () => OlderFirstInstance(identity, entry, requestId));
        return Finish(response, json, resultPath);
    }

    private static bool BringsWindowForward(AppCommandEntry entry, AppCommandParse parse) =>
        entry.Name == "show" || (entry.Name == AppPlaybackCommands.PlayVerb && !AppPlaybackCommands.IsTrue(parse.Options, "background"));

    /// <summary>
    /// The research proposal of 2026-11-14, item 4: a running copy older than the profile answered with its plain line.
    /// The bare start of <c>show</c> is re-sent, so the old copy does what it always did; the exit is still 2, because
    /// this process saw no end. The launch spellings of <c>play</c> may ask the person, so a canonical <c>play</c>
    /// sends none of them (item AB).
    /// </summary>
    private static AppCommandResponse OlderFirstInstance(
        SingleInstanceIdentity identity, AppCommandEntry entry, string requestId)
    {
        if (entry.Aliases.Contains(string.Empty, StringComparer.Ordinal))
        {
            ActivationPipeClient.TrySend(identity.PipeName, [], ActivationPipeClient.ConnectTimeout);
        }

        return AppCommandCaller.OlderInstance(requestId);
    }

    /// <summary><c>commands</c>: the manifest's own bytes with <c>--json</c> (rule 18, C1), a readable list otherwise.</summary>
    private static void PrintCommands(AppCommandManifest manifest, bool json)
    {
        if (json)
        {
            CommandConsole.Raw(AppCommandManifest.EmbeddedBytes.Span);
            return;
        }

        CommandConsole.Line(AppCommandCaller.CommandList(manifest, manifest.Exe));
    }

    /// <summary>
    /// Rule 9: the message, or with <c>--json</c> the response line itself, on standard output; <c>--result</c> holds the
    /// data of a finished command, whole or not at all.
    /// </summary>
    private static Startup Finish(AppCommandResponse response, bool json, string? resultPath) =>
        Startup.Exit(CommandConsole.Report(response, json, resultPath));

    private static AppCommandRequest Request(AppCommandEntry entry, IReadOnlyList<string> args, string requestId) =>
        AppCommandCaller.NewRequest(entry, args, requestId);

    private static SingleInstanceIdentity Identity() => AppDataProfile.Identity();

    private static string NewRequestId() => AppCommandCaller.NewRequestId();

    /// <summary>What <see cref="Main"/> does next: exit with a code, or run the application, holding the lock or not.</summary>
    private sealed record Startup(int? ExitCode, SingleInstanceLock? Lock)
    {
        /// <summary>The launch line the application takes instead of the raw one, when it was rewritten here.</summary>
        internal IReadOnlyList<string>? Arguments { get; init; }

        internal static Startup Exit(int exitCode) => new(exitCode, null);

        internal static Startup RunApp(SingleInstanceLock? held) => new(null, held);
    }
}
