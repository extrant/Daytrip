using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace Daytrip;

/// <summary>氛围：时间是一条从夜到夜的天空色带，拖到哪就是哪个时刻的天色；下面选天气和季节活动。</summary>
internal sealed class SkyPage(OfflineSession session, Sky sky, Seasons seasons, Music music, SceneFiles scenes, Places places, Settings settings, IClientState clientState, IDataManager data, Photos photos)
{
    private const int MinutesPerDay = 1440;
    private const float BandHeight = 96, Rounding = 12;
    private static readonly (string Name, int Minute)[] Moments = [("清晨", 5 * 60 + 30), ("上午", 9 * 60), ("正午", 12 * 60), ("黄昏", 17 * 60 + 30), ("深夜", 0)];

    // 一天里各个时刻的天色：位置 0 到 1，颜色 RGB
    private static readonly (float At, uint Color)[] Stops =
    [
        (0, 0x0D1330), (0.14f, 0x1B2350), (0.20f, 0x5B4A78), (0.24f, 0xE59A72), (0.28f, 0xF6D9A8), (0.36f, 0x9FCDF0), (0.50f, 0x6FB3EA),
        (0.62f, 0x8FC3EC), (0.70f, 0xF3CF97), (0.74f, 0xEE8A5A), (0.79f, 0x7C4A75), (0.86f, 0x232A58), (1, 0x0D1330),
    ];

    // 色带底下的山影，从左到右每一段的高低
    private static readonly float[] Hills = [0.23f, 0.37f, 0.26f, 0.53f, 0.33f, 0.45f, 0.28f, 0.50f, 0.23f, 0.40f];

    /// <summary>内容有多高，窗口按它收矮。</summary>
    public float Height { get; private set; }

    public string Summary()
    {
        var minute = Sky.MinuteNow;
        return $"{minute / 60:00}:{minute % 60:00} · {WeatherName(Sky.WeatherNow)}";
    }

    public void Draw()
    {
        if (session.Phase != Phase.InWorld) { ImGui.TextDisabled("进入地图后可用"); return; }
        Ui.Area("sky", Vector2.Zero, ImGui.GetContentRegionAvail(), () => { DrawAll(); Height = ImGui.GetCursorPosY() + 8 * Ui.Scale; }, true);
    }

    private void DrawAll()
    {
        var width = Ui.Room;
        DrawBand(new Vector2(width, BandHeight * Ui.Scale));
        ImGui.Dummy(new Vector2(0, 4) * Ui.Scale);

        var gap = 8 * Ui.Scale;
        using var _ = Ui.Body();
        var chip = new Vector2((width - gap * Moments.Length) / (Moments.Length + 1), 34 * Ui.Scale);
        foreach (var (name, minute) in Moments)
        {
            if (Ui.Chip(name, name, sky.FixedMinute == minute && !sky.TimeAsMade, chip, 18)) sky.SetMinute(minute);
            ImGui.SameLine(0, gap);
        }
        if (Ui.Chip("flow", sky.MapMinute is null ? "自然走" : "默认", sky.TimeAsMade, chip, 18)) sky.SetMinute(null);
        Ui.Tip(sky.MapMinute is { } made ? $"这里的时间原本就停在 {made / 60:00}:{made % 60:00}" : "跟着游戏时间走，大约 3 秒过 1 分钟。选了时刻就会停在那里");
        ImGui.Dummy(new Vector2(0, 6) * Ui.Scale);

        var here = places.Find(clientState.TerritoryType);
        var scene = here is null ? null : scenes.Ready(here);
        var supported = Sky.Supported();
        if (scene is not null) supported.RemoveAll(scene.Broken.Contains);
        if (supported.Count < 2) ImGui.TextDisabled("这张地图只有一种天气");
        else DrawWeathers(supported, width, here is null ? null : Sky.DefaultIn(here, scene));
        if (here is not null && seasons.In(here) is { Count: > 0 } festive) DrawSeasons(festive, width);
    }

    private void DrawBand(Vector2 size)
    {
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("time", size);
        if (ImGui.IsItemHovered() || ImGui.IsItemActive()) ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
        if (ImGui.IsItemActive()) sky.SetMinute((int)(Math.Clamp((ImGui.GetIO().MousePos.X - at.X) / size.X, 0, 1) * (MinutesPerDay - 1)));

        // 一条一条竖着画，圆角靠缩短两头的竖条
        var draw = ImGui.GetWindowDrawList();
        var step = MathF.Max(1, MathF.Floor(Ui.Scale));
        var radius = Rounding * Ui.Scale;
        for (var x = 0f; x < size.X; x += step)
        {
            var edge = radius - MathF.Min(MathF.Min(x + step / 2, size.X - x - step / 2), radius);
            var inset = radius - MathF.Sqrt(MathF.Max(0, radius * radius - edge * edge));
            var right = MathF.Min(x + step, size.X);
            var hill = size.Y * (1 - HillAt(x / size.X));
            draw.AddRectFilled(at + new Vector2(x, inset), at + new Vector2(right, size.Y - inset), Ui.Color(ColorAt(x / size.X)));
            draw.AddRectFilled(at + new Vector2(x, hill), at + new Vector2(right, size.Y - inset), Ui.Color(Ui.Panel with { W = 0.82f }));
        }

        var minute = Sky.MinuteNow;
        var now = at.X + size.X * minute / (MinutesPerDay - 1);
        draw.AddLine(new Vector2(now, at.Y), new Vector2(now, at.Y + size.Y), Ui.Color(Vector4.One), 2 * Ui.Scale);
        using var _ = Ui.Body();
        var pill = new Vector2(64, 28) * Ui.Scale;
        var pillAt = new Vector2(Math.Clamp(now - pill.X / 2, at.X + 4 * Ui.Scale, at.X + size.X - pill.X - 4 * Ui.Scale), at.Y + 12 * Ui.Scale);
        Ui.Fill(pillAt, pill, Vector4.One, 14);
        Ui.TextIn(pillAt, pill, Ui.Panel, $"{minute / 60:00}:{minute % 60:00}");
    }

    private static Vector4 ColorAt(float t)
    {
        var i = 1;
        while (i < Stops.Length - 1 && Stops[i].At < t) i++;
        var (from, to) = (Stops[i - 1], Stops[i]);
        return Vector4.Lerp(ToVector(from.Color), ToVector(to.Color), Math.Clamp((t - from.At) / (to.At - from.At), 0, 1));
    }

    private static Vector4 ToVector(uint hex) => new((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1);

    private static float HillAt(float t)
    {
        var x = t * (Hills.Length - 1);
        var i = Math.Min((int)x, Hills.Length - 2);
        return float.Lerp(Hills[i], Hills[i + 1], x - i);
    }

    private void DrawWeathers(List<byte> supported, float width, byte? normal)
    {
        const int columns = 3;
        var gap = 10 * Ui.Scale;
        var size = new Vector2((width - gap * (columns - 1)) / columns, 44 * Ui.Scale);
        var now = Sky.WeatherNow;
        // 首领战每换一次天空就是一种天气，常常全叫一个名字
        var names = supported.Select(WeatherName).ToArray();
        names = [.. names.Select((name, i) => names.Count(n => n == name) > 1 ? $"{name} {names.Take(i + 1).Count(n => n == name)}" : name)];
        for (var i = 0; i < supported.Count; i++)
        {
            if (i % columns != 0) ImGui.SameLine(0, gap);
            var at = ImGui.GetCursorScreenPos();
            var on = now == supported[i];
            if (Ui.Hit($"weather{supported[i]}", size, out var hovered)) sky.SetWeather(supported[i]);
            var back = on ? Ui.Accent : Ui.Raised;
            Ui.Fill(at, size, hovered ? Ui.Lit(back) : back, 10);
            var icon = new Vector2(30) * Ui.Scale;
            var iconAt = at + new Vector2(12 * Ui.Scale, (size.Y - icon.Y) / 2);
            if (data.GetExcelSheet<Weather>().GetRowOrDefault(supported[i]) is { Icon: > 0 } w && photos.Icon((uint)w.Icon, true) is { } image)
                ImGui.GetWindowDrawList().AddImage(image.Handle, iconAt, iconAt + icon, Vector2.Zero, Vector2.One, Ui.Color(Vector4.One));
            var text = iconAt.X + icon.X + 10 * Ui.Scale;
            var color = on ? Ui.OnAccent : Ui.Soft;
            var name = Ui.Fit(names[i], at.X + size.X - text - 6 * Ui.Scale);
            var line = ImGui.GetTextLineHeight();
            if (supported[i] != normal) { Ui.Text(new Vector2(text, at.Y + (size.Y - line) / 2), color, name); continue; }
            // 原来的天气多一行小字，换过以后还认得出来
            using var small = Ui.Small();
            var top = at.Y + (size.Y - line - ImGui.GetTextLineHeight()) / 2;
            Ui.Text(new Vector2(text, top + line), color, "默认");
            using (Ui.Body()) Ui.Text(new Vector2(text, top), color, name);
        }
    }

    private void DrawSeasons(IReadOnlyCollection<Season> festive, float width)
    {
        const int columns = 5;
        var gap = 8 * Ui.Scale;
        var size = new Vector2(MathF.Floor((width - gap * (columns - 1)) / columns), 34 * Ui.Scale);
        ImGui.Dummy(new Vector2(0, 4) * Ui.Scale);
        ImGui.TextUnformatted("季节活动");
        using (Ui.Small())
        {
            // 选过的活动这张地图没有时，看到的就是平时的样子
            if (Ui.Chip("none", "平时", seasons.Chosen is null || !festive.Contains(seasons.Chosen), size, 17)) seasons.Chosen = null;
            var i = 1;
            foreach (var season in festive)
            {
                if (i++ % columns != 0) ImGui.SameLine(0, gap);
                if (Ui.Chip(season.Key, season.Name, seasons.Chosen == season, size, 17)) seasons.Chosen = season;
            }
        }
        if (seasons.Chosen != Seasons.Starlight) return;

        var folder = new Vector2(104, 34) * Ui.Scale;
        ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
        var y = ImGui.GetCursorPosY();
        var note = music.Problem ?? (music.Song is { } song ? Path.GetFileNameWithoutExtension(song) : "游戏自带的星芒节合唱");
        if (Ui.Toggle("music", settings.Music, "远处的音乐", note, width - folder.X - gap)) { settings.Music = !settings.Music; settings.Save(); }
        ImGui.SetCursorPos(new Vector2(width - folder.X, y + 7 * Ui.Scale));
        using (Ui.Small()) if (Ui.Plain("folder", "放自己的歌", folder, 17)) music.OpenFolder();
        Ui.Tip("打开音乐文件夹，放一个 mp3、m4a、flac 或 wav 进去就会自动换");
        ImGui.SetCursorPosY(y + 48 * Ui.Scale);
    }

    private string WeatherName(byte id) => data.GetExcelSheet<Weather>().GetRowOrDefault(id)?.Name.ToString() is { Length: > 0 } name ? name : $"天气 {id}";
}
