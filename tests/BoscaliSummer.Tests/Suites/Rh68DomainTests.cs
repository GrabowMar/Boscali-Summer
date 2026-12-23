using System;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class Rh68DomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("RH-68 Sparrowhawk Hybrid-EV Tiltrotor, Stealth & 4-Bay Domain");

        TestRunner.Run("Principal constants satisfy donor, armour, pylon, and identity invariants", () =>
        {
            TestRunner.AssertEqual("BS_RH68Sparrowhawk", Rh68Specs.JsonKey, "jsonKey");
            TestRunner.AssertEqual(0x42535238, Rh68Specs.PrefabHash, "FourCC BSR8");
            TestRunner.AssertEqual("VTOLTrainer1", Rh68Specs.DonorKey, "donor VTOLTrainer1");
            TestRunner.AssertEqual("AttackHelo1", Rh68Specs.HangarReferenceKey, "helipad/FOB/carrier reference AttackHelo1");
            TestRunner.Assert(Math.Abs(Rh68Specs.ArmorTier - 1.0f) < 1e-5f, "armorTier must stay 1.0f");
            TestRunner.AssertEqual(0, Rh68Specs.ExternalWingPylons, "zero external main-wing pylons");
            TestRunner.AssertEqual(4, Rh68Specs.StubWingHardpoints, "4 Shuriken lower stub-wing hardpoints");
            TestRunner.Assert(Rh68Specs.EmptyMassKg == 4980f && Rh68Specs.OewMannedKg == 5120f && Rh68Specs.OewCcaKg == 4920f,
                "1.12x empty/manned/CCA masses match Shuriken spec");
            TestRunner.Assert(Rh68Specs.HoverMaxThrustN >= 115000f, "hover thrust sized for 1.12x Overkill VTO");

            // Tricycle landing gear sizing: level stance at MTOW (9.2 t) with >= 3x static-load headroom for carrier elevators
            float maxComp = Rh68Specs.GearSuspensionTravelM * Rh68Specs.GearMaxCompressionRatio;
            float noseMtowForce = Rh68Specs.MaxStoMassKg * 9.81f * 0.35f;
            float mainMtowForce = Rh68Specs.MaxStoMassKg * 9.81f * 0.325f;
            float noseSag = noseMtowForce / Rh68Specs.GearNoseSpringRate;
            float mainSag = mainMtowForce / Rh68Specs.GearMainSpringRate;
            TestRunner.Assert(noseSag < 0.10f && mainSag < 0.10f, $"MTOW static sag stays crisp (nose={noseSag:F3}m, main={mainSag:F3}m)");
            TestRunner.Assert(Math.Abs(noseSag - mainSag) < 0.03f, "nose and main gear squat level within 3 cm");
            TestRunner.Assert(maxComp >= noseSag * 3.5f && maxComp >= mainSag * 3.5f,
                $"maxCompression {maxComp:F3}m provides >= 3.5x static margin for carrier elevator surges");
        });

        TestRunner.Run("3-blade 90 / 210 / 330 deg deck-fold indexing locks cleanly", () =>
        {
            TestRunner.AssertEqual(3, Rh68TiltRotorState.BladeCount, "3 OSTR blades");
            TestRunner.Assert(Math.Abs(Rh68TiltRotorState.NearestIndexDeg(90f) - 90f) < 0.01f, "90 deg snaps to 90");
            TestRunner.Assert(Math.Abs(Rh68TiltRotorState.NearestIndexDeg(207f) - 210f) < 0.01f, "207 deg snaps to 210");
            TestRunner.Assert(Math.Abs(Rh68TiltRotorState.NearestIndexDeg(334f) - 330f) < 0.01f, "334 deg snaps to 330");
            TestRunner.Assert(Math.Abs(Rh68TiltRotorState.NearestIndexDeg(-32f) - 330f) < 0.01f, "-32 deg snaps to 330");

            TestRunner.Assert(Rh68TiltRotorState.IsPhaseIndexed(90f), "90 deg indexed");
            TestRunner.Assert(Rh68TiltRotorState.IsPhaseIndexed(210.1f), "210.1 deg within tolerance");
            TestRunner.Assert(!Rh68TiltRotorState.IsPhaseIndexed(0f), "0 deg is NOT indexed");
            TestRunner.Assert(!Rh68TiltRotorState.IsPhaseIndexed(45f), "45 deg is NOT indexed");
        });

        TestRunner.Run("OSTR variable RPM schedule hits 100% hover, 85% EV hover, 76% dash, 65% EV NOE", () =>
        {
            var r = new Rh68TiltRotorState();
            r.Reset(Rh68TiltPhase.VtolHover, 90f);
            for (int i = 0; i < 60; i++) r.Step(Rh68TiltPhase.VtolHover, 0.05f, 0f, evSilent: true, onGround: false);
            TestRunner.Assert(Math.Abs(r.RotorRpmRatio - Rh68TiltRotorState.QuietHoverRpmRatio) < 0.01f,
                $"EV quiet hover RPM={r.RotorRpmRatio:F3} == 0.85");

            for (int i = 0; i < 200; i++) r.Step(Rh68TiltPhase.AirplaneCruise, 0.05f, 150f, evSilent: false, onGround: false);
            TestRunner.AssertEqual(Rh68TiltPhase.AirplaneCruise, r.Phase, "reached AirplaneCruise");
            TestRunner.Assert(r.TiltDeg <= 0.1f, $"cruise tilt 0 deg (got {r.TiltDeg:F1})");
            TestRunner.Assert(Math.Abs(r.RotorRpmRatio - Rh68TiltRotorState.CruiseRpmRatio) < 0.01f,
                $"HYBRID dash RPM={r.RotorRpmRatio:F3} == 0.76");
            TestRunner.Assert(r.FlaperonDroop01 <= 0.05f, "flaperons clean at cruise");

            for (int i = 0; i < 60; i++) r.Step(Rh68TiltPhase.AirplaneCruise, 0.05f, 80f, evSilent: true, onGround: false);
            TestRunner.Assert(Math.Abs(r.RotorRpmRatio - Rh68TiltRotorState.EvNoeRpmRatio) < 0.01f,
                $"EV NOE RPM={r.RotorRpmRatio:F3} == 0.65");
        });

        TestRunner.Run("Rotors wind down to a stop with the engine off and spool back up on restart", () =>
        {
            var r = new Rh68TiltRotorState();
            for (int i = 0; i < 60; i++) r.Step(Rh68TiltPhase.VtolHover, 0.05f, 0f, onGround: true, powered: false);
            TestRunner.Assert(Rh68WeaponBaysState.CanOpenCockpitHatch(true, r.RotorRpmRatio, 0f), $"stopped rotors free the hatch (rpm={r.RotorRpmRatio:F3})");

            for (int i = 0; i < 60; i++) r.Step(Rh68TiltPhase.VtolHover, 0.05f, 0f, onGround: true);
            TestRunner.Assert(r.RotorRpmRatio >= 0.99f, $"restart spools back to hover RPM (rpm={r.RotorRpmRatio:F3})");
        });

        TestRunner.Run("Deck fold is strictly ground-only, indexes before tilting below 45 deg, and maintains stow-leads-fold", () =>
        {
            var r = new Rh68TiltRotorState();
            r.Reset(Rh68TiltPhase.VtolHover, 90f);

            // Airborne DeckFold must be rejected cleanly
            for (int i = 0; i < 40; i++) r.Step(Rh68TiltPhase.DeckFolded, 0.05f, 40f, onGround: false);
            TestRunner.Assert(r.Phase != Rh68TiltPhase.DeckFolded && r.FoldDeg < 0.1f, "airborne deck fold rejected");

            // Ground STO floor prevents spinning rotors from tilting below 45 deg
            for (int i = 0; i < 120; i++) r.Step(Rh68TiltPhase.AirplaneCruise, 0.05f, 15f, onGround: true);
            TestRunner.Assert(r.TiltDeg >= Rh68Specs.MinStoTiltDeg - 0.1f, $"ground spinning tilt floored at 45 deg (got {r.TiltDeg:F1})");

            // Ground deck fold: stops & indexes 90/210/330 BEFORE tilting to 0 deg, then stow-leads-fold
            for (int i = 0; i < 360; i++)
            {
                r.Step(Rh68TiltPhase.DeckFolded, 0.05f, 0f, onGround: true);
                if (r.TiltDeg < Rh68Specs.MinStoTiltDeg - 0.5f)
                    TestRunner.Assert(r.RotorRpmRatio <= 1e-4f && r.IsIndexed,
                        $"Ground clearance violation: tilt={r.TiltDeg:F1} while rpm={r.RotorRpmRatio:F3}, indexed={r.IsIndexed}");
                if (r.FoldDeg > 49f)
                    TestRunner.Assert(r.StowDeg >= Rh68TiltRotorState.StowRollMaxDeg - 4.5f,
                        $"Clash safety violated: fold={r.FoldDeg:F1} while stow={r.StowDeg:F1}");
            }
            TestRunner.Assert(r.IsDeckFolded && r.IsIndexed, "converges cleanly to IsDeckFolded");

            // Unfold back to hover: unfolds before tilting up, tilts all the way to vertical (~90 deg) before spinning
            for (int i = 0; i < 360; i++)
            {
                r.Step(Rh68TiltPhase.VtolHover, 0.05f, 0f, onGround: true);
                if (r.RotorRpmRatio > 0.01f)
                    TestRunner.Assert(r.FoldDeg <= 0.1f && r.TiltDeg >= Rh68TiltRotorState.HoverTiltDeg - 1.5f,
                        $"Unfold safety violated: rpm={r.RotorRpmRatio:F2}, fold={r.FoldDeg:F1}, tilt={r.TiltDeg:F1}");
            }
            TestRunner.AssertEqual(Rh68TiltPhase.VtolHover, r.Phase, "unfolded back to VtolHover");
            TestRunner.Assert(r.RotorRpmRatio >= 0.99f && Math.Abs(r.TiltDeg - 90f) < 0.5f, "hover RPM and 90 deg restored");
        });

        TestRunner.Run("Auto conversion corridor enforces 55–145 kt thresholds, hysteresis, and ground protection", () =>
        {
            TestRunner.AssertEqual(Rh68TiltPhase.VtolHover,
                Rh68AutoModeScheduler.ResolveTarget(Rh68FlightRequestMode.Auto, Rh68TiltPhase.VtolHover, 12f, 4f, gearDown: true, onGround: true),
                "ground slow stays hover");
            TestRunner.AssertEqual(Rh68TiltPhase.TiltTransition,
                Rh68AutoModeScheduler.ResolveTarget(Rh68FlightRequestMode.Auto, Rh68TiltPhase.VtolHover, 30f, 35f, gearDown: false, onGround: false),
                "above 55 kt enters TiltTransition");
            TestRunner.AssertEqual(Rh68TiltPhase.AirplaneCruise,
                Rh68AutoModeScheduler.ResolveTarget(Rh68FlightRequestMode.Auto, Rh68TiltPhase.TiltTransition, 76f, 80f, gearDown: false, onGround: false),
                "above 145 kt enters AirplaneCruise");
            TestRunner.AssertEqual(Rh68TiltPhase.AirplaneCruise,
                Rh68AutoModeScheduler.ResolveTarget(Rh68FlightRequestMode.Auto, Rh68TiltPhase.AirplaneCruise, 68f, 80f, gearDown: false, onGround: false),
                "68 m/s stays AirplaneCruise via 64 m/s hysteresis");
            TestRunner.AssertEqual(Rh68TiltPhase.TiltTransition,
                Rh68AutoModeScheduler.ResolveTarget(Rh68FlightRequestMode.Auto, Rh68TiltPhase.AirplaneCruise, 60f, 80f, gearDown: false, onGround: false),
                "below 64 m/s converts back to TiltTransition");
            TestRunner.Assert(Rh68AutoModeScheduler.ResolveTransitionTiltFloorDeg(80f, onGround: true) >= Rh68Specs.MinStoTiltDeg,
                "ground transition floor stays >= 45 deg");
        });

        TestRunner.Run("Series hybrid-electric powertrain hits exact EV endurance, IR/audio cut, HYBRID recharge, BOOST surge & TG-out limp-home", () =>
        {
            // Analytic endurance checks against spec.json (16.5 min NOE @ 670 kW, 5.4 min hover @ 2031 kW)
            float noeMin = Rh68HybridPowertrainState.ComputeEvEnduranceMinutes(Rh68HybridPowertrainState.EvNoeCruiseKw);
            float hovMin = Rh68HybridPowertrainState.ComputeEvEnduranceMinutes(Rh68HybridPowertrainState.EvHoverBurstKw);
            TestRunner.Assert(Math.Abs(noeMin - 16.50f) < 0.08f, $"EV NOE endurance={noeMin:F2} min (~16.5 min)");
            TestRunner.Assert(Math.Abs(hovMin - 5.44f) < 0.08f, $"EV hover burst={hovMin:F2} min (~5.4 min)");

            var p = new Rh68HybridPowertrainState();
            p.SetMode(Rh68DriveMode.Ev);
            p.Step(1f, throttleDemand: 0.45f, tiltDeg: 0f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(p.EvActive && !p.DorsalLouversOpen, "EV closes dorsal louvers");
            TestRunner.AssertEqual(0f, p.FuelBurnScale, "EV burns zero JP-8");
            TestRunner.Assert(Math.Abs(p.IrScale - 0.18f) < 0.01f, $"EV IR={p.IrScale:F2}");
            TestRunner.Assert(Math.Abs(p.AudioScale - 0.38f) < 0.01f, $"EV audio={p.AudioScale:F2}");

            // Draining EV to battery floor triggers automatic HYBRID relight when TG is healthy
            p.SyncSoc(0.05f);
            p.Step(0.5f, throttleDemand: 0.5f, tiltDeg: 0f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(!p.EvActive && p.AutoFallbackTriggered && p.DorsalLouversOpen, "EV auto-relights HYBRID at floor");

            // HYBRID cruise recharges battery
            float socBefore = p.BatterySoc;
            for (int i = 0; i < 60; i++)
                p.Step(1f, throttleDemand: 0.35f, tiltDeg: 0f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(p.BatterySoc > socBefore + 0.02f && p.CurrentBatteryPowerKw < 0f,
                $"HYBRID recharges pack ({socBefore:F3} -> {p.BatterySoc:F3})");

            // BOOST mode adds +600 kW surge & +15% thrust gain, staying engaged reliably in mid-throttle hover
            p.SyncSoc(0.80f);
            p.SetMode(Rh68DriveMode.Boost);
            p.Step(1f, throttleDemand: 0.50f, tiltDeg: 90f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(p.BoostActive && p.ThrustScale >= 1.14f && p.CurrentBatteryPowerKw >= Rh68HybridPowertrainState.BoostSurgeKw,
                $"BOOST hover surge={p.CurrentBatteryPowerKw:F0} kW, thrustScale={p.ThrustScale:F2}");
            p.Step(1f, throttleDemand: 0.95f, tiltDeg: 90f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(p.BoostActive && p.CurrentBatteryPowerKw >= 950f,
                $"BOOST peak surge={p.CurrentBatteryPowerKw:F0} kW");

            // BOOST auto-falls back cleanly to HYBRID at boost floor charge
            p.SyncSoc(Rh68HybridPowertrainState.BoostFloorCharge);
            p.Step(0.5f, throttleDemand: 0.80f, tiltDeg: 90f, running: true, fuelEmpty: false, tgDamaged: false);
            TestRunner.Assert(!p.BoostActive && p.AutoFallbackTriggered && p.RequestedMode == Rh68DriveMode.Hybrid,
                "BOOST auto-falls back to HYBRID at floor");

            // TG-out limp-home runs battery below EV floor all the way down to 0%
            p.SyncSoc(0.04f);
            p.Step(1f, throttleDemand: 0.45f, tiltDeg: 0f, running: true, fuelEmpty: false, tgDamaged: true);
            TestRunner.Assert(p.LimpHomeActive && p.EvActive && !p.DorsalLouversOpen, "TG-out enters battery limp-home");
        });

        TestRunner.Run("4 concealed weapon zones enforce speed interlocks, clash-free door-before-arm ordering, and ground-only hatch", () =>
        {
            TestRunner.Assert(Rh68WeaponBaysState.CanOpenFlank(110f, true) && !Rh68WeaponBaysState.CanOpenFlank(115f, true), "flank 220 kt limit");
            TestRunner.Assert(Rh68WeaponBaysState.CanOpenBelly(120f, true) && !Rh68WeaponBaysState.CanOpenBelly(126f, true), "belly 240 kt limit");
            TestRunner.Assert(Rh68WeaponBaysState.CanOpenNoseVls(100f, true) && !Rh68WeaponBaysState.CanOpenNoseVls(105f, true), "VLS 200 kt limit");
            TestRunner.Assert(Rh68WeaponBaysState.CanDeployChinGun(105f, true) && !Rh68WeaponBaysState.CanDeployChinGun(110f, true), "chin gun 210 kt limit");
            TestRunner.Assert(Rh68WeaponBaysState.CanOpenCockpitHatch(true, 0f, 0f), "hatch opens on ground at 0 rpm");
            TestRunner.Assert(!Rh68WeaponBaysState.CanOpenCockpitHatch(true, 0.5f, 0f), "hatch blocked while rotors spinning");
            TestRunner.Assert(!Rh68WeaponBaysState.CanOpenCockpitHatch(false, 0f, 0f), "hatch blocked airborne");

            var b = new Rh68WeaponBaysState();
            // Open all 4 zones simultaneously (alpha strike) and assert door-before-arm gates
            for (int i = 0; i < 60; i++)
            {
                b.Step(0.05f, 65f, hullIntact: true, noseIntact: true,
                    wantFlank: true, wantBelly: true, wantNoseVls: true, wantChinGun: true, wantEoir: true, wantHatch: false,
                    onGround: false, rotorRpmRatio: 0.9f);
                if (b.FlankArm01 > 0.01f)
                    TestRunner.Assert(b.FlankDoor01 >= Rh68WeaponBaysState.FlankArmGateDoor01 - 1e-3f, "flank door opens >= 75% before arm");
                if (b.BellyRack01 > 0.01f)
                    TestRunner.Assert(b.BellyDoor01 >= Rh68WeaponBaysState.BellyRackGateDoor01 - 1e-3f, "belly door opens >= 70% before trapeze");
            }
            TestRunner.Assert(b.FlankArm01 >= 0.99f && b.BellyRack01 >= 0.99f && b.NoseVlsDoor01 >= 0.99f && b.ChinGunReadyToFire,
                "all 4 concealed zones deploy cleanly");
            TestRunner.Assert(b.FlankReadyToFire && b.BellyReadyToFire && b.NoseVlsReadyToFire && b.IsZoneReadyToFire(1) && b.IsZoneReadyToFire(4),
                "internal bays and external stub stations report ready when deployed");

            // Overspeed auto-stow reverses safely (arms retract BEFORE doors close!)
            for (int i = 0; i < 80; i++)
            {
                b.Step(0.05f, 135f, hullIntact: true, noseIntact: true,
                    wantFlank: true, wantBelly: true, wantNoseVls: true, wantChinGun: true, wantEoir: false, wantHatch: false,
                    onGround: false, rotorRpmRatio: 0.76f);
                if (b.FlankDoor01 < Rh68WeaponBaysState.FlankArmGateDoor01 - 0.01f)
                    TestRunner.Assert(b.FlankArm01 <= 0.09f, "flank arm retracts before door seals");
                if (b.BellyDoor01 < Rh68WeaponBaysState.BellyRackGateDoor01 - 0.01f)
                    TestRunner.Assert(b.BellyRack01 <= 0.09f, "belly trapeze retracts before door seals");
            }
            TestRunner.Assert(!b.AnyBayOpen && !b.FlankReadyToFire && !b.BellyReadyToFire && !b.NoseVlsReadyToFire,
                "overspeed auto-stows all 4 zones flush and locks internal release");
        });

        TestRunner.Run("Dynamic stealth RCS, EMCON LED blanking, dorsal DIRCM thermal cycle, and NOE TFR", () =>
        {
            var st = new Rh68StealthSuiteState();

            // Clean stealth cruise = 0.0055 exact
            st.SetEmcon(Rh68EmconMode.EmconSilent);
            st.Step(0.1f, powered: true, tiltDeg: 0f, rotorRpmRatio: 0.65f,
                flankOpen: false, bellyOpen: false, noseVlsOpen: false, chinGunOut: false, gearDown: false, eoirDeployed: false, irThreatPresent: false);
            TestRunner.Assert(Math.Abs(st.CurrentRcs - 0.0055f) < 1e-5f, $"clean cruise RCS={st.CurrentRcs:F4} == 0.0055");
            TestRunner.Assert(!st.ChineLedsLit && !st.RadarAllowed, "EMCON Silent blanks chine LEDs and radar");

            // Full alpha-strike hover blooms RCS by exact additive deltas (and optional stub-wing stores add per-station RCS)
            st.SetEmcon(Rh68EmconMode.ActiveAesa);
            st.Step(0.1f, powered: true, tiltDeg: 75f, rotorRpmRatio: 1.0f,
                flankOpen: true, bellyOpen: true, noseVlsOpen: true, chinGunOut: true, gearDown: true, eoirDeployed: true, irThreatPresent: false);
            float expectedBloom = 0.0055f + 0.0050f + 0.0120f + 0.0080f + 0.0040f + 0.0100f + 0.0150f + 0.0010f;
            TestRunner.Assert(Math.Abs(st.CurrentRcs - expectedBloom) < 1e-5f, $"bloom RCS={st.CurrentRcs:F4} == {expectedBloom:F4}");
            TestRunner.Assert(st.ChineLedsLit && st.RadarAllowed, "ActiveAesa lights chine LEDs and enables radar");

            float stubOverkillRcs = Rh68StealthSuiteState.ComputeRcs(0f, 0.76f, false, false, false, false, false, false, activeStubStations: 4);
            TestRunner.Assert(Math.Abs(stubOverkillRcs - (0.0055f + 4f * Rh68StealthSuiteState.RcsStubStorePenaltyPerStation)) < 1e-5f,
                $"4 loaded stub-wing stations bloom RCS honestly ({stubOverkillRcs:F4})");

            // Dorsal DIRCM lases until overheat then cools and recovers
            bool tripped = false;
            for (int i = 0; i < 65; i++)
            {
                st.Step(0.1f, powered: true, tiltDeg: 0f, rotorRpmRatio: 0.76f,
                    flankOpen: false, bellyOpen: false, noseVlsOpen: false, chinGunOut: false, gearDown: false, eoirDeployed: false, irThreatPresent: true);
                if (st.DircmOverheated) { tripped = true; break; }
            }
            TestRunner.Assert(tripped && st.DircmOverheated && !st.DircmLasing, "DIRCM overheats under sustained lasing");
            for (int i = 0; i < 30; i++)
                st.Step(0.1f, powered: true, tiltDeg: 0f, rotorRpmRatio: 0.76f,
                    flankOpen: false, bellyOpen: false, noseVlsOpen: false, chinGunOut: false, gearDown: false, eoirDeployed: false, irThreatPresent: false);
            TestRunner.Assert(!st.DircmOverheated && st.DircmCharge >= Rh68StealthSuiteState.DircmRecoverThreshold, "DIRCM recovers after cooling");
        });

        TestRunner.Run("Terrain follow pulls up early, dives gently and holds its height in a turn", () =>
        {
            float target = Rh68StealthSuiteState.TfrTargetAglM, banked = (float)Math.Cos(35.0 * Math.PI / 180.0);
            TestRunner.Assert(TerrainFollowDomain.Pull(15f, 10f, -2f, target, 1f) > 1f, "climbs when low");
            TestRunner.Assert(TerrainFollowDomain.Pull(80f, -40f, 0f, target, 1f) > 1.5f, "climbs for a ridge ahead");
            float down = TerrainFollowDomain.Pull(75f, 75f, 2f, target, 1f);
            TestRunner.Assert(down < 0f && down > -0.5f, "goes down gently from height");
            TestRunner.Assert(TerrainFollowDomain.Pull(75f, 75f, -14f, target, 1f) > 0.5f, "stops a fast dive from height");
            TestRunner.Assert(Math.Abs(TerrainFollowDomain.Pull(target, target, 0f, target, 1f)) < 0.001f, "leaves level flight alone");
            TestRunner.Assert(TerrainFollowDomain.Pull(target, target, 0f, target, banked) > 0.3f, "a turn needs some pull to stay level");
        });

        TestRunner.Run("EMCON follows the stock radar key and leaves a silent, radar-off aircraft alone", () =>
        {
            var st = new Rh68StealthSuiteState();
            st.FollowRadar(true);
            TestRunner.AssertEqual(Rh68EmconMode.ActiveAesa, st.EmconMode, "radar switched on reads ACTIVE");
            st.FollowRadar(false);
            TestRunner.AssertEqual(Rh68EmconMode.PassiveLo, st.EmconMode, "radar switched off reads PASSIVE");
            st.SetEmcon(Rh68EmconMode.EmconSilent);
            st.FollowRadar(false);
            TestRunner.AssertEqual(Rh68EmconMode.EmconSilent, st.EmconMode, "a radar-off resend keeps EMCON silent");
        });

        TestRunner.Run("Scissor torque-link math and all 5 clean Summer-2070 liveries", () =>
        {
            var u = new Rh68Vec3(0f, 0.35f, 0f);
            var l = new Rh68Vec3(0f, 0.0f, 0f);
            var elb = Rh68LinkageMath.SolveScissorElbow(u, l, new Rh68Vec3(1f, 0f, 0f), 0.26f, 0.26f);
            TestRunner.Assert(Math.Abs(Rh68Vec3.Distance(u, elb) - 0.26f) < 0.005f, "upper scissor link length preserved");
            TestRunner.Assert(Math.Abs(Rh68Vec3.Distance(l, elb) - 0.26f) < 0.005f, "lower scissor link length preserved");

            TestRunner.AssertEqual(Rh68LiveryKind.ColumbianNightSlate, Rh68LinkageMath.ResolveLivery("", "Columbian Night Slate"), "Columbian default");
            TestRunner.AssertEqual(Rh68LiveryKind.BdfMaritimeGhostHex, Rh68LinkageMath.ResolveLivery("", "BDF Maritime Ghost Hex"), "BDF Maritime Ghost Hex");
            TestRunner.AssertEqual(Rh68LiveryKind.BdfMaritimeGhostHex, Rh68LinkageMath.ResolveLivery("Boscali", ""), "BDF faction fallback");
            TestRunner.AssertEqual(Rh68LiveryKind.PalaMatteObsidian, Rh68LinkageMath.ResolveLivery("", "PALA Matte Obsidian"), "PALA Matte Obsidian");
            TestRunner.AssertEqual(Rh68LiveryKind.PalaMatteObsidian, Rh68LinkageMath.ResolveLivery("Primeva", ""), "PALA faction fallback");
            TestRunner.AssertEqual(Rh68LiveryKind.PalaSereDesertSplinter, Rh68LinkageMath.ResolveLivery("Primeva", "PALA Sere Desert Splinter"), "PALA Sere splinter");
            TestRunner.AssertEqual(Rh68LiveryKind.HalyardOchreCharcoal, Rh68LinkageMath.ResolveLivery("", "Halyard Two-Tone Ghost & Charcoal"), "Halyard Ghost & Charcoal");
            TestRunner.AssertEqual(Rh68LiveryKind.HalyardOchreCharcoal, Rh68LinkageMath.ResolveLivery("", "Halyard Arid Ochre & Charcoal"), "Halyard ochre");
        });

        TestRunner.EndSuite();
    }
}
