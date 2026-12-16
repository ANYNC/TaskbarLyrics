using System.Diagnostics;

namespace TaskbarLyrics.Installer.Core;

internal interface IInstallLockGuard : IDisposable
{
    bool IsHeld { get; }
    bool TryAcquire();
    void Release();
    bool TryTerminateRunningAppAndAcquire(TimeSpan timeout, string? installDirectory = null);
}

internal sealed class InstallerInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\TaskbarLyrics.Installer.SingleInstance";
    private Mutex? _mutex;

    public bool IsPrimaryInstance { get; }

    private InstallerInstanceGuard(Mutex? mutex, bool isPrimary)
    {
        _mutex = mutex;
        IsPrimaryInstance = isPrimary;
    }

    public static InstallerInstanceGuard TryAcquire(string? customName = null)
    {
        var mutex = new Mutex(initiallyOwned: true, name: customName ?? MutexName, out var createdNew);
        if (createdNew)
        {
            return new InstallerInstanceGuard(mutex, isPrimary: true);
        }

        mutex.Dispose();
        return new InstallerInstanceGuard(null, isPrimary: false);
    }

    public void Dispose()
    {
        if (_mutex is null)
        {
            return;
        }

        try
        {
            _mutex.ReleaseMutex();
        }
        catch
        {
            // Ignore release error on teardown.
        }
        finally
        {
            _mutex.Dispose();
            _mutex = null;
        }
    }
}

internal sealed class InstallLockGuard : IInstallLockGuard
{
    private readonly string _lockFilePath;
    private FileStream? _lockStream;

    public InstallLockGuard(string? lockFilePath = null)
    {
        _lockFilePath = lockFilePath ?? GetDefaultLockFilePath();
    }

    public bool IsHeld => _lockStream is not null;

    public static string GetDefaultLockFilePath() =>
        Path.Combine(InstallEnvironment.GetUserDataLocalDirectory(), "TaskbarLyrics.lock");

    public bool TryAcquire()
    {
        if (_lockStream is not null)
        {
            return true;
        }

        try
        {
            var directory = Path.GetDirectoryName(_lockFilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            _lockStream = new FileStream(
                _lockFilePath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Release()
    {
        if (_lockStream is null)
        {
            return;
        }

        try
        {
            _lockStream.Dispose();
        }
        finally
        {
            _lockStream = null;
        }
    }

    public bool TryTerminateRunningAppAndAcquire(TimeSpan timeout, string? installDirectory = null)
    {
        if (TryAcquire())
        {
            return true;
        }

        // Step 1: Request graceful WM_CLOSE on matching processes first so TaskbarLyrics can save state & clean up taskbar host.
        var candidatePids = CollectRunningAppProcessIds(installDirectory);
        if (candidatePids.Count > 0)
        {
            InstallerLogger.Info($"Requesting graceful close for {candidatePids.Count} running app process(es).");
            _ = FileLockInspector.TryGracefullyCloseProcesses(candidatePids, TimeSpan.FromMilliseconds(2200));
            if (TryAcquire())
            {
                return true;
            }

            // Step 2: Force-terminate remaining verified processes from this session/install directory.
            FileLockInspector.ForceTerminateProcesses(candidatePids);
        }

        // Step 3: Fallback current-session taskkill for any remaining TaskbarLyrics executable holding the per-user lock.
        if (!TryAcquire())
        {
            TerminateCurrentSessionAppProcesses();
        }

        var deadline = Environment.TickCount64 + (long)Math.Max(0, timeout.TotalMilliseconds);
        while (true)
        {
            if (TryAcquire())
            {
                return true;
            }

            if (Environment.TickCount64 >= deadline)
            {
                return false;
            }

            Thread.Sleep(100);
        }
    }

    private static List<int> CollectRunningAppProcessIds(string? installDirectory)
    {
        var pids = new HashSet<int>();
        if (!string.IsNullOrWhiteSpace(installDirectory))
        {
            foreach (var pid in FileLockInspector.FindProcessesInDirectory(installDirectory))
            {
                pids.Add(pid);
            }
        }

        var currentPid = Environment.ProcessId;
        var sessionId = Process.GetCurrentProcess().SessionId;
        foreach (var name in new[] { "TaskbarLyrics", "TaskbarLyrics.App" })
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (proc.Id != currentPid && proc.SessionId == sessionId)
                        {
                            pids.Add(proc.Id);
                        }
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch
            {
                // Ignore process enumeration errors.
            }
        }

        return [.. pids];
    }

    private static void TerminateCurrentSessionAppProcesses()
    {
        try
        {
            var sessionId = Process.GetCurrentProcess().SessionId;
            var userName = Environment.UserName;
            var systemDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var taskkillPath = Path.Combine(systemDir, "taskkill.exe");

            var startInfo = new ProcessStartInfo
            {
                FileName = taskkillPath,
                Arguments = $"/F /FI \"SESSION eq {sessionId}\" /FI \"USERNAME eq {userName}\" /IM TaskbarLyrics.exe /IM TaskbarLyrics.App.exe",
                CreateNoWindow = true,
                UseShellExecute = false
            };

            using var process = Process.Start(startInfo);
            process?.WaitForExit(5000);
        }
        catch
        {
            // Fall through to lock polling.
        }
    }

    public void Dispose() => Release();
}
