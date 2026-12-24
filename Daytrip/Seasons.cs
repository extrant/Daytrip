using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using Lumina.Data.Files;

namespace Daytrip;

/// <summary>一种季节活动。Key 是它在地图图层名里的写法。</summary>
internal sealed record Season(string Key, string Name);

/// <summary>
/// 季节活动的街道布置。布置本来就在每张地图的文件里，按编号显示或隐藏；哪张地图有哪些，直接从图层名读，
/// 比如 bg_christmas2025，所以以后更新出了新的也能认出来。同一种活动每年一份，用最新的。
/// </summary>
internal sealed unsafe partial class Seasons(IDataManager data)
{
    public static readonly Season Starlight = new("christmas", "星芒节");

    private static readonly Season[] All =
    [
        Starlight, new("newyear", "降神节"), new("china", "春节"), new("korea", "韩国新年"), new("valentine", "恋人节"), new("princess", "女儿节"),
        new("easter", "彩蛋狩猎"), new("summer", "红莲节"), new("anniversary", "周年庆"), new("halloween", "守护天节"), new("goldsaucer", "金碟嘉年华"),
    ];

    private const int EnoughObjects = 10;      // 有的地图只挂了一两样东西，看不出是过节
    private const uint Idle = 0, Settled = 5;  // 布置正在换的时候，游戏不接受再换

    private readonly ConcurrentDictionary<string, Dictionary<Season, GameMain.Festival>> _found = new();
    private (uint Territory, Season? Season)? _applied;

    /// <summary>用户选的活动；空 = 平时的样子。换地图后接着用，那张地图没有就是平时的样子。</summary>
    public Season? Chosen { get; set; }

    /// <summary>这张地图有哪些活动。第一次要读文件，几毫秒到几十毫秒。</summary>
    public IReadOnlyCollection<Season> In(Place place) => [.. All.Where(Of(place).ContainsKey)];

    /// <summary>载入地图时就带上布置，进去就是过节的样子。</summary>
    public GameMain.Festival For(Place place) => Chosen is { } season ? Of(place).GetValueOrDefault(season) : default;

    /// <summary>地图是带着布置载入的，不用再换一次。</summary>
    public void Arrived(Place place) => _applied = (place.Territory, Chosen);

    /// <summary>插件重新载入后，从场景里认出现在是什么活动。</summary>
    public void Adopt(Place place)
    {
        var now = GameMain.Instance()->ActiveFestivals[0];
        Chosen = Of(place).FirstOrDefault(f => now.Id != 0 && f.Value.Id == now.Id && f.Value.Phase == now.Phase).Key;
        Arrived(place);
    }

    /// <summary>走动时每帧叫一次。GPose 里不动，免得和 Brio 抢。</summary>
    public void Tick(Place place)
    {
        if (_applied == (place.Territory, Chosen)) return;
        var world = LayoutWorld.Instance();
        var layout = world != null ? world->ActiveLayout : null;
        if (layout == null || layout->FestivalStatus is not (Idle or Settled)) return;
        GameMain.Instance()->SetActiveFestivals(For(place), default, default, default, default, default, default, default);
        Arrived(place);
    }

    private Dictionary<Season, GameMain.Festival> Of(Place place) => _found.GetOrAdd(place.Bg, Read);

    private Dictionary<Season, GameMain.Festival> Read(string bg)
    {
        var folder = $"bg/{bg[..(bg.LastIndexOf('/') + 1)]}";
        var sizes = new Dictionary<(Season Season, int Year, ushort Id, ushort Phase), int>();
        foreach (var file in new[] { "bg", "planmap" })
        {
            var path = $"{folder}{file}.lgb";
            if (!data.FileExists(path) || data.GetFile<LgbFile>(path) is not { } layers) continue;
            foreach (var layer in layers.Layers)
            {
                if (layer.FestivalID == 0 || SeasonName().Match(layer.Name) is not { Success: true } match) continue;
                if (All.FirstOrDefault(s => s.Key.Equals(match.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) is not { } season) continue;
                var key = (season, int.Parse(match.Groups[2].Value), layer.FestivalID, layer.FestivalPhaseID);
                sizes[key] = sizes.GetValueOrDefault(key) + layer.InstanceObjects.Length;
            }
        }
        return sizes.Where(s => s.Value >= EnoughObjects).GroupBy(s => s.Key.Season)
            .ToDictionary(g => g.Key, g => g.MaxBy(s => s.Key.Year).Key is var newest ? new GameMain.Festival { Id = newest.Id, Phase = newest.Phase } : default);
    }

    [GeneratedRegex(@"(christmas|newyear|china|korea|valentine|princess|easter|summer|anniversary|halloween|goldsaucer)(\d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex SeasonName();
}
