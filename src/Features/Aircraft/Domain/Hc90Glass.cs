using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Live CockpitGlass display layout &amp; pages for HC-90 Albatross's panoramic port command bridge.</summary>
internal static class Hc90Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_HC90Albatross", "HC-90", "ALBATROSS", 0x5EC7D4, Outline(),
        new[]
        {
            "HVDC BUS|12 KV RING, 8x58 MW",
            "COAX PODS|16 ROTORS, TILT 0-24",
            "FLIGHT CTRL|HOVER LOCK & FBW",
            "UCAV BAY|T-DOORS & TRAPEZE",
            "PONTOONS|AMPHIBIOUS TRIM",
            "POINT DEF|CIWS, HEL & RAM",
            "VLS DECK|BRIDGE 3 CELLS",
            "BRIDGE|PANORAMIC AVIONICS",
        },
        new[]
        {
            new CockpitGlassScreen("Screen_Helm_PFD", 42f, 32f, 105.9f, "FLT", "NAV") { Chair = true },
            new CockpitGlassScreen("TacticalScreen", 42f, 32f, 116.2f) { Chair = true },
            new CockpitGlassScreen("Screen_Helm_Pods", 42f, 32f, 116.2f, "POD", "NAV") { Chair = true },
            new CockpitGlassScreen("Screen_Helm_Bay", 32f, 23.5f, 111.9f, "BAY", "STO", "DEF") { Chair = true },
            new CockpitGlassScreen("Screen_Helm_Sys", 64f, 32f, 160.8f, "SYS", "POD", "DEF") { Chair = true },
            new CockpitGlassScreen("Screen_Copilot_PFD", 42f, 32f, 105.9f, "FLT", "DEF") { Chair = true },
            new CockpitGlassScreen("Screen_Copilot_Pods", 42f, 32f, 116.2f, "POD", "SYS") { Chair = true },
            new CockpitGlassScreen("Screen_Copilot_Bay", 32f, 23.5f, 111.9f, "BAY", "STO") { Chair = true },
            new CockpitGlassScreen("Screen_Overhead_Bus", 94f, 34f, 160.6f, "POD", "SYS") { Chair = true },
            new CockpitGlassScreen("Screen_TacMap", 162f, 280f, 240.0f, "DEF", "SYS") { Chair = true },
        },
        () => new GlassPage[]
        {
            new Hc90PodsPage(),
            new Hc90BayPage(),
            new Hc90DefPage(),
            new Hc90NavPage(),
        }) { BootInAir = true };

    // Twin-hull catamaran, 6 cantilevered outboard pads, 8 coaxial rotor rings, 4 cross-bridges, port island (142/71/79 = 292 segs).
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 178f, length: 180f,
        top: "-200 1000 -340 860 -367 450 -367 -450 -330 -880 -220 -1000 -167 -880 -167 860 -200 1000;-367 600 -589 557 -589 377 -367 334;-367 133 -589 90 -589 -90 -367 -133;-367 -334 -589 -377 -589 -557 -367 -600;-367 700 -811 700;-633 700 -667 805 -756 869 -866 869 -955 805 -989 700 -955 595 -866 531 -756 531 -667 595 -633 700;-367 233 -811 233;-633 233 -667 338 -756 403 -866 403 -955 338 -989 233 -955 129 -866 64 -756 64 -667 129 -633 233;-367 -233 -811 -233;-633 -233 -667 -129 -756 -64 -866 -64 -955 -129 -989 -233 -955 -338 -866 -403 -756 -403 -667 -338 -633 -233;-367 -700 -811 -700;-633 -700 -667 -595 -756 -531 -866 -531 -955 -595 -989 -700 -955 -805 -866 -869 -756 -869 -667 -805 -633 -700;200 1000 340 860 367 450 367 -450 330 -880 220 -1000 167 -880 167 860 200 1000;367 600 589 557 589 377 367 334;367 133 589 90 589 -90 367 -133;367 -334 589 -377 589 -557 367 -600;367 700 811 700;989 700 955 805 866 869 756 869 667 805 633 700 667 595 756 531 866 531 955 595 989 700;367 233 811 233;989 233 955 338 866 403 756 403 667 338 633 233 667 129 756 64 866 64 955 129 989 233;367 -233 811 -233;989 -233 955 -129 866 -64 756 -64 667 -129 633 -233 667 -338 756 -403 866 -403 955 -338 989 -233;367 -700 811 -700;989 -700 955 -595 866 -531 756 -531 667 -595 633 -700 667 -805 756 -869 866 -869 955 -805 989 -700;-167 722 167 722 167 678 -167 678 -167 722;-167 255 167 255 167 211 -167 211 -167 255;-167 -211 167 -211 167 -255 -167 -255 -167 -211;-167 -678 167 -678 167 -722 -167 -722 -167 -678;-322 356 -211 356 -211 -22 -322 -22 -322 356",
        side: "991 -72 902 -23 791 0 -854 0 -998 -30 -1009 -97 -898 -132 -620 -141 702 -141 902 -117 991 -72;524 -88 -543 -88 -620 -114 -520 -139 502 -139 602 -114 524 -88;368 -50 57 -50 57 -114 368 -114 368 -50;213 -50 213 -114;346 0 -32 0 -32 50 80 50 102 142 324 142 346 50 346 0;324 102 106 102 106 131 324 131 324 102;280 142 102 142 102 167 280 167 280 142;180 167 146 267 113 167;146 267 146 300;246 167 246 190 224 201 202 190 202 167;196 167 196 187 180 196 163 187 163 167;722 12 660 12 660 161 722 161 722 12;863 150 518 150;863 23 518 23;255 12 193 12 193 161 255 161 255 12;396 150 52 150;396 23 52 23;-212 12 -274 12 -274 161 -212 161 -212 12;-70 150 -415 150;-70 23 -415 23;-678 12 -740 12 -740 161 -678 161 -678 12;-537 150 -882 150;-537 23 -882 23",
        front: "-383 0 -150 0 -150 -119 -206 -141 -328 -141 -383 -119 -383 0;-383 -88 -422 -108 -420 -134 -383 -139;150 0 383 0 383 -119 328 -141 206 -141 150 -119 150 0;383 -88 422 -108 420 -134 383 -139;-150 -6 150 -6 150 -44 -150 -44 -150 -6;-150 -6 -50 -44 50 -6 150 -44;-150 -44 -50 -6 50 -44 150 -6;-133 -50 133 -50 133 -114 -133 -114 -133 -50;0 -50 0 -114;-383 0 -589 0 -589 -16 -383 -39;383 0 589 0 589 -16 383 -39;-383 -23 -780 101 -780 68 -383 -57;-383 -57 -578 34 -780 68;383 -23 780 101 780 68 383 -57;383 -57 578 34 780 68;-842 12 -780 12 -780 161 -842 161 -842 12;-989 150 -633 150;-989 23 -633 23;780 12 842 12 842 161 780 161 780 12;633 150 989 150;633 23 989 23;-322 0 -211 0 -211 90 -203 102 -203 142 -318 142 -322 50 -322 0;-318 102 -203 102 -203 131 -318 131 -318 102;-294 142 -239 142 -239 167 -294 167 -294 142;-287 167 -267 267 -247 167;-267 267 -267 300");
}

/// <summary>Eight coaxial tilt-rotor pods, 12 kV HVDC ring bus power, rotor RPM, hover lock, and flotation trim.</summary>
internal sealed class Hc90PodsPage : GlassPage
{
    public const int Pods = 8;
    private static readonly string[] Names = { "L1", "L2", "L3", "L4", "R1", "R2", "R3", "R4" };
    private static readonly float[] X = { -.811f, -.811f, -.811f, -.811f, .811f, .811f, .811f, .811f };
    private static readonly float[] Y = { .700f, .233f, -.233f, -.700f, .700f, .233f, -.233f, -.700f };

    public override string Code => "POD";
    public override string Title => "COAXIAL PODS";

    public readonly float[] Pod = new float[Pods];
    public float TiltDeg, BusMw = 464f, Rpm = 1f;
    public bool HoverLocked, Afloat;

    public override void Sample(int state)
    {
        for (int i = 0; i < Pods; i++) Pod[i] = 1f;
        TiltDeg = state == 1 ? 0f : 24f;
        BusMw = state == 1 ? 318f : 464f;
        Rpm = state == 1 ? 0.68f : 0.96f;
        HoverLocked = state == 1;
        Afloat = state == 2;
        if (state == 1) { Pod[2] = 0.42f; Pod[7] = 0f; }
    }

    private static GlassInk PodInk(float health) =>
        health <= 0f ? GlassInk.Warning : health < 0.99f ? GlassInk.Caution : GlassInk.Accent;

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        if (a.W > a.H * 1.45f)
        {
            float shipW = a.W * 0.40f;
            Ship(g, d, a.Left(shipW));
            GlassRect right = a.AfterLeft(shipW);
            Stats(g, right.Top(right.H * 0.40f));
            Bars(g, right.AfterTop(right.H * 0.40f));
            return;
        }
        float topH = a.H * 0.50f;
        GlassRect upper = a.Top(topH), lower = a.AfterTop(topH);
        Ship(g, d, upper.Left(upper.W * 0.54f));
        Stats(g, upper.AfterLeft(upper.W * 0.54f));
        Bars(g, lower);
    }

    private void Ship(GlassPainter g, GlassData d, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        float half = System.Math.Min(r.W * 0.5f - 3f, r.H * 0.5f - 3f);
        float cx = r.MidX, cy = r.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, half, GlassInk.Label, GlassRules.Hair);
        float mark = System.Math.Max(1.8f, half * 0.085f);
        for (int i = 0; i < Pods; i++)
            g.Dot(cx + X[i] * half, cy - Y[i] * half, mark, PodInk(Pod[i]));
    }

    private void Stats(GlassPainter g, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        GlassRect list = r.Inset(GlassRules.Pad);
        GlassLevel busLv = BusMw < 232f ? GlassLevel.Warning : BusMw < 420f ? GlassLevel.Caution : GlassLevel.None;
        GlassParts.Row(g, list.Row(0, 4, 0f), new GlassRow { Label = "BUS", Value = BusMw, Unit = "MW", Level = busLv, Bar = BusMw / 464f });
        GlassParts.Row(g, list.Row(1, 4, 0f), new GlassRow { Label = "TILT", Value = TiltDeg, Unit = "\u00B0", Bar = TiltDeg / 24f });
        GlassParts.Row(g, list.Row(2, 4, 0f), new GlassRow { Label = "RPM", Value = Rpm * 100f, Unit = "%", Bar = Rpm });
        GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow
        {
            Label = "MODE",
            Text = Afloat ? "AFLOAT" : HoverLocked ? "HOVER" : "CRUISE",
            Level = Afloat || HoverLocked ? GlassLevel.Caution : GlassLevel.Normal,
            Bar = -1f,
        });
    }

    private void Bars(GlassPainter g, GlassRect r)
    {
        GlassRect body = GlassParts.Card(g, r, r.W > 90f ? "POD HEALTH %" : "PODS");
        for (int i = 0; i < Pods; i++)
        {
            GlassRect row = body.Column(i / 4, 2, 4f).Row(i % 4, 4, 0.8f);
            GlassInk ink = PodInk(Pod[i]);
            bool num = row.W > 38f;
            g.Text(row.X, row.MidY, Names[i], GlassRules.Small, GlassInk.Label);
            float bx = row.X + 8.5f;
            float bw = System.Math.Max(4f, row.W - 8.5f - (num ? 12.5f : 0f));
            float bh = System.Math.Min(4.5f, System.Math.Max(2f, row.H - 2f));
            GlassParts.Bar(g, new GlassRect(bx, row.MidY - bh * 0.5f, bw, bh), Pod[i], ink);
            if (num) g.Number(row.Right, row.MidY, Pod[i] * 100f, 0, GlassRules.Small, ink == GlassInk.Accent ? GlassInk.Data : ink, GlassAlign.Right);
        }
    }
}

/// <summary>Ventral 608 m2 UCAV bay T-doors, telescopic catch-trapeze, bow/stern boarding ramps &amp; pontoon float.</summary>
internal sealed class Hc90BayPage : GlassPage
{
    public override string Code => "BAY";
    public override string Title => "UCAV BAY";

    public float BayOpen, Trapeze, Ramps;
    public bool Afloat, OnLegs;
    public int Inbound;

    public override void Sample(int state)
    {
        if (state == 0) { BayOpen = 0f; Trapeze = 0f; Ramps = 0f; Afloat = false; Inbound = 0; }
        else if (state == 1) { BayOpen = 0.55f; Trapeze = 0.80f; Ramps = 0f; Afloat = false; Inbound = 3; }
        else { BayOpen = 1f; Trapeze = 1f; Ramps = 1f; Afloat = true; Inbound = 4; }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        if (a.W > a.H * 1.45f)
        {
            GlassRect left = a.Left(a.W * 0.44f);
            GlassRect right = a.AfterLeft(a.W * 0.44f);
            Tiles(g, left);
            StatusList(g, right);
            return;
        }
        GlassRect upper = a.Top(a.H * 0.48f);
        GlassRect lower = a.AfterTop(a.H * 0.48f);
        Tiles(g, upper);
        StatusList(g, lower);
    }

    private void Tiles(GlassPainter g, GlassRect r)
    {
        GlassRect top = r.Top(r.H * 0.5f - GlassRules.Gap * 0.5f);
        GlassRect bot = r.AfterTop(r.H * 0.5f - GlassRules.Gap * 0.5f);
        StateTile(g, top.Left(top.W * 0.5f - GlassRules.Gap * 0.5f), "DOOR", BayOpen, "OPEN", "SHUT");
        StateTile(g, top.AfterLeft(top.W * 0.5f - GlassRules.Gap * 0.5f), "TRAP", Trapeze, "EXT", "STOW");
        StateTile(g, bot.Left(bot.W * 0.5f - GlassRules.Gap * 0.5f), "RAMP", Ramps, "DOWN", "UP");
        GlassParts.State(g, bot.AfterLeft(bot.W * 0.5f - GlassRules.Gap * 0.5f), "HULL", OnLegs ? "LEGS" : Afloat ? "FLOAT" : "FLY", OnLegs || Afloat ? GlassInk.Normal : GlassInk.Info);
    }

    private static void StateTile(GlassPainter g, GlassRect r, string label, float v, string full, string shut)
    {
        bool moving = v > 0.01f && v < 0.99f;
        if (moving) GlassParts.Value(g, r, label, v * 100f, 0, r.W < 48f ? null : "%", GlassInk.Caution, GlassRules.Value);
        else GlassParts.State(g, r, label, v >= 0.5f ? full : shut, v >= 0.5f ? GlassInk.Caution : GlassInk.Normal);
    }

    private void StatusList(GlassPainter g, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        GlassRect list = r.Inset(GlassRules.Pad);
        GlassParts.Row(g, list.Row(0, 4, 0f), new GlassRow { Label = "LAUNCH RAILS", Text = "READY", Level = GlassLevel.Normal, Bar = -1f });
        GlassParts.Row(g, list.Row(1, 4, 0f), new GlassRow { Label = "TOW BULLET", Text = Trapeze > 0.5f ? "ARMED" : "STOW", Level = Trapeze > 0.5f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, list.Row(2, 4, 0f), new GlassRow { Label = "HANGAR 608 M2", Text = BayOpen > 0.5f ? "LIVE" : "SEALED", Level = BayOpen > 0.5f ? GlassLevel.Caution : GlassLevel.None, Bar = BayOpen });
        GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow { Label = "THREATS", Value = Inbound, Level = Inbound > 0 ? GlassLevel.Warning : GlassLevel.None, Bar = -1f });
    }
}

/// <summary>Point-defence radar scope (CIWS, 150 kW HEL, RAM, Bridge 3 VLS cells, decoys).</summary>
internal sealed class Hc90DefPage : GlassPage
{
    private const float Reach = 9000f;

    public override string Code => "DEF";
    public override string Title => "POINT DEFENCE";

    public bool CiwsReady = true, HelReady = true, RamReady = true;
    public int VlsCells = Hc90Domain.CellRounds;
    public string Fire = "AUTO DEF";

    public override void Sample(int state)
    {
        CiwsReady = state != 1;
        HelReady = true;
        RamReady = true;
        VlsCells = state == 1 ? 6 : Hc90Domain.CellRounds;
        Fire = state == 1 ? "ENGAGING" : state == 2 ? "ALL THREATS" : "AUTO DEF";
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool wide = a.W > a.H * 1.15f;
        GlassRect scope, rest;
        if (wide)
        {
            float size = System.Math.Min(a.H, a.W * 0.54f);
            scope = a.Left(size);
            rest = a.AfterLeft(size);
        }
        else
        {
            float size = System.Math.Min(a.W, System.Math.Max(24f, a.H - 44f - GlassRules.Gap));
            scope = a.Top(size);
            rest = a.AfterTop(size);
        }

        g.Fill(scope, GlassInk.Card);
        float r = System.Math.Min(scope.W, scope.H) * 0.5f - 3f;
        float cx = scope.MidX, cy = scope.MidY;
        if (r > 6f)
        {
            for (int i = 1; i <= 3; i++)
                g.Ring(cx, cy, r * i / 3f, GlassInk.Line, i == 3 ? GlassRules.Line : GlassRules.Hair);
            for (int i = 0; i < 12; i++)
            {
                double t = i * System.Math.PI / 6.0;
                float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
                g.Line(cx + x * r, cy + y * r, cx + x * (r - 2.5f), cy + y * (r - 2.5f), GlassInk.Label, GlassRules.Thin);
            }
            CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r * 0.25f, GlassInk.Accent, GlassRules.Hair);
            for (int i = d.ThreatCount - 1; i >= 0; i--)
            {
                double t = d.Threats[i].Bearing * System.Math.PI / 180.0;
                float at = r * GlassParts.Clamp01(d.Threats[i].Range / Reach);
                float tx = cx + (float)System.Math.Sin(t) * at, ty = cy - (float)System.Math.Cos(t) * at;
                g.Line(cx, cy, tx, ty, GlassInk.Warning, GlassRules.Hair, 0.6f);
                g.Diamond(tx, ty, i == 0 ? 3.2f : 2.2f, GlassInk.Warning);
            }
        }

        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(GlassRules.Pad);
        int rows = rest.H >= 48f ? 5 : 4;
        GlassParts.Row(g, list.Row(0, rows, 0f), new GlassRow { Label = "MODE", Text = Fire ?? "---", Level = d.ThreatCount > 0 ? GlassLevel.Warning : GlassLevel.Normal, Bar = -1f });
        GlassParts.Row(g, list.Row(1, rows, 0f), new GlassRow { Label = "CIWS", Text = CiwsReady ? "READY" : "RELOAD", Level = CiwsReady ? GlassLevel.Normal : GlassLevel.Caution, Bar = -1f });
        GlassParts.Row(g, list.Row(2, rows, 0f), new GlassRow { Label = "150KW HEL", Text = HelReady ? "READY" : "COOL", Level = HelReady ? GlassLevel.Normal : GlassLevel.Caution, Bar = -1f });
        GlassParts.Row(g, list.Row(3, rows, 0f), new GlassRow { Label = "VLS CELLS", Value = VlsCells, Level = VlsCells <= 4 ? GlassLevel.Caution : GlassLevel.None, Bar = VlsCells / (float)Hc90Domain.CellRounds });
        if (rows >= 5)
            GlassParts.Row(g, list.Row(4, rows, 0f), new GlassRow { Label = "INBOUND", Value = d.ThreatCount, Level = d.ThreatCount > 0 ? GlassLevel.Warning : GlassLevel.Normal, Bar = -1f });
    }
}

/// <summary>Carrier navigation compass rose with heading, track, ground speed &amp; nacelle tilt.</summary>
internal sealed class Hc90NavPage : GlassPage
{
    private static readonly string[] Marks = { "N", "30", "60", "E", "120", "150", "S", "210", "240", "W", "300", "330" };

    public override string Code => "NAV";
    public override string Title => "NAVIGATION";

    public float Track = float.NaN, GroundSpeed, TiltDeg;
    public bool HoverLocked;

    public override void Sample(int state)
    {
        Track = state == 2 ? 359f : state == 1 ? float.NaN : 72f;
        GroundSpeed = state == 2 ? 92f : state == 1 ? 0f : 68f;
        TiltDeg = state == 1 ? 0f : 24f;
        HoverLocked = state == 1;
    }

    private static float Ring(GlassRect a, out GlassRect rose, out GlassRect list)
    {
        bool wide = a.W > a.H * 1.25f;
        float size = wide ? System.Math.Min(a.H, a.W * 0.56f) : System.Math.Max(26f, a.H - 36f - GlassRules.Gap);
        rose = wide ? a.Left(size) : a.Top(size);
        list = wide ? a.AfterLeft(size) : a.AfterTop(size);
        return System.Math.Min(rose.W, rose.H) * 0.5f - 3f;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float r = Ring(a, out GlassRect rose, out GlassRect list);
        float cx = rose.MidX, cy = rose.MidY;
        g.Fill(rose, GlassInk.Card);
        if (r > 6f)
        {
            g.Ring(cx, cy, r, GlassInk.Line, GlassRules.Line);
            for (int i = 0; i < 12; i++)
            {
                double t = (i * 30f - d.Heading) * System.Math.PI / 180.0;
                float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
                if (r > 32f || i % 3 == 0)
                    g.Text(cx + x * (r - 8f), cy + y * (r - 8f), Marks[i], i % 3 == 0 ? GlassRules.Value : GlassRules.Small, i % 3 == 0 ? GlassInk.Data : GlassInk.Label, GlassAlign.Centre);
            }
            CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r * 0.40f, GlassInk.Accent, GlassRules.Hair);
            GlassParts.Threats(g, d, cx, cy, System.Math.Max(6f, r - 14f));
        }

        bool wide = list.X > rose.X + 1f;
        GlassRect Cell(int i) => wide ? list.Row(i, 4) : list.Row(i / 2, 2).Column(i % 2, 2);
        GlassParts.Value(g, Cell(0), "HDG", System.Math.Floor(((d.Heading % 360f) + 360.5f) % 360f), 0, null, GlassInk.Data, GlassRules.Value, false, 3);
        if (float.IsNaN(Track)) GlassParts.State(g, Cell(1), "TRK", "---", GlassInk.Off);
        else GlassParts.Value(g, Cell(1), "TRK", System.Math.Floor((Track + 360.5f) % 360f), 0, null, GlassInk.Data, GlassRules.Value, false, 3);
        GlassParts.Value(g, Cell(2), "GS", d.Imperial ? GroundSpeed * 1.94384f : GroundSpeed * 3.6f, 0, wide ? d.SpeedUnit : null, GlassInk.Data, GlassRules.Value);
        GlassParts.Value(g, Cell(3), HoverLocked ? "LOCK" : "TILT", TiltDeg, 0, "\u00B0", HoverLocked ? GlassInk.Caution : GlassInk.Info, GlassRules.Value);
    }

    public override void DrawLive(GlassPainter g, GlassData d, GlassRect a)
    {
        float r = Ring(a, out GlassRect rose, out _);
        if (r <= 6f) return;
        float cx = rose.MidX, cy = rose.MidY;
        for (int i = 0; i < 36; i++)
        {
            double t = (i * 10f - d.Heading) * System.Math.PI / 180.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t), len = i % 3 == 0 ? 3.2f : 1.8f;
            g.Line(cx + x * r, cy + y * r, cx + x * (r - len), cy + y * (r - len), GlassInk.Label, i % 9 == 0 ? GlassRules.Line : GlassRules.Hair);
        }
        g.Triangle(cx, cy - r + 3.5f, cx - 2.2f, cy - r - 1f, cx + 2.2f, cy - r - 1f, GlassInk.Data);
        if (!float.IsNaN(Track))
        {
            double t = (Track - d.Heading) * System.Math.PI / 180.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
            g.Line(cx + x * r * 0.44f, cy + y * r * 0.44f, cx + x * (r - 12f), cy + y * (r - 12f), GlassInk.Normal, GlassRules.Line);
        }
    }
}
