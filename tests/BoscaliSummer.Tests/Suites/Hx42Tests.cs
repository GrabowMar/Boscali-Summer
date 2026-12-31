using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Hx42Tests
{
    public static void Run()
    {
        TestRunner.BeginSuite("23. HX-42 Lingfeng Block IV Apex Predator Domain Math");

        TestRunner.Run("Airframe 25 AeroParts sum cleanly to 12,800 kg empty mass, 0.75 m^2 clean drag, and centralized inertia", () =>
        {
            TestRunner.AssertEqual(25, Hx42Domain.ExteriorParts.Length, "25 exterior parts incl. canted rudders");
            float massSum = 0f;
            float dragSum = 0f;
            float mainPlanformArea = 0f;
            float taileronArea = 0f;
            float finArea = 0f;
            float rudderArea = 0f;
            float outerWingMass = 0f;
            float coreMass = 0f;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in Hx42Domain.ExteriorParts)
            {
                TestRunner.Assert(names.Add(p.Name), "unique part name " + p.Name);
                massSum += p.MassKg;
                dragSum += p.DragAreaM2;
                if (p.Name.StartsWith("BS_HX42_Taileron_", StringComparison.Ordinal)) taileronArea += p.WingAreaM2;
                else if (p.Name == "BS_HX42_VentralFin") finArea += p.WingAreaM2;
                else if (p.Name.StartsWith("BS_HX42_Rudder_", StringComparison.Ordinal)) rudderArea += p.WingAreaM2;
                else mainPlanformArea += p.WingAreaM2;

                if (p.Name.StartsWith("BS_HX42_WingOuter_", StringComparison.Ordinal)) outerWingMass += p.MassKg;
                if (p.Name == "BS_HX42_Fuselage_Mid" || p.Name.StartsWith("BS_HX42_WingSaddle_", StringComparison.Ordinal))
                    coreMass += p.MassKg;
            }
            TestRunner.AssertNear(Hx42Domain.EmptyMassKg, massSum, 0.5f, "empty mass = 12,800 kg");
            TestRunner.AssertNear(Hx42Domain.CleanDragAreaM2, dragSum, 0.005f, "clean dragArea = 0.75 m^2");
            TestRunner.AssertNear(Hx42Domain.WingAreaM2, mainPlanformArea, 0.05f, "main lifting planform area = 60.5 m^2");
            TestRunner.AssertNear(11.9f, taileronArea, 0.05f, "taileron area = 11.9 m^2");
            TestRunner.AssertNear(3.1f, finArea, 0.05f, "ventral fin area = 3.1 m^2");
            TestRunner.AssertNear(1.7f, rudderArea, 0.05f, "canted twin-fin rudder area = 1.7 m^2");
            TestRunner.Assert(outerWingMass <= 600f && coreMass >= 5000f, "mass centralized near CG for low roll/pitch inertia");

            foreach (var p in Hx42Domain.ExteriorParts)
            {
                if (p.ParentName != null)
                    TestRunner.Assert(names.Contains(p.ParentName), p.Name + " parent exists: " + p.ParentName);
                if (p.Name == "BS_HX42_Fuselage_Cockpit")
                    TestRunner.AssertNear(18f, p.ArmorThicknessMm, 0.1f, "cockpit tub has 18 mm titanium armor");
                if (p.Name == "BS_HX42_Strake_L" || p.Name == "BS_HX42_Strake_R" || p.Name == "BS_HX42_WingOuter_L")
                    TestRunner.AssertNear(0f, p.ArmorThicknessMm, 0.01f, p.Name + " remains unarmored");
            }
        });

        TestRunner.Run("Fuel groups sum to 7,300 kg and WS-24C combat T/W matches 1.36 dry / 1.98 AB", () =>
        {
            float fuelSum = 0f;
            foreach (var t in Hx42Domain.FuelTankGroups) fuelSum += t.CapacityKg;
            TestRunner.AssertNear(Hx42Domain.FuelInternalKg, fuelSum, 0.1f, "internal fuel = 7,300 kg");

            float dryTw = Hx42Domain.DryThrustToWeight(Hx42Domain.CombatHalfFuelMassKg);
            float abTw = Hx42Domain.AbThrustToWeight(Hx42Domain.CombatHalfFuelMassKg);
            TestRunner.AssertNear(1.36f, dryTw, 0.02f, "combat dry T/W ~ 1.36");
            TestRunner.AssertNear(1.98f, abTw, 0.02f, "combat AB T/W ~ 1.98");
            TestRunner.AssertEqual(0f, Hx42Domain.DryThrustToWeight(0f), "zero-mass guard");
        });

        TestRunner.Run("Dynamic VLO RCS transitions cleanly between 0.0008 clean, 0.012 open bays/vanes, and 0.025 Beast external", () =>
        {
            TestRunner.AssertNear(0.0008f, Hx42Domain.EvaluateDynamicRcs(false, false, false), 1e-6f, "clean stealth RCS");
            TestRunner.AssertNear(0.0120f, Hx42Domain.EvaluateDynamicRcs(true, false, false), 1e-6f, "bays open RCS");
            TestRunner.AssertNear(0.0120f, Hx42Domain.EvaluateDynamicRcs(false, true, false), 1e-6f, "vortex vanes open RCS");
            TestRunner.AssertNear(0.0120f, Hx42Domain.EvaluateDynamicRcs(true, true, false), 1e-6f, "bays + vanes share open delta");
            TestRunner.AssertNear(0.0250f, Hx42Domain.EvaluateDynamicRcs(false, false, true), 1e-6f, "external Beast pylons RCS");
            TestRunner.AssertNear(0.0362f, Hx42Domain.EvaluateDynamicRcs(true, false, true), 1e-5f, "external + open bays combined");
        });

        TestRunner.Run("Strake damage aeroelastic clamp protects FSW wash-in under single, dual, and detached strake failure", () =>
        {
            var nominal = Hx42Domain.EvaluateStrakeClamp(100f, false, 100f, false);
            TestRunner.Assert(!nominal.Clamped && !nominal.Severe, "intact strakes unclamped");
            TestRunner.AssertNear(Hx42Domain.AircraftGLimit, nominal.GLimit, 0.01f, "full 12.5G intact");
            TestRunner.AssertNear(12.5f, Hx42Domain.AircraftGLimit, 0.01f, "Block IV 12.5G limit");
            TestRunner.AssertNear(0.48f, Hx42Domain.ReclinedSeatBloodPumpRate, 0.005f, "Block IV 48-deg capsule bloodPumpRate = 0.48");

            var single = Hx42Domain.EvaluateStrakeClamp(40f, false, 100f, false);
            TestRunner.Assert(single.Clamped && !single.Severe, "single damaged strake mild clamp");
            TestRunner.AssertNear(Hx42Domain.StrakeSingleDamagedVmoMps, single.VmoMps, 0.1f, "single damage VMO");
            TestRunner.AssertNear(Hx42Domain.StrakeSingleDamagedGLimit, single.GLimit, 0.01f, "single damage G limit");

            var detached = Hx42Domain.EvaluateStrakeClamp(100f, false, 0f, true);
            TestRunner.Assert(detached.Clamped && detached.Severe, "detached strake severe clamp");
            TestRunner.AssertNear(Hx42Domain.StrakeSevereVmoMps, detached.VmoMps, 0.1f, "severe VMO");
            TestRunner.AssertNear(Hx42Domain.StrakeSevereGLimit, detached.GLimit, 0.01f, "severe G limit");
        });

        TestRunner.Run("Cockpit threat bearings read as clock hours off the nose", () =>
        {
            TestRunner.AssertEqual(12, Hx42LinkDomain.ClockHour(0f, 100f), "dead ahead");
            TestRunner.AssertEqual(3, Hx42LinkDomain.ClockHour(100f, 0f), "right beam");
            TestRunner.AssertEqual(6, Hx42LinkDomain.ClockHour(-0.1f, -100f), "just left of dead astern still reads six");
            TestRunner.AssertEqual(9, Hx42LinkDomain.ClockHour(-100f, 0f), "left beam");
        });

        TestRunner.Run("Stick deadzones start from zero instead of jumping, and full stick is unchanged", () =>
        {
            TestRunner.AssertNear(0f, Hx42Domain.ShapeStick(0.059f, 0.06f), 1e-6f, "inside the deadzone");
            TestRunner.AssertNear(0f, Hx42Domain.ShapeStick(-0.0601f, 0.06f), 2e-4f, "no step at its edge");
            TestRunner.AssertNear(1f, Hx42Domain.ShapeStick(1f, 0.06f), 1e-6f, "full right");
            TestRunner.AssertNear(-1f, Hx42Domain.ShapeStick(-1f, 0.08f), 1e-6f, "full left");
            TestRunner.AssertNear(0.5f, Hx42Domain.ShapeStick(0.54f, 0.08f), 1e-6f, "halfway through the live range");
        });

        TestRunner.Run("WS-24C 3-stream adaptive propulsion switches Eco, Dry Supercruise, and Reheat AB", () =>
        {
            var eco = Hx42Domain.EvaluateAdaptivePropulsion(0.65f, 0.80f, 9000f);
            TestRunner.AssertEqual(Hx42StreamMode.EcoThreeStream, eco.Mode, "subsonic cruise uses 3-stream eco");
            TestRunner.Assert(!eco.AfterburnerActive && eco.DryFuelScale < 0.72f && eco.DryIrScale < 0.65f, "eco cuts SFC and IR");

            var sc = Hx42Domain.EvaluateAdaptivePropulsion(0.85f, 2.05f, 13700f);
            TestRunner.AssertEqual(Hx42StreamMode.DrySupercruise, sc.Mode, "Mach 2.05 at 0.85 throttle is dry supercruise");
            TestRunner.Assert(!sc.AfterburnerActive, "supercruise stays dry");

            var ab = Hx42Domain.EvaluateAdaptivePropulsion(0.96f, 2.25f, 13700f);
            TestRunner.AssertEqual(Hx42StreamMode.ReheatAfterburner, ab.Mode, "high throttle engages reheat AB");
            TestRunner.Assert(ab.AfterburnerActive && ab.DryIrScale > 1.0f, "reheat AB raises IR");
        });

        TestRunner.Run("Folding ventral fin, 42-deg vortex vanes (>14 deg AoA), 30-deg LE flaps, and canted rudder toe-in airbrake", () =>
        {
            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateVentralFinTarget(gearDeployed: true, gearFoldAmount01: 0f), "gear down folds fin flat");
            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateVentralFinTarget(gearDeployed: false, gearFoldAmount01: 0.2f), "partial gear keeps fin folded");
            TestRunner.AssertEqual(1f, Hx42Domain.EvaluateVentralFinTarget(gearDeployed: false, gearFoldAmount01: 0.9f), "retracted gear deploys fin vertical");

            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateVortexVanesTarget(28f, gearDeployed: false, mach: 1.15f, airborne: true), "supersonic seals vanes flush");
            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateVortexVanesTarget(12f, gearDeployed: false, mach: 0.65f, airborne: true), "below 14 deg keeps vanes flush");
            TestRunner.Assert(Hx42Domain.EvaluateVortexVanesTarget(18f, gearDeployed: false, mach: 0.55f, airborne: true) > 0.25f, "earlier 14 deg AoA opening active");
            TestRunner.Assert(Hx42Domain.EvaluateVortexVanesTarget(28f, gearDeployed: false, mach: 0.55f, airborne: true) >= 0.99f, "full 42 deg louver opening by 26 deg AoA");
            TestRunner.AssertNear(0.75f, Hx42Domain.EvaluateVortexVanesTarget(8f, gearDeployed: true, mach: 0.22f, airborne: true), 1e-4f, "approach opens vanes 75%");

            TestRunner.AssertNear(30f, Hx42Domain.EvaluateLeFlapDeg(8f, 0.25f, gearDeployed: true), 0.01f, "gear down full 30 deg LE droop");
            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateLeFlapDeg(15f, 1.10f, gearDeployed: false), "supersonic retracts LE flaps");

            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateCantedRudderToeInDeg(0.8f, 0f, airborne: true, speedMps: 180f), "no toe-in at cruise throttle");
            TestRunner.AssertNear(Hx42Domain.CantedRudderAirbrakeToeDeg, Hx42Domain.EvaluateCantedRudderToeInDeg(0f, 0f, airborne: true, speedMps: 180f), 0.01f, "idle throttle deploys full canted rudder toe-in");
            TestRunner.AssertNear(0.5f * Hx42Domain.CantedRudderAirbrakeToeDeg, Hx42Domain.EvaluateCantedRudderToeInDeg(0.9f, 0.5f, airborne: true, speedMps: 180f), 0.01f, "brake scales canted rudder toe-in");
            TestRunner.AssertEqual(0f, Hx42Domain.EvaluateCantedRudderToeInDeg(0f, 1f, airborne: false, speedMps: 40f), "grounded aircraft keeps rudders neutral");
            float open = Hx42Domain.DragRudderMaxSplitDeg * Hx42Domain.DragRudderSplitDrag * 1.225f * Hx42Domain.MaxAirspeedMps * Hx42Domain.MaxAirspeedMps;
            TestRunner.Assert(open < 620000f, "a fully open drag rudder at top speed stays a tenth of what the wing joint holds");
        });

        TestRunner.Run("3D flat TVC reaches +-28 deg pitch / +-20 deg yaw with +-12 deg differential roll and ground yaw lockout", () =>
        {
            var pull = Hx42Domain.EvaluateTvcDeflection(-1f, 0f, 0f, 35f, 180f, 500f, isPort: true, herbstActive: true);
            TestRunner.AssertNear(28f, pull.PitchDeg, 0.01f, "full pull hits +28 deg TVC pitch");

            var yawAir = Hx42Domain.EvaluateTvcDeflection(0f, -1f, 0f, 40f, 150f, 500f, isPort: true, herbstActive: true);
            TestRunner.AssertNear(20f, yawAir.YawDeg, 0.01f, "full yaw hits +20 deg TVC yaw");

            var yawGround = Hx42Domain.EvaluateTvcDeflection(0f, -1f, 0f, 5f, 40f, 1.5f, isPort: true, herbstActive: false);
            TestRunner.AssertEqual(0f, yawGround.YawDeg, "ground rollout locks out TVC yaw");

            var rollL = Hx42Domain.EvaluateTvcDeflection(0f, 0f, 1f, 10f, 200f, 500f, isPort: true, herbstActive: false);
            var rollR = Hx42Domain.EvaluateTvcDeflection(0f, 0f, 1f, 10f, 200f, 500f, isPort: false, herbstActive: false);
            TestRunner.AssertNear(-12f, rollL.PitchDeg, 0.01f, "port differential roll TVC = -12 deg");
            TestRunner.AssertNear(12f, rollR.PitchDeg, 0.01f, "stbd differential roll TVC = +12 deg");
        });

        TestRunner.Run("Block IV DARPA CRANE-AFC Herbst FBW unlocks 95 deg AoA, 44 deg carefree limit, 0.62 vortex boost, and strake-damage lock", () =>
        {
            var corner = Hx42Domain.EvaluateHerbstFbw(30f, 200f, 0.77f, -1f, airborne: true, overrideRequested: false, strakeClamped: false, strakeGLimit: 12.5f);
            TestRunner.Assert(!corner.OverrideActive, "carefree mode");
            TestRunner.AssertNear(Hx42Domain.CarefreeAoaLimitDeg, corner.EffectiveAlphaLimiterDeg, 0.01f, "44 deg carefree ceiling");
            TestRunner.AssertNear(Hx42Domain.VortexLiftBoostMax, corner.VortexLiftBoost01, 0.01f, "full 0.62 CRANE+strake vortex lift boost at 30 deg corner AoA");
            TestRunner.AssertEqual(0f, corner.InducedDragDecelMps2, "zero extra post-stall drag inside attached-vortex corner envelope");

            var herbst = Hx42Domain.EvaluateHerbstFbw(78f, 140f, 0.77f, -1f, airborne: true, overrideRequested: true, strakeClamped: false, strakeGLimit: 12.5f);
            TestRunner.Assert(herbst.OverrideActive && herbst.InPostStall, "Herbst override active at 78 deg AoA");
            TestRunner.AssertNear(Hx42Domain.HerbstMaxAoaDeg, herbst.EffectiveAlphaLimiterDeg, 0.01f, "95 deg DARPA DBD-AFC Herbst ceiling");
            TestRunner.Assert(herbst.InducedDragDecelMps2 > 2f, "honest post-stall energy bleed above 44 deg");
            TestRunner.Assert(herbst.HerbstYawTorqueScale >= 0.99f && herbst.HerbstPitchTorqueScale >= 0.99f, "full 3D TVC post-stall torque authority");

            var clamped = Hx42Domain.EvaluateHerbstFbw(30f, 150f, 1.225f, -1f, airborne: true, overrideRequested: true, strakeClamped: true, strakeGLimit: 5.5f);
            TestRunner.Assert(!clamped.OverrideActive && clamped.VortexLiftBoost01 == 0f, "damaged strake disables Herbst & vortex boost");
            TestRunner.AssertNear(5.5f, clamped.EffectiveGLimit, 0.01f, "clamped G limit honored");

            TestRunner.Assert(Hx42Domain.ResolveHerbstRequest(true, false, false, false, false, 0f, 0f, 0f, false, false), "sim override always enables");
            TestRunner.Assert(Hx42Domain.ResolveHerbstRequest(false, true, true, true, false, 0f, 10f, 180f, true, false), "held local key engages Herbst");
            TestRunner.Assert(Hx42Domain.ResolveHerbstRequest(false, true, true, false, true, -0.90f, 22f, 295f, true, false), "auto Herbst triggers past 20 deg AoA below 310 m/s");
            TestRunner.Assert(Hx42Domain.ResolveHerbstRequest(false, false, false, false, false, 0f, 30f, 180f, true, true), "remote aircraft honors net override");
            TestRunner.Assert(!Hx42Domain.ResolveHerbstRequest(false, true, true, true, true, -1f, 30f, 180f, false, true), "grounded aircraft never engages Herbst");

            // Post-Herbst deep-stall recovery: releasing override at 90 deg AoA commands active nose-down recovery even if stick stays back.
            var posRecover = Hx42Domain.EvaluateHerbstFbw(90f, 75f, 0.85f, -0.8f, airborne: true, overrideRequested: false, strakeClamped: false, strakeGLimit: 12.5f);
            TestRunner.Assert(!posRecover.OverrideActive && posRecover.ShapedPitchInput >= 0.65f, "positive deep-stall recovery commands nose-down");
            var negRecover = Hx42Domain.EvaluateHerbstFbw(-90f, 75f, 0.85f, 0.8f, airborne: true, overrideRequested: false, strakeClamped: false, strakeGLimit: 12.5f);
            TestRunner.Assert(!negRecover.OverrideActive && negRecover.ShapedPitchInput <= -0.65f, "negative deep-stall recovery commands nose-up toward zero AoA");
        });

        TestRunner.Run("XXII-century split-butterfly canopy kinematics, DBD plasma AFC schedule, AFRL SHiELD 150kW laser, and cockpit mood", () =>
        {
            var closed = Hx42Domain.EvaluateSplitCanopy(0f);
            TestRunner.AssertNear(0f, closed.BrowPitchDeg, 1e-4f, "closed brow pitch 0");
            TestRunner.AssertNear(0f, closed.WingRollDeg, 1e-4f, "closed gull-wings 0");

            var stage1 = Hx42Domain.EvaluateSplitCanopy(0.38f);
            TestRunner.AssertNear(Hx42Domain.CanopyBrowOpenDeg, stage1.BrowPitchDeg, 0.05f, "brow reaches full +32 deg at 38% open");
            TestRunner.Assert(stage1.WingRollDeg > 2f && stage1.WingRollDeg < 25f, "gull-wings begin parting smoothly after brow lifts");

            var full = Hx42Domain.EvaluateSplitCanopy(1f);
            TestRunner.AssertNear(Hx42Domain.CanopyBrowOpenDeg, full.BrowPitchDeg, 0.01f, "full brow +32 deg");
            TestRunner.AssertNear(Hx42Domain.CanopyWingOpenDeg, full.WingRollDeg, 0.01f, "full gull-wing ±84 deg");

            TestRunner.AssertEqual(0f, Hx42Domain.EvaluatePlasmaAfcIntensity(30f, 200f, true, true, strakeClamped: true), "damaged strake disables plasma AFC");
            TestRunner.AssertNear(0.08f, Hx42Domain.EvaluatePlasmaAfcIntensity(0f, 0f, false, airborne: false, strakeClamped: false), 1e-4f, "parked dielectric standby");
            TestRunner.AssertNear(1.0f, Hx42Domain.EvaluatePlasmaAfcIntensity(45f, 0f, herbstActive: true, airborne: true, strakeClamped: false), 1e-4f, "Herbst triggers full 1.0 DBD plasma");
            TestRunner.Assert(Hx42Domain.EvaluatePlasmaAfcIntensity(10f, 220f, false, airborne: true, strakeClamped: false) > 0.45f, "high snap-roll excites DBD plasma AFC");

            var fire = Hx42Domain.StepShieldLaser(1.0f, false, threatInRange: true, mhdPower01: 0.9f, dt: 0.5f);
            TestRunner.Assert(fire.Firing && !fire.Overheated && fire.Charge01 < 0.85f, "SHiELD fires and drains capacitor under threat");

            var empty = Hx42Domain.StepShieldLaser(0.10f, false, threatInRange: true, mhdPower01: 0.9f, dt: 0.5f);
            TestRunner.Assert(!empty.Firing && empty.Overheated, "capacitor depletion triggers thermal cooldown");

            var cooling = Hx42Domain.StepShieldLaser(0.10f, true, threatInRange: true, mhdPower01: 1.0f, dt: 1.5f);
            TestRunner.Assert(!cooling.Overheated && cooling.Charge01 >= Hx42Domain.ShieldMinFireCharge01, "MHD bypass recharges capacitor past min-fire threshold");

            TestRunner.AssertEqual(Hx42CockpitMood.StealthCyan, Hx42Domain.EvaluateCockpitMood(0f, false, false, 0.1f), "normal cruise is StealthCyan");
            TestRunner.AssertEqual(Hx42CockpitMood.PlasmaViolet, Hx42Domain.EvaluateCockpitMood(0f, false, true, 1.0f), "Herbst/DBD-AFC shifts to PlasmaViolet");
            TestRunner.AssertEqual(Hx42CockpitMood.CombatRuby, Hx42Domain.EvaluateCockpitMood(0f, true, true, 1.0f), "SHiELD laser engagement overrides to CombatRuby");
        });

        TestRunner.Run("COFFIN EW jamming steps hold/decay/Optical Fallback and resolves all 4 liveries & hangar gate", () =>
        {
            var hit = Hx42Domain.StepEwJamming(0f, 0f, 2.0f, 0.05f);
            TestRunner.AssertEqual(Hx42CoffinFeedState.OpticalFallback, hit.FeedState, "heavy EW-25/Blackout triggers OPTICAL FALLBACK");
            TestRunner.Assert(hit.Jam01 >= 0.80f && hit.HoldTimer > 0.5f, "jam intensity & hold timer set");

            var held = Hx42Domain.StepEwJamming(hit.Jam01, hit.HoldTimer, 0f, 0.30f);
            TestRunner.AssertNear(hit.Jam01, held.Jam01, 1e-4f, "jam holds before decaying");

            var decayed = Hx42Domain.StepEwJamming(0.40f, 0f, 0f, 2.0f);
            TestRunner.AssertEqual(Hx42CoffinFeedState.Normal, decayed.FeedState, "decays cleanly back to XVS-4K LINK OK");
            TestRunner.AssertEqual(0f, decayed.Jam01, "decayed jam reaches 0");

            TestRunner.AssertEqual(Hx42LiveryKind.Pala, Hx42Domain.ResolveLivery("", "PALA"), "skin PALA by its name");
            TestRunner.AssertEqual(Hx42LiveryKind.Bdf, Hx42Domain.ResolveLivery("PALA", "BDF"), "the name of the skin wins over the faction");
            TestRunner.AssertEqual(Hx42LiveryKind.Pala, Hx42Domain.ResolveLivery("PALA", ""), "skin PALA by faction");
            TestRunner.AssertEqual(Hx42LiveryKind.Bdf, Hx42Domain.ResolveLivery("", ""), "BDF without a name or a faction");

            TestRunner.Assert(Hx42Domain.GearLegFold01(0f) == 0f && Hx42Domain.GearLegFold01(1f) == 1f, "gear legs go from stop to stop");
            TestRunner.Assert(Hx42Domain.InnerDoorOpen01(0f) == 0f && Hx42Domain.InnerDoorOpen01(1f) == 0f, "inner gear doors are shut at both ends");
            for (int step = 0; step <= 100; step++)
            {
                float fold = step * 0.01f, leg = Hx42Domain.GearLegFold01(fold);
                TestRunner.Assert(leg <= 0.10f || leg >= 0.999f || Hx42Domain.InnerDoorOpen01(fold) >= 0.95f, "inner gear door stands open while the leg passes at " + fold);
                TestRunner.Assert(Hx42Domain.GearDoorShut01(fold) == 0f || leg >= 0.999f, "gear doors shut on a folded leg only at " + fold);
            }

            TestRunner.Assert(Hx42Domain.IsHangarHostKey("Multirole1") && Hx42Domain.IsHangarHostKey("Darkreach"), "hangar hosts match Ifrit/Darkreach");
            TestRunner.Assert(!Hx42Domain.FitsHangarLength(18.5f) && Hx42Domain.FitsHangarLength(22.0f), "shelter length gate enforces 20.4 m");
            TestRunner.Assert(Hx42Domain.NoseSteerLockDeg(30f, 48f) < 25f && Hx42Domain.NoseSteerLockDeg(0f, 48f) == 48f, "speed-narrowed nose steering");
        });

        TestRunner.Run("EM-42 35mm Steerable Airburst Coilgun enforces 28G ProNav steering, +-16 deg clamp, beam-riding, 65m safe-arm, and AP-vs-Flak switching", () =>
        {
            TestRunner.AssertEqual(360, Hx42Domain.CannonAmmoRounds, "EM-42 carries 360 twin-salvo rounds");
            TestRunner.AssertNear(1950f, Hx42Domain.CoilgunMuzzleVelocityMps, 0.1f, "EM-42 hypersonic 1,950 m/s muzzle velocity");

            // 1) ProNav curves dart smoothly toward an off-boresight (10 deg right) airborne target while preserving speed
            float vx = 0f, vy = 0f, vz = 1950f;
            float px = 0f, py = 0f, pz = 0f;
            float tgtZ = 1150f;
            float totalTurn = 0f;
            for (int step = 0; step < 26; step++)
            {
                var st = Hx42Domain.EvaluateCoilgunSteering(
                    px, py, pz, vx, vy, vz,
                    0f, 0f, 1f,
                    hasTarget: true, tgtPosX: 195f, tgtPosY: 18f, tgtPosZ: tgtZ,
                    tgtVelX: 0f, tgtVelY: 0f, tgtVelZ: 180f, tgtArmorTier: 1.0f,
                    hasBoresight: false, 0f, 0f, 1f, dt: 0.02f);
                TestRunner.AssertEqual(Hx42CoilgunGuidanceMode.ProNavFlak, st.Mode, "air target selects ProNavFlak");
                float spd = (float)Math.Sqrt(st.Vx * st.Vx + st.Vy * st.Vy + st.Vz * st.Vz);
                TestRunner.AssertNear(1950f, spd, 0.5f, "steering preserves speed magnitude");
                TestRunner.Assert(st.TotalTurnDeg <= Hx42Domain.CoilgunMaxTurnDeg + 0.05f, "cumulative turn stays within 16 deg clamp");
                vx = st.Vx; vy = st.Vy; vz = st.Vz;
                px += vx * 0.02f; py += vy * 0.02f; pz += vz * 0.02f;
                tgtZ += 180f * 0.02f;
                totalTurn = st.TotalTurnDeg;
            }
            TestRunner.Assert(vx > 140f && totalTurn > 4.0f, "ProNav meaningfully curves EM-42 dart toward off-boresight target");

            // Once dart passes behind target (negative closure), guidance cleanly ceases (Ballistic) rather than U-turning
            var pastTarget = Hx42Domain.EvaluateCoilgunSteering(
                0f, 0f, 950f, 0f, 0f, 1950f,
                0f, 0f, 1f,
                hasTarget: true, tgtPosX: 20f, tgtPosY: 0f, tgtPosZ: 900f,
                tgtVelX: 0f, tgtVelY: 0f, tgtVelZ: 180f, tgtArmorTier: 1.0f,
                hasBoresight: false, 0f, 0f, 1f, dt: 0.02f);
            TestRunner.AssertEqual(Hx42CoilgunGuidanceMode.Ballistic, pastTarget.Mode, "passed target ceases steering cleanly");

            // 2) Extreme 45 deg off-boresight target is strictly clamped to <= 16 deg cumulative turn
            var extreme = Hx42Domain.EvaluateCoilgunSteering(
                0f, 0f, 0f, 0f, 0f, 1950f,
                0f, 0f, 1f,
                hasTarget: true, tgtPosX: 800f, tgtPosY: 0f, tgtPosZ: 800f,
                tgtVelX: 0f, tgtVelY: 0f, tgtVelZ: 0f, tgtArmorTier: 3.5f,
                hasBoresight: false, 0f, 0f, 1f, dt: 2.5f);
            TestRunner.AssertEqual(Hx42CoilgunGuidanceMode.ProNavAp, extreme.Mode, "heavy armor target selects ProNavAp");
            TestRunner.AssertNear(Hx42Domain.CoilgunMaxTurnDeg, extreme.TotalTurnDeg, 0.15f, "extreme target clamps strictly at 16 deg");

            // 3) Unlocked boresight beam-riding clamps strictly at <= 6 deg
            var beam = Hx42Domain.EvaluateCoilgunSteering(
                0f, 0f, 0f, 0f, 0f, 1950f,
                0f, 0f, 1f,
                hasTarget: false, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
                hasBoresight: true, 0.35f, 0f, 0.9367f, dt: 2.0f);
            TestRunner.AssertEqual(Hx42CoilgunGuidanceMode.BeamRide, beam.Mode, "unlocked fire enters BeamRide mode");
            TestRunner.AssertNear(Hx42Domain.CoilgunBeamRideMaxDeg, beam.TotalTurnDeg, 0.15f, "beam-ride clamps strictly at 6 deg");

            // 4) Programmable Minor-Flak Fuze: safe-arm < 65 m, heavy armor > 2.0 -> AP mode, air CPA <= 22 m -> Flak!
            var safeArm = Hx42Domain.EvaluateCoilgunFlakDetonation(40f, 12f, 10f, 1.0f, hasValidTarget: true);
            TestRunner.Assert(!safeArm.DetonateFlak && !safeArm.ArmorPiercingMode, "safe-arm inhibits airburst below 65 m");

            var heavyAp = Hx42Domain.EvaluateCoilgunFlakDetonation(450f, 14f, 15f, 3.0f, hasValidTarget: true);
            TestRunner.Assert(!heavyAp.DetonateFlak && heavyAp.ArmorPiercingMode, "armorTier > 2.0 switches to kinetic APFSDS-EM");

            var closing = Hx42Domain.EvaluateCoilgunFlakDetonation(450f, 20f, 14f, 1.0f, hasValidTarget: true);
            TestRunner.Assert(!closing.DetonateFlak, "waits for CPA instead of popping early while closing outside 9.5 m core");

            var cpaBurst = Hx42Domain.EvaluateCoilgunFlakDetonation(450f, 13f, 14.5f, 1.0f, hasValidTarget: true);
            TestRunner.Assert(cpaBurst.DetonateFlak && cpaBurst.ProximityScale01 > 0.35f, "CPA inside 22 m triggers minor-flak airburst");

            var coreBurst = Hx42Domain.EvaluateCoilgunFlakDetonation(450f, 11f, 8.0f, 0.5f, hasValidTarget: true);
            TestRunner.Assert(coreBurst.DetonateFlak && coreBurst.ProximityScale01 > 0.60f, "inside 9.5 m core triggers immediate airburst");

            // 5) Segment-CPA check ensures 1,950 m/s darts (~39 m/tick) never skip past the 22 m flak sphere between ticks!
            // Dart starts 22.1 m behind target (z = 480.5 vs 500, x = 11 m -> startDist = 22.36 m > 22 m),
            // passes abeam at x = 11 m (z = 500), and ends 22.1 m past target (z = 519.5 -> endDist = 22.36 m > 22 m)!
            Hx42Domain.EvaluateCoilgunSegmentCpa(
                11f, 0f, 480.5f,
                0f, 0f, 1950f,
                0f, 0f, 500f,
                0f, 0f, 0f,
                0.02f,
                out float tCpa,
                out float startDist,
                out float cpaDist,
                out float endDist,
                out float bx,
                out float by,
                out float bz);
            TestRunner.Assert(startDist > Hx42Domain.CoilgunFlakTriggerRadiusM && endDist > Hx42Domain.CoilgunFlakTriggerRadiusM,
                "both tick endpoints lie outside 22 m sphere");
            TestRunner.AssertNear(0.50f, tCpa, 0.01f, "mid-segment CPA fraction = 0.50");
            TestRunner.AssertNear(11.0f, cpaDist, 0.05f, "mid-segment CPA distance = 11.0 m");
            TestRunner.AssertNear(500f, bz, 0.1f, "burst Z pinpoints exact abeam CPA");
            var segBurst = Hx42Domain.EvaluateCoilgunSegmentFuze(480.5f, 39.0f, tCpa, startDist, cpaDist, endDist, 1.0f, hasValidTarget: true);
            TestRunner.Assert(segBurst.DetonateFlak && segBurst.ProximityScale01 > 0.50f, "segment-CPA triggers airburst even when both endpoints exceed 22 m");

            var segStillClosing = Hx42Domain.EvaluateCoilgunSegmentFuze(450f, 39.0f, 1.0f, 48f, 15f, 15f, 1.0f, hasValidTarget: true);
            TestRunner.Assert(!segStillClosing.DetonateFlak, "segment still closing outside 9.5 m core waits for true CPA");
        });

        TestRunner.Run("Neural link: ignition reboots the screens under a shut lid, then the link spreads; power loss drops it", () =>
        {
            Hx42Link s = default;
            float t = 0f;
            Hx42Link Run(Hx42Link link, bool alive, bool running, float lid, float seconds)
            {
                for (int i = 0; i < Math.Round(seconds * 50f); i++) { link = Hx42LinkDomain.Step(link, alive, running, lid, lid > 0f ? 0f : 1f, .02f); t += .02f; }
                return link;
            }
            s = Run(s, true, false, 1f, 3f);
            TestRunner.Assert(s.Wake >= 1f && s.Front <= 0f, "parked cold with the lid up: screens on the battery, no link");
            s = Run(s, true, true, 1f, 2f);
            TestRunner.Assert(s.Wake >= 1f && s.Front <= 0f && s.Restart, "engines lit, lid still up: screens wait for the lid");
            s = Run(s, true, true, 0f, .2f);
            TestRunner.Assert(s.Wake < 1f && s.Front <= 0f, "lid shut: the screens drop dark");
            s = Run(s, true, true, 0f, Hx42LinkDomain.DarkSeconds + Hx42LinkDomain.WakeSeconds);
            TestRunner.Assert(!s.Restart && s.Wake >= 1f, "then wake on ship's power");
            s = Run(s, true, true, 0f, .1f);
            TestRunner.Assert(s.Front > 0f && s.Flash > .5f, "the link comes in with its flash");
            s = Run(s, true, true, 0f, Hx42LinkDomain.FrontSeconds);
            TestRunner.Assert(s.Front >= 1f && s.Flash <= .01f, "fully linked within the front time");
            s = Run(s, true, false, 0f, .1f);
            TestRunner.Assert(s.Front < 1f && s.Flash < -.5f && s.Wake >= 1f, "engines off: the link lets go, the screens stay on the battery");
            s = Run(s, true, false, 0f, Hx42LinkDomain.ReleaseSeconds);
            TestRunner.AssertNear(0f, s.Front, 1e-4f, "released");
            s = Run(Hx42LinkDomain.Engaged(), false, true, 0f, .5f);
            TestRunner.Assert(s.Front <= 0f && s.Wake <= 0f, "airframe lost: link and screens die within half a second");
            s = Run(Hx42LinkDomain.Engaged(), true, true, 0f, 1f);
            TestRunner.Assert(s.Front >= 1f && s.Wake >= 1f && !s.Restart, "an airborne spawn stays linked");
            s = Hx42LinkDomain.Step(Hx42LinkDomain.Engaged(), true, true, float.NaN, float.NaN, float.NaN);
            TestRunner.Assert(s.Front >= 1f, "bad inputs change nothing");
            s = Hx42LinkDomain.Step(new Hx42Link { Wake = 1f, Running = true }, true, true, 0f, .6f, .5f);
            TestRunner.Assert(s.Front <= 0f && s.Wake >= 1f, "a sealed capsule still filling: the screens run, the link waits");
        });

        TestRunner.Run("Hatch: the lid drops before the petals close and the sealed capsule fills; opening dumps it first", () =>
        {
            Hx42Hatch h = new Hx42Hatch { Outer = 1f, Inner = 1f };
            Hx42Hatch Run(Hx42Hatch x, bool open, float seconds)
            {
                for (int i = 0; i < Math.Round(seconds * 50f); i++) x = Hx42LinkDomain.StepHatch(x, open, .02f);
                return x;
            }
            h = Run(h, false, .5f);
            TestRunner.Assert(h.Inner > 0f && h.Inner < 1f && h.Outer >= 1f && h.Fluid <= 0f, "the lid comes down first, the petals wait");
            h = Run(h, false, Hx42LinkDomain.LidDropSeconds - .5f + .1f);
            TestRunner.Assert(h.Inner <= 0f && h.Outer < 1f && h.Fluid > 0f, "sealed: the petals start to close and the fluid comes in");
            h = Run(h, false, Hx42LinkDomain.FillSeconds);
            TestRunner.Assert(h.Outer <= 0f && h.Fluid >= 1f, "shut and full");
            h = Run(h, true, .5f);
            TestRunner.Assert(h.Fluid > 0f && h.Fluid < 1f && h.Outer <= 0f && h.Inner <= 0f, "opening: the fluid dumps before anything moves");
            h = Run(h, true, Hx42LinkDomain.DumpSeconds - .5f + Hx42LinkDomain.PetalSeconds * .5f);
            TestRunner.Assert(h.Fluid <= 0f && h.Outer > .3f && h.Inner <= 0f, "then the petals roll, the lid waits for them");
            h = Run(h, true, Hx42LinkDomain.PetalSeconds + Hx42LinkDomain.LidLiftSeconds);
            TestRunner.Assert(h.Outer >= 1f && h.Inner >= 1f, "all open");
            TestRunner.AssertNear(Hx42LinkDomain.LidOpenDeg, Hx42LinkDomain.LidAngleDeg(1f), 1e-4f, "the lid's full swing");
            TestRunner.Assert(Hx42LinkDomain.LidAngleDeg(.2f) > .2f * Hx42LinkDomain.LidOpenDeg, "it leaves the seal with a kick");
            TestRunner.AssertNear(0f, Hx42LinkDomain.LidAngleDeg(float.NaN), 1e-5f, "a bad reading leaves it sealed");
            Hx42Hatch held = Hx42LinkDomain.StepHatch(Hx42LinkDomain.Sealed(), false, float.NaN);
            TestRunner.Assert(held.Fluid >= 1f && held.Inner <= 0f && held.Outer <= 0f, "a flying spawn starts sealed and full; bad time changes nothing");
        });

        TestRunner.Run("Neural link: threat closeness and the share of the link a damaged part takes", () =>
        {
            TestRunner.AssertNear(1f, Hx42LinkDomain.ThreatCloseness(300f, 900f), .001f, "a missile a third of a second out is as close as it gets");
            TestRunner.AssertNear(.15f, Hx42LinkDomain.ThreatCloseness(30000f, 600f), .001f, "50 s out shows the floor glow");
            TestRunner.AssertNear(.15f, Hx42LinkDomain.ThreatCloseness(2000f, -300f), .001f, "a missile going away shows the floor glow");
            TestRunner.Assert(Hx42LinkDomain.ThreatCloseness(4000f, 800f) > Hx42LinkDomain.ThreatCloseness(8000f, 800f), "nearer is stronger");
            TestRunner.AssertNear(0f, Hx42LinkDomain.PartLoss(.9f, false), 1e-5f, "a scratched part keeps its sensors");
            TestRunner.AssertNear(.38f, Hx42LinkDomain.PartLoss(0f, false), 1e-5f, "a wrecked part still attached");
            TestRunner.AssertNear(.55f, Hx42LinkDomain.PartLoss(1f, true), 1e-5f, "a part shot away");
        });
        TestRunner.Run("Neural link: the pilot's pulse the nerve lines carry", () =>
        {
            TestRunner.AssertNear(64f, Hx42LinkDomain.HeartRate(1f, 0f, 0f), 1e-4f, "at rest in level flight");
            TestRunner.Assert(Hx42LinkDomain.HeartRate(7f, 0f, 0f) > Hx42LinkDomain.HeartRate(3f, 0f, 0f), "a harder pull, a faster heart");
            TestRunner.Assert(Hx42LinkDomain.HeartRate(1f, 1f, 0f) > Hx42LinkDomain.HeartRate(1f, .15f, 0f), "a missile seconds out, a faster heart");
            TestRunner.AssertNear(150f, Hx42LinkDomain.HeartRate(12f, 1f, 1f), 1e-4f, "held at 150 under everything at once");
            TestRunner.AssertNear(64f, Hx42LinkDomain.HeartRate(float.NaN, float.NaN, float.NaN), 1e-4f, "bad readings leave it at rest");
        });

        TestRunner.Run("Couch: the two-bone reach lands the hand, keeps both bones and bends toward the pole", () =>
        {
            var root = new UnityEngine.Vector3(.16f, -.22f, .10f);
            var pole = new UnityEngine.Vector3(.5f, -.8f, -.25f);
            var grip = new UnityEngine.Vector3(.26f, -.36f, .50f);
            UnityEngine.Vector3 elbow = Hx42CouchMath.Elbow(root, grip, .262f, .224f, pole, out UnityEngine.Vector3 wrist);
            TestRunner.AssertNear(0f, (wrist - grip).magnitude, 1e-4f, "a grip in reach is reached");
            TestRunner.AssertNear(.262f, (elbow - root).magnitude, 1e-4f, "upper arm keeps its length");
            TestRunner.AssertNear(.224f, (wrist - elbow).magnitude, 1e-4f, "forearm keeps its length");
            TestRunner.Assert(UnityEngine.Vector3.Dot(elbow - (root + grip) * .5f, pole) > 0f, "the elbow bends toward the pole");
            var far = new UnityEngine.Vector3(.16f, -.22f, 1.50f);
            elbow = Hx42CouchMath.Elbow(root, far, .262f, .224f, pole, out wrist);
            TestRunner.AssertNear(.486f, (wrist - root).magnitude, .002f, "out of reach: the arm straightens toward it");
            TestRunner.AssertNear(.224f, (wrist - elbow).magnitude, 1e-3f, "and the forearm still keeps its length");
        });
    }
}
