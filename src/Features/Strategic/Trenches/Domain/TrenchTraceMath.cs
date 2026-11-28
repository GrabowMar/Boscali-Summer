using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Trenches.Domain
{
    internal enum TrenchStage
    {
        Scrape = 0,
        FireTrench = 1,
        Support = 2,
        Redoubt = 3,
        Saps = 4
    }

    internal enum TrenchRefusal
    {
        None = 0,
        TooShort,
        NoStations,
        NoSide,
        NoGround,
        NoRun,
        TooClose
    }

    internal enum TrenchBuildStep
    {
        Fire = 0,
        Colliders,
        Wire,
        WireOuter,
        Support,
        Redoubt,
        Links,
        Spurs,
        FireLod1,
        SupportLod1,
        RedoubtLod1,
        FireLod2,
        SupportLod2,
        RedoubtLod2,
        Cover
    }

    internal static class TrenchTraceMath
    {
        public const float CurveSpacing = 10f;
        public const float MeshSpacing = 3.5f;

        public const float TraverseSpacing = 9f;
        public const float TraverseAmplitude = 0.5f;
        public const float MinRunLength = 140f;
        public const int MaximumStations = 320;

        public const float NodeSpacing = 20f;
        public const int MaximumNodes = 32;
        public const float BayExtraWidth = 1.4f;
        public const float BayFlatRadius = 2.5f;
        public const float BayFadeRadius = 6.5f;

        public static float NodeSpacingFor(float lineLength)
            => Math.Max(NodeSpacing, Math.Max(0f, lineLength) / (MaximumNodes - 1));

        public static float NodeFraction(int slot, int budget)
            => budget <= 0 || slot < 0 ? 0f : SlotFractions[Math.Min(slot, SlotFractions.Length - 1)];

        private static readonly float[] SlotFractions = { 0.25f, 0.75f, 0.5f, 0.125f, 0.875f, 0.375f, 0.625f, 0.0625f };

        public static float BayExtra(float distanceFromNode)
        {
            if (distanceFromNode <= BayFlatRadius) return BayExtraWidth;
            if (distanceFromNode >= BayFadeRadius) return 0f;
            float t = (distanceFromNode - BayFlatRadius) / (BayFadeRadius - BayFlatRadius);
            return BayExtraWidth * (1f - t * t * (3f - 2f * t));
        }

        public const float FireDepth = 80f;
        public const float SupportDepth = 150f;
        public const float RedoubtDepth = 300f;

        private static readonly float[] SupportLadder = { SupportDepth, 120f, 100f };
        private static readonly float[] RedoubtLadder = { RedoubtDepth, 240f, 190f };
        public const int BeltLadderLength = 3;
        public const float BeltMinRunLength = 70f;
        public const int BeltRefusalLimit = 3;
        public const float DepthSearchStep = 12f;
        public const int DepthSearchLevels = 5;
        public const float DepthStayWeight = 0.045f;
        public const float UndulationWeight = 1f;
        public const float SapDepth = 45f;
        public const float SapLateralFraction = 0.3f;
        public const int MaximumLinkTraces = 3;
        public const int MaximumSpurTraces = 2;
        public const float SapGapRadius = 7f;

        public const float ReliefProbeDistance = 40f;
        public const float ReliefWeight = 0.06f;
        public const float ReliefCap = 12f;
        public const float HollowPenalty = 0.5f;

        public const float BeachFallbackExtraDepth = 60f;

        public const float FoliageInsidePenalty = 8f;
        public const float FoliageEdgeBonus = 0.25f;
        public const float FoliageEdgeProbeDistance = 40f;

        public const float RoadClearDistance = 15f;
        public const float RoadDitchPenalty = 8f;
        public const float RoadWatchDistance = 300f;

        public const float MinimumGroundHeight = 2f;
        public const float MinimumNormalY = 0.97f;
        public const float ConstructionSuppressionSeconds = 60f;

        public const float HitSuppressionSeconds = 20f;

        public const float HoldSeparation = 1e-4f;
        private static readonly float[] SideProbeDistances = { 40f, 250f, 1000f, 3000f, 8000f };

        public const float HoldOwnSideFloor = -0.75f;

        public const float DigHoldFloor = -0.25f;

        public const float DigInGraceSeconds = 120f;
        public const float AbandonSeconds = 30f;

        public static bool HoldsOwnSide(float hold) => !float.IsNaN(hold) && hold >= HoldOwnSideFloor;

        public static bool CanDig(float hold) => !float.IsNaN(hold) && hold >= DigHoldFloor;

        public static bool FieldAbandons(float now, float dugAt, float hostileSince)
            => hostileSince >= 0f && now >= dugAt + DigInGraceSeconds &&
                now - hostileSince >= AbandonSeconds;

        public static bool TryResolveInward(float x, float z, float nx, float nz,
            Func<float, float, float> holdAt, out float ix, out float iz)
        {
            ix = nx;
            iz = nz;
            if (holdAt == null) return false;
            for (int i = 0; i < SideProbeDistances.Length; i++)
            {
                float distance = SideProbeDistances[i];
                float positive = holdAt(x + nx * distance, z + nz * distance);
                float negative = holdAt(x - nx * distance, z - nz * distance);
                if (float.IsNaN(positive) || float.IsNaN(negative)) continue;
                if (Math.Abs(positive - negative) < HoldSeparation) continue;
                if (negative > positive)
                {
                    ix = -nx;
                    iz = -nz;
                }
                return true;
            }
            return false;
        }

        public static bool IsBuildableGround(float heightAboveSea, float normalY)
            => !float.IsNaN(heightAboveSea) && !float.IsInfinity(heightAboveSea) &&
                heightAboveSea > MinimumGroundHeight && normalY >= MinimumNormalY && normalY <= 1f;

        public static float DefensibleCost(float groundHeight, float forwardHeight, float backHeight,
            float depthError)
        {
            float cost = DepthStayWeight * depthError * depthError;
            if (float.IsNaN(forwardHeight) || float.IsNaN(backHeight)) return cost;
            float relief = groundHeight - Math.Min(forwardHeight, backHeight);
            if (relief >= 0f) return cost - ReliefWeight * Math.Min(relief, ReliefCap);
            return cost + HollowPenalty * -relief;
        }

        public static float FoliageCost(bool inside, bool nearEdge)
        {
            if (inside) return FoliageInsidePenalty;
            return nearEdge ? -FoliageEdgeBonus : 0f;
        }

        public static float RoadCost(float distance)
        {
            if (float.IsNaN(distance)) return 0f;
            return distance < RoadClearDistance ? RoadDitchPenalty : 0f;
        }

        public static bool IsClosed(float[] x, float[] z, int count)
        {
            if (x == null || z == null || count < 3) return false;
            float dx = x[count - 1] - x[0], dz = z[count - 1] - z[0];
            return dx * dx + dz * dz < 1f;
        }

        public static float TraverseWave(float distance, float segmentLength)
        {
            float t = distance / segmentLength;
            float corner = (float)Math.Floor(t);
            float u = t - corner;
            float ease = u * u * (3f - 2f * u);
            float value = 1f - 2f * ease;
            return ((int)corner & 1) == 0 ? value : -value;
        }

        public static int WindowEnd(float[] arc, int count, int start, float maximumLength)
        {
            if (arc == null || count <= 0 || !(maximumLength > 0f)) return -1;
            start = Math.Clamp(start, 0, count - 1);
            float end = arc[start] + maximumLength;
            int last = start;
            while (last + 1 < count && arc[last + 1] <= end) last++;
            if (last == start && last + 1 < count) last++;
            return last;
        }

        public static int Resample(float[] x, float[] z, int start, int count, float spacing, bool closed,
            float[] outX, float[] outZ)
            => ResampleSpline(x, z, start, count, spacing, closed, outX, outZ, null, null, null, null);

        public static int ResampleSpline(float[] x, float[] z, int start, int count, float spacing, bool closed,
            float[] outX, float[] outZ, float[] outTanX = null, float[] outTanZ = null, float[] outNormX = null, float[] outNormZ = null)
        {
            if (x == null || z == null || outX == null || outZ == null || count < 2 ||
                outX.Length < 2 || outZ.Length < 2) return 0;
            if (start < 0 || start + count > x.Length || start + count > z.Length) return 0;
            spacing = Math.Max(1f, spacing);

            int m = closed ? count + 3 : count + 2;
            Span<float> px = stackalloc float[m];
            Span<float> pz = stackalloc float[m];

            if (closed)
            {
                px[0] = x[start + count - 1];
                pz[0] = z[start + count - 1];
                for (int i = 0; i < count; i++)
                {
                    px[i + 1] = x[start + i];
                    pz[i + 1] = z[start + i];
                }
                px[count + 1] = x[start];
                pz[count + 1] = z[start];
                px[count + 2] = x[start + 1];
                pz[count + 2] = z[start + 1];
            }
            else
            {
                px[0] = 2f * x[start] - x[start + 1];
                pz[0] = 2f * z[start] - z[start + 1];
                for (int i = 0; i < count; i++)
                {
                    px[i + 1] = x[start + i];
                    pz[i + 1] = z[start + i];
                }
                px[count + 1] = 2f * x[start + count - 1] - x[start + count - 2];
                pz[count + 1] = 2f * z[start + count - 1] - z[start + count - 2];
            }

            int chordCount = m - 1;
            Span<float> chords = stackalloc float[chordCount];
            for (int i = 0; i < chordCount; i++)
            {
                float cdx = px[i + 1] - px[i];
                float cdz = pz[i + 1] - pz[i];
                chords[i] = Math.Max(1e-4f, (float)Math.Sqrt(cdx * cdx + cdz * cdz));
            }

            Span<float> tanX = stackalloc float[m];
            Span<float> tanZ = stackalloc float[m];
            for (int i = 1; i < m - 1; i++)
            {
                float dp = chords[i - 1];
                float dn = chords[i];
                float scale = dn / (dp + dn);
                tanX[i] = (px[i + 1] - px[i - 1]) * scale;
                tanZ[i] = (pz[i + 1] - pz[i - 1]) * scale;
            }

            const int Resolution = 16;
            int segments = closed ? count : count - 1;
            int tableCapacity = segments * Resolution + 1;

            float[] heapCumDist = null, heapX = null, heapZ = null, heapTX = null, heapTZ = null;
            Span<float> arcCumDist = tableCapacity <= 1024 ? stackalloc float[tableCapacity] : (heapCumDist = new float[tableCapacity]);
            Span<float> arcX = tableCapacity <= 1024 ? stackalloc float[tableCapacity] : (heapX = new float[tableCapacity]);
            Span<float> arcZ = tableCapacity <= 1024 ? stackalloc float[tableCapacity] : (heapZ = new float[tableCapacity]);
            Span<float> arcTX = tableCapacity <= 1024 ? stackalloc float[tableCapacity] : (heapTX = new float[tableCapacity]);
            Span<float> arcTZ = tableCapacity <= 1024 ? stackalloc float[tableCapacity] : (heapTZ = new float[tableCapacity]);

            int tableCount = 0;
            float cumDist = 0f;
            float prevX = px[1], prevZ = pz[1];

            for (int seg = 1; seg <= segments; seg++)
            {
                float paX = px[seg], paZ = pz[seg];
                float pbX = px[seg + 1], pbZ = pz[seg + 1];
                float taX = tanX[seg], taZ = tanZ[seg];
                float tbX = tanX[seg + 1], tbZ = tanZ[seg + 1];

                int startK = (seg == 1) ? 0 : 1;
                for (int k = startK; k <= Resolution; k++)
                {
                    float t = (float)k / Resolution;
                    float t2 = t * t;
                    float t3 = t2 * t;

                    float h00 = 2f * t3 - 3f * t2 + 1f;
                    float h10 = t3 - 2f * t2 + t;
                    float h01 = -2f * t3 + 3f * t2;
                    float h11 = t3 - t2;

                    float curX = h00 * paX + h10 * taX + h01 * pbX + h11 * tbX;
                    float curZ = h00 * paZ + h10 * taZ + h01 * pbZ + h11 * tbZ;

                    if (k > 0 || seg > 1)
                    {
                        float ddx = curX - prevX;
                        float ddz = curZ - prevZ;
                        cumDist += (float)Math.Sqrt(ddx * ddx + ddz * ddz);
                    }

                    float dh00 = 6f * t2 - 6f * t;
                    float dh10 = 3f * t2 - 4f * t + 1f;
                    float dh01 = -6f * t2 + 6f * t;
                    float dh11 = 3f * t2 - 2f * t;

                    float curTX = dh00 * paX + dh10 * taX + dh01 * pbX + dh11 * tbX;
                    float curTZ = dh00 * paZ + dh10 * taZ + dh01 * pbZ + dh11 * tbZ;
                    float tlen = (float)Math.Sqrt(curTX * curTX + curTZ * curTZ);
                    if (tlen > 1e-4f) { curTX /= tlen; curTZ /= tlen; }
                    else { curTX = 0f; curTZ = 1f; }

                    if (tableCount < tableCapacity)
                    {
                        arcCumDist[tableCount] = cumDist;
                        arcX[tableCount] = curX;
                        arcZ[tableCount] = curZ;
                        arcTX[tableCount] = curTX;
                        arcTZ[tableCount] = curTZ;
                        tableCount++;
                    }

                    prevX = curX;
                    prevZ = curZ;
                }
            }

            float totalLength = cumDist;
            if (totalLength < 1e-4f) return 0;

            int written = 0;
            float targetDist = 0f;
            int tableIdx = 0;
            int maxOut = Math.Min(outX.Length, outZ.Length);

            while (targetDist <= totalLength && written < maxOut)
            {
                while (tableIdx < tableCount - 1 && arcCumDist[tableIdx + 1] <= targetDist)
                {
                    tableIdx++;
                }

                float sampleX, sampleZ, sampleTX, sampleTZ;

                if (tableIdx >= tableCount - 1)
                {
                    sampleX = arcX[tableCount - 1];
                    sampleZ = arcZ[tableCount - 1];
                    sampleTX = arcTX[tableCount - 1];
                    sampleTZ = arcTZ[tableCount - 1];
                    targetDist = totalLength + spacing;
                }
                else
                {
                    float dLo = arcCumDist[tableIdx];
                    float dHi = arcCumDist[tableIdx + 1];
                    float delta = dHi - dLo;
                    float frac = delta > 1e-5f ? Math.Clamp((targetDist - dLo) / delta, 0f, 1f) : 0f;

                    sampleX = arcX[tableIdx] + frac * (arcX[tableIdx + 1] - arcX[tableIdx]);
                    sampleZ = arcZ[tableIdx] + frac * (arcZ[tableIdx + 1] - arcZ[tableIdx]);
                    sampleTX = arcTX[tableIdx] + frac * (arcTX[tableIdx + 1] - arcTX[tableIdx]);
                    sampleTZ = arcTZ[tableIdx] + frac * (arcTZ[tableIdx + 1] - arcTZ[tableIdx]);

                    float tlen = (float)Math.Sqrt(sampleTX * sampleTX + sampleTZ * sampleTZ);
                    if (tlen > 1e-4f) { sampleTX /= tlen; sampleTZ /= tlen; }

                    targetDist += spacing;
                }

                outX[written] = sampleX;
                outZ[written] = sampleZ;
                if (outTanX != null && written < outTanX.Length) outTanX[written] = sampleTX;
                if (outTanZ != null && written < outTanZ.Length) outTanZ[written] = sampleTZ;
                if (outNormX != null && written < outNormX.Length) outNormX[written] = -sampleTZ;
                if (outNormZ != null && written < outNormZ.Length) outNormZ[written] = sampleTX;

                written++;
            }

            if (!closed && written > 0 && written < maxOut)
            {
                float lastX = x[start + count - 1];
                float lastZ = z[start + count - 1];
                float endGap = Scalar.Distance2D(lastX, lastZ, outX[written - 1], outZ[written - 1]);

                if (endGap > 0.4f * spacing)
                {
                    outX[written] = lastX;
                    outZ[written] = lastZ;
                    if (outTanX != null && written < outTanX.Length) outTanX[written] = arcTX[tableCount - 1];
                    if (outTanZ != null && written < outTanZ.Length) outTanZ[written] = arcTZ[tableCount - 1];
                    if (outNormX != null && written < outNormX.Length) outNormX[written] = -arcTZ[tableCount - 1];
                    if (outNormZ != null && written < outNormZ.Length) outNormZ[written] = arcTX[tableCount - 1];
                    written++;
                }
                else
                {
                    outX[written - 1] = lastX;
                    outZ[written - 1] = lastZ;
                }
            }
            else if (closed && written < maxOut)
            {
                outX[written] = x[start];
                outZ[written] = z[start];
                if (outTanX != null && written < outTanX.Length) outTanX[written] = arcTX[0];
                if (outTanZ != null && written < outTanZ.Length) outTanZ[written] = arcTZ[0];
                if (outNormX != null && written < outNormX.Length) outNormX[written] = -arcTZ[0];
                if (outNormZ != null && written < outNormZ.Length) outNormZ[written] = arcTX[0];
                written++;
            }

            return written;
        }

        public static void Normal(float[] x, float[] z, int count, int index, out float nx, out float nz)
        {
            int before = Math.Max(0, index - 1);
            int after = Math.Min(count - 1, index + 1);
            float dx = x[after] - x[before], dz = z[after] - z[before];
            float length = (float)Math.Sqrt(dx * dx + dz * dz);
            if (length < 1e-4f) { nx = 0f; nz = 1f; return; }
            nx = -dz / length;
            nz = dx / length;
        }

        private static float[,] routeCumulative;
        private static int[,] routeBack;

        public static bool WithinSapGap(float x, float z, float headX, float headZ)
        {
            float dx = x - headX, dz = z - headZ;
            return dx * dx + dz * dz < SapGapRadius * SapGapRadius;
        }

        public const int MaximumBuildSteps = 15;

        public const float CoverSpacing = 12f;
        public const float CoverLength = 5f;
        public const float CoverSpanExtra = 2f;
        public const float CoverNodeClearance = 7f;
        public const int MaximumCoverSpans = 256;

        public static bool HasOverheadCover(TrenchStage stage) => stage >= TrenchStage.Support;

        public static bool WithinCoverClearance(float x, float z, float nodeX, float nodeZ)
        {
            float dx = x - nodeX, dz = z - nodeZ;
            return dx * dx + dz * dz < CoverNodeClearance * CoverNodeClearance;
        }

        public static int PlanBuildSteps(bool support, bool redoubt, int links, int spurs,
            TrenchBuildStep[] steps)
        {
            if (steps == null) return 0;
            int count = 0;
            PlanBuildStep(TrenchBuildStep.Fire, steps, ref count);
            PlanBuildStep(TrenchBuildStep.Colliders, steps, ref count);
            PlanBuildStep(TrenchBuildStep.Wire, steps, ref count);
            PlanBuildStep(TrenchBuildStep.WireOuter, steps, ref count);
            PlanBuildStep(TrenchBuildStep.Cover, steps, ref count);
            if (support) PlanBuildStep(TrenchBuildStep.Support, steps, ref count);
            if (redoubt) PlanBuildStep(TrenchBuildStep.Redoubt, steps, ref count);
            if (links > 0) PlanBuildStep(TrenchBuildStep.Links, steps, ref count);
            if (spurs > 0) PlanBuildStep(TrenchBuildStep.Spurs, steps, ref count);
            PlanBuildStep(TrenchBuildStep.FireLod1, steps, ref count);
            if (support) PlanBuildStep(TrenchBuildStep.SupportLod1, steps, ref count);
            if (redoubt) PlanBuildStep(TrenchBuildStep.RedoubtLod1, steps, ref count);
            PlanBuildStep(TrenchBuildStep.FireLod2, steps, ref count);
            if (support) PlanBuildStep(TrenchBuildStep.SupportLod2, steps, ref count);
            if (redoubt) PlanBuildStep(TrenchBuildStep.RedoubtLod2, steps, ref count);
            return count;
        }

        private static void PlanBuildStep(TrenchBuildStep step, TrenchBuildStep[] steps, ref int count)
        {
            if (count < steps.Length) steps[count++] = step;
        }

        public const int MaximumLevelStep = 1;
        public const float LevelChangeCost = 3f;

        public static bool LevelJump(int previous, int current)
            => previous >= 0 && current >= 0 && Math.Abs(current - previous) > MaximumLevelStep;

        public static bool PlanRoute(float[,] groundHeight, float[,] positionCost, int stations,
            float undulationWeight, int[] route)
        {
            if (groundHeight == null || positionCost == null || route == null) return false;
            int candidates = groundHeight.GetLength(1);
            if (stations <= 0 || candidates == 0 || route.Length < stations) return false;

            float[,] cumulative = routeCumulative;
            int[,] back = routeBack;
            if (cumulative == null || cumulative.GetLength(0) < stations || cumulative.GetLength(1) < candidates)
            {
                cumulative = routeCumulative = new float[stations, candidates];
                back = routeBack = new int[stations, candidates];
            }

            for (int k = 0; k < candidates; k++)
            {
                cumulative[0, k] = RouteValid(groundHeight, positionCost, 0, k)
                    ? positionCost[0, k] : float.PositiveInfinity;
                back[0, k] = -1;
            }

            for (int s = 1; s < stations; s++)
            {
                for (int k = 0; k < candidates; k++)
                {
                    cumulative[s, k] = float.PositiveInfinity;
                    back[s, k] = -1;
                    if (!RouteValid(groundHeight, positionCost, s, k)) continue;
                    for (int j = Math.Max(0, k - MaximumLevelStep); j <= Math.Min(candidates - 1, k + MaximumLevelStep); j++)
                    {
                        float prefix = cumulative[s - 1, j];
                        if (float.IsPositiveInfinity(prefix)) continue;
                        float cost = prefix + positionCost[s, k] +
                            undulationWeight * Math.Abs(groundHeight[s, k] - groundHeight[s - 1, j]) +
                            LevelChangeCost * Math.Abs(k - j);
                        if (cost >= cumulative[s, k]) continue;
                        cumulative[s, k] = cost;
                        back[s, k] = j;
                    }
                }

                bool reached = false;
                for (int k = 0; k < candidates && !reached; k++) reached = !float.IsPositiveInfinity(cumulative[s, k]);
                if (!reached)
                    for (int k = 0; k < candidates; k++)
                        if (RouteValid(groundHeight, positionCost, s, k)) cumulative[s, k] = positionCost[s, k];
            }

            for (int s = 0; s < stations; s++) route[s] = -1;
            int routed = 0;
            for (int s = stations - 1; s >= 0; s--)
            {
                if (route[s] >= 0) continue;
                int bestK = -1;
                float bestCost = float.PositiveInfinity;
                for (int k = 0; k < candidates; k++)
                    if (cumulative[s, k] < bestCost) { bestCost = cumulative[s, k]; bestK = k; }
                if (bestK < 0) continue;
                routed++;
                for (int ss = s, kk = bestK; ss >= 0 && kk >= 0 && route[ss] < 0; ss--)
                {
                    route[ss] = kk;
                    kk = back[ss, kk];
                }
            }
            return routed > 0;
        }

        private static bool RouteValid(float[,] groundHeight, float[,] positionCost, int station, int candidate)
            => !float.IsNaN(groundHeight[station, candidate]) && !float.IsNaN(positionCost[station, candidate]);

        public static int OrderByPressure(float[] pressure, int count, int[] order)
        {
            if (pressure == null || order == null || count <= 0) return 0;
            count = Math.Min(count, Math.Min(pressure.Length, order.Length));
            for (int i = 0; i < count; i++) order[i] = i;
            for (int i = 1; i < count; i++)
            {
                int key = order[i];
                float keyPressure = pressure[key];
                int j = i - 1;
                while (j >= 0 && pressure[order[j]] < keyPressure)
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = key;
            }
            return count;
        }

        public static int DensifyTraversed(float[] x, float[] z, int count, float spacing,
            float traverseSpacing, float amplitude, float phase, float[] outX, float[] outZ)
        {
            if (x == null || z == null || outX == null || outZ == null || count < 2 ||
                outX.Length < 2 || outZ.Length < 2) return 0;
            spacing = Math.Max(1f, spacing);

            int written = 0;
            outX[written] = x[0];
            outZ[written] = z[0];
            written++;

            float arc = 0f;
            for (int i = 1; i < count; i++)
            {
                float dx = x[i] - x[i - 1], dz = z[i] - z[i - 1];
                float length = (float)Math.Sqrt(dx * dx + dz * dz);
                if (length < 0.0001f) continue;
                int steps = Math.Max(1, (int)Math.Ceiling(length / spacing));
                for (int s = 1; s <= steps && written < outX.Length; s++)
                {
                    float k = (float)s / steps;
                    float offset = amplitude * TraverseWave(phase + arc + length * k, traverseSpacing);
                    outX[written] = x[i - 1] + dx * k - dz / length * offset;
                    outZ[written] = z[i - 1] + dz * k + dx / length * offset;
                    written++;
                }
                arc += length;
            }
            return written;
        }

        public static int SplitRuns(bool[] valid, int count, int minStations, float[] runStarts,
            float[] runLengths, int maximumRuns)
        {
            if (valid == null || runStarts == null || runLengths == null || count <= 0) return 0;
            int runs = 0;
            int start = -1;
            for (int i = 0; i <= count; i++)
            {
                bool ok = i < count && valid[i];
                if (ok)
                {
                    if (start < 0) start = i;
                    continue;
                }
                if (start >= 0)
                {
                    int length = i - start;
                    if (length >= minStations && runs < maximumRuns &&
                        runs < runStarts.Length && runs < runLengths.Length)
                    {
                        runStarts[runs] = start;
                        runLengths[runs] = length;
                        runs++;
                    }
                    start = -1;
                }
            }
            return runs;
        }

        public static bool CanAdvance(bool overrun, float now, float suppressedUntil, float nextGrowth)
            => !overrun && now >= suppressedUntil && now >= nextGrowth;

        public static float BeltDepth(TrenchStage stage, int attempt)
        {
            float[] ladder = stage == TrenchStage.FireTrench ? SupportLadder
                : stage == TrenchStage.Support ? RedoubtLadder : null;
            if (ladder == null || attempt < 0 || attempt >= ladder.Length) return float.NaN;
            return ladder[attempt];
        }

        public static bool AdvancesWithoutBelt(int refusals) => refusals >= BeltRefusalLimit;

        public static int DefenderBudget(TrenchStage stage)
            => stage >= TrenchStage.Saps ? 8
                : stage >= TrenchStage.Redoubt ? 7
                : stage >= TrenchStage.Support ? 5
                : stage >= TrenchStage.FireTrench ? 3
                : stage >= TrenchStage.Scrape ? 2
                : 0;

        public const float SameOwnerSpacing = 360f;
        public const float OtherOwnerSpacing = 120f;

        public static int RotateFaction(int current, int count)
            => count <= 1 ? 0 : (current + 1) % count;

        public static float SpacingFor(bool sameOwner)
            => sameOwner ? SameOwnerSpacing : OtherOwnerSpacing;

        public const float OverlapRadius = 120f;

        public static bool OverlapsExisting(int nearAnchors, int anchors)
            => anchors > 0 && nearAnchors * 3 > anchors;

        public static float GrowthInterval(float baseSeconds, float pressure)
        {
            float p = float.IsNaN(pressure) ? 0f : Math.Clamp(pressure, 0f, 1f);
            return Math.Max(15f, Math.Max(0f, baseSeconds) * (1.3f - 0.8f * p));
        }

        public static int MaxDefendersForPressure(float pressure)
        {
            float p = float.IsNaN(pressure) ? 0f : Math.Clamp(pressure, 0f, 1f);
            return p < 0.3f ? 4 : p < 0.6f ? 6 : 8;
        }

        public const float AirfieldClearDistance = 500f;
        public const int MaximumAirfields = 64;

        public static bool NearAirfield(float x, float z, float[] airfieldX, float[] airfieldZ, int count)
        {
            if (airfieldX == null || airfieldZ == null || count <= 0) return false;
            float radiusSq = AirfieldClearDistance * AirfieldClearDistance;
            int n = Math.Min(count, Math.Min(airfieldX.Length, airfieldZ.Length));
            for (int i = 0; i < n; i++)
            {
                float dx = airfieldX[i] - x, dz = airfieldZ[i] - z;
                if (dx * dx + dz * dz < radiusSq) return true;
            }
            return false;
        }

        public static int WorksBudget(TrenchStage stage)
            => stage >= TrenchStage.Saps ? 10
                : stage >= TrenchStage.Redoubt ? 8
                : stage >= TrenchStage.Support ? 6
                : stage >= TrenchStage.FireTrench ? 3
                : 0;
    }
}
