#if !STORE_BUILD
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0342 / <c>REMOTE-CONTROL</c> rule 27: runs the one command of the terminal verb in the Windows command shell,
/// as this program's user and never elevated, and answers what it printed and how it ended. It is reached only through
/// the target's gates - the switch, the ticked controller, the class granted to it, consent, the log - and asks them
/// again before it starts and every second while the command runs. This file is absent from the Microsoft Store build
/// (rule 28).
/// </summary>
internal static class AppShellCommand
{
    private const string ShellName = "cmd.exe";
    private const int ReadSize = 4096;

    private static readonly TimeSpan Watch = TimeSpan.FromSeconds(1);

    /// <summary>How long to collect the remaining output after ending the job.</summary>
    private static readonly TimeSpan DrainGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// <paramref name="stillPermitted"/> answers whether rules 8 and 9 hold at this moment. A caller that brings no such
    /// gate is refused.
    /// </summary>
    internal static Task<AppCommandResponse> RunAsync(
        string requestId, AppCommandParse parse, Func<bool>? stillPermitted, CancellationToken cancellationToken)
    {
        if (AppRemoteSurface.IsElevated)
        {
            return Task.FromResult(RemoteExec.RefusedElevated(requestId));
        }

        if (stillPermitted is null || !stillPermitted())
        {
            return Task.FromResult(RemoteCommandAnswer.NotPermitted(requestId));
        }

        // The one strict parser has judged both options before this is reached.
        var command = parse.Value(RemoteExec.CommandOption)!;
        _ = RemoteExec.TryTimeout(parse.Value(RemoteExec.TimeoutOption), out var seconds);
        return Task.Run(
            () => RunShellAsync(requestId, command, TimeSpan.FromSeconds(seconds), stillPermitted, cancellationToken),
            cancellationToken);
    }

    private static async Task<AppCommandResponse> RunShellAsync(
        string requestId, string command, TimeSpan allowed, Func<bool> stillPermitted, CancellationToken cancellationToken)
    {
        try
        {
            using var job = AppShellProcess.CreateJob();
            using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            using var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            cancellationToken.ThrowIfCancellationRequested();
            if (!stillPermitted())
            {
                return RemoteCommandAnswer.NotPermitted(requestId);
            }

            using var shell = AppShellProcess.Start(job, Path.Combine(Environment.SystemDirectory, ShellName),
                RemoteExec.ShellArguments(command), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                input, output);
            using var stopOnCancellation = cancellationToken.Register(job.Dispose);
            // A command reading stdin sees EOF as soon as the parent's write end closes.
            input.Dispose();
            return await WatchShellAsync(requestId, allowed, stillPermitted, cancellationToken, job, shell, output)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return RemoteExec.ShellRefused(requestId);
        }
    }

    private static async Task<AppCommandResponse> WatchShellAsync(string requestId, TimeSpan allowed,
        Func<bool> stillPermitted, CancellationToken cancellationToken, SafeFileHandle job, SafeWaitHandle shell,
        Stream output)
    {
        using var waitHandle = new ShellWaitHandle(shell);
        using var drainCancellation = new CancellationTokenSource();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(waitHandle, static (state, _) =>
            ((TaskCompletionSource)state!).TrySetResult(), ended, Timeout.Infinite, executeOnlyOnce: true);
        try
        {
            var printed = new CappedOutput(RemoteCommandAnswer.MaximumPayloadBytes);
            var drain = printed.ReadAsync(output, drainCancellation.Token);
            var running = Stopwatch.StartNew();
            while (!ended.Task.IsCompleted)
            {
                await Task.WhenAny(ended.Task, Task.Delay(Watch, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (ended.Task.IsCompleted)
                {
                    break;
                }

                if (!stillPermitted())
                {
                    job.Dispose();
                    return RemoteCommandAnswer.NotPermitted(requestId);
                }

                if (running.Elapsed >= allowed)
                {
                    job.Dispose();
                    await Task.WhenAny(drain, Task.Delay(DrainGrace, CancellationToken.None)).ConfigureAwait(false);
                    var (soFar, cut) = printed.Take(ConsoleEncoding());
                    return RemoteExec.Outlived(requestId, soFar, cut);
                }
            }

            job.Dispose();
            await Task.WhenAny(drain, Task.Delay(DrainGrace, cancellationToken)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var (text, truncated) = printed.Take(ConsoleEncoding());
            return AppShellProcess.GetExitCodeProcess(shell, out var exitCode)
                ? RemoteExec.Ran(requestId, exitCode, text, truncated)
                : RemoteExec.ShellRefused(requestId);
        }
        finally
        {
            job.Dispose();
            drainCancellation.Cancel();
            registration.Unregister(null);
        }
    }

    private sealed class ShellWaitHandle : WaitHandle
    {
        internal ShellWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }

    /// <summary>The code page the command shell and its tools write in.</summary>
    private static Encoding ConsoleEncoding()
    {
        var page = (int)GetOEMCP();
        return CodePagesEncodingProvider.Instance.GetEncoding(page)
            ?? (page == Encoding.UTF8.CodePage ? Encoding.UTF8 : Encoding.Latin1);
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetOEMCP();

    /// <summary>
    /// Standard output and standard error together, in the order the pieces arrive, kept up to a bound. What is above it
    /// is read and thrown away, so the command never stalls on a full pipe.
    /// </summary>
    private sealed class CappedOutput(int capacity)
    {
        private readonly MemoryStream _kept = new();
        private bool _cut;

        internal async Task ReadAsync(Stream source, CancellationToken cancellationToken)
        {
            var piece = new byte[ReadSize];
            try
            {
                int read;
                while ((read = await source.ReadAsync(piece, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    lock (_kept)
                    {
                        var room = (int)Math.Min(read, capacity - _kept.Length);
                        _kept.Write(piece, 0, room);
                        _cut |= room < read;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The command ended and the reply no longer needs the pipe.
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                // The pipe went with the process; what had arrived is kept.
            }
        }

        internal (string Text, bool Cut) Take(Encoding encoding)
        {
            lock (_kept)
            {
                return (encoding.GetString(_kept.GetBuffer(), 0, (int)_kept.Length), _cut);
            }
        }
    }
}
#endif
