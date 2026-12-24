using System.Diagnostics;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace Daytrip;

/// <summary>在当前地图里挪动角色：传送、停在空中、掉出地图时拉回来。</summary>
internal sealed unsafe class Travel
{
    private const double GroundWait = 6;        // 远处的地面要等它读进来
    private const float Step = 1.5f;            // 和目标高度差在这以内，就算站得上去
    private const float FallLimit = 60;
    private const float SameLayer = 0.4f;

    private readonly Stopwatch _sinceStart = new();
    private readonly Stopwatch _sinceCheck = Stopwatch.StartNew();
    private Vector3? _landing;                  // 正在等地面的目标
    private float _tolerance;                   // 地面和目标高度最多差多少；无穷大 = 高度由地面决定
    private Vector3? _safe;                     // 最后一次踩稳的地方

    /// <summary>不为空时停在这个高度，不往下掉。</summary>
    public float? HoverHeight { get; private set; }
    public bool Landing => _landing is not null;
    public string? Message { get; private set; }

    private static FFXIVClientStructs.FFXIV.Client.Game.Character.BattleChara* Player
    {
        get { var control = Control.Instance(); return control == null ? null : control->LocalPlayer; }
    }

    public static Vector3? Position => Player == null ? null : (Vector3)Player->Position;
    public static float Rotation => Player == null ? 0 : Player->Rotation;

    public void Reset()
    {
        _landing = _safe = null;
        HoverHeight = null;
        Message = null;
    }

    /// <summary>落到这个水平位置的地面上，有好几层时选离 near 最近的一层。</summary>
    public void ToGround(float x, float near, float z) => Start(new Vector3(x, near, z), float.PositiveInfinity);

    /// <summary>到这个坐标。正好有地面就站上去，没有就停在空中。</summary>
    public void To(Vector3 position) => Start(position, Step);

    /// <summary>回到存下的取景点，连镜头一起。</summary>
    public void ToSpot(Spot spot)
    {
        if (Player == null) return;
        var p = spot.Position;
        if (spot.InAir) { Message = null; Put(p, p.Y); }
        else ToGround(p.X, p.Y, p.Z);
        Player->SetRotation(spot.Rotation);
        if (spot.Camera.Z <= 0) return;
        var camera = CameraManager.Instance()->Camera;
        (camera->DirH, camera->DirV) = (spot.Camera.X, spot.Camera.Y);
        camera->Distance = camera->InterpDistance = spot.Camera.Z;
    }

    /// <summary>到一处场地的开场位置，面朝场地。</summary>
    public void ToArena(Arrival arena)
    {
        if (Player == null) return;
        ToGround(arena.Position.X, arena.Position.Y, arena.Position.Z);
        Player->SetRotation(arena.Rotation);
    }

    public Spot? Capture(string name, uint territory)
    {
        if (Position is not { } at) return null;
        var camera = CameraManager.Instance()->Camera;
        return new Spot
        {
            Name = name, Territory = territory, Position = at, Rotation = Rotation, InAir = HoverHeight is not null,
            Camera = new Vector3(camera->DirH, camera->DirV, camera->Distance),
        };
    }

    /// <summary>按角色面向移动：前、右、上。</summary>
    public void Move(float forward, float right, float up)
    {
        if (Position is not { } from) return;
        var (sin, cos) = MathF.SinCos(Rotation);
        var to = from + new Vector3(sin * forward - cos * right, up, cos * forward + sin * right);
        // 平着走时地面可能有坡，走得越远允许差得越多；停在空中时就保持高度
        var flat = up == 0 && HoverHeight is null;
        Start(to, flat ? MathF.Max(Step, MathF.Abs(forward) + MathF.Abs(right)) : HoverHeight is null ? Step : 0);
    }

    /// <summary>换到上面或下面一层地面，比如楼上、桥下。</summary>
    public void ChangeLayer(bool up)
    {
        if (Position is not { } at) return;
        var layers = Ground.Layers(at.X, at.Z);
        var target = up ? layers.Where(y => y > at.Y + SameLayer).Cast<float?>().LastOrDefault() : layers.Cast<float?>().FirstOrDefault(y => y < at.Y - SameLayer);
        Message = target is null ? up ? "上面没有能站的地方" : "下面没有能站的地方" : null;
        if (target is { } height) Put(at with { Y = height }, null);
    }

    private void Start(Vector3 target, float tolerance)
    {
        if (Player == null) return;
        Message = null;
        _landing = target;
        _tolerance = tolerance;
        _sinceStart.Restart();
        SetPosition(target);
    }

    public void Tick()
    {
        if (Player == null) return;
        if (_landing is { } target)
        {
            SetPosition(target);                // 等地面期间不让它往下掉
            Land(target);
            return;
        }

        Vector3 at = Player->Position;
        if (HoverHeight is { } height)
        {
            if (MathF.Abs(at.Y - height) > 0.001f) SetPosition(at with { Y = height });
            return;
        }

        if (_safe is { } safe && at.Y < safe.Y - FallLimit && Ground.Layers(at.X, at.Z).All(y => y > at.Y))
        {
            Put(safe, null);
            Message = "掉出地图了，已送回刚才的位置";
        }
        else if (_sinceCheck.Elapsed.TotalSeconds > 0.5)
        {
            _sinceCheck.Restart();
            if (Ground.Nearest(at.X, at.Y, at.Z) is { } ground && MathF.Abs(ground - at.Y) < SameLayer) _safe = at;
        }
    }

    private void Land(Vector3 target)
    {
        // 至少过几帧，让碰撞开始读新位置
        var waited = _sinceStart.Elapsed.TotalSeconds;
        if (waited < 0.15) return;
        var ground = Ground.Nearest(target.X, target.Y, target.Z);
        var close = ground is { } g && MathF.Abs(g - target.Y) <= _tolerance;
        if (Ground.Loading && waited < GroundWait) return;
        var anyHeight = float.IsInfinity(_tolerance);
        if (anyHeight && ground is null && waited < GroundWait) return;
        if (close)
        {
            Ground.Layers(target.X, target.Z, out var proper);
            if (!proper) Message = "这里没有能走的地形，落在水面或地图底下";
            Put(target with { Y = ground!.Value }, null);
            return;
        }
        Put(target, target.Y);
        if (anyHeight) Message = "这里没有地面，已停在空中";
    }

    private void Put(Vector3 position, float? hover)
    {
        _landing = null;
        HoverHeight = hover;
        if (hover is null) _safe = position;
        SetPosition(position);
    }

    private static void SetPosition(Vector3 p) => Player->SetPosition(p.X, p.Y, p.Z);
}
