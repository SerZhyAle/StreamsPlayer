#if !STORE_BUILD
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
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
    private const string CompatibilityVariable = "__COMPAT_LAYER";

    /// <summary>A program whose manifest asks for elevation starts as this user instead, and fails if it needs more.</summary>
    private const string AsInvoker = "RunAsInvoker";

    private const int ReadSize = 4096;

    private static readonly TimeSpan Watch = TimeSpan.FromSeconds(1);

    /// <summary>How long the output is awaited after the shell ended: a process it left running may hold the pipes open.</summary>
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
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, ShellName),
            Arguments = RemoteExec.ShellArguments(command),
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment[CompatibilityVariable] = AsInvoker;
        using var shell = new Process { StartInfo = start };
        try
        {
            if (!shell.Start())
            {
                return RemoteExec.ShellRefused(requestId);
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException or IOException)
        {
            return RemoteExec.ShellRefused(requestId);
        }

        var printed = new CappedOutput(RemoteCommandAnswer.MaximumPayloadBytes);
        try
        {
            // Nothing will be typed: a command that asks for input reads its end.
            shell.StandardInput.Close();
            var drain = Task.WhenAll(
                printed.ReadAsync(shell.StandardOutput.BaseStream), printed.ReadAsync(shell.StandardError.BaseStream));
            var ended = shell.WaitForExitAsync(CancellationToken.None);
            var running = Stopwatch.StartNew();
            while (!ended.IsCompleted)
            {
                await Task.WhenAny(ended, Task.Delay(Watch, cancellationToken)).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (ended.IsCompleted)
                {
                    break;
                }

                if (!stillPermitted())
                {
                    return RemoteCommandAnswer.NotPermitted(requestId);
                }

                if (running.Elapsed >= allowed)
                {
                    Stop(shell);
                    await Task.WhenAny(drain, Task.Delay(DrainGrace, CancellationToken.None)).ConfigureAwait(false);
                    var (soFar, cut) = printed.Take(ConsoleEncoding());
                    return RemoteExec.Outlived(requestId, soFar, cut);
                }
            }

            await Task.WhenAny(drain, Task.Delay(DrainGrace, CancellationToken.None)).ConfigureAwait(false);
            var (output, truncated) = printed.Take(ConsoleEncoding());
            return RemoteExec.Ran(requestId, shell.ExitCode, output, truncated);
        }
        finally
        {
            // Whatever ended this method - a withdrawn permission, the program closing, a fault - nothing it started
            // goes on running unwatched.
            Stop(shell);
        }
    }

    /// <summary>Ends the shell and what it started, when it is still running.</summary>
    private static void Stop(Process shell)
    {
        try
        {
            if (!shell.HasExited)
            {
                shell.Kill(entireProcessTree: true);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception
                                              or NotSupportedException or AggregateException)
        {
            // Already gone, or a process of the tree that Windows does not let this user end.
        }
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

        internal async Task ReadAsync(Stream source)
        {
            var piece = new byte[ReadSize];
            try
            {
                int read;
                while ((read = await source.ReadAsync(piece, CancellationToken.None).ConfigureAwait(false)) > 0)
                {
                    lock (_kept)
                    {
                        var room = (int)Math.Min(read, capacity - _kept.Length);
                        _kept.Write(piece, 0, room);
                        _cut |= room < read;
                    }
                }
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
