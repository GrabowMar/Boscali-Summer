using System;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.World.Domain;

// The heaps, storm towers and anvils of FlightCloud.shader for a point on the CPU: the same bodies from the same hash in the same places.
// shortcut: without the billows, the lumps and the small cumuli between the groups, which stay within a few hundred metres of these surfaces,
// upgrade when something on the CPU needs the outline finer than that.
internal static class HeapMath
{
    private const float Spacing = 1.5f;
    private const int Turrets = 6;

    /// <summary>Metres inside the heaps of the sky's own size at (x, z), <paramref name="up"/> over their base; negative outside.</summary>
    public static float Heaps(Func<float, float, WeatherPoint> weather, in SkyParams row, in TapeFrame frame, float windX, float windZ,
        float x, float z, float up, float wobble)
    {
        Ladder.Split(row.LobeRung, out float rung, out float w);
        float inside = -1e4f;
        if (w < 0.98f) inside = Grid(weather, row, frame, windX, windZ, x, z, up, wobble, Spacing * Ladder.LobeMetres(rung), (float)Math.Sqrt(1f - w));
        if (w > 0.02f)
            inside = Math.Max(inside, Grid(weather, row, frame, windX, windZ, x, z, up, wobble, Spacing * Ladder.LobeMetres(rung + 1f), (float)Math.Sqrt(w)));
        // The bodies alone cover about 60 % of the sky; past that a low layer closes the gaps between them.
        float closing = WeatherMath.Smoothstep(0.55f, 0.95f, Cover(weather(x, z)));
        return closing > 0f ? SmoothMax(inside, 0.55f * Depth(row) * closing - up, 0.08f * Spacing * Ladder.LobeMetres(row.LobeRung)) : inside;
    }

    /// <summary>How deep the heaps of this sky may grow.</summary>
    public static float Depth(in SkyParams row) => Math.Max(280f, Math.Max(row.PuffDepth, row.DeckDepth)) * 1.15f;

    /// <summary>Metres inside a storm's tower. storm: its footprint in the weather map; room: its height; spread: 1 where it reached the tropopause.</summary>
    public static float StormTower(float storm, float up, float room, float spread)
    {
        float radius = StormLattice.RadiusOf(room), ratio = 3.4f * (1f - storm), v = Scalar.Clamp01(up / room), flare = WeatherMath.Smoothstep(0.62f, 1f, v);
        float wall = Scalar.Lerp(1.60f, 0.88f, WeatherMath.Smoothstep(0f, 0.55f, v)) + 0.95f * spread * flare * flare;
        float inside = Math.Min((wall - ratio) * radius, (room * (1f - Scalar.Lerp(0.42f, 0.10f, spread) * ratio * ratio) - up) * 1.2f);
        float over = Math.Max(0f, up - room + 300f) / 1500f, across = ratio / 0.95f;
        float dome = (1f - (float)Math.Sqrt(across * across + over * over)) * 0.6f * radius;
        return Math.Max(inside, dome - 4000f * (1f - spread));
    }

    /// <summary>How dense the anvil is at a height: 0 at its rim and in clear air, about half inside.</summary>
    public static float Anvil(float field, float y, float roof)
    {
        if (field <= 0f || y > roof) return 0f;
        float core = WeatherMath.Smoothstep(0.25f, 0.95f, field);
        return y < roof - Scalar.Lerp(420f, 3400f, core) ? 0f : 0.55f * WeatherMath.Smoothstep(0.15f, 0.80f, field);
    }

    private static float Cover(in WeatherPoint p) =>
        1f - (1f - Scalar.Clamp01(p.BackgroundCover)) * (1f - 0.88f * (float)Math.Pow(Scalar.Clamp01((p.CellShape - 0.06f) / 0.94f), 0.8));

    private static float Grid(Func<float, float, WeatherPoint> weather, in SkyParams row, in TapeFrame frame, float windX, float windZ,
        float x, float z, float up, float wobble, float spacing, float share)
    {
        NoiseXform noise = frame.Noise;
        float cos = noise.Cos(NoiseXform.Low), sin = noise.Sin(NoiseXform.Low), capDepth = Depth(row), streets = Scalar.Clamp01(row.Streets);
        frame.NoiseXZ(x, z, NoiseXform.Low, out float qx, out float qz);
        int homeX = (int)Math.Floor(qx / spacing), homeZ = (int)Math.Floor(qz / spacing);
        float lean = Scalar.Lerp(0.05f, 0.12f, Scalar.Clamp01(row.Anvil + 0.15f)) * Math.Max(0f, up);
        float leanX = (cos * windX - sin * windZ) * lean, leanZ = (sin * windX + cos * windZ) * lean;
        float grown = WeatherMath.Smoothstep(900f, 3800f, spacing), aspect = Scalar.Lerp(0.85f, 1.6f, grown), slender = Scalar.Lerp(1.6f, 2.8f, grown);
        float margin = 0.2f * spacing, inside = -1e4f;
        for (int n = 0; n < 9; n++)
        {
            int cx = homeX + n % 3 - 1, cz = homeZ + n / 3 - 1;
            uint a = SmoothNoise.Hash(cx, cz, SmoothNoise.SaltLobeA), b = SmoothNoise.Hash(cx, cz, SmoothNoise.SaltLobeB);
            const float k = 1f / 65535f;
            float hx = (a & 0xFFFFu) * k, hy = (a >> 16) * k, hz = (b & 0xFFFFu) * k, hw = (b >> 16) * k;
            float offX = qx - (cx + 0.5f + 0.7f * (hx - 0.5f)) * spacing, offZ = qz - (cz + 0.5f + 0.7f * (hy - 0.5f)) * spacing;
            float dx = offX - leanX, dz = offZ - leanZ;
            float widest = Scalar.Lerp(0.36f, 1f, hz * (0.35f + 0.65f * hz)) * spacing * share, reach = 1.1f * widest + margin;
            if (dx * dx + dz * dz > reach * reach) continue;
            float atX = x - (cos * offX + sin * offZ), atZ = z - (cos * offZ - sin * offX);
            WeatherPoint p = weather(atX, atZ);
            float cover = Cover(p);
            if (streets > 0f)
                cover *= Scalar.Lerp(1f, WeatherMath.Smoothstep(0.25f, 0.75f, StreetMath.Rows(-atX * frame.UZ + atZ * frame.UX,
                    frame.Noise.StreetSpacing, frame.Noise.StreetPhase, wobble)), streets);
            if (cover < 0.02f) continue;
            float r = Math.Min(0.8f, (float)Math.Sqrt(-Math.Log(1f - Math.Min(cover, 0.95f)) / 1.508)) * widest;
            if (r < 0.08f * spacing) continue;
            float room = p.LowTop - p.CloudBase, depth = Math.Max(280f, Math.Min(room, capDepth));
            depth = Scalar.Lerp(depth, Math.Max(depth, 0.62f * room),
                WeatherMath.Smoothstep(0.30f, 0.62f, p.StormField) * WeatherMath.Smoothstep(1.4f, 2.4f, room / capDepth));
            float shoots = WeatherMath.Smoothstep(0.80f, 0.90f, hw) * WeatherMath.Smoothstep(0.25f, 0.5f, cover) * WeatherMath.Smoothstep(1000f, 2900f, capDepth);
            r *= Scalar.Lerp(1f, 0.66f, shoots);
            float height = Math.Min(depth * Scalar.Lerp(Scalar.Lerp(Scalar.Lerp(0.30f, 0.80f, Scalar.Clamp01(p.BackgroundCover)), 0.85f, hw),
                Scalar.Lerp(1.25f, 1.70f, hx), shoots), Scalar.Lerp(aspect, 3.4f, shoots) * r);
            if (up > 1.15f * height + margin) continue;

            float body = Turret(dx, dz, up, r, 0.45f * height);
            float wayX = (float)Math.Cos(6.2831853 * hx), wayZ = (float)Math.Sin(6.2831853 * hx);
            for (int t = 0; t < Turrets; t++)
            {
                float vx = Fraction(hy * 7.13f + t * 0.618f), vz = Fraction(hw * 3.70f + t * 0.732f);
                float rim = 0.75f * (float)Math.Sqrt((t + 0.3f) / Turrets), wide = r * Scalar.Lerp(0.34f, 0.60f, vx) * (1f - 0.3f * rim);
                float top = Math.Min(height * (float)Math.Sqrt(1f - 0.85f * rim * rim) * Scalar.Lerp(0.55f, 1.12f, vz), Scalar.Lerp(slender, 4.2f, shoots) * wide);
                body = SmoothMax(body, Turret(dx - r * rim * wayX, dz - r * rim * wayZ, up, wide, top), 0.06f * r);
                (wayX, wayZ) = (-0.737369f * wayX - 0.675490f * wayZ, 0.675490f * wayX - 0.737369f * wayZ);
            }
            inside = SmoothMax(inside, body, 0.10f * r);
        }
        return inside;
    }

    private static float Turret(float dx, float dz, float y, float r, float top)
    {
        float head = Math.Min(r, top), neck = top - head;
        float wide = r * (1f + 0.35f * Scalar.Clamp01((neck - y) / Math.Max(top, 1f))), over = Math.Max(y - neck, 0f) / head;
        return (1f - (float)Math.Sqrt((dx * dx + dz * dz) / (wide * wide) + over * over)) * head;
    }

    private static float SmoothMax(float a, float b, float k)
    {
        float t = Scalar.Clamp01(0.5f + 0.5f * (b - a) / k);
        return Scalar.Lerp(a, b, t) + k * t * (1f - t);
    }

    private static float Fraction(float v) => v - (float)Math.Floor(v);
}
