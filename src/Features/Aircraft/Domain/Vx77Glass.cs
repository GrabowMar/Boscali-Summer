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
        top: "-27 1000 -27 976 -45 924 -57 925 -59 956 -52 904 -72 896 -76 861 -192 812 -192 733 -96 743 -105 667 -117 645 -139 631 -152 591 -149 559 -164 557 -165 569 -183 569 -183 484 -209 461 -251 404 -252 249 -297 247 -297 165 -521 164 -529 199 -537 164 -585 164 -595 199 -601 164 -643 164 -647 305 -657 363 -693 372 -803 365 -820 249 -819 1 -809 -65 -801 -71 -788 -133 -675 -133 -661 -69 -644 -65 -643 -87 -635 -89 -635 -179 -615 -184 -612 -196 -611 -188 -553 -201 -552 -213 -539 -205 -496 -217 -492 -231 -489 -223 -252 -287 -248 -315 -209 -397 -115 -399 -97 -577 -388 -751 -384 -992 -343 -985 -340 -995 -339 -983 -309 -991 -309 -1000 -307 -988 -255 -988 -253 -999 -247 -987 -200 -987 -199 -997 -197 -987 -75 -984 -73 -968 -20 -967 -8 -968 -8 -980 8 -980 9 -967 73 -968 75 -984 197 -987 199 -997 200 -987 248 -987 253 -999 256 -988 307 -988 309 -1000 309 -991 340 -983 341 -995 343 -985 384 -992 388 -751 97 -577 115 -399 209 -397 248 -315 252 -287 489 -223 492 -231 496 -217 539 -205 552 -213 553 -201 611 -188 612 -196 613 -184 635 -179 635 -89 643 -87 644 -65 661 -69 675 -133 791 -131 820 1 820 249 803 365 769 372 659 364 647 305 643 164 601 164 595 199 585 164 537 164 529 199 521 164 299 164 297 248 253 249 251 404 209 461 183 484 183 569 165 569 164 557 149 559 152 591 139 631 111 656 97 657 84 717 85 745 192 733 192 813 67 864 65 887 52 904 59 956 57 925 45 924 27 976 27 1000 -27 1000",
        side: "-992 259 -987 228 -995 225 -981 223 -973 180 -981 177 -968 173 -960 131 -968 128 -955 125 -928 17 -964 15 -968 -29 -1000 -35 -969 -35 -964 -55 -948 -57 -943 -72 -924 -79 -925 -92 -979 -93 -980 -100 -896 -103 -897 -77 -865 -75 -843 -156 -684 -172 -620 -140 -607 -145 -611 -177 -595 -177 -581 -153 -569 -153 -551 -167 -399 -187 -397 -227 -300 -269 404 -269 424 -253 520 -245 520 -225 487 -224 484 -204 567 -205 583 -220 589 -205 803 -212 804 -224 792 -227 792 -245 957 -240 957 -231 888 -229 895 -205 924 -216 933 -153 947 -155 947 -180 963 -196 988 -193 1000 -176 988 -131 901 -128 901 -108 936 -107 937 -85 915 -84 827 5 705 12 635 55 624 88 609 83 599 53 512 59 427 37 425 95 323 109 320 135 352 145 352 171 331 181 257 181 233 169 177 169 169 177 152 171 24 169 17 176 8 165 -124 121 -157 129 -159 95 -257 73 -269 99 -287 99 -292 59 -353 39 -564 33 -744 260 -839 269 -992 259",
        front: "-995 153 -995 -145 -931 -208 -927 -200 -840 -200 -787 -145 -783 -89 -743 -84 -731 -69 -709 -75 -717 -28 -655 -29 -657 -84 -651 -77 -629 -83 -636 -76 -636 -64 -628 -63 -636 -52 -633 -31 -525 -33 -523 -55 -536 -65 -536 -108 -495 -108 -495 -65 -508 -55 -505 -33 -397 -36 -393 -59 -407 -69 -407 -111 -365 -111 -369 -52 -156 -55 -155 -136 -279 -136 -341 -164 -356 -163 -349 -204 -363 -241 -347 -257 -308 -247 -309 -292 -301 -315 -279 -328 -73 -324 -71 -259 -31 -263 -33 -292 -21 -316 24 -315 36 -292 36 -263 72 -260 72 -320 87 -328 279 -328 301 -315 309 -292 308 -247 347 -257 363 -241 349 -204 356 -163 341 -164 279 -136 155 -136 156 -55 369 -52 365 -111 407 -111 407 -69 393 -57 397 -36 505 -33 508 -55 495 -65 495 -108 536 -108 536 -65 523 -55 525 -33 633 -31 637 -52 628 -63 636 -64 636 -76 629 -83 651 -77 657 -84 655 -29 717 -28 709 -75 731 -69 743 -84 783 -89 787 -145 840 -200 927 -200 931 -208 995 -145 995 155 941 208 893 209 891 216 888 209 840 208 787 155 779 36 161 52 165 67 475 299 457 328 131 99 117 100 85 135 16 140 17 167 47 167 72 181 68 212 39 221 -39 221 -67 213 -69 175 -17 167 -16 140 -85 135 -117 100 -131 99 -445 320 -461 324 -473 297 -165 67 -163 51 -779 36 -787 155 -840 208 -888 209 -891 216 -893 209 -941 208 -995 153");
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
