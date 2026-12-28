using System;
using BoscaliSummer.Features.Theater.Patches;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// Installs the cheaper AI for performance: lists the patches that throttle or put to sleep ground vehicle, helicopter and
/// aircraft logic, and starts the runtime they consult.
/// </summary>
internal sealed class UnitLobotomyUnit : ExtensionUnit
{
    public override string UnitId => "unit-lobotomy";

    public override Type[] PatchTypes => new[]
    {
        typeof(PathfindingAbeamArrivalPatch),
        typeof(GroundVehicleBumpReverseSettlePatch),
        typeof(RepairerAntiHijackPatch),
        typeof(GroundFollowerSteeringPatch),
        typeof(GroundCheckObstaclesLobotomyPatch),
        typeof(GroundObstaclesJobLobotomyPatch),
        typeof(GroundVehicleSleepPatch),
        typeof(GroundVehicleDamageWakePatch),
        typeof(GroundSettledPathfinderPatch),
        typeof(GroundFarLodNetSyncPatch),
        typeof(GroupSharedSensorPatch),
        typeof(MobileArtilleryDriveLobotomyPatch),
        typeof(RearmVehicleDriveLobotomyPatch),
        typeof(WreckCollectorFindWreckLobotomyPatch),
        typeof(WreckCollectorFindDepotLobotomyPatch),
        typeof(AirFixedWingOn10sLobotomyPatch),
        typeof(AirFixedWingOn5sLobotomyPatch),
        typeof(AirFixedWingOn1sLobotomyPatch),
        typeof(AirFixedWingFixedUpdateLobotomyPatch),
        typeof(AirHeloOn10sLobotomyPatch),
        typeof(AirHeloOn5sLobotomyPatch),
        typeof(AirHeloOn1sLobotomyPatch),
        typeof(AirHeloFixedUpdateLobotomyPatch),
        typeof(AirSimplePhysicsSetModePatch),
        typeof(AirSimplePhysicsCheckRadarAltPatch),
    };

    public override void Install(ModuleContext ctx)
    {
        var lobotomySettings = new UnitLobotomySettings(ctx);
        UnitLobotomyRuntime lobotomyRuntime = ctx.AddRunner(new UnitLobotomyRuntime(), TickMask.Frame, NetRole.Any, resetOrder: 45);
        lobotomyRuntime.Configure(lobotomySettings);
        ctx.BindState(
            lobotomyRuntime.Bind,
            () =>
            {
                lobotomyRuntime.Unbind();
                AirLobotomyBridge.Reset();
                GroundControlBridge.Reset();
            });
    }
}
