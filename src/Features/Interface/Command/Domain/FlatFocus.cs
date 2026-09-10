namespace BoscaliSummer.Features.Command.Domain
{
    internal static class FlatFocus
    {
        public const float AreaZoom = 3f, MinZoom = 1f, MaxZoom = 40f;

        public static void Offset(float worldX, float worldZ, float displayFactor, float stationaryX, float stationaryZ, out float x, out float z)
        {
            x = worldX * displayFactor - stationaryX;
            z = worldZ * displayFactor - stationaryZ;
        }

        public static float Zoom(float current, bool zoomIn)
        {
            if (!zoomIn) return current;
            float z = float.IsNaN(current) ? AreaZoom : System.Math.Max(current, AreaZoom);
            return z < MinZoom ? MinZoom : z > MaxZoom ? MaxZoom : z;
        }
    }
}
