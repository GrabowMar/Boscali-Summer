namespace BoscaliSummer.Core.State;

internal static class CoreStateRegistry
{
    public static void ResetAll()
    {
        HudBus.ResetForScene();
        WeatherState.ResetForScene();
        WingRosterState.ResetForScene();
        TheaterState.ResetForScene();
        JobBoardState.ResetForScene();
        SupportFrontState.ResetForScene();
        CommandOverlayState.ResetForScene();
        CockpitState.ResetForScene();
        AircraftCapabilityState.ResetForScene();
        CommsState.ResetForScene();
        RadioState.ResetForScene();
        MissionState.ResetForScene();
        ProgressionState.ResetForScene();
        BaseBenefitState.ResetForScene();
        SecondaryObjectivesState.ResetForScene();
        LandingZoneState.ResetForScene();
        ObservationState.ResetForScene();
        WarState.ResetForScene();
        Sa74ControlState.ResetForScene();
        NuclearCloudPlumes.Clear();
    }

    public static void ClearAllBindings()
    {
        HudBus.Unbind();
        WeatherState.ClearBindings();
        WingRosterState.ClearBindings();
        TheaterState.ClearBindings();
        JobBoardState.ClearBindings();
        SupportFrontState.ClearBindings();
        CommandOverlayState.ClearBindings();
        TacBoardState.Unbind();
        CockpitState.ClearBindings();
        AircraftCapabilityState.ClearBindings();
        CommsState.ClearBindings();
        RadioState.ClearBindings();
        MissionState.ClearBindings();
        ProgressionState.ClearBindings();
        BaseBenefitState.ClearBindings();
        SecondaryObjectivesState.ClearBindings();
        LandingZoneState.ClearBindings();
        ObservationState.ClearBindings();
        WarState.ClearBindings();
        Sa74ControlState.ClearBindings();
        NuclearCloudPlumes.Clear();
    }
}
