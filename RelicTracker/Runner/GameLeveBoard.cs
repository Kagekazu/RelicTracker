using ECommons;
using ECommons.UIHelpers.AddonMasterImplementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

// IDA 0x141013AA0, 0x141013DE0, 0x1411F55B0: two values per row, leve << 4 (2 = heading); callback 13 (row, leve) selects.
public static unsafe class GameLeveBoard
{
    private const int Rows = 25;
    private const int Ids = 26;
    private const int Heading = 2;
    private const int Selected = 1489;
    private const int JournalSize = 16;
    private const int StartedFlag = 0x20;

    private static readonly uint[] BattleKinds = [1, 8, 9, 10, 11]; // Sweep, Round, Guide, Orb, Hunt
    private const uint GuideKind = 9;
    private static readonly uint[] CompanyKinds = [1, 2, 3, 5]; // Protection, Interception, Penetration, Summon

    public static bool CanDo(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve) is { } row
        && (row.LeveAssignmentType.RowId == 1
            ? Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.BattleLeve>().GetRowOrDefault(row.DataId.RowId) is { } battle && BattleKinds.Contains(battle.Rule.RowId)
            : Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.CompanyLeve>().GetRowOrDefault(row.DataId.RowId) is { } company && CompanyKinds.Contains(company.Rule.RowId));

    public static bool Guides(uint leve) => Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Leve>().GetRowOrDefault(leve) is { LeveAssignmentType.RowId: 1 } row
        && Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.BattleLeve>().GetRowOrDefault(row.DataId.RowId)?.Rule.RowId == GuideKind;

    public static bool Held(uint leve) => QuestManager.Instance() is var quests && quests != null && quests->GetLeveQuestById((ushort)leve) != null;

    public static bool Started(uint leve) => QuestManager.Instance() is var quests && quests != null
        && quests->GetLeveQuestById((ushort)leve) is var work && work != null && (work->Flags & StartedFlag) != 0;

    public static int Allowances => QuestManager.Instance() is var quests && quests != null ? quests->NumLeveAllowances : 0;

    public static int JournalRoom => QuestManager.Instance() is var quests && quests != null ? JournalSize - quests->NumAcceptedLeveQuests : 0;

    // The levemete menu reopens a few seconds after accepting; the talk only ends when the player is free again.
    public static bool Closed => !Ready("GuildLeve", out _) && !Ready("SelectString", out _) && !GenericHelpers.IsOccupied();

    public static List<uint> Offered()
    {
        List<uint> leves = [];
        if (Ready("GuildLeve", out var board) && board->AtkValuesCount > Selected)
        {
            for (var index = 0; index < Math.Min(board->AtkValues[Rows].UInt, 300u); index++)
            {
                if (LeveAt(board, index) is var leve and not 0)
                {
                    leves.Add(leve);
                }
            }
        }

        return leves;
    }

    private static uint LeveAt(AtkUnitBase* board, int row) =>
        board->AtkValues[Ids + (row * 2)].UInt is var value && (value & Heading) == 0 ? value >> 4 : 0;

    public static bool Step(uint leve)
    {
        if (!Ready("GuildLeve", out var board) || board->AtkValuesCount <= Selected || board->AtkValues[Rows].UInt == 0)
        {
            return true;
        }

        if (Held(leve))
        {
            Callback.Fire(board, true, -1);
            return true;
        }

        var row = -1;
        for (var index = 0; index < Math.Min(board->AtkValues[Rows].UInt, 300u); index++)
        {
            if (LeveAt(board, index) == leve)
            {
                row = index;
                break;
            }
        }

        if (row < 0)
        {
            Callback.Fire(board, true, -1);
            return false;
        }

        if (board->AtkValues[Selected].UInt == leve
            && GenericHelpers.TryGetAddonMaster<AddonMaster.JournalDetail>("JournalDetail", out var detail) && detail.IsAddonReady)
        {
            detail.AcceptMap();
        }
        else
        {
            Callback.Fire(board, true, 13, row, (int)leve);
        }

        return true;
    }

    // An accepted leve leaves the list before the journal shows it, so a leve seen once still counts as offered.
    public static bool NotOffered(IReadOnlyList<uint> leves, uint leve, ref bool seen)
    {
        seen |= leves.Contains(leve);
        return leves.Count > 0 && !seen;
    }

    public static void CompleteReward()
    {
        if (GenericHelpers.TryGetAddonMaster<AddonMaster.JournalResult>("JournalResult", out var result) && result.IsAddonReady)
        {
            result.Complete();
        }
    }

    private static bool Ready(string name, out AtkUnitBase* addon) =>
        GenericHelpers.TryGetAddonByName(name, out addon) && GenericHelpers.IsAddonReady(addon);
}
