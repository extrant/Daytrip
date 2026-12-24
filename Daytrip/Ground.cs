using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;

namespace Daytrip;

/// <summary>查脚下的地面。用和走路相同的碰撞条件，查到的地方一定站得住。</summary>
internal static unsafe class Ground
{
    public const ulong BlocksPlayer = 0x2000;
    private const ulong NoStanding = 0x200000;
    private const ulong Water = 0x8800;
    private const float Top = 2000, Bottom = -2000;
    private const float WalkableNormal = 0.6f;
    private const int MaxLayers = 40;

    /// <summary>这个水平位置上能站的高度，从高到低。有正常地面时，不算水面和垫在地图底下的平面。</summary>
    public static List<float> Layers(float x, float z) => Layers(x, z, out _);

    /// <param name="proper">有正常地面；否则返回的是水面或垫底的平面。</param>
    public static List<float> Layers(float x, float z, out bool proper)
    {
        List<float> normalGround = [], rest = [];
        var from = Top;
        for (var i = 0; i < MaxLayers && from > Bottom; i++)
        {
            if (!Ray(new Vector3(x, from, z), -Vector3.UnitY, from - Bottom, out var hit)) break;
            from = hit.Point.Y - 0.05f;
            var normal = Vector3.Cross(hit.V2 - hit.V1, hit.V3 - hit.V1);
            if (normal.LengthSquared() > 1e-9f && Vector3.Normalize(normal).Y < WalkableNormal) continue;   // 太陡，站不住
            var heights = (hit.Material & (NoStanding | Water)) == 0 ? normalGround : rest;
            if (heights.Count == 0 || heights[^1] - hit.Point.Y > 0.3f) heights.Add(hit.Point.Y);
        }
        proper = normalGround.Count > 0;
        return proper ? normalGround : rest;
    }

    public static float? Nearest(float x, float y, float z)
    {
        float? best = null;
        foreach (var height in Layers(x, z))
            if (best is null || MathF.Abs(height - y) < MathF.Abs(best.Value - y)) best = height;
        return best;
    }

    /// <summary>周围的碰撞还在读。</summary>
    public static bool Loading
    {
        get
        {
            var module = Framework.Instance()->BGCollisionModule;
            return module == null || module->LoadInProgressCounter > 0;
        }
    }

    private static bool Ray(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit)
    {
        hit = default;
        var module = Framework.Instance()->BGCollisionModule;
        if (module == null) return false;
        var filter = new RaycastMaterialFilter { Mask = BlocksPlayer, Value = BlocksPlayer };
        fixed (RaycastHit* result = &hit)
            return module->RaycastMaterialFilter(result, &origin, &direction, distance, 1, (int*)&filter);
    }
}
