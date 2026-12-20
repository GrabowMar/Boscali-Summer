using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Cb43DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("CB-43 Petrel (Concept E3 v2) Domain Math & Mutual Exclusion");

        TestRunner.Run("38 AeroParts sum cleanly to 100,000 kg empty mass and strictly between Darkreach & Mercator", () =>
        {
            TestRunner.AssertEqual(38, Cb43Domain.ExteriorParts.Length, "38 Concept E3 v2 AeroParts");
            float sum = 0f;
            for (int i = 0; i < Cb43Domain.ExteriorParts.Length; i++)
                sum += Cb43Domain.ExteriorParts[i].MassKg;
            TestRunner.Assert(Math.Abs(sum - Cb43Domain.EmptyMassKg) < 0.01f, $"Empty mass sum {sum} == 100000");

            // Strictly between SFB-81 Darkreach (27.4x36.5x6.04) and C-75 Mercator (51.3x75.0x13.8)
            TestRunner.Assert(Cb43Domain.LengthM > 27.4f && Cb43Domain.LengthM < 51.3f, "Length between Darkreach and Mercator");
            TestRunner.Assert(Cb43Domain.SpanUnsweptM > 36.5f && Cb43Domain.SpanUnsweptM < 75.0f, "Span between Darkreach and Mercator");
            TestRunner.Assert(Cb43Domain.HeightM > 6.04f && Cb43Domain.HeightM < 13.8f, "Height between Darkreach and Mercator");
            TestRunner.Assert(Cb43Domain.HeightM > 8.0f && Cb43Domain.HeightM < 20.0f, "Height exceeds hangar_med 8m and fits hangar_large1 20m");
        });

        TestRunner.Run("7 fuel tank groups sum cleanly to 86,000 kg and 4 engines reach 1,008 kN AB", () =>
        {
            TestRunner.AssertEqual(7, Cb43Domain.FuelTanks.Length, "7 integral fuel tank groups");
            float fuel = 0f;
            for (int i = 0; i < Cb43Domain.FuelTanks.Length; i++)
                fuel += Cb43Domain.FuelTanks[i].CapacityKg;
            TestRunner.Assert(Math.Abs(fuel - Cb43Domain.FuelInternalKg) < 0.01f, $"Fuel sum {fuel} == 86000");
            TestRunner.AssertEqual(4, Cb43Domain.EngineCount, "4 adaptive-cycle engines");
            TestRunner.Assert(Math.Abs(Cb43Domain.EngineCount * Cb43Domain.EngineTotalAbThrustN - 1008000f) < 1f, "1,008 kN total AB");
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

        TestRunner.Run("Swing-wing auto-schedule (M 0.55->0.90, 15->67.5 deg) and high-lift lockout", () =>
        {
            TestRunner.Assert(Math.Abs(Cb43Domain.ComputeAutoSweepFraction(0.40f)) < 1e-4f, "Unswept below M 0.55");
            TestRunner.Assert(Math.Abs(Cb43Domain.ComputeAutoSweepFraction(0.725f) - 0.5f) < 1e-3f, "Half-swept at M 0.725");
            TestRunner.Assert(Math.Abs(Cb43Domain.ComputeAutoSweepFraction(1.20f) - 1.0f) < 1e-4f, "Fully swept above M 0.90");
            TestRunner.Assert(Math.Abs(Cb43Domain.ComputeSweepAngleDeg(0f) - 15.0f) < 1e-3f, "15 deg min sweep");
            TestRunner.Assert(Math.Abs(Cb43Domain.ComputeSweepAngleDeg(1f) - 67.5f) < 1e-3f, "67.5 deg max sweep");
            TestRunner.Assert(!Cb43Domain.AreHighLiftSurfacesLocked(0.10f), "Flaps/slats unlocked below 0.20");
            TestRunner.Assert(Cb43Domain.AreHighLiftSurfacesLocked(0.25f), "Flaps/slats locked above 0.20");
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

        TestRunner.Run("Dynamic low-observable RCS modulates with wing sweep, open weapon bays, ramp, and gear", () =>
        {
            float sweptLo = Cb43Domain.ComputeLiveRcs(1f, false, false, false);
            float unswept = Cb43Domain.ComputeLiveRcs(0f, false, false, false);
            float bayBloom = Cb43Domain.ComputeLiveRcs(1f, true, false, false);
            float rampBloom = Cb43Domain.ComputeLiveRcs(0f, false, true, false);
            float gearDown = Cb43Domain.ComputeLiveRcs(0f, false, false, true);

            TestRunner.Assert(Math.Abs(sweptLo - 0.22f) < 1e-3f, $"Swept LO RCS {sweptLo:F2} == 0.22");
            TestRunner.Assert(Math.Abs(unswept - 0.42f) < 1e-3f, $"Unswept RCS {unswept:F2} == 0.42");
            TestRunner.Assert(bayBloom > 1.10f && bayBloom > sweptLo + 0.8f, $"Bay open RCS bloom {bayBloom:F2}");
            TestRunner.Assert(Math.Abs(rampBloom - 1.35f) < 1e-3f, $"Ramp open RCS bloom {rampBloom:F2} == 1.35");
            TestRunner.Assert(gearDown > unswept + 0.40f, $"Gear down RCS {gearDown:F2}");
        });

        TestRunner.Run("Adaptive 3-stream propulsion scales fuel burn & dorsal-trough IR across ECO, DRY DASH, and REHEAT AB", () =>
        {
            Cb43PropulsionState eco = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.Auto, 0.65f, 0.68f, 0.25f);
            TestRunner.AssertEqual("3-STRM ECO", eco.RegimeLabel, "Auto cruise engages 3-stream eco");
            TestRunner.Assert(eco.FuelBurnScale < 0.75f, "Eco cuts fuel burn");
            TestRunner.Assert(eco.IrScale < 0.70f, "Eco film-cools dorsal trough IR");

            Cb43PropulsionState forcedEco = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.EcoCruise, 0.85f, 0.92f, 1.0f);
            TestRunner.AssertEqual("3-STRM ECO", forcedEco.RegimeLabel, "Explicit ECO mode holds 3-stream below AB");

            Cb43PropulsionState dryDash = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.SupersonicDash, 0.85f, 0.95f, 1.0f);
            TestRunner.AssertEqual("DRY DASH", dryDash.RegimeLabel, "High dry throttle engages DRY DASH");
            TestRunner.Assert(dryDash.FuelBurnScale > eco.FuelBurnScale && dryDash.IrScale > eco.IrScale, "Dry dash burns hotter than eco");

            Cb43PropulsionState reheat = Cb43Domain.ComputeAdaptivePropulsion(Cb43EngineMode.Auto, 0.98f, 1.25f, 1.0f);
            TestRunner.AssertEqual("REHEAT AB", reheat.RegimeLabel, "Full throttle engages REHEAT AB");
            TestRunner.Assert(reheat.InAfterburner && reheat.IrScale > 1.0f, "Reheat AB spikes IR");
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
