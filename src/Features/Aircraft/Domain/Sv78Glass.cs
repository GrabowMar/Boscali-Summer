using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the SV-78: its outline, its self-test, what each screen shows.</summary>
internal static class Sv78Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_SV78Shearwater", "SV-78", "SHEARWATER", 0x6FC3C9, Outline(),
        new[]
        {
            "BUS|MAIN AND STANDBY",
            "EYES|SIX CAMERAS, HULL DOME",
            "CONTROLS|FLAPERONS, TAILPLANE",
            "ENGINES|TWO TURBOFANS, CLUTCH",
            "ROTORS|TILT, INDEX, FOLD",
            "CABIN|DOORS AND HOIST",
            "DEFENCE|JAMMER, IR LASERS",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 35.2f, 12.4f, 73f),
            new CockpitGlassScreen("CenterSysDisplay", 35.2f, 21.8f, 85f, "ROT", "FLT", "ENG"),
            new CockpitGlassScreen("CopilotDisplay", 35.2f, 21.8f, 113f, "CAB", "SYS", "STO"),
        },
        () => new GlassPage[] { new Sv78RotorPage(), new Sv78CabinPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 18.45f, length: 13.78f,
        top: "-980 219 -984 204 -976 195 -840 173 -741 175 -712 193 -697 184 -696 52 -715 16 -709 -107 -716 -127 -709 -137 -701 -317 -687 -343 -640 -347 -613 -331 -596 -128 -601 -61 -592 -51 -147 -107 -115 -139 -39 -584 -232 -684 -237 -733 -223 -744 -29 -704 0 -721 29 -704 160 -735 233 -740 232 -684 39 -584 115 -139 157 -103 592 -51 601 -61 596 -128 613 -331 640 -347 687 -343 701 -319 709 -137 716 -127 709 -107 716 15 696 52 697 184 712 193 743 175 825 172 976 195 984 204 973 224 921 233 784 236 700 227 685 232 668 263 656 268 612 227 527 236 411 235 343 225 328 212 336 195 488 172 569 175 605 191 616 167 607 141 179 109 163 147 123 187 127 269 143 296 127 315 132 359 112 404 105 511 88 608 63 681 1 744 -12 740 -63 681 -64 660 -88 608 -107 499 -112 404 -132 359 -127 315 -143 296 -127 269 -123 187 -163 147 -179 109 -607 141 -616 152 -615 180 -599 192 -576 176 -515 171 -331 197 -331 219 -365 231 -527 236 -612 227 -656 268 -668 263 -685 232 -700 227 -875 236 -947 231 -980 219;-104 428 -100 160 -137 81 -132 -19 -105 -37 -112 -68 -96 -87 -108 -153 100 -163 104 -40 132 -21 137 16 132 115 100 160 112 420;97 431 -104 428;-613 129 -617 59 -595 -15 -559 -5 -89 -65 -72 -52 -83 -5 -119 0;120 0 91 -5 76 -55 91 -65 557 -5 595 -15 617 57 613 129;-31 -577 31 -577;645 73 617 55;609 -309 669 -323 703 -304;684 64 645 73;-701 -309 -643 -323 -609 -309;-619 57 -667 73;-105 468 -77 465 -68 507 -39 523 -29 575 20 579 36 567 43 516 68 507 77 465 99 461;51 684 -44 691",
        side: "997 -235 983 -209 855 -127 769 -83 692 -56 559 -28 444 -27 421 -8 372 -5 351 17 313 37 297 77 311 100 312 359 301 420 284 445 263 436 232 244 235 111 241 97 279 77 271 63 247 53 100 53 44 64 35 75 33 97 20 105 -56 93 -113 72 -165 80 -185 72 -272 72 -432 36 -435 -4 -444 -15 -528 -31 -563 -4 -744 197 -743 229 -751 239 -944 236 -952 227 -936 200 -873 -40 -880 -72 -936 -81 -944 -91 -940 -105 -792 -137 -769 -163 -736 -152 -705 -160 -691 -175 -652 -176 -492 -229 -479 -256 -453 -268 -407 -259 -277 -307 -253 -329 -119 -349 -101 -360 -79 -351 161 -351 184 -360 213 -348 241 -349 251 -360 263 -436 277 -447 301 -421 311 -360 320 -349 451 -348 480 -367 508 -348 788 -333 827 -349 901 -344 915 -336 945 -276 997 -235",
        front: "-993 341 -941 277 -733 71 -709 32 -715 -3 -708 -32 -740 -79 -991 -320 -997 -337 -915 -268 -721 -73 -689 -61 -667 -80 -652 -81 -623 -61 -577 -84 -376 -297 -321 -344 -361 -287 -581 -67 -599 -35 -595 -20 -583 -15 -284 -16 -264 -24 -241 -16 -171 -19 -151 -40 -143 -69 -113 -73 -103 -85 -116 -159 -111 -196 -128 -213 -161 -221 -167 -249 -145 -263 -59 -260 -25 -271 19 -261 145 -263 164 -253 161 -221 128 -213 111 -196 116 -159 103 -85 125 -71 144 -83 149 -43 171 -19 241 -16 264 -24 284 -16 589 -16 599 -35 579 -71 361 -287 321 -344 403 -271 576 -85 623 -61 652 -81 667 -80 689 -61 721 -73 947 -299 1000 -335 924 -251 740 -79 708 -32 715 -3 709 32 733 71 951 287 991 344 868 229 752 101 717 71 689 61 660 81 645 80 623 61 591 73 368 296 315 337 336 303 579 71 599 35 595 20 583 15 27 21 12 37 13 163 237 164 9 180 -237 164 -13 163 -12 37 -25 21 -589 16 -599 35 -581 67 -336 303 -315 337 -381 283 -591 73 -623 61 -645 80 -660 81 -689 61 -732 83 -955 316 -993 341");
}

/// <summary>From hover to jet and back: where the nacelles point, how fast the rotors turn, how far the blades are folded.</summary>
internal sealed class Sv78RotorPage : GlassPage
{
    private static readonly string[] Steps = { "HOVER", "TILT", "INDEX", "JET" };

    public override string Code => "ROT";
    public override string Title => "ROTORS";

    public Sv78StopFoldPhase Phase;
    public Sv78FlightRequestMode Mode;
    /// <summary>90 degrees is hover, 0 cruise. Rpm and fold from 0 to 1.</summary>
    public float Tilt = 90f, Rpm = 1f, Fold;

    public override void Sample(int state)
    {
        Phase = state == 0 ? Sv78StopFoldPhase.TiltTransition : state == 1 ? Sv78StopFoldPhase.FeatherAndIndexStop : Sv78StopFoldPhase.StopFoldJetCruise;
        Mode = state == 0 ? Sv78FlightRequestMode.Tilt : Sv78FlightRequestMode.JetCruise;
        Tilt = state == 0 ? 38f : 0f;
        Rpm = state == 0 ? 0.88f : state == 1 ? 0.21f : 0f;
        Fold = state == 2 ? 1f : 0f;
    }

    public static string FoldWord(float fold) => fold <= 0.01f ? "OUT" : fold >= 0.99f ? "FOLDED" : "MOVING";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool moving = Phase == Sv78StopFoldPhase.TiltTransition || Phase == Sv78StopFoldPhase.FeatherAndIndexStop;

        // The four steps of the conversion, the present one filled
        GlassRect steps = a.Top(13f), rest = a.AfterTop(13f);
        for (int i = 0; i < Steps.Length; i++)
        {
            GlassRect c = steps.Column(i, Steps.Length, 1.6f);
            bool here = (int)Phase == i;
            GlassInk ink = moving ? GlassInk.Caution : GlassInk.Normal;
            g.Fill(c, here ? ink : GlassInk.Card);
            g.Text(c.MidX, c.MidY, Steps[i], GlassRules.Text, here ? GlassInk.Dark : GlassInk.Label, GlassAlign.Centre, c.W - 3f);
        }

        float leftW = rest.W * 0.5f;
        GlassRect left = GlassParts.Card(g, rest.Left(leftW), "NACELLES"), right = rest.AfterLeft(leftW);
        Nacelle(g, left);

        if (!g.Full)
        {
            g.Fill(right, GlassInk.Card);
            GlassRect list = right.Inset(GlassRules.Pad);
            GlassParts.Row(g, list.Row(0, 4, 0f), new GlassRow { Label = "SELECTED", Text = ModeWord(Mode), Bar = -1f });
            GlassParts.Row(g, list.Row(1, 4, 0f), new GlassRow { Label = "RPM", Value = Rpm * 100f, Unit = "%", Bar = Rpm });
            GlassParts.Row(g, list.Row(2, 4, 0f), new GlassRow { Label = "BLADES", Text = FoldWord(Fold), Level = Fold > 0.01f && Fold < 0.99f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow { Label = "POWER", Value = d.Throttle * 100f, Unit = "%", Bar = d.Throttle });
            return;
        }

        GlassParts.State(g, right.Row(0, 4).Column(0, 2), "SELECTED", ModeWord(Mode), GlassInk.Info);
        GlassParts.State(g, right.Row(0, 4).Column(1, 2), "BLADES", FoldWord(Fold), Fold > 0.01f && Fold < 0.99f ? GlassInk.Caution : GlassInk.Data);
        Gauge(g, right.Row(1, 4), "ROTOR SPEED", Rpm);
        Gauge(g, right.Row(2, 4), "BLADE FOLD", Fold);
        GlassParts.Value(g, right.Row(3, 4).Column(0, 2), "SPEED", d.SpeedShown, 0, d.SpeedUnit);
        GlassParts.Value(g, right.Row(3, 4).Column(1, 2), "POWER", d.Throttle * 100f, 0, "%");
    }

    private static string ModeWord(Sv78FlightRequestMode mode) =>
        mode == Sv78FlightRequestMode.Auto ? "AUTO" : mode == Sv78FlightRequestMode.Hover ? "HOVER" : mode == Sv78FlightRequestMode.Tilt ? "TILT" : "JET";

    private static void Gauge(GlassPainter g, GlassRect r, string name, float value)
    {
        g.Fill(r, GlassInk.Card);
        g.Text(r.X + GlassRules.Pad, r.Y + 6.5f, name, GlassRules.Small, GlassInk.Label);
        g.Number(r.Right - GlassRules.Pad, r.Y + 7f, value * 100f, 0, GlassRules.Value, GlassInk.Data, GlassAlign.Right, false, 0, "%");
        GlassParts.Bar(g, new GlassRect(r.X + GlassRules.Pad, r.Bottom - 7f, r.W - 2f * GlassRules.Pad, 3.4f), value, GlassInk.Accent);
    }

    /// <summary>The nacelle from the side at its real angle, its blades at their real fold.</summary>
    private void Nacelle(GlassPainter g, GlassRect r)
    {
        // Room for the arc and for the blades on the far side of the pivot, hovering or cruising.
        float k = Math.Min(r.H - 2f, r.W - 2f) / 97f, size = 62f * k, cx = r.X + 34f * k, cy = r.Bottom - 34f * k;
        for (int deg = 0; deg <= 90; deg += 15)
        {
            double t = deg * Math.PI / 180.0;
            float x = (float)Math.Cos(t), y = -(float)Math.Sin(t), len = deg % 45 == 0 ? 5f : 3f;
            g.Line(cx + x * size, cy + y * size, cx + x * (size - len), cy + y * (size - len), GlassInk.Label, GlassRules.Thin);
        }
        g.Arc(cx, cy, size, 0f, 90f, GlassInk.Line, GlassRules.Line);
        double a = Tilt * Math.PI / 180.0;
        float ux = (float)Math.Cos(a), uy = -(float)Math.Sin(a), vx = -uy, vy = ux;
        void Side(float x0, float y0, float x1, float y1, GlassInk ink, float w) =>
            g.Line(cx + k * (ux * x0 + vx * y0), cy + k * (uy * x0 + vy * y0), cx + k * (ux * x1 + vx * y1), cy + k * (uy * x1 + vy * y1), ink, w);
        void Hull(float x0, float h0, float x1, float h1, GlassInk ink) =>
            g.Quad(cx + k * (ux * x0 - vx * h0), cy + k * (uy * x0 - vy * h0), cx + k * (ux * x1 - vx * h1), cy + k * (uy * x1 - vy * h1),
                   cx + k * (ux * x1 + vx * h1), cy + k * (uy * x1 + vy * h1), cx + k * (ux * x0 + vx * h0), cy + k * (uy * x0 + vy * h0), ink);
        Hull(-10f, 5f, 34f, 7f, GlassInk.Label);
        Hull(34f, 7f, 44f, 6f, GlassInk.Data);
        Hull(44f, 6f, 53f, 1f, GlassInk.Data);
        double f = Fold * Math.PI / 2.0;                                             // 0: square to the shaft, 1: back along the nacelle
        float along = 38f - 26f * (float)Math.Sin(f), off = 7f + 26f * (float)Math.Cos(f), root = Fold > 0.5f ? 9.5f : 7f;
        GlassInk blade = Fold > 0.01f && Fold < 0.99f ? GlassInk.Caution : GlassInk.Accent;
        Side(38f, root, along, Math.Max(off, 10f), blade, GlassRules.Bold);
        Side(38f, -root, along, -Math.Max(off, 10f), blade, GlassRules.Bold);
        g.Dot(cx, cy, 2.6f, GlassInk.Accent);
        g.Number(r.Right, r.Y + 5f, Tilt, 0, GlassRules.Huge, GlassInk.Data, GlassAlign.Right, false, 0, "\u00B0", r.W * 0.5f);
    }
}

/// <summary>Over the landing zone: drift, height, slope, and what is open at the cabin.</summary>
internal sealed class Sv78CabinPage : GlassPage
{
    /// <summary>Metres a second at the rim of the drift ring.</summary>
    private const float Rim = 10f;

    public override string Code => "CAB";
    public override string Title => "CABIN AND LANDING";

    /// <summary>Over the ground, along and across the heading.</summary>
    public float Forward, Right;
    /// <summary>Of the ground below; NaN when nothing answers.</summary>
    public float Slope = float.NaN;
    public string Zone = "STANDBY", Doors = "SHUT", Hoist = "STOWED";
    public GlassLevel ZoneLevel, DoorsLevel, HoistLevel;
    public float DoorTravel;

    public override void Sample(int state)
    {
        Forward = state == 2 ? 178f : 3.2f;
        Right = state == 1 ? -6.4f : 1.1f;
        Slope = state == 2 ? float.NaN : state == 1 ? 17f : 4f;
        Zone = state == 0 ? "ROPE OR LAND" : state == 1 ? "TOO STEEP" : "WATER, NO ROPE";
        ZoneLevel = state == 0 ? GlassLevel.Normal : state == 1 ? GlassLevel.Warning : GlassLevel.Caution;
        Doors = state == 0 ? "OPEN" : state == 1 ? "MOVING" : "TOO FAST";
        DoorsLevel = state == 0 ? GlassLevel.None : GlassLevel.Caution;
        DoorTravel = state == 0 ? 1f : state == 1 ? 0.45f : 0f;
        Hoist = state == 0 ? "OUT" : "STOWED";
        HoistLevel = state == 0 ? GlassLevel.Caution : GlassLevel.None;
    }

    /// <summary>The words the landing sensor uses, short enough for the display.</summary>
    public static string ZoneWord(string status, out GlassLevel level)
    {
        switch (status)
        {
            case "LZ CLEAR": level = GlassLevel.Normal; return "CLEAR TO LAND";
            case "FAST-ROPE / LAND": level = GlassLevel.Normal; return "ROPE OR LAND";
            case "FAST-ROPE OK": level = GlassLevel.Normal; return "ROPE ONLY";
            case "RAPPEL OK": level = GlassLevel.Normal; return "RAPPEL";
            case "SLOPE CAUTION": level = GlassLevel.Caution; return "STEEP";
            case "UNSAFE SLOPE": level = GlassLevel.Warning; return "TOO STEEP";
            case "WATER - NO ROPE": level = GlassLevel.Caution; return "WATER, NO ROPE";
            case "HIGH AGL": level = GlassLevel.None; return "TOO HIGH";
            case "NO RETURN": level = GlassLevel.None; return "NO GROUND";
            default: level = GlassLevel.None; return "STANDBY";
        }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        float leftW = a.W * 0.46f;
        GlassRect left = GlassParts.Card(g, a.Left(leftW), "DRIFT"), right = a.AfterLeft(leftW);
        g.Text(left.Right, left.Y - 4.5f, "M/S", GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        Ring(left, out float cx, out float cy, out float r);
        g.Ring(cx, cy, r, GlassInk.Line, GlassRules.Line);
        g.Ring(cx, cy, r * 0.5f, GlassInk.Line, GlassRules.Thin);
        g.Line(cx, cy - r, cx, cy - r + 4f, GlassInk.Label, GlassRules.Line);
        g.Line(cx - r, cy, cx - r + 4f, cy, GlassInk.Label, GlassRules.Thin);
        g.Line(cx + r, cy, cx + r - 4f, cy, GlassInk.Label, GlassRules.Thin);
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, r * 0.42f, GlassInk.Accent, GlassRules.Hair, 1f, 0.7f);
        float half = left.W * 0.5f - 3f, y = left.Bottom - 2.6f;
        Drift(g, left.X, y, half, Forward, "FWD", "AFT");
        Drift(g, left.X + half + 6f, y, half, Right, "RIGHT", "LEFT");

        GlassRect zone = right.Row(0, 4);
        GlassInk ink = GlassRules.Ink(ZoneLevel, GlassInk.Label);
        bool alarm = ZoneLevel == GlassLevel.Warning;
        g.Fill(zone, alarm ? ink : GlassInk.Card);
        if (!alarm) g.Box(zone.X, zone.Y, zone.W, zone.H, ZoneLevel == GlassLevel.None ? GlassInk.Line : ink, GlassRules.Thin);
        g.Text(zone.MidX, zone.MidY, Zone, Math.Min(GlassRules.Large, zone.H * 0.5f), alarm ? GlassInk.Dark : ink, GlassAlign.Centre, zone.W - 6f);

        if (!g.Full)
        {
            GlassRect card = right.AfterTop(zone.H);
            g.Fill(card, GlassInk.Card);
            GlassRect list = card.Inset(GlassRules.Pad);
            GlassLevel sink = d.Climb < -3f && d.Height < 30f ? GlassLevel.Caution : GlassLevel.None;
            GlassParts.Row(g, list.Row(0, 6, 0f), new GlassRow { Label = "HEIGHT", Value = d.HeightShown, Unit = d.LengthUnit, Bar = -1f });
            GlassParts.Row(g, list.Row(1, 6, 0f), new GlassRow { Label = "CLIMB", Value = d.ClimbShown, Decimals = d.Imperial ? 0 : 1, Unit = d.ClimbUnit, Level = sink, Bar = -1f });
            if (float.IsNaN(Slope)) GlassParts.Row(g, list.Row(2, 6, 0f), new GlassRow { Label = "SLOPE", Text = "--", Bar = -1f });
            else GlassParts.Row(g, list.Row(2, 6, 0f), new GlassRow { Label = "SLOPE", Value = Slope, Unit = "\u00B0", Level = ZoneLevel == GlassLevel.Normal ? GlassLevel.None : ZoneLevel, Bar = -1f });
            GlassParts.Row(g, list.Row(3, 6, 0f), new GlassRow { Label = "DOORS", Text = Doors, Level = DoorsLevel, Bar = -1f });
            GlassParts.Row(g, list.Row(4, 6, 0f), new GlassRow { Label = "HOIST", Text = Hoist, Level = HoistLevel, Bar = -1f });
            GlassParts.Row(g, list.Row(5, 6, 0f), new GlassRow { Label = "GEAR", Text = GlassFlightPage.GearWord(d.Gear), Level = d.Gear == GlassGear.Moving ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
            return;
        }

        GlassRect ground = right.Row(1, 4), cabin = right.Row(2, 4), gear = right.Row(3, 4);
        GlassParts.Value(g, ground.Column(0, 2), "HEIGHT", d.HeightShown, 0, d.LengthUnit);
        if (float.IsNaN(Slope)) GlassParts.State(g, ground.Column(1, 2), "SLOPE", "--", GlassInk.Off);
        else GlassParts.Value(g, ground.Column(1, 2), "SLOPE", Slope, 0, "\u00B0", GlassRules.Ink(ZoneLevel == GlassLevel.Normal ? GlassLevel.None : ZoneLevel));
        GlassParts.State(g, cabin.Column(0, 2), "DOORS", Doors, GlassRules.Ink(DoorsLevel));
        if (DoorTravel > 0.01f && DoorTravel < 0.99f)
        {
            GlassRect c = cabin.Column(0, 2);
            GlassParts.Bar(g, new GlassRect(c.X, c.Bottom - 1.6f, c.W, 1.6f), DoorTravel, GlassInk.Caution);
        }
        GlassParts.State(g, cabin.Column(1, 2), "HOIST", Hoist, GlassRules.Ink(HoistLevel));
        GlassParts.State(g, gear.Column(0, 2), "GEAR", GlassFlightPage.GearWord(d.Gear), GlassFlightPage.GearInk(d.Gear));
        GlassParts.Value(g, gear.Column(1, 2), "CLIMB", d.ClimbShown, d.Imperial ? 0 : 1, d.ClimbUnit, d.Climb < -3f && d.Height < 30f ? GlassInk.Caution : GlassInk.Data, GlassRules.Large, true);
    }

    /// <summary>The arrow follows every frame: it is what a pilot holds over a spot.</summary>
    public override void DrawLive(GlassPainter g, GlassData d, GlassRect a)
    {
        Ring(new GlassRect(a.X + GlassRules.Pad, a.Y + 9.5f, a.W * 0.46f - 2f * GlassRules.Pad, a.H - 9.5f - GlassRules.Pad), out float cx, out float cy, out float r);
        float speed = (float)Math.Sqrt(Forward * Forward + Right * Right);
        if (speed < 0.15f) { g.Dot(cx, cy, 2.4f, GlassInk.Normal); return; }
        float len = r * Math.Min(1f, speed / Rim), x = Right / speed, y = -Forward / speed;
        GlassInk ink = speed < 2.5f ? GlassInk.Normal : GlassInk.Data;
        float tx = cx + x * len, ty = cy + y * len, back = Math.Min(6f, len * 0.6f);
        g.Line(cx, cy, tx - x * back, ty - y * back, ink, GlassRules.Bold);
        g.Triangle(tx, ty, tx - x * back - y * back * 0.45f, ty - y * back + x * back * 0.45f, tx - x * back + y * back * 0.45f, ty - y * back - x * back * 0.45f, ink);
    }

    private static void Ring(GlassRect card, out float cx, out float cy, out float r)
    {
        r = Math.Min(card.W, card.H - 9f) * 0.5f - 1f;
        cx = card.MidX;
        cy = card.Y + r + 1f;
    }

    private static void Drift(GlassPainter g, float x, float y, float w, float speed, string positive, string negative)
    {
        g.Text(x, y, speed >= 0f ? positive : negative, GlassRules.Small, GlassInk.Label);
        float value = Math.Abs(speed);
        g.Number(x + w, y, value, value < 99.95f ? 1 : 0, GlassRules.Text, GlassInk.Data, GlassAlign.Right);
    }
}
