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
            "MIRRORS|REFLECTORS, WITH THE GEAR",
            "IR EYE|WINDOW UNDER THE NOSE",
            "BAY|DOOR THAT TURNS OVER",
            "HULL|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 21.6f, 15.3f, 100f),
            new CockpitGlassScreen("Display_L", 15.8f, 12.6f, 102f, "FLT", "ENG", "STO"),
            new CockpitGlassScreen("Display_S", 11f, 11.4f, 110f, "ENG", "FLT"),
            new CockpitGlassScreen("Display_R", 15.8f, 12.6f, 102f, "KITE", "SYS", "STO"),
        },
        () => new GlassPage[] { new Fs76ShapePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 11.78f, length: 18.41f,
        top: "0 936 -37 892 -39 839 -180 351 -637 -196 -619 -265 0 -993 619 -265 637 -209 633 -189 180 351 39 839 37 892 0 936;153 64 17 -116 -24 -111 -152 64 -168 53 -204 -80 -205 -748;-191 -759 -151 -741 -24 -891 -47 -944;47 -944 23 -893 147 -744 191 -759;205 -748 204 -80 168 53 153 64;172 351 -36 371 -176 348 -235 213 -249 141 -205 -5;205 -5 249 141 235 213 172 351;211 -96 245 -116 447 -357 467 -361 567 -245 619 -264;-619 -264 -567 -245 -467 -361 -447 -357 -245 -116 -211 -96;-12 800 21 791 59 664 68 567 56 547 -20 565 -49 545 -68 567 -59 663 -12 800;268 -680 244 -631 380 -467 433 -484;468 -443 444 -353;-444 -353 -468 -443;-433 -484 -380 -467 -244 -631 -268 -680;8 772 -31 744;-52 561 -13 583 20 581 45 560;516 -355 551 -309 543 -291;-543 -291 -551 -309 -515 -356",
        side: "1000 17 929 19 805 47 649 125 565 143 297 156 -75 149 -709 76 -911 44 -925 33 -917 16 -589 -35 -131 -37 -120 -52 -115 -116 -127 -144 -111 -156 -95 -147 -85 -105 -103 -79 -103 -48 -87 -36 349 -35 381 -64 404 -53 552 -49 581 -29 703 -24 967 7 1000 17;31 95 -97 101 -108 139;-124 -24 -311 -16 -429 9 -439 28 -423 40 -44 47 23 77 31 95;359 67 360 -17 377 -35 691 -25;809 47 540 71 531 89 561 125;380 151 359 67;32 56 132 63 309 27 319 8 301 -31;-236 27 -251 8 -32 -8 72 -31;261 -33 317 16;-577 37 -468 12 -209 29",
        front: "-1000 1 -421 -12 -377 -20 -293 -53 -289 -216 -265 -233 -249 -223 -272 -179 -261 -60 -45 -57 -32 -81 -11 -96 -15 -137 -7 -160 -20 -173 -19 -237 -12 -232 -16 -191 0 -179 16 -191 12 -232 23 -236 20 -172 7 -160 15 -137 11 -96 32 -81 45 -57 261 -60 272 -179 249 -223 265 -233 289 -216 293 -53 373 -21 421 -12 1000 1 389 96 263 168 15 244 -43 240 -232 180 -391 96 -1000 1;-267 48 -133 -55;147 -52 267 40 27 241;-27 241 -156 120 -267 48;-104 116 -33 216 15 224 36 213 104 108 36 76 -31 75 -93 95 -104 116;268 -52 283 28 321 29 383 87;-383 87 -321 29 -283 28 -268 -52");
}

/// <summary>What sets this aircraft apart: the fins that fold flat, the door that turns over, and how large it is on a radar for it.</summary>
internal sealed class Fs76ShapePage : GlassPage
{
    public override string Code => "KITE";
    public override string Title => "SHAPE";

    public float Fins, Door, RadarSize, LoadLimit;
    public bool Manual;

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
        // Left the aircraft from behind. On so small a glass the picture tells what the door does; its state in words is on SYS.
        GlassRect view = a.Left(a.W * 0.43f), side = a.AfterLeft(a.W * 0.43f);
        g.Fill(view, GlassInk.Card);
        float scale = (view.W - 4f) * 0.5f / HalfSpan, cx = view.MidX, cy = view.Y + view.H * 0.60f;
        GlassInk moving = Between(Fins) ? GlassInk.Caution : GlassInk.Data;
        float up = (Fins * Fs76Domain.FinTravel - Fs76Domain.FinAnhedral) * (float)System.Math.PI / 180f, hy = cy - 0.12f * scale;
        for (int s = -1; s <= 1; s += 2)
        {
            float hx = cx + s * Hinge * scale, tx = cx + s * HalfSpan * scale, ty = cy + 0.22f * scale;
            g.Line(cx, cy - 1.15f * scale, hx, hy, GlassInk.Accent, GlassRules.Line);
            g.Line(hx, hy, tx, ty, GlassInk.Accent, GlassRules.Line);
            g.Line(tx, ty, cx + s * 1.45f * scale, cy + 0.70f * scale, GlassInk.Accent, GlassRules.Line);
            g.Line(hx, hy - 1.2f, hx + s * (float)System.Math.Cos(up) * FinLength * scale, hy - 1.2f - (float)System.Math.Sin(up) * FinLength * scale, moving, GlassRules.Bold);
        }

        // The door turns about its middle and carries the weapons on its back
        float turn = Door * (float)System.Math.PI, c = (float)System.Math.Cos(turn), n = (float)System.Math.Sin(turn), dy = cy + 0.74f * scale + 1f;
        g.Line(cx - c * HalfDoor * scale, dy - n * HalfDoor * scale, cx + c * HalfDoor * scale, dy + n * HalfDoor * scale, Between(Door) ? GlassInk.Caution : GlassInk.Data, GlassRules.Bold);
        for (int k = -1; k <= 1; k++) g.Dot(cx + k * c * 0.6f * scale + n * 2.2f, dy + k * n * 0.6f * scale - c * 2.2f, 1f, GlassInk.Info);
        g.Text(view.MidX, view.Y + 4.5f, Manual ? "BY HAND" : "AUTO", GlassRules.Small, Manual ? GlassInk.Info : GlassInk.Label, GlassAlign.Centre);

        const float gap = 1.4f;
        GlassInk seen = RadarSize > Fs76Domain.RadarRaised * 1.5f ? GlassInk.Caution : GlassInk.Normal; // reflectors out or the door turning
        GlassParts.Value(g, side.Row(0, 3, gap), "RCS", RadarSize, 4, null, seen);
        GlassParts.State(g, side.Row(1, 3, gap), "FINS", FinWord(Fins), moving);
        GlassParts.Value(g, side.Row(2, 3, gap), "LIMIT", LoadLimit, 1, "G", LoadLimit < Fs76Domain.FightG - 0.1f ? GlassInk.Caution : GlassInk.Data);
    }
}
