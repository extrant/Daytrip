using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace Daytrip;

/// <summary>弹出来单独放的小地图。只在走动时出现，关掉就回到主窗口里。</summary>
internal sealed class MapWindow : Window
{
    private const float Bar = 40, Edge = 10;

    private readonly OfflineSession _session;
    private readonly MapPage _page;
    private readonly Settings _settings;

    public MapWindow(OfflineSession session, MapPage page, Settings settings)
        : base("小地图##DaytripMiniMap", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        (_session, _page, _settings) = (session, page, settings);
        SizeCondition = PositionCondition = ImGuiCond.FirstUseEver;
        Position = new Vector2(700, 60);
        RespectCloseHotkey = false;
        IsOpen = settings.MapDetached;
    }

    public override bool DrawConditions() => _session.Phase == Phase.InWorld;
    public override void PreDraw()
    {
        Ui.Measure();
        Size = new Vector2(380, 420) * Ui.WindowScale;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(240, 260) * Ui.WindowScale, MaximumSize = new Vector2(1600) * Ui.WindowScale };
        Ui.PushTheme(14);
    }

    public override void PostDraw() => Ui.PopTheme();

    public override void Draw()
    {
        var size = ImGui.GetWindowSize();
        var bar = Bar * Ui.Scale;
        var edge = Edge * Ui.Scale;
        using (Ui.Body()) Ui.Text(ImGui.GetWindowPos() + new Vector2(16 * Ui.Scale, (bar - ImGui.GetTextLineHeight()) / 2), Ui.Ink, "小地图");
        ImGui.SetCursorPos(new Vector2(size.X - 36 * Ui.Scale, 4 * Ui.Scale));
        if (Ui.Button("close", "", new Vector2(32) * Ui.Scale, Ui.Clear, Ui.Soft, 16, FontAwesomeIcon.Times)) Detach(false);
        Ui.Tip("收回主窗口");
        Ui.Area("map", new Vector2(edge, bar), new Vector2(size.X - edge * 2, size.Y - bar - edge), _page.Draw);
    }

    public void Detach(bool detached)
    {
        IsOpen = _settings.MapDetached = detached;
        _settings.Save();
    }

    public override void OnClose() => Detach(false);
}
