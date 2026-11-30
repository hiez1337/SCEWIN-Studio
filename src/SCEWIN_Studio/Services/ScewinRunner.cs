using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;

namespace SCEWIN_Studio.Services;

public class ScewinRunner : IScewinRunner
{
    private static readonly object s_processLock = new();
    private static readonly HashSet<Process> s_trackedProcesses = new();
    private static readonly IntPtr s_jobHandle = InitializeJobObject();
    private const int MaxCapturedOutputChars = 1_000_000;

    static ScewinRunner()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch
        {
        }
    }

    public static readonly string[] TargetProcessNames = new[]
    {
        "SCEWIN_64",
        "SCEWIN64",
        "SCEWIN"
    };

    #region Win32 Job Object (Ensures child processes die with parent)
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int JobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryLimit;
        public UIntPtr PeakJobMemoryLimit;
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

    private static IntPtr InitializeJobObject()
    {
        IntPtr hJob = IntPtr.Zero;
        try
        {
            hJob = CreateJobObject(IntPtr.Zero, null);
            if (hJob != IntPtr.Zero)
            {
                var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
                {
                    BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                    {
                        LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                    }
                };

                int length = Marshal.SizeOf(typeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION));
                IntPtr infoPtr = Marshal.AllocHGlobal(length);
                try
                {
                    Marshal.StructureToPtr(info, infoPtr, false);
                    var setOk = SetInformationJobObject(hJob, JobObjectExtendedLimitInformation, infoPtr, (uint)length);
                    if (!setOk)
                    {
                        Trace.WriteLine($"[WARNING] ScewinRunner: SetInformationJobObject returned false (Error: {Marshal.GetLastWin32Error()})");
                        CloseHandle(hJob);
                        return IntPtr.Zero;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(infoPtr);
                }
            }
            return hJob;
        }
        catch
        {
            if (hJob != IntPtr.Zero)
            {
                try { CloseHandle(hJob); } catch { }
            }
            return IntPtr.Zero;
        }
    }

    private static void TryAssignToJob(Process process)
    {
        if (s_jobHandle != IntPtr.Zero)
        {
            try
            {
                AssignProcessToJobObject(s_jobHandle, process.Handle);
            }
            catch
            {
            }
        }
    }
    #endregion

    public static void KillOrphanProcesses()
    {
        // First kill any tracked active processes without disposing them here
        // (ExecuteScewinAsync's finally block owns disposal, preventing ObjectDisposedException races).
        List<Process> trackedSnapshot;
        lock (s_processLock)
        {
            trackedSnapshot = new List<Process>(s_trackedProcesses);
        }

        foreach (var p in trackedSnapshot)
        {
            try
            {
                if (!p.HasExited)
                {
                    p.Kill(entireProcessTree: true);
                    p.WaitForExit(2000);
                }
            }
            catch
            {
            }
        }

        // Also search OS process table for any orphan SCEWIN processes
        foreach (var procName in TargetProcessNames)
        {
            try
            {
                var processes = Process.GetProcessesByName(procName);
                foreach (var p in processes)
                {
                    using (p)
                    {
                        try
                        {
                            if (!p.HasExited)
                            {
                                p.Kill(entireProcessTree: true);
                                p.WaitForExit(2000);
                            }
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
        }
    }

    public void KillOrphans()
    {
        KillOrphanProcesses();
    }

    public bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public async Task<(bool success, string output, string error)> ExportNvramAsync(string scewinPath, string outputFilePath)
    {
        if (!TryValidateScriptPath(outputFilePath, out var normalizedPath, out var pathError))
        {
            return (false, string.Empty, pathError);
        }

        return await ExecuteScewinAsync(scewinPath, new[] { "/o", "/s", normalizedPath, "/q" });
    }

    public async Task<(bool success, string output, string error)> ImportNvramAsync(string scewinPath, string diffFilePath)
    {
        if (!TryValidateScriptPath(diffFilePath, out var normalizedPath, out var pathError))
        {
            return (false, string.Empty, pathError);
        }

        if (!File.Exists(normalizedPath))
        {
            return (false, string.Empty, $"Script file not found at: {normalizedPath}");
        }

        return await ExecuteScewinAsync(scewinPath, new[] { "/i", "/s", normalizedPath, "/ds", "/q" });
    }

    internal static bool TryValidateScriptPath(string? filePath, out string normalizedPath, out string error)
    {
        normalizedPath = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(filePath))
        {
            error = "Script file path cannot be empty.";
            return false;
        }

        foreach (char c in filePath)
        {
            if (char.IsControl(c) || c == '"')
            {
                error = "Script file path contains invalid characters.";
                return false;
            }
        }

        try
        {
            normalizedPath = Path.GetFullPath(filePath);
            return true;
        }
        catch (Exception ex)
        {
            error = $"Invalid script file path: {ex.Message}";
            return false;
        }
    }

    private async Task<(bool success, string output, string error)> ExecuteScewinAsync(string scewinPath, IReadOnlyList<string> arguments)
    {
        if (string.IsNullOrWhiteSpace(scewinPath))
        {
            return (false, string.Empty, "SCEWIN binary path is empty.");
        }

        string fullExePath;
        try
        {
            fullExePath = Path.GetFullPath(scewinPath);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"Invalid SCEWIN path: {ex.Message}");
        }

        if (!fullExePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(fullExePath))
        {
            return (false, string.Empty, $"SCEWIN binary not found at: {scewinPath}");
        }

        var workingDir = Path.GetDirectoryName(fullExePath) ?? AppDomain.CurrentDomain.BaseDirectory;

        // Check required driver files
        if (!File.Exists(Path.Combine(workingDir, "amifldrv64.sys")) ||
            !File.Exists(Path.Combine(workingDir, "amigendrv64.sys")))
        {
            return (false, string.Empty, "Missing required kernel drivers (amifldrv64.sys, amigendrv64.sys) in the SCEWIN folder.");
        }

        if (!IsAdministrator())
        {
            return (false, string.Empty, "Для прямого доступа к NVRAM через драйверы ядра AMI требуются права Администратора. Запустите SCEWIN Studio от имени Администратора (Run as administrator).");
        }

        // Clean up any stale/orphaned instances before executing
        KillOrphanProcesses();

        return await Task.Run(() =>
        {
            Process? process = null;
            var startTimeUtc = DateTime.UtcNow;
            try
            {
                Encoding consoleEncoding;
                try
                {
                    consoleEncoding = Encoding.GetEncoding(System.Globalization.CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
                }
                catch
                {
                    consoleEncoding = Encoding.UTF8;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = fullExePath,
                    WorkingDirectory = workingDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = consoleEncoding,
                    StandardErrorEncoding = consoleEncoding
                };

                foreach (var arg in arguments)
                {
                    psi.ArgumentList.Add(arg);
                }

                process = new Process { StartInfo = psi, EnableRaisingEvents = true };
                var stdout = new StringBuilder();
                var stderr = new StringBuilder();
                var stdoutLock = new object();
                var stderrLock = new object();

                process.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (stdoutLock)
                    {
                        if (stdout.Length < MaxCapturedOutputChars)
                        {
                            stdout.AppendLine(e.Data);
                        }
                    }
                };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (stderrLock)
                    {
                        if (stderr.Length < MaxCapturedOutputChars)
                        {
                            stderr.AppendLine(e.Data);
                        }
                    }
                };

                lock (s_processLock)
                {
                    s_trackedProcesses.Add(process);
                }

                process.Start();
                TryAssignToJob(process);

                // Close standard input immediately so console never blocks waiting for input
                try
                {
                    process.StandardInput.Close();
                }
                catch
                {
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                bool exited = process.WaitForExit(60000); // 60s timeout
                if (!exited)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(3000);
                    }
                    catch
                    {
                    }
                    string partialOutput;
                    lock (stdoutLock)
                    {
                        partialOutput = stdout.ToString();
                    }
                    return (false, partialOutput, "Command timed out after 60 seconds.");
                }

                // Drain asynchronous standard output / standard error buffers per MSDN documentation
                process.WaitForExit();

                // Check log-file.txt only if updated during this execution
                var localLog = Path.Combine(workingDir, "log-file.txt");
                if (File.Exists(localLog))
                {
                    try
                    {
                        var info = new FileInfo(localLog);
                        if (info.LastWriteTimeUtc >= startTimeUtc.AddSeconds(-2) && info.Length <= MaxCapturedOutputChars)
                        {
                            var logContent = File.ReadAllText(localLog);
                            lock (stdoutLock)
                            {
                                stdout.AppendLine("\n--- log-file.txt ---");
                                stdout.AppendLine(logContent);
                            }
                        }
                    }
                    catch
                    {
                    }
                }

                bool isSuccess = process.ExitCode == 0;
                string finalStdout;
                string finalStderr;
                lock (stdoutLock) { finalStdout = stdout.ToString(); }
                lock (stderrLock) { finalStderr = stderr.ToString(); }
                return (isSuccess, finalStdout, finalStderr);
            }
            catch (Exception ex)
            {
                return (false, string.Empty, $"Failed to run SCEWIN: {ex.Message}");
            }
            finally
            {
                if (process != null)
                {
                    lock (s_processLock)
                    {
                        s_trackedProcesses.Remove(process);
                    }

                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill(entireProcessTree: true);
                            process.WaitForExit(3000);
                        }
                    }
                    catch
                    {
                    }
                    process.Dispose();
                }
            }
        });
    }
}
