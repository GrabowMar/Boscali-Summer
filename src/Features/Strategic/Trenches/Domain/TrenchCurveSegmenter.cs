using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Trenches.Domain
{
    internal enum TrenchSegmentKind
    {
        StraightTimber = 0,
        ZigzagTraverse = 1,
        CurveLeft = 2,
        CurveRight = 3,
        FiringBay = 4,
        AntiDroneNet = 5,
        DugoutBunker = 6,
        JunctionT = 7,
        ScrapeShallow = 8,
        EndCap = 9,
        WireObstacle = 10,
    }

    internal enum TrenchTraceRole
    {
        Fire = 0,
        Support = 1,
        Redoubt = 2,
        Link = 3,
        Sap = 4,
        Wire = 5,
    }

    internal struct TrenchSegmentSpec
    {
        public TrenchSegmentKind Kind;
        public TrenchTraceRole Role;
        public float X;
        public float Y;
        public float Z;
        public float ForwardX;
        public float ForwardZ;
        public float LengthScale;
        public float BendDegrees;
    }

    /// <summary>
    /// Pure-math curved segmentation engine: resamples frontline, support, redoubt, link, sap, and wire traces
    /// along cubic Hermite splines and assigns interlocking modern fortification segments.
    /// </summary>
    internal static class TrenchCurveSegmenter
    {
        public const int KindCount = 11;
        public const float SegmentLength = 10f;
        public const float CurveThresholdDegrees = 11f;
        public const float WireForwardOffset = 9f;
        public const float BayNodeRadius = 5.5f;
        public const float JunctionRadius = 6.5f;
        public const int DugoutMinSpacingSegments = 5;
        public const int MaximumResampledPoints = 320;
        public const int MaximumSegmentsPerLine = 900;

        private const float RadToDeg = 57.2957795f;

        private static readonly string[] AssetNames =
        {
            "straight_timber",
            "zigzag_traverse",
            "curve_left",
            "curve_right",
            "firing_bay",
            "anti_drone_net",
            "dugout_bunker",
            "junction_t",
            "scrape_shallow",
            "end_cap",
            "wire_obstacle",
        };

        public static string AssetNameFor(TrenchSegmentKind kind)
        {
            int idx = (int)kind;
            return idx >= 0 && idx < AssetNames.Length ? AssetNames[idx] : AssetNames[0];
        }

        public static int SegmentTrace(
            float[] traceX, float[] traceY, float[] traceZ, int traceCount,
            float[] threatX, float[] threatZ, int threatCount,
            TrenchTraceRole role, TrenchStage stage, int seed,
            float[] nodeX, float[] nodeZ, int nodeCount,
            float[] linkAttachX, float[] linkAttachZ, int linkAttachCount,
            float[] sapHeadX, float[] sapHeadZ, int sapHeadCount,
            TrenchSegmentSpec[] output, int outputOffset)
        {
            if (traceX == null || traceZ == null || output == null || traceCount < 2) return 0;
            if (outputOffset < 0 || outputOffset >= output.Length) return 0;

            float[] workX = new float[traceCount];
            float[] workZ = new float[traceCount];
            float[] workY = traceY != null && traceY.Length >= traceCount ? new float[traceCount] : null;
            for (int i = 0; i < traceCount; i++)
            {
                workX[i] = traceX[i];
                workZ[i] = traceZ[i];
                if (workY != null) workY[i] = traceY[i];
            }

            // Offset wire traces forward toward enemy threat before spline resampling
            if (role == TrenchTraceRole.Wire)
            {
                for (int i = 0; i < traceCount; i++)
                {
                    SampleThreat(threatX, threatZ, threatCount, i, traceCount, out float tx, out float tz);
                    workX[i] += tx * WireForwardOffset;
                    workZ[i] += tz * WireForwardOffset;
                }
            }

            // Ensure overall trace direction aligns so Cross(Up, Forward) points toward threat (+X in segment local space)
            if (ShouldReverse(workX, workZ, traceCount, threatX, threatZ, threatCount))
            {
                Array.Reverse(workX);
                Array.Reverse(workZ);
                if (workY != null) Array.Reverse(workY);
            }

            bool closed = TrenchTraceMath.IsClosed(workX, workZ, traceCount);
            float[] rx = new float[MaximumResampledPoints];
            float[] rz = new float[MaximumResampledPoints];
            int count = TrenchTraceMath.ResampleSpline(workX, workZ, 0, traceCount, SegmentLength, closed, rx, rz);
            if (count < 2) return 0;

            float[] ry = new float[count];
            InterpolateHeights(workX, workY, workZ, traceCount, rx, rz, ry, count);

            int chordCount = count - 1;
            float[] dirX = new float[chordCount];
            float[] dirZ = new float[chordCount];
            float[] chordLen = new float[chordCount];
            for (int i = 0; i < chordCount; i++)
            {
                float dx = rx[i + 1] - rx[i];
                float dz = rz[i + 1] - rz[i];
                float len = (float)Math.Sqrt(dx * dx + dz * dz);
                chordLen[i] = len;
                if (len > 1e-4f) { dirX[i] = dx / len; dirZ[i] = dz / len; }
                else { dirX[i] = 0f; dirZ[i] = 1f; }
            }

            bool[] bayUsed = nodeCount > 0 ? new bool[nodeCount] : null;
            int lastDugoutIndex = -DugoutMinSpacingSegments;
            int written = 0;

            for (int i = 0; i < chordCount && outputOffset + written < output.Length; i++)
            {
                if (chordLen[i] < 1.5f) continue;

                float mx = (rx[i] + rx[i + 1]) * 0.5f;
                float my = (ry[i] + ry[i + 1]) * 0.5f;
                float mz = (rz[i] + rz[i + 1]) * 0.5f;

                if (role == TrenchTraceRole.Wire && NearAny(mx, mz, sapHeadX, sapHeadZ, sapHeadCount, TrenchTraceMath.SapGapRadius))
                    continue;

                float entryDeg = i > 0 ? SignedTurnDegrees(dirX[i - 1], dirZ[i - 1], dirX[i], dirZ[i]) : 0f;
                float exitDeg = i + 1 < chordCount ? SignedTurnDegrees(dirX[i], dirZ[i], dirX[i + 1], dirZ[i + 1]) : 0f;
                float bendDeg = (i > 0 && i + 1 < chordCount)
                    ? (entryDeg + exitDeg) * 0.5f
                    : (i > 0 ? entryDeg : exitDeg);

                float fx = dirX[i];
                float fz = dirZ[i];
                TrenchSegmentKind kind = ChooseKind(
                    role, stage, seed, i, chordCount, closed, mx, mz, bendDeg,
                    nodeX, nodeZ, nodeCount, bayUsed,
                    linkAttachX, linkAttachZ, linkAttachCount,
                    sapHeadX, sapHeadZ, sapHeadCount,
                    ref lastDugoutIndex, ref fx, ref fz);

                output[outputOffset + written++] = new TrenchSegmentSpec
                {
                    Kind = kind,
                    Role = role,
                    X = mx,
                    Y = my,
                    Z = mz,
                    ForwardX = fx,
                    ForwardZ = fz,
                    LengthScale = Math.Clamp(chordLen[i] / SegmentLength, 0.78f, 1.28f),
                    BendDegrees = bendDeg,
                };
            }

            return written;
        }

        private static TrenchSegmentKind ChooseKind(
            TrenchTraceRole role, TrenchStage stage, int seed, int i, int chordCount, bool closed,
            float mx, float mz, float bendDeg,
            float[] nodeX, float[] nodeZ, int nodeCount, bool[] bayUsed,
            float[] linkAttachX, float[] linkAttachZ, int linkAttachCount,
            float[] sapHeadX, float[] sapHeadZ, int sapHeadCount,
            ref int lastDugoutIndex, ref float fx, ref float fz)
        {
            if (role == TrenchTraceRole.Wire) return TrenchSegmentKind.WireObstacle;

            bool isMainLine = role == TrenchTraceRole.Fire || role == TrenchTraceRole.Support || role == TrenchTraceRole.Redoubt;
            if (!closed && chordCount >= 3 && isMainLine)
            {
                if (i == 0)
                {
                    fx = -fx;
                    fz = -fz;
                    return TrenchSegmentKind.EndCap;
                }
                if (i == chordCount - 1)
                {
                    return TrenchSegmentKind.EndCap;
                }
            }

            if (!closed && chordCount >= 2 && role == TrenchTraceRole.Sap && (i == 0 || i == chordCount - 1))
            {
                if (sapHeadCount <= 0 || NearAny(mx, mz, sapHeadX, sapHeadZ, sapHeadCount, SegmentLength * 1.1f))
                {
                    if (i == 0)
                    {
                        fx = -fx;
                        fz = -fz;
                    }
                    return TrenchSegmentKind.EndCap;
                }
            }

            if (role == TrenchTraceRole.Fire && stage == TrenchStage.Scrape)
                return TrenchSegmentKind.ScrapeShallow;

            if (role == TrenchTraceRole.Fire && linkAttachCount > 0 &&
                NearAny(mx, mz, linkAttachX, linkAttachZ, linkAttachCount, JunctionRadius))
                return TrenchSegmentKind.JunctionT;

            if (role == TrenchTraceRole.Fire && stage >= TrenchStage.FireTrench && nodeCount > 0)
            {
                int bayNode = FindUnusedNode(mx, mz, nodeX, nodeZ, nodeCount, bayUsed, BayNodeRadius);
                if (bayNode >= 0)
                {
                    bayUsed[bayNode] = true;
                    return TrenchSegmentKind.FiringBay;
                }
            }

            if (Math.Abs(bendDeg) >= CurveThresholdDegrees)
                return bendDeg > 0f ? TrenchSegmentKind.CurveRight : TrenchSegmentKind.CurveLeft;

            uint h = Deterministic.Avalanche(unchecked((uint)seed * 747796405u ^ (uint)i * 2891336453u ^ (uint)role * 1640531527u));
            int roll = (int)(h % 100u);

            if (role == TrenchTraceRole.Link || role == TrenchTraceRole.Sap)
            {
                if (stage >= TrenchStage.Redoubt && roll < 30) return TrenchSegmentKind.AntiDroneNet;
                return TrenchSegmentKind.StraightTimber;
            }

            if (stage >= TrenchStage.Support)
            {
                if (role == TrenchTraceRole.Fire && i - lastDugoutIndex >= DugoutMinSpacingSegments && roll < 16)
                {
                    lastDugoutIndex = i;
                    return TrenchSegmentKind.DugoutBunker;
                }
                if (roll < 44) return TrenchSegmentKind.AntiDroneNet;
                if (roll < 72) return TrenchSegmentKind.ZigzagTraverse;
                return TrenchSegmentKind.StraightTimber;
            }

            return roll < 42 ? TrenchSegmentKind.ZigzagTraverse : TrenchSegmentKind.StraightTimber;
        }

        private static bool ShouldReverse(float[] x, float[] z, int count, float[] threatX, float[] threatZ, int threatCount)
        {
            if (threatX == null || threatZ == null || threatCount <= 0 || count < 2) return false;
            float dx = x[count - 1] - x[0];
            float dz = z[count - 1] - z[0];
            if (dx * dx + dz * dz < 1f)
            {
                dx = x[1] - x[0];
                dz = z[1] - z[0];
            }
            // Cross(Vector3.up, (dx, 0, dz)) = (dz, 0, -dx)
            float rightX = dz;
            float rightZ = -dx;
            SampleThreat(threatX, threatZ, threatCount, 0, 1, out float tx, out float tz);
            if (threatCount > 2)
            {
                SampleThreat(threatX, threatZ, threatCount, threatCount / 2, threatCount, out float mtx, out float mtz);
                tx = (tx + mtx) * 0.5f;
                tz = (tz + mtz) * 0.5f;
            }
            return rightX * tx + rightZ * tz < 0f;
        }

        private static void SampleThreat(float[] threatX, float[] threatZ, int threatCount, int i, int traceCount,
            out float tx, out float tz)
        {
            if (threatX == null || threatZ == null || threatCount <= 0) { tx = 1f; tz = 0f; return; }
            int idx = traceCount > 1 ? (int)Math.Clamp((long)i * (threatCount - 1) / (traceCount - 1), 0, threatCount - 1) : 0;
            float x = threatX[idx];
            float z = threatZ[idx];
            float len = (float)Math.Sqrt(x * x + z * z);
            if (len > 1e-4f) { tx = x / len; tz = z / len; }
            else { tx = 1f; tz = 0f; }
        }

        private static float SignedTurnDegrees(float ax, float az, float bx, float bz)
        {
            float crossY = az * bx - ax * bz;
            float dot = Math.Clamp(ax * bx + az * bz, -1f, 1f);
            return (float)Math.Atan2(crossY, dot) * RadToDeg;
        }

        private static int FindUnusedNode(float x, float z, float[] nodeX, float[] nodeZ, int count,
            bool[] used, float radius)
        {
            float bestSq = radius * radius;
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (used != null && used[i]) continue;
                float dx = x - nodeX[i];
                float dz = z - nodeZ[i];
                float sq = dx * dx + dz * dz;
                if (sq <= bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }

        private static bool NearAny(float x, float z, float[] px, float[] pz, int count, float radius)
        {
            if (px == null || pz == null || count <= 0) return false;
            float rSq = radius * radius;
            for (int i = 0; i < count; i++)
            {
                float dx = x - px[i];
                float dz = z - pz[i];
                if (dx * dx + dz * dz <= rSq) return true;
            }
            return false;
        }

        private static void InterpolateHeights(float[] srcX, float[] srcY, float[] srcZ, int srcCount,
            float[] dstX, float[] dstZ, float[] dstY, int dstCount)
        {
            if (srcY == null) return;
            for (int i = 0; i < dstCount; i++)
            {
                float x = dstX[i];
                float z = dstZ[i];
                float bestSq = float.MaxValue;
                int best = 0;
                for (int s = 0; s < srcCount; s++)
                {
                    float dx = srcX[s] - x;
                    float dz = srcZ[s] - z;
                    float sq = dx * dx + dz * dz;
                    if (sq < bestSq) { bestSq = sq; best = s; }
                }
                dstY[i] = srcY[best];
            }
        }
    }
}
