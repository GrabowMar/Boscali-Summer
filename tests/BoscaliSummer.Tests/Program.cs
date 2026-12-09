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
        UiPureTests.Run();
        X76DomainTests.Run();
        return TestRunner.Summary();
    }
}
