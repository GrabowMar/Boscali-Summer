using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Cb43DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("CB-43 Petrel: numbers, bays, roles and systems");

        TestRunner.Run("Parts sum to the 148,000 kg of the empty aircraft and it fits only hangar_large1", () =>
        {
            TestRunner.AssertEqual(45, Cb43Domain.ExteriorParts.Length, "45 parts");
            float sum = 0f;
            for (int i = 0; i < Cb43Domain.ExteriorParts.Length; i++)
            {
                Cb43Domain.PartSpec part = Cb43Domain.ExteriorParts[i];
                sum += part.MassKg;
                TestRunner.Assert(part.ParentName == null || Array.FindIndex(Cb43Domain.ExteriorParts, p => p.Name == part.ParentName) is int at && at >= 0 && at < i,
                    part.Name + " comes after its parent");
            }
            TestRunner.Assert(Math.Abs(sum - Cb43Domain.EmptyMassKg) < 0.01f, $"Empty mass sum {sum}");

            // hangar_large1: 80 m wide, 20 m high, 79.5 m long; hangar_med is 8 m high.
            TestRunner.Assert(Cb43Domain.SpanM < 78f && Cb43Domain.LengthM < 77f && Cb43Domain.HeightM < 18.5f, "Fits hangar_large1");
            TestRunner.Assert(Cb43Domain.HeightM > 8f, "Too tall for hangar_med");
        });

        TestRunner.Run("Tanks sum to 150,000 kg, full tanks leave room for a load, and the thrust lifts it", () =>
        {
            float fuel = 0f;
            for (int i = 0; i < Cb43Domain.FuelTanks.Length; i++)
                fuel += Cb43Domain.FuelTanks[i].CapacityKg;
            TestRunner.Assert(Math.Abs(fuel - Cb43Domain.FuelInternalKg) < 0.01f, $"Fuel sum {fuel}");
            TestRunner.AssertEqual(4, Cb43Domain.EngineCount, "4 engines");
            float spare = Cb43Domain.MtowKg - Cb43Domain.EmptyMassKg - Cb43Domain.FuelInternalKg;
            TestRunner.Assert(spare >= 40000f, $"{spare} kg of load with full tanks");
            TestRunner.Assert(Cb43Domain.MaxPayloadKg > 62000f && Cb43Domain.CargoHoldMassLimitKg <= Cb43Domain.MaxPayloadKg, "The hold takes no more than the aircraft");
            TestRunner.Assert(Cb43Domain.EngineCount * Cb43Domain.EngineTotalWetThrustN > 0.30f * Cb43Domain.MtowKg * 9.81f, "Thrust to weight above 0.30 with water");
        });

        TestRunner.Run("One aircraft, three roles: the hold decides, the bomb bays stay armed", () =>
        {
            TestRunner.AssertEqual("BOMBER", Cb43Domain.RoleLabel(Cb43Domain.RoleOf(false, false)), "Empty hold or bombs");
            TestRunner.AssertEqual("AIRLIFT", Cb43Domain.RoleLabel(Cb43Domain.RoleOf(false, true)), "Cargo");
            TestRunner.AssertEqual("TANKER", Cb43Domain.RoleLabel(Cb43Domain.RoleOf(true, false)), "Skywell kit");
            TestRunner.Assert(Cb43Domain.TankerStockKg <= ushort.MaxValue, "The stock goes over the wire as an ushort");
            foreach (Cb43Domain.HardpointSetSpec set in Cb43Domain.HardpointSets)
                TestRunner.AssertEqual(set.Index != Cb43Domain.Bay3SkywellSlot && set.Index != Cb43Domain.Bay3CargoSlot, set.Twin, set.Name + " racks");
        });

        TestRunner.Run("HardpointSet mutual exclusion enforces Bay 3 Skywell vs Weapons vs Cargo and Combined 1+2", () =>
        {
            TestRunner.AssertEqual(6, Cb43Domain.HardpointSets.Length, "6 HardpointSets");

            // Symmetric mutual exclusion pairs
            TestRunner.Assert(Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.Bay3SkywellSlot, Cb43Domain.Bay3WeaponsSlot),
                "Bay 3 Skywell precludes Bay 3 Weapons");
            TestRunner.Assert(Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.Bay3SkywellSlot, Cb43Domain.Bay3CargoSlot),
                "Bay 3 Skywell precludes Bay 3 Cargo");
            TestRunner.Assert(Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.Bay3WeaponsSlot, Cb43Domain.Bay3CargoSlot),
                "Bay 3 Weapons precludes Bay 3 Cargo");
            TestRunner.Assert(Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.CombinedBay12Slot, Cb43Domain.Bay1Slot),
                "Combined 1+2 precludes Bay 1");
            TestRunner.Assert(Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.CombinedBay12Slot, Cb43Domain.Bay2Slot),
                "Combined 1+2 precludes Bay 2");

            // Skywell in Bay 3 MUST allow Bays 1 & 2 armed!
            TestRunner.Assert(!Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.Bay3SkywellSlot, Cb43Domain.Bay1Slot),
                "Skywell keeps Bay 1 armed");
            TestRunner.Assert(!Cb43Domain.AreSlotsMutuallyExclusive(Cb43Domain.Bay3SkywellSlot, Cb43Domain.Bay2Slot),
                "Skywell keeps Bay 2 armed");

            // Loadout consistency checks
            TestRunner.Assert(Cb43Domain.IsLoadoutConsistent(new[] { true, true, false, true, false, false }),
                "Bays 1+2 armed + Bay 3 Skywell is valid");
            TestRunner.Assert(!Cb43Domain.IsLoadoutConsistent(new[] { true, true, true, true, false, false }),
                "Bay 3 Weapons + Bay 3 Skywell simultaneously is invalid");
            TestRunner.Assert(!Cb43Domain.IsLoadoutConsistent(new[] { true, false, false, false, false, true }),
                "Bay 1 + Combined 1+2 simultaneously is invalid");
            TestRunner.Assert(Cb43Domain.IsLoadoutConsistent(new[] { false, false, false, false, true, true }),
                "Combined 1+2 + Bay 3 Cargo is valid");
        });

        TestRunner.Run("Slats and flaps come out slow or with the gear", () =>
        {
            TestRunner.Assert(Cb43Domain.HighLiftOut(Cb43Domain.ApproachSpeedMs, false), "Out on approach");
            TestRunner.Assert(Cb43Domain.HighLiftOut(200f, true), "Out with the gear");
            TestRunner.Assert(!Cb43Domain.HighLiftOut(200f, false), "In at cruise");
        });

        TestRunner.Run("CB-43 registers exclusively in hangar_large1 (CargoJet1 host), never medium/small hangars", () =>
        {
            TestRunner.Assert(Cb43Domain.IsLargeHangarHostKey("CargoJet1"), "hangar_large1 lists CargoJet1");
            TestRunner.Assert(!Cb43Domain.IsLargeHangarHostKey("Darkreach"), "hangar_med lists Darkreach (8m door too low)");
            TestRunner.Assert(!Cb43Domain.IsLargeHangarHostKey("FastBomber1"), "hangar_med lists FastBomber1");
            TestRunner.Assert(!Cb43Domain.IsLargeHangarHostKey("Multirole1"), "shelters excluded");
            TestRunner.Assert(!Cb43Domain.IsLargeHangarHostKey(null), "null excluded");
        });

        TestRunner.Run("Heavy tricycle gear load share, static stroke, and speed-narrowed nose steering", () =>
        {
            TestRunner.Assert(Math.Abs(Cb43Domain.NoseGear.LoadShare + 2f * Cb43Domain.MainGear.LoadShare - 1f) < 1e-4f,
                "Gear load shares sum to 1.0");
            foreach (var (name, gear) in new[] { ("nose", Cb43Domain.NoseGear), ("main", Cb43Domain.MainGear) })
            {
                float stroke = Cb43Domain.GearTuneMassKg * 9.81f * gear.LoadShare / gear.SpringRate;
                TestRunner.Assert(stroke > 0.08f && stroke < 0.16f, $"{name} static stroke {stroke:F3} m");
                TestRunner.Assert(gear.MaxCompression < gear.Travel, $"{name} maxCompression < travel");
            }
            TestRunner.Assert(Math.Abs(Cb43Domain.NoseSteerLockDeg(0f) - Cb43Domain.NoseSteerMaxDeg) < 1e-3f, "Full steer parked");
            TestRunner.Assert(Cb43Domain.NoseSteerLockDeg(60f) < 18f, "Narrow steer at high taxi speed");
        });

        TestRunner.Run("Radar echo grows with open bays, ramp, gear and hose pods", () =>
        {
            float clean = Cb43Domain.ComputeLiveRcs(false, false, false, false);
            TestRunner.Assert(Math.Abs(clean - Cb43Domain.RadarSize) < 1e-3f, "Clean echo is the one in the catalogue");
            TestRunner.Assert(Cb43Domain.ComputeLiveRcs(true, false, false, false) > clean + 2f, "Bays bloom");
            TestRunner.Assert(Cb43Domain.ComputeLiveRcs(false, true, false, false) > clean + 2f, "Ramp blooms");
            TestRunner.Assert(Cb43Domain.ComputeLiveRcs(false, false, true, false) > clean + 0.5f, "Gear shows");
            TestRunner.Assert(Cb43Domain.ComputeLiveRcs(false, false, false, true) > clean + 0.5f, "Hose pods show");
        });

        TestRunner.Run("Engine regimes scale fuel and heat: ECO, MAX DRY, WATER INJ", () =>
        {
            Cb43PropulsionState eco = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.Auto, 0.65f, 0.68f);
            TestRunner.AssertEqual("3-STRM ECO", eco.RegimeLabel, "Auto cruise is economical");
            TestRunner.Assert(eco.FuelBurnScale < 0.75f && eco.IrScale < 0.70f, "Eco cuts fuel and heat");

            TestRunner.AssertEqual("3-STRM ECO", Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.EcoCruise, 0.85f, 0.90f).RegimeLabel, "ECO holds below water injection");

            Cb43PropulsionState dry = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.MaxDry, 0.85f, 0.90f);
            TestRunner.AssertEqual("MAX DRY", dry.RegimeLabel, "MAX DRY");
            TestRunner.Assert(dry.FuelBurnScale > eco.FuelBurnScale && dry.IrScale > eco.IrScale, "Dry burns hotter than eco");

            Cb43PropulsionState wet = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.Auto, 0.98f, 0.2f);
            TestRunner.AssertEqual("WATER INJ", wet.RegimeLabel, "Full throttle injects water");
            TestRunner.Assert(wet.WaterInjection && !dry.WaterInjection, "Only there");
        });

        TestRunner.Run("Strategic AN/AAQ-45 DIRCM drains on IR threats, overheats at floor, and recovers above threshold", () =>
        {
            Cb43DircmState rdy = Cb43Domain.StepDircm(1f, false, true, false, true, 0.1f);
            TestRunner.AssertEqual("DIRCM RDY", rdy.StatusLabel, "Ready when enabled and clear");
            TestRunner.Assert(!rdy.Lasing, "Idle when no IR threat");

            Cb43DircmState lase = Cb43Domain.StepDircm(1f, false, true, true, true, 1.0f);
            TestRunner.Assert(lase.Lasing && lase.Charge01 < 0.75f, "Drains capacitor while lasing IR missile");
            TestRunner.AssertEqual("DIRCM LASE", lase.StatusLabel, "Status shows active lasing");

            Cb43DircmState hot = Cb43Domain.StepDircm(0.10f, false, true, true, true, 1.0f);
            TestRunner.Assert(hot.Overheated && !hot.Lasing, "Overheats when capacitor depletes");
            TestRunner.AssertEqual("DIRCM COOL", hot.StatusLabel, "Status shows cooldown");

            Cb43DircmState stillCooling = Cb43Domain.StepDircm(0.20f, true, true, true, true, 0.5f);
            TestRunner.Assert(stillCooling.Overheated && !stillCooling.Lasing, "Hysteresis holds until recovery threshold");

            Cb43DircmState recovered = Cb43Domain.StepDircm(0.30f, true, true, false, true, 1.0f);
            TestRunner.Assert(!recovered.Overheated && recovered.Charge01 >= Cb43Domain.DircmRecoveryThreshold, "Recovers above 35%");

            Cb43DircmState stby = Cb43Domain.StepDircm(0.80f, false, false, true, true, 0.5f);
            TestRunner.Assert(!stby.Lasing && stby.StatusLabel == "DIRCM STBY", "Standby suppresses lasing");
        });
    }
}
