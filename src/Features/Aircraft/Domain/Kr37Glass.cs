using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the KR-37: its outline, its self-test, what each screen shows.</summary>
internal static class Kr37Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_KR37Rosomakha", "KR-37", "ROSOMAKHA", 0xB8D94A, Outline(),
        new[]
        {
            "BUS|TWO GENERATORS",
            "CONTROLS|CANARDS, SWEPT WINGS",
            "ENGINES|TWO, REHEAT",
            "NOZZLES|THREE BEARING JOINTS",
            "LIFT JETS|FOUR, LOUVRES AND DOORS",
            "DORSAL BAY|TWELVE LAUNCH CELLS",
            "GUN|30 MM, SIX BARRELS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 36f, 25.3f, 103f),
            new CockpitGlassScreen("CenterSysDisplay", 30f, 21.5f, 114f, "VTL", "FLT", "ENG"),
            new CockpitGlassScreen("WsoDisplay", 36f, 25.3f, 143f, "BAY", "STO", "SYS"),
        },
        () => new GlassPage[] { new Kr37LiftPage(), new Kr37BayPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 19.02f, length: 26.70f,
        top: "0 983 -36 945 -35 913 -47 895 -47 871 -85 744 -93 635 -140 621 -148 605 -277 484 -277 431 -269 421 -163 427 -147 415 -196 144 -215 140 -689 261 -712 252 -708 113 -672 113 -169 -240 -169 -660 -180 -687 -312 -873 -315 -925 -295 -936 -185 -900 -173 -905 -160 -947 -147 -955 -135 -949 -123 -919 -123 -437 -107 -425 -39 -424 -24 -395 -12 -389 23 -393 39 -424 107 -425 123 -437 123 -919 140 -953 157 -951 171 -909 185 -900 288 -935 311 -932 312 -873 180 -687 169 -660 169 -239 672 113 697 109 712 120 712 252 697 263 225 143 196 145 147 415 163 427 269 421 277 431 277 484 153 600 140 621 93 635 85 744 47 871 47 895 35 913 36 945 0 983;55 337 -52 336 -103 301 -103 -291 -37 -333 0 -380 35 -335 103 -291 103 301 55 337;-57 299 65 291 57 113 -65 121 -57 299;-57 -107 65 -115 60 -289 -65 -283 -57 -107;-57 96 65 88 57 -88 -65 -80 -57 96;-439 153 -437 5 -407 3 -168 -139 -151 -136 -151 120 -201 129 -228 96 -439 153;439 153 228 96 201 129 151 120 151 -137 168 -140 404 1 437 7 439 153;131 312 104 301;64 -325 79 -344 116 -333 145 -177;-145 -177 -115 -333 -79 -344 -64 -325;-104 301 -131 312;-692 232 -691 148 -659 145 -465 35 -445 37;-447 171 -692 232;692 232 447 169;445 37 465 35 659 145 691 148 692 232;-29 785 -63 688 -65 560 57 551 65 664 28 785 -29 785;169 -919 169 -875 144 -845 139 -629 169 -615;-151 -213 -169 -244;-169 -615 -139 -629 -144 -845 -169 -875 -169 -919;-92 627 -77 616 -87 521 79 511 77 616;43 820 -60 817;180 -128 177 -215;427 -57 427 0",
        side: "-944 -59 -940 -73 -911 -97 -441 -97 -427 -107 -421 -136 -404 -143 -363 -133 -323 -137 -289 -161 -115 -161 -95 -169 -44 -169 -16 -160 24 -181 67 -188 185 -188 220 -181 244 -160 467 -163 709 -152 764 -160 784 -145 937 -113 969 -96 961 -79 780 -32 707 11 661 19 548 9 511 -13 343 -13 300 1 -292 1 -351 -44 -525 -44 -603 -20 -796 188 -871 188 -884 180 -883 129 -853 -32 -863 -43 -917 -44 -944 -59;-331 -35 -179 -59 -188 -91 -284 -103 -288 -148;313 -149 315 -28 -331 -35;-140 -53 -57 -37 300 -47 305 -71 267 -88 64 -93 -123 -75 -140 -53;-851 184 -783 -39 -605 -39;621 -145 615 -63 507 -71 481 -49 333 -28 319 -39;511 -20 519 -51;819 -133 808 -37 632 -57 555 -35 536 -8;-855 -19 -795 -31;553 -24 731 -40;-5 -77 16 -49;56 -71 77 -87;300 -79 256 -65 56 -71",
        front: "-1000 -101 -991 -121 -967 -107 -819 -103 -803 -109 -784 -101 -725 -100 -709 -108 -695 -100 -575 -96 -539 -112 -516 -96 -468 -93 -415 -105 -380 -101 -356 -113 -333 -103 -253 -105 -213 -149 -197 -211 -169 -227 -133 -225 -117 -257 -105 -263 -93 -259 -83 -232 -71 -227 -48 -237 -24 -227 24 -227 47 -237 76 -224 169 -227 197 -211 213 -149 253 -105 333 -103 356 -113 380 -101 416 -105 468 -93 516 -96 539 -112 576 -96 695 -100 709 -108 725 -100 784 -101 803 -109 819 -103 967 -107 985 -121 1000 -108 991 -92 947 -96 232 -55 223 -32 293 264 204 -29 188 -57 147 -45 99 1 64 4 3 27 -35 20 -64 4 -99 1 -147 -45 -172 -57 -192 -55 -293 264 -223 -32 -232 -55 -947 -96 -991 -92 -1000 -101;-104 -69 -128 -129 -75 -223;75 -223 128 -129 104 -69 43 -51 -35 -47 -104 -69;-28 -63 29 -63 84 -125 83 -145 39 -192 -36 -193 -85 -141 -28 -63");
}

/// <summary>Short take-off and hover: where the nozzles point, what the lift jets, wings and engines do.</summary>
internal sealed class Kr37LiftPage : GlassPage
{
    public override string Code => "VTL";
    public override string Title => "LIFT AND NOZZLES";

    public float Nozzle, Lift, Fold, Left, Right;
    public bool ReheatLocked;

    public override void Sample() { Nozzle = 62f; Lift = 1f; Fold = 0f; Left = 0.84f; Right = 0.86f; ReheatLocked = true; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.47f), right = a.AfterLeft(a.W * 0.47f);

        // The nozzle from the side, at its real angle: 0 is aft, 90 is down
        GlassRect dial = GlassParts.Card(g, new GlassRect(left.X, left.Y, left.W, left.H - 17f - GlassRules.Gap), "NOZZLES");
        float r = System.Math.Min(dial.W - 22f, dial.H - 12f), cx = dial.X + 9f, cy = dial.Y + 8f;
        g.Arc(cx, cy, r, 90f, 180f, GlassInk.Line, 2.6f);
        for (int deg = 0; deg <= 90; deg += 15)
        {
            double t = deg * System.Math.PI / 180.0;
            float x = (float)System.Math.Cos(t), y = (float)System.Math.Sin(t), len = deg % 45 == 0 ? 5f : 3f;
            g.Line(cx + x * (r - 2f), cy + y * (r - 2f), cx + x * (r - 2f - len), cy + y * (r - 2f - len), GlassInk.Label, GlassRules.Thin);
        }
        g.Arc(cx, cy, r, 90f, 90f + Nozzle, GlassInk.Accent, 2.6f);
        double n = Nozzle * System.Math.PI / 180.0;
        float nx = (float)System.Math.Cos(n), ny = (float)System.Math.Sin(n);
        float tip = r * 0.6f, k = System.Math.Min(1f, r / 55f);
        g.Quad(cx - ny * 6f * k, cy + nx * 6f * k, cx - ny * 4.2f * k + nx * tip, cy + nx * 4.2f * k + ny * tip, cx + ny * 4.2f * k + nx * tip, cy - nx * 4.2f * k + ny * tip, cx + ny * 6f * k, cy - nx * 6f * k, GlassInk.Data, 0.9f);
        for (int j = 1; j < 3; j++)
            g.Line(cx + nx * tip * j / 3f - ny * 6f * k, cy + ny * tip * j / 3f + nx * 6f * k, cx + nx * tip * j / 3f + ny * 6f * k, cy + ny * tip * j / 3f - nx * 6f * k, GlassInk.Card, GlassRules.Bold);
        g.Dot(cx, cy, 7f * k, GlassInk.Label);
        g.Line(cx + nx * r * 0.62f, cy + ny * r * 0.62f, cx + nx * (r - 3f), cy + ny * (r - 3f), GlassInk.Accent, GlassRules.Line, 0.8f);
        g.Text(cx + r + 3.5f, cy, "AFT", GlassRules.Small, GlassInk.Label);
        g.Number(dial.Right - 1f, dial.Bottom - 7f, Nozzle, 0, GlassRules.Huge, GlassInk.Data, GlassAlign.Right, false, 0, "\u00B0");
        GlassParts.State(g, new GlassRect(left.X, left.Bottom - 17f, left.W, 17f), "REHEAT", ReheatLocked ? "LOCKED" : "READY", ReheatLocked ? GlassInk.Caution : GlassInk.Normal);

        GlassRect engines = GlassParts.Card(g, right.Top(31f), "THRUST");
        for (int i = 0; i < 2; i++)
        {
            float v = i == 0 ? Left : Right, y = engines.Y + 3f + i * 9f;
            g.Text(engines.X, y, i == 0 ? "L" : "R", GlassRules.Text, GlassInk.Label);
            GlassParts.Bar(g, new GlassRect(engines.X + 7f, y - 2f, engines.W - 28f, 4f), v, GlassInk.Accent, d.Throttle);
            g.Number(engines.Right, y, v * 100f, 0, GlassRules.Text);
        }
        GlassRect rest = right.AfterTop(31f);
        if (!g.Full)
        {
            g.Fill(rest, GlassInk.Card);
            GlassRect list = rest.Inset(GlassRules.Pad);
            GlassParts.Row(g, list.Row(0, 5, 0f), new GlassRow { Label = "LIFT DOORS", Text = Lift <= 0.01f ? "SHUT" : Lift >= 0.99f ? "OPEN" : "MOVING", Level = Lift > 0.01f && Lift < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            GlassParts.Row(g, list.Row(1, 5, 0f), new GlassRow { Label = "WINGS", Text = Fold <= 0.01f ? "OUT" : Fold >= 0.99f ? "FOLDED" : "MOVING", Level = Fold <= 0.01f ? GlassLevel.None : GlassLevel.Caution, Bar = -1f });
            GlassParts.Row(g, list.Row(2, 5, 0f), new GlassRow { Label = "HEIGHT", Value = d.HeightShown, Unit = d.LengthUnit, Bar = -1f });
            GlassParts.Row(g, list.Row(3, 5, 0f), new GlassRow { Label = "CLIMB", Value = d.ClimbShown, Unit = d.ClimbUnit, Level = d.Climb < -5f && d.Height < 40f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            GlassParts.Row(g, list.Row(4, 5, 0f), new GlassRow { Label = "FUEL", Value = d.Fuel * 100f, Unit = "%", Level = d.Fuel < 0.07f ? GlassLevel.Warning : d.Fuel < 0.15f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            return;
        }
        GlassRect doors = rest.Row(0, 3), lift = doors.Column(0, 2), wing = doors.Column(1, 2);
        GlassParts.State(g, lift, "LIFT DOORS", Lift <= 0.01f ? "SHUT" : Lift >= 0.99f ? "OPEN" : "MOVING", Lift > 0.01f && Lift < 0.99f ? GlassInk.Caution : GlassInk.Data);
        GlassParts.State(g, wing, "WINGS", Fold <= 0.01f ? "OUT" : Fold >= 0.99f ? "FOLDED" : "MOVING", Fold <= 0.01f ? GlassInk.Data : GlassInk.Caution);
        GlassParts.Value(g, rest.Row(1, 3).Column(0, 2), "HEIGHT", d.HeightShown, 0, d.LengthUnit);
        GlassParts.Value(g, rest.Row(1, 3).Column(1, 2), "CLIMB", d.ClimbShown, d.Imperial ? 0 : 1, d.ClimbUnit, d.Climb < -5f && d.Height < 40f ? GlassInk.Caution : GlassInk.Data, GlassRules.Large, true);
        GlassParts.Value(g, rest.Row(2, 3).Column(0, 2), "FUEL", d.Fuel * 100f, 0, "%", GlassParts.FuelInk(d.Fuel));
        GlassParts.State(g, rest.Row(2, 3).Column(1, 2), "GEAR", GlassFlightPage.GearWord(d.Gear), GlassFlightPage.GearInk(d.Gear));
    }
}

/// <summary>The dorsal bay cell by cell, and the gun.</summary>
internal sealed class Kr37BayPage : GlassPage
{
    public override string Code => "BAY";
    public override string Title => "DORSAL BAY";

    public int Loaded, Rounds;
    /// <summary>Why the bay will not fire, or null.</summary>
    public string Blocked;

    public override void Sample() { Loaded = 9; Rounds = 342; Blocked = null; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        const int cells = Kr37Domain.DorsalCellCount, columns = 4, rows = (cells + columns - 1) / columns;
        GlassRect bay = a.Left(a.W * 0.6f), side = a.AfterLeft(a.W * 0.6f);
        g.Fill(bay, GlassInk.Card);
        g.Text(bay.X + GlassRules.Pad, bay.Y + 5.5f, "KRD-9 KANYUK", GlassRules.Text, GlassInk.Label);
        g.Number(bay.Right - GlassRules.Pad, bay.Y + 5.5f, Loaded, 0, GlassRules.Value, Loaded == 0 ? GlassInk.Warning : Loaded <= 3 ? GlassInk.Caution : GlassInk.Data);
        var grid = new GlassRect(bay.X + GlassRules.Pad, bay.Y + 11.5f, bay.W - 2f * GlassRules.Pad, bay.H - 14.5f);
        for (int i = 0; i < cells; i++)
        {
            GlassRect c = grid.Row(i / columns, rows).Column(i % columns, columns);
            bool full = i < Loaded;
            g.Fill(c, GlassInk.Ground);
            g.Box(c.X, c.Y, c.W, c.H, full ? GlassInk.Normal : GlassInk.Line, GlassRules.Thin);
            g.Number(c.X + 2.5f, c.Y + 5f, i + 1, 0, GlassRules.Small, full ? GlassInk.Data : GlassInk.Off, GlassAlign.Left);
            // The round in its cell, seen from above; an empty cell keeps its hatch lines.
            float mx = c.MidX + 3f, h = c.H * 0.7f, y0 = c.MidY - h * 0.5f, k = h / 24f;
            if (!full) { g.Line(c.Right - 3f, c.Y + 3f, c.X + 9f, c.Bottom - 3f, GlassInk.Line); continue; }
            g.Fill(mx - 1.9f * k, y0 + 5f * k, 3.8f * k, h - 5f * k, GlassInk.Normal);
            g.Triangle(mx, y0, mx - 1.9f * k, y0 + 5f * k, mx + 1.9f * k, y0 + 5f * k, GlassInk.Normal);
            g.Triangle(mx - 1.9f * k, y0 + h - 7f * k, mx - 5.5f * k, y0 + h, mx - 1.9f * k, y0 + h, GlassInk.Normal);
            g.Triangle(mx + 1.9f * k, y0 + h - 7f * k, mx + 5.5f * k, y0 + h, mx + 1.9f * k, y0 + h, GlassInk.Normal);
        }

        GlassRect state = side.Top(20f);
        bool blocked = !string.IsNullOrEmpty(Blocked);
        GlassParts.State(g, state, "LAUNCH", blocked ? "HELD" : Loaded > 0 ? "READY" : "EMPTY", blocked ? GlassInk.Caution : Loaded > 0 ? GlassInk.Normal : GlassInk.Off);
        GlassRect why = side.AfterTop(20f).Top(14f);
        g.Fill(why, GlassInk.Card);
        g.Text(why.X + GlassRules.Pad, why.MidY, blocked ? Blocked : "NO HOLD", GlassRules.Small, blocked ? GlassInk.Caution : GlassInk.Off, GlassAlign.Left, why.W - 6f);
        GlassRect gun = side.AfterTop(20f + GlassRules.Gap + 14f);
        g.Fill(gun, GlassInk.Card);
        g.Text(gun.X + GlassRules.Pad, gun.Y + 5.5f, "GUN 30 MM", GlassRules.Small, GlassInk.Label);
        GlassInk ink = Rounds < 50 ? GlassInk.Warning : Rounds < 120 ? GlassInk.Caution : GlassInk.Data;
        g.Number(gun.Right - GlassRules.Pad, gun.Y + System.Math.Min(20f, gun.H - 9f), Rounds, 0, GlassRules.Huge, ink, GlassAlign.Right, false, 0, null, gun.W - 6f);
        if (gun.H < 38f) return;
        g.Text(gun.Right - GlassRules.Pad, gun.Y + 31.5f, "ROUNDS", GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        var belt = new GlassRect(gun.X + GlassRules.Pad, gun.Bottom - 8f, gun.W - 2f * GlassRules.Pad, 4f);
        if (belt.Y > gun.Y + 36f) GlassParts.Bar(g, belt, Rounds / (float)Kr37Domain.CannonAmmoRounds, ink);
    }
}
