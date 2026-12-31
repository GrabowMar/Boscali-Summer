using BoscaliSummer.Core.Effects.Immersion;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Tests.Suites;

internal static class PilotLookTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Pilot Look");

        TestRunner.Run("every side gets its own pilot", () =>
        {
            TestRunner.Assert(PilotLook.Of(SideNames.Bdf) == PilotLook.Bdf && PilotLook.Of(SideNames.Pala) == PilotLook.Pala && PilotLook.Of(SideNames.Pmc) == PilotLook.Meridian, "sides");
            TestRunner.Assert(PilotLook.Of(SideNames.Pirates) == PilotLook.Bdf && PilotLook.Of(null) == PilotLook.Bdf, "others");
        });

        TestRunner.Run("the player's pick maps onto the looks and every look has its own files", () =>
        {
            TestRunner.Assert(PilotLook.Pick(PilotModel.Auto, PilotLook.Pala) == PilotLook.Pala, "Auto keeps the side's");
            for (int look = 0; look < PilotLook.Count; look++)
            {
                TestRunner.Assert(PilotLook.Pick((PilotModel)(look + 1), PilotLook.Pala) == look, "pick " + look);
                TestRunner.Assert(((PilotModel)(look + 1)).ToString().ToLowerInvariant() == (look == 0 ? "bdf" : PilotLook.Mesh(look).Substring(1)), "file name " + look);
            }
            TestRunner.Assert(System.Enum.GetValues(typeof(PilotModel)).Length == PilotLook.Count + 1, "a setting for every look");
        });
    }
}
