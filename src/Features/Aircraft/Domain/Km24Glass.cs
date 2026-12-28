using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the KM-24: its outline, its self-test, what each screen shows.</summary>
internal static class Km24Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_KM24Kaiman", "KM-24", "KAIMAN", 0x9CC46B, Outline(),
        new[]
        {
            "BUS|TWO GENERATORS",
            "CONTROLS|TWO ROTORS, PEDALS",
            "TURBINES|TWO, DUST FILTERS",
            "GEARBOX|OIL AND CLUTCH",
            "TROOP BAY|DOORS AND BENCHES",
            "GUN|DRIVE AND FEED",
            "SIGHT|TURRET AND GYROS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 33f, 16f, 76f),
            new CockpitGlassScreen("SysDisplay_Flight", 20f, 15.5f, 88f, "FLT", "ENG"),
            new CockpitGlassScreen("SysDisplay_Systems", 20f, 15.5f, 88f, "BAY", "SYS", "STO"),
            new CockpitGlassScreen("Gunner_Sight", 25f, 18.8f, 63f, "STO", "FLT") { Chair = true, Clear = .06f },
            new CockpitGlassScreen("Gunner_Weapons", 17.2f, 13.5f, 74f, "SYS", "BAY") { Chair = true },
        },
        () => new GlassPage[] { new Km24BayPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 16.21f, length: 20.97f,
        top: "424 932 407 929 357 828 115 493 103 488 83 511 84 617 75 632 71 725 60 745 47 832 12 897 -4 912 -25 909 -55 876 -68 844 -85 747 -96 728 -92 695 -100 632 -111 611 -104 591 -108 449 -124 437 -140 448 -407 815 -495 876 -527 880 -528 857 -449 783 -136 348 -180 323 -200 289 -297 265 -321 292 -339 292 -347 283 -352 156 -672 52 -729 12 -771 -29 -767 -48 -749 -51 -661 -1 -192 151 -179 145 -108 49 -71 -97 -64 -159 -61 -453 -49 -471 -47 -553 -64 -567 -168 -593 -176 -603 -177 -640 -163 -651 -85 -647 -69 -659 -69 -751 -85 -815 -77 -880 -69 -889 -69 -1000 -64 -845 -44 -833 -15 -853 1 -840 -4 -761 12 -743 17 -655 32 -645 136 -651 151 -640 147 -596 57 -572 45 -560 28 -465 45 -96 77 40 156 153 241 155 644 23 740 25 771 40 763 59 657 73 331 180 321 191 317 289 296 292 272 265 175 289 153 323 95 344 85 355 91 372 403 800 433 907 424 932;57 296 25 271 56 240 33 217 -21 217 -48 240 -47 276 -69 296 -91 287 -87 107 -48 -44 -27 -35 -17 137 1 133 28 80 36 -13 61 108 57 296;-12 529 -36 509 -80 507 -91 437 -65 416 -65 341 -13 291 37 337 40 416 65 437 59 504 11 509 -12 529;-148 368 -81 344 -87 376;-121 212 -145 223;-168 159 -121 212;59 417 55 345 80 355;99 219 112 196;169 233 99 219;-27 116 -27 -440 3 -527 31 -560;-39 -728 -29 -748 -3 -749;-27 -83 -65 -47;-105 557 -36 553 -11 537 17 555 72 548;-29 705 27 695 53 643 47 572 -80 580 -77 645 -29 705",
        side: "-1000 145 -867 112 -796 -13 -781 -60 -756 -83 -676 -85 -661 -116 -637 -124 -595 -116 -577 -100 -551 -104 -547 -155 -567 -165 -559 -171 -524 -169 -511 -141 -476 -113 -457 -112 -225 -155 23 -247 44 -263 71 -256 145 -272 313 -272 341 -259 432 -259 459 -273 484 -259 687 -256 757 -287 785 -268 833 -272 868 -260 879 -227 916 -200 971 -204 1000 -196 971 -185 923 -191 855 -172 804 -111 708 -107 669 -57 564 -51 540 -8 464 5 307 4 283 25 297 48 367 48 936 -16 837 3 828 13 828 35 815 43 307 65 279 75 267 101 255 107 219 73 15 87 -65 75 -444 80 -560 68 20 60 36 48 7 -28 -101 -57 -168 -52 -191 -35 -217 -51 -335 -48 -360 -33 -385 -48 -452 -47 -577 -29 -615 -5 -656 40 -644 64 -648 79 -712 93 -781 171 -824 180 -864 287 -880 283 -855 197 -859 180 -892 171 -905 147 -991 161 -1000 145",
        front: "1000 104 800 112 113 92 103 113 112 147 100 191 97 371 95 220 85 209 84 172 75 161 52 159 25 183 8 180 -20 96 -127 77 -824 40 -1000 9 -763 33 -481 48 -457 43 -459 20 -532 4 -561 -16 -547 -21 -453 4 -37 61 -19 44 -25 15 -71 -17 -131 -25 -140 -37 -143 -99 -185 -103 -199 -116 -377 -155 -407 -169 -412 -201 -385 -213 -363 -193 -329 -188 -296 -205 -269 -179 -233 -173 -199 -188 -175 -165 -121 -168 -107 -191 -112 -228 -188 -249 -209 -293 -204 -313 -149 -351 -93 -352 -51 -336 59 -372 101 -344 127 -352 197 -347 241 -307 243 -293 221 -249 145 -228 140 -191 155 -168 208 -165 232 -188 267 -173 304 -179 329 -205 363 -188 396 -193 419 -213 445 -201 440 -168 411 -155 232 -116 219 -103 176 -99 169 -31 160 -23 109 -17 100 -7 100 59 109 69 688 36 472 60 457 67 453 81 469 93 1000 104");
}

/// <summary>The troop bay from above: who is still in it, how far the doors stand open, and the two figures that matter for a jump.</summary>
internal sealed class Km24BayPage : GlassPage
{
    private const int Rows = Km24Domain.SquadSize / 2;

    public override string Code => "BAY";
    public override string Title => "TROOP BAY";

    /// <summary>Doors from 0, shut, to 1, open.</summary>
    public float Left, Right;
    public int Squad;

    public override void Sample(int state)
    {
        Squad = state == 1 ? 3 : Km24Domain.SquadSize;
        Left = state == 1 ? 1f : 0f;
        Right = state == 1 ? .6f : 0f;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect plan = a.Left(a.W * .46f), side = a.AfterLeft(a.W * .46f);
        g.Fill(plan, GlassInk.Card);
        GlassRect room = plan.Inset(GlassRules.Pad);
        // A door slides out of the wall as it opens: a full line is shut, a gap is a way out.
        Door(g, room.X + .6f, room, Left);
        Door(g, room.Right - .6f, room, Right);
        var bay = new GlassRect(room.X + 4f, room.Y, room.W - 8f, room.H);
        for (int i = 0; i < Km24Domain.SquadSize; i++)
        {
            GlassRect seat = bay.Row(i / 2, Rows).Column(i % 2, 2);
            bool taken = i < Squad;
            g.Fill(seat, GlassInk.Ground);
            g.Box(seat.X, seat.Y, seat.W, seat.H, taken ? GlassInk.Normal : GlassInk.Line, GlassRules.Thin);
            if (taken) g.Dot(seat.MidX, seat.MidY, System.Math.Min(seat.W, seat.H) * .26f, GlassInk.Normal);
        }

        GlassParts.State(g, side.Row(0, 5), "LEFT", Word(Left), Ink(Left));
        GlassParts.State(g, side.Row(1, 5), "RIGHT", Word(Right), Ink(Right));
        GlassParts.State(g, side.Row(2, 5), "SQUAD", Squad > 0 ? "ABOARD" : "OUT", Squad > 0 ? GlassInk.Normal : GlassInk.Off);
        GlassParts.Value(g, side.Row(3, 5), "HGT", d.HeightShown, 0, d.LengthUnit);
        GlassParts.Value(g, side.Row(4, 5), "SPD", d.SpeedShown, 0, d.SpeedUnit);
    }

    private static void Door(GlassPainter g, float x, GlassRect room, float open)
    {
        float half = room.H * .5f * (1f - GlassParts.Clamp01(open));
        if (half <= .5f) return;
        GlassInk ink = open > .02f ? GlassInk.Caution : GlassInk.Data;
        g.Line(x, room.Y, x, room.Y + half, ink, GlassRules.Bold);
        g.Line(x, room.Bottom - half, x, room.Bottom, ink, GlassRules.Bold);
    }

    private static string Word(float open) => open <= .02f ? "SHUT" : open >= .98f ? "OPEN" : "MOVING";
    private static GlassInk Ink(float open) => open <= .02f ? GlassInk.Normal : GlassInk.Caution;
}
