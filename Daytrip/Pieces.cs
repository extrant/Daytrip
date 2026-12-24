using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Daytrip;

/// <summary>一种样子：第几段动画，叫什么。</summary>
internal sealed record Look(uint Index, string Name);

/// <summary>副本刚开始时一个机关该播第几段动画。Hidden 是它消失的那段，没有就是空。</summary>
internal sealed record Rest(uint Id, Vector3 Position, uint Look, uint? Hidden);

/// <summary>场景里一件能换样子的东西。Rank 越小越值得先看到。</summary>
internal sealed record Piece(uint Id, string Thing, int Number, int Rank, Vector3 Position, Look[] Looks)
{
    public string Name => $"{Thing} {Number}";

    /// <summary>同一种东西、又会同样的几种变化，可以一起换。</summary>
    public string Kind { get; } = $"{Thing}|{string.Join('|', Looks.Select(l => $"{l.Index}{l.Name}"))}";
}

/// <summary>
/// 物件文件（sgb）里每段动画都有名字，比如 floor_on、door_open、area1_after。这里把它们变成看得懂的中文。
/// 认不出来的词用编号代替。
/// </summary>
internal static partial class PieceNames
{
    public const int Slots = 16;
    private const string Shown = "出现", Hidden = "消失", Normal = "原样", Warning = "预警", Floor = "地板";

    private static readonly Dictionary<string, string> Things = Words("""
        区域 area aera
        地板 floor flor hfloor wflor yuka panel
        墙 wall kabe
        门 gate door enter entrance
        桥 bridge bri
        光墙 line
        屏障 barrier bari
        舞台 stage stg
        背景 bg enkei
        楼梯 stair stairs
        栅栏 fence saku
        升降机 elevator lift ele
        塔 tower
        穹顶 dome
        雕像 statue stat
        石头 stone rock bstone
        瓦砾 gareki
        裂缝 crack
        洞 hole
        树 tree
        管道 tube
        箱子 box
        终端 terminal
        桌子 table
        摊位 stand
        神社 shrine
        节日布置 festival
        船 ship boat
        飞艇 airship
        空中巴士 airbus
        列车 train
        炮 cannon
        灯光 light lig lamp
        激光 laser lsr
        炸弹 bomb wbomb
        陨石 meteo meteor
        眼睛 eye
        火 fire flam flame
        冰 ice
        雷 lightning thunder
        水 water
        风 wind air
        雪 snow
        月亮 moon
        球 ball wball
        陷阱 trap
        时钟 clock
        笼子 cage
        传送 warp
        预警 omen omark marker mark alert target
        光圈 ring circle
        图标 icon
        """);

    private static readonly Dictionary<string, string> States = Words("""
        之前 before
        之后 after
        重启 reboot
        修复 repair
        打开 open
        关上 close closed
        原样 def default df normal idle reset
        破损 break broken destroy dst
        停下 stop
        运转 loop
        落下 fall
        升起 up
        降下 down
        结束 end
        """);

    private static readonly Dictionary<string, string> Visible = Words("""
        出现 on show
        消失 off hide clear
        """);

    // 只挡路不显示的，换了也看不出来
    private static readonly HashSet<string> Unseen = ["collision", "col"];

    /// <summary>
    /// 副本开场时每个机关的样子由服务器告诉游戏，地图文件里没写；但动画表的格子有固定用法：第 0 格是“发生了”，第 2 格是“还没发生”，
    /// 1 和 3 是换过去的过程。比如门是 open / close，会塌的墙是 off / on，地板是 20 米 / 25 米。
    /// 对过 141 份副本录像里服务器真正发过的状态，没有例外。早期几个副本把两格反着用，特征是只有回到第 2 格才有过程。
    /// </summary>
    public static Rest? RestOf(uint id, Vector3 position, byte[] file)
    {
        const uint begun = 0, toBegun = 1, waiting = 2, toWaiting = 3;
        var names = Animations(file).ToDictionary(n => n.Index, n => n.Name);
        bool Moves(uint at) => names.TryGetValue(at, out var name) && Moving().IsMatch(name);
        bool Says(uint at, HashSet<string> words) => names.TryGetValue(at, out var name) && Tokens(name).Any(words.Contains);
        var still = names.Keys.Where(k => !Moves(k)).Order().ToList();
        uint? Still(Func<uint, bool> which) => still.Where(which).Cast<uint?>().FirstOrDefault();

        var reversed = names.ContainsKey(begun) && !Moves(toBegun) && !Moves(waiting) && (Says(begun, AtRestForSure) || Moves(toWaiting) && (State(names[toWaiting]) is not { } to || to != State(names[begun])));
        var look = Says(waiting, AtRest) ? waiting
            : reversed ? begun
            : names.ContainsKey(waiting) && !Moves(waiting) ? waiting
            : Still(k => Says(k, AtRest)) ?? Still(_ => true);
        return look is { } l ? new Rest(id, position, l, Still(k => State(names[k]) == Hidden)) : null;
    }

    /// <summary>
    /// 随剧情变化的布置用的是另一套格子：剧情走到第 n 步，游戏就播第 2n 格，什么都没做过是第 0 格。没有第 0 格的，那时还不该出现。
    /// </summary>
    public static Rest? BeforeStory(uint id, Vector3 position, byte[] file)
    {
        var names = Animations(file);
        if (names.Any(n => n.Index == 0)) return new Rest(id, position, 0, null);
        return names.Where(n => !Moving().IsMatch(n.Name) && State(n.Name) == Hidden).Select(n => new Rest(id, position, n.Index, null)).FirstOrDefault();
    }

    private static readonly HashSet<string> AtRest = ["off", "of", "hide", "def", "default", "close", "closed", "before", "normal", "init", "ini", "idle"];
    private static readonly HashSet<string> AtRestForSure = ["def", "default", "close", "closed"];

    public static Piece? Read(uint id, int number, Vector3 position, byte[] file, uint? rest)
    {
        var names = Animations(file);
        // 同一段动画占了两格时，留默认的那格
        var looks = names.Where(n => !Tokens(n.Name).Any(Unseen.Contains)).OrderByDescending(n => n.Index == rest).DistinctBy(n => n.Name).OrderBy(n => n.Index).ToList();
        if (looks.Count == 0) return null;
        var main = looks.SelectMany(l => ThingsIn(l.Name)).FirstOrDefault();
        // 一件东西里还带着别的东西时，说清楚是哪个，比如“终端出现”
        var named = looks.Select(l => (l.Index, Moving: Transition().IsMatch(l.Name), State: $"{ThingsIn(l.Name).FirstOrDefault(t => t != main)}{State(l.Name)}" is { Length: > 0 } text ? text : null)).ToList();
        // 变化的过程最后停在另一段已有的样子上，不用再列；没有对应的才留着
        var kept = named.Where(n => !n.Moving || n.State is not null && !named.Any(o => !o.Moving && o.State == n.State)).DistinctBy(n => n.State ?? $"#{n.Index}").ToList();
        if (kept.Count == 0) kept = named;
        // 默认的样子一定要在里面，不然界面上没有一项是选中的
        if (kept.All(k => k.Index != rest) && named.Where(n => n.Index == rest).ToList() is [var normal, ..])
        {
            kept.RemoveAll(k => k.State is not null && k.State == normal.State);
            kept = [.. kept.Append(normal).OrderBy(k => k.Index)];
        }
        if (kept.Count < 2) return null;
        // 默认的样子没有名字可叫时，放最前面叫“原样”
        if (kept.FindIndex(k => k.Index == rest && k.State is null) is >= 0 and var at && kept.All(k => k.State != Normal))
        {
            var first = kept[at];
            kept.RemoveAt(at);
            kept.Insert(0, (first.Index, first.Moving, Normal));
        }
        var rank = main is Floor ? 0 : main is null ? 2 : main is Warning or "光圈" or "图标" or "光墙" ? 3 : 1;
        return new Piece(id, main ?? "布置", number, rank, position, [.. kept.Select((k, i) => new Look(k.Index, k.State ?? $"{i + 1}"))]);
    }

    private static IEnumerable<string> ThingsIn(string name) => Tokens(name).Select(t => Things.GetValueOrDefault(t)).OfType<string>();

    // on / off 几乎每个名字里都有，先看有没有更具体的词
    private static string? State(string name)
    {
        var tokens = Tokens(name).Reverse().ToList();
        return tokens.Select(t => States.GetValueOrDefault(t)).FirstOrDefault(s => s is not null) ?? tokens.Select(t => Visible.GetValueOrDefault(t)).FirstOrDefault(s => s is not null);
    }

    private static string[] Tokens(string name) => Separator().Split(name.ToLowerInvariant());

    /// <summary>物件的动画表：哪一格是哪段动画、叫什么名字。</summary>
    private static List<(uint Index, string Name)> Animations(byte[] file)
    {
        const int start = 20, listAt = 36, slotsAt = 52, slotOffset = 5, size = 44, nameAt = 4;
        int Int(int at) => BitConverter.ToInt32(file, at);
        if (file.Length < slotsAt + 4 || Int(listAt) == 0) return [];
        var list = start + Int(listAt);
        var first = list + Int(list);
        var names = new Dictionary<byte, string>();
        for (var i = 0; i < Int(list + 4); i++)
        {
            var entry = first + i * size;
            var text = entry + Int(entry + nameAt);
            names.TryAdd((byte)Int(entry), Encoding.UTF8.GetString(file, text, Array.IndexOf(file, (byte)0, text) - text));
        }
        var slots = start + Int(slotsAt) + slotOffset;
        return [.. Enumerable.Range(0, Slots).Where(i => file[slots + i] != 0).Select(i => ((uint)i, names.GetValueOrDefault(file[slots + i], "")))];
    }

    // 每行第一个是中文，后面是游戏里的写法
    private static Dictionary<string, string> Words(string table)
        => table.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim().Split(' ')).SelectMany(l => l.Skip(1).Select(w => (Word: w, Text: l[0]))).ToDictionary(p => p.Word, p => p.Text);

    [GeneratedRegex(@"[_0-9]+")]
    private static partial Regex Separator();

    [GeneratedRegex(@"_a\d*(_|$)|_anime?|cut", RegexOptions.IgnoreCase)]
    private static partial Regex Transition();

    // 只看结尾：名字中间的 a 往往是第几个，比如 bs_a_default
    [GeneratedRegex(@"_a\d*$|_anime?|anm$|cut|(on|off|of|def|blink|fst|snd|thd|under|st|hv)2[a-z]|_to_", RegexOptions.IgnoreCase)]
    private static partial Regex Moving();
}
