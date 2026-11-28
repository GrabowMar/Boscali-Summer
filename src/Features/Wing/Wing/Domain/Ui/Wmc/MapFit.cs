using System;

namespace BoscaliSummer.Features.Wing.Domain.Ui.Wmc
{
    internal struct MapBox
    {
        private float minX, maxX, minZ, maxZ;

        public bool Any { get; private set; }

        public void Add(float x, float z)
        {
            if (float.IsNaN(x) || float.IsNaN(z)) return;
            if (!Any)
            {
                minX = maxX = x;
                minZ = maxZ = z;
                Any = true;
                return;
            }
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }

        public float CenterX => (minX + maxX) * 0.5f;
        public float CenterZ => (minZ + maxZ) * 0.5f;

        public float Span => Math.Max(maxX - minX, maxZ - minZ);
    }

    internal static class MapFit
    {
        public const float Margin = 0.15f, MinSpan = 8000f, MinZoom = 1f, MaxZoom = 40f;

        public static float Zoom(float spanM, float visiblePx, float pxPerMetreAtZoom1)
        {
            if (float.IsNaN(spanM) || visiblePx <= 0f || pxPerMetreAtZoom1 <= 0f || float.IsNaN(pxPerMetreAtZoom1)) return MinZoom;
            float span = Math.Max(spanM, MinSpan) * (1f + Margin);
            float z = visiblePx / (span * pxPerMetreAtZoom1);
            return z < MinZoom ? MinZoom : z > MaxZoom ? MaxZoom : z;
        }

        public static (float X, float Y) Offset(float x, float z, float displayFactor, float stationaryX, float stationaryY) =>
            (x * displayFactor - stationaryX, z * displayFactor - stationaryY);
    }
}
