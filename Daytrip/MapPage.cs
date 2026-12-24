using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using Map = Lumina.Excel.Sheets.Map;

namespace Daytrip;

/// <summary>地图：滚轮放大，拖动查看，双击传送到那里的地面。说明和按钮都浮在画面上。</summary>
internal sealed class MapPage(OfflineSession session, Travel travel, IDataManager data, ITextureProvider textures, IClientState clientState)
{
    private const float MapPixels = 2048;
    private const float MaxPixelsPerPixel = 16;    // 放到最大时，地图上的一个像素占屏幕多少像素
    private const float ZoomStep = 1.25f;
    private const float PlainMetersPerWidth = 200;  // 没有地图画面时，窗口默认显示多宽

    private Map[] _maps = [];
    private uint _territory;
    private uint _gameMap;
    private int _shown = -1;                       // 当前显示的是 _maps 里的第几张；-1 = 没有地图画面
    private Vector2 _center;                       // 画面中心对着的世界坐标
    private float _zoom;                           // 屏幕像素 / 米
    private bool _follow = true;

    public void Draw() => Draw(null);

    /// <summary>detach 不空时，右上角有「单独放一个窗口」。</summary>
    public void Draw(Action? detach)
    {
        if (session.Phase != Phase.InWorld || Travel.Position is not { } player)
        {
            ImGui.TextDisabled("进入地图后可用");
            return;
        }
        PickMap();
        if (_maps.Length > 1)
        {
            using var font = Ui.Body();
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12, 7) * Ui.Scale);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10) * Ui.Scale);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##map", _shown < 0 ? "" : MapName(_shown)))
            {
                for (var i = 0; i < _maps.Length; i++)
                    if (ImGui.Selectable($"{MapName(i)}##{i}", i == _shown)) { _shown = i; _zoom = 0; _follow = i == MapIndexOf(clientState.MapId); }
                ImGui.EndCombo();
            }
            ImGui.PopStyleVar(2);
        }

        var size = Vector2.Max(ImGui.GetContentRegionAvail(), new Vector2(80));
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("canvas", size);
        // 浮在画面上的按钮不算地图，在它们上面双击不会传送
        var back = _follow ? null : new Overlay("回到角色", origin + new Vector2(10) * Ui.Scale, false);
        var pop = detach is null ? null : new Overlay("单独放一个窗口", new Vector2(origin.X + size.X - 10 * Ui.Scale, origin.Y + 10 * Ui.Scale), true);
        var over = back?.Hovered == true || pop?.Hovered == true;
        var clicked = ImGui.IsItemClicked();
        var hovered = ImGui.IsItemHovered() && !over;
        var active = ImGui.IsItemActive();

        // 一整张地图是 2048 像素，SizeFactor 是每米多少像素的百分比
        var map = _shown >= 0 ? _maps[_shown] : default;
        var scale = _shown >= 0 ? map.SizeFactor / 100f : 0;
        var offset = _shown >= 0 ? new Vector2(map.OffsetX, map.OffsetY) : default;
        var smallest = _shown >= 0 ? MathF.Min(size.X, size.Y) / (MapPixels / scale) : size.X / (PlainMetersPerWidth * 20);
        var largest = _shown >= 0 ? scale * MaxPixelsPerPixel : 40;
        if (_zoom == 0)
        {
            _zoom = _shown >= 0 ? MathF.Max(size.X, size.Y) / (MapPixels / scale) : size.X / PlainMetersPerWidth;
            _center = _follow || _shown < 0 ? new Vector2(player.X, player.Z) : -offset;
        }
        if (_follow) _center = new Vector2(player.X, player.Z);

        var middle = origin + size / 2;
        var io = ImGui.GetIO();
        if (hovered && io.MouseWheel != 0)
        {
            // 以鼠标指着的地方为中心缩放
            var before = _center + (io.MousePos - middle) / _zoom;
            _zoom = Math.Clamp(_zoom * MathF.Pow(ZoomStep, io.MouseWheel), smallest, largest);
            if (!_follow) _center = before - (io.MousePos - middle) / _zoom;
        }
        if (active && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            _follow = false;
            _center -= io.MouseDelta / _zoom;
        }
        if (_shown >= 0)
        {
            // 画面不超出地图边缘；地图比画面小的方向就居中
            var room = Vector2.Max(new Vector2(MapPixels / scale / 2) - size / 2 / _zoom, Vector2.Zero);
            _center = Vector2.Clamp(_center, -offset - room, -offset + room);
        }

        Vector2 ToScreen(Vector2 world) => middle + (world - _center) * _zoom;
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(origin, origin + size, true);
        draw.AddRectFilled(origin, origin + size, Ui.Color(Ui.Raised), 10 * Ui.Scale);
        if (_shown >= 0)
        {
            var half = new Vector2(MapPixels / scale / 2);
            var texture = textures.GetFromGame(TexturePath(map)).GetWrapOrEmpty();
            // 只画露出来的那一块，四角才能是圆的
            var (from, to) = (ToScreen(-offset - half), ToScreen(-offset + half));
            var (low, high) = (Vector2.Max(from, origin), Vector2.Min(to, origin + size));
            if (low.X < high.X && low.Y < high.Y)
                draw.AddImageRounded(texture.Handle, low, high, (low - from) / (to - from), (high - from) / (to - from), Ui.Color(Vector4.One), 10 * Ui.Scale);
        }
        else DrawGrid(draw, origin, size, ToScreen);
        DrawPlayer(draw, ToScreen(new Vector2(player.X, player.Z)));
        draw.PopClipRect();

        var pointed = _center + (io.MousePos - middle) / _zoom;
        if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) travel.ToGround(pointed.X, player.Y, pointed.Y);

        new Overlay(Caption(player, hovered ? pointed : null), new Vector2(origin.X + 10 * Ui.Scale, origin.Y + size.Y - (10 + Overlay.Height) * Ui.Scale), false).Draw(false);
        back?.Draw(true);
        pop?.Draw(true);
        if (clicked && back?.Hovered == true) BackToPlayer();
        if (clicked && pop?.Hovered == true) detach?.Invoke();
    }

    private string Caption(Vector3 player, Vector2? pointed)
    {
        if (travel.Landing) return "正在找地面……";
        if (pointed is { } p) return $"双击传送到 {p.X:F1}, {p.Y:F1}";
        return $"双击传送 · 滚轮放大 · 现在 {player.X:F1}, {player.Z:F1}";
    }

    private void BackToPlayer()
    {
        _follow = true;
        if (MapIndexOf(clientState.MapId) is var index && index != _shown) { _shown = index; _zoom = 0; }
    }

    /// <summary>浮在地图上的一小块字，也可以当按钮。</summary>
    private sealed class Overlay
    {
        public const float Height = 32;

        private readonly string _text;
        private readonly Vector2 _at, _size;

        public Overlay(string text, Vector2 at, bool fromRight)
        {
            _text = text;
            using (Ui.Small()) _size = new Vector2(ImGui.CalcTextSize(text).X + 24 * Ui.Scale, Height * Ui.Scale);
            _at = fromRight ? at with { X = at.X - _size.X } : at;
            Hovered = ImGui.IsItemHovered() && Ui.MouseIn(_at, _size);
        }

        public bool Hovered { get; }

        public void Draw(bool button)
        {
            Ui.Fill(_at, _size, (button && Hovered ? Ui.Track : Ui.Panel) with { W = 0.88f }, button ? Height / 2 : 6);
            if (button && Hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            using (Ui.Small()) Ui.TextIn(_at, _size, Ui.Ink, _text);
        }
    }

    // 箭头指着角色面向
    private static void DrawPlayer(ImDrawListPtr draw, Vector2 at)
    {
        var (sin, cos) = MathF.SinCos(Travel.Rotation);
        var forward = new Vector2(sin, cos) * Ui.Scale;
        var side = new Vector2(-forward.Y, forward.X);
        var tip = at + forward * 11;
        var left = at - forward * 7 + side * 7;
        var right = at - forward * 7 - side * 7;
        var notch = at - forward * 3;
        draw.AddTriangleFilled(tip, left, notch, ImGui.GetColorU32(new Vector4(0.93f, 0.36f, 0.24f, 1)));
        draw.AddTriangleFilled(tip, notch, right, ImGui.GetColorU32(new Vector4(0.80f, 0.24f, 0.15f, 1)));
    }

    private void DrawGrid(ImDrawListPtr draw, Vector2 origin, Vector2 size, Func<Vector2, Vector2> toScreen)
    {
        var step = 1f;
        while (step * _zoom < 24) step *= step.ToString()[0] == '2' ? 2.5f : 2;
        var color = ImGui.GetColorU32(new Vector4(1, 1, 1, 0.08f));
        var from = _center - size / 2 / _zoom;
        var to = _center + size / 2 / _zoom;
        for (var x = MathF.Ceiling(from.X / step) * step; x < to.X; x += step)
            draw.AddLine(new Vector2(toScreen(new Vector2(x, 0)).X, origin.Y), new Vector2(toScreen(new Vector2(x, 0)).X, origin.Y + size.Y), color);
        for (var y = MathF.Ceiling(from.Y / step) * step; y < to.Y; y += step)
            draw.AddLine(new Vector2(origin.X, toScreen(new Vector2(0, y)).Y), new Vector2(origin.X + size.X, toScreen(new Vector2(0, y)).Y), color);
        draw.AddText(origin + new Vector2(8, 6), Ui.Color(Ui.Dim), "这张地图没有画面，按位置也能传送");
    }

    // 进了新地图，或者走进了另一层，就换成对应的那张
    private void PickMap()
    {
        if (_territory != clientState.TerritoryType)
        {
            _territory = clientState.TerritoryType;
            _gameMap = 0;
            _maps = [.. data.GetExcelSheet<Map>().Where(m => m.TerritoryType.RowId == _territory && m.SizeFactor > 0 && data.FileExists(TexturePath(m))).OrderBy(m => m.MapIndex)];
            // 任务副本借用别人的地图时，地图登记在原主名下
            if (_maps.Length == 0 && data.GetExcelSheet<Lumina.Excel.Sheets.TerritoryType>().GetRowOrDefault(_territory)?.Map.ValueNullable is { SizeFactor: > 0 } own && data.FileExists(TexturePath(own)))
                _maps = [own];
            _shown = _maps.Length > 0 ? 0 : -1;
            _zoom = 0;
            _follow = true;
        }
        if (_gameMap == clientState.MapId) return;
        _gameMap = clientState.MapId;
        if (!_follow || MapIndexOf(_gameMap) is not (>= 0 and var index) || index == _shown) return;
        _shown = index;
        _zoom = 0;
    }

    private int MapIndexOf(uint id)
    {
        var index = Array.FindIndex(_maps, m => m.RowId == id);
        return index < 0 && _maps.Length > 0 ? 0 : index;
    }

    private string MapName(int index)
    {
        var map = _maps[index];
        var sub = map.PlaceNameSub.ValueNullable?.Name.ToString();
        return string.IsNullOrEmpty(sub) ? map.PlaceName.ValueNullable?.Name.ToString() ?? "" : sub;
    }

    // Id 形如 f1t1/00
    public static string TexturePath(Map map)
    {
        var id = map.Id.ToString();
        return id.Length == 0 ? "" : $"ui/map/{id}/{id.Replace("/", "")}_m.tex";
    }
}
