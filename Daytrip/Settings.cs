using System.Numerics;
using Dalamud.Configuration;
using Dalamud.Plugin;

namespace Daytrip;

/// <summary>用户存下的一个取景点：在哪、面朝哪、镜头怎么看。</summary>
public sealed class Spot
{
    public string Name { get; set; } = "";
    public uint Territory { get; set; }
    public Vector3 Position { get; set; }
    public float Rotation { get; set; }
    public bool InAir { get; set; }
    public Vector3 Camera { get; set; }             // 水平角、俯仰角、距离；距离是 0 表示不动镜头
    public string? Photo { get; set; }              // 存的时候拍的小图，只有文件名
}

/// <summary>下次启动还在的东西。只存在本机。</summary>
public sealed class Settings : IPluginConfiguration
{
    public const string FormerName = "OfflineGPose";

    private const int MaxRecent = 20;

    private IDalamudPluginInterface? _pi;

    public int Version { get; set; } = 1;
    public float Speed { get; set; } = 1;
    public float Distance { get; set; } = 5;
    public bool PassInvisibleWalls { get; set; } = true;
    public bool PassEverything { get; set; }
    public bool Music { get; set; } = true;
    public ushort Pet { get; set; }                 // 带在身边的宠物；0 = 不带
    public bool MapDetached { get; set; }
    public List<uint> Favorites { get; set; } = [];
    public List<uint> Recent { get; set; } = [];
    public List<Spot> Spots { get; set; } = [];

    public static Settings Load(IDalamudPluginInterface pi)
    {
        try { TakeOver(pi.ConfigFile, pi.ConfigDirectory); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }      // 搬不过来就当新装的
        var settings = pi.GetPluginConfig() as Settings ?? new Settings();
        settings._pi = pi;
        return settings;
    }

    // 改名前叫 OfflineGPose。第一次用新名字启动时，把那时的设置和取景点小图抄过来，旧的留着不动
    private static void TakeOver(FileInfo file, DirectoryInfo folder)
    {
        const string before = FormerName, now = "Daytrip";
        var old = Path.Combine(file.DirectoryName!, before + ".json");
        if (file.Exists || !File.Exists(old)) return;
        var photos = Path.Combine(file.DirectoryName!, before, Shots.Folder);
        if (Directory.Exists(photos))
        {
            var to = Directory.CreateDirectory(Path.Combine(folder.FullName, Shots.Folder)).FullName;
            foreach (var photo in Directory.EnumerateFiles(photos)) File.Copy(photo, Path.Combine(to, Path.GetFileName(photo)), true);
        }
        // 文件里写着类型的全名
        File.WriteAllText(file.FullName, File.ReadAllText(old).Replace($"\"{before}.", $"\"{now}.").Replace($", {before}\"", $", {now}\""));
    }

    public void Save() => _pi?.SavePluginConfig(this);

    public void Visit(uint territory)
    {
        Recent.Remove(territory);
        Recent.Insert(0, territory);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        Save();
    }

    public void ToggleFavorite(uint territory)
    {
        if (!Favorites.Remove(territory)) Favorites.Insert(0, territory);
        Save();
    }
}
