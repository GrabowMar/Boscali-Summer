using System;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Tests.Suites;

internal static class StrategicAiTests
{
    public static void Run()
    {
        TestRunner.BeginSuite("5. Core.Ai.Strategic (TacticalSectorGrid, FrontlineSolver, ForceTasker)");

        TestRunner.Run("TacticalSectorGrid sector ownership counts, airbase anchors, clash & hold bounds", () =>
        {
            var grid = new TacticalSectorGrid(cellSize: 2000f, worldSize: 40000f);
            TestRunner.AssertEqual(20, grid.ResolutionX, "20x20 grid ResX");
            TestRunner.AssertEqual(20, grid.ResolutionY, "20x20 grid ResY");
            TestRunner.AssertEqual(400, grid.TotalSectors, "400 total sectors");

            var clampedGrid = new TacticalSectorGrid(cellSize: 100f, worldSize: 100000f);
            TestRunner.Assert(clampedGrid.TotalSectors <= TacticalSectorGrid.MaximumCells, "auto-scaled cell size respects MaximumCells");

            grid.RegisterNode(1, "FriendlyBase", -12000f, 0f, SectorControl.Friendly, 6000f, isAirbase: true);
            grid.RegisterNode(2, "HostileBase", 12000f, 0f, SectorControl.Hostile, 6000f, isAirbase: true);

            grid.AddTroopPresence(-6000f, 0f, weight: 10f, isHostile: false, influenceRadius: 8000f);
            grid.AddTroopPresence(6000f, 0f, weight: 10f, isHostile: true, influenceRadius: 8000f);
            grid.AddTroopPresence(0f, 0f, weight: 5f, isHostile: false, influenceRadius: 3000f);
            grid.AddTroopPresence(0f, 0f, weight: 5f, isHostile: true, influenceRadius: 3000f);

            grid.EvaluateSectors(0.5f);
            uint v1 = grid.GridVersion;
            TestRunner.Assert(v1 >= 1, "GridVersion incremented after evaluation");

            int sum = grid.FriendlySectorCount + grid.HostileSectorCount + grid.ContestedSectorCount + grid.NeutralSectorCount;
            TestRunner.AssertEqual(grid.TotalSectors, sum, "sector state counts sum to TotalSectors");
            TestRunner.Assert(grid.FriendlySectorCount > 0 && grid.HostileSectorCount > 0, "both sides hold sectors");
            TestRunner.Assert(grid.ContestedSectorCount > 0, "equal central forces yield contested sector(s)");

            TestRunner.Assert(grid.WorldToCell(-12000f, 0f, out int fc, out int fr), "friendly base in bounds");
            TestRunner.AssertEqual(SectorControl.Friendly, grid.GetSectorControl(fc, fr), "friendly base sector is Friendly");
            TestRunner.AssertNear(1f, grid.GetSectorHoldStrength(fc, fr), 1e-4f, "friendly airbase hold = 1");

            TestRunner.Assert(grid.WorldToCell(12000f, 0f, out int hc, out int hr), "hostile base in bounds");
            TestRunner.AssertEqual(SectorControl.Hostile, grid.GetSectorControl(hc, hr), "hostile base sector is Hostile");
            TestRunner.AssertNear(-1f, grid.GetSectorHoldStrength(hc, hr), 1e-4f, "hostile airbase hold = -1");

            TestRunner.Assert(grid.WorldToCell(0f, 0f, out int cc, out int cr), "center in bounds");
            TestRunner.AssertEqual(SectorControl.Contested, grid.GetSectorControl(cc, cr), "clash center is Contested");

            for (int r = 0; r < grid.ResolutionY; r++)
                for (int c = 0; c < grid.ResolutionX; c++)
                {
                    float hold = grid.GetSectorHoldStrength(c, r);
                    TestRunner.Assert(float.IsFinite(hold) && hold >= -1f && hold <= 1f, $"hold [{c},{r}]={hold} bounded in [-1,1]");
                }

            grid.EvaluateSectors(1.0f);
            TestRunner.AssertEqual(grid.TotalSectors,
                grid.FriendlySectorCount + grid.HostileSectorCount + grid.ContestedSectorCount + grid.NeutralSectorCount,
                "second evaluation sum invariant");
        });

        TestRunner.Run("TacticalSectorGrid frontline contour & trace generation stays bounded and valid", () =>
        {
            var grid = new TacticalSectorGrid(cellSize: 2000f, worldSize: 40000f);
            grid.RegisterNode(1, "West", -10000f, 0f, SectorControl.Friendly, 8000f, isAirbase: true);
            grid.RegisterNode(2, "East", 10000f, 0f, SectorControl.Hostile, 8000f, isAirbase: true);
            grid.AddTroopPresence(-4000f, 0f, 8f, isHostile: false, 10000f);
            grid.AddTroopPresence(4000f, 0f, 8f, isHostile: true, 10000f);
            grid.EvaluateSectors(0.5f);

            TestRunner.Assert(grid.FrontlineSegmentCount > 0 && grid.FrontlineSegmentCount <= 4096,
                $"FrontlineSegmentCount={grid.FrontlineSegmentCount} bounded in (0, 4096]");
            TestRunner.Assert(float.IsFinite(grid.FrontlineLengthMetres) && grid.FrontlineLengthMetres > 0f,
                $"FrontlineLengthMetres={grid.FrontlineLengthMetres} finite & positive");

            var points = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
            var lengths = new int[FrontlineTraceLimits.MaximumTraces];
            var pressure = new float[FrontlineTraceLimits.MaximumTraces];
            int traces = grid.CopyFrontlineTraces(points, lengths, pressure);

            TestRunner.Assert(traces > 0 && traces <= FrontlineTraceLimits.MaximumTraces, $"traceCount={traces} bounded");
            float minX = grid.OriginX, maxX = grid.OriginX + grid.ResolutionX * grid.CellSize;
            float minZ = grid.OriginZ, maxZ = grid.OriginZ + grid.ResolutionY * grid.CellSize;

            int offset = 0;
            for (int t = 0; t < traces; t++)
            {
                TestRunner.Assert(lengths[t] >= 2, $"trace[{t}] length={lengths[t]} >= 2");
                TestRunner.Assert(float.IsFinite(pressure[t]) && pressure[t] >= 0f && pressure[t] <= 1f, $"trace[{t}] pressure bounded");
                for (int i = 0; i < lengths[t]; i++)
                {
                    FrontlineTracePoint pt = points[offset++];
                    TestRunner.AssertFinite(pt.X, $"pt[{offset - 1}].X");
                    TestRunner.AssertFinite(pt.Z, $"pt[{offset - 1}].Z");
                    TestRunner.Assert(pt.X >= minX - 1f && pt.X <= maxX + 1f && pt.Z >= minZ - 1f && pt.Z <= maxZ + 1f,
                        $"trace point ({pt.X},{pt.Z}) within world bounds [{minX},{maxX}]x[{minZ},{maxZ}]");
                }
            }
            TestRunner.Assert(offset <= points.Length, "total copied trace points within buffer");

            Color32[] pixels = grid.BakeTexture(64, 64, true, 0.8f);
            TestRunner.AssertEqual(64 * 64, pixels.Length, "BakeTexture pixel length");
            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => grid.BakeTexture(0, 64, true, 1f), "BakeTexture 0 width throws");
            TestRunner.AssertThrows<ArgumentOutOfRangeException>(() => grid.BakeTexture(TacticalSectorGrid.MaximumTextureSize + 1, 64, true, 1f), "BakeTexture oversize throws");

            int beforeSea = grid.FrontlineSegmentCount;
            grid.SetSeaMask((_, _) => false);
            grid.SetSeaMask((x, z) => Math.Abs(z) > 6000f);
            grid.EvaluateSectors(0.5f);
            TestRunner.Assert(grid.FrontlineSegmentCount < beforeSea, "SetSeaMask drops frontline segments in sea band");

            int nodesBefore = grid.GetNodes().Count;
            grid.RegisterNode(999, "Bad", float.NaN, 0f, SectorControl.Friendly, 5000f, false);
            grid.RegisterNode(998, "Contested", 0f, 0f, SectorControl.Contested, 5000f, false);
            TestRunner.AssertEqual(nodesBefore, grid.GetNodes().Count, "invalid RegisterNode calls ignored");
            grid.AddTroopPresence(float.NaN, 0f, 10f, false);
            grid.AddTroopPresence(0f, 0f, -5f, false);

            TacticalSectorGrid twin = grid.NewBakeTwin();
            twin.CopyResultFrom(grid);
            TestRunner.AssertEqual(grid.FrontlineSegmentCount, twin.FrontlineSegmentCount, "CopyResultFrom segment count");
            TestRunner.AssertEqual(grid.FriendlySectorCount, twin.FriendlySectorCount, "CopyResultFrom friendly count");

            var pocketGrid = new TacticalSectorGrid(cellSize: 2000f, worldSize: 20000f);
            for (int a = -6000; a <= 6000; a += 2000)
            {
                pocketGrid.AddTroopPresence(a, -6000f, 10f, false, 1500f);
                pocketGrid.AddTroopPresence(a, 6000f, 10f, false, 1500f);
                pocketGrid.AddTroopPresence(-6000f, a, 10f, false, 1500f);
                pocketGrid.AddTroopPresence(6000f, a, 10f, false, 1500f);
            }
            pocketGrid.EvaluateSectors(0.5f);
            pocketGrid.EvaluateSectors(20f);
            TestRunner.Assert(pocketGrid.WorldToCell(0f, 0f, out int pc, out int pr), "pocket center valid cell");
            TestRunner.AssertEqual(SectorControl.Friendly, pocketGrid.GetSectorControl(pc, pr), "enclosed pocket claimed Friendly");
        });

        TestRunner.Run("FrontlineSolver.TrySlot returns valid slot coordinates and tangent unit vectors", () =>
        {
            var pts = new[]
            {
                new FrontlineTracePoint(0f, 0f),
                new FrontlineTracePoint(2000f, 0f),
                new FrontlineTracePoint(2000f, 2000f)
            };
            var lengths = new[] { 3 };

            TestRunner.Assert(FrontlineSolver.TrySlot(pts, lengths, 1, 1000f, 300f, lane: 0,
                out float x0, out float z0, out float tx0, out float tz0), "lane 0 TrySlot succeeds");
            TestRunner.AssertNear(1000f, x0, 1e-3f, "lane 0 projects to x=1000");
            TestRunner.AssertNear(0f, z0, 1e-3f, "lane 0 projects to z=0");
            TestRunner.AssertNear(1f, (float)Math.Sqrt(tx0 * tx0 + tz0 * tz0), 1e-5f, "lane 0 tangent unit length");
            TestRunner.AssertNear(1f, tx0, 1e-4f, "lane 0 tangent X");
            TestRunner.AssertNear(0f, tz0, 1e-4f, "lane 0 tangent Z");

            var diagPts = new[] { new FrontlineTracePoint(0f, 0f), new FrontlineTracePoint(3000f, 4000f) };
            var diagLen = new[] { 2 };
            TestRunner.Assert(FrontlineSolver.TrySlot(diagPts, diagLen, 1, 1500f, 2000f, lane: 1,
                out float x1, out float z1, out float tx1, out float tz1), "diag lane 1 succeeds");
            TestRunner.AssertNear(1f, (float)Math.Sqrt(tx1 * tx1 + tz1 * tz1), 1e-5f, "diag tangent unit length");
            TestRunner.AssertNear(0.6f, tx1, 1e-4f, "diag tangent X = 0.6");
            TestRunner.AssertNear(0.8f, tz1, 1e-4f, "diag tangent Z = 0.8");
            TestRunner.AssertNear(1500f + FrontlineSolver.LaneSpacing * 0.6f, x1, 1e-2f, "lane 1 offset +1*LaneSpacing along tangent X");
            TestRunner.AssertNear(2000f + FrontlineSolver.LaneSpacing * 0.8f, z1, 1e-2f, "lane 1 offset +1*LaneSpacing along tangent Z");

            TestRunner.Assert(FrontlineSolver.TrySlot(diagPts, diagLen, 1, 1500f, 2000f, lane: 2,
                out float x2, out float z2, out _, out _), "diag lane 2 succeeds");
            TestRunner.AssertNear(1500f - FrontlineSolver.LaneSpacing * 0.6f, x2, 1e-2f, "lane 2 offset -1*LaneSpacing along tangent X");
            TestRunner.AssertNear(2000f - FrontlineSolver.LaneSpacing * 0.8f, z2, 1e-2f, "lane 2 offset -1*LaneSpacing along tangent Z");

            TestRunner.Assert(!FrontlineSolver.TrySlot(null, diagLen, 1, 0f, 0f, 0, out _, out _, out _, out _), "null points -> false");
            TestRunner.Assert(!FrontlineSolver.TrySlot(diagPts, diagLen, 1, float.NaN, 0f, 0, out _, out _, out _, out _), "NaN target -> false");
            TestRunner.Assert(!FrontlineSolver.TrySlot(diagPts, diagLen, 1, 0f, 0f, -1, out _, out _, out _, out _), "negative lane -> false");
            TestRunner.Assert(!FrontlineSolver.TrySlot(diagPts, diagLen, 1, 1500f, 2000f, 1, out _, out _, out _, out _, maximumDistance: 50f),
                "exceeding maximumDistance after lane offset -> false");

            var grid = new TacticalSectorGrid(2000f, 40000f);
            grid.RegisterNode(1, "F", -10000f, 0f, SectorControl.Friendly, 8000f, true);
            grid.RegisterNode(2, "H", 10000f, 0f, SectorControl.Hostile, 8000f, true);
            grid.EvaluateSectors(0.5f);
            var gPts = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
            var gLens = new int[FrontlineTraceLimits.MaximumTraces];
            var gPress = new float[FrontlineTraceLimits.MaximumTraces];
            int nTraces = grid.CopyFrontlineTraces(gPts, gLens, gPress);
            TestRunner.Assert(FrontlineSolver.TrySlot(gPts, gLens, nTraces, 0f, 0f, 0,
                out float gx, out float gz, out float gtx, out float gtz), "TrySlot on live TacticalSectorGrid traces");
            TestRunner.AssertFinite(gx + gz, "live slot coords finite");
            TestRunner.AssertNear(1f, (float)Math.Sqrt(gtx * gtx + gtz * gtz), 1e-5f, "live slot tangent unit length");
        });

        TestRunner.Run("ForceTasker (GroundTasking & GroupFormation) deterministic selection & quotas", () =>
        {
            TestRunner.AssertEqual(0, GroundTasking.Quota(TheaterOpKind.Assault, 0), "0 usable -> 0 quota");
            TestRunner.AssertEqual(1, GroundTasking.Quota(TheaterOpKind.Recon, 5), "Recon -> 1");
            TestRunner.AssertEqual(2, GroundTasking.Quota(TheaterOpKind.Assault, 3), "Assault(3) -> 2");
            TestRunner.AssertEqual(3, GroundTasking.Quota(TheaterOpKind.Assault, 4), "Assault(4) -> 3");

            var groups = new[]
            {
                new GroupFacts(1, 5000f, 0f, usable: true, held: false, wave: false),
                new GroupFacts(2, 22000f, 0f, usable: true, held: false, wave: false),
                new GroupFacts(3, 22000f, 0f, usable: true, held: true, wave: false),
                new GroupFacts(4, 30000f, 0f, usable: true, held: false, wave: true),
                new GroupFacts(5, 1000f, 0f, usable: false, held: true, wave: false),
            };
            var chosen = new bool[groups.Length];
            int count = GroundTasking.Choose(groups, groups.Length, 0f, 0f, TheaterOpKind.Assault, chosen);

            TestRunner.AssertEqual(3, count, "3 groups chosen (2 in reach + 1 wave)");
            TestRunner.Assert(chosen[0] && !chosen[1] && chosen[2] && chosen[3] && !chosen[4], "exact group selection matches rules");

            var open = new[]
            {
                new OpenGroup(10, 0f, 0f, members: FrontlineSolver.GroupSize, ageSeconds: 5f),
                new OpenGroup(11, 2000f, 0f, members: 2, ageSeconds: 5f),
                new OpenGroup(12, 2000f, 0f, members: 2, ageSeconds: 25f),
            };
            TestRunner.AssertEqual(2, GroupFormation.Pick(open, open.Length, 0f, 0f), "picks straggler-eligible group");
            TestRunner.AssertEqual(2, GroupFormation.FreeLane(0b001011), "first free lane is 2");
        });

        TestRunner.EndSuite();
    }
}
