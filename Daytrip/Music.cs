using System.Diagnostics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace Daytrip;

/// <summary>
/// 星芒节的配乐。插件 dll 旁边有用户自己放的歌就放那首，从朦胧慢慢变清楚；没有就轻轻放游戏自带的星芒节合唱。
/// 打包时会跳过歌曲文件，见 DalamudPackager.targets。
/// </summary>
internal sealed unsafe class Music(string folder, IPluginLog log) : IDisposable
{
    private const float SongLevel = 0.35f, ChoirLevel = 0.35f;
    private const ushort Choir = 580, Silence = 1;     // BGM 表的编号
    private const uint TopScene = 0;                   // 游戏里最优先的一路音乐，盖过地图自己的
    private const uint FadeMilliseconds = 4000;

    private static readonly string[] Kinds = [".mp3", ".m4a", ".aac", ".flac", ".wav", ".wma"];
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(2);

    private SongPlayer? _player;
    private string? _playing;
    private ushort _scene;
    private long _looked;

    public string? Song { get; private set; }
    public string? Problem => _player?.Problem;

    /// <summary>每帧叫一次，说现在要不要放。换了文件会自动跟着换。</summary>
    public void Tick(bool wanted)
    {
        if (!wanted) { Stop(); return; }
        if (_looked == 0 || Stopwatch.GetElapsedTime(_looked) > LookAgain)
        {
            _looked = Stopwatch.GetTimestamp();
            Song = Directory.EnumerateFiles(folder).Where(f => Kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).Order().FirstOrDefault();
        }
        if (Song != _playing)
        {
            _player?.Dispose();
            _playing = Song;
            _player = Song is null ? null : new SongPlayer(Song, SongLevel, log);
        }
        // 自己的歌放不了时也退回合唱
        SetScene(_player is { Problem: null } ? Silence : Choir);
    }

    public void OpenFolder() => Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });

    public void Dispose() => Stop();

    private void Stop()
    {
        _player?.Dispose();
        (_player, _playing, _looked) = (null, null, 0);
        if (_scene == 0) return;
        _scene = 0;
        var system = BGMSystem.Instance();
        if (system != null) system->ResetBGM(TopScene);
    }

    private void SetScene(ushort bgm)
    {
        if (_scene == bgm || BGMSystem.Instance() == null) return;
        _scene = bgm;
        BGMSystem.SetBGM(bgm, TopScene, 0, true, FadeMilliseconds, FadeMilliseconds, 0, 0, 0, bgm == Choir ? ChoirLevel : 1);
    }
}
