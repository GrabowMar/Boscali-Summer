using System;

namespace BoscaliSummer.Features.Command.Domain
{
    internal sealed class TerrainHeightField
    {
        private readonly float[] heights;
        private readonly bool[] dry;
        private readonly float half, halfZ;

        internal TerrainHeightField(float[] heights, bool[] dryLand, int side, float metresPerSample, float seaLevel, float metresPerSampleZ = 0f)
        {
            if (metresPerSampleZ == 0f) metresPerSampleZ = metresPerSample;
            if (heights == null || dryLand == null || side < 2 || heights.Length != side * side ||
                dryLand.Length != heights.Length || !(metresPerSample > 0f) || !(metresPerSampleZ > 0f))
                throw new ArgumentException("A height field needs a square sheet of samples and a mask of the same size.");
            this.heights = heights;
            dry = dryLand;
            Side = side;
            MetresPerSample = metresPerSample;
            MetresPerSampleZ = metresPerSampleZ;
            SeaLevel = seaLevel;
            half = (side - 1) * metresPerSample * .5f;
            halfZ = (side - 1) * metresPerSampleZ * .5f;
        }

        internal int Side { get; }
        internal float MetresPerSample { get; }
        internal float MetresPerSampleZ { get; }

        internal float SeaLevel { get; }

        internal float Sample(float globalX, float globalZ)
        {
            float sx = (globalX + half) / MetresPerSample, sz = (globalZ + halfZ) / MetresPerSampleZ;
            if (!(sx >= 0f && sx <= Side - 1 && sz >= 0f && sz <= Side - 1)) return SeaLevel;
            int x = Math.Min(Side - 2, (int)sx), z = Math.Min(Side - 2, (int)sz);
            float fx = sx - x, fz = sz - z;
            int at = z * Side + x;
            float a = Ground(at), b = Ground(at + 1), c = Ground(at + Side), d = Ground(at + Side + 1);
            float south = a + (b - a) * fx, north = c + (d - c) * fx;
            return south + (north - south) * fz;
        }

        internal bool IsLand(float globalX, float globalZ)
        {
            float sx = (globalX + half) / MetresPerSample, sz = (globalZ + halfZ) / MetresPerSampleZ;
            if (!(sx >= -.5f && sx < Side - .5f && sz >= -.5f && sz < Side - .5f)) return false;
            return dry[Math.Min(Side - 1, (int)(sz + .5f)) * Side + Math.Min(Side - 1, (int)(sx + .5f))];
        }

        private float Ground(int index) => dry[index] ? Math.Max(heights[index], SeaLevel) : SeaLevel;
    }
}
