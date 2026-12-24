using System.Diagnostics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Task = System.Threading.Tasks.Task;

namespace Daytrip;

internal enum Phase
{
    Title,          // 停在标题界面，什么都没动
    FadingOut,      // 关菜单，等游戏自己淡出并停掉背景动画
    WaitingCutscene,
    LeavingLobby,   // 等界面场景切到游戏内
    LoadingZone,
    SpawningPlayer,
    WaitingWorld,
    EnteringGPose,
    InGPose,
    InWorld,        // 离线世界里，可以走动、换地图
    Failed,
}

/// <summary>
/// 从标题界面进到离线世界，之后换地图、进出 GPose。用的都是客户端自己处理登录和进区的函数，喂给它本机拼的数据；
/// 每帧最多走一步，每步执行前先写日志。动手前先断网，自检不过就不开始。
/// </summary>
internal sealed unsafe class OfflineSession(GameCalls game, NetworkGuard guard, Places places, Travel travel, Walking walking, Hazards hazards, Sky sky, Seasons seasons, SceneFiles scenes, Scenery scenery, Pets pets, Settings settings, IDataManager data, IClientState clientState, ICondition condition, StepLog log)
{
    private const byte TitleStage = 9;       // 标题菜单
    private const byte FadeStage = 26;       // 点「开始游戏」连上后，游戏走的淡出
    private const byte FadeDoneStage = 28;   // 淡出完；再往下就会去连大厅
    private const byte ParkedStage = 1;      // 大厅界面不做任何事
    private const uint TerritoryUnloading = 3;
    private const uint TerritoryLoaded = 2;
    private const byte TransitionDone = 2;
    private const int LayoutReady = 7;
    private const int NetworkZoneClient = 0xA70;

    // 地图就绪后再留一点时间读贴图；游戏自己过图也至少等 3 秒
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(3);

    private readonly Stopwatch _inPhase = Stopwatch.StartNew();
    private readonly Stopwatch _sinceBlockedLog = Stopwatch.StartNew();
    private string _lastState = "";
    private Action? _request;
    private DateTime? _mapReadyAt;
    private Task<Destination>? _finding;
    private Destination? _to;

    public Phase Phase { get; private set; } = Phase.Title;
    public string? Problem { get; private set; }

    /// <summary>能不能换地图。GPose 里要先退出，否则摆好的角色会丢。</summary>
    public bool CanTravel => _finding is null && (Phase == Phase.InWorld && _request is null || Phase == Phase.Failed && CanRetry || Phase == Phase.Title && WhyNotReady() is null);

    /// <summary>停在标题界面、菜单已经出来。正常登录、选角色、在游戏里时都是假。</summary>
    public bool AtTitle
    {
        get
        {
            var lobby = AgentLobby.Instance();
            return lobby != null && lobby->LobbyUIStage == TitleStage && !clientState.IsLoggedIn && !ZoneConnected();
        }
    }

    /// <summary>正要去或者刚到的地图。</summary>
    public Place? Heading { get; private set; }

    /// <summary>现在用的是场景的哪个版本；0 = 平时的。</summary>
    public uint Version { get; private set; }

    /// <summary>已经进了离线世界，只是某张地图没载入成功，可以换一张。</summary>
    public bool CanRetry { get; private set; }
    public bool Busy => _finding is not null || Phase is not (Phase.Title or Phase.InGPose or Phase.InWorld or Phase.Failed);

    /// <summary>动过游戏状态之后，这次启动就不能再正常登录了。</summary>
    public bool Touched { get; private set; }

    /// <summary>插件在离线世界里被重新载入时，接着管，而不是当成还在标题界面。</summary>
    public void Resume()
    {
        var control = Control.Instance();
        var present = !ZoneConnected() && control != null && control->LocalPlayer != null && control->LocalPlayer->EntityId == Stage.EntityId;
        if (!present && !NetworkHold.Active) return;
        Touched = true;
        var cut = CutNetwork();
        if (!present) Fail("插件在载入途中被更新了。");
        else if (cut)
        {
            EnterOffline();
            var main = GameMain.Instance();
            var midway = main->TerritoryLoadState != TerritoryLoaded || condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51];
            if (midway && places.Find(main->NextTerritoryTypeId) is { } place)
            {
                _to = new Destination(place, Arrival.Find(data, place), null, scenes.Of(place).Version);
                Go(Phase.WaitingWorld);
            }
            else
            {
                if (Here is { } here)
                {
                    seasons.Adopt(here);
                    Version = LayoutWorld.Instance()->ActiveLayout->LayerFilterKey;
                    Task.Run(() => scenes.Of(here));
                }
                Go(clientState.IsGPosing ? Phase.InGPose : Phase.InWorld);
            }
        }
    }

    public string? WhyNotReady()
    {
        if (clientState.IsLoggedIn) return "已经登录了。这个插件只在标题界面用。";
        var lobby = AgentLobby.Instance();
        if (lobby == null || lobby->LobbyUIStage != TitleStage || lobby->LobbyUpdateStage != 1) return "请停在标题界面，等菜单出来。";
        if (ZoneConnected()) return "已经连上服务器了，请回到标题界面。";
        if (!GameCalls.IsKnownClient()) return "客户端版本和分析过的不一样，先不要用。";
        return null;
    }

    // 按钮在绘制时点下，动作留到下一次主循环再做
    public void EnterGPose() => _request = DoEnterGPose;
    public void ExitGPose() => _request = DoExitGPose;

    /// <summary>去一张地图。在标题界面点就是开始离线，已经在离线世界里就是换地图。</summary>
    public void GoTo(Place place)
    {
        if (!CanTravel) return;
        Problem = null;
        Heading = place;
        _finding = Find(place, () => new Destination(place, Arrival.Find(data, place), null, scenes.Of(place).Version));
    }

    /// <summary>回到存下的取景点。就在这张地图里时不用重新载入。</summary>
    public void GoTo(Spot spot)
    {
        if (!CanTravel || places.Find(spot.Territory) is not { } place) return;
        Problem = null;
        if (Phase == Phase.InWorld && clientState.TerritoryType == spot.Territory) { travel.ToSpot(spot); return; }
        Heading = place;
        _finding = Find(place, () => new Destination(place, new Arrival(spot.Position, spot.Rotation, 0, true), spot, scenes.Of(place).Version));
    }

    /// <summary>把这张地图重新载入成另一个版本，人留在原地。</summary>
    public void SetVersion(uint version)
    {
        if (!CanTravel || Phase != Phase.InWorld || Here is not { } place || travel.Capture("", place.Territory) is not { } spot) return;
        Problem = null;
        Heading = place;
        _finding = Find(place, () => new Destination(place, new Arrival(spot.Position, spot.Rotation, 0, true), spot, version));
    }

    // 读地图文件要花点时间，放到后台；季节布置也在这时先读好
    private Task<Destination> Find(Place place, Func<Destination> find) => Task.Run(() =>
    {
        seasons.In(place);
        scenes.Of(place);
        return find();
    });

    private Place? Here => places.Find(clientState.TerritoryType);

    public void Begin()
    {
        if (!CanTravel || places.Find(Stage.StartTerritory) is not { } start) return;
        Opening.Set(sky, seasons);
        GoTo(start);
    }

    private void DoTravel()
    {
        if (Phase == Phase.Title) DoBegin();
        else if ((Phase == Phase.InWorld || Phase == Phase.Failed && CanRetry) && !clientState.IsGPosing) ChangeZone();
    }

    private void DoBegin()
    {
        if (Phase != Phase.Title || WhyNotReady() is not null) return;
        if (!CutNetwork()) return;
        Touched = true;
        game.Arm();
        var lobby = AgentLobby.Instance();
        log.Write("1 关掉标题菜单");
        game.CloseTitleMenu(lobby);
        log.Write("2 让游戏淡出并停掉背景动画");
        lobby->LobbyUIStage = FadeStage;
        Go(Phase.FadingOut);
    }

    private bool CutNetwork()
    {
        log.Write("0 断网并自检");
        if (log.Error is { } broken) { Problem = $"日志写不进去（{broken}），没有进入。"; return false; }
        var problem = guard.Enable();
        log.Write(problem is null ? "0 自检通过" : $"0 自检没通过：{problem}");
        if (problem is not null) Problem = $"断网没有生效（{problem}），没有进入。";
        return problem is null;
    }

    private void EnterOffline()
    {
        FillLogin();
        walking.Enable();
        hazards.Enable();
        game.StopWaitingForHouses();
        CanRetry = true;
    }

    private void FillLogin()
    {
        if (LocalLogin.Done) return;
        log.Write("    补齐本机的登录数据");
        LocalLogin.Fill();
        log.Write($"    角色名{(LocalLogin.NameAccepted ? "符合" : "不符合")}取名规则，登录 {clientState.IsLoggedIn}");
    }

    private void DoEnterGPose()
    {
        if (Phase != Phase.InWorld) return;
        Problem = null;
        log.Write("8 进入 GPose");
        var ok = UIModule.Instance()->EnterGPose();
        log.Write($"8 返回 {ok}");
        Go(Phase.EnteringGPose);
    }

    private void DoExitGPose()
    {
        if (Phase != Phase.InGPose) return;
        log.Write("9 退出 GPose");
        UIModule.Instance()->ExitGPose();
    }

    public void Tick()
    {
        var request = _request;
        _request = null;
        if (!Touched)
        {
            // 游戏在标题界面累计 60 秒就播片头；清零就不会播
            var lobby = AgentLobby.Instance();
            if (lobby != null && lobby->LobbyUIStage == TitleStage) lobby->IdleTime = 0;
            if (request is null && _finding is null) return;
        }

        LogState();
        LogBlocked();
        // 服务器不会回应，正常的登出和退出会一直等下去
        if (condition[ConditionFlag.LoggingOut]) CloseGame("游戏在登出");
        if (Phase == Phase.Failed && !CanRetry) return;
        try
        {
            if (Phase is Phase.InWorld or Phase.EnteringGPose or Phase.InGPose)
            {
                sky.Tick(Here);
                if (Here is { } at) scenery.Tick(scenes.Ready(at), Sky.WeatherNow);
                pets.Tick();
            }
            if (clientState.IsGPosing) GameUi.Keep(true);
            else if (Phase == Phase.InWorld) GameUi.Keep(false);
            if (_finding is { IsCompleted: true } found)
            {
                _finding = null;
                _to = found.GetAwaiter().GetResult();
                request = DoTravel;
            }
            if (request is not null) request();
            else Advance();
        }
        catch (Exception ex)
        {
            log.Write($"异常：{ex}");
            Fail("插件出错了，详情在日志里。");
        }
    }

    private void Advance()
    {
        var lobby = AgentLobby.Instance();
        var main = GameMain.Instance();
        var control = Control.Instance();
        var atk = UIModule.Instance()->GetRaptureAtkModule();

        switch (Phase)
        {
            case Phase.FadingOut:
                if (lobby->LobbyUIStage == FadeDoneStage)
                {
                    lobby->LobbyUIStage = ParkedStage;
                    Go(Phase.WaitingCutscene);
                }
                else if (lobby->LobbyUIStage is not (FadeStage or FadeStage + 1))
                {
                    var stage = lobby->LobbyUIStage;
                    lobby->LobbyUIStage = ParkedStage;
                    Fail($"标题界面走到了意外的阶段（{stage}）。");
                }
                else TimeOut(10, "标题界面一直没有淡出。");
                break;

            case Phase.WaitingCutscene:
                if (game.TitleCutsceneRunning) { TimeOut(10, "标题背景动画停不下来。"); break; }
                var connected = GameCalls.HasLobbyClient((nint)Framework.Instance()->NetworkModuleProxy);
                log.Write($"3 离开大厅（这次启动{(connected ? "连过" : "没连过")}大厅）");
                game.LeaveLobby(lobby);
                Go(Phase.LeavingLobby);
                break;

            case Phase.LeavingLobby:
                if (atk->UIScene != GameUIScene.GameMain || _inPhase.Elapsed.TotalSeconds < 1) { TimeOut(15, "界面没有切到游戏内。"); break; }
                if (ZoneConnected()) { Fail("出现了服务器连接，已停止。"); break; }
                EnterOffline();
                ChangeZone();
                break;

            case Phase.LoadingZone:
                // 旧场景还在卸载时出生会被排队
                if (main->TerritoryLoadState >= TerritoryUnloading) { TimeOut(20, "地图没有开始载入。"); break; }
                log.Write("5 生成占位角色");
                control->LocalPlayerEntityId = Stage.EntityId;
                var player = Stage.Player(_to!);
                PacketDispatcher.HandleSpawnPlayerPacket(Stage.EntityId, &player);
                Go(Phase.SpawningPlayer);
                break;

            case Phase.SpawningPlayer:
                if (control->LocalPlayer != null) Go(Phase.WaitingWorld);
                else TimeOut(15, "占位角色没有生成。");
                break;

            case Phase.WaitingWorld:
                House.Fill(_to!.Place);
                if (!MapReady(main, control)) { _mapReadyAt = null; TimeOut(90, "地图或角色一直没有载入完。"); break; }
                _mapReadyAt ??= DateTime.UtcNow;
                if (condition[ConditionFlag.BetweenAreas] || condition[ConditionFlag.BetweenAreas51])
                {
                    if (DateTime.UtcNow - _mapReadyAt >= SettleTime && game.SkipServerWait()) log.Write("    本机已就绪，不再等服务器数据");
                    TimeOut(90, "过图状态一直没有结束。");
                    break;
                }
                log.Write("6 等资源读完");
                game.FinishLoading();
                log.Write("7 画面淡入");
                game.FadeIn(atk);
                // 大概位置要自己找地面；准确的到达点原地就能站
                var arrival = _to!.Arrival;
                var scene = scenes.Ready(_to!.Place);
                sky.OnNewMap(Opening.WeatherIn(_to.Place.Territory) ?? Sky.DefaultIn(_to.Place, scene));
                scenery.Tick(scene, Sky.WeatherNow);
                Version = _to.Version;
                seasons.Arrived(_to.Place);
                settings.Visit(_to.Place.Territory);
                if (_to.Spot is { } spot) travel.ToSpot(spot);
                else if (!arrival.Exact) travel.ToGround(arrival.Position.X, arrival.Position.Y, arrival.Position.Z);
                Go(Phase.InWorld);
                break;

            case Phase.InWorld:
                // 也可能是用 /gpose 或别的插件进的
                if (clientState.IsGPosing) Go(Phase.InGPose);
                else
                {
                    travel.Tick();
                    if (Here is { } here) seasons.Tick(here);
                }
                break;

            case Phase.EnteringGPose:
                if (clientState.IsGPosing) Go(Phase.InGPose);
                else if (_inPhase.Elapsed.TotalSeconds > 10)
                {
                    Problem = "GPose 没有打开，可以再点一次。";
                    Go(Phase.InWorld);
                }
                break;

            case Phase.InGPose:
                if (!clientState.IsGPosing) Go(Phase.InWorld);
                break;
        }
    }

    private void ChangeZone()
    {
        var to = _to!;
        log.Write($"4 载入地图 {to.Place.Territory}，{(to.Arrival.Exact ? "有" : "没有")}现成的到达点，场景版本 {to.Version}");
        travel.Reset();
        scenery.Reset();
        _mapReadyAt = null;
        var zone = Stage.Zone(to, seasons.For(to.Place));
        PacketDispatcher.HandleZoneInitPacket(Stage.EntityId, &zone, 0);
        Control.Instance()->LocalPlayerEntityId = Stage.EntityId;
        Go(Phase.LoadingZone);
    }

    /// <summary>离线时正常退出要等服务器回应，所以直接结束进程。</summary>
    public void CloseGame(string why)
    {
        log.Write($"关闭游戏：{why}");
        Process.GetCurrentProcess().Kill();
    }

    private bool MapReady(GameMain* main, Control* control)
    {
        var world = LayoutWorld.Instance();
        var layout = world != null ? world->ActiveLayout : null;
        var player = control->LocalPlayer;
        return main->CurrentTerritoryTypeId == _to!.Place.Territory
            && main->TerritoryLoadState == TerritoryLoaded
            && main->TerritoryTransitionState == TransitionDone
            && layout != null && layout->InitState == LayoutReady
            && player != null && player->DrawObject != null && player->IsReadyToDraw();
    }

    private static bool ZoneConnected()
    {
        var fw = Framework.Instance();
        var proxy = fw != null ? fw->NetworkModuleProxy : null;
        if (proxy == null || proxy->NetworkModule == null) return false;
        return SafeMemory.Read<nint>((nint)proxy->NetworkModule + NetworkZoneClient) is not 0;
    }

    private void Go(Phase next)
    {
        log.Write($"阶段 {Phase} → {next}");
        if (next is Phase.InGPose or Phase.LoadingZone) Problem = null;
        Phase = next;
        _inPhase.Restart();
    }

    private void TimeOut(int seconds, string problem)
    {
        if (_inPhase.Elapsed.TotalSeconds > seconds) Fail(problem);
    }

    private void Fail(string problem)
    {
        log.Write($"失败：{problem}");
        Problem = problem;
        Go(Phase.Failed);
    }

    private void LogBlocked()
    {
        if (_sinceBlockedLog.Elapsed.TotalSeconds < 5) return;
        _sinceBlockedLog.Restart();
        foreach (var line in guard.TakeBlocked()) log.Write($"    拦下 {line}");
    }

    // 进去以后每换一次外观模型都会重画，不是流程变化，不记
    private string PlayerText(FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara* player)
        => player == null ? "空"
            : Phase is Phase.InGPose or Phase.InWorld ? "有"
            : $"模型{(player->DrawObject != null ? "有" : "空")} 就绪{player->IsReadyToDraw()}";

    /// <summary>状态有变化才记一行，用来和真实登录的顺序对照。</summary>
    private void LogState()
    {
        var lobby = AgentLobby.Instance();
        var main = GameMain.Instance();
        var control = Control.Instance();
        var ui = UIModule.Instance();
        var atk = ui != null ? ui->GetRaptureAtkModule() : null;
        var ef = EventFramework.Instance();
        var world = LayoutWorld.Instance();
        var layout = world != null ? world->ActiveLayout : null;
        var player = control != null ? control->LocalPlayer : null;

        var state = $"大厅 {(lobby != null ? $"{lobby->LobbyUpdateStage}/{lobby->LobbyUIStage}" : "空")}"
            + $" 动画 {game.TitleCutsceneText}"
            + $" 界面 {(atk != null ? $"{atk->UIScene}/{atk->CurrentUISceneString}" : "空")}"
            + $" 地图 {main->CurrentTerritoryTypeId}/{main->NextTerritoryTypeId} 载入 {main->TerritoryLoadState}/{main->TerritoryTransitionState}"
            + $" 布局 {(layout != null ? $"{layout->TerritoryTypeId}:{layout->InitState}" : "空")}"
            + $" 事件框架 {(ef != null ? ef->LoadState : -1)}"
            + $" 镜头 {(control != null ? control->CameraManager.ActiveCameraIndex : -1)}"
            + $" 玩家 {PlayerText(player)}"
            + $" 过图 {condition[ConditionFlag.BetweenAreas]}/{condition[ConditionFlag.BetweenAreas51]}"
            + $" 登录 {clientState.IsLoggedIn} GPose {clientState.IsGPosing} 区服连接 {ZoneConnected()}";
        if (state == _lastState) return;
        _lastState = state;
        log.Write($"    {state}");
    }
}
