using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Daytrip;

/// <summary>走位：左边圆盘按角色面向挪一段距离，右边是跑步速度、穿墙和坐标。</summary>
internal sealed class MovePage(OfflineSession session, Travel travel, Settings settings)
{
    private const float MinDistance = 0.1f, MaxDistance = 100, MaxSpeed = 10;
    private const float PadSize = 172, LiftWidth = 50, LeftWidth = PadSize + 14 + LiftWidth, ColumnGap = 36, FieldHeight = 38;

    private Vector3? _target;

    /// <summary>内容有多高，窗口按它收矮。</summary>
    public float Height { get; private set; }

    public void Draw()
    {
        if (session.Phase != Phase.InWorld || Travel.Position is not { } position) { ImGui.TextDisabled("进入地图后可用"); return; }
        var room = ImGui.GetContentRegionAvail();
        var left = LeftWidth * Ui.Scale;
        var right = left + ColumnGap * Ui.Scale;
        var steps = 0f;
        Ui.Area("steps", new Vector2(0, 8 * Ui.Scale), new Vector2(left, room.Y - 8 * Ui.Scale), () => { DrawSteps(position); steps = ImGui.GetCursorPosY(); });
        Ui.Area("walk", new Vector2(right, 8 * Ui.Scale), new Vector2(room.X - right, room.Y - 8 * Ui.Scale), () => { DrawWalk(room.X - right, position); Height = MathF.Max(steps, ImGui.GetCursorPosY()) + 8 * Ui.Scale; });
    }

    private void DrawSteps(Vector3 position)
    {
        var pad = PadSize * Ui.Scale;
        var at = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(pad / 2), pad / 2, Ui.Color(Ui.Raised), 64);
        const float far = PadSize - 26, middle = PadSize / 2;
        Arrow("前", FontAwesomeIcon.ArrowUp, new Vector2(middle, 26), 1, 0, 0);
        Arrow("后", FontAwesomeIcon.ArrowDown, new Vector2(middle, far), -1, 0, 0);
        Arrow("左", FontAwesomeIcon.ArrowLeft, new Vector2(26, middle), 0, -1, 0);
        Arrow("右", FontAwesomeIcon.ArrowRight, new Vector2(far, middle), 0, 1, 0);
        var hub = new Vector2(64) * Ui.Scale;
        var hubAt = at + (new Vector2(pad) - hub) / 2;
        ImGui.GetWindowDrawList().AddCircleFilled(hubAt + hub / 2, hub.X / 2, Ui.Color(Ui.Panel), 48);
        using (Ui.Small()) Ui.TextIn(hubAt, hub, Ui.Ink, Meters);

        const float lift = PadSize + 14 + LiftWidth / 2;
        Ui.Fill(at + new Vector2((PadSize + 14) * Ui.Scale, 0), new Vector2(LiftWidth, PadSize) * Ui.Scale, Ui.Raised, LiftWidth / 2);
        Arrow("上升", FontAwesomeIcon.ArrowUp, new Vector2(lift, 26), 0, 0, 1);
        Arrow("下降", FontAwesomeIcon.ArrowDown, new Vector2(lift, far), 0, 0, -1);
        using (Ui.Small()) Ui.TextIn(at + new Vector2(PadSize + 14, middle - 12) * Ui.Scale, new Vector2(LiftWidth, 24) * Ui.Scale, Ui.Dim, "高度");

        ImGui.SetCursorPos(new Vector2(0, PadSize + 16) * Ui.Scale);
        Label("每次走多远", Meters);
        // 近的地方要挪得细，所以按倍数走
        var t = MathF.Log(Math.Clamp(settings.Distance, MinDistance, MaxDistance) / MinDistance) / MathF.Log(MaxDistance / MinDistance);
        if (Ui.Slider("distance", ref t, LeftWidth * Ui.Scale, out var released))
        {
            var distance = MinDistance * MathF.Pow(MaxDistance / MinDistance, t);
            var step = distance < 1 ? 0.1f : distance < 10 ? 0.5f : 1;
            settings.Distance = MathF.Round(distance / step) * step;
        }
        if (released) settings.Save();

        ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
        var half = new Vector2((LeftWidth - 10) / 2, FieldHeight) * Ui.Scale;
        using var _ = Ui.Body();
        if (Ui.Plain("upstairs", "上一层", half)) travel.ChangeLayer(true);
        Ui.Tip("到头顶上面那层地面，比如楼上、桥上");
        ImGui.SameLine(0, 10 * Ui.Scale);
        if (Ui.Plain("downstairs", "下一层", half)) travel.ChangeLayer(false);
        Ui.Tip("到脚下那层地面，比如楼下、桥下");
        if (travel.HoverHeight is not null && Ui.Chip("land", "停在空中，点这里落地", true, new Vector2(LeftWidth, FieldHeight) * Ui.Scale, 8)) travel.ToGround(position.X, position.Y, position.Z);
    }

    private string Meters => $"{settings.Distance:0.#} 米";

    private void Arrow(string name, FontAwesomeIcon icon, Vector2 center, float forward, float right, float up)
    {
        var size = new Vector2(48) * Ui.Scale;
        ImGui.SetCursorPos(center * Ui.Scale - size / 2);
        var at = ImGui.GetCursorScreenPos();
        if (Ui.Hit(name, size, out var hovered)) travel.Move(forward * settings.Distance, right * settings.Distance, up * settings.Distance);
        if (hovered) ImGui.GetWindowDrawList().AddCircleFilled(at + size / 2, size.X / 2, Ui.Color(ImGui.IsItemActive() ? Ui.Accent : Ui.Track));
        Ui.Glyph(icon, at + size / 2, 18, hovered && ImGui.IsItemActive() ? Ui.OnAccent : Ui.Ink);
        Ui.Tip(name);
    }

    private void DrawWalk(float width, Vector3 position)
    {
        Label("跑步速度", $"{settings.Speed:0.#} 倍");
        var t = (settings.Speed - 1) / (MaxSpeed - 1);
        if (Ui.Slider("speed", ref t, width, out var released)) settings.Speed = MathF.Round((1 + t * (MaxSpeed - 1)) * 2) / 2;
        if (released) settings.Save();

        // 穿过所有墙已经包含了空气墙
        if (Ui.Toggle("invisible", settings.PassInvisibleWalls || settings.PassEverything, "去掉空气墙", "看不见的墙可以走过去", width) && !settings.PassEverything)
        {
            settings.PassInvisibleWalls = !settings.PassInvisibleWalls;
            settings.Save();
        }
        if (Ui.Toggle("everything", settings.PassEverything, "穿过所有墙", "看得见的墙也能走过去", width))
        {
            settings.PassEverything = !settings.PassEverything;
            settings.Save();
        }

        ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
        Label("坐标", "X · 高度 · Z");
        using var _ = Ui.Body();
        var target = _target ?? position;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10 * Ui.Scale, (FieldHeight * Ui.Scale - ImGui.GetFontSize()) / 2));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemInnerSpacing, new Vector2(8) * Ui.Scale);
        ImGui.SetNextItemWidth(width);
        if (ImGui.InputFloat3("##target", ref target, 0, 0, "%.1f")) _target = target;
        ImGui.PopStyleVar(2);
        var edited = _target is not null;
        var reset = edited ? 90 * Ui.Scale : 0;
        ImGui.BeginDisabled(!edited);
        if (Ui.Plain("teleport", "传送过去", new Vector2(width - reset - (edited ? 8 * Ui.Scale : 0), FieldHeight * Ui.Scale)) && _target is { } to) { travel.To(to); _target = null; }
        ImGui.EndDisabled();
        if (!edited) { Ui.Tip("先改上面的数字"); return; }
        ImGui.SameLine();
        if (Ui.Button("reset", "不改了", new Vector2(reset, FieldHeight * Ui.Scale), Ui.Clear, Ui.Dim, 8)) _target = null;
    }

    private static void Label(string text, string value)
    {
        using var _ = Ui.Body();
        var width = Ui.Room;
        var at = ImGui.GetCursorScreenPos();
        ImGui.TextUnformatted(text);
        using (Ui.Small()) Ui.Text(at + new Vector2(width - ImGui.CalcTextSize(value).X, 1 * Ui.Scale), Ui.Dim, value);
    }
}
