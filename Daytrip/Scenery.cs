using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;

namespace Daytrip;

/// <summary>
/// 让场景里现成的东西换样子。每个物件自带几段动画，剧情推进和副本机关都是游戏自己在播这些动画；
/// 离线时没有服务器来通知，就由这里播。只改本机画面。
/// 一进图就要设成刚开始的样子（副本开场、剧情开始前）：没人设的话，几种样子会同时露出来，叠在一起的地板还会闪。
/// </summary>
internal sealed unsafe class Scenery
{
    private readonly Dictionary<uint, uint> _set = [];
    private readonly Dictionary<uint, uint> _rests = [];
    private readonly Dictionary<uint, uint> _pending = [];
    private SceneInfo? _scene;
    private byte _weather;

    public bool Changed => _set.Count > 0;

    public void Reset()
    {
        _set.Clear();
        _rests.Clear();
        _pending.Clear();
        _scene = null;
    }

    /// <summary>这件东西现在是哪种样子；空 = 没动过，也没有默认的。</summary>
    public uint? LookOf(Piece piece) => _set.TryGetValue(piece.Id, out var look) || _rests.TryGetValue(piece.Id, out look) ? look : null;

    /// <summary>按钮在绘制时点下，动作留到主循环再做。</summary>
    public void Set(Piece piece, uint look) => _set[piece.Id] = _pending[piece.Id] = look;

    /// <summary>在离线世界里每帧叫一次。scene 为空表示还没读好。</summary>
    public void Tick(SceneInfo? scene, byte weather)
    {
        if (scene is not null && (scene != _scene || weather != _weather)) Settle(scene, weather);
        foreach (var (id, look) in _pending) Play(id, look);
        _pending.Clear();
    }

    // 默认的样子跟着天气走：换了天气，原来的场地整个被换掉时，旧场地的地板也要收起来，不然会从新场地里露出来。用户自己选过的不动
    private void Settle(SceneInfo scene, byte weather)
    {
        (_scene, _weather) = (scene, weather);
        foreach (var rest in scene.Rests)
        {
            var look = rest.Hidden is { } gone && scene.Weather.Replaced(rest.Position, weather, scene.Normal) ? gone : rest.Look;
            if (_rests.TryGetValue(rest.Id, out var now) && now == look) continue;
            _rests[rest.Id] = look;
            if (!_set.ContainsKey(rest.Id)) _pending[rest.Id] = look;
        }
    }

    private static void Play(uint id, uint look)
    {
        var world = LayoutWorld.Instance();
        if (world == null || world->ActiveLayout == null) return;
        var group = (SharedGroupLayoutInstance*)world->GetLayoutInstance(InstanceType.SharedGroup, id);
        if (group == null) return;
        for (var i = 0u; i < PieceNames.Slots; i++)
            if (i != look && group->IsTimelineIndexValid(i) && group->IsTimelinePlaying(i)) group->StopTimeline(i);
        group->PlayTimeline(look, 0);      // 还没读进来的，游戏会记下，走近时再播
    }
}
