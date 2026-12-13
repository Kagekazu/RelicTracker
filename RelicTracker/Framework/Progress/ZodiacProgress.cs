using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace RelicTracker.Framework;

// Storage from IDA: books in UIState.RelicNote and the Atma weapon's materia slots (0x140C346D0),
// light and Mahatma in a soulglazed weapon's spiritbond value (0x140B9C180, 0x140B9E5E0).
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

    // Relic sheet row of an Atma weapon; UIState.RelicNote.RelicId names the weapon a held book belongs to.
    public static uint RelicRow(uint atmaWeapon) =>
        GameSheets.English<Lumina.Excel.Sheets.Relic>().FirstOrDefault(relic => relic.ItemAtma.RowId == atmaWeapon).RowId;

    // Books in each category (Fire, Fall, Wind, Earth) for this Atma, from its Relic row.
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

    public static int BooksDone(uint atmaWeapon)
    {
        var item = Find(atmaWeapon);
        if (item == null)
        {
            return 0;
        }

        var done = 0;
        for (byte slot = 0; slot < 4; slot++)
        {
            if (item->Materia[slot] != 0)
            {
                done += item->MateriaGrades[slot] + 1;
            }
        }

        return done;
    }

    // Books finished in one category (Fire, Fall, Wind, Earth): that materia slot's grade + 1 (0x140C346D0).
    public static int BooksInCategory(uint atmaWeapon, int category)
    {
        var item = Find(atmaWeapon);
        return item == null || item->Materia[category] == 0 ? 0 : item->MateriaGrades[category] + 1;
    }

    // The game's rule (0x140C337F0): each of the four book groups is full when its slot's count matches the Relic sheet.
    public static bool BooksComplete(uint atmaWeapon)
    {
        var item = Find(atmaWeapon);
        if (item == null || Groups(atmaWeapon) is not { } groups)
        {
            return false;
        }

        for (byte slot = 0; slot < groups.Length; slot++)
        {
            var done = item->Materia[slot] != 0 ? item->MateriaGrades[slot] + 1 : 0;
            if (done != groups[slot])
            {
                return false;
            }
        }

        return true;
    }

    public static int? Light(uint novusWeapon) => Soulglazed(novusWeapon) is { } value ? Math.Min(value, FullLight) : null;

    public static (int Mahatma, int Resonance, bool Complete)? Mahatma(uint zodiacWeapon)
    {
        return Soulglazed(zodiacWeapon) is { } value ? DecodeMahatma(value) : null;
    }

    // Raw Mahatma value on the Zodiac weapon; null until the first Mahatma sets the relic flag.
    public static int? MahatmaValue(uint zodiacWeapon) => Soulglazed(zodiacWeapon);

    // Remon's rule (MagiciteShop pc 106-191): the next Mahatma is sold when none is attached or the attached one is full.
    public static bool NeedsMahatma(int? value) =>
        value is not { } work || (work < MahatmaComplete && work % MahatmaStride == ResonancePerMahatma);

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

    private static InventoryItem* Find(uint itemId)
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

    // The Sphere Scrolls that make this Novus weapon (a Paladin's sword and shield each have one) and how far they are filled.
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

    private static int Bits(uint value, int first, int count)
    {
        var set = 0;
        for (var bit = first; bit < first + count; bit++)
        {
            set += (int)((value >> bit) & 1);
        }

        return set;
    }
}
