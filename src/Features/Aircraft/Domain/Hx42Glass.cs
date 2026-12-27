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
            new CockpitGlassScreen("LeftSysDisplay", 11.2f, 10f, 64f, "PWR", "SYS", "ENG") { Clear = 0.2f },
            new CockpitGlassScreen("RightSysDisplay", 11.2f, 10f, 64f, "ARM", "SYS") { Clear = 0.2f },
        },
        () => new GlassPage[] { new Hx42SituationPage(), new Hx42PowerPage(), new Hx42ArmsPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 15.80f, length: 20.40f,
        top: "0 959 -15 948 -32 879 -44 861 -43 839 -67 749 -80 607 -95 561 -95 508 -324 -53 -323 -213 -336 -219 -731 65 -749 63 -775 32 -775 -49 -763 -69 -729 -95 -497 -360 -369 -493 -367 -540 -401 -635 -403 -701 -433 -729 -429 -801 -253 -853 -161 -869 -135 -864 -125 -875 -125 -913 -117 -923 -76 -904 -51 -917 -24 -913 0 -936 13 -928 31 -876 44 -876 57 -895 73 -899 133 -864 161 -869 253 -853 429 -801 433 -729 403 -701 401 -635 367 -540 369 -493 775 -49 775 32 749 63 732 65 333 -221 321 -216 324 -53 95 508 95 561 80 607 67 749 43 839 44 861 32 879 15 948 0 959;-68 327 -79 5 -65 -12 -65 -97 -103 -375 95 -385 103 -315 65 -97 65 -12 79 5 76 316 -68 327;-75 -16 -92 -19 -309 -247 -272 -384 -275 -597 -216 -577 -129 -591 -113 -580 -125 -537;125 -536 113 -580 129 -591 217 -577 275 -597 272 -385 309 -247 92 -19 75 -16;-91 -387 -105 -397 -125 -543 -97 -641 -51 -705 -52 -775 -15 -925;15 -925 52 -775 51 -705 96 -644 124 -559 105 -399;101 449 77 339;76 196 239 -167;-239 -167 -76 196;-77 339 -101 449;737 52 369 -245 323 -232 347 -344 351 -468 376 -461 380 -397 551 -227 591 -213 599 -183 708 -72 748 -76;-748 -76 -708 -72 -599 -183 -591 -212 -560 -217 -380 -397 -376 -461 -351 -468 -347 -344 -323 -232 -369 -245 -737 52;159 -589 159 -863;408 -723 400 -752 365 -776 315 -780 287 -635 159 -589;-159 -589 -287 -635 -315 -780 -365 -776 -400 -751 -408 -723;-159 -863 -159 -589;323 -780 345 -747 348 -705 401 -701;-401 -701 -349 -704 -345 -747 -323 -780;29 815 48 533 21 339 61 328;92 440 79 457;-79 555 -89 395;-21 340 -48 533 -29 816",
        side: "-948 -33 -941 -59 -927 -64 -587 -64 -319 -89 -295 -101 -273 -93 336 -99 491 -92 509 -99 556 -83 752 -75 791 -83 815 -72 923 -67 937 -56 929 -39 804 11 628 45 529 51 329 35 -8 33 -17 44 -13 59 32 83 28 99 17 103 -72 97 -372 24 -471 32 -639 96 -740 97 -768 75 -783 49 -781 33 -764 16 -773 -3 -900 -12 -948 -33;329 23 329 -87;815 -64 812 -8 548 32 344 33;-89 31 -104 20 -87 -37 -96 -57 -120 -55 -140 -24 -195 -28 -219 -49 -371 -32 -387 -73;-3 -84 8 -27 312 -16;-712 87 -699 19 -545 -16 -500 -13 -451 12;-107 69 -404 -12 -581 -25 -279 -27 -248 0 4 75;-516 -32 -732 -57;492 -17 224 -19;-225 -24 -268 -36;-72 -59 492 -17;15 -73 35 -85;280 -89 320 -73;-908 -36 -661 -29",
        front: "-1000 133 -999 125 -869 91 -852 79 -656 32 -635 17 -617 21 -581 12 -541 -9 -495 -12 -457 -23 -448 -33 -457 -52 -560 -61 -435 -56 -408 -71 -327 -75 -197 -60 -185 -65 -161 -111 -5 -129 161 -111 185 -65 197 -60 327 -75 408 -71 435 -56 560 -61 459 -52 449 -33 476 -17 523 -5 541 -9 576 11 617 21 635 17 651 31 705 45 724 43 737 55 852 79 869 91 1000 127 1000 133 468 5 449 37 517 125 440 45 397 39 348 -9 216 4 193 13 139 13 119 27 71 33 43 59 17 64 -43 59 -71 33 -119 27 -139 13 -193 13 -216 4 -348 -9 -399 40 -440 45 -517 125 -449 37 -467 5 -1000 133;-109 -7 -65 -109;64 -111 111 -19 104 0 57 24 40 -13 60 -53 25 -88 -5 -95 -60 -52 -40 -13 -53 21 -71 24 -109 -7");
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
        g.Text(right, a.Y + 5f, "FUEL", GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        g.Number(right, a.Y + 14f, d.Fuel * 100f, 0, GlassRules.Large, fuel, GlassAlign.Right, false, 0, null, room);
        g.Clock(right, tube.Bottom - 3.4f, d.Endurance, GlassRules.Small, GlassInk.Label, GlassAlign.Right, false);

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
