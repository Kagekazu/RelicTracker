using ECommons;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner;

// AgentAWMakingSpiritGrow: IDA 0x140F28310 (callbacks), 0x140F28F20 (stats), game 2026.11.25.
public static unsafe class GameGrowthWindow
{
    private const AgentId Agent = (AgentId)152;
    private const int Refreshing = 41;
    private const int WeaponCap = 52;
    private const int ShieldCap = 64;
    private const int OldScale = 69;
    private const int Umbrite = 72;
    private const int Sand = 76;
    private const int Treated = 80;
    private const int WeaponStats = 88;
    private const int ShieldStats = 188;
    private const int StatSize = 20;
    private const int StatCount = 5;
    private const int Mode = 288;
    private const int HasShield = 300;
    private const int ShieldTab = 301;
    private const int Waiting = 304;
    private const int Question = 320;

    public static bool IsOpen => TryGet(out _, out _);

    // Null in the reallocation window, and for growth from before the game's rework.
    public static GrowthState? Read()
    {
        if (!TryGet(out _, out var agent) || *(int*)(agent + Mode) != 0 || agent[OldScale] != 0)
        {
            return null;
        }

        var shield = agent[HasShield] != 0;
        return new(
            *(int*)(agent + Waiting) == 0 && agent[Refreshing] == 0 && *(int*)(agent + Question) == 0,
            agent[ShieldTab] != 0,
            *(int*)(agent + Sand),
            *(int*)(agent + Umbrite),
            *(int*)(agent + Treated),
            Stats(agent + WeaponStats),
            *(int*)(agent + WeaponCap),
            shield ? Stats(agent + ShieldStats) : [],
            shield ? *(int*)(agent + ShieldCap) : 0);
    }

    public static void Do(GrowthMove move, int index, int value)
    {
        if (TryGet(out var addon, out _))
        {
            Callback.Fire(addon, true, (int)move, index, value);
        }
    }

    public static void Close()
    {
        if (TryGet(out var addon, out _))
        {
            Callback.Fire(addon, true, -1);
        }
    }

    private static GrowthStat[] Stats(byte* first)
    {
        var stats = new GrowthStat[StatCount];
        for (var index = 0; index < StatCount; index++)
        {
            var stat = (int*)(first + (index * StatSize));
            stats[index] = new((uint)stat[0], stat[1], stat[2], stat[4]);
        }

        return stats;
    }

    private static bool TryGet(out AtkUnitBase* addon, out byte* agent)
    {
        agent = (byte*)AgentModule.Instance()->GetAgentByInternalId(Agent);
        return GenericHelpers.TryGetAddonByName("AWMakingSpiritGrow", out addon) && GenericHelpers.IsAddonReady(addon) && agent != null;
    }
}
