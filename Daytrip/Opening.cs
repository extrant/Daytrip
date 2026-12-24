namespace Daytrip;

/// <summary>
/// 点「从格里达尼亚开始」时的节日开场：深夜、星芒节布置，配乐跟着星芒节走。格里达尼亚默认下小雪。
/// 过完节想恢复原样，把 <see cref="On"/> 改成 false 就行。
/// </summary>
internal static class Opening
{
    private static readonly bool On = true;
    private const int Night = 22 * 60;
    private const byte Snow = 15;                               // Weather 表的编号
    private static readonly uint[] Gridania = [132, 133];       // 新街、旧街

    public static void Set(Sky sky, Seasons seasons)
    {
        if (!On) return;
        sky.Suggest(Night);
        seasons.Chosen = Seasons.Starlight;
    }

    /// <summary>这张地图进去时用什么天气；空 = 不管。</summary>
    public static byte? WeatherIn(uint territory) => On && Gridania.Contains(territory) ? Snow : null;
}
