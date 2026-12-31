using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Tests.Suites;

internal static class MapRailNetworkTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("Map Permanent Rail Network & AT-86 Rail Guidance");

        TestRunner.Run("MapManifest parses JSON with and without rails cleanly (100% backward compatible)", () =>
        {
            const string legacyJson = """
            {
              "id": "legacy_island",
              "displayName": "Legacy Island",
              "prefabName": "bs_legacy_island",
              "biome": "tropical",
              "sizeX": 81920,
              "sizeY": 81920,
              "gridX": 16,
              "gridY": 16,
              "offsetX": 80000,
              "offsetY": 80000,
              "strips": [{ "name": "Main", "surface": "paved" }],
              "roads": [{ "kind": "paved", "points": [0, 10, 0, 100, 10, 0] }]
            }
            """;
            MapManifest legacy = MapManifest.Parse(legacyJson);
            TestRunner.Assert(legacy != null, "legacy manifest parsed");
            TestRunner.AssertEqual(null, legacy.Problem(), "legacy manifest has no problem");
            TestRunner.Assert(legacy.rails != null && legacy.rails.Length == 0, "legacy manifest defaults rails to empty array");
            TestRunner.Assert(!MapRailNetwork.FromManifest(legacy).HasRails, "legacy manifest builds empty rail network");

            const string railJson = """
            {
              "id": "kaizen_test",
              "displayName": "Kaizen Test",
              "prefabName": "bs_kaizen_test",
              "biome": "tropical",
              "sizeX": 81920,
              "sizeY": 81920,
              "gridX": 16,
              "gridY": 16,
              "offsetX": 80000,
              "offsetY": 80000,
              "strips": [{ "name": "Airport", "surface": "paved" }],
              "rails": [
                {
                  "name": "Mainline",
                  "class": "mainline",
                  "gauge": 1.435,
                  "loop": false,
                  "elevated": true,
                  "points": [0.0, 24.5, 0.0, 0.0, 48.0, 800.0, 0.0, 78.0, 1600.0],
                  "stations": [
                    { "name": "Central", "x": 0.0, "y": 24.5, "z": 0.0, "yaw": 0.0 }
                  ]
                },
                {
                  "name": "Yard Loop",
                  "class": "siding",
                  "loop": true,
                  "elevated": false,
                  "points": [500.0, 10.0, 0.0, 700.0, 10.0, 0.0, 700.0, 10.0, 200.0, 500.0, 10.0, 200.0]
                }
              ]
            }
            """;
            MapManifest modern = MapManifest.Parse(railJson);
            TestRunner.Assert(modern != null && modern.Problem() == null, "modern rail manifest valid");
            TestRunner.AssertEqual(2, modern.rails.Length, "two rail lines parsed");
            TestRunner.AssertEqual("Mainline", modern.rails[0].name, "line 0 name");
            TestRunner.AssertEqual("mainline", modern.rails[0].@class, "line 0 class");
            TestRunner.AssertNear(1.435f, modern.rails[0].gauge, 1e-4f, "line 0 standard gauge");
            TestRunner.Assert(!modern.rails[0].loop && modern.rails[0].elevated, "line 0 elevated non-loop");
            TestRunner.AssertEqual(9, modern.rails[0].points.Length, "line 0 flat xyz count");
            TestRunner.AssertEqual(1, modern.rails[0].stations.Length, "line 0 station count");
            TestRunner.AssertEqual("Central", modern.rails[0].stations[0].name, "line 0 station name");
            TestRunner.AssertNear(24.5f, modern.rails[0].stations[0].y, 1e-4f, "line 0 station Y");
            TestRunner.Assert(modern.rails[1].loop && !modern.rails[1].elevated, "line 1 ground loop");
            TestRunner.AssertNear(1.435f, modern.rails[1].gauge, 1e-4f, "omitted gauge defaults to 1.435 m");

            MapRailNetwork net = MapRailNetwork.FromManifest(modern);
            TestRunner.Assert(net.HasRails, "network has rails");
            TestRunner.AssertEqual(2, net.LineCount, "2 valid rail lines");
            TestRunner.AssertEqual(6, net.SegmentCount, "2 open segments + 4 closed loop segments");
            TestRunner.Assert(net.TotalKm > 2.39f && net.TotalKm < 2.42f, $"total rail km ~2.40 km (got {net.TotalKm:0.###})");
        });

        TestRunner.Run("MapRailNetwork spatial lookup across 250 m cell boundaries, alignment, reverse direction and curvature", () =>
        {
            // Quarter-circle right-hand arc of radius 400 m (spans multiple 250 m buckets), starting at (0, 10, 0) heading +Z.
            const float radius = 400f;
            const float bedY = 10f;
            const int steps = 40;
            var pts = new float[(steps + 1) * 3];
            for (int i = 0; i <= steps; i++)
            {
                float theta = i * (MathF.PI * 0.5f / steps);
                // Center at (+radius, bedY, 0): at theta=0 -> (0, 10, 0) heading +Z; curving right toward (+radius, 10, +radius).
                pts[i * 3] = radius * (1f - MathF.Cos(theta));
                pts[i * 3 + 1] = bedY;
                pts[i * 3 + 2] = radius * MathF.Sin(theta);
            }
            var rail = new MapManifest.Rail { name = "Arc", @class = "mainline", points = pts };
            MapRailNetwork net = MapRailNetwork.FromRails(new[] { rail });
            TestRunner.AssertEqual(steps, net.SegmentCount, "all arc segments indexed");

            // Query mid-arc (45 deg), 2.0 m to the right of centerline (toward arc center).
            float midTheta = MathF.PI * 0.25f;
            var midPos = new Vec3(radius * (1f - MathF.Cos(midTheta)), bedY + MapRailNetwork.DefaultRailheadOffsetM, radius * MathF.Sin(midTheta));
            var midFwd = new Vec3(MathF.Sin(midTheta), 0f, MathF.Cos(midTheta));
            var midRight = new Vec3(midFwd.Z, 0f, -midFwd.X);

            Vec3 queryRight = midPos + midRight * 2.0f;
            TestRunner.Assert(net.TrySample(queryRight, midFwd, 5f, out MapRailSample fwdSample), "forward sample hits arc");
            TestRunner.AssertNear(bedY + 0.45f, fwdSample.RailheadY, 0.02f, "railhead elevation is bed + 0.45 m");
            TestRunner.AssertNear(2.0f, fwdSample.DistanceM, 0.08f, "horizontal distance ~2 m");
            TestRunner.AssertNear(2.0f, fwdSample.LateralM, 0.08f, "positive lateral offset when right of forward");
            TestRunner.Assert(Vec3.Dot(fwdSample.Forward.Horizontal.Normalized, midFwd) > 0.999f, "forward tangent aligned with travel");
            TestRunner.AssertNear(1f / radius, fwdSample.Curvature, 0.0005f, "positive curvature (+1/R) for right-hand bend");

            // Reverse travel at the exact same position: tangent flips, lateral flips to left (-2 m), curvature flips to left (-1/R).
            TestRunner.Assert(net.TrySample(queryRight, -midFwd, 5f, out MapRailSample revSample), "reverse sample hits arc");
            TestRunner.Assert(Vec3.Dot(revSample.Forward.Horizontal.Normalized, -midFwd) > 0.999f, "reverse tangent aligned with reverse travel");
            TestRunner.AssertNear(-2.0f, revSample.LateralM, 0.08f, "reverse lateral offset flips sign");
            TestRunner.AssertNear(-1f / radius, revSample.Curvature, 0.0005f, "reverse curvature flips sign");

            // Outside maxDistM misses cleanly.
            TestRunner.Assert(!net.TrySample(midPos + midRight * 12f, midFwd, 5f, out _), "point 12 m off rail misses 5 m query");

            // Degenerate/NaN rails are skipped safely.
            var bad = new MapManifest.Rail { points = new[] { float.NaN, 0f, 0f, 10f, 0f, 0f } };
            TestRunner.Assert(!MapRailNetwork.FromRails(new[] { bad, null }).HasRails, "NaN and null rails ignored");
        });

        TestRunner.Run("MapRailNetwork selects aligned branch cleanly at switches and ignores perpendicular crossings", () =>
        {
            // Mainline runs straight North (+Z) along x = 0; Siding diverges at z = 100 toward +25 deg right.
            float angle = 25f * (MathF.PI / 180f);
            var mainline = new MapManifest.Rail
            {
                name = "Mainline",
                points = new[] { 0f, 10f, 0f, 0f, 10f, 100f, 0f, 10f, 300f },
            };
            var siding = new MapManifest.Rail
            {
                name = "Siding",
                points = new[] { 0f, 10f, 100f, MathF.Sin(angle) * 200f, 10f, 100f + MathF.Cos(angle) * 200f },
            };
            // Perpendicular East-West diamond crossing at z = 200.
            var crossTrack = new MapManifest.Rail
            {
                name = "Cross",
                points = new[] { -100f, 10f, 200f, 100f, 10f, 200f },
            };

            MapRailNetwork net = MapRailNetwork.FromRails(new[] { mainline, siding, crossTrack });

            // Train just past the switch frog, 0.4 m slightly toward the siding side, but pointed straight North -> picks Mainline (line 0).
            var nearSwitch = new Vec3(0.4f, 10.45f, 101.2f);
            TestRunner.Assert(net.TrySample(nearSwitch, Vec3.Forward, 4.5f, out MapRailSample straightPick), "switch straight sample");
            TestRunner.AssertEqual(0, straightPick.LineIndex, "heading straight picks Mainline over slightly closer siding");

            // Train pointed +24 deg into the siding -> picks Siding (line 1).
            Vec3 sidingFwd = Vec3.FromHeading(24f);
            TestRunner.Assert(net.TrySample(nearSwitch, sidingFwd, 4.5f, out MapRailSample divergePick), "switch diverging sample");
            TestRunner.AssertEqual(1, divergePick.LineIndex, "heading toward diverging branch picks Siding");

            // Diamond crossing at (0.3, 10.45, 200.0): closer to cross-track (0.0 m) than mainline (0.3 m), heading North -> stays on Mainline!
            TestRunner.Assert(net.TrySample(new Vec3(0.3f, 10.45f, 200f), Vec3.Forward, 4.5f, out MapRailSample diamondPick), "diamond crossing sample");
            TestRunner.AssertEqual(0, diamondPick.LineIndex, "diamond crossing never snaps onto perpendicular track");
        });

        TestRunner.Run("MapRailNetwork separates Kaizen-style elevated viaduct from ground track below and interpolates viaduct grade", () =>
        {
            // Ground harbour track at y = 6.5 m running East-West; Kaizen elevated Freight Line ramping 24.5 m -> 78.0 m running North-South overhead.
            var groundTrack = new MapManifest.Rail
            {
                name = "Harbour",
                elevated = false,
                points = new[] { -200f, 6.5f, 500f, 200f, 6.5f, 500f },
            };
            var viaduct = new MapManifest.Rail
            {
                name = "Kaizen Freight Line",
                elevated = true,
                points = new[] { 0f, 24.5f, 0f, 0f, 78.0f, 1000f },
            };
            MapRailNetwork net = MapRailNetwork.FromRails(new[] { groundTrack, viaduct });

            // Midpoint of viaduct ramp at z = 500 -> bedY = 51.25 m, railheadY = 51.70 m.
            float expectedViaductRailY = 51.25f + MapRailNetwork.DefaultRailheadOffsetM;
            TestRunner.Assert(net.TrySample(new Vec3(0.2f, expectedViaductRailY, 500f), Vec3.Forward, 4.5f, out MapRailSample highSample), "viaduct sample hits");
            TestRunner.AssertEqual(1, highSample.LineIndex, "picked elevated viaduct line");
            TestRunner.Assert(highSample.Elevated, "viaduct marked elevated");
            TestRunner.AssertNear(expectedViaductRailY, highSample.RailheadY, 0.02f, "viaduct railhead Y interpolated cleanly");
            TestRunner.Assert(highSample.Forward.Y > 0.05f, "viaduct 3D tangent carries upward ramp slope");

            // Ground train directly underneath at (0, 6.95, 500) -> picks ground track, never snaps up to 51.7 m viaduct!
            float expectedGroundRailY = 6.5f + MapRailNetwork.DefaultRailheadOffsetM;
            TestRunner.Assert(net.TrySample(new Vec3(0f, expectedGroundRailY, 500f), Vec3.Right, 4.5f, out MapRailSample lowSample), "ground sample hits");
            TestRunner.AssertEqual(0, lowSample.LineIndex, "ground train under viaduct stays on ground track");
            TestRunner.Assert(!lowSample.Elevated, "ground track not elevated");
            TestRunner.AssertNear(expectedGroundRailY, lowSample.RailheadY, 0.02f, "ground railhead Y exact");

            // Mid-air at y = 25 m (far from both 6.95 m and 51.7 m) -> misses both!
            TestRunner.Assert(!net.TrySample(new Vec3(0f, 25f, 500f), Vec3.Forward, 4.5f, out _), "vertical separation rejects out-of-elevation query");

            // TryHeight fast path matches elevated ramp elevation.
            TestRunner.Assert(net.TryHeight(new Vec3(0f, expectedViaductRailY + 0.5f, 500f), 7.5f, out float h), "TryHeight hits viaduct");
            TestRunner.AssertNear(expectedViaductRailY, h, 0.02f, "TryHeight returns exact railhead Y");
        });

        TestRunner.Run("TrainRailLock enforces enter/exit distance & heading hysteresis and track-bed suppression", () =>
        {
            var straight = new MapManifest.Rail { name = "Straight", points = new[] { 0f, 10f, 0f, 0f, 10f, 1000f } };
            MapRailNetwork net = MapRailNetwork.FromRails(new[] { straight });
            var railLock = new TrainRailLock();

            // 1) Outside SnapEnterM (5.0 m > 4.5 m) -> unlocked, pop-up track bed remains active.
            var farPos = new Vec3(5.0f, 10.45f, 100f);
            bool hasFar = net.TrySample(farPos, Vec3.Forward, railLock.SearchRadiusM, out MapRailSample farSample);
            railLock.Update(farPos, Vec3.Forward, hasFar, in farSample, 0.02f, immediate: false, out _);
            TestRunner.Assert(!railLock.Locked && !railLock.SuppressTrackBed, "5.0 m away does not enter lock");

            // 2) Inside SnapEnterM (2.0 m) but heading 42 deg off (> 35 deg EnterHeadingDeg) -> stays unlocked.
            var nearPos = new Vec3(2.0f, 10.45f, 100f);
            Vec3 angled42 = Vec3.FromHeading(42f);
            bool hasAngled = net.TrySample(nearPos, angled42, railLock.SearchRadiusM, out MapRailSample angledSample);
            railLock.Update(nearPos, angled42, hasAngled, in angledSample, 0.02f, immediate: false, out _);
            TestRunner.Assert(!railLock.Locked && !railLock.SuppressTrackBed, "42 deg heading refused on enter");

            // 3) Inside SnapEnterM (1.0 m) with 20 deg heading -> locks on, suppresses GroundTrackBed, ramps SnapBlend smoothly.
            Vec3 angled20 = Vec3.FromHeading(20f);
            var closePos = new Vec3(1.0f, 10.45f, 100f);
            bool hasClose = net.TrySample(closePos, angled20, railLock.SearchRadiusM, out MapRailSample closeSample);
            Vec3 snappedStep1 = railLock.Update(closePos, angled20, hasClose, in closeSample, 0.02f, immediate: false, out _);
            TestRunner.Assert(railLock.Locked && railLock.SuppressTrackBed, "1.0 m / 20 deg locks and suppresses track bed");
            TestRunner.Assert(railLock.SnapBlend > 0f && railLock.SnapBlend < 0.2f, "first step blends smoothly without jumping");
            TestRunner.Assert(MathF.Abs(snappedStep1.X - closePos.X) < 0.2f, "no single-frame teleport jump on enter");

            // Immediate spawn lock snaps straight to centerline (SnapBlend == 1).
            railLock.Reset();
            Vec3 snappedSpawn = railLock.Update(closePos, Vec3.Forward, hasClose, in closeSample, 0.02f, immediate: true, out Vec3 spawnFwd);
            TestRunner.Assert(railLock.Locked && railLock.SnapBlend > 0.99f, "immediate spawn lock snaps fully");
            TestRunner.AssertNear(0f, snappedSpawn.X, 1e-4f, "spawn X snapped to rail centerline");
            TestRunner.AssertNear(10.45f, snappedSpawn.Y, 1e-4f, "spawn Y snapped to exact railhead");
            TestRunner.Assert(Vec3.Dot(spawnFwd, Vec3.Forward) > 0.999f, "spawn forward aligned to rail");

            // 4) Hysteresis band: 6.0 m (> 4.5 m, <= 7.5 m) and 45 deg (> 35 deg, <= 55 deg) stay locked!
            var bandPos = new Vec3(6.0f, 10.45f, 120f);
            Vec3 angled45 = Vec3.FromHeading(45f);
            bool hasBand = net.TrySample(bandPos, angled45, railLock.SearchRadiusM, out MapRailSample bandSample);
            railLock.Update(bandPos, angled45, hasBand, in bandSample, 0.02f, immediate: false, out _);
            TestRunner.Assert(railLock.Locked && railLock.SuppressTrackBed, "stays locked inside hysteresis band (6 m / 45 deg)");

            // 5) Exit past SnapExitM (8.0 m > 7.5 m) -> cleanly unlocks and restores GroundTrackBed!
            var exitPos = new Vec3(8.0f, 10.45f, 140f);
            bool hasExit = net.TrySample(exitPos, Vec3.Forward, railLock.SearchRadiusM, out MapRailSample exitSample);
            railLock.Update(exitPos, Vec3.Forward, hasExit, in exitSample, 0.02f, immediate: false, out _);
            TestRunner.Assert(!railLock.Locked && !railLock.SuppressTrackBed, "unlocks cleanly past 7.5 m and restores track bed");
        });

        TestRunner.Run("TrainRailLock guidance centers AT-86 smoothly around curves, guards elevated viaducts and yields to intentional off-rail steering", () =>
        {
            // Curved elevated viaduct (R = 140 m, 90 deg right bend, climbing 3% grade).
            const float radius = 140f;
            const int steps = 45;
            var pts = new float[(steps + 1) * 3];
            for (int i = 0; i <= steps; i++)
            {
                float theta = i * (MathF.PI * 0.5f / steps);
                float arc = radius * theta;
                pts[i * 3] = radius * (1f - MathF.Cos(theta));
                pts[i * 3 + 1] = 20f + 0.03f * arc;
                pts[i * 3 + 2] = radius * MathF.Sin(theta);
            }
            var viaductRail = new MapManifest.Rail { name = "ViaductArc", elevated = true, points = pts };
            MapRailNetwork viaductNet = MapRailNetwork.FromRails(new[] { viaductRail });

            var way = new TrainWay();
            var helm = new TrainHelm();
            var railLock = new TrainRailLock();
            Vec3 pos = new Vec3(2.2f, 20.45f, 2f); // starts 2.2 m right of track centerline
            Vec3 fwd = Vec3.Forward;
            const float dt = 1f / 50f;
            const float speed = 12f;

            Func<Vec3, float> railHeight = p => viaductNet.TryHeight(p, TrainRailLock.SnapExitM, out float ry) ? ry : p.Y;
            float maxFinalLateral = 0f;

            for (int step = 0; step < 750; step++) // 15 seconds = 180 m along the 220 m curved viaduct
            {
                bool hit = viaductNet.TrySample(pos, fwd, railLock.SearchRadiusM, out MapRailSample sample);
                Vec3 snapped = railLock.Update(pos, fwd, hit, in sample, dt, immediate: step == 0, out Vec3 snappedFwd);
                TestRunner.Assert(railLock.Locked && railLock.SuppressTrackBed, $"step {step}: stays locked on viaduct");
                if (step == 0) way.Lay(snapped, snappedFwd, railHeight);
                else way.Step(snapped, snappedFwd, railHeight);

                float steer = TrainRailLock.GuideWheel(0f, speed, fwd, in sample, helm.LimitDegPerS(speed));
                float yawRateDeg = helm.Hold(steer, speed, snapped, snappedFwd, way, dt);
                float newHeading = TrainWay.Heading(fwd) + yawRateDeg * dt * (MathF.PI / 180f);
                fwd = new Vec3(MathF.Sin(newHeading), 0f, MathF.Cos(newHeading));
                float nextY = viaductNet.TryHeight(pos, TrainRailLock.SnapExitM, out float ry) ? ry : pos.Y;
                pos = new Vec3(pos.X + fwd.X * speed * dt, nextY, pos.Z + fwd.Z * speed * dt);

                if (step > 300) maxFinalLateral = MathF.Max(maxFinalLateral, MathF.Abs(sample.LateralM));
            }
            TestRunner.AssertEqual(1, way.Laid, "riding curved viaduct never triggers TrainWay relayout");
            TestRunner.Assert(maxFinalLateral < 0.35f, $"AT-86 converged smoothly onto curved viaduct centerline (max tail lateral {maxFinalLateral:0.00} m)");

            // Verify elevated rail strongly resists stray wheel input vs ground rail allowing deliberate full-lock exit.
            var straightGround = new MapManifest.Rail { name = "Ground", elevated = false, points = new[] { 0f, 10f, 0f, 0f, 10f, 500f } };
            var straightElevated = new MapManifest.Rail { name = "Elevated", elevated = true, points = new[] { 0f, 40f, 0f, 0f, 40f, 500f } };
            MapRailNetwork groundNet = MapRailNetwork.FromRails(new[] { straightGround });
            MapRailNetwork elevatedNet = MapRailNetwork.FromRails(new[] { straightElevated });
            TestRunner.Assert(groundNet.TrySample(new Vec3(0f, 10.45f, 50f), Vec3.Forward, 4.5f, out MapRailSample gSample), "ground straight sample");
            TestRunner.Assert(elevatedNet.TrySample(new Vec3(0f, 40.45f, 50f), Vec3.Forward, 4.5f, out MapRailSample eSample), "elevated straight sample");

            float limit = helm.LimitDegPerS(10f);
            float groundOverrideWheel = TrainRailLock.GuideWheel(1.0f, 10f, Vec3.Forward, in gSample, limit);
            float elevatedHeldWheel = TrainRailLock.GuideWheel(1.0f, 10f, Vec3.Forward, in eSample, limit);
            TestRunner.Assert(groundOverrideWheel > 0.55f, $"ground rail yields to deliberate hard lock ({groundOverrideWheel:0.00})");
            TestRunner.Assert(elevatedHeldWheel < 0.10f, $"elevated viaduct holds train safely on deck ({elevatedHeldWheel:0.00})");
        });

        TestRunner.Run("MapRailState Core port routes queries with zero cross-feature coupling and unbinds cleanly", () =>
        {
            MapRailState.ClearBindings();
            try
            {
                TestRunner.Assert(!MapRailState.Available && !MapRailState.HasRails, "empty port reports unavailable");
                TestRunner.Assert(!MapRailState.TrySample(Vec3.Zero, Vec3.Forward, 5f, out _), "empty port TrySample false");
                TestRunner.Assert(!MapRailState.TryHeight(Vec3.Zero, 5f, out _), "empty port TryHeight false");

                var rail = new MapManifest.Rail { name = "PortLine", points = new[] { 0f, 12f, 0f, 0f, 12f, 200f } };
                MapRailNetwork net = MapRailNetwork.FromRails(new[] { rail });
                Action unbind = MapRailState.PortSlot.Bind(net, "test");
                try
                {
                    TestRunner.Assert(MapRailState.Available && MapRailState.HasRails, "bound port active");
                    TestRunner.Assert(MapRailState.TrySample(new Vec3(1f, 12.45f, 100f), Vec3.Forward, 4.5f, out MapRailSample sample), "port TrySample hits");
                    TestRunner.AssertNear(12.45f, sample.RailheadY, 1e-4f, "port sample railhead Y");
                    TestRunner.Assert(MapRailState.TryHeight(new Vec3(1f, 12.45f, 100f), 4.5f, out float y) && MathF.Abs(y - 12.45f) < 1e-4f, "port TryHeight hits");
                }
                finally
                {
                    unbind();
                }

                TestRunner.Assert(!MapRailState.Available && !MapRailState.HasRails, "unbind clears port cleanly");
            }
            finally
            {
                MapRailState.ClearBindings();
            }
        });

        TestRunner.EndSuite();
    }
}
