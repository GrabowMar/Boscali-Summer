using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the VX-77's pilot: its outline, its self-test, what each screen shows. Nobody looks out of the gunner's eye in the game,
/// so his three panes keep the game's own page.</summary>
internal static class Vx77Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_VX77Stargazer", "VX-77", "STARGAZER", 0xC2A2E8, Outline(),
        new[]
        {
            "BUS|FOUR GENERATORS",
            "TILT DRIVES|BOTH PODS, STOP PINS",
            "CROSS SHAFT|FOUR CLUTCHES",
            "TAIL FAN|DOORS, SLATS, GEARBOX",
            "RAILGUN|CAPACITORS, COOLING",
            "TURRETS|CHIN, TAIL, FEED",
            "SIGHT|DAY, NIGHT, LASER",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen_0", 30.6f, 20.3f, 92f),
            new CockpitGlassScreen("Tacscreen_1", 30.6f, 21.4f, 92f, "TILT", "FLT", "ENG", "SYS"),
            new CockpitGlassScreen("Tacscreen_2", 20.2f, 12.4f, 97f, "GUNS", "STO"),
        },
        () => new GlassPage[] { new Vx77TiltPage(), new Vx77GunsPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 21.74f, length: 26.47f,
        top: "-12 1000 -25 992 -35 957 -59 943 -57 909 -72 891 -79 861 -192 807 -188 740 -113 744 -99 735 -105 667 -137 631 -156 575 -183 559 -185 483 -251 403 -252 260 -261 249 -296 240 -301 173 -332 164 -507 164 -527 172 -551 164 -592 172 -637 165 -647 176 -647 305 -660 363 -693 372 -797 367 -808 351 -819 252 -821 104 -811 -51 -783 -132 -680 -132 -663 -91 -643 -87 -633 -97 -635 -172 -627 -181 -260 -284 -211 -393 -131 -397 -115 -409 -99 -536 -101 -579 -388 -751 -391 -887 -381 -985 -309 -993 -84 -984 -57 -968 -17 -969 0 -980 17 -969 57 -968 84 -984 371 -989 385 -979 388 -751 101 -579 99 -536 115 -409 131 -397 211 -393 260 -284 627 -181 635 -172 633 -97 643 -87 663 -91 680 -132 788 -128 817 -3 819 252 808 351 797 367 693 372 660 363 647 305 647 176 637 165 592 172 551 164 527 172 507 164 332 164 303 172 296 240 263 249 253 260 251 403 185 483 183 559 156 575 137 631 97 664 84 717 93 744 188 740 192 807 72 863 53 900 57 945 35 957 23 995 -12 1000;-85 716 -115 572 -125 317 -181 291 -180 149 -163 116 -99 107 -89 -101 -100 -185 -125 -208 -125 -307;-97 -557 -52 -576 -32 -665 -40 -916 -68 -932 -72 -957;57 -968 72 -939 40 -916 32 -665 52 -576 97 -557;125 -307 125 -208 100 -185 89 -101 99 107 172 128 181 291 125 317 115 572 85 716 79 523 63 511 -75 516 -85 716;-39 -368 39 -368 69 -399 71 -484 39 -519 -39 -519 -69 -487 -72 -404 -39 -368;119 -197 635 -89 637 160;-119 -197 -635 -89 -637 160",
        side: "-988 249 -988 227 -931 39 -935 21 -964 5 -973 -37 -945 -64 -935 -101 -903 -103 -889 -77 -867 -77 -847 -144 -833 -157 -688 -172 -624 -140 -601 -160 -571 -153 -545 -165 -412 -184 -397 -196 -393 -228 -297 -269 397 -269 423 -255 512 -244 521 -215 539 -204 583 -215 604 -207 776 -212 788 -217 800 -244 888 -245 921 -236 937 -189 983 -196 1000 -176 985 -135 939 -127 933 -87 904 -72 825 4 705 13 617 75 588 53 515 57 435 40 425 51 421 93 327 112 324 129 352 151 351 171 336 180 257 181 227 169 19 172 -121 123 -147 123 -164 95 -245 73 -279 84 -297 57 -353 40 -556 33 -571 41 -747 261 -877 268 -967 261 -988 249;-551 35 -619 13 -947 16;-853 -77 -624 -139;-413 -184 -387 -128 -305 -111 -139 -107 -139 -28 -236 -12 -245 7 -139 36 -135 91;328 96 372 -109 643 -123 657 -136 645 -192;669 -203 716 -184 721 -84 808 -71 800 -53 724 -48 704 -80 684 -83 641 -61 628 -16 516 -5 503 51",
        front: "-995 151 -995 -143 -936 -203 -836 -196 -789 -148 -780 -95 -719 -67 -705 -35 -693 -29 -660 -33 -649 -45 -659 -64 -644 -75 -631 -67 -637 -47 -623 -32 -539 -33 -523 -49 -536 -69 -536 -96 -520 -108 -504 -107 -495 -96 -495 -67 -507 -49 -487 -35 -403 -40 -397 -56 -407 -71 -407 -100 -392 -111 -367 -103 -365 -64 -356 -53 -163 -56 -153 -67 -153 -124 -163 -135 -279 -136 -356 -173 -360 -247 -349 -256 -313 -257 -301 -309 -273 -328 -84 -327 -72 -316 -72 -271 -56 -259 -36 -265 -29 -303 -13 -316 24 -312 37 -269 56 -259 72 -271 72 -316 84 -327 283 -325 305 -301 312 -259 349 -256 363 -241 352 -203 356 -173 292 -139 163 -135 153 -124 153 -67 169 -55 356 -53 365 -64 368 -103 392 -111 407 -100 399 -57 404 -40 488 -35 515 -51 495 -69 495 -96 504 -107 520 -108 536 -96 536 -69 516 -51 539 -33 623 -32 637 -47 629 -64 644 -75 659 -64 649 -45 660 -33 693 -29 705 -35 719 -67 780 -95 789 -148 840 -199 936 -203 995 -143 995 152 941 207 853 209 831 200 787 152 783 48 767 36 200 49 180 56 181 79 464 291 472 309 455 323 128 100 84 135 21 140 23 163 64 172 72 181 68 212 39 221 -39 221 -68 212 -68 175 -27 165 -19 144 -33 135 -84 135 -120 101 -135 101 -448 321 -465 319 -472 309 -468 293 -180 77 -180 56 -200 49 -767 36 -783 48 -787 152 -840 207 -941 207 -995 151");
}

/// <summary>Hover and transition: where the pods point and are told to point, what each of them pulls, the tail fan.</summary>
internal sealed class Vx77TiltPage : GlassPage
{
    public override string Code => "TILT";
    public override string Title => "PODS AND TAIL FAN";

    /// <summary>Degrees from straight up; 90 is forward, below 0 leans aft.</summary>
    public float Joint, Command;
    public float Left, Right; // thrust, 0 to 1
    public float FanDoors;
    /// <summary>Why the pods may not go farther back, or null.</summary>
    public string Hold;

    public override void Sample() { Joint = 34f; Command = 48f; Left = 0.71f; Right = 0.76f; FanDoors = 1f; Hold = "BAY OPEN"; }

    public static string Word(float open, string shut, string wide) => open <= 0.01f ? shut : open >= 0.99f ? wide : "MOVING";
    public static GlassInk Ink(float open) => open > 0.01f && open < 0.99f ? GlassInk.Caution : GlassInk.Data;

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.5f), right = a.AfterLeft(a.W * 0.5f);
        const float line = 13f;

        // A pod from starboard, nose to the right, at its real angle on a scale from 20 degrees aft to forward.
        GlassRect dial = GlassParts.Card(g, new GlassRect(left.X, left.Y, left.W, left.H - line - GlassRules.Gap), "PODS");
        float r = Math.Min((dial.W - 12f) / 1.36f, dial.H - 6f), cx = dial.X + r * 0.36f + 2f, cy = dial.Bottom - 3f;
        const float aft = Vx77Domain.TiltMinDeg, ahead = Vx77Domain.TiltMaxDeg;
        g.Arc(cx, cy, r - 2f, aft, ahead, GlassInk.Line, 2.6f);
        g.Arc(cx, cy, r - 2f, Math.Min(0f, Joint), Math.Max(0f, Joint), GlassInk.Accent, 2.6f);
        for (int deg = 0; deg <= 90; deg += 15)
        {
            Aim(deg, out float x, out float y);
            float len = deg % 45 == 0 ? 5f : 3f;
            g.Line(cx + x * (r - 5f), cy + y * (r - 5f), cx + x * (r - 5f - len), cy + y * (r - 5f - len), GlassInk.Label, GlassRules.Thin);
        }
        Aim(Command, out float qx, out float qy);
        g.Line(cx + qx * (r - 9f), cy + qy * (r - 9f), cx + qx * (r + 0.5f), cy + qy * (r + 0.5f), GlassInk.Info, GlassRules.Bold);
        Aim(Joint, out float nx, out float ny);
        float half = r * 0.15f, tip = r * 0.62f;
        void Body(float from, float to, float w0, float w1, GlassInk ink) =>
            g.Quad(cx + nx * from - ny * w0, cy + ny * from + nx * w0, cx + nx * to - ny * w1, cy + ny * to + nx * w1,
                cx + nx * to + ny * w1, cy + ny * to - nx * w1, cx + nx * from + ny * w0, cy + ny * from - nx * w0, ink);
        Body(0f, tip * 0.78f, half * 0.8f, half, GlassInk.Data);
        Body(tip * 0.82f, tip, half, half * 0.8f, GlassInk.Accent);
        g.Dot(cx, cy, half * 0.55f, GlassInk.Label);
        g.Number(dial.Right - 1f, dial.Y + 5f, Joint, 0, g.Full ? GlassRules.Huge : GlassRules.Large, GlassInk.Data, GlassAlign.Right, false, 0, "\u00B0");
        bool held = !string.IsNullOrEmpty(Hold);
        GlassParts.State(g, new GlassRect(left.X, left.Bottom - line, left.W, line), "HOLD", held ? Hold : "NONE", held ? GlassInk.Caution : GlassInk.Normal);

        GlassRect thrust = GlassParts.Card(g, right.Top(31f), "THRUST");
        for (int i = 0; i < 2; i++)
        {
            float v = i == 0 ? Left : Right, y = thrust.Y + 3f + i * 9f;
            g.Text(thrust.X, y, i == 0 ? "L" : "R", GlassRules.Text, GlassInk.Label);
            GlassParts.Bar(g, new GlassRect(thrust.X + 7f, y - 2f, thrust.W - 28f, 4f), v, GlassInk.Accent, d.Throttle);
            g.Number(thrust.Right, y, v * 100f, 0, GlassRules.Text);
        }
        GlassRect rest = right.AfterTop(31f);
        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(GlassRules.Pad);
        int rows = Math.Min(5, Math.Max(3, (int)(list.H / 7.5f)));
        GlassLevel fan = FanDoors > 0.01f && FanDoors < 0.99f ? GlassLevel.Caution : GlassLevel.None;
        GlassParts.Row(g, list.Row(0, rows, 0f), new GlassRow { Label = "HEIGHT", Value = d.HeightShown, Unit = d.LengthUnit, Bar = -1f });
        GlassParts.Row(g, list.Row(1, rows, 0f), new GlassRow { Label = "CLIMB", Value = d.ClimbShown, Unit = d.ClimbUnit, Bar = -1f, Level = d.Climb < -5f && d.Height < 40f ? GlassLevel.Caution : GlassLevel.None });
        GlassParts.Row(g, list.Row(2, rows, 0f), new GlassRow { Label = "TAIL FAN", Text = Word(FanDoors, "SHUT", "OPEN"), Level = fan, Bar = -1f });
        if (rows > 3) GlassParts.Row(g, list.Row(3, rows, 0f), new GlassRow { Label = "SPEED", Value = d.SpeedShown, Unit = d.SpeedUnit, Bar = -1f });
        if (rows > 4) GlassParts.Row(g, list.Row(4, rows, 0f), new GlassRow { Label = "FUEL", Value = d.Fuel * 100f, Unit = "%", Bar = -1f, Level = d.Fuel < 0.07f ? GlassLevel.Warning : d.Fuel < 0.15f ? GlassLevel.Caution : GlassLevel.None });
    }

    private static void Aim(float deg, out float x, out float y)
    {
        double t = deg * Math.PI / 180.0;
        x = (float)Math.Sin(t);
        y = -(float)Math.Cos(t);
    }
}

/// <summary>The four built-in guns: rounds left, and what keeps each from firing.</summary>
internal sealed class Vx77GunsPage : GlassPage
{
    public override string Code => "GUNS";
    public override string Title => "GUNS";

    internal struct Gun { public string State; public GlassLevel Level; public int Rounds, Full; }

    private static readonly string[] Names = { "CHIN", "RAIL", "NOSE", "TAIL" };
    public readonly Gun[] Guns = new Gun[4];

    public void Set(int i, string state, GlassLevel level, int rounds, int full) => Guns[i] = new Gun { State = state, Level = level, Rounds = rounds, Full = full };

    public override void Sample()
    {
        Set(0, "READY", GlassLevel.Normal, 412, Vx77Domain.ChinRounds);
        Set(1, "NO POWER", GlassLevel.Warning, 47, Vx77Domain.RailRounds);
        Set(2, "READY", GlassLevel.Normal, 2 * Vx77Domain.NoseRounds, 2 * Vx77Domain.NoseRounds);
        Set(3, "NOT FITTED", GlassLevel.None, 0, 0);
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        for (int i = 0; i < Guns.Length; i++)
        {
            Gun gun = Guns[i];
            GlassRect r = a.Row(i, Guns.Length, 1.2f);
            float left = gun.Full > 0 ? gun.Rounds / (float)gun.Full : 0f;
            GlassInk ink = gun.Rounds <= 0 ? GlassInk.Off : left < 0.1f ? GlassInk.Warning : left < 0.25f ? GlassInk.Caution : GlassInk.Data;
            g.Fill(r, GlassInk.Card);
            bool bar = r.H >= 13f;
            float y = bar ? r.Y + (r.H - 3f) * 0.5f : r.MidY;
            g.Text(r.X + GlassRules.Pad, y, Names[i], GlassRules.Text, GlassInk.Label);
            g.Text(r.X + r.W * 0.27f, y, gun.State ?? "--", GlassRules.Text, GlassRules.Ink(gun.Level), GlassAlign.Left, r.W * 0.43f);
            g.Number(r.Right - GlassRules.Pad, y, gun.Rounds, 0, GlassRules.Large < r.H - 5f ? GlassRules.Large : GlassRules.Text, ink);
            if (bar) GlassParts.Bar(g, new GlassRect(r.X + GlassRules.Pad, r.Bottom - 3.4f, r.W - 2f * GlassRules.Pad, 1.6f), left, ink);
        }
    }
}
