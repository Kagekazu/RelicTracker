using FFXIVClientStructs.FFXIV.Client.Game;

namespace RelicTracker.Framework;

public static unsafe class PhantomProgress
{
    public const uint AetherQuest = 70917;
    public const int FullAether = 10_000;
    public const uint CrystalPaste = 50059;
    public const uint PasteQuest = 5455;
    private const ushort AetherTodo = 5381;

    // Green, blue, red, yellow, as the server last sent them (QuestCustomTodo row 70917); null until they arrive.
    public static int[]? Aether()
    {
        var manager = QuestCustomTodoManager.Instance();
        if (manager == null || !manager->QuestIds[..manager->QuestCount].Contains(AetherTodo))
        {
            return null;
        }

        var aether = new int[4];
        for (byte index = 0; index < aether.Length; index++)
        {
            QuestCustomTodoProgress progress;
            manager->GetProgress(&progress, AetherTodo, index);
            aether[index] = progress.CurValue;
        }

        return aether;
    }

    // Gerolt takes 100, 200, 300 and 600 at quest sequences 1-4 (COST_USE_ITEM_SEQ1-4).
    public static int PasteDelivered(int sequence) => sequence switch
    {
        <= 1 => 0,
        2 => 100,
        3 => 300,
        4 => 600,
        _ => 1200,
    };
}
