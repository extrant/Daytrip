using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Daytrip;

/// <summary>照片卡片，以及把卡片排成网格。</summary>
internal static class Cards
{
    public const float Gap = 12;
    private const float Rounding = 8, CornerSize = 28;

    /// <summary>一格一格往下排，看不见的不画（也就不读图）。画每一格时光标在这格的左上角。</summary>
    public static void Grid(int count, float minWidth, float height, Action<int, float> draw)
    {
        var gap = Gap * Ui.Scale;
        var room = Ui.Room - 4 * Ui.Scale;                  // 选中的边框要有地方画
        var columns = Math.Max(1, (int)((room + gap) / (minWidth * Ui.Scale + gap)));
        var width = MathF.Floor((room - gap * (columns - 1)) / columns);
        var cell = new Vector2(width, height * Ui.Scale);
        var start = ImGui.GetCursorPos() + new Vector2(2) * Ui.Scale;
        for (var i = 0; i < count; i++)
        {
            ImGui.SetCursorPos(start + new Vector2(i % columns * (width + gap), i / columns * (cell.Y + gap)));
            var at = ImGui.GetCursorScreenPos();
            if (!ImGui.IsRectVisible(at, at + cell)) continue;
            ImGui.PushID(i);
            draw(i, width);
            ImGui.PopID();
        }
        ImGui.SetCursorPos(start + new Vector2(0, (count + columns - 1) / columns * (cell.Y + gap)));
        ImGui.Dummy(Vector2.One);
    }

    /// <summary>照片本身。点了返回真；hovered 时调用的地方可以再叠小按钮。</summary>
    public static bool Photo(Picture photo, Vector2 size, bool current, out bool hovered)
    {
        var at = ImGui.GetCursorScreenPos();
        var clicked = Ui.Hit("photo", size, out hovered);
        Ui.Photo(photo, at, size, Rounding);
        if (hovered) Ui.Fill(at, size, Vector4.One with { W = 0.1f }, Rounding);
        if (current || hovered) ImGui.GetWindowDrawList().AddRect(at, at + size, Ui.Color(current ? Ui.Accent : Ui.Ink with { W = 0.6f }), Rounding * Ui.Scale, ImDrawFlags.RoundCornersAll, 2 * Ui.Scale);
        return clicked;
    }

    /// <summary>照片右上角的小图标，从右往左第 index 个。返回鼠标是不是在它上面。</summary>
    public static bool Corner(Vector2 photoAt, float photoWidth, int index, FontAwesomeIcon icon, Vector4 color, bool hovered)
    {
        var size = new Vector2(CornerSize) * Ui.Scale;
        var at = photoAt + new Vector2(photoWidth - (4 * Ui.Scale + size.X) * (index + 1), 4 * Ui.Scale);
        var on = hovered && Ui.MouseIn(at, size);
        ImGui.GetWindowDrawList().AddCircleFilled(at + size / 2, size.X / 2, Ui.Color(Ui.Panel with { W = on ? 0.9f : 0.55f }));
        Ui.Glyph(icon, at + size / 2, 13, color);
        return on;
    }

    public static void Caption(Vector2 at, float width, string name, string? note = null)
    {
        using var _ = Ui.Small();
        Ui.Text(at, Ui.Ink, Ui.Fit(name, width));
        if (note is not null) Ui.Text(at + new Vector2(0, 20 * Ui.Scale), Ui.Dim, Ui.Fit(note, width));
    }
}
