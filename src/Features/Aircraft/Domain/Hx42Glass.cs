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
        top: "-1 1000 -33 873 -43 868 -43 839 -67 751 -80 607 -95 561 -95 508 -324 -53 -325 -188 -304 -235 -317 -236 -740 72 -775 33 -775 -53 -765 -72 -751 -73 -747 -87 -729 -92 -549 -297 -549 -308 -540 -308 -500 -352 -500 -363 -491 -363 -451 -415 -371 -489 -367 -540 -401 -635 -403 -705 -433 -725 -433 -803 -415 -807 -412 -817 -400 -811 -361 -821 -359 -833 -343 -827 -305 -837 -304 -848 -303 -841 -252 -849 -251 -860 -232 -853 -155 -871 -155 -859 -143 -857 -125 -871 -125 -949 -80 -903 -68 -903 -57 -921 -19 -909 3 -1000 41 -807 53 -808 59 -912 143 -856 155 -857 155 -871 232 -853 251 -860 252 -849 303 -841 304 -848 305 -837 343 -827 359 -833 361 -821 400 -811 412 -817 415 -807 433 -803 433 -725 403 -705 401 -635 367 -540 371 -489 451 -415 491 -363 500 -363 501 -351 540 -308 549 -308 549 -297 729 -92 747 -87 753 -72 765 -72 775 -53 775 33 740 72 320 -235 304 -235 325 -188 324 -53 95 508 95 561 80 607 67 751 43 839 43 868 35 869 -1 1000;189 -580 224 -579 284 -604 288 -627 273 -628 191 -593 189 -580;-189 -581 -191 -593 -273 -628 -288 -627 -284 -604 -223 -579 -189 -581;92 -1 167 0 176 -28 103 -29 92 -1;-176 -28 -167 0 -92 -1 -103 -29 -176 -28;143 -60 192 -59 201 -87 160 -88 143 -71 143 -60;-201 -87 -192 -59 -143 -60 -143 -71 -160 -88 -201 -87;-76 328 -79 -1 -65 -3 -65 -97 -104 -385 104 -387 65 -97 65 -3 79 -1 76 327 -76 328;-67 -3 -287 -217 -289 -251;-309 -240 -272 -384 -284 -603;-220 -577 -113 -585 -127 -528 -111 -527 -117 -461",
        side: "-1000 -32 -887 -44 -888 -59 -945 -63 -587 -64 -307 -91 -303 -103 -279 -93 336 -99 503 -92 512 -100 553 -83 775 -75 797 -85 801 -73 1000 -64 791 15 613 47 529 51 405 47 329 35 -57 32 -56 45 72 91 17 103 -71 99 -368 24 -393 24 -419 33 -423 24 -471 32 -636 96 -741 97 -769 77 -768 63 -779 61 -775 49 -787 47 -780 28 -693 17 -693 4 -912 -13 -916 -21 -1000 -32;329 33 329 -15 447 -13 448 5 565 4 544 -24 331 -36 329 -97;815 -72 816 -8 571 31 329 33;-79 32 -123 20 0 -7 -100 -19 -89 -28 188 -27 328 -9;-387 -37 -385 -84;13 -88 -11 -75 0 -56 -387 -37;-779 35 -545 -16 -421 12;-715 84 -689 35 -779 35;-101 71 -403 -12 -581 -25 -265 -25 -260 -4 53 96;-388 -32 -732 -49;75 -39 75 -51 492 -17",
        front: "-1000 133 -999 125 -860 88 -852 79 -821 77 -733 53 -724 43 -703 45 -647 29 -635 17 -616 21 -555 4 -541 -9 -521 -5 -409 -37 -411 -49 -560 -61 -421 -56 -412 -71 -327 -75 -188 -60 -164 -112 -1 -133 164 -112 188 -60 327 -75 412 -71 421 -56 560 -61 411 -48 411 -37 521 -5 541 -9 576 11 615 21 635 17 651 31 703 45 724 43 732 53 852 79 860 88 1000 127 1000 133 465 4 449 39 517 125 436 41 396 39 355 -9 215 4 185 15 137 13 119 27 65 33 45 59 17 64 -45 59 -65 33 -119 27 -136 13 -185 15 -215 4 -355 -9 -392 36 -436 41 -517 125 -449 39 -465 4 -1000 133;-116 -15 -67 -109;64 -112 116 -23 59 32 39 -4 64 -47 57 -61 -7 -95 -64 -47 -39 -15 -59 32 -116 -15");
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
