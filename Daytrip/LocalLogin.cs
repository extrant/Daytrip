using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Daytrip;

/// <summary>
/// 真登录时，服务器会先发一份玩家初始数据，游戏据此填好玩家状态并置登录标志，然后才载入地图。
/// 离线没有这份数据，这里在本机补上。其他插件都按这份状态判断「登录了没有、在哪个服务器、是什么角色」，
/// 只补一部分会让它们各坏各的，所以要一次补齐，而且要在角色出现之前。
/// </summary>
internal static unsafe class LocalLogin
{
    private const byte MaxLevel = 100;
    private const byte MaxExpansion = 5;
    private const byte LowestSatisfaction = 1;         // 老主顾好感最低就是 1，0 不是合法值
    private const byte BonusByCalendar = 0xFF;         // 让游戏自己按日期算

    public static bool Done => AgentLobby.Instance()->IsLoggedIn && PlayerState.Instance()->IsLoaded;

    /// <summary>名字要过游戏自己的取名规则，否则 Penumbra、Glamourer、Customize+ 都不认这个角色。</summary>
    public static bool NameAccepted => UIGlobals.IsValidPlayerCharacterName(Stage.Name);

    public static void Fill()
    {
        var player = PlayerState.Instance();
        var name = new Span<byte>((byte*)player + 1, 64);
        name.Clear();
        Encoding.UTF8.GetBytes(Stage.Name, name);
        player->EntityId = Stage.EntityId;
        player->ContentId = Stage.ContentId;
        player->MaxLevel = MaxLevel;
        player->MaxExpansion = MaxExpansion;
        player->Race = Stage.Race;
        player->Tribe = Stage.Tribe;
        player->Sex = Stage.Sex;
        player->CurrentClassJobId = player->FirstClass = Stage.ClassJob;
        player->CurrentLevel = Stage.Level;
        player->ClassJobLevels[Stage.ClassJobLevelIndex] = Stage.Level;
        player->IsLoaded = true;

        var satisfaction = SatisfactionSupplyManager.Instance();
        satisfaction->BonusGuaranteeRowId = BonusByCalendar;
        satisfaction->SatisfactionRanks.Fill(LowestSatisfaction);

        // 登录标志放最后：别的插件看到它为真时，上面的数据已经齐了。
        // 大厅流程还要等「区服已连上」才会往下走，离线时不会，所以它会一直停在原地。
        var lobby = AgentLobby.Instance();
        lobby->LobbyData.ContentId = Stage.ContentId;
        lobby->LobbyData.HomeWorldId = lobby->LobbyData.CurrentWorldId = Stage.World;
        lobby->IsLoggedIn = true;
    }
}
