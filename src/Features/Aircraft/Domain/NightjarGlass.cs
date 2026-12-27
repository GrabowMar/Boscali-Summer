using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the XF-72: its outline, its self-test, what each screen shows.</summary>
internal static class NightjarGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_Nightjar", "XF-72", "NIGHTJAR", 0x7FE3C4, Outline(),
        new[]
        {
            "BUS|28 VOLT, CRYOGENIC",
            "CONTROLS|CHINES, THRUST VECTOR",
            "ENGINES|TWO TURBOFANS",
            "APOGEE PACK|LATCH AND FEED",
            "SKIN|HEAT AND CAMOUFLAGE",
            "BAYS|FOUR DOORS",
            "EYES|NOSE AND HULL CAMERAS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("MainDisplay", 23.2f, 13.2f, 57f),
            new CockpitGlassScreen("MainFlightDisplay", 10f, 10.7f, 58f),
            new CockpitGlassScreen("PortDisplay", 10f, 7.1f, 60f, "PRF", "FLT"),
            new CockpitGlassScreen("StarboardDisplay", 10f, 10.7f, 58f, "APG", "SYS", "STO"),
        },
        () => new GlassPage[] { new NightjarProfilePage(), new NightjarApogeePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 11.82f, length: 20.80f,
        top: "0 1000 -115 500 -208 -111 -267 -243 -329 -316 -343 -316 -348 -339 -568 -596 -568 -804 -536 -815 -533 -831 -532 -820 -497 -828 -495 -843 -493 -833 -459 -841 -457 -856 -455 -847 -420 -855 -419 -869 -416 -860 -388 -865 -385 -881 -383 -872 -343 -881 -341 -896 -340 -887 -300 -896 -299 -911 -296 -901 -273 -905 -272 -924 -256 -943 -201 -949 -192 -997 -188 -947 -129 -955 -45 -984 -32 -1000 -5 -961 7 -963 32 -1000 45 -984 137 -952 188 -947 192 -997 201 -949 256 -943 272 -924 273 -905 296 -901 299 -911 300 -896 340 -887 341 -896 343 -881 383 -872 385 -881 389 -865 416 -860 419 -869 420 -855 455 -847 457 -856 457 -843 493 -833 496 -843 497 -828 532 -820 533 -831 536 -815 568 -804 568 -596 348 -339 343 -316 329 -316 267 -243 208 -111 115 500 0 1000;-4 589 -115 199 -115 -65 -101 -49 -100 25 -87 -8 0 217 87 -8 100 25 101 -49 115 -65 115 200 -4 589;4 892 -15 851 -24 864;-113 473 -115 228;115 233 115 467;49 763 33 773 43 789;24 864 15 851 4 892;-95 -64 -115 -87 -115 -332 -32 -215 1 -135 32 -215 115 -335 115 -87;-4 -389 -31 -451 -55 -465 -40 -475 -40 -556 -81 -556 -81 -503 -115 -536 -115 -793 -29 -784 0 -732 29 -784 115 -793 115 -536 81 -503 81 -556 40 -556 40 -475 55 -465 31 -451 -4 -389;268 -267 268 -708 399 -721 397 -405;339 -339 317 -345 313 -309;-313 -309 -317 -345 -339 -339;-397 -405 -399 -607 -375 -581 -373 -629 -399 -645 -399 -721 -268 -708 -268 -267;-113 -796 -115 -960;115 -960 113 -797;-113 -345 -113 -521 -80 -473 -60 -469 -81 -460 -75 -356 -68 -376 -40 -357 -40 -451;40 -451 40 -357 68 -376 80 -356 81 -460 60 -469 80 -473 113 -521 113 -348",
        side: "-1000 27 -933 21 -932 8 -947 -15 -921 -17 -916 -47 -671 -64 -388 -60 -360 -140 -373 -183 -363 -200 -344 -207 -324 -199 -315 -172 -325 -153 -347 -145 -367 -59 -253 -55 -235 -1 569 15 559 -63 565 -69 568 -56 584 -56 580 -41 588 -39 597 15 791 12 1000 27 597 117 377 128 363 143 353 143 352 127 89 121 -335 92 -572 89 -687 192 -687 204 -679 207 -881 208 -881 195 -891 193 -885 179 -907 169 -903 156 -915 141 -929 141 -924 128 -939 109 -952 109 -947 96 -960 79 -975 77 -968 65 -1000 27;577 -84 557 -88 547 -164 528 -184 532 -200 545 -209 572 -196 561 -153 577 -84;-901 36 -827 72 -575 92;279 80 279 69 465 52 764 52 771 63 847 51;605 96 556 105;460 115 459 92 376 99 352 77 279 80;432 52 125 75 -5 57 -371 73 -259 39 432 52;471 17 -25 25",
        front: "-1000 49 -876 36 -867 25 -857 33 -772 29 -765 19 -743 27 -681 25 -671 12 -656 24 -540 20 -545 -45 -539 -68 -563 -255 -577 -259 -584 -276 -596 -276 -604 -261 -603 -363 -595 -292 -583 -293 -577 -363 -575 -324 -548 -319 -524 -95 -495 21 -481 20 -464 -68 -440 -100 -399 -113 -284 -113 -243 -100 -215 -61 -207 0 -169 7 -136 24 -21 21 -17 -73 -3 -76 -3 -88 -15 -97 -4 -100 -4 -121 4 -121 4 -100 15 -97 3 -88 3 -76 17 -73 21 21 135 24 207 0 217 -67 243 -100 284 -113 399 -113 440 -100 467 -64 481 20 495 21 524 -95 548 -319 575 -324 577 -363 583 -293 595 -292 603 -363 604 -261 596 -276 584 -276 577 -259 563 -253 539 -68 545 -45 540 20 656 24 669 12 681 25 743 27 765 19 772 29 837 33 867 25 876 36 1000 47 937 61 609 88 431 136 420 148 363 152 377 369 337 155 187 143 155 169 75 209 7 224 -1 252 -4 225 -75 209 -155 169 -188 143 -337 155 -377 369 -363 152 -416 149 -431 136 -617 87 -937 61 -1000 49;-7 -145 -9 -289 -23 -299 -28 -336 -17 -369 -13 -344 13 -344 17 -369 28 -323 23 -299 9 -289 9 -147 -7 -145");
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
