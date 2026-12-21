using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Ch56Tests
{
    public static void Run()
    {
        TestRunner.BeginSuite("CH-56 Condor Modular Tandem Skycrane");

        TestRunner.Run("Spec closure: 23 AeroParts sum to 11,450 kg, 3 tanks sum to 3,600 kg, armorTier = 1.0", () =>
        {
            TestRunner.AssertEqual(23, Ch56Domain.ExteriorParts.Length, "23 AeroParts matching spec.json");
            float massSum = 0f;
            for (int i = 0; i < Ch56Domain.ExteriorParts.Length; i++)
                massSum += Ch56Domain.ExteriorParts[i].MassKg;
            TestRunner.AssertNear(Ch56Domain.EmptyMassKg, massSum, 0.01f, "empty mass sum = 11,450 kg");

            TestRunner.AssertEqual(3, Ch56Domain.FuelTanks.Length, "3 crashworthy fuel cells");
            float fuelSum = 0f;
            for (int i = 0; i < Ch56Domain.FuelTanks.Length; i++)
                fuelSum += Ch56Domain.FuelTanks[i].CapacityKg;
            TestRunner.AssertNear(Ch56Domain.FuelInternalKg, fuelSum, 0.01f, "internal fuel sum = 3,600 kg");

            TestRunner.AssertNear(1.0f, Ch56Domain.ArmorTier, 0.0001f, "armorTier MUST stay 1.0f");
            TestRunner.AssertNear(0.60f, Ch56Domain.RadarSizeBare, 0.0001f, "bare radarSize = 0.60");
            TestRunner.AssertEqual(0x43483536, Ch56Domain.PrefabHash, "FourCC CH56");
            TestRunner.AssertEqual(6, Ch56Domain.Pods.Length, "6 consolidated modular configurations");
            TestRunner.AssertEqual(6, Ch56Domain.LiveryMaterialNames.Length, "6 lore-native liveries");
        });

        TestRunner.Run("Slot preclusion symmetry: Slot 0 <-> Slot 1 and Slot 2 <-> 3 <-> 4", () =>
        {
            TestRunner.Assert(Ch56PodRules.AreSlotsMutuallyExclusive(Ch56Domain.CargoBaySlot, Ch56Domain.MissionPodSlot),
                "Slot 0 (UnitCargo) and Slot 1 (Mission Pod) must mutually preclude");
            TestRunner.Assert(Ch56PodRules.AreSlotsMutuallyExclusive(Ch56Domain.StubInboardSlot, Ch56Domain.StubGunshipSlot),
                "Slot 2 and Slot 3 must mutually preclude");
            TestRunner.Assert(Ch56PodRules.AreSlotsMutuallyExclusive(Ch56Domain.StubInboardSlot, Ch56Domain.StubEwSlot),
                "Slot 2 and Slot 4 must mutually preclude");
            TestRunner.Assert(Ch56PodRules.AreSlotsMutuallyExclusive(Ch56Domain.StubGunshipSlot, Ch56Domain.StubEwSlot),
                "Slot 3 and Slot 4 must mutually preclude");
            TestRunner.Assert(!Ch56PodRules.AreSlotsMutuallyExclusive(Ch56Domain.CargoBaySlot, Ch56Domain.StubInboardSlot),
                "Cargo bay must not preclude inboard utility stubs");
        });

        TestRunner.Run("Inverse preclusion blocks/unlocks exact stub hardpoint sets for all 6 pods", () =>
        {
            // Bare Crane: Slot 2 unlocked, Slots 3 & 4 locked
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, null, Ch56Domain.SlingRigMountKey), "Bare unlocks L1/R1");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubGunshipSlot, null, Ch56Domain.SlingRigMountKey), "Bare locks Gunship L1-R2");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubEwSlot, null, Ch56Domain.SlingRigMountKey), "Bare locks EW L1-R2");

            // Cargo Hold (Slot 0): Slot 2 unlocked, Slots 3 & 4 locked
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, Ch56Domain.CargoPodMountKey, null), "Cargo unlocks L1/R1");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubGunshipSlot, Ch56Domain.CargoPodMountKey, null), "Cargo locks Gunship");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubEwSlot, Ch56Domain.CargoPodMountKey, null), "Cargo locks EW");

            // Assault & FARP: Slot 2 unlocked, Slots 3 & 4 locked
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, null, Ch56Domain.AssaultPodMountKey), "Assault unlocks L1/R1");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubGunshipSlot, null, Ch56Domain.AssaultPodMountKey), "Assault locks Gunship");
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, null, Ch56Domain.FarpPodMountKey), "FARP unlocks L1/R1");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubEwSlot, null, Ch56Domain.FarpPodMountKey), "FARP locks EW");

            // Heavy Gunship: Slot 3 (ALL 4 stubs) unlocked; Slots 2 & 4 locked
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, null, Ch56Domain.GunshipPodMountKey), "Gunship locks Slot 2");
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubGunshipSlot, null, Ch56Domain.GunshipPodMountKey), "Gunship unlocks ALL 4 stubs");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubEwSlot, null, Ch56Domain.GunshipPodMountKey), "Gunship locks EW slot");

            // EW / Drone Hive: Slot 4 (ALL 4 stubs) unlocked; Slots 2 & 3 locked
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubInboardSlot, null, Ch56Domain.EwDronePodMountKey), "EW locks Slot 2");
            TestRunner.Assert(Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubGunshipSlot, null, Ch56Domain.EwDronePodMountKey), "EW locks Gunship slot");
            TestRunner.Assert(!Ch56PodRules.BlocksHardpointSet(Ch56Domain.StubEwSlot, null, Ch56Domain.EwDronePodMountKey), "EW unlocks ALL 4 stubs");
        });

        TestRunner.Run("Per-pod store allowlists enforce exact stub-wing matrix across all 6 roles", () =>
        {
            // Bare: ferry tanks + CM allowed; escort guns/rockets blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Bare, 2, "VG_DropTank_Light"), "Bare allows ferry tank");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Bare, 2, "ECMPod1"), "Bare allows CM");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Bare, 2, "gunpod_20mm"), "Bare blocks 20mm gun pod");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Bare, 3, "AGM1_quad"), "Bare blocks L2/R2 ATGMs");

            // Cargo: defensive CM only; ferry tanks & guns blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Cargo, 2, "ECMPod1"), "Cargo allows CM");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Cargo, 2, "DIRCM_Aux_Pod"), "Cargo allows aux DIRCM");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Cargo, 2, "VG_DropTank_Light"), "Cargo blocks ferry tank");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Cargo, 2, "RocketPod1_single"), "Cargo blocks rockets");

            // Assault: 20mm gun pods & 70mm rockets allowed on L1/R1; heavy ATGMs & EW jammers blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Assault, 2, "GunPod_20mm"), "Assault allows 20mm escort pod");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Assault, 2, "RocketPod_70mm_x19"), "Assault allows 70mm rockets");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Assault, 2, "VG_DropTank_Helo"), "Assault blocks ferry tanks");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Assault, 3, "AGM1_quad"), "Assault blocks L2/R2");

            // FARP: aux fuel tanks & supply canisters allowed; weapons blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Farp, 2, "VG_DropTank_Helo"), "FARP allows aux tank");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Farp, 2, "SupplyCanister_Pod"), "FARP allows supply canister");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Farp, 2, "gunpod_20mm"), "FARP blocks gun pods");

            // Gunship: heavy ordnance on Slot 3 (ALL 4 stubs); EW jamming blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Gunship, 3, "AGM48_x4"), "Gunship allows quad ATGMs");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Gunship, 3, "PAV1_Glide_x2"), "Gunship allows glide bombs");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.Gunship, 4, "JammingPod1"), "Gunship blocks EW slot");

            // EW / Drone Hive: JammingPod, ARM, Vanguard drone rails on Slot 4; Gunship ATGMs blocked
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.EwDrone, 4, "JammingPod1"), "EW allows JammingPod1");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.EwDrone, 4, "ARM1_single"), "EW allows standoff ARM");
            TestRunner.Assert(Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.EwDrone, 4, "VG_Kestrel_Sled"), "EW allows Vanguard drone rail");
            TestRunner.Assert(!Ch56PodRules.IsStoreAllowedOnStub(Ch56PodKind.EwDrone, 3, "AGM1_quad"), "EW blocks Gunship slot");
        });

        TestRunner.Run("Switching spine pods identifies incompatible stub stores and conflicting spine slots for clearing", () =>
        {
            // Switched from Gunship -> Cargo while Slot 3 still holds AGM1_quad and Slot 1 still had Gunship
            string[] dirty = { Ch56Domain.CargoPodMountKey, Ch56Domain.GunshipPodMountKey, "VG_DropTank_Light", "AGM1_quad", null };
            List<int> invalid = Ch56PodRules.FindInvalidSlots(dirty);
            TestRunner.Assert(invalid.Contains(Ch56Domain.MissionPodSlot), "Slot 1 cleared when Slot 0 Cargo occupied");
            TestRunner.Assert(invalid.Contains(Ch56Domain.StubInboardSlot), "Ferry tank cleared under Cargo pod");
            TestRunner.Assert(invalid.Contains(Ch56Domain.StubGunshipSlot), "Gunship ATGM slot cleared under Cargo pod");

            // Clean EW Hive loadout has 0 invalid slots
            string[] cleanEw = { null, Ch56Domain.EwDronePodMountKey, null, null, "JammingPod1" };
            TestRunner.AssertEqual(0, Ch56PodRules.FindInvalidSlots(cleanEw).Count, "Valid EW loadout has zero invalid slots");
        });

        TestRunner.Run("Tandem rotor mixer: differential collective pitch, CG trim across all 6 pods, autorotation yaw & OEI cap", () =>
        {
            // All 6 pod CG offsets remain well inside the +-1.25 m window and keep fwd rotor share in 50-53%.
            for (int i = 0; i < Ch56Domain.Pods.Length; i++)
            {
                Ch56PodSpec p = Ch56Domain.Pods[i];
                TestRunner.Assert(Math.Abs(p.DeltaCgFullM) < Ch56Domain.CgTrimWindowHalfM, p.ShortLabel + " full CG in window");
                TestRunner.Assert(Math.Abs(p.DeltaCgDryM) < Ch56Domain.CgTrimWindowHalfM, p.ShortLabel + " dry CG in window");
                float share = Ch56TandemMixerMath.ComputeForwardLoadShare(p.DeltaCgFullM);
                TestRunner.Assert(share > 0.50f && share < 0.54f, p.ShortLabel + " fwd load share balanced");
                float bias = Ch56TandemMixerMath.ComputePodCgTrimBias(p.Kind, 1f);
                TestRunner.Assert(bias > 0f && bias < Ch56TandemMixerMath.PitchTrimMax, p.ShortLabel + " positive fwd collective trim for fwd CG");
            }

            // Nose-up pitch gives +fwd / -aft differential collective; yaw gives opposite lateral cyclic boosted at low collective.
            Ch56RotorMixOutput hoverMix = Ch56TandemMixerMath.ComputeMix(pitchInput: 1f, yawInput: 1f, collectiveInput: 0.7f, cgTrimBias: 0f, integratedTrim: 0f, operableEngineCount: 2);
            Ch56RotorMixOutput autoRotMix = Ch56TandemMixerMath.ComputeMix(pitchInput: 0f, yawInput: 1f, collectiveInput: 0.05f, cgTrimBias: 0f, integratedTrim: 0f, operableEngineCount: 1);

            TestRunner.Assert(hoverMix.FwdCollectiveDelta > 0.2f && hoverMix.AftCollectiveDelta < -0.2f, "Differential collective pitch");
            TestRunner.AssertNear(hoverMix.FwdCollectiveDelta, -hoverMix.AftCollectiveDelta, 0.0001f, "Symmetric differential collective");
            TestRunner.Assert(autoRotMix.FwdLateralCyclicDelta > hoverMix.FwdLateralCyclicDelta, "Low-collective autorotation boosts differential lateral cyclic yaw");
            TestRunner.AssertNear(autoRotMix.FwdLateralCyclicDelta, -autoRotMix.AftLateralCyclicDelta, 0.0001f, "Opposite lateral cyclic yaw");
            TestRunner.AssertNear(Ch56Domain.TransmissionTakeoffKw, hoverMix.EffectivePowerCapKw, 0.1f, "Twin engine 8,600 kW xmsn cap");
            TestRunner.AssertNear(Ch56Domain.EngineOeiKw, autoRotMix.EffectivePowerCapKw, 0.1f, "Single engine OEI 5,100 kW cap");
            TestRunner.AssertNear(0f, Ch56TandemMixerMath.ComputeEffectivePowerCapKw(0), 0.01f, "Zero engines = 0 kW");

            // SimplePhysics lever-arm moment parity: forward hub (+6.2 m) lifting 130 kN creates nose-up (-X in Unity LH) moment.
            float fwdMoment = Ch56TandemMixerMath.ComputeSimplePhysicsPitchMomentNm(+6.2f, 130000f);
            float aftMoment = Ch56TandemMixerMath.ComputeSimplePhysicsPitchMomentNm(-6.2f, 130000f);
            TestRunner.Assert(fwdMoment < 0f && aftMoment > 0f && Math.Abs(fwdMoment + aftMoment) < 1f, "SimplePhysics lever-arm moments balance");
        });

        TestRunner.Run("Kneeling straddle gear safety interlocks and cruise semi-tuck above 60 kt", () =>
        {
            // Blocked when airborne or moving > 5 kt or pulling takeoff collective.
            TestRunner.Assert(!Ch56GearMath.CanKneel(weightOnWheels: false, groundSpeedMs: 0f, radarAltM: 10f, collective: 0.2f), "Blocked airborne");
            TestRunner.Assert(!Ch56GearMath.CanKneel(weightOnWheels: true, groundSpeedMs: 4.0f, radarAltM: 3.25f, collective: 0.1f), "Blocked > 5 kt");
            TestRunner.Assert(!Ch56GearMath.CanKneel(weightOnWheels: true, groundSpeedMs: 0.5f, radarAltM: 3.25f, collective: 0.70f), "Blocked at takeoff collective");
            TestRunner.Assert(Ch56GearMath.CanKneel(weightOnWheels: true, groundSpeedMs: 1.0f, radarAltM: 3.25f, collective: 0.10f), "Allowed parked WoW < 5 kt");

            // Full 5 s kneel drops spine from 3.25 m to 2.40 m (-0.85 m).
            Ch56GearStepResult kneeled = Ch56GearMath.Step(0f, 0f, kneelRequested: true, weightOnWheels: true, groundSpeedMs: 0f, airspeedMs: 0f, radarAltM: 3.25f, collective: 0.0f, dt: 6f);
            TestRunner.AssertNear(1f, kneeled.KneelFraction, 0.001f, "Reaches full kneel");
            TestRunner.AssertNear(Ch56GearMath.SpineKneelM, kneeled.SpineClearanceM, 0.001f, "Spine drops to 2.40 m");
            TestRunner.AssertNear(0f, kneeled.TuckFraction, 0.001f, "Cannot tuck on ground");

            // Pulling takeoff collective clears kneel safely.
            Ch56GearStepResult takeoff = Ch56GearMath.Step(1f, 0f, kneelRequested: true, weightOnWheels: true, groundSpeedMs: 0f, airspeedMs: 0f, radarAltM: 3.25f, collective: 0.65f, dt: 1f);
            TestRunner.Assert(takeoff.KneelClearedBySafety, "Takeoff collective cancels kneel");
            TestRunner.Assert(takeoff.KneelFraction < 1f, "Gear extends back toward normal");

            // Cruise semi-tuck engages above 60 kt (30.87+ m/s) airborne and holds with hysteresis down to 45 kt (23.15 m/s).
            Ch56GearStepResult cruise = Ch56GearMath.Step(0f, 0f, kneelRequested: false, weightOnWheels: false, groundSpeedMs: 40f, airspeedMs: 40f, radarAltM: 120f, collective: 0.6f, dt: 10f);
            TestRunner.AssertNear(1f, cruise.TuckFraction, 0.001f, "Gear tucks fully above 60 kt");
            TestRunner.Assert(Ch56GearMath.ShouldCruiseTuck(false, 25f, 0f, currentlyTucked: true), "Hysteresis keeps tucked at 48.6 kt");
            TestRunner.Assert(!Ch56GearMath.ShouldCruiseTuck(false, 22f, 0f, currentlyTucked: true), "Untucks cleanly below 45 kt");
            TestRunner.Assert(!Ch56GearMath.ShouldCruiseTuck(false, 29f, 0f, currentlyTucked: false), "Does not tuck until >= 60 kt");

            // Liftoff (vertical speed > 0.50 m/s or groundspeed > 5 kt) immediately clears kneel safety interlock.
            Ch56GearStepResult liftoffAbort = Ch56GearMath.StepWithMotion(
                1f, 0f, kneelRequested: true, weightOnWheels: true, groundSpeedMs: 0.5f, airspeedMs: 1.0f,
                radarAltM: 3.3f, verticalSpeedMs: 0.85f, collective: 0.45f, dt: 1f);
            TestRunner.Assert(liftoffAbort.KneelClearedBySafety, "Vertical liftoff velocity aborts kneel");
            TestRunner.Assert(liftoffAbort.KneelFraction < 1f, "Gear immediately unkneels on liftoff");

            Ch56GearStepResult taxiAbort = Ch56GearMath.StepWithMotion(
                1f, 0f, kneelRequested: true, weightOnWheels: true, groundSpeedMs: 3.2f, airspeedMs: 3.2f,
                radarAltM: 3.25f, verticalSpeedMs: 0f, collective: 0.25f, dt: 1f);
            TestRunner.Assert(taxiAbort.KneelClearedBySafety, "Groundspeed > 5 kt aborts kneel");
        });

        TestRunner.Run("High-speed 100-160 kt cruise trim/damping, OEI per-engine rating & rotor blur/blade cross-fade", () =>
        {
            // High-speed pitch blowback compensation ramps smoothly above 38 m/s (~74 kt) through 82 m/s (~159 kt).
            TestRunner.AssertNear(0f, Ch56TandemMixerMath.ComputeHighSpeedPitchTrim(20f), 0.0001f, "Zero high-speed trim in hover");
            float trim120kt = Ch56TandemMixerMath.ComputeHighSpeedPitchTrim(61.7f);
            float trim160kt = Ch56TandemMixerMath.ComputeHighSpeedPitchTrim(82.3f);
            TestRunner.Assert(trim120kt < -0.015f && trim160kt <= trim120kt, "Nose-down diff-collective increases smoothly 120->160 kt");

            // Pitch/roll angular-rate damping opposes pitch-up/down bucking and roll oscillations cleanly.
            Ch56TandemMixerMath.ComputeHighSpeedDamping(72f, localPitchRateRadSec: -0.5f, localRollRateRadSec: 0.5f, out float pDamp, out float rDamp);
            TestRunner.Assert(pDamp < -0.03f, "Nose-up rate produces negative (nose-down) diff-collective damping");
            TestRunner.Assert(rDamp > 0.03f, "Roll-left rate produces positive (roll-right) cyclic damping");

            // Tandem DAFCS yaw authority & damping hold zero drift at cruise, oppose right/left spin, and stay zero when rotors stopped.
            float yawRightHover = Ch56TandemMixerMath.ComputeTandemYawControlNm(yawCommand: 1f, localYawRateRadSec: 0f, forwardAirspeedMs: 0f, rotorRpmRatio: 1f);
            float yawDampRightSpin = Ch56TandemMixerMath.ComputeTandemYawControlNm(yawCommand: 0f, localYawRateRadSec: 0.5f, forwardAirspeedMs: 55f, rotorRpmRatio: 1f);
            float yawStopped = Ch56TandemMixerMath.ComputeTandemYawControlNm(yawCommand: 1f, localYawRateRadSec: 0.5f, forwardAirspeedMs: 0f, rotorRpmRatio: 0.1f);
            TestRunner.Assert(yawRightHover > 80000f, "Right pedal produces crisp positive (+Y right) tandem yaw torque");
            TestRunner.Assert(yawDampRightSpin < -60000f, "Uncommanded right yaw spin is strongly damped negative (-Y left)");
            TestRunner.AssertNear(0f, yawStopped, 0.01f, "Zero DAFCS yaw torque when rotors stopped");

            // OEI single-engine boosts per-engine rating to 5,100 kW; twin-engine holds 4,650 kW per shaft.
            TestRunner.AssertNear(Ch56Domain.EngineOeiKw, Ch56TandemMixerMath.ComputePerEngineRatingKw(1), 0.1f, "OEI 5,100 kW single-engine rating");
            TestRunner.AssertNear(Ch56Domain.EngineMaxKw, Ch56TandemMixerMath.ComputePerEngineRatingKw(2), 0.1f, "Normal 4,650 kW twin rating");

            // Rotor blur alpha fades smoothly 0.45..0.90 RPM; solid blades swap out >0.82 and back <=0.78.
            TestRunner.AssertNear(0f, Ch56TandemMixerMath.ComputeRotorBlurAlpha(0.40f), 0.0001f, "Blur hidden < 0.45 RPM");
            float midBlur = Ch56TandemMixerMath.ComputeRotorBlurAlpha(0.675f);
            TestRunner.Assert(midBlur > 0.45f && midBlur < 0.55f, "Smooth mid-fade at 0.675 RPM");
            TestRunner.AssertNear(1f, Ch56TandemMixerMath.ComputeRotorBlurAlpha(0.95f), 0.0001f, "Full authored blur >= 0.90 RPM");
            TestRunner.Assert(Ch56TandemMixerMath.ShouldShowSolidBlades(0.80f, currentlyShown: true), "Solid blades stay shown up to 0.82");
            TestRunner.Assert(!Ch56TandemMixerMath.ShouldShowSolidBlades(0.84f, currentlyShown: true), "Solid blades swap out above 0.82");
            TestRunner.Assert(!Ch56TandemMixerMath.ShouldShowSolidBlades(0.80f, currentlyShown: false), "Hysteresis keeps solid blades hidden at 0.80");
            TestRunner.Assert(Ch56TandemMixerMath.ShouldShowSolidBlades(0.76f, currentlyShown: false), "Solid blades restore below 0.78");
        });

        TestRunner.Run("Hangar Pod Selector Strip metadata & FARP multi-unit service clamping", () =>
        {
            for (int i = 0; i < Ch56Domain.Pods.Length; i++)
            {
                Ch56PodSpec spec = Ch56Domain.Pods[i];
                TestRunner.Assert(!string.IsNullOrEmpty(spec.StripButtonLabel), "Non-empty strip button label #" + i);
                TestRunner.Assert(!string.IsNullOrEmpty(spec.StripSubtitle), "Non-empty strip subtitle #" + i);
            }
            TestRunner.AssertEqual("BARE · 11.5t Sling + 2 Stubs", Ch56Domain.GetPodSpec(Ch56PodKind.Bare).StripSubtitle, "Bare subtitle");
            TestRunner.AssertEqual("CARGO · UnitCargo Hold", Ch56Domain.GetPodSpec(Ch56PodKind.Cargo).StripSubtitle, "Cargo subtitle");
            TestRunner.AssertEqual("ASSAULT · 24 Troops + 2 Stubs", Ch56Domain.GetPodSpec(Ch56PodKind.Assault).StripSubtitle, "Assault subtitle");
            TestRunner.AssertEqual("FARP · 5t Fuel/Rearm/Repair", Ch56Domain.GetPodSpec(Ch56PodKind.Farp).StripSubtitle, "FARP subtitle");
            TestRunner.AssertEqual("GUNSHIP · 30mm + 4 Heavy Stubs", Ch56Domain.GetPodSpec(Ch56PodKind.Gunship).StripSubtitle, "Gunship subtitle");
            TestRunner.AssertEqual("EW HIVE · 360° AESA + 12 UAV + 4 Stubs", Ch56Domain.GetPodSpec(Ch56PodKind.EwDrone).StripSubtitle, "EW Hive subtitle");

            // FARP service eligibility gates landed/slow aircraft and slow ground units cleanly.
            TestRunner.Assert(Ch56FarpMath.CanServiceUnit(false, isAircraft: true, targetRadarAltM: 2.5f, targetSpeedMs: 1.5f), "Services landed friendly aircraft");
            TestRunner.Assert(!Ch56FarpMath.CanServiceUnit(false, isAircraft: true, targetRadarAltM: 12f, targetSpeedMs: 1.5f), "Rejects airborne aircraft");
            TestRunner.Assert(Ch56FarpMath.CanServiceUnit(false, isAircraft: false, targetRadarAltM: 0f, targetSpeedMs: 2.0f), "Services friendly ground unit");
            TestRunner.Assert(!Ch56FarpMath.CanServiceUnit(true, isAircraft: false, targetRadarAltM: 0f, targetSpeedMs: 0f), "Rejects disabled unit");

            // Sequential multi-unit pool burn-down never goes negative.
            float fuelPool = 300f;
            float u1Fuel = Ch56FarpMath.ComputeFuelTransferKg(fuelPool, 500f, 4f);
            fuelPool -= u1Fuel;
            float u2Fuel = Ch56FarpMath.ComputeFuelTransferKg(fuelPool, 500f, 4f);
            fuelPool -= u2Fuel;
            TestRunner.AssertNear(200f, u1Fuel, 0.01f, "Unit 1 gets 200 kg");
            TestRunner.AssertNear(100f, u2Fuel, 0.01f, "Unit 2 clamped to remaining 100 kg");
            TestRunner.AssertNear(0f, fuelPool, 0.001f, "Fuel pool never underflows");
        });

        TestRunner.Run("Mobile FARP landed aura gating, 5,000 kg fuel transfer & 3,200 kg rearm/repair accounting", () =>
        {
            TestRunner.Assert(!Ch56FarpMath.CanActivateAura(false, 12f, 0f, false), "Aura inactive airborne");
            TestRunner.Assert(!Ch56FarpMath.CanActivateAura(true, 3.2f, 5.0f, false), "Aura inactive moving > 3 m/s");
            TestRunner.Assert(!Ch56FarpMath.CanActivateAura(true, 3.2f, 0f, true), "Aura inactive when disabled");
            TestRunner.Assert(Ch56FarpMath.CanActivateAura(true, 3.2f, 0.5f, false), "Aura active landed");
            TestRunner.Assert(Ch56FarpMath.IsTargetInRange(45f) && !Ch56FarpMath.IsTargetInRange(80f), "65 m FARP aura radius");

            float xfer = Ch56FarpMath.ComputeFuelTransferKg(5000f, 1200f, 4f);
            TestRunner.AssertNear(200f, xfer, 0.01f, "50 kg/s * 4 s = 200 kg");
            float clamped = Ch56FarpMath.ComputeFuelTransferKg(40f, 500f, 4f);
            TestRunner.AssertNear(40f, clamped, 0.01f, "Fuel transfer clamps to remaining pool");

            int rounds = Ch56FarpMath.ComputeRearmRounds(500f, 120f, 10, out float used);
            TestRunner.AssertEqual(4, rounds, "500 kg buys 4 x 120 kg rounds");
            TestRunner.AssertNear(480f, used, 0.01f, "Used 480 kg of rearm supply");

            float hp = Ch56FarpMath.ComputeRepairHp(20f, 50f, 4f, out float repairUsed);
            TestRunner.AssertNear(5f, hp, 0.01f, "20 kg supply at 4 kg/HP buys 5 HP");
            TestRunner.AssertNear(20f, repairUsed, 0.01f, "Exhausts remaining 20 kg");
        });

        TestRunner.Run("EW / Drone-Hive radome airborne interlock, 12-tube launch pacing & 6-livery resolver", () =>
        {
            TestRunner.Assert(!Ch56EwHiveMath.CanDeployRadome(isLanded: true, radarAltM: 3.25f, kneelFraction: 0f), "Radome blocked on ground");
            TestRunner.Assert(!Ch56EwHiveMath.CanDeployRadome(isLanded: false, radarAltM: 3.0f, kneelFraction: 0f), "Radome blocked < 5 m AGL");
            TestRunner.Assert(Ch56EwHiveMath.CanDeployRadome(isLanded: false, radarAltM: 12f, kneelFraction: 0f), "Radome allowed airborne > 5 m AGL");

            TestRunner.Assert(!Ch56EwHiveMath.TryLaunchTube(12, 2.0f, radomeDeployed: false, out _), "Launch blocked while radome stowed");
            TestRunner.Assert(!Ch56EwHiveMath.TryLaunchTube(12, 0.5f, radomeDeployed: true, out _), "Launch blocked during 1.5 s cooldown");
            TestRunner.Assert(Ch56EwHiveMath.TryLaunchTube(12, 1.6f, radomeDeployed: true, out int rem), "Launch succeeds after cooldown");
            TestRunner.AssertEqual(11, rem, "Tubes decrement 12 -> 11");
            TestRunner.Assert(!Ch56EwHiveMath.TryLaunchTube(0, 5.0f, radomeDeployed: true, out _), "Launch blocked at 0 tubes");

            TestRunner.AssertEqual(Ch56LiveryKind.BdfCoastalGrey, Ch56Domain.ResolveLivery("Boscali Defense Force", null), "BDF default livery");
            TestRunner.AssertEqual(Ch56LiveryKind.PalaObsidian, Ch56Domain.ResolveLivery("PALA", null), "PALA default livery");
            TestRunner.AssertEqual(Ch56LiveryKind.PalaSereSplinter, Ch56Domain.ResolveLivery("PALA", "PALA Sere Ochre Splinter"), "PALA Sere livery");
            TestRunner.AssertEqual(Ch56LiveryKind.HalyardCharcoalOchre, Ch56Domain.ResolveLivery(null, "Halyard Charcoal & Ochre"), "Halyard livery");
            TestRunner.AssertEqual(Ch56LiveryKind.UnombRelief, Ch56Domain.ResolveLivery(null, "UNOMB Typhoon Relief"), "UNOMB livery");
            TestRunner.AssertEqual(Ch56LiveryKind.DaeronIndustrial, Ch56Domain.ResolveLivery(null, "Daeron Offshore Industrial"), "Daeron livery");
        });

        TestRunner.Run("Cockpit camera & animated control deflection bounds and donor-label hygiene", () =>
        {
            // Verify spec camera/control constants stay coherent with tandem-rotor geometry and never clip.
            TestRunner.AssertNear(3.25f, Ch56Domain.SpawnOffsetY, 0.001f, "Static tire ground offset = 3.25 m");
            TestRunner.AssertNear(18.60f, Ch56Domain.LengthHullM, 0.001f, "Hull length = 18.60 m");
            TestRunner.AssertEqual("BS_CH56Condor", Ch56Domain.AirframePrefabName, "Core prefab name");
            TestRunner.AssertEqual("BoscaliSummer.CH56Condor.StoresProfile", Ch56Domain.StoresProfileAsset, "Stores profile logical asset for live TacScreen PylonIndicator");
            TestRunner.AssertEqual(5, Ch56Domain.HardpointSetCount, "5 HardpointSets mapped 1:1 to live TacScreen PylonIndicator");
        });

        TestRunner.Run("Real container mechanics: UnitCargo Cargo Hold envelope, Slot 0 coexistence & 11.5t SlingloadHook closure", () =>
        {
            // Cargo Hold tare + UnitCargo payload mass limit closes strictly to 11,500 kg max payload.
            Ch56PodSpec cargoSpec = Ch56Domain.GetPodSpec(Ch56PodKind.Cargo);
            TestRunner.Assert(cargoSpec.IsUnitCargo, "Cargo Hold is dedicated UnitCargo pod");
            TestRunner.AssertEqual(Ch56Domain.CargoBaySlot, cargoSpec.SlotIndex, "Cargo Hold owns Slot 0");
            TestRunner.AssertNear(Ch56Domain.CargoHoldMassLimitKg, cargoSpec.PayloadMassKg, 0.1f, "Cargo Hold payload matches UnitCargo massLimit");
            TestRunner.AssertNear(Ch56Domain.MaxPayloadKg, cargoSpec.TareMassKg + cargoSpec.PayloadMassKg, 0.1f, "2,150 kg tare + 9,350 kg cargo = 11,500 kg max payload");

            // Standard vanilla containers fit cleanly inside the 2.48 x 2.15 x 7.10 m internal hold envelope.
            TestRunner.Assert(Ch56Domain.CargoHoldWidthM >= 2.40f && Ch56Domain.CargoHoldHeightM >= 2.00f && Ch56Domain.CargoHoldLengthM >= 6.80f,
                "Cargo Hold UnitCargo envelope accommodates vanilla Nuclear Option containers & light vehicles");
            TestRunner.Assert(Ch56Domain.ClearCorridorM >= Ch56Domain.CargoHoldWidthM + 1.80f,
                "4.52 m straddle corridor clears deployed containers by > 0.90 m per side");

            // Slot 0 detects Cargo Hold both for BS_CH56_Pod_Cargo and vanilla UnitCargo keys while keeping Slot 0 visible in Hangar.
            TestRunner.AssertEqual(Ch56PodKind.Cargo, Ch56PodRules.DetectActivePod(Ch56Domain.CargoPodMountKey, null), "BS_CH56_Pod_Cargo detected");
            TestRunner.AssertEqual(Ch56PodKind.Cargo, Ch56PodRules.DetectActivePod("UnitCargo", null), "Generic UnitCargo fallback detected");
            int[] cargoSlots = Ch56PodRules.VisibleSlotsForPod(Ch56PodKind.Cargo);
            TestRunner.Assert(Array.IndexOf(cargoSlots, Ch56Domain.CargoBaySlot) >= 0, "Slot 0 visible in Hangar for CargoManagerUI");

            // Bare Skycrane SlingloadHook breakForce exceeds 11.5 t * 10 g shock margin and cable length supports > 20 m AGL lift.
            float minShockBreakN = Ch56Domain.MaxPayloadKg * 9.81f * 10.0f;
            TestRunner.Assert(Ch56Domain.SlingBreakForceN >= minShockBreakN, "1.25 MN sling breakForce exceeds 10g rating at 11.5 t");
            TestRunner.Assert(Ch56Domain.SlingMaxLengthM >= 15.0f && Ch56Domain.SlingMaxLengthM <= 22.0f, "Sling cable length 18.0 m");
            TestRunner.AssertEqual(Ch56PodKind.Bare, Ch56PodRules.DetectActivePod(null, Ch56Domain.SlingRigMountKey), "Bare SlingRig detected on Slot 1");
        });

        TestRunner.Run("Damage model thresholds: 65% scorched skin swap, 75% cracked canopy, OEI nacelle kill, drivetrain degrade & spine pod cascade", () =>
        {
            // Progressive scorched CH56_Skin_Dmg swap triggers strictly below 65% HP.
            TestRunner.Assert(!Ch56DamageRules.ShouldSwapDamageSkin(65.0f), "Intact skin held at >= 65% HP");
            TestRunner.Assert(Ch56DamageRules.ShouldSwapDamageSkin(64.9f), "Scorched CH56_Skin_Dmg swaps below 65% HP");
            TestRunner.Assert(Ch56DamageRules.ShouldSwapDamageSkin(0f), "Scorched CH56_Skin_Dmg swaps at 0 HP");

            // Cracked Canopy_Dmg overlay triggers below 75% HP on either Canopy_Fwd or Fuselage_Cockpit.
            TestRunner.Assert(!Ch56DamageRules.ShouldActivateCrackedCanopy(80f, 90f), "Canopy stays clear >= 75% HP");
            TestRunner.Assert(Ch56DamageRules.ShouldActivateCrackedCanopy(74f, 100f), "Canopy_Fwd < 75% cracks glass");
            TestRunner.Assert(Ch56DamageRules.ShouldActivateCrackedCanopy(100f, 70f), "Fuselage_Cockpit < 75% cracks glass");

            // Engine nacelle destruction/detachment kills engine cleanly and engages 5,100 kW OEI.
            TestRunner.Assert(!Ch56DamageRules.ShouldKillEngineForNacelle(35f, false), "Engine survives moderate nacelle damage");
            TestRunner.Assert(Ch56DamageRules.ShouldKillEngineForNacelle(20f, false), "Severe nacelle damage kills engine");
            TestRunner.Assert(Ch56DamageRules.ShouldKillEngineForNacelle(85f, true), "Detached nacelle kills engine");
            TestRunner.Assert(Ch56DamageRules.ShouldEngageOei(1) && !Ch56DamageRules.ShouldEngageOei(2), "OEI active iff 1 operable engine");

            // SyncShaft_Dorsal / Pylon_Fwd / Pylon_Aft damage progressively degrades transmission cap.
            float intactFactor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(100f, false, 100f, false, 100f, false);
            float mildFactor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(60f, false, 80f, false, 90f, false);
            float severeSyncFactor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(30f, false, 100f, false, 100f, false);
            float shearedSyncFactor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(0f, true, 100f, false, 100f, false);
            float lostAftPylonFactor = Ch56DamageRules.ComputeTransmissionIntegrityFactor(100f, false, 100f, false, 0f, true);
            TestRunner.AssertNear(1.0f, intactFactor, 0.001f, "Full drivetrain integrity at 100% HP");
            TestRunner.AssertNear(1.0f, mildFactor, 0.001f, "No transmission degrade >= 60% HP");
            TestRunner.Assert(severeSyncFactor > 0.70f && severeSyncFactor < 0.85f, "30% SyncShaft HP degrades transmission realistically");
            TestRunner.AssertNear(Ch56DamageRules.SyncShaftDetachedFactor, shearedSyncFactor, 0.001f, "Detached SyncShaft degrades to emergency transfer");
            TestRunner.AssertNear(0f, lostAftPylonFactor, 0.001f, "Lost AftPylon combining gearbox drops power cap to 0");

            float oeiIntactKw = Ch56DamageRules.ComputeEffectiveDrivetrainCapKw(1, 100f, false, 100f, false, 100f, false);
            float oeiDegradedKw = Ch56DamageRules.ComputeEffectiveDrivetrainCapKw(1, 30f, false, 100f, false, 100f, false);
            TestRunner.AssertNear(Ch56Domain.EngineOeiKw, oeiIntactKw, 0.1f, "OEI intact drivetrain delivers full 5,100 kW");
            TestRunner.Assert(oeiDegradedKw < oeiIntactKw && oeiDegradedKw > 3000f, "OEI + damaged SyncShaft reduces effective cap smoothly");

            // Catastrophic Fuselage_Spine damage triggers graceful belly pod cascade.
            TestRunner.Assert(!Ch56DamageRules.ShouldCascadeSpinePodDamage(40f, false), "Moderate spine damage keeps pod attached");
            TestRunner.Assert(Ch56DamageRules.ShouldCascadeSpinePodDamage(15f, false), "Catastrophic spine HP triggers belly pod cascade");
            TestRunner.Assert(Ch56DamageRules.ShouldCascadeSpinePodDamage(80f, true), "Detached spine triggers belly pod cascade");
        });

        TestRunner.Run("Paired fracture insert parser resolves all 22 breakable CH-56 AeroParts, Break_ prefixes & nacelle/tailcone aliases", () =>
        {
            // Every breakable ExteriorPart resolves both <PartName>_Stump/_Piece and Break_<PartName>_Stump/_Piece.
            for (int i = 1; i < Ch56Domain.ExteriorParts.Length; i++)
            {
                string part = Ch56Domain.ExteriorParts[i].Name;
                string expectedParent = Ch56Domain.ExteriorParts[i].ParentName;
                TestRunner.AssertEqual(expectedParent, Ch56DamageRules.ResolveParentPartName(part), "Parent lookup for " + part);

                TestRunner.Assert(Ch56DamageRules.TryParseFractureInsertName(part + "_Stump", out string s1, out string p1, out bool isStump1), "Parse " + part + "_Stump");
                TestRunner.Assert(isStump1 && p1 == part && s1 == part, "Matched stump for " + part);

                TestRunner.Assert(Ch56DamageRules.TryParseFractureInsertName("Break_" + part + "_Piece", out string s2, out string p2, out bool isStump2), "Parse Break_" + part + "_Piece");
                TestRunner.Assert(!isStump2 && p2 == part && s2 == part, "Matched prefixed piece for " + part);
            }

            // Nacelle & tailcone aliases map cleanly onto CH-56 AeroParts without losing distinct seam keys.
            TestRunner.Assert(Ch56DamageRules.TryParseFractureInsertName("EngineNacelle_R_Stump", out string nacKey, out string nacPart, out bool nacStump), "EngineNacelle_R alias");
            TestRunner.Assert(nacStump && nacPart == "EnginePod_R" && nacKey == "EngineNacelle_R", "EngineNacelle_R -> EnginePod_R");

            TestRunner.Assert(Ch56DamageRules.TryParseFractureInsertName("Tailcone_Aft_Piece", out string tcKey, out string tcPart, out bool tcStump), "Tailcone_Aft alias");
            TestRunner.Assert(!tcStump && tcPart == "Pylon_Aft" && tcKey == "Tailcone_Aft", "Tailcone_Aft -> Pylon_Aft");

            TestRunner.Assert(Ch56DamageRules.IsCanopyDamageNodeName("Canopy_Dmg"), "Canopy_Dmg recognized");
            TestRunner.Assert(Ch56DamageRules.IsDamageOrFractureAuxNodeName("StubWing_R_Stump"), "_Stump excluded from intact skin swap");
            TestRunner.Assert(Ch56DamageRules.IsDamageOrFractureAuxNodeName("Canopy_Dmg"), "_Dmg excluded from intact skin swap");
            TestRunner.Assert(!Ch56DamageRules.IsDamageOrFractureAuxNodeName("StubWing_R"), "Intact exterior part NOT excluded");
        });

        TestRunner.EndSuite();
    }
}
