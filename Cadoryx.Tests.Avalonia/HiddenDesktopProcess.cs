using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Cadoryx.Tests.Ava;

/// <summary>
/// Starts a program on a desktop of its own that is never shown: its windows are real, but never on the user's screen and never
/// given the user's mouse or keyboard. The child process is attached to a Windows Job Object with KILL_ON_JOB_CLOSE before its
/// main thread resumes so that timeouts terminate any child worker processes as well.
/// </summary>
internal static class HiddenDesktopProcess
{
    private const uint GenericAll = 0x10000000;
    private const uint CreateSuspended = 0x00000004;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNoWindow = 0x08000000;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved; public string? Desktop; public string? Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags; public short ShowWindow, Reserved2;
        public nint Reserved3, StdInput, StdOutput, StdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { public nint Process, Thread; public int ProcessId, ThreadId; }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInfo
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseDesktop(nint desktop);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string? application, System.Text.StringBuilder commandLine, nint processAttributes, nint threadAttributes, bool inherit, uint flags, string? environment, string? directory, ref StartupInfo startup, out ProcessInformation information);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetInformationJobObject(nint job, int infoClass, ref JobObjectExtendedLimitInfo info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateJobObject(nint job, uint exitCode);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(nint process, out uint code);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);

    /// <summary>Runs <paramref name="program"/> with <paramref name="arguments"/> and returns its exit code; the entire process tree is killed after <paramref name="timeout"/>.</summary>
    public static int Run(string program, IEnumerable<string> arguments, TimeSpan timeout, IDictionary<string, string>? environment = null)
    {
        var name = "CadoryxAvaloniaTests" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8];
        var desktop = CreateDesktopW(name, 0, 0, 0, GenericAll, 0);
        if (desktop == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        nint job = CreateJobObjectW(0, null);
        if (job != 0)
        {
            var info = new JobObjectExtendedLimitInfo();
            info.BasicLimitInformation.LimitFlags = JobObjectLimitKillOnJobClose;
            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref info, (uint)Marshal.SizeOf<JobObjectExtendedLimitInfo>()))
            {
                CloseHandle(job);
                job = 0;
            }
        }
        try
        {
            var line = new System.Text.StringBuilder(Quote(program));
            foreach (var argument in arguments) line.Append(' ').Append(Quote(argument));
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name };
            string? block = null;
            if (environment is not null)
            {
                var variables = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                    .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "", StringComparer.OrdinalIgnoreCase);
                foreach (var occt in variables.Keys.Where(k => k.StartsWith("CSF_", StringComparison.OrdinalIgnoreCase)).ToList()) variables.Remove(occt);
                foreach (var (key, value) in environment) variables[key] = value;
                block = string.Concat(variables.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => v.Key + "=" + v.Value + "\0")) + "\0";
            }
            if (!CreateProcessW(null, line, 0, 0, false, CreateSuspended | CreateUnicodeEnvironment | CreateNoWindow, block, Path.GetDirectoryName(program), ref startup, out var process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                if (job != 0) AssignProcessToJobObject(job, process.Process);
                if (ResumeThread(process.Thread) == uint.MaxValue)
                {
                    TerminateProcess(process.Process, 0xDEAD);
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                if (WaitForSingleObject(process.Process, (uint)timeout.TotalMilliseconds) != 0)
                {
                    if (job != 0) TerminateJobObject(job, 0xDEAD);
                    TerminateProcess(process.Process, 0xDEAD);
                    WaitForSingleObject(process.Process, 10000);
                    throw new TimeoutException($"{Path.GetFileName(program)} did not end within {timeout}.");
                }
                GetExitCodeProcess(process.Process, out var code);
                return unchecked((int)code);
            }
            finally
            {
                CloseHandle(process.Thread);
                CloseHandle(process.Process);
            }
        }
        finally
        {
            if (job != 0) CloseHandle(job);
            CloseDesktop(desktop);
        }
    }

    private static string Quote(string argument) =>
        argument.Length > 0 && !argument.Any(c => c is ' ' or '\t' or '"') ? argument : "\"" + argument.Replace("\"", "\\\"") + "\"";
}
