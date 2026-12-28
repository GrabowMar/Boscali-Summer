using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the HX-42: its outline, its self-test, what each screen shows.</summary>
internal static class Hx42Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_HX42Lingfeng", "HX-42", "LINGFENG", 0xA9C7FF, Outline(),
        new[]
        {
            "BUS|MAIN AND BATTERY",
            "CAPSULE|LID, SEAL, FLUID",
            "LINK|NECK, WRISTS, SKIN",
            "CONTROLS|STRAKES, NOZZLES",
            "ENGINES|TWO, THREE STREAMS",
            "SHIELD|LASER CHARGE",
            "BAYS|DOORS AND RACKS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            // The capsule of 25 December 2026: small screens, so each is one drawn instrument.
            new CockpitGlassScreen("Tacscreen", 11.8f, 8.1f, 77f),
            new CockpitGlassScreen("CenterSysDisplay", 30f, 12.8f, 61f, "SIT", "FLT") { Clear = 0.22f },
            new CockpitGlassScreen("LeftSysDisplay", 12.3f, 11.2f, 62f, "PWR", "SYS", "ENG") { Clear = 0.2f },
            new CockpitGlassScreen("RightSysDisplay", 12.3f, 11.2f, 62f, "ARM", "SYS") { Clear = 0.2f },
        },
        () => new GlassPage[] { new Hx42SituationPage(), new Hx42PowerPage(), new Hx42ArmsPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 15.80f, length: 20.40f,
        top: "0 960 -15 949 -31 883 -44 861 -43 839 -67 749 -80 607 -95 568 -95 508 -324 -53 -323 -213 -336 -219 -725 61 -753 57 -775 32 -775 -52 -767 -67 -737 -88 -369 -493 -367 -540 -401 -635 -403 -701 -433 -729 -429 -801 -253 -853 -163 -869 -135 -865 -125 -876 -125 -913 -117 -923 -76 -904 -51 -917 -24 -913 0 -936 13 -928 31 -876 44 -876 69 -899 116 -877 131 -861 163 -869 253 -853 429 -801 433 -729 403 -701 401 -635 367 -540 369 -493 775 -52 775 32 753 57 724 60 336 -219 323 -213 324 -53 95 508 95 568 80 607 67 749 43 839 44 861 32 879 15 949 0 960;-68 327 -84 -5 -65 -25 -65 -97 -103 -376 95 -385 103 -315 65 -97 65 -25 84 -5 76 316 -68 327;-92 -19 -309 -247 -272 -384 -275 -597 -216 -577 -152 -584 -121 -564 -100 -291;104 -309 124 -565 152 -584 217 -577 275 -597 272 -385 309 -247 92 -19;-125 -543 -97 -641 -53 -700 -52 -831 -29 -851 -16 -923;29 -851 52 -831 53 -700 96 -644 124 -559;103 445 77 339;76 196 239 -167;-239 -167 -76 196;-77 339 -103 445;729 56 701 15 359 -253 331 -260 363 -476;407 -449 384 -395 720 -60 771 -57;-769 -60 -720 -60 -384 -395 -407 -449;-363 -476 -331 -260 -361 -252 -696 11 -729 56;159 -589 157 -864;408 -723 400 -752 365 -776 315 -780 287 -635 159 -589;-159 -589 -287 -635 -315 -780 -365 -776 -400 -751 -408 -723;-157 -864 -159 -589;337 -769 348 -705 401 -701;-401 -701 -349 -704 -337 -769;29 815 48 533 21 339 61 328;93 439 79 456;-79 555 -91 404;-21 340 -48 533 -29 816;-575 -209 -601 -213;600 -243 597 -209;-152 -732 -60 -760;60 -759 152 -732;15 720 0 709 5 460 28 456;-39 460 -15 456 0 467;147 -848 139 -747;-139 -747 -147 -848;-116 -877 -65 -895 -57 -772",
        side: "-949 -33 -941 -59 -927 -64 -587 -64 -319 -89 -295 -101 -273 -93 333 -99 491 -92 509 -99 564 -81 756 -76 801 -83 824 -72 924 -67 939 -56 931 -39 796 13 629 45 524 51 421 48 328 35 -7 33 -16 44 -12 59 33 83 29 99 19 103 -67 99 -372 24 -471 32 -639 96 -740 97 -768 75 -783 49 -781 33 -763 16 -772 -3 -901 -11 -949 -33;329 23 328 -87;816 -72 812 -8 733 11 511 33 329 23;-87 32 -105 20 -87 -37 -96 -57 -120 -55 -140 -24 -191 -27 -219 -49 -293 -31 -372 -32 -387 -43 -385 -75;-1 -85 13 -75 -1 -45 8 -27 313 -16;-712 87 -697 19 -545 -16 -496 -13 -451 12;-72 79 -399 -11 -451 4;-279 -27 -181 21 4 75;-403 -32 -731 -51;492 -17 224 -19;85 -45 492 -17;-149 -57 39 -49;15 -75 272 -89 320 -73;-908 -17 -908 -36 -680 -27",
        front: "-1000 133 -997 125 -864 89 -852 79 -747 57 -724 43 -665 35 -635 17 -591 15 -540 -9 -524 -5 -457 -23 -448 -33 -457 -52 -560 -61 -435 -56 -408 -71 -264 -77 -184 -63 -171 -69 -148 -111 -5 -129 148 -111 171 -69 184 -63 264 -77 397 -72 435 -56 560 -61 457 -52 448 -33 457 -23 523 -5 541 -9 576 11 617 21 635 17 651 31 723 43 741 56 852 79 864 89 1000 127 999 133 481 4 461 11 449 37 519 125 440 45 396 39 348 -9 193 13 140 13 119 27 67 36 19 64 -35 60 -67 36 -119 27 -140 13 -195 13 -348 -9 -399 40 -440 45 -517 125 -449 37 -468 5 -1000 133;-113 -5 -65 -109;64 -111 115 -17 108 1 57 24 40 -13 60 -53 24 -89 -7 -95 -60 -52 -40 -13 -53 21 -113 -5");
}

/// <summary>The state of the fight in one look: the aircraft inside its shield, what comes at it, one plate with one word.</summary>
internal sealed class Hx42SituationPage : GlassPage
{
    public override string Code => "SIT";
    public override string Title => "SITUATION";

    /// <summary>The plate: a word, a number with its unit or NaN, a second word.</summary>
    public string Word = "CLEAR", Unit, Note = "NO MISSILES", Engine = "CRUISE", Stealth = "HIDDEN";
    public float Figure = float.NaN, Shield = 1f;
    public int Decimals, Flares;
    public GlassLevel Level = GlassLevel.Normal;
    public bool ShieldFiring, BaysOpen, Reheat, DeadLeft, DeadRight;
    public int MostFlares = 1;

    public override void Sample(int state)
    {
        Shield = state == 1 ? 0.2f : 0.72f;
        Flares = state == 1 ? 6 : 48; MostFlares = 64; Reheat = BaysOpen = state == 1; DeadRight = state == 2;
        Engine = state == 1 ? "AFTERBURNER" : "SUPERCRUISE";
        if (state == 0) return;
        Level = state == 1 ? GlassLevel.Warning : GlassLevel.Caution;
        Word = state == 1 ? "MISSILE" : "POST-STALL";
        Figure = state == 1 ? 2.4f : 68f;
        Decimals = state == 1 ? 1 : 0;
        Unit = state == 1 ? " KM" : "°";
        Note = state == 1 ? "8 O'CLOCK" : "ANGLE OF ATTACK";
        Stealth = state == 1 ? "BAYS OPEN" : "EXPOSED";
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float r = System.Math.Min(a.H * 0.5f, a.W * 0.17f), cx = a.MidX, cy = a.MidY, wing = (a.W - 2f * r) * 0.5f - 5f;
        Plate(g, new GlassRect(a.X, a.Y, wing, a.H));
        Scope(g, d, cx, cy, r);
        var right = new GlassRect(a.Right - wing, a.Y, wing, a.H);
        Rail(g, right.Row(0, 3), "FLARES", Flares, null, Flares / (float)System.Math.Max(1, MostFlares), Flares == 0 ? GlassInk.Warning : Flares < 16 ? GlassInk.Caution : GlassInk.Accent);
        Rail(g, right.Row(1, 3), ShieldFiring ? "SHIELD FIRING" : "SHIELD", Shield * 100f, "%", Shield, ShieldFiring || Shield < 0.3f ? GlassInk.Caution : GlassInk.Info);
        GlassRect last = right.Row(2, 3);
        g.Text(last.X, last.Y + 5f, "STEALTH", GlassRules.Small, GlassInk.Label);
        g.Text(last.Right, last.MidY + 1f, Stealth, Fit(g, Stealth, GlassRules.Large, last.W - 30f), Stealth == "HIDDEN" ? GlassInk.Normal : GlassInk.Caution, GlassAlign.Right);
    }

    private static float Fit(GlassPainter g, string text, float cap, float room) =>
        System.Math.Max(GlassRules.MinCap, System.Math.Min(cap, cap * room / System.Math.Max(1f, g.Measure(text, cap))));

    /// <summary>The state in a word on a leaning plate: full when it is a matter of life, an edge of light when all is well.</summary>
    private void Plate(GlassPainter g, GlassRect r)
    {
        GlassInk ink = GlassRules.Ink(Level);
        bool full = Level == GlassLevel.Warning;
        float lean = r.H * 0.16f;
        g.Quad(r.X, r.Y, r.Right, r.Y, r.Right - lean, r.Bottom, r.X, r.Bottom, ink, full ? 1f : 0.10f);
        g.Fill(r.X, r.Y, 1.8f, r.H, full ? GlassInk.Data : ink);
        g.Line(r.Right + 1.8f, r.Y, r.Right - lean + 1.8f, r.Bottom, ink, GlassRules.Bold, 0.8f);
        GlassInk on = full ? GlassInk.Dark : Level == GlassLevel.Normal ? GlassInk.Data : ink;
        bool figure = !float.IsNaN(Figure);
        float room = r.W - 10f - lean, x = r.X + 5f;
        g.Text(x, r.Y + r.H * (figure ? 0.19f : 0.36f), Word, Fit(g, Word, GlassRules.Huge, room), on);
        if (figure) g.Number(x, r.Y + r.H * 0.52f, Figure, Decimals, System.Math.Min(GlassRules.Huge, r.H * 0.25f), on, GlassAlign.Left, false, 0, Unit, room);
        if (Note != null) g.Text(x, r.Y + r.H * (figure ? 0.83f : 0.68f), Note, Fit(g, Note, GlassRules.Value, room), full ? GlassInk.Dark : GlassInk.Label);
    }

    /// <summary>A name, a number, and under them sixteen leaning cells.</summary>
    private static void Rail(GlassPainter g, GlassRect r, string name, float value, string unit, float share, GlassInk ink)
    {
        g.Text(r.X, r.Y + 5f, name, GlassRules.Small, GlassInk.Label);
        g.Number(r.Right, r.Y + 5.4f, value, 0, GlassRules.Large, ink == GlassInk.Accent || ink == GlassInk.Info ? GlassInk.Data : ink, GlassAlign.Right, false, 0, unit, r.W - g.Measure(name, GlassRules.Small) - 3f);
        const int cells = 16;
        float pitch = r.W / cells, h = System.Math.Min(4f, r.H - 13f), y = r.Bottom - h - 1f;
        for (int i = 0; i < cells && h > 1f; i++)
        {
            float x = r.X + i * pitch, on = GlassParts.Clamp01(share * cells - i);
            g.Quad(x + 1.4f, y, x + pitch, y, x + pitch - 1.4f, y + h, x, y + h, GlassInk.Line, 0.7f);
            if (on > 0f) g.Quad(x + 1.4f, y, x + pitch, y, x + pitch - 1.4f, y + h, x, y + h, ink, on);
        }
    }

    // The aircraft in metres, x to starboard, y aft of its middle; the port half is the same mirrored. Convex pieces, drawn as fans.
    private static readonly float[][] Skin =
    {
        new[] { 1.3f, 6.2f, 4.42f, 7.98f, 4.42f, 8.58f, 1.3f, 8.72f }, new[] { .40f, 6f, 1.34f, 6f, 1.30f, 9f, .46f, 9f },
        new[] { .74f, -5f, 3.16f, 1.25f, 3.16f, 2.5f, .70f, 2.5f }, new[] { .70f, .02f, 3.2f, 2.44f, 3.2f, 5.56f, .70f, 4.15f },
        new[] { 3.16f, 5.6f, 3.16f, 2.46f, 7.56f, -.72f, 7.9f, -.25f, 7.9f, .45f, 7.56f, .7f }, new[] { 0f, -10.2f, .32f, -8.32f, .68f, -5.9f, .80f, -3.35f, 0f, -3.35f },
        new[] { 0f, -3.5f, .80f, -3.5f, .88f, 3.6f, 1.35f, 6.3f, 0f, 6.3f }, new[] { 0f, 6.2f, .72f, 6.2f, .55f, 8.4f, .28f, 9.45f, 0f, 10.2f },
    };
    private static readonly float[] Bay = { .10f, -2f, .60f, -2f, .60f, 3.2f, .10f, 3.2f }, Nozzle = Skin[1];

    private static void Fan(GlassPainter g, float[] p, float cx, float cy, float sx, float sy, Rgba colour)
    {
        for (int i = 2; i + 3 < p.Length; i += 2)
            g.Quad(cx + p[0] * sx, cy + p[1] * sy, cx + p[i] * sx, cy + p[i + 1] * sy, cx + p[i + 2] * sx, cy + p[i + 3] * sy, cx + p[i + 2] * sx, cy + p[i + 3] * sy, colour);
    }

    private void Scope(GlassPainter g, GlassData d, float cx, float cy, float r)
    {
        GlassInk skin = Level == GlassLevel.Warning ? GlassInk.Warning : Stealth == "EXPOSED" ? GlassInk.Caution : GlassInk.Accent;
        for (int i = 4; i > 0; i--) g.Dot(cx, cy, r * 0.88f * i / 4f, skin, 0.035f);
        // The shield fills from under the tail up both sides and closes over the nose at full charge.
        float ring = r - 1.6f, reach = 180f * GlassParts.Clamp01(Shield);
        g.Ring(cx, cy, ring, GlassInk.Line, 2.2f);
        GlassInk guard = ShieldFiring || Shield < 0.3f ? GlassInk.Caution : GlassInk.Info;
        g.Arc(cx, cy, ring, 180f - reach, 180f + reach, guard, 2.2f);
        for (int i = 0; i < 36; i++)
        {
            double t = i * System.Math.PI / 18.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t), len = i % 9 == 0 ? 4.4f : i % 3 == 0 ? 2.8f : 1.4f, from = r - 4.4f;
            g.Line(cx + x * from, cy + y * from, cx + x * (from - len), cy + y * (from - len), i % 9 == 0 ? GlassInk.Data : GlassInk.Label, i % 9 == 0 ? GlassRules.Line : GlassRules.Hair, i % 3 == 0 ? 1f : 0.6f);
        }

        float k = r * 0.60f / 10.2f;
        for (int side = -1; side <= 1; side += 2)
        {
            if (side < 0 ? DeadLeft : DeadRight) continue;
            float x = cx + side * 0.88f * k, y = cy + 8.9f * k, len = d.Throttle * r * (Reheat ? 0.30f : 0.16f), half = 0.62f * k;
            for (int i = 3; i > 0; i--) g.Triangle(x - half, y, x + half, y, x, y + len * i / 3f, Reheat ? GlassInk.Caution : GlassInk.Info, 0.35f);
        }
        Rgba line = g.Colour(skin), ground = g.Colour(GlassInk.Ground);
        var deep = new Rgba(ground.R + (line.R - ground.R) * 0.34f, ground.G + (line.G - ground.G) * 0.34f, ground.B + (line.B - ground.B) * 0.34f, line.A);
        // Edges first and the skin over them: what is left is the outline of the whole aircraft.
        for (int pass = 0; pass < 2; pass++)
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < Skin.Length; i++)
                {
                    float[] p = Skin[i];
                    if (pass == 1) { Fan(g, p, cx, cy, side * k, k, deep); continue; }
                    for (int j = 0; j < p.Length; j += 2)
                    {
                        int n = (j + 2) % p.Length;
                        g.Line(cx + p[j] * side * k, cy + p[j + 1] * k, cx + p[n] * side * k, cy + p[n + 1] * k, skin, 1.1f);
                    }
                }
        if (DeadLeft) Fan(g, Nozzle, cx, cy, -k, k, g.Colour(GlassInk.Warning));
        if (DeadRight) Fan(g, Nozzle, cx, cy, k, k, g.Colour(GlassInk.Warning));
        if (BaysOpen) { Fan(g, Bay, cx, cy, -k, k, g.Colour(GlassInk.Caution)); Fan(g, Bay, cx, cy, k, k, g.Colour(GlassInk.Caution)); }
        g.Dot(cx, cy - 5.6f * k, 1.1f, GlassInk.Data);

        for (int i = d.ThreatCount - 1; i >= 0; i--)
        {
            // An arrowhead on its bearing, nearer to the aircraft the nearer it is.
            double t = d.Threats[i].Bearing * System.Math.PI / 180.0;
            float near = 1f - (float)System.Math.Sqrt(GlassParts.Clamp01(d.Threats[i].Range / 12000f)), at = r * (0.82f - 0.34f * near);
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t), s = i == 0 ? 5f : 3.4f, half = i == 0 ? 15f : 6f;
            g.Arc(cx, cy, ring, d.Threats[i].Bearing - half, d.Threats[i].Bearing + half, GlassInk.Warning, 3.2f);
            float mx = cx + x * at, my = cy + y * at;
            g.Quad(mx - x * s, my - y * s, mx + x * s * 0.55f - y * s * 0.72f, my + y * s * 0.55f + x * s * 0.72f, mx + x * s * 0.16f, my + y * s * 0.16f,
                mx + x * s * 0.55f + y * s * 0.72f, my + y * s * 0.55f - x * s * 0.72f, GlassInk.Warning);
        }
    }
}

/// <summary>The left glass: an arc for each engine round the throttle, the fuel as a tube, the engines' mode in a word.</summary>
internal sealed class Hx42PowerPage : GlassPage
{
    public override string Code => "PWR";
    public override string Title => "POWER";

    public string Mode = "CRUISE";
    public bool Reheat;

    public override void Sample(int state) { Reheat = state == 1; Mode = state == 1 ? "AFTERBURNER" : "SUPERCRUISE"; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        const float foot = 9f;
        float r = System.Math.Min((a.H - foot) * 0.5f, a.W * 0.28f) - 1f, cx = a.X + r + 2f, cy = a.Y + (a.H - foot) * 0.5f;
        bool failed = false;
        for (int side = 0; side < 2; side++)
        {
            // Both climb from the bottom to the top.
            bool there = side < d.EngineCount;
            float thrust = there ? GlassParts.Clamp01(d.Engines[side].Thrust) : 0f, s = side == 0 ? 1f : -1f;
            bool dead = there && d.Engines[side].Failed;
            failed |= dead;
            float from = 180f + s * 12f, to = 180f + s * 168f, now = from + (to - from) * thrust;
            g.Arc(cx, cy, r - 1.4f, System.Math.Min(from, to), System.Math.Max(from, to), dead ? GlassInk.Warning : GlassInk.Line, 2.8f, dead ? 0.5f : 0.8f);
            if (!dead) g.Arc(cx, cy, r - 1.4f, System.Math.Min(from, now), System.Math.Max(from, now), Reheat ? GlassInk.Caution : GlassInk.Accent, 2.8f);
        }
        g.Number(cx, cy - 1f, d.Throttle * 100f, 0, System.Math.Min(GlassRules.Large, r * 0.55f), GlassInk.Data, GlassAlign.Centre);
        if (r > 15f) g.Text(cx, cy + r * 0.5f, "THR", GlassRules.Small, GlassInk.Label, GlassAlign.Centre);

        // Fuel: a tube of cells with its figure
        GlassInk fuel = GlassParts.FuelInk(d.Fuel);
        var tube = new GlassRect(a.Right - 7f, a.Y + 1f, 6f, a.H - foot - 2f);
        const int cells = 10;
        for (int i = 0; i < cells; i++)
        {
            float h = tube.H / cells, y = tube.Bottom - (i + 1) * h;
            g.Fill(tube.X, y + 0.5f, tube.W, h - 1f, GlassInk.Line, 0.6f);
            float on = GlassParts.Clamp01(d.Fuel * cells - i);
            if (on > 0f) g.Fill(tube.X, y + 0.5f, tube.W, h - 1f, fuel == GlassInk.Data ? GlassInk.Info : fuel, on);
        }
        float right = tube.X - 2.5f, room = right - cx - r - 2f;
        // name, figure and time under each other with even room between them, however low the page is
        float time = tube.Bottom - 2.6f, middle = System.Math.Min(a.Y + 14f, time - 0.55f * (GlassRules.Large + GlassRules.Small));
        g.Text(right, System.Math.Min(a.Y + 5f, middle - 0.55f * (GlassRules.Large + GlassRules.Small)), "FUEL", GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        g.Number(right, middle, d.Fuel * 100f, 0, GlassRules.Large, fuel, GlassAlign.Right, false, 0, null, room);
        g.Clock(right, time, d.Endurance, GlassRules.Small, GlassInk.Label, GlassAlign.Right, false);

        g.Text(a.MidX, a.Bottom - 3.6f, failed ? "ENGINE OUT" : Mode, GlassRules.Value, failed ? GlassInk.Warning : Reheat ? GlassInk.Caution : GlassInk.Data, GlassAlign.Centre, a.W - 4f);
    }
}

/// <summary>The right glass: the weapon in hand large with its rounds drawn, the others under it.</summary>
internal sealed class Hx42ArmsPage : GlassPage
{
    public override string Code => "ARM";
    public override string Title => "ARMS";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        int chosen = -1;
        for (int i = 0; i < d.StoreCount; i++) if (d.Stores[i].Selected) chosen = i;
        GlassRect hero = a.Top(a.H * 0.56f);
        g.Fill(hero, GlassInk.Info, chosen >= 0 ? 0.13f : 0.04f);
        g.Fill(hero.X, hero.Y, 1.6f, hero.H, chosen >= 0 ? GlassInk.Info : GlassInk.Off);
        if (chosen < 0) g.Text(hero.MidX, hero.MidY, "SAFE", GlassRules.Large, GlassInk.Normal, GlassAlign.Centre);
        else
        {
            GlassStore s = d.Stores[chosen];
            GlassInk ink = s.Count <= 0 ? GlassInk.Warning : GlassInk.Data;
            float number = g.Measure(s.Count > 99 ? "000" : "00", GlassRules.Large, GlassFace.Number);
            g.Number(hero.Right - 2f, hero.Y + hero.H * 0.32f, s.Count, 0, GlassRules.Large, ink, GlassAlign.Right, false, 0, null, number);
            g.Text(hero.X + 4f, hero.Y + hero.H * 0.32f, s.Name, GlassRules.Value, GlassInk.Info, GlassAlign.Left, hero.W - number - 10f);
            float y = hero.Bottom - hero.H * 0.24f, w = hero.W - 8f;
            if (s.Full > 12 || s.Full <= 0) GlassParts.Bar(g, new GlassRect(hero.X + 4f, y - 1.4f, w, 2.8f), s.Full > 0 ? s.Count / (float)s.Full : 0f, GlassInk.Info);
            else
                for (int i = 0; i < s.Full; i++)
                {
                    float len = System.Math.Min(13f, w / s.Full - 2f), x = hero.X + 4f + i * (len + 2f);
                    Missile(g, x, y, len, i < s.Count ? GlassInk.Data : GlassInk.Off);
                }
        }
        GlassRect rest = a.AfterTop(a.H * 0.56f, 1.6f);
        int rows = System.Math.Max(1, (int)(rest.H / 7f)), at = 0;
        for (int i = 0; i < d.StoreCount && at < rows; i++)
        {
            if (i == chosen) continue;
            GlassStore s = d.Stores[i];
            GlassRect r = rest.Row(at++, rows, 0f);
            GlassInk ink = s.Count <= 0 && s.Full > 0 ? GlassInk.Off : GlassInk.Data;
            float number = g.Measure("000", GlassRules.Text, GlassFace.Number);
            g.Text(r.X + 4f, r.MidY, s.Name, GlassRules.Small, ink == GlassInk.Data ? GlassInk.Label : ink, GlassAlign.Left, r.W - number - 8f);
            g.Number(r.Right - 2f, r.MidY, s.Count, 0, GlassRules.Text, ink);
        }
    }

    private static void Missile(GlassPainter g, float x, float y, float len, GlassInk ink)
    {
        float h = System.Math.Max(0.7f, len * 0.09f);
        g.Fill(x, y - h, len * 0.86f, 2f * h, ink);
        g.Triangle(x + len * 0.86f, y - h, x + len, y, x + len * 0.86f, y + h, ink);
        g.Triangle(x, y - h * 3f, x + len * 0.2f, y - h, x, y - h, ink);
        g.Triangle(x, y + h * 3f, x + len * 0.2f, y + h, x, y + h, ink);
        g.Triangle(x + len * 0.45f, y - h * 2.4f, x + len * 0.62f, y - h, x + len * 0.45f, y - h, ink);
        g.Triangle(x + len * 0.45f, y + h * 2.4f, x + len * 0.62f, y + h, x + len * 0.45f, y + h, ink);
    }
}
