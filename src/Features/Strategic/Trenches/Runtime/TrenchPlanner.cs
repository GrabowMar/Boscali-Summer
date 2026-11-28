using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Trenches.Domain;

namespace BoscaliSummer.Features.Trenches.Runtime
{
    internal static class TrenchPlanner
    {
        public const float MaximumLineLength = 2400f;
        public const float AnchorSpacing = 60f;
        public const float CorridorWidth = 80f;
        private const int MaximumRuns = 8;

        private static readonly float[] traceX = new float[FrontlineTraceLimits.MaximumPoints];
        private static readonly float[] traceZ = new float[FrontlineTraceLimits.MaximumPoints];
        private static readonly float[] traceArc = new float[FrontlineTraceLimits.MaximumPoints];
        private static readonly float[] stationX = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[] stationZ = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[] inwardX = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[] inwardZ = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[] curveX = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[] curveZ = new float[TrenchLine.MaximumCurvePoints];
        private static readonly float[,] height = new float[TrenchLine.MaximumCurvePoints, TrenchTraceMath.DepthSearchLevels];
        private static readonly float[,] cost = new float[TrenchLine.MaximumCurvePoints, TrenchTraceMath.DepthSearchLevels];
        private static readonly int[] route = new int[TrenchLine.MaximumCurvePoints];
        private static readonly bool[] valid = new bool[TrenchLine.MaximumCurvePoints];
        private static readonly float[] runStarts = new float[MaximumRuns];
        private static readonly float[] runLengths = new float[MaximumRuns];
        private static readonly List<Vector3> anchorScratch = new List<Vector3>(64);

        internal sealed class PlanJob
        {
            public bool Planned;
            public TrenchLine Line;
            public int NextStation;
            public TrenchRefusal Refusal;
            internal IEnumerator<bool> Steps;
        }

        private sealed class SearchResult
        {
            public bool Ok;
            public TrenchRefusal Refusal;
        }

        private static readonly System.Diagnostics.Stopwatch planClock = new System.Diagnostics.Stopwatch();

        public static PlanJob BeginPlanWindow(int lineId, string name, FactionHQ owner, float pressure,
            FrontlineTracePoint[] points, int pointOffset, int pointCount, int windowStartStation,
            ITerritoryIngress territory,
            Func<float, float, bool> foliageAt = null, Func<float, float, float> roadDistanceAt = null,
            float[] airfieldX = null, float[] airfieldZ = null, int airfieldCount = 0)
        {
            var job = new PlanJob();
            job.Steps = PlanWindowSteps(job, lineId, name, owner, pressure, points, pointOffset, pointCount,
                windowStartStation, territory, foliageAt, roadDistanceAt, airfieldX, airfieldZ, airfieldCount);
            return job;
        }

        public static bool StepPlan(PlanJob job, double budgetMs)
        {
            planClock.Restart();
            while (job.Steps.MoveNext())
                if (planClock.Elapsed.TotalMilliseconds >= budgetMs) return false;
            return true;
        }

        private static IEnumerator<bool> PlanWindowSteps(PlanJob job, int lineId, string name, FactionHQ owner, float pressure,
            FrontlineTracePoint[] points, int pointOffset, int pointCount, int windowStartStation,
            ITerritoryIngress territory,
            Func<float, float, bool> foliageAt, Func<float, float, float> roadDistanceAt,
            float[] airfieldX, float[] airfieldZ, int airfieldCount)
        {
            job.Refusal = TrenchRefusal.None;
            if (points == null || territory == null || owner == null || pointCount < 2)
            {
                job.Refusal = TrenchRefusal.TooShort;
                yield break;
            }

            pointCount = Math.Min(pointCount, traceX.Length);
            float traceLength = 0f;
            for (int i = 0; i < pointCount; i++)
            {
                traceX[i] = points[pointOffset + i].X;
                traceZ[i] = points[pointOffset + i].Z;
                if (i > 0)
                {
                    traceLength += Scalar.Distance2D(traceX[i], traceZ[i], traceX[i - 1], traceZ[i - 1]);
                }
                traceArc[i] = traceLength;
            }
            if (traceLength < TrenchTraceMath.MinRunLength)
            {
                job.Refusal = TrenchRefusal.TooShort;
                yield break;
            }

            if (windowStartStation < 0) windowStartStation = 0;
            if (windowStartStation >= pointCount - 1)
            {
                job.Refusal = TrenchRefusal.NoStations;
                job.NextStation = 0;
                yield break;
            }
            int first = windowStartStation;
            bool closed = TrenchTraceMath.IsClosed(traceX, traceZ, pointCount);
            int usable = closed ? pointCount - 1 : pointCount;
            int last = TrenchTraceMath.WindowEnd(traceArc, usable, first, MaximumLineLength);
            if (last <= first)
            {
                job.Refusal = TrenchRefusal.NoStations;
                yield break;
            }
            job.NextStation = last + 1 < usable ? last + 1 : 0;

            int stations = TrenchTraceMath.Resample(traceX, traceZ, first, last - first + 1,
                TrenchTraceMath.CurveSpacing, closed && first == 0 && last == usable - 1,
                stationX, stationZ);
            if (stations < 4)
            {
                job.Refusal = TrenchRefusal.NoStations;
                yield break;
            }
            int count = stations;
            float spacing = Math.Max(TrenchTraceMath.CurveSpacing,
                (traceArc[last] - traceArc[first]) / Math.Max(1, count - 1));

            int runStart = 0, runCount = 0;
            float depthCenter = TrenchTraceMath.FireDepth;
            bool placed = false;
            for (int pass = 0; pass < 2 && !placed; pass++)
            {
                depthCenter = TrenchTraceMath.FireDepth + pass * TrenchTraceMath.BeachFallbackExtraDepth;
                var search = new SearchResult();
                IEnumerator<bool> searching = SearchOffsetsSteps(search, territory, owner, count, depthCenter,
                    foliageAt, roadDistanceAt, airfieldX, airfieldZ, airfieldCount);
                while (searching.MoveNext()) yield return false;
                job.Refusal = search.Refusal;
                if (!search.Ok)
                {
                    if (pass > 0 || job.Refusal != TrenchRefusal.NoGround) yield break;
                    continue;
                }
                int runs = TrenchTraceMath.SplitRuns(valid, count,
                    Mathf.Max(1, Mathf.CeilToInt(TrenchTraceMath.MinRunLength / spacing)),
                    runStarts, runLengths, MaximumRuns);
                if (runs <= 0)
                {
                    if (pass > 0) { job.Refusal = TrenchRefusal.NoRun; yield break; }
                    continue;
                }
                int best = 0;
                for (int r = 1; r < runs; r++)
                    if (runLengths[r] > runLengths[best]) best = r;
                runStart = (int)runStarts[best];
                runCount = (int)runLengths[best];
                placed = true;
            }
            if (!placed) yield break;

            var baseCurve = new Vector3[runCount];
            var inward = new Vector3[runCount];
            var offset = new float[runCount];
            var curve = new Vector3[runCount];
            var threat = new Vector3[runCount];
            float sector = (TrenchTraceMath.DepthSearchLevels - 1) * 0.5f;
            for (int j = 0; j < runCount; j++)
            {
                int s = runStart + j;
                float depth = depthCenter +
                    (route[s] - sector) * TrenchTraceMath.DepthSearchStep;
                baseCurve[j] = new Vector3(stationX[s], 0f, stationZ[s]);
                inward[j] = new Vector3(inwardX[s], 0f, inwardZ[s]);
                offset[j] = depth;
                curve[j] = new Vector3(curveX[s], height[s, route[s]], curveZ[s]);
                threat[j] = new Vector3(-inwardX[s], 0f, -inwardZ[s]);
            }

            TrenchLine built = new TrenchLine(lineId, name, owner, pressure, spacing, baseCurve, inward, offset,
                curve, threat)
            {
                Anchors = SampleAnchors(curve, AnchorSpacing)
            };
            int faction = owner.GetInstanceID();

            built.Validator = p => TrenchTerrain.TryGround(p, out _) &&
                territory.TryGetHoldStrength(faction, p.x, p.z, out float hold) &&
                TrenchTraceMath.HoldsOwnSide(hold) && WithinCorridor(built, p);
            job.Line = built;
            job.Planned = true;
        }

        private static IEnumerator<bool> SearchOffsetsSteps(SearchResult result, ITerritoryIngress territory, FactionHQ owner, int count,
            float depthCenter, Func<float, float, bool> foliageAt,
            Func<float, float, float> roadDistanceAt, float[] airfieldX, float[] airfieldZ, int airfieldCount)
        {
            float sector = (TrenchTraceMath.DepthSearchLevels - 1) * 0.5f;
            int faction = owner.GetInstanceID();
            bool anySide = false, anyGround = false;
            for (int s = 0; s < count; s++)
            {
                valid[s] = false;
                TrenchTraceMath.Normal(stationX, stationZ, count, s, out float nx, out float nz);
                if (!TryInward(territory, owner, stationX[s], stationZ[s], nx, nz,
                    out float ix, out float iz))
                {
                    for (int k = 0; k < TrenchTraceMath.DepthSearchLevels; k++)
                    {
                        height[s, k] = float.NaN;
                        cost[s, k] = float.NaN;
                    }
                    continue;
                }
                anySide = true;
                inwardX[s] = ix;
                inwardZ[s] = iz;

                float forwardY = ProbeHeight(stationX[s] - ix * TrenchTraceMath.ReliefProbeDistance,
                    stationZ[s] - iz * TrenchTraceMath.ReliefProbeDistance);
                float backY = ProbeHeight(stationX[s] + ix * TrenchTraceMath.ReliefProbeDistance,
                    stationZ[s] + iz * TrenchTraceMath.ReliefProbeDistance);
                for (int k = 0; k < TrenchTraceMath.DepthSearchLevels; k++)
                {
                    float depth = depthCenter + (k - sector) * TrenchTraceMath.DepthSearchStep;
                    float groundX = stationX[s] + ix * depth;
                    float groundZ = stationZ[s] + iz * depth;

                    if (TrenchTraceMath.NearAirfield(groundX, groundZ, airfieldX, airfieldZ, airfieldCount) ||
                        !Diggable(territory, faction, groundX, groundZ) ||
                        !TrenchTerrain.TryGround(groundX, groundZ, out Vector3 ground))
                    {
                        height[s, k] = float.NaN;
                        cost[s, k] = float.NaN;
                        continue;
                    }
                    height[s, k] = ground.y;
                    cost[s, k] = TrenchTraceMath.DefensibleCost(ground.y, forwardY, backY,
                        depth - depthCenter);
                    if (foliageAt != null)
                    {
                        bool inside = foliageAt(groundX, groundZ);
                        cost[s, k] += TrenchTraceMath.FoliageCost(inside,
                            !inside && NearFoliage(foliageAt, groundX, groundZ));
                    }
                    if (roadDistanceAt != null)
                        cost[s, k] += TrenchTraceMath.RoadCost(roadDistanceAt(groundX, groundZ));
                    anyGround = true;
                }
                yield return false;
            }
            if (!anySide)
            {
                result.Refusal = TrenchRefusal.NoSide;
                yield break;
            }
            if (!anyGround)
            {
                result.Refusal = TrenchRefusal.NoGround;
                yield break;
            }

            for (int s = 0; s < count; s++) route[s] = -1;
            if (!TrenchTraceMath.PlanRoute(height, cost, count, TrenchTraceMath.UndulationWeight, route))
            {
                result.Refusal = TrenchRefusal.NoGround;
                yield break;
            }
            for (int s = 0; s < count; s++)
            {
                if (route[s] < 0) continue;
                if (s > 0 && TrenchTraceMath.LevelJump(route[s - 1], route[s])) continue;
                valid[s] = true;
                float depth = depthCenter +
                    (route[s] - sector) * TrenchTraceMath.DepthSearchStep;
                curveX[s] = stationX[s] + inwardX[s] * depth;
                curveZ[s] = stationZ[s] + inwardZ[s] * depth;
            }
            result.Refusal = TrenchRefusal.None;
            result.Ok = true;
        }

        private static bool NearFoliage(Func<float, float, bool> foliageAt, float x, float z)
        {
            float d = TrenchTraceMath.FoliageEdgeProbeDistance;
            return foliageAt(x + d, z) || foliageAt(x - d, z) ||
                foliageAt(x, z + d) || foliageAt(x, z - d);
        }

        private static ITerritoryIngress inwardTerritory;
        private static int inwardFaction;
        private static readonly Func<float, float, float> inwardProbe = ProbeInwardHold;

        private static float ProbeInwardHold(float px, float pz)
            => inwardTerritory.TryGetHoldStrength(inwardFaction, px, pz, out float hold)
                ? hold : float.NaN;

        private static bool TryInward(ITerritoryIngress territory, FactionHQ owner, float x, float z,
            float nx, float nz, out float ix, out float iz)
        {
            inwardTerritory = territory;
            inwardFaction = owner.GetInstanceID();
            bool resolved = TrenchTraceMath.TryResolveInward(x, z, nx, nz, inwardProbe, out ix, out iz);
            inwardTerritory = null;
            return resolved;
        }

        private static bool Diggable(ITerritoryIngress territory, int faction, float x, float z)
            => territory.TryGetHoldStrength(faction, x, z, out float hold) &&
                TrenchTraceMath.CanDig(hold);

        private static bool Diggable(ITerritoryIngress territory, int faction, Vector3 ground)
            => Diggable(territory, faction, ground.x, ground.z);

        private static float ProbeHeight(float x, float z)
            => TrenchTerrain.TryGround(x, z, out Vector3 ground) ? ground.y : float.NaN;

        public static PlanJob BeginGrowBelt(TrenchLine line, ITerritoryIngress territory,
            float[] airfieldX = null, float[] airfieldZ = null, int airfieldCount = 0)
        {
            var job = new PlanJob { Line = line };
            job.Steps = GrowBeltSteps(job, line, territory, airfieldX, airfieldZ, airfieldCount);
            return job;
        }

        private sealed class BeltResult
        {
            public bool Ok;
            public Vector3[] Trace;
        }

        private static IEnumerator<bool> GrowBeltSteps(PlanJob job, TrenchLine line, ITerritoryIngress territory,
            float[] airfieldX, float[] airfieldZ, int airfieldCount)
        {
            if (line == null || territory == null) yield break;
            switch (line.Stage)
            {
                case TrenchStage.Scrape:
                    line.Stage = TrenchStage.FireTrench;
                    job.Planned = true;
                    yield break;

                case TrenchStage.FireTrench:
                    if (line.Support == null)
                    {
                        var support = new BeltResult();
                        IEnumerator<bool> building = BuildBeltSteps(support, line, territory, airfieldX, airfieldZ, airfieldCount);
                        while (building.MoveNext()) yield return false;
                        if (!support.Ok) yield break;
                        line.Support = support.Trace;
                    }
                    if (line.Links == null) BuildLinks(line);
                    line.SupportAnchors = SampleAnchors(line.Support, AnchorSpacing);
                    line.BeltRefusals = 0;
                    line.Stage = TrenchStage.Support;
                    job.Planned = true;
                    yield break;

                case TrenchStage.Support:
                    if (line.Redoubt == null)
                    {
                        var redoubt = new BeltResult();
                        IEnumerator<bool> building = BuildBeltSteps(redoubt, line, territory, airfieldX, airfieldZ, airfieldCount);
                        while (building.MoveNext()) yield return false;
                        if (!redoubt.Ok) yield break;
                        line.Redoubt = redoubt.Trace;
                    }
                    line.BeltRefusals = 0;
                    line.Stage = TrenchStage.Redoubt;
                    job.Planned = true;
                    yield break;

                case TrenchStage.Redoubt:
                    if (line.Spurs == null && !TryBuildSaps(line, territory, airfieldX, airfieldZ, airfieldCount) && !NoteBeltRefusal(line)) yield break;
                    line.BeltRefusals = 0;
                    line.Stage = TrenchStage.Saps;
                    job.Planned = true;
                    yield break;

                default:
                    yield break;
            }
        }

        private static IEnumerator<bool> BuildBeltSteps(BeltResult result, TrenchLine line, ITerritoryIngress territory,
            float[] airfieldX, float[] airfieldZ, int airfieldCount)
        {
            for (int rung = 0; rung < TrenchTraceMath.BeltLadderLength; rung++)
            {
                float depth = TrenchTraceMath.BeltDepth(line.Stage, rung);
                if (float.IsNaN(depth)) break;
                IEnumerator<bool> tracing = BuildBeltTraceSteps(result, line, territory, depth - TrenchTraceMath.FireDepth,
                    airfieldX, airfieldZ, airfieldCount);
                while (tracing.MoveNext()) yield return false;
                if (result.Ok) yield break;
            }
            result.Trace = null;
            result.Ok = NoteBeltRefusal(line);
        }

        private static bool NoteBeltRefusal(TrenchLine line)
        {
            line.BeltRefusals++;
            return TrenchTraceMath.AdvancesWithoutBelt(line.BeltRefusals);
        }

        private static IEnumerator<bool> BuildBeltTraceSteps(BeltResult result, TrenchLine line, ITerritoryIngress territory,
            float extraDepth, float[] airfieldX, float[] airfieldZ, int airfieldCount)
        {
            result.Ok = false;
            result.Trace = null;
            int faction = line.OwnerHq != null ? line.OwnerHq.GetInstanceID() : 0;
            int count = line.Curve.Length;
            Array.Clear(valid, 0, count);
            for (int i = 0; i < count; i++)
            {
                yield return false;
                Vector3 p = line.Base[i] + line.Inward[i] * (line.Offset[i] + extraDepth);
                if (!TrenchTerrain.TryGround(p, out Vector3 ground)) continue;
                if (!Diggable(territory, faction, ground)) continue;
                if (TrenchTraceMath.NearAirfield(ground.x, ground.z, airfieldX, airfieldZ, airfieldCount)) continue;
                curveX[i] = ground.x;
                curveZ[i] = ground.z;
                height[i, 0] = ground.y;
                valid[i] = true;
            }

            int runs = TrenchTraceMath.SplitRuns(valid, count,
                Mathf.Max(1, Mathf.CeilToInt(TrenchTraceMath.BeltMinRunLength / Mathf.Max(1f, line.StationSpacing))),
                runStarts, runLengths, MaximumRuns);
            if (runs <= 0) yield break;
            int best = 0;
            for (int r = 1; r < runs; r++)
                if (runLengths[r] > runLengths[best]) best = r;
            int start = (int)runStarts[best];
            int length = (int)runLengths[best];
            var trace = new Vector3[length];
            for (int j = 0; j < length; j++)
                trace[j] = new Vector3(curveX[start + j], height[start + j, 0], curveZ[start + j]);
            result.Trace = trace;
            result.Ok = true;
        }

        private static void BuildLinks(TrenchLine line)
        {
            var links = new List<Vector3[]>(TrenchTraceMath.MaximumLinkTraces);
            if (line.Support != null && line.Support.Length > 1)
            {
                for (int k = 1; k <= TrenchTraceMath.MaximumLinkTraces; k++)
                {
                    int i = Mathf.Clamp(line.Curve.Length * k / (TrenchTraceMath.MaximumLinkTraces + 1), 0, line.Curve.Length - 1);
                    int j = Nearest(line.Support, line.Curve[i]);
                    Vector3 a = line.Curve[i];
                    Vector3 b = line.Support[j];
                    float span = Vector3.Distance(a, b);
                    if (span < 8f || span > 260f) continue;
                    Vector3 mid = (a + b) * 0.5f;
                    if (!TrenchTerrain.TryGround(mid, out Vector3 ground)) continue;
                    links.Add(new[] { a, ground, b });
                }
            }
            line.Links = links.ToArray();
        }

        private static bool TryBuildSaps(TrenchLine line, ITerritoryIngress territory,
            float[] airfieldX = null, float[] airfieldZ = null, int airfieldCount = 0)
        {
            var spurs = new List<Vector3[]>(TrenchTraceMath.MaximumSpurTraces);
            int faction = line.OwnerHq != null ? line.OwnerHq.GetInstanceID() : 0;
            for (int k = 0; k < TrenchTraceMath.MaximumSpurTraces; k++)
            {
                float fraction = 0.5f + (k - (TrenchTraceMath.MaximumSpurTraces - 1) * 0.5f) * TrenchTraceMath.SapLateralFraction;
                int i = Mathf.Clamp(Mathf.RoundToInt(fraction * (line.Curve.Length - 1)), 0,
                    line.Curve.Length - 1);
                Vector3 anchor = line.Curve[i];
                Vector3 forward = line.Threat[i].normalized;
                Vector3 end = anchor + forward * TrenchTraceMath.SapDepth;
                if (!TrenchTerrain.TryGround(end, out Vector3 head)) continue;
                if (!Diggable(territory, faction, head)) continue;
                if (TrenchTraceMath.NearAirfield(head.x, head.z, airfieldX, airfieldZ, airfieldCount)) continue;
                Vector3 mid = anchor + forward * (TrenchTraceMath.SapDepth * 0.5f);

                if (!TrenchTerrain.TryGround(mid, out Vector3 midGround)) continue;
                spurs.Add(new[] { anchor, midGround, head });
            }
            if (spurs.Count == 0) return false;
            line.Spurs = spurs.ToArray();
            return true;
        }

        private static int Nearest(Vector3[] path, Vector3 target)
        {
            int best = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < path.Length; i++)
            {
                float dSq = (path[i] - target).sqrMagnitude;
                if (dSq < bestSq) { bestSq = dSq; best = i; }
            }
            return best;
        }

        private static bool WithinCorridor(TrenchLine line, Vector3 p)
        {
            Vector3[] anchors = line.Anchors;
            if (anchors == null) return false;
            float limit = CorridorWidth * CorridorWidth;
            for (int i = 0; i < anchors.Length; i++)
            {
                Vector3 delta = anchors[i] - p;
                delta.y = 0f;
                if (delta.sqrMagnitude <= limit) return true;
            }
            return false;
        }

        public static Vector3[] SampleAnchors(Vector3[] curve, float spacing)
        {
            if (curve == null || curve.Length == 0) return Array.Empty<Vector3>();
            anchorScratch.Clear();
            anchorScratch.Add(curve[0]);
            float since = 0f;
            for (int i = 1; i < curve.Length && anchorScratch.Count < 64; i++)
            {
                since += Vector3.Distance(curve[i - 1], curve[i]);
                if (since < spacing) continue;
                anchorScratch.Add(curve[i]);
                since = 0f;
            }
            Vector3 last = curve[curve.Length - 1];
            if (Vector3.Distance(anchorScratch[anchorScratch.Count - 1], last) > spacing * 0.5f)
                anchorScratch.Add(last);
            return anchorScratch.ToArray();
        }
    }
}
