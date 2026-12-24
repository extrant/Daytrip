using System.Numerics;
using System.Text;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>
/// 有些场地的第二阶段不是另一个地方，而是同一个地方换了天气：旧场地的东西只在原来的天气里显示，新场地的只在新天气里显示。
/// 每件东西在哪种天气里显示，写在它引用的行为文件（obsb）里。
/// </summary>
internal sealed class WeatherScenery
{
    // 图层文件里：图层列表，每个图层的物件列表，和“哪件东西用哪个行为文件”
    private const int SectionStart = 20, LayersAt = 28, ItemsAt = 8, ItemCount = 12, LayerFestival = 24, RulesAt = 36, RuleCount = 40, RuleSize = 12;
    private const int ItemId = 4, ItemPosition = 12;
    // 行为文件里：天气列表，每种天气有几条变化，每条变化有几个时间点
    private const int WeatherCount = 0x1C, WeathersAt = 0x24, WeatherSize = 16, Visibility = 0x1D, ShownAt = 10;
    private const int Model = 1, Group = 6;
    // 变的东西太少就只是换了灯光或特效，不算换场地。有的场地总共就十来件东西，按比例算
    private const int Few = 3, Many = 10;
    private const float StandReach = 45, StandHeight = 12;
    private const float ArenaReach = 80, ArenaHeight = 50, FloorHeight = 30;

    private sealed record Item(Vector3 At, IReadOnlyDictionary<byte, bool> Shown);

    private readonly List<Item> _items = [];
    private readonly List<Vector3> _always = [];      // 什么天气都在的模型

    /// <param name="version">这张地图平时用的场景版本；只算这个版本有的东西。</param>
    public static WeatherScenery Read(IDataManager data, Place place, uint? version)
    {
        var result = new WeatherScenery();
        var path = $"bg/{place.Bg[..place.Bg.LastIndexOf('/')]}/bg.lgb";
        if (!data.FileExists(path) || data.GetFile(path)?.Data is not { } file) return result;
        int Int(int at) => BitConverter.ToInt32(file, at);
        var rules = new Dictionary<string, IReadOnlyDictionary<byte, bool>?>();
        var table = SectionStart + Int(LayersAt);
        for (var i = 0; i < Int(LayersAt + 4); i++)
        {
            var layer = table + Int(table + i * 4);
            if (BitConverter.ToUInt16(file, layer + LayerFestival) != 0 || version is { } v && !Layers.Belongs(file, layer, v)) continue;
            var used = new Dictionary<uint, IReadOnlyDictionary<byte, bool>>();
            for (var k = 0; k < Int(layer + RuleCount); k++)
            {
                var entry = layer + Int(layer + RulesAt) + k * RuleSize;
                var name = Text(file, entry + Int(entry + 8));
                if (!rules.TryGetValue(name, out var shown)) rules[name] = shown = name.Length > 0 && data.FileExists(name) && data.GetFile(name)?.Data is { } rule ? Shown(rule) : null;
                if (shown is not null) used.TryAdd((uint)Int(entry + 4), shown);
            }
            var items = layer + Int(layer + ItemsAt);
            for (var k = 0; k < Int(layer + ItemCount); k++)
            {
                var item = items + Int(items + k * 4);
                if (Int(item) is not (Model or Group)) continue;
                float Float(int offset) => BitConverter.ToSingle(file, item + ItemPosition + offset);
                var at = new Vector3(Float(0), Float(4), Float(8));
                if (used.TryGetValue((uint)Int(item + ItemId), out var shown)) result._items.Add(new Item(at, shown));
                else if (Int(item) == Model) result._always.Add(at);
            }
        }
        return result;
    }

    /// <summary>这个场地换了天气会变成哪些别的样子。看到的东西一样的天气归在一起。</summary>
    public List<byte[]> Phases(Vector3 around, byte normal)
    {
        var near = Near(around, ArenaReach, ArenaHeight);
        return [.. near.SelectMany(i => i.Shown.Keys).Distinct().Where(w => w != normal).Order()
            .Select(w => (Weather: w, Look: string.Concat(near.Select(i => i.Shown.GetValueOrDefault(w) ? '1' : '0')), Change: Compare(near, w, normal)))
            .Where(w => w.Change is { In: > 0 } c && c.In + c.Out >= Math.Clamp(near.Count / 3, Few, Many))
            .GroupBy(w => w.Look).Select(g => g.Select(w => w.Weather).ToArray())];
    }

    /// <summary>
    /// 这种天气下几套场地会叠在一起。行为文件里没提到的天气，游戏什么都不藏，本来只露一套的全部露出来，叠着的地板会闪。
    /// </summary>
    public bool Overlaps(byte weather)
    {
        const float oneSet = 0.95f;
        var free = _items.Where(i => !i.Shown.ContainsKey(weather)).ToList();
        return free.Count >= Many && free.SelectMany(i => i.Shown.Keys).Distinct().All(w => free.Count(i => i.Shown.GetValueOrDefault(w)) < free.Count * oneSet);
    }

    /// <summary>这种天气下，这里所有的东西都藏起来了，连地板也没有。</summary>
    public bool Bare(Vector3 at, byte weather)
        => Near(at, StandReach, StandHeight) is { Count: >= Few } near && near.All(i => i.Shown.TryGetValue(weather, out var on) && !on) && !_always.Any(a => Close(a, at, StandReach, StandHeight));

    /// <summary>换成这种天气后，这里原来的场地是不是整个被换掉了。</summary>
    public bool Replaced(Vector3 at, byte weather, byte normal)
        => weather != normal && Compare(Near(at, ArenaReach, FloorHeight), weather, normal) is { In: >= Many, Out: >= Many };

    private List<Item> Near(Vector3 at, float reach, float height)
        => [.. _items.Where(i => Close(i.At, at, reach, height))];

    private static bool Close(Vector3 a, Vector3 b, float reach, float height) => MathF.Abs(a.Y - b.Y) < height && new Vector2(a.X - b.X, a.Z - b.Z).Length() < reach;

    private static (int In, int Out) Compare(List<Item> items, byte weather, byte normal)
    {
        var both = items.Where(i => i.Shown.ContainsKey(weather) && i.Shown.ContainsKey(normal)).ToList();
        return (both.Count(i => i.Shown[weather] && !i.Shown[normal]), both.Count(i => !i.Shown[weather] && i.Shown[normal]));
    }

    // 只管“整天都显示 / 整天都不显示”的；按钟点亮灭的灯不算换场地。所有天气都一样的也不算
    private static IReadOnlyDictionary<byte, bool>? Shown(byte[] file)
    {
        int Int(int at) => BitConverter.ToInt32(file, at);
        var shown = new Dictionary<byte, bool>();
        for (var i = 0; i < Int(WeatherCount); i++)
        {
            var entry = WeathersAt + i * WeatherSize;
            var tracks = entry + Int(entry);
            for (var k = 0; k < Int(entry + 4); k++)
            {
                var track = tracks + k * 12;
                if (Int(track + 8) != Visibility) continue;
                if (Int(track + 4) != 1) return null;
                shown[(byte)Int(entry + 8)] = file[track + Int(track) + ShownAt] != 0;
            }
        }
        return shown.Values.Distinct().Count() > 1 ? shown : null;
    }

    private static string Text(byte[] file, int at) => Encoding.UTF8.GetString(file, at, Array.IndexOf(file, (byte)0, at) - at);
}
