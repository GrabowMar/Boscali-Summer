using System;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.World.Domain;

internal struct SkyInk { public Rgba Air, Haze, Cloud, Shade, Rain, Ground; }

/// <summary>What a slice of sky holds at one place: bases, depths and thicknesses in metres, covers 0-1, rain in mm/h.</summary>
internal struct SkySlice
{
    public float LowBase, LowDepth, LowCover, Heap, Spacing;
    public float MidBase, MidThick, MidCover, Ripple;
    public float HighBase, HighCover, Veil, Rain;

    public static SkySlice Of(in SkyParams p)
    {
        float sheet = Scalar.Clamp01(p.SheetCover), heaps = Scalar.Clamp01(p.CumulusCover);
        return new SkySlice
        {
            LowBase = p.CloudBase, LowDepth = Math.Max(280f, sheet > heaps ? p.DeckDepth : p.PuffDepth), LowCover = 1f - (1f - sheet) * (1f - heaps),
            Heap = heaps >= sheet ? 1f : 1f - 0.8f * Scalar.Clamp01(p.DeckSmooth), Spacing = 1.5f * Ladder.LobeMetres(p.LobeRung),
            MidBase = p.Mid.Base, MidThick = p.Mid.Thick, MidCover = p.Mid.Present ? Scalar.Clamp01(p.Mid.Cover) : 0f, Ripple = Math.Max(p.Mid.Ripples, p.Mid.Cells),
            HighBase = p.High.Base, HighCover = p.High.Present ? Scalar.Clamp01(p.High.Cover) : 0f, Veil = p.High.Veil, Rain = p.StratRain,
        };
    }
}

internal struct SkyTower { public float At, Base, Top, Radius, Rain; public bool Anvil; }

/// <summary>Draws a sky from the side into a quad buffer (y up, from the picture's lower left corner). The wind blows to the left, the light comes from the left.</summary>
internal sealed class SkyPicture
{
    private const uint Salt = 0x51C7u;
    private readonly AvQuadBuffer b;
    private readonly SkyInk ink;
    private readonly float x0, y0, w, h, perPixel, perHigh, origin, step;

    /// <param name="origin">Metres along the wind at the left edge, so the clouds keep their places while the picture slides.</param>
    public SkyPicture(AvQuadBuffer buffer, in SkyInk ink, float x, float y, float width, float height, float metresAcross, float metresHigh, float origin, float step)
    {
        b = buffer; this.ink = ink; x0 = x; y0 = y; w = width; h = height; this.origin = origin; this.step = step;
        perPixel = metresAcross / width; perHigh = metresHigh / height;
    }

    private float Y(float metres) => Math.Min(h, Math.Max(0f, metres / perHigh));
    private static float Hash(int i, int k) => WeatherMath.HashRange(Salt, i, k, 0, 0f, 1f);
    private static Rgba Mix(Rgba a, Rgba c, float t) => new Rgba(Scalar.Lerp(a.R, c.R, t), Scalar.Lerp(a.G, c.G, t), Scalar.Lerp(a.B, c.B, t), Scalar.Lerp(a.A, c.A, t));

    private void Quad(float xa, float xb, float topA, float topB, float lowA, float lowB, Rgba top, Rgba low)
    {
        xa = Math.Max(xa, x0); xb = Math.Min(xb, x0 + w);
        if (xb > xa) b.Add(xa, y0 + topA, xb, y0 + topB, xb, y0 + lowB, xa, y0 + lowA, top, top, low, low);
    }

    private static float Noise(float u, int k)
    {
        int i = (int)Math.Floor(u);
        return Scalar.Lerp(Hash(i, k), Hash(i + 1, k), WeatherMath.Smoothstep(0f, 1f, u - i));
    }

    public void Paint(Func<float, SkySlice> at)
    {
        Quad(x0, x0 + w, h, h, 0f, 0f, ink.Air, ink.Haze);
        High(at);
        Mid(at);
        Low(at);
        Quad(x0, x0 + w, 2f, 2f, 0f, 0f, ink.Ground, ink.Ground);
    }

    private void High(Func<float, SkySlice> at)
    {
        const float every = 7f;
        for (int i = (int)Math.Floor(origin / perPixel / every) - 6; i * every < origin / perPixel + w; i++)
        {
            float x = x0 + i * every - origin / perPixel, px = Math.Max(x, x0);
            SkySlice s = at((px - x0) * perPixel);
            if (s.HighCover <= 0f) continue;
            float y = Y(s.HighBase + 900f * Hash(i, 21));
            if (s.Veil > 0.2f) Quad(x, x + every, Y(s.HighBase) + 9f, Y(s.HighBase) + 9f, Y(s.HighBase) - 2f, Y(s.HighBase) - 2f, ink.Cloud.WithAlpha(0f), ink.Cloud.WithAlpha(0.45f * s.Veil * s.HighCover));
            if (Hash(i, 22) > 0.15f + 0.85f * s.HighCover) continue;
            float length = 14f + 26f * Hash(i, 23), alpha = 0.35f + 0.45f * Hash(i, 24);
            // A mare's tail: a bright head and a thin tail trailing down.
            Quad(x, x + 0.4f * length, y + 2.4f, y + 3.2f, y + 1.2f, y + 1.6f, ink.Cloud.WithAlpha(alpha), ink.Cloud.WithAlpha(0.5f * alpha));
            Quad(x + 0.4f * length, x + length, y + 3.2f, y - 1.5f, y + 1.6f, y - 2f, ink.Cloud.WithAlpha(0.8f * alpha), ink.Cloud.WithAlpha(0.2f * alpha));
        }
    }

    private void Mid(Func<float, SkySlice> at)
    {
        const float puff = 9f;
        for (float x = 0f; x < w; x += step)
        {
            SkySlice s = at(x * perPixel);
            float u = origin / perPixel + x, present = WeatherMath.Smoothstep(-0.12f, 0.12f, s.MidCover * 1.15f - 0.08f - Noise(u / 34f, 31));
            if (s.MidCover <= 0f || present <= 0f) continue;
            float thick = Math.Max(4f, s.MidThick / perHigh) * present, low = Y(s.MidBase);
            float part = u / puff - (float)Math.Floor(u / puff), round = (float)Math.Sqrt(Math.Max(0.02f, 1f - 4f * (part - 0.5f) * (part - 0.5f)));
            round = Scalar.Lerp(1f, round, Scalar.Clamp01(s.Ripple));
            low += 0.3f * thick * (1f - round);
            thick *= round;
            Quad(x0 + x, x0 + x + step, low + thick, low + thick, low, low, ink.Cloud.WithAlpha(0.85f * present), ink.Shade.WithAlpha(0.8f * present));
        }
    }

    private void Low(Func<float, SkySlice> at)
    {
        float last = LowTop(at(0f), 0f);
        for (float x = 0f; x < w; x += step)
        {
            SkySlice s = at(x * perPixel);
            float top = LowTop(s, x + step), low = Y(s.LowBase);
            if (top > 0.4f || last > 0.4f)
                Quad(x0 + x, x0 + x + step, low + last, low + top, low, low, Mix(ink.Shade, ink.Cloud, Scalar.Clamp01(0.72f + 0.35f * (top - last) / step)), ink.Shade);
            last = top;
            if (s.Rain > 0.2f && s.LowCover > 0.3f) Streak(x, low, Scalar.Clamp01(0.25f + s.Rain / 12f));
        }
    }

    /// <summary>Pixels of low cloud over its base.</summary>
    private float LowTop(in SkySlice s, float x)
    {
        if (s.LowCover < 0.02f) return 0f;
        float u = origin / perPixel + x, spacing = Math.Max(13f, s.Spacing / perPixel), depth = Math.Max(7f, s.LowDepth / perHigh), best = 0f;
        // Heaps cover about 60 % at most; past that a layer closes the gaps.
        float layer = WeatherMath.Smoothstep(0.55f, 0.95f, s.LowCover) * depth * Scalar.Lerp(0.9f, 0.5f, s.Heap) + 1.5f * (Noise(u / 7f, 11) - 0.5f);
        int cell = (int)Math.Floor(u / spacing);
        for (int c = cell - 1; c <= cell + 1; c++)
        {
            if (Hash(c, 1) > 0.15f + 1.3f * s.LowCover) continue;
            float half = spacing * (0.30f + 0.28f * Hash(c, 2)) * Scalar.Lerp(0.8f, 1.25f, s.LowCover), d = (u - (c + 0.5f + 0.4f * (Hash(c, 3) - 0.5f)) * spacing) / half;
            if (Math.Abs(d) < 1.1f) best = Math.Max(best, Crown(d, half, Math.Min(depth * (0.55f + 0.6f * Hash(c, 4)), 2.6f * half), c));
        }
        return Math.Max(0f, Math.Max(layer, best * Scalar.Lerp(0.35f, 1f, s.Heap)));
    }

    // Round turrets side by side, the middle ones tallest.
    private static float Crown(float d, float half, float height, int seed)
    {
        float best = 0f;
        for (int t = 0; t < 5; t++)
        {
            float middle = -0.7f + 0.35f * t + 0.2f * (Hash(seed, 40 + t) - 0.5f), wide = 0.26f + 0.16f * Hash(seed, 50 + t), off = (d - middle) / wide;
            if (Math.Abs(off) >= 1f) continue;
            float top = height * (1f - 0.75f * middle * middle) * (0.72f + 0.35f * Hash(seed, 60 + t));
            best = Math.Max(best, top - Math.Min(top, half * wide) * (1f - (float)Math.Sqrt(1f - off * off)));
        }
        return best;
    }

    private void Streak(float x, float from, float strength)
    {
        int i = (int)Math.Floor(origin / perPixel + x);
        if (i % 3 != 0 && step < 3f) return;
        float to = from * 0.35f * Hash(i, 71) * (1f - strength), slant = 0.22f * (from - to);
        Rgba c = ink.Rain.WithAlpha(strength * (0.45f + 0.5f * Hash(i, 72)));
        float a = x0 + x, z = a - slant;
        if (z >= x0 && a + 1.2f <= x0 + w) b.Add(a, y0 + from, a + 1.2f, y0 + from, z + 1.2f, y0 + to, z, y0 + to, c, c, c.WithAlpha(0.3f * c.A), c.WithAlpha(0.3f * c.A));
    }

    /// <summary>One storm: rain, a stout trunk and, where it reached the tropopause, an anvil trailing downwind.</summary>
    public void Tower(in SkyTower t)
    {
        float x = t.At / perPixel, half = Math.Max(5f, 1.25f * t.Radius / perPixel), low = Y(t.Base), high = Y(t.Top) - low;
        int seed = (int)(t.At + origin) / 100;
        if (high <= 2f || x + 8f * half < 0f || x - 8f * half > w) return;
        for (float r = -0.8f * half; r < 0.8f * half; r += Math.Max(2f, step)) if (x + r > 0f && x + r < w) Streak(x + r, low, Scalar.Clamp01(0.35f + t.Rain / 80f));
        if (t.Anvil)
        {
            float roof = low + high, wide = 2.1f * half;
            Rgba under = Mix(ink.Shade, ink.Cloud, 0.3f);
            for (int i = -16; i < 8; i++)
            {
                // Long downwind, short upwind, and thickening into the trunk like a funnel.
                float a = i < 0 ? -i / 16f : i / 8f, c = i < 0 ? -(i + 1) / 16f : (i + 1) / 8f, side = i < 0 ? 2.4f * wide : wide;
                float xa = x0 + x + (i < 0 ? -a : a) * side, xb = x0 + x + (i < 0 ? -c : c) * side;
                Rgba tone = ink.Cloud.WithAlpha(1f - 0.65f * a * a);
                Quad(xa, xb, roof - 2f * a * a, roof - 2f * c * c, roof - Under(a, high), roof - Under(c, high), tone, under.WithAlpha(tone.A));
            }
        }
        float last = 0f, trunk = t.Anvil ? 0.95f * high : high;
        for (float d = -half; d < half; d += 1.5f)
        {
            float top = Math.Min(high, Math.Max(Crown((d + 1.5f) / half, half, trunk, seed), Crown((d + 1.5f) / (0.72f * half), 0.72f * half, 0.8f * trunk, seed + 1)));
            Quad(x0 + x + d, x0 + x + d + 1.5f, low + last, low + top, low, low, Mix(ink.Shade, ink.Cloud, Scalar.Clamp01(0.85f - 0.45f * d / half)), ink.Shade);
            last = top;
        }
    }

    private static float Under(float away, float high) => 3f + (0.03f + 0.15f * (1f - away) * (1f - away) * (1f - away)) * high * (1f - 0.6f * away);

    private void Lens(float x, float y, float half, float thick)
    {
        for (float d = -1f; d < 0.999f; d += 0.125f)
        {
            float l = 1f - d * d, r = 1f - (d + 0.125f) * (d + 0.125f);
            Quad(x + d * half, x + (d + 0.125f) * half, y + thick * l, y + thick * r, y - 0.3f * thick * l, y - 0.3f * thick * r, ink.Cloud, ink.Shade);
        }
    }

    /// <summary>A sky of the library as its card shows it, with the storms and the structure it raises.</summary>
    public static void Card(AvQuadBuffer b, in SkyInk ink, SkyDef def, float width, float height)
    {
        const float across = 30000f, high = 13000f;
        SkyParams p = def.Nominal;
        SkySlice slice = SkySlice.Of(p);
        var picture = new SkyPicture(b, ink, 0f, 0f, width, height, across, high, def.Index * 97000f, 2f);
        picture.Paint(_ => slice);
        int sets = def.Sets;
        float roof = CloudHeights.ReferenceTropopause, room = roof - p.CloudBase;
        if ((sets & Superstructures.StormEyeSet) != 0)
        {
            for (int i = 0; i < 6; i++) picture.Tower(new SkyTower { At = i < 3 ? 1500f + 3300f * i : 21900f + 3300f * (i - 3), Base = p.CloudBase, Top = roof - 700f * (i < 3 ? 2 - i : i - 3), Radius = 3000f, Rain = 80f });
        }
        else if ((sets & Superstructures.SquallLineSet) != 0)
            for (int i = 0; i < 5; i++) picture.Tower(new SkyTower { At = 9000f + 4200f * i, Base = p.CloudBase, Top = roof - 500f * (i & 1), Radius = 2700f, Rain = 90f, Anvil = i == 0 });
        else if ((sets & Superstructures.SupercellSet) != 0)
            picture.Tower(new SkyTower { At = 17500f, Base = p.CloudBase, Top = roof + 500f, Radius = 4300f, Rain = 100f, Anvil = true });
        else if (p.Convective > 0.12f)
        {
            // The growth of StormLattice.Candidate for the tallest storm of such a day.
            float grown = WeatherMath.Smoothstep(0.15f, 0.95f, 0.43f + 0.65f * p.Convective + 0.35f * p.Severity);
            float depth = Scalar.Lerp(Scalar.Lerp(StormLattice.DepthMin, Math.Min(6300f, 0.62f * room), Scalar.Clamp01(grown / 0.55f)), room, WeatherMath.Smoothstep(0.55f, 0.75f, grown));
            int count = 1 + (int)(2.6f * Scalar.Clamp01(p.Convective));
            for (int i = 0; i < count; i++)
                picture.Tower(new SkyTower { At = across * (i + 0.62f) / count, Base = p.CloudBase, Top = p.CloudBase + depth * (1f - 0.18f * i), Radius = StormLattice.RadiusOf(depth), Rain = 40f, Anvil = depth > 0.9f * room && i == 0 });
        }
        if ((sets & Superstructures.LenticularSet) != 0)
            for (int i = 0; i < 4; i++) picture.Lens(width * (0.3f + 0.16f * (i % 3)), picture.Y(4300f + 1250f * i), width * (0.24f - 0.03f * i), 5f);
        if ((sets & Superstructures.FogBankSet) != 0) picture.Quad(0f, width, picture.Y(1500f), picture.Y(900f), 0f, 0f, ink.Cloud.WithAlpha(0.15f), ink.Cloud.WithAlpha(0.95f));
    }

    /// <summary>The sky along the wind through the camera, 150 km each way, with the storms that stand within 15 km of that line.</summary>
    public static void Strip(AvQuadBuffer b, in SkyInk ink, MetOfficeModel m, float x, float y, float width, float height)
    {
        const float across = 2000f * MetOfficeTapeFill.ReachKm, high = 14000f, near = 15f;
        float pixel = across / width, origin = (float)Math.Round((m.TapeMetres - 0.5f * across) / pixel) * pixel;
        var picture = new SkyPicture(b, ink, x, y, width, height, across, high, origin, 3f);
        picture.Paint(at => m.Profile[Math.Min(MetOfficeModel.Slices - 1, Math.Max(0, (int)(at / 2000f + 0.5f)))]);
        for (int i = m.StormCount - 1; i >= 0; i--)
        {
            MetStorm s = m.Storms[i];
            if (Math.Abs(s.AcrossKm) <= near)
                picture.Tower(new SkyTower { At = (s.AlongKm + MetOfficeTapeFill.ReachKm) * 1000f, Base = s.BaseMetres, Top = s.TopMetres, Radius = s.RadiusMetres, Rain = s.Rain, Anvil = s.Anvil });
        }
    }
}
