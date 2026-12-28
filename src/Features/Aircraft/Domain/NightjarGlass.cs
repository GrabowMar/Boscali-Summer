using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the XF-72: its outline, its self-test, what each screen shows.</summary>
internal static class NightjarGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_Nightjar", "XF-72", "NIGHTJAR", 0x7FE3C4, Outline(),
        new[]
        {
            "BUS|28 VOLT, TWO GENERATORS",
            "CONTROLS|ELEVONS, ALL-MOVING FINS",
            "ENGINES|TWO TURBOFANS",
            "APOGEE PACK|LATCH AND FEED",
            "SKIN|HEAT AND CAMOUFLAGE",
            "BAYS|FOUR, EIGHT DOORS",
            "EYES|NOSE AND HULL CAMERAS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("MainDisplay", 23.2f, 13.2f, 57f),
            new CockpitGlassScreen("MainFlightDisplay", 10.3f, 10.3f, 58f),
            new CockpitGlassScreen("PortDisplay", 10.4f, 6.6f, 60f, "PRF", "FLT"),
            new CockpitGlassScreen("StarboardDisplay", 10.3f, 10.3f, 58f, "APG", "SYS", "STO"),
        },
        () => new GlassPage[] { new NightjarProfilePage(), new NightjarApogeePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 11.82f, length: 20.80f,
        top: "0 953 -13 945 -105 548 -208 -111 -269 -245 -324 -311 -339 -317 -348 -339 -568 -599 -564 -804 -533 -821 -396 -863 -384 -873 -311 -892 -277 -911 -251 -945 -195 -955 -149 -948 -33 -989 0 -965 33 -989 149 -948 195 -955 251 -945 277 -911 311 -892 533 -821 568 -797 565 -593 348 -339 339 -317 324 -311 269 -245 208 -111 105 548 15 943 0 953;0 563 -15 552 -115 199 -115 0 -100 -11 0 184 84 0 100 -11 115 0 115 200 15 552 0 563;0 876 -27 853;-113 473 -115 315 -100 304;100 300 115 311 115 467;27 853 0 876;-115 -87 -107 -304 -89 -301 0 -161 89 -301 115 -295 115 -87;7 -404 -11 -407 -57 -492 -115 -536 -107 -791 -32 -783 0 -748 31 -781 100 -792 115 -781 115 -536 57 -489 7 -404;275 -283 268 -699 391 -720 397 -408;343 -343 316 -335 299 -292 275 -283;-276 -284 -299 -292 -316 -335 -343 -343;-397 -408 -399 -596 -373 -617 -399 -652 -391 -720 -268 -699 -276 -284;-113 -804 -115 -953;115 -953 112 -801;-113 -345 -105 -503 -31 -445;88 -500 113 -493 113 -348;-267 -371 -252 -381 -208 -323 -116 107;116 107 169 -91 208 -323 252 -381 267 -371;-131 -287 -145 -297 -223 -536 -267 -567;-259 -584 -224 -589 -191 -639 -185 -739 -156 -693 -175 -671 -173 -595 -116 -569;-267 -699 -267 -767 -249 -777 -217 -763 -217 -701 -252 -688;116 -569 175 -597 165 -695 185 -739 191 -639 225 -588 259 -584;267 -567 223 -536 145 -297 131 -287;225 -692 217 -763 259 -776 267 -699 225 -692;205 -496 259 -533;173 -157 137 -120 157 -81;-156 -81 -137 -120 -173 -157;-259 -533 -207 -496;400 -567 419 -597 400 -623;400 -709 416 -724 513 -733 521 -559;-521 -559 -513 -733 -416 -724 -400 -708;-400 -663 -443 -623 -400 -583;272 -715 272 -897;395 -863 391 -724;-391 -724 -395 -863;-272 -897 -272 -715;-263 -908 -120 -949;-119 -807 -177 -803 -201 -824 -221 -779",
        side: "-983 43 -975 25 -940 17 -936 -12 -907 -47 -671 -64 -393 -61 -363 -140 -372 -187 -344 -207 -324 -199 -315 -172 -324 -155 -349 -137 -364 -65 -349 -56 -259 -53 -239 -9 -224 0 225 13 560 13 569 3 561 -83 547 -124 547 -159 529 -180 533 -201 553 -209 572 -195 561 -163 579 -87 569 -67 584 -56 591 -16 607 13 895 17 916 29 908 47 659 105 536 124 385 128 361 139 337 127 89 121 -335 92 -565 89 -672 177 -687 205 -876 208 -983 43;-939 28 -832 71 -609 83 -589 103;279 80 279 69 487 51 511 13;823 17 840 44;465 115 439 95 376 97 341 77 279 80;431 24 424 57 112 75 -160 59 -371 73 -280 53 -241 15;-717 -7 -713 -33 -453 -56;-395 -45 -421 11 -636 12 -717 -7;-708 55 -445 45 -369 13 -271 25;-289 56 -601 71",
        front: "-1000 49 -888 37 -865 28 -837 33 -763 21 -692 25 -669 16 -647 24 -545 17 -539 -68 -561 -243 -568 -256 -604 -276 -604 -345 -589 -356 -579 -352 -571 -328 -547 -312 -524 -96 -501 -19 -479 -20 -465 -65 -436 -100 -393 -113 -289 -113 -239 -96 -215 -61 -208 -9 -199 1 -132 24 -29 20 -19 3 -15 -97 -4 -108 0 -136 -9 -147 -9 -281 -23 -299 -49 -309 -51 -347 -17 -361 43 -356 52 -337 47 -305 27 -301 9 -281 9 -147 0 -136 4 -108 15 -97 19 3 29 20 132 24 199 1 208 -9 215 -61 239 -96 289 -113 393 -113 439 -99 468 -60 476 -12 497 -4 507 -15 524 -96 547 -312 589 -344 604 -333 604 -276 568 -256 561 -243 539 -68 545 17 647 24 669 16 707 27 763 21 783 29 865 28 889 37 1000 47 937 61 609 88 436 135 420 148 372 151 363 169 377 369 340 167 331 156 185 144 155 169 75 209 0 228 -75 209 -155 169 -185 144 -331 156 -340 167 -377 369 -363 169 -372 151 -416 149 -469 124 -617 87 -937 61 -1000 49");
}

/// <summary>Speed and height with the climb of the last minute drawn under them.</summary>
internal sealed class NightjarProfilePage : GlassPage
{
    public const int Seconds = 60;

    public override string Code => "PRF";
    public override string Title => "PROFILE";

    /// <summary>Climb once a second in m/s, NaN where nobody looked; Newest is the last one written.</summary>
    public readonly float[] History = new float[Seconds + 1];
    public int Newest;

    public NightjarProfilePage()
    {
        for (int i = 0; i < History.Length; i++) History[i] = float.NaN;
    }

    public override void Sample()
    {
        for (int i = 0; i < History.Length; i++) History[i] = 40f * (float)System.Math.Sin(i * 0.13) - 6f;
        Newest = Seconds;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float rows = 9.6f;
        Cell(g, new GlassRect(a.X, a.Y, a.W, rows).Column(0, 2, 1.6f), "M", d.Mach, 2, false);
        Cell(g, new GlassRect(a.X, a.Y, a.W, rows).Column(1, 2, 1.6f), "ALT", d.AltitudeShown, 0, false);
        Cell(g, new GlassRect(a.X, a.Y + rows + 1.6f, a.W, rows).Column(0, 2, 1.6f), "CLB", d.ClimbShown, 0, true);
        Cell(g, new GlassRect(a.X, a.Y + rows + 1.6f, a.W, rows).Column(1, 2, 1.6f), "AGL", d.HeightShown, 0, false);

        var graph = new GlassRect(a.X, a.Y + 2f * (rows + 1.6f), a.W, a.H - 2f * (rows + 1.6f));
        g.Fill(graph, GlassInk.Card);
        float peak = 10f;
        for (int i = 0; i < History.Length; i++) if (System.Math.Abs(History[i]) > peak) peak = System.Math.Abs(History[i]);
        g.Line(graph.X, graph.MidY, graph.Right, graph.MidY, GlassInk.Line, GlassRules.Thin);
        float step = graph.W / Seconds, half = graph.H * 0.5f - 1.2f, px = 0f, py = 0f;
        bool on = false;
        for (int age = Seconds; age >= 0; age--)
        {
            float rate = History[(Newest - age + 2 * History.Length) % History.Length];
            if (float.IsNaN(rate)) { on = false; continue; }
            float x = graph.Right - age * step, y = graph.MidY - half * rate / peak;
            if (on) g.Line(px, py, x, y, rate < 0f ? GlassInk.Caution : GlassInk.Normal, GlassRules.Line);
            px = x;
            py = y;
            on = true;
        }
        if (on) g.Dot(graph.Right - 1.5f, py, 1.5f, GlassInk.Data);
    }

    private static void Cell(GlassPainter g, GlassRect r, string label, double value, int decimals, bool sign)
    {
        g.Fill(r, GlassInk.Card);
        g.Text(r.X + 1.4f, r.MidY, label, GlassRules.Small, GlassInk.Label);
        g.Number(r.Right - 1.2f, r.MidY, value, decimals, GlassRules.Value, GlassInk.Data, GlassAlign.Right, sign, 0, null, r.W - 4f - g.Measure(label, GlassRules.Small));
    }
}

/// <summary>Both engines, the fuel and the Apogee rocket pack.</summary>
internal sealed class NightjarApogeePage : GlassPage
{
    public override string Code => "APG";
    public override string Title => "APOGEE";

    public bool Fitted, Burning;
    public float Reserve, Endurance = 1f; // seconds

    public override void Sample(int state) { Fitted = state != 2; Burning = state == 1; Reserve = 42f; Endurance = 60f; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect top = a.Row(0, 3, 1.6f);
        for (int i = 0; i < 2; i++)
        {
            GlassRect r = top.Column(i, 2, 1.6f);
            bool there = i < d.EngineCount;
            float rpm = there ? d.Engines[i].Rpm : 0f;
            GlassInk ink = there && d.Engines[i].Failed ? GlassInk.Warning : GlassInk.Data;
            Line(g, r, i == 0 ? "L" : "R", rpm * 100f, ink, null);
            GlassParts.Bar(g, new GlassRect(r.X, r.Bottom - 1.6f, r.W, 1.6f), rpm, ink == GlassInk.Data ? GlassInk.Accent : ink);
        }
        GlassRect fuel = a.Row(1, 3, 1.6f);
        GlassInk fi = GlassParts.FuelInk(d.Fuel);
        Line(g, fuel, "FUEL", d.Fuel * 100f, fi, "%");
        GlassParts.Bar(g, new GlassRect(fuel.X, fuel.Bottom - 1.6f, fuel.W, 1.6f), d.Fuel, fi == GlassInk.Data ? GlassInk.Accent : fi);

        GlassRect pack = a.Row(2, 3, 1.6f);
        g.Fill(pack, GlassInk.Card);
        string word = !Fitted ? "NO PACK" : Burning ? "BURN" : Reserve <= 0f ? "EMPTY" : "READY";
        GlassInk tone = !Fitted ? GlassInk.Off : Burning ? GlassInk.Caution : Reserve <= 0f ? GlassInk.Off : GlassInk.Normal;
        g.Text(pack.X + 2f, pack.MidY - 0.8f, word, GlassRules.Text, tone);
        if (!Fitted) return;
        g.Number(pack.Right - 2f, pack.MidY - 0.8f, System.Math.Ceiling(Reserve), 0, GlassRules.Value, tone == GlassInk.Off ? GlassInk.Off : GlassInk.Data, GlassAlign.Right, false, 0, " S");
        GlassParts.Bar(g, new GlassRect(pack.X, pack.Bottom - 1.6f, pack.W, 1.6f), Reserve / System.Math.Max(1f, Endurance), tone);
    }

    private static void Line(GlassPainter g, GlassRect r, string label, double value, GlassInk ink, string unit)
    {
        g.Fill(r, GlassInk.Card);
        g.Text(r.X + 2f, r.MidY - 0.8f, label, GlassRules.Small, GlassInk.Label);
        g.Number(r.Right - 2f, r.MidY - 0.8f, value, 0, GlassRules.Value, ink, GlassAlign.Right, false, 0, unit);
    }
}

/// <summary>What lies over the nose camera's picture while the Nightjar taxies.</summary>
internal static class NightjarTaxiInk
{
    public static void Draw(GlassPainter g, GlassData units, float heading, float speed)
    {
        float arm = 12f, w = g.W, h = g.H;
        for (int i = 0; i < 4; i++)
        {
            float x = (i & 1) == 0 ? 4f : w - 4f, y = i < 2 ? 4f : h - 4f;
            g.Line(x, y, x + ((i & 1) == 0 ? arm : -arm), y, GlassInk.Accent, GlassRules.Line);
            g.Line(x, y, x, y + (i < 2 ? arm : -arm), GlassInk.Accent, GlassRules.Line);
        }
        g.Line(w * 0.5f - 16f, h * 0.5f, w * 0.5f - 6f, h * 0.5f, GlassInk.Data, GlassRules.Line, 0.8f);
        g.Line(w * 0.5f + 6f, h * 0.5f, w * 0.5f + 16f, h * 0.5f, GlassInk.Data, GlassRules.Line, 0.8f);
        g.Line(w * 0.5f, h * 0.5f + 5f, w * 0.5f, h * 0.5f + 11f, GlassInk.Data, GlassRules.Line, 0.8f);
        g.Text(9f, 11f, "NOSE CAMERA", GlassRules.Text, GlassInk.Accent);
        g.Number(w - 9f, 11f, System.Math.Floor(((heading % 360f) + 360.5f) % 360f), 0, GlassRules.Value, GlassInk.Data, GlassAlign.Right, false, 3, "°");
        g.Text(9f, h - 11f, "GEAR DOWN", GlassRules.Text, GlassInk.Normal);
        g.Text(w - 9f, h - 11f, units.SpeedUnit, GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        g.Number(w - 11f - g.Measure(units.SpeedUnit, GlassRules.Small), h - 11f, units.Imperial ? speed * 1.94384f : speed * 3.6f, 0, GlassRules.Value);
    }
}
