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

    public readonly record struct Book(uint NoteId, int Kills, int KillsNeeded, int Dungeons, int Fates, int Leves);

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
                kills += Math.Min(count, note.MonsterProgress[index]);
            }
        }

        var objectives = (uint)note.ObjectiveProgress;
        return new(note.RelicNoteId, kills, needed, Bits(objectives, 0, 4), Bits(objectives, 4, 3), Bits(objectives, 7, 3));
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

    // The game's rule (0x140C337F0): each of the four book groups is full when its slot's count matches the Relic sheet.
    public static bool BooksComplete(uint atmaWeapon)
    {
        var item = Find(atmaWeapon);
        var row = GameSheets.English<Lumina.Excel.Sheets.Relic>().FirstOrDefault(relic => relic.ItemAtma.RowId == atmaWeapon);
        if (item == null || row.RowId == 0)
        {
            return false;
        }

        uint[][] groups =
        [
            [row.NoteMain0.RowId, row.NoteSub0.RowId, row.NoteSelection10.RowId],
            [row.NoteMain1.RowId, row.NoteSub1.RowId, row.NoteSelection1.RowId],
            [row.NoteMain2.RowId, row.NoteSub2.RowId],
            [row.NoteSelection3.RowId],
        ];
        for (byte slot = 0; slot < groups.Length; slot++)
        {
            var done = item->Materia[slot] != 0 ? item->MateriaGrades[slot] + 1 : 0;
            if (done != groups[slot].Count(note => note != 0))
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
