using Lumina.Excel.Sheets;
using RelicTracker.IPC;

namespace RelicTracker.Runner.Fates;

public sealed class GameWorldTravel : IWorldTravel
{
    public uint World => Svc.Objects.LocalPlayer?.CurrentWorld.RowId ?? 0;

    public uint Territory => Svc.ClientState.TerritoryType;

    public string? Visit(uint world) => MappingTheRealmIpc.TryVisitWorld(world, out var error) ? null : error;

    public bool Travelling => MappingTheRealmIpc.IsTravelling();

    public bool TravelStopped => MappingTheRealmIpc.RouteStopped;

    public string? TravelError => MappingTheRealmIpc.RouteError();

    public void StopTravel() => MappingTheRealmIpc.StopOurs();

    public static IReadOnlyList<uint> OtherWorlds()
    {
        if (Svc.Objects.LocalPlayer?.CurrentWorld.ValueNullable is not { } here)
        {
            return [];
        }

        // Unknown0 is the world's data center; DataCenter is the same for a whole region.
        return
        [
            .. Svc.Data.GetExcelSheet<World>()
                .Where(world => world.IsPublic && world.RowId != here.RowId && world.DataCenter.Value.Region.RowId == here.DataCenter.Value.Region.RowId)
                .OrderBy(world => world.Unknown0 != here.Unknown0)
                .ThenBy(world => world.Unknown0)
                .Select(world => world.RowId),
        ];
    }
}
