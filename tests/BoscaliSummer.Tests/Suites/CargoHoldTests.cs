using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class CargoHoldTests
{
    // One lane: loads stand behind each other from the ramp in the order they were loaded.
    private static Func<int[], float[]> Lane(params float[] lengths) => order =>
    {
        var depth = new float[lengths.Length];
        float at = 0f;
        foreach (int unit in order)
        {
            depth[unit] = at + lengths[unit] * .5f;
            at += lengths[unit];
        }
        return depth;
    };

    public static void Run()
    {
        TestRunner.BeginSuite("Cargo hold (CargoHoldDomain: shelves, drop order, load order search)");

        TestRunner.Run("Every vehicle type of the game stands on a shelf", () =>
        {
            int[] expected = { 0, 1, 1, 1, 2, 2, 3, 4, 4, 4, 4 };
            for (int type = -1; type <= 9; type++)
                TestRunner.AssertEqual(expected[type + 1], CargoHoldDomain.ShelfOf(type), "type " + type);
        });

        TestRunner.Run("The rearmost load drops first, equal ones in load order, and one that stays aboard is last", () =>
        {
            int[] drops = CargoHoldDomain.DropOrder(new[] { 0, 1, 2, 3 }, new[] { float.PositiveInfinity, 5f, 2f, 5f });
            TestRunner.AssertEqual("2,1,3,0", string.Join(",", drops), "drop order");
            TestRunner.AssertEqual("", string.Join(",", CargoHoldDomain.DropOrder(new int[0], new float[0])), "empty hold");
        });

        TestRunner.Run("A load moves one place at a time and leaves the others in order", () =>
        {
            Func<int[], float[]> pack = Lane(3f, 3f, 3f, 3f);
            TestRunner.AssertEqual("0,2,1,3", string.Join(",", CargoHoldDomain.Move(4, 2, -1, pack)), "sooner");
            TestRunner.AssertEqual("1,0,2,3", string.Join(",", CargoHoldDomain.Move(4, 0, 1, pack)), "later");
            TestRunner.Assert(CargoHoldDomain.Move(4, 0, -1, pack) == null, "first already");
            TestRunner.Assert(CargoHoldDomain.Move(4, 3, 1, pack) == null, "last already");
            TestRunner.Assert(CargoHoldDomain.Move(1, 0, 1, Lane(3f)) == null, "alone");
        });

        TestRunner.Run("Load orders that do not fit are passed over, and a load that stays aboard never moves", () =>
        {
            Func<int[], float[]> lane = Lane(3f, 3f, 3f);
            // Unit 2 only fits when it is loaded last or first.
            int[] order = CargoHoldDomain.Move(3, 2, -1, tried => tried[1] == 2 ? null : lane(tried));
            TestRunner.AssertEqual("2,0,1", string.Join(",", order), "the next place that fits");
            TestRunner.Assert(CargoHoldDomain.Move(3, 2, -1, tried => tried[2] == 2 ? lane(tried) : null) == null, "no place fits");
            TestRunner.Assert(CargoHoldDomain.Move(2, 0, 1, _ => new[] { float.PositiveInfinity, 1f }) == null, "stays aboard");
        });
    }
}
