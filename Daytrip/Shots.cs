using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>存取景点时顺手拍的小图。只存在本机，拍不成也不影响取景点。</summary>
internal sealed class Shots(IFramework framework, ITextureProvider textures, ITextureReadbackProvider readback, IPluginLog log, Settings settings, string configFolder)
{
    private const float Aspect = 5f / 3;
    private const int LongSide = 480;

    public const string Folder = "spots";

    private readonly string _folder = Path.Combine(configFolder, Folder);

    public string? PathOf(Spot spot) => spot.Photo is { } name && Path.Combine(_folder, name) is var path && File.Exists(path) ? path : null;

    /// <summary>截插件界面画上去之前的那一帧，取中间一块。要在绘制时调用。</summary>
    public void Take(Spot spot)
    {
        var viewport = ImGui.GetMainViewport();
        var size = viewport.Size;
        var part = size.X / size.Y > Aspect ? new Vector2(size.Y * Aspect / size.X, 1) : new Vector2(1, size.X / Aspect / size.Y);
        var args = new ImGuiViewportTextureArgs
        {
            ViewportId = viewport.ID, TakeBeforeImGuiRender = true, KeepTransparency = true,
            Uv0 = (Vector2.One - part) / 2, Uv1 = (Vector2.One + part) / 2,
        };
        Task.Run(() => TakeAsync(spot, args));
    }

    public void Delete(Spot spot)
    {
        try { if (PathOf(spot) is { } path) File.Delete(path); }
        catch (IOException e) { log.Warning(e, "取景点的小图没删掉"); }
    }

    // 国服 Dalamud 把任何线程都当成主线程，所以碰显卡的两步都从主循环里发起，其余在后台做
    private async Task TakeAsync(Spot spot, ImGuiViewportTextureArgs args)
    {
        try
        {
            var texture = await framework.RunOnTick(() => textures.CreateFromImGuiViewportAsync(args, "Daytrip spot"));
            RawImageSpecification spec;
            byte[] pixels;
            // 参数要 new 出来，default 会让 Dalamud 改走重画一遍的路
            try { (spec, pixels) = await framework.RunOnTick(() => readback.GetRawImageAsync(texture, new TextureModificationArgs(), true)); }
            finally { await framework.RunOnTick(texture.Dispose); }
            Directory.CreateDirectory(_folder);
            var name = $"{Guid.NewGuid():N}.png";
            ShotImage.SavePng(ShotImage.Shrink(ShotImage.Convert(pixels, spec.Pitch, spec.DxgiFormat, 0, 0, spec.Width, spec.Height), LongSide), Path.Combine(_folder, name));
            await framework.RunOnTick(() => { spot.Photo = name; settings.Save(); });
        }
        catch (Exception e) { log.Warning(e, "取景点的小图没拍成"); }
    }
}
