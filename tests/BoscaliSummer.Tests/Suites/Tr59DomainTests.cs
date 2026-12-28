using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Tr59DomainTests
{
    private const float Dt = .02f;

    public static void Run()
    {
        TestRunner.BeginSuite("TR-59 Thunderhead domain: parts, tilt, thrust hand-over, gear, cells, skins");

        TestRunner.Run("parts come after their parents, once each, and weigh what the aircraft weighs", () =>
        {
            float sum = Tr59Domain.RootMassKg;
            var donors = new HashSet<string>();
            var nodes = new HashSet<string>();
            foreach (Tr59Domain.PartSpec part in Tr59Domain.Parts)
            {
                TestRunner.Assert(part.Parent == null || donors.Contains(part.Parent), part.Node + " after its parent");
                TestRunner.Assert(donors.Add(part.Donor) && nodes.Add(part.Node), part.Node + " once");
                sum += part.MassKg;
            }
            TestRunner.Assert(Math.Abs(sum - Tr59Domain.EmptyMassKg) < 1f, $"empty mass {sum}");
            TestRunner.Assert(Tr59Domain.EmptyMassKg + Tr59Domain.FuelCapacityKg < Tr59Domain.MaxMassKg, "room for stores");
            TestRunner.Assert(Tr59Domain.HoverMaxThrustN > 1.25f * Tr59Domain.MaxMassKg * 9.81f, "lifts its full weight with a quarter to spare");
        });

        TestRunner.Run("rotors and pushers share the whole thrust at every tilt", () =>
        {
            float last = -1f;
            for (float tilt = 0f; tilt <= 95f; tilt += 1f)
            {
                float rotors = Tr59Thrust.RotorShare(tilt);
                TestRunner.Assert(Math.Abs(rotors + Tr59Thrust.PusherShare(tilt) - 1f) < 1e-5f, "nothing lost at " + tilt);
                TestRunner.Assert(rotors >= last - 1e-6f, "the rotors only gain as the pods rise");
                last = rotors;
            }
            TestRunner.AssertEqual(1f, Tr59Thrust.RotorShare(90f), "the hover is all rotor");
            TestRunner.Assert(Tr59Thrust.PusherShare(0f) > .8f, "the cruise is the pushers' work");
        });

        TestRunner.Run("the tilt floor carries what the wing does not", () =>
        {
            float weight = 9000f * 9.81f;
            float last = 100f;
            for (float speed = 0f; speed <= 80f; speed += 2f)
            {
                float floor = Tr59ModeScheduler.TiltFloorDeg(speed, weight, Tr59Domain.HoverMaxThrustN, false);
                float held = Tr59Thrust.LiftShare(floor) * Tr59Domain.HoverMaxThrustN + Tr59ModeScheduler.WingLift01(speed) * weight;
                TestRunner.Assert(held >= weight * .985f, $"held up at {speed} m/s, tilt {floor}");
                TestRunner.Assert(floor <= last + .1f, "the floor sinks with speed");
                last = floor;
            }
            TestRunner.AssertEqual(0f, Tr59ModeScheduler.TiltFloorDeg(80f, weight, Tr59Domain.HoverMaxThrustN, false), "flat once the wing flies");
            TestRunner.AssertEqual(Tr59Domain.MinGroundTiltDeg, Tr59ModeScheduler.TiltFloorDeg(80f, weight, Tr59Domain.HoverMaxThrustN, true), "never flat on the ground");
        });

        TestRunner.Run("it converts out and back without hunting, and keeps the discs off the ground", () =>
        {
            var state = new Tr59TiltRotorState();
            state.Reset(Tr59TiltPhase.VtolHover, true);
            int changes = 0;
            Tr59TiltPhase was = state.Phase;
            void Fly(float speed, float height, float seconds, bool ground)
            {
                for (float t = 0f; t < seconds; t += Dt)
                {
                    Tr59TiltPhase target = Tr59ModeScheduler.ResolveTarget(Tr59FlightRequestMode.Auto, state.Phase, speed, height, ground, ground);
                    state.Step(target, Dt, speed, 90f, Tr59ModeScheduler.TiltFloorDeg(speed, 88000f, Tr59Domain.HoverMaxThrustN, ground), ground, true);
                    if (ground) TestRunner.Assert(state.TiltDeg >= Tr59Domain.MinGroundTiltDeg, "discs clear of the ground");
                    if (state.Phase != was) changes++;
                    was = state.Phase;
                }
            }
            Fly(0f, 0f, 3f, true);
            TestRunner.AssertEqual(Tr59TiltPhase.VtolHover, state.Phase, "waits upright");
            for (float speed = 0f; speed <= 100f; speed += 5f) Fly(speed, 60f, 1.5f, false);
            TestRunner.AssertEqual(Tr59TiltPhase.AirplaneCruise, state.Phase, "ends in the cruise");
            TestRunner.AssertEqual(0f, state.TiltDeg, "pods flat");
            TestRunner.Assert(changes == 2, "hover, conversion, cruise and nothing else: " + changes);
            TestRunner.Assert(state.PusherRpmRatio > .9f && state.RotorRpmRatio < .7f, "pushers up, rotors down");
            for (float speed = 100f; speed >= 0f; speed -= 5f) Fly(speed, 60f, 1.5f, false);
            Fly(0f, 60f, 4f, false);
            TestRunner.AssertEqual(Tr59TiltPhase.VtolHover, state.Phase, "back in the hover");
            TestRunner.Assert(changes == 4, "and back the same way: " + changes);
        });

        TestRunner.Run("without power the rotors run down, and none starts at speed", () =>
        {
            var state = new Tr59TiltRotorState();
            state.Reset(Tr59TiltPhase.VtolHover, true);
            for (float t = 0f; t < 5f; t += Dt) state.Step(Tr59TiltPhase.VtolHover, Dt, 0f, 90f, 0f, true, false);
            TestRunner.AssertEqual(0f, state.RotorRpmRatio, "stopped");
            state.Reset(Tr59TiltPhase.VtolHover, false);
            TestRunner.AssertEqual(0f, state.RotorRpmRatio, "parked");
        });

        TestRunner.Run("doors are clear before a leg moves and shut only after it", () =>
        {
            foreach (bool folding in new[] { true, false })
            {
                float door = 0f, fold = folding ? 0f : 1f, goal = folding ? 1f : 0f;
                bool moved = false;
                for (float t = 0f; t < 8f; t += Dt)
                {
                    bool moving = Math.Abs(fold - goal) > 1e-4f;
                    door = Tr59GearSequence.StepDoor(door, Tr59GearSequence.DoorsWanted(moving, fold), Dt);
                    float step = Tr59GearSequence.LegSpeed(1f, door) * Dt;
                    if (moving && step > 0f)
                    {
                        TestRunner.Assert(door >= Tr59GearSequence.Clear01, "door out of the way");
                        fold = folding ? Math.Min(1f, fold + step) : Math.Max(0f, fold - step);
                        moved = true;
                    }
                }
                TestRunner.Assert(moved && Math.Abs(fold - goal) < 1e-3f, "the leg arrives");
                TestRunner.AssertEqual(0f, door, "and the doors shut behind it");
            }
            TestRunner.AssertEqual(4, Tr59Domain.StandingDoors.Length, "doors that stay open");
            TestRunner.AssertEqual(6, Tr59Domain.CyclingDoors.Length, "doors that shut again");
        });

        TestRunner.Run("the cells keep their speed limits and need an open lid", () =>
        {
            var bays = new Tr59BaysState();
            for (float t = 0f; t < 1f; t += Dt) bays.Step(Dt, 60f, true, true, true, true);
            TestRunner.Assert(bays.Ready(1) && bays.Ready(2) && bays.Ready(0), "open and ready");
            for (float t = 0f; t < 1f; t += Dt) bays.Step(Dt, 105f, true, true, true, true);
            TestRunner.Assert(bays.Ready(1), "an open lid bears a little more speed than an opening one");
            for (float t = 0f; t < 1f; t += Dt) bays.Step(Dt, 125f, true, true, true, true);
            TestRunner.Assert(!bays.Ready(1) && !bays.Ready(2) && bays.Nose01 == 0f && bays.Cells01 == 0f, "shut at speed");
            for (float t = 0f; t < 1f; t += Dt) bays.Step(Dt, 60f, true, true, false, false);
            TestRunner.Assert(bays.Nose01 == 0f && bays.Cells01 == 0f, "a wrecked bay stays shut");
            TestRunner.Assert(!Tr59BaysState.CanOpen(1, 110f) && Tr59BaysState.CanOpen(2, 110f), "the nose shuts first");
        });

        TestRunner.Run("every station has its anchor and zone, and the cells do not overlap", () =>
        {
            TestRunner.AssertEqual(Tr59Domain.StationCount, Tr59Domain.StationAnchors.Length, "anchors");
            TestRunner.Assert(Tr59Domain.ZoneOfStation(Tr59Domain.CellStationL) == 2 && Tr59Domain.ZoneOfStation(Tr59Domain.CellStationR) == 2, "one zone for both walls");
            TestRunner.Assert(Tr59Domain.ZoneOfStation(Tr59Domain.WingStationL) == 3, "a pylon has no door");
            foreach (string key in Tr59Domain.WingKeys) TestRunner.Assert(key.StartsWith("bomb_", StringComparison.Ordinal), key + " is dropped, not fired through the rotor");
            var seen = new HashSet<string>();
            for (int i = 0; i < Tr59Domain.CellsPerSide; i++)
            {
                (float forward, float up) = Tr59Domain.CellOffset(i);
                TestRunner.Assert(seen.Add($"{forward:F2} {up:F2}"), "cell " + i + " has a place of its own");
                TestRunner.Assert(Math.Abs(forward) < .80f && Math.Abs(up) < .30f, "cell " + i + " lies in the bay");
            }
        });

        TestRunner.Run("two skins: by name, else by side, else BDF", () =>
        {
            TestRunner.AssertEqual(2, Tr59Domain.LiveryNames.Length, "two skins");
            TestRunner.AssertEqual(1, Tr59Domain.LiveryIndex("Boscali Defence Force", "PALA"), "the chosen name counts");
            TestRunner.AssertEqual(1, Tr59Domain.LiveryIndex("Primeva", null), "the side decides");
            TestRunner.AssertEqual(0, Tr59Domain.LiveryIndex("Boscali", null), "BDF");
            TestRunner.AssertEqual(0, Tr59Domain.LiveryIndex(null, "Gunmetal Orange"), "anything unknown is BDF");
        });
    }
}
