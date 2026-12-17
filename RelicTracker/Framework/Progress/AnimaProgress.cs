using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace RelicTracker.Framework;

// From IDA: unnamed singleton (PlayerState.ReadPacket, ActorControl 926): bytes 0-9 allocated stat points, 10 treated sand, 11 format flag, ushort +12 density.
public static unsafe class AnimaProgress
{
    public const int FullDensity = 2000;
    public const int GrowthCap = 180;
    private const uint DreamFulfilled = 67864;

    // shortcut: signature of the singleton's load in OpenAnimaWeapon5StatusAllocation, refresh it after a game patch breaks it.
    private const string StateSignature = "48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 84 C0 74 ?? 48 8B 4C 24 ?? BA 02 00 00 00";

    private static readonly Lazy<nint> State = new(() =>
    {
        try
        {
            if (Svc.SigScanner.TryGetStaticAddressFromSig(StateSignature, out var address))
            {
                return address;
            }
        }
        catch (Exception exception)
        {
            Svc.Log.Warning(exception, "Anima progress signature failed");
            return 0;
        }

        Svc.Log.Warning("Anima progress signature not found; density and growth stay hidden");
        return 0;
    });

    public static int? Density() => State.Value == 0 ? null : *(ushort*)(State.Value + 12);

    public static (int Allocated, int Treated)? Growth()
    {
        var manager = QuestManager.Instance();
        if (State.Value == 0 || manager == null || !manager->IsQuestAccepted(DreamFulfilled))
        {
            return null;
        }

        return DecodeGrowth(new ReadOnlySpan<byte>((byte*)State.Value, 12));
    }

    // Allocations made before the growth rework (byte 11 clear) still sit on the old 240 scale (IDA 0x140894A30), so they aren't shown.
    public static (int Allocated, int Treated)? DecodeGrowth(ReadOnlySpan<byte> state)
    {
        var allocated = 0;
        for (var index = 0; index < 10; index++)
        {
            allocated += state[index];
        }

        return state[11] == 0 && allocated > 0 ? null : (allocated, state[10]);
    }
}
