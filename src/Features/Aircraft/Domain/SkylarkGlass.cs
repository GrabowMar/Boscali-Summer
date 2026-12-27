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
            new CockpitGlassScreen("SkylarkBootPane", 40f, 25f, 72f),
            new CockpitGlassScreen("SkylarkFlightStrip", 46.5f, 9.2f, 74f, "DRV", "SYS", "STO", "ENG"),
        },
        () => new GlassPage[] { new SkylarkDrivePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 8.23f, length: 11.63f,
        top: "-1 1000 -3 940 -12 929 -12 897 -35 811 -63 784 -56 743 -61 707 -157 537 -179 537 -195 571 -248 624 -312 651 -391 651 -440 631 -512 564 -537 503 -537 429 -507 359 -457 309 -407 288 -313 281 -252 307 -195 361 -172 413 -155 417 -129 409 -125 392 -153 165 -165 129 -212 64 -236 1 -653 -240 -672 -244 -701 -269 -708 -428 -703 -441 -669 -455 -597 -444 -577 -423 -237 -363 -176 -455 -131 -505 -131 -543 -183 -579 -255 -607 -268 -604 -288 -552 -340 -500 -400 -475 -483 -472 -544 -497 -603 -553 -629 -617 -629 -695 -603 -760 -551 -812 -484 -841 -407 -841 -341 -815 -289 -763 -259 -704 -183 -717 -108 -761 -161 -853 -183 -872 -175 -980 -149 -980 -141 -956 -100 -924 1 -932 93 -923 136 -951 149 -980 164 -984 179 -973 183 -872 161 -853 108 -769 127 -744 183 -717 259 -704 289 -763 341 -815 405 -841 483 -841 564 -800 603 -760 629 -695 629 -617 603 -553 551 -501 483 -472 409 -472 340 -500 288 -552 267 -607 247 -607 193 -584 127 -536 131 -505 176 -455 232 -367 248 -361 577 -423 600 -444 663 -456 707 -435 708 -297 701 -269 672 -244 651 -239 231 8 216 56 165 129 153 165 127 405 148 416 172 413 195 361 252 307 315 281 391 281 457 309 509 363 537 429 537 503 509 571 456 624 392 651 313 651 248 624 195 571 179 537 157 537 61 707 55 741 63 753 63 784 36 805 12 896 12 929 3 940 -1 1000;155 36 151 -160 177 -189 176 -292 667 -377 661 -244;-661 -244 -667 -377 -176 -292 -177 -189 -151 -160 -155 36",
        side: "-976 193 -968 157 -953 141 -887 0 -892 -16 -927 -31 -924 -75 -885 -83 -867 -112 -796 -131 -699 -113 -643 -124 -619 -143 -596 -133 -540 -149 -483 -153 -467 -185 -456 -189 -396 -168 -265 -183 -192 -209 -133 -208 -88 -187 129 -189 259 -177 284 -191 313 -172 677 -123 696 -132 696 -169 711 -180 760 -167 929 -169 929 -147 785 -149 771 -140 769 -123 780 -111 1000 -92 915 -89 677 -55 655 -47 643 -8 503 -7 473 15 429 15 267 64 60 93 -84 93 -107 103 -139 88 -179 91 -248 79 -296 112 -309 104 -309 81 -319 71 -351 79 -375 63 -527 41 -545 52 -549 67 -540 77 -484 83 -472 136 -480 159 -620 160 -656 183 -693 160 -831 160 -859 181 -867 204 -889 211 -961 204 -976 193;152 -109 63 -52 -27 -35 -252 -40 -331 -131 -316 -141 -216 -135 -187 -155 -3 -152 139 -133 152 -109",
        front: "-975 -105 -963 -129 -960 -207 -747 -199 -731 -211 -735 -239 -712 -251 -688 -237 -696 -209 -687 -199 -463 -191 -444 -207 -455 -239 -431 -249 -409 -237 -424 -205 -416 -193 -367 -188 -335 -217 -171 -217 -113 -261 -41 -272 -25 -291 0 -297 25 -291 41 -272 113 -261 171 -217 335 -217 367 -188 416 -193 424 -205 409 -237 431 -249 455 -239 444 -207 463 -191 687 -199 696 -209 688 -237 712 -251 732 -243 731 -211 747 -199 960 -207 963 -129 975 -113 963 -89 959 0 932 -11 543 -5 499 24 449 -4 257 3 232 57 233 72 329 141 356 137 385 113 413 108 597 107 617 75 629 71 667 108 869 113 884 149 889 216 875 227 676 227 631 259 581 227 352 224 255 196 244 157 188 107 168 103 160 125 259 284 252 297 133 115 120 108 91 116 75 131 19 136 0 149 -19 136 -75 131 -91 116 -128 111 -251 297 -261 291 -159 124 -167 101 -188 107 -244 157 -253 196 -352 224 -581 227 -628 259 -676 227 -881 225 -889 216 -879 124 -869 113 -667 108 -628 71 -597 107 -413 108 -385 113 -356 137 -336 143 -237 77 -232 57 -248 33 -249 11 -264 1 -449 -4 -497 24 -543 -5 -932 -11 -959 0 -963 -89 -975 -105;-943 -39 -927 -27 -824 -27 -809 -33 -767 -28 -757 -39 -748 -107 -739 -121 -536 -127 -523 -133 -512 -163 -521 -173 -933 -191 -943 -180 -943 -39;943 -39 943 -180 933 -191 521 -173 512 -163 520 -137 536 -127 739 -121 748 -107 757 -41 768 -28 809 -33 824 -27 927 -27 943 -39");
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
    private static readonly float[] X = { -0.36f, 0.36f, -0.46f, 0.46f }, Y = { 0.47f, 0.47f, -0.64f, -0.64f };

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
