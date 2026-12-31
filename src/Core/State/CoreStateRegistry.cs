namespace BoscaliSummer.Core.State;

internal static class CoreStateRegistry
{
    private static bool registered;

    internal static void EnsureRegistered()
    {
        if (registered) return;
        registered = true;

        StateHub.Register(nameof(HudBus), HudBus.ResetForScene, HudBus.ClearBindings);
        StateHub.Register(nameof(WeatherState), WeatherState.ResetForScene, WeatherState.ClearBindings);
        StateHub.Register(nameof(WingRosterState), WingRosterState.ResetForScene, WingRosterState.ClearBindings);
        StateHub.Register(nameof(PilotTierState), PilotTierState.ResetForScene, PilotTierState.ClearBindings);
        StateHub.Register(nameof(TheaterState), TheaterState.ResetForScene, TheaterState.ClearBindings);
        StateHub.Register(nameof(JobBoardState), JobBoardState.ResetForScene, JobBoardState.ClearBindings);
        StateHub.Register(nameof(SupportFrontState), SupportFrontState.ResetForScene, SupportFrontState.ClearBindings);
        StateHub.Register(nameof(CommandOverlayState), CommandOverlayState.ResetForScene, CommandOverlayState.ClearBindings);
        StateHub.Register(nameof(TacBoardState), TacBoardState.ResetForScene, TacBoardState.ClearBindings);
        StateHub.Register(nameof(CockpitState), CockpitState.ResetForScene, CockpitState.ClearBindings);
        StateHub.Register(nameof(AircraftCapabilityState), AircraftCapabilityState.ResetForScene, AircraftCapabilityState.ClearBindings);
        StateHub.Register(nameof(CommsState), CommsState.ResetForScene, CommsState.ClearBindings);
        StateHub.Register(nameof(RadioState), RadioState.ResetForScene, RadioState.ClearBindings);
        StateHub.Register(nameof(MissionState), MissionState.ResetForScene, MissionState.ClearBindings);
        StateHub.Register(nameof(SessionState), SessionState.ResetForScene, SessionState.ClearBindings);
        StateHub.Register(nameof(ProgressionState), ProgressionState.ResetForScene, ProgressionState.ClearBindings);
        StateHub.Register(nameof(BaseBenefitState), BaseBenefitState.ResetForScene, BaseBenefitState.ClearBindings);
        StateHub.Register(nameof(SecondaryObjectivesState), SecondaryObjectivesState.ResetForScene, SecondaryObjectivesState.ClearBindings);
        StateHub.Register(nameof(LandingZoneState), LandingZoneState.ResetForScene, LandingZoneState.ClearBindings);
        StateHub.Register(nameof(WarState), WarState.ResetForScene, WarState.ClearBindings);
        StateHub.Register(nameof(WarResources), WarResources.ResetForScene, WarResources.ClearBindings);
        StateHub.Register(nameof(Sa74ControlState), Sa74ControlState.ResetForScene, Sa74ControlState.ClearBindings);
        StateHub.Register(nameof(UnitControlState), UnitControlState.ResetForScene, UnitControlState.ClearBindings);
        StateHub.Register(nameof(UnitCockpitState), UnitCockpitState.ResetForScene, UnitCockpitState.ClearBindings);
        StateHub.Register(nameof(Ex3ControlState), Ex3ControlState.ResetForScene, Ex3ControlState.ClearBindings);
        StateHub.Register(nameof(OnFootState), OnFootState.ResetForScene, OnFootState.ClearBindings);
        StateHub.Register(nameof(DroneRailState), DroneRailState.ResetForScene, DroneRailState.ClearBindings);
        StateHub.Register(nameof(SubmarineState), SubmarineState.ResetForScene, SubmarineState.ClearBindings);
        StateHub.Register(nameof(ModularBaseState), ModularBaseState.ResetForScene, ModularBaseState.ClearBindings);
        StateHub.Register(nameof(MapRailState), MapRailState.ResetForScene, MapRailState.ClearBindings);
        StateHub.Register(nameof(NuclearCloudPlumes), NuclearCloudPlumes.Clear, NuclearCloudPlumes.Clear);
    }

    public static void ResetAll()
    {
        EnsureRegistered();
        StateHub.ResetAll();
    }

    public static void ClearAllBindings()
    {
        EnsureRegistered();
        StateHub.ClearAllBindings();
    }
}
