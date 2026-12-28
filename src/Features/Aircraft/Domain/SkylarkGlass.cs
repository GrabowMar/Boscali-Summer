using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the VS-4: its outline, its self-test, what each screen shows.</summary>
internal static class SkylarkGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_Skylark", "VS-4", "SKYLARK", 0x63D6D0, Outline(),
        new[]
        {
            "BUS|HIGH VOLTAGE, BATTERY",
            "CONTROLS|FAN VANES, CANARDS",
            "FANS|FOUR DUCTS, TILT DRIVES",
            "TURBINE|GENERATOR SET",
            "COIL GUN|CAPACITORS",
            "MAST|MOTOR AND LINK",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            // Only for the boot, before the curved main screen with the game's own pages.
            new CockpitGlassScreen("SkylarkBootPane", 33f, 20.5f, 86f),
            new CockpitGlassScreen("SkylarkBootPane_L", 18f, 20f, 87f),
            new CockpitGlassScreen("SkylarkBootPane_R", 18f, 20f, 87f),
            new CockpitGlassScreen("SkylarkFlightStrip", 46.5f, 9.2f, 83f, "DRV", "SYS", "STO", "ENG"),
        },
        () => new GlassPage[] { new SkylarkDrivePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 8.23f, length: 11.63f,
        top: "-1 1000 -3 932 -35 811 -63 784 -56 743 -61 707 -177 505 -188 501 -203 509 -239 576 -292 632 -364 660 -440 663 -519 627 -569 577 -597 507 -600 429 -556 341 -515 300 -443 272 -363 271 -293 301 -239 353 -219 401 -200 423 -131 411 -125 392 -153 165 -165 129 -212 64 -236 1 -653 -240 -672 -244 -701 -269 -708 -297 -708 -428 -699 -444 -633 -461 -593 -441 -577 -423 -244 -361 -232 -367 -176 -455 -136 -497 -127 -536 -183 -579 -280 -624 -308 -597 -332 -547 -385 -491 -457 -463 -537 -461 -607 -492 -663 -548 -691 -617 -692 -697 -661 -767 -609 -821 -536 -851 -455 -852 -388 -823 -331 -768 -311 -720 -289 -696 -183 -717 -108 -761 -161 -853 -183 -872 -175 -980 -149 -980 -141 -956 -100 -924 -39 -939 24 -940 93 -923 136 -951 149 -980 164 -984 179 -973 183 -872 161 -853 108 -769 127 -744 183 -717 291 -697 337 -773 385 -823 453 -849 533 -853 625 -805 664 -765 691 -696 691 -615 661 -547 605 -489 535 -463 455 -461 387 -492 331 -545 311 -593 287 -623 185 -580 127 -536 131 -505 176 -455 232 -367 248 -361 577 -423 627 -460 652 -460 707 -435 708 -297 701 -269 672 -244 651 -239 236 1 212 64 165 129 153 165 125 391 131 411 200 423 239 356 295 299 364 272 445 271 513 301 569 355 597 427 600 503 568 576 515 632 433 661 368 661 287 625 240 579 201 508 177 505 61 707 55 741 63 753 63 784 36 805 3 932 -1 1000;155 36 151 -160 177 -189 176 -292 667 -377 661 -244;-661 -244 -667 -377 -176 -292 -177 -189 -151 -160 -155 36",
        side: "-976 193 -968 157 -953 141 -887 0 -892 -16 -928 -32 -924 -77 -885 -83 -867 -112 -796 -131 -699 -113 -643 -124 -619 -143 -596 -133 -540 -149 -483 -153 -467 -185 -456 -189 -427 -175 -324 -177 -272 -209 -140 -209 -88 -187 129 -189 259 -177 284 -191 313 -172 677 -123 707 -131 716 -152 727 -156 765 -147 837 -149 852 -139 845 -112 855 -101 1000 -92 915 -89 677 -55 661 -43 663 -11 655 -1 497 0 473 13 429 15 243 69 60 93 -83 93 -108 104 -139 88 -179 91 -248 79 -296 112 -309 104 -309 81 -319 71 -351 79 -381 61 -529 44 -553 59 -556 76 -529 88 -469 89 -461 109 -461 145 -469 155 -625 156 -656 171 -688 156 -827 156 -859 181 -871 207 -924 209 -968 203 -976 193;152 -109 63 -52 -27 -35 -252 -40 -328 -127 -232 -153 -37 -153 139 -133 152 -109",
        front: "-979 209 -972 129 -957 119 -743 119 -699 97 -661 119 -435 123 -421 149 -391 153 -329 141 -232 69 -248 13 -264 1 -531 0 -571 23 -611 0 -837 0 -877 -11 -932 -11 -959 0 -963 -89 -975 -105 -963 -129 -960 -207 -912 -208 -907 -224 -913 -243 -896 -255 -871 -249 -873 -215 -857 -203 -573 -195 -547 -209 -519 -192 -367 -188 -335 -217 -171 -217 -141 -243 -149 -284 -133 -296 -105 -292 -93 -268 -81 -263 -41 -272 -25 -291 0 -297 25 -291 41 -272 81 -263 93 -268 101 -289 127 -297 149 -284 140 -260 143 -240 171 -217 335 -217 367 -188 519 -192 548 -211 575 -195 848 -201 871 -209 867 -243 889 -256 913 -243 907 -224 912 -208 960 -207 963 -129 975 -105 963 -89 959 0 932 -11 863 -9 839 0 611 0 572 23 531 0 264 1 248 13 232 69 329 141 391 153 423 149 436 123 661 119 697 97 743 119 964 120 977 163 979 209 971 219 743 220 703 243 660 220 433 220 413 212 352 224 251 193 244 157 175 101 160 111 160 125 259 284 252 297 133 115 120 108 91 116 75 131 28 136 15 159 0 165 -15 159 -28 136 -75 131 -91 116 -128 111 -251 297 -261 291 -159 124 -167 101 -188 107 -244 157 -253 196 -352 224 -413 212 -433 220 -660 220 -703 243 -743 220 -964 220 -979 209;943 -39 943 -180 933 -191 372 -168 356 -156 357 -113 367 -103 529 -101 575 -123 612 -101 827 -101 841 -91 847 -39 856 -28 927 -27 943 -39;-943 -39 -927 -27 -856 -28 -847 -39 -841 -91 -827 -101 -612 -101 -575 -123 -559 -121 -529 -101 -373 -101 -357 -113 -356 -156 -372 -168 -927 -192 -943 -180 -943 -39");
}

/// <summary>The drive at a glance: where the four fans point and how they are, height, climb, battery, mast.</summary>
internal sealed class SkylarkDrivePage : GlassPage
{
    public override string Code => "DRV";
    public override string Title => "DRIVE";

    public float FanAngle, Charge = 1f;
    public string Mode = "PLANE", Power = "HYBRID", Mast = "STOWED";
    public GlassLevel ModeLevel, PowerLevel, MastLevel;
    /// <summary>Front left, front right, rear left, rear right, 0 to 1.</summary>
    public readonly float[] Fans = { 1f, 1f, 1f, 1f };

    // Where the ducts stand in the outline.
    private static readonly float[] X = { -0.40f, 0.40f, -0.50f, 0.50f }, Y = { 0.47f, 0.47f, -0.66f, -0.66f };

    public override void Sample(int state)
    {
        FanAngle = state == 0 ? 90f : 170f;
        Charge = state == 1 ? 0.08f : 0.64f;
        Mode = state == 0 ? "DRONE" : "BRAKE";
        ModeLevel = state == 0 ? GlassLevel.None : GlassLevel.Caution;
        Power = state == 1 ? "BATTERY ONLY" : "HYBRID";
        PowerLevel = state == 1 ? GlassLevel.Caution : GlassLevel.None;
        Mast = state == 0 ? "UP" : "MOVING";
        MastLevel = state == 0 ? GlassLevel.Normal : GlassLevel.Caution;
        if (state == 1) { Fans[1] = 0f; Fans[2] = 0.5f; }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float w = a.H * 1.95f;
        GlassRect fans = a.Left(w), rest = a.AfterLeft(w);
        g.Fill(fans, GlassInk.Card);
        float r = a.H * 0.5f - 3f, cx = fans.X + r + 4f, cy = fans.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r, GlassInk.Accent, GlassRules.Hair, 1f, 0.75f);
        for (int i = 0; i < 4; i++)
        {
            float health = Fans[i];
            GlassInk ink = health <= 0.01f ? GlassInk.Warning : health < 0.75f ? GlassInk.Caution : GlassInk.Normal;
            float x = cx + X[i] * r, y = cy - Y[i] * r;
            if (health <= 0.01f) { g.Line(x - 3f, y - 3f, x + 3f, y + 3f, ink, GlassRules.Bold); g.Line(x - 3f, y + 3f, x + 3f, y - 3f, ink, GlassRules.Bold); }
            else g.Dot(x, y, 2.6f, ink);
        }
        // The tilt from the side: 0 blows aft, 90 down, 170 forward to brake.
        float px = fans.Right - 23f, py = fans.Y + 13f, len = a.H - 22f;
        double t = FanAngle * System.Math.PI / 180.0;
        float nx = (float)System.Math.Cos(t), ny = (float)System.Math.Sin(t);
        float reach = System.Math.Min(len, 18f);
        g.Arc(px, py, reach, 90f, 270f, GlassInk.Line, 1.4f);
        g.Line(px, py, px + nx * reach, py + ny * reach, GlassInk.Data, 2.4f);
        g.Dot(px, py, 2.4f, GlassInk.Label);
        g.Number(fans.Right - 4f, fans.Bottom - 8f, FanAngle, 0, GlassRules.Large, GlassInk.Data, GlassAlign.Right, false, 0, "°");

        GlassParts.State(g, rest.Column(0, 5).Row(0, 2), "FANS", Mode, GlassRules.Ink(ModeLevel, GlassInk.Info));
        GlassParts.State(g, rest.Column(0, 5).Row(1, 2), "MAST", Mast, GlassRules.Ink(MastLevel));
        GlassParts.Value(g, rest.Column(1, 5), "HEIGHT", d.HeightShown, !d.Imperial && d.Height < 100f ? 1 : 0, d.LengthUnit, GlassInk.Data, GlassRules.Huge);
        GlassParts.Value(g, rest.Column(2, 5), "CLIMB", d.ClimbShown, !d.Imperial && System.Math.Abs(d.Climb) < 100f ? 1 : 0, d.ClimbUnit, GlassInk.Data, GlassRules.Huge, true);
        GlassInk battery = Charge < 0.05f ? GlassInk.Warning : Charge < 0.15f ? GlassInk.Caution : GlassInk.Data;
        GlassRect cell = rest.Column(3, 5);
        GlassParts.Value(g, cell, "BATTERY", Charge * 100f, Charge < 0.1f ? 1 : 0, "%", battery, GlassRules.Huge);
        GlassParts.Bar(g, new GlassRect(cell.X, cell.Bottom - 2.2f, cell.W, 2.2f), Charge, battery == GlassInk.Data ? GlassInk.Accent : battery);
        GlassParts.State(g, rest.Column(4, 5).Row(0, 2), "POWER", Power, GlassRules.Ink(PowerLevel));
        GlassParts.Value(g, rest.Column(4, 5).Row(1, 2), "FUEL", d.Fuel * 100f, 0, "%", GlassParts.FuelInk(d.Fuel), GlassRules.Value);
    }
}
