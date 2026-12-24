using System.Numerics;
using System.Text;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures.TextureWraps;

namespace Daytrip;

/// <summary>界面的颜色、字号和基础件。尺寸都按 1200 高的屏幕写，画的时候再乘 <see cref="Scale"/>。</summary>
internal static class Ui
{
    public static readonly Vector4 Panel = Rgb(0x161A22), Raised = Rgb(0x262C37), Line = Rgb(0x2A303C), Track = Rgb(0x39404D);
    public static readonly Vector4 Ink = Rgb(0xF4F1EA), Soft = Rgb(0xD5D9E1), Dim = Rgb(0xA9B0BD);
    public static readonly Vector4 Accent = Rgb(0xF0B35A), OnAccent = Rgb(0x1B1408), Good = Rgb(0x7CC38A), Warning = Rgb(0xFF9B7D);
    public static readonly Vector4 Clear = Vector4.Zero;

    private const int ThemeColors = 19, ThemeVars = 8;
    private const float HoverLight = 0.08f;

    private const float DesignHeight = 1200, ScaleStep = 0.125f, MinScale = 0.75f, MaxScale = 3;

    // 微软雅黑粗体，小字也压得住照片。字体文件里的行高比字本身大，所以字号要按这个倍数放大
    private const string BoldFont = "msyhbd.ttc";
    private const int BoldFace = 1;
    private const float BoldLine = 1.27f, NotoLine = 1.448f;

    private static IUiBuilder? _builder;
    private static IFontHandle? _title, _body, _small;

    /// <summary>跟着屏幕高度走；用户把 Dalamud 的界面调得更大时听用户的。</summary>
    public static float Scale { get; private set; } = 1;

    /// <summary>窗口框架自己会乘一遍 Dalamud 的界面缩放，交给它的尺寸要先除掉。</summary>
    public static float WindowScale => Scale / ImGui.GetIO().FontGlobalScale;

    public static float Room => ImGui.GetContentRegionAvail().X;

    public static void Load(IUiBuilder builder) => _builder = builder;

    /// <summary>每个窗口画之前叫一次。屏幕大小变了就换一套字号。</summary>
    public static void Measure()
    {
        var screen = MathF.Round(ImGui.GetMainViewport().Size.Y / DesignHeight / ScaleStep) * ScaleStep;
        var user = ImGui.GetIO().FontGlobalScale;
        var scale = Math.Clamp(user > 1 ? MathF.Max(screen, user) : screen, MinScale, MaxScale);
        if (scale == Scale && _title is not null) return;
        Scale = scale;
        Unload();
        (_title, _body, _small) = (Make(26), Make(17), Make(15));
    }

    private static IFontHandle? Make(float size)
    {
        var pixels = size * WindowScale;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), BoldFont);
        return _builder?.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(kit =>
        {
            var glyphs = Glyphs();
            if (File.Exists(path)) kit.AddFontFromFile(path, new SafeFontConfig { SizePx = MathF.Round(pixels * BoldLine), FontNo = BoldFace, GlyphRanges = glyphs });
            else kit.AddDalamudAssetFont(DalamudAsset.NotoSansCjkMedium, new SafeFontConfig { SizePx = MathF.Round(pixels * NotoLine), GlyphRanges = glyphs });
        }));
    }

    // 全部汉字放进贴图太大，只放常用的六千多个（GB2312）和英文、标点
    private static ushort[] Glyphs()
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(936)!;
        var chars = Enumerable.Range(0x20, 0x160).Select(c => (char)c).Concat("–—…×·「」").ToList();
        for (byte high = 0xA1; high <= 0xF7; high++)
            for (byte low = 0xA1; low < 0xFF; low++)
                chars.AddRange(encoding.GetString([high, low]));
        return chars.ToGlyphRange();
    }

    public static void Unload()
    {
        _title?.Dispose();
        _body?.Dispose();
        _small?.Dispose();
        _title = _body = _small = null;
    }

    public static IDisposable? Title() => _title?.Push();
    public static IDisposable? Body() => _body?.Push();
    public static IDisposable? Small() => _small?.Push();

    public static void PushTheme(float rounding, float alpha = 1)
    {
        void Color(ImGuiCol which, Vector4 color) => ImGui.PushStyleColor(which, color);
        Color(ImGuiCol.WindowBg, Panel with { W = alpha });
        Color(ImGuiCol.ChildBg, Clear);
        Color(ImGuiCol.PopupBg, Raised);
        Color(ImGuiCol.Border, Track);
        Color(ImGuiCol.Text, Ink);
        Color(ImGuiCol.TextDisabled, Dim);
        Color(ImGuiCol.FrameBg, Raised);
        Color(ImGuiCol.FrameBgHovered, Lit(Raised));
        Color(ImGuiCol.FrameBgActive, Lit(Raised));
        Color(ImGuiCol.Button, Raised);
        Color(ImGuiCol.ButtonHovered, Lit(Raised));
        Color(ImGuiCol.ButtonActive, Track);
        Color(ImGuiCol.Header, Track);
        Color(ImGuiCol.HeaderHovered, Track);
        Color(ImGuiCol.HeaderActive, Track);
        Color(ImGuiCol.CheckMark, Accent);
        Color(ImGuiCol.ScrollbarBg, Clear);
        Color(ImGuiCol.ScrollbarGrab, Track);
        Color(ImGuiCol.ResizeGrip, Clear);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, rounding * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 8 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, 8 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 8 * Scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8) * Scale);
    }

    public static void PopTheme()
    {
        ImGui.PopStyleVar(ThemeVars);
        ImGui.PopStyleColor(ThemeColors);
    }

    /// <summary>一段位置和大小都定好的区域，里面的东西从左上角排。</summary>
    public static void Area(string id, Vector2 at, Vector2 size, Action draw, bool scroll = false, bool bar = true)
    {
        ImGui.SetCursorPos(at);
        if (ImGui.BeginChild(id, size, false, scroll ? bar ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)) draw();
        ImGui.EndChild();
    }

    public static uint Color(Vector4 color) => ImGui.GetColorU32(color);
    public static Vector4 Lit(Vector4 color) => Vector4.Lerp(color, Vector4.One, HoverLight) with { W = color.W };

    public static void Fill(Vector2 at, Vector2 size, Vector4 color, float rounding, ImDrawFlags corners = ImDrawFlags.RoundCornersAll)
        => ImGui.GetWindowDrawList().AddRectFilled(at, at + size, Color(color), rounding * Scale, corners);

    public static void Text(Vector2 at, Vector4 color, string text) => ImGui.GetWindowDrawList().AddText(at, Color(color), text);

    public static void TextIn(Vector2 at, Vector2 size, Vector4 color, string text)
        => Text(Round(at + (size - ImGui.CalcTextSize(text)) / 2), color, text);

    public static void Glyph(FontAwesomeIcon icon, Vector2 center, float size, Vector4 color)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        var text = icon.ToIconString();
        var ratio = size * Scale / ImGui.GetFontSize();
        var at = Round(center - ImGui.CalcTextSize(text) * ratio / 2);
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), size * Scale, at, Color(color), text);
        ImGui.PopFont();
    }

    /// <summary>放不下就省掉中间：地名常常只有最后几个字不一样。</summary>
    public static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        int fits = 0, over = text.Length;
        while (over - fits > 1)
        {
            var middle = (fits + over) / 2;
            if (ImGui.CalcTextSize(Shorten(text, middle)).X <= width) fits = middle;
            else over = middle;
        }
        return Shorten(text, fits);
    }

    private static string Shorten(string text, int kept) => text[..(kept - kept / 2)] + "…" + text[^(kept / 2)..];

    public static bool Button(string id, string label, Vector2 size, Vector4 back, Vector4 ink, float rounding, FontAwesomeIcon icon = FontAwesomeIcon.None)
    {
        var at = ImGui.GetCursorScreenPos();
        var clicked = Hit(id, size, out var hovered);
        Fill(at, size, hovered ? back.W == 0 ? Raised : Lit(back) : back, rounding);
        if (icon == FontAwesomeIcon.None) { TextIn(at, size, ink, label); return clicked; }
        var text = ImGui.CalcTextSize(label).X;
        var gap = text > 0 ? 28 * Scale : 0;
        Glyph(icon, at + new Vector2((size.X - text - gap) / 2 + gap / 2 - (text > 0 ? 4 * Scale : 0), size.Y / 2), 17, ink);
        TextIn(at + new Vector2(gap, 0), size - new Vector2(gap, 0), ink, label);
        return clicked;
    }

    public static bool Primary(string id, string label, Vector2 size, FontAwesomeIcon icon = FontAwesomeIcon.None)
        => Button(id, label, size, Accent, OnAccent, size.Y / 2 / Scale, icon);

    public static bool Plain(string id, string label, Vector2 size, float rounding = 8) => Button(id, label, size, Raised, Ink, rounding);

    /// <summary>选中时变成强调色的按钮。</summary>
    public static bool Chip(string id, string label, bool on, Vector2 size, float rounding)
        => Button(id, label, size, on ? Accent : Raised, on ? OnAccent : Soft, rounding);

    public static bool Hit(string id, Vector2 size, out bool hovered)
    {
        var clicked = ImGui.InvisibleButton(id, size);
        hovered = ImGui.IsItemHovered();
        if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        return clicked;
    }

    /// <summary>拖动条，value 是 0 到 1。拖的时候每帧都变，松手那一下 released 为真。</summary>
    public static bool Slider(string id, ref float value, float width, out bool released)
    {
        const float height = 22, bar = 6, knob = 8;
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, height * Scale);
        var radius = knob * Scale;
        ImGui.InvisibleButton(id, size);
        released = ImGui.IsItemDeactivated();
        var active = ImGui.IsItemActive();
        if (active) value = Math.Clamp((ImGui.GetIO().MousePos.X - at.X - radius) / (width - radius * 2), 0, 1);
        if (active || ImGui.IsItemHovered()) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        var x = radius + Math.Clamp(value, 0, 1) * (width - radius * 2);
        var top = at + new Vector2(0, (height - bar) / 2 * Scale);
        Fill(top, new Vector2(width, bar * Scale), Track, bar / 2);
        Fill(top, new Vector2(x, bar * Scale), Accent, bar / 2);
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(x, size.Y / 2), radius, Color(active ? Lit(Accent) : Accent));
        return active;
    }

    public static bool Toggle(string id, bool on, string text, string note, float width)
    {
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 48 * Scale);
        var clicked = Hit(id, size, out var hovered);
        var pill = new Vector2(38, 22) * Scale;
        var pillAt = at + new Vector2(0, (size.Y - pill.Y) / 2);
        var back = on ? Accent : Track;
        Fill(pillAt, pill, hovered ? Lit(back) : back, 11);
        ImGui.GetWindowDrawList().AddCircleFilled(pillAt + new Vector2(on ? pill.X - pill.Y / 2 : pill.Y / 2, pill.Y / 2), 8 * Scale, Color(on ? OnAccent : Ink));
        var x = pill.X + 12 * Scale;
        using (Body()) Text(at + new Vector2(x, 2 * Scale), Ink, text);
        using (Small()) Text(at + new Vector2(x, 25 * Scale), Dim, note);
        return clicked;
    }

    /// <summary>把图片铺满这块地方，多出来的裁掉。图还没读好时先画底色。</summary>
    public static void Photo(Picture picture, Vector2 at, Vector2 size, float rounding, ImDrawFlags corners = ImDrawFlags.RoundCornersAll)
    {
        Fill(at, size, Raised, rounding, corners);
        if (picture.Image is not { Width: > 0 } photo) return;
        var whole = new Vector2(photo.Width, photo.Height);
        var shown = size / MathF.Max(size.X / whole.X, size.Y / whole.Y) / whole * (1 - picture.Trim * 2);
        var from = (Vector2.One - shown) / 2;
        ImGui.GetWindowDrawList().AddImageRounded(photo.Handle, at, at + size, from, from + shown, Color(Vector4.One), rounding * Scale, corners);
    }

    public static void Tip(string text)
    {
        if (!ImGui.IsItemHovered()) return;
        ShowTip(text);
    }

    public static void ShowTip(string text)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 8) * Scale);
        using (Small()) ImGui.SetTooltip(text);
        ImGui.PopStyleVar();
    }

    public static bool MouseIn(Vector2 at, Vector2 size)
    {
        var mouse = ImGui.GetIO().MousePos - at;
        return mouse is { X: >= 0, Y: >= 0 } && mouse.X < size.X && mouse.Y < size.Y;
    }

    private static Vector2 Round(Vector2 v) => new(MathF.Round(v.X), MathF.Round(v.Y));

    private static Vector4 Rgb(uint hex) => new((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, 1);
}
