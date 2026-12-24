using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>取景点：自己存的，加上探索笔记里自带照片的风景点。点照片就去。</summary>
internal sealed class SpotsPage(OfflineSession session, Travel travel, Places places, Photos photos, Shots shots, Settings settings, IClientState clientState)
{
    private const int MaxName = 40;
    private const float MinWidth = 122, PhotoHeight = 80, CardHeight = PhotoHeight + 47;
    private static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(4);

    private Spot? _renaming;
    private string _newName = "";
    private bool _focusRename;
    private Spot? _deleting;
    private long _deleteAsked;
    private bool _onlyHere;

    public void Draw() => Ui.Area("spots", Vector2.Zero, ImGui.GetContentRegionAvail(), DrawAll, true);

    private void DrawAll()
    {
        var canSave = session.Phase == Phase.InWorld;
        Heading("我存的");
        if (!canSave && settings.Spots.Count == 0) ImGui.TextDisabled("还没有存过取景点。");
        var spots = settings.Spots.ToArray();
        var first = canSave ? 1 : 0;        // 第一格是「存下这里」
        Cards.Grid(spots.Length + first, MinWidth, CardHeight, (i, width) =>
        {
            if (i < first) DrawSave(width);
            else DrawMine(spots[i - first], width);
        });

        var here = canSave ? places.Vistas.Where(v => v.Place.Territory == clientState.TerritoryType).ToArray() : [];
        var y = ImGui.GetCursorPosY();
        Heading("探索笔记里的风景点");
        if (here.Length > 0)
        {
            var size = new Vector2(120, 28) * Ui.Scale;
            ImGui.SetCursorPos(new Vector2(ImGui.GetWindowContentRegionMax().X - size.X - 4 * Ui.Scale, y - 4 * Ui.Scale));
            using (Ui.Small()) if (Ui.Chip("onlyHere", $"只看这里 {here.Length}", _onlyHere, size, 14)) _onlyHere = !_onlyHere;
            ImGui.SetCursorPosY(y + 30 * Ui.Scale);
        }
        // 这张地图的排在最前面
        var vistas = here.Length > 0 && _onlyHere ? here : [.. here, .. places.Vistas.Except(here)];
        Cards.Grid(vistas.Length, MinWidth, CardHeight, (i, width) => DrawVista(vistas[i], width));
    }

    private static void Heading(string text)
    {
        var y = ImGui.GetCursorPosY();
        using (Ui.Body()) ImGui.TextUnformatted(text);
        ImGui.SetCursorPosY(y + 30 * Ui.Scale);
    }

    private void DrawSave(float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, PhotoHeight * Ui.Scale);
        if (Ui.Hit("save", size, out var hovered)) Save();
        Ui.Fill(at, size, hovered ? Ui.Lit(Ui.Accent) : Ui.Accent, 8);
        Ui.Glyph(FontAwesomeIcon.Plus, at + size / 2 - new Vector2(0, 12 * Ui.Scale), 18, Ui.OnAccent);
        using (Ui.Body()) Ui.TextIn(at + new Vector2(0, 28 * Ui.Scale), size with { Y = size.Y - 28 * Ui.Scale }, Ui.OnAccent, "存下这里");
        if (hovered) Ui.ShowTip("连同角色朝向和镜头一起存，并拍一张小图");
    }

    private void DrawMine(Spot spot, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var place = places.Find(spot.Territory);
        var clicked = Cards.Photo(photos.Of(spot, place), new Vector2(width, PhotoHeight * Ui.Scale), false, out var hovered);
        var asked = _deleting == spot && Stopwatch.GetElapsedTime(_deleteAsked) < ConfirmTime;
        var onDelete = (hovered || asked) && Cards.Corner(at, width, 0, FontAwesomeIcon.TrashAlt, asked ? Ui.Warning : Ui.Ink, hovered);
        var onRename = hovered && Cards.Corner(at, width, 1, FontAwesomeIcon.Pen, Ui.Ink, hovered);
        if (hovered) Ui.ShowTip(onDelete ? asked ? "再点一次就删掉" : "删除" : onRename ? "改名" : $"{spot.Name}\n点一下就去");
        if (clicked)
        {
            if (onRename) (_renaming, _newName, _focusRename) = (spot, spot.Name, true);
            else if (!onDelete) session.GoTo(spot);
            else if (asked) Delete(spot);
            else (_deleting, _deleteAsked) = (spot, Stopwatch.GetTimestamp());
        }
        var caption = at + new Vector2(0, (PhotoHeight + 5) * Ui.Scale);
        if (_renaming == spot) DrawRename(spot, caption, width);
        else Cards.Caption(caption, width, spot.Name, place?.Name ?? "");
    }

    private void DrawRename(Spot spot, Vector2 at, float width)
    {
        ImGui.SetCursorScreenPos(at);
        ImGui.SetNextItemWidth(width);
        if (_focusRename) { ImGui.SetKeyboardFocusHere(); _focusRename = false; }
        using (Ui.Small()) ImGui.InputText("##rename", ref _newName, MaxName);
        if (!ImGui.IsItemDeactivated()) return;
        if (ImGui.IsItemDeactivatedAfterEdit() && _newName.Trim() is { Length: > 0 } name) { spot.Name = name; settings.Save(); }
        _renaming = null;
    }

    private void DrawVista(Vista vista, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        if (Cards.Photo(photos.Of(vista), new Vector2(width, PhotoHeight * Ui.Scale), false, out var hovered)) session.GoTo(vista.Spot);
        if (hovered) Ui.ShowTip($"{vista.Name}\n{vista.Place.Name}\n点一下就去");
        Cards.Caption(at + new Vector2(0, (PhotoHeight + 5) * Ui.Scale), width, vista.Name, vista.Place.Name);
    }

    private void Save()
    {
        if (travel.Capture(Suggest(), clientState.TerritoryType) is not { } spot) return;
        settings.Spots.Insert(0, spot);
        settings.Save();
        shots.Take(spot);
    }

    private void Delete(Spot spot)
    {
        settings.Spots.Remove(spot);
        settings.Save();
        shots.Delete(spot);
        _deleting = null;
    }

    // 地名加序号，不用起名也能分清
    private string Suggest()
    {
        var place = places.Find(clientState.TerritoryType)?.Name ?? "取景点";
        for (var i = 1; ; i++)
            if (settings.Spots.All(s => s.Name != $"{place} {i}")) return $"{place} {i}";
    }
}
