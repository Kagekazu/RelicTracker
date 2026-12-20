using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace RelicTracker.Framework;

// Books are stored in the Atma weapon's materia slots (IDA 0x140C346D0), light and Mahatma in spiritbond (0x140B9C180, 0x140B9E5E0).
public static unsafe class ZodiacProgress
{
    public const int FullLight = 2000;
    public const int MahatmaCount = 12;
    public const int ResonancePerMahatma = 80;
    private const int MahatmaStride = 500;
    private const int MahatmaComplete = 5580;

    // Objectives: bits 0-2 dungeons, 4-6 FATEs, 7-9 leves (UIState.RelicNote.ObjectiveProgress).
    public readonly record struct Book(uint NoteId, uint RelicId, int Kills, int KillsNeeded, int Dungeons, int Fates, int Leves, int[] KillsBySlot, uint Objectives)
    {
        public bool DungeonDone(int index) => (Objectives & (1u << index)) != 0;

        public bool FateDone(int index) => (Objectives & (1u << (4 + index))) != 0;

        public bool LeveDone(int index) => (Objectives & (1u << (7 + index))) != 0;
    }

    private static readonly InventoryType[] Containers =
    [
        InventoryType.EquippedItems, InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3,
        InventoryType.Inventory4, InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand,
    ];

    public static Book? CurrentBook()
    {
        var state = UIState.Instance();
        if (state == null || state->RelicNote.RelicNoteId == 0)
        {
            return null;
        }

        var note = state->RelicNote;
        var kills = 0;
        var needed = 0;
        var bySlot = new int[10];
        if (GameSheets.English<Lumina.Excel.Sheets.RelicNote>().GetRowOrDefault(note.RelicNoteId) is { } row)
        {
            for (var index = 0; index < row.MonsterNoteTargetCommon.Count; index++)
            {
                if (row.MonsterNoteTargetCommon[index].RowId == 0)
                {
                    continue;
                }

                var count = (int)row.MonsterCount[index];
                needed += count;
                bySlot[index] = Math.Min(count, note.MonsterProgress[index]);
                kills += bySlot[index];
            }
        }

        var objectives = (uint)note.ObjectiveProgress;
        return new(note.RelicNoteId, note.RelicId, kills, needed, Bits(objectives, 0, 4), Bits(objectives, 4, 3), Bits(objectives, 7, 3), bySlot, objectives);
    }

    public static bool Finished(Book progress, ZodiacBook book) =>
        progress.Kills >= progress.KillsNeeded
        && Enumerable.Range(0, book.Dungeons.Count).All(progress.DungeonDone)
        && Enumerable.Range(0, book.Fates.Count).All(progress.FateDone)
        && Enumerable.Range(0, book.Leves.Count).All(progress.LeveDone);

    public static uint RelicRow(uint atmaWeapon) =>
        GameSheets.English<Lumina.Excel.Sheets.Relic>().FirstOrDefault(relic => relic.ItemAtma.RowId == atmaWeapon).RowId;

    public static int[]? Groups(uint atmaWeapon)
    {
        var row = GameSheets.English<Lumina.Excel.Sheets.Relic>().FirstOrDefault(relic => relic.ItemAtma.RowId == atmaWeapon);
        if (row.RowId == 0)
        {
            return null;
        }

        uint[][] groups =
        [
            [row.NoteMain0.RowId, row.NoteSub0.RowId, row.NoteSelection10.RowId],
            [row.NoteMain1.RowId, row.NoteSub1.RowId, row.NoteSelection1.RowId],
            [row.NoteMain2.RowId, row.NoteSub2.RowId],
            [row.NoteSelection3.RowId],
        ];
        return [.. groups.Select(group => group.Count(note => note != 0))];
    }

    public static int BooksDone(uint atmaWeapon) => Enumerable.Range(0, 4).Sum(category => BooksInCategory(atmaWeapon, category));

    public static int BooksInCategory(uint atmaWeapon, int category)
    {
        var item = Find(atmaWeapon);
        return item == null || item->Materia[category] == 0 ? 0 : item->MateriaGrades[category] + 1;
    }

    // Same rule as the game (IDA 0x140C337F0).
    public static bool BooksComplete(uint atmaWeapon) =>
        Groups(atmaWeapon) is { } groups && groups.Select((books, category) => BooksInCategory(atmaWeapon, category) == books).All(full => full);

    public static int? Light(uint novusWeapon) => Soulglazed(novusWeapon) is { } value ? Math.Min(value, FullLight) : null;

    public static (int Mahatma, int Resonance, bool Complete)? Mahatma(uint zodiacWeapon)
    {
        return Soulglazed(zodiacWeapon) is { } value ? DecodeMahatma(value) : null;
    }

    public static int? MahatmaValue(uint zodiacWeapon) => Soulglazed(zodiacWeapon);

    // Same rule as Remon's script (MagiciteShop): none attached, or the attached one is full. A new Zodiac weapon already has the relic flag at 0; buying the first one sets 1.
    public static bool NeedsMahatma(int? value) =>
        value is not { } work || work == 0 || (work < MahatmaComplete && work % MahatmaStride == ResonancePerMahatma);

    public static (int Mahatma, int Resonance, bool Complete) DecodeMahatma(int value)
    {
        value = Math.Min(value, MahatmaComplete);
        return (value / MahatmaStride + 1, Math.Min(value % MahatmaStride, ResonancePerMahatma), value >= MahatmaComplete);
    }

    private static int? Soulglazed(uint itemId)
    {
        var item = Find(itemId);
        return item != null && (item->Flags & InventoryItem.ItemFlags.Relic) != 0 ? item->SpiritbondOrCollectability : null;
    }

    internal static InventoryItem* Find(uint itemId)
    {
        var manager = InventoryManager.Instance();
        if (manager == null || itemId == 0)
        {
            return null;
        }

        foreach (var type in Containers)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null)
            {
                continue;
            }

            for (var index = 0; index < container->Size; index++)
            {
                var item = container->GetInventorySlot(index);
                if (item != null && item->ItemId == itemId)
                {
                    return item;
                }
            }
        }

        return null;
    }

    public static (uint Item, bool Held, int Infused, int Limit) Scroll(IReadOnlyCollection<uint> novus)
    {
        (uint Item, bool Held, int Infused, int Limit) total = default;
        foreach (var row in GameSheets.English<Lumina.Excel.Sheets.Relic3>().Where(row => novus.Contains(row.ItemNovus.RowId)))
        {
            var item = Find(row.ItemScroll.RowId);
            total = (total.Item == 0 ? row.ItemScroll.RowId : total.Item, total.Held || item != null, total.Infused, total.Limit + row.MateriaLimit);
            for (var slot = 0; item != null && slot < 5; slot++)
            {
                total.Infused += ScrollPoints(item->Materia[slot], item->MateriaGrades[slot], ScrollMateria.Value);
            }
        }

        return total;
    }

    public static int[]? ScrollStats(uint scroll)
    {
        var item = Find(scroll);
        if (item == null)
        {
            return null;
        }

        var infused = new int[ScrollMateria.Value.Length - 1];
        for (var slot = 0; slot < 5; slot++)
        {
            var stat = Array.FindIndex(ScrollMateria.Value, stat => item->Materia[slot] != 0 && stat.Contains(item->Materia[slot]));
            if (stat > 0)
            {
                infused[stat - 1] = ScrollPoints(item->Materia[slot], item->MateriaGrades[slot], ScrollMateria.Value);
            }
        }

        return infused;
    }

    private static readonly Lazy<ushort[][]> ScrollMateria = new(() =>
        [.. GameSheets.English<Lumina.Excel.Sheets.Relic3Materia>().Select(row => new[] { row.Unknown1, row.Unknown2, row.Unknown3, row.Unknown4, row.Unknown5 })]);

    // A scroll slot counts past the ten materia grades by moving to the next materia of its stat (IDA 0x140C36360).
    public static int ScrollPoints(ushort materia, byte grade, IEnumerable<ushort[]> stats) =>
        materia == 0 ? 0 : stats.Select(stat => Array.IndexOf(stat, materia)).Where(step => step >= 0).Select(step => grade + (10 * step) + 1).FirstOrDefault();

    public static int Melded(uint weapon, uint materiaItem)
    {
        var item = Find(weapon);
        var count = 0;
        for (var slot = 0; item != null && slot < 5; slot++)
        {
            if (item->Materia[slot] != 0 && GameSheets.English<Lumina.Excel.Sheets.Materia>().GetRowOrDefault(item->Materia[slot]) is { } row
                && row.Item[item->MateriaGrades[slot]].RowId == materiaItem)
            {
                count++;
            }
        }

        return count;
    }

    private static int Bits(uint value, int first, int count) => System.Numerics.BitOperations.PopCount((value >> first) & ((1u << count) - 1));
}
