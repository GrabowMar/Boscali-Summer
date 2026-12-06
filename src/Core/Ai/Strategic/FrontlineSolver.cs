using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Ai.Strategic;

internal static class FrontlineSolver
{
    public const int GroupSize = 6;
    public const float LaneSpacing = 180f;
    public const float FrontReachMeters = 12000f;

    public static bool TrySlot(FrontlineTracePoint[] points, int[] lengths, int traceCount,
        float targetX, float targetZ, int lane,
        out float x, out float z, out float tangentX, out float tangentZ,
        float maximumDistance = float.MaxValue)
    {
        x = z = tangentX = tangentZ = 0f;
        if (points == null || lengths == null || traceCount <= 0 ||
            traceCount > lengths.Length || !float.IsFinite(targetX) || !float.IsFinite(targetZ) || lane < 0 ||
            !float.IsFinite(maximumDistance) || maximumDistance < 0f)
            return false;

        float best = float.MaxValue;
        int offset = 0;
        for (int trace = 0; trace < traceCount; trace++)
        {
            int length = lengths[trace];
            if (length < 0 || offset + length > points.Length) return false;
            for (int i = offset; i + 1 < offset + length; i++)
            {
                float dx = points[i + 1].X - points[i].X;
                float dz = points[i + 1].Z - points[i].Z;
                float square = dx * dx + dz * dz;
                if (!float.IsFinite(square) || square < 1f) continue;
                float part = ((targetX - points[i].X) * dx +
                              (targetZ - points[i].Z) * dz) / square;
                part = System.Math.Clamp(part, 0f, 1f);
                float px = points[i].X + part * dx;
                float pz = points[i].Z + part * dz;
                float distance = (targetX - px) * (targetX - px) +
                                 (targetZ - pz) * (targetZ - pz);
                if (!float.IsFinite(distance) || distance >= best) continue;
                float inverse = 1f / (float)System.Math.Sqrt(square);
                best = distance;
                x = px;
                z = pz;
                tangentX = dx * inverse;
                tangentZ = dz * inverse;
            }
            offset += length;
        }
        if (best == float.MaxValue || best > maximumDistance * maximumDistance) return false;
        int column = lane == 0 ? 0 : (lane + 1) / 2 * (lane % 2 == 1 ? 1 : -1);
        x += column * LaneSpacing * tangentX;
        z += column * LaneSpacing * tangentZ;
        float targetDx = x - targetX, targetDz = z - targetZ;
        return float.IsFinite(x) && float.IsFinite(z) &&
            targetDx * targetDx + targetDz * targetDz <= maximumDistance * maximumDistance;
    }

    public static bool ShouldAdvance(int ready, int alive, float waitSeconds) =>
        alive > 0 && ready > 0 && (ready * 2 >= alive || waitSeconds >= 90f);

    public static bool ShouldWithdraw(int alive, int formed) =>
        formed >= 3 && alive > 0 && alive * 2 < formed;

    public static int PincerAxis(int rank, int viableGroups) =>
        viableGroups < 2 ? 0 : rank == 0 ? -1 : rank == 1 ? 1 : 0;

    public static int NearestFront(float x, float z, float[] frontX, float[] frontZ, int count)
    {
        if (frontX == null || frontZ == null || count <= 0 || count > frontX.Length || count > frontZ.Length) return -1;
        int best = -1;
        float bestSquare = FrontReachMeters * FrontReachMeters;
        for (int i = 0; i < count; i++)
        {
            float square = Scalar.Distance2DSquared(x, z, frontX[i], frontZ[i]);
            if (!(square <= bestSquare)) continue;
            if (best >= 0 && square >= bestSquare) continue;
            best = i;
            bestSquare = square;
        }
        return best;
    }
}
