using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Km24DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("KM-24 Kaiman domain: masses, tail rotor, drive, stations, dials");

        TestRunner.Run("identity and figures of the design", () =>
        {
            TestRunner.AssertEqual("BS_KM24Kaiman", Km24Domain.JsonKey, "key");
            TestRunner.AssertEqual(0x42534B34, Km24Domain.PrefabHash, "prefab hash");
            TestRunner.AssertEqual("AttackHelo1", Km24Domain.DonorKey, "donor");
            TestRunner.AssertEqual(1f, Km24Domain.ArmorTier, "armour tier stays 1: toughness is in the parts");
            TestRunner.AssertEqual(.36f, Km24Domain.RadarSize, "radar size");
            TestRunner.AssertEqual(24f, Km24Domain.ValueCredits, "value");
            TestRunner.AssertEqual(3f, Km24Domain.GLimit, "g limit");
            TestRunner.AssertEqual(HangarRole.Rotor | HangarRole.Attack, HangarRoles.Of(Km24Domain.JsonKey, 344f, 3f, 11700f, true), "hangar shelf");
        });

        TestRunner.Run("parts add up to the empty weight, parents come first, tanks sit on parts", () =>
        {
            float sum = 0f, drag = 0f;
            var seen = new HashSet<string>();
            foreach (Cb43Domain.PartSpec part in Km24Domain.ExteriorParts)
            {
                TestRunner.Assert(part.ParentName == null || seen.Contains(part.ParentName), part.Name + " parent listed first");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " listed once");
                sum += part.MassKg;
                drag += Km24Domain.Aero(part.Name).Drag;
            }
            foreach (string part in seen)
                if (part.EndsWith("_L", StringComparison.Ordinal))
                    TestRunner.Assert(seen.Contains(part.Substring(0, part.Length - 1) + "R"), part + " has its other side");
            TestRunner.Assert(Math.Abs(sum - Km24Domain.EmptyMassKg) < .01f, $"empty mass {sum}");
            TestRunner.Assert(drag > 1.6f && drag < 2f, $"drag area {drag}");
            TestRunner.Assert(Math.Abs(Km24Domain.Aero("StubWing_L").Wing * 2f - 6.81f) < .1f, "stub wings have the design's area");

            float fuel = 0f;
            foreach (Cb43Domain.TankSpec tank in Km24Domain.FuelTanks)
            {
                TestRunner.Assert(seen.Contains(tank.HostPartName), "tank host " + tank.HostPartName);
                fuel += tank.CapacityKg;
            }
            TestRunner.Assert(Math.Abs(fuel - Km24Domain.FuelInternalKg) < .01f, $"fuel {fuel}");
        });

        TestRunner.Run("the legs carry the weight and fold about a unit axis", () =>
        {
            TestRunner.Assert(Math.Abs(Km24Domain.NoseGear.LoadShare + 2f * Km24Domain.MainGear.LoadShare - 1f) < 1e-4f, "shares add up");
            foreach (Cb43Domain.GearSpec leg in new[] { Km24Domain.NoseGear, Km24Domain.MainGear })
            {
                float sag = Km24Domain.MaxMassKg * leg.LoadShare * 9.81f / leg.SpringRate;
                TestRunner.Assert(sag > .05f && sag < .5f * leg.MaxCompression, $"sag {sag}");
                TestRunner.Assert(leg.MaxCompression < leg.Travel, "bump stop inside the travel");
            }
            double length = 0;
            foreach (float axis in Km24Domain.MainPin) length += axis * axis;
            TestRunner.Assert(Math.Abs(length - 1.0) < 1e-3, "unit axis");
        });

        TestRunner.Run("the tail rotor holds the torque, follows the pedals and dies with the tail", () =>
        {
            float hover = Km24Domain.MainRotorMaxWatts * .8f / (Km24Domain.RotorRpm * (float)Math.PI / 30f);
            float hold = Km24Domain.TailRotorThrust(hover, 0f, 1f, 1f);
            TestRunner.Assert(Math.Abs(hold * Km24Domain.TailRotorArmM - hover) < 1f, "hands off: no turn");
            TestRunner.Assert(Km24Domain.TailRotorThrust(hover, 1f, 1f, 1f) > hold, "right pedal pushes the tail to port, the nose right");
            TestRunner.Assert(Km24Domain.TailRotorThrust(hover, -1f, 1f, 1f) < hold, "left pedal lets the torque win");
            TestRunner.Assert(Km24Domain.TailRotorThrust(hover, 0f, 1f, .5f) < hold * .6f, "a damaged one cannot hold");
            TestRunner.AssertEqual(0f, Km24Domain.TailRotorThrust(hover, 1f, 1f, 0f), "a dead one does nothing");
            TestRunner.AssertEqual(0f, Km24Domain.TailRotorThrust(hover, 1f, 0f, 1f), "a standing one does nothing");
            TestRunner.Assert(Km24Domain.TailRotorThrust(1e6f, 1f, 1f, 1f) <= Km24Domain.TailRotorMaxN, "limit");
        });

        TestRunner.Run("rotor and drive", () =>
        {
            TestRunner.Assert(Math.Abs(Km24Domain.RotorTipSpeedMs - 220f) < 1f, "tip speed of the design");
            float same = Km24Domain.LiftScale(7550f, Km24Domain.RotorTipSpeedMs);
            TestRunner.Assert(same > 1.1f && same < 1.5f, $"a heavier aircraft needs more lift: {same}");
            TestRunner.Assert(Km24Domain.LiftScale(7550f, 240f) > same, "a slower rotor needs a bigger number");
            TestRunner.Assert(Km24Domain.LiftScale(0f, 0f) > 1f && Km24Domain.LiftScale(1f, 1e6f) < 4f, "odd donors stay within reason");
        TestRunner.Assert(Km24Domain.HingeLift(0f) == 1f && Km24Domain.HingeLift(.707f) > 1.15f && Km24Domain.HingeLift(.707f) < 1.2f, "a blade cut to its hinge keeps its lift");
            TestRunner.AssertEqual(0f, Km24Domain.DriveWatts(0), "no engine");
            TestRunner.AssertEqual(Km24Domain.EngineMaxWatts, Km24Domain.DriveWatts(1), "one engine");
            TestRunner.AssertEqual(Km24Domain.GearboxMaxWatts, Km24Domain.DriveWatts(2), "the gearbox limits two");
            TestRunner.AssertEqual(0f, Km24Domain.ConingDeg(0f, 1f), "blades hang at rest");
            TestRunner.Assert(Km24Domain.ConingDeg(1f, 1f) <= 9f, "coning inside the travel the model was swept through");
            TestRunner.Assert(Km24Domain.BlurAlpha(.2f) == 0f && Math.Abs(Km24Domain.BlurAlpha(1f) - 1f) < 1e-4f, "disc");
        });

        TestRunner.Run("stations and presets fit each other", () =>
        {
            TestRunner.AssertEqual(Km24Domain.StationCount, Km24Domain.Stations.Length, "station count");
            for (int i = 0; i < Km24Domain.Stations.Length; i++) TestRunner.AssertEqual(i, Km24Domain.Stations[i].Index, "station order");
            foreach ((string name, float fuel, string[] keys) in Km24Domain.Presets)
            {
                TestRunner.AssertEqual(Km24Domain.StationCount, keys.Length, name + " has a line for every station");
                TestRunner.Assert(fuel > 0f && fuel <= Km24Domain.FuelInternalKg, name + " fuel");
                for (int i = 0; i < keys.Length; i++)
                    TestRunner.Assert(keys[i] == null || Array.IndexOf(Km24Domain.Stations[i].MountKeys, keys[i]) >= 0, name + ": " + keys[i] + " fits station " + i);
            }
            TestRunner.AssertEqual("AB_Paratroopers_x8", Km24Domain.Presets[1].Keys[Km24Domain.TroopStation], "the assault preset brings the squad");
        });

        TestRunner.Run("dials, doors and liveries", () =>
        {
            TestRunner.AssertEqual(-135f, Km24Domain.NeedleDeg(-5f, 0f, 360f), "stop at the low end");
            TestRunner.AssertEqual(135f, Km24Domain.NeedleDeg(900f, 0f, 360f), "stop at the high end");
            TestRunner.AssertEqual(0f, Km24Domain.NeedleDeg(0f, -30f, 30f), "level flight stands upright on the climb dial");
            TestRunner.Assert(Km24Domain.EngineDoorsOpen(false, 0f, 0f, 0f) && !Km24Domain.EngineDoorsOpen(true, 0f, 0f, 0f)
                && !Km24Domain.EngineDoorsOpen(false, .5f, 0f, 0f) && !Km24Domain.EngineDoorsOpen(false, 0f, 0f, 30f), "engine doors open only parked and dead");
            TestRunner.AssertEqual(2, Km24Domain.LiveryNames.Length, "two skins, no more");
            TestRunner.AssertEqual(0, Km24Domain.LiveryIndex(null, null), "nobody: BDF");
            TestRunner.AssertEqual(1, Km24Domain.LiveryIndex("Primeva", null), "PALA by faction");
            TestRunner.AssertEqual(0, Km24Domain.LiveryIndex("Boscali Defense Force", "Tassaran Hill"), "a name from an older version: the faction decides");
            TestRunner.AssertEqual(1, Km24Domain.LiveryIndex("Boscali Defense Force", "PALA"), "a pick wins over the faction");
        });
    }
}
