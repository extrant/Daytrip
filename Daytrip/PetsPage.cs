using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace Daytrip;

/// <summary>宠物：点图标叫到身边，再点动作让它做。</summary>
internal sealed class PetsPage(OfflineSession session, Pets pets, Photos photos)
{
    private const float RowHeight = 56, FieldHeight = 40, IconSize = 52, CellWidth = 84, CellHeight = IconSize + 26;

    private string _search = "";

    public void Draw()
    {
        if (session.Phase != Phase.InWorld) { ImGui.TextDisabled("进入地图后可用"); return; }
        var room = ImGui.GetContentRegionAvail();
        var top = (RowHeight + FieldHeight + 20) * Ui.Scale;
        DrawCurrent(room.X);
        ImGui.SetCursorPos(new Vector2(0, (RowHeight + 8) * Ui.Scale));
        DrawSearch(room.X);
        Ui.Area("pets", new Vector2(0, top), new Vector2(room.X, room.Y - top), DrawAll, true);
    }

    private void DrawCurrent(float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, RowHeight * Ui.Scale);
        Ui.Fill(at, size, Ui.Raised, 10);
        var pad = 10 * Ui.Scale;
        if (pets.Out is not { } pet)
        {
            using (Ui.Body()) Ui.Text(at + new Vector2(pad * 1.5f, (size.Y - ImGui.GetTextLineHeight()) / 2), Ui.Dim, "点下面的图标，把宠物叫到身边");
            return;
        }
        var icon = new Vector2(38) * Ui.Scale;
        var iconAt = at + new Vector2(pad, (size.Y - icon.Y) / 2);
        if (photos.Icon(pet.Icon, true) is { } image) ImGui.GetWindowDrawList().AddImage(image.Handle, iconAt, iconAt + icon);
        var button = new Vector2(68, 34) * Ui.Scale;
        var gap = 6 * Ui.Scale;
        var x = width - pad - (button.X + gap) * (pet.Actions.Length + 2) + gap;
        using (Ui.Body()) Ui.Text(new Vector2(iconAt.X + icon.X + pad, at.Y + (size.Y - ImGui.GetTextLineHeight()) / 2), Ui.Ink, Ui.Fit(pet.Name, at.X + x - iconAt.X - icon.X - pad * 2));
        ImGui.SetCursorScreenPos(at + new Vector2(x, (size.Y - button.Y) / 2));
        DrawActions(pet, button, gap, Ui.Track);
        ImGui.SameLine(0, gap);
        using (Ui.Small()) if (Ui.Button("away", "收起来", button, Ui.Clear, Ui.Soft, 17)) pets.Call(null);
    }

    /// <summary>几个动作按钮，加上重复播。GPose 里的小条也用它。</summary>
    public void DrawActions(Pet pet, Vector2 button, float gap, Vector4 back)
    {
        using var _ = Ui.Small();
        for (var i = 0; i < pet.Actions.Length; i++)
        {
            if (Ui.Button($"action{i}", $"动作 {i + 1}", button, back, Ui.Ink, 17)) pets.Play(pet.Actions[i]);
            Ui.Tip($"{pet.Name}的小动作");
            ImGui.SameLine(0, gap);
        }
        if (Ui.Button("repeat", "重复", button, pets.Repeat ? Ui.Accent : back, pets.Repeat ? Ui.OnAccent : Ui.Ink, 17)) pets.Repeat = !pets.Repeat;
        Ui.Tip("做完了接着做，方便等镜头");
    }

    private void DrawSearch(float width)
    {
        using var _ = Ui.Body();
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(38 * Ui.Scale, (FieldHeight * Ui.Scale - ImGui.GetFontSize()) / 2));
        var at = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(width);
        ImGui.InputTextWithHint("##pet", "搜宠物的名字", ref _search, 32);
        Ui.Glyph(FontAwesomeIcon.Search, at + new Vector2(20, FieldHeight / 2) * Ui.Scale, 14, Ui.Dim);
        ImGui.PopStyleVar();
    }

    private void DrawAll()
    {
        if (pets.All.Count == 0) { ImGui.TextDisabled("正在读宠物列表……"); return; }
        var found = _search.Trim() is { Length: > 0 } text ? pets.All.Where(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray() : pets.All;
        if (found.Count == 0) { ImGui.TextDisabled("没有这个名字的宠物。"); return; }
        Cards.Grid(found.Count, CellWidth, CellHeight, (i, width) => DrawPet(found[i], width));
    }

    private void DrawPet(Pet pet, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, CellHeight * Ui.Scale);
        var on = pets.Out == pet;
        if (Ui.Hit("pet", size, out var hovered)) pets.Call(on ? null : pet);
        if (on || hovered) Ui.Fill(at, size, on ? Ui.Track : Ui.Raised, 8);
        var icon = new Vector2(IconSize - 8) * Ui.Scale;
        var iconAt = at + new Vector2((width - icon.X) / 2, 4 * Ui.Scale);
        if (photos.Icon(pet.Icon, true) is { } image) ImGui.GetWindowDrawList().AddImage(image.Handle, iconAt, iconAt + icon);
        using (Ui.Small()) Ui.TextIn(at + new Vector2(0, (IconSize - 2) * Ui.Scale), new Vector2(width, 24 * Ui.Scale), on ? Ui.Accent : Ui.Soft, Ui.Fit(pet.Name, width - 6 * Ui.Scale));
        if (hovered) Ui.ShowTip(on ? $"{pet.Name}\n再点一下收起来" : $"{pet.Name}\n会 {pet.Actions.Length} 个小动作");
    }
}
