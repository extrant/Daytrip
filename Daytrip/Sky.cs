using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;
using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace Daytrip;

/// <summary>
/// 时间和天气。固定时间时停住游戏的走时，再把时间写进去，和 Brio 的做法一样；只在用户改的时候写一次，进 GPose 以后 Brio 仍然能接着调。
/// 没连区服时，游戏自己不会把钟和天气传给场景，画面的光会一直停在正午。所以光每帧由这里传，天气直接写进场景。
/// </summary>
internal sealed unsafe class Sky : IDisposable
{
    private const string UpdateTimeSignature = "48 89 5C 24 ?? 57 48 83 EC ?? 48 8B F9 48 8B DA 48 81 C1 ?? ?? ?? ?? E8 ?? ?? ?? ?? 4C";
    // 把游戏的钟换算成太阳和月亮的位置，写进场景；只读本机的钟，不碰网络
    private const string UpdateLightSignature = "48 89 5C 24 08 57 48 83 EC 30 4C 8B 15 ?? ?? ?? ?? 48 8B D1 0F 29 74 24 20 4D 8B 8A";
    private const int MinutesPerDay = 1440;
    private const int SecondsPerDay = 86400;
    private const byte ClearSkies = 1;

    private delegate void UpdateTime(nint framework, nint time);

    private readonly Hook<UpdateTime> _updateTime;
    private readonly delegate* unmanaged<WeatherManager*, nint> _updateLight;

    public Sky(ISigScanner scanner, IGameInteropProvider interop)
    {
        _updateTime = interop.HookFromAddress<UpdateTime>(scanner.ScanText(UpdateTimeSignature), (_, _) => { });
        _updateLight = (delegate* unmanaged<WeatherManager*, nint>)scanner.ScanText(UpdateLightSignature);
    }

    /// <summary>在离线世界里每帧叫一次。</summary>
    public void Tick(Place? here)
    {
        // 地图原版的固定时间由这里接管，插件更新后也要重新认
        if (here is not null && (UnlockMapClock() || MapMinute != here.Minute))
        {
            MapMinute = here.Minute;
            ApplyTime();
        }
        if (EnvManager.Instance() != null) _updateLight(WeatherManager.Instance());
    }

    private int? _chosen;
    private bool _byUser;

    /// <summary>这张地图原版就停在第几分钟；空 = 原版也在走时。</summary>
    public int? MapMinute { get; private set; }

    /// <summary>固定在一天里的第几分钟；空 = 跟着游戏走。用户自己选的最优先，其次是地图原版的，最后是开场布置的。</summary>
    public int? FixedMinute => _byUser ? _chosen : MapMinute ?? _chosen;

    /// <summary>时间和原版一样，没有另外改过。</summary>
    public bool TimeAsMade => !_byUser && (MapMinute ?? _chosen) == MapMinute;

    /// <summary>用户选的天气；空 = 这张地图默认的。</summary>
    public byte? ChosenWeather { get; private set; }

    public static int MinuteNow => (int)(Framework.Instance()->ClientTime.EorzeaTime % SecondsPerDay / 60);

    public static byte WeatherNow => EnvManager.Instance()->ActiveWeather;

    /// <summary>用户选的时间，换地图后接着用；空 = 回到地图原来的样子。</summary>
    public void SetMinute(int? minute)
    {
        Suggest(minute);
        _byUser = minute is not null;
        ApplyTime();
    }

    /// <summary>开场替用户定的时间，遇到原版有固定时间的地图就让开。</summary>
    public void Suggest(int? minute)
    {
        _chosen = minute is { } m ? Math.Clamp(m, 0, MinutesPerDay - 1) : null;
        _byUser = false;
        ApplyTime();
    }

    public void SetWeather(byte? weather)
    {
        ChosenWeather = weather;
        var env = EnvManager.Instance();
        if (env == null || (weather ?? Default()) is not { } id) return;
        env->ActiveWeather = id;
        env->TransitionTime = 0;
    }

    /// <summary>换了地图：用户选的时间接着用，天气换成 wanted；没指定或这张地图没有这种天气，就用默认的。</summary>
    public void OnNewMap(byte? wanted)
    {
        SetWeather(wanted is { } id && Supported().Contains(id) ? id : null);
        ApplyTime();
    }

    /// <summary>副本自己的天气，来自游戏的天气表，表里没写的看场景。天气是场景的一部分，比如神龙的龙威，不能换成碧空。野外的天气一直在变，没有默认的。</summary>
    public static byte? DefaultIn(Place place, SceneInfo? scene) => place.Outdoors ? null : scene?.Normal ?? place.Weather;

    // 碧空几乎每张地图都有；没有的用它的第一种，不然会留着上一张地图的天气
    private static byte? Default()
    {
        var supported = Supported();
        return supported.Count == 0 ? null : supported.Contains(ClearSkies) ? ClearSkies : supported[0];
    }

    /// <summary>当前场景支持的天气。</summary>
    public static List<byte> Supported()
    {
        var result = new List<byte>();
        var env = EnvManager.Instance();
        if (env == null || env->EnvScene == null) return result;
        foreach (var id in env->EnvScene->WeatherIds)
            if (id != 0 && !result.Contains(id)) result.Add(id);
        return result;
    }

    // 时间停住的地图，游戏载入时会另外记一个时间，而且比钟优先，不清掉的话选什么时间画面都不变。
    // 开关和数值要一起清：只关开关，剩下的数值会被当成偏移加到钟上
    private static bool UnlockMapClock()
    {
        const int valueAt = 0x20, lockedAt = 0x28;
        var clock = (byte*)&Framework.Instance()->ClientTime;
        if (clock[lockedAt] == 0) return false;
        *(long*)(clock + valueAt) = 0;
        clock[lockedAt] = 0;
        return true;
    }

    private void ApplyTime()
    {
        if (FixedMinute is not { } minute) { _updateTime.Disable(); return; }
        _updateTime.Enable();
        // 保留日期，月相才不会跟着变
        ref var time = ref Framework.Instance()->ClientTime.EorzeaTime;
        time = time / SecondsPerDay * SecondsPerDay + minute * 60;
    }

    public void Dispose() => _updateTime.Dispose();
}
