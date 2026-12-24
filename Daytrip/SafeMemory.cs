using System.Runtime.InteropServices;

namespace Daytrip;

/// <summary>读本进程内存；地址无效时返回 null，不会让游戏崩。只有读，没有写。</summary>
internal static unsafe partial class SafeMemory
{
    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ReadProcessMemory(nint process, nint address, void* buffer, nuint size, out nuint read);

    public static T? Read<T>(nint address) where T : unmanaged
    {
        if (address == 0) return null;
        T value;
        return ReadProcessMemory(GetCurrentProcess(), address, &value, (nuint)sizeof(T), out var read) && read == (nuint)sizeof(T) ? value : null;
    }
}
