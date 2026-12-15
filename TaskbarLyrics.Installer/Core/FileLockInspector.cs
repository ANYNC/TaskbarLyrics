using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TaskbarLyrics.Installer.Core;

internal sealed record FileLockOwner(int ProcessId, string ProcessName, string? ImagePath, bool CanTerminate);

internal static unsafe partial class FileLockInspector
{
    private const uint WM_CLOSE = 0x0010;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint PROCESS_TERMINATE = 0x0001;
    private const uint WAIT_OBJECT_0 = 0x00000000;
    private const int ERROR_SUCCESS = 0;
    private const int ERROR_MORE_DATA = 234;
    private const int ERROR_SHARING_VIOLATION = 32;
    private const int ERROR_LOCK_VIOLATION = 33;

    private static int s_targetClosePid;

    public static bool IsSharingViolation(IOException ex)
    {
        var win32 = ex.HResult & 0xFFFF;
        return win32 is ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION;
    }

    public static IReadOnlyList<FileLockOwner> FindLockingProcesses(IEnumerable<string> filePaths)
    {
        var targets = filePaths
            .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (targets.Length == 0)
        {
            return [];
        }

        uint sessionHandle = 0;
        var sessionKey = stackalloc char[64];
        if (RmStartSession(&sessionHandle, 0, sessionKey) != ERROR_SUCCESS)
        {
            return [];
        }

        try
        {
            var handles = new GCHandle[targets.Length];
            var ptrs = new char*[targets.Length];
            try
            {
                for (var i = 0; i < targets.Length; i++)
                {
                    handles[i] = GCHandle.Alloc(targets[i], GCHandleType.Pinned);
                    ptrs[i] = (char*)handles[i].AddrOfPinnedObject();
                }

                fixed (char** pResources = ptrs)
                {
                    if (RmRegisterResources(sessionHandle, (uint)targets.Length, pResources, 0, null, 0, null) != ERROR_SUCCESS)
                    {
                        return [];
                    }
                }
            }
            finally
            {
                for (var i = 0; i < handles.Length; i++)
                {
                    if (handles[i].IsAllocated)
                    {
                        handles[i].Free();
                    }
                }
            }

            uint needed = 0;
            uint count = 0;
            uint rebootReasons = 0;
            var status = RmGetList(sessionHandle, &needed, &count, null, &rebootReasons);
            if (status == ERROR_SUCCESS || needed == 0)
            {
                return [];
            }

            if (status != ERROR_MORE_DATA)
            {
                return [];
            }

            var buffer = new RM_PROCESS_INFO[needed];
            count = needed;
            fixed (RM_PROCESS_INFO* pInfo = buffer)
            {
                status = RmGetList(sessionHandle, &needed, &count, pInfo, &rebootReasons);
                if (status != ERROR_SUCCESS)
                {
                    return [];
                }
            }

            var currentPid = Environment.ProcessId;
            var owners = new List<FileLockOwner>();
            var seen = new HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                var info = buffer[i];
                var pid = (int)info.Process.DwProcessId;
                if (pid == currentPid || !seen.Add(pid))
                {
                    continue;
                }

                var appName = ReadFixedString(info.StrAppName, 256);
                var imagePath = TryGetVerifiedProcessImage(pid, info.Process.ProcessStartTime, out var verified);
                var isCriticalOrService = info.ApplicationType is RmApplicationType.RmCritical or RmApplicationType.RmService;
                var canTerminate = verified && !isCriticalOrService && !IsCriticalProcess(pid);
                owners.Add(new FileLockOwner(pid, string.IsNullOrWhiteSpace(appName) ? Path.GetFileName(imagePath ?? string.Empty) : appName, imagePath, canTerminate));
            }

            return owners;
        }
        catch
        {
            return [];
        }
        finally
        {
            _ = RmEndSession(sessionHandle);
        }
    }

    public static IReadOnlyList<int> FindProcessesInDirectory(string installDirectory)
    {
        if (string.IsNullOrWhiteSpace(installDirectory) || !Directory.Exists(installDirectory))
        {
            return [];
        }

        var normalizedDir = Path.GetFullPath(installDirectory).TrimEnd('\\') + '\\';
        var currentPid = Environment.ProcessId;
        var currentSession = Process.GetCurrentProcess().SessionId;
        var result = new List<int>();

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id == currentPid || proc.SessionId != currentSession)
                {
                    continue;
                }

                var image = TryGetProcessImage(proc.Id);
                if (!string.IsNullOrEmpty(image) &&
                    image.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(proc.Id);
                }
            }
            catch
            {
                // Ignore inaccessible processes.
            }
            finally
            {
                proc.Dispose();
            }
        }

        return result;
    }

    public static bool TryGracefullyCloseProcesses(IEnumerable<int> processIds, TimeSpan timeout)
    {
        var pids = processIds.Distinct().Where(pid => pid > 0 && pid != Environment.ProcessId).ToArray();
        if (pids.Length == 0)
        {
            return true;
        }

        var handles = new List<(int Pid, nint Handle)>();
        try
        {
            foreach (var pid in pids)
            {
                var handle = OpenProcess(SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
                if (handle != 0)
                {
                    handles.Add((pid, handle));
                    RequestCloseWindows(pid);
                }
            }

            if (handles.Count == 0)
            {
                return true;
            }

            var deadline = Environment.TickCount64 + (long)Math.Max(0, timeout.TotalMilliseconds);
            while (Environment.TickCount64 < deadline)
            {
                var allExited = true;
                foreach (var (_, h) in handles)
                {
                    if (WaitForSingleObject(h, 0) != WAIT_OBJECT_0)
                    {
                        allExited = false;
                        break;
                    }
                }

                if (allExited)
                {
                    return true;
                }

                Thread.Sleep(80);
            }

            return handles.All(item => WaitForSingleObject(item.Handle, 0) == WAIT_OBJECT_0);
        }
        finally
        {
            foreach (var (_, h) in handles)
            {
                _ = CloseHandle(h);
            }
        }
    }

    public static void ForceTerminateProcesses(IEnumerable<int> processIds)
    {
        foreach (var pid in processIds.Distinct())
        {
            if (pid <= 0 || pid == Environment.ProcessId || IsCriticalProcess(pid))
            {
                continue;
            }

            var handle = OpenProcess(PROCESS_TERMINATE | SYNCHRONIZE, false, (uint)pid);
            if (handle == 0)
            {
                continue;
            }

            try
            {
                if (WaitForSingleObject(handle, 0) == WAIT_OBJECT_0)
                {
                    continue;
                }

                InstallerLogger.Warn($"Force-terminating process PID {pid}.");
                _ = TerminateProcess(handle, 1);
                _ = WaitForSingleObject(handle, 3000);
            }
            finally
            {
                _ = CloseHandle(handle);
            }
        }
    }

    private static void RequestCloseWindows(int pid)
    {
        s_targetClosePid = pid;
        _ = EnumWindows(&EnumWindowCloseCallback, 0);
        s_targetClosePid = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumWindowCloseCallback(nint hwnd, nint lParam)
    {
        uint ownerPid = 0;
        _ = GetWindowThreadProcessId(hwnd, &ownerPid);
        if ((int)ownerPid == s_targetClosePid)
        {
            _ = PostMessageW(hwnd, WM_CLOSE, 0, 0);
        }

        return 1;
    }

    private static string? TryGetVerifiedProcessImage(int pid, FILETIME expectedStartTime, out bool verified)
    {
        verified = false;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            FILETIME created, exit, kernel, user;
            if (!GetProcessTimes(handle, &created, &exit, &kernel, &user) ||
                created.DwLowDateTime != expectedStartTime.DwLowDateTime ||
                created.DwHighDateTime != expectedStartTime.DwHighDateTime)
            {
                return null;
            }

            verified = true;
            return QueryImagePath(handle);
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static string? TryGetProcessImage(int pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            return QueryImagePath(handle);
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static string? QueryImagePath(nint processHandle)
    {
        var buffer = new char[1024];
        var size = (uint)buffer.Length;
        fixed (char* pBuf = buffer)
        {
            return QueryFullProcessImageNameW(processHandle, 0, pBuf, &size)
                ? new string(pBuf, 0, (int)size)
                : null;
        }
    }

    private static bool IsCriticalProcess(int pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (handle == 0)
        {
            return true;
        }

        try
        {
            int critical = 0;
            return !IsProcessCritical(handle, &critical) || critical != 0;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static string ReadFixedString(char* ptr, int maxLen)
    {
        var len = 0;
        while (len < maxLen && ptr[len] != '\0')
        {
            len++;
        }

        return len == 0 ? string.Empty : new string(ptr, 0, len);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint DwLowDateTime;
        public uint DwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public uint DwProcessId;
        public FILETIME ProcessStartTime;
    }

    private enum RmApplicationType
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        public fixed char StrAppName[256];
        public fixed char StrServiceShortName[64];
        public RmApplicationType ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        public int BRestartable;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmStartSession(uint* pSessionHandle, uint dwSessionFlags, char* strSessionKey);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmEndSession(uint dwSessionHandle);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmRegisterResources(
        uint dwSessionHandle,
        uint nFiles,
        char** rgsFileNames,
        uint nApplications,
        void* rgApplications,
        uint nServices,
        char** rgsServiceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static partial int RmGetList(
        uint dwSessionHandle,
        uint* pnProcInfoNeeded,
        uint* pnProcInfo,
        RM_PROCESS_INFO* rgAffectedApps,
        uint* lpdwRebootReasons);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint dwDesiredAccess, [MarshalAs(UnmanagedType.Bool)] bool bInheritHandle, uint dwProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(nint hHandle, uint dwMilliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint hProcess, uint uExitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageNameW(nint hProcess, uint dwFlags, char* lpExeName, uint* lpdwSize);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint hProcess, FILETIME* lpCreationTime, FILETIME* lpExitTime, FILETIME* lpKernelTime, FILETIME* lpUserTime);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsProcessCritical(nint hProcess, int* critical);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(delegate* unmanaged[Stdcall]<nint, nint, int> lpEnumFunc, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, uint* lpdwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);
}
