using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace Daytrip;

/// <summary>
/// 改走路时撞什么、走多快。移动代码有好几处各自查墙，所以在共用的碰撞查询里统一过滤。
/// 只放行水平方向撞上的陡面；往下查地面的不动，所以地板照旧。
/// </summary>
internal sealed unsafe class Walking : IDisposable
{
    // 每个碰撞面都标着材质和挡什么。实物有材质或者挡视线，空气墙两样都没有
    private const ulong BlocksSight = 0x4000;
    private const ulong WaterSurface = 0x800;
    private const ulong Surface = 0xFF;
    private static readonly ulong[] RealWallBits = [BlocksSight, 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80];
    private const float Steep = 0.5f;           // 比这平的面能踩上去，算地面
    private const float Level = 0.7f;           // 方向比这更朝上下，就是在查地面或头顶

    private const float Knee = 0.5f;            // 探地面从脚上方 1 米开始，碰得比这还早就是高过膝盖的东西

    private delegate byte QueryFn(BGCollisionModule* module, RaycastHit* hit, Vector3* origin, Vector3* direction, float distance, int layers, RaycastMaterialFilter* filter);
    private delegate float SpeedFn(nint calculator);

    private readonly Hook<QueryFn> _sweep;
    private readonly Hook<QueryFn> _ray;
    private readonly Hook<SpeedFn> _speed;

    private readonly Settings _settings;

    public Walking(Settings settings, ISigScanner scanner, IGameInteropProvider interop)
    {
        _settings = settings;
        _sweep = interop.HookFromAddress<QueryFn>(BGCollisionModule.Addresses.SweepSphereMaterialFilter.Value, (module, hit, origin, direction, distance, layers, filter) =>
            Query(_sweep!, module, hit, origin, direction, distance, layers, filter));
        _ray = interop.HookFromAddress<QueryFn>(BGCollisionModule.Addresses.RaycastMaterialFilter.Value, (module, hit, origin, direction, distance, layers, filter) =>
            Query(_ray!, module, hit, origin, direction, distance, layers, filter));
        _speed = interop.HookFromAddress<SpeedFn>(scanner.ScanText("E8 ?? ?? ?? ?? 44 0F 28 D8 45 0F 57 D2"), GetSpeed);
    }

    public void Enable()
    {
        _sweep.Enable();
        _ray.Enable();
        _speed.Enable();
    }

    private byte Query(Hook<QueryFn> query, BGCollisionModule* module, RaycastHit* hit, Vector3* origin, Vector3* direction, float distance, int layers, RaycastMaterialFilter* filter)
    {
        var found = query.Original(module, hit, origin, direction, distance, layers, filter);
        if (found == 0 || !_settings.PassInvisibleWalls && !_settings.PassEverything) return found;
        if (filter == null || (filter->Value & Ground.BlocksPlayer) == 0) return found;
        if (direction->Y < -Level)
        {
            if (_settings.PassEverything && (hit->Distance < Knee || IsSteep(hit))) FloorInsideWall(module, hit, origin, direction, distance, layers, filter);
            return found;
        }
        if (MathF.Abs(direction->Y) > Level || !IsSteep(hit)) return found;
        if (_settings.PassEverything) return 0;
        if ((hit->Material & (BlocksSight | WaterSurface | Surface)) != 0) return found;

        // 撞上的是空气墙：当它不存在，找后面最近的真墙
        var real = false;
        foreach (var bit in RealWallBits)
        {
            var narrowed = new RaycastMaterialFilter { Mask = filter->Mask | bit, Value = filter->Value | bit };
            RaycastHit other = default;
            if (query.Original(module, &other, origin, direction, distance, layers, &narrowed) == 0 || real && other.Distance >= hit->Distance) continue;
            *hit = other;
            real = true;
        }
        return real ? (byte)1 : (byte)0;
    }

    // 探地面用的是一个球，人在墙里时会先碰到墙，被当成踩不上去的高台。改用细线找正下方的地板；没有地板就照旧挡住
    private void FloorInsideWall(BGCollisionModule* module, RaycastHit* hit, Vector3* origin, Vector3* direction, float distance, int layers, RaycastMaterialFilter* filter)
    {
        RaycastHit floor = default;
        if (_ray.Original(module, &floor, origin, direction, distance, layers, filter) != 0 && floor.Distance >= Knee && !IsSteep(&floor)) *hit = floor;
    }

    private static bool IsSteep(RaycastHit* hit)
    {
        var normal = Vector3.Cross(hit->V2 - hit->V1, hit->V3 - hit->V1);
        return normal.LengthSquared() > 1e-9f && MathF.Abs(Vector3.Normalize(normal).Y) < Steep;
    }

    private float GetSpeed(nint calculator)
    {
        var speed = _speed.Original(calculator);
        var control = Control.Instance();
        return control != null && control->LocalPlayer != null && *(nint*)(calculator + 8) == (nint)control->LocalPlayer ? speed * _settings.Speed : speed;
    }

    public void Dispose()
    {
        _sweep.Dispose();
        _ray.Dispose();
        _speed.Dispose();
    }
}
