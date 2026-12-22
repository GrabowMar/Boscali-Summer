using BoscaliSummer.Tests.Suites;

namespace BoscaliSummer.Tests;

internal static class Program
{
    public static int Main(string[] args)
    {
        ModuleGraphTests.Run();
        SettingsTests.Run();
        FlightAiTests.Run();
        TacticalAiTests.Run();
        PilotTierTests.Run();
        StrategicAiTests.Run();
        NetTests.Run();
        ArchitectureGuardTests.Run();
        DomainLogicTests.Run();
        ContentManifestTests.Run();
        WarSpineTests.Run();
        WarOverhaulDomainTests.Run();
        GroupLifecycleTests.Run();
        GeneralAiTests.Run();
        AirFormationDirectorTests.Run();
        AirFlightTests.Run();
        AirCommanderTests.Run();
        UnitLobotomyTests.Run();
        BattlefieldTests.Run();
        WarTickTests.Run();
        OpsDomainTests.Run();
        OpsBaseTests.Run();
        AuthorizationTests.Run();
        OpsEconomyTests.Run();
        UiPureTests.Run();
        Sv78DomainTests.Run();
        SkywellDomainTests.Run();
        Rh68DomainTests.Run();
        TuningDomainTests.Run();
        HangarRosterTests.Run();
        AnomalyDomainTests.Run();
        Sa74DomainTests.Run();
        Kr37DomainTests.Run();
        Hx42Tests.Run();
        Cb43DomainTests.Run();
        ClauseNineTests.Run();
        Ch56Tests.Run();
        Fs76Tests.Run();
        MegaplaneDamageTests.Run();
        AircraftThrustTests.Run();
        AircraftUiBootTests.Run();
        CloudReducedTests.Run();
        BuildingDamageTests.Run();
        MapCodecTests.Run();
        StationFitTests.Run();
        VanguardOrdnanceTests.Run();
        DroneInventoryTests.Run();
        AudioSystemTests.Run();
        OceanDomainTests.Run();
        OceanFoamFieldTests.Run();
        ContrailTests.Run();
        VapourTests.Run();
        SpeedbrakeTests.Run();
        ExternalHudBridgeTests.Run();
        HudBootTests.Run();
        HudNoticeTests.Run();
        SmokeVolumeTests.Run();
        UnitControlTests.Run();
        HomeOrbitHoldTests.Run();
        GroundDomainTests.Run();
        SunOcclusionTests.Run();
        MapClickRulesTests.Run();
        RadialMenuDeclutterTests.Run();
        EngineHeapFixTests.Run();
        EngineJobFixTests.Run();
        StrOrdersTests.Run();
        StrMapTests.Run();
        return TestRunner.Summary();
    }
}
