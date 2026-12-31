using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Sb91DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("SB-91 Needletail domain: mass, fuel, sweep, arm IK, fingers, reels, sleep, lasers");

        TestRunner.Run("parts sum to 232.6 t OEW, parents precede children, tanks sum to 260 t on real parts", () =>
        {
            float massSum = 0f;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Cb43Domain.PartSpec part in Sb91Domain.ExteriorParts)
            {
                TestRunner.Assert(part.MassKg > 0f, part.Name + " positive mass");
                TestRunner.Assert(part.ParentName == null || seen.Contains(part.ParentName), part.Name + " parent precedes child");
                TestRunner.Assert(seen.Add(part.Name), part.Name + " listed once");
                massSum += part.MassKg;
            }
            TestRunner.Assert(Math.Abs(massSum - Sb91Domain.EmptyMassKg) < 0.01f, $"empty mass sum {massSum} != {Sb91Domain.EmptyMassKg}");

            float fuelSum = 0f;
            foreach (Cb43Domain.TankSpec tank in Sb91Domain.FuelTanks)
            {
                TestRunner.Assert(seen.Contains(tank.HostPartName), "tank host " + tank.HostPartName);
                fuelSum += tank.CapacityKg;
            }
            TestRunner.Assert(Math.Abs(fuelSum - Sb91Domain.FuelInternalKg) < 0.01f, $"fuel sum {fuelSum} != {Sb91Domain.FuelInternalKg}");
            TestRunner.AssertEqual(1.0f, Sb91Domain.ArmorTier, "ArmorTier must stay 1.0");
            TestRunner.Assert(Sb91Domain.IsLargeHangarHostKey("CargoJet1") && !Sb91Domain.IsLargeHangarHostKey("Fighter1"), "large hangar host");
        });

        TestRunner.Run("swing wings sweep 15..62.5 deg and lock <= 25 deg whenever an arm or line is out", () =>
        {
            TestRunner.Assert(Math.Abs(Sb91Domain.SweepDegFromFrac(0f) - 15.0f) < 1e-3f, "min sweep 15 deg");
            TestRunner.Assert(Math.Abs(Sb91Domain.SweepDegFromFrac(1f) - 62.5f) < 1e-3f, "max sweep 62.5 deg");

            float clamped = Sb91Domain.ComputeAllowedSweepFrac(1.0f, armOrLineOut: true);
            TestRunner.Assert(Sb91Domain.SweepDegFromFrac(clamped) <= 25.001f, "ops clamp <= 25 deg");
            TestRunner.Assert(Math.Abs(Sb91Domain.ComputeAllowedSweepFrac(0.85f, armOrLineOut: false) - 0.85f) < 1e-4f, "clean sweep unclamped");

            TestRunner.Assert(Sb91Domain.CanDeployHighLift(0f, 110f, false), "high-lift allowed at 15 deg low speed");
            TestRunner.Assert(!Sb91Domain.CanDeployHighLift(0.25f, 110f, true), "high-lift locked when swept");
        });

        TestRunner.Run("two-link catch arm IK reaches 8.56 m below belly and bends elbow toward nose", () =>
        {
            float shX = Sb91Domain.BayFrontX + Sb91Domain.ShoulderBayX;
            float shZ = Sb91Domain.ShoulderZ;

            Sb91Domain.ArmWristGen(0, 0f, Sb91FighterKind.Fs12, out float w0x, out float w0z);
            Sb91Domain.ArmWristGen(0, 1f, Sb91FighterKind.Fs12, out float w1x, out float w1z);
            TestRunner.Assert(Math.Abs((w0z - w1z) - Sb91Domain.CatchDropZ) < 0.01f, "arm drop matches 9.55 m");
            TestRunner.Assert(w1x > w0x, "wrist moves aft on extension");

            foreach (float t in new[] { 0f, 0.35f, 0.7f, 1f })
            {
                Sb91Domain.ArmWristGen(0, t, Sb91FighterKind.Fs12, out float wx, out float wz);
                Sb91Domain.ArmElbowGen(shX, shZ, wx, wz, out float ex, out float ez);
                float upper = (float)Math.Sqrt((ex - shX) * (ex - shX) + (ez - shZ) * (ez - shZ));
                float fore = (float)Math.Sqrt((wx - ex) * (wx - ex) + (wz - ez) * (wz - ez));
                TestRunner.Assert(Math.Abs(upper - Sb91Domain.UpperArmM) < 0.02f, $"upper link len at t={t}: {upper}");
                TestRunner.Assert(Math.Abs(fore - Sb91Domain.ForeArmM) < 0.02f, $"fore link len at t={t}: {fore}");
                TestRunner.Assert(ex < shX, $"elbow bends toward nose at t={t}");
            }

            Sb91Domain.ArmElbowGen(shX, shZ, w0x, w0z, out float e0x, out float e0z);
            Sb91Domain.ArmJacksGen(shX, shZ, e0x, e0z, w0x, w0z,
                out float a0x, out float a0z, out float a1x, out float a1z,
                out float b0x, out float b0z, out float b1x, out float b1z);
            TestRunner.Assert(Math.Abs(a0x - (shX - Sb91Domain.JackAForwardM)) < 1e-4f, "JackA mount forward");
            TestRunner.Assert((a1x - a0x) * (a1x - a0x) + (a1z - a0z) * (a1z - a0z) > 1.0f, "JackA nonzero length");
            TestRunner.Assert((b1x - b0x) * (b1x - b0x) + (b1z - b0z) * (b1z - b0z) > 1.0f, "JackB nonzero length");
        });

        TestRunner.Run("belly fingers close flush empty, contour to fighter when aboard, and clear bay when open", () =>
        {
            Sb91Domain.FingerPlacement(0, 4, 0f, null, out float sClosed, out float shClosed, out float liftClosed);
            TestRunner.Assert(Math.Abs(sClosed - 1f) < 0.02f && shClosed < 0.02f && liftClosed < 0.001f, "closed empty finger flush");

            Sb91Domain.FingerPlacement(0, 4, 0f, Sb91FighterKind.Fs12, out float sAboard, out float shAboard, out _);
            TestRunner.Assert(sAboard < sClosed && shAboard > 0.05f, "closed on fighter leaves fighter cutout");

            Sb91Domain.FingerPlacement(0, 4, 1f, null, out float sOpen, out float shOpen, out float liftOpen);
            TestRunner.Assert(sOpen < 0.7f && shOpen > 1.0f && liftOpen > 0.02f, "open finger retracts into belly slot");
        });

        TestRunner.Run("boarding hood, inner-engine shutters, stern basket, and gear stages match spec", () =>
        {
            TestRunner.Assert(Math.Abs(Sb91Domain.HoodScaleY(0f, Sb91FighterKind.Fs12) - 1f) < 1e-3f, "hood stowed scale = 1");
            TestRunner.Assert(Sb91Domain.HoodScaleY(1f, Sb91FighterKind.Fs20) > Sb91Domain.HoodScaleY(1f, Sb91FighterKind.Fs12), "FS-20 deeper sill needs longer hood");
            TestRunner.Assert(Math.Abs(Sb91Domain.ShutterScaleX(0f) - 1f) < 1e-3f && Math.Abs(Sb91Domain.ShutterScaleX(1f) - 20f) < 0.05f, "shutter 1..20 scale");

            Sb91Domain.SternBasketOffsetGen(0f, out float dx0, out float dz0);
            Sb91Domain.SternBasketOffsetGen(1f, out float dx1, out float dz1);
            TestRunner.Assert(Math.Abs(dx0) < 1e-3f && Math.Abs(dz0) < 1e-3f, "basket starts at stowed offset 0");
            TestRunner.Assert(dx1 > 30f && dz1 < -4f, $"basket deploys aft and down: dx={dx1}, dz={dz1}");

            Sb91Domain.GearStages(0.15f, out float d1, out float l1);
            Sb91Domain.GearStages(0.65f, out float d2, out float l2);
            TestRunner.Assert(Math.Abs(d1 - 0.5f) < 1e-3f && l1 == 0f, "doors open first");
            TestRunner.Assert(Math.Abs(d2 - 1f) < 1e-3f && Math.Abs(l2 - 0.5f) < 1e-3f, "legs extend after doors");
        });

        TestRunner.Run("inner-engine sleep, carried mass, catch box, RCS, liveries, and point-defense laser", () =>
        {
            TestRunner.Assert(Sb91Domain.CanSleepInnerEngines(210f, 6000f, 0.55f, false, false), "sleep allowed on station");
            TestRunner.Assert(!Sb91Domain.CanSleepInnerEngines(210f, 6000f, 0.55f, false, true), "no sleep with arm/line out");
            TestRunner.Assert(!Sb91Domain.CanSleepInnerEngines(210f, 1000f, 0.55f, false, false), "no sleep below 2 km");

            float aboard = Sb91Domain.ComputeCarriedMassKg(2, 2, true);
            TestRunner.Assert(Math.Abs(aboard - 43000f) < 1f, $"full complement {aboard} kg == 43 t");

            TestRunner.Assert(Sb91Domain.IsInsideCatchBox(1.5f, -2.0f, 2.5f, 3.0f), "inside 3 m catch box");
            TestRunner.Assert(!Sb91Domain.IsInsideCatchBox(3.5f, 0f, 0f, 2.0f), "outside 3 m catch box");
            TestRunner.Assert(Sb91Domain.IsCatchSpeedSafe(150f) && !Sb91Domain.IsCatchSpeedSafe(80f), "catch speed window");

            float rcsClean = Sb91Domain.ComputeLiveRcs(false, false, false, 0f);
            float rcsSwept = Sb91Domain.ComputeLiveRcs(false, false, false, 1f);
            float rcsOpen = Sb91Domain.ComputeLiveRcs(true, true, true, 0f);
            TestRunner.Assert(rcsSwept < rcsClean && rcsOpen > rcsClean + 2f, "RCS responds to sweep and doors");

            TestRunner.AssertEqual(0, Sb91Domain.ResolveLiveryIndex("BDF", null), "BDF faction");
            TestRunner.AssertEqual(1, Sb91Domain.ResolveLiveryIndex("PALA", null), "PALA faction");
            TestRunner.AssertEqual(1, Sb91Domain.ResolveLiveryIndex("BDF", "PALA"), "explicit PALA livery overrides faction");

            Sb91LaserState s = new Sb91LaserState(1f, false, false, "LASER RDY");
            for (int i = 0; i < 60; i++) s = Sb91Domain.StepDefenseLaser(s.Charge01, s.Overheated, true, true, true, 0.1f);
            TestRunner.Assert(s.Overheated && !s.Lasing, "laser overheats after sustained engagement");
            for (int i = 0; i < 40; i++) s = Sb91Domain.StepDefenseLaser(s.Charge01, s.Overheated, true, false, true, 0.1f);
            TestRunner.Assert(!s.Overheated && s.Charge01 >= Sb91Domain.LaserRecoveryCharge, "laser recovers after cooling");
        });
    }
}
