using System.Collections.Concurrent;
using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Data.Parsing.Layer;
using Lumina.Excel.Sheets;

namespace Daytrip;

/// <summary>
/// 一张地图能变成哪些样子。都是地图文件里现成的，平时由剧情进度或副本流程来切换：
/// Versions 是整张图的不同版本（转场后的场地），要重新载入；Story 是随剧情变化的布置；Devices 是副本里的门、地板、机关。
/// Normal 是平时的天气；Broken 是这里用不了的天气，换上去会没有地板，或者几套场地叠在一起。
/// Rests 是刚进来时每件东西的样子：副本是开场，别的地图是剧情开始前。比 Story 和 Devices 多，界面上不列的也要设。
/// </summary>
internal sealed record SceneInfo(uint Version, uint[] Versions, Piece[] Story, Piece[] Devices, Rest[] Rests, Arena[] Arenas, WeatherScenery Weather, byte Normal, byte[] Broken);

/// <summary>一个场地：站在哪，配哪种天气。Weathers 里的几种天气看到的场地一样，用这张地图有的第一种；空的 = 和天气无关。</summary>
internal sealed record Arena(Arrival At, byte[] Weathers);

/// <summary>从地图文件和数据表里读 <see cref="SceneInfo"/>，每张地图只读一次。</summary>
internal sealed class SceneFiles(IDataManager data)
{
    // 场景文件（lvb）里的版本列表：文件头之后 0x0C 处是列表位置，每项 28 字节
    private const int SectionStart = 20, FiltersAt = 32, FilterSize = 28, FilterKey = 4, FilterTerritory = 0x10, FilterDuty = 0x12;
    // 图层文件（lgb）里的图层列表
    private const int LayersAt = 28, LayerItems = 12, LayerFestival = 24;
    private static readonly string[] VisibleFiles = ["bg", "vfx"];

    private sealed record Filter(uint Key, ushort Territory, ushort Duty);

    private readonly ConcurrentDictionary<uint, SceneInfo> _found = new();

    /// <summary>已经读好的；还没读过就是空，不在画面里现读。</summary>
    public SceneInfo? Ready(Place place) => _found.GetValueOrDefault(place.Territory);

    public SceneInfo Of(Place place) => _found.GetOrAdd(place.Territory, _ => Read(place));

    private SceneInfo Read(Place place)
    {
        var row = data.GetExcelSheet<TerritoryType>().GetRow(place.Territory);
        var duty = row.ContentFinderCondition;
        var filters = Filters(place.Bg);
        var byTerritory = filters.FirstOrDefault(f => f.Territory == place.Territory);
        var normal = filters.FirstOrDefault(f => duty.RowId != 0 && f.Duty == duty.RowId) ?? byTerritory;

        // 没写给哪张地图用的，就是转场时才换上的；写了别的地图的是别的副本，那边自己能选到
        var versions = filters.Where(f => f == normal || f.Territory == place.Territory || f.Territory == 0 && f.Duty == 0).ToList();
        var looks = Looks(place, versions);
        versions = [.. versions.OrderByDescending(f => f == normal).DistinctBy(f => looks[f.Key])];

        var content = duty.ValueNullable is { ContentLinkType: 1 } d ? data.GetExcelSheet<InstanceContent>().GetRowOrDefault(d.Content.RowId) : null;
        var weather = WeatherScenery.Read(data, place, normal?.Key);
        var arenas = place.Outdoors ? [] : Landmarks.Read(data, place).Arenas();
        var (usual, broken) = place.Outdoors ? (place.Weather, []) : Weathers(place, row.WeatherRate.RowId != 0, weather, arenas);
        var story = Groups(place, Story(row.ZoneSharedGroup.RowId));
        var devices = content is { } c ? Groups(place, Devices(c.ContentDirectorManagedSG.RowId)) : [];
        Rest[] before = [.. story.Select(d => PieceNames.BeforeStory(d.Id, d.Position, d.File)).OfType<Rest>()];
        Rest[] start = [.. devices.Select(d => PieceNames.RestOf(d.Id, d.Position, d.File)).OfType<Rest>()];
        return new SceneInfo(
            normal is not null && normal != byTerritory ? normal.Key : 0,
            normal is null ? [] : [.. versions.Select(f => f.Key)],
            Pieces(story, before),
            Pieces(devices, start),
            [.. start.Concat(before).DistinctBy(r => r.Id)],
            Arenas(arenas, weather, usual),
            weather, usual, broken);
    }

    // 很多副本的天气表是空的，真正的天气由服务器发，这时只能先当成晴朗。晴朗在这里站不住脚的话，用场景自己的第一种
    private (byte Usual, byte[] Broken) Weathers(Place place, bool listed, WeatherScenery weather, List<Arrival> arenas)
    {
        var at = arenas.Count > 0 ? arenas[0].Position : Arrival.Find(data, place).Position;
        var supported = Weathers(place.Bg);
        bool Works(byte w) => !weather.Overlaps(w) && !weather.Bare(at, w);
        var usual = listed || Works(place.Weather) ? place.Weather : supported.Where(Works).Append(place.Weather).First();
        // 别的天气没有地板不算用不了：不少首领战就是要站在星空或水面上
        return (usual, [.. supported.Where(w => w != usual && (w == place.Weather || weather.Overlaps(w)))]);
    }

    // 场景支持的天气，最高位是另外的标记
    private List<byte> Weathers(string bg)
    {
        const int listAt = 88, listBase = 84 - 64, count = 32, idMask = 0x7FFF;
        if (data.GetFile($"bg/{bg}.lvb")?.Data is not { } file) return [];
        var list = listBase + BitConverter.ToInt32(file, listAt);
        return [.. Enumerable.Range(0, count).Select(i => (byte)(BitConverter.ToUInt16(file, list + i * 2) & idMask)).Where(w => w != 0).Distinct()];
    }

    // 同一个地方换了天气就是另一个场地的，也各算一个
    private static Arena[] Arenas(List<Arrival> places, WeatherScenery weather, byte normal)
    {
        var phases = places.Select(p => (At: p, Phases: weather.Phases(p.Position, normal))).ToList();
        return phases.All(p => p.Phases.Count == 0)
            ? [.. places.Select(p => new Arena(p, []))]
            : [.. phases.SelectMany(p => p.Phases.Prepend([normal]).Select(w => new Arena(p.At, w)))];
    }

    private uint[] Story(uint row)
        => row != 0 && data.GetSubrowExcelSheet<ZoneSharedGroup>().GetRowOrDefault(row) is { } rows ? [.. rows.Select(r => (uint)r.LGBSharedGroup).Where(id => id != 0).Distinct()] : [];

    private uint[] Devices(uint row)
        => row != 0 && data.GetSubrowExcelSheet<ContentDirectorManagedSG>().GetRowOrDefault(row) is { } rows ? [.. rows.Select(r => (uint)r.LayoutId).Where(id => id != 0).Distinct()] : [];

    private sealed record Group(uint Id, Vector3 Position, byte[] File);

    private List<Group> Groups(Place place, uint[] ids)
    {
        if (ids.Length == 0) return [];
        var items = new Dictionary<uint, LayerCommon.InstanceObject>();
        foreach (var item in Layers.Of(data, place).SelectMany(l => l.InstanceObjects))
            if (item.AssetType == LayerEntryType.SharedGroup && ids.Contains(item.InstanceId)) items.TryAdd(item.InstanceId, item);
        var found = new List<Group>();
        foreach (var id in ids)
            if (items.TryGetValue(id, out var item) && item.Object is LayerCommon.SharedGroupInstanceObject { AssetPath: var path } && data.FileExists(path) && data.GetFile(path)?.Data is { } file)
                found.Add(new Group(id, item.At(), file));
        return found;
    }

    // 编号按数据表里的顺序，走近走远都不变
    private static Piece[] Pieces(List<Group> groups, Rest[] rests)
    {
        var found = new List<Piece>();
        foreach (var group in groups)
            if (PieceNames.Read(group.Id, found.Count + 1, group.Position, group.File, rests.FirstOrDefault(r => r.Id == group.Id)?.Look) is { } piece) found.Add(piece);
        return [.. found];
    }

    // 每个版本显示哪些图层。显示得一模一样的版本看不出区别，只留一个
    private Dictionary<uint, string> Looks(Place place, List<Filter> versions)
    {
        var shown = versions.ToDictionary(f => f.Key, _ => new List<string>());
        foreach (var name in versions.Count > 1 ? VisibleFiles : [])
        {
            if (!data.FileExists(Path(place.Bg, name)) || data.GetFile(Path(place.Bg, name))?.Data is not { } file) continue;
            int Int(int at) => BitConverter.ToInt32(file, at);
            var table = SectionStart + Int(LayersAt);
            for (var i = 0; i < Int(LayersAt + 4); i++)
            {
                var layer = table + Int(table + i * 4);
                if (Int(layer + LayerItems) == 0 || BitConverter.ToUInt16(file, layer + LayerFestival) != 0) continue;
                foreach (var (key, layers) in shown)
                    if (Layers.Belongs(file, layer, key)) layers.Add($"{name}{i}");
            }
        }
        return shown.ToDictionary(s => s.Key, s => string.Join(',', s.Value));
    }

    private static string Path(string bg, string file) => $"bg/{bg[..bg.LastIndexOf('/')]}/{file}.lgb";

    private List<Filter> Filters(string bg)
    {
        if (data.GetFile($"bg/{bg}.lvb")?.Data is not { } file) return [];
        int Int(int at) => BitConverter.ToInt32(file, at);
        var list = SectionStart + Int(FiltersAt);
        var first = list + Int(list);
        return [.. Enumerable.Range(0, Int(list + 4)).Select(i => first + i * FilterSize)
            .Select(at => new Filter((uint)Int(at + FilterKey), BitConverter.ToUInt16(file, at + FilterTerritory), BitConverter.ToUInt16(file, at + FilterDuty)))];
    }
}
