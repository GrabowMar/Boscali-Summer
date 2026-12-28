using System;
using System.Collections.Generic;
using System.Reflection;
using BoscaliSummer.Tests.Suites;

namespace BoscaliSummer.Tests;

internal static class Program
{
    // Runs first and in this order. A new suite needs no line here: AllSuites finds every *Tests class with a static Run().
    internal static readonly (string Name, Action Run)[] Suites =
    {
        (nameof(ModuleGraphTests), ModuleGraphTests.Run),
        (nameof(SettingsTests), SettingsTests.Run),
        (nameof(FlightAiTests), FlightAiTests.Run),
        (nameof(TacticalAiTests), TacticalAiTests.Run),
        (nameof(PilotTierTests), PilotTierTests.Run),
        (nameof(PlayerPilotTests), PlayerPilotTests.Run),
        (nameof(StrategicAiTests), StrategicAiTests.Run),
        (nameof(NetTests), NetTests.Run),
        (nameof(ArchitectureGuardTests), ArchitectureGuardTests.Run),
        (nameof(DomainLogicTests), DomainLogicTests.Run),
        (nameof(ContentManifestTests), ContentManifestTests.Run),
        (nameof(WarSpineTests), WarSpineTests.Run),
        (nameof(WarOverhaulDomainTests), WarOverhaulDomainTests.Run),
        (nameof(GroupLifecycleTests), GroupLifecycleTests.Run),
        (nameof(GeneralAiTests), GeneralAiTests.Run),
        (nameof(AirFormationDirectorTests), AirFormationDirectorTests.Run),
        (nameof(AirFlightTests), AirFlightTests.Run),
        (nameof(AirCommanderTests), AirCommanderTests.Run),
        (nameof(UnitLobotomyTests), UnitLobotomyTests.Run),
        (nameof(BattlefieldTests), BattlefieldTests.Run),
        (nameof(WarTickTests), WarTickTests.Run),
        (nameof(OpsDomainTests), OpsDomainTests.Run),
        (nameof(OpsBaseTests), OpsBaseTests.Run),
        (nameof(AuthorizationTests), AuthorizationTests.Run),
        (nameof(OpsEconomyTests), OpsEconomyTests.Run),
        (nameof(UiPureTests), UiPureTests.Run),
        (nameof(Sv78DomainTests), Sv78DomainTests.Run),
        (nameof(SkywellDomainTests), SkywellDomainTests.Run),
        (nameof(Rh68DomainTests), Rh68DomainTests.Run),
        (nameof(Km24DomainTests), Km24DomainTests.Run),
        (nameof(TuningDomainTests), TuningDomainTests.Run),
        (nameof(HangarRosterTests), HangarRosterTests.Run),
        (nameof(AnomalyDomainTests), AnomalyDomainTests.Run),
        (nameof(Sa74DomainTests), Sa74DomainTests.Run),
        (nameof(Kr37DomainTests), Kr37DomainTests.Run),
        (nameof(Hx42Tests), Hx42Tests.Run),
        (nameof(Qv7DomainTests), Qv7DomainTests.Run),
        (nameof(Cb43DomainTests), Cb43DomainTests.Run),
        (nameof(Vx77DomainTests), Vx77DomainTests.Run),
        (nameof(NightjarDomainTests), NightjarDomainTests.Run),
        (nameof(Tr59DomainTests), Tr59DomainTests.Run),
        (nameof(ClauseNineTests), ClauseNineTests.Run),
        (nameof(FathomTests), FathomTests.Run),
        (nameof(PalagliderTests), PalagliderTests.Run),
        (nameof(WingsuitTests), WingsuitTests.Run),
        (nameof(ClauseNineAboardTests), ClauseNineAboardTests.Run),
        (nameof(ClauseNineInsideTests), ClauseNineInsideTests.Run),
        (nameof(Ch56Tests), Ch56Tests.Run),
        (nameof(Uh14DomainTests), Uh14DomainTests.Run),
        (nameof(Fs76Tests), Fs76Tests.Run),
        (nameof(Fs9Tests), Fs9Tests.Run),
        (nameof(Uc48Tests), Uc48Tests.Run),
        (nameof(Jf45DomainTests), Jf45DomainTests.Run),
        (nameof(MegaplaneDamageTests), MegaplaneDamageTests.Run),
        (nameof(AirDeckMotionTests), AirDeckMotionTests.Run),
        (nameof(AircraftThrustTests), AircraftThrustTests.Run),
        (nameof(AircraftUiBootTests), AircraftUiBootTests.Run),
        (nameof(CloudReducedTests), CloudReducedTests.Run),
        (nameof(BuildingDamageTests), BuildingDamageTests.Run),
        (nameof(MapCodecTests), MapCodecTests.Run),
        (nameof(CaveRouteTests), CaveRouteTests.Run),
        (nameof(StationFitTests), StationFitTests.Run),
        (nameof(VanguardOrdnanceTests), VanguardOrdnanceTests.Run),
        (nameof(DroneInventoryTests), DroneInventoryTests.Run),
        (nameof(AudioSystemTests), AudioSystemTests.Run),
        (nameof(OceanDomainTests), OceanDomainTests.Run),
        (nameof(OceanFoamFieldTests), OceanFoamFieldTests.Run),
        (nameof(ContrailTests), ContrailTests.Run),
        (nameof(VapourTests), VapourTests.Run),
        (nameof(SpeedbrakeTests), SpeedbrakeTests.Run),
        (nameof(HeatMusicTests), HeatMusicTests.Run),
        (nameof(ExternalHudBridgeTests), ExternalHudBridgeTests.Run),
        (nameof(HudBootTests), HudBootTests.Run),
        (nameof(HudNoticeTests), HudNoticeTests.Run),
        (nameof(HudLayoutTests), HudLayoutTests.Run),
        (nameof(UnitControlTests), UnitControlTests.Run),
        (nameof(HomeOrbitHoldTests), HomeOrbitHoldTests.Run),
        (nameof(GroundDomainTests), GroundDomainTests.Run),
        (nameof(DroneRailTests), DroneRailTests.Run),
        (nameof(SunOcclusionTests), SunOcclusionTests.Run),
        (nameof(SkySystemTests), SkySystemTests.Run),
        (nameof(MapClickRulesTests), MapClickRulesTests.Run),
        (nameof(RadialMenuDeclutterTests), RadialMenuDeclutterTests.Run),
        (nameof(CameraViewMathTests), CameraViewMathTests.Run),
        (nameof(EngineHeapFixTests), EngineHeapFixTests.Run),
        (nameof(EngineJobFixTests), EngineJobFixTests.Run),
        (nameof(StrOrdersTests), StrOrdersTests.Run),
        (nameof(StrMapTests), StrMapTests.Run),
        (nameof(ThreatMapTests), ThreatMapTests.Run),
        (nameof(BattleSaveTests), BattleSaveTests.Run),
        (nameof(AirfieldLookTests), AirfieldLookTests.Run),
        (nameof(WarNoticeTests), WarNoticeTests.Run),
        (nameof(QuickMapTests), QuickMapTests.Run),
        (nameof(RoadIndexTests), RoadIndexTests.Run),
        (nameof(FuzzballTests), FuzzballTests.Run),
        (nameof(PilotLookTests), PilotLookTests.Run),
        (nameof(PilotStanceTests), PilotStanceTests.Run),
        (nameof(TreeLodTests), TreeLodTests.Run),
        (nameof(PonytailFrameworkTests), PonytailFrameworkTests.Run),
        (nameof(AvionicsLibTests), AvionicsLibTests.Run),
        (nameof(NomodkitBridgeAndRoadTests), NomodkitBridgeAndRoadTests.Run),
        (nameof(ExtensionArchitectureTests), ExtensionArchitectureTests.Run),
        (nameof(ModularBaseTests), ModularBaseTests.Run),
        (nameof(LocalizationStringsTests), LocalizationStringsTests.Run),
        (nameof(ControllerNavigationTests), ControllerNavigationTests.Run),
        (nameof(DlssDomainTests), DlssDomainTests.Run),
    };

    /// <summary>The suites listed above, then every other *Tests class of this assembly that has a static Run(), by name.</summary>
    internal static readonly (string Name, Action Run)[] AllSuites = FindSuites();

    private static (string Name, Action Run)[] FindSuites()
    {
        var all = new List<(string Name, Action Run)>(Suites);
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var suite in Suites) listed.Add(suite.Name);
        foreach (Type type in typeof(Program).Assembly.GetTypes())
        {
            if (!type.Name.EndsWith("Tests", StringComparison.Ordinal) || listed.Contains(type.Name)) continue;
            MethodInfo run = type.GetMethod("Run", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (run != null && run.ReturnType == typeof(void)) all.Add((type.Name, (Action)run.CreateDelegate(typeof(Action))));
        }
        all.Sort(Suites.Length, all.Count - Suites.Length, Comparer<(string Name, Action Run)>.Create((a, b) => string.CompareOrdinal(a.Name, b.Name)));
        return all.ToArray();
    }

    internal static bool TryParseArgs(
        string[] args,
        out bool listOnly,
        out bool showHelp,
        out bool quiet,
        out List<string> filters,
        out string error)
    {
        listOnly = false;
        showHelp = false;
        quiet = false;
        filters = new List<string>();
        error = null;

        if (args == null) return true;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.IsNullOrEmpty(arg)) continue;

            if (arg == "-l" || arg == "--list")
            {
                listOnly = true;
            }
            else if (arg == "-h" || arg == "--help")
            {
                showHelp = true;
            }
            else if (arg == "-q" || arg == "--quiet")
            {
                quiet = true;
            }
            else if (arg == "-f" || arg == "--filter")
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    error = $"missing value for '{arg}'";
                    return false;
                }
                filters.Add(args[++i]);
            }
            else if (arg.StartsWith("--filter=", StringComparison.Ordinal))
            {
                string val = arg.Substring("--filter=".Length);
                if (string.IsNullOrWhiteSpace(val))
                {
                    error = "missing value for '--filter='";
                    return false;
                }
                filters.Add(val);
            }
            else if (arg.StartsWith("-", StringComparison.Ordinal))
            {
                error = $"unknown option '{arg}'";
                return false;
            }
            else
            {
                filters.Add(arg);
            }
        }

        return true;
    }

    internal static List<(string Name, Action Run)> SelectSuites(IReadOnlyList<string> filters)
    {
        var selected = new List<(string Name, Action Run)>(AllSuites.Length);
        if (filters == null || filters.Count == 0)
        {
            selected.AddRange(AllSuites);
            return selected;
        }

        for (int i = 0; i < AllSuites.Length; i++)
        {
            var entry = AllSuites[i];
            for (int f = 0; f < filters.Count; f++)
            {
                if (entry.Name.IndexOf(filters[f], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    selected.Add(entry);
                    break;
                }
            }
        }

        return selected;
    }

    public static int Main(string[] args)
    {
        if (!TryParseArgs(args, out bool listOnly, out bool showHelp, out bool quiet, out List<string> filters, out string error))
        {
            Console.Error.WriteLine($"error: {error}");
            return 2;
        }

        if (showHelp)
        {
            Console.WriteLine("Usage: BoscaliSummer.Tests [--list] [--quiet] [--filter <term>]... [term...]");
            return 0;
        }

        if (listOnly)
        {
            for (int i = 0; i < AllSuites.Length; i++)
                Console.WriteLine($"{i + 1,2}. {AllSuites[i].Name}");
            return 0;
        }

        var selected = SelectSuites(filters);
        if (selected.Count == 0)
        {
            Console.Error.WriteLine($"error: no suites matched filter ({string.Join(", ", filters)}); pass --list to view {AllSuites.Length} suites.");
            return 1;
        }

        TestRunner.Reset();
        TestRunner.Quiet = quiet;
        try
        {
            for (int i = 0; i < selected.Count; i++)
                selected[i].Run();
            return TestRunner.Summary();
        }
        finally
        {
            TestRunner.Quiet = false;
        }
    }
}
