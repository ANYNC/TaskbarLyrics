using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace TaskbarLyrics.Installer.Core;

internal static unsafe partial class InstallerLogger
{
    private const uint FILE_APPEND_DATA = 0x0004;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_ALWAYS = 4;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x0400;

    private static readonly object Gate = new();
    private static string? s_logPath;

    public static string? CurrentLogPath => s_logPath;

    public static void Initialize(string? explicitLogPath = null)
    {
        lock (Gate)
        {
            if (!string.IsNullOrWhiteSpace(explicitLogPath))
            {
                s_logPath = Path.GetFullPath(explicitLogPath);
                return;
            }

            var folder = Path.Combine(Path.GetTempPath(), "TaskbarLyrics", "setup");
            var pid = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            s_logPath = Path.Combine(folder, $"{pid}.log");
        }
    }

    public static void Info(string message) => WriteLine("INFO", message);

    public static void Warn(string message) => WriteLine("WARN", message);

    public static void Error(string message) => WriteLine("ERROR", message);

    private static void WriteLine(string level, string message)
    {
        try
        {
            string? path;
            lock (Gate)
            {
                if (s_logPath is null)
                {
                    Initialize();
                }

                path = s_logPath;
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
                if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                {
                    return;
                }
            }

            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            var line = $"{timestamp} [{level}] {message}{Environment.NewLine}";
            var bytes = Encoding.UTF8.GetBytes(line);

            lock (Gate)
            {
                fixed (char* pPath = path)
                {
                    var handle = CreateFileW(
                        pPath,
                        FILE_APPEND_DATA,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        0,
                        OPEN_ALWAYS,
                        FILE_FLAG_OPEN_REPARSE_POINT,
                        0);
                    if (handle == -1 || handle == 0)
                    {
                        return;
                    }

                    try
                    {
                        BY_HANDLE_FILE_INFORMATION info;
                        if (!GetFileInformationByHandle(handle, &info) ||
                            (info.DwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                        {
                            return;
                        }

                        fixed (byte* pBytes = bytes)
                        {
                            uint written = 0;
                            _ = WriteFile(handle, pBytes, (uint)bytes.Length, &written, 0);
                        }
                    }
                    finally
                    {
                        _ = CloseHandle(handle);
                    }
                }
            }
        }
        catch
        {
            // Logging must never break install/uninstall execution.
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint DwFileAttributes;
        public ulong FtCreationTime;
        public ulong FtLastAccessTime;
        public ulong FtLastWriteTime;
        public uint DwVolumeSerialNumber;
        public uint NFileSizeHigh;
        public uint NFileSizeLow;
        public uint NNumberOfLinks;
        public uint NFileIndexHigh;
        public uint NFileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint CreateFileW(
        char* lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        nint lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        nint hTemplateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(nint hFile, BY_HANDLE_FILE_INFORMATION* lpFileInformation);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WriteFile(nint hFile, byte* lpBuffer, uint nNumberOfBytesToWrite, uint* lpNumberOfBytesWritten, nint lpOverlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}
