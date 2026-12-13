using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace TaskbarLyrics.App;

internal static class KugouPlayerMemoryInterop
{
    private const uint ProcessVmRead = 0x0010;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(
        SafeProcessHandle process, nint baseAddress, [Out] byte[] buffer, nint size, out nint bytesRead);

    internal static SafeProcessHandle OpenRead(int processId) => OpenProcess(ProcessVmRead, false, processId);

    internal static bool TryRead(SafeProcessHandle process, long address, byte[] buffer) =>
        IsPointer(address) && ReadProcessMemory(process, (nint)address, buffer, buffer.Length, out var read) &&
        read == buffer.Length;

    internal static int ReadAvailable(SafeProcessHandle process, long address, byte[] buffer)
    {
        if (!IsPointer(address)) return 0;
        _ = ReadProcessMemory(process, (nint)address, buffer, buffer.Length, out var read);
        return (int)read;
    }

    private static bool IsPointer(long address) => address is >= 0x10000 and < 0x800000000000;
}
