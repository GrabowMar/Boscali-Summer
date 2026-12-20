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
        StrategicAiTests.Run();
        NetTests.Run();
        ArchitectureGuardTests.Run();
        DomainLogicTests.Run();
        ContentManifestTests.Run();
        WarSpineTests.Run();
        OpsDomainTests.Run();
        OpsBaseTests.Run();
        AuthorizationTests.Run();
        UiPureTests.Run();
        Sv78DomainTests.Run();
        TuningDomainTests.Run();
        AnomalyDomainTests.Run();
        Sa74DomainTests.Run();
        Kr37DomainTests.Run();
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
        SmokeVolumeTests.Run();
        return TestRunner.Summary();
    }
}
