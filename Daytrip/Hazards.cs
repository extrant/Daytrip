using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace Daytrip;

/// <summary>
/// 关掉过图线。过图要服务器来收尾，离线时没人收尾，画面会一直黑着。
/// </summary>
internal sealed class Hazards : IDisposable
{
    private delegate byte CheckExitFn(nint warp, nint player);
    private delegate void DrawLineFn(nint line);

    // 每帧查有没有踩进过图范围，踩进去就黑屏等服务器。地上的线、门、洞口都走这里
    private readonly Hook<CheckExitFn> _checkExit;
    // 生成地上那条光
    private readonly Hook<DrawLineFn> _drawLine;

    public Hazards(ISigScanner scanner, IGameInteropProvider interop)
    {
        _checkExit = interop.HookFromAddress<CheckExitFn>(
            scanner.ScanText("48 89 5C 24 18 48 89 7C 24 20 41 56 48 83 EC 60 48 8B D9 48 8B FA 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 45 33 C9"), (_, _) => 0);
        _drawLine = interop.HookFromAddress<DrawLineFn>(
            scanner.ScanText("40 57 48 83 EC 20 80 79 29 00 48 8B F9 7C 3C F6 41 2A 01"), _ => { });
    }

    public void Enable()
    {
        _checkExit.Enable();
        _drawLine.Enable();
    }

    public void Dispose()
    {
        _checkExit.Dispose();
        _drawLine.Dispose();
    }
}
