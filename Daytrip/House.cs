using FFXIVClientStructs.FFXIV.Client.Game;

namespace Daytrip;

/// <summary>房屋的门牌由服务器发。空着的话，别的插件每帧都会查到“不存在的住宅区”而报错，所以补上所在的住宅区。</summary>
internal static unsafe class House
{
    private const int WorkshopHouseId = 0xB8B0;         // 部队工房里门牌的位置，结构定义里没有
    private const ulong WorkshopRoom = 0x3FFul << 22;
    private const ushort Mist = 339, LavenderBeds = 340, Goblet = 341, Shirogane = 641, Empyreum = 979;

    public static void Fill(Place place)
    {
        var housing = HousingManager.Instance();
        if (housing == null) return;
        var district = (ulong)District(place.Bg) << 32;
        if (housing->IndoorTerritory != null && IsEmpty(housing->IndoorTerritory->HouseId.Id)) housing->IndoorTerritory->HouseId = district;
        if (housing->WorkshopTerritory == null) return;
        var workshop = (ulong*)((nint)housing->WorkshopTerritory + WorkshopHouseId);
        if (IsEmpty(*workshop)) *workshop = district | WorkshopRoom;
    }

    // 游戏自己也把 0、-1、-2 当作没有门牌
    private static bool IsEmpty(ulong id) => id is 0 or >= ulong.MaxValue - 1;

    // 场景文件的路径里带着地区；改建过的内装是各区共用的，算在海雾村
    private static ushort District(string bg) =>
        bg.Contains("fst_") ? LavenderBeds : bg.Contains("wil_") ? Goblet : bg.Contains("est_") ? Shirogane : bg.Contains("roc_") ? Empyreum : Mist;
}
