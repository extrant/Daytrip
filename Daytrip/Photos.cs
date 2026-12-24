using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>一张照片，以及画的时候四边要裁掉多少（占边长的比例）。还没读好时 Image 是空的。</summary>
internal readonly record struct Picture(IDalamudTextureWrap? Image, float Trim = 0);

/// <summary>地点和取景点的照片，都读本机的文件：探索笔记的风景照、副本横幅、地图，还有存取景点时拍的小图。</summary>
internal sealed class Photos(ITextureProvider textures, Shots shots)
{
    private const float VistaEdge = 0.06f;      // 探索笔记的照片四周有一圈黑边

    public Picture Of(Place? place, bool large = false)
    {
        if (place is null) return default;
        if (place.Photo > 0) return new Picture(Icon(place.Photo, large), place.PhotoIsVista ? VistaEdge : 0);
        return new Picture(place.MapTexture.Length > 0 ? textures.GetFromGame(place.MapTexture).GetWrapOrDefault() : null);
    }

    public Picture Of(Vista vista) => new(Icon(vista.Photo), VistaEdge);

    public Picture Of(Spot spot, Place? place)
        => shots.PathOf(spot) is { } path ? new Picture(textures.GetFromFileAbsolute(path).GetWrapOrDefault()) : Of(place);

    public IDalamudTextureWrap? Icon(uint id, bool large = false) => textures.GetFromGameIcon(new GameIconLookup(id, false, large)).GetWrapOrDefault();
}
