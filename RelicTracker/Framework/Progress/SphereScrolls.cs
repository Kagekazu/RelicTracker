using Lumina.Excel;
using Lumina.Excel.Sheets;
using RelicTracker.Runner.Scrolls;

namespace RelicTracker.Framework;

public sealed record SphereScroll(uint Item, int Limit, IReadOnlyList<ScrollStat> Stats);

// The game's infusion rules (IDA 0x140C35AD0 grade, 0x140C36D90 chance, 0x140C360C0 cap) read from its sheets.
public static class SphereScrolls
{
    private const int Grades = 4;

    public static SphereScroll? Of(ExcelModule excel, uint novus)
    {
        if (excel.GetSheet<Relic3>().FirstOrDefault(entry => entry.ItemNovus.RowId == novus) is not { RowId: not 0 } row || row.Unknown0 is < 0 or > 2)
        {
            return null;
        }

        var rates = excel.GetSheet<Relic3Rate>();
        var patterns = excel.GetSheet<Relic3RatePattern>();
        List<ScrollStat> stats = [];
        foreach (var entry in excel.GetSheet<Relic3Materia>().Where(entry => entry.RowId != 0))
        {
            var materia = excel.GetSheet<Materia>().GetRow(entry.Unknown0);
            var param = materia.BaseParam.RowId;
            var column = row.Unknown0 switch { 0 => entry.Unknown6, 1 => entry.Unknown7, _ => entry.Unknown8 };
            var pattern = patterns.GetRow((uint)column);
            var weapon = row.ItemNovus.Value;
            var start = Enumerable.Range(0, weapon.BaseParam.Count).Where(index => weapon.BaseParam[index].RowId == param).Sum(index => weapon.BaseParamValue[index]);
            List<int> chances = [];
            List<int> grades = [];
            for (var points = start + 1; points <= Cap(excel, weapon, param); points++)
            {
                chances.Add(Rate(rates.GetRow((uint)points), column));
                grades.Add(new[] { pattern.Unknown0, pattern.Unknown1, pattern.Unknown2 }.Count(from => from <= points));
            }

            stats.Add(new(param, [.. Enumerable.Range(0, Grades).Select(grade => materia.Item[grade].RowId)], chances, grades));
        }

        return new(row.ItemScroll.RowId, row.MateriaLimit, stats);
    }

    private static int Cap(ExcelModule excel, Item weapon, uint param)
    {
        var stat = excel.GetSheet<BaseParam>().GetRow(param);
        var level = weapon.LevelItem.Value;
        int perLevel = param switch
        {
            6 => level.Piety,
            19 => level.Tenacity,
            22 => level.DirectHitRate,
            27 => level.CriticalHit,
            44 => level.Determination,
            45 => level.SkillSpeed,
            46 => level.SpellSpeed,
            _ => 0,
        };
        int slot = weapon.EquipSlotCategory.RowId switch
        {
            1 => stat.OneHandWeaponPercent,
            2 => stat.OffHandPercent,
            13 => stat.TwoHandWeaponPercent,
            _ => 0,
        };
        return ((perLevel * slot * stat.MeldParam[weapon.BaseParamModifier] / 1_000) + 50) / 100;
    }

    private static int Rate(Relic3Rate row, int column) => column switch
    {
        0 => row.Unknown0,
        1 => row.Unknown1,
        2 => row.Unknown2,
        3 => row.Unknown3,
        4 => row.Unknown4,
        5 => row.Unknown5,
        6 => row.Unknown6,
        7 => row.Unknown7,
        _ => row.Unknown8,
    };
}
