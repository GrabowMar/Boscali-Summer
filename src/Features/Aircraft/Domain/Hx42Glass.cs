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
            new CockpitGlassScreen("Tacscreen", 15f, 10.3f, 86f),
            new CockpitGlassScreen("CenterSysDisplay", 40f, 17.1f, 61f, "SIT", "FLT") { Clear = 0.22f },
            new CockpitGlassScreen("LeftSysDisplay", 15f, 13.4f, 64f, "ENG", "SYS") { Clear = 0.25f },
            new CockpitGlassScreen("RightSysDisplay", 15f, 13.4f, 64f, "STO", "SYS") { Clear = 0.25f },
        },
        () => new GlassPage[] { new Hx42SituationPage() });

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
    public bool ShieldFiring;

    public override void Sample(int state)
    {
        Shield = state == 1 ? 0.2f : 0.72f;
        Flares = state == 1 ? 6 : 48;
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
        float left = System.Math.Min(a.H * 1.25f, a.W * 0.34f);
        GlassRect ring = a.Left(left), rest = a.AfterLeft(left);
        g.Fill(ring, GlassInk.Card);
        float r = System.Math.Min(ring.W, ring.H) * 0.5f - 4f;
        // The shield is a ring round the aircraft, as long as its charge.
        g.Ring(ring.MidX, ring.MidY, r, GlassInk.Line, 2f);
        g.Arc(ring.MidX, ring.MidY, r, 0f, 360f * GlassParts.Clamp01(Shield), ShieldFiring ? GlassInk.Caution : GlassInk.Info, 2f);
        CockpitOutline.Draw(g, d.Spec.Outline.Top, ring.MidX, ring.MidY, r * 0.66f, GlassInk.Accent, GlassRules.Thin);
        GlassParts.Threats(g, d, ring.MidX, ring.MidY, r - 2f);

        GlassRect plate = rest.Top(rest.H * 0.52f), row = rest.AfterTop(rest.H * 0.52f);
        GlassInk ink = GlassRules.Ink(Level);
        bool full = Level == GlassLevel.Warning;
        g.Fill(plate, full ? ink : GlassInk.Card);
        if (!full) g.Box(plate.X, plate.Y, plate.W, plate.H, Level == GlassLevel.Caution ? ink : GlassInk.Line, GlassRules.Line);
        GlassInk on = full ? GlassInk.Dark : ink;
        float cap = System.Math.Min(GlassRules.Huge, plate.H * 0.42f), figure = float.IsNaN(Figure) ? 0f : plate.W * 0.42f;
        g.Text(plate.X + 5f, plate.MidY, Word, cap, on, GlassAlign.Left, plate.W - figure - 10f);
        if (figure > 0f) g.Number(plate.Right - 5f, plate.Y + plate.H * 0.36f, Figure, Decimals, cap, full ? GlassInk.Dark : GlassInk.Data, GlassAlign.Right, false, 0, Unit, figure);
        if (Note != null) g.Text(plate.Right - 5f, figure > 0f ? plate.Bottom - 6.5f : plate.MidY, Note, GlassRules.Text, full ? GlassInk.Dark : GlassInk.Label, GlassAlign.Right, plate.W * 0.45f);

        GlassParts.State(g, row.Column(0, 4), "ENGINES", Engine, GlassInk.Data);
        GlassParts.Value(g, row.Column(1, 4), "FLARES", Flares, 0, null, Flares == 0 ? GlassInk.Warning : Flares < 16 ? GlassInk.Caution : GlassInk.Data);
        if (ShieldFiring) GlassParts.State(g, row.Column(2, 4), "SHIELD", "FIRING", GlassInk.Caution);
        else GlassParts.Value(g, row.Column(2, 4), "SHIELD", Shield * 100f, 0, "%", Shield < 0.3f ? GlassInk.Off : GlassInk.Info);
        GlassParts.State(g, row.Column(3, 4), "STEALTH", Stealth, Stealth == "HIDDEN" ? GlassInk.Normal : GlassInk.Caution);
    }
}
