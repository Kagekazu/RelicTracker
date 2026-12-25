using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

// AgentMandervilleWeapon and its Occultum twin: IDA 0x140A5B2A0 and 0x140A99B20, game 2026.11.25.
public static unsafe class GameStatWindow
{
    private const int DataPointer = 48;
    private const int Weapon = 16;
    private const int Adjusting = 568;
    private const int Picks = 570;
    private const int Question = 576;
    private const int PickCallback = 11;

    private static readonly (AgentId Agent, string Addon, uint Question)[] Windows =
    [
        (AgentId.MandervilleWeapon, "MandervilleWeapon", 15850),
        (AgentId.MKDRelicGrowth3Customize, "MKDRelicGrowth3Customize", 15869),
    ];

    public static bool HasChoice(uint weapon) => Options(weapon).Count > 0;

    // False when no window for a new weapon is open, or when it shows something that isn't ours to answer.
    public static bool Handle(IReadOnlyList<uint> stats, Func<uint, string, bool> isQuestion)
    {
        foreach (var (agentId, name, question) in Windows)
        {
            var agent = (byte*)AgentModule.Instance()->GetAgentByInternalId(agentId);
            if (agent == null || *(byte**)(agent + DataPointer) is var data && data == null
                || !GenericHelpers.TryGetAddonByName<AtkUnitBase>(name, out var addon) || !GenericHelpers.IsAddonReady(addon))
            {
                continue;
            }

            if (data[Adjusting] != 0 || RelicStats.Choose(Options(*(uint*)(data + Weapon)), stats) is not { } chosen)
            {
                return false;
            }

            var dialog = *(uint*)(data + Question);
            if (dialog == 0)
            {
                Callback.Fire(addon, true, PickCallback, chosen[0], chosen[1], chosen[2]);
                return true;
            }

            if (data[Picks] != chosen[0] || data[Picks + 1] != chosen[1] || data[Picks + 2] != chosen[2])
            {
                return false;
            }

            if (!GenericHelpers.TryGetAddonMaster<AddonMaster.SelectYesno>("SelectYesno", out var yesNo) || !yesNo.IsAddonReady)
            {
                return true;
            }

            if (yesNo.Base->Id != dialog || !isQuestion(question, yesNo.Text))
            {
                return false;
            }

            yesNo.Yes();
            return true;
        }

        return false;
    }

    private static IReadOnlyList<uint> Options(uint weapon) =>
        weapon != 0 && Svc.Data.GetExcelSheet<MandervilleWeaponEnhance>().GetRowOrDefault(weapon) is { } row
            ? [.. row.Materias.Select(option => option.Materia.ValueNullable?.BaseParam.RowId ?? 0)]
            : [];
}
