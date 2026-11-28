using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Command.Domain
{
    internal static class ReliefLight
    {
        internal const int CoastReach = 6;
        private const float Base = 158f;
        private const float Gain = 84f;
        private const float Minimum = 96f;
        private const float Maximum = 246f;
        private const float PeakLift = 16f;

        internal static byte[] CoastDistance(bool[] land, int side)
        {
            if (land == null || side < 3 || land.Length != side * side)
                return Array.Empty<byte>();
            var distance = new byte[land.Length];
            for (int i = 0; i < distance.Length; i++) distance[i] = CoastReach;
            var queue = new int[land.Length];
            int head = 0, tail = 0;
            for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                int at = z * side + x;
                bool medium = land[at];
                if ((x > 0 && land[at - 1] != medium) ||
                    (x < side - 1 && land[at + 1] != medium) ||
                    (z > 0 && land[at - side] != medium) ||
                    (z < side - 1 && land[at + side] != medium))
                {
                    distance[at] = 0;
                    queue[tail++] = at;
                }
            }
            while (head < tail)
            {
                int at = queue[head++];
                int next = distance[at] + 1;
                if (next >= CoastReach) continue;
                int x = at % side, z = at / side;
                Relax(x > 0 ? at - 1 : -1);
                Relax(x < side - 1 ? at + 1 : -1);
                Relax(z > 0 ? at - side : -1);
                Relax(z < side - 1 ? at + side : -1);

                void Relax(int cell)
                {
                    if (cell < 0 || distance[cell] != CoastReach) return;
                    distance[cell] = (byte)next;
                    queue[tail++] = cell;
                }
            }
            return distance;
        }

        internal static byte Shade(float facing, float slopeDrop, float heightAboveSea,
            float peakHeight, int coast, bool land)
        {
            if (float.IsNaN(facing)) facing = 0f;
            if (float.IsNaN(slopeDrop)) slopeDrop = 0f;
            if (float.IsNaN(heightAboveSea)) heightAboveSea = 0f;
            if (float.IsNaN(peakHeight)) peakHeight = 1f;
            float light = Base + Gain * Scalar.Clamp(facing, -1f, 1f);
            if (land)
            {
                light *= 1f - Math.Min(Math.Max(slopeDrop, 0f) / 40f, 1f) * .16f;
                light += PeakLift * Math.Min(Math.Max(heightAboveSea, 0f) /
                    Math.Max(peakHeight, 1f), 1f);
                if (coast <= 0) light += 14f;
            }
            if (light < Minimum) return (byte)Minimum;
            if (light > Maximum) return (byte)Maximum;
            return (byte)Math.Round(light);
        }

        internal static float Ridge(float center, float west, float east, float south, float north,
            float cellXMetres, float cellZMetres, int coast, bool dryLand)
        {
            if (!dryLand || coast <= 1 || cellXMetres <= 0f || cellZMetres <= 0f ||
                !float.IsFinite(center) || !float.IsFinite(west) || !float.IsFinite(east) ||
                !float.IsFinite(south) || !float.IsFinite(north) ||
                !float.IsFinite(cellXMetres) || !float.IsFinite(cellZMetres)) return 0f;

            double sx = 160.0 / cellXMetres, sz = 160.0 / cellZMetres;
            double crest = .25 * ((2.0 * center - west - east) * sx * sx +
                                  (2.0 * center - south - north) * sz * sz);
            double t = Math.Clamp((crest - 1.5) / 10.5, 0.0, 1.0);
            return (float)(t * t * (3.0 - 2.0 * t)) * Math.Min(1f, (coast - 1) * .5f);
        }
    }
}
