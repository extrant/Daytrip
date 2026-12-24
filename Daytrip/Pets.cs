using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;
using Companion = Lumina.Excel.Sheets.Companion;
using PetObject = FFXIVClientStructs.FFXIV.Client.Game.Character.Companion;

namespace Daytrip;

/// <summary>一只宠物。Actions 是它会的小动作，ActionTimeline 表的编号。</summary>
internal sealed record Pet(ushort Id, string Name, uint Icon, ushort[] Actions);

/// <summary>
/// 把宠物叫到身边，指定它做小动作。平时游戏每 5–8 秒抽一次，花篮莫古力只有约一成机会做第一个动作，第二个永远抽不到。
/// GPose 里游戏不再抽，只会重复进来之前正在做的那个。
/// </summary>
internal sealed unsafe class Pets
{
    private const int GPosePlayer = 201;            // GPose 里自己那个分身的对象编号
    private const double AskAgain = 1;
    private const float TooFar = 8;

    // 模型动作文件里的名字 → 播它用的 ActionTimeline 编号
    private static readonly (string Name, ushort Timeline)[] Known = [("cbnm_idact1", 4), ("cbnm_idact2", 5), ("cbnm_idact3", 6)];

    private readonly IClientState _clientState;
    private readonly Settings _settings;
    private readonly Task<Pet[]> _load;
    private DateTime _asked;
    private ushort _playing;
    private bool _start;

    public Pets(IDataManager data, IClientState clientState, Settings settings)
    {
        (_clientState, _settings) = (clientState, settings);
        _load = Task.Run(() => Load(data));
    }

    public IReadOnlyList<Pet> All => _load.IsCompletedSuccessfully ? _load.Result : [];
    public Pet? Out => _settings.Pet == 0 ? null : All.FirstOrDefault(p => p.Id == _settings.Pet);

    /// <summary>做完了接着做，方便等镜头。</summary>
    public bool Repeat { get; set; }

    /// <summary>叫出来；空 = 收起来。</summary>
    public void Call(Pet? pet)
    {
        _settings.Pet = pet?.Id ?? 0;
        _settings.Save();
        _playing = 0;
        _asked = default;
    }

    public void Play(ushort timeline)
    {
        _playing = timeline;
        _start = true;                              // 按钮在绘制时点下，留到主循环再播
    }

    /// <summary>每帧叫一次：走动时保证宠物在，换地图后重新叫出来；重复播放时接着播。</summary>
    public void Tick()
    {
        var pet = Current();
        if (!_clientState.IsGPosing) Keep();
        if (_playing == 0 || pet == null) return;
        if (_start) { _start = false; Start(_playing); return; }
        if (pet->Timeline.TimelineSequencer.GetSlotTimeline(0) == _playing) return;
        if (Repeat) Start(_playing);
        else _playing = 0;
    }

    private void Keep()
    {
        var control = Control.Instance();
        var player = control != null ? control->LocalPlayer : null;
        if (player == null || player->DrawObject == null) return;
        ref var slot = ref player->CompanionData;
        var now = slot.CompanionObject != null ? (ushort)slot.CompanionObject->BaseId : (ushort)0;
        if (now != _settings.Pet && (DateTime.UtcNow - _asked).TotalSeconds > AskAgain)
        {
            _asked = DateTime.UtcNow;
            slot.SetupCompanion((short)_settings.Pet, 0);
        }
        var pet = slot.CompanionObject;
        if (pet == null) return;
        if (pet->DrawObject == null && pet->IsReadyToDraw()) pet->EnableDraw();
        // 传送以后它要走很久才跟上，地面还没读进来时还会一直往下掉，都直接拉回身边
        Vector3 at = player->Position;
        if (Vector3.Distance(at, pet->Position) > TooFar) pet->SetPosition(at.X, at.Y, at.Z);
    }

    private void Start(ushort timeline)
    {
        var pet = Current();
        if (pet != null) pet->Timeline.PlayActionTimeline(timeline);
    }

    // GPose 里看到的是分身，动作要播在分身的宠物上
    private PetObject* Current()
    {
        if (_settings.Pet == 0) return null;
        Character* owner;
        if (_clientState.IsGPosing) owner = (Character*)GameObjectManager.Instance()->Objects.IndexSorted[GPosePlayer].Value;
        else owner = Control.Instance() is var control && control != null ? (Character*)control->LocalPlayer : null;
        var pet = owner != null ? owner->CompanionData.CompanionObject : null;
        return pet != null && pet->DrawObject != null ? pet : null;
    }

    private static Pet[] Load(IDataManager data)
        => [.. data.GetExcelSheet<Companion>().Where(c => c.Icon > 0 && c.Singular.ByteLength > 0).OrderBy(c => c.Order)
            .Select(c => new Pet((ushort)c.RowId, c.Singular.ToString(), c.Icon, Actions(data, c.Model.Value)))];

    private static ushort[] Actions(IDataManager data, ModelChara model)
    {
        const byte monster = 3;
        const int nameSize = 40;
        var path = model.Type == monster
            ? $"chara/monster/m{model.Model:D4}/animation/a0001/bt_common/resident/monster.pap"
            : $"chara/demihuman/d{model.Model:D4}/animation/a0001/bt_common/resident/demihuman.pap";
        if (!data.FileExists(path) || data.GetFile(path)?.Data is not { } file) return [];
        var count = BitConverter.ToInt16(file, 8);
        var first = BitConverter.ToInt32(file, 14);
        var names = Enumerable.Range(0, count).Select(i => System.Text.Encoding.ASCII.GetString(file, first + i * nameSize, nameSize).Split('\0')[0]).ToHashSet();
        return [.. Known.Where(k => names.Contains(k.Name)).Select(k => k.Timeline)];
    }
}
