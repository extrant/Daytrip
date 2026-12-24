using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using Microsoft.Win32;

namespace Daytrip;

/// <summary>
/// 离线期间的断网闸门：拦住整个游戏进程（游戏本体和所有插件）发往本机以外的数据。
/// 拦在系统网络库的出口，不依赖游戏的包格式。只放行本机回环，本机代理端口按外网处理。
/// </summary>
internal sealed unsafe class NetworkGuard : IDisposable
{
    private const int NetworkDown = 10050;     // WSAENETDOWN
    private const int HostNotFound = 11001;    // WSAHOST_NOT_FOUND
    private const int SocketError = -1;
    private const int MaxAddress = 128;

    private delegate int ConnectFn(nint s, byte* name, int len);
    private delegate int WsaConnectFn(nint s, byte* name, int len, nint caller, nint callee, nint sqos, nint gqos);
    private delegate int ConnectExFn(nint s, byte* name, int len, nint data, uint dataLen, nint sent, nint overlapped);
    private delegate int SendFn(nint s, nint data, int len, int flags);
    private delegate int SendToFn(nint s, nint data, int len, int flags, byte* to, int toLen);
    private delegate int WsaSendFn(nint s, nint buffers, uint count, nint sent, uint flags, nint overlapped, nint completion);
    private delegate int WsaSendToFn(nint s, nint buffers, uint count, nint sent, uint flags, byte* to, int toLen, nint overlapped, nint completion);
    private delegate int WsaSendMsgFn(nint s, WsaMsg* message, uint flags, nint sent, nint overlapped, nint completion);
    private delegate int ResolveFn(byte* node, nint service, nint hints, nint result);
    private delegate int ResolveWideFn(char* node, nint service, nint hints, nint result);
    private delegate int ResolveExFn(char* name, nint service, uint space, nint provider, nint hints, nint result, nint timeout, nint overlapped, nint completion, nint handle);
    private delegate uint PingFn(nint icmp, uint address, nint data, ushort len, nint options, nint reply, uint replyLen, uint timeout);
    private delegate uint Ping2Fn(nint icmp, nint ev, nint apc, nint context, uint address, nint data, ushort len, nint options, nint reply, uint replyLen, uint timeout);
    private delegate uint Ping2ExFn(nint icmp, nint ev, nint apc, nint context, uint source, uint address, nint data, ushort len, nint options, nint reply, uint replyLen, uint timeout);
    private delegate uint Ping6Fn(nint icmp, nint ev, nint apc, nint context, nint source, nint address, nint data, ushort len, nint options, nint reply, uint replyLen, uint timeout);

    [StructLayout(LayoutKind.Sequential)]
    private struct WsaMsg { public byte* Name; public int NameLength; }

    [DllImport("ws2_32.dll")] private static extern int getpeername(nint s, byte* name, int* len);
    [DllImport("ws2_32.dll")] private static extern int getsockname(nint s, byte* name, int* len);
    [DllImport("ws2_32.dll")] private static extern void WSASetLastError(int error);
    [DllImport("ws2_32.dll")] private static extern int WSAIoctl(nint s, uint code, void* input, int inputLen, void* output, int outputLen, uint* returned, nint overlapped, nint completion);

    private readonly List<IDisposable> _hooks = [];
    private readonly List<Action> _enable = [];
    private readonly ConcurrentDictionary<string, int> _blocked = new();
    private HashSet<int> _proxyPorts = [];
    private volatile bool _active;
    private int _total;

    public bool Active => _active;
    public int BlockedCount => _total;

    public NetworkGuard(IGameInteropProvider interop)
    {
        try
        {
            const string ws = "ws2_32.dll", ip = "iphlpapi.dll";
            Hook<ConnectFn>? connect = null;
            connect = Add(interop.HookFromSymbol<ConnectFn>(ws, "connect", (s, n, l) => Stop("connect", n, l) ? Fail() : connect!.Original(s, n, l)));
            Hook<WsaConnectFn>? wsaConnect = null;
            wsaConnect = Add(interop.HookFromSymbol<WsaConnectFn>(ws, "WSAConnect", (s, n, l, a, b, c, d) => Stop("WSAConnect", n, l) ? Fail() : wsaConnect!.Original(s, n, l, a, b, c, d)));
            Hook<ConnectExFn>? connectEx = null;
            connectEx = Add(interop.HookFromAddress<ConnectExFn>(FindConnectEx(), (s, n, l, a, b, c, d) => Stop("ConnectEx", n, l) ? Fail(0) : connectEx!.Original(s, n, l, a, b, c, d)));

            Hook<SendFn>? send = null;
            send = Add(interop.HookFromSymbol<SendFn>(ws, "send", (s, d, l, f) => Stop("send", s) ? Fail() : send!.Original(s, d, l, f)));
            Hook<SendToFn>? sendTo = null;
            sendTo = Add(interop.HookFromSymbol<SendToFn>(ws, "sendto", (s, d, l, f, t, tl) => Stop("sendto", s, t, tl) ? Fail() : sendTo!.Original(s, d, l, f, t, tl)));
            Hook<WsaSendFn>? wsaSend = null;
            wsaSend = Add(interop.HookFromSymbol<WsaSendFn>(ws, "WSASend", (s, b, c, n, f, o, r) => Stop("WSASend", s) ? Fail() : wsaSend!.Original(s, b, c, n, f, o, r)));
            Hook<WsaSendToFn>? wsaSendTo = null;
            wsaSendTo = Add(interop.HookFromSymbol<WsaSendToFn>(ws, "WSASendTo", (s, b, c, n, f, t, tl, o, r) => Stop("WSASendTo", s, t, tl) ? Fail() : wsaSendTo!.Original(s, b, c, n, f, t, tl, o, r)));
            Hook<WsaSendMsgFn>? wsaSendMsg = null;
            wsaSendMsg = Add(interop.HookFromSymbol<WsaSendMsgFn>(ws, "WSASendMsg", (s, m, f, n, o, r) =>
                Stop("WSASendMsg", s, m != null ? m->Name : null, m != null ? m->NameLength : 0) ? Fail() : wsaSendMsg!.Original(s, m, f, n, o, r)));

            // 域名查询由系统服务代发，不经过上面的出口，要单独拦
            Hook<ResolveFn>? resolve = null;
            resolve = Add(interop.HookFromSymbol<ResolveFn>(ws, "getaddrinfo", (n, s, h, r) => StopName(n != null ? Marshal.PtrToStringAnsi((nint)n) : null) ? HostNotFound : resolve!.Original(n, s, h, r)));
            Hook<ResolveWideFn>? resolveWide = null;
            resolveWide = Add(interop.HookFromSymbol<ResolveWideFn>(ws, "GetAddrInfoW", (n, s, h, r) => StopName(n != null ? new string(n) : null) ? HostNotFound : resolveWide!.Original(n, s, h, r)));
            Hook<ResolveExFn>? resolveEx = null;
            resolveEx = Add(interop.HookFromSymbol<ResolveExFn>(ws, "GetAddrInfoExW", (n, s, sp, p, h, r, t, o, c, hd) =>
                StopName(n != null ? new string(n) : null) ? HostNotFound : resolveEx!.Original(n, s, sp, p, h, r, t, o, c, hd)));

            Hook<PingFn>? ping = null;
            ping = Add(interop.HookFromSymbol<PingFn>(ip, "IcmpSendEcho", (a, b, c, d, e, f, g, h) => StopPing() ? 0 : ping!.Original(a, b, c, d, e, f, g, h)));
            Hook<Ping2Fn>? ping2 = null;
            ping2 = Add(interop.HookFromSymbol<Ping2Fn>(ip, "IcmpSendEcho2", (a, b, c, d, e, f, g, h, i, j, k) => StopPing() ? 0 : ping2!.Original(a, b, c, d, e, f, g, h, i, j, k)));
            Hook<Ping2ExFn>? ping2Ex = null;
            ping2Ex = Add(interop.HookFromSymbol<Ping2ExFn>(ip, "IcmpSendEcho2Ex", (a, b, c, d, e, f, g, h, i, j, k, l) => StopPing() ? 0 : ping2Ex!.Original(a, b, c, d, e, f, g, h, i, j, k, l)));
            Hook<Ping6Fn>? ping6 = null;
            ping6 = Add(interop.HookFromSymbol<Ping6Fn>(ip, "Icmp6SendEcho2", (a, b, c, d, e, f, g, h, i, j, k, l) => StopPing() ? 0 : ping6!.Original(a, b, c, d, e, f, g, h, i, j, k, l)));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private Hook<T> Add<T>(Hook<T> hook) where T : Delegate
    {
        _hooks.Add(hook);
        _enable.Add(hook.Enable);
        return hook;
    }

    /// <summary>打开闸门并当场自检。返回 null 表示通过，否则是没通过的那一项，闸门会重新关上。</summary>
    public string? Enable()
    {
        if (_active) return null;
        _proxyPorts = FindProxyPorts();
        foreach (var enable in _enable) enable();
        _active = true;
        // 上一版插件留下的交接锁连本机连接也断，等自己的钩子开了再解
        var handedOver = NetworkHold.Active;
        NetworkHold.Release();
        var problem = SelfTest();
        if (problem is not null)
        {
            if (handedOver) NetworkHold.Install();
            _active = false;
        }
        _blocked.Clear();
        _total = 0;
        return problem;
    }

    /// <summary>取出上次之后新拦下的记录，写日志用。只有去向，没有内容。</summary>
    public IEnumerable<string> TakeBlocked()
    {
        foreach (var key in _blocked.Keys)
            if (_blocked.TryRemove(key, out var count)) yield return $"{key} ×{count}";
    }

    private void Count(string what)
    {
        Interlocked.Increment(ref _total);
        _blocked.AddOrUpdate(what, 1, static (_, n) => n + 1);
    }

    private static int Fail(int result = SocketError)
    {
        WSASetLastError(NetworkDown);
        return result;
    }

    // 目标地址写在参数里
    private bool Stop(string api, byte* address, int length)
    {
        if (!_active || IsLocal(address, length)) return false;
        Count($"{api} → {Describe(address, length)}");
        return true;
    }

    // 目标地址可能在参数里，也可能是套接字早先连好的
    private bool Stop(string api, nint socket, byte* address, int length) =>
        address != null && length > 0 ? Stop(api, address, length) : Stop(api, socket);

    private bool Stop(string api, nint socket)
    {
        if (!_active) return false;
        var buffer = stackalloc byte[MaxAddress];
        var length = MaxAddress;
        if (getpeername(socket, buffer, &length) == 0) return Stop(api, buffer, length);
        // 有些已连接的套接字查不到对方，看自己绑在哪：绑在回环上就只能连本机
        length = MaxAddress;
        if (getsockname(socket, buffer, &length) == 0 && IsLoopback(buffer, length)) return false;
        Count($"{api} → 查不到去向");
        return true;
    }

    private bool StopName(string? name)
    {
        if (!_active || string.IsNullOrEmpty(name) || name.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(name, out _)) return false;
        Count($"查域名 {name}");
        return true;
    }

    private bool StopPing()
    {
        if (!_active) return false;
        Count("ping");
        Marshal.SetLastSystemError(NetworkDown);
        return true;
    }

    private bool IsLocal(byte* address, int length)
    {
        if (address == null || length < 2) return true;   // 参数无效，交给系统报错
        var family = *(ushort*)address;
        if (family is 0 or 1) return true;                // 断开关联 / 本机套接字文件
        return IsLoopback(address, length) && !_proxyPorts.Contains(Port(address, length));
    }

    private static bool IsLoopback(byte* address, int length)
    {
        switch (*(ushort*)address)
        {
            case 1: return true;
            case 2: return length >= 8 && address[4] == 127;
            case 23:
                if (length < 24) return false;
                var ip = new IPAddress(new ReadOnlySpan<byte>(address + 8, 16));
                return IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
            default: return false;
        }
    }

    private static int Port(byte* address, int length) => length >= 4 ? address[2] << 8 | address[3] : 0;

    private static string Describe(byte* address, int length) => *(ushort*)address switch
    {
        2 when length >= 8 => $"{new IPAddress(new ReadOnlySpan<byte>(address + 4, 4))}:{Port(address, length)}",
        23 when length >= 24 => $"[{new IPAddress(new ReadOnlySpan<byte>(address + 8, 16))}]:{Port(address, length)}",
        var family => $"地址族 {family}",
    };

    // 走本机代理的流量表面上是回环，实际会出去
    private static HashSet<int> FindProxyPorts()
    {
        var texts = new List<string?>();
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings"))
            texts.Add(key?.GetValue("ProxyServer") as string);
        foreach (DictionaryEntry v in Environment.GetEnvironmentVariables())
            if (((string)v.Key).EndsWith("_proxy", StringComparison.OrdinalIgnoreCase)) texts.Add(v.Value as string);

        var ports = new HashSet<int>();
        foreach (var part in texts.OfType<string>().SelectMany(t => t.Split(';', ',', ' ')))
            if (int.TryParse(part.TrimEnd('/').Split(':')[^1], out var port)) ports.Add(port);
        return ports;
    }

    private static nint FindConnectEx()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var id = new Guid("25a207b9-ddf3-4660-8ee9-76e58c74063e");
        nint address = 0;
        uint returned = 0;
        const uint getExtension = 0xC8000006;
        if (WSAIoctl(socket.Handle, getExtension, &id, sizeof(Guid), &address, sizeof(nint), &returned, 0, 0) != 0 || address == 0)
            throw new InvalidOperationException("找不到 ConnectEx");
        return address;
    }

    // 测试用的目标是保留地址，就算没拦住也到不了任何真实服务器
    private static string? SelfTest()
    {
        var outside = new IPEndPoint(IPAddress.Parse("192.0.2.1"), 9);
        try
        {
            using (var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { Blocking = false })
                if (!Refused(() => tcp.Connect(outside))) return "对外连接没有拦住";
            using (var tcp = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            using (var args = new SocketAsyncEventArgs { RemoteEndPoint = outside })
                if (tcp.ConnectAsync(args) || args.SocketError != System.Net.Sockets.SocketError.NetworkDown) return "对外异步连接没有拦住";
            using (var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                if (!Refused(() => udp.SendTo([0], outside))) return "对外数据报没有拦住";
            if (!Refused(() => Dns.GetHostAddresses("offline-gpose.invalid"), System.Net.Sockets.SocketError.HostNotFound)) return "域名查询没有拦住";

            using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            using var client = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            client.Connect(listener.LocalEndPoint!);
            if (client.Send(Encoding.ASCII.GetBytes("ok")) != 2) return "本机连接被误拦";
            return null;
        }
        catch (SocketException ex) { return $"本机连接被误拦（{ex.SocketErrorCode}）"; }
    }

    private static bool Refused(Action action, SocketError expected = System.Net.Sockets.SocketError.NetworkDown)
    {
        try { action(); return false; }
        catch (SocketException ex) { return ex.SocketErrorCode == expected; }
    }

    public void Dispose()
    {
        _active = false;
        foreach (var hook in _hooks) hook.Dispose();
        _hooks.Clear();
        _enable.Clear();
    }
}
