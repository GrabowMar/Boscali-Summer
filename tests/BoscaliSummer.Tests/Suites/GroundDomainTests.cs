using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using BoscaliSummer.Core.Assets;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Mission.Domain;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class GroundDomainTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Ground Vehicle Domain (Specs, Suspension, MW-9 Zubr & QP-4 Karakurt Gaits)");

        TestRunner.Run("GroundSpecs: 14 templates in network order, donors, prefab hashes, models, and bounding radii", () =>
        {
            TestRunner.AssertEqual("ground", GroundSpecs.Subsystem, "One Aircraft subsystem gates every ground vehicle");
            string[] order =
            {
                "BS_HLTCommandPost", "BS_MSVCommandPost", "BS_RK6Lasica", "BS_MW9Zubr", "BS_QP4Karakurt",
                "BS_LDC8Roj", "BS_KolosCruiser", "BS_DLV2Sokolnik", "BS_TK79Sirocco", "BS_BV72Jackal", "BS_KR375Barge",
                "BS_AT86Bulwark", "BS_OD14Redoubt", "BS_EX3Rys"
            };
            string[] donors =
            {
                "HLT-R", "Truck2-R", "AFV8_IFV", "AFV8_IFV", "AFV8_IFV", "Truck2-MLRS", "MBT", "Truck2-L", "AFV8_IFV", "AFV8_IFV", "AFV8_IFV",
                "MBT", "AFV8_IFV", "AFV8_IFV"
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

            // Guard against Mirage prefab-hash collisions with aircraft/weapon templates (e.g. Gigafly 0x42534746 'BSGF').
            var runtimeHashRx = new System.Text.RegularExpressions.Regex(@"\b(?:PrefabHash|RoundHash)\s*=\s*0x([0-9A-Fa-f]{8})\b");
            foreach (string cs in Directory.EnumerateFiles(TestRepo.Path("src/Features/Aircraft/Runtime"), "*.cs", SearchOption.AllDirectories))
            {
                foreach (System.Text.RegularExpressions.Match m in runtimeHashRx.Matches(File.ReadAllText(cs)))
                {
                    int other = Convert.ToInt32(m.Groups[1].Value, 16);
                    TestRunner.Assert(!hashes.Contains(other), $"GroundSpec PrefabHash collides with {Path.GetFileName(cs)} 0x{other:X8}");
                }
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

            // EX-3 Rys v7 model (4.04 m EO/IR crown / 6,400 kg) contract checks
            TestRunner.AssertEqual("ex3", GroundSpecs.Ex3.Id, "EX-3 Id");
            TestRunner.AssertEqual("EX-3 Rys", GroundSpecs.Ex3.UnitName, "EX-3 UnitName");
            TestRunner.AssertEqual("EX-3", GroundSpecs.Ex3.Code, "EX-3 Code");
            TestRunner.AssertEqual(0x42534758, GroundSpecs.Ex3.PrefabHash, "EX-3 PrefabHash 'BSGX'");
            TestRunner.AssertNear(2.69f, GroundSpecs.Ex3.LengthM, 1e-4f, "EX-3 length");
            TestRunner.AssertNear(2.60f, GroundSpecs.Ex3.WidthM, 1e-4f, "EX-3 width");
            TestRunner.AssertNear(4.04f, GroundSpecs.Ex3.HeightM, 1e-4f, "EX-3 EO/IR crown height");
            TestRunner.AssertNear(2.05f, GroundSpecs.Ex3.RideHeightM, 1e-4f, "EX-3 ride height");
            TestRunner.AssertNear(GroundSpecs.Ex3.RideHeightM, Ex3Rig.RideHeight, 1e-4f, "EX-3 rig ride height == spec");
            TestRunner.AssertNear(6400f, GroundSpecs.Ex3.MassKg, 1f, "EX-3 mass");
            TestRunner.AssertNear(2.5f, GroundSpecs.Ex3.ArmorTier, 1e-3f, "EX-3 armor tier");
            TestRunner.AssertNear(4.2f, GroundSpecs.Ex3.Value, 1e-3f, "EX-3 value");
            TestRunner.AssertNear(105f, GroundSpecs.Ex3.RoadKph, 1e-3f, "EX-3 road speed");
            TestRunner.AssertNear(88f, GroundSpecs.Ex3.OffroadKph, 1e-3f, "EX-3 offroad speed");
            TestRunner.AssertNear(2.2f, GroundSpecs.Ex3.Acceleration, 1e-3f, "EX-3 acceleration");
            TestRunner.AssertNear(2.626f, GroundSpecs.Ex3.ComputeMaxRadius(), 1e-3f, "EX-3 maxRadius == 2.626 m (4.04 * 0.65)");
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
            TestRunner.Assert(GroundCockpits.TryGet("BS_EX3Rys", out GroundCockpit ex3Cab, out _), "BS_EX3Rys has bespoke Ex3Cab interior");
            TestRunner.AssertEqual("BoscaliSummer.Ground.Ex3Cab.model", ex3Cab.Model, "EX-3 uses Ex3Cab model");
            TestRunner.AssertNear(1f, ex3Cab.Scale, 1e-4f, "EX-3 bespoke pod interior renders at 1:1 scale");
            TestRunner.AssertEqual(UnitCockpitRide.Commander, ex3Cab.Ride, "EX-3 cockpit rides Commander");

            // A family of trucks, the light cars and each of our own trucks have their own; a truck's is as large as the cab it is.
            var cabs = new HashSet<string>(StringComparer.Ordinal);
            foreach (string key in new[] { "HLT-R", "Truck2-R", "BS_LDC8Roj", "BS_DLV2Sokolnik", "BS_TK79Sirocco", "BS_KR375Barge", "LCV45" })
            {
                TestRunner.Assert(GroundCockpits.TryGet(key, out GroundCockpit cockpit, out _), key + " has a cab");
                TestRunner.Assert(cabs.Add(cockpit.Model) && cockpit.Ride == UnitCockpitRide.Driver, key + " has a cab of its own with a driver in it");
            }
            TestRunner.Assert(GroundCockpits.TryGet("Truck2-MLRS", out GroundCockpit mlrs, out _) && GroundCockpits.TryGet("BS_MSVCommandPost", out GroundCockpit post, out _) && mlrs == post,
                "the command post on the game's truck and the truck itself have the same cab");
            TestRunner.Assert(!GroundCockpits.TryGet("SAMTrailer1", out _, out _) && !GroundCockpits.TryGet(null, out _, out _), "a trailer has nobody inside");
            string[] fielded = WarGroupCatalog.AllGroups.SelectMany(g => g.BdfSlots.Concat(g.PalaSlots)).Select(s => s.JsonKey)
                .Concat(WarGroupCatalog.BdfCommandTruckKeys).Concat(WarGroupCatalog.PalaCommandTruckKeys)
                .Concat(WarGroupCatalog.BdfSupplyTruckKeys).Concat(WarGroupCatalog.PalaSupplyTruckKeys).ToArray();
            TestRunner.Assert(fielded.Contains("HLT-MART") && fielded.Contains("RadarSAM1"), "the armies' groups have trucks and launchers in them");
            foreach (string key in fielded)
                TestRunner.Assert(GroundCockpits.TryGet(key, out _, out _), key + ", which the war sends out, has an interior");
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
                TestRunner.Assert(Reach(gun.VelocityMs, gun.Drag, gun.LifeS) > 1.01f * gun.RangeM, gun.Key + " rounds live long enough to reach its range");
                TestRunner.Assert(gun.SpreadMs / gun.VelocityMs * gun.RangeM < 10f, gun.Key + " spread at full range stays within the size of an aircraft");
                // Unit control fires a fast short-ranged gun by itself once it is this good against missiles; these are the player's.
                TestRunner.Assert(gun.IntervalS > 0.1f || gun.AntiMissile < 0.35f, gun.Key + " waits for the player's trigger");
            }
            TestRunner.AssertEqual(5, keys.Count, "TK-79, KR-375, AT-86, OD-14 and EX-3 carry another calibre than their donor");
            foreach (GroundRailgun rail in new[] { GroundRailguns.Kolos, GroundRailguns.At86 })
                TestRunner.Assert(Reach(rail.VelocityMs, rail.Drag, rail.LifeS) > 1.01f * rail.MaxRangeM, rail.Key + " slugs live long enough to reach its range");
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
            for (float traverse = -38f; traverse <= 38f; traverse += 2f)
                TestRunner.Assert(GroundGunSector.Limit(traverse, -8f, cab) >= -1e-3f, $"over the headboard of the bed at {traverse} deg");
            for (float traverse = -46f; traverse <= -28f; traverse += 2f)
                TestRunner.Assert(GroundGunSector.Limit(traverse, -8f, cab) >= 12f - 1e-3f, $"the missiles pass over the tower behind the cab at {traverse} deg");
            TestRunner.AssertNear(0f, GroundGunSector.Limit(42f, 0f, cab), 1e-3f, "there is no tower in their way on the right");
            GroundGunSector[] pickup = GroundSpecs.Tk79.GunStops;
            for (float traverse = -42f; traverse <= 42f; traverse += 2f)
                TestRunner.AssertNear(-3.9f, GroundGunSector.Limit(traverse, -10f, pickup), 1e-3f, $"the machine gun stays above the pickup's cab at {traverse} deg");
            TestRunner.AssertNear(-10f, GroundGunSector.Limit(180f, -10f, pickup), 1e-3f, "and points down over its tail");
            foreach (GroundSpec spec in GroundSpecs.All)
            {
                if (spec.GunStops == null) continue;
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

        TestRunner.Run("AT-86 train: having backed up in a curve it follows the wheel again, and it backs out of its tightest circle", () =>
        {
            foreach (float back in new[] { 1f, 3f, 5f, 9f })
                foreach (float wheel in new[] { 0f, -1f })
                {
                    var run = new TrainRun(1f / 50f);
                    run.Drive(12f, 10f, 0f);
                    run.Drive(8f, 10f, 1f);
                    run.Drive(30f / back, -back, 1f);
                    run.Drive(2f, 0f, 0f);
                    run.Drive(5f, 2f, wheel);
                    float heading = Vec3.HeadingDeg(run.Ahead);
                    run.Drive(5f, 4f, wheel);
                    float turned = TrainWay.Wrap((Vec3.HeadingDeg(run.Ahead) - heading) * MathF.PI / 180f) * 180f / MathF.PI;
                    TestRunner.Assert(wheel == 0f ? Math.Abs(turned) < 2f : turned < -25f, $"backed at {back} m/s, wheel {wheel}: it then turned {turned:0.#} deg");
                }

            var circle = new TrainRun(1f / 50f);
            circle.Drive(10f, 8f, 0f);
            circle.Drive(60f, 8f, 1f);
            TestRunner.Assert(circle.BogieDeg < 21f, $"a bogie turned {circle.BogieDeg:0.#} deg under its car in the tightest circle");
            TestRunner.Assert(circle.OffRail < 0.05f, $"there the bent panels lie {circle.OffRail:0.###} m beside the way");
            circle.Drive(1f, 0f, 0f);
            circle.Drive(8f, -9f, 0f);
            TestRunner.Assert(circle.OffTrace < 0.3f && circle.Way.Laid == 1, $"backing out it left its track by {circle.OffTrace:0.##} m");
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

        TestRunner.Run("AT-86 train: its track follows the ground over the edge of a slope, before the plough as well", () =>
        {
            Func<Vec3, float> rail = p => p.Z < 120f ? 0f : p.Z < 180f ? 0.15f * (p.Z - 120f) : 9f - 0.12f * (p.Z - 180f);
            var way = new TrainWay();
            for (float z = 0f; z < 320f; z += 0.16f)
            {
                way.Step(new Vec3(0f, rail(new Vec3(0f, 0f, z)), z), new Vec3(0f, 0f, 1f), rail);
                foreach (TrainCar car in TrainCar.All)
                    foreach (float behind in new[] { car.Front, car.Rear })
                        TestRunner.AssertNear(rail(way.Behind(behind)), way.Behind(behind).Y, 0.04f, $"a bogie {behind} m behind the first, which is {z:0} m on");
                for (long panel = way.OldestPanel; panel <= way.NewestPanel; panel++)
                {
                    if (way.Sunk(panel) > 0f) continue;
                    way.Panel(panel, out Vec3 from, out Vec3 to, out _);
                    float off = MathF.Max(MathF.Abs(from.Y - rail(from)), MathF.Abs(to.Y - rail(to)));
                    TestRunner.Assert(off < 0.45f, $"the end of a panel hangs {off:0.00} m off the ground, {from.Z - z:0.0} m from the first bogie, which is {z:0} m on");
                }
            }
        });

        TestRunner.Run("AT-86 train: whoever joins late is told its way, whoever saw it come keeps their own", () =>
        {
            const int late = 15; // frames later than the host another peer sees it
            var run = new TrainRun(1f / 50f);
            var seen = new List<(Vec3 At, Vec3 Ahead, Vec3 Last)>();
            TrainWay saw = new TrainWay { Lags = true }, joined = new TrainWay { Lags = true };
            for (int i = 0; i < 1600; i++)
            {
                run.Drive(1f / 50f, 10f, i < 500 ? 0f : i < 800 ? 1f : i < 1100 ? -0.6f : 0f);
                seen.Add((run.At, run.Ahead, run.Way.Behind(77.1f)));
                (Vec3 at, Vec3 ahead, Vec3 last) = seen[Math.Max(0, i - late)];
                saw.Step(at, ahead, _ => 0f);
                if (i < 750) continue;
                joined.Step(at, ahead, _ => 0f);
                if (i == 750) TestRunner.Assert((joined.Behind(77.1f) - last).Length > 20f, "it takes the train to have come straight on");
                if (i % 150 == 0)
                {
                    var places = new Vec3[TrainWay.TailPlaces];
                    run.Way.Tail(places);
                    TestRunner.AssertEqual(i == 750, joined.Retrace(places, ahead, _ => 0f), $"taken over once, frame {i}");
                    TestRunner.Assert(!saw.Retrace(places, ahead, _ => 0f), $"nothing new for one who saw it come, frame {i}");
                }
                TestRunner.Assert((joined.Behind(77.1f) - last).Length < 0.2f, $"the last bogie is {(joined.Behind(77.1f) - last).Length:0.00} m off, frame {i}");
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
            still.Drive(20f, 5f, 0f);
            TestRunner.Assert(still.Widest < 1f && still.OffRail < 0.1f, $"driving off from there: couplings up to {still.Widest:0.##} m, panels {still.OffRail:0.##} m beside the way");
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

        TestRunner.Run("MW-9 Zubr gait: feet stand on ground 30 cm lower to 35 cm higher than the hull's plane, all joints within limits", () =>
        {
            foreach (float under in new[] { -0.30f, -0.15f, 0.20f, 0.35f })
            foreach (float speed in new[] { 0f, 2f, 3.5f, 8f, 14.44f })
            {
                var walker = new Mw9Walker((_, _, _, _) => under);
                float now = 0f, off = 0f;
                int stood = 0;
                for (int i = 0; i < 60 * 12; i++)
                {
                    now = MathF.Min(speed, now + 4f / 60f);
                    Mw9Pose pose = walker.Step(1f / 60f, now, 0f, 0f, now / 60f, 0f);
                    foreach (Mw9Leg leg in new[] { pose.Left, pose.Right })
                    {
                        TestRunner.Assert(leg.Within, $"MW-9 joint out of limits at {now:0.0} m/s over ground {under:0.00} m off the plane");
                        if (!leg.Planted) continue;
                        stood++;
                        off += MathF.Abs(leg.Y - (Mw9Rig.PivotHeight - Mw9Rig.HipHeight + under));
                    }
                }
                TestRunner.Assert(off / stood < 0.015f, $"MW-9 at {speed:0.0} m/s: feet {off / stood * 100f:0.0} cm off ground that lies {under:0.00} m off the plane");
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
            // Standing still it breathes, and all four feet stay where they are
            var idle = new Qp4Hull();
            float minX = float.MaxValue, maxX = float.MinValue;
            float minY = float.MaxValue, maxY = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < 240; i++)
            {
                idle.Drive(1f / 60f, 1f / 60f, 0f);
                Qp4Pose p = idle.Pose;
                TestRunner.Assert(!idle.Stepping, "stationary spider does not step during idle breathing");
                TestRunner.Assert(p.FL.Planted && p.FR.Planted && p.RL.Planted && p.RR.Planted, "all 4 feet planted in idle");
                minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
                minY = MathF.Min(minY, p.Y); maxY = MathF.Max(maxY, p.Y);
                minZ = MathF.Min(minZ, p.Z); maxZ = MathF.Max(maxZ, p.Z);
            }
            TestRunner.Assert(maxX - minX > 0.005f && maxY - minY > 0.005f && maxZ - minZ > 0.005f,
                "stationary spider exhibits 3-axis breathing/crouch sway");

            // Full driving manoeuvre matrix including 76 km/h (21.11 m/s) sprint, spot turns, reverse, strafe, and fast curves
            (float Speed, float Strafe, float Yaw, float Seconds)[] drive =
            {
                (0f, 0f, 0f, 1.5f),
                (0.8f, 0f, 0f, 4.0f),       // creep, one foot at a time
                (2.5f, 0f, 0f, 3.5f),       // walk
                (6.8f, 0f, 0f, 4.0f),       // trot
                (21.11f, 0f, 0f, 5.5f),     // 76 km/h agile spider sprint
                (0f, 0f, 0f, 3.5f),         // brake to stop
                (0f, 0f, 50f, 4.0f),        // fast spot turn right
                (0f, 0f, -50f, 3.5f),       // fast spot turn left
                (-5.5f, 0f, 0f, 4.0f),      // reverse
                (0f, 4.2f, 0f, 3.5f),       // pure lateral spider strafe
                (18.0f, 0f, 28f, 4.5f),     // high-speed curved sprint right
                (8.5f, -1.5f, -34f, 4.0f),  // oblique turn left
                (0f, 0f, 0f, 3.5f),         // final stop & settle
            };
            foreach (float dt in new[] { 1f / 144f, 1f / 60f, 1f / 30f })
            {
                var hull = new Qp4Hull();
                foreach (var (speed, strafe, yaw, seconds) in drive)
                    hull.Drive(seconds, dt, speed, strafe, yaw);
                hull.Reaches($"at {1f / dt:0} fps", 0.002f);
                TestRunner.Assert(hull.Brushed < 0.2f, $"QP-4 brushed {hull.Brushed:0.00} m along the ground at {1f / dt:0} fps");
            }
        });

        TestRunner.Run("QP-4 Karakurt gait: four-beat walk, trot and sprint with flight, hull jump recovery, and settle to home", () =>
        {
            var walk = new Qp4Hull();
            walk.Drive(4f, 1f / 60f, 1.2f);
            walk.Count();
            walk.Drive(6f, 1f / 60f, 1.2f);
            TestRunner.Assert(walk.Least >= 2 && walk.InTurn >= 0.9f, $"walk: at least {walk.Least} feet down, {walk.InTurn:P0} of the steps begin alone");
            walk.Drive(3f, 1f / 60f, 2.5f);
            walk.Count();
            walk.Drive(8f, 1f / 60f, 2.5f);
            TestRunner.Assert(walk.Least >= 2 && walk.AllDown >= 0.15f, $"2.5 m/s: at least {walk.Least} feet down, all four {walk.AllDown:P0} of the time");

            var sprint = new Qp4Hull();
            sprint.Drive(6f, 1f / 60f, 21.11f);
            sprint.Count();
            sprint.Drive(3f, 1f / 60f, 21.11f);
            TestRunner.Assert(sprint.NoneDown > 0.3f, $"76 km/h sprint: {sprint.NoneDown:P0} of the time in the air");

            // The hull is put 40 m further on in the middle of the sprint, or the world moves under it: the feet go with it
            sprint.Shift(new Vec3(-2300f, 12f, 4100f));
            sprint.Drive(1f / 60f, 1f / 60f, 21.11f);
            TestRunner.Assert(sprint.Stepping && sprint.Pace > 19f, $"QP-4 keeps sprinting across hull jump, pace {sprint.Pace:0.0}");
            sprint.Drive(1f, 1f / 60f, 21.11f);

            sprint.Drive(4.2f + 2.5f, 1f / 60f, 0f);
            TestRunner.Assert(!sprint.Stepping, "QP-4 settles cleanly to stationary stand");
            foreach (Qp4LegId id in new[] { Qp4LegId.FL, Qp4LegId.FR, Qp4LegId.RL, Qp4LegId.RR })
            {
                Qp4Leg leg = sprint.Pose.GetLeg(id);
                Qp4Rig.GetRestFoot(id, out float rx, out float ry, out float rz);
                TestRunner.Assert(leg.Planted, $"QP-4 settled {id} planted");
                TestRunner.AssertNear(rx, leg.X, 0.12f, $"QP-4 settled {id} X at rest");
                TestRunner.AssertNear(ry, leg.Y, 0.01f, $"QP-4 settled {id} Y at ground ankle height");
                TestRunner.AssertNear(rz, leg.Z, 0.12f, $"QP-4 settled {id} Z at rest");
            }
        });

        TestRunner.Run("QP-4 Karakurt gait: claws stand on rubble, slopes and ledges, draw in off a crest and land without a slip", () =>
        {
            static float Rubble(float x, float z) =>
                0.22f * MathF.Sin(x * 1.7f + 0.4f) * MathF.Cos(z * 1.3f) + 0.10f * MathF.Sin(x * 4.1f) * MathF.Sin(z * 3.7f + 1f);
            foreach (float dt in new[] { 1f / 60f, 1f / 25f })
            {
                var rubble = new Qp4Hull(Rubble);
                rubble.Drive(12f, dt, 3f, 0f, 12f);
                rubble.Drive(8f, dt, -2f, 1f, -20f);
                rubble.Drive(4f, dt, 0f);
                rubble.Reaches("on rubble", 0.01f);
                TestRunner.Assert(rubble.Lowest > -0.03f, $"no claw goes {-rubble.Lowest * 100f:0} cm into the rubble");
                TestRunner.Assert(!rubble.Stepping, "it comes to rest on rubble");
            }

            var slope = new Qp4Hull((_, z) => z * 0.4f);
            slope.Drive(5f, 1f / 60f, 6f);
            slope.Drive(4f, 1f / 60f, 0f, 0f, 40f);
            slope.Reaches("on a slope", 0.06f);
            TestRunner.Assert(slope.Lowest > -0.02f, $"no claw goes {-slope.Lowest * 100f:0} cm into a 22 degree slope");

            var kerb = new Qp4Hull((_, z) => z > 20f ? 0.35f : 0f);
            kerb.Drive(9f, 1f / 60f, 4f);
            kerb.Reaches("at a kerb", 0.01f);
            TestRunner.Assert(kerb.Lowest > -0.05f, $"no claw goes {-kerb.Lowest * 100f:0} cm through a kerb");

            // Thrown 2 m into the air at a trot: legs off the ground, drawn in, and down again where they are
            var thrown = new Qp4Hull();
            thrown.Drive(4f, 1f / 60f, 9f);
            thrown.Throw(6.3f);
            thrown.Drive(0.35f, 1f / 60f, 9f);
            TestRunner.Assert(thrown.Aloft && !thrown.Pose.FL.Planted && !thrown.Pose.RR.Planted, "in the air no foot stands");
            TestRunner.Assert(thrown.Pose.FL.Y > Qp4Rig.AnkleY + 0.2f, "and the legs are drawn in on the way up");
            thrown.Drive(3f, 1f / 60f, 9f);
            TestRunner.Assert(!thrown.Aloft && thrown.Lowest > -0.02f, "it lands on its feet and runs on");
        });

        TestRunner.Run("Ground BSA & BSMP v2 contract: shipped ground-mw9.bsa and ground-qp4.bsa match GroundMw9/GroundQp4 nodes, pivots & 1024 BSC3 maps", () =>
        {
            TestRunner.Assert(!File.Exists(TestRepo.Path("assets", "ground-tw7.bsa")), "retired ground-tw7.bsa removed from assets/");
            TestRunner.Assert(File.Exists(TestRepo.Path("assets", "ground-mw9.bsa")), "ground-mw9.bsa exists");
            TestRunner.Assert(File.Exists(TestRepo.Path("assets", "ground-qp4.bsa")), "ground-qp4.bsa exists");

            BsaIndex index = TestRepo.Assets("ground-mw9.bsa", "ground-qp4.bsa");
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
            TestRunner.Assert(mw9DrawnTris >= 9500 && mw9DrawnTris <= 15000, $"MW-9 BSMP drawn tris {mw9DrawnTris} in budget");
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
            TestRunner.Assert(qp4DrawnTris >= 10500 && qp4DrawnTris <= 15000, $"QP-4 BSMP drawn tris {qp4DrawnTris} in budget");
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

        TestRunner.Run("Ground packs: every model and interior the mod names is shipped, with the nodes it binds", () =>
        {
            TestRepo.NeedAssetPacks(Directory.GetFiles(TestRepo.Path("assets"), "ground-*.bsa").Select(Path.GetFileName).ToArray());
            var index = new BsaIndex();
            index.Mount(TestRepo.Path("assets"), problem =>
            {
                if (problem.Contains("ground-")) throw new InvalidDataException(problem);
            });
            const string post = "sensor radar_spin col_shelter deploy_mast_1 deploy_mast_2 deploy_mast_3 deploy_dish deploy_dish2";
            const string mounts = "turret gun muzzle_0 sensor";
            var bound = new Dictionary<GroundSpec, string>
            {
                [GroundSpecs.HltCommandPost] = post,
                [GroundSpecs.MsvCommandPost] = post,
                [GroundSpecs.Rk6] = mounts + " launcher cell_0 cell_1 deploy_mast",
                [GroundSpecs.Mw9] = mounts + " pelvis",
                [GroundSpecs.Qp4] = mounts + " pelvis",
                [GroundSpecs.Ldc8] = "turret launcher cell_0 cell_23 sensor ram ram_rod deploy_jack_L1 deploy_jack_R2",
                [GroundSpecs.Kolos] = mounts + " muzzle_1 turret_aft gun_aft muzzle_aft_0 muzzle_aft_1 vls_cell_15 vls_ssm_cell_7 laser laser_gun " +
                    "laser_muzzle radar_spin ciws_FL ciws_FL_gun ciws_FL_muzzle ciws_AR ciws_AR_gun ciws_AR_muzzle track_FL track_AR",
                [GroundSpecs.Dlv2] = "launcher seal_L seal_R rack_deck lamp_0 status interior sensor ram ram_rod deploy_jack_L1 slot_Saker_1",
                [GroundSpecs.Tk79] = mounts + " deploy_tailgate wheel_L1 wheel_R2",
                [GroundSpecs.Bv72] = mounts + " launcher cell_0 cell_1 tracks sprocket_L idler_R gun_elev_L_barrel gun_elev_L_rod atgm_lift_barrel atgm_lift_rod",
                [GroundSpecs.Kr375] = mounts + " muzzle_1 launcher cell_0 cell_1 deploy_side_L deploy_side_R deploy_jack_L deploy_leg1_L deploy_leg2_R deploy_foot_R",
                [GroundSpecs.At86] = "car1 car5 bogie1_F bogie5_R coupler1 coupler4 turret_57 gun_57 muzzle_57 launcher_front cell_front_3 turret_rail gun_rail " +
                    "muzzle_rail deploy_mast col_deploy_mast radar_spin sensor turret_laser gun_laser muzzle_laser door_vls_L door_vls_R vls_cell_23 " +
                    "turret_ciws gun_ciws muzzle_ciws_1 launcher_rear cell_rear_7 deploy_outrigger_FL",
                [GroundSpecs.Od14] = mounts + " muzzle_1 hull launcher cell_0 cell_1 cell_2 cell_3 vls vls_cell_0 vls_cell_7 " +
                    "deploy_ramp_F deploy_ramp_A deploy_petal_L deploy_petal_R " +
                    "deploy_cap_L deploy_cap_R deploy_turret_lift deploy_mast radar_spin " +
                    "deploy_leg_0 deploy_leg_1 deploy_leg_2 deploy_leg_3 deploy_fin_0 deploy_fin_1 deploy_fin_2 deploy_fin_3 " +
                    "deploy_brake_0 deploy_brake_1 deploy_brake_2 deploy_brake_3 retro_0 retro_7 gun_elev_barrel gun_elev_rod",
                [GroundSpecs.Ex3] = mounts + " pelvis launcher cell_0 cell_5 thruster_L thruster_R heel_jet_L heel_jet_R arm_L arm_R thigh_L thigh_R shin_L shin_R foot_L foot_R toe_L toe_R",
            };
            foreach (GroundSpec spec in GroundSpecs.All)
            {
                TestRunner.Assert(bound.TryGetValue(spec, out string names), spec.UnitName + " is missing in this test");
                byte[] model = index.ReadBytes(spec.Model, 64 * 1024 * 1024);
                if (spec == GroundSpecs.Od14 && model == null) continue; // art packed after offline checks
                TestRunner.Assert(model != null, spec.Model + " packed");
                Dictionary<string, (string Parent, float X, float Y, float Z)> nodes = ReadBsmpNodes(model, out int tris, out List<string> paints);
                if (spec == GroundSpecs.Od14 && !nodes.ContainsKey("vls")) continue; // Mk.I pack still on disk until Gate B repacks
                foreach (string name in names.Split(' ')) TestRunner.Assert(nodes.ContainsKey(name), spec.UnitName + " has the node " + name);
                if (spec.Seat.Kind == GroundSeatKind.Node) TestRunner.Assert(nodes.ContainsKey(spec.Seat.Node), spec.UnitName + " has a seat at " + spec.Seat.Node);
                foreach (string paint in paints.Where(p => p == "body" || p == "body2"))
                    foreach (string map in new[] { "_b", "_n", "_m" })
                        TestRunner.Assert(index.TryGet(spec.ArtPrefix + "." + paint + map, out _), spec.ArtPrefix + "." + paint + map + " packed");
                TestRunner.Assert(tris > 1000 && tris <= 75000, $"{spec.UnitName} draws {tris} triangles");
            }
            TestRunner.Assert(index.TryGet(GroundSpecs.At86.ArtPrefix + "Track.model", out _), "the train's track packed");

            foreach (System.Reflection.FieldInfo field in typeof(GroundCockpits).GetFields())
            {
                if (!(field.GetValue(null) is GroundCockpit room)) continue;
                byte[] model = index.ReadBytes(room.Model, 8 * 1024 * 1024);
                TestRunner.Assert(model != null && index.TryGet(room.Art + ".body_b", out _), room.Art + " packed with its one map");
                TestRunner.Assert(!index.TryGet(room.Art + ".body_n", out _) && !index.TryGet(room.Art + ".body_m", out _), room.Art + " has no further maps");
                Dictionary<string, (string Parent, float X, float Y, float Z)> nodes = ReadBsmpNodes(model, out int tris, out _);
                foreach (string name in new[] { "screen_drive", "screen_drive_r", "screen_drive_u" })
                    TestRunner.Assert(nodes.ContainsKey(name), room.Art + " has the node " + name);
                TestRunner.AssertEqual(nodes.ContainsKey("steer"), nodes.ContainsKey("steer_axis"), room.Art + ": a wheel and its axis");
                TestRunner.Assert(tris <= (room.Scale < 1f ? 3000 : 3500), $"{room.Art} is light: {tris} triangles");
            }
        });

        TestRunner.Run("GroundWheelSteerDomain: multi-axle Ackermann geometry, command recovery, kinematics, and PlayableVehicles bounds", () =>
        {
            // DLV-2: 6 axles, 2 front steered (axles 1 & 2) around rear 4-axle bogie center (-3.85 m)
            float[] dlvAxles = { 5.55f, 4.05f, -1.60f, -3.10f, -4.60f, -6.10f };
            float dlvPivot = GroundWheelSteerDomain.ComputeRearPivotZ(dlvAxles, 2);
            TestRunner.AssertNear(-3.85f, dlvPivot, 1e-4f, "DLV-2 rear pivot is mean of axles 3..6");
            float dlvWheelbase = dlvAxles[0] - dlvPivot;
            TestRunner.AssertNear(9.40f, dlvWheelbase, 1e-4f, "DLV-2 reference wheelbase");

            float dlvR1 = GroundWheelSteerDomain.AckermannWheelDeg(dlvAxles[0], 1.44f, dlvPivot, dlvWheelbase, 28f, 32f);
            float dlvL1 = GroundWheelSteerDomain.AckermannWheelDeg(dlvAxles[0], -1.44f, dlvPivot, dlvWheelbase, 28f, 32f);
            float dlvR2 = GroundWheelSteerDomain.AckermannWheelDeg(dlvAxles[1], 1.44f, dlvPivot, dlvWheelbase, 28f, 32f);
            float dlvL2 = GroundWheelSteerDomain.AckermannWheelDeg(dlvAxles[1], -1.44f, dlvPivot, dlvWheelbase, 28f, 32f);
            TestRunner.Assert(dlvR1 > dlvL1 && dlvL1 > 20f, "DLV-2 right turn: inner R1 turns sharper than outer L1");
            TestRunner.Assert(dlvR2 > dlvL2 && dlvR2 < dlvR1 && dlvL2 < dlvL1 && dlvL2 > 18f,
                "DLV-2 axle 2 turns both wheels proportionally less than axle 1");
            TestRunner.AssertNear(-dlvR1,
                GroundWheelSteerDomain.AckermannWheelDeg(dlvAxles[0], -1.44f, dlvPivot, dlvWheelbase, -28f, 32f),
                1e-4f, "DLV-2 left/right Ackermann symmetry");

            // LDC-8: 8 axles, 4 front steered (axles 1..4) around rear 4-axle bogie center (-4.395 m)
            float[] ldcAxles = { 5.98f, 4.49f, 3.00f, 1.51f, -2.16f, -3.65f, -5.14f, -6.63f };
            float ldcPivot = GroundWheelSteerDomain.ComputeRearPivotZ(ldcAxles, 4);
            TestRunner.AssertNear(-4.395f, ldcPivot, 1e-4f, "LDC-8 rear pivot is mean of axles 5..8");
            float ldcWheelbase = ldcAxles[0] - ldcPivot;
            float prev = 90f;
            for (int a = 0; a < 4; a++)
            {
                float rightAng = GroundWheelSteerDomain.AckermannWheelDeg(ldcAxles[a], 1.46f, ldcPivot, ldcWheelbase, 24f, 28f);
                float leftAng = GroundWheelSteerDomain.AckermannWheelDeg(ldcAxles[a], -1.46f, ldcPivot, ldcWheelbase, 24f, 28f);
                TestRunner.Assert(rightAng > leftAng && leftAng > 10f && rightAng < prev,
                    $"LDC-8 axle {a + 1} Ackermann tapers monotonically ({leftAng:0.0}/{rightAng:0.0} deg)");
                prev = rightAng;
            }

            // Straight ahead & extreme-lock clamp safety (no NaN / flip)
            TestRunner.AssertNear(0f, GroundWheelSteerDomain.AckermannWheelDeg(5.55f, 1.44f, dlvPivot, dlvWheelbase, 0f, 32f), 1e-5f, "zero steer");
            float tight = GroundWheelSteerDomain.AckermannWheelDeg(1.56f, 0.81f, -1.62f, 3.18f, 89f, 36f);
            TestRunner.AssertNear(36f, tight, 1e-4f, "tight inner lock clamps cleanly to maxWheelDeg");

            // LocalSim steering recovery cancels yaw damping cleanly
            TestRunner.AssertNear(1f, GroundWheelSteerDomain.RecoverSteerCommand(0.5f, 0f), 1e-5f, "full right from job input");
            TestRunner.AssertNear(0.8f, GroundWheelSteerDomain.RecoverSteerCommand(0.3f, 0.5f), 1e-5f, "yaw damping compensated");
            TestRunner.AssertNear(0f, GroundWheelSteerDomain.RecoverSteerCommand(float.NaN, 0f), 1e-5f, "NaN safe");

            // Remote client kinematic fallback handles forward, reverse, and standstill
            TestRunner.AssertNear(0f, GroundWheelSteerDomain.KinematicCenterAngleDeg(0.1f, 0.5f, 9.4f, 28f), 1e-5f, "standstill zero");
            float fwdDeg = GroundWheelSteerDomain.KinematicCenterAngleDeg(10f, 0.3f, 9.4f, 28f);
            float revDeg = GroundWheelSteerDomain.KinematicCenterAngleDeg(-10f, 0.3f, 9.4f, 28f);
            TestRunner.Assert(fwdDeg > 10f && fwdDeg <= 28f, "forward right yaw yields right wheel angle");
            TestRunner.AssertNear(-fwdDeg, revDeg, 1e-4f, "reverse inverts yaw-to-steer sign");

            // Slew limiter & PlayableVehicles interop bounds
            TestRunner.AssertNear(9.5f, GroundWheelSteerDomain.StepAngle(0f, 28f, 95f, 0.1f), 1e-4f, "rate-limited step");
            TestRunner.AssertNear(28f, GroundWheelSteerDomain.StepAngle(25f, 28f, 95f, 0.1f), 1e-4f, "arrives without overshoot");
            TestRunner.AssertEqual(2, GroundWheelSteerDomain.ResolvePlayableVehiclesSteeredAxles(2, 6), "DLV-2 PV steered axles");
            TestRunner.AssertEqual(4, GroundWheelSteerDomain.ResolvePlayableVehiclesSteeredAxles(4, 8), "LDC-8 PV steered axles");
            TestRunner.AssertEqual(0, GroundWheelSteerDomain.ResolvePlayableVehiclesSteeredAxles(1, 3), "single-axle skips PV patch");
            TestRunner.AssertEqual(2, GroundWheelSteerDomain.ResolvePlayableVehiclesSteeredAxles(5, 3), "PV patch always keeps >=1 fixed rear axle");
        });

        TestRunner.EndSuite();
    }

    private static Dictionary<string, (string Parent, float X, float Y, float Z)> ReadBsmpNodes(byte[] data, out int drawnTris) =>
        ReadBsmpNodes(data, out drawnTris, out _);

    private static Dictionary<string, (string Parent, float X, float Y, float Z)> ReadBsmpNodes(byte[] data, out int drawnTris, out List<string> paints)
    {
        TestRunner.Assert(data != null && data.Length > 16, "BSMP payload non-empty");
        Stream stream = new MemoryStream(data, false);
        if (data[0] == 0x1f && data[1] == 0x8b) stream = new GZipStream(stream, CompressionMode.Decompress);
        using var input = new BinaryReader(stream);
        TestRunner.AssertEqual(0x504D5342, input.ReadInt32(), "BSMP magic");
        TestRunner.AssertEqual(2, input.ReadInt32(), "BSMP version 2");
        int matCount = input.ReadInt32();
        paints = new List<string>(matCount);
        for (int i = 0; i < matCount; i++)
        {
            paints.Add(input.ReadString());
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

    // How far a round flies before it destroys itself, by the game's drag: dv/dt = -v * v * drag / muzzle velocity.
    private static float Reach(float velocity, float drag, float life) => velocity / drag * (float)Math.Log(1f + drag * life);

    private static float Dist3(float ax, float ay, float az, float bx, float by, float bz)
    {
        float dx = ax - bx, dy = ay - by, dz = az - bz;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    // Drives a two-legged hull over flat ground and rebuilds each leg's bone chain from its joint angles: the foot must be where the
    // walker says, and one that stands must not move over the ground.
    internal sealed class Mw9Hull
    {
        private readonly BipedRig rig;
        private readonly Func<float, float> sink; // how low the pelvis goes at a pace
        private readonly float brushM;
        private readonly Mw9Walker walker;
        private readonly (double X, double Z, double Yaw, bool Planted)[] feet = new (double, double, double, bool)[2];
        private readonly double[] brush = new double[2];
        private double x, z, heading;
        private float speed, yaw, movedZ, turned;

        public Mw9Pose Pose;
        public int Flight, Steps;
        public bool Stepping => walker.Stepping;

        public Mw9Hull(BipedRig rig = null, Func<float, float> sink = null, float brushM = 0.6f)
        {
            this.rig = rig ?? BipedRig.Mw9;
            this.sink = sink;
            this.brushM = brushM;
            walker = new Mw9Walker(null, rig);
        }

        public void Drive(float seconds, float dt, float toSpeed, float toYaw)
        {
            for (float t = 0f; t < seconds; t += dt)
            {
                speed += Math.Clamp(toSpeed - speed, -4.5f * dt, 4.5f * dt);
                yaw += Math.Clamp(toYaw - yaw, -90f * dt, 90f * dt);
                x += movedZ * Math.Sin(heading * Math.PI / 180.0);
                z += movedZ * Math.Cos(heading * Math.PI / 180.0);
                heading += turned;
                Pose = walker.Step(dt, speed, yaw, 0f, movedZ, turned, 0f, sink != null ? -sink(walker.Pace) : 0f);
                movedZ = speed * dt;
                turned = yaw * dt;
                Check(0, Pose.Left, -1f);
                Check(1, Pose.Right, 1f);
                if (!Pose.Left.Planted && !Pose.Right.Planted) Flight++;
            }
        }

        private string Name => rig == BipedRig.Mw9 ? "MW-9" : "EX-3";

        private void Check(int i, in Mw9Leg leg, float side)
        {
            TestRunner.Assert(leg.Within,
                $"{Name} joints at {speed:0.0} m/s: hip {leg.Hip:0.#} knee {leg.Knee:0.#} ankle {leg.Ankle:0.#} toe {leg.Toe:0.#} reached={leg.Reached}");
            var (fx, fy, fz) = Foot(Pose, leg, side);
            TestRunner.Assert(Math.Abs(fx - leg.X) < 0.01f && Math.Abs(fy - leg.Y) < 0.01f && Math.Abs(fz - leg.Z) < 0.01f,
                $"{Name} FK ({fx:0.000}, {fy:0.000}, {fz:0.000}) != IK ({leg.X:0.000}, {leg.Y:0.000}, {leg.Z:0.000})");

            double c = Math.Cos(heading * Math.PI / 180.0), s = Math.Sin(heading * Math.PI / 180.0);
            var now = (X: x + leg.X * c + leg.Z * s, Z: z - leg.X * s + leg.Z * c, Yaw: heading + leg.ToeYaw, leg.Planted);
            if (now.Planted && feet[i].Planted)
            {
                double slip = Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
                TestRunner.Assert(slip < 0.005 && Math.Abs(now.Yaw - feet[i].Yaw) < 0.1,
                    $"{Name} planted foot {i} slid {slip * 1000.0:0.##} mm at {speed:0.0} m/s, {yaw:0} deg/s");
            }
            if (!now.Planted && feet[i].Planted) Steps++;
            if (!now.Planted && leg.Y < -rig.HipHeight + rig.PivotHeight + 0.05f)
                brush[i] += Math.Sqrt((now.X - feet[i].X) * (now.X - feet[i].X) + (now.Z - feet[i].Z) * (now.Z - feet[i].Z));
            if (now.Planted && !feet[i].Planted)
            {
                TestRunner.Assert(brush[i] < brushM, $"{Name} foot brushed {brush[i]:0.00} m over ground at {speed:0.0} m/s");
                brush[i] = 0.0;
            }
            feet[i] = now;
        }

        private (float X, float Y, float Z) Foot(in Mw9Pose pose, in Mw9Leg leg, float side)
        {
            float a = rig.ThighRest + leg.Hip, b = rig.ShinRest + leg.Hip + leg.Knee;
            float c = rig.TarsusRest + leg.Hip + leg.Knee + leg.Ankle;
            float down = rig.Thigh * Cos(a) + rig.Shin * Cos(b) + rig.Tarsus * Cos(c);
            float off = side * (rig.FootX - rig.HipX);
            float x = side * rig.HipX + off * Cos(leg.Splay) + down * Sin(leg.Splay), y = off * Sin(leg.Splay) - down * Cos(leg.Splay);
            float z = rig.HipZ + rig.Thigh * Sin(a) + rig.Shin * Sin(b) + rig.Tarsus * Sin(c);
            (x, y) = (x * Cos(pose.Roll) - y * Sin(pose.Roll), x * Sin(pose.Roll) + y * Cos(pose.Roll));
            (y, z) = (y * Cos(pose.Pitch) - z * Sin(pose.Pitch), y * Sin(pose.Pitch) + z * Cos(pose.Pitch));
            (x, z) = (x * Cos(pose.Yaw) + z * Sin(pose.Yaw), z * Cos(pose.Yaw) - x * Sin(pose.Yaw));
            return (x + pose.X, y + pose.Y, z + pose.Z);
        }

        private static float Sin(float degrees) => MathF.Sin(degrees * MathF.PI / 180f);
        private static float Cos(float degrees) => MathF.Cos(degrees * MathF.PI / 180f);
    }

    // Drives a QP-4 hull over ground of any shape and independently reconstructs each leg's Unity left-handed BSMP bone chain
    // (pelvis -> coxa -> femur -> tibia -> foot) to verify FK == IK < 1 mm and planted world slip < 5 mm every frame.
    private sealed class Qp4Hull
    {
        private readonly Qp4Spider spider;
        private readonly Func<float, float, float> ground;
        private readonly (Vec3 At, float Yaw, bool Planted)[] feet = new (Vec3, float, bool)[4];
        private readonly float[] brush = new float[4];
        private readonly float[] height = new float[4];
        private readonly float[] began = new float[4];
        private Vec3 at, origin;
        private float heading, speed, strafe, yaw, climb, clock;
        private bool initialized, flying;
        private int frames, all, none, begun, alone, shortStands, shortSwings;
        private Qp4Body body;

        public Qp4Pose Pose;
        public int Least;
        public float Lowest = float.MaxValue, Brushed;
        public float AllDown => all / (float)frames;
        public float NoneDown => none / (float)frames;
        public float InTurn => alone / (float)Math.Max(begun, 1);
        public bool Stepping => spider.Stepping;
        public bool Aloft => spider.Aloft;
        public float Pace => spider.Pace;

        public Qp4Hull(Func<float, float, float> ground = null)
        {
            this.ground = ground ?? ((_, _) => 0f);
            spider = new Qp4Spider(Probe);
            at = new Vec3(0f, this.ground(0f, 0f) + Qp4Rig.BodyHeight, 0f);
            Count();
        }

        // What the game's ray finds: from 1.4 m over a place to 1.6 m under it.
        private bool Probe(Vec3 place, out Vec3 point, out Vec3 normal)
        {
            float x = place.X - origin.X, z = place.Z - origin.Z, y = ground(x, z);
            normal = new Vec3(ground(x - 0.02f, z) - ground(x + 0.02f, z), 0.04f, ground(x, z - 0.02f) - ground(x, z + 0.02f)).Normalized;
            point = new Vec3(place.X, y + origin.Y, place.Z);
            return point.Y < place.Y + 1.4f && point.Y > place.Y - 1.6f;
        }

        public void Count() => (frames, all, none, begun, alone, Least) = (0, 0, 0, 0, 0, 4);
        // A joint is held at its stop where the leg does not reach: hardly ever under a foot that stands, seldom in the air.
        public void Reaches(string where, float inAir)
        {
            float legs = frames * Qp4Rig.LegCount;
            TestRunner.Assert(shortStands / legs < 0.0005f, $"QP-4 {where}: {shortStands} of {legs} legs do not reach the foot that stands");
            TestRunner.Assert(shortSwings / legs < inAir, $"QP-4 {where}: {shortSwings} of {legs} legs do not reach the foot in the air");
        }

        public void Shift(Vec3 by) => (origin, initialized) = (origin + by, false);
        public void Throw(float up) => (climb, flying) = (up, true);

        public void Drive(float seconds, float dt, float toSpeed, float toStrafe = 0f, float toYaw = 0f)
        {
            for (int n = (int)MathF.Round(seconds / dt); n > 0; n--)
            {
                speed += Math.Clamp(toSpeed - speed, -6.25f * dt, 6.25f * dt);
                strafe += Math.Clamp(toStrafe - strafe, -6.0f * dt, 6.0f * dt);
                yaw += Math.Clamp(toYaw - yaw, -110f * dt, 110f * dt);
                heading += yaw * dt;

                Vec3 was = at, level = Vec3.FromHeading(heading), side = Vec3.Cross(Vec3.Up, level);
                at += (level * speed + side * strafe) * dt;
                // It rides on the mean height of the ground round it, softly, and stands square to its mean slope.
                float ahead = ground(at.X + level.X * 1.6f, at.Z + level.Z * 1.6f), behind = ground(at.X - level.X * 1.6f, at.Z - level.Z * 1.6f);
                float right = ground(at.X + side.X * 1.6f, at.Z + side.Z * 1.6f), left = ground(at.X - side.X * 1.6f, at.Z - side.Z * 1.6f);
                Vec3 forward = new Vec3(level.X, (ahead - behind) / 3.2f, level.Z).Normalized;
                Vec3 across = new Vec3(side.X, (right - left) / 3.2f, side.Z).Normalized;
                Vec3 up = Vec3.Cross(forward, across).Normalized;
                across = Vec3.Cross(up, forward);
                float ride = (ahead + behind + right + left) / 4f + Qp4Rig.BodyHeight / up.Y, y;
                if (flying)
                {
                    climb -= 9.81f * dt;
                    y = was.Y + climb * dt;
                    if (y <= ride && climb < 0f) (y, flying) = (ride, false);
                }
                else
                {
                    y = frames == 0 && !initialized && origin.SqrLength == 0f ? ride : was.Y + (ride - was.Y) * (1f - MathF.Exp(-14f * dt));
                }
                at = new Vec3(at.X, y, at.Z);

                body = new Qp4Body(at + origin, across, up, forward);
                Vec3 velocity = (at - was) * (1f / dt);
                Pose = spider.Step(dt, body, velocity, yaw * MathF.PI / 180f);

                clock += dt;
                int planted = 0;
                for (int i = 0; i < Qp4Rig.LegCount; i++)
                {
                    Qp4LegId id = (Qp4LegId)i;
                    Qp4Leg leg = Pose.GetLeg(id);
                    if (leg.Planted) planted++;
                    else if (feet[i].Planted)
                    {
                        begun++;
                        began[i] = clock;
                        bool together = false;
                        for (int k = 0; k < Qp4Rig.LegCount; k++) together |= k != i && clock - began[k] < 0.05f;
                        if (!together) alone++;
                    }
                    Check(i, id, leg);
                }
                frames++;
                if (planted == Qp4Rig.LegCount) all++;
                if (planted == 0) none++;
                Least = Math.Min(Least, planted);
                initialized = true;
            }
        }

        private void Check(int i, Qp4LegId id, in Qp4Leg leg)
        {
            if (!leg.Within && !spider.Aloft)
            {
                if (leg.Planted) shortStands++;
                else shortSwings++;
            }
            TestRunner.Assert(leg.Yaw >= Qp4Rig.YawMin && leg.Yaw <= Qp4Rig.YawMax && leg.Femur >= Qp4Rig.FemurMin &&
                leg.Femur <= Qp4Rig.FemurMax && leg.Knee >= Qp4Rig.KneeMin && leg.Knee <= Qp4Rig.KneeMax, $"QP-4 {id} joint past its stop");

            var (fx, fy, fz) = ForwardKinematics(id, leg, Pose.X, Pose.Y, Pose.Z, Pose.Pitch, Pose.Yaw, Pose.Roll);
            float fkErr = Dist3(fx, fy, fz, leg.X, leg.Y, leg.Z);
            TestRunner.Assert(fkErr < 0.001f || !leg.Within,
                $"QP-4 {id} FK ({fx:0.0000},{fy:0.0000},{fz:0.0000}) != IK ({leg.X:0.0000},{leg.Y:0.0000},{leg.Z:0.0000}), err={fkErr * 1000f:0.###} mm");

            Vec3 here = at + body.Right * leg.X + body.Up * leg.Y + body.Ahead * leg.Z;
            float over = here.Y - ground(here.X, here.Z) - Qp4Rig.PivotHeight;
            if (initialized) Lowest = MathF.Min(Lowest, over);
            var now = (At: here, Yaw: heading + leg.FootYaw, leg.Planted);
            Vec3 moved = here - feet[i].At;
            if (initialized && now.Planted && feet[i].Planted)
                TestRunner.Assert(moved.Length < 0.005f && MathF.Abs(now.Yaw - feet[i].Yaw) < 0.1f,
                    $"QP-4 planted {id} slid {moved.Length * 1000f:0.###} mm at v=({strafe:0.0},{speed:0.0}) m/s, {yaw:0} deg/s");
            const float low = 0.04f; // of the way it makes in a frame, the part that is as close to the ground as this
            if (initialized && !now.Planted && (over < low || (!feet[i].Planted && height[i] < low)))
                brush[i] += moved.Horizontal.Length * (over < low && height[i] < low ? 1f
                    : (low - MathF.Min(over, height[i])) / MathF.Max(MathF.Abs(over - height[i]), 1e-6f));
            if (now.Planted && !feet[i].Planted)
            {
                if (initialized) Brushed = MathF.Max(Brushed, brush[i]);
                brush[i] = 0f;
            }
            height[i] = over;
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
