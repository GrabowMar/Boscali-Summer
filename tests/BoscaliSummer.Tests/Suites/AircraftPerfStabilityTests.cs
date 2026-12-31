using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class AircraftPerfStabilityTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Aircraft Performance & Stability (AirframeMeshPolicy)");

        TestRunner.Run("AirframeMeshPolicy.ShouldUploadSkylarkMesh keeps canopy glass readable and uploads opaque meshes", () =>
        {
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadSkylarkMesh(null), "null mesh name stays readable");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadSkylarkMesh(""), "empty mesh name stays readable");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadSkylarkMesh("Canopy_Int"), "Canopy_Int stays readable for rain drops");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadSkylarkMesh("Canopy"), "Canopy stays readable");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadSkylarkMesh("Canopy_InternalView"), "Canopy_InternalView stays readable");

            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadSkylarkMesh("Canopy_Frame_Int"), "opaque Canopy_Frame_Int uploads post-refit");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadSkylarkMesh("Cockpit_Interior"), "opaque Cockpit_Interior uploads post-refit");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadSkylarkMesh("Stick"), "Stick uploads post-refit");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadSkylarkMesh("Fuselage_Nose"), "exterior Fuselage_Nose uploads post-refit");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadSkylarkMesh("DuctShroud_FL"), "DuctShroud_FL uploads post-refit");
        });

        TestRunner.Run("AirframeMeshPolicy.ShouldUploadNightjarCockpitPart preserves display quads and glazing panes", () =>
        {
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart(null), "null part stays readable");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart(""), "empty part stays readable");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("MainDisplay"), "MainDisplay stays readable for CockpitGlass/taxi overlay");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("MainFlightDisplay"), "MainFlightDisplay stays readable for CockpitGlass");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("PortDisplay"), "PortDisplay stays readable for CockpitGlass");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("StarboardDisplay"), "StarboardDisplay stays readable for CockpitGlass");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("PortGlazing"), "PortGlazing stays readable for canopy rain");
            TestRunner.Assert(!AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("StarboardGlazing"), "StarboardGlazing stays readable for canopy rain");

            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("Roof"), "Roof uploads after NightjarHeadroom");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("Brow"), "Brow uploads after NightjarHeadroom");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("DialVsiFace"), "DialVsiFace uploads after MountNeedle");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("DialReserveFace"), "DialReserveFace uploads after MountNeedle");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("DialBusFace"), "DialBusFace uploads after MountNeedle");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("Stick"), "Stick uploads post-load");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("Throttle"), "Throttle uploads post-load");
            TestRunner.Assert(AirframeMeshPolicy.ShouldUploadNightjarCockpitPart("PortConsole"), "PortConsole uploads post-load");
        });
    }
}
