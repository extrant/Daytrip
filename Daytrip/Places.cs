using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Daytrip;

/// <summary>一张能去的地图。</summary>
internal sealed record Place(uint Territory, string Name, string Detail, int Category, uint Expansion, uint Map, byte Weather, int? Minute, string Bg, uint Entrance, bool Duplicate, uint Photo, bool PhotoIsVista, string MapTexture)
{
    public string SearchText { get; } = $"{Name} {Detail} {Territory}";

    /// <summary>城市、野外和住宅区：有以太之光，天气会自己变。</summary>
    public bool Outdoors => Category is 0 or 1 or 7;
}

/// <summary>探索笔记里的一个风景点：游戏自带的照片，加上拍照的位置。</summary>
internal sealed record Vista(string Name, Place Place, uint Photo, Spot Spot);

/// <summary>游戏里所有能载入的地图，按用途分好类。数据直接读本机的游戏文件。</summary>
internal sealed class Places
{
    public static readonly string[] Categories =
    [
        "城市", "野外", "迷宫", "讨伐战", "大型任务", "特殊探索", "深层迷宫",
        "房屋", "剧情场景", "金碟", "节日活动", "对战", "任务战斗", "其他",
    ];

    private const int Other = 13;

    private sealed record Loaded(Place[] All, Dictionary<uint, Place> ById, Vista[] Vistas);

    private readonly Task<Loaded> _load;

    public Places(IDataManager data)
    {
        ExpansionNames = [.. data.GetExcelSheet<ExVersion>().Select(e => e.Name.ToString())];
        _load = Task.Run(() => Load(data));
    }

    public string[] ExpansionNames { get; }
    public bool Loading => !_load.IsCompleted;
    public string? Error => _load.Exception?.InnerException?.Message;
    public IReadOnlyList<Place> All => _load.IsCompletedSuccessfully ? _load.Result.All : [];
    public IReadOnlyList<Vista> Vistas => _load.IsCompletedSuccessfully ? _load.Result.Vistas : [];
    public Place? Find(uint territory) => _load.IsCompletedSuccessfully ? _load.Result.ById.GetValueOrDefault(territory) : null;

    // TerritoryIntendedUse 的编号 → 分类
    private static int CategoryOf(uint use) => use switch
    {
        0 or 21 => 0,
        1 => 1,
        3 or 4 or 57 or 58 => 2,
        10 or 36 => 3,
        8 or 16 or 17 => 4,
        26 or 38 or 41 or 47 or 48 or 52 or 53 or 60 or 61 => 5,
        31 or 33 => 6,
        13 or 14 or 49 => 7,
        2 or 7 or 12 or 15 or 22 or 30 or 54 or 56 => 8,
        20 or 23 or 25 or 35 or 44 or 50 or 51 or 59 or 64 or 65 => 9,
        32 or 34 or 40 or 43 or 63 => 10,
        18 or 28 or 37 or 39 => 11,
        9 or 27 or 29 => 12,
        _ => Other,
    };

    private static Loaded Load(IDataManager data)
    {
        var duties = data.GetExcelSheet<InstanceContent>();
        var found = new List<Place>();
        foreach (var t in data.GetExcelSheet<TerritoryType>())
        {
            var bg = t.Bg.ToString();
            if (bg.Length == 0 || !data.FileExists($"bg/{bg}.lvb")) continue;
            var place = t.PlaceName.ValueNullable?.Name.ToString() ?? "";
            var zone = Readable(t.PlaceNameZone.ValueNullable?.Name.ToString());
            var region = Readable(t.PlaceNameRegion.ValueNullable?.Name.ToString());
            var duty = t.ContentFinderCondition.ValueNullable;
            var dutyName = duty?.Name.ToString() ?? "";
            var area = zone.Length > 0 ? zone : region;
            var name = dutyName.Length > 0 ? dutyName : place.Length > 0 ? place : area.Length > 0 ? $"{area}（无名场景）" : "无名场景";
            var detail = dutyName.Length > 0 && place != dutyName ? place : area != name ? area : "";
            // 只有副本这类内容的编号对得上 InstanceContent
            var entrance = duty is { ContentLinkType: 1 } d ? duties.GetRowOrDefault(d.Content.RowId)?.LGBEventRange ?? 0u : 0u;
            found.Add(new Place(t.RowId, name, detail, CategoryOf(t.TerritoryIntendedUse.RowId), t.ExVersion.RowId, t.Map.RowId,
                Weather(data, t.WeatherRate.RowId), Minute(t.FixedTime), bg, entrance, false, duty?.Image ?? 0, false, MapTexture(data, t)));
        }

        // 没有副本横幅的用探索笔记的风景照；借用同一个场景的地图，照片也能共用
        var vistas = data.GetExcelSheet<Adventure>().Where(v => v.IconDiscovered > 0 && v.Level.ValueNullable is not null).ToArray();
        var bgs = found.ToDictionary(p => p.Territory, p => p.Bg);
        var photos = new Dictionary<string, (uint Icon, bool Vista)>();
        foreach (var v in vistas)
            if (bgs.TryGetValue(v.Level.Value.Territory.RowId, out var bg)) photos.TryAdd(bg, ((uint)v.IconDiscovered, true));
        foreach (var p in found.Where(p => p.Photo > 0)) photos.TryAdd(p.Bg, (p.Photo, false));

        // 任务和剧情会反复借用同一张地图。同名又同场景的只留第一个，其余标成重复
        var seen = new HashSet<(string, string)>();
        Place[] all = [.. found.OrderBy(p => p.Category).ThenBy(p => p.Expansion).ThenBy(p => p.Territory).Select(p => p with
        {
            Duplicate = !seen.Add((p.Name, p.Bg)),
            Photo = p.Photo > 0 ? p.Photo : photos.GetValueOrDefault(p.Bg).Icon,
            PhotoIsVista = p.Photo == 0 && photos.GetValueOrDefault(p.Bg).Vista,
        })];
        var byId = all.ToDictionary(p => p.Territory);
        return new Loaded(all, byId, [.. vistas.Where(v => byId.ContainsKey(v.Level.Value.Territory.RowId)).Select(v => ToVista(v, byId))]);
    }

    private static Vista ToVista(Adventure vista, Dictionary<uint, Place> places)
    {
        var level = vista.Level.Value;
        var spot = new Spot { Name = vista.Name.ToString(), Territory = level.Territory.RowId, Position = new Vector3(level.X, level.Y, level.Z), Rotation = level.Yaw };
        return new Vista(spot.Name, places[spot.Territory], (uint)vista.IconDiscovered, spot);
    }

    private static string MapTexture(IDataManager data, TerritoryType territory)
    {
        var path = territory.Map.ValueNullable is { } map ? MapPage.TexturePath(map) : "";
        return path.Length > 0 && data.FileExists(path) ? path : "";
    }

    // 国服数据里有几个没翻译的日文区域名
    private static string Readable(string? text) => text is null || text.Any(c => c is >= '\u3040' and <= '\u30FF') ? "" : text;

    // 有些副本和剧情场景的时间是停住的，写成 2330 这样；负数 = 正常走时
    private static int? Minute(int clock) => clock < 0 ? null : clock / 100 * 60 + clock % 100;

    // 取这张地图最常见的天气
    private static byte Weather(IDataManager data, uint rateId)
    {
        const byte fair = 2;
        if (data.GetExcelSheet<WeatherRate>().GetRowOrDefault(rateId) is not { } rate) return fair;
        var best = 0;
        for (var i = 1; i < rate.Rate.Count; i++) if (rate.Rate[i] > rate.Rate[best]) best = i;
        return rate.Weather[best].RowId is > 0 and <= byte.MaxValue and var id ? (byte)id : fair;
    }
}
