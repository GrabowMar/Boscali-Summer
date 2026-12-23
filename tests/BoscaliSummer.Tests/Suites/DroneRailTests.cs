using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class DroneRailTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("DLV-2 drone launcher (launch sequence, magazine)");

        TestRunner.Run("DroneRail: the box is up and open before the shot and packed again after it", () =>
        {
            TestRunner.AssertNear(0f, DroneRail.Elevation(DroneRail.Raise), 1e-4f, "flat before the rams start");
            TestRunner.AssertNear(DroneRail.ElevationDeg, DroneRail.Elevation(DroneRail.Fire), 1e-4f, "up at the shot");
            TestRunner.AssertNear(0f, DroneRail.Seal(DroneRail.Locks), 1e-4f, "sealed until the locks blow");
            TestRunner.AssertNear(DroneRail.CrackDeg, DroneRail.Seal(6.2f), 1e-4f, "a held crack of light");
            TestRunner.AssertNear(DroneRail.SealDeg, DroneRail.Seal(DroneRail.Fire), 1e-4f, "open at the shot");
            TestRunner.AssertNear(DroneRail.ElevationDeg, DroneRail.Elevation(DroneRail.Closed), 1e-3f, "stays up until the doors are shut");
            TestRunner.AssertNear(0f, DroneRail.Elevation(DroneRail.Lowered), 1e-4f, "down at the end");
            TestRunner.AssertNear(0f, DroneRail.Seal(DroneRail.Lowered), 1e-4f, "shut at the end");
            TestRunner.Assert(!DroneRail.Lit(0.5f, 0, 6) && DroneRail.Lit(1f, 0, 6) && !DroneRail.Lit(1f, 5, 6) && DroneRail.Lit(2.1f, 5, 6), "lamps wake back to front");
        });

        TestRunner.Run("DroneRail: the flight has no jumps, and ends at the hand-over speed", () =>
        {
            float run = DroneRail.Run(RailLoad.Hammerhead, -2.45f);
            TestRunner.AssertNear(9.92f, run, 1e-3f, "rail run of the blueprint");
            float before = 0f, slow = 0f;
            for (float t = DroneRail.Fire; t < DroneRail.HandOver(run) + 1f; t += 0.01f)
            {
                (float s, float v) = DroneRail.Flight(t, run);
                TestRunner.Assert(s >= before && s - before < 1.4f && v >= slow - 1e-3f && v - slow < 0.8f, "smooth at " + t);
                (before, slow) = (s, v);
            }
            float exit = DroneRail.Flight(DroneRail.Fire + DroneRail.RailTime(run), run).Speed;
            TestRunner.AssertNear(32.4f, exit, 0.1f, "speed off the rails");
            TestRunner.AssertNear(DroneRail.EndSpeed, DroneRail.Flight(DroneRail.HandOver(run), run).Speed, 1e-2f, "speed at hand-over");
            TestRunner.AssertNear(0f, DroneRail.Unfold(DroneRail.Fire + DroneRail.RailTime(run), run), 1e-4f, "wings stay folded on the rails");
        });

        TestRunner.Run("RailMagazine: one drone a launch, reload when empty, quick swap only when full", () =>
        {
            RailMagazine box = RailMagazine.Full(RailLoad.Saker);
            TestRunner.AssertEqual(0, box.Take(10f), "front rail first");
            TestRunner.Assert(!box.Reloading(10f), "one Saker left");
            RailMagazine used = box;
            TestRunner.AssertEqual(1, box.Take(20f), "then the rear one");
            TestRunner.Assert(box.Reloading(21f) && box.Take(21f) < 0 && !box.Swap(RailLoad.Manta, 21f), "empty: shut for the reload");
            TestRunner.AssertEqual(0, box.Take(20f + DroneRail.ReloadS), "full again");
            TestRunner.Assert(used.Swap(RailLoad.Remora, 30f) && used.Reloading(31f), "a used box is refilled for the swap");
            RailMagazine full = RailMagazine.Full(RailLoad.Hammerhead);
            TestRunner.Assert(full.Swap(RailLoad.Remora, 0f) && !full.Reloading(0f) && full.Left == 4, "a full one swaps at once");
        });
    }
}
