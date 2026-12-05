using System;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Features.Effects.Fire
{
    internal static class BurnScarTopology
    {
        internal static byte EdgeMidpointWeight(FireFrontCell cell, int edge, Func<long, bool> isBurned)
        {
            if (cell == null || isBurned == null || edge < 0 || edge >= cell.Count) return 0;
            return isBurned(cell.Neighbours[edge]) ? (byte)255 : (byte)0;
        }

        internal static byte CornerWeight(FireFrontCell cell, int corner, Func<long, bool> isBurned)
        {
            if (cell == null || isBurned == null || corner < 0 || corner >= cell.Count) return 0;
            int count = cell.Count;
            int prevEdge = (corner - 1 + count) % count;
            return isBurned(cell.Neighbours[prevEdge]) && isBurned(cell.Neighbours[corner])
                ? (byte)255
                : (byte)0;
        }

        internal static byte InnerMidpointWeight(FireFrontCell cell, int edge, Func<long, bool> isBurned)
        {
            if (cell == null || isBurned == null || edge < 0 || edge >= cell.Count) return 180;
            return isBurned(cell.Neighbours[edge]) ? (byte)255 : (byte)180;
        }

        internal static byte InnerCornerWeight(FireFrontCell cell, int corner, Func<long, bool> isBurned)
        {
            if (cell == null || isBurned == null || corner < 0 || corner >= cell.Count) return 185;
            int count = cell.Count;
            int prevEdge = (corner - 1 + count) % count;
            return isBurned(cell.Neighbours[prevEdge]) || isBurned(cell.Neighbours[corner])
                ? (byte)255
                : (byte)185;
        }

        internal static float SafeTreeClearRadius(float requestedRadius, float worldSizeToResolution, float radiusMultiplier)
        {
            if (requestedRadius <= 0f) return 0f;
            if (worldSizeToResolution <= 0f || radiusMultiplier <= 0f) return requestedRadius;
            float maxSafe = (worldSizeToResolution * 0.5f) / radiusMultiplier - 0.5f;
            if (maxSafe <= 0f) return 0f;
            return Math.Min(requestedRadius, maxSafe);
        }
    }
}
