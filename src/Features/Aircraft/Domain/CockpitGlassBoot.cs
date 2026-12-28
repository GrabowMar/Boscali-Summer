using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The game's two faction marks as areas; from polygons() in nomodkit-modelling's tools/faction.py, cut into triangles.</summary>
internal static class GlassMark
{
    private readonly struct Piece
    {
        public readonly Rgba Ink;
        public readonly float X0, Y0, X1, Y1, X2, Y2, X3, Y3;
        public Piece(Rgba ink, float[] p)
        {
            Ink = ink;
            X0 = p[0]; Y0 = p[1]; X1 = p[2]; Y1 = p[3]; X2 = p[4]; Y2 = p[5];
            X3 = p.Length > 6 ? p[6] : p[4]; Y3 = p.Length > 6 ? p[7] : p[5];
        }
    }

    private static readonly Piece[] Bdf = Read(BdfAreas), Pala = Read(PalaAreas);

    private static Piece[] Read(string text)
    {
        var list = new List<Piece>();
        foreach (string area in text.Split(';'))
        {
            string[] n = area.Split(' ');
            var p = new float[n.Length - 1];
            for (int i = 0; i < p.Length; i++) p[i] = int.Parse(n[i + 1], CultureInfo.InvariantCulture) / 1000f;
            // The colours of the marks, lifted from paint to light: on black glass the painted black would vanish.
            int rgb = n[0] switch { "w" => 0xE4E6E0, "g" => 0x5F9A38, "n" => 0x2C62B4, "c" => 0xC4353A, _ => 0x26333B };
            list.Add(new Piece(GlassRules.Rgb(rgb), p));
        }
        return list.ToArray();
    }

    /// <summary>done from 0 to 1 builds the mark area by area.</summary>
    public static void Draw(GlassPainter g, byte faction, float cx, float cy, float r, float done, float alpha)
    {
        if (faction > 1)
        {
            g.Ring(cx, cy, r * 0.8f, GlassInk.Data, r * 0.08f, alpha * done);
            g.Diamond(cx, cy, r * 0.4f, GlassInk.Data, alpha * done);
            return;
        }
        Piece[] all = faction == 1 ? Pala : Bdf;
        for (int i = 0; i < all.Length; i++)
        {
            float a = GlassParts.Clamp01(done * (all.Length + 6f) / 6f - i / 6f);
            if (a <= 0f) return;
            Piece p = all[i];
            g.Quad(cx + p.X0 * r, cy - p.Y0 * r, cx + p.X1 * r, cy - p.Y1 * r, cx + p.X2 * r, cy - p.Y2 * r, cx + p.X3 * r, cy - p.Y3 * r, p.Ink, a * alpha);
        }
    }

    public static string Name(byte faction) => faction == 0 ? "BDF" : faction == 1 ? "PALA" : "";

    private const string BdfAreas =
        "k 308 369 246 -344 769 -344;k 769 -344 1000 369 308 369;w 564 318 544 159 887 159;w 887 159 928 318 564 318;g 533 87 518 -67 805 -67;g 805 -" +
        "67 856 87 533 87;n 487 -138 369 -297 728 -297;n 728 -297 774 -138 487 -138;k -246 -344 -308 369 -1000 369;k -1000 369 -769 -344 -246 -344;w " +
        "-544 159 -564 318 -928 318;w -928 318 -887 159 -544 159;g -518 -67 -533 87 -856 87;g -856 87 -805 -67 -518 -67;n -369 -297 -487 -138 -774 -1" +
        "38;n -774 -138 -728 -297 -369 -297;k -554 585 -477 -103 0 -585;k -554 585 0 -585 477 -103;k 477 -103 554 585 0 415;k 477 -103 0 415 -554 585" +
        ";n -487 497 -421 -77 0 -503;n -487 497 0 -503 421 -77;n 421 -77 487 497 0 349;n 421 -77 0 349 -487 497;g -456 226 -421 -77 -231 -267;g -456 " +
        "226 -231 -267 421 -77;g 421 -77 487 497 0 349;g 421 -77 0 349 -456 226;w 405 236 436 441 108 328;g 5 -431 159 -246 -92 -328";

    private const string PalaAreas =
        "k 555 0 755 0 738 157 542 115;k 542 115 738 157 689 307 507 226;k 507 226 689 307 610 444 449 326;k 449 326 610 444 505 561 371 412;k 371 41" +
        "2 505 561 377 653 277 480;k 277 480 377 653 233 718 171 527;k 171 527 233 718 79 750 58 552;k 58 552 79 750 -79 750 -58 552;k -58 552 -79 75" +
        "0 -233 718 -171 527;k -171 527 -233 718 -377 653 -277 480;k -277 480 -377 653 -505 561 -371 412;k -371 412 -505 561 -610 444 -449 326;k -449" +
        " 326 -610 444 -689 307 -507 226;k -507 226 -689 307 -738 157 -542 115;k -542 115 -738 157 -755 0 -555 0;k -555 0 -755 0 -738 -157 -542 -115;" +
        "k -542 -115 -738 -157 -689 -307 -507 -226;k -507 -226 -689 -307 -610 -444 -449 -326;k -449 -326 -610 -444 -505 -561 -371 -412;k -371 -412 -5" +
        "05 -561 -377 -653 -277 -480;k -277 -480 -377 -653 -233 -718 -171 -527;k -171 -527 -233 -718 -79 -750 -58 -552;k -58 -552 -79 -750 79 -750 58" +
        " -552;k 58 -552 79 -750 233 -718 171 -527;k 171 -527 233 -718 377 -653 277 -480;k 277 -480 377 -653 505 -561 371 -412;k 371 -412 505 -561 61" +
        "0 -444 449 -326;k 449 -326 610 -444 689 -307 507 -226;k 507 -226 689 -307 738 -157 542 -115;k 542 -115 738 -157 755 0 555 0;c -114 585 -137 " +
        "705 -283 660 -235 547;c -235 547 -283 660 -417 585 -346 485;c -346 485 -417 585 -532 483 -441 400;c -441 400 -532 483 -622 359 -516 298;c -5" +
        "16 298 -622 359 -684 219 -567 182;c -567 182 -684 219 -715 69 -593 57;c -593 57 -715 69 -713 -84 -591 -70;c -591 -70 -713 -84 -679 -234 -563" +
        " -194;k 0 995 -155 727 155 727;w 0 909 -82 768 82 768;c -449 -391 -542 -471 -430 -575 -356 -477;c -356 -477 -430 -575 -298 -654 -247 -542;c " +
        "-247 -542 -298 -654 -152 -702 -126 -582;c -126 -582 -152 -702 0 -718 0 -595;c 0 -595 0 -718 152 -702 126 -582;c 126 -582 152 -702 298 -654 2" +
        "47 -542;c 247 -542 298 -654 430 -575 356 -477;c 356 -477 430 -575 542 -471 449 -391;k -862 -498 -553 -497 -707 -230;w -787 -455 -624 -455 -7" +
        "06 -313;c 563 -194 679 -234 713 -84 591 -70;c 591 -70 713 -84 715 69 593 57;c 593 57 715 69 684 219 567 182;c 567 182 684 219 622 359 516 29" +
        "8;c 516 298 622 359 532 483 441 400;c 441 400 532 483 417 585 346 485;c 346 485 417 585 283 660 235 547;c 235 547 283 660 137 705 114 585;k " +
        "862 -498 707 -230 553 -497;w 787 -455 706 -313 624 -455;k -545 364 545 364 0 -609;c -486 291 486 291 0 -550;w -245 291 -368 82 -123 82;w 0 2" +
        "91 -123 82 123 82;w 245 291 123 82 368 82;w -123 82 -245 -127 0 -127;w 123 82 0 -127 245 -127;w 0 -127 -123 -336 123 -336";
}

/// <summary>
/// The one boot of all cockpits: power, the mark of the pilot's side, the outline line by line, the self-test, then the pages. A pure
/// function of the seconds since power-up, so every screen of a cockpit runs on one clock.
/// </summary>
internal static class GlassBoot
{
    private const float MarkAt = BootProfile.PowerSeconds, OutlineAt = MarkAt + BootProfile.MarkSeconds,
        TestAt = OutlineAt + BootProfile.OutlineSeconds, RevealAt = TestAt + BootProfile.SelfTestSeconds;
    public const float End = RevealAt + BootProfile.RevealSeconds;

    /// <summary>How long screen i of n waits, so that they wake one after the other; the last one no later than half a second.</summary>
    public static float Delay(int i, int n) => n < 2 ? 0f : i * Math.Min(BootProfile.StaggerSeconds, 0.5f / (n - 1));

    /// <summary>The boot of an aircraft that appears in the air takes this long.</summary>
    public const float InAirSeconds = 4f;

    /// <summary>
    /// The flight display then goes through its boot in 1.5 s, without the self-test: seconds since the pilot sat down give the moment of the usual boot.
    /// </summary>
    public static float FlightInAir(float seconds)
    {
        if (seconds < 0.25f) return MarkAt * seconds / 0.25f;
        if (seconds < 0.65f) return MarkAt + (OutlineAt - MarkAt) * (seconds - 0.25f) / 0.40f;
        if (seconds < 1.15f) return OutlineAt + (TestAt - OutlineAt) * (seconds - 0.65f) / 0.50f;
        return Math.Min(End, RevealAt + (End - RevealAt) * (seconds - 1.15f) / 0.35f);
    }

    /// <summary>How visible the page is that comes in at the end, 0 to 1.</summary>
    public static float PageAlpha(float t) => Smooth((t - RevealAt - 0.16f) / (BootProfile.RevealSeconds - 0.16f));

    /// <summary>Which lines of the self-test found damage. Bit i stands for line i.</summary>
    public static int Failed(GlassData d)
    {
        int bits = 0;
        string[] lines = d.Spec.SelfTest;
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].StartsWith("AIRFRAME", StringComparison.Ordinal))
                for (int k = 0; k < d.PartCount; k++) if (d.Parts[k].Lost) bits |= 1 << i;
        return bits;
    }

    /// <summary>screen: 0 draws the top view and the self-test, 1 the side view, 2 the front view, further ones start again with the top.</summary>
    public static void Draw(GlassPainter g, GlassData d, float t, int screen, string page)
    {
        g.Fill(0f, 0f, g.W, g.H, GlassInk.Ground);
        if (t <= 0f) return;
        CockpitGlassSpec spec = d.Spec;
        float w = g.W, h = g.H, cx = w * 0.5f, cy = h * 0.5f;

        if (t < MarkAt)
        {
            // Power: a line of light across the glass opens into the picture.
            float u = t / MarkAt, wide = Smooth(u / 0.45f), open = Smooth((u - 0.5f) / 0.5f);
            float half = wide * (cx - 4f), tall = Math.Max(0.7f, open * (cy - 4f));
            g.Fill(cx - half, cy - tall, 2f * half, 2f * tall, GlassInk.Accent, 0.5f * (1f - open));
            g.Fill(cx - half, cy - tall, 2f * half, 0.7f, GlassInk.Data, 1f - open * 0.8f);
            g.Fill(cx - half, cy + tall - 0.7f, 2f * half, 0.7f, GlassInk.Data, 1f - open * 0.8f);
            return;
        }

        float fade = 1f - Smooth((t - RevealAt) / 0.18f);
        if (fade <= 0f) return;
        g.Alpha = fade;
        float move = Smooth((t - OutlineAt + 0.18f) / 0.42f); // the mark goes up into the corner
        float big = Math.Min(w, h) * 0.24f, small = Math.Min(9f, h * 0.07f);
        float mr = big + (small - big) * move, mx = cx + (6f + small - cx) * move, my = cy * 0.84f + (6f + small - cy * 0.84f) * move;
        float built = GlassParts.Clamp01((t - MarkAt) / 0.5f);

        // Corners of the glass
        float arm = Math.Min(12f, w * 0.08f);
        for (int i = 0; i < 4; i++)
        {
            float x = (i & 1) == 0 ? 3f : w - 3f, y = i < 2 ? 3f : h - 3f, sx = (i & 1) == 0 ? arm : -arm, sy = i < 2 ? arm : -arm;
            g.Line(x, y, x + sx, y, GlassInk.Accent, GlassRules.Line, 0.7f * built);
            g.Line(x, y, x, y + sy, GlassInk.Accent, GlassRules.Line, 0.7f * built);
        }
        GlassMark.Draw(g, d.Faction, mx, my, mr, built, 1f);
        if (move < 0.5f)
        {
            float a = Smooth((t - MarkAt - 0.35f) / 0.25f) * (1f - move * 2f);
            if (a > 0.02f)
            {
                float y = cy * 0.84f + big + 11f;
                g.Text(cx, y, spec.Designation, Math.Min(GlassRules.Huge, h * 0.085f), GlassInk.Data, GlassAlign.Centre, w - 10f, GlassFace.Label, a);
                if (h > 95f) g.Text(cx, y + Math.Min(GlassRules.Huge, h * 0.085f) * 0.5f + 7f, spec.Name, GlassRules.Text, GlassInk.Accent, GlassAlign.Centre, w - 10f, GlassFace.Label, a);
            }
        }

        float name = Smooth((t - OutlineAt - 0.05f) / 0.25f);
        float headX = 10f + 2f * small + 1f, headY = 6f + small;
        if (name > 0f)
        {
            float cap = Math.Min(GlassRules.Large, small * 1.15f);
            g.Text(headX, headY, spec.Designation, Math.Max(GlassRules.Value, cap), GlassInk.Data, GlassAlign.Left, w * 0.45f, GlassFace.Label, name);
            if (headX + g.Measure(spec.Designation, Math.Max(GlassRules.Value, cap)) + g.Measure(page, GlassRules.Text) + 14f < w)
                g.Text(w - 7f, headY, page, GlassRules.Text, GlassInk.Accent, GlassAlign.Right, 0f, GlassFace.Label, name);
            g.Line(6f, headY + small + 3f, 6f + (w - 12f) * name, headY + small + 3f, GlassInk.Line, GlassRules.Line);
        }

        float top = headY + small + 6f, bottom = h - 9f;
        var room = new GlassRect(6f, top, w - 12f, bottom - top);
        int view = screen % 3;
        bool tests = view == 0 && (screen == 0 || w >= 100f);
        bool beside = tests && room.W > room.H * 1.25f;
        GlassRect picture = !tests ? room : beside ? room.Left(room.W * 0.46f) : room.Top(room.H * 0.44f);
        GlassRect list = !tests ? default : beside ? room.AfterLeft(room.W * 0.46f, 6f) : room.AfterTop(room.H * 0.44f, 4f);

        // A small screen has no room for both: the outline goes, then the lines come in two columns.
        bool cramped = tests && list.H / spec.SelfTest.Length < 7.2f;
        if (cramped) { picture = list = room; beside = false; }

        float drawn = GlassParts.Clamp01((t - OutlineAt) / (BootProfile.OutlineSeconds - 0.1f));
        if (drawn > 0f && !(cramped && t > TestAt - 0.3f))
        {
            CockpitOutline o = spec.Outline;
            float r = view == 0 ? Math.Min(picture.W, picture.H) * 0.5f - 4f : Math.Min(picture.W * 0.5f - 5f, picture.H * 0.9f);
            float oy = view == 0 ? picture.MidY : picture.MidY - 4f;
            CockpitOutline.Draw(g, view == 0 ? o.Top : view == 1 ? o.Side : o.Front, picture.MidX, oy, r, GlassInk.Accent, GlassRules.Thin * 1.15f, drawn);
            float dim = Smooth((t - OutlineAt - 0.6f) / 0.3f);
            if (dim > 0f && view != 0)
            {
                // The measure under the view: length from the side, span from the front.
                float y = picture.Bottom - 7f, half = r * (view == 1 ? o.Length : o.Span) * 0.5f / (view == 1 ? Math.Max(o.Length, 0.1f) * 0.5f : Math.Max(o.Span, 0.1f) * 0.5f);
                half = Math.Min(half, picture.W * 0.5f - 4f);
                g.Line(picture.MidX - half, y, picture.MidX - 17f, y, GlassInk.Label, GlassRules.Hair, dim);
                g.Line(picture.MidX + 17f, y, picture.MidX + half, y, GlassInk.Label, GlassRules.Hair, dim);
                g.Line(picture.MidX - half, y - 2f, picture.MidX - half, y + 2f, GlassInk.Label, GlassRules.Hair, dim);
                g.Line(picture.MidX + half, y - 2f, picture.MidX + half, y + 2f, GlassInk.Label, GlassRules.Hair, dim);
                g.Number(picture.MidX, y, view == 1 ? o.Length : o.Span, 1, GlassRules.Small, GlassInk.Label, GlassAlign.Centre, false, 0, " M", 0f, dim);
            }
        }

        if (tests && t > TestAt - 0.25f)
        {
            string[] lines = spec.SelfTest;
            int failed = Failed(d), n = lines.Length;
            bool detail = list.H / n >= 13.5f || list.W >= 128f;
            float rowH = Math.Min(detail && list.W < 128f ? 17f : 13f, list.H / n);
            float y0 = list.Y + (beside ? Math.Max(0f, (list.H - rowH * n) * 0.5f) : 0f);
            int perColumn = cramped ? (n + 1) / 2 : n;
            GlassRect all2 = list;
            if (cramped) { detail = false; rowH = Math.Min(13f, list.H / perColumn); y0 = list.Y; }
            float each = (BootProfile.SelfTestSeconds - 0.35f) / n;
            for (int i = 0; i < n; i++)
            {
                float begin = TestAt - 0.2f + i * each, u = t - begin;
                if (u <= 0f) break;
                int bar = lines[i].IndexOf('|');
                if (cramped) list = all2.Column(i / perColumn, 2, 2f);
                float y = y0 + (i % perColumn + 0.5f) * rowH, a = Smooth(u / 0.12f);
                bool done = u > each * 1.5f, bad = done && (failed & (1 << i)) != 0;
                GlassInk ink = !done ? GlassInk.Info : bad ? GlassInk.Warning : GlassInk.Normal;
                g.Fill(list.X, y - rowH * 0.5f + 1f, 1.4f, rowH - 2f, ink, a);
                bool slim = !cramped && list.W < 48f;
                float state = slim ? 8f : cramped ? 7.4f : 17f;
                bool two = detail && list.W < 128f;
                g.Text(list.X + 4f, two ? y - 3.6f : y, Part(lines[i], bar, true), cramped ? GlassRules.Small : GlassRules.Text, GlassInk.Data, GlassAlign.Left, detail && !two ? list.W * 0.36f : list.W - state - (cramped ? 4.5f : 6f), GlassFace.Label, a);
                if (detail) g.Text(two ? list.X + 4f : list.X + 6f + list.W * 0.36f, two ? y + 3.6f : y, Part(lines[i], bar, false), GlassRules.Small, GlassInk.Label, GlassAlign.Left,
                    two ? list.W - 6f : list.W * 0.64f - state - 8f, GlassFace.Label, a);
                g.Text(list.Right, two ? y - 3.6f : y, !done ? slim || cramped ? "-" : "TEST" : bad ? cramped ? "NO" : "FAIL" : "OK", cramped ? GlassRules.Small : GlassRules.Text, ink, GlassAlign.Right, state, GlassFace.Label, a);
            }
        }

        float all = GlassParts.Clamp01(t / RevealAt);
        g.Fill(6f, h - 5.5f, w - 12f, 1.2f, GlassInk.Line);
        g.Fill(6f, h - 5.5f, (w - 12f) * all, 1.2f, GlassInk.Accent);
        g.Alpha = 1f;
    }

    /// <summary>The picture goes: it falls into a line, the line into a point. u from 0 to 1.</summary>
    public static void DrawShutdown(GlassPainter g, float u)
    {
        g.Fill(0f, 0f, g.W, g.H, GlassInk.Ground);
        if (u >= 1f) return;
        float tall = Math.Max(0.6f, g.H * 0.5f * (1f - Smooth(u / 0.5f))), wide = g.W * 0.5f * (1f - Smooth((u - 0.5f) / 0.5f));
        g.Fill(g.W * 0.5f - wide, g.H * 0.5f - tall, 2f * wide, 2f * tall, GlassInk.Data, 0.12f + 0.7f * Smooth(u / 0.5f));
    }

    // Cut once per line and kept, so that the boot builds no strings while it runs.
    private static readonly Dictionary<string, string[]> Cut = new Dictionary<string, string[]>(StringComparer.Ordinal);

    private static string Part(string line, int bar, bool name)
    {
        if (!Cut.TryGetValue(line, out string[] parts))
            Cut[line] = parts = bar < 0 ? new[] { line, "" } : new[] { line.Substring(0, bar), line.Substring(bar + 1) };
        return parts[name ? 0 : 1];
    }

    internal static float Smooth(float t)
    {
        t = GlassParts.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
