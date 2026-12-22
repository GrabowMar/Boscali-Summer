using System;

namespace BoscaliSummer.Features.World.Domain;

// The way of a towed aircraft: a curve from where it stands into line with the spot, then straight to it, nose to the bow all the way.
// Metres in the ship's own frame, x to starboard and z to the bow; headings in degrees, 0 to the bow.
internal sealed class TowPath
{
    private const int Steps = 160;
    private const float TurnsWithin = 39f;

    private readonly float[] x = new float[Steps + 1], z = new float[Steps + 1], heading = new float[Steps + 1], along = new float[Steps + 1];

    internal float Length => along[Steps];

    internal TowPath(float fromX, float fromZ, float fromHeading, float toX, float toZ)
    {
        float way = toZ <= fromZ ? -1f : 1f;        // pushed back, or pulled forward from astern of the spot
        float reach = Math.Abs(toZ - fromZ), turn = Math.Min(TurnsWithin, reach);
        float midZ = fromZ + way * turn;
        double radians = fromHeading * Math.PI / 180.0;
        float pull = (float)Math.Sqrt((toX - fromX) * (toX - fromX) + turn * turn);
        float outX = way * pull * (float)Math.Sin(radians), outZ = way * pull * (float)Math.Cos(radians), inZ = way * pull;
        int curve = reach > turn ? Steps * 3 / 4 : Steps;
        for (int i = 0; i <= Steps; i++)
        {
            float t = Math.Min(1f, i / (float)curve), t2 = t * t, t3 = t2 * t;
            float leave = t3 - 2f * t2 + t, arrive = t3 - t2, far = 3f * t2 - 2f * t3;
            x[i] = fromX + (toX - fromX) * far + outX * leave;
            z[i] = fromZ + (midZ - fromZ) * far + outZ * leave + inZ * arrive;
            if (i > curve) z[i] = midZ + (toZ - midZ) * (i - curve) / (Steps - curve);
            if (i == 0) continue;
            float dx = x[i] - x[i - 1], dz = z[i] - z[i - 1], step = (float)Math.Sqrt(dx * dx + dz * dz);
            along[i] = along[i - 1] + step;
            heading[i] = step > 1e-4f ? (float)(Math.Atan2(way * dx, way * dz) * 180.0 / Math.PI) : heading[i - 1];
        }
        heading[0] = fromHeading;
        heading[Steps] = 0f;
    }

    // Where it stands after metres of it.
    internal void At(float metres, out float atX, out float atZ, out float atHeading)
    {
        int i = Array.BinarySearch(along, metres);
        if (i < 0) i = ~i;
        i = Math.Max(1, Math.Min(Steps, i));
        float step = along[i] - along[i - 1], f = step > 1e-4f ? Math.Max(0f, Math.Min(1f, (metres - along[i - 1]) / step)) : 1f;
        atX = x[i - 1] + (x[i] - x[i - 1]) * f;
        atZ = z[i - 1] + (z[i] - z[i - 1]) * f;
        atHeading = heading[i - 1] + (float)Math.IEEERemainder(heading[i] - heading[i - 1], 360.0) * f;  // 357 to 2 is 5 degrees
    }
}
