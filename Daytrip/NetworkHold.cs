using System.Runtime.InteropServices;

namespace Daytrip;

/// <summary>
/// 断网交接锁。插件更新或停用时，<see cref="NetworkGuard"/> 的钩子会被拆掉；拆之前先用它把整个进程的对外发送锁死，
/// 新版接管并自检通过后再解开；没有新版接管就一直锁到游戏关闭。
/// 它是写在进程里的几条机器指令，不依赖插件代码还在不在。分不出目标地址，所以本机连接也会一起断。
/// </summary>
internal static unsafe class NetworkHold
{
    private const string Slot = "OFFLINEGPOSE_HOLD";      // 记在进程环境变量里，新版插件从这里找回。改名前就叫这个，别改
    private const uint NetworkUnreachable = 0xC000023C;   // STATUS_NETWORK_UNREACHABLE
    private const uint NameNotFound = 9003;               // DNS_ERROR_RCODE_NAME_ERROR

    // 套接字的连接和发送最后都走 NtDeviceIoControlFile，用控制码区分：
    // connect、ConnectEx、send、sendto、WSASendMsg、多播加入，以及 ping 的两种
    private static readonly uint[] SendCodes = [0x12007, 0x120C7, 0x1201F, 0x12023, 0x120D3, 0x120BB, 0x120000, 0x120004];
    // 域名查询由系统服务代发，不经过上面，要在查询函数上拦
    private static readonly string[] DnsFunctions = ["DnsQueryEx", "DnsQuery_W", "DnsQuery_A", "DnsQuery_UTF8"];

    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint address, nuint size, uint type, uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint address, nuint size, uint protect, out uint old);
    [DllImport("kernel32.dll")] private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    public static bool Active => Environment.GetEnvironmentVariable(Slot) is { Length: > 0 };

    public static void Install()
    {
        if (Active) return;
        var saved = new List<string>();
        var ntdll = NativeLibrary.GetExport(NativeLibrary.Load("ntdll.dll"), "NtDeviceIoControlFile");
        // 开头固定是 mov r10,rcx; mov eax,编号，共 8 字节；不是就说明被别人改过，不敢动
        var original = *(long*)ntdll;
        if ((original & 0xFFFFFFFF) != 0xB8D18B4C) throw new InvalidOperationException("系统调用入口不是原样");
        var dnsapi = NativeLibrary.Load("dnsapi.dll");

        saved.Add(Patch(ntdll, page =>
        {
            var code = new List<byte> { 0x8B, 0x44, 0x24, 0x30 };                 // mov eax, [rsp+30h]：控制码
            var tail = 8 + 5;                                                     // 放行部分的长度
            for (var i = 0; i < SendCodes.Length; i++)
            {
                code.Add(0x3D); code.AddRange(BitConverter.GetBytes(SendCodes[i]));   // cmp eax, 控制码
                code.Add(0x74); code.Add((byte)((SendCodes.Length - 1 - i) * 7 + tail));   // je 拒绝
            }
            code.AddRange(BitConverter.GetBytes(original));                       // 被覆盖的 8 字节
            code.Add(0xE9);
            code.AddRange(BitConverter.GetBytes((int)(ntdll + 8 - (page + code.Count + 4))));
            code.AddRange(Return(NetworkUnreachable));
            return code;
        }));
        foreach (var name in DnsFunctions)
            if (NativeLibrary.TryGetExport(dnsapi, name, out var function)) saved.Add(Patch(function, _ => [.. Return(NameNotFound)]));
        Environment.SetEnvironmentVariable(Slot, string.Join(';', saved));
    }

    public static void Release()
    {
        if (Environment.GetEnvironmentVariable(Slot) is not { Length: > 0 } saved) return;
        foreach (var item in saved.Split(';'))
        {
            var parts = item.Split(',');
            Overwrite((nint)long.Parse(parts[0]), long.Parse(parts[1]));
        }
        Environment.SetEnvironmentVariable(Slot, null);
    }

    private static byte[] Return(uint value) => [0xB8, .. BitConverter.GetBytes(value), 0xC3];

    // 把函数开头换成跳到新代码。新代码的内存不释放：可能还有线程正停在里面
    private static string Patch(nint function, Func<nint, List<byte>> build)
    {
        var page = AllocateNear(function);
        var code = build(page).ToArray();
        Marshal.Copy(code, 0, page, code.Length);
        FlushInstructionCache(-1, page, (nuint)code.Length);
        var original = *(long*)function;
        var jump = 0xE9 | (long)(uint)(int)(page - (function + 5)) << 8 | original & ~0xFFFFFFFFFF;
        Overwrite(function, jump);
        return $"{(long)function},{original}";
    }

    private static void Overwrite(nint function, long value)
    {
        const uint readWriteExecute = 0x40;
        if (!VirtualProtect(function, 8, readWriteExecute, out var old)) throw new InvalidOperationException("改不了系统函数入口");
        Interlocked.Exchange(ref *(long*)function, value);   // 一次写完，别的线程不会读到半条指令
        VirtualProtect(function, 8, old, out _);
        FlushInstructionCache(-1, function, 8);
    }

    // 短跳只能到 2GB 以内
    private static nint AllocateNear(nint target)
    {
        const long granularity = 0x10000, reach = 0x7FF00000;
        const uint commitReserve = 0x3000, readWriteExecute = 0x40;
        var start = target & ~(granularity - 1);
        for (long offset = granularity; offset < reach; offset += granularity)
        {
            var page = VirtualAlloc((nint)(start - offset), 0x1000, commitReserve, readWriteExecute);
            if (page != 0) return page;
        }
        throw new InvalidOperationException("附近没有空内存");
    }
}
