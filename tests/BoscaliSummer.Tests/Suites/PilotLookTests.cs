using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Tests.Suites;

internal static class PilotLookTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Pilot Look");

        TestRunner.Run("every side and Meridian pilot gets the right suit", () =>
        {
            TestRunner.Assert(PilotLook.Of(SideNames.Pala, 1, "widow", true, 1) == PilotLook.Pala, "PALA");
            TestRunner.Assert(PilotLook.Of(SideNames.Bdf, 1, "widow", true, 1) == PilotLook.Bdf, "BDF");
            TestRunner.Assert(PilotLook.Of(SideNames.Pirates, 0, null, false, 1) == PilotLook.Bdf && PilotLook.Of(null, 0, null, false, 0) == PilotLook.Bdf, "others");
            TestRunner.Assert(PilotLook.Of(SideNames.Pmc, 0, "x", true, 4) == PilotLook.Ronin, "the player");
            TestRunner.Assert(PilotLook.Of(SideNames.Pmc, 1, "widow", true, 4) == PilotLook.Second, "the second seat");
            TestRunner.Assert(PilotLook.Of(SideNames.Pmc, 0, "widow", false, 5) == PilotLook.Widow && PilotLook.Of(SideNames.Pmc, 0, "Pickle-2", false, 4) == PilotLook.Pickle, "by name");
            TestRunner.Assert(PilotLook.Of(SideNames.Pmc, 0, null, false, 4) != PilotLook.Of(SideNames.Pmc, 0, null, false, 5), "unnamed wingmen differ");
        });
    }
}
