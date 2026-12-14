using System.Runtime.InteropServices;
using System.Text;
using StreamsPlayer.Core;

namespace StreamsPlayer.App;

/// <summary>
/// STRWIN-0394, <c>APP-COMMANDS</c> 0.4 item AC.2: starts a detached copy of this executable with no arguments and no
/// inherited standard handles, preserving the caller's environment (including <c>STREAMSPLAYER_DATA_DIRECTORY</c>),
/// so a caller that waits or pipes is released when the waiting client exits while the resident instance stays running.
/// </summary>
internal static class DetachedProcessLauncher
{
    private const uint DetachedProcess = 0x00000008;
    private const uint CreateNewProcessGroup = 0x00000200;
    private const uint StartfUseStdHandles = 0x00000100;
    private const uint WaitObject0 = 0x00000000;

    /// <summary>Launches the current executable with no arguments (the plain start of item A.4).</summary>
    internal static IColdStartProcess? LaunchSelfBare()
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return null;
        }

        return LaunchBare(executable);
    }

    internal static IColdStartProcess? LaunchBare(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        var startup = new StartupInfo
        {
            cb = Marshal.SizeOf<StartupInfo>(),
            dwFlags = StartfUseStdHandles,
            hStdInput = IntPtr.Zero,
            hStdOutput = IntPtr.Zero,
            hStdError = IntPtr.Zero
        };

        var commandLine = new StringBuilder($"\"{executablePath}\"");
        if (!CreateProcessW(
                executablePath,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                bInheritHandles: false,
                DetachedProcess | CreateNewProcessGroup,
                IntPtr.Zero,
                null,
                ref startup,
                out var processInfo))
        {
            return null;
        }

        if (processInfo.hThread != IntPtr.Zero)
        {
            CloseHandle(processInfo.hThread);
        }

        return new DetachedProcessHandle(processInfo.hProcess);
    }

    private sealed class DetachedProcessHandle(IntPtr processHandle) : IColdStartProcess
    {
        private IntPtr _processHandle = processHandle;

        public bool HasExited
        {
            get
            {
                var handle = Volatile.Read(ref _processHandle);
                return handle == IntPtr.Zero || WaitForSingleObject(handle, 0) == WaitObject0;
            }
        }

        public void Dispose()
        {
            var handle = Interlocked.Exchange(ref _processHandle, IntPtr.Zero);
            if (handle != IntPtr.Zero)
            {
                CloseHandle(handle);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(
        string? lpApplicationName,
        StringBuilder? lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string? lpCurrentDirectory,
        ref StartupInfo lpStartupInfo,
        out ProcessInformation lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);
}
