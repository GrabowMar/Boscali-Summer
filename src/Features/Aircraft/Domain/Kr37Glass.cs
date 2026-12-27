using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the KR-37: its outline, its self-test, what each screen shows.</summary>
internal static class Kr37Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_KR37Rosomakha", "KR-37", "ROSOMAKHA", 0xF0A04B, Outline(),
        new[]
        {
            "BUS|TWO GENERATORS",
            "CONTROLS|CANARDS, SWEPT WINGS",
            "ENGINES|TWO, REHEAT",
            "NOZZLES|THREE BEARING JOINTS",
            "LIFT FAN|SHAFT AND DOORS",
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
        span: 22.82f, length: 32.04f,
        top: "0 1000 -21 956 -36 953 -39 900 -48 899 -47 871 -85 744 -92 627 -143 624 -144 608 -277 487 -277 420 -147 424 -149 373 -193 141 -215 140 -695 260 -704 307 -712 285 -712 75 -704 45 -696 120 -684 121 -620 77 -616 64 -603 65 -561 37 -559 24 -535 19 -499 -7 -495 -20 -481 -19 -169 -236 -169 -660 -180 -687 -313 -875 -315 -937 -291 -933 -288 -941 -287 -929 -245 -917 -232 -924 -228 -912 -171 -899 -157 -955 -135 -955 -123 -919 -123 -419 -35 -425 -25 -389 25 -389 35 -425 123 -419 123 -919 147 -1000 171 -899 228 -912 232 -924 245 -917 287 -929 288 -941 291 -933 315 -937 313 -875 180 -687 169 -660 169 -236 471 -25 495 -20 499 -7 539 21 559 24 560 36 604 67 616 64 620 77 684 121 696 120 704 45 712 75 712 285 704 307 691 259 225 143 193 141 149 373 147 424 277 420 277 487 144 608 143 624 92 627 85 744 47 871 48 899 39 900 36 953 21 956 0 1000;-52 337 -87 325 -103 301 -103 -292 -36 -333 -23 -364 12 -369 35 -333 103 -292 103 301 61 337 -52 337;-65 300 67 299 65 112 -67 113 -65 300;-65 -105 67 -107 65 -292 -67 -291 -65 -105;-65 97 67 96 65 -89 -67 -88 -65 97;-441 195 -441 -47;-431 -49 -428 15 -175 -129 -172 -216 -147 -211 -147 123 -209 137 -215 91 -428 157 -431 195;441 195 429 157 215 91 209 137 147 123 147 -211 172 -211 175 -129 428 15 441 -47 441 195;145 312 103 312;35 -344 116 -344 135 -251;-141 -211 -115 -344 -36 -344;-103 312 -145 312;-695 239 -695 129;-683 125 -681 159 -455 29 -453 -39;-455 167 -695 239",
        side: "-1000 -61 -937 -72 -919 -97 -872 -101 -427 -97 -424 -137 -392 -144 -367 -133 -320 -137 -303 -145 -303 -161 -105 -161 -101 -169 -39 -169 -29 -160 -9 -160 25 -183 67 -188 221 -183 228 -160 467 -163 709 -152 773 -160 784 -144 808 -148 815 -139 936 -115 1000 -92 819 -45 707 11 661 19 547 9 516 -13 343 -13 301 1 -295 1 -345 -44 -529 -44 -601 -21 -791 188 -892 185 -880 132 -889 129 -877 127 -865 39 -873 37 -863 36 -852 -43 -920 -44 -1000 -61;-288 -99 -285 -161;-269 -147 313 -160 315 -76 57 -93 -179 -60 -180 -91 -288 -99;-331 -35 -223 -49 -57 -37 315 -44 315 -28 -331 -35;-951 -69 -669 -69 -931 -72;-885 173 -852 171 -776 -32 -851 -32;-851 -43 -559 -43;316 -44 387 -55 316 -63;619 -156 624 -125 608 -124 624 -55 419 -68 491 -51 316 -28;789 -35 627 -57;809 -147 819 -45",
        front: "-1000 -101 -985 -121 -976 -107 -808 -103 -803 -109 -800 -103 -715 -100 -709 -108 -705 -100 -553 -96 -555 -128 -539 -128 -543 -111 -525 -107 -523 -95 -443 -93 -417 -107 -363 -103 -364 -125 -349 -124 -352 -103 -239 -105 -235 -132 -212 -143 -208 -189 -197 -211 -169 -228 -125 -224 -123 -248 -108 -264 -92 -257 -85 -224 -57 -227 -55 -239 -40 -239 -37 -227 37 -227 40 -239 55 -239 57 -227 171 -228 172 -220 200 -207 212 -143 235 -132 239 -105 352 -103 349 -124 364 -125 363 -103 419 -107 443 -93 521 -95 529 -109 543 -111 539 -128 555 -128 553 -96 705 -100 709 -108 715 -100 800 -103 803 -109 809 -103 976 -107 985 -121 1000 -108 991 -92 947 -96 223 -56 293 264 191 -59 143 -44 100 3 67 3 3 27 -35 20 -67 3 -100 3 -143 -44 -191 -59 -293 264 -223 -56 -947 -96 -991 -92 -1000 -101");
}

/// <summary>Short take-off and hover: where the nozzles point, what the lift fan, wings and engines do.</summary>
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
            GlassParts.Row(g, list.Row(0, 5, 0f), new GlassRow { Label = "FAN DOORS", Text = Lift <= 0.01f ? "SHUT" : Lift >= 0.99f ? "OPEN" : "MOVING", Level = Lift > 0.01f && Lift < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            GlassParts.Row(g, list.Row(1, 5, 0f), new GlassRow { Label = "WINGS", Text = Fold <= 0.01f ? "OUT" : Fold >= 0.99f ? "FOLDED" : "MOVING", Level = Fold <= 0.01f ? GlassLevel.None : GlassLevel.Caution, Bar = -1f });
            GlassParts.Row(g, list.Row(2, 5, 0f), new GlassRow { Label = "HEIGHT", Value = d.HeightShown, Unit = d.LengthUnit, Bar = -1f });
            GlassParts.Row(g, list.Row(3, 5, 0f), new GlassRow { Label = "CLIMB", Value = d.ClimbShown, Unit = d.ClimbUnit, Level = d.Climb < -5f && d.Height < 40f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            GlassParts.Row(g, list.Row(4, 5, 0f), new GlassRow { Label = "FUEL", Value = d.Fuel * 100f, Unit = "%", Level = d.Fuel < 0.07f ? GlassLevel.Warning : d.Fuel < 0.15f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            return;
        }
        GlassRect doors = rest.Row(0, 3), fan = doors.Column(0, 2), wing = doors.Column(1, 2);
        GlassParts.State(g, fan, "FAN DOORS", Lift <= 0.01f ? "SHUT" : Lift >= 0.99f ? "OPEN" : "MOVING", Lift > 0.01f && Lift < 0.99f ? GlassInk.Caution : GlassInk.Data);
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
