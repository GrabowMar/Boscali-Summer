using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class UnitMarkerTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Marks over units while one is controlled");
        TestRunner.Run("Far or switched-off units are dots, aircraft never are", () =>
        {
            TestRunner.Assert(!UnitMarkerMath.Dot(false, 1000f, 0f, 15000f) && UnitMarkerMath.Dot(false, 2000f, 0f, 15000f), "harmless: a tenth of the range");
            TestRunner.Assert(!UnitMarkerMath.Dot(false, 15000f, 1f, 15000f), "a threat keeps its icon further out");
            TestRunner.Assert(UnitMarkerMath.Dot(false, 10f, 1f, 0f), "switched to dots by the player");
            TestRunner.Assert(!UnitMarkerMath.Dot(true, 90000f, 0f, 0f), "aircraft");
        });
        TestRunner.Run("Enemy dots are the larger ones; aircraft shrink with distance, others do not", () =>
        {
            TestRunner.Assert(UnitMarkerMath.Size(1f, true, true, false, 0f, 1f) > UnitMarkerMath.Size(1f, true, false, false, 0f, 1f), "dots");
            TestRunner.Assert(UnitMarkerMath.Size(1f, false, true, true, 0f, 1f) == 30f, "near aircraft");
            float far = UnitMarkerMath.Size(1f, false, true, true, 90000f, 1f);
            TestRunner.Assert(far > 13.4f && far < 13.6f, "far aircraft");
            TestRunner.Assert(UnitMarkerMath.Size(2f, false, true, false, 90000f, 1.5f) == 90f, "a ship keeps its size");
        });
        TestRunner.EndSuite();
    }
}
