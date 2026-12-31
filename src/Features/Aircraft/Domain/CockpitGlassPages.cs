using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Attitude, speed, height, heading.</summary>
internal sealed class GlassFlightPage : GlassPage
{
    public override string Code => "FLT";
    public override string Title => "FLIGHT";

    private const float PerDegree = 1.35f; // units of the ladder per degree of pitch

    private static void Layout(GlassPainter g, GlassRect a, out GlassRect left, out GlassRect right, out GlassRect horizon, out GlassRect heading, out GlassRect foot)
    {
        bool full = g.Full;
        float side = full ? Math.Min(62f, a.W * 0.235f) : Math.Min(47f, a.W * 0.29f);
        float footH = full || Tall(a) ? 21f : 0f;
        GlassRect body = new GlassRect(a.X, a.Y, a.W, a.H - (footH > 0f ? footH + GlassRules.Gap : 0f));
        left = body.Left(side);
        right = new GlassRect(body.Right - side, body.Y, side, body.H);
        GlassRect mid = new GlassRect(left.Right + GlassRules.Gap, body.Y, body.W - 2f * (side + GlassRules.Gap), body.H);
        heading = mid.Top(full ? 14f : 12f);
        horizon = mid.AfterTop(heading.H);
        foot = new GlassRect(a.X, a.Bottom - footH, a.W, footH);
    }

    /// <summary>Not wide enough for the full page, but with height to spare: the row at the foot fits.</summary>
    private static bool Tall(GlassRect a) => a.W >= 145f && a.H >= 118f;

    /// <summary>A screen of a hand's width: the horizon above, the figures under it.</summary>
    private static bool Tiny(GlassRect a) => a.W < 125f;

    private static GlassRect TinyHorizon(GlassRect a) => a.Top(a.H - 3f * 12f - 2f * 1.6f - GlassRules.Gap);

    public override void Draw(GlassPainter g, GlassData d, GlassRect area)
    {
        if (area.W < 100f)
        {
            // Too small for a horizon one could fly by: figures only, as many as fit.
            int columns = area.W >= 80f ? 2 : 1, rows = Math.Max(1, Math.Min(columns == 2 ? 3 : 4, (int)((area.H + 1.6f) / 10.6f)));
            for (int i = 0; i < rows * columns; i++)
            {
                GlassRect r = area.Row(i / columns, rows, 1.6f).Column(i % columns, columns, 1.6f);
                g.Fill(r, GlassInk.Card);
                r = new GlassRect(r.X + 2f, r.Y, r.W - 4f, r.H);
                if (i == 0) GlassParts.Line(g, r, "SPD", d.SpeedShown, 0, GlassInk.Data);
                else if (i == 1) GlassParts.Line(g, r, "ALT", d.AltitudeShown, 0, GlassInk.Data);
                else if (i == 2) GlassParts.Line(g, r, "HDG", Math.Floor(((d.Heading % 360f) + 360.5f) % 360f), 0, GlassInk.Data, -1f, false, 3);
                else if (i == 3) GlassParts.Line(g, r, "G", d.Load, 1, LoadInk(d));
                else if (i == 4) GlassParts.Line(g, r, "AGL", d.HeightShown, 0, GlassInk.Data);
                else GlassParts.Line(g, r, "CLB", d.ClimbShown, 0, GlassInk.Data, -1f, true);
            }
            return;
        }
        if (Tiny(area))
        {
            GlassRect rows = TinyHorizon(area).H < 30f ? area : area.AfterTop(TinyHorizon(area).H);
            Pair(g, rows.Row(0, 3, 1.6f), "SPD", d.SpeedShown, "ALT", d.AltitudeShown, 0, false);
            Pair(g, rows.Row(1, 3, 1.6f), "HDG", Math.Floor(((d.Heading % 360f) + 360.5f) % 360f), "AGL", d.HeightShown, 3, false);
            Pair(g, rows.Row(2, 3, 1.6f), "G", d.Load, "CLB", d.ClimbShown, 0, true);
            return;
        }
        Layout(g, area, out GlassRect left, out GlassRect right, out GlassRect horizon, out GlassRect heading, out GlassRect foot);
        bool full = g.Full;

        // Left: how fast
        if (full)
        {
            GlassParts.Value(g, left.Top(left.H * 0.4f), "SPEED", d.SpeedShown, 0, d.SpeedUnit, GlassInk.Data, GlassRules.Huge);
            GlassRect rest = left.AfterTop(left.H * 0.4f);
            g.Fill(rest, GlassInk.Card);
            rest = rest.Inset(GlassRules.Pad);
            GlassParts.Line(g, rest.Row(0, 3, 0f), "MACH", d.Mach, 2, GlassInk.Data);
            GlassParts.Line(g, rest.Row(1, 3, 0f), "AOA", d.Alpha, 1, GlassInk.Data);
            GlassParts.Line(g, rest.Row(2, 3, 0f), "THR", d.Throttle * 100f, 0, GlassInk.Data, d.Throttle);
        }
        else
        {
            GlassParts.Value(g, left.Row(0, 3), "SPD", d.SpeedShown, 0, d.SpeedUnit);
            GlassParts.Value(g, left.Row(1, 3), "MACH", d.Mach, 2, null);
            GlassParts.Value(g, left.Row(2, 3), "G", d.Load, 1, null, LoadInk(d));
        }

        // Right: how high
        GlassInk low = d.Gear != GlassGear.Down && d.Gear != GlassGear.None && d.Height < 60f && d.Climb < -3f ? GlassInk.Caution : GlassInk.Data;
        if (full)
        {
            GlassParts.Value(g, right.Top(right.H * 0.4f), "ALTITUDE", d.AltitudeShown, 0, d.LengthUnit, GlassInk.Data, GlassRules.Huge);
            GlassRect rest = right.AfterTop(right.H * 0.4f);
            g.Fill(rest, GlassInk.Card);
            rest = rest.Inset(GlassRules.Pad);
            GlassParts.Line(g, rest.Row(0, 3, 0f), "AGL", d.HeightShown, 0, low);
            GlassParts.Line(g, rest.Row(1, 3, 0f), "CLB", d.ClimbShown, 0, GlassInk.Data, -1f, true);
            GlassParts.Line(g, rest.Row(2, 3, 0f), "G", d.Load, 1, LoadInk(d), Math.Abs(d.Load) / Math.Max(1f, d.LoadLimit));
        }
        else
        {
            GlassParts.Value(g, right.Row(0, 3), "ALT", d.AltitudeShown, 0, d.LengthUnit);
            GlassParts.Value(g, right.Row(1, 3), "AGL", d.HeightShown, 0, d.LengthUnit, low);
            GlassParts.Value(g, right.Row(2, 3), "CLB", d.ClimbShown, 0, d.ClimbUnit, GlassInk.Data, GlassRules.Large, true);
        }

        g.Fill(heading, GlassInk.Card);
        float boxW = g.Measure("000", GlassRules.Large, GlassFace.Number) + 5f;
        g.Number(heading.MidX, heading.MidY, Math.Floor(((d.Heading % 360f) + 360.5f) % 360f), 0, GlassRules.Large, GlassInk.Data, GlassAlign.Centre, false, 3);
        // Cardinal points stand still beside the box; the strip itself moves in DrawLive.
        g.Line(heading.MidX - boxW * 0.5f, heading.Y + 1f, heading.MidX - boxW * 0.5f, heading.Bottom - 1f, GlassInk.Line);
        g.Line(heading.MidX + boxW * 0.5f, heading.Y + 1f, heading.MidX + boxW * 0.5f, heading.Bottom - 1f, GlassInk.Line);

        if (!full && !Tall(area)) return;
        int cells = full ? 4 : 3; // without the countermeasures on a narrow page
        GlassParts.State(g, foot.Column(0, cells), "GEAR", GearWord(d.Gear), GearInk(d.Gear));
        GlassInk fuelInk = GlassParts.FuelInk(d.Fuel);
        GlassRect fuel = foot.Column(1, cells);
        GlassParts.Value(g, fuel, "FUEL", d.Fuel * 100f, 0, "%", fuelInk, 7.5f);
        GlassParts.Bar(g, new GlassRect(fuel.X, fuel.Bottom - 1.6f, fuel.W, 1.6f), d.Fuel, fuelInk);
        string weapon = null;
        int left1 = 0;
        for (int i = 0; i < d.StoreCount; i++) if (d.Stores[i].Selected) { weapon = d.Stores[i].Name; left1 = d.Stores[i].Count; }
        GlassRect arms = foot.Column(2, cells);
        g.Fill(arms, GlassInk.Card);
        g.Text(arms.X + GlassRules.Pad, arms.Y + 5f, "WEAPON", GlassRules.Small, GlassInk.Label);
        if (weapon != null) g.Number(arms.Right - GlassRules.Pad, arms.Y + 5f, left1, 0, GlassRules.Value, left1 > 0 ? GlassInk.Data : GlassInk.Off);
        g.Text(arms.Right - GlassRules.Pad, arms.Y + 14.2f, weapon ?? "NONE", GlassRules.Value, weapon != null ? GlassInk.Info : GlassInk.Off, GlassAlign.Right, arms.W - 2f * GlassRules.Pad);
        if (!full) return;
        GlassRect flares = foot.Column(3, 4);
        g.Fill(flares, GlassInk.Card);
        g.Text(flares.X + GlassRules.Pad, flares.Y + 5f, "DEFENCE", GlassRules.Small, GlassInk.Label);
        if (d.CountermeasureCount >= 0)
            g.Number(flares.Right - GlassRules.Pad, flares.Y + 5f, d.CountermeasureCount, 0, GlassRules.Value, d.CountermeasureCount > 0 ? GlassInk.Data : GlassInk.Warning);
        g.Text(flares.Right - GlassRules.Pad, flares.Y + 14.2f, d.Countermeasure ?? "NONE", GlassRules.Value, d.Countermeasure != null ? GlassInk.Data : GlassInk.Off, GlassAlign.Right, flares.W - 2f * GlassRules.Pad);
    }

    private static void Pair(GlassPainter g, GlassRect r, string a, double va, string b, double vb, int pad, bool load)
    {
        GlassRect x = r.Column(0, 2, 1.6f), y = r.Column(1, 2, 1.6f);
        g.Fill(x, GlassInk.Card);
        g.Fill(y, GlassInk.Card);
        g.Text(x.X + 1.6f, x.MidY, a, GlassRules.Small, GlassInk.Label);
        g.Number(x.Right - 1.6f, x.MidY, va, load ? 1 : 0, GlassRules.Value, GlassInk.Data, GlassAlign.Right, false, pad, null, x.W - 5f - g.Measure(a, GlassRules.Small));
        g.Text(y.X + 1.6f, y.MidY, b, GlassRules.Small, GlassInk.Label);
        g.Number(y.Right - 1.6f, y.MidY, vb, 0, GlassRules.Value, GlassInk.Data, GlassAlign.Right, load, 0, null, y.W - 5f - g.Measure(b, GlassRules.Small));
    }

    public override void DrawLive(GlassPainter g, GlassData d, GlassRect area)
    {
        if (area.W < 100f) return;
        if (Tiny(area)) { if (TinyHorizon(area).H >= 30f) Horizon(g, d, TinyHorizon(area)); return; }
        Layout(g, area, out _, out _, out GlassRect r, out GlassRect heading, out _);
        Horizon(g, d, r);
        Compass(g, d, heading);
    }

    private static void Horizon(GlassPainter g, GlassData d, GlassRect r)
    {
        float roll = d.Roll * (float)Math.PI / 180f, cos = (float)Math.Cos(roll), sin = (float)Math.Sin(roll);
        float cx = r.MidX, cy = r.MidY;
        // Along the horizon (ax, ay) and up to the sky (ux, uy), on a page whose y runs down.
        float ax = cos, ay = -sin, ux = -sin, uy = -cos;
        float hx = cx - ux * d.Pitch * PerDegree, hy = cy - uy * d.Pitch * PerDegree;

        g.Quad(r.X, r.Y, r.Right, r.Y, r.Right, r.Bottom, r.X, r.Bottom, Sky);
        HalfPlane(g, r, hx, hy, -ux, -uy, Earth);
        g.Clip(r);
        float reach = r.W + r.H;
        g.Line(hx - ax * reach, hy - ay * reach, hx + ax * reach, hy + ay * reach, GlassInk.Data, GlassRules.Line);

        float scale = Math.Min(1f, r.W / 120f), arc = Math.Min(r.H, r.W) * 0.5f - 3.5f;
        int near = (int)Math.Round(d.Pitch / 10f);
        for (int i = near - 4; i <= near + 4; i++)
        {
            int deg = i * 10;
            float off = (deg - d.Pitch) * PerDegree;
            // Stays clear of the bank scale.
            if (deg == 0 || deg > 90 || deg < -90 || Math.Abs(off) > arc - 13f) continue;
            float mx = cx + ux * off, my = cy + uy * off, half = 20f * scale, gap = 7f * scale;
            for (int s = -1; s <= 1; s += 2)
            {
                float x0 = mx + ax * gap * s, y0 = my + ay * gap * s, x1 = mx + ax * half * s, y1 = my + ay * half * s;
                if (deg > 0) g.Line(x0, y0, x1, y1, GlassInk.Data, GlassRules.Line, 0.85f);
                else g.Dashed(x0, y0, x1, y1, GlassInk.Data, GlassRules.Line, 3f, 2f, 0.85f);
                // Feet point to the horizon.
                float foot = deg > 0 ? -2.6f : 2.6f;
                g.Line(x1, y1, x1 + ux * foot, y1 + uy * foot, GlassInk.Data, GlassRules.Line, 0.85f);
            }
            float fx = mx + ax * (half + 2.4f), fy = my + ay * (half + 2.4f);
            bool onSymbol = Math.Abs(fy - cy) < 7f && fx < cx + 29f * scale; // the aircraft's own sign goes first
            if (scale > 0.7f && !onSymbol) Figure(g, fx, fy, Math.Abs(i), ax, ay, ux, uy);
        }

        // Bank scale
        for (int k = 0; k < Banks.Length; k++)
        {
            double t = Banks[k] * Math.PI / 180.0;
            float sx = (float)Math.Sin(t), sy = -(float)Math.Cos(t), len = Banks[k] % 30 == 0 ? 3.4f : 2f;
            g.Line(cx + sx * arc, cy + sy * arc, cx + sx * (arc - len), cy + sy * (arc - len), GlassInk.Data, Banks[k] == 0 ? GlassRules.Bold : GlassRules.Thin, 0.9f);
        }
        float px = cx + ux * (arc - 4f), py = cy + uy * (arc - 4f);
        g.Triangle(px, py, px - ux * 4.4f + ax * 2.4f, py - uy * 4.4f + ay * 2.4f, px - ux * 4.4f - ax * 2.4f, py - uy * 4.4f - ay * 2.4f,
            Math.Abs(d.Roll) > 60f ? GlassInk.Caution : GlassInk.Data);

        // Where the aircraft really goes
        if (d.PathValid)
        {
            float vx = cx + d.PathRight * PerDegree, vy = cy - d.PathUp * PerDegree;
            if (vx > r.X + 8f && vx < r.Right - 8f && vy > r.Y + 6f && vy < r.Bottom - 6f)
            {
                g.Ring(vx, vy, 2.6f, GlassInk.Normal, GlassRules.Line);
                g.Line(vx - 7f, vy, vx - 2.6f, vy, GlassInk.Normal, GlassRules.Line);
                g.Line(vx + 2.6f, vy, vx + 7f, vy, GlassInk.Normal, GlassRules.Line);
                g.Line(vx, vy - 5.4f, vx, vy - 2.6f, GlassInk.Normal, GlassRules.Line);
            }
        }

        // The aircraft
        g.Line(cx - 27f * scale, cy, cx - 11f * scale, cy, GlassInk.Caution, 1.9f);
        g.Line(cx + 11f * scale, cy, cx + 27f * scale, cy, GlassInk.Caution, 1.9f);
        g.Line(cx - 11f * scale, cy - 0.95f, cx - 11f * scale, cy + 4f, GlassInk.Caution, 1.9f);
        g.Line(cx + 11f * scale, cy - 0.95f, cx + 11f * scale, cy + 4f, GlassInk.Caution, 1.9f);
        g.Fill(cx - 1.1f, cy - 1.1f, 2.2f, 2.2f, GlassInk.Caution);
        g.NoClip();
    }

    // Tens of degrees and a nought, in strokes: letters stand still, these turn with the horizon. Bits: top, upper right, lower right, foot, lower left, upper left, middle.
    private static readonly byte[] Strokes = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };

    private static void Figure(GlassPainter g, float x, float y, int tens, float ax, float ay, float ux, float uy)
    {
        const float w = 2.6f, h = 2.3f;
        for (int digit = 0; digit < 2; digit++)
        {
            int bits = Strokes[digit == 0 ? tens : 0];
            float o = digit * (w + 1.5f);
            for (int k = 0; k < 7; k++)
            {
                if ((bits >> k & 1) == 0) continue;
                float x0 = o + (k == 1 || k == 2 ? w : 0f), x1 = o + (k == 4 || k == 5 ? 0f : w);
                float y0 = k == 0 || k == 1 || k == 5 ? h : k == 3 || k == 2 || k == 4 ? -h : 0f, y1 = k == 0 ? h : k == 3 ? -h : 0f;
                g.Line(x + ax * x0 + ux * y0, y + ay * x0 + uy * y0, x + ax * x1 + ux * y1, y + ay * x1 + uy * y1, GlassInk.Data, GlassRules.Thin, 0.95f);
            }
        }
    }

    private static readonly int[] Banks = { -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60 };
    internal static readonly Rgba Sky = GlassRules.Rgb(0x123A55), Earth = GlassRules.Rgb(0x3B2C1D);

    private static void Compass(GlassPainter g, GlassData d, GlassRect r)
    {
        float box = g.Measure("000", GlassRules.Large, GlassFace.Number) * 0.5f + 4.5f;
        const float per = 1.15f;
        float half = r.W * 0.5f - 2f;
        int first = (int)Math.Ceiling((d.Heading - half / per) / 5f) * 5;
        for (int deg = first; deg <= d.Heading + half / per; deg += 5)
        {
            float x = r.MidX + (deg - d.Heading) * per;
            if (Math.Abs(x - r.MidX) < box) continue;
            int at = ((deg % 360) + 360) % 360;
            bool ten = at % 10 == 0;
            g.Line(x, r.Bottom - 1f, x, r.Bottom - (ten ? 5f : 3f), GlassInk.Label, GlassRules.Thin);
            // Letters must not move with the frame, so the cardinal points are signs: north full, the others hollow.
            if (at == 0) g.Triangle(x, r.Y + 1.6f, x - 2.6f, r.Y + 6.4f, x + 2.6f, r.Y + 6.4f, GlassInk.Data);
            else if (at % 90 == 0) { g.Line(x, r.Y + 1.8f, x - 2.4f, r.Y + 6.2f, GlassInk.Data); g.Line(x, r.Y + 1.8f, x + 2.4f, r.Y + 6.2f, GlassInk.Data); g.Line(x - 2.4f, r.Y + 6.2f, x + 2.4f, r.Y + 6.2f, GlassInk.Data); }
        }
    }

    /// <summary>Fills the part of a box that lies on one side of a line through (px, py) with the inward normal (nx, ny).</summary>
    private static void HalfPlane(GlassPainter g, GlassRect r, float px, float py, float nx, float ny, Rgba colour)
    {
        Span<float> xs = stackalloc float[8], ys = stackalloc float[8];
        Span<float> bx = stackalloc float[4] { r.X, r.Right, r.Right, r.X }, by = stackalloc float[4] { r.Y, r.Y, r.Bottom, r.Bottom };
        int n = 0;
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) & 3;
            float a = (bx[i] - px) * nx + (by[i] - py) * ny, b = (bx[j] - px) * nx + (by[j] - py) * ny;
            if (a >= 0f) { xs[n] = bx[i]; ys[n++] = by[i]; }
            if (a >= 0f != b >= 0f) { float t = a / (a - b); xs[n] = bx[i] + (bx[j] - bx[i]) * t; ys[n++] = by[i] + (by[j] - by[i]) * t; }
        }
        for (int i = 1; i + 1 < n; i++) g.Quad(xs[0], ys[0], xs[i], ys[i], xs[i + 1], ys[i + 1], xs[i + 1], ys[i + 1], colour);
    }

    internal static GlassInk LoadInk(GlassData d) =>
        d.Load > d.LoadLimit ? GlassInk.Warning : d.Load > d.LoadLimit * 0.9f ? GlassInk.Caution : GlassInk.Data;

    internal static string GearWord(GlassGear gear) => gear == GlassGear.Down ? "DOWN" : gear == GlassGear.Up ? "UP" : gear == GlassGear.None ? "NONE" : "MOVING";
    internal static GlassInk GearInk(GlassGear gear) => gear == GlassGear.Down ? GlassInk.Normal : gear == GlassGear.Moving ? GlassInk.Caution : GlassInk.Data;
}

/// <summary>Every engine with its speed and thrust, and the fuel.</summary>
internal sealed class GlassEnginePage : GlassPage
{
    public override string Code => "ENG";
    public override string Title => "ENGINES";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        if (a.W < 105f) { Small(g, d, a); return; }
        float fuelW = Math.Min(64f, Math.Max(a.H >= 96f ? 44f : 40f, a.W * 0.27f)); // a tall one also holds the word of the gear
        GlassRect engines = new GlassRect(a.X, a.Y, a.W - fuelW - GlassRules.Gap, a.H);
        int n = d.EngineCount;
        if (n == 0) g.Text(engines.MidX, engines.MidY, "NO ENGINE DATA", GlassRules.Text, GlassInk.Off, GlassAlign.Centre, engines.W - 4f);
        bool dials = n > 0 && n <= 4 && engines.Column(0, n).W >= 48f && a.H >= 84f;
        int perRow = n > 4 && engines.W < n * 24f ? (n + 1) / 2 : Math.Max(1, n), rows = (n + perRow - 1) / perRow;
        for (int i = 0; i < n; i++)
        {
            GlassEngine e = d.Engines[i];
            GlassRect r = engines.Row(i / perRow, rows).Column(i % perRow, perRow);
            GlassLevel level = e.Failed ? GlassLevel.Warning : GlassLevel.None;
            g.Fill(r, GlassInk.Card);
            if (e.Failed) g.Box(r.X, r.Y, r.W, r.H, GlassInk.Warning, GlassRules.Line);
            if (r.W < 26f) g.Number(r.MidX, r.Y + 5.5f, i + 1, 0, GlassRules.Text, GlassInk.Label, GlassAlign.Centre);
            else g.Text(r.X + GlassRules.Pad, r.Y + 5.5f, Names[i], GlassRules.Text, GlassInk.Label);
            GlassInk ink = GlassRules.Ink(level, GlassInk.Accent);
            if (r.H < 46f)
            {
                g.Number(r.MidX, r.Y + 11f + (r.H - 16f) * 0.5f, e.Thrust * 100f, 0, GlassRules.Value, e.Failed ? GlassInk.Warning : GlassInk.Data, GlassAlign.Centre, false, 0, null, r.W - 2f);
                GlassParts.Bar(g, new GlassRect(r.X + 2f, r.Bottom - 4f, r.W - 4f, 2.2f), e.Thrust, ink);
            }
            else if (dials)
            {
                float radius = Math.Min((r.W - 12f) * 0.5f, (r.H - 38f) * 0.5f);
                float cy = r.Y + 13f + radius + Math.Max(0f, (r.H - 30f - 2f * radius) * 0.4f);
                GlassParts.Dial(g, r.MidX, cy, radius, e.Thrust, e.Thrust * 100f, 0, ink);
                g.Text(r.MidX, cy + Math.Max(8f, radius * 0.58f), radius > 17f ? "OUTPUT %" : "%", GlassRules.Small, GlassInk.Label, GlassAlign.Centre, radius * 1.7f);
                float y = r.Bottom - 9.5f;
                g.Text(r.X + GlassRules.Pad, y, "RPM", GlassRules.Small, GlassInk.Label);
                g.Number(r.Right - GlassRules.Pad, y, e.Rpm * 100f, 0, GlassRules.Value, e.Failed ? GlassInk.Warning : GlassInk.Data, GlassAlign.Right, false, 0, "%", r.W - 8f - g.Measure("RPM", GlassRules.Small));
                GlassParts.Bar(g, new GlassRect(r.X + GlassRules.Pad, r.Bottom - 4.4f, r.W - 6f, 1.8f), e.Rpm, e.Failed ? GlassInk.Warning : GlassInk.Data);
            }
            else
            {
                float barTop = r.Y + 11f, barH = r.H - 11f - 18f;
                float wide = Math.Min(13f, r.W * 0.3f), thin = Math.Max(2.4f, wide * 0.3f), x0 = r.MidX - (wide + 1.6f + thin) * 0.5f;
                GlassParts.Bar(g, new GlassRect(x0, barTop, wide, barH), e.Thrust, ink);
                GlassParts.Bar(g, new GlassRect(x0 + wide + 1.6f, barTop, thin, barH), e.Rpm, e.Failed ? GlassInk.Warning : GlassInk.Data);
                g.Number(r.MidX, r.Bottom - 11.5f, e.Thrust * 100f, 0, GlassRules.Value, e.Failed ? GlassInk.Warning : GlassInk.Data, GlassAlign.Centre, false, 0, null, r.W - 2f);
                g.Number(r.MidX, r.Bottom - 4.4f, e.Rpm * 100f, 0, GlassRules.Small, GlassInk.Label, GlassAlign.Centre, false, 0, null, r.W - 2f);
            }
        }

        // Fuel and command
        GlassRect f = new GlassRect(a.Right - fuelW, a.Y, fuelW, a.H);
        bool tall = f.H >= 96f;
        GlassRect tank = tall ? new GlassRect(f.X, f.Y, f.W, f.H - 2f * (17f + GlassRules.Gap)) : f;
        GlassInk fi = GlassParts.FuelInk(d.Fuel);
        g.Fill(tank, GlassInk.Card);
        g.Text(tank.X + GlassRules.Pad, tank.Y + 5.5f, "FUEL", GlassRules.Text, GlassInk.Label);
        var level2 = new GlassRect(tank.X + GlassRules.Pad, tank.Y + 11f, 8f, tank.H - 14f);
        GlassParts.Bar(g, level2, d.Fuel, fi == GlassInk.Data ? GlassInk.Accent : fi);
        for (int q = 1; q < 4; q++) g.Fill(level2.Right + 0.8f, level2.Bottom - level2.H * q / 4f - 0.3f, q == 2 ? 3.6f : 2.2f, 0.6f, GlassInk.Label);
        float cx = tank.Right - GlassRules.Pad, room = tank.Right - level2.Right - 5f - GlassRules.Pad;
        bool low = tank.H < 48f; // no room for the word
        g.Number(cx, low ? tank.Y + tank.H * 0.5f + 1f : tank.Y + 20f, d.Fuel * 100f, 0, low ? GlassRules.Value : GlassRules.Large, fi, GlassAlign.Right, false, 0, "%", room);
        if (!low) g.Text(cx, tank.Y + 33f, "LASTS", GlassRules.Small, GlassInk.Label, GlassAlign.Right, room);
        g.Clock(cx, low ? tank.Bottom - 5f : tank.Y + 41f, d.Endurance, GlassRules.Text, GlassInk.Data, GlassAlign.Right, d.Endurance >= 6000f && room > g.Measure("00:00:00", GlassRules.Text, GlassFace.Number));
        if (!tall) return;
        GlassRect throttle = new GlassRect(f.X, tank.Bottom + GlassRules.Gap, f.W, 17f);
        GlassParts.Value(g, throttle, f.W < 50f ? "THR" : "THROTTLE", d.Throttle * 100f, 0, "%", GlassInk.Info, GlassRules.Value);
        GlassParts.State(g, new GlassRect(f.X, throttle.Bottom + GlassRules.Gap, f.W, 17f), "GEAR", GlassFlightPage.GearWord(d.Gear), GlassFlightPage.GearInk(d.Gear));
    }

    /// <summary>A screen of a hand's width: the engines side by side, the fuel in one line under them.</summary>
    private static void Small(GlassPainter g, GlassData d, GlassRect a)
    {
        const float foot = 10f;
        var engines = new GlassRect(a.X, a.Y, a.W, a.H - foot - 1.6f);
        int n = Math.Max(1, d.EngineCount), perRow = engines.W < n * 18f ? (n + 1) / 2 : n, rows = (n + perRow - 1) / perRow;
        if (d.EngineCount == 0) g.Text(engines.MidX, engines.MidY, "NO DATA", GlassRules.Small, GlassInk.Off, GlassAlign.Centre);
        for (int i = 0; i < d.EngineCount; i++)
        {
            GlassEngine e = d.Engines[i];
            GlassRect r = engines.Row(i / perRow, rows, 1.6f).Column(i % perRow, perRow, 1.6f);
            GlassInk ink = e.Failed ? GlassInk.Warning : GlassInk.Data;
            g.Fill(r, GlassInk.Card);
            if (e.Failed) g.Box(r.X, r.Y, r.W, r.H, GlassInk.Warning, GlassRules.Line);
            bool line = r.H < 22f;
            g.Number(r.X + 2f, line ? r.MidY - 1f : r.Y + 5f, i + 1, 0, GlassRules.Small, GlassInk.Label, GlassAlign.Left);
            if (line) g.Number(r.Right - 2f, r.MidY - 1f, e.Thrust * 100f, 0, GlassRules.Text, ink, GlassAlign.Right, false, 0, null, r.W - 8f);
            else g.Number(r.MidX, r.Y + 8f + (r.H - 13f) * 0.5f, e.Thrust * 100f, 0, GlassRules.Value, ink, GlassAlign.Centre, false, 0, null, r.W - 2f);
            GlassParts.Bar(g, new GlassRect(r.X + 2f, r.Bottom - 3f, r.W - 4f, 1.6f), e.Thrust, e.Failed ? GlassInk.Warning : GlassInk.Accent);
        }
        var fuel = new GlassRect(a.X, a.Bottom - foot, a.W, foot);
        g.Fill(fuel, GlassInk.Card);
        g.Text(fuel.X + 2f, fuel.MidY, "FUEL", GlassRules.Small, GlassInk.Label);
        bool time = a.W >= 80f;
        g.Number(time ? fuel.X + 44f : fuel.Right - 2f, fuel.MidY, d.Fuel * 100f, 0, GlassRules.Value, GlassParts.FuelInk(d.Fuel), GlassAlign.Right, false, 0, "%");
        if (time) g.Clock(fuel.Right - 2f, fuel.MidY, d.Endurance, GlassRules.Text, GlassInk.Data, GlassAlign.Right, false);
    }

    private static readonly string[] Names = { "ENG 1", "ENG 2", "ENG 3", "ENG 4", "ENG 5", "ENG 6", "ENG 7", "ENG 8" };
}

/// <summary>What the aircraft carries, station by station.</summary>
internal sealed class GlassStoresPage : GlassPage
{
    public override string Code => "STO";
    public override string Title => "STORES";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool picture = a.W >= 175f && a.H >= 58f;
        GlassRect list = picture ? a.AfterLeft(a.W * 0.36f) : a;
        // A low screen has room for the list or for the countermeasures: the list wins.
        float footH = a.H < 58f ? 0f : 13f;
        GlassRect rows = new GlassRect(list.X, list.Y, list.W, list.H - (footH > 0f ? footH + GlassRules.Gap : 0f));
        g.Fill(rows, GlassInk.Card);
        int n = d.StoreCount;
        float rowH = Math.Min(14f, Math.Max(9f, (rows.H - 4f) / Math.Max(1, n)));
        int fit = Math.Min(n, (int)((rows.H - 3f) / rowH));
        if (fit < n && rows.H > 40f) fit = Math.Min(n, (int)((rows.H - 10f) / rowH)); // room for the count of those left out
        if (n == 0) g.Text(rows.MidX, rows.MidY, "NOTHING LOADED", GlassRules.Text, GlassInk.Off, GlassAlign.Centre);
        // Keep the selected station on the page when there are more than fit.
        int first = 0;
        for (int i = 0; i < n; i++) if (d.Stores[i].Selected && i >= fit) first = i - fit + 1;
        for (int k = 0; k < fit; k++)
        {
            GlassStore s = d.Stores[first + k];
            var r = new GlassRect(rows.X, rows.Y + 2f + k * rowH, rows.W, rowH);
            GlassInk ink = s.Count <= 0 && s.Full > 0 ? GlassInk.Off : s.Selected ? GlassInk.Info : GlassInk.Data;
            if (s.Selected) { g.Fill(r, GlassInk.Info, 0.14f); g.Fill(r.X, r.Y, 1.4f, r.H, GlassInk.Info); }
            else if (k > 0) g.Line(r.X + 3f, r.Y, r.Right - 3f, r.Y, GlassInk.Line, GlassRules.Hair);
            bool narrow = rows.W < 100f; // names only, no station numbers
            float name = narrow ? 3f : 13f;
            if (!narrow) g.Number(r.X + 9.5f, r.MidY, first + k + 1, 0, GlassRules.Small, GlassInk.Label);
            bool brief = rows.W < 140f; // the count alone
            float numbers = g.Measure(brief ? "000" : "000/000", GlassRules.Text, GlassFace.Number);
            float pips = rows.W > 150f ? 38f : 0f;
            float nameRoom = r.W - name - numbers - pips - (narrow ? 4f : 7f);
            g.Text(r.X + name, r.MidY, s.Name, g.Measure(s.Name, GlassRules.Text) > nameRoom ? GlassRules.Small : GlassRules.Text, ink, GlassAlign.Left, nameRoom);
            float right = r.Right - GlassRules.Pad;
            if (s.Full > 0 && brief) g.Number(right, r.MidY, s.Count, 0, GlassRules.Text, ink);
            else if (s.Full > 0)
            {
                float fullW = g.Measure("/000", GlassRules.Text, GlassFace.Number);
                g.Number(right, r.MidY, s.Full, 0, GlassRules.Small, GlassInk.Label);
                g.Number(right - fullW, r.MidY, s.Count, 0, GlassRules.Text, ink);
                g.Line(right - fullW + 1.4f, r.MidY + 2f, right - fullW + 3f, r.MidY - 2f, GlassInk.Label, GlassRules.Hair);
                if (pips > 0f)
                {
                    float x0 = right - numbers - 3f - 34f;
                    if (s.Full <= 8)
                        for (int p = 0; p < s.Full; p++) g.Fill(x0 + p * 34f / 8f, r.MidY - 2f, 3f, 4f, p < s.Count ? ink : GlassInk.Line);
                    else GlassParts.Bar(g, new GlassRect(x0, r.MidY - 1.2f, 33f, 2.4f), s.Count / (float)s.Full, ink);
                }
            }
        }
        if (n > fit && rows.H > 40f) g.Number(rows.Right - 3f, rows.Bottom - 4f, n - fit, 0, GlassRules.Small, GlassInk.Label, GlassAlign.Right, true);

        if (footH <= 0f) return;
        GlassRect foot = new GlassRect(list.X, list.Bottom - footH, list.W, footH);
        g.Fill(foot, GlassInk.Card);
        bool named = foot.W > 122f;
        if (named) g.Text(foot.X + GlassRules.Pad, foot.MidY, "DEFENCE", GlassRules.Small, GlassInk.Label);
        float cw = g.Measure("0000", GlassRules.Value, GlassFace.Number);
        if (d.CountermeasureCount >= 0) g.Number(foot.Right - GlassRules.Pad, foot.MidY, d.CountermeasureCount, 0, GlassRules.Value, d.CountermeasureCount > 0 ? GlassInk.Data : GlassInk.Warning);
        g.Text(foot.Right - GlassRules.Pad - cw - 3f, foot.MidY, d.Countermeasure ?? "NONE", GlassRules.Text, d.Countermeasure != null ? GlassInk.Data : GlassInk.Off,
            GlassAlign.Right, foot.W - cw - (named ? 34f : 9f));

        if (!picture) return;
        GlassRect p2 = a.Left(a.W * 0.36f);
        g.Fill(p2, GlassInk.Card);
        float rad = Math.Min(p2.W, p2.H) * 0.5f - 4f, cy = p2.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, p2.MidX, cy, rad, GlassInk.Label, GlassRules.Thin);
        // Every store where it hangs, the selected ones last and larger.
        for (int turn = 0; turn < 2; turn++)
            for (int i = 0; i < d.MarkCount; i++)
            {
                GlassStorePlace m = d.Marks[i];
                bool selected = d.Stores[m.Store].Selected, empty = d.Stores[m.Store].Count <= 0 && d.Stores[m.Store].Full > 0;
                if (selected != (turn == 1)) continue;
                float x = p2.MidX + m.X * rad, y = cy - m.Y * rad, half = selected ? 1.5f : 1.1f, len = selected ? 4f : 3f;
                g.Fill(x - half, y - len, 2f * half, 2f * len, empty ? GlassInk.Off : selected ? GlassInk.Info : GlassInk.Data);
            }
    }
}

/// <summary>The aircraft's own outline with its damage, and its systems in words and numbers.</summary>
internal sealed class GlassSystemsPage : GlassPage
{
    public override string Code => "SYS";
    public override string Title => "SYSTEMS";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool wide = a.W > a.H * 1.15f;
        GlassRect body, rows;
        if (a.W < 100f) { body = default; rows = a; }
        else if (wide) { float w = Math.Min(a.H, a.W * (a.W < 175f ? 0.4f : 0.52f)); body = a.Left(w); rows = a.AfterLeft(w); }
        else { float h = a.H * (a.H < 130f ? 0.34f : 0.5f); body = a.Top(h); rows = a.AfterTop(h); }

        if (body.W > 0f) Body(g, d, body);
        Rows(g, d, rows);
    }

    private static void Body(GlassPainter g, GlassData d, GlassRect body)
    {
        g.Fill(body, GlassInk.Card);
        // The words have their own strip, whatever the state, so that the outline never moves.
        const float strip = 11f;
        float r = Math.Min(body.W, body.H - strip) * 0.5f - 4f, cy = body.Y + (body.H - strip) * 0.5f;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, body.MidX, cy, r, GlassInk.Accent, GlassRules.Thin);
        GlassParts.Threats(g, d, body.MidX, cy, r + 3f);
        int hurt = 0, worst = -1;
        for (int i = 0; i < d.PartCount; i++)
        {
            GlassPart p = d.Parts[i];
            if (p.Health > 0.75f && !p.Lost) continue;
            hurt++;
            if (worst < 0 || p.Lost && !d.Parts[worst].Lost || p.Lost == d.Parts[worst].Lost && p.Health < d.Parts[worst].Health) worst = i;
            float x = body.MidX + p.X * r, y = cy - p.Y * r;
            GlassInk ink = p.Lost || p.Health < 0.35f ? GlassInk.Warning : GlassInk.Caution;
            if (p.Lost) { g.Line(x - 3f, y - 3f, x + 3f, y + 3f, ink, GlassRules.Bold); g.Line(x - 3f, y + 3f, x + 3f, y - 3f, ink, GlassRules.Bold); }
            else { g.Diamond(x, y, 3.6f, GlassInk.Card); g.Diamond(x, y, 2.6f, ink); }
        }
        float foot = body.Bottom - 5f;
        if (hurt == 0) g.Text(body.X + 3f, foot, "INTACT", GlassRules.Small, GlassInk.Normal);
        else
        {
            GlassInk ink = d.Parts[worst].Lost || d.Parts[worst].Health < 0.35f ? GlassInk.Warning : GlassInk.Caution;
            g.Number(body.X + 3f, foot, hurt, 0, GlassRules.Text, ink, GlassAlign.Left, false, 0, "\u00D7");
            g.Text(body.X + 14f, foot, d.Parts[worst].Name, GlassRules.Text, ink, GlassAlign.Left, body.W - (d.Parts[worst].Lost && body.W < 80f ? 16f : 34f));
            if (d.Parts[worst].Lost && body.W < 80f) { }
            else if (d.Parts[worst].Lost) g.Text(body.Right - 3f, foot, "LOST", GlassRules.Text, ink, GlassAlign.Right);
            else g.Number(body.Right - 3f, foot, d.Parts[worst].Health * 100f, 0, GlassRules.Text, ink, GlassAlign.Right, false, 0, "%");
        }

    }

    private static void Rows(GlassPainter g, GlassData d, GlassRect rows)
    {
        g.Fill(rows, GlassInk.Card);
        GlassRect inner = rows.Inset(GlassRules.Pad);
        // Its own systems first, then what every aircraft has.
        int own = d.RowCount, total = own + 3;
        int columns = inner.H / total < 9f && inner.W > 110f ? 2 : 1;
        int perColumn = (total + columns - 1) / columns;
        float h2 = Math.Max(rows.W < 100f && total * 13f > inner.H && rows.W < 64f ? 12.4f : 6.4f, Math.Min(13.5f, inner.H / perColumn)); // what does not fit any more falls off at the end
        for (int i = 0; i < total; i++)
        {
            GlassRect col = inner.Column(i / perColumn, columns, 6f);
            var line = new GlassRect(col.X, col.Y + (i % perColumn) * h2, col.W, h2);
            if (line.Bottom > inner.Bottom + 0.5f) continue;
            GlassRow row;
            if (i < own) row = d.Rows[i];
            else if (i == own) row = new GlassRow { Label = "GEAR", Text = GlassFlightPage.GearWord(d.Gear), Level = d.Gear == GlassGear.Down ? GlassLevel.Normal : d.Gear == GlassGear.Moving ? GlassLevel.Caution : GlassLevel.None, Bar = -1f };
            else if (i == own + 1) row = new GlassRow { Label = "FUEL", Value = d.Fuel * 100f, Unit = "%", Level = d.Fuel < 0.07f ? GlassLevel.Warning : d.Fuel < 0.15f ? GlassLevel.Caution : GlassLevel.None, Bar = h2 >= 10f ? d.Fuel : -1f };
            else row = new GlassRow { Label = "THROTTLE", Value = d.Throttle * 100f, Unit = "%", Bar = h2 >= 10f ? d.Throttle : -1f };
            GlassParts.Row(g, line, row);
        }
    }
}
