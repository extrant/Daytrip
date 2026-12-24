using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>地点：左边分类，右边是照片，点一下就去。</summary>
internal sealed class PlacesPage(OfflineSession session, Places places, Photos photos, Settings settings, IClientState clientState)
{
    private const int All = -1, Favorites = -2, Recent = -3, AllExpansions = -1;
    private const float FieldHeight = 38, CategoryWidth = 128, CategoryHeight = 28, PhotoHeight = 80, CardHeight = PhotoHeight + 27;

    private string _search = "";
    private int _category;
    private int _expansion = AllExpansions;
    private bool _showDuplicates;
    private bool _toTop;
    private Place[] _matching = [];
    private Place[] _shown = [];
    private readonly int[] _counts = new int[Places.Categories.Length];
    private (string Search, int Expansion, bool Duplicates, int Loaded) _matchedFor = ("", -9, false, 0);

    public void Draw()
    {
        if (places.Loading) { ImGui.TextDisabled("正在读取地图列表……"); return; }
        if (places.Error is { } error) { ImGui.TextColored(Ui.Warning, $"地图列表读不出来：{error}"); return; }
        var room = ImGui.GetContentRegionAvail();
        DrawSearch(room.X);
        Filter();

        var top = (FieldHeight + 14) * Ui.Scale;
        var side = CategoryWidth * Ui.Scale;
        Ui.Area("categories", new Vector2(0, top), new Vector2(side, room.Y - top), DrawCategories, true, false);
        Ui.Area("places", new Vector2(side + 12 * Ui.Scale, top), new Vector2(room.X - side - 12 * Ui.Scale, room.Y - top), DrawPlaces, true);
    }

    private void DrawSearch(float room)
    {
        using var _ = Ui.Body();
        var combo = 150 * Ui.Scale;
        var gap = 10 * Ui.Scale;
        var pad = (FieldHeight * Ui.Scale - ImGui.GetFontSize()) / 2;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(38 * Ui.Scale, pad));
        var at = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(room - combo - gap);
        ImGui.InputTextWithHint("##search", "搜地名、副本名或地图编号", ref _search, 64);
        Ui.Glyph(FontAwesomeIcon.Search, at + new Vector2(20, FieldHeight / 2) * Ui.Scale, 14, Ui.Dim);
        ImGui.PopStyleVar();

        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(12 * Ui.Scale, pad));
        ImGui.SameLine(0, gap);
        ImGui.SetNextItemWidth(combo);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10) * Ui.Scale);
        if (ImGui.BeginCombo("##expansion", _expansion == AllExpansions ? "全部版本" : places.ExpansionNames[_expansion], ImGuiComboFlags.HeightLargest))
        {
            if (ImGui.Selectable("全部版本", _expansion == AllExpansions)) _expansion = AllExpansions;
            for (var i = 0; i < places.ExpansionNames.Length; i++)
                if (ImGui.Selectable($"{places.ExpansionNames[i]}##{i}", _expansion == i)) _expansion = i;
            ImGui.Separator();
            // 任务和剧情会借用同一张地图，场景基本一样，默认只列一个
            if (ImGui.Selectable(_showDuplicates ? "收起重复的场景" : "列出重复的场景")) _showDuplicates = !_showDuplicates;
            ImGui.EndCombo();
        }
        ImGui.PopStyleVar(2);
    }

    private void DrawCategories()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        using (Ui.Small())
        {
            Category("收藏", Favorites, settings.Favorites.Count);
            Category("最近去过", Recent, settings.Recent.Count);
            Category("全部", All, _matching.Length);
            for (var i = 0; i < Places.Categories.Length; i++) Category(Places.Categories[i], i, _counts[i]);
        }
        ImGui.PopStyleVar();
    }

    private void Category(string name, int id, int count)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(Ui.Room, CategoryHeight * Ui.Scale);
        if (Ui.Hit($"category{id}", size, out var hovered)) { _category = id; _toTop = true; Show(); }
        var on = _category == id;
        if (on || hovered) Ui.Fill(at, size, on ? Ui.Line : Ui.Raised, 6);
        var color = on ? Ui.Ink : count == 0 ? Ui.Dim with { W = 0.6f } : Ui.Dim;
        var y = (size.Y - ImGui.GetTextLineHeight()) / 2;
        Ui.Text(at + new Vector2(10 * Ui.Scale, y), color, name);
        var number = count.ToString();
        Ui.Text(at + new Vector2(size.X - 10 * Ui.Scale - ImGui.CalcTextSize(number).X, y), color, number);
    }

    private void DrawPlaces()
    {
        if (_toTop) { ImGui.SetScrollY(0); _toTop = false; }
        if (_shown.Length == 0)
        {
            ImGui.PushTextWrapPos();
            ImGui.TextDisabled(_category switch
            {
                Favorites when settings.Favorites.Count == 0 => "点照片右上角的星星，就会收藏到这里。",
                Recent when settings.Recent.Count == 0 => "去过的地图会出现在这里。",
                _ => "没有符合的地图。",
            });
            ImGui.PopTextWrapPos();
            return;
        }
        var shown = _shown;                 // 点星星会改列表，这一帧还按原来的画
        Cards.Grid(shown.Length, 122, CardHeight, (i, width) => DrawPlace(shown[i], width));
    }

    private void DrawPlace(Place place, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var here = session.Touched && place.Territory == clientState.TerritoryType;
        var clicked = Cards.Photo(photos.Of(place), new Vector2(width, PhotoHeight * Ui.Scale), here, out var hovered);
        var starred = settings.Favorites.Contains(place.Territory);
        var onStar = (starred || hovered) && Cards.Corner(at, width, 0, FontAwesomeIcon.Star, starred ? Ui.Accent : Ui.Ink, hovered);
        Cards.Caption(at + new Vector2(0, (PhotoHeight + 5) * Ui.Scale), width, place.Name);
        if (hovered)
        {
            var detail = string.Join(" · ", new[] { place.Detail, places.ExpansionNames.ElementAtOrDefault((int)place.Expansion), $"编号 {place.Territory}" }.Where(s => !string.IsNullOrEmpty(s)));
            Ui.ShowTip(onStar ? starred ? "取消收藏" : "收藏" : $"{place.Name}\n{detail}\n{(here ? "你在这里，点一下回到入口" : "点一下就去")}");
        }
        if (!clicked) return;
        if (!onStar) { session.GoTo(place); return; }
        settings.ToggleFavorite(place.Territory);
        if (_category == Favorites) Show();
    }

    // 条件没变就用上次的结果
    private void Filter()
    {
        var key = (_search, _expansion, _showDuplicates, places.All.Count);
        if (key == _matchedFor) { if (_category == Recent) Show(); return; }
        var searched = _search != _matchedFor.Search;
        _matchedFor = key;
        _toTop = true;
        var words = Words();
        _matching = [.. places.All.Where(p => (_showDuplicates || !p.Duplicate) && (_expansion == AllExpansions || p.Expansion == _expansion) && Matches(p, words))];
        Array.Clear(_counts);
        foreach (var p in _matching) _counts[p.Category]++;
        Show();
        // 开始搜索时，当前分类里没有就看全部
        if (searched && words.Length > 0 && _shown.Length == 0) { _category = All; Show(); }
    }

    private void Show() => _shown = _category switch
    {
        All => _matching,
        Favorites => Pick(settings.Favorites),
        Recent => Pick(settings.Recent),
        _ => [.. _matching.Where(p => p.Category == _category)],
    };

    // 收藏和最近按自己的顺序排，也不管是不是重复场景
    private Place[] Pick(List<uint> ids)
    {
        var words = Words();
        return [.. ids.Select(places.Find).OfType<Place>().Where(p => Matches(p, words))];
    }

    private string[] Words() => _search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    private static bool Matches(Place place, string[] words) => words.All(w => place.SearchText.Contains(w, StringComparison.OrdinalIgnoreCase));
}
