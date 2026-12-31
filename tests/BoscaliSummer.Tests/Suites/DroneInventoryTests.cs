using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class DroneInventoryTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Vanguard drone inventory");

        TestRunner.Run("A Remora with no target circles its ship, near enough to be called home", () =>
        {
            foreach (float start in new[] { 20f, 1200f, 5000f })
            {
                Vector3 at = new Vector3(0f, 0f, start), way = Vector3.forward;
                const float step = RemoraArcher.WatchSpeed * 0.1f;
                for (int i = 0; i < 1500; i++)
                {
                    Vector3 to = RemoraArcher.Watch(at, way).normalized;
                    way = (way + (to - way) * 0.1f).normalized; // it turns slower than it wishes to
                    at += way * step;
                    if (i > 900) TestRunner.Assert(at.magnitude > 800f && at.magnitude < 1450f, "from " + start + " m it is " + at.magnitude + " m away");
                }
            }
        });

        TestRunner.Run("Remora uses both external slots before either reserve", () =>
        {
            TestRunner.AssertEqual(2, RemoraArcher.ExternalRounds);
            TestRunner.AssertEqual(4, RemoraArcher.Rounds);
            TestRunner.Assert(!RemoraArcher.IsInternal(-1), "empty inventory");
            TestRunner.Assert(!RemoraArcher.IsInternal(4), "outside inventory");
            int mask = 0;
            for (int slot = 0; slot < 4; slot++)
            {
                TestRunner.AssertEqual(4 - slot, RemoraArcher.Left(mask), "remaining");
                TestRunner.AssertEqual(slot, DroneRounds.Next(mask, RemoraArcher.Rounds), "next slot");
                TestRunner.AssertEqual(slot >= 2, RemoraArcher.IsInternal(slot), "belly slot");
                mask |= 1 << slot;
                TestRunner.Assert(DroneRounds.RailSpent(mask, 0, RemoraArcher.ExternalRounds), "left clears first");
                TestRunner.AssertEqual(slot >= 1, DroneRounds.RailSpent(mask, 1, RemoraArcher.ExternalRounds), "right clears second");
            }
            TestRunner.AssertEqual(0, RemoraArcher.Left(mask));
            TestRunner.AssertEqual(-1, DroneRounds.Next(mask, RemoraArcher.Rounds));
        });

        TestRunner.Run("Remora counts only its own four bits and shows each external slot independently", () =>
        {
            for (int low = 0; low < 16; low++)
            {
                int remaining = 0, first = -1;
                for (int i = 3; i >= 0; i--)
                    if ((low & (1 << i)) == 0) { remaining++; first = i; }

                foreach (int high in new[] { 0, 0xF0, int.MinValue, ~0xF })
                {
                    int mask = low | high;
                    TestRunner.AssertEqual(remaining, RemoraArcher.Left(mask), $"remaining at {mask}");
                    TestRunner.AssertEqual(first, DroneRounds.Next(mask, RemoraArcher.Rounds), $"next at {mask}");
                    TestRunner.AssertEqual((low & 1) != 0, DroneRounds.RailSpent(mask, 0, RemoraArcher.ExternalRounds), $"left at {mask}");
                    TestRunner.AssertEqual((low & 2) != 0, DroneRounds.RailSpent(mask, 1, RemoraArcher.ExternalRounds), $"right at {mask}");
                }
            }
        });

        TestRunner.Run("Large drone inventory still counts every slot on each side", () =>
        {
            const int capacity = 8;
            TestRunner.AssertEqual(6, DroneRounds.Left(0b11, capacity));
            TestRunner.Assert(!DroneRounds.RailSpent(0b11, 0, capacity), "left still occupied");
            TestRunner.Assert(!DroneRounds.RailSpent(0b11, 1, capacity), "right still occupied");
            TestRunner.Assert(DroneRounds.RailSpent(0b01010101, 0, capacity), "left empty");
            TestRunner.Assert(!DroneRounds.RailSpent(0b01010101, 1, capacity), "right still occupied");
        });

        TestRunner.EndSuite();
    }
}
