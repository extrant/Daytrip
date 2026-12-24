using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace Daytrip;

/// <summary>一次进图要用的数据：去哪张地图、站在哪、用场景的哪个版本（0 = 平时的）。</summary>
internal sealed record Destination(Place Place, Arrival Arrival, Spot? Spot = null, uint Version = 0);

/// <summary>占位角色，以及本机拼的进图数据。</summary>
internal static unsafe class Stage
{
    // 只在本机用的编号，不对应任何真实角色
    public const uint EntityId = 0x10FFFFFE;
    public const ulong ContentId = 0x10FFFFFE;

    // 国服名字最长 6 个字符
    public const string Name = "离线拍照";
    public const byte Race = 1;              // 人族
    public const byte Tribe = 1;             // 中原之民
    public const byte Sex = 0;
    public const byte ClassJob = 1;          // 剑术师
    public const int ClassJobLevelIndex = 1;
    public const byte Level = 1;
    public const ushort World = 1042;        // 拉诺西亚。插件要合法的服务器才认角色

    public const uint StartTerritory = 132;  // 默认先去格里达尼亚新街，落在以太之光旁

    private const byte PlayerSubKind = 4;
    private const uint NoObject = 0xE0000000;   // 游戏里表示「没有对象」的编号
    private const int NameOffset = 0x232;
    private const int CustomizeOffset = 0x252;
    private const int EquipmentOffset = 0x1FC;

    private const uint HideWeapon = 0x80;       // DisplayFlags 里的「隐藏武器」

    // 默认人物的外貌和装备照抄 NPC 吉田直树（ENpcBase 1051461），和 Glamourer 的 NPC 页一致
    private static ReadOnlySpan<byte> Customize =>
        [Race, Sex, 1, 50, Tribe, 3, 149, 1, 136, 22, 63, 31, 0, 0, 2, 22, 0, 1, 1, 2, 0, 50, 0, 50, 3, 7];
    private static readonly LegacyEquipmentModelId Body = new() { Id = 9135, Variant = 6, Stain = 71 };
    private static readonly LegacyEquipmentModelId HandsLegsFeet = new() { Id = 9903, Variant = 1 };

    public static ZoneInitPacket Zone(Destination to, GameMain.Festival festival)
    {
        var zone = new ZoneInitPacket
        {
            TerritoryTypeId = (ushort)to.Place.Territory,
            TransitionTerritoryFilterKey = to.Version,
            PopRangeId = to.Arrival.PopRange,
            WeatherId = to.Place.Weather,
            PositionX = to.Arrival.Position.X,
            PositionY = to.Arrival.Position.Y,
            PositionZ = to.Arrival.Position.Z,
        };
        zone.GameFestivalIds[0] = festival.Id;
        zone.GameFestivalPhases[0] = festival.Phase;
        return zone;
    }

    public static SpawnPlayerPacket Player(Destination to)
    {
        var p = new SpawnPlayerPacket { CurrentWorldId = World, HomeWorldId = World };
        ref var c = ref p.Common;
        c.TargetId = c.CombatTaggerId = NoObject;
        c.OwnerId = c.TetherTargetId = NoObject;
        c.MaxHealthPoints = c.HealthPoints = 100;
        c.MaxResourcePoints = c.ResourcePoints = 10000;
        c.SpawnIndex = 0;                    // 0 号对象 = 本地玩家
        c.CharacterMode = CharacterModes.Normal;
        c.ObjectKind = ObjectKind.Pc;
        c.SubKind = PlayerSubKind;
        c.Level = Level;
        c.ClassJobId = ClassJob;
        c.Position = to.Arrival.Position;
        c.Rotation = (ushort)((MathF.IEEERemainder(to.Arrival.Rotation, MathF.Tau) + MathF.PI) / MathF.Tau * ushort.MaxValue);
        c.DisplayFlags = HideWeapon;         // 这个 NPC 不带武器，但剑术师必须有一把，所以只藏不删
        c.MainhandWeaponModel = new WeaponModelId { Id = 201, Type = 43, Variant = 1 };   // 风化短剑

        var common = (byte*)Unsafe.AsPointer(ref c);
        // 顺序：头、身、手、腿、脚
        var gear = (LegacyEquipmentModelId*)(common + EquipmentOffset);
        gear[1] = Body;
        gear[2] = gear[3] = gear[4] = HandsLegsFeet;
        Encoding.UTF8.GetBytes(Name, new Span<byte>(common + NameOffset, 32));
        Customize.CopyTo(new Span<byte>(common + CustomizeOffset, 26));
        return p;
    }
}
