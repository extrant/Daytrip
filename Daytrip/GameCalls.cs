using System.Diagnostics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Daytrip;

/// <summary>结构定义里没有的几个游戏函数和状态。特征码在国服 2026-12-05 的客户端里都只命中一处。</summary>
internal sealed unsafe class GameCalls : IDisposable
{
    // 客户端版本核对用：GPose 事件的编号和函数表位置
    private const uint GPoseEventId = 0xB0129;
    private const nint GPoseVtableRva = 0x241DBB8;

    // 标题画面背景动画的状态块
    private const int CutsceneLoaded = 0x98;
    private const int CutscenePhase = 0xA0;   // 1 = 正在播，2 = 已结束

    // 过图管理器：状态 5 = 等过图条件；计时到 45 秒，游戏会不管条件直接收尾
    private const int TransitionWaiting = 5;
    private const float TransitionLimit = 45f;

    private const uint FadeFrames = 24;

    private const int NetworkModuleOffset = 0x8;     // 在网络代理里
    private const int LobbyClientOffset = 0xA90;     // 在网络模块里；这次启动连过一次大厅才会有

    private delegate byte DisconnectLobbyFn(nint proxy, nint client);

    // 离开大厅时游戏会断开大厅连接，但不检查连接在不在。全新启动没连过大厅，会读空指针崩溃
    private readonly Hook<DisconnectLobbyFn> _disconnectLobby;

    private delegate byte HouseReadyFn();

    // 房屋类场景载入时还要等服务器发来房屋数据，离线等不到，会一直停在载入中
    private readonly Hook<HouseReadyFn> _houseReady;

    // 关掉标题菜单
    private readonly delegate* unmanaged<AgentLobby*, void> _closeTitleMenu;
    // 登录成功时游戏用来离开大厅的函数：清掉大厅角色和界面，切到游戏内界面场景
    private readonly delegate* unmanaged<AgentLobby*, nint> _leaveLobby;
    // 登录流程最后一步：等资源读完，再把黑幕淡入
    private readonly delegate* unmanaged<byte, float, nint> _finishLoading;
    private readonly delegate* unmanaged<RaptureAtkModule*, uint, uint, uint, nint, nint, nint> _fadeIn;
    private readonly nint _titleCutscene;
    private readonly nint _transition;

    public GameCalls(ISigScanner scanner, IGameInteropProvider interop)
    {
        _closeTitleMenu = (delegate* unmanaged<AgentLobby*, void>)scanner.ScanText(
            "E8 ?? ?? ?? ?? 48 8B CF E8 ?? ?? ?? ?? 48 8B CF E8 ?? ?? ?? ?? E8");
        _leaveLobby = (delegate* unmanaged<AgentLobby*, nint>)scanner.ScanText(
            "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 48 89 7C 24 ?? 41 54 41 56 41 57 48 83 EC ?? 48 8B F9 48 8B 49 10 48 8B 01 FF 90 78 01 00 00");
        _finishLoading = (delegate* unmanaged<byte, float, nint>)scanner.ScanText(
            "40 53 48 83 EC 40 48 8B 05 ?? ?? ?? ?? 0F 29 74 24 30 0F 28 F1 48 8B 98 80 2B 00 00");
        _fadeIn = (delegate* unmanaged<RaptureAtkModule*, uint, uint, uint, nint, nint, nint>)scanner.ScanText(
            "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 40 41 8B C0 48 8B F1 48 8B 89 28 01 00 00 41 8B D9");
        _titleCutscene = scanner.GetStaticAddressFromSig(
            "48 8D 05 ?? ?? ?? ?? 48 83 C4 ?? C3 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 83 3D ?? ?? ?? ?? ?? 75 ?? 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8D 0D ?? ?? ?? ?? C7 05");
        _transition = scanner.GetStaticAddressFromSig("48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 84 C0 75 ?? 48 8B D7");
        _disconnectLobby = interop.HookFromAddress<DisconnectLobbyFn>(
            scanner.ScanText("E8 ?? ?? ?? ?? 48 8B 83 ?? ?? ?? ?? 45 0F B7 C6"),
            (proxy, client) => HasLobbyClient(proxy) ? _disconnectLobby!.Original(proxy, client) : (byte)0);
        _houseReady = interop.HookFromAddress<HouseReadyFn>(
            scanner.ScanText("48 83 EC 28 48 8B 05 ?? ?? ?? ?? 48 8B 48 20 48 85 C9 74 23 83 B9 90 01 00 00 00 74 1A"), () => 1);
    }

    /// <summary>要开始离线了。在这之前不挂任何钩子，正常登录完全不经过这里。</summary>
    public void Arm() => _disconnectLobby.Enable();

    /// <summary>已经在离线世界里了，不再等房屋数据。</summary>
    public void StopWaitingForHouses() => _houseReady.Enable();

    /// <summary>运行中的客户端是不是分析过的那一版。</summary>
    public static bool IsKnownClient()
    {
        var ef = EventFramework.Instance();
        if (ef == null) return false;
        var handler = (nint)ef->EventHandlerModule.GroupPoseEventHandler;
        var moduleBase = Process.GetCurrentProcess().MainModule?.BaseAddress ?? 0;
        return SafeMemory.Read<uint>(handler + 0x20) == GPoseEventId && SafeMemory.Read<nint>(handler) == moduleBase + GPoseVtableRva;
    }

    public bool TitleCutsceneRunning =>
        SafeMemory.Read<byte>(_titleCutscene + CutsceneLoaded) is not 0 && SafeMemory.Read<int>(_titleCutscene + CutscenePhase) == 1;

    public string TitleCutsceneText =>
        $"{SafeMemory.Read<byte>(_titleCutscene + CutsceneLoaded)}/{SafeMemory.Read<int>(_titleCutscene + CutscenePhase)}";

    /// <summary>过图条件里有些靠服务器数据，离线等不到。把计时拨到上限，让游戏走自己的超时收尾。</summary>
    public bool SkipServerWait()
    {
        if (SafeMemory.Read<int>(_transition) != TransitionWaiting) return false;
        var elapsed = (float*)(_transition + 4);
        if (*elapsed >= TransitionLimit) return false;
        *elapsed = TransitionLimit;
        return true;
    }

    public void CloseTitleMenu(AgentLobby* lobby) => _closeTitleMenu(lobby);

    public static bool HasLobbyClient(nint proxy)
    {
        var module = proxy == 0 ? 0 : SafeMemory.Read<nint>(proxy + NetworkModuleOffset) ?? 0;
        return module != 0 && SafeMemory.Read<nint>(module + LobbyClientOffset) is not (null or 0);
    }

    public void LeaveLobby(AgentLobby* lobby) => _leaveLobby(lobby);

    public void FinishLoading() => _finishLoading(0, 0);

    /// <summary>过图时盖了前后两层遮罩，都要淡入；漏掉的话游戏会一直当作还在载入：转圈不停，也转不了镜头。</summary>
    public void FadeIn(RaptureAtkModule* atk)
    {
        _fadeIn(atk, 0, FadeFrames, 1, 0, 0);
        _fadeIn(atk, 1, FadeFrames, 1, 0, 0);
    }

    public void Dispose()
    {
        _disconnectLobby.Dispose();
        _houseReady.Dispose();
    }
}
