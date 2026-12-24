using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Data.Parsing.Layer;
using Map = Lumina.Excel.Sheets.Map;

namespace Daytrip;

/// <summary>到一张地图后站在哪。Exact 为假表示只是大概位置，要自己往下找地面。</summary>
internal readonly record struct Arrival(Vector3 Position, float Rotation, uint PopRange, bool Exact)
{
    private const float NearAetheryte = 40, NearEntrance = 15;

    public static Arrival Find(IDataManager data, Place place)
    {
        var land = Landmarks.Read(data, place);
        // 城市和野外用以太之光旁的到达点
        if (place.Outdoors && BesideAetheryte(land) is { } town) return town;

        // 副本先看官方登记的入口，再看开场的光墙，再看首领场地的开场位置
        var start = land.Entrance ?? land.Main(land.Walls) ?? land.Main(land.Rings);
        if (start is { } s)
        {
            var facing = land.Facing(s);
            return Nearest(land.Points, s) is { } near && Vector3.Distance(near.Position, s) < NearEntrance
                ? near with { Rotation = facing ?? near.Rotation }
                : new Arrival(s, facing ?? 0, 0, false);
        }
        if (BesideAetheryte(land) is { } beside) return beside;
        if (land.Points.Count > 0) return land.Points[0];

        // 什么标记都没有的，以地图正中为中心
        return new Arrival(land.Center ?? Vector3.Zero, 0, 0, false);
    }

    private static Arrival? BesideAetheryte(Landmarks land)
        => land.Aetheryte is { } a && Nearest(land.Points, a) is { } beside && Vector3.Distance(beside.Position, a) < NearAetheryte ? beside : null;

    private static Arrival? Nearest(List<Arrival> arrivals, Vector3 to)
        => arrivals.Count == 0 ? null : arrivals.MinBy(a => Vector3.DistanceSquared(a.Position, to));
}

/// <summary>地图里能看出“从哪开始、往哪走”的标记。</summary>
internal sealed class Landmarks
{
    // 副本开场时挡在入口的光墙；首领场地开场站位的光圈
    private const string Wall = "sgvf_w_lvd_b0055", Ring = "sgvf_w_lvd_b0095";
    private const float ArenaSize = 15, SameFloor = 15, Apart = 60, ApartHeight = 40, TooNear = 2, Ahead = 40, Around = 25, Far = 90;
    private const int FewMarks = 2, ManyGrounds = 4;
    private const float CatchDepth = 150, FloorNear = 50, FloorHeight = 12;

    public List<Arrival> Points { get; } = [];
    public List<Vector3> Walls { get; } = [];
    public List<Vector3> Rings { get; } = [];
    public Vector3? Entrance { get; private set; }
    public Vector3? Aetheryte { get; private set; }
    public Vector3? Center { get; private set; }

    private readonly List<(Vector3 At, float Size)> _grounds = [];
    private readonly List<Vector3> _things = [];
    private readonly List<Vector3> _models = [];

    public static Landmarks Read(IDataManager data, Place place)
    {
        var land = new Landmarks();
        foreach (var item in Layers.Of(data, place).SelectMany(l => l.InstanceObjects))
        {
            var at = item.At();
            if (item.InstanceId == place.Entrance && place.Entrance != 0) land.Entrance = at;
            switch (item.AssetType)
            {
                case LayerEntryType.Aetheryte: land.Aetheryte ??= at; break;
                case LayerEntryType.PopRange:
                    land._things.Add(at);
                    if (item.Object is LayerCommon.PopRangeInstanceObject { PopType: PopType.PC }) land.Points.Add(new Arrival(at, item.Transform.Rotation.Y, item.InstanceId, true));
                    break;
                case LayerEntryType.MapRange or LayerEntryType.EventRange:
                    land._things.Add(at);
                    var size = MathF.Max(item.Transform.Scale.X, item.Transform.Scale.Z);
                    if (size >= ArenaSize) land._grounds.Add((at, size));
                    break;
                case LayerEntryType.EventObject: land._things.Add(at); break;
                case LayerEntryType.BG: land._models.Add(at); break;
                case LayerEntryType.SharedGroup when item.Object is LayerCommon.SharedGroupInstanceObject group:
                    land._models.Add(at);
                    if (group.AssetPath.Contains(Wall)) land.Walls.Add(at);
                    else if (group.AssetPath.Contains(Ring)) land.Rings.Add(at);
                    break;
            }
        }
        if (data.GetExcelSheet<Map>().GetRowOrDefault(place.Map) is { SizeFactor: > 0 } map && place.Map > 1) land.Center = new Vector3(-map.OffsetX, 0, -map.OffsetY);
        return land;
    }

    /// <summary>有好几个标记时，用离到达点最近的那个。</summary>
    public Vector3? Main(List<Vector3> marks)
        => marks.Count == 0 ? null : Points.Count == 0 ? marks[0] : marks.MinBy(m => Points.Min(p => Vector3.DistanceSquared(p.Position, m)));

    /// <summary>站在这里该面朝哪：朝前面的场地，没有就朝地图铺开的方向。</summary>
    public float? Facing(Vector3 from)
    {
        var next = Closest(Rings, from, Ahead) ?? Closest(_grounds.Select(g => g.At), from, Apart);
        if (next is null && Center is { } c && Flat(c - from).Length() is > TooNear and < Apart) next = c;
        if (next is { } to) return Angle(to - from);
        var sum = Vector3.Zero;
        foreach (var thing in _things)
            if (MathF.Abs(thing.Y - from.Y) < SameFloor && Flat(thing - from) is var way && way.Length() is > Around and < Far) sum += Vector3.Normalize(way);
        return sum.Length() > 1 ? Angle(sum) : null;
    }

    /// <summary>这张地图里的各个场地：每个首领的开场位置，加上转场后才去的地方。</summary>
    public List<Arrival> Arenas()
    {
        var spots = new List<Vector3>();
        void Add(IEnumerable<Vector3> marks)
        {
            foreach (var mark in marks)
                if (!spots.Any(s => Flat(s - mark).Length() < Apart && MathF.Abs(s.Y - mark.Y) < ApartHeight)) spots.Add(mark);
        }
        Add(Rings);
        // 场地范围在迷宫里到处都是，只有首领场地这种简单的地图才拿来用
        var grounds = _grounds.OrderByDescending(g => g.Size).Select(g => g.At).ToList();
        if (spots.Count <= FewMarks)
        {
            var before = spots.ToList();
            Add([.. grounds.Where(g => !Catches(g, before.Concat(grounds)))]);
            if (spots.Count > ManyGrounds) spots = before;
        }
        return [.. spots.Select(s => new Arrival(s, Facing(s) ?? 0, 0, false))];
    }

    // 场地正下方有时会垫一个范围，用来判定玩家掉下去了；那里什么都没有，不是场地
    private bool Catches(Vector3 ground, IEnumerable<Vector3> others)
        => others.Any(o => o.Y - ground.Y is > ApartHeight / 2 and < CatchDepth && Flat(o - ground).Length() < Apart)
            && !_models.Any(m => MathF.Abs(m.Y - ground.Y) < FloorHeight && Flat(m - ground).Length() < FloorNear);

    private static Vector3? Closest(IEnumerable<Vector3> marks, Vector3 from, float reach)
        => marks.Where(m => MathF.Abs(m.Y - from.Y) < SameFloor && Flat(m - from).Length() is > TooNear && Flat(m - from).Length() < reach).OrderBy(m => Vector3.DistanceSquared(m, from)).Cast<Vector3?>().FirstOrDefault();

    private static Vector3 Flat(Vector3 v) => v with { Y = 0 };
    private static float Angle(Vector3 way) => MathF.Atan2(way.X, way.Z);
}
