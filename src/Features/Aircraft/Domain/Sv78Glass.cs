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
        top: "997 215 948 231 875 236 687 228 655 272 625 228 527 236 389 233 343 225 312 208 321 197 524 171 583 179 589 211 607 212 616 188 613 143 171 108 163 148 123 181 127 280 149 281 149 301 127 304 127 353 144 355 144 361 124 361 115 387 105 511 87 613 64 661 64 688 51 685 17 735 0 747 -17 735 -51 685 -64 688 -64 660 -87 613 -107 499 -115 387 -124 361 -144 361 -144 355 -127 353 -127 304 -149 301 -149 281 -127 280 -123 181 -164 145 -171 108 -613 143 -616 188 -607 212 -589 211 -583 179 -524 171 -341 193 -312 208 -343 225 -389 233 -527 236 -624 228 -655 272 -687 228 -785 236 -923 233 -973 224 -1000 205 -945 189 -787 171 -735 176 -725 185 -723 209 -703 211 -696 188 -696 52 -716 15 -709 -116 -719 -117 -719 -127 -709 -128 -707 -259 -695 -340 -637 -347 -615 -336 -601 -128 -593 -127 -601 -116 -600 -51 -552 -53 -547 -65 -545 -56 -477 -63 -473 -75 -472 -65 -403 -72 -401 -84 -399 -75 -317 -83 -316 -93 -315 -85 -231 -95 -231 -104 -229 -95 -153 -103 -108 -147 -93 -277 -37 -588 -236 -685 -237 -747 -157 -733 -156 -740 -153 -729 -120 -725 -119 -732 -115 -721 -83 -717 -80 -724 -76 -713 -13 -705 -5 -747 5 -747 15 -704 76 -713 80 -724 83 -717 115 -721 119 -732 120 -725 155 -729 156 -740 157 -733 237 -747 236 -685 37 -588 89 -303 108 -147 153 -103 229 -95 231 -104 232 -93 315 -85 316 -93 317 -83 399 -75 401 -84 403 -72 472 -65 473 -75 477 -63 545 -56 547 -65 548 -55 600 -51 601 -116 593 -127 601 -128 615 -336 637 -347 695 -340 707 -259 709 -128 719 -127 719 -117 709 -116 717 15 696 52 696 188 703 211 723 211 729 179 797 171 984 196 1000 205 997 215",
        side: "1000 -232 969 -200 769 -83 671 -51 567 -35 565 -28 444 -28 421 -7 367 -7 351 17 309 39 301 89 312 107 316 179 312 359 300 425 288 456 275 461 264 447 237 285 229 159 239 100 281 89 285 69 252 53 100 53 33 69 41 104 35 108 -56 93 -113 72 -155 72 -157 84 -169 84 -171 72 -272 72 -437 36 -439 -16 -535 -31 -751 205 -752 221 -721 231 -776 241 -909 240 -972 231 -1000 216 -921 208 -921 197 -936 192 -880 -29 -845 -33 -847 -45 -875 -51 -873 -73 -1000 -91 -1000 -97 -787 -139 -765 -172 -749 -152 -697 -163 -695 -176 -636 -180 -487 -231 -481 -256 -444 -272 -411 -257 -268 -309 -265 -329 -116 -349 -108 -367 -97 -367 -87 -351 5 -351 8 -361 16 -351 56 -351 59 -361 67 -351 175 -351 183 -372 193 -351 247 -348 264 -447 275 -461 288 -456 301 -421 313 -348 465 -348 465 -372 483 -373 499 -348 691 -344 809 -333 809 -348 917 -344 913 -327 925 -300 941 -296 941 -277 1000 -232",
        front: "-993 341 -941 277 -739 79 -724 47 -705 37 -716 1 -705 -37 -721 -44 -740 -79 -991 -320 -997 -337 -915 -268 -733 -83 -704 -69 -693 -49 -683 -49 -668 -80 -641 -79 -629 -51 -619 -51 -608 -69 -589 -73 -376 -297 -321 -344 -361 -287 -572 -80 -587 -48 -605 -37 -597 -15 -407 -15 -371 -21 -269 -16 -268 -29 -257 -29 -255 -16 -164 -17 -161 -32 -151 -32 -149 -17 -129 -17 -96 -39 -99 -53 -133 -53 -141 -45 -149 -51 -144 -83 -137 -71 -103 -77 -116 -159 -111 -199 -124 -212 -161 -220 -168 -251 -149 -263 -33 -261 -31 -275 -28 -261 -7 -261 -1 -279 8 -261 31 -261 32 -269 35 -261 149 -263 168 -251 161 -220 124 -212 111 -199 116 -159 103 -77 137 -71 144 -83 149 -51 141 -45 133 -53 99 -53 96 -39 128 -17 149 -17 151 -32 161 -32 164 -17 255 -16 257 -29 268 -29 269 -16 371 -21 597 -15 605 -37 587 -48 573 -77 361 -287 321 -344 403 -271 589 -73 608 -69 619 -51 629 -51 641 -79 667 -80 683 -49 693 -49 704 -69 733 -83 947 -299 1000 -335 924 -251 724 -60 725 -48 705 -37 716 -1 705 37 725 48 724 60 951 287 991 344 868 229 752 101 716 69 704 69 693 49 676 53 671 79 644 80 636 55 619 49 608 69 577 83 368 296 315 337 336 303 579 71 587 48 607 37 597 15 20 21 12 31 9 167 207 159 237 164 9 180 -237 164 -208 159 -9 167 -12 31 -20 21 -597 15 -607 37 -587 48 -579 71 -336 303 -315 337 -381 283 -577 83 -608 69 -619 49 -635 53 -639 75 -651 81 -668 80 -675 55 -693 49 -700 65 -727 77 -955 316 -993 341");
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
