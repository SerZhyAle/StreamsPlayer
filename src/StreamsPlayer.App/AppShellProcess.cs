#if !STORE_BUILD
using System.Collections;
using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace StreamsPlayer.App;

internal static class AppShellProcess
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int ProcThreadAttributeHandleList = 0x00020002;
    private const int ProcThreadAttributeJobList = 0x0002000D;
    private const uint StartfUseStdHandles = 0x00000100;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNoWindow = 0x08000000;

    internal static SafeFileHandle CreateJob()
    {
        var job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new JobExtendedLimits { Basic = new JobBasicLimits { Flags = JobObjectLimitKillOnJobClose } };
        if (job.IsInvalid || !SetInformationJobObject(job, JobObjectExtendedLimitInformation, in limits,
                (uint)Marshal.SizeOf<JobExtendedLimits>()))
        {
            var error = new Win32Exception();
            job.Dispose();
            throw error;
        }

        return job;
    }

    internal static unsafe SafeWaitHandle Start(SafeFileHandle job, string executable, string arguments,
        string directory, AnonymousPipeServerStream input, AnonymousPipeServerStream output)
    {
        nuint size = 0;
        InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
        var attributes = Marshal.AllocHGlobal(checked((int)size));
        var initialized = false;
        try
        {
            initialized = InitializeProcThreadAttributeList(attributes, 2, 0, ref size);
            if (!initialized)
            {
                throw new Win32Exception();
            }

            var inputHandle = input.ClientSafePipeHandle.DangerousGetHandle();
            var outputHandle = output.ClientSafePipeHandle.DangerousGetHandle();
            IntPtr* handles = stackalloc IntPtr[] { inputHandle, outputHandle };
            IntPtr* jobs = stackalloc IntPtr[] { job.DangerousGetHandle() };
            // Assign the job before the shell's first instruction, including when it immediately starts a child.
            if (!UpdateProcThreadAttribute(attributes, 0, ProcThreadAttributeHandleList, (IntPtr)handles,
                    (nuint)(2 * IntPtr.Size), IntPtr.Zero, IntPtr.Zero)
                || !UpdateProcThreadAttribute(attributes, 0, ProcThreadAttributeJobList, (IntPtr)jobs,
                    (nuint)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
            {
                throw new Win32Exception();
            }

            var startup = new StartupInfoEx
            {
                Info = new StartupInfo
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(), Flags = StartfUseStdHandles,
                    StandardInput = inputHandle, StandardOutput = outputHandle, StandardError = outputHandle
                },
                Attributes = attributes
            };
            var commandLine = new StringBuilder($"\"{executable}\" {arguments}");
            var environment = InvokerEnvironment();
            fixed (char* block = environment)
            {
                if (!CreateProcessW(executable, commandLine, IntPtr.Zero, IntPtr.Zero, true,
                        ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateNoWindow,
                        (IntPtr)block, directory, ref startup, out var process))
                {
                    throw new Win32Exception();
                }

                CloseHandle(process.Thread);
                return new SafeWaitHandle(process.Process, ownsHandle: true);
            }
        }
        finally
        {
            if (initialized)
            {
                DeleteProcThreadAttributeList(attributes);
            }

            Marshal.FreeHGlobal(attributes);
            input.DisposeLocalCopyOfClientHandle();
            output.DisposeLocalCopyOfClientHandle();
        }
    }

    private static string InvokerEnvironment()
    {
        // Change only the child's environment. Other launches in the player use the original one.
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry item in Environment.GetEnvironmentVariables())
        {
            variables[(string)item.Key] = (string)item.Value!;
        }

        variables["__COMPAT_LAYER"] = "RunAsInvoker";
        return string.Concat(variables.Select(variable => $"{variable.Key}={variable.Value}\0")) + "\0";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobBasicLimits
    {
        public long PerProcessUserTime;
        public long PerJobUserTime;
        public uint Flags;
        public nuint MinimumWorkingSet;
        public nuint MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobExtendedLimits
    {
        public JobBasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, ReservedSize;
        public IntPtr ReservedBytes, StandardInput, StandardOutput, StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass,
        in JobExtendedLimits limits, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr attributes, int count, int flags, ref nuint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr attributes, uint flags, nint attribute, IntPtr value,
        nuint size, IntPtr previousValue, IntPtr returnSize);

    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr attributes);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder commandLine, IntPtr processAttributes,
        IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string directory,
        ref StartupInfoEx startup, out ProcessInformation process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll")]
    internal static extern bool GetExitCodeProcess(SafeWaitHandle process, out int exitCode);
}
#endif
