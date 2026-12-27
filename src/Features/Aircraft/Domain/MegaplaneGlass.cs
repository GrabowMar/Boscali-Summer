using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the KY-44: the panel of two pilots and the four desks of the bridge behind them.</summary>
internal static class MegaplaneGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_Megaplane", "KY-44", "GROZA", 0x6FD3C4, Outline(),
        new[]
        {
            "REACTOR|CORE, SHIELD, RELIEF VENT",
            "COOLING|LOOPS LEFT AND RIGHT",
            "PODS|EIGHT ON THE WING",
            "LIFT BANKS|DOORS AND VANES",
            "GEAR|LEGS AND DOORS",
            "FIGHTER BAY|TRAPEZES AND STERN DECK",
            "DEFENCE|TURRETS AND RADAR",
            "RAMP|HINGE AND LOCKS",
        },
        new[]
        {
            new CockpitGlassScreen("TacticalScreen", 37.2f, 36f, 97f),
            new CockpitGlassScreen("FlightDeck_Glass_PilotFlight", 33.8f, 33.8f, 92f, "FLT", "CLB"),
            new CockpitGlassScreen("SystemsScreen", 63f, 21.5f, 122f, "PLT"),
            new CockpitGlassScreen("FlightDeck_Glass_Centre", 33.8f, 33.8f, 117f, "NAV", "DEF"),
            new CockpitGlassScreen("FlightDeck_Glass_PilotInner", 33.8f, 33.8f, 104f, "PLT", "ENG"),
            new CockpitGlassScreen("FlightDeck_Glass_PilotOuter", 33.8f, 33.8f, 127f, "LFT", "SYS"),
            new CockpitGlassScreen("FlightDeck_Glass_PilotDesk", 26.8f, 26f, 95f, "BAY", "STO"),
            // The second pilot's half is laid out for the chair in front of it, but a little larger, so that the first can read it too.
            new CockpitGlassScreen("FlightDeck_Glass_CopilotFlight", 33.8f, 33.8f, 125f, "FLT", "NAV") { Chair = true },
            new CockpitGlassScreen("FlightDeck_Glass_CopilotInner", 33.8f, 33.8f, 140f, "CLB", "PLT") { Chair = true },
            new CockpitGlassScreen("FlightDeck_Glass_CopilotOuter", 33.8f, 33.8f, 145f, "CTL", "LFT") { Chair = true },
            new CockpitGlassScreen("FlightDeck_Glass_CopilotDesk", 26.8f, 26f, 115f, "STO", "BAY") { Chair = true },
            new CockpitGlassScreen("FlightDeck_Glass_OutboardPort", 33.6f, 24.8f, 130f, "DEF") { Chair = true },
            new CockpitGlassScreen("FlightDeck_Glass_OutboardStarboard", 33.6f, 24.8f, 130f, "SYS") { Chair = true },
            new CockpitGlassScreen("FlightDeck_StationScreen_Nav", 64.4f, 40.3f, 160f, "NAV", "CLB") { Chair = true },
            new CockpitGlassScreen("FlightDeck_StationScreen_Comms", 64.4f, 40.3f, 160f, "DEF", "STO") { Chair = true },
            new CockpitGlassScreen("FlightDeck_StationScreen_Engineering", 64.4f, 40.3f, 160f, "PLT", "SYS") { Chair = true },
            new CockpitGlassScreen("FlightDeck_StationScreen_Cargo", 64.4f, 40.3f, 160f, "BAY", "STO") { Chair = true },
        },
        () => new GlassPage[]
        {
            new GrozaPlantPage(), new GrozaLiftPage(), new GrozaNavigationPage(), new GrozaClimbPage(), new GrozaControlsPage(), new GrozaBayPage(), new GrozaDefencePage(),
        });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 342.14f, length: 278.82f,
        top: "-4 815 -44 745 -79 604 -81 516 -92 511 -97 488 -95 407 -112 355 -112 172 -120 156 -215 160 -225 137 -217 72 -253 48 -265 49 -260 85 -269 108 -349 109 -361 84 -352 1 -603 -107 -617 -105 -624 -80 -672 -80 -680 -96 -675 -135 -741 -168 -753 -167 -759 -148 -808 -148 -815 -161 -812 -209 -955 -293 -1000 -375 -1000 -417 -884 -371 -872 -372 -869 -392 -869 -368 -841 -356 -828 -357 -825 -376 -824 -351 -793 -339 -780 -340 -777 -359 -775 -332 -715 -311 -621 -295 -617 -317 -615 -291 -569 -284 -564 -307 -560 -280 -475 -265 -469 -288 -465 -261 -435 -257 -431 -280 -427 -253 -375 -245 -369 -268 -368 -241 -311 -232 -307 -255 -304 -228 -248 -220 -244 -245 -241 -220 -209 -219 -197 -628 -208 -629 -211 -727 -208 -735 -191 -737 -176 -815 -160 -741 -7 -756 160 -741 176 -815 191 -737 209 -735 211 -640 208 -629 197 -628 209 -219 241 -220 244 -245 248 -220 304 -228 307 -255 311 -232 368 -241 371 -268 375 -245 427 -253 431 -280 435 -257 465 -261 469 -288 475 -265 560 -280 565 -307 569 -284 615 -291 617 -317 621 -295 716 -311 775 -332 777 -359 780 -340 795 -339 824 -351 825 -376 828 -357 843 -356 869 -368 869 -392 872 -373 887 -372 1000 -417 1000 -375 953 -291 809 -207 815 -161 808 -148 759 -148 753 -167 740 -168 675 -135 680 -96 672 -80 625 -80 617 -105 604 -107 352 1 361 84 349 109 271 109 260 85 265 51 252 49 217 72 225 137 215 160 120 156 112 172 112 355 95 407 97 488 92 511 81 516 79 604 35 769 12 808 -4 815;-129 -215 -93 -272 -87 -459 -60 -459 -35 -525 -28 -601 -152 -620 -143 -216 -129 -215;129 -215 143 -216 152 -620 28 -601 35 -525 60 -459 87 -459 93 -272 129 -215",
        side: "-1000 36 -825 13 -816 -1 -731 -27 -687 -25 -628 -41 -483 -129 -484 -147 -461 -140 -393 -153 -213 -153 -212 -167 -196 -153 19 -153 136 -167 196 -164 197 -156 485 -157 493 -169 501 -157 581 -145 788 -145 884 -136 1000 -95 988 -79 929 -44 851 -12 708 3 500 9 467 19 460 44 477 51 237 53 245 32 236 13 140 16 124 31 116 31 116 17 69 20 65 29 4 27 -5 37 -28 29 -145 44 -617 49 -740 136 -736 161 -771 169 -928 157 -928 147 -941 145 -951 129 -964 45 -1000 36;-989 40 -500 -21 -504 4 -320 -17 -272 -3 -219 -16 -215 -3 35 7 4 25;-852 51 -989 40;523 -156 523 -119 485 -107 524 -96 524 -44 157 -52 197 -68 197 -121 249 -121 251 -153;475 -157 481 -133 495 -135 493 -157;525 -93 595 -88 628 -105 592 -127 525 -120;813 -144 816 -111 860 -101 755 -93 753 -39 615 -28 525 -43;861 -32 888 -56 888 -93 967 -76",
        front: "-1000 1 -955 -27 -923 -31 -920 -45 -912 -32 -853 -33 -851 -48 -843 -35 -804 -36 -803 -48 -815 -60 -811 -85 -797 -96 -769 -96 -757 -87 -759 -39 -701 -40 -699 -55 -691 -43 -673 -43 -680 -64 -675 -89 -663 -100 -631 -97 -620 -68 -573 -72 -569 -43 -543 -43 -540 -57 -532 -43 -497 -43 -491 -73 -459 -72 -456 -43 -396 -43 -393 -72 -356 -73 -355 -109 -331 -129 -291 -129 -271 -117 -260 -71 -267 -69 -269 -44 -211 -49 -225 -77 -220 -115 -193 -136 -149 -135 -135 -123 -131 -80 -124 -77 -131 -76 -132 -56 -103 -55 -97 -96 -73 -124 -1 -128 0 -139 1 -128 73 -124 96 -100 103 -55 132 -56 125 -77 136 -124 149 -135 193 -136 220 -115 225 -77 212 -49 272 -43 273 -55 260 -71 268 -113 285 -128 331 -129 355 -109 356 -73 393 -72 396 -43 456 -43 461 -73 495 -72 497 -43 532 -43 535 -57 543 -43 569 -43 573 -72 620 -68 625 -93 663 -100 675 -91 680 -64 673 -43 691 -43 699 -55 701 -40 759 -39 759 -88 769 -96 799 -96 811 -85 815 -60 803 -48 804 -36 843 -35 851 -48 853 -33 912 -32 920 -45 923 -31 955 -27 1000 0 925 -15 721 -16 717 -3 716 -16 220 5 217 17 187 41 181 120 205 121 212 129 83 137 -205 135 -212 129 -205 121 -181 120 -185 45 -220 5 -716 -16 -717 -3 -721 -16 -925 -15 -1000 1;-169 120 168 121 165 45 131 13 72 12 49 25 7 23 13 44 -17 41 -5 35 -7 23 -45 25 -71 12 -131 13 -164 41 -169 120");
}

/// <summary>The reactor, its two cooling loops and what the eight pods make of it.</summary>
internal sealed class GrozaPlantPage : GlassPage
{
    public const int Pods = 8;
    private static readonly string[] Names = { "L1", "L2", "L3", "L4", "R1", "R2", "R3", "R4" };
    // Where the pods hang, in the top view of the outline.
    private static readonly float[] X = { -.175f, -.311f, -.649f, -.784f, .175f, .311f, .649f, .784f }, Y = { .104f, .054f, -.114f, -.182f, .104f, .054f, -.114f, -.182f };

    public override string Code => "PLT";
    public override string Title => "POWER PLANT";

    /// <summary>Health of each pod, 0 to 1: L1 to L4, then R1 to R4, from the hull outwards.</summary>
    public readonly float[] Pod = new float[Pods];
    /// <summary>Power the reactor gives, heat of the core, thrust there is to be had, health of the cooling loops: 0 to 1.</summary>
    public float Power = 1f, Heat, Thrust = 1f, CoolLeft = 1f, CoolRight = 1f;

    public override void Sample(int state)
    {
        for (int i = 0; i < Pods; i++) Pod[i] = 1f;
        Power = Thrust = CoolLeft = CoolRight = 1f;
        Heat = 0f;
        if (state != 1) return;
        Pod[5] = 0.42f; Pod[7] = 0f;
        Power = 0.71f; Heat = 0.64f; Thrust = 0.57f; CoolLeft = 0.22f;
    }

    private static GlassInk PodInk(float health) => health <= 0f ? GlassInk.Warning : health < 0.99f ? GlassInk.Caution : GlassInk.Accent;

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        if (a.W > a.H * 1.6f && a.H < 90f)
        {
            float side = System.Math.Min(a.H * 1.25f, a.W * 0.33f), bars = (a.W - side) * 0.55f;
            Ship(g, d, a.Left(side));
            GlassRect rest = a.AfterLeft(side);
            Bars(g, d, rest.Left(bars));
            Core(g, rest.AfterLeft(bars), true);
            return;
        }
        if (a.W > a.H * 1.5f)
        {
            Ship(g, d, a.Left(a.W * 0.45f));
            GlassRect side = a.AfterLeft(a.W * 0.45f);
            Core(g, side.Top(side.H * 0.48f), false);
            Bars(g, d, side.AfterTop(side.H * 0.48f));
            return;
        }
        float top = a.H * 0.52f;
        GlassRect upper = a.Top(top), lower = a.AfterTop(top);
        Ship(g, d, upper.Left(a.W * 0.55f));
        Core(g, upper.AfterLeft(a.W * 0.55f), false);
        Bars(g, d, lower);
    }

    private void Ship(GlassPainter g, GlassData d, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        float half = System.Math.Min(r.W * 0.5f - 3f, (r.H - 6f) / 1.63f), cy = r.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, r.MidX, cy, half, GlassInk.Label, GlassRules.Hair);
        for (int i = 0; i < Pods; i++)
        {
            float x = r.MidX + X[i] * half, y = cy - Y[i] * half, big = System.Math.Max(1.6f, half * (i % 4 < 2 ? 0.055f : 0.046f));
            g.Fill(x - big * 0.6f, y - big * 1.5f, big * 1.2f, big * 3f, PodInk(Pod[i]));
            if (half > 36f) g.Number(x, y - big * 1.5f - 4f, i % 4 + 1, 0, GlassRules.Small, PodInk(Pod[i]) == GlassInk.Accent ? GlassInk.Label : PodInk(Pod[i]), GlassAlign.Centre);
        }
        // The core and its two coolant packs
        float ry = cy + 0.094f * half;
        float core = System.Math.Max(2f, half * 0.055f);
        g.Dot(r.MidX, ry, core, HeatInk());
        g.Arc(r.MidX, ry, core + 1.8f, 190f, 350f, LoopInk(CoolLeft), GlassRules.Bold);
        g.Arc(r.MidX, ry, core + 1.8f, 10f, 170f, LoopInk(CoolRight), GlassRules.Bold);
    }

    private static GlassInk LoopInk(float v) => v < 0.5f ? GlassInk.Warning : v < 0.99f ? GlassInk.Caution : GlassInk.Info;

    private GlassInk HeatInk() => Heat > 0.6f ? GlassInk.Warning : Heat > 0.1f ? GlassInk.Caution : GlassInk.Data;

    private void Bars(GlassPainter g, GlassData d, GlassRect r)
    {
        // What a pod gives: its health times the reactor's power times the lever.
        GlassRect body = GlassParts.Card(g, r, r.W > 125f ? "PODS   BAR OUTPUT, TICK LEVER, % HEALTH" : r.W > 60f ? "PODS   HEALTH %" : "PODS");
        for (int i = 0; i < Pods; i++)
        {
            GlassRect row = body.Column(i / 4, 2, 6f).Row(i % 4, 4, 1f);
            GlassInk ink = PodInk(Pod[i]);
            bool number = row.W > 42f;
            g.Text(row.X, row.MidY, Names[i], GlassRules.Small, GlassInk.Label);
            float x = row.X + 9.5f, w = row.W - 9.5f - (number ? 13f : 0f), h = System.Math.Min(5f, row.H - 3f);
            GlassParts.Bar(g, new GlassRect(x, row.MidY - h * 0.5f, w, h), Pod[i] * Power * d.Throttle, ink, d.Throttle);
            if (number) g.Number(row.Right, row.MidY, Pod[i] * 100f, 0, GlassRules.Small, ink == GlassInk.Accent ? GlassInk.Data : ink, GlassAlign.Right);
        }
    }

    private void Core(GlassPainter g, GlassRect r, bool wide)
    {
        GlassInk power = Power < 0.3f ? GlassInk.Warning : Power < 0.99f ? GlassInk.Caution : GlassInk.Accent;
        if (wide)
        {
            GlassRect dial = GlassParts.Card(g, r.Left(r.W * 0.44f), "REACTOR");
            float radius = System.Math.Min(dial.W * 0.5f, dial.H * 0.56f) - 3f;
            GlassParts.Dial(g, dial.MidX, dial.MidY + radius * 0.13f, radius, Power, Power * 100f, 0, power);
            r = r.AfterLeft(r.W * 0.44f);
        }
        g.Fill(r, GlassInk.Card);
        GlassRect list = r.Inset(GlassRules.Pad);
        int n = wide ? 4 : 5, at = 0;
        if (!wide) GlassParts.Row(g, list.Row(at++, n, 0f), new GlassRow { Label = "CORE", Value = Power * 100f, Unit = "%", Level = Power < 0.3f ? GlassLevel.Warning : Power < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = Power });
        GlassParts.Row(g, list.Row(at++, n, 0f), new GlassRow { Label = "HEAT", Value = Heat * 100f, Unit = "%", Level = Heat > 0.6f ? GlassLevel.Warning : Heat > 0.1f ? GlassLevel.Caution : GlassLevel.None, Bar = Heat });
        GlassParts.Row(g, list.Row(at++, n, 0f), Loop("COOLANT L", CoolLeft));
        GlassParts.Row(g, list.Row(at++, n, 0f), Loop("COOLANT R", CoolRight));
        GlassParts.Row(g, list.Row(at, n, 0f), new GlassRow { Label = "THRUST", Value = Thrust * 100f, Unit = "%", Level = Thrust < 0.5f ? GlassLevel.Warning : Thrust < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = Thrust });
    }

    private static GlassRow Loop(string name, float v) =>
        new GlassRow { Label = name, Value = v * 100f, Unit = "%", Level = v < 0.5f ? GlassLevel.Warning : v < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = v };
}

/// <summary>What holds the ship up when it is slow: lift banks in the wing, fans in the nose, and the gear under it.</summary>
internal sealed class GrozaLiftPage : GlassPage
{
    public override string Code => "LFT";
    public override string Title => "LIFT AND GEAR";

    public float Lift, Nose, Doors, Legs, Brake;

    public override void Sample(int state)
    {
        Lift = state == 0 ? 1f : 0.46f; Nose = state == 0 ? 0.35f : 1f; Doors = 1f; Legs = state == 0 ? 1f : 0.62f; Brake = state == 0 ? 0f : 0.8f;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect up = a.Top(a.H * 0.6f), down = a.AfterTop(a.H * 0.6f);
        GlassRect ship = up.Left(up.W * 0.6f), side = up.AfterLeft(up.W * 0.6f);
        g.Fill(ship, GlassInk.Card);
        // From the front, with the thrust of the banks under the wing at its real share
        float half = ship.W * 0.5f - 4f, cy = ship.Y + ship.H * 0.36f;
        CockpitOutline.Draw(g, d.Spec.Outline.Front, ship.MidX, cy, half, GlassInk.Label, GlassRules.Hair);
        float room = ship.Bottom - cy - 13f;
        for (int s = -1; s <= 1; s += 2)
            for (int i = 0; i < 2; i++)
            {
                float x = ship.MidX + s * (0.408f + 0.033f * i * 2f) * half, y = cy + 6f;
                g.Fill(x - 1.4f, y, 2.8f, room, GlassInk.Line, 0.45f);
                g.Fill(x - 1.4f, y, 2.8f, room * GlassParts.Clamp01(Lift), GlassInk.Accent);
            }
        g.Fill(ship.MidX - 1.4f, cy + 8f, 2.8f, room - 2f, GlassInk.Line, 0.45f);
        g.Fill(ship.MidX - 1.4f, cy + 8f, 2.8f, (room - 2f) * GlassParts.Clamp01(Nose), GlassInk.Info);
        g.Text(ship.MidX - 0.44f * half, ship.Bottom - 4f, "LIFT", GlassRules.Small, GlassInk.Label, GlassAlign.Centre);
        g.Text(ship.MidX, ship.Bottom - 4f, "NOSE", GlassRules.Small, GlassInk.Label, GlassAlign.Centre);
        g.Text(ship.MidX + 0.44f * half, ship.Bottom - 4f, "LIFT", GlassRules.Small, GlassInk.Label, GlassAlign.Centre);
        GlassParts.Value(g, side.Row(0, 2), "LIFT", Lift * 100f, 0, "%", Lift > 0.01f && Lift < 0.99f ? GlassInk.Caution : GlassInk.Data);
        GlassParts.Value(g, side.Row(1, 2), "NOSE", Nose * 100f, 0, "%");

        g.Fill(down, GlassInk.Card);
        GlassRect list = down.Inset(GlassRules.Pad);
        Travel(g, list.Row(0, 3, 0f), "GEAR DOORS", Doors, "OPEN", "SHUT");
        Travel(g, list.Row(1, 3, 0f), "GEAR LEGS", Legs, "DOWN", "UP");
        GlassParts.Row(g, list.Row(2, 3, 0f), new GlassRow { Label = "WHEEL BRAKES", Value = Brake * 100f, Unit = "%", Bar = Brake });
    }

    private static void Travel(GlassPainter g, GlassRect r, string label, float v, string full, string none)
    {
        bool moving = v > 0.001f && v < 0.999f;
        if (moving) GlassParts.Row(g, r, new GlassRow { Label = label, Value = v * 100f, Unit = "%", Level = GlassLevel.Caution, Bar = v });
        else GlassParts.Row(g, r, new GlassRow { Label = label, Text = v > 0.5f ? full : none, Level = GlassLevel.Normal, Bar = v });
    }
}

/// <summary>A compass with the way over the ground, what the autopilot holds, and missiles by bearing.</summary>
internal sealed class GrozaNavigationPage : GlassPage
{
    private static readonly string[] Marks = { "N", "30", "60", "E", "120", "150", "S", "210", "240", "W", "300", "330" };

    public override string Code => "NAV";
    public override string Title => "NAVIGATION";

    public float Track = float.NaN, GroundSpeed, HoldHeading, HoldAltitude;

    public override void Sample(int state)
    {
        Track = state == 2 ? 359f : state == 1 ? float.NaN : 44f; GroundSpeed = state == 2 ? 288f : 132f; HoldHeading = 48f; HoldAltitude = state == 2 ? 19999f : 2400f;
    }

    private static float Ring(GlassRect a, out GlassRect rose, out GlassRect list)
    {
        bool wide = a.W > a.H * 1.35f;
        float size = wide ? System.Math.Min(a.H, a.W * 0.55f) : a.H - 2f * 17f - 2f * GlassRules.Gap;
        rose = wide ? a.Left(size) : a.Top(size);
        list = wide ? a.AfterLeft(size) : a.AfterTop(size);
        return System.Math.Min(rose.W, rose.H) * 0.5f - 3f;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float r = Ring(a, out GlassRect rose, out GlassRect list);
        float cx = rose.MidX, cy = rose.MidY;
        g.Fill(rose, GlassInk.Card);
        g.Ring(cx, cy, r, GlassInk.Line, GlassRules.Line);
        for (int i = 0; i < 12; i++)
        {
            double t = (i * 30f - d.Heading) * System.Math.PI / 180.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
            if (r > 34f || i % 3 == 0) g.Text(cx + x * (r - 9f), cy + y * (r - 9f), Marks[i], i % 3 == 0 ? GlassRules.Value : GlassRules.Small, i % 3 == 0 ? GlassInk.Data : GlassInk.Label, GlassAlign.Centre);
        }
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r * 0.42f, GlassInk.Accent, GlassRules.Hair);
        GlassParts.Threats(g, d, cx, cy, r - 16f);
        bool wide = list.X > rose.X + 1f;
        GlassRect Cell(int i) => wide ? list.Row(i, 5) : i < 3 ? list.Row(0, 2).Column(i, 3) : list.Row(1, 2).Column(i - 3, 2);
        GlassParts.Value(g, Cell(0), "HDG", System.Math.Floor(((d.Heading % 360f) + 360.5f) % 360f), 0, null, GlassInk.Data, GlassRules.Large, false, 3);
        if (float.IsNaN(Track)) GlassParts.State(g, Cell(1), "TRK", "---", GlassInk.Off);
        else GlassParts.Value(g, Cell(1), "TRK", System.Math.Floor((Track + 360.5f) % 360f), 0, null, GlassInk.Data, GlassRules.Large, false, 3);
        GlassParts.Value(g, Cell(2), "GS", d.Imperial ? GroundSpeed * 1.94384f : GroundSpeed * 3.6f, 0, wide ? d.SpeedUnit : null);
        GlassParts.Value(g, Cell(3), wide ? "HOLD HDG" : "HOLD", System.Math.Floor((HoldHeading + 360.5f) % 360f), 0, null, GlassInk.Info, GlassRules.Large, false, 3);
        GlassParts.Value(g, Cell(4), wide ? "HOLD ALT" : "HOLD", d.Imperial ? HoldAltitude * 3.28084f : HoldAltitude, 0, d.LengthUnit, GlassInk.Info);
    }

    public override void DrawLive(GlassPainter g, GlassData d, GlassRect a)
    {
        float r = Ring(a, out GlassRect rose, out _);
        float cx = rose.MidX, cy = rose.MidY;
        for (int i = 0; i < 72; i++)
        {
            double t = (i * 5f - d.Heading) * System.Math.PI / 180.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t), len = i % 2 == 0 ? 3.4f : 2f;
            g.Line(cx + x * r, cy + y * r, cx + x * (r - len), cy + y * (r - len), GlassInk.Label, i % 6 == 0 ? GlassRules.Line : GlassRules.Hair);
        }
        g.Triangle(cx, cy - r + 4f, cx - 2.4f, cy - r - 1f, cx + 2.4f, cy - r - 1f, GlassInk.Data);
        Bug(g, cx, cy, r, HoldHeading - d.Heading, GlassInk.Info);
        if (!float.IsNaN(Track))
        {
            double t = (Track - d.Heading) * System.Math.PI / 180.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
            g.Line(cx + x * r * 0.46f, cy + y * r * 0.46f, cx + x * (r - 15f), cy + y * (r - 15f), GlassInk.Normal, GlassRules.Line);
        }
    }

    private static void Bug(GlassPainter g, float cx, float cy, float r, float degrees, GlassInk ink)
    {
        double t = degrees * System.Math.PI / 180.0;
        float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
        g.Quad(cx + x * (r - 3f) - y * 2.6f, cy + y * (r - 3f) + x * 2.6f, cx + x * (r + 1f) - y * 2.6f, cy + y * (r + 1f) + x * 2.6f,
            cx + x * (r + 1f) + y * 2.6f, cy + y * (r + 1f) - x * 2.6f, cx + x * (r - 3f) + y * 2.6f, cy + y * (r - 3f) - x * 2.6f, ink);
    }
}

/// <summary>The last minute of climbing and sinking, and the path down to a runway.</summary>
internal sealed class GrozaClimbPage : GlassPage
{
    private const int Kept = 60;
    private readonly float[] past = new float[Kept];
    private int count, next;
    private float due;

    public override string Code => "CLB";
    public override string Title => "CLIMB AND DESCENT";

    /// <summary>Degrees of the path over the horizon; none while the ship stands.</summary>
    public float Path = float.NaN;

    /// <summary>One value a second, metres a second.</summary>
    public void Keep(float climb, float time)
    {
        if (time < due && due - time < 2f) return;
        due = time + 1f;
        past[next] = climb;
        next = (next + 1) % Kept;
        if (count < Kept) count++;
    }

    public override void Sample(int state)
    {
        Path = state == 2 ? -12.5f : 2.4f;
        count = Kept; next = 0;
        for (int i = 0; i < Kept; i++) past[i] = (float)(System.Math.Sin(i * 0.13) * (state == 2 ? 40.0 : 7.0) + i * 0.05);
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        const float foot = 21f;
        GlassRect graph = GlassParts.Card(g, a.Top(a.H - foot - GlassRules.Gap), d.Imperial ? "CLIMB   FPM   LAST 60 S" : "CLIMB   M/S   LAST 60 S");
        float most = 5f;
        for (int i = 0; i < count; i++) most = System.Math.Max(most, System.Math.Abs(past[i]));
        float full = most <= 5f ? 5f : most <= 10f ? 10f : most <= 20f ? 20f : most <= 50f ? 50f : 100f;
        var plot = new GlassRect(graph.X, graph.Y + 2f, graph.W - 20f, graph.H - 4f);
        for (int i = -2; i <= 2; i++)
        {
            float y = plot.MidY - plot.H * 0.25f * i;
            g.Line(plot.X, y, plot.Right, y, GlassInk.Line, i == 0 ? GlassRules.Line : GlassRules.Hair);
            if (i % 2 == 0) g.Number(graph.Right, y, full * i * 0.5f * (d.Imperial ? 196.85f : 1f), 0, GlassRules.Small, GlassInk.Label, GlassAlign.Right, true);
        }
        for (int i = 0; i <= 6; i++) g.Line(plot.X + plot.W * i / 6f, plot.Bottom - 2f, plot.X + plot.W * i / 6f, plot.Bottom, GlassInk.Label, GlassRules.Thin);
        for (int i = 1; i < count; i++)
        {
            float v0 = past[(next - count + i - 1 + 2 * Kept) % Kept] / full, v1 = past[(next - count + i + 2 * Kept) % Kept] / full;
            float x0 = plot.Right - plot.W * (count - i) / (Kept - 1f), x1 = plot.Right - plot.W * (count - i - 1) / (Kept - 1f);
            v0 = System.Math.Max(-1f, System.Math.Min(1f, v0)); v1 = System.Math.Max(-1f, System.Math.Min(1f, v1));
            g.Line(x0, plot.MidY - v0 * plot.H * 0.5f, x1, plot.MidY - v1 * plot.H * 0.5f, GlassInk.Accent, GlassRules.Bold);
        }
        GlassRect row = new GlassRect(a.X, a.Bottom - foot, a.W, foot);
        GlassParts.Value(g, row.Column(0, 3), "CLB", d.ClimbShown, 0, null, d.Climb < -5f && d.Height < 150f ? GlassInk.Caution : GlassInk.Data, GlassRules.Large, true);
        GlassParts.Value(g, row.Column(1, 3), "AGL", d.HeightShown, 0, null);
        if (float.IsNaN(Path)) GlassParts.State(g, row.Column(2, 3), "PATH", "---", GlassInk.Off);
        else GlassParts.Value(g, row.Column(2, 3), "PATH", Path, 1, null, GlassInk.Data, GlassRules.Large, true);
    }
}

/// <summary>What the pilot asks of the ship and what it does.</summary>
internal sealed class GrozaControlsPage : GlassPage
{
    public override string Code => "CTL";
    public override string Title => "CONTROLS";

    public float Roll, Pitch, Yaw, Brake;

    public override void Sample(int state) { Roll = state == 0 ? 0.2f : -1f; Pitch = state == 0 ? -0.15f : 1f; Yaw = state == 0 ? 0.05f : 1f; Brake = state == 0 ? 0f : 1f; }

    private static GlassRect Field(GlassRect a)
    {
        float s = System.Math.Min(a.W * 0.56f, a.H - 14f);
        return new GlassRect(a.X, a.Y, s, s);
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect f = Field(a);
        g.Fill(f, GlassInk.Card);
        g.Line(f.MidX, f.Y + 3f, f.MidX, f.Bottom - 3f, GlassInk.Line, GlassRules.Hair);
        g.Line(f.X + 3f, f.MidY, f.Right - 3f, f.MidY, GlassInk.Line, GlassRules.Hair);
        g.Box(f.X + 3f, f.Y + 3f, f.W - 6f, f.H - 6f, GlassInk.Line, GlassRules.Hair);
        var foot = new GlassRect(f.X, f.Bottom + GlassRules.Gap, f.W, a.Bottom - f.Bottom - GlassRules.Gap);
        g.Fill(foot, GlassInk.Card);
        g.Text(foot.X + GlassRules.Pad, foot.Y + 5f, "RUDDER", GlassRules.Small, GlassInk.Label);
        GlassRect list = new GlassRect(f.Right + GlassRules.Gap, a.Y, a.Right - f.Right - GlassRules.Gap, a.H);
        GlassParts.Value(g, list.Row(0, 5), "ROLL", d.Roll, 0, null, System.Math.Abs(d.Roll) > 30f ? GlassInk.Caution : GlassInk.Data, GlassRules.Large, true);
        GlassParts.Value(g, list.Row(1, 5), "PITCH", d.Pitch, 0, null, GlassInk.Data, GlassRules.Large, true);
        GlassParts.Value(g, list.Row(2, 5), "LEVER", d.Throttle * 100f, 0, "%");
        GlassParts.Value(g, list.Row(3, 5), "BRAKE", Brake * 100f, 0, "%");
        GlassParts.Value(g, list.Row(4, 5), "G", d.Load, 1, null, d.Load > d.LoadLimit ? GlassInk.Warning : GlassInk.Data);
    }

    public override void DrawLive(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect f = Field(a);
        float reach = f.W * 0.5f - 6f, x = f.MidX + Roll * reach, y = f.MidY + Pitch * reach;
        g.Line(f.MidX, f.MidY, x, y, GlassInk.Accent, GlassRules.Line, 0.6f);
        g.Ring(x, y, 3.4f, GlassInk.Data, GlassRules.Bold);
        float ry = System.Math.Min(a.Bottom - 5f, f.Bottom + GlassRules.Gap + 13f), rx = f.MidX + Yaw * reach;
        if (a.Bottom - f.Bottom < 18f) return;
        g.Line(f.MidX - reach, ry, f.MidX + reach, ry, GlassInk.Line, GlassRules.Line);
        g.Fill(System.Math.Min(f.MidX, rx), ry - 1.2f, System.Math.Abs(rx - f.MidX), 2.4f, GlassInk.Accent);
        g.Fill(rx - 0.8f, ry - 3f, 1.6f, 6f, GlassInk.Data);
    }
}

/// <summary>The four berths for fighters, the gun under the belly, the ramp and what stands in the hold.</summary>
internal sealed class GrozaBayPage : GlassPage
{
    public const int Berths = 4;
    private static readonly string[] Names = { "FWD", "AFT", "STERN 1", "STERN 2" };

    public override string Code => "BAY";
    public override string Title => "BAYS AND HOLD";

    /// <summary>State of each berth; null where no berth is fitted.</summary>
    public readonly string[] Berth = new string[Berths];
    public readonly GlassLevel[] Level = new GlassLevel[Berths];
    /// <summary>Kilometres to the fighter that is out; none for the others.</summary>
    public readonly float[] Away = new float[Berths];
    public string Hold, Gun, GunState;
    public float Charge, Ramp;
    public int Cargo;
    public bool Dropping;

    public override void Sample(int state)
    {
        for (int i = 0; i < Berths; i++) { Berth[i] = state == 2 ? "CLEARING" : "READY"; Level[i] = state == 2 ? GlassLevel.Caution : GlassLevel.Normal; Away[i] = float.NaN; }
        if (state == 1) { Berth[2] = Berth[3] = null; Berth[1] = "AWAY"; Level[1] = GlassLevel.None; Away[1] = 124.6f; }
        Hold = state == 1 ? "HOLD COURSE AND SPEED" : null;
        Gun = state == 1 ? null : state == 0 ? "PERUN" : "ZARNITSA"; GunState = state == 0 ? "READY" : "BAY CLOSING"; Charge = 0.7f;
        Ramp = state == 0 ? 0f : 0.55f; Cargo = state == 2 ? 24 : 4; Dropping = state == 2;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool wide = a.W > a.H * 1.5f;
        GlassRect berths = wide ? a.Left(a.W * 0.5f) : a.Top(a.H * 0.52f), rest = wide ? a.AfterLeft(a.W * 0.5f) : a.AfterTop(a.H * 0.52f);
        const float note = 12f;
        for (int i = 0; i < Berths; i++)
        {
            GlassRect c = berths.Top(berths.H - note - GlassRules.Gap).Row(i / 2, 2).Column(i % 2, 2);
            bool fitted = Berth[i] != null;
            GlassInk ink = !fitted ? GlassInk.Off : GlassRules.Ink(Level[i]);
            if (fitted && !float.IsNaN(Away[i])) GlassParts.Value(g, c, Names[i], d.RangeShown(Away[i] * 1000f), 1, d.RangeUnit, GlassInk.Info);
            else GlassParts.State(g, c, Names[i], fitted ? Berth[i] : "NONE", ink);
        }
        var line = new GlassRect(berths.X, berths.Bottom - note, berths.W, note);
        bool any = Berth[0] != null || Berth[1] != null || Berth[2] != null || Berth[3] != null;
        g.Fill(line, GlassInk.Card);
        g.Text(line.X + GlassRules.Pad, line.MidY, !any ? "NO FIGHTER BAY FITTED" : Hold ?? "DECK READY", GlassRules.Small, !any ? GlassInk.Off : Hold != null ? GlassInk.Caution : GlassInk.Normal, GlassAlign.Left, line.W - 6f);

        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(GlassRules.Pad);
        GlassRow gun = Gun == null ? new GlassRow { Label = "BELLY GUN", Text = "NONE", Bar = -1f }
            : new GlassRow { Label = Gun, Text = GunState, Level = GunState == "READY" || GunState == "FIRING" ? GlassLevel.Normal : GunState == "EMPTY" ? GlassLevel.Warning : GunState == "STOWED" ? GlassLevel.None : GlassLevel.Caution, Bar = Charge };
        GlassParts.Row(g, list.Row(0, 3, 0f), gun);
        if (Ramp <= 0.01f || Ramp >= 0.99f) GlassParts.Row(g, list.Row(1, 3, 0f), new GlassRow { Label = "RAMP", Text = Ramp > 0.5f ? "OPEN" : "SHUT", Level = Ramp > 0.5f ? GlassLevel.Caution : GlassLevel.Normal, Bar = Ramp });
        else GlassParts.Row(g, list.Row(1, 3, 0f), new GlassRow { Label = "RAMP", Value = Ramp * 100f, Unit = "%", Level = GlassLevel.Caution, Bar = Ramp });
        GlassParts.Row(g, list.Row(2, 3, 0f), new GlassRow { Label = Dropping ? "DROPPING" : "CARGO", Value = Cargo, Level = Dropping ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
    }
}

/// <summary>What flies at the ship, by bearing and range, and what answers it.</summary>
internal sealed class GrozaDefencePage : GlassPage
{
    private const float Reach = 9000f; // as far as the defence watches

    public override string Code => "DEF";
    public override string Title => "DEFENCE";

    /// <summary>Missiles the defence follows for the whole formation; none when this aircraft is flown from another computer's game.</summary>
    public int Tracked = -1;
    public string Fire;

    public override void Sample(int state) { Tracked = state == 1 ? 7 : state == 2 ? -1 : 0; Fire = state == 1 ? "ALL THREATS" : state == 2 ? "SELECTED ONLY" : "HOLD FIRE"; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float size = System.Math.Min(a.H, a.W * 0.6f);
        bool wide = a.W > a.H * 1.15f;
        if (!wide) size = a.H - 34f - GlassRules.Gap;
        GlassRect scope = wide ? a.Left(size) : a.Top(size), rest = wide ? a.AfterLeft(size) : a.AfterTop(size);
        g.Fill(scope, GlassInk.Card);
        float r = System.Math.Min(scope.W, scope.H) * 0.5f - 3f, cx = scope.MidX, cy = scope.MidY;
        for (int i = 1; i <= 3; i++) g.Ring(cx, cy, r * i / 3f, GlassInk.Line, i == 3 ? GlassRules.Line : GlassRules.Hair);
        for (int i = 0; i < 12; i++)
        {
            double t = i * System.Math.PI / 6.0;
            float x = (float)System.Math.Sin(t), y = -(float)System.Math.Cos(t);
            g.Line(cx + x * r, cy + y * r, cx + x * (r - 3f), cy + y * (r - 3f), GlassInk.Label, GlassRules.Thin);
        }
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r * 0.24f, GlassInk.Accent, GlassRules.Hair);
        g.Number(cx + r * 0.62f, cy + r * 0.95f, d.RangeShown(Reach), 0, GlassRules.Small, GlassInk.Label, GlassAlign.Left, false, 0, d.Imperial ? " NM" : " KM");
        for (int i = d.ThreatCount - 1; i >= 0; i--)
        {
            double t = d.Threats[i].Bearing * System.Math.PI / 180.0;
            float at = r * GlassParts.Clamp01(d.Threats[i].Range / Reach), x = cx + (float)System.Math.Sin(t) * at, y = cy - (float)System.Math.Cos(t) * at;
            g.Line(cx, cy, x, y, GlassInk.Warning, GlassRules.Hair, 0.6f);
            g.Diamond(x, y, i == 0 ? 3.4f : 2.4f, GlassInk.Warning);
        }

        int n = wide ? 4 : 3;
        if (wide && a.H > 70f)
        {
            // The nearest one, large: how long, how far, from where.
            GlassRect first = rest.Top(rest.H * 0.42f);
            rest = rest.AfterTop(rest.H * 0.42f);
            bool coming = d.ThreatCount > 0;
            g.Fill(first, coming ? GlassInk.Warning : GlassInk.Card);
            GlassInk on = coming ? GlassInk.Dark : GlassInk.Normal;
            if (!coming) g.Text(first.MidX, first.MidY, "NOTHING INBOUND", GlassRules.Text, on, GlassAlign.Centre, first.W - 4f);
            else
            {
                GlassThreat t = d.Threats[0];
                bool known = !float.IsNaN(t.Seconds);
                g.Text(first.X + GlassRules.Pad, first.Y + 5.5f, known ? "IMPACT IN" : "INBOUND", GlassRules.Small, on);
                g.Number(first.X + GlassRules.Pad, first.Y + 11f + (first.H - 14f) * 0.5f, known ? t.Seconds : d.RangeShown(t.Range), known && t.Seconds >= 10f ? 0 : 1, System.Math.Min(GlassRules.Huge, first.H - 14f), on, GlassAlign.Left, false, 0, known ? " S" : null, first.W * 0.55f);
                if (known) g.Number(first.Right - GlassRules.Pad, first.Y + 5.5f, d.RangeShown(t.Range), 1, GlassRules.Text, on, GlassAlign.Right, false, 0, d.Imperial ? " NM" : " KM");
                g.Number(first.Right - GlassRules.Pad, first.Bottom - 6.5f, System.Math.Abs(t.Bearing), 0, GlassRules.Value, on, GlassAlign.Right, false, 0, t.Bearing < 0f ? "\u00B0 L" : "\u00B0 R");
            }
            n = 3;
        }
        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(wide ? GlassRules.Pad : 1.5f);
        GlassRect Cell(int i) => list.Row(i, n, 0f);
        bool any = d.ThreatCount > 0;
        int row = 0;
        if (n == 4 || !wide) GlassParts.Row(g, Cell(row++), any ? new GlassRow { Label = "NEAREST", Value = d.RangeShown(d.Threats[0].Range), Unit = d.RangeUnit, Decimals = 1, Level = GlassLevel.Warning, Bar = -1f }
            : new GlassRow { Label = "INBOUND", Text = "NONE", Level = GlassLevel.Normal, Bar = -1f });
        if (Tracked >= 0) GlassParts.Row(g, Cell(row++), new GlassRow { Label = "AT FORMATION", Value = Tracked, Level = Tracked > 0 ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
        else GlassParts.Row(g, Cell(row++), new GlassRow { Label = "AT FORMATION", Text = "---", Bar = -1f });
        GlassParts.Row(g, Cell(row++), new GlassRow { Label = "TURRETS", Text = Fire ?? "---", Bar = -1f });
        if (!wide) return;
        if (d.Countermeasure == null) GlassParts.Row(g, Cell(row), new GlassRow { Label = "DECOYS", Text = "NONE", Bar = -1f });
        else GlassParts.Row(g, Cell(row), new GlassRow { Label = d.Countermeasure, Value = d.CountermeasureCount, Level = d.CountermeasureCount == 0 ? GlassLevel.Warning : GlassLevel.None, Bar = -1f });
    }
}
