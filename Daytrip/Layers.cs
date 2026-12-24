using System.Numerics;
using Dalamud.Plugin.Services;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Layer;

namespace Daytrip;

/// <summary>读一张地图的图层文件。物件、到达点、场地范围都在里面。</summary>
internal static class Layers
{
    private static readonly string[] Files = ["planmap", "planevent", "planlive", "bg"];

    public static IEnumerable<LayerCommon.Layer> Of(IDataManager data, Place place)
    {
        var folder = place.Bg[..place.Bg.LastIndexOf('/')];
        foreach (var file in Files)
        {
            LgbFile? lgb;
            try { lgb = data.GetFile<LgbFile>($"bg/{folder}/{file}.lgb"); }
            catch (Exception) { continue; }   // 有几张图的个别图层文件解析不了，用别的图层
            if (lgb is null) continue;
            foreach (var layer in lgb.Layers) yield return layer;
        }
    }

    /// <summary>
    /// 这个图层给不给这个版本用。几个副本常常共用一份场景文件，里面有别的副本才有的东西。
    /// Lumina 读这一项时位置算错了，读出来的是物件数，所以自己按字节读。layer 是图层在文件里的位置。
    /// </summary>
    public static bool Belongs(byte[] file, int layer, uint version)
    {
        const int ruleAt = 20;
        int Int(int at) => BitConverter.ToInt32(file, at);
        var rule = layer + Int(layer + ruleAt);
        bool Named() => Enumerable.Range(0, Int(rule + 8)).Any(k => (uint)Int(rule + Int(rule + 4) + k * 4) == version);
        return (LayerSetReferencedType)Int(rule) switch { LayerSetReferencedType.Include => Named(), LayerSetReferencedType.Exclude => !Named(), _ => true };
    }

    public static Vector3 At(this LayerCommon.InstanceObject item) => new(item.Transform.Translation.X, item.Transform.Translation.Y, item.Transform.Translation.Z);
}
