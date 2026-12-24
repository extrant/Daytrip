using FFXIVClientStructs.FFXIV.Client.UI;

namespace Daytrip;

/// <summary>
/// 离线时游戏自己的界面都没用，点开还可能出错或想发包，所以全部关掉；打开界面的快捷键、技能栏按键和系统菜单会一起失效。
/// 走路、转镜头和各插件的窗口不归这里管。
/// </summary>
internal static unsafe class GameUi
{
    private const UiFlags GPosePanels = UiFlags.TargetInfo;
    private const UiFlags All = UiFlags.Shortcuts | UiFlags.Hud | UiFlags.Nameplates | UiFlags.Chat | UiFlags.ActionBars | UiFlags.Unk32 | UiFlags.TargetInfo;

    /// <summary>过图和进出 GPose 时游戏会自己开关界面，所以每帧核对，不对才改。</summary>
    public static void Keep(bool gposing)
    {
        var ui = UIModule.Instance();
        var hidden = ui->GetRaptureAtkModule()->RaptureAtkUnitManager.UiFlags & All;
        if (gposing)
        {
            // GPose 会关掉其余的，只留这一类；它自己的面板靠这类才能用
            if ((hidden & GPosePanels) != 0) ui->ToggleUi(GPosePanels, true);
        }
        else if (hidden != All) ui->ToggleUi(All, false);
    }
}
