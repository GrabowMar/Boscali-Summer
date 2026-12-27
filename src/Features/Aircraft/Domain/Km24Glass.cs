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
            new CockpitGlassScreen("Gunner_Sight", 25f, 18.8f, 62f, "STO", "FLT") { Chair = true },
            new CockpitGlassScreen("Gunner_Weapons", 17.2f, 13.5f, 74f, "SYS", "BAY") { Chair = true },
        },
        () => new GlassPage[] { new Km24BayPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 16.21f, length: 20.97f,
        top: "-12 1000 -15 972 -23 971 -15 961 -17 919 -56 876 -80 800 -87 737 -96 728 -92 695 -100 631 -111 611 -104 596 -109 424 -125 428 -407 815 -508 883 -520 885 -535 873 -533 861 -449 783 -148 368 -127 356 -127 344 -179 324 -191 292 -299 264 -313 265 -315 293 -347 293 -348 156 -672 52 -729 12 -773 -33 -768 -51 -753 -53 -661 -1 -204 148 -179 148 -104 45 -64 -159 -61 -456 -49 -465 -47 -560 -157 -593 -176 -587 -171 -669 -165 -648 -69 -648 -69 -757 -77 -760 -77 -803 -88 -815 -77 -836 -77 -880 -69 -881 -69 -1000 -64 -839 -29 -836 -19 -852 -12 -897 -8 -853 1 -840 -4 -752 11 -751 17 -647 139 -648 141 -668 151 -664 149 -587 132 -593 44 -567 48 -548 28 -465 45 -96 77 40 145 129 156 157 237 156 644 23 751 27 767 32 773 49 764 60 657 73 323 183 321 293 288 293 288 265 275 264 164 292 163 315 152 324 83 345 91 372 403 800 427 873 433 925 419 936 405 931 357 828 97 469 84 467 79 596 85 608 75 628 71 725 61 737 52 811 31 876 -7 911 -11 961 -4 971 -11 972 -12 1000;-65 -645 -43 -647 -37 -751 -21 -757 -31 -805 -64 -801 -65 -645;-27 536 -27 509 -60 508 -64 480 -73 508 -88 503 -91 428 -64 427 -53 320 -1 285 -9 299 39 340 39 427 65 428 64 489 48 508 39 480 35 508 3 508 1 536 -27 536;-51 229 -45 215 -88 219 -87 107 -47 -72 -27 -73 -21 179 -35 195 -28 224 -51 229;4 227 -1 144 28 80 36 -13 61 108 63 219 33 212 4 227",
        side: "-1000 145 -867 115 -796 -13 -781 -61 -757 -84 -671 -85 -664 -120 -637 -124 -587 -115 -587 -97 -547 -101 -548 -167 -567 -165 -524 -169 -521 -151 -475 -112 -337 -131 -225 -155 28 -248 33 -272 45 -272 55 -256 145 -272 319 -272 335 -259 408 -259 409 -265 445 -259 448 -280 461 -281 475 -259 693 -256 717 -277 721 -267 740 -267 748 -284 764 -287 776 -281 779 -263 836 -272 857 -260 928 -261 928 -253 917 -252 857 -253 847 -248 847 -237 920 -199 961 -197 971 -204 972 -197 1000 -196 972 -193 971 -185 961 -192 919 -191 851 -171 805 -109 709 -111 677 -69 684 -36 671 -57 560 -52 544 -7 491 -4 471 5 299 4 283 25 283 37 300 49 367 48 936 -16 807 8 575 33 573 45 885 28 852 37 301 65 275 72 268 101 253 109 240 101 232 72 15 87 -55 75 -444 80 -560 68 123 60 121 48 25 29 28 0 15 -1 9 -28 -93 -57 -173 -52 -188 -17 -200 -19 -203 -51 -345 -48 -357 -21 -369 -23 -372 -48 -452 -47 -577 -29 -615 -5 -673 48 -672 60 -641 61 -643 79 -713 93 -779 172 -825 176 -864 287 -880 283 -852 176 -897 172 -889 143 -984 161 -996 159 -1000 145;131 28 129 16 81 -4 79 -12 31 -19 32 8 131 28;-541 -152 -536 -104 -489 -109 -489 -120 -529 -153 -541 -152",
        front: "1000 104 800 112 105 91 103 129 115 143 103 153 97 371 95 211 85 209 84 167 39 161 27 177 27 223 8 225 7 177 -13 97 -127 77 -824 40 -1000 9 -827 29 -311 53 -312 41 -521 8 -561 -16 -547 -21 -453 4 -36 61 -19 48 -19 27 -32 4 -52 1 -71 -19 -127 -21 -140 -35 -141 -76 -127 -88 -128 -100 -183 -104 -185 -68 -192 -115 -383 -156 -384 -165 -411 -172 -417 -205 -408 -215 -373 -209 -371 -193 -311 -188 -313 -205 -280 -205 -288 -196 -281 -180 -219 -173 -217 -188 -184 -188 -191 -167 -113 -168 -108 -233 -173 -241 -192 -252 -208 -309 -167 -345 -145 -352 -88 -352 -44 -336 -36 -345 13 -352 16 -364 37 -357 59 -372 85 -357 88 -341 121 -352 179 -352 197 -347 240 -312 243 -293 225 -252 207 -241 141 -233 147 -168 224 -167 217 -188 251 -188 252 -173 315 -180 321 -196 313 -205 347 -205 345 -187 404 -193 416 -215 441 -215 451 -205 444 -172 417 -165 416 -156 225 -115 219 -68 216 -104 161 -100 160 -88 175 -76 173 -35 160 -21 100 -15 105 71 688 36 560 55 291 72 289 84 1000 104;80 67 95 65 93 1 72 3 55 29 56 48 80 67;41 123 80 120 84 93 45 95 41 123");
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
