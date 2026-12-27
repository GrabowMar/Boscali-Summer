using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Mission.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class GroundDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Ground Vehicle Domain (Specs, Suspension, MW-9 Zubr & QP-4 Karakurt Gaits)");

        TestRunner.Run("GroundSpecs: 12 templates in network order, donors, prefab hashes, models, and bounding radii", () =>
        {
            TestRunner.AssertEqual("ground", GroundSpecs.Subsystem, "One Aircraft subsystem gates every ground vehicle");
            string[] order =
            {
                "BS_HLTCommandPost", "BS_MSVCommandPost", "BS_RK6Lasica", "BS_MW9Zubr", "BS_QP4Karakurt",
                "BS_LDC8Roj", "BS_KolosCruiser", "BS_DLV2Sokolnik", "BS_TK79Sirocco", "BS_BV72Jackal", "BS_KR375Barge",
                "BS_AT86Bulwark"
            };
            string[] donors =
            {
                "HLT-R", "Truck2-R", "AFV8_IFV", "AFV8_IFV", "AFV8_IFV", "Truck2-MLRS", "MBT", "Truck2-L", "AFV8_IFV", "AFV8_IFV", "AFV8_IFV",
                "MBT"
            };
            TestRunner.AssertEqual(order.Length, GroundSpecs.All.Length, "Every template registered");

            var hashes = new HashSet<int>();
            for (int i = 0; i < order.Length; i++)
            {
                GroundSpec spec = GroundSpecs.All[i];
                TestRunner.AssertEqual(order[i], spec.JsonKey, "Network index order matches DESIGN");
                TestRunner.AssertEqual(donors[i], spec.DonorKey, spec.JsonKey + " clones expected donor");
                TestRunner.Assert(hashes.Add(spec.PrefabHash) && spec.PrefabHash != 0, spec.JsonKey + " unique PrefabHash");
                TestRunner.Assert(spec.MassKg > 0f && spec.RideHeightM > 0f && spec.Value > 0f, spec.JsonKey + " positive mass/ride/value");
                TestRunner.Assert(spec.Model.StartsWith(spec.ArtPrefix + ".", StringComparison.Ordinal), spec.JsonKey + " model under art prefix");
                TestRunner.Assert(spec.ArmorTier <= 6f, spec.JsonKey + " armor tier targetable by stock weapons");
            }

            TestRunner.AssertNear(0.9f, GroundSpecs.HltCommandPost.RideHeightM, 1e-4f, "HLT CP ride height");
            TestRunner.AssertNear(1.26f, GroundSpecs.MsvCommandPost.RideHeightM, 1e-4f, "MSV CP ride height");
            TestRunner.AssertEqual("BoscaliSummer.Ground.CpHlt.model", GroundSpecs.HltCommandPost.Model, "HLT CP model");
            TestRunner.AssertEqual("BoscaliSummer.Ground.CpMsv.model", GroundSpecs.MsvCommandPost.Model, "MSV CP model");

            // MW-9 Zubr contract checks
            TestRunner.AssertEqual("mw9", GroundSpecs.Mw9.Id, "MW-9 Id");
            TestRunner.AssertEqual("MW-9 Zubr", GroundSpecs.Mw9.UnitName, "MW-9 UnitName");
            TestRunner.AssertEqual("MW-9", GroundSpecs.Mw9.Code, "MW-9 Code");
            TestRunner.AssertEqual(0x42534738, GroundSpecs.Mw9.PrefabHash, "MW-9 PrefabHash 'BSG8'");
            TestRunner.AssertNear(3.20f, GroundSpecs.Mw9.RideHeightM, 1e-4f, "MW-9 hip ride height");
            TestRunner.AssertNear(GroundSpecs.Mw9.RideHeightM, Mw9Rig.HipHeight, 1e-4f, "MW-9 gait hip height == ride height");
            TestRunner.AssertNear(29000f, GroundSpecs.Mw9.MassKg, 1f, "MW-9 mass");
            TestRunner.AssertNear(52f, GroundSpecs.Mw9.RoadKph, 1e-3f, "MW-9 road speed");
            TestRunner.AssertNear(46f, GroundSpecs.Mw9.OffroadKph, 1e-3f, "MW-9 offroad speed");
            TestRunner.AssertEqual(GroundSpecs.Mw9.JsonKey, ChristmasRules.MechKey, "North Pole workshop spawns MW-9 Zubr");

            // QP-4 Karakurt v3 agile spider robot contract checks
            TestRunner.AssertEqual("qp4", GroundSpecs.Qp4.Id, "QP-4 Id");
            TestRunner.AssertEqual("QP-4 Karakurt", GroundSpecs.Qp4.UnitName, "QP-4 UnitName");
            TestRunner.AssertEqual("QP-4", GroundSpecs.Qp4.Code, "QP-4 Code");
            TestRunner.AssertEqual(0x42534739, GroundSpecs.Qp4.PrefabHash, "QP-4 PrefabHash 'BSG9'");
            TestRunner.AssertNear(1.40f, GroundSpecs.Qp4.RideHeightM, 1e-4f, "QP-4 pelvis ride height");
            TestRunner.AssertNear(2.62f, GroundSpecs.Qp4.HeightM, 1e-4f, "QP-4 mast EO/IR crown height");
            TestRunner.AssertNear(GroundSpecs.Qp4.RideHeightM, Qp4Rig.BodyHeight, 1e-4f, "QP-4 gait body height == ride height");
            TestRunner.AssertNear(12000f, GroundSpecs.Qp4.MassKg, 1f, "QP-4 mass");
            TestRunner.AssertNear(76f, GroundSpecs.Qp4.RoadKph, 1e-3f, "QP-4 road speed");
            TestRunner.AssertNear(68f, GroundSpecs.Qp4.OffroadKph, 1e-3f, "QP-4 offroad speed");

            // ComputeMaxRadius scales properly across IFV, biped walker, agile spider robot, drone carrier, and land cruiser
            TestRunner.AssertNear(0f, GroundSpecs.HltCommandPost.ComputeMaxRadius(), 1e-5f, "CP keeps donor radius");
            float rk6R = GroundSpecs.Rk6.ComputeMaxRadius();
            float mw9R = GroundSpecs.Mw9.ComputeMaxRadius();
            float qp4R = GroundSpecs.Qp4.ComputeMaxRadius();
            float ldc8R = GroundSpecs.Ldc8.ComputeMaxRadius();
            float kolosR = GroundSpecs.Kolos.ComputeMaxRadius();
            TestRunner.Assert(rk6R >= 3.5f && rk6R <= 4.5f, $"RK-6 radius {rk6R:0.##}m");
            TestRunner.Assert(mw9R >= 4.2f && mw9R <= 4.6f, $"MW-9 tall walker radius {mw9R:0.##}m");
            TestRunner.Assert(qp4R >= 3.5f && qp4R <= 3.8f, $"QP-4 agile spider radius {qp4R:0.##}m");
            TestRunner.Assert(ldc8R >= 8.0f && ldc8R <= 9.0f, $"LDC-8 radius {ldc8R:0.##}m");
            TestRunner.Assert(kolosR >= 22.0f && kolosR <= 24.5f, $"Kolos cruiser radius {kolosR:0.##}m");
            TestRunner.AssertNear(11f, GroundSpecs.At86.ComputeMaxRadius(), 1e-4f, "AT-86 is as wide a berth as one of its cars, not as its 85 m");
        });

        TestRunner.Run("GroundCockpits: one shared interior per class at under half size, a cab of its own for every truck and car", () =>
        {
            foreach (GroundSpec spec in GroundSpecs.All)
            {
                TestRunner.Assert(GroundCockpits.TryGet(spec.JsonKey, out GroundCockpit cockpit, out GroundSeat seat), spec.JsonKey + " has an interior");
                TestRunner.Assert(cockpit == spec.Cockpit && cockpit.Model == cockpit.Art + ".model", spec.JsonKey + " takes it from its spec");
                TestRunner.Assert(seat.Kind == GroundSeatKind.Node ? !string.IsNullOrEmpty(seat.Node) : seat.Kind == GroundSeatKind.Cab,
                    spec.JsonKey + " marks the eyes in its own art, or sits in a stock truck");
            }

            // Shared by whole classes, on our own vehicles and on the game's.
            (string key, string art)[] shared =
            {
                ("BS_RK6Lasica", "CockpitsIfv"), ("BS_BV72Jackal", "CockpitsIfv"), ("AFV8_IFV", "CockpitsIfv"), ("6x6_1_IFV", "CockpitsIfv"), ("AFV8_SAM", "CockpitsIfv"),
                ("BS_MW9Zubr", "CockpitsMech"), ("BS_KolosCruiser", "CockpitsBridge"), ("BS_AT86Bulwark", "CockpitsBridge"), ("BS_QP4Karakurt", "CockpitsRemote"), ("UGV1_SAM", "CockpitsRemote"),
                ("MBT", "CockpitsTank"), ("AFV8_APC", "CockpitsApc"), ("6x6_1_APC", "CockpitsApc"),
            };
            foreach ((string key, string art) in shared)
            {
                TestRunner.Assert(GroundCockpits.TryGet(key, out GroundCockpit cockpit, out _), key + " has an interior");
                TestRunner.AssertEqual("BoscaliSummer.Ground." + art + ".model", cockpit.Model, key + " shares its class's interior");
                TestRunner.Assert(cockpit.Scale < 0.5f, key + "'s interior fits into any hull");
            }

            // Trucks and cars have their own, as large as the cab it is.
            var cabs = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in new[] { "HLT-R", "Truck2-R", "BS_LDC8Roj", "BS_DLV2Sokolnik", "BS_TK79Sirocco", "BS_KR375Barge", "LCV45" })
            {
                TestRunner.Assert(GroundCockpits.TryGet(key, out GroundCockpit cockpit, out _), key + " has a cab");
                TestRunner.Assert(cabs.Add(cockpit.Model) && cockpit.Ride == UnitCockpitRide.Driver, key + " has a cab of its own with a driver in it");
            }
            TestRunner.Assert(GroundCockpits.TryGet("Truck2-MLRS", out GroundCockpit mlrs, out _) && GroundCockpits.TryGet("BS_MSVCommandPost", out GroundCockpit post, out _) && mlrs == post,
                "the command post on the game's truck and the truck itself have the same cab");
            TestRunner.Assert(!GroundCockpits.TryGet("SAMTrailer1", out _, out _) && !GroundCockpits.TryGet(null, out _, out _), "a trailer has nobody inside");
        });

        TestRunner.Run("GroundGuns: each fires as fast, as far and as flat as its calibre, and the AI knows what it is for", () =>
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (GroundSpec spec in GroundSpecs.All)
            {
                GroundGun gun = spec.Gun;
                if (gun == null) continue;
                TestRunner.Assert(keys.Add(gun.Key) && gun.Key.StartsWith("WI_BS_", StringComparison.Ordinal), spec.JsonKey + " has a weapon info of its own");
                TestRunner.AssertNear(60f, gun.IntervalS * gun.RateRpm, 1e-3f, gun.Key + " interval follows its rate");
                TestRunner.Assert(gun.Rounds > 0 && gun.RateRpm > 0f && gun.VelocityMs > 500f && gun.Pierce > gun.Blast, gun.Key + " is a gun");
                TestRunner.Assert(gun.LifeS * gun.VelocityMs > gun.RangeM, gun.Key + " rounds live long enough to reach its range");
                TestRunner.Assert(gun.SpreadMs / gun.VelocityMs * gun.RangeM < 10f, gun.Key + " spread at full range stays within the size of an aircraft");
                // Unit control fires a fast short-ranged gun by itself once it is this good against missiles; these are the player's.
                TestRunner.Assert(gun.IntervalS > 0.1f || gun.AntiMissile < 0.35f, gun.Key + " waits for the player's trigger");
            }
            TestRunner.AssertEqual(3, keys.Count, "TK-79, KR-375 and AT-86 carry another calibre than their donor");
            TestRunner.Assert(GroundGuns.Tk79Hmg.Pierce < GroundGuns.Kr375Twin23.Pierce && GroundGuns.Tk79Hmg.Blast < GroundGuns.Kr375Twin23.Blast, "23 mm hits harder than 14.5 mm");
            TestRunner.Assert(GroundGuns.Kr375Twin23.Pierce < GroundGuns.At86Dp57.Pierce && GroundGuns.Kr375Twin23.Blast < GroundGuns.At86Dp57.Blast, "57 mm hits harder than 23 mm");
            // The mod's air defence maps count a gun from 0.55 against aircraft.
            TestRunner.Assert(GroundGuns.Kr375Twin23.AntiAir >= 0.55f && GroundGuns.Tk79Hmg.AntiAir < 0.55f, "the Barge is an anti-aircraft gun, the Sirocco is not");
        });

        TestRunner.Run("GroundGunSector: a gun stops short of its own cab, is led up to it, and is free elsewhere", () =>
        {
            GroundGunSector[] cab = GroundSpecs.Kr375.GunStops;
            TestRunner.AssertNear(-8f, GroundGunSector.Limit(90f, -8f, null), 1e-5f, "no sectors, no stop");
            for (float traverse = -28f; traverse <= 28f; traverse += 2f)
                TestRunner.AssertNear(13f, GroundGunSector.Limit(traverse, -8f, cab), 1e-3f, $"over the cab at {traverse} deg");
            TestRunner.AssertNear(0f, GroundGunSector.Limit(180f, 0f, cab), 1e-5f, "sides up: level astern");
            TestRunner.AssertNear(-8f, GroundGunSector.Limit(180f, -8f, cab), 1e-5f, "sides down: eight degrees below level astern");
            TestRunner.AssertNear(GroundGunSector.Limit(-20f, -8f, cab), GroundGunSector.Limit(340f, -8f, cab), 1e-4f, "340 degrees is 20 to the left");
            foreach (GroundSpec spec in GroundSpecs.All)
            {
                if (spec.GunStops == null) continue;
                foreach (GroundGunSector sector in spec.GunStops)
                    for (float free = -8f; free <= 0f; free += 4f)
                    {
                        TestRunner.Assert(GroundGunSector.Limit(sector.CentreDeg, free, spec.GunStops) >= sector.MinElevationDeg - 1e-3f, spec.JsonKey + " keeps clear of its own body");
                        TestRunner.AssertNear(GroundGunSector.Limit(sector.CentreDeg + 31f, free, spec.GunStops), GroundGunSector.Limit(sector.CentreDeg - 31f, free, spec.GunStops), 1e-3f,
                            spec.JsonKey + " stops the same on both sides");
                    }
                // The stop never jumps: a turret that traverses at 95 deg/s would drag its barrel through the cab.
                for (float traverse = -180f; traverse < 180f; traverse += 0.5f)
                {
                    float step = Math.Abs(GroundGunSector.Limit(traverse + 0.5f, -8f, spec.GunStops) - GroundGunSector.Limit(traverse, -8f, spec.GunStops));
                    TestRunner.Assert(step <= 1f, $"{spec.JsonKey} stop moves by {step:0.##} deg within half a degree at {traverse}");
                }
            }
        });

        TestRunner.Run("AT-86 train: at rest its five cars stand coupled in one line over the ground, on track from end to end", () =>
        {
            var way = new TrainWay();
            Vec3 ahead = Vec3.FromHeading(30f), at = new Vec3(400f, 20f, -70f);
            Func<Vec3, float> hillside = p => 20f + 0.1f * (p - at).Horizontal.Length;
            way.Step(at, ahead, hillside);
            var cars = new TrainStand[TrainCar.All.Length];
            way.Stand(cars);
            for (int i = 0; i < cars.Length; i++)
            {
                TrainCar car = TrainCar.All[i];
                Vec3 middle = at - ahead * ((car.Front + car.Rear) * 0.5f);
                TestRunner.Assert((cars[i].Middle - middle).Horizontal.Length < 0.5f, $"car {i + 1} stands behind the first");
                TestRunner.AssertNear(hillside(cars[i].Middle), cars[i].Middle.Y, 0.05f, $"car {i + 1} stands on the hillside");
                TestRunner.Assert(Vec3.Dot(cars[i].Forward.Horizontal.Normalized, ahead) > 0.9999f && cars[i].Forward.Y < 0f, $"car {i + 1} points downhill like the first");
                if (i > 0) TestRunner.AssertNear(TrainCar.DrawbarM, TrainRun.Coupling(cars, i), 0.03f, $"cars {i} and {i + 1} are coupled");
            }
            TestRunner.Assert(way.NewestPanel - way.OldestPanel < TrainWay.Panels, "no more track than there are panels for");
            TestRunner.Assert((way.NewestPanel + 1) * TrainWay.PanelM - way.Head >= TrainWay.AheadM, "the plough stands over track");
            TestRunner.Assert(way.Head - way.OldestPanel * TrainWay.PanelM >= 77.1f + 3f, "the last wheel stands on track");
        });

        TestRunner.Run("AT-86 train: every bogie runs where the first one ran, through hard bends and at every frame rate", () =>
        {
            foreach (float seconds in new[] { 1f / 144f, 1f / 60f, 1f / 20f })
            {
                var run = new TrainRun(seconds);
                run.Drive(10f, 8f, 0f);
                run.Drive(20f, 10f, 1f);
                run.Drive(12f, 20f, -1f);
                run.Drive(8f, 30f, 0f);
                run.Drive(3f, 0f, 1f);
                TestRunner.Assert(run.OffTrack < 0.02f, $"a bogie ran {run.OffTrack:0.###} m beside the first one's way at {seconds:0.000} s");
                TestRunner.Assert(run.OffRail < 0.05f, $"the bent panels lie {run.OffRail:0.###} m beside the way");
                TestRunner.Assert(run.BogieDeg < 12f, $"a bogie turned {run.BogieDeg:0.#} deg under its car");
                TestRunner.Assert(run.Widest < 0.95f && run.Closest > 0.55f, $"couplings between {run.Closest:0.##} and {run.Widest:0.##} m");
                TestRunner.Assert(run.Jerk < 2.5f * seconds, $"a bogie jumped by {run.Jerk:0.###} m in a frame of {seconds:0.000} s");
                TestRunner.AssertEqual(1, run.Way.Laid, "driving never lays the way anew");
            }
        });

        TestRunner.Run("AT-86 train: it backs up along its own track, stands still at rest, and is laid anew where it is put", () =>
        {
            var run = new TrainRun(1f / 50f);
            run.Drive(12f, 10f, 0f);
            run.Drive(5f, 10f, 1f);
            run.Drive(5f, 10f, -1f);
            run.Drive(1f, 0f, 0f);
            double furthest = run.Way.Head;
            run.Drive(30f, -6f, 1f);
            TestRunner.AssertNear((float)furthest - 180f, (float)run.Way.Head, 3f, "metres of way stay with their place");
            TestRunner.Assert(run.OffTrace < 0.6f, $"backing up it left its track by {run.OffTrace:0.##} m, whatever the driver steers");
            TestRunner.Assert(run.Widest < 0.95f && run.Jerk < 0.05f, $"couplings up to {run.Widest:0.##} m, jump {run.Jerk:0.###} m");

            run.Drive(1f, 0f, 0f);
            Vec3 home = run.At, last = run.Way.Behind(77.1f);
            for (int i = 0; i < 500; i++)
            {
                float wobble = 0.004f * ((i * 7 % 5) - 2) / 2f;
                run.Way.Step(home + new Vec3(wobble, -wobble, wobble), run.Ahead, _ => 0f);
                TestRunner.Assert((run.Way.Behind(77.1f) - last).Length < 0.02f, "the springs' last tremble does not move the last car");
            }

            run.Way.Step(home + new Vec3(500f, 0f, 0f), new Vec3(0f, 0f, 1f), _ => 0f);
            TestRunner.AssertEqual(2, run.Way.Laid, "put down elsewhere it lies in one line again");
            TestRunner.Assert((run.Way.Behind(77.1f) - (home + new Vec3(500f, 0f, -77.1f))).Length < 0.05f, "straight behind its new place");
            run.Way.Step(home + new Vec3(504f, 0f, 0f), new Vec3(0f, 0f, 1f), _ => 0f);
            TestRunner.AssertEqual(3, run.Way.Laid, "pushed four metres to the side, too");
            run.Way.Step(home + new Vec3(504f, 0f, 0f), new Vec3(1f, 0f, 0f), _ => 0f);
            TestRunner.AssertEqual(4, run.Way.Laid, "and turned across its rails on the spot");
            TestRunner.Assert((run.Way.Behind(77.1f) - (home + new Vec3(504f - 77.1f, 0f, 0f))).Length < 0.05f, "it follows its nose");
        });

        TestRunner.Run("AT-86 train: the track comes out of the ground before the plough and goes back behind the last wheel", () =>
        {
            var run = new TrainRun(1f / 50f);
            for (int i = 0; i < 400; i++)
            {
                run.Drive(0.02f, 7f, 0.3f);
                float before = 0f;
                for (long panel = run.Way.OldestPanel; panel <= run.Way.NewestPanel; panel++)
                {
                    double near = run.Way.Head - panel * (double)TrainWay.PanelM, far = near - TrainWay.PanelM; // of its ends, behind the bogie
                    float sunk = run.Way.Sunk(panel);
                    TestRunner.Assert(sunk >= 0f && sunk <= 1f, "a panel is somewhere between the ground and its place");
                    if (near >= TrainWay.SinkM - TrainWay.AheadM && far <= 81f) TestRunner.AssertNear(0f, sunk, 1e-4f, $"a wheel on the panel {near:0.0} to {far:0.0} m behind the bogie");
                    if (panel > run.Way.OldestPanel + 1) TestRunner.Assert(sunk >= before - 1e-4f || far > 70f, "the newest come out one after the other");
                    before = sunk;
                }
                TestRunner.Assert(run.Way.Sunk(run.Way.OldestPanel - 1) >= 1f && run.Way.Sunk(run.Way.NewestPanel + 1) >= 1f, "no panel is missed");
            }
        });

        TestRunner.Run("AT-86 train: no turning on the spot, wide curves at speed, and no point it circles for ever", () =>
        {
            var helm = new TrainHelm();
            TestRunner.Assert(helm.LimitDegPerS(0f) <= 2f, "at a standstill it hardly turns");
            for (float speed = 3f; speed <= 30f; speed += 3f)
            {
                float radius = speed / (helm.LimitDegPerS(speed) * MathF.PI / 180f);
                TestRunner.Assert(radius >= TrainHelm.RadiusM - 0.01f && speed * speed / radius <= TrainHelm.SidewaysMps2 + 0.01f, $"{speed} m/s in a curve of {radius:0} m");
            }

            // The game's drivers steer straight at a point and are there within 20 m.
            foreach (float speed in new[] { 5f, 8.3f, 14f })
                foreach (float aside in new[] { 25f, 35f, 50f, 80f })
                {
                    var run = new TrainRun(1f / 50f);
                    run.Drive(2f, speed, 0f);
                    Vec3 goal = run.At + new Vec3(aside, 0f, 0f);
                    float seconds = 0f;
                    while ((goal - run.At).Length > 20f && seconds < 120f)
                    {
                        float off = TrainWay.Wrap(TrainWay.Heading(goal - run.At) - TrainWay.Heading(run.Ahead)) * 180f / MathF.PI;
                        run.Drive(0.02f, speed, Math.Clamp(off, -10f, 10f) / 10f);
                        seconds += 0.02f;
                    }
                    TestRunner.Assert(seconds < 60f, $"{seconds:0} s to a point {aside} m aside at {speed} m/s");
                }

            var still = new TrainRun(1f / 50f);
            still.Drive(120f, 0f, 1f);
            TestRunner.Assert(still.Way.AcrossDeg(still.Ahead) < TrainWay.WidestDeg + 1f && still.Way.Laid == 1, "with the wheel held over at a standstill it stays on its rails");
        });

        TestRunner.Run("AT-86 train: under the game's own steering torque it neither weaves along a winding road nor jumps", () =>
        {
            var road = new Vec3[40];
            for (int i = 0; i < road.Length; i++) road[i] = new Vec3(100f + 60f * MathF.Sin(i * 0.2f), 0f, -50f + i * 20f);
            foreach (float speed in new[] { 6f, 12f })
                foreach (float gain in new[] { 2.8f, 10f }) // rad/s2 at full wheel: what we do not know of the game
                {
                    var run = new TrainRun(1f / 50f);
                    int weaves = run.Follow(road, speed, gain);
                    TestRunner.Assert(weaves <= 3, $"it swung from side to side {weaves} times at {speed} m/s, gain {gain}");
                    TestRunner.Assert(run.Jerk < 0.05f && run.Widest < 1.15f, $"jump {run.Jerk:0.###} m, couplings up to {run.Widest:0.##} m at {speed} m/s, gain {gain}");
                    TestRunner.AssertEqual(1, run.Way.Laid, "driving never lays the way anew");
                }
        });

        TestRunner.Run("GroundSuspension: Vanilla sag, spring/damper scaling across every ground vehicle", () =>
        {
            TestRunner.AssertNear(0.1962f, GroundSuspension.Sag, 1e-3f, "stock sag g/50");
            GroundSuspension afv8 = GroundSuspension.Size(1.6f, 30000f);
            TestRunner.AssertNear(1.5e6f, afv8.SpringRate, 1f, "AFV8 spring rate");
            TestRunner.AssertNear(1.5e5f, afv8.DampingRate, 1f, "AFV8 damping rate");
            TestRunner.AssertNear(1.7962f, afv8.Travel, 1e-3f, "AFV8 travel");

            foreach (GroundSpec spec in GroundSpecs.All)
            {
                GroundSuspension s = GroundSuspension.Size(spec.RideHeightM, spec.MassKg);
                TestRunner.AssertNear(spec.RideHeightM, GroundSuspension.RestHeight(s.Travel, s.SpringRate, spec.MassKg), 1e-3f,
                    spec.JsonKey + " rests at ride height");
                TestRunner.Assert(spec.RideHeightM < 2f * s.Travel, spec.JsonKey + " inside active spring band");
                double zeta = s.DampingRate / (2.0 * Math.Sqrt((double)s.SpringRate * spec.MassKg));
                TestRunner.Assert(Math.Abs(zeta - 0.354) < 0.01, $"{spec.JsonKey} damping ratio zeta={zeta:0.###}");
            }

            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => GroundSuspension.Size(0f, 1000f), "zero ride height rejected");
            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => GroundSuspension.Size(1f, -5f), "negative mass rejected");
        });

        TestRunner.Run("MW-9 Zubr rig: exact KneeReachMin/Max and rest-pose kinematic closure", () =>
        {
            TestRunner.AssertNear(1.1255f, Mw9Rig.KneeReachMin, 2e-4f, "Mw9Rig.KneeReachMin at KneeMin=-28 deg");
            TestRunner.AssertNear(2.0370f, Mw9Rig.KneeReachMax, 2e-4f, "Mw9Rig.KneeReachMax at KneeMax=+48 deg");

            var walker = new Mw9Walker();
            Mw9Pose rest = walker.Step(1f / 60f, 0f, 0f);
            TestRunner.Assert(rest.Left.Planted && rest.Right.Planted && rest.Left.Within && rest.Right.Within, "rest feet planted and within limits");
            TestRunner.AssertNear(0f, rest.Left.Hip, 0.05f, "rest hip delta ~ 0");
            TestRunner.AssertNear(0f, rest.Left.Knee, 0.05f, "rest knee delta ~ 0");
            TestRunner.AssertNear(0f, rest.Left.Ankle, 0.05f, "rest ankle delta ~ 0");
            TestRunner.AssertNear(0f, rest.Left.Toe, 0.05f, "rest toe delta ~ 0");
            TestRunner.AssertNear(-Mw9Rig.HalfSpan, rest.Left.X, 1e-4f, "left foot rest X");
            TestRunner.AssertNear(Mw9Rig.HalfSpan, rest.Right.X, 1e-4f, "right foot rest X");
            TestRunner.AssertNear(-Mw9Rig.HipHeight + Mw9Rig.PivotHeight, rest.Left.Y, 1e-4f, "foot rest Y");
            TestRunner.AssertNear(Mw9Rig.RestReach, rest.Left.Z, 1e-4f, "foot rest Z");
        });

        TestRunner.Run("MW-9 Zubr gait: zero planted slip and all joints within limits across stand/walk/52 kph sprint/turn/reverse", () =>
        {
            (float Speed, float Yaw, float Seconds)[] drive =
            {
                (0f, 0f, 1f), (2f, 0f, 4f), (14.44f, 0f, 6f), (0f, 0f, 5f), (0f, 40f, 4f), (-3f, 0f, 4f),
                (13.0f, 25f, 5f), (3.5f, -30f, 4f), (0f, 0f, 3f),
            };
            foreach (float dt in new[] { 1f / 60f, 1f / 30f })
            {
                var hull = new Mw9Hull();
                foreach (var (speed, yaw, seconds) in drive) hull.Drive(seconds, dt, speed, yaw);
            }
        });

        TestRunner.Run("MW-9 Zubr gait: longer strides with speed at under two steps/s, flight phase only when running", () =>
        {
            float last = 0f;
            foreach (float speed in new[] { 2f, 3.5f, 5f, 8f, 12.5f, 14.44f })
            {
                var hull = new Mw9Hull();
                hull.Drive(6f, 1f / 60f, speed, 0f);
                hull.Flight = hull.Steps = 0;
                hull.Drive(10f, 1f / 60f, speed, 0f);
                float rate = hull.Steps / 10f, cycle = speed * 2f / rate;
                TestRunner.Assert(rate <= 2f, $"MW-9 {speed} m/s: {rate:0.00} steps/s");
                TestRunner.Assert(cycle > last + 0.5f, $"MW-9 {speed} m/s: {cycle:0.0} m/cycle after {last:0.0}");
                TestRunner.Assert((speed < 4f) == (hull.Flight == 0), $"MW-9 {speed} m/s: {hull.Flight} flight frames");
                last = cycle;
            }
        });

        TestRunner.Run("MW-9 Zubr gait: hull jump recovery preserves run pace and lean, and stopping settles to home", () =>
        {
            var walker = new Mw9Walker();
            Mw9Pose before = default;
            for (int i = 0; i < 180; i++) before = walker.Step(1f / 60f, 13.5f, 0f, 0f, 13.5f / 60f, 0f);
            Mw9Pose after = walker.Step(1f / 60f, 13.5f, 0f, 0f, 40f, 0f);
            TestRunner.Assert(walker.Stepping && walker.Pace > 13f, $"MW-9 still running after jump, pace {walker.Pace:0.0}");
            TestRunner.AssertNear(before.Lean, after.Lean, 0.5f, "MW-9 keeps lean across jump");

            var hull = new Mw9Hull();
            hull.Drive(5f, 1f / 60f, 13.5f, 0f);
            hull.Drive(3.5f + 2.5f, 1f / 60f, 0f, 0f);
            TestRunner.Assert(!hull.Stepping, "MW-9 settles to stationary stand");
            foreach ((Mw9Leg leg, float side) in new[] { (hull.Pose.Left, -1f), (hull.Pose.Right, 1f) })
            {
                TestRunner.Assert(leg.Planted, "MW-9 settled foot planted");
                TestRunner.AssertNear(side * Mw9Rig.HalfSpan, leg.X, 0.16f, "MW-9 settled foot X under hip");
                TestRunner.AssertNear(Mw9Rig.RestReach, leg.Z, 0.16f, "MW-9 settled foot Z at rest reach");
            }
        });

        TestRunner.Run("QP-4 Karakurt IK/FK: Unity left-handed AngleAxis FK matches 3-DOF analytic IK to < 1 mm across all 4 legs", () =>
        {
            Qp4LegId[] legs = { Qp4LegId.FL, Qp4LegId.FR, Qp4LegId.RL, Qp4LegId.RR };
            foreach (Qp4LegId id in legs)
            {
                Qp4Rig.GetRestFoot(id, out float rx, out float ry, out float rz);
                Qp4Leg restLeg = Qp4Spider.SolveLeg(id, rx, ry, rz, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, true);
                TestRunner.Assert(restLeg.Within, $"QP-4 {id} rest pose within limits");
                TestRunner.AssertNear(0f, restLeg.Yaw, 0.02f, $"QP-4 {id} rest yaw == 0");
                TestRunner.AssertNear(0f, restLeg.Femur, 0.02f, $"QP-4 {id} rest femur delta == 0");
                TestRunner.AssertNear(0f, restLeg.Knee, 0.02f, $"QP-4 {id} rest knee delta == 0");
                var (fkRestX, fkRestY, fkRestZ) = Qp4Hull.ForwardKinematics(id, restLeg, 0f, 0f, 0f, 0f, 0f, 0f);
                float restErr = Dist3(fkRestX, fkRestY, fkRestZ, rx, ry, rz);
                TestRunner.Assert(restErr < 0.001f, $"QP-4 {id} rest FK==IK err {restErr * 1000f:0.###} mm < 1 mm");

                // Verify sign conventions explicitly: +Femur raises knee (+Y) and +Yaw turns u0 around Vector3.up
                var raisedLeg = new Qp4Leg(0f, 10f, -10f, 0f, 0f, rx, ry, rz, true, true);
                Qp4Hull.ForwardKneeAndFoot(id, raisedLeg, out _, out float kneeUpY, out _, out _, out _, out _);
                Qp4Hull.ForwardKneeAndFoot(id, restLeg, out _, out float kneeRestY, out _, out _, out _, out _);
                TestRunner.Assert(kneeUpY > kneeRestY + 0.15f, $"QP-4 {id} +Femur around Cross(u0,up) raises knee (+Y)");

                // Dense 3D workspace sweep with tilted & offset pelvis
                foreach (float dx in new[] { -0.45f, -0.15f, 0f, 0.20f, 0.45f })
                foreach (float dy in new[] { -0.15f, 0f, 0.20f, 0.38f })
                foreach (float dz in new[] { -0.55f, -0.20f, 0f, 0.25f, 0.55f })
                {
                    float px = 0.03f, py = -0.02f, pz = 0.02f;
                    float pitch = 2.4f, yaw = -1.8f, roll = 1.9f;
                    float tx = rx + dx, ty = ry + dy, tz = rz + dz;
                    Qp4Leg solved = Qp4Spider.SolveLeg(id, tx, ty, tz, px, py, pz, pitch, yaw, roll, 0f, 0f, dy <= 0f);
                    if (!solved.Reached) continue;
                    var (fkX, fkY, fkZ) = Qp4Hull.ForwardKinematics(id, solved, px, py, pz, pitch, yaw, roll);
                    float err = Dist3(fkX, fkY, fkZ, tx, ty, tz);
                    TestRunner.Assert(err < 0.001f,
                        $"QP-4 {id} FK==IK err {err * 1000f:0.###} mm at offset ({dx:0.00},{dy:0.00},{dz:0.00})");
                }
            }
        });

        TestRunner.Run("QP-4 Karakurt gait: idle 3-axis breathing, zero slip (< 5 mm) and joint limits across walk, 76 kph sprint, turn, reverse, strafe & curve", () =>
        {
            // Verify stationary idle 3-axis breathing/crouch sway keeps all 4 feet planted without slipping
            var idleSpider = new Qp4Spider();
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < 240; i++)
            {
                Qp4Pose p = idleSpider.Step(1f / 60f, 0f, 0f);
                TestRunner.Assert(!idleSpider.Stepping, "stationary spider does not step during idle breathing");
                TestRunner.Assert(p.FL.Planted && p.FR.Planted && p.RL.Planted && p.RR.Planted, "all 4 feet planted in idle");
                if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
                if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
            }
            TestRunner.Assert(maxX - minX > 0.005f && maxY - minY > 0.005f && maxZ - minZ > 0.005f,
                "stationary spider exhibits 3-axis breathing/crouch sway");

            // Full driving manoeuvre matrix including 76 km/h (21.11 m/s) sprint, spot turns, reverse, strafe, and fast curves
            (float Speed, float Strafe, float Yaw, float Seconds)[] drive =
            {
                (0f, 0f, 0f, 1.5f),
                (1.6f, 0f, 0f, 3.5f),       // slow creep (duty ~0.70)
                (6.8f, 0f, 0f, 4.0f),       // medium walk/trot (duty ~0.56)
                (21.11f, 0f, 0f, 5.5f),     // 76 km/h agile spider sprint (duty ~0.39)
                (0f, 0f, 0f, 3.5f),         // brake to stop
                (0f, 0f, 50f, 4.0f),        // fast spot turn right
                (0f, 0f, -50f, 3.5f),       // fast spot turn left
                (-5.5f, 0f, 0f, 4.0f),      // reverse
                (0f, 4.2f, 0f, 3.5f),       // pure lateral spider strafe
                (18.0f, 0f, 28f, 4.5f),     // high-speed curved sprint right
                (8.5f, -1.5f, -34f, 4.0f),  // oblique turn left
                (0f, 0f, 0f, 3.5f),         // final stop & settle
            };

            foreach (float dt in new[] { 1f / 60f, 1f / 30f })
            {
                var hull = new Qp4Hull();
                foreach (var (speed, strafe, yaw, seconds) in drive)
                    hull.Drive(seconds, dt, speed, strafe, yaw);
            }
        });

        TestRunner.Run("QP-4 Karakurt gait: diagonal tetrapod duty transitions, hull jump recovery, and settle to home", () =>
        {
            // Creep/walk keeps >= 2 feet planted every frame; 76 km/h sprint enters dynamic trot suspension phase (< 2 planted)
            var creepHull = new Qp4Hull();
            creepHull.Drive(3f, 1f / 60f, 2.0f, 0f, 0f);
            creepHull.SuspensionFrames = 0;
            creepHull.Drive(5f, 1f / 60f, 2.0f, 0f, 0f);
            TestRunner.AssertEqual(0, creepHull.SuspensionFrames, "slow creep always keeps >= 2 feet planted (duty ~0.70)");

            var sprintHull = new Qp4Hull();
            sprintHull.Drive(4f, 1f / 60f, 21.11f, 0f, 0f);
            sprintHull.SuspensionFrames = 0;
            sprintHull.Drive(4f, 1f / 60f, 21.11f, 0f, 0f);
            TestRunner.Assert(sprintHull.SuspensionFrames > 0, "76 km/h sprint reaches dynamic trot suspension phase (duty 0.39)");

            // Hull jump recovery during 76 km/h sprint
            var spider = new Qp4Spider();
            for (int i = 0; i < 180; i++) spider.Step(1f / 60f, 21.11f, 0f, 0f, 21.11f / 60f, 0f);
            Qp4Pose jumped = spider.Step(1f / 60f, 21.11f, 0f, 0f, 40f, 0f);
            TestRunner.Assert(spider.Stepping && spider.Pace > 19f, $"QP-4 keeps sprinting across hull jump, pace {spider.Pace:0.0}");
            TestRunner.Assert(jumped.FL.Within && jumped.FR.Within && jumped.RL.Within && jumped.RR.Within,
                "all 4 legs within limits right after hull jump");

            // Settle to home after 76 km/h sprint
            sprintHull.Drive(4.2f + 2.5f, 1f / 60f, 0f, 0f, 0f);
            TestRunner.Assert(!sprintHull.Stepping, "QP-4 settles cleanly to stationary stand");
            foreach (Qp4LegId id in new[] { Qp4LegId.FL, Qp4LegId.FR, Qp4LegId.RL, Qp4LegId.RR })
            {
                Qp4Leg leg = sprintHull.Pose.GetLeg(id);
                Qp4Rig.GetRestFoot(id, out float rx, out float ry, out float rz);
                TestRunner.Assert(leg.Planted, $"QP-4 settled {id} planted");
                TestRunner.AssertNear(rx, leg.X, 0.12f, $"QP-4 settled {id} X at rest");
                TestRunner.AssertNear(ry, leg.Y, 0.01f, $"QP-4 settled {id} Y at ground ankle height");
                TestRunner.AssertNear(rz, leg.Z, 0.12f, $"QP-4 settled {id} Z at rest");
            }
        });

        TestRunner.Run("Ground BSA & BSMP v2 contract: shipped ground-mw9.bsa and ground-qp4.bsa match GroundMw9/GroundQp4 nodes, pivots & 1024 BSC3 maps", () =>
        {
            TestRunner.Assert(!File.Exists(TestRepo.Path("assets", "ground-tw7.bsa")), "retired ground-tw7.bsa removed from assets/");
            TestRunner.Assert(File.Exists(TestRepo.Path("assets", "ground-mw9.bsa")), "ground-mw9.bsa exists");
            TestRunner.Assert(File.Exists(TestRepo.Path("assets", "ground-qp4.bsa")), "ground-qp4.bsa exists");

            var index = new BsaIndex();
            index.Mount(TestRepo.Path("assets"), problem => throw new InvalidDataException(problem));
            TestRunner.Assert(!index.TryGet("BoscaliSummer.Ground.Tw7.model", out _), "no retired Tw7 model entry");

            foreach (GroundSpec spec in new[] { GroundSpecs.Mw9, GroundSpecs.Qp4 })
            {
                foreach (string suffix in new[] { ".body_b", ".body_n", ".body_m" })
                {
                    byte[] tex = index.ReadBytes(spec.ArtPrefix + suffix, 32 * 1024 * 1024);
                    TestRunner.Assert(tex != null && tex.Length > 16, spec.ArtPrefix + suffix + " packed");
                    TestRunner.AssertEqual(0x33435342, BitConverter.ToInt32(tex, 0), spec.ArtPrefix + suffix + " is BSC3 DXT5");
                    TestRunner.AssertEqual(1024, BitConverter.ToInt32(tex, 4), spec.ArtPrefix + suffix + " width 1024");
                    TestRunner.AssertEqual(1024, BitConverter.ToInt32(tex, 8), spec.ArtPrefix + suffix + " height 1024");
                }
            }

            Dictionary<string, (string Parent, float X, float Y, float Z)> mw9Nodes = ReadBsmpNodes(
                index.ReadBytes(GroundSpecs.Mw9.Model, 32 * 1024 * 1024), out int mw9DrawnTris);
            TestRunner.Assert(mw9DrawnTris >= 9500 && mw9DrawnTris <= 11800, $"MW-9 BSMP drawn tris {mw9DrawnTris} in budget");
            string[] mw9Required =
            {
                "mw9", "pelvis", "turret", "gun", "muzzle_0", "muzzle_1", "muzzle_2", "muzzle_3",
                "launcher", "cell_0", "cell_1", "cell_2", "cell_3", "sensor_head", "sensor",
                "thigh_L", "thigh_R", "shin_L", "shin_R", "foot_L", "foot_R", "toe_L", "toe_R",
                "piston_knee_L", "piston_knee_R", "piston_knee_L_rod", "piston_knee_R_rod",
                "piston_toe_L", "piston_toe_R", "piston_toe_L_rod", "piston_toe_R_rod",
                "col_torso", "col_launcher", "col_arm_L", "col_arm_R", "col_pelvis", "col_legs"
            };
            foreach (string n in mw9Required)
                TestRunner.Assert(mw9Nodes.ContainsKey(n), "MW-9 BSMP contains required node " + n);
            TestRunner.AssertNear(Mw9Rig.HipHeight, mw9Nodes["pelvis"].Y, 1e-3f, "MW-9 pelvis local Y == HipHeight");
            TestRunner.AssertNear(Mw9Rig.WaistUp, mw9Nodes["turret"].Y, 1e-3f, "MW-9 turret local Y == WaistUp");
            TestRunner.AssertNear(Mw9Rig.HalfSpan, mw9Nodes["thigh_R"].X, 1e-3f, "MW-9 thigh_R local X == HalfSpan");

            Dictionary<string, (string Parent, float X, float Y, float Z)> qp4Nodes = ReadBsmpNodes(
                index.ReadBytes(GroundSpecs.Qp4.Model, 32 * 1024 * 1024), out int qp4DrawnTris);
            TestRunner.Assert(qp4DrawnTris >= 10500 && qp4DrawnTris <= 13500, $"QP-4 BSMP drawn tris {qp4DrawnTris} in budget");
            string[] qp4Required =
            {
                "qp4", "pelvis", "turret", "gun", "muzzle_0", "muzzle_1",
                "launcher", "cell_0", "cell_1", "cell_2", "cell_3", "cell_4", "cell_5", "sensor",
                "coxa_FL", "coxa_FR", "coxa_RL", "coxa_RR",
                "femur_FL", "femur_FR", "femur_RL", "femur_RR",
                "tibia_FL", "tibia_FR", "tibia_RL", "tibia_RR",
                "foot_FL", "foot_FR", "foot_RL", "foot_RR",
                "piston_femur_FL", "piston_femur_FR", "piston_femur_RL", "piston_femur_RR",
                "piston_femur_FL_rod", "piston_femur_FR_rod", "piston_femur_RL_rod", "piston_femur_RR_rod",
                "piston_tibia_FL", "piston_tibia_FR", "piston_tibia_RL", "piston_tibia_RR",
                "piston_tibia_FL_rod", "piston_tibia_FR_rod", "piston_tibia_RL_rod", "piston_tibia_RR_rod",
                "col_hull", "col_turret", "col_launcher", "col_leg_FL", "col_leg_FR", "col_leg_RL", "col_leg_RR"
            };
            foreach (string n in qp4Required)
                TestRunner.Assert(qp4Nodes.ContainsKey(n), "QP-4 BSMP contains required node " + n);
            TestRunner.AssertNear(Qp4Rig.BodyHeight, qp4Nodes["pelvis"].Y, 1e-3f, "QP-4 pelvis local Y == BodyHeight");
            TestRunner.AssertNear(Qp4Rig.WaistUp, qp4Nodes["turret"].Y, 1e-3f, "QP-4 turret local Y == WaistUp");
            TestRunner.AssertNear(Qp4Rig.HipX, qp4Nodes["coxa_FR"].X, 1e-3f, "QP-4 coxa_FR local X == HipX");
            TestRunner.AssertNear(Qp4Rig.HipY, qp4Nodes["coxa_FR"].Y, 1e-3f, "QP-4 coxa_FR local Y == HipY");
            TestRunner.AssertNear(Qp4Rig.HipZ, qp4Nodes["coxa_FR"].Z, 1e-3f, "QP-4 coxa_FR local Z == HipZ");
            TestRunner.Assert(qp4Nodes["piston_tibia_FR_rod"].Y > 0.28f, "QP-4 dorsal stick-ram rod pins into upper knee bellcrank horn (>0.28 m local Y)");
        });

        TestRunner.EndSuite();
    }

    private static Dictionary<string, (string Parent, float X, float Y, float Z)> ReadBsmpNodes(byte[] data, out int drawnTris)
    {
        TestRunner.Assert(data != null && data.Length > 16, "BSMP payload non-empty");
        Stream stream = new MemoryStream(data, false);
        if (data[0] == 0x1f && data[1] == 0x8b) stream = new GZipStream(stream, CompressionMode.Decompress);
        using var input = new BinaryReader(stream);
        TestRunner.AssertEqual(0x504D5342, input.ReadInt32(), "BSMP magic");
        TestRunner.AssertEqual(2, input.ReadInt32(), "BSMP version 2");
        int matCount = input.ReadInt32();
        for (int i = 0; i < matCount; i++)
        {
            input.ReadString();
            for (int f = 0; f < 6; f++) input.ReadSingle();
            input.ReadBoolean();
        }
        int count = input.ReadInt32();
        var names = new List<string>(count);
        var map = new Dictionary<string, (string Parent, float X, float Y, float Z)>(StringComparer.Ordinal);
        drawnTris = 0;
        for (int n = 0; n < count; n++)
        {
            string name = input.ReadString();
            int parent = input.ReadInt32();
            float x = input.ReadSingle(), y = input.ReadSingle(), z = input.ReadSingle();
            TestRunner.Assert(parent < names.Count, "BSMP node " + name + " follows parent");
            names.Add(name);
            map[name] = (parent < 0 ? null : names[parent], x, y, z);
            int verts = input.ReadInt32();
            if (verts <= 0) continue;
            for (int v = 0; v < verts * 8; v++) input.ReadSingle();
            int submeshes = input.ReadInt32();
            for (int s = 0; s < submeshes; s++)
            {
                input.ReadInt32();
                int idxCount = input.ReadInt32();
                for (int k = 0; k < idxCount; k++) input.ReadInt32();
                if (!name.StartsWith("col_", StringComparison.Ordinal)) drawnTris += idxCount / 3;
            }
        }
        return map;
    }

    private static float Dist3(float ax, float ay, float az, float bx, float by, float bz)
    {
        float dx = ax - bx, dy = ay - by, dz = az - bz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private sealed class Mw9Hull
    {
        private readonly Mw9Walker walker = new();
        private readonly (double X, double Z, double Yaw, bool Planted)[] feet = new (double, double, double, bool)[2];
        private readonly double[] brush = new double[2];
        private double x, z, heading;
        private float speed, yaw, movedZ, turned;

        public Mw9Pose Pose;
        public int Flight, Steps;
        public bool Stepping => walker.Stepping;

        public void Drive(float seconds, float dt, float toSpeed, float toYaw)
        {
            for (float t = 0f; t < seconds; t += dt)
            {
                speed += Math.Clamp(toSpeed - speed, -4.5f * dt, 4.5f * dt);
                yaw += Math.Clamp(toYaw - yaw, -90f * dt, 90f * dt);
                x += movedZ * Math.Sin(heading * Math.PI / 180.0);
                z += movedZ * Math.Cos(heading * Math.PI / 180.0);
                heading += turned;
                Pose = walker.Step(dt, speed, yaw, 0f, movedZ, turned);
                movedZ = speed * dt;
                turned = yaw * dt;
                Check(0, Pose.Left, -1f);
                Check(1, Pose.Right, 1f);
                if (!Pose.Left.Planted && !Pose.Right.Planted) Flight++;
            }
        }

        private void Check(int i, in Mw9Leg leg, float side)
        {
            TestRunner.Assert(leg.Within,
                $"MW-9 joints at {speed:0.0} m/s: hip {leg.Hip:0.#} knee {leg.Knee:0.#} ankle {leg.Ankle:0.#} toe {leg.Toe:0.#} reached={leg.Reached}");
            var (fx, fy, fz) = Foot(Pose, leg, side);
            TestRunner.Assert(Math.Abs(fx - leg.X) < 0.01f && Math.Abs(fy - leg.Y) < 0.01f && Math.Abs(fz - leg.Z) < 0.01f,
                $"MW-9 FK ({fx:0.000}, {fy:0.000}, {fz:0.000}) != IK ({leg.X:0.000}, {leg.Y:0.000}, {leg.Z:0.000})");

            double c = Math.Cos(heading * Math.PI / 180.0), s = Math.Sin(heading * Math.PI / 180.0);
            var now = (X: x + leg.X * c + leg.Z * s, Z: z - leg.X * s + leg.Z * c, Yaw: heading + leg.ToeYaw, leg.Planted);
            if (now.Planted && feet[i].Planted)
            {
                double slip = Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
                TestRunner.Assert(slip < 0.005 && Math.Abs(now.Yaw - feet[i].Yaw) < 0.1,
                    $"MW-9 planted foot {i} slid {slip * 1000.0:0.##} mm at {speed:0.0} m/s, {yaw:0} deg/s");
            }
            if (!now.Planted && feet[i].Planted) Steps++;
            if (!now.Planted && leg.Y < -Mw9Rig.HipHeight + Mw9Rig.PivotHeight + 0.05f)
                brush[i] += Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
            if (now.Planted && !feet[i].Planted)
            {
                TestRunner.Assert(brush[i] < 0.6, $"MW-9 foot brushed {brush[i]:0.00} m over ground at {speed:0.0} m/s");
                brush[i] = 0.0;
            }
            feet[i] = now;
        }

        private static (float X, float Y, float Z) Foot(in Mw9Pose pose, in Mw9Leg leg, float side)
        {
            float a = Mw9Rig.ThighRest + leg.Hip, b = Mw9Rig.ShinRest + leg.Hip + leg.Knee;
            float c = Mw9Rig.TarsusRest + leg.Hip + leg.Knee + leg.Ankle;
            float down = Mw9Rig.Thigh * Cos(a) + Mw9Rig.Shin * Cos(b) + Mw9Rig.Tarsus * Cos(c);
            float x = side * Mw9Rig.HalfSpan + down * Sin(leg.Splay), y = -down * Cos(leg.Splay);
            float z = Mw9Rig.Thigh * Sin(a) + Mw9Rig.Shin * Sin(b) + Mw9Rig.Tarsus * Sin(c);
            (x, y) = (x * Cos(pose.Roll) - y * Sin(pose.Roll), x * Sin(pose.Roll) + y * Cos(pose.Roll));
            (y, z) = (y * Cos(pose.Pitch) - z * Sin(pose.Pitch), y * Sin(pose.Pitch) + z * Cos(pose.Pitch));
            (x, z) = (x * Cos(pose.Yaw) + z * Sin(pose.Yaw), z * Cos(pose.Yaw) - x * Sin(pose.Yaw));
            return (x + pose.X, y + pose.Y, z + pose.Z);
        }

        private static float Sin(float degrees) => MathF.Sin(degrees * MathF.PI / 180f);
        private static float Cos(float degrees) => MathF.Cos(degrees * MathF.PI / 180f);
    }

    // Simulates a driving QP-4 hull and independently reconstructs each leg's Unity left-handed BSMP bone chain
    // (pelvis -> coxa -> femur -> tibia -> foot) to verify FK == IK < 1 mm and planted world slip < 5 mm every frame.
    private sealed class Qp4Hull
    {
        private readonly Qp4Spider spider = new();
        private readonly (double X, double Y, double Z, double Yaw, bool Planted)[] feet = new (double, double, double, double, bool)[4];
        private readonly double[] brush = new double[4];
        private double x, z, heading;
        private float speed, strafe, yaw, movedX, movedZ, turned;
        private bool initialized;

        public Qp4Pose Pose;
        public int SuspensionFrames;
        public bool Stepping => spider.Stepping;

        public void Drive(float seconds, float dt, float toSpeed, float toStrafe, float toYaw)
        {
            for (float t = 0f; t < seconds; t += dt)
            {
                speed += Math.Clamp(toSpeed - speed, -6.25f * dt, 6.25f * dt);
                strafe += Math.Clamp(toStrafe - strafe, -6.0f * dt, 6.0f * dt);
                yaw += Math.Clamp(toYaw - yaw, -110f * dt, 110f * dt);

                double hRad = heading * Math.PI / 180.0;
                double ch = Math.Cos(hRad), sh = Math.Sin(hRad);
                x += movedX * ch + movedZ * sh;
                z += -movedX * sh + movedZ * ch;
                heading += turned;

                Pose = spider.Step(dt, speed, yaw, movedX, movedZ, turned, strafe);
                movedX = strafe * dt;
                movedZ = speed * dt;
                turned = yaw * dt;

                int plantedCount = 0;
                for (int i = 0; i < Qp4Rig.LegCount; i++)
                {
                    Qp4LegId id = (Qp4LegId)i;
                    Qp4Leg leg = Pose.GetLeg(id);
                    if (leg.Planted) plantedCount++;
                    Check(i, id, leg);
                }
                if (plantedCount < 2) SuspensionFrames++;
                initialized = true;
            }
        }

        private void Check(int i, Qp4LegId id, in Qp4Leg leg)
        {
            TestRunner.Assert(leg.Within,
                $"QP-4 {id} out of limits at v=({strafe:0.0},{speed:0.0}) m/s, yaw={yaw:0} deg/s: " +
                $"yaw={leg.Yaw:0.##} femur={leg.Femur:0.##} knee={leg.Knee:0.##} reached={leg.Reached}");

            var (fx, fy, fz) = ForwardKinematics(id, leg, Pose.X, Pose.Y, Pose.Z, Pose.Pitch, Pose.Yaw, Pose.Roll);
            float fkErr = Dist3(fx, fy, fz, leg.X, leg.Y, leg.Z);
            TestRunner.Assert(fkErr < 0.001f,
                $"QP-4 {id} FK ({fx:0.0000},{fy:0.0000},{fz:0.0000}) != IK ({leg.X:0.0000},{leg.Y:0.0000},{leg.Z:0.0000}), err={fkErr * 1000f:0.###} mm");

            double hRad = heading * Math.PI / 180.0;
            double ch = Math.Cos(hRad), sh = Math.Sin(hRad);
            var now = (X: x + leg.X * ch + leg.Z * sh, Y: (double)leg.Y, Z: z - leg.X * sh + leg.Z * ch, Yaw: heading + leg.FootYaw, leg.Planted);
            if (initialized && now.Planted && feet[i].Planted)
            {
                double slip = Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
                TestRunner.Assert(slip < 0.005 && Math.Abs(now.Yaw - feet[i].Yaw) < 0.1,
                    $"QP-4 planted {id} slid {slip * 1000.0:0.###} mm at v=({strafe:0.0},{speed:0.0}) m/s, {yaw:0} deg/s");
            }
            const double lowPlane = Qp4Rig.AnkleY + 0.04;
            if (initialized && !now.Planted && (now.Y < lowPlane || (!feet[i].Planted && feet[i].Y < lowPlane)))
            {
                double stepHoriz = Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
                double y0 = feet[i].Y, y1 = now.Y;
                double lowShare = y0 < lowPlane && y1 < lowPlane ? 1.0
                    : (lowPlane - Math.Min(y0, y1)) / Math.Max(Math.Abs(y1 - y0), 1e-6);
                brush[i] += stepHoriz * Math.Clamp(lowShare, 0.0, 1.0);
            }
            if (initialized && now.Planted && !feet[i].Planted)
            {
                TestRunner.Assert(brush[i] < 0.25, $"QP-4 {id} brushed {brush[i]:0.00} m near ground at {speed:0.0} m/s");
                brush[i] = 0.0;
            }
            feet[i] = now;
        }

        // Exact Unity left-handed Transform hierarchy FK matching GroundQp4Gait.PoseLeg & BSMP v2 rest localPositions.
        public static (float X, float Y, float Z) ForwardKinematics(
            Qp4LegId id, in Qp4Leg leg,
            float px, float py, float pz, float pitch, float yaw, float roll)
        {
            ForwardKneeAndFoot(id, leg, out _, out _, out _, out float lx, out float ly, out float lz);
            Quat qPelvis = Quat.EulerUnity(pitch, yaw, roll);
            qPelvis.Rotate(lx, ly, lz, out float vx, out float vy, out float vz);
            return (vx + px, vy + py, vz + pz);
        }

        public static void ForwardKneeAndFoot(
            Qp4LegId id, in Qp4Leg leg,
            out float kx, out float ky, out float kz,
            out float fx, out float fy, out float fz)
        {
            Qp4Rig.GetLegFrame(id, out float hx, out float hy, out float hz, out float ux, out float uz, out _, out _);
            Qp4Rig.GetPitchAxis(id, out float ax, out float ay, out float az);

            // BSMP v2 rest localPositions (every bone has localRotation == Quaternion.identity at rest)
            float e0 = Qp4Rig.FemurRestElev * (MathF.PI / 180f);
            float t0 = (Qp4Rig.FemurRestElev + Qp4Rig.KneeRestRel) * (MathF.PI / 180f);
            float femurLocalX = Qp4Rig.Coxa * ux, femurLocalY = 0f, femurLocalZ = Qp4Rig.Coxa * uz;
            float tibiaLocalX = Qp4Rig.Femur * MathF.Cos(e0) * ux;
            float tibiaLocalY = Qp4Rig.Femur * MathF.Sin(e0);
            float tibiaLocalZ = Qp4Rig.Femur * MathF.Cos(e0) * uz;
            float footLocalX = Qp4Rig.Tibia * MathF.Cos(t0) * ux;
            float footLocalY = Qp4Rig.Tibia * MathF.Sin(t0);
            float footLocalZ = Qp4Rig.Tibia * MathF.Cos(t0) * uz;

            // GroundQp4Gait.PoseLeg localRotations
            Quat qCoxa = Quat.AngleAxisUnity(leg.Yaw, 0f, 1f, 0f);
            Quat qFemur = qCoxa * Quat.AngleAxisUnity(leg.Femur, ax, ay, az);
            Quat qTibia = qFemur * Quat.AngleAxisUnity(leg.Knee, ax, ay, az);

            qCoxa.Rotate(femurLocalX, femurLocalY, femurLocalZ, out float p1x, out float p1y, out float p1z);
            p1x += hx; p1y += hy; p1z += hz;

            qFemur.Rotate(tibiaLocalX, tibiaLocalY, tibiaLocalZ, out float dkx, out float dky, out float dkz);
            kx = p1x + dkx; ky = p1y + dky; kz = p1z + dkz;

            qTibia.Rotate(footLocalX, footLocalY, footLocalZ, out float dfx, out float dfy, out float dfz);
            fx = kx + dfx; fy = ky + dfy; fz = kz + dfz;
        }
    }

    // Unity's exact left-handed Hamilton Quaternion (AngleAxis & Z-X-Y Euler).
    private readonly struct Quat
    {
        public readonly float X, Y, Z, W;

        public Quat(float x, float y, float z, float w)
        {
            X = x; Y = y; Z = z; W = w;
        }

        public static Quat AngleAxisUnity(float angleDeg, float ax, float ay, float az)
        {
            float len = MathF.Sqrt(ax * ax + ay * ay + az * az);
            if (len < 1e-8f) return new Quat(0f, 0f, 0f, 1f);
            float half = angleDeg * (MathF.PI / 360f);
            float s = MathF.Sin(half) / len;
            return new Quat(ax * s, ay * s, az * s, MathF.Cos(half));
        }

        public static Quat EulerUnity(float pitchX, float yawY, float rollZ) =>
            AngleAxisUnity(yawY, 0f, 1f, 0f) * AngleAxisUnity(pitchX, 1f, 0f, 0f) * AngleAxisUnity(rollZ, 0f, 0f, 1f);

        public static Quat operator *(in Quat a, in Quat b) => new Quat(
            a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public void Rotate(float vx, float vy, float vz, out float ox, out float oy, out float oz)
        {
            float tx = 2f * (Y * vz - Z * vy);
            float ty = 2f * (Z * vx - X * vz);
            float tz = 2f * (X * vy - Y * vx);
            ox = vx + W * tx + (Y * tz - Z * ty);
            oy = vy + W * ty + (Z * tx - X * tz);
            oz = vz + W * tz + (X * ty - Y * tx);
        }
    }

    // Drives the train's front bogie over flat ground and keeps the worst of everything that could look wrong.
    private sealed class TrainRun
    {
        public readonly TrainWay Way = new TrainWay();
        public Vec3 At = new Vec3(100f, 0f, -50f);
        public Vec3 Ahead = new Vec3(0f, 0f, 1f);
        public float OffTrack, OffTrace, OffRail, BogieDeg, Jerk, Widest, Closest = float.MaxValue;

        private readonly TrainHelm helm = new TrainHelm();
        private readonly List<Vec3> trace = new List<Vec3>();
        private readonly TrainStand[] cars = new TrainStand[TrainCar.All.Length];
        private readonly Vec3[] bogies = new Vec3[2 * TrainCar.All.Length];
        private readonly float frame;

        public TrainRun(float frame)
        {
            this.frame = frame;
            Way.Step(At, Ahead, _ => 0f);
            trace.Add(At);
            Look(0f, true);
        }

        public static float Coupling(TrainStand[] cars, int i) =>
            (cars[i - 1].Middle - cars[i - 1].Forward * TrainCar.All[i - 1].Pin - cars[i].Middle - cars[i].Forward * TrainCar.All[i].Pin).Length;

        public void Drive(float seconds, float speed, float wheel)
        {
            for (int i = (int)MathF.Round(seconds / frame); i > 0; i--) Roll(helm.Hold(wheel, speed, At, Ahead, Way, frame), speed);
        }

        // Drives from point to point like the game's AI: it looks where the next one is five times a second and steers by a
        // torque that knows no speed. How often it swung over from one side of its line to the other.
        public int Follow(Vec3[] road, float speed, float gain)
        {
            const float friction = 1.5f, deg = 180f / MathF.PI;
            float spin = 0f, steering = 0f, wait = 0f, before = 0f;
            int weaves = 0;
            for (int next = 0; next < road.Length;)
            {
                Vec3 to = (road[next] - At).Horizontal;
                if (to.Length < 20f)
                {
                    next++;
                    continue;
                }
                if ((wait -= frame) <= 0f)
                {
                    wait = 0.2f;
                    float off = TrainWay.Wrap(TrainWay.Heading(to) - TrainWay.Heading(Ahead)) * deg;
                    steering = Math.Clamp(0.05f * Math.Clamp(off, -10f, 10f) - 0.2f * spin, -0.5f, 0.5f);
                    if (MathF.Abs(off) < 10f)
                    {
                        if (off * before < 0f && MathF.Abs(off - before) > 0.5f) weaves++;
                        before = off;
                    }
                }
                float held = helm.Hold((steering + 0.2f * spin) / 0.5f, speed, At, Ahead, Way, frame);
                spin = helm.Before(held, spin * deg) / deg;
                spin += (gain * steering - friction * spin) * frame;
                Roll(spin * deg, speed);
            }
            return weaves;
        }

        private void Roll(float degPerS, float speed)
        {
            Ahead = Vec3.FromHeading(Vec3.HeadingDeg(Ahead) + degPerS * frame);
            At += Ahead * (speed * frame);
            Way.Step(At, Ahead, _ => 0f);
            if (speed > 0f) trace.Add(At);
            else if (speed < 0f) OffTrace = MathF.Max(OffTrace, FromTrace(At));
            Look(speed, false);
        }

        private void Look(float speed, bool first)
        {
            Way.Stand(cars);
            for (int i = 0; i < cars.Length; i++)
            {
                if (i > 0)
                {
                    Widest = MathF.Max(Widest, Coupling(cars, i));
                    Closest = MathF.Min(Closest, Coupling(cars, i));
                }
                for (int end = 0; end < 2; end++)
                {
                    float behind = end == 0 ? cars[i].Front : cars[i].Rear, axles = TrainCar.All[i].Axles;
                    Vec3 bogie = Way.Behind(behind), along = Way.Behind(behind - axles) - Way.Behind(behind + axles);
                    BogieDeg = MathF.Max(BogieDeg, MathF.Abs(TrainWay.Wrap(TrainWay.Heading(along) - TrainWay.Heading(cars[i].Forward))) * 180f / MathF.PI);
                    if (!first) Jerk = MathF.Max(Jerk, (bogie - bogies[2 * i + end]).Length - MathF.Abs(speed) * frame);
                    bogies[2 * i + end] = bogie;
                }
            }
            if (first || trace.Count % 25 != 0) return;
            if (speed > 0f && Way.Head - 600.0 > 78.0) OffTrack = MathF.Max(OffTrack, FromTrace(Way.Behind(77.1f)));
            for (long panel = Way.OldestPanel; (panel + 1) * TrainWay.PanelM <= Way.Head; panel++)
            {
                Way.Panel(panel, out Vec3 from, out Vec3 to, out int bent);
                Vec3 forward = (to - from).Normalized, right = new Vec3(forward.Z, 0f, -forward.X);
                for (float along = -3f; along <= 3f; along += 1.5f)
                {
                    float x = 0f, z = along;
                    TrainWay.Bend(bent, ref x, ref z);
                    OffRail = MathF.Max(OffRail, ((from + to) * 0.5f + right * x + forward * z - Way.At(panel * (double)TrainWay.PanelM + 3.0 + along)).Length);
                }
            }
        }

        private float FromTrace(Vec3 at)
        {
            float best = float.MaxValue;
            for (int i = 1; i < trace.Count; i++)
            {
                Vec3 step = trace[i] - trace[i - 1];
                float on = step.SqrLength > 0f ? Math.Clamp(Vec3.Dot(at - trace[i - 1], step) / step.SqrLength, 0f, 1f) : 0f;
                best = MathF.Min(best, (trace[i - 1] + step * on - at).Length);
            }
            return best;
        }
    }
}
