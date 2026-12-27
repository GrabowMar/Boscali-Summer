using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the FS-76: its outline, its self-test, what each screen shows.</summary>
internal static class Fs76Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_FS76BlackKite", "FS-76", "BLACK KITE", 0x7FD6C2, Outline(),
        new[]
        {
            "BUS|MAIN AND STANDBY",
            "FINS|TWO, FOLDING FLAT",
            "ENGINES|TWO, TEN VANES EACH",
            "REFLECTORS|TWO, WITH THE GEAR",
            "INFRARED|WINDOW UNDER THE NOSE",
            "BAY|DOOR THAT TURNS OVER",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 21.6f, 15.3f, 100f),
            new CockpitGlassScreen("Display_L", 15.8f, 12.6f, 102f, "FLT", "ENG", "STO"),
            new CockpitGlassScreen("Display_S", 11f, 11.4f, 110f, "FLT"),
            new CockpitGlassScreen("Display_R", 15.8f, 12.6f, 102f, "KITE", "SYS", "STO"),
        },
        () => new GlassPage[] { new Fs76ShapePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 11.78f, length: 18.41f,
        top: "-11 1000 -13 927 -23 895 -37 900 -39 839 -179 351 -640 -200 -619 -265 1 -1000 619 -265 640 -199 179 351 39 839 37 901 35 893 23 895 13 927 11 1000 8 973 -9 975 -11 1000;-163 77 -204 -76 -205 -756;-189 -765 -153 -735 -19 -896 -49 -943;49 -943 19 -896 157 -731 189 -765;205 -756 204 -76 153 77 0 -144 -163 77;-179 351 -249 141 -235 57 -204 -3;4 -131 15 -89;204 -72 204 -3 235 57 249 141 220 251 188 292 180 349 55 357 41 372 17 359 -41 372 -55 357 -179 351;209 -75 460 -371 572 -236 612 -272;-612 -272 -572 -236 -460 -371 -208 -72;-17 801 17 801 65 636 68 511 24 569 0 551 -24 569 -69 513 -65 636 -17 801;269 -680 239 -636 391 -453 431 -489;469 -433 448 -359;-448 -359 -469 -443;-431 -489 -391 -453 -239 -636 -269 -680;-12 797 -16 655 16 655 12 797;-24 579 -23 648 -55 657;47 659 24 649 24 579;509 -361 571 -281 577 -241;-577 -241 -571 -281 -509 -361",
        side: "1000 17 928 19 805 47 649 125 567 143 297 156 -75 149 -709 76 -1000 29 -589 -35 -125 -36 -115 -121 -127 -132 -127 -145 -113 -156 -95 -148 -85 -105 -103 -79 -101 -36 371 -35 365 -55 372 -56 372 -87 361 -105 375 -115 375 -152 383 -152 391 -53 565 -49 556 -41 557 -29 691 -25 967 7 975 17 1000 17;68 108 -128 97 -92 137;-696 69 -607 59 -647 40 -36 48 68 108;-131 -16 -313 -16 -375 7 -725 24 -860 15;-688 45 -715 45 -719 75;-928 33 -724 33 -688 45;377 128 359 69 364 -35 691 -25;809 47 513 72 569 139;-13 51 133 63 340 29;-279 13 -239 12 -245 -3 -31 -8 72 -31;267 -33 339 28;659 67 648 123;-468 12 -209 29",
        front: "-1000 1 -380 -19 -292 -49 -291 -221 -272 -225 -264 -244 -257 -244 -256 -223 -228 -221 -228 -211 -256 -211 -257 -189 -272 -188 -264 -56 -37 -56 -35 -85 -29 -57 -17 -56 -9 -73 -17 -136 -7 -143 -7 -169 -20 -173 -19 -237 -15 -179 16 -180 15 -236 23 -236 20 -172 7 -169 7 -143 17 -136 9 -87 17 -65 29 -67 35 -85 37 -56 264 -56 272 -188 257 -189 256 -211 228 -211 228 -221 256 -223 257 -244 265 -244 272 -225 291 -221 287 -133 296 -47 377 -20 405 -23 417 -12 1000 1 389 96 236 179 15 244 -39 241 -236 179 -391 96 -1000 1;-273 49 -133 -55;145 -53 273 41 141 132 27 241;-27 241 -169 109 -273 49;-108 105 -20 224 33 217 108 105 29 73 -29 73 -108 105;311 27 387 89;-387 89 -311 27;-280 40 -271 -53;-152 -57 -280 40;271 -53 279 39");
}

/// <summary>What sets this aircraft apart: the fins that fold flat, the door that turns over, and how large it is on a radar for it.</summary>
internal sealed class Fs76ShapePage : GlassPage
{
    public override string Code => "KITE";
    public override string Title => "SHAPE";

    public float Fins, Door, RadarSize, LoadLimit;
    public bool Manual, Reflectors;

    // Metres in the view from behind: half span, the fins' hinge and length, half the bay door.
    private const float HalfSpan = 5.89f, Hinge = 1.90f, FinLength = 2.45f, HalfDoor = 0.95f;

    public static bool Between(float v) => v > 0.01f && v < 0.99f;
    public static string FinWord(float fins) => fins <= 0.01f ? "FLAT" : fins >= 0.99f ? "RAISED" : "MOVING";
    public static string DoorWord(float door) => door <= 0.01f ? "SHUT" : door >= 0.99f ? "TURNED" : "MOVING";

    public override void Sample()
    {
        Fins = 0.62f;
        Door = 1f;
        LoadLimit = Fs76Domain.LoadLimit(Fins);
        RadarSize = Fs76Domain.RadarSize(Fins, Door, false);
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect view = a.Left(a.W * 0.46f), side = a.AfterLeft(a.W * 0.46f);
        g.Fill(view, GlassInk.Card);
        float scale = (view.W - 7f) * 0.5f / HalfSpan, cx = view.MidX, cy = view.Y + view.H * 0.56f;

        // From behind: ridge, wings, belly
        GlassInk moving = Between(Fins) ? GlassInk.Caution : GlassInk.Data;
        float turn = Fins * Fs76Domain.FinTravel * (float)System.Math.PI / 180f, drop = Fs76Domain.FinAnhedral * (float)System.Math.PI / 180f;
        for (int s = -1; s <= 1; s += 2)
        {
            g.Line(cx, cy - 1.15f * scale, cx + s * Hinge * scale, cy - 0.12f * scale, GlassInk.Accent, GlassRules.Line);
            g.Line(cx + s * Hinge * scale, cy - 0.12f * scale, cx + s * HalfSpan * scale, cy + 0.22f * scale, GlassInk.Accent, GlassRules.Line);
            g.Line(cx + s * HalfSpan * scale, cy + 0.22f * scale, cx + s * 1.45f * scale, cy + 0.70f * scale, GlassInk.Accent, GlassRules.Line);
            float hx = cx + s * Hinge * scale, hy = cy - 0.12f * scale;
            float up = turn - drop, x = hx + s * (float)System.Math.Cos(up) * FinLength * scale, y = hy - 1.2f - (float)System.Math.Sin(up) * FinLength * scale;
            g.Line(hx, hy - 1.2f, x, y, moving, GlassRules.Bold);
            g.Dot(hx, hy - 1.2f, 1.3f, moving);
        }

        // The door turns about its middle and carries the weapons on its back
        float half = Door * (float)System.Math.PI, c = (float)System.Math.Cos(half), n = (float)System.Math.Sin(half), dy = cy + 0.74f * scale + 1f;
        GlassInk ink = Between(Door) ? GlassInk.Caution : GlassInk.Data;
        g.Line(cx - c * HalfDoor * scale, dy - n * HalfDoor * scale, cx + c * HalfDoor * scale, dy + n * HalfDoor * scale, ink, GlassRules.Bold);
        for (int k = -1; k <= 1; k++) g.Dot(cx + k * c * 0.6f * scale + n * 2.4f, dy + k * n * 0.6f * scale - c * 2.4f, 1.2f, GlassInk.Info);
        g.Text(view.X + GlassRules.Pad, view.Y + 5f, "FROM BEHIND", GlassRules.Small, GlassInk.Label);
        g.Text(view.X + GlassRules.Pad, view.Bottom - 5f, Manual ? "FINS BY HAND" : "FINS AUTO", GlassRules.Small, Manual ? GlassInk.Info : GlassInk.Label);

        // How large the aircraft is on a radar; one step to the right is ten times as much
        float top = side.H * 0.40f;
        GlassRect radar = side.Top(top), cells = side.AfterTop(top);
        GlassInk seen = Reflectors ? GlassInk.Caution : RadarSize > Fs76Domain.RadarRaised * 1.5f ? GlassInk.Caution : GlassInk.Normal;
        g.Fill(radar, GlassInk.Card);
        g.Text(radar.X + GlassRules.Pad, radar.Y + 5f, "RADAR SIZE", GlassRules.Small, GlassInk.Label);
        g.Text(radar.Right - GlassRules.Pad, radar.Y + 5f, "M2", GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        g.Number(radar.Right - GlassRules.Pad, radar.Y + radar.H * 0.56f, RadarSize, 4, GlassRules.Large, seen);
        float share = ((float)System.Math.Log10(System.Math.Max(RadarSize, 1e-4f)) + 4f) / 3f; // 0.0001 to 0.1
        GlassParts.Bar(g, new GlassRect(radar.X + GlassRules.Pad, radar.Bottom - 4.2f, radar.W - 2f * GlassRules.Pad, 2.4f), share, seen);

        const float gap = 1.2f;
        GlassParts.State(g, cells.Row(0, 4, gap), "FINS", FinWord(Fins), Between(Fins) ? GlassInk.Caution : GlassInk.Data);
        GlassParts.Value(g, cells.Row(1, 4, gap), "LOAD LIMIT", LoadLimit, 1, "G", LoadLimit < Fs76Domain.FightG - 0.1f ? GlassInk.Caution : GlassInk.Data, GlassRules.Text);
        GlassParts.State(g, cells.Row(2, 4, gap), "BAY DOOR", DoorWord(Door), ink);
        GlassParts.State(g, cells.Row(3, 4, gap), "REFLECTORS", Reflectors ? "OUT" : "IN", Reflectors ? GlassInk.Caution : GlassInk.Data);
    }
}
