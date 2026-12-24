using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>场景：这张地图能变成哪些样子。只列当前地图真有的，没有的整段不出现。</summary>
internal sealed class ScenePage(OfflineSession session, Travel travel, SceneFiles scenes, Scenery scenery, Sky sky, Places places, IClientState clientState)
{
    private const int Columns = 5;
    private const float ChipHeight = 34, NameWidth = 150, LookPadding = 14, LookHeight = 32;

    private SceneInfo? _supportedIn;
    private List<byte> _supported = [];
    private uint _listedIn;
    private bool _oneByOne, _storyOneByOne;

    /// <summary>内容有多高，窗口按它收矮。</summary>
    public float Height { get; private set; }

    public void Draw()
    {
        if (session.Phase != Phase.InWorld || places.Find(clientState.TerritoryType) is not { } here) { ImGui.TextDisabled("进入地图后可用"); return; }
        Ui.Area("scene", Vector2.Zero, ImGui.GetContentRegionAvail(), () => { DrawAll(here); Height = ImGui.GetCursorPosY() + 8 * Ui.Scale; }, true);
    }

    private void DrawAll(Place here)
    {
        if (scenes.Ready(here) is not { } scene) { ImGui.TextDisabled("正在读这张地图……"); return; }
        if (_listedIn != here.Territory) (_listedIn, _oneByOne, _storyOneByOne) = (here.Territory, false, false);
        var arenas = Reachable(scene);
        if (arenas.Length > 1)
        {
            Heading("去哪个场地", "每个首领的开场位置，和转场后的场地。有的场地要配特定的天气，会一起换好");
            var now = Array.FindIndex(arenas, IsHere);
            Chips(arenas.Length, i => $"场地 {i + 1}", i => i == now, i => Go(arenas[i]));
        }
        if (scene.Versions.Length > 1)
        {
            Heading("场景版本", "整张地图换一个样子，比如转场后的场地、建到一半的设施。要重新载入，大约 10 秒");
            var now = Math.Max(0, Array.IndexOf(scene.Versions, session.Version));
            Chips(scene.Versions.Length, i => i == 0 ? "平时" : $"版本 {i + 1}", i => i == now, i => session.SetVersion(i == 0 ? scene.Version : scene.Versions[i]));
        }
        if (scene.Story.Length > 0) DrawStory(scene.Story);
        if (scene.Devices.Length > 0) DrawDevices(scene.Devices);
        if (scenery.Changed)
        {
            ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
            using (Ui.Small()) if (Ui.Plain("restore", "全部恢复", new Vector2(120, ChipHeight) * Ui.Scale, 17)) session.SetVersion(session.Version);
            Ui.Tip("重新载入这张地图，人还在原地");
        }
        if (scene is { Versions.Length: < 2, Story.Length: 0, Devices.Length: 0 } && arenas.Length < 2) ImGui.TextDisabled("这张地图没有能换的场景。天气和季节活动在「氛围」里。");
    }

    // 行为文件是好几张地图共用的，会提到这张地图没有的天气，那种去不了
    private Arena[] Reachable(SceneInfo scene)
    {
        if (_supportedIn != scene) (_supportedIn, _supported) = (scene, Sky.Supported());
        return [.. scene.Arenas.Where(a => a.Weathers.Length == 0 || a.Weathers.Any(_supported.Contains))];
    }

    private void Go(Arena arena)
    {
        if (arena.Weathers.Length > 0 && !arena.Weathers.Contains(Sky.WeatherNow)) sky.SetWeather(arena.Weathers.First(_supported.Contains));
        travel.ToArena(arena.At);
    }

    private static bool IsHere(Arena arena)
    {
        const float reach = 40, height = 20;
        return Travel.Position is { } at && MathF.Abs(at.Y - arena.At.Position.Y) < height && Vector2.Distance(new(at.X, at.Z), new(arena.At.Position.X, arena.At.Position.Z)) < reach
            && (arena.Weathers.Length == 0 || arena.Weathers.Contains(Sky.WeatherNow));
    }

    private void DrawStory(Piece[] story)
    {
        Heading("随剧情变化的布置", "平时跟着主线进度变。刚进来是剧情开始前的样子");
        // 好几处都有同一种变化时，给一排一起换的，比如活着的记忆的五个区域
        string[] shared = [.. story.SelectMany(p => p.Looks.Select(l => l.Name).Distinct()).Where(n => !int.TryParse(n, out _)).GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key)];
        if (shared.Length > 1) Row("together", "全部一起", shared, name => story.Where(p => p.Looks.Any(l => l.Name == name)).All(p => scenery.LookOf(p) is { } look && p.Looks.First(l => l.Name == name).Index == look), name =>
        {
            foreach (var piece in story)
                if (piece.Looks.FirstOrDefault(l => l.Name == name) is { } look) scenery.Set(piece, look.Index);
        });
        // 细的收起来，没有哪种变化是一起换得到的那几处照样列出来
        foreach (var piece in story)
            if (shared.Length < 2 || _storyOneByOne || !piece.Looks.Any(l => shared.Contains(l.Name))) DrawPiece(piece, piece.Name);
        if (shared.Length > 1) _storyOneByOne ^= OneByOne("storyOne", _storyOneByOne);
    }

    // 首领场地的地板常常有几十块，同一种的默认一起换
    private void DrawDevices(Piece[] devices)
    {
        Heading("地板、门和机关", "地板排在最前面。同一种的一起换，也可以逐个调。有的是动画，要等它播完");
        var from = Travel.Position ?? Vector3.Zero;
        var kinds = devices.GroupBy(d => d.Kind).Select(g => g.ToArray()).OrderBy(g => g[0].Rank).ThenBy(g => g[0].Number).ToArray();
        if (_oneByOne)
            foreach (var device in devices.OrderBy(d => d.Rank).ThenBy(d => Vector3.DistanceSquared(d.Position, from)))
                DrawPiece(device, $"{device.Name} · {Vector3.Distance(from, device.Position):0} 米");
        else
            foreach (var kind in kinds)
                if (kind.Length == 1) DrawPiece(kind[0], kind[0].Name);
                else Row($"kind{kind[0].Id}", $"{kind[0].Thing} ×{kind.Length}", kind[0].Looks, look => kind.All(d => scenery.LookOf(d) == look.Index), look => Array.ForEach(kind, d => scenery.Set(d, look.Index)), look => look.Name);
        if (kinds.Length < devices.Length) _oneByOne ^= OneByOne("deviceOne", _oneByOne);
    }

    private static bool OneByOne(string id, bool on)
    {
        using var _ = Ui.Small();
        return Ui.Plain(id, on ? "一起换" : "逐个调", new Vector2(120, ChipHeight) * Ui.Scale, 17);
    }

    private void DrawPiece(Piece piece, string name)
        => Row($"piece{piece.Id}", name, piece.Looks, look => scenery.LookOf(piece) == look.Index, look => scenery.Set(piece, look.Index), look => look.Name);

    private static void Row(string id, string name, string[] options, Func<string, bool> on, Action<string> pick) => Row(id, name, options, on, pick, o => o);

    // 左边名字，右边几种样子，放不下就换行
    private static void Row<T>(string id, string name, T[] options, Func<T, bool> on, Action<T> pick, Func<T, string> label)
    {
        using var _ = Ui.Small();
        ImGui.PushID(id);
        var width = Ui.Room;
        var gap = 6 * Ui.Scale;
        var height = LookHeight * Ui.Scale;
        var start = ImGui.GetCursorPos();
        var left = NameWidth * Ui.Scale;
        Ui.Text(ImGui.GetCursorScreenPos() + new Vector2(0, (height - ImGui.GetTextLineHeight()) / 2), Ui.Soft, Ui.Fit(name, left - gap));
        var at = new Vector2(left, 0);
        for (var i = 0; i < options.Length; i++)
        {
            var text = label(options[i]);
            var size = new Vector2(MathF.Max(height, ImGui.CalcTextSize(text).X + LookPadding * 2 * Ui.Scale), height);
            if (at.X > left && at.X + size.X > width) at = new Vector2(left, at.Y + height + gap);
            ImGui.SetCursorPos(start + at);
            if (Ui.Chip($"look{i}", text, on(options[i]), size, 16)) pick(options[i]);
            at.X += size.X + gap;
        }
        ImGui.SetCursorPos(start + new Vector2(0, at.Y + height + gap));
        ImGui.Dummy(Vector2.Zero);
        ImGui.SetCursorPos(start + new Vector2(0, at.Y + height + gap));
        ImGui.PopID();
    }

    private static void Heading(string text, string tip)
    {
        if (ImGui.GetCursorPosY() > 1) ImGui.Dummy(new Vector2(0, 4) * Ui.Scale);
        using (Ui.Body()) ImGui.TextUnformatted(text);
        Ui.Tip(tip);
    }

    private static void Chips(int count, Func<int, string> name, Func<int, bool> on, Action<int> pick)
    {
        var gap = 8 * Ui.Scale;
        var size = new Vector2(MathF.Floor((Ui.Room - gap * (Columns - 1)) / Columns), ChipHeight * Ui.Scale);
        using var _ = Ui.Small();
        for (var i = 0; i < count; i++)
        {
            if (i % Columns != 0) ImGui.SameLine(0, gap);
            if (Ui.Chip($"{name(i)}{i}", name(i), on(i), size, 17)) pick(i);
        }
    }
}
