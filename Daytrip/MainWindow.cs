using System.Diagnostics;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>
/// 唯一的主窗口，按现在在做什么换样子：标题界面是一张小卡片，走动时是相册一样的完整窗口，GPose 里（或者自己收起来时）缩成一条。
/// 「走位」「氛围」「场景」不看照片，窗口按内容收矮，少挡画面。
/// 每种样子各有各的窗口编号，大小互不影响；位置跟着走，看起来就是同一个窗口。
/// </summary>
internal sealed class MainWindow : Window
{
    private enum Look { Card, Full, Panel, Strip }
    private enum Tab { Places, Map, Spots, Move, Sky, Scene, Pets }

    private const ImGuiWindowFlags Bare = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
    private const float CardWidth = 360, CardPhoto = 140, StripHeight = 48;
    private const float Hero = 92, Tabs = 42, Footer = 62, Margin = 20, PageTop = 14, MessageHeight = 34, MessageRoom = MessageHeight + 14, Rounding = 14;
    private static readonly Vector2 FullSize = new(580, 560), FullMinimum = new(560, 440), FullMaximum = new(1200, 1200);
    private static readonly TimeSpan ConfirmTime = TimeSpan.FromSeconds(4);
    private static readonly (Tab Tab, string Name)[] AllTabs = [(Tab.Places, "地点"), (Tab.Map, "地图"), (Tab.Spots, "取景点"), (Tab.Move, "走位"), (Tab.Sky, "氛围"), (Tab.Scene, "场景"), (Tab.Pets, "宠物")];
    private static readonly (Tab Tab, string Name)[] TitleTabs = [(Tab.Places, "地点"), (Tab.Spots, "取景点")];

    private readonly OfflineSession _session;
    private readonly Places _places;
    private readonly Photos _photos;
    private readonly NetworkGuard _guard;
    private readonly Travel _travel;
    private readonly IClientState _clientState;
    private readonly PlacesPage _placesPage;
    private readonly MapPage _mapPage;
    private readonly SpotsPage _spotsPage;
    private readonly MovePage _movePage;
    private readonly SkyPage _skyPage;
    private readonly ScenePage _scenePage;
    private readonly PetsPage _petsPage;
    private readonly Pets _pets;
    private readonly MapWindow _mapWindow;

    private Look _look;
    private Tab _tab;
    private bool _browsing;                 // 在标题界面点了「选别的地图」
    private bool _small;                    // 走动时自己收成了小条
    private float _width = FullSize.X;      // 照片页面有多宽，矮的页面跟它一样宽
    private Vector2 _at = new(60, 60);
    private bool _moveHere;                 // 刚换样子，新窗口要放到旧窗口的位置
    private long _closeAsked;

    public MainWindow(OfflineSession session, Places places, Photos photos, NetworkGuard guard, Travel travel, IClientState clientState, Pets pets,
        PlacesPage placesPage, MapPage mapPage, SpotsPage spotsPage, MovePage movePage, SkyPage skyPage, ScenePage scenePage, PetsPage petsPage, MapWindow mapWindow) : base("一日游")
    {
        (_session, _places, _photos, _guard, _travel, _clientState) = (session, places, photos, guard, travel, clientState);
        (_placesPage, _mapPage, _spotsPage, _movePage, _skyPage, _mapWindow) = (placesPage, mapPage, spotsPage, movePage, skyPage, mapWindow);
        (_scenePage, _petsPage, _pets) = (scenePage, petsPage, pets);
        RespectCloseHotkey = false;
        ShowCloseButton = false;
        _look = Wanted();
    }

    // 正常登录、选角色、在游戏里时什么都不显示
    public override bool DrawConditions() => _session.Touched || _session.AtTitle;

    public override void PreDraw()
    {
        Ui.Measure();
        if (_session.Phase != Phase.Title) _browsing = false;
        if (_session.Phase != Phase.InWorld) _small = false;
        if (Wanted() is var wanted && wanted != _look)
        {
            _look = wanted;
            _moveHere = true;
        }
        Dress();
        Ui.PushTheme(_look == Look.Strip ? StripHeight / 2 : Rounding, _look == Look.Strip ? 0.94f : 1);
    }

    public override void PostDraw() => Ui.PopTheme();

    private Look Wanted() => _session.Phase switch
    {
        Phase.Title => _browsing ? Look.Full : Look.Card,
        Phase.EnteringGPose or Phase.InGPose => Look.Strip,
        Phase.InWorld => _small ? Look.Strip : _tab is Tab.Move or Tab.Sky or Tab.Scene ? Look.Panel : Look.Full,
        Phase.Failed => _session.CanRetry ? Look.Full : Look.Card,
        // 换地图时保持原样，免得窗口来回跳；从标题界面进来的保持小卡片
        _ => _session.CanRetry && _look is Look.Full or Look.Panel ? _look : Look.Card,
    };

    private void Dress()
    {
        WindowName = $"一日游###DaytripCompact{_look}";
        Flags = _look switch { Look.Full => Bare, Look.Panel => Bare | ImGuiWindowFlags.NoResize, _ => Bare | ImGuiWindowFlags.AlwaysAutoResize };
        Size = _look switch { Look.Full => FullSize * Ui.WindowScale, Look.Panel => new Vector2(_width, PanelHeight()) * Ui.WindowScale, _ => null };
        SizeCondition = _look == Look.Panel ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
        SizeConstraints = _look == Look.Full ? new WindowSizeConstraints { MinimumSize = FullMinimum * Ui.WindowScale, MaximumSize = FullMaximum * Ui.WindowScale } : null;
        Position = _at;
        PositionCondition = _moveHere ? ImGuiCond.Always : ImGuiCond.FirstUseEver;
    }

    private float PanelHeight()
    {
        var page = _tab switch { Tab.Move => _movePage.Height, Tab.Scene => _scenePage.Height, _ => _skyPage.Height };
        // 第一次打开还没量过，先给个差不多的高度
        var height = Hero + Tabs + PageTop + (page > 0 ? page / Ui.Scale : 340) + Footer + (Message() is null ? 0 : MessageRoom);
        return MathF.Min(height, ImGui.GetMainViewport().Size.Y / Ui.Scale);
    }

    public override void Draw()
    {
        _moveHere = false;
        var viewport = ImGui.GetMainViewport();
        var at = ImGui.GetWindowPos() - viewport.Pos;
        // 从小条变回完整窗口时，靠边的要挪进屏幕
        var inside = Vector2.Max(Vector2.Zero, Vector2.Min(at, viewport.Size - ImGui.GetWindowSize()));
        if (_look is Look.Full or Look.Panel && inside != at && !ImGui.IsMouseDown(ImGuiMouseButton.Left) && ImGui.GetWindowSize().X < viewport.Size.X) ImGui.SetWindowPos(viewport.Pos + inside);
        _at = at;
        if (_look == Look.Full) _width = ImGui.GetWindowSize().X / Ui.Scale;

        switch (_look)
        {
            case Look.Card: DrawCard(); break;
            case Look.Strip: DrawStrip(); break;
            default: DrawFull(); break;
        }
    }

    private Place? Here => _places.Find(_clientState.TerritoryType);

    private void DrawCard()
    {
        var title = _session.Phase == Phase.Title;
        var origin = ImGui.GetWindowPos();
        var photo = new Vector2(CardWidth, CardPhoto) * Ui.Scale;
        ImGui.Dummy(photo with { Y = 0 });
        Ui.Photo(_photos.Of(title ? _places.Find(Stage.StartTerritory) : _session.Heading, true), origin, photo, Rounding, ImDrawFlags.RoundCornersTop);
        // 还没动过游戏时可以关掉，之后要靠它关游戏
        if (!_session.Touched && CornerButton("dismiss", FontAwesomeIcon.Times, photo.X, "收起来，下次到标题界面再出现")) IsOpen = false;

        var margin = Margin * Ui.Scale;
        var width = photo.X - margin * 2;
        ImGui.SetCursorPos(new Vector2(margin, photo.Y + 18 * Ui.Scale));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(margin + width);
        var failed = _session.Phase == Phase.Failed;
        using (Ui.Title()) ImGui.TextUnformatted(title ? "一日游" : failed ? "没有成功" : "正在出发");
        using (Ui.Body())
        {
            if (title) DrawStart(width);
            else
            {
                if (failed) ImGui.TextColored(Ui.Warning, _session.Problem ?? "没有成功。");
                ImGui.TextUnformatted(failed ? "请关闭游戏再试。" : $"去 {_session.Heading?.Name ?? "离线世界"}，大约 10 秒，画面会黑一下。");
                ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
                DrawStatus(new Vector2(ImGui.GetCursorPosX(), ImGui.GetCursorPosY()));
            }
        }
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.Dummy(new Vector2(1, 14 * Ui.Scale));
    }

    private void DrawStart(float width)
    {
        var why = _session.WhyNotReady() ?? (_places.Error is { } broken ? $"地图列表读不出来：{broken}" : null);
        ImGui.PushStyleColor(ImGuiCol.Text, Ui.Soft);
        ImGui.TextUnformatted(why ?? "不登录、不耗点卡，直接进游戏世界。全程断网，拍完要重启游戏才能登录。");
        ImGui.PopStyleColor();
        if (_session.Problem is { } problem) ImGui.TextColored(Ui.Warning, problem);
        ImGui.Dummy(new Vector2(0, 2) * Ui.Scale);
        ImGui.BeginDisabled(!_session.CanTravel || _places.Loading);
        if (Ui.Primary("start", "从格里达尼亚开始", new Vector2(width, 48 * Ui.Scale))) _session.Begin();
        if (Ui.Plain("choose", "选别的地图", new Vector2(width, 44 * Ui.Scale), 22)) (_browsing, _tab) = (true, Tab.Places);
        ImGui.EndDisabled();
    }

    private void DrawStrip()
    {
        using var _ = Ui.Body();
        var origin = ImGui.GetWindowPos();
        var inGPose = _session.Phase != Phase.InWorld;
        var name = _guard.Active ? Here?.Name ?? "一日游" : "断网没有生效，请关闭游戏";
        var height = StripHeight * Ui.Scale;
        var edge = 6 * Ui.Scale;
        var x = 22 * Ui.Scale;
        var text = ImGui.CalcTextSize(name);
        Ui.Text(origin + new Vector2(x, (height - text.Y) / 2), _guard.Active ? Ui.Ink : Ui.Warning, name);
        x += text.X + 16 * Ui.Scale;
        // 拍照时宠物的动作要在这里点，完整窗口这时是收起来的
        if (_session.Phase == Phase.InGPose && _pets.Out is { } pet)
        {
            var action = new Vector2(64, 36) * Ui.Scale;
            ImGui.SetCursorPos(new Vector2(x, edge));
            _petsPage.DrawActions(pet, action, edge, Ui.Raised);
            x += (action.X + edge) * (pet.Actions.Length + 1) + edge;
        }
        var button = new Vector2(inGPose ? 116 : 76, 36) * Ui.Scale;
        ImGui.SetCursorPos(new Vector2(x, edge));
        ImGui.BeginDisabled(_session.Phase is not (Phase.InGPose or Phase.InWorld));
        if (Ui.Button("strip", inGPose ? "退出 GPose" : "展开", button, Ui.Track, Ui.Ink, 20))
        {
            if (inGPose) _session.ExitGPose();
            else _small = false;
        }
        if (inGPose) Ui.Tip("回到走动，可以换地方。GPose 里加的角色和姿势会清掉");
        x += button.X;
        if (!inGPose)
        {
            x += edge;
            ImGui.SetCursorPos(new Vector2(x, edge));
            button.X = 140 * Ui.Scale;
            if (Ui.Primary("gpose", "进入 GPose", button)) _session.EnterGPose();
            x += button.X;
        }
        ImGui.EndDisabled();
        ImGui.SetCursorPos(Vector2.Zero);
        ImGui.Dummy(new Vector2(x + edge, height));
    }

    private void DrawFull()
    {
        var size = ImGui.GetWindowSize();
        var title = _session.Phase == Phase.Title;
        var tabs = title ? TitleTabs : AllTabs;
        if (tabs.All(t => t.Tab != _tab)) _tab = Tab.Places;
        DrawHero(size.X, title);
        DrawTabs(size.X, tabs);

        var margin = Margin * Ui.Scale;
        var top = (Hero + Tabs + PageTop) * Ui.Scale;
        var bottom = Footer * Ui.Scale;
        if (Message() is { } message)
        {
            var bar = new Vector2(size.X - margin * 2, MessageHeight * Ui.Scale);
            bottom += MessageRoom * Ui.Scale;
            var at = ImGui.GetWindowPos() + new Vector2(margin, size.Y - bottom + 8 * Ui.Scale);
            using (Ui.Small())
            {
                Ui.Fill(at, bar, Ui.Raised, 8);
                Ui.Text(at + new Vector2(12 * Ui.Scale, (bar.Y - ImGui.GetTextLineHeight()) / 2), Ui.Warning, Ui.Fit(message, bar.X - 24 * Ui.Scale));
            }
        }
        Ui.Area($"page{_tab}", new Vector2(margin, top), new Vector2(size.X - margin * 2, size.Y - top - bottom), DrawPage);
        DrawFooter(size, title);
    }

    private void DrawHero(float width, bool title)
    {
        var origin = ImGui.GetWindowPos();
        var size = new Vector2(width, Hero * Ui.Scale);
        var place = title ? null : _session.Busy ? _session.Heading : Here;
        Ui.Photo(_photos.Of(title ? _places.Find(Stage.StartTerritory) : place, true), origin, size, Rounding, ImDrawFlags.RoundCornersTop);
        var (clear, solid) = (Ui.Color(Ui.Panel with { W = 0 }), Ui.Color(Ui.Panel));
        ImGui.GetWindowDrawList().AddRectFilledMultiColor(origin, origin + size + new Vector2(0, 1), clear, clear, solid, solid);

        var margin = Margin * Ui.Scale;
        var light = title || _session.Phase != Phase.InWorld ? "" : _skyPage.Summary();
        float lightWidth;
        using (Ui.Small())
        {
            var text = ImGui.CalcTextSize(light);
            lightWidth = text.X;
            Ui.Text(origin + new Vector2(width - margin - text.X, size.Y - 16 * Ui.Scale - text.Y), Ui.Ink, light);
        }
        using (Ui.Title())
        {
            var name = Ui.Fit(title ? "想去哪里拍？" : place?.Name ?? "一日游", width - margin * 2 - lightWidth - 16 * Ui.Scale);
            var at = origin + new Vector2(margin, size.Y - 11 * Ui.Scale - ImGui.GetTextLineHeight());
            // 照片有亮有暗，字底下垫一层影子
            Ui.Text(at + new Vector2(0, 1.5f * Ui.Scale), Ui.Panel with { W = 0.8f }, name);
            Ui.Text(at, Ui.Ink, name);
        }
        if (_session.Phase == Phase.InWorld && CornerButton("shrink", FontAwesomeIcon.Minus, width, "缩成小条")) _small = true;
    }

    private static bool CornerButton(string id, FontAwesomeIcon icon, float width, string tip)
    {
        var size = new Vector2(32) * Ui.Scale;
        ImGui.SetCursorPos(new Vector2(width - size.X - 10 * Ui.Scale, 10 * Ui.Scale));
        var clicked = Ui.Button(id, "", size, Ui.Panel with { W = 0.65f }, Ui.Ink, 16, icon);
        Ui.Tip(tip);
        return clicked;
    }

    private void DrawTabs(float width, (Tab Tab, string Name)[] tabs)
    {
        using var _ = Ui.Body();
        var side = 16 * Ui.Scale;
        var size = new Vector2(tabs.Length == AllTabs.Length ? (width - side * 2) / tabs.Length : 110 * Ui.Scale, Tabs * Ui.Scale);
        var start = new Vector2(side, Hero * Ui.Scale);
        for (var i = 0; i < tabs.Length; i++)
        {
            ImGui.SetCursorPos(start + new Vector2(size.X * i, 0));
            var at = ImGui.GetCursorScreenPos();
            if (Ui.Hit($"tab{i}", size, out var hovered)) _tab = tabs[i].Tab;
            var on = _tab == tabs[i].Tab;
            Ui.TextIn(at, size, on || hovered ? Ui.Ink : Ui.Dim, tabs[i].Name);
            if (on) Ui.Fill(at + new Vector2(0, size.Y - 3 * Ui.Scale), size with { Y = 3 * Ui.Scale }, Ui.Accent, 1.5f);
        }
        var line = ImGui.GetWindowPos() + new Vector2(0, start.Y + size.Y);
        ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(width, 0), Ui.Color(Ui.Line));
    }

    private void DrawPage()
    {
        using var _ = Ui.Body();
        switch (_tab)
        {
            case Tab.Places: _placesPage.Draw(); break;
            case Tab.Map: DrawMap(); break;
            case Tab.Spots: _spotsPage.Draw(); break;
            case Tab.Move: _movePage.Draw(); break;
            case Tab.Scene: _scenePage.Draw(); break;
            case Tab.Pets: _petsPage.Draw(); break;
            default: _skyPage.Draw(); break;
        }
    }

    private void DrawMap()
    {
        if (!_mapWindow.IsOpen) { Ui.Area("map", Vector2.Zero, ImGui.GetContentRegionAvail() - new Vector2(0, 16 * Ui.Scale), () => _mapPage.Draw(() => _mapWindow.Detach(true))); return; }
        ImGui.TextDisabled("地图在单独的窗口里。");
        if (Ui.Plain("attach", "收回来", new Vector2(110, 38) * Ui.Scale)) _mapWindow.Detach(false);
    }

    private void DrawFooter(Vector2 window, bool title)
    {
        using var _ = Ui.Body();
        var margin = Margin * Ui.Scale;
        var top = window.Y - Footer * Ui.Scale;
        var line = ImGui.GetWindowPos() + new Vector2(0, top);
        ImGui.GetWindowDrawList().AddLine(line, line + new Vector2(window.X, 0), Ui.Color(Ui.Line));
        var middle = top + Footer / 2 * Ui.Scale;
        if (title)
        {
            var back = new Vector2(96, 44) * Ui.Scale;
            ImGui.SetCursorPos(new Vector2(margin, middle - back.Y / 2));
            if (Ui.Plain("back", "返回", back, 22)) _browsing = false;
            const string note = "点一张照片就出发。全程断网，拍完要重启游戏。";
            using (Ui.Small()) Ui.Text(ImGui.GetWindowPos() + new Vector2(margin + back.X + 16 * Ui.Scale, middle - ImGui.GetTextLineHeight() / 2), Ui.Dim, note);
            return;
        }
        var go = new Vector2(200, 42) * Ui.Scale;
        DrawStatus(new Vector2(margin, middle - 20 * Ui.Scale));
        ImGui.SetCursorPos(new Vector2(window.X - margin - go.X, middle - go.Y / 2));
        ImGui.BeginDisabled(_session.Busy || _session.Phase != Phase.InWorld);
        if (Ui.Primary("gpose", _session.Busy ? "正在过去……" : "进入 GPose", go, FontAwesomeIcon.Camera)) _session.EnterGPose();
        ImGui.EndDisabled();
    }

    private string? Message()
        => _session.Phase == Phase.Failed ? $"{_session.Problem} 可以换一张地图再试。" : _session.Problem ?? (_session.Phase == Phase.InWorld ? _travel.Message : null);

    private void DrawStatus(Vector2 at)
    {
        using var _ = Ui.Small();
        var height = 40 * Ui.Scale;
        var safe = _guard.Active;
        var text = safe ? "已断网" : "断网没有生效，请关闭游戏";
        var width = ImGui.CalcTextSize(text).X + 16 * Ui.Scale;
        ImGui.SetCursorPos(at);
        var screen = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(width, height));
        if (safe) Ui.Tip($"拦下了 {_guard.BlockedCount} 次对外连接");
        ImGui.GetWindowDrawList().AddCircleFilled(screen + new Vector2(4 * Ui.Scale, height / 2), 4 * Ui.Scale, Ui.Color(safe ? Ui.Good : Ui.Warning));
        Ui.Text(screen + new Vector2(16 * Ui.Scale, (height - ImGui.GetTextLineHeight()) / 2), safe ? Ui.Dim : Ui.Warning, text);

        // 点错了会丢掉还没拍的东西，所以要点两次
        var asked = _closeAsked != 0 && Stopwatch.GetElapsedTime(_closeAsked) < ConfirmTime;
        ImGui.SetCursorPos(at + new Vector2(width + 10 * Ui.Scale, 0));
        if (!Ui.Button("quit", asked ? "再点一次关闭" : "关闭游戏", new Vector2(asked ? 108 : 80, 40) * Ui.Scale, asked ? Ui.Track : Ui.Clear, asked ? Ui.Warning : Ui.Soft, 20)) return;
        if (asked) _session.CloseGame("点了按钮");
        else _closeAsked = Stopwatch.GetTimestamp();
    }
}
