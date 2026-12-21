using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;

namespace BoscaliSummer.Tests.Suites;

internal static class SkywellDomainTests
{
    private static bool Near(float a, float b) => Math.Abs(a - b) < 0.01f;

    public static void Run()
    {
        TestRunner.BeginSuite("SW-02 Skywell pit stop planning");

        var jobs = new List<PitJob>();
        var none = new PitStation[0];

        TestRunner.Run("Fuel flows at boom rate after the plug, then unplugs", () =>
        {
            TestRunner.AssertEqual(1, PitPlan.Plan(PitOrder.Fuel, 3000f, 0.5f, 8000f, none, -1, 6, 0f, true, jobs, out bool capped), "one fuel job");
            PitJob fuel = jobs[0];
            TestRunner.Assert(!capped, "a 50 s top-up fits the budget");
            TestRunner.Assert(Near(fuel.Kg, 3000f) && Near(fuel.Work, 50f), "3000 kg at 60 kg/s is 50 s of flow");
            TestRunner.Assert(Near(fuel.Seconds, PitPlan.FuelPlug + 50f + PitPlan.FuelUnplug), "plug + flow + unplug");
            TestRunner.Assert(Near(PitPlan.FuelDue(fuel, PitPlan.FuelPlug - 0.1f), 0f), "nothing flows during the plug");
            TestRunner.Assert(Near(PitPlan.FuelDue(fuel, PitPlan.FuelPlug + 25f), 1500f), "flow is linear");
            TestRunner.Assert(Near(PitPlan.FuelDue(fuel, fuel.Seconds), 3000f), "the whole load by the end");
        });

        TestRunner.Run("A short stock still gives what it has; below the floor it gives nothing", () =>
        {
            PitPlan.Plan(PitOrder.Fuel, 3000f, 0.5f, 1000f, none, -1, 6, 0f, true, jobs, out _);
            TestRunner.Assert(jobs.Count == 1 && Near(jobs[0].Kg, 1000f), "1000 kg left in the tender is delivered");
            TestRunner.AssertEqual(0, PitPlan.Plan(PitOrder.Fuel, 3000f, 0.5f, 40f, none, -1, 6, 0f, true, jobs, out _), "40 kg is not worth a contact");
        });

        TestRunner.Run("A top-up longer than the stop is trimmed to fit, not dropped", () =>
        {
            PitPlan.Plan(PitOrder.Fuel, 7000f, 0.5f, 8000f, none, -1, 6, 0f, true, jobs, out bool capped);
            TestRunner.Assert(capped && jobs.Count == 1, "trimmed and flagged");
            TestRunner.Assert(Near(jobs[0].Seconds, PitPlan.MaxSeconds), "fills the whole budget");
            TestRunner.Assert(Near(jobs[0].Kg, jobs[0].Work * PitPlan.FuelFlowKgS) && jobs[0].Kg < 7000f, "kilograms follow the trimmed flow");
            TestRunner.Assert(Near(jobs[0].Commit, jobs[0].Seconds - PitPlan.FuelUnplug), "commit stays before the unplug");
        });

        TestRunner.Run("Store swaps take longer for heavier stores", () =>
        {
            TestRunner.Assert(Near(SkywellHandoff.Seconds(0f), SkywellHandoff.BaseSeconds), "an empty adapter takes the base time");
            TestRunner.Assert(Near(SkywellHandoff.Seconds(100f), 5f), "a 100 kg missile takes 5 s");
            TestRunner.Assert(Near(SkywellHandoff.Seconds(2000f), SkywellHandoff.MaxSeconds), "a heavy bomb is capped");

            var rack = new PitStation { Index = 7, Full = 4, Missing = 4, MassPerRound = 100f, GroupSize = 1 };
            PitPlan.Plan(PitOrder.Munitions, 0f, 1f, 0f, new[] { rack }, -1, 2, 0f, true, jobs, out _);
            TestRunner.Assert(jobs.Count == 2 && jobs[0].Kind == PitJobKind.Handoff, "one store per handoff");
            TestRunner.Assert(Near(jobs[0].Work, 5f) && Near(jobs[0].Seconds, 5f), "the first swap has no travel");
            TestRunner.Assert(Near(jobs[0].Commit, SkywellHandoff.CommitShare * 5f), "the store latches after lift and latch");
            TestRunner.Assert(Near(jobs[1].Seconds, jobs[0].Seconds), "the same station needs no travel");
        });

        TestRunner.Run("Handoff phases scale with the swap time", () =>
        {
            const float total = 6f;
            float latched = SkywellHandoff.LiftShare * total;
            TestRunner.Assert(Near(SkywellHandoff.Reach(0f, total), 0f) && Near(SkywellHandoff.Reach(latched + 0.01f, total), 1f), "lift, then hold at the pylon");
            TestRunner.Assert(SkywellHandoff.Carrying(SkywellHandoff.CommitShare * total - 0.01f, total), "still carrying before the latch");
            TestRunner.Assert(!SkywellHandoff.Carrying(SkywellHandoff.CommitShare * total + 0.01f, total), "released after the latch");
            TestRunner.Assert(Near(SkywellHandoff.Reach(total, total), 0f), "arm back down at the end");
            TestRunner.Assert(Near(SkywellHandoff.IndexStep(total, total), 1f) && Near(SkywellHandoff.IndexStep(total * 0.5f, total), 0f), "drum indexes last");
        });

        TestRunner.Run("A mixed stop fuels first when low and keeps the whole stop in budget", () =>
        {
            var belt = new PitStation { Index = 4, Full = 600, Missing = 480, MassPerRound = 1f, Belt = true, GroupSize = 2 };
            var rack = new PitStation { Index = 7, Full = 4, Missing = 4, MassPerRound = 100f, GroupSize = 1 };
            int count = PitPlan.Plan(PitOrder.Both, 3000f, 0.1f, 8000f, new[] { belt, rack }, -1, 6, 0f, true, jobs, out _);
            TestRunner.Assert(count > 1 && jobs[0].Kind == PitJobKind.Fuel, "low fuel goes first");
            float sum = 0f;
            foreach (PitJob job in jobs) sum += job.Seconds;
            TestRunner.Assert(sum <= PitPlan.MaxSeconds + 0.01f, "travel and swaps fit the 90 s budget");
            TestRunner.Assert(jobs[1].Seconds > jobs[1].Work, "moving from the boom to a pylon costs travel");
        });

        TestRunner.Run("A replan keeps completed jobs and their elapsed time", () =>
        {
            var rack = new PitStation { Index = 7, Full = 4, Missing = 4, MassPerRound = 100f, GroupSize = 1 };
            PitPlan.Plan(PitOrder.Both, 3000f, 0.1f, 8000f, new[] { rack }, -1, 6, 0f, true, jobs, out _);
            float done = jobs[0].Seconds;
            PitPlan.Plan(PitOrder.Munitions, 0f, 1f, 0f, new[] { rack }, 7, 6, 0f, true, jobs, out _, 1);
            TestRunner.Assert(jobs[0].Kind == PitJobKind.Fuel && Near(jobs[0].Seconds, done), "the finished fuel job is kept");
            TestRunner.Assert(jobs.Count > 1 && Near(jobs[1].Seconds, PitPlan.TravelSeconds + jobs[1].Work), "travel from the boom to the pylon");
        });

        TestRunner.Run("Zone contact settles before acquiring and survives brief excursions", () =>
        {
            var hold = new ZoneHold();
            TestRunner.Assert(!hold.Update(true, 1f) && !hold.Update(false, 1.9f) && !hold.Update(true, 2f), "broken contact restarts settling");
            TestRunner.Assert(!hold.Update(false, 4f), "outside the zone cannot acquire");
            TestRunner.Assert(!hold.Update(true, 5f) && hold.Update(true, 7f), "stable contact acquires after settling");
            var exit = new ZoneExit();
            TestRunner.Assert(!exit.Update(false, 1f) && !exit.Update(true, 2f) && exit.OutSince == 0f, "a brief excursion is recoverable");
            TestRunner.Assert(!exit.Update(false, 3f) && exit.Update(false, 5.1f), "sustained drift breaks contact");
        });

        TestRunner.Run("Long stops outlive the old 25.5 s timer byte", () =>
        {
            var timers = new SkywellTimers(600, 0, false, 10f, 12f);
            TestRunner.Assert(Near(timers.Age, 62f), "60 s sampled + 2 s since");
            TestRunner.AssertEqual(620, (int)timers.StateTenths, "re-sent without clipping");
        });

        TestRunner.Run("A tanker on station yields to the wing but not to its receiver", () =>
        {
            var bias = new BoscaliSummer.Core.Ai.Flight.Limits.CollisionBias(3);
            var bodies = new[]
            {
                new BoscaliSummer.Core.Ai.Flight.Limits.CollisionBody { Pos = BoscaliSummer.Core.Math.Vec3.Zero, Radius = 6f },
                new BoscaliSummer.Core.Ai.Flight.Limits.CollisionBody
                    { Pos = new BoscaliSummer.Core.Math.Vec3(26f, 3f, 42f), Radius = 35f, Rank = 1, SkipsLead = true },
                new BoscaliSummer.Core.Ai.Flight.Limits.CollisionBody { Pos = new BoscaliSummer.Core.Math.Vec3(60f, 3f, 42f), Radius = 6f, Rank = 0 },
            };
            for (int i = 0; i < 20; i++) bias.Update(bodies, 3, 30f, 0.1f);
            TestRunner.Assert(bias.Bias[1].Length > 0.5f, "the wingman beside it still pushes it");
            bodies[2].Ignored = true;
            for (int i = 0; i < 60; i++) bias.Update(bodies, 3, 30f, 0.1f);
            TestRunner.Assert(bias.Bias[1].Length < 0.05f, "the receiver 50 m off its nose does not");
        });

        TestRunner.Run("A heavy tanker's station trim is off far away, zero on station, and damps a fall-back", () =>
        {
            TestRunner.Assert(SkywellZone.StationTrim(new Vector3(0f, 0f, 150f), Vector3.zero) == Vector3.zero, "off beyond 100 m");
            TestRunner.Assert(SkywellZone.StationTrim(Vector3.zero, Vector3.zero).magnitude < 1e-4f, "nothing on station");
            Vector3 behind = SkywellZone.StationTrim(new Vector3(0f, 0f, 30f), Vector3.zero);
            TestRunner.Assert(behind.z > 0.5f && behind.magnitude <= SkywellZone.TrimMax + 1e-4f, $"30 m short pulls ahead, capped: {behind}");
            Vector3 falling = SkywellZone.StationTrim(new Vector3(0f, 0f, -10f), new Vector3(0f, 0f, -8f));
            TestRunner.Assert(falling.z > 1f, $"10 m past but falling back at 8 m/s, damping wins: {falling}");
        });

        TestRunner.Run("The hold pallet rolls aft to the launch point first, never forward", () =>
        {
            TestRunner.AssertNear(5f, SkywellPallet.Roll(3.5f, -1.5f), 1e-4f, "loaded mid-hold it rolls 5 m aft");
            TestRunner.AssertEqual(0f, SkywellPallet.Roll(-3f, -1.5f), "already aft of the launch point it stays");
            TestRunner.Assert(SkywellPallet.Out(0f) == 0f && SkywellPallet.Out(0.22f) == 1f && SkywellPallet.Out(1f) == 1f, "rolled out in the first 2 s");
            TestRunner.Assert(SkywellPallet.Out(0.25f) >= SkywellTender.DeckOut(0.25f), "done by the time the deck is out");
        });

        TestRunner.Run("Cargo aft of the pallet in its lane blocks the roll; cargo beside or ahead does not", () =>
        {
            TestRunner.Assert(SkywellPallet.Blocks(0f, 2f, 2.4f, 0.5f, -5f, 2.5f), "a vehicle aft in the lane blocks");
            TestRunner.Assert(!SkywellPallet.Blocks(0f, 2f, 2.4f, 2.6f, -5f, 2.5f), "one in the next lane does not");
            TestRunner.Assert(!SkywellPallet.Blocks(0f, 2f, 2.4f, 0f, 9f, 2.5f), "one ahead does not");
        });

        TestRunner.Run("Launch runs aft at deck height before sinking to tow", () =>
        {
            Vector3 deck = new Vector3(0f, -1.4f, -6.6f), tow = SkywellZone.Tow;
            Vector3 atLip = SkywellTender.LaunchPath(deck, tow, 0.22f);
            TestRunner.Assert(atLip.z < -19f && atLip.y > deck.y - 0.25f, "past a ramp lip 13 m aft it has dropped under 0.25 m");
            TestRunner.Assert(SkywellTender.LaunchPath(deck, tow, 0f) == deck && SkywellTender.LaunchPath(deck, tow, 1f) == tow, "ends on deck and tow");
        });
    }

    private static PitStation Station(int index, int missing) =>
        new PitStation { Index = index, Missing = missing, Full = missing, GroupSize = 1, MassPerRound = 100f };
}
