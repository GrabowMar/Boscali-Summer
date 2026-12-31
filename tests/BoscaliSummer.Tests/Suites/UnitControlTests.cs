using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Wing.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class UnitControlTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Unit Control Domain (Ground, Naval, Ballistics, Weapons, Leases, Aerial Switch)");

        RunModelsTests();
        RunGroundDriveTests();
        RunShipHelmTests();
        RunBallisticSolverTests();
        RunWeaponGroupPlannerTests();
        RunLeaseAndKillCreditTests();
        RunSwitchTransitionTests();
        RunOnFootTests();
        RunEx3HudMathTests();

        TestRunner.EndSuite();
    }

    // Every view the key shows from the outside view until it is outside again.
    private static string Round(bool cockpit, bool bridge)
    {
        var views = new List<string>();
        SurfaceCameraMode view = SurfaceCameraMode.Orbit;
        do
        {
            view = UnitCockpitMath.NextView(view, cockpit, bridge);
            views.Add(view.ToString());
        }
        while (view != SurfaceCameraMode.Orbit && views.Count < 9);
        return string.Join(" ", views);
    }

    private static void RunModelsTests()
    {
        TestRunner.Run("UnitControlModels: SurfaceControlInput helpers & UnitHudSnapshot.Clear invariants", () =>
        {
            var input = new SurfaceControlInput();
            TestRunner.Assert(!input.HasAimDir, "default input has no aim dir");

            input.AimDir = new Vec3(0f, 0.25f, 1f);
            input.AimPoint = new Vec3(100f, 15f, -250f);
            TestRunner.Assert(input.HasAimDir, "non-zero AimDir sets HasAimDir");
            TestRunner.AssertNear(0.25f, input.AimDir.Y, 1e-6f, "AimDir round-trip Y");
            TestRunner.AssertNear(-250f, input.AimPoint.Z, 1e-6f, "AimPoint round-trip Z");

            var snap = new UnitHudSnapshot
            {
                Active = true,
                UnitPersistentId = 42u,
                Callsign = "IRONCLAD-1",
                Kind = SurfaceUnitKind.Ship,
                AllowedSteerRate = 0.1f,
                Telegraph = TelegraphOrder.Flank,
                SelectedGroupIndex = 2,
                WeaponSlotCount = 3,
                AutonomousPdEnabled = false,
                UnselectedStance = TurretAiStance.Hold,
                ReloadProgress01 = 0.25f,
                BoreDirection = Vec3.Right,
            };
            snap.WeaponSlots[0] = new WeaponGroupHudSlot { Name = "127mm", Ammo = 40 };

            snap.Clear();
            TestRunner.Assert(!snap.Active, "Clear resets Active");
            TestRunner.AssertEqual(0u, snap.UnitPersistentId, "Clear resets UnitPersistentId");
            TestRunner.AssertEqual(string.Empty, snap.Callsign, "Clear resets Callsign");
            TestRunner.AssertEqual(SurfaceUnitKind.None, snap.Kind, "Clear resets Kind");
            TestRunner.AssertNear(1f, snap.AllowedSteerRate, 1e-6f, "Clear restores AllowedSteerRate=1");
            TestRunner.AssertEqual(TelegraphOrder.AllStop, snap.Telegraph, "Clear resets Telegraph");
            TestRunner.AssertEqual(-1, snap.SelectedGroupIndex, "Clear resets SelectedGroupIndex");
            TestRunner.AssertEqual(0, snap.WeaponSlotCount, "Clear resets WeaponSlotCount");
            TestRunner.Assert(snap.AutonomousPdEnabled, "Clear restores AutonomousPdEnabled");
            TestRunner.AssertEqual(TurretAiStance.Defense, snap.UnselectedStance, "Clear restores Defense stance");
            TestRunner.AssertNear(1f, snap.ReloadProgress01, 1e-6f, "Clear restores ReloadProgress01");
            TestRunner.AssertEqual(Vec3.Forward, snap.BoreDirection, "Clear restores BoreDirection");
            TestRunner.AssertEqual(null, snap.WeaponSlots[0].Name, "Clear clears WeaponSlots array");

            TestRunner.AssertEqual("AIRCRAFT ORBITING", UnitHudSnapshot.FormatHomeAircraftLabel(HomeAircraftStatus.Orbiting), "orbiting label");
            TestRunner.AssertEqual("AIRCRAFT HOVERING", UnitHudSnapshot.FormatHomeAircraftLabel(HomeAircraftStatus.Hovering), "hovering label");
            TestRunner.AssertEqual("AIRCRAFT LOST", UnitHudSnapshot.FormatHomeAircraftLabel(HomeAircraftStatus.Destroyed), "destroyed label");
            TestRunner.AssertEqual("NO AIRCRAFT", UnitHudSnapshot.FormatHomeAircraftLabel(HomeAircraftStatus.None), "none label");

            TestRunner.AssertEqual("GUNNER", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Optic), "optic label");
            TestRunner.AssertEqual("BRIDGE", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Bridge, false), "bridge label");
            TestRunner.AssertEqual("FLIGHT DECK", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Bridge, true), "flight deck label");
            TestRunner.AssertEqual("BINOCULARS", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Binoculars), "binoculars label");
            TestRunner.AssertEqual("EXTERNAL", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Orbit), "external label");
            TestRunner.AssertEqual("COCKPIT", UnitHudSnapshot.FormatCameraStationLabel(SurfaceCameraMode.Cockpit), "cockpit label");
        });

        TestRunner.Run("UnitCockpitMath: the view key goes outside, inside, sight, bridge and out again, and skips what a unit lacks", () =>
        {
            TestRunner.AssertEqual("Cockpit Optic Orbit", Round(cockpit: true, bridge: false), "a vehicle with an interior");
            TestRunner.AssertEqual("Cockpit Optic Bridge Orbit", Round(cockpit: true, bridge: true), "an interior and bridge stations");
            TestRunner.AssertEqual("Optic Bridge Orbit", Round(cockpit: false, bridge: true), "a ship keeps its order");
            TestRunner.AssertEqual("Optic Orbit", Round(cockpit: false, bridge: false), "a trailer has the outside and the sight");
            TestRunner.AssertEqual(SurfaceCameraMode.Orbit, UnitCockpitMath.NextView(SurfaceCameraMode.Binoculars, true, true), "binoculars end outside");
        });

        TestRunner.Run("UnitCockpitMath: the head turns as far as the interiors are closed, and the wheel zooms on into the sight", () =>
        {
            float yaw = 350f, pitch = 10f;
            TestRunner.Assert(!UnitCockpitMath.Limit(ref yaw, ref pitch), "ten degrees left is no limit");
            TestRunner.AssertNear(-10f, yaw, 1e-3f, "a look is measured both ways from ahead");
            yaw = 200f;
            pitch = -60f;
            TestRunner.Assert(UnitCockpitMath.Limit(ref yaw, ref pitch), "a look over the shoulder and at the floor is held");
            TestRunner.AssertNear(-UnitCockpitMath.MaxYawDeg, yaw, 1e-3f, "the nearer shoulder");
            TestRunner.AssertNear(UnitCockpitMath.MinPitchDeg, pitch, 1e-3f, "the lowest look");

            TestRunner.AssertNear(UnitCockpitMath.PlainFovDeg, UnitCockpitMath.OpeningFov(0f), 1e-4f, "an unread setting");
            TestRunner.AssertNear(65f, UnitCockpitMath.OpeningFov(65f), 1e-4f, "the player's cockpit setting");
            TestRunner.AssertNear(UnitCockpitMath.MaxFovDeg, UnitCockpitMath.OpeningFov(100f), 1e-4f, "wider than an interior is made for");

            float fov = 60f;
            int rolls = 0;
            bool sight = false;
            while (!sight && rolls++ < 40) fov = UnitCockpitMath.ZoomedFov(fov, 1f, 0f, 0.02f, out sight);
            TestRunner.Assert(sight && rolls <= 8, $"the wheel reaches the sight in a few rolls ({rolls})");
            TestRunner.AssertNear(UnitCockpitMath.MinFovDeg, fov, 1e-3f, "from the narrowest view");
            for (int i = 0; i < 40; i++)
            {
                fov = UnitCockpitMath.ZoomedFov(fov, -1f, 0f, 0.02f, out sight);
                TestRunner.Assert(!sight, "rolling out never leaves the seat");
            }
            TestRunner.AssertNear(UnitCockpitMath.MaxFovDeg, fov, 1e-3f, "the widest view");
            for (int i = 0; i < 400; i++) fov = UnitCockpitMath.ZoomedFov(fov, 0f, 1f, 0.02f, out sight);
            TestRunner.Assert(!sight && fov <= UnitCockpitMath.MinFovDeg + 1e-3f, "a held zoom axis stops at the narrowest view");
        });

        TestRunner.Run("UnitCockpitMath: the controls in the cabin lean the way the player steers and aims", () =>
        {
            UnitCockpitMath.DriveStick(1f, -0.5f, out float ahead, out float right);
            TestRunner.Assert(ahead > 5f && right < -2f, "full throttle leans ahead, a left turn to the left");
            UnitCockpitMath.DriveStick(-9f, 9f, out float back, out right);
            TestRunner.AssertNear(-ahead, back, 1e-4f, "reverse leans back as far, and no input leans further");
            UnitCockpitMath.AimStick(30f, 20f, out ahead, out right);
            TestRunner.Assert(ahead < 0f && right > 0f, "looking up pulls the stick, looking right pushes it right");
            UnitCockpitMath.AimStick(0f, 0f, out ahead, out right);
            TestRunner.Assert(ahead == 0f && right == 0f, "a still look leaves it upright");
            TestRunner.Assert(UnitCockpitMath.GearLeverDeg(0.4f) > 0f && UnitCockpitMath.GearLeverDeg(-0.4f) < 0f && UnitCockpitMath.GearLeverDeg(0f) == 0f,
                "the lever stands ahead, back or upright");
        });

        TestRunner.Run("UnitMenu: entries follow what the unit can do, LEAVE sits at the bottom, sectors pick clockwise from the top", () =>
        {
            var items = new UnitMenuItem[UnitMenu.MaxItems];
            var truck = new UnitHudSnapshot();
            int n = UnitMenu.Build(truck, hasNextUnit: false, items);
            TestRunner.AssertEqual(4, n, "an unarmed truck alone: view, binoculars, night vision, leave");
            TestRunner.AssertEqual(UnitMenuItem.View, items[0], "view is at the top");
            TestRunner.AssertEqual(UnitMenuItem.Leave, items[2], "leave is opposite the top");

            var full = new UnitHudSnapshot { WeaponSlotCount = 3, CanDeploy = true, CanDeployCargo = true, HasOnboardRadar = true, CanLaunchDrone = true };
            full.FireControlMap.Supported = true;
            n = UnitMenu.Build(full, hasNextUnit: true, items);
            TestRunner.AssertEqual(UnitMenu.MaxItems, n, "a unit with everything fills the ring and no more");
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    TestRunner.Assert(items[i] != items[j], "no entry twice");
            TestRunner.AssertEqual(UnitMenuItem.Leave, items[5], "leave stays in the lower half");

            full.CanDive = true;
            n = UnitMenu.Build(full, hasNextUnit: true, items);
            TestRunner.Assert(n == UnitMenu.MaxItems && Array.IndexOf(items, UnitMenuItem.Dive) >= 0, "a submarine can dive and surface from the menu");

            TestRunner.AssertEqual(-1, UnitMenu.Pick(0.2f, 0.1f, 8, 0.35f), "a small nudge picks nothing");
            TestRunner.AssertEqual(0, UnitMenu.Pick(-0.05f, 1f, 8, 0.35f), "just left of the top is still the top");
            TestRunner.AssertEqual(2, UnitMenu.Pick(1f, 0f, 8, 0.35f), "right");
            TestRunner.AssertEqual(4, UnitMenu.Pick(0f, -1f, 8, 0.35f), "down");
            TestRunner.AssertEqual(6, UnitMenu.Pick(-1f, 0f, 8, 0.35f), "left");
            TestRunner.AssertEqual(-1, UnitMenu.Pick(1f, 1f, 0, 0.35f), "no entries, no pick");
        });

        TestRunner.Run("UnitCameraFraming: Scales cleanly across RK-6 IFV, MW-9 Zubr walker, QP-4 Karakurt spider, and 42 m Kolos cruiser", () =>
        {
            // 1. RK-6 IFV (7.3 x 3.0 x 2.9, ride 1.4)
            UnitCameraFraming.ComputeDimensions(SurfaceUnitKind.GroundVehicle, 4.0f, 7.3f, 3.0f, 2.9f,
                out float rkR, out float rkH, out float rkL);
            float rkDist = UnitCameraFraming.BaseOrbitDistance(SurfaceUnitKind.GroundVehicle, rkR);
            float rkPivot = UnitCameraFraming.BaseOrbitPivotHeight(SurfaceUnitKind.GroundVehicle, rkH, 1.4f, rkL);
            TestRunner.Assert(rkDist >= 9.5f && rkDist <= 12.5f, $"RK-6 orbit distance {rkDist:0.##}m");
            TestRunner.Assert(rkPivot >= 2.2f && rkPivot <= 2.8f, $"RK-6 pivot {rkPivot:0.##}m: about a metre over the 1.5 m roof");
            TestRunner.Assert(!UnitCameraFraming.SupportsBridgeView(SurfaceUnitKind.GroundVehicle, rkL, rkH), "IFV has no bridge view");
            TestRunner.Assert(UnitCameraFraming.ClearOfSea(-3f, 0f, 3f) == 1.15f && UnitCameraFraming.ClearOfSea(20f, 0f, 3f) == 20f, "over the waves with a ship");
            TestRunner.Assert(UnitCameraFraming.ClearOfSea(6f, 0f, -19.5f) == -2f && UnitCameraFraming.ClearOfSea(-15f, 0f, -19.5f) == -15f, "under them with a dived submarine");

            // 2. MW-9 Zubr biped walker (4.8 x 4.6 x 6.6, ride 3.20, maxRadius 4.29): view looks cleanly over casemate head
            UnitCameraFraming.ComputeDimensions(SurfaceUnitKind.GroundVehicle, 4.29f, 4.8f, 4.6f, 6.6f,
                out float mwR, out float mwH, out float mwL);
            float mwDist = UnitCameraFraming.BaseOrbitDistance(SurfaceUnitKind.GroundVehicle, mwR);
            float mwPivot = UnitCameraFraming.BaseOrbitPivotHeight(SurfaceUnitKind.GroundVehicle, mwH, 3.20f, mwL);
            float mwBino = UnitCameraFraming.BinocularsEyeOffset(SurfaceUnitKind.GroundVehicle, mwH, 3.20f);
            TestRunner.Assert(mwDist >= 11.5f && mwDist <= 15.0f, $"MW-9 orbit distance {mwDist:0.##}m frames 6.6 m walker");
            TestRunner.Assert(mwPivot >= 3.8f && mwPivot <= 4.5f, $"MW-9 pivot {mwPivot:0.##}m clears casemate roof 3.4 m above hip");
            TestRunner.Assert(mwBino > 3.4f && mwBino <= 6.0f, $"MW-9 binoculars {mwBino:0.##}m clears 6.6 m casemate roof");
            TestRunner.Assert(!UnitCameraFraming.SupportsBridgeView(SurfaceUnitKind.GroundVehicle, mwL, mwH), "MW-9 walker has no bridge view");

            // 3. QP-4 Karakurt agile 4-leg spider robot (5.0 x 5.2 x 2.62, ride 1.40, maxRadius 3.607): lean core, high predator knees
            UnitCameraFraming.ComputeDimensions(SurfaceUnitKind.GroundVehicle, 3.607f, 5.0f, 5.2f, 2.62f,
                out float qpR, out float qpH, out float qpL);
            float qpDist = UnitCameraFraming.BaseOrbitDistance(SurfaceUnitKind.GroundVehicle, qpR);
            float qpPivot = UnitCameraFraming.BaseOrbitPivotHeight(SurfaceUnitKind.GroundVehicle, qpH, 1.40f, qpL);
            float qpBino = UnitCameraFraming.BinocularsEyeOffset(SurfaceUnitKind.GroundVehicle, qpH, 1.40f);
            TestRunner.Assert(qpR >= 3.5f && qpR <= 3.8f, $"QP-4 framing radius {qpR:0.##}m reflects 5.2 m wide spider stance");
            TestRunner.Assert(qpDist >= 9.0f && qpDist <= 11.5f, $"QP-4 orbit distance {qpDist:0.##}m frames spider footprint");
            TestRunner.Assert(qpPivot >= 1.7f && qpPivot <= 2.4f, $"QP-4 pivot {qpPivot:0.##}m clears mast EO/IR 1.22 m above pelvis");
            TestRunner.Assert(qpBino > 1.22f && qpBino <= 3.8f, $"QP-4 binoculars {qpBino:0.##}m clears mast EO/IR crown");
            TestRunner.Assert(!UnitCameraFraming.SupportsBridgeView(SurfaceUnitKind.GroundVehicle, qpL, qpH), "QP-4 spider has no bridge view");

            // 4. Kolos 42 m x 18 m x 15 m land cruiser (ride 2.6), even if donor maxRadius were stale (~5 m!)
            UnitCameraFraming.ComputeDimensions(SurfaceUnitKind.GroundVehicle, 5.0f, 42f, 18f, 15f,
                out float kR, out float kH, out float kL);
            float kDist = UnitCameraFraming.BaseOrbitDistance(SurfaceUnitKind.GroundVehicle, kR);
            float kPivot = UnitCameraFraming.BaseOrbitPivotHeight(SurfaceUnitKind.GroundVehicle, kH, 2.6f, kL);
            float kCull = UnitCameraFraming.OpticCullRadius(SurfaceUnitKind.GroundVehicle, kR);
            TestRunner.Assert(kR >= 22.0f, $"Kolos framing radius {kR:0.##}m overrides stale donor maxRadius");
            TestRunner.Assert(kDist >= 56.0f && kDist <= 74.0f, $"Kolos orbit distance {kDist:0.##}m clears 42 m hull");
            TestRunner.Assert(kPivot >= 17.5f && kPivot <= 19f, $"Kolos pivot {kPivot:0.##}m: over the superstructure, so the bow is seen past");
            TestRunner.AssertNear(3.8f, kCull, 1e-4f, "Kolos uses wide optic cull radius");
            TestRunner.Assert(UnitCameraFraming.SupportsBridgeView(SurfaceUnitKind.GroundVehicle, kL, kH), "Kolos enables Bridge view");
        });

        TestRunner.Run("OrderFormation: vehicles sent to one spot park apart, abreast of the way they came", () =>
        {
            var taken = new System.Collections.Generic.List<(float X, float Z)>();
            for (int i = 0; i < 12; i++)
            {
                OrderFormation.FreeSlot(0f, 500f, taken, out float x, out float z);
                foreach (var other in taken)
                    TestRunner.Assert(MathF.Sqrt((x - other.X) * (x - other.X) + (z - other.Z) * (z - other.Z)) >= 12f, $"vehicle {i} crowds another at {x:0},{z:0}");
                taken.Add((x, z));
            }
            TestRunner.AssertEqual(0f, taken[0].X, "the first keeps the clicked point");
            TestRunner.AssertEqual(0f, taken[0].Z, "the first keeps the clicked point");
            for (int i = 1; i < 5; i++) TestRunner.Assert(MathF.Abs(taken[i].Z) < 0.01f, "the first row is abreast");
            TestRunner.Assert(taken[5].Z < -10f, "further rows wait behind, not beyond");
        });

        TestRunner.Run("UnitCameraFraming: among trees the near cut stops short of the ground", () =>
        {
            // A tank's outside view: 4.7 m up, 6° down, 50° lens, 16 m boom. The picture's foot meets the ground 8 m in.
            float near = UnitCameraFraming.WoodlandNearClip(16f, 4f, 4.7f, 6f, 25f);
            float footDepth = 4.7f * MathF.Cos(25f * MathF.PI / 180f) / MathF.Sin(31f * MathF.PI / 180f);
            TestRunner.Assert(near > 5f && near < footDepth, $"cuts foliage, keeps the ground (cut {near:0.0}, ground {footDepth:0.0})");
            TestRunner.Assert(UnitCameraFraming.WoodlandNearClip(16f, 4f, 0.6f, -12f, 25f) < 2.4f, "low and looking up: hardly any cut");
            TestRunner.AssertNear(9.6f, UnitCameraFraming.WoodlandNearClip(16f, 4f, 20f, -40f, 25f), 0.01f, "sky only: bound by the boom");
            TestRunner.AssertNear(3f, UnitCameraFraming.WoodlandNearClip(7f, 4f, 20f, -40f, 25f), 0.01f, "close camera: never into the vehicle");
        });

        TestRunner.Run("UnitCameraFraming: only the armoured train lies under the boom of its own outside view", () =>
        {
            foreach (GroundSpec spec in GroundSpecs.All)
                TestRunner.AssertEqual(spec == GroundSpecs.At86,
                    UnitCameraFraming.Trails(SurfaceUnitKind.GroundVehicle, spec.LengthM, spec.ComputeMaxRadius()), spec.UnitName);
            TestRunner.Assert(!UnitCameraFraming.Trails(SurfaceUnitKind.Ship, 330f, 60f), "a carrier is looked at from amidships");
        });

        TestRunner.Run("UnitCameraFraming: from the sight a grove is cut, a wall or the ground is not", () =>
        {
            float open = UnitCameraFraming.SightCutMetres * 2f;
            TestRunner.AssertNear(UnitCameraFraming.SightCutMetres, UnitCameraFraming.SightNearClip(open, open, 6f), 0.01f, "nothing solid near");
            TestRunner.AssertNear(7.2f, UnitCameraFraming.SightNearClip(8f, open, 6f), 0.01f, "a wall 8 m ahead stays");
            TestRunner.Assert(UnitCameraFraming.SightNearClip(open, 5f, 6f) < 5f, "the ground at the foot stays");
        });

        TestRunner.Run("UnitCameraFraming: a unit just taken over aims where its gun can follow", () =>
        {
            // A main battle tank (8 x 3.6 x 3, ride 1.2) on flat ground, its gun about 2.3 m up.
            UnitCameraFraming.ComputeDimensions(SurfaceUnitKind.GroundVehicle, 5f, 8f, 3.6f, 3f, out float r, out float h, out float l);
            float pivot = 1.2f + UnitCameraFraming.BaseOrbitPivotHeight(SurfaceUnitKind.GroundVehicle, h, 1.2f, l);
            float pitch = -UnitCameraFraming.DefaultOrbitPitchDeg(SurfaceUnitKind.GroundVehicle, r);
            float reach = pivot / MathF.Tan(pitch * Scalar.Deg2Rad);
            float depression = MathF.Atan(2.3f / reach) / Scalar.Deg2Rad;
            TestRunner.Assert(reach > 30f && depression < 5f, $"crosshair {reach:0}m out, gun {depression:0.#} deg down");
            TestRunner.AssertEqual(-12f, UnitCameraFraming.DefaultOrbitPitchDeg(SurfaceUnitKind.Ship, 60f), "ships keep their view");
        });

        TestRunner.Run("UnitCameraFraming: sight powers narrow the view like real optics; shots kick by momentum", () =>
        {
            TestRunner.AssertNear(60f, UnitCameraFraming.ZoomedFov(60f, 1f), 1e-3f, "1x is the plain view");
            TestRunner.AssertNear(32.2f, UnitCameraFraming.ZoomedFov(60f, 2f), 0.05f, "2x halves the tangent, not the angle");
            TestRunner.AssertNear(60f, UnitCameraFraming.ZoomedFov(60f, 0.5f), 1e-3f, "never wider than the plain view");

            float cannon = UnitCameraFraming.ShotKick(0.18f, 1100f), howitzer = UnitCameraFraming.ShotKick(45f, 800f);
            TestRunner.Assert(cannon > 0.05f && cannon < 0.15f, $"a 25 mm round only nudges the view ({cannon:0.###})");
            TestRunner.AssertNear(1f, howitzer, 1e-5f, "a 155 mm shell kicks it fully");
            TestRunner.AssertNear(0.05f, UnitCameraFraming.ShotKick(0f, 0f), 1e-5f, "every shot is felt a little");
        });

        TestRunner.Run("BallisticSolver: Kolos 155mm Railgun1 (2380 m/s, drag 0.025, 45 km) direct lead & indirect FC band", () =>
        {
            var env = new TurretEnvelope
            {
                MountOrigin = new Vec3(0f, 8f, 19.8f),
                MountForward = Vec3.Forward,
                MountUp = Vec3.Up,
                MinElevationDeg = -3f,
                MaxElevationDeg = 60f,
                MaxTraverseDeg = 120f,
                MinRangeMeters = 50f,
                MaxRangeMeters = 45000f,
            };

            // Mid-range moving target at 15 km
            Vec3 midTarget = new Vec3(1200f, 35f, 15000f);
            Vec3 midVel = new Vec3(18f, 0f, -6f);
            BallisticSolution midSol = BallisticSolver.Solve(
                env.MountOrigin, 2380f, midTarget, midVel, in env,
                gravity: BallisticSolver.DefaultGravity, dragCoef: 0.025f);
            TestRunner.AssertEqual(BallisticStatus.LeadSolution, midSol.Status, "15 km railgun moving target -> LeadSolution");
            TestRunner.Assert(midSol.WithinEnvelope, "15 km railgun within -3..+60 deg envelope");
            TestRunner.Assert(midSol.FlightTimeSeconds > 6f && midSol.FlightTimeSeconds < 10f, $"15 km railgun ToF {midSol.FlightTimeSeconds:0.##}s");
            Vec3 midExpected = midTarget + midVel * midSol.FlightTimeSeconds;
            Vec3 midHit = SimulateBulletSim3D(env.MountOrigin, midSol.AimDirection * 2380f, midExpected, BallisticSolver.DefaultGravity, 0.025f);
            float midErr = (midHit - midExpected).Length;
            TestRunner.Assert(midErr < 12f, $"15 km railgun dragged lead accuracy {midErr:0.##}m");

            // Extreme-range FC shot at 42 km (within 45 km maxRange): hypervelocity 2380 m/s shoots a flat ~2.9 deg arc
            Vec3 farTarget = new Vec3(0f, 50f, 42000f);
            BallisticSolution farSol = BallisticSolver.Solve(
                env.MountOrigin, 2380f, farTarget, Vec3.Zero, in env,
                gravity: BallisticSolver.DefaultGravity, dragCoef: 0.025f);
            TestRunner.AssertEqual(BallisticStatus.Ready, farSol.Status, "42 km railgun stationary -> Ready");
            TestRunner.Assert(farSol.WithinEnvelope, "42 km railgun within envelope");
            TestRunner.Assert(farSol.ElevationDeg > 2f && farSol.ElevationDeg < 15f, $"42 km railgun elev {farSol.ElevationDeg:0.##} deg");
            Vec3 farHit = SimulateBulletSim3D(env.MountOrigin, farSol.AimDirection * 2380f, farTarget, BallisticSolver.DefaultGravity, 0.025f);
            float farErr = (farHit - farTarget).Length;
            TestRunner.Assert(farErr < 40f, $"42 km railgun dragged accuracy {farErr:0.##}m");

            // Default low-angle FC map ring must NOT inflate MinRangeMeters to 45 km from high-arc sin(2*maxE)
            IndirectRangeBand lowBand = BallisticSolver.ComputeIndirectRangeBand(
                2380f, -3f, 60f, BallisticSolver.DefaultGravity, 50f, 45000f, preferHighArc: false);
            TestRunner.AssertNear(50f, lowBand.MinRangeMeters, 1f, "FC low-arc min range keeps 50 m weapon floor");
            TestRunner.AssertNear(45000f, lowBand.MaxRangeMeters, 1f, "FC map max range ring capped at weapon 45 km");
        });
    }

    private static void RunGroundDriveTests()
    {
        TestRunner.Run("GroundDriveMath: Burst [-0.5, +0.5] steering clamp, sign & -0.2*angVelY yaw damping", () =>
        {
            GroundDriveConfig tracked = GroundDriveConfig.TrackedDefault();
            var state = default(GroundDriveState);

            // Full right (+1) -> +0.5f, full left (-1) -> -0.5f at standstill on road
            GroundDriveOutput rightOut = GroundDriveMath.Step(
                ref state, tracked, 0f, 1f, false, false, 0f, 0f, 0f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(0.5f, rightOut.Steering, 1e-5f, "tracked full right steer = +0.5");
            TestRunner.Assert(rightOut.WantsStationaryReset, "steering at standstill requests stationary reset");

            GroundDriveOutput leftOut = GroundDriveMath.Step(
                ref state, tracked, 0f, -1f, false, false, 0f, 0f, 0f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(-0.5f, leftOut.Steering, 1e-5f, "tracked full left steer = -0.5");

            // Deadzone suppresses tiny stick noise
            GroundDriveOutput deadOut = GroundDriveMath.Step(
                ref state, tracked, 0.05f, 0.05f, false, false, 0f, 0f, 0f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(0f, deadOut.Steering, 1e-6f, "steer inside deadzone -> 0");

            // Exact -angularVelocityY * 0.2f yaw damping with neutral steer
            GroundDriveOutput dampPos = GroundDriveMath.Step(
                ref state, tracked, 0f, 0f, false, false, 0f, 5f, angularVelocityYRad: 1.5f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(-0.3f, dampPos.Steering, 1e-5f, "yaw damping for +1.5 rad/s = -0.3");

            GroundDriveOutput dampNeg = GroundDriveMath.Step(
                ref state, tracked, 0f, 0f, false, false, 0f, 5f, angularVelocityYRad: -1.25f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(0.25f, dampNeg.Steering, 1e-5f, "yaw damping for -1.25 rad/s = +0.25");

            // Combined steer + yaw damping
            GroundDriveOutput combined = GroundDriveMath.Step(
                ref state, tracked, 0f, 1f, false, false, 0f, 0f, angularVelocityYRad: 1.0f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(0.3f, combined.Steering, 1e-5f, "+0.5 steer - 1.0*0.2 damping = +0.3");

            // Extreme overdrive and counter-spin still hard-clamped to [-0.5, +0.5]
            GroundDriveOutput clampHi = GroundDriveMath.Step(
                ref state, tracked, 0f, 5f, false, false, 0f, 0f, angularVelocityYRad: -10f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(GroundDriveMath.MaxBurstSteering, clampHi.Steering, 1e-6f, "steering clamped at +0.5");

            GroundDriveOutput clampLo = GroundDriveMath.Step(
                ref state, tracked, 0f, -5f, false, false, 0f, 0f, angularVelocityYRad: 10f, onRoad: true, dt: 0.02f);
            TestRunner.AssertNear(-GroundDriveMath.MaxBurstSteering, clampLo.Steering, 1e-6f, "steering clamped at -0.5");
        });

        TestRunner.Run("GroundDriveMath: Tracked neutral pivot vs wheeled speed-attenuated & reverse steering", () =>
        {
            GroundDriveConfig tracked = GroundDriveConfig.TrackedDefault(65f, 45f);
            GroundDriveConfig wheeled = GroundDriveConfig.WheeledDefault(85f, 52f);
            var stTracked = default(GroundDriveState);
            var stWheeled = default(GroundDriveState);

            // Tracked neutral pivot at 0 m/s achieves full 0.5 authority; wheeled is floored at WheeledStandstillSteerFloor
            GroundDriveOutput trackedZero = GroundDriveMath.Step(
                ref stTracked, tracked, 0f, 1f, false, false, 0f, 0f, 0f, onRoad: true, dt: 0.02f);
            GroundDriveOutput wheeledZero = GroundDriveMath.Step(
                ref stWheeled, wheeled, 0f, 1f, false, false, 0f, 0f, 0f, onRoad: true, dt: 0.02f);

            TestRunner.AssertNear(0.5f, trackedZero.Steering, 1e-5f, "tracked neutral pivot gets full 0.5");
            float expectedWheeledStandstill = wheeled.LowSpeedSteerAuthority * wheeled.WheeledStandstillSteerFloor * GroundDriveMath.MaxBurstSteering;
            TestRunner.AssertNear(expectedWheeledStandstill, wheeledZero.Steering, 1e-5f, "wheeled standstill uses floor");
            TestRunner.Assert(trackedZero.Steering > wheeledZero.Steering * 2.5f, "tracked pivot markedly stronger than wheeled standstill");

            // Wheeled gains authority once rolling (3.5 m/s), then attenuates heavily at top road speed (~23.6 m/s)
            GroundDriveOutput wheeledLow = GroundDriveMath.Step(
                ref stWheeled, wheeled, 1f, 1f, false, false, 0f, 3.5f, 0f, onRoad: true, dt: 0.02f);
            GroundDriveOutput wheeledTop = GroundDriveMath.Step(
                ref stWheeled, wheeled, 1f, 1f, false, false, 0f, wheeledLow.EffectiveMaxSpeedMps, 0f, onRoad: true, dt: 0.02f);

            TestRunner.Assert(wheeledLow.Steering > wheeledZero.Steering * 2.5f, "wheeled rolling steer > standstill");
            float expectedWheeledTop = wheeled.HighSpeedSteerAuthority * GroundDriveMath.MaxBurstSteering;
            TestRunner.AssertNear(expectedWheeledTop, wheeledTop.Steering, 1e-4f, "wheeled top-speed steer attenuated");
            TestRunner.Assert(wheeledTop.Steering < wheeledLow.Steering * 0.45f, "high-speed steer strongly attenuated vs low speed");

            // Off-road lowers max speed and grip scale
            GroundDriveOutput wheeledOffRoad = GroundDriveMath.Step(
                ref stWheeled, wheeled, 1f, 1f, false, false, 0f, wheeled.TopSpeedOffRoadKmh * GroundDriveMath.KmhToMps, 0f, onRoad: false, dt: 0.02f);
            TestRunner.Assert(wheeledOffRoad.EffectiveMaxSpeedMps < wheeledLow.EffectiveMaxSpeedMps, "off-road max speed < on-road");
            TestRunner.AssertNear(expectedWheeledTop * wheeled.OffRoadGripScale, wheeledOffRoad.Steering, 1e-4f, "off-road grip scales steering");

            // Reverse steering inversion: wheeled inverts when reversing < -0.5 m/s, tracked does not
            GroundDriveOutput wheeledRev = GroundDriveMath.Step(
                ref stWheeled, wheeled, -1f, 1f, false, false, 0f, -3.5f, 0f, onRoad: true, dt: 0.02f);
            GroundDriveOutput trackedRev = GroundDriveMath.Step(
                ref stTracked, tracked, -1f, 1f, false, false, 0f, -3.5f, 0f, onRoad: true, dt: 0.02f);
            TestRunner.Assert(wheeledRev.Steering < 0f, "wheeled inverts steering when reversing");
            TestRunner.Assert(trackedRev.Steering > 0f, "tracked keeps steering sign when reversing");

            // The armoured train limits its own curves: a second limit here would have a player turn wider than the AI.
            GroundDriveConfig rail = GroundDriveConfig.RailDefault(65f, 45f);
            var stRail = default(GroundDriveState);
            foreach (float speed in new[] { 0f, 4f, 12f, 18f })
                foreach (bool onRoad in new[] { true, false })
                {
                    GroundDriveOutput railOut = GroundDriveMath.Step(ref stRail, rail, 1f, 1f, false, false, 0f, speed, 0f, onRoad, dt: 0.02f);
                    TestRunner.AssertNear(GroundDriveMath.MaxBurstSteering, railOut.Steering, 1e-5f, $"the train gets the whole wheel at {speed} m/s");
                }
            TestRunner.Assert(rail.ReverseSpeedFactor < wheeled.ReverseSpeedFactor, "a train backs up slower than a truck");
        });

        TestRunner.Run("GroundDriveMath: Zero-cross brake-before-reverse & speed governor", () =>
        {
            GroundDriveConfig cfg = GroundDriveConfig.TrackedDefault(65f, 45f);
            var state = default(GroundDriveState);

            // Build up positive forward throttle
            GroundDriveOutput fwd = default;
            for (int i = 0; i < 30; i++)
                fwd = GroundDriveMath.Step(ref state, cfg, 1f, 0f, false, false, 0f, 8f, 0f, true, 0.02f);
            TestRunner.AssertNear(1f, fwd.Throttle, 1e-4f, "ramped to full forward throttle");
            TestRunner.AssertNear(0f, fwd.Brake, 1e-4f, "brake released at full throttle");

            // Press reverse while moving forward at 8 m/s (> 0.8 m/s): must brake first, never negative throttle
            GroundDriveOutput braking = default;
            for (int i = 0; i < 20; i++)
            {
                braking = GroundDriveMath.Step(ref state, cfg, -1f, 0f, false, false, 0f, 5f, 0f, true, 0.02f);
                TestRunner.Assert(braking.BrakingToReverse, "BrakingToReverse stays active while rolling forward");
                TestRunner.Assert(braking.Throttle >= 0f, "never commands reverse throttle while braking to stop");
            }
            TestRunner.AssertNear(0f, braking.Throttle, 1e-4f, "throttle reaches 0 during brake-before-reverse");
            TestRunner.AssertNear(1f, braking.Brake, 1e-4f, "full brake applied during brake-before-reverse");

            // Once slowed below ZeroCrossStopSpeedMps (0.2 m/s), reverse engages cleanly
            GroundDriveOutput rev = default;
            for (int i = 0; i < 25; i++)
                rev = GroundDriveMath.Step(ref state, cfg, -1f, 0f, false, false, 0f, 0.2f, 0f, true, 0.02f);
            TestRunner.Assert(!rev.BrakingToReverse, "BrakingToReverse clears below stop speed");
            TestRunner.Assert(rev.Throttle < -0.5f, "reverse throttle engages below stop speed");
            TestRunner.Assert(rev.Brake < 0.5f, "brake releases as reverse throttle ramps");

            // Symmetric check: pressing forward while rolling backwards at -4 m/s brakes first
            GroundDriveOutput revToFwd = GroundDriveMath.Step(ref state, cfg, 1f, 0f, false, false, 0f, -4f, 0f, true, 0.05f);
            TestRunner.Assert(revToFwd.BrakingToReverse, "forward input while reversing brakes first");
            TestRunner.Assert(revToFwd.Brake > rev.Brake, "brake rises while braking from reverse");

            // Forward top-speed governor tapers throttle above maxSpeedMps
            state.Reset();
            float overSpeed = fwd.EffectiveMaxSpeedMps * 1.25f;
            GroundDriveOutput governed = default;
            for (int i = 0; i < 30; i++)
                governed = GroundDriveMath.Step(ref state, cfg, 1f, 0f, false, false, 0f, overSpeed, 0f, true, 0.05f);
            TestRunner.AssertNear(0f, governed.Throttle, 1e-4f, "speed governor cuts throttle well above top speed");
        });

        TestRunner.Run("GroundDriveMath: throttle let go rolls out, part throttle never brakes", () =>
        {
            GroundDriveConfig cfg = GroundDriveConfig.TrackedDefault(65f, 45f);
            var state = default(GroundDriveState);
            GroundDriveOutput o = default;
            for (int i = 0; i < 30; i++)
                o = GroundDriveMath.Step(ref state, cfg, 0.5f, 0f, false, false, 0f, 6f, 0f, true, 0.02f);
            TestRunner.AssertNear(0f, o.Brake, 1e-5f, "half throttle drives without dragging the brake");

            for (int i = 0; i < 50; i++)
                o = GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, 0f, 10f, 0f, true, 0.02f);
            TestRunner.Assert(o.Brake > 0f && o.Brake <= GroundDriveMath.CoastBrakeRate + 1e-4f, $"a second after letting go it still rolls (brake {o.Brake:0.###})");

            for (int i = 0; i < 10; i++)
                o = GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, 0f, 1f, 0f, true, 0.02f);
            TestRunner.AssertNear(1f, o.Brake, 1e-4f, "near a stop the brake holds it, also on a slope");
        });

        TestRunner.Run("GroundDriveMath: the game's own brake rule changes nothing, and the push stays as asked", () =>
        {
            foreach (float throttle in new[] { -0.65f, 0f, 0.3f, 1f })
            foreach (float brake in new[] { 0f, 0.04f, 0.6f })
            foreach (float speed in new[] { -6f, 0f, 3f, 18f })
            {
                (float t, float a) = GroundDriveMath.JobPedals(throttle, brake, speed, 1.5f);
                TestRunner.AssertNear(brake, 1f - MathF.Abs(t), 1e-5f, "1 - |throttle| is the brake asked for");
                TestRunner.AssertNear(Push(throttle, 1.5f, speed), Push(t, a, speed), 1e-3f, $"push at throttle {throttle}, brake {brake}, {speed} m/s");
            }
            TestRunner.AssertNear(0f, GroundDriveMath.JobPedals(0f, 1f, 0f, 1.5f).Throttle, 0f, "full brake leaves the throttle shut, or it never parks");

            // GroundVehicleJob_Math1 and Math2: engineOutput and what is made of it.
            static float Push(float t, float a, float speed) =>
                Math.Clamp(t * a * 40f / MathF.Max(MathF.Abs(speed), 1f), -a * 5f, a * 5f);
        });

        TestRunner.Run("GroundDriveMath: Cruise control latch, step up/down & handbrake/reverse cancel", () =>
        {
            GroundDriveConfig cfg = GroundDriveConfig.WheeledDefault(85f, 52f);
            var state = default(GroundDriveState);

            // Latch cruise while holding 0.6 throttle
            GroundDriveOutput latched = GroundDriveMath.Step(
                ref state, cfg, 0.6f, 0f, handbrake: false, cruiseTogglePressed: true, cruiseStepDelta: 0f,
                forwardSpeedMps: 10f, angularVelocityYRad: 0f, onRoad: true, dt: 0.05f);
            TestRunner.Assert(latched.CruiseActive, "cruise latched active");
            TestRunner.AssertNear(0.6f, state.CruiseThrottle, 1e-5f, "cruise latched current throttle");

            // Release manual throttle: cruise maintains 0.6
            GroundDriveOutput cruising = default;
            for (int i = 0; i < 15; i++)
                cruising = GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, 0f, 10f, 0f, true, 0.05f);
            TestRunner.Assert(cruising.CruiseActive, "cruise persists with zero manual throttle");
            TestRunner.AssertNear(0.6f, cruising.Throttle, 1e-4f, "throttle tracks latched cruise");

            // Step cruise up and clamp at 1.0
            GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, cruiseStepDelta: 0.25f, 10f, 0f, true, 0.02f);
            TestRunner.AssertNear(0.85f, state.CruiseThrottle, 1e-5f, "cruise step up to 0.85");
            GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, cruiseStepDelta: 0.5f, 10f, 0f, true, 0.02f);
            TestRunner.AssertNear(1.0f, state.CruiseThrottle, 1e-5f, "cruise step up clamped at 1.0");

            // Step cruise down and clamp at 0.2
            GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, false, cruiseStepDelta: -0.95f, 10f, 0f, true, 0.02f);
            TestRunner.AssertNear(0.2f, state.CruiseThrottle, 1e-5f, "cruise step down clamped at 0.2");

            // Handbrake cancels cruise and commands full brake
            GroundDriveOutput braked = default;
            for (int i = 0; i < 10; i++)
                braked = GroundDriveMath.Step(ref state, cfg, 0f, 0f, handbrake: true, false, 0f, 8f, 0f, true, 0.05f);
            TestRunner.Assert(!braked.CruiseActive, "handbrake cancels cruise");
            TestRunner.AssertNear(0f, state.CruiseThrottle, 1e-6f, "handbrake resets CruiseThrottle");
            TestRunner.AssertNear(0f, braked.Throttle, 1e-4f, "handbrake zeroes throttle");
            TestRunner.AssertNear(1f, braked.Brake, 1e-4f, "handbrake applies full brake");

            // Latch from coasting (no throttle held -> uses speed/maxSpeed clamped to [0.35, 1]), then cancel via reverse
            GroundDriveMath.Step(ref state, cfg, 0f, 0f, false, cruiseTogglePressed: true, 0f, 1f, 0f, true, 0.02f);
            TestRunner.Assert(state.CruiseActive, "cruise latches while coasting");
            TestRunner.AssertNear(0.35f, state.CruiseThrottle, 1e-5f, "coasting cruise floors at 0.35");

            GroundDriveOutput revCancel = GroundDriveMath.Step(ref state, cfg, -0.5f, 0f, false, false, 0f, 5f, 0f, true, 0.02f);
            TestRunner.Assert(!revCancel.CruiseActive, "reverse input cancels cruise");
        });

        TestRunner.Run("GroundDriveMath: Overturned vehicle detection & smooth righting torque", () =>
        {
            float overturnedSec = 0f;

            // Upright -> not overturned, zero torque
            GroundRightingOutput upright = GroundDriveMath.EvaluateRighting(
                Vec3.Up, Vec3.Forward, Vec3.Zero, 0.1f, ref overturnedSec);
            TestRunner.Assert(!upright.IsOverturned, "upright not overturned");
            TestRunner.Assert(!upright.ShouldApplyRighting, "upright no righting");
            TestRunner.AssertEqual(Vec3.Zero, upright.TorqueWorld, "upright zero torque");

            // Rolled 90 deg onto right side (vehicleUp = +X) -> waits until delaySeconds (1.8s)
            GroundRightingOutput early = default;
            for (int i = 0; i < 8; i++) // 1.6s < 1.8s
            {
                early = GroundDriveMath.EvaluateRighting(
                    Vec3.Right, Vec3.Forward, Vec3.Zero, 0.2f, ref overturnedSec);
                TestRunner.Assert(early.IsOverturned, "90 deg roll detected as overturned");
                TestRunner.Assert(!early.ShouldApplyRighting, "does not right before delay threshold");
                TestRunner.AssertEqual(Vec3.Zero, early.TorqueWorld, "zero torque during delay");
            }

            // Cross 1.8s delay -> applies smooth righting torque along Cross(Right, Up) == +Forward
            GroundRightingOutput righting = GroundDriveMath.EvaluateRighting(
                Vec3.Right, Vec3.Forward, Vec3.Zero, 0.25f, ref overturnedSec);
            TestRunner.Assert(righting.IsOverturned && righting.ShouldApplyRighting, "righting engages after delay");
            TestRunner.AssertNear(0f, righting.TorqueWorld.X, 1e-5f, "torque X = 0 for +X up");
            TestRunner.AssertNear(0f, righting.TorqueWorld.Y, 1e-5f, "torque Y = 0 for +X up");
            TestRunner.Assert(righting.TorqueWorld.Z > 0.5f && righting.TorqueWorld.Z <= 1.6f + 1e-5f,
                "righting torque rolls around +Z and respects maxTorque clamp");

            // Angular velocity damping reduces righting torque when already spinning upright
            GroundRightingOutput damped = GroundDriveMath.EvaluateRighting(
                Vec3.Right, Vec3.Forward, new Vec3(0f, 0f, 5.0f), 0.1f, ref overturnedSec);
            TestRunner.Assert(damped.TorqueWorld.Z < righting.TorqueWorld.Z, "angular velocity damping reduces righting torque");

            // Completely upside down (vehicleUp = -Up): avoids Cross singularity by rolling around hull forward axis
            Vec3 hullFwd = new Vec3(1f, 0f, 0f);
            GroundRightingOutput inverted = GroundDriveMath.EvaluateRighting(
                -Vec3.Up, hullFwd, Vec3.Zero, 0.1f, ref overturnedSec);
            TestRunner.Assert(inverted.ShouldApplyRighting, "fully inverted applies righting");
            TestRunner.AssertFinite(inverted.TorqueWorld.X, "inverted torque X finite");
            TestRunner.AssertNear(1.6f, inverted.TorqueWorld.X, 1e-4f, "inverted rolls around hull forward axis at maxTorque");
            TestRunner.AssertNear(0f, inverted.TorqueWorld.Y, 1e-5f, "inverted torque Y = 0");
            TestRunner.AssertNear(0f, inverted.TorqueWorld.Z, 1e-5f, "inverted torque Z = 0");

            // Returning upright decays overturned timer toward zero
            float beforeDecay = overturnedSec;
            GroundRightingOutput recovered = GroundDriveMath.EvaluateRighting(
                Vec3.Up, Vec3.Forward, Vec3.Zero, 0.2f, ref overturnedSec);
            TestRunner.Assert(!recovered.IsOverturned, "recovered upright");
            TestRunner.Assert(overturnedSec < beforeDecay, "overturned timer decays after recovery");

            // Degenerate zero vehicleUp vector handled safely
            GroundRightingOutput degenerate = GroundDriveMath.EvaluateRighting(
                Vec3.Zero, Vec3.Forward, Vec3.Zero, 0.1f, ref overturnedSec);
            TestRunner.Assert(!degenerate.IsOverturned && !degenerate.ShouldApplyRighting, "zero up vector ignored");
        });
    }

    private static void RunShipHelmTests()
    {
        TestRunner.Run("ShipHelmMath: CRITICAL 0.35 inverted stern-thrust sign & VisualRudderNormalized convention", () =>
        {
            // Direct converter contract
            TestRunner.AssertNear(-1f, ShipHelmMath.ToShipInputsSteering(1f, 1f), 1e-6f, "starboard +1 -> ShipInputs.steering -1");
            TestRunner.AssertNear(1f, ShipHelmMath.ToShipInputsSteering(-1f, 1f), 1e-6f, "port -1 -> ShipInputs.steering +1");
            TestRunner.AssertNear(0f, ShipHelmMath.ToShipInputsSteering(0f, 1f), 1e-6f, "neutral -> 0");
            TestRunner.AssertNear(-0.1f, ShipHelmMath.ToShipInputsSteering(1f, 0.1f), 1e-6f, "starboard clamped to -0.1");
            TestRunner.AssertNear(0.1f, ShipHelmMath.ToShipInputsSteering(-1f, 0.1f), 1e-6f, "port clamped to +0.1");

            // Full Step(): starboard player input (+1) -> NEGATIVE ShipInputsSteering, POSITIVE VisualRudderNormalized
            ShipHelmConfig cfg = ShipHelmConfig.Default();
            var state = default(ShipHelmState);
            state.Reset(90f, TelegraphOrder.AllStop);

            ShipHelmOutput stbd = default;
            for (int i = 0; i < 20; i++)
            {
                stbd = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 1f,
                    forwardSpeedMps: 10f, currentHeadingDeg: 90f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            }
            TestRunner.AssertNear(1f, stbd.VisualRudderNormalized, 1e-5f, "starboard visual rudder = +1");
            TestRunner.AssertNear(-1f, stbd.ShipInputsSteering, 1e-5f, "starboard ShipInputs.steering = -1");
            TestRunner.Assert(!stbd.RudderLimitedByFlightOps, "full steer rate not flight-ops limited");

            // Port player input (-1) -> POSITIVE ShipInputsSteering, NEGATIVE VisualRudderNormalized
            ShipHelmOutput port = default;
            for (int i = 0; i < 40; i++)
            {
                port = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: -1f,
                    forwardSpeedMps: 10f, currentHeadingDeg: 90f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            }
            TestRunner.AssertNear(-1f, port.VisualRudderNormalized, 1e-5f, "port visual rudder = -1");
            TestRunner.AssertNear(1f, port.ShipInputsSteering, 1e-5f, "port ShipInputs.steering = +1");
        });

        TestRunner.Run("ShipHelmMath: Carrier AllowedSteerRate (0.1) clamping with zero integral windup", () =>
        {
            ShipHelmConfig cfg = ShipHelmConfig.Default();
            var state = default(ShipHelmState);
            state.Reset(0f, TelegraphOrder.Half);

            // Command hard starboard during carrier flight ops (AllowedSteerRate = 0.1)
            ShipHelmOutput limited = default;
            for (int i = 0; i < 20; i++)
            {
                limited = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 1f,
                    forwardSpeedMps: 12f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 0.1f, dt: 0.05f);
                TestRunner.Assert(MathF.Abs(limited.ShipInputsSteering) <= 0.1f + 1e-6f, "ShipInputsSteering clamped to 0.1");
                TestRunner.Assert(MathF.Abs(limited.VisualRudderNormalized) <= 0.1f + 1e-6f, "VisualRudder clamped to 0.1");
                TestRunner.Assert(limited.RudderLimitedByFlightOps, "flags flight-ops steering restriction");
            }
            TestRunner.AssertNear(0.1f, limited.VisualRudderNormalized, 1e-5f, "visual rudder saturates cleanly at +0.1");
            TestRunner.AssertNear(-0.1f, limited.ShipInputsSteering, 1e-5f, "ShipInputsSteering saturates cleanly at -0.1");

            // Engage heading-hold at 0 deg, then hold a persistent 25-deg heading error for 5 seconds at AllowedSteerRate=0.1
            ShipHelmOutput latched = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                forwardSpeedMps: 12f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 0.1f, dt: 0.05f);
            TestRunner.Assert(latched.HeadingHoldActive, "heading hold latches at 0 deg");

            for (int i = 0; i < 100; i++) // 5 seconds saturated under large error
            {
                ShipHelmOutput sat = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                    forwardSpeedMps: 12f, currentHeadingDeg: 335f, yawRateDegPerSec: 0f, allowedSteerRate: 0.1f, dt: 0.05f);
                TestRunner.AssertNear(-0.1f, sat.ShipInputsSteering, 1e-5f, "heading hold clamped to -0.1 under flight ops");
            }

            // Now ship returns on-heading (0 deg, 0 yaw rate) and flight ops end (AllowedSteerRate = 1.0):
            // Pure PD must have ZERO integral windup -> rudder decays monotonically straight to 0 (never surges past 0.1!)
            float prevAbsRudder = MathF.Abs(state.SmoothedRudder);
            for (int i = 0; i < 10; i++)
            {
                ShipHelmOutput restored = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                    forwardSpeedMps: 12f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 1.0f, dt: 0.02f);
                float absRudder = MathF.Abs(restored.VisualRudderNormalized);
                TestRunner.Assert(absRudder <= prevAbsRudder + 1e-6f, "zero integral windup: rudder never spikes after limit lifts");
                prevAbsRudder = absRudder;
            }
            TestRunner.AssertNear(0f, state.SmoothedRudder, 1e-5f, "rudder settles smoothly to 0");

            // Dropping AllowedSteerRate from 1.0 -> 0.1 immediately clamps existing SmoothedRudder
            state.SmoothedRudder = 0.85f;
            ShipHelmOutput clampedDrop = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 1f,
                forwardSpeedMps: 12f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 0.1f, dt: 0.02f);
            TestRunner.AssertNear(0.1f, clampedDrop.VisualRudderNormalized, 1e-6f, "immediate clamp when AllowedSteerRate drops");
            TestRunner.AssertNear(-0.1f, clampedDrop.ShipInputsSteering, 1e-6f, "immediate inverted steering clamp");
        });

        TestRunner.Run("ShipHelmMath: Sticky telegraph, 0% All-Stop detent pause & W+S emergency All-Stop", () =>
        {
            ShipHelmConfig cfg = ShipHelmConfig.Default();
            var state = default(ShipHelmState);
            state.Reset(0f, TelegraphOrder.AllStop);

            // Hold W from AllStop -> fresh press enters DeadSlow, then repeat steps Slow -> Half -> Full -> Flank
            ShipHelmOutput s1 = ShipHelmMath.Step(ref state, cfg, 1f, false, 0f, 0f, 0f, 0f, 1f, 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.DeadSlow, s1.Telegraph, "first W press -> DeadSlow");
            TestRunner.AssertNear(0.15f, s1.ShipInputsThrottle, 1e-5f, "DeadSlow throttle = 0.15");

            ShipHelmOutput s2 = ShipHelmMath.Step(ref state, cfg, 1f, false, 0f, 2f, 0f, 0f, 1f, 0.20f);
            TestRunner.AssertEqual(TelegraphOrder.DeadSlow, s2.Telegraph, "still DeadSlow before repeat interval");

            ShipHelmOutput s3 = ShipHelmMath.Step(ref state, cfg, 1f, false, 0f, 2f, 0f, 0f, 1f, 0.10f);
            TestRunner.AssertEqual(TelegraphOrder.Slow, s3.Telegraph, "repeat interval advances to Slow");
            TestRunner.AssertNear(0.33f, s3.ShipInputsThrottle, 1e-5f, "Slow throttle = 0.33");

            // Release W, then hold S continuously from Slow Ahead: must step DeadSlow -> AllStop and STOP at 0% detent!
            ShipHelmMath.Step(ref state, cfg, 0f, false, 0f, 5f, 0f, 0f, 1f, 0.05f);

            ShipHelmOutput down1 = ShipHelmMath.Step(ref state, cfg, -1f, false, 0f, 5f, 0f, 0f, 1f, 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.DeadSlow, down1.Telegraph, "fresh S steps Slow -> DeadSlow");
            TestRunner.Assert(!down1.DetentLocked, "not detent-locked at DeadSlow");

            ShipHelmOutput down2 = ShipHelmMath.Step(ref state, cfg, -1f, false, 0f, 5f, 0f, 0f, 1f, 0.25f);
            TestRunner.AssertEqual(TelegraphOrder.DeadSlow, down2.Telegraph, "still DeadSlow before repeat completes");

            ShipHelmOutput hitDetent = ShipHelmMath.Step(ref state, cfg, -1f, false, 0f, 5f, 0f, 0f, 1f, 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.AllStop, hitDetent.Telegraph, "repeat reaches AllStop");
            TestRunner.AssertNear(0f, hitDetent.ShipInputsThrottle, 1e-6f, "AllStop throttle = 0");
            TestRunner.Assert(hitDetent.DetentLocked, "AllStop engages 0% detent lock");

            // Continuing to hold S for 2 full seconds MUST NOT cross into HalfAstern
            for (int i = 0; i < 20; i++)
            {
                ShipHelmOutput heldAtDetent = ShipHelmMath.Step(ref state, cfg, -1f, false, 0f, 3f, 0f, 0f, 1f, 0.10f);
                TestRunner.AssertEqual(TelegraphOrder.AllStop, heldAtDetent.Telegraph, "held S stays paused at AllStop detent");
                TestRunner.Assert(heldAtDetent.DetentLocked, "detent remains locked while S held");
            }

            // Release S -> clears detent; re-press S -> crosses cleanly into HalfAstern then FullAstern
            ShipHelmOutput released = ShipHelmMath.Step(ref state, cfg, 0f, false, 0f, 2f, 0f, 0f, 1f, 0.05f);
            TestRunner.Assert(!released.DetentLocked, "releasing S unlocks detent");

            ShipHelmOutput astern1 = ShipHelmMath.Step(ref state, cfg, -1f, false, 0f, 2f, 0f, 0f, 1f, 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.HalfAstern, astern1.Telegraph, "re-pressing S enters HalfAstern");
            TestRunner.AssertNear(-0.50f, astern1.ShipInputsThrottle, 1e-5f, "HalfAstern throttle = -0.50");

            // Symmetric detent check: holding W from HalfAstern stops at AllStop until released
            ShipHelmMath.Step(ref state, cfg, 0f, false, 0f, -2f, 0f, 0f, 1f, 0.05f);
            ShipHelmOutput upToStop = ShipHelmMath.Step(ref state, cfg, 1f, false, 0f, -2f, 0f, 0f, 1f, 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.AllStop, upToStop.Telegraph, "W from HalfAstern hits AllStop");
            TestRunner.Assert(upToStop.DetentLocked, "detent locks coming up from Astern too");
            for (int i = 0; i < 10; i++)
            {
                ShipHelmOutput stuckStop = ShipHelmMath.Step(ref state, cfg, 1f, false, 0f, -1f, 0f, 0f, 1f, 0.10f);
                TestRunner.AssertEqual(TelegraphOrder.AllStop, stuckStop.Telegraph, "held W stays at AllStop detent");
            }

            // W+S Emergency All-Stop: commands counter-thrust opposite forward speed until |speed| <= AutoStopThresholdMps
            state.Reset(0f, TelegraphOrder.Flank);
            ShipHelmOutput eStopFast = ShipHelmMath.Step(ref state, cfg, 0f, bothThrottleKeysHeld: true, 0f,
                forwardSpeedMps: 12f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.AssertEqual(TelegraphOrder.AllStop, eStopFast.Telegraph, "W+S drops telegraph to AllStop");
            TestRunner.Assert(eStopFast.AutoStopActive, "W+S activates AutoStop");
            TestRunner.AssertNear(-1f, eStopFast.ShipInputsThrottle, 1e-5f, "W+S applies full astern counter-thrust at 12 m/s");

            ShipHelmOutput eStopSlow = ShipHelmMath.Step(ref state, cfg, 0f, bothThrottleKeysHeld: false, 0f,
                forwardSpeedMps: 1.0f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.Assert(eStopSlow.AutoStopActive, "AutoStop persists while speed > 0.15 m/s");
            TestRunner.AssertNear(-0.45f, eStopSlow.ShipInputsThrottle, 1e-5f, "proportional counter-thrust at 1 m/s");

            ShipHelmOutput eStopDone = ShipHelmMath.Step(ref state, cfg, 0f, bothThrottleKeysHeld: false, 0f,
                forwardSpeedMps: 0.10f, currentHeadingDeg: 0f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.Assert(!eStopDone.AutoStopActive, "AutoStop releases once speed <= threshold");
            TestRunner.AssertNear(0f, eStopDone.ShipInputsThrottle, 1e-6f, "throttle returns to 0 after stopping");

            // Labels & NearestTelegraph sanity
            TestRunner.AssertEqual("FLANK", ShipHelmMath.TelegraphLabel(TelegraphOrder.Flank), "Flank label");
            TestRunner.AssertEqual(TelegraphOrder.Half, ShipHelmMath.NearestTelegraph(0.56f), "NearestTelegraph(0.56) -> Half");
        });

        TestRunner.Run("ShipHelmMath: PD heading-hold settle, drift resistance across 360/0 wrap & manual disengage", () =>
        {
            ShipHelmConfig cfg = ShipHelmConfig.Default();
            var state = default(ShipHelmState);
            state.Reset(358f, TelegraphOrder.Half);

            // Manual steering disengages heading hold
            ShipHelmOutput manual = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 1f,
                forwardSpeedMps: 10f, currentHeadingDeg: 358f, yawRateDegPerSec: 8f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.Assert(!manual.HeadingHoldActive, "manual input keeps heading hold disengaged");

            // Release stick while yaw rate is still high (8 deg/s > 3 deg/s): does NOT latch yet, damps turn instead
            ShipHelmOutput settling = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                forwardSpeedMps: 10f, currentHeadingDeg: 359f, yawRateDegPerSec: 8f, allowedSteerRate: 1f, dt: 0.10f);
            TestRunner.Assert(!settling.HeadingHoldActive, "waits while yaw rate > latch threshold");
            TestRunner.Assert(settling.VisualRudderNormalized < manual.VisualRudderNormalized, "damps residual starboard yaw rate");

            // Once yaw rate damps below 3 deg/s (say 1.5 deg/s at heading 359 deg), heading-hold latches to 359 deg
            ShipHelmOutput latched = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                forwardSpeedMps: 10f, currentHeadingDeg: 359f, yawRateDegPerSec: 1.5f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.Assert(latched.HeadingHoldActive, "heading hold latches once yaw rate damps");
            TestRunner.AssertNear(359f, latched.HeadingHoldTargetDeg, 1e-4f, "captured target heading = 359 deg");

            // Drift starboard across 360->0 wrap to 9 deg (err = -10 deg -> must turn PORT: visual < 0, ShipInputsSteering > 0)
            ShipHelmOutput resistStbdDrift = default;
            for (int i = 0; i < 20; i++)
            {
                resistStbdDrift = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                    forwardSpeedMps: 10f, currentHeadingDeg: 9f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            }
            TestRunner.Assert(resistStbdDrift.HeadingHoldActive, "heading hold remains active");
            TestRunner.Assert(resistStbdDrift.VisualRudderNormalized < -0.3f, "drifted starboard -> port visual rudder (<0)");
            TestRunner.Assert(resistStbdDrift.ShipInputsSteering > 0.3f, "drifted starboard -> positive ShipInputsSteering (>0)");

            // Drift port to 349 deg (err = +10 deg -> must turn STARBOARD: visual > 0, ShipInputsSteering < 0)
            ShipHelmOutput resistPortDrift = default;
            for (int i = 0; i < 30; i++)
            {
                resistPortDrift = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: 0f,
                    forwardSpeedMps: 10f, currentHeadingDeg: 349f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            }
            TestRunner.Assert(resistPortDrift.VisualRudderNormalized > 0.3f, "drifted port -> starboard visual rudder (>0)");
            TestRunner.Assert(resistPortDrift.ShipInputsSteering < -0.3f, "drifted port -> negative ShipInputsSteering (<0)");

            // Any manual rudder input cleanly disengages heading hold
            ShipHelmOutput disengaged = ShipHelmMath.Step(ref state, cfg, 0f, false, steerInput: -0.5f,
                forwardSpeedMps: 10f, currentHeadingDeg: 359f, yawRateDegPerSec: 0f, allowedSteerRate: 1f, dt: 0.05f);
            TestRunner.Assert(!disengaged.HeadingHoldActive, "manual rudder disengages heading hold");
        });
    }

    private static void RunBallisticSolverTests()
    {
        TestRunner.Run("BallisticSolver: Vacuum & BulletSim quadratic-drag solutions hit target within tight tolerance", () =>
        {
            TurretEnvelope env = TurretEnvelope.Unrestricted(maxRangeMeters: 25000f);
            Vec3 muzzle = new Vec3(0f, 10f, 0f);
            Vec3 target = new Vec3(600f, 140f, 2400f);
            float v0 = 850f;
            float g = BallisticSolver.DefaultGravity;

            // 1. Vacuum stationary shot
            BallisticSolution vac = BallisticSolver.Solve(muzzle, v0, target, Vec3.Zero, env, gravity: g, dragCoef: 0f);
            TestRunner.AssertEqual(BallisticStatus.Ready, vac.Status, "vacuum stationary -> Ready");
            TestRunner.Assert(vac.WithinEnvelope, "vacuum within envelope");
            TestRunner.Assert(vac.FlightTimeSeconds > 2f && vac.FlightTimeSeconds < 5f, "plausible vacuum flight time");

            // Verify analytical vacuum impact point
            Vec3 vacImpact = muzzle + vac.AimDirection * (v0 * vac.FlightTimeSeconds)
                + new Vec3(0f, -0.5f * g * vac.FlightTimeSeconds * vac.FlightTimeSeconds, 0f);
            TestRunner.Assert((vacImpact - target).Length < 0.05f,
                $"vacuum impact error {(vacImpact - target).Length:0.###}m expected < 0.05m");

            // 2. Quadratic drag stationary shot (matching BulletSim Euler drag law)
            float drag = 0.08f;
            BallisticSolution dragged = BallisticSolver.Solve(muzzle, v0, target, Vec3.Zero, env, gravity: g, dragCoef: drag);
            TestRunner.AssertEqual(BallisticStatus.Ready, dragged.Status, "dragged stationary -> Ready");
            TestRunner.Assert(dragged.WithinEnvelope, "dragged within envelope");
            TestRunner.Assert(dragged.ElevationDeg > vac.ElevationDeg, "drag requires higher elevation than vacuum");
            TestRunner.Assert(dragged.FlightTimeSeconds > vac.FlightTimeSeconds, "drag increases flight time");

            Vec3 draggedImpact = SimulateBulletSim3D(muzzle, dragged.AimDirection * v0, target, g, drag);
            float dragErr = (draggedImpact - target).Length;
            TestRunner.Assert(dragErr < 0.5f, $"quadratic-drag impact error {dragErr:0.###}m expected < 0.5m");
        });

        TestRunner.Run("BallisticSolver: shells carry the firing unit's speed, and the gun ring lands where they do", () =>
        {
            TurretEnvelope env = TurretEnvelope.Unrestricted(maxRangeMeters: 25000f);
            Vec3 muzzle = new Vec3(0f, 3f, 0f);
            float g = BallisticSolver.DefaultGravity, drag = 0.03f;
            // Tank gun and light autocannon, the unit driving across, towards and backing off at 54 km/h.
            foreach (float v0 in new[] { 1700f, 850f })
            foreach (Vec3 own in new[] { new Vec3(15f, 0f, 0f), new Vec3(0f, 0f, 15f), new Vec3(6f, 1f, -12f) })
            foreach (float range in new[] { 1000f, 2500f })
            {
                Vec3 target = new Vec3(0f, 5f, range);
                BallisticSolution still = BallisticSolver.Solve(muzzle, v0, target, Vec3.Zero, env, gravity: g, dragCoef: drag);
                float ignored = (SimulateBulletSim3D(muzzle, still.AimDirection * v0 + own, target, g, drag, v0) - target).Length;
                BallisticSolution moving = BallisticSolver.Solve(muzzle, v0, target, Vec3.Zero, env, gravity: g,
                    dragCoef: drag, shooterVel: own);
                float miss = (SimulateBulletSim3D(muzzle, moving.AimDirection * v0 + own, target, g, drag, v0) - target).Length;
                TestRunner.Assert(miss < 0.6f, $"v0 {v0} own {own.X},{own.Z} at {range}: miss {miss:0.##}m");
                if (own.X > 10f)
                    TestRunner.Assert(ignored > 8f, $"ignoring own speed must miss, got {ignored:0.##}m at {range}");

                TestRunner.Assert(BallisticSolver.TryPointAtDistance(muzzle, moving.AimDirection, v0, own, range, g, drag,
                    out Vec3 ring), "shell reaches the target distance");
                TestRunner.Assert((ring - target).Length < 0.6f, $"gun ring off the target by {(ring - target).Length:0.##}m");
            }

            // Barrel laid on a still target sits above it by the drop: a straight line would put the ring well high.
            Vec3 far = new Vec3(0f, 3f, 3000f);
            BallisticSolution laid = BallisticSolver.Solve(muzzle, 850f, far, Vec3.Zero, env, gravity: g, dragCoef: drag);
            TestRunner.Assert((muzzle + laid.AimDirection * 3000f - far).Length > 30f, "straight bore line is off at 3 km");
            TestRunner.Assert(!BallisticSolver.TryPointAtDistance(muzzle, new Vec3(0f, 0f, 1f), 100f, Vec3.Zero, 9000f, g, drag, out _),
                "a shell that never gets there has no point");
        });

        TestRunner.Run("BallisticSolver: Moving-target iterative lead aims ahead & intercepts moving target", () =>
        {
            TurretEnvelope env = TurretEnvelope.Unrestricted(maxRangeMeters: 25000f);
            Vec3 muzzle = Vec3.Zero;
            Vec3 targetPos = new Vec3(0f, 300f, 2200f);
            Vec3 targetVel = new Vec3(140f, -15f, -40f);
            float v0 = 900f;
            float g = BallisticSolver.DefaultGravity;

            // Vacuum moving target
            BallisticSolution vacLead = BallisticSolver.Solve(muzzle, v0, targetPos, targetVel, env, gravity: g, dragCoef: 0f);
            TestRunner.AssertEqual(BallisticStatus.LeadSolution, vacLead.Status, "moving target returns LeadSolution");
            TestRunner.Assert(vacLead.WithinEnvelope, "lead solution within envelope");
            TestRunner.Assert(vacLead.LeadPoint.X > targetPos.X + 200f, "lead point aims well ahead of +X target velocity");
            TestRunner.Assert(vacLead.AimDirection.X > 0.08f, "aim direction leads right toward target motion");

            Vec3 targetAtHit = targetPos + targetVel * vacLead.FlightTimeSeconds;
            Vec3 shellAtHit = muzzle + vacLead.AimDirection * (v0 * vacLead.FlightTimeSeconds)
                + new Vec3(0f, -0.5f * g * vacLead.FlightTimeSeconds * vacLead.FlightTimeSeconds, 0f);
            float vacMiss = (shellAtHit - targetAtHit).Length;
            TestRunner.Assert(vacMiss < 0.25f, $"moving-target vacuum intercept error {vacMiss:0.###}m expected < 0.25m");

            // Dragged moving target
            float drag = 0.05f;
            BallisticSolution dragLead = BallisticSolver.Solve(muzzle, v0, targetPos, targetVel, env, gravity: g, dragCoef: drag);
            TestRunner.AssertEqual(BallisticStatus.LeadSolution, dragLead.Status, "dragged moving target -> LeadSolution");
            TestRunner.Assert(dragLead.LeadPoint.X > vacLead.LeadPoint.X, "slower dragged shell requires greater lead");

            Vec3 dragTargetAtHit = targetPos + targetVel * dragLead.FlightTimeSeconds;
            Vec3 dragShellAtHit = SimulateBulletSim3D(muzzle, dragLead.AimDirection * v0, dragTargetAtHit, g, drag);
            float dragMiss = (dragShellAtHit - dragTargetAtHit).Length;
            TestRunner.Assert(dragMiss < 1.0f, $"moving-target dragged intercept error {dragMiss:0.###}m expected < 1.0m");
        });

        TestRunner.Run("BallisticSolver: Envelope & priority status checks (OutOfRange, ElevationLimit, NoAmmo, Reloading, Stowed)", () =>
        {
            var limitedEnv = new TurretEnvelope
            {
                MountOrigin = Vec3.Zero,
                MountForward = Vec3.Forward,
                MountUp = Vec3.Up,
                MinElevationDeg = -5f,
                MaxElevationDeg = 35f,
                MaxTraverseDeg = 60f,
                MinRangeMeters = 200f,
                MaxRangeMeters = 4000f,
            };

            // OutOfRange: physically unreachable (dx = 15000m at v=200m/s, max vacuum ~4077m)
            BallisticSolution physicalOor = BallisticSolver.Solve(Vec3.Zero, 200f, new Vec3(0f, 0f, 15000f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.OutOfRange, physicalOor.Status, "physically unreachable -> OutOfRange");
            TestRunner.Assert(!physicalOor.WithinEnvelope, "unreachable not within envelope");

            // OutOfRange: exceeds MaxRangeMeters
            BallisticSolution maxRangeOor = BallisticSolver.Solve(Vec3.Zero, 900f, new Vec3(0f, 0f, 5000f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.OutOfRange, maxRangeOor.Status, "beyond MaxRangeMeters -> OutOfRange");

            // OutOfRange: closer than MinRangeMeters
            BallisticSolution minRangeOor = BallisticSolver.Solve(Vec3.Zero, 900f, new Vec3(0f, 0f, 100f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.OutOfRange, minRangeOor.Status, "closer than MinRangeMeters -> OutOfRange");

            // ElevationLimit: target too high (> 35 deg)
            BallisticSolution highElev = BallisticSolver.Solve(Vec3.Zero, 900f, new Vec3(0f, 1500f, 1000f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.ElevationLimit, highElev.Status, "exceeds MaxElevationDeg -> ElevationLimit");
            TestRunner.Assert(!highElev.WithinEnvelope, "elevation limit fails WithinEnvelope");

            // ElevationLimit: target too low (< -5 deg)
            BallisticSolution lowElev = BallisticSolver.Solve(Vec3.Zero, 900f, new Vec3(0f, -400f, 1000f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.ElevationLimit, lowElev.Status, "below MinElevationDeg -> ElevationLimit");

            // ElevationLimit: azimuth beyond MaxTraverseDeg (90 deg right > 60 deg)
            BallisticSolution travLim = BallisticSolver.Solve(Vec3.Zero, 900f, new Vec3(1000f, 0f, 0f), Vec3.Zero, limitedEnv);
            TestRunner.AssertEqual(BallisticStatus.ElevationLimit, travLim.Status, "beyond MaxTraverseDeg -> ElevationLimit");
            TestRunner.AssertNear(90f, travLim.AzimuthDeg, 0.1f, "starboard azimuth is +90 deg");

            // Priority overrides on an otherwise valid target: Stowed > NoAmmo > Reloading > Ready
            Vec3 validTarget = new Vec3(0f, 0f, 1500f);
            BallisticSolution stowed = BallisticSolver.Solve(Vec3.Zero, 900f, validTarget, Vec3.Zero, limitedEnv,
                hasAmmo: false, reloading: true, stowed: true);
            TestRunner.AssertEqual(BallisticStatus.Stowed, stowed.Status, "Stowed takes top priority");

            BallisticSolution noAmmo = BallisticSolver.Solve(Vec3.Zero, 900f, validTarget, Vec3.Zero, limitedEnv,
                hasAmmo: false, reloading: true, stowed: false);
            TestRunner.AssertEqual(BallisticStatus.NoAmmo, noAmmo.Status, "NoAmmo overrides Reloading");

            BallisticSolution reloading = BallisticSolver.Solve(Vec3.Zero, 900f, validTarget, Vec3.Zero, limitedEnv,
                hasAmmo: true, reloading: true, stowed: false);
            TestRunner.AssertEqual(BallisticStatus.Reloading, reloading.Status, "Reloading overrides Ready");

            // Arc fallback: high-angle mortar (45..85 deg) with preferHighArc=false & allowArcFallback=true falls back to high arc
            var mortarEnv = new TurretEnvelope
            {
                MountOrigin = Vec3.Zero,
                MountForward = Vec3.Forward,
                MountUp = Vec3.Up,
                MinElevationDeg = 45f,
                MaxElevationDeg = 85f,
                MaxTraverseDeg = 180f,
                MinRangeMeters = 100f,
                MaxRangeMeters = 15000f,
            };
            BallisticSolution fallback = BallisticSolver.Solve(Vec3.Zero, 300f, new Vec3(0f, 0f, 4000f), Vec3.Zero, mortarEnv,
                preferHighArc: false, allowArcFallback: true);
            TestRunner.Assert(fallback.IsHighArc, "allowArcFallback switches to high arc to satisfy mortar MinElevationDeg");
            TestRunner.Assert(fallback.WithinEnvelope, "fallback solution is within mortar envelope");
            TestRunner.AssertEqual(BallisticStatus.Ready, fallback.Status, "fallback status Ready");
        });

        TestRunner.Run("BallisticSolver: Indirect artillery high/low arc pair & ComputeIndirectRangeBand", () =>
        {
            TurretEnvelope env = TurretEnvelope.Unrestricted(maxRangeMeters: 30000f);
            Vec3 muzzle = Vec3.Zero;
            Vec3 target = new Vec3(0f, 0f, 8000f);
            float v0 = 400f;
            float g = BallisticSolver.DefaultGravity;

            BallisticSolver.SolveIndirectPair(muzzle, v0, target, Vec3.Zero, env, g, dragCoef: 0f,
                out BallisticSolution lowArc, out BallisticSolution highArc);

            TestRunner.AssertEqual(BallisticStatus.Ready, lowArc.Status, "low arc Ready");
            TestRunner.AssertEqual(BallisticStatus.Ready, highArc.Status, "high arc Ready");
            TestRunner.Assert(!lowArc.IsHighArc, "lowArc.IsHighArc == false");
            TestRunner.Assert(highArc.IsHighArc, "highArc.IsHighArc == true");
            TestRunner.Assert(lowArc.ElevationDeg < 45f && highArc.ElevationDeg > 45f, "low < 45 < high deg");
            TestRunner.AssertNear(90f, lowArc.ElevationDeg + highArc.ElevationDeg, 0.05f, "complementary vacuum angles sum to 90 deg");
            TestRunner.Assert(highArc.FlightTimeSeconds > lowArc.FlightTimeSeconds * 2f, "high arc flight time substantially longer");

            // Both arcs land accurately on target
            Vec3 lowHit = muzzle + lowArc.AimDirection * (v0 * lowArc.FlightTimeSeconds)
                + new Vec3(0f, -0.5f * g * lowArc.FlightTimeSeconds * lowArc.FlightTimeSeconds, 0f);
            Vec3 highHit = muzzle + highArc.AimDirection * (v0 * highArc.FlightTimeSeconds)
                + new Vec3(0f, -0.5f * g * highArc.FlightTimeSeconds * highArc.FlightTimeSeconds, 0f);
            TestRunner.Assert((lowHit - target).Length < 0.1f, "low arc hits target");
            TestRunner.Assert((highHit - target).Length < 0.1f, "high arc hits target");

            // Range band math
            IndirectRangeBand band = BallisticSolver.ComputeIndirectRangeBand(
                muzzleVelocity: 400f, minElevationDeg: 0f, maxElevationDeg: 75f, gravity: g);
            float v2OverG = (400f * 400f) / g;
            TestRunner.AssertNear(45f, band.OptimalElevationDeg, 1e-4f, "optimal elevation = 45 deg");
            TestRunner.AssertNear(v2OverG, band.MaxRangeMeters, 1.0f, "max range = v^2 / g");
            TestRunner.AssertNear(v2OverG * MathF.Sin(150f * Scalar.Deg2Rad), band.MinRangeMeters, 1.0f, "high-arc min range at 75 deg");

            // Weapon range caps/floors respected
            IndirectRangeBand capped = BallisticSolver.ComputeIndirectRangeBand(
                muzzleVelocity: 400f, minElevationDeg: 0f, maxElevationDeg: 75f, gravity: g,
                weaponMinRangeMeters: 9000f, weaponMaxRangeMeters: 12000f);
            TestRunner.AssertNear(12000f, capped.MaxRangeMeters, 1e-3f, "weaponMaxRangeMeters caps ballistic max");
            TestRunner.AssertNear(9000f, capped.MinRangeMeters, 1e-3f, "weaponMinRangeMeters floors min range");

            // Low max elevation (< 45 deg) clamps optimal elevation to maxElevationDeg
            IndirectRangeBand lowElevGun = BallisticSolver.ComputeIndirectRangeBand(
                muzzleVelocity: 400f, minElevationDeg: -5f, maxElevationDeg: 30f, gravity: g, weaponMinRangeMeters: 50f);
            TestRunner.AssertNear(30f, lowElevGun.OptimalElevationDeg, 1e-4f, "optimal elevation clamped to 30 deg");
            TestRunner.AssertNear(v2OverG * MathF.Sin(60f * Scalar.Deg2Rad), lowElevGun.MaxRangeMeters, 1.0f, "30-deg max range");
            TestRunner.AssertNear(50f, lowElevGun.MinRangeMeters, 1e-3f, "direct-fire gun keeps weaponMinRangeMeters");
        });

        TestRunner.Run("BallisticSolver: SPAAG SelectSpaagProximityAssist 15-deg cone, range & threat priority", () =>
        {
            Vec3 muzzle = Vec3.Zero;
            Vec3 aimRay = Vec3.Forward; // +Z
            float maxRange = 3500f;

            // Helper to place candidate at angleDeg off +Z in XZ plane
            static Vec3 AtAngle(float angleDeg, float dist)
            {
                float rad = angleDeg * Scalar.Deg2Rad;
                return new Vec3(MathF.Sin(rad) * dist, 0f, MathF.Cos(rad) * dist);
            }

            ProxFuseCandidate[] candidates =
            {
                // 0: ground vehicle dead center -> rejected (not aircraft or missile)
                new ProxFuseCandidate(10u, AtAngle(0f, 1000f), Vec3.Zero, isMissile: false, isAircraft: false),
                // 1: aircraft outside 15-deg cone (18 deg) -> rejected
                new ProxFuseCandidate(11u, AtAngle(18f, 1000f), Vec3.Zero, isMissile: false, isAircraft: true),
                // 2: aircraft out of range (4000m > 3500m) -> rejected
                new ProxFuseCandidate(12u, AtAngle(1f, 4000f), Vec3.Zero, isMissile: false, isAircraft: true),
                // 3: aircraft inside cone at 8 deg, 2000m
                new ProxFuseCandidate(13u, AtAngle(8f, 2000f), Vec3.Zero, isMissile: false, isAircraft: true),
                // 4: aircraft closer to aim ray at 3 deg, 2200m -> better score than #3
                new ProxFuseCandidate(14u, AtAngle(3f, 2200f), Vec3.Zero, isMissile: false, isAircraft: true),
            };

            int picked = BallisticSolver.SelectSpaagProximityAssist(muzzle, aimRay, maxRange, candidates, candidates.Length);
            TestRunner.AssertEqual(4, picked, "picks aircraft with tightest alignment inside 15-deg cone");

            // Add incoming missile at 3.5 deg, 2000m -> missile bonus (0.75x) beats aircraft at 3 deg, 2200m
            ProxFuseCandidate[] withMissile =
            {
                candidates[3],
                candidates[4],
                new ProxFuseCandidate(15u, AtAngle(3.5f, 2000f), Vec3.Zero, isMissile: true, isAircraft: false),
            };
            int pickedMissile = BallisticSolver.SelectSpaagProximityAssist(muzzle, aimRay, maxRange, withMissile, withMissile.Length);
            TestRunner.AssertEqual(2, pickedMissile, "prioritizes incoming missile inside cone");

            // All candidates invalid (outside cone / out of range / non-air) -> returns -1
            ProxFuseCandidate[] invalidOnly = { candidates[0], candidates[1], candidates[2] };
            TestRunner.AssertEqual(-1,
                BallisticSolver.SelectSpaagProximityAssist(muzzle, aimRay, maxRange, invalidOnly, invalidOnly.Length),
                "returns -1 when all targets rejected");
            TestRunner.AssertEqual(-1,
                BallisticSolver.SelectSpaagProximityAssist(muzzle, Vec3.Zero, maxRange, candidates, candidates.Length),
                "returns -1 for zero aim ray");
            TestRunner.AssertEqual(-1,
                BallisticSolver.SelectSpaagProximityAssist(muzzle, aimRay, maxRange, null, 0),
                "returns -1 for null candidate array");
        });
    }

    private static void RunWeaponGroupPlannerTests()
    {
        TestRunner.Run("WeaponGroupPlanner: Groups identical stations with xN naming & separates defensive PD", () =>
        {
            var stations = new List<WeaponStationDescriptor>
            {
                // Defensive PD listed first to verify PickDefaultGroupIndex skips PD
                new WeaponStationDescriptor(0, "ciws_20mm", "20mm CIWS", WeaponGroupCategory.PointDefense,
                    isTurret: true, isDefensivePd: true, firesWithoutAiming: false, requiresRadar: true,
                    fireIntervalSeconds: 0.05f, maxRangeMeters: 2500f, supportsIndirectFire: false),
                new WeaponStationDescriptor(1, "ciws_20mm", "20mm CIWS", WeaponGroupCategory.PointDefense,
                    isTurret: true, isDefensivePd: true, firesWithoutAiming: false, requiresRadar: true,
                    fireIntervalSeconds: 0.05f, maxRangeMeters: 2500f, supportsIndirectFire: false),
                // 2x 127mm Cannons (case-insensitive WeaponKey match)
                new WeaponStationDescriptor(2, "gun_127mm", "127mm Naval Gun", WeaponGroupCategory.Cannon,
                    isTurret: true, isDefensivePd: false, firesWithoutAiming: false, requiresRadar: false,
                    fireIntervalSeconds: 2.0f, maxRangeMeters: 18000f, supportsIndirectFire: true),
                new WeaponStationDescriptor(3, "GUN_127MM", "127mm Naval Gun", WeaponGroupCategory.Cannon,
                    isTurret: true, isDefensivePd: false, firesWithoutAiming: false, requiresRadar: false,
                    fireIntervalSeconds: 2.0f, maxRangeMeters: 18500f, supportsIndirectFire: true),
            };

            // 16x VLS SAM cells
            for (int c = 0; c < 16; c++)
            {
                stations.Add(new WeaponStationDescriptor(4 + c, "vls_sam", "VLS SAM", WeaponGroupCategory.Missile,
                    isTurret: false, isDefensivePd: false, firesWithoutAiming: true, requiresRadar: true,
                    fireIntervalSeconds: 0.1f, maxRangeMeters: 35000f, supportsIndirectFire: false));
            }

            // 1x single offensive laser (must not get "x1" suffix)
            stations.Add(new WeaponStationDescriptor(20, "laser_hel", "HEL Laser", WeaponGroupCategory.Laser,
                isTurret: true, isDefensivePd: false, firesWithoutAiming: false, requiresRadar: false,
                fireIntervalSeconds: 0f, maxRangeMeters: 4000f, supportsIndirectFire: false));

            List<WeaponGroup> groups = WeaponGroupPlanner.BuildGroups(stations);
            TestRunner.AssertEqual(4, groups.Count, "2x CIWS + 2x Cannon + 16x VLS + 1x Laser -> 4 groups");

            TestRunner.AssertEqual("20mm CIWS x2", groups[0].DisplayName, "CIWS x2 naming");
            TestRunner.Assert(groups[0].IsDefensivePd, "CIWS group flagged IsDefensivePd");
            TestRunner.AssertEqual(2, groups[0].StationIndices.Length, "CIWS has 2 stations");

            TestRunner.AssertEqual("127mm Naval Gun x2", groups[1].DisplayName, "Cannon x2 naming");
            TestRunner.Assert(!groups[1].IsDefensivePd, "Cannon is offensive");
            TestRunner.Assert(groups[1].SupportsIndirectFire, "Cannon aggregates SupportsIndirectFire");
            TestRunner.AssertNear(18500f, groups[1].MaxRangeMeters, 1e-3f, "Cannon uses max range across stations");
            TestRunner.AssertNear(0f, groups[1].RippleIntervalSeconds, 1e-6f, "Cannon has 0 ripple interval");

            TestRunner.AssertEqual("VLS SAM x16", groups[2].DisplayName, "VLS x16 naming");
            TestRunner.AssertEqual(16, groups[2].StationIndices.Length, "VLS has 16 stations");
            TestRunner.Assert(groups[2].FiresWithoutAiming, "VLS fires without aiming");
            TestRunner.Assert(groups[2].RequiresRadar, "VLS requires radar");
            TestRunner.AssertNear(WeaponGroupPlanner.DefaultMissileRippleSeconds, groups[2].RippleIntervalSeconds, 1e-6f,
                "multi-cell VLS ripple interval = 0.40s");

            TestRunner.AssertEqual("HEL Laser", groups[3].DisplayName, "single station has no x1 suffix");
            TestRunner.AssertEqual(1, groups[3].StationIndices.Length, "single laser station count");

            // Default selection skips index 0 (defensive PD) and selects index 1 (127mm Cannon)
            TestRunner.AssertEqual(1, WeaponGroupPlanner.PickDefaultGroupIndex(groups), "default group prefers offensive weapon over PD");
            TestRunner.AssertEqual(0, WeaponGroupPlanner.PickDefaultGroupIndex(new[] { groups[0] }), "PD-only unit falls back to index 0");
            TestRunner.AssertEqual(-1, WeaponGroupPlanner.PickDefaultGroupIndex(Array.Empty<WeaponGroup>()), "empty groups -> -1");

            // Same WeaponKey with different IsDefensivePd stays split into separate groups
            var pdSplit = WeaponGroupPlanner.BuildGroups(new[]
            {
                new WeaponStationDescriptor(0, "laser_pd", "Laser", WeaponGroupCategory.Laser, true, true, false, false, 0f, 3000f, false),
                new WeaponStationDescriptor(1, "laser_pd", "Laser", WeaponGroupCategory.Laser, true, false, false, false, 0f, 3000f, false),
            });
            TestRunner.AssertEqual(2, pdSplit.Count, "defensive PD and offensive stations with same key stay separate");
        });

        TestRunner.Run("WeaponGroupPlanner: Ripple-fire round-robin 0.4s cadence vs simultaneous fire", () =>
        {
            var cells = new List<WeaponStationDescriptor>();
            for (int i = 0; i < 4; i++)
            {
                cells.Add(new WeaponStationDescriptor(10 + i, "vls_cell", "VLS", WeaponGroupCategory.Missile,
                    false, false, true, true, 0.1f, 30000f, false));
            }
            WeaponGroup vls = WeaponGroupPlanner.BuildGroups(cells)[0];
            var rippleState = default(RippleFireState);
            var outStations = new List<int>(8);

            // Ripple ON: fires 1 station per 0.40s in round-robin order [10, 11, 12, 13, 10]
            bool[] ready = { true, true, true, true };
            Func<int, bool> isReady = idx => ready[idx - 10];

            TestRunner.AssertEqual(1, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 1.00f, true, true, isReady, outStations),
                "t=1.00 fires 1 cell");
            TestRunner.AssertEqual(10, outStations[0], "first ripple fires station 10");

            // Before 1.40s -> gated
            TestRunner.AssertEqual(0, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 1.25f, true, true, isReady, outStations),
                "t=1.25 gated by 0.40s ripple interval");
            TestRunner.AssertEqual(0, outStations.Count, "output list cleared when gated");

            // Skip empty/reloading station 11 -> fires station 12 next!
            ready[1] = false;
            TestRunner.AssertEqual(1, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 1.40f, true, true, isReady, outStations),
                "t=1.40 fires next ready cell");
            TestRunner.AssertEqual(12, outStations[0], "skips unready station 11 and fires 12");

            TestRunner.AssertEqual(1, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 1.80f, true, true, isReady, outStations),
                "t=1.80 fires station 13");
            TestRunner.AssertEqual(13, outStations[0], "fires station 13");

            // Wraps cleanly back to station 10
            TestRunner.AssertEqual(1, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 2.20f, true, true, isReady, outStations),
                "t=2.20 wraps around");
            TestRunner.AssertEqual(10, outStations[0], "wrapped back to station 10");

            // Ripple OFF: simultaneous salvo of all ready cells (10, 12, 13; skipping unready 11)
            int salvoCount = WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 2.21f, true, rippleEnabled: false, isReady, outStations);
            TestRunner.AssertEqual(3, salvoCount, "ripple off fires all 3 ready stations simultaneously");
            TestRunner.AssertEqual(10, outStations[0], "salvo[0] == 10");
            TestRunner.AssertEqual(12, outStations[1], "salvo[1] == 12");
            TestRunner.AssertEqual(13, outStations[2], "salvo[2] == 13");

            // Fire released -> returns 0 and clears output list
            TestRunner.AssertEqual(0, WeaponGroupPlanner.ScheduleFire(vls, ref rippleState, 3.00f, fireHeld: false, false, isReady, outStations),
                "fireHeld=false fires nothing");
            TestRunner.AssertEqual(0, outStations.Count, "output cleared when trigger released");
        });

        TestRunner.Run("WeaponGroupPlanner: ResolveStationControl enforces PlayerControlled, autonomous PD & stances", () =>
        {
            var groups = WeaponGroupPlanner.BuildGroups(new[]
            {
                new WeaponStationDescriptor(0, "gun_main", "Main Gun", WeaponGroupCategory.Cannon, true, false, false, false, 2f, 15000f, true),
                new WeaponStationDescriptor(1, "gun_sec", "Secondary Turret", WeaponGroupCategory.Autocannon, true, false, false, false, 0.2f, 5000f, false),
                new WeaponStationDescriptor(2, "ciws", "CIWS", WeaponGroupCategory.PointDefense, true, true, false, true, 0.05f, 2500f, false),
                new WeaponStationDescriptor(3, "vls", "VLS", WeaponGroupCategory.Missile, false, false, true, true, 0.4f, 30000f, false),
            });

            // Selected group (0 = Main Gun) is ALWAYS PlayerControlled regardless of stance
            TestRunner.AssertEqual(StationControlMode.PlayerControlled,
                WeaponGroupPlanner.ResolveStationControl(0, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Hold),
                "selected group -> PlayerControlled");

            // Player manually selecting CIWS (index 2) gets direct PlayerControlled even when autonomousPdEnabled=true
            TestRunner.AssertEqual(StationControlMode.PlayerControlled,
                WeaponGroupPlanner.ResolveStationControl(2, groups, selectedGroupIndex: 2, autonomousPdEnabled: true, TurretAiStance.Hold),
                "selected CIWS -> PlayerControlled");

            // Unselected CIWS with autonomousPdEnabled=true stays AutonomousDefenseOnly even on Hold or Engage
            TestRunner.AssertEqual(StationControlMode.AutonomousDefenseOnly,
                WeaponGroupPlanner.ResolveStationControl(2, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Hold),
                "unselected autonomous PD stays DefenseOnly under Hold");
            TestRunner.AssertEqual(StationControlMode.AutonomousDefenseOnly,
                WeaponGroupPlanner.ResolveStationControl(2, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Engage),
                "unselected autonomous PD stays DefenseOnly under Engage");

            // Unselected CIWS with autonomousPdEnabled=false obeys turret stance
            TestRunner.AssertEqual(StationControlMode.HoldFire,
                WeaponGroupPlanner.ResolveStationControl(2, groups, selectedGroupIndex: 0, autonomousPdEnabled: false, TurretAiStance.Hold),
                "non-autonomous PD respects Hold");
            TestRunner.AssertEqual(StationControlMode.AutonomousEngage,
                WeaponGroupPlanner.ResolveStationControl(2, groups, selectedGroupIndex: 0, autonomousPdEnabled: false, TurretAiStance.Engage),
                "non-autonomous PD respects Engage");

            // Unselected offensive turret (station 1) obeys Defense / Engage / Hold
            TestRunner.AssertEqual(StationControlMode.AutonomousDefenseOnly,
                WeaponGroupPlanner.ResolveStationControl(1, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Defense),
                "unselected turret Defense -> AutonomousDefenseOnly");
            TestRunner.AssertEqual(StationControlMode.AutonomousEngage,
                WeaponGroupPlanner.ResolveStationControl(1, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Engage),
                "unselected turret Engage -> AutonomousEngage");
            TestRunner.AssertEqual(StationControlMode.HoldFire,
                WeaponGroupPlanner.ResolveStationControl(1, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Hold),
                "unselected turret Hold -> HoldFire");

            // Unselected non-turret offensive launcher (station 3 = VLS): Engage fires, Defense/Hold hold fire
            TestRunner.AssertEqual(StationControlMode.AutonomousEngage,
                WeaponGroupPlanner.ResolveStationControl(3, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Engage),
                "unselected VLS Engage -> AutonomousEngage");
            TestRunner.AssertEqual(StationControlMode.HoldFire,
                WeaponGroupPlanner.ResolveStationControl(3, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Defense),
                "unselected VLS Defense -> HoldFire");
            TestRunner.AssertEqual(StationControlMode.HoldFire,
                WeaponGroupPlanner.ResolveStationControl(3, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Hold),
                "unselected VLS Hold -> HoldFire");

            // Unknown station -> HoldFire
            TestRunner.AssertEqual(StationControlMode.HoldFire,
                WeaponGroupPlanner.ResolveStationControl(99, groups, selectedGroupIndex: 0, autonomousPdEnabled: true, TurretAiStance.Engage),
                "unknown station -> HoldFire");
        });
    }

    private static void RunLeaseAndKillCreditTests()
    {
        TestRunner.Run("UnitControlLeaseBook: Exclusivity, faction check, auto-release on unit switch & explicit release", () =>
        {
            var book = new UnitControlLeaseBook(1.5f);

            // Invalid IDs denied
            TestRunner.Assert(!book.TryAcquire(0u, 1, 10, 1, "P1", 1f, out _, out LeaseResult badUnit), "unitId 0 denied");
            TestRunner.AssertEqual(LeaseResult.DeniedInvalid, badUnit, "unitId 0 -> DeniedInvalid");
            TestRunner.Assert(!book.TryAcquire(100u, 1, 0, 1, "P1", 1f, out _, out LeaseResult badPlayer), "playerId 0 denied");
            TestRunner.AssertEqual(LeaseResult.DeniedInvalid, badPlayer, "playerId 0 -> DeniedInvalid");

            // Faction mismatch denied
            TestRunner.Assert(!book.TryAcquire(100u, unitFactionId: 1, playerId: 10, playerFactionId: 2, "P1", 1f,
                out _, out LeaseResult wrongFaction), "cross-faction possession denied");
            TestRunner.AssertEqual(LeaseResult.DeniedWrongFaction, wrongFaction, "cross-faction -> DeniedWrongFaction");

            // Player 10 acquires unit 100
            TestRunner.Assert(book.TryAcquire(100u, 1, 10, 1, "Alpha", 1f, out uint prev1, out LeaseResult res1), "P10 acquires U100");
            TestRunner.AssertEqual(LeaseResult.Granted, res1, "res1 Granted");
            TestRunner.AssertEqual(0u, prev1, "no previous unit released");
            TestRunner.Assert(book.IsUnitPossessed(100u), "U100 possessed");
            TestRunner.AssertEqual("Alpha", book.GetPossessorName(100u), "possessor name Alpha");
            TestRunner.AssertEqual(1, book.Count, "1 active lease");

            // Player 20 cannot steal unit 100
            TestRunner.Assert(!book.TryAcquire(100u, 1, 20, 1, "Bravo", 2f, out _, out LeaseResult stolen), "P20 denied U100");
            TestRunner.AssertEqual(LeaseResult.DeniedAlreadyPossessed, stolen, "already possessed");
            TestRunner.AssertEqual("Alpha", book.GetPossessorName(100u), "Alpha still owns U100");

            // Player 10 switches to unit 200 -> automatically releases unit 100
            TestRunner.Assert(book.TryAcquire(200u, 1, 10, 1, "Alpha", 3f, out uint prev2, out LeaseResult res2), "P10 switches to U200");
            TestRunner.AssertEqual(LeaseResult.Granted, res2, "switch Granted");
            TestRunner.AssertEqual(100u, prev2, "automatically reports previous unit 100 released");
            TestRunner.Assert(!book.IsUnitPossessed(100u), "U100 no longer possessed");
            TestRunner.Assert(book.IsUnitPossessed(200u), "U200 now possessed");
            TestRunner.AssertEqual(1, book.Count, "still 1 active lease");

            // Now Player 20 can acquire freed unit 100
            TestRunner.Assert(book.TryAcquire(100u, 1, 20, 1, "Bravo", 4f, out uint prev3, out LeaseResult res3), "P20 acquires freed U100");
            TestRunner.AssertEqual(LeaseResult.Granted, res3, "P20 Granted");
            TestRunner.AssertEqual(0u, prev3, "P20 had no previous unit");
            TestRunner.AssertEqual(2, book.Count, "2 active leases");

            // Explicit releases
            TestRunner.Assert(book.ReleaseByPlayer(10, out uint relUnit), "ReleaseByPlayer succeeds");
            TestRunner.AssertEqual(200u, relUnit, "released unit 200");
            TestRunner.Assert(!book.IsUnitPossessed(200u), "U200 released");

            TestRunner.Assert(book.ReleaseByUnit(100u, out int relPlayer), "ReleaseByUnit succeeds");
            TestRunner.AssertEqual(20, relPlayer, "released player 20");
            TestRunner.AssertEqual(0, book.Count, "0 leases remaining");
        });

        TestRunner.Run("UnitControlLeaseBook: RFC-1982 wrap-safe monotonic UDP sequence acceptance", () =>
        {
            var book = new UnitControlLeaseBook(1.5f);
            TestRunner.Assert(book.TryAcquire(100u, 1, 10, 1, "Alpha", 0f, out _, out _), "acquire U100");

            // Direct RFC-1982 wrap checks across ushort.MaxValue and uint.MaxValue
            TestRunner.Assert(UnitControlLeaseBook.IsSequenceNewer(65536u, ushort.MaxValue), "65536 newer than ushort.MaxValue");
            TestRunner.Assert(!UnitControlLeaseBook.IsSequenceNewer(ushort.MaxValue, 65536u), "ushort.MaxValue older than 65536");
            TestRunner.Assert(!UnitControlLeaseBook.IsSequenceNewer(ushort.MaxValue, ushort.MaxValue), "duplicate ushort.MaxValue rejected");

            TestRunner.Assert(UnitControlLeaseBook.IsSequenceNewer(0u, uint.MaxValue), "0 newer than uint.MaxValue (wrap)");
            TestRunner.Assert(UnitControlLeaseBook.IsSequenceNewer(5u, uint.MaxValue - 2u), "5 newer than uint.MaxValue-2");
            TestRunner.Assert(!UnitControlLeaseBook.IsSequenceNewer(uint.MaxValue, 0u), "uint.MaxValue stale after 0");
            TestRunner.Assert(!UnitControlLeaseBook.IsSequenceNewer(10u, 10u), "duplicate seq rejected");

            // Packet stream crossing ushort.MaxValue
            TestRunner.Assert(book.AcceptInput(100u, 10, ushort.MaxValue - 1u, 1.0f), "accepts initial 65534");
            TestRunner.Assert(book.AcceptInput(100u, 10, ushort.MaxValue, 1.1f), "accepts 65535");
            TestRunner.Assert(!book.AcceptInput(100u, 10, ushort.MaxValue, 1.15f), "drops duplicate 65535");
            TestRunner.Assert(!book.AcceptInput(100u, 10, ushort.MaxValue - 1u, 1.16f), "drops stale 65534");
            TestRunner.Assert(book.AcceptInput(100u, 10, ushort.MaxValue + 1u, 1.2f), "accepts 65536 across ushort wrap");
            TestRunner.Assert(!book.AcceptInput(100u, 10, ushort.MaxValue, 1.25f), "drops stale 65535 after 65536");

            // Wrong player rejected
            TestRunner.Assert(!book.AcceptInput(100u, 99, ushort.MaxValue + 2u, 1.3f), "rejects non-owner player");

            // Wrap across uint.MaxValue on fresh lease
            TestRunner.Assert(book.TryAcquire(200u, 1, 20, 1, "Bravo", 2.0f, out _, out _), "acquire U200");
            TestRunner.Assert(book.AcceptInput(200u, 20, uint.MaxValue - 1u, 2.1f), "accepts uint.MaxValue - 1");
            TestRunner.Assert(book.AcceptInput(200u, 20, uint.MaxValue, 2.2f), "accepts uint.MaxValue");
            TestRunner.Assert(book.AcceptInput(200u, 20, 0u, 2.3f), "accepts 0 after uint.MaxValue wrap");
            TestRunner.Assert(book.AcceptInput(200u, 20, 1u, 2.4f), "accepts 1 after wrap");
            TestRunner.Assert(!book.AcceptInput(200u, 20, uint.MaxValue, 2.5f), "rejects pre-wrap uint.MaxValue after 1");
            TestRunner.Assert(!book.AcceptInput(200u, 20, 0u, 2.55f), "rejects stale 0 after 1");
        });

        TestRunner.Run("UnitControlLeaseBook: Deadman timeout pruning & host exemption", () =>
        {
            var book = new UnitControlLeaseBook(1.5f);
            var expired = new List<UnitControlLease>();

            // Remote client (deadman enabled) and host (exempt)
            book.TryAcquire(101u, 1, 10, 1, "Remote", 10.0f, out _, out _, exemptFromDeadman: false);
            book.TryAcquire(102u, 1, 20, 1, "Host", 10.0f, out _, out _, exemptFromDeadman: true);

            // At t=11.4s (1.4s <= 1.5s): alive
            TestRunner.AssertEqual(0, book.PruneExpired(11.4f, expired), "neither pruned before 1.5s timeout");

            // Touch keeps remote alive until 11.2 + 1.5 = 12.7s
            TestRunner.Assert(book.Touch(101u, 10, 11.2f), "Touch refreshes remote liveness");
            TestRunner.AssertEqual(0, book.PruneExpired(12.6f, expired), "alive after Touch refresh");

            // At t=12.8s (1.6s > 1.5s): remote pruned, host survives
            int pruned = book.PruneExpired(12.8f, expired);
            TestRunner.AssertEqual(1, pruned, "pruned 1 stalled remote lease");
            TestRunner.AssertEqual(1, expired.Count, "expiredOut contains 1 lease");
            TestRunner.AssertEqual(101u, expired[0].UnitId, "pruned unit 101");
            TestRunner.AssertEqual(10, expired[0].PlayerId, "pruned player 10");
            TestRunner.Assert(!book.IsUnitPossessed(101u), "U101 freed");
            TestRunner.Assert(!book.TryGetLeaseByPlayer(10, out _), "P10 map cleared");
            TestRunner.Assert(book.IsUnitPossessed(102u), "exempt host lease survives deadman pruning");
        });

        TestRunner.Run("KillCreditLedger: 15-second post-exit grace tail, expiry & takeover safety", () =>
        {
            var ledger = new KillCreditLedger();
            var expired = new List<uint>();

            ledger.BeginPossession(500u, 7, "Viper-1");
            TestRunner.Assert(ledger.TryGetCreditedPlayer(500u, 10f, out int pActive, out string nActive), "credited during active possession");
            TestRunner.AssertEqual(7, pActive, "active player ID");
            TestRunner.AssertEqual("Viper-1", nActive, "active player name");
            TestRunner.AssertEqual(0, ledger.PruneExpired(1000f, expired), "active possession never expires");

            // Exit at t=100s -> default 15s grace tail expires after t=115s
            ledger.EndPossession(500u, 7, now: 100f);
            TestRunner.Assert(ledger.TryGetCreditedPlayer(500u, 100f, out int p0, out _), "credited at exit instant");
            TestRunner.AssertEqual(7, p0, "player 7 at t=100");
            TestRunner.Assert(ledger.TryGetCreditedPlayer(500u, 114.9f, out int pMid, out _), "credited near end of 15s tail");
            TestRunner.AssertEqual(7, pMid, "player 7 at t=114.9");
            TestRunner.Assert(ledger.TryGetCreditedPlayer(500u, 115.0f, out _, out _), "credited at exact t=115.0 boundary");
            TestRunner.AssertEqual(0, ledger.PruneExpired(115.0f, expired), "not pruned at exact 15s boundary");

            // After 15s (t=115.05s): attribution expires and PruneExpired reports unit for restoration
            TestRunner.Assert(!ledger.TryGetCreditedPlayer(500u, 115.05f, out _, out _), "expired after 15s grace tail");
            int pruned = ledger.PruneExpired(115.05f, expired);
            TestRunner.AssertEqual(1, pruned, "PruneExpired removes expired tail");
            TestRunner.AssertEqual(500u, expired[0], "reports unit 500 for PersistentUnit.player restore");
            TestRunner.AssertEqual(0, ledger.Count, "ledger empty after prune");

            // Takeover protection: Player 8 takes over unit 600; stale EndPossession from Player 7 does NOT overwrite
            ledger.BeginPossession(600u, 7, "Viper-1");
            ledger.BeginPossession(600u, 8, "Viper-2");
            ledger.EndPossession(600u, 7, now: 200f);
            TestRunner.Assert(ledger.TryGetCreditedPlayer(600u, 250f, out int owner, out string ownerName),
                "stale EndPossession from prior owner does not expire new possessor");
            TestRunner.AssertEqual(8, owner, "new possessor retains credit");
            TestRunner.AssertEqual("Viper-2", ownerName, "new possessor name retained");
        });
    }

    private static readonly Vec3 SwitchFrom = new Vec3(120f, 15f, 240f);

    private static SwitchView ViewOf(Vec3 anchor, float yaw) => new SwitchView(anchor, 3f, 18f, yaw, -12f, 60f, 6f);

    private static void RunSwitchTransitionTests()
    {
        const float dt = 1f / 60f;

        TestRunner.Run("SwitchTransitionMath: the way fits the distance", () =>
        {
            TestRunner.AssertEqual(SwitchTransitionMode.ShortHop, SwitchTransitionMath.Begin(true, 80f, 6f, 6f).Mode, "80 m is a hop");
            TestRunner.AssertEqual(SwitchTransitionMode.Satellite, SwitchTransitionMath.Begin(true, 150f, 6f, 6f).Mode, "150 m goes overhead");
            TestRunner.AssertEqual(SwitchTransitionMode.DropIn, SwitchTransitionMath.Begin(false, 80f, 6f, 6f).Mode, "nothing to rise from drops in");
            TestRunner.AssertNear(SwitchTransitionMath.MinApexMeters, SwitchTransitionMath.Begin(true, 200f, 6f, 6f).ApexHeight, 1e-3f, "near apex");
            TestRunner.AssertNear(SwitchTransitionMath.MaxApexMeters, SwitchTransitionMath.Begin(true, 90000f, 6f, 6f).ApexHeight, 1e-3f, "far apex");
            SwitchTransitionState near = SwitchTransitionMath.Begin(true, 200f, 6f, 6f), far = SwitchTransitionMath.Begin(true, 30000f, 6f, 6f);
            TestRunner.Assert(near.Steps < far.Steps && far.Steps == 3, "a far switch takes more steps");
            TestRunner.Assert(near.TotalSeconds < far.TotalSeconds && far.TotalSeconds < 7f, "and longer, under 7 s");
            TestRunner.AssertEqual(200f, SwitchTransitionMath.RoundLength(499f), "scale bar 200");
            TestRunner.AssertEqual(5000f, SwitchTransitionMath.RoundLength(9999f), "scale bar 5000");
        });

        foreach (float metres in new[] { 60f, 300f, 4000f, 30000f })
        foreach (bool rises in new[] { true, false })
            TestRunner.Run($"SwitchTransitionMath: {metres} m, rises {rises}: smooth between cuts, centred, ends on the new unit", () =>
            {
                SwitchView from = ViewOf(SwitchFrom, 350f), to = ViewOf(SwitchFrom + new Vec3(metres * 0.8f, 40f, metres * 0.6f), 140f);
                SwitchTransitionState state = SwitchTransitionMath.Begin(rises, metres, 6f, 6f);
                int expected = state.Mode == SwitchTransitionMode.ShortHop ? 0 : state.Steps * (rises ? 2 : 1) + (rises ? 0 : 1);
                int cuts = 0, phase = 0, releases = 0;
                bool mayMove = true;
                SwitchTransitionSample last = default, now = default;
                for (int frame = 0; frame < 600 && !now.Completed; frame++)
                {
                    now = SwitchTransitionMath.Step(ref state, dt, from, to);
                    TestRunner.Assert((int)now.Phase >= phase, "phases only go forward");
                    phase = (int)now.Phase;
                    if (now.Cut) cuts++;
                    if (now.OriginMayMove && !mayMove)
                    {
                        releases++;
                        TestRunner.Assert(now.Cut, "the origin moves under a cut");
                    }
                    mayMove = now.OriginMayMove;
                    if (frame > 0 && !now.Cut)
                    {
                        float step = (now.CameraPosition - last.CameraPosition).Length, turn = MathF.Abs(Scalar.Wrap180(now.YawDeg - last.YawDeg));
                        TestRunner.Assert(step < metres * 0.045f + now.ViewDistance * 0.13f + 1f, $"frame {frame} ({now.Phase}) jumps {step} m");
                        TestRunner.Assert(turn < 8f && MathF.Abs(now.PitchDeg - last.PitchDeg) < 5f, $"frame {frame} ({now.Phase}) snaps round");
                    }
                    if (now.Phase != SwitchTransitionPhase.Glide && state.Mode != SwitchTransitionMode.ShortHop && !now.Completed)
                    {
                        SwitchView unit = now.Phase == SwitchTransitionPhase.Ascent ? from : to;
                        float pitch = now.PitchDeg * (MathF.PI / 180f);
                        Vec3 ahead = Vec3.FromHeading(now.YawDeg, MathF.Cos(pitch)) + Vec3.Up * MathF.Sin(pitch);
                        Vec3 seen = now.CameraPosition + ahead * now.ViewDistance;
                        TestRunner.Assert((seen - unit.Anchor - Vec3.Up * unit.FocusHeight).Length < 0.05f + now.ViewDistance * 1e-4f, $"frame {frame} loses the unit");
                    }
                    last = now;
                }
                TestRunner.Assert(now.Completed && !state.IsRunning, "completes");
                TestRunner.AssertEqual(expected, cuts, "every step cuts once");
                TestRunner.AssertEqual(expected == 0 ? 0 : 1, releases, "the origin is let go once");
                TestRunner.AssertNear(0f, now.Overhead01, 1e-6f, "satellite look is gone");
                TestRunner.AssertNear(1f, now.HudReveal01, 1e-6f, "HUD is back");
                TestRunner.AssertNear(140f, now.YawDeg, 1e-3f, "looks the new unit's way");
                TestRunner.AssertNear(18f, (now.CameraPosition - to.Anchor - Vec3.Up * 3f).Length, 1e-2f, "from the new unit's distance");
            });

        TestRunner.Run("SwitchTransitionMath: a slow frame or a moved world origin changes nothing", () =>
        {
            Vec3 shift = new Vec3(5000f, 0f, -3000f), aim = SwitchFrom + new Vec3(2500f, 25f, 1600f);
            SwitchTransitionState a = SwitchTransitionMath.Begin(true, 2970f, 6f, 6f), b = a, slow = a;
            for (int frame = 0; frame < 600 && a.IsRunning; frame++)
            {
                Vec3 by = frame >= 10 ? shift : Vec3.Zero;
                SwitchTransitionSample one = SwitchTransitionMath.Step(ref a, dt, ViewOf(SwitchFrom, 25f), ViewOf(aim, 140f));
                SwitchTransitionSample two = SwitchTransitionMath.Step(ref b, dt, ViewOf(SwitchFrom + by, 25f), ViewOf(aim + by, 140f));
                TestRunner.Assert((two.CameraPosition - one.CameraPosition - by).Length < 5e-3f, $"frame {frame} follows the origin");
                TestRunner.AssertEqual(one.Cut, two.Cut, $"frame {frame} cuts alike");
            }
            int cuts = 0;
            for (int frame = 0; frame < 200 && slow.IsRunning; frame++)
                if (SwitchTransitionMath.Step(ref slow, 5f, ViewOf(SwitchFrom, 25f), ViewOf(aim, 140f)).Cut) cuts++;
            TestRunner.AssertEqual(slow.Steps * 2, cuts, "a stall skips no step");
        });
    }

    /// <summary>
    /// Independent 3D forward simulation of Nuclear Option 0.35's BulletSim Euler drag law
    /// (<c>dv/dt = -g*up - |v|*v*(dragCoef / v0)</c>) used to verify ballistic solver solutions.
    /// </summary>
    private static Vec3 SimulateBulletSim3D(Vec3 startPos, Vec3 startVel, Vec3 targetPos, float gravity, float dragCoef, float muzzleVelocity = 0f)
    {
        // The game scales drag by the weapon's muzzle velocity, not by the speed the shell leaves at.
        float dragScale = dragCoef / (muzzleVelocity > 0f ? muzzleVelocity : startVel.Length);
        Vec3 toTargetHoriz = new Vec3(targetPos.X - startPos.X, 0f, targetPos.Z - startPos.Z);
        float targetDx = toTargetHoriz.Length;
        Vec3 horizDir = targetDx > 1e-5f ? toTargetHoriz / targetDx : Vec3.Forward;

        Vec3 pos = startPos;
        Vec3 vel = startVel;
        float dt = targetDx > 5000f ? 0.08f : 0.03f;

        for (int step = 0; step < 2000; step++)
        {
            Vec3 prevPos = pos;
            float prevProj = Vec3.Dot((prevPos - startPos).Horizontal, horizDir);

            vel = new Vec3(vel.X, vel.Y - gravity * dt, vel.Z);
            float speed = vel.Length;
            float dragFactor = MathF.Min(speed * dragScale * dt, 0.5f);
            vel = vel - vel * dragFactor;
            pos = pos + vel * dt;

            float proj = Vec3.Dot((pos - startPos).Horizontal, horizDir);
            if (proj >= targetDx)
            {
                float frac = (proj - prevProj) > 1e-5f ? Scalar.Clamp01((targetDx - prevProj) / (proj - prevProj)) : 1f;
                return Vec3.Lerp(prevPos, pos, frac);
            }
        }

        return pos;
    }

    private static void RunOnFootTests()
    {
        TestRunner.Run("ViewLossRules: a camera on a lost missile lets go and goes back to the driven unit", () =>
        {
            TestRunner.Assert(ViewLossRules.Decide(unitView: false, onWreck: false, driving: true, gameMaster: false) == ViewLoss.Return, "watching a missile while driving");
            TestRunner.Assert(ViewLossRules.Decide(unitView: true, onWreck: false, driving: true, gameMaster: false) == ViewLoss.Keep, "the unit's own view stays");
            TestRunner.Assert(ViewLossRules.Decide(unitView: true, onWreck: true, driving: false, gameMaster: false) == ViewLoss.Keep, "the view on the wreck stays");
            foreach (bool onWreck in new[] { false, true })
            foreach (bool driving in new[] { false, true })
            foreach (bool gameMaster in new[] { false, true })
                TestRunner.Assert(ViewLossRules.Decide(false, onWreck, driving, gameMaster) != ViewLoss.Keep, "another view never holds on to what is lost");
        });

        TestRunner.Run("OnFootMotion: accelerates to the wished speed, brakes on the ground, coasts in the air", () =>
        {
            float vx = 0f, vz = 0f;
            float seconds = 0f;
            while (vz < OnFootMotion.WalkSpeed - 1e-4f && seconds < 2f)
            {
                OnFootMotion.Accelerate(ref vx, ref vz, 0f, 1f, OnFootMotion.WalkSpeed, true, 1f / 60f);
                seconds += 1f / 60f;
            }
            TestRunner.AssertNear(OnFootMotion.WalkSpeed / OnFootMotion.GroundAccel, seconds, 2f / 60f, "walk speed reached in speed/accel");
            for (int i = 0; i < 120; i++) OnFootMotion.Accelerate(ref vx, ref vz, 0f, 3f, OnFootMotion.WalkSpeed, true, 1f / 60f);
            TestRunner.AssertNear(OnFootMotion.WalkSpeed, vz, 1e-3f, "a long stick push never overshoots the wished speed");
            TestRunner.AssertNear(0f, vx, 1e-5f, "no sideways drift");

            float airX = 3f, airZ = 4f;
            OnFootMotion.Accelerate(ref airX, ref airZ, 0f, 0f, OnFootMotion.WalkSpeed, false, .5f);
            TestRunner.Assert(airX == 3f && airZ == 4f, "no input in the air keeps the momentum");

            for (int i = 0; i < 60; i++) OnFootMotion.Accelerate(ref vx, ref vz, 0f, 0f, OnFootMotion.WalkSpeed, true, 1f / 60f);
            TestRunner.Assert(vx == 0f && vz == 0f, "no input on the ground stops the pilot within a second");
        });

        TestRunner.Run("OnFootMotion: sprint stamina drains, winds the pilot, and refills after a rest", () =>
        {
            float stamina = 1f, rested = 0f;
            bool winded = false;
            float sprinted = 0f;
            while (OnFootMotion.CanSprint(stamina, winded) && sprinted < 20f)
            {
                stamina = OnFootMotion.Stamina(stamina, true, ref rested, ref winded, .1f);
                sprinted += .1f;
            }
            TestRunner.AssertNear(1f / OnFootMotion.SprintDrain, sprinted, .15f, "a full bar lasts 1/drain seconds");
            TestRunner.Assert(winded, "running the bar dry winds the pilot");

            stamina = OnFootMotion.Stamina(stamina, false, ref rested, ref winded, OnFootMotion.RegenDelay * .5f);
            TestRunner.AssertNear(0f, stamina, 1e-6f, "nothing comes back before the rest delay");
            float rest = 0f;
            while (winded && rest < 10f)
            {
                stamina = OnFootMotion.Stamina(stamina, false, ref rested, ref winded, .05f);
                rest += .05f;
            }
            TestRunner.Assert(!winded && stamina >= OnFootMotion.SprintRecover, "sprint unlocks once the bar is back to the recover mark");
            TestRunner.Assert(!OnFootMotion.CanSprint(0f, false), "an empty bar cannot sprint");
        });

        TestRunner.Run("OnFootMotion: steps land every stride, the bob dips on each and the spring settles", () =>
        {
            float phase = 0f;
            int steps = 0;
            for (int i = 0; i < 100; i++)
            {
                if (OnFootMotion.Step(ref phase, .1f, OnFootMotion.WalkStride)) steps++;
                TestRunner.Assert(phase >= 0f && phase < 2f, "phase wraps every two steps");
            }
            TestRunner.AssertEqual(6, steps, "ten metres at a 1.6 m stride");

            OnFootMotion.Bob(0f, .04f, out float side0, out float low);
            OnFootMotion.Bob(.5f, .04f, out float sideHalf, out float high);
            TestRunner.AssertNear(-.04f, low, 1e-6f, "head lowest as the foot lands");
            TestRunner.AssertNear(0f, high, 1e-6f, "head back up between steps");
            TestRunner.AssertNear(0f, side0, 1e-6f, "centred as the foot lands");
            TestRunner.Assert(sideHalf > 0f, "sways between steps");

            float x = -.3f, v = 0f;
            for (int i = 0; i < 120; i++)
            {
                OnFootMotion.Spring(ref x, ref v, 0f, 4f, 1f / 60f);
                TestRunner.Assert(x <= 1e-4f, "critically damped: no overshoot");
            }
            TestRunner.AssertNear(0f, x, 1e-3f, "settled after two seconds");
        });

        TestRunner.Run("OnFootMotion: floors sound like their material", () =>
        {
            TestRunner.AssertEqual(OnFootSurface.Wood, OnFootMotion.Surface("wood-floor"), "wood");
            TestRunner.AssertEqual(OnFootSurface.Metal, OnFootMotion.Surface("Metal Grating"), "metal, any case");
            TestRunner.AssertEqual(OnFootSurface.Snow, OnFootMotion.Surface("snow"), "snow");
            TestRunner.AssertEqual(OnFootSurface.Snow, OnFootMotion.Surface(null), "unknown crunches like snow");
            TestRunner.AssertEqual(OnFootSurface.Concrete, OnFootMotion.Surface("Runway_01"), "whatever people have built elsewhere is hard");
            TestRunner.AssertEqual(OnFootSurface.Dirt, OnFootMotion.Surface("Terrain_12", true), "open ground");
            TestRunner.AssertEqual(OnFootSurface.Snow, OnFootMotion.Surface("snowfield", true), "snow on open ground");
        });
    }

    private static void RunEx3HudMathTests()
    {
        TestRunner.Run("Ex3HudMath: mode labels, caution flags, overheat override, dash pips & deflector cues", () =>
        {
            TestRunner.AssertEqual("WALK", Ex3HudMath.ModeLabel(Ex3FlightMode.Walk, false, out bool c), "walk");
            TestRunner.Assert(!c, "walk no caution");
            TestRunner.AssertEqual("JUMP", Ex3HudMath.ModeLabel(Ex3FlightMode.Jump, false, out c), "jump");
            TestRunner.AssertEqual("HOVER", Ex3HudMath.ModeLabel(Ex3FlightMode.Hover, false, out c), "hover");
            TestRunner.AssertEqual("JET", Ex3HudMath.ModeLabel(Ex3FlightMode.Cruise, false, out c), "cruise displays JET");
            TestRunner.AssertEqual("DASH", Ex3HudMath.ModeLabel(Ex3FlightMode.Dash, false, out c), "dash");
            TestRunner.AssertEqual("SLIDE", Ex3HudMath.ModeLabel(Ex3FlightMode.Slide, false, out c), "slide");
            TestRunner.AssertEqual("SLAM", Ex3HudMath.ModeLabel(Ex3FlightMode.Slam, false, out c), "slam");
            TestRunner.Assert(c, "slam caution");
            TestRunner.AssertEqual("HOT", Ex3HudMath.ModeLabel(Ex3FlightMode.Cruise, true, out c), "overheated overrides cruise");
            TestRunner.Assert(c, "overheated caution");
            TestRunner.AssertEqual("HOT", Ex3HudMath.ModeLabel(Ex3FlightMode.Overheated, false, out c), "overheated enum");
            TestRunner.Assert(c, "overheated enum caution");

            TestRunner.Assert(Ex3HudMath.IsFuelLow(0.20f) && !Ex3HudMath.IsFuelLow(0.25f), "fuel low threshold");
            TestRunner.Assert(Ex3HudMath.IsHeatHigh(0.72f, false) && !Ex3HudMath.IsHeatHigh(0.71f, false), "heat high threshold");
            TestRunner.Assert(Ex3HudMath.IsHeatHigh(0.10f, true), "overheated forces high heat");

            TestRunner.AssertNear(1f, Ex3HudMath.DashPipFill(0, 2, 1f), 1e-5f, "2/2 pip 0 full");
            TestRunner.AssertNear(1f, Ex3HudMath.DashPipFill(1, 2, 1f), 1e-5f, "2/2 pip 1 full");
            TestRunner.AssertNear(1f, Ex3HudMath.DashPipFill(0, 1, 0.4f), 1e-5f, "1/2 pip 0 full");
            TestRunner.AssertNear(0.4f, Ex3HudMath.DashPipFill(1, 1, 0.4f), 1e-5f, "1/2 pip 1 recharging");
            TestRunner.AssertNear(0.75f, Ex3HudMath.DashPipFill(0, 0, 0.75f), 1e-5f, "0/2 pip 0 recharging");
            TestRunner.AssertNear(0f, Ex3HudMath.DashPipFill(1, 0, 0.75f), 1e-5f, "0/2 pip 1 empty");

            TestRunner.AssertEqual("DEFLECT RDY", Ex3HudMath.DeflectState(false, 1f, out bool rdy, out bool dc, out int pct), "deflect ready");
            TestRunner.Assert(rdy && !dc && pct == 100, "deflect ready flags");
            TestRunner.AssertEqual("DEFLECT ON", Ex3HudMath.DeflectState(true, 0.2f, out rdy, out dc, out pct), "deflect active");
            TestRunner.Assert(!rdy && dc, "deflect active flags");
            TestRunner.AssertEqual("DEFLECT ", Ex3HudMath.DeflectState(false, 0.75f, out rdy, out dc, out pct), "deflect charging");
            TestRunner.Assert(!rdy && !dc && pct == 75, "deflect 75% ready");

            TestRunner.AssertNear(0f, Ex3HudMath.ClampFovKick(float.NaN), 1e-5f, "NaN FOV kick clamped to 0");
            TestRunner.AssertNear(18f, Ex3HudMath.ClampFovKick(40f), 1e-5f, "extreme FOV kick clamped");
            TestRunner.AssertNear(0f, Ex3HudMath.PivotLiftOffset(true, 0f), 1e-5f, "grounded default pivot offset 0");
            TestRunner.AssertNear(Ex3HudMath.DefaultAirbornePivotLiftM, Ex3HudMath.PivotLiftOffset(false, 0f), 1e-5f, "airborne gentle pivot lift");
            TestRunner.AssertNear(-0.55f, Ex3HudMath.PivotLiftOffset(true, -0.55f), 1e-5f, "explicit crouch/slide pivot offset respected");

            TestRunner.Assert(Ex3HudMath.ControlHint.Contains("SPACE JUMP/FLY") &&
                              Ex3HudMath.ControlHint.Contains("LMB GUN") &&
                              !Ex3HudMath.ControlHint.Contains(" C "),
                "EX-3 control hint matches conflict-free binds");

            TestRunner.Assert(Ex3HudMath.ShouldCullCockpitExterior(1f, UnitCockpitRide.Commander),
                "1:1 commander exo-cockpit (Ex3Cab) culls enclosing exterior shell");
            TestRunner.Assert(!Ex3HudMath.ShouldCullCockpitExterior(0.45f, UnitCockpitRide.Commander),
                "shared scaled commander bunker (Tank/IFV/Mech) keeps exterior untouched");
            TestRunner.Assert(!Ex3HudMath.ShouldCullCockpitExterior(1f, UnitCockpitRide.Driver),
                "1:1 truck driver cab keeps transparent exterior cab glass untouched");
            TestRunner.Assert(!Ex3HudMath.ShouldCullCockpitExterior(0.30f, UnitCockpitRide.Operator),
                "remote operator console keeps exterior untouched");
        });
    }
}
