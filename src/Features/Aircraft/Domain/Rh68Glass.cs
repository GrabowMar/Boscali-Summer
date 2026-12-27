using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the RH-68. The two outer screens go by the names of the new cabin or of the old one, whichever the model has.</summary>
internal static class Rh68Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_RH68Sparrowhawk", "RH-68", "SPARROWHAWK", 0x5CC8E8, Outline(),
        new[]
        {
            "BUS|BATTERY AND GENERATOR",
            "ROTORS|TILT, BRAKE, FOLD",
            "CONTROLS|FLAPERONS, TAIL",
            "GENERATOR|LOUVERS, OIL",
            "OPTICS|SIX CAMERAS",
            "LASER JAMMER|TURRET, COOLING",
            "BAYS|FLANKS, BELLY, NOSE",
            "GUN|30 MM, CHIN MOUNT",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 30f, 22.2f, 89f),
            new CockpitGlassScreen("CenterSysDisplay", 30f, 22.2f, 104f, "TLT", "PWR", "ARS", "FLT"),
            new CockpitGlassScreen("SysDisplay_Flight|XVS_SidePanel_L", 30f, 22.2f, 82f, "FLT", "PWR", "SYS"),
            new CockpitGlassScreen("SysDisplay_Weapons|XVS_SidePanel_R", 30f, 22.2f, 124f, "ARS", "STO", "ENG"),
        },
        () => new GlassPage[] { new Rh68TiltPage(), new Rh68PowerPage(), new Rh68ArsenalPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 9.46f, length: 11.26f,
        top: "360 911 292 885 260 848 248 800 147 572 131 560 113 575 91 701 37 883 13 904 -28 969 -49 969 -116 881 -163 727 -196 548 -201 349 -217 337 -563 643 -604 668 -648 743 -667 745 -675 736 -667 667 -643 628 -603 604 -201 247 -257 107 -265 67 -399 15 -432 15 -461 80 -476 80 -491 64 -508 67 -515 121 -529 131 -544 127 -552 -132 -699 -217 -739 -251 -823 -268 -831 -277 -827 -293 -741 -307 -712 -299 -669 -264 -564 -203 -523 -197 -505 -215 -507 -267 -596 -276 -651 -312 -620 -303 -603 -312 -585 -301 -536 -299 -496 -315 -481 -343 -469 -348 -457 -344 -441 -313 -403 -299 -365 -299 -335 -312 -317 -303 -287 -312 -341 -276 -431 -267 -431 -189 -415 -169 -263 -148 -251 -153 -195 -241 -148 -287 -124 -296 -97 -432 -81 -672 -112 -713 -343 -871 -357 -909 -356 -975 -348 -984 -320 -987 -65 -933 37 -940 241 -987 273 -981 279 -903 264 -871 113 -764 147 -693 148 -647 131 -608 68 -291 132 -221 172 -153 189 -148 336 -169 352 -183 359 -249 353 -267 264 -276 209 -312 240 -303 257 -312 287 -299 331 -300 363 -315 380 -345 391 -349 401 -345 419 -315 451 -300 495 -299 524 -312 541 -303 572 -312 519 -276 439 -271 423 -259 429 -207 457 -196 467 -183 473 17 489 23 693 0 744 3 817 -29 839 -20 820 13 775 49 747 59 689 56 480 79 469 91 469 120 461 129 439 125 435 97 419 85 191 104 176 113 123 233 124 388 301 784 309 823 368 892 360 911;33 -481 51 -493 76 -617 93 -657 89 -725 73 -737 32 -712 3 -671 12 -504 33 -481",
        side: "1000 -251 997 -239 909 -241 867 -232 863 -216 871 -199 948 -173 956 -164 952 -149 911 -120 879 -117 572 21 547 49 513 43 404 71 295 120 280 136 227 140 155 200 159 220 192 247 297 256 584 251 695 241 741 224 776 249 875 243 913 224 885 248 592 264 169 267 111 281 65 267 -389 264 -716 248 -764 225 -719 241 -325 257 -284 223 -248 248 -72 256 -41 247 -28 224 37 241 80 212 75 193 -17 141 -239 80 -296 73 -312 56 -464 20 -483 24 -499 60 -512 68 -525 60 -529 28 -539 17 -699 12 -873 155 -969 161 -983 156 -992 139 -977 87 -939 17 -935 -44 -927 -53 -825 -69 -803 -88 -772 -73 -671 -83 -659 -95 -655 -123 -641 -131 -603 -91 -400 -129 -308 -163 -303 -184 -309 -211 -295 -221 -265 -207 -212 -229 5 -251 57 -263 77 -255 168 -263 228 -256 256 -275 285 -256 541 -252 684 -237 715 -249 737 -229 776 -221 792 -227 797 -249 811 -257 1000 -251",
        front: "1000 269 940 295 559 315 105 317 45 336 -12 319 -543 315 -924 297 -973 289 -1000 265 -955 288 -589 305 -447 305 -436 277 -423 269 -372 288 -220 305 -185 304 -123 265 -104 269 -91 293 -41 291 1 253 -9 189 -43 161 -116 164 -148 103 -171 107 -328 193 -332 187 -135 65 -129 49 -139 39 -329 -24 -347 -12 -332 25 -353 35 -436 -44 -469 -24 -495 80 -505 84 -516 80 -520 63 -489 -37 -495 -53 -509 -60 -625 -32 -639 -36 -643 -51 -628 -63 -564 -80 -541 -135 -545 -149 -597 -201 -595 -219 -569 -216 -497 -141 -471 -144 -460 -159 -439 -261 -424 -272 -413 -268 -409 -253 -440 -151 -425 -124 -408 -121 -303 -155 -287 -144 -297 -125 -399 -101 -408 -91 -403 -73 -127 8 -117 -11 -149 -125 -143 -173 -153 -185 -196 -191 -216 -224 -220 -245 -208 -291 -195 -299 -25 -304 -8 -315 19 -309 47 -319 73 -309 101 -315 119 -304 288 -299 301 -291 312 -229 289 -191 247 -185 236 -173 243 -127 211 -12 220 8 496 -73 501 -91 492 -101 391 -125 380 -144 396 -155 497 -123 519 -125 533 -151 503 -252 507 -267 517 -271 532 -260 553 -157 564 -144 591 -141 667 -219 688 -219 691 -201 637 -151 635 -135 657 -80 721 -63 736 -51 732 -36 719 -32 639 -55 591 -56 583 -36 613 64 609 80 599 84 584 73 563 -23 529 -44 445 36 424 27 440 -12 423 -24 232 39 223 49 228 65 425 187 421 193 261 105 241 103 209 164 135 161 103 189 92 253 143 292 251 305 511 305 756 291 788 269 819 295 927 288 985 265 1000 269");
}

/// <summary>Where the rotors point, how fast they turn, what the ship is changing into.</summary>
internal sealed class Rh68TiltPage : GlassPage
{
    public override string Code => "TLT";
    public override string Title => "ROTORS";

    public float Tilt, Rpm, Fold;
    public string Mode = "AUTO", Phase = "HOVER";
    public bool Changing, Nap, Hatch;

    public override void Sample(int state)
    {
        Tilt = state == 0 ? 90f : 42f; Rpm = state == 2 ? 1f : 0.76f; Fold = state == 2 ? 100f : 0f; Mode = state == 2 ? "AIRPLANE" : "AUTO"; Phase = state == 0 ? "HOVER" : state == 1 ? "TILTING" : "DECK FOLDED";
        Changing = state != 0; Nap = state == 1; Hatch = state == 2;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.48f), right = a.AfterLeft(a.W * 0.48f);
        GlassRect dial = GlassParts.Card(g, new GlassRect(left.X, left.Y, left.W, left.H - 17f - GlassRules.Gap), "TILT");
        // A nacelle from the side at its real angle: 0 points ahead, 90 up, a little beyond when it brakes.
        float r = System.Math.Min((dial.W - 3f) / 1.3f, dial.H - 10f), cx = dial.X + r * 0.29f, cy = dial.Bottom - 6f;
        g.Arc(cx, cy, r, 0f, 90f, GlassInk.Line, 2.4f);
        for (int deg = 0; deg <= 90; deg += 15)
        {
            double t = deg * System.Math.PI / 180.0;
            float x = (float)System.Math.Cos(t), y = -(float)System.Math.Sin(t), len = deg % 45 == 0 ? 5f : 3f;
            g.Line(cx + x * (r - 2f), cy + y * (r - 2f), cx + x * (r - 2f - len), cy + y * (r - 2f - len), GlassInk.Label, GlassRules.Thin);
        }
        GlassInk ink = Changing ? GlassInk.Caution : GlassInk.Accent;
        double n = System.Math.Min(97.5f, Tilt) * System.Math.PI / 180.0;
        float nx = (float)System.Math.Cos(n), ny = -(float)System.Math.Sin(n), k = System.Math.Min(1f, r / 55f), tip = r * 0.62f, blade = r * 0.27f;
        g.Quad(cx - ny * 4.5f * k, cy + nx * 4.5f * k, cx - ny * 3f * k + nx * tip, cy + nx * 3f * k + ny * tip,
            cx + ny * 3f * k + nx * tip, cy - nx * 3f * k + ny * tip, cx + ny * 4.5f * k, cy - nx * 4.5f * k, GlassInk.Label);
        g.Line(cx + nx * tip - ny * blade, cy + ny * tip + nx * blade, cx + nx * tip + ny * blade, cy + ny * tip - nx * blade, ink, GlassRules.Bold);
        g.Dot(cx + nx * tip, cy + ny * tip, 2.4f * k, ink);
        g.Number(dial.Right - 1f, dial.Y + 5f, Tilt, 0, GlassRules.Huge, GlassInk.Data, GlassAlign.Right, false, 0, "\u00B0");
        GlassParts.State(g, new GlassRect(left.X, left.Bottom - 17f, left.W, 17f), "SET", Mode, GlassInk.Data);

        GlassParts.State(g, right.Top(20f), "PHASE", Phase, Changing ? GlassInk.Caution : GlassInk.Normal);
        GlassRect rest = right.AfterTop(20f);
        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(GlassRules.Pad);
        GlassParts.Row(g, list.Row(0, 5, 0f), new GlassRow { Label = "RPM", Value = Rpm * 100f, Unit = "%", Bar = Rpm });
        if (Fold > 1f) GlassParts.Row(g, list.Row(1, 5, 0f), new GlassRow { Label = "FOLD", Value = Fold, Unit = "%", Level = GlassLevel.Caution, Bar = Fold * 0.01f });
        else GlassParts.Row(g, list.Row(1, 5, 0f), new GlassRow { Label = "FOLD", Text = "SPREAD", Bar = -1f });
        GlassParts.Row(g, list.Row(2, 5, 0f), new GlassRow { Label = "HEIGHT", Value = d.HeightShown, Unit = d.LengthUnit, Bar = -1f });
        GlassParts.Row(g, list.Row(3, 5, 0f), new GlassRow { Label = "TERRAIN", Text = Nap ? "FOLLOW" : "OFF", Level = Nap ? GlassLevel.Normal : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, list.Row(4, 5, 0f), new GlassRow { Label = "HATCH", Text = Hatch ? "OPEN" : "SEALED", Level = Hatch ? GlassLevel.Caution : GlassLevel.Normal, Bar = -1f });
    }
}

/// <summary>The hybrid drive: battery, generator, what flows between them, what it costs in heat and noise.</summary>
internal sealed class Rh68PowerPage : GlassPage
{
    public override string Code => "PWR";
    public override string Title => "HYBRID POWER";

    /// <summary>Charge 0 to 1; power in kilowatts, the battery's positive while it gives; heat and noise as shares of the loudest state.</summary>
    public float Charge = 1f, Minutes, Generator, GeneratorMax = 1f, Battery, Heat, Noise;
    public string Mode = "HYBRID";
    public GlassLevel ModeLevel;
    public bool Louvers;

    public override void Sample(int state)
    {
        Charge = state == 1 ? 0.14f : 0.72f; Minutes = state == 1 ? 2.1f : 11.8f; Generator = state == 1 ? 0f : 1640f; GeneratorMax = 2200f; Battery = state == 1 ? 670f : state == 2 ? 600f : -310f;
        Heat = state == 1 ? 0.18f : 0.62f; Noise = state == 2 ? 1.04f : 0.88f; Mode = state == 1 ? "LIMP HOME" : state == 2 ? "BOOST" : "CHARGING"; ModeLevel = state == 1 ? GlassLevel.Warning : state == 2 ? GlassLevel.Caution : GlassLevel.Normal; Louvers = state != 1;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        // Generator, battery and rotors, and which way the power goes
        GlassRect flow = a.Top(a.H * 0.6f), foot = a.AfterTop(a.H * 0.6f);
        g.Fill(flow, GlassInk.Card);
        float box = flow.W * 0.29f, h = flow.H - 21f, y = flow.Y + 17f;
        var made = new GlassRect(flow.X + GlassRules.Pad, y, box, h);
        var rotor = new GlassRect(flow.MidX - box * 0.5f, y, box, h);
        var store = new GlassRect(flow.Right - GlassRules.Pad - box, y, box, h);
        GlassInk mode = ModeLevel == GlassLevel.None ? GlassInk.Data : GlassRules.Ink(ModeLevel);
        g.Text(flow.X + GlassRules.Pad, flow.Y + 8f, "DRIVE", GlassRules.Small, GlassInk.Label);
        g.Text(flow.Right - GlassRules.Pad, flow.Y + 8f, Mode, GlassRules.Value, mode, GlassAlign.Right, flow.W * 0.7f);
        GlassInk charge = Charge < 0.18f ? GlassInk.Warning : Charge < 0.35f ? GlassInk.Caution : GlassInk.Accent;
        Plate(g, made, "GEN KW", Generator, Generator / GeneratorMax, Generator > 1f ? GlassInk.Accent : GlassInk.Off);
        Plate(g, rotor, "ROTORS KW", System.Math.Max(0f, Generator + Battery), (Generator + Battery) / GeneratorMax, GlassInk.Data);
        Plate(g, store, "BATTERY %", Charge * 100f, Charge, charge);
        float mid = y + h * 0.45f;
        if (Generator > 1f) Arrow(g, made.Right + 1f, rotor.X - 1f, mid, GlassInk.Accent);
        if (Battery > 1f) Arrow(g, store.X - 1f, rotor.Right + 1f, mid, GlassInk.Caution);
        else if (Battery < -1f) Arrow(g, rotor.Right + 1f, store.X - 1f, mid, GlassInk.Normal);

        g.Fill(foot, GlassInk.Card);
        GlassRect list = foot.Inset(GlassRules.Pad), l = list.Column(0, 2, 6f), r = list.Column(1, 2, 6f);
        GlassParts.Row(g, l.Row(0, 3, 0f), new GlassRow { Label = "FLOW", Value = Battery, Unit = "KW", Bar = -1f });
        GlassParts.Row(g, l.Row(1, 3, 0f), new GlassRow { Label = "ON BATTERY", Value = Minutes, Unit = "MIN", Decimals = 1, Bar = -1f });
        GlassParts.Row(g, l.Row(2, 3, 0f), new GlassRow { Label = "LOUVERS", Text = Louvers ? "OPEN" : "SHUT", Level = Louvers ? GlassLevel.Caution : GlassLevel.Normal, Bar = -1f });
        GlassParts.Row(g, r.Row(0, 3, 0f), new GlassRow { Label = "HEAT", Value = Heat * 100f, Unit = "%", Bar = Heat });
        GlassParts.Row(g, r.Row(1, 3, 0f), new GlassRow { Label = "NOISE", Value = Noise * 100f, Unit = "%", Bar = Noise });
        GlassParts.Row(g, r.Row(2, 3, 0f), new GlassRow { Label = "FUEL", Value = d.Fuel * 100f, Unit = "%", Level = d.Fuel < 0.07f ? GlassLevel.Warning : d.Fuel < 0.15f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
    }

    private static void Plate(GlassPainter g, GlassRect r, string label, float value, float share, GlassInk ink)
    {
        g.Box(r.X, r.Y, r.W, r.H, GlassInk.Line, GlassRules.Thin);
        g.Text(r.MidX, r.Y + 5.5f, label, GlassRules.Small, GlassInk.Label, GlassAlign.Centre, r.W - 2f);
        g.Number(r.MidX, r.Y + 10f + (r.H - 17f) * 0.5f, value, 0, System.Math.Min(GlassRules.Large, r.H - 19f), ink == GlassInk.Accent ? GlassInk.Data : ink, GlassAlign.Centre, false, 0, null, r.W - 4f);
        GlassParts.Bar(g, new GlassRect(r.X + 2.5f, r.Bottom - 5f, r.W - 5f, 2.6f), share, ink);
    }

    private static void Arrow(GlassPainter g, float from, float to, float y, GlassInk ink)
    {
        float s = to > from ? 1f : -1f;
        g.Line(from, y, to - s * 3f, y, ink, GlassRules.Bold);
        g.Triangle(to, y, to - s * 4f, y - 2.6f, to - s * 4f, y + 2.6f, ink);
    }
}

/// <summary>How well it hides, what jams for it, its drones, and which of its bays are open.</summary>
internal sealed class Rh68ArsenalPage : GlassPage
{
    private static readonly string[] Names = { "SIDES", "BELLY", "NOSE", "GUN", "STUBS" };
    // Where they sit in the top view: x, y, half width, half length
    private static readonly float[] Place = { 0f, 0.05f, .17f, .10f, 0f, -.16f, .07f, .10f, 0f, .72f, .06f, .09f, 0f, .52f, .035f, .08f, 0f, .05f, .42f, .04f };

    public override string Code => "ARS";
    public override string Title => "ARSENAL";

    public float RadarSize, Jammer;
    public string Emission = "PASSIVE", JammerState = "READY";
    public GlassLevel JammerLevel;
    public int Broken, Drones = -1, DronesReady, Stubs, Rounds = -1;
    public readonly bool[] Open = new bool[5];

    public override void Sample(int state)
    {
        RadarSize = state == 0 ? 0.0055f : 0.0465f; Jammer = 0.8f; Emission = state == 0 ? "PASSIVE LO" : state == 1 ? "ACTIVE AESA" : "EMCON SILENT"; JammerState = state == 0 ? "READY" : state == 1 ? "FIRING" : "COOLING";
        JammerLevel = state == 0 ? GlassLevel.Normal : state == 1 ? GlassLevel.Warning : GlassLevel.Caution; Broken = state == 0 ? 0 : 12; Drones = state == 0 ? -1 : 2; DronesReady = 4; Stubs = state == 2 ? 4 : 0; Rounds = state == 1 ? -1 : 360;
        for (int i = 0; i < 5; i++) Open[i] = state != 0;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.42f), right = a.AfterLeft(a.W * 0.42f);
        g.Fill(left, GlassInk.Card);
        float half = System.Math.Min(left.W * 0.5f, left.H * 0.5f) - 3f, cx = left.MidX, cy = left.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, half, GlassInk.Label, GlassRules.Hair);
        for (int i = 0; i < 4; i++)
        {
            if (!Open[i]) continue;
            int p = i * 4;
            float x = cx + Place[p] * half, y = cy - Place[p + 1] * half, w = Place[p + 2] * half, h = Place[p + 3] * half;
            if (i == 0) { g.Fill(x - w, y - h, w * 0.4f, 2f * h, GlassInk.Caution); g.Fill(x + w * 0.6f, y - h, w * 0.4f, 2f * h, GlassInk.Caution); }
            else g.Fill(x - w, y - h, 2f * w, 2f * h, GlassInk.Caution);
        }

        GlassRect top = right.Top(right.H * 0.52f), low = right.AfterTop(right.H * 0.52f);
        g.Fill(top, GlassInk.Card);
        GlassRect list = top.Inset(GlassRules.Pad);
        GlassParts.Row(g, list.Row(0, 4, 0f), new GlassRow { Label = "RADAR SIZE", Value = RadarSize, Unit = "M2", Decimals = 4, Level = RadarSize > 0.03f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, list.Row(1, 4, 0f), new GlassRow { Label = "RADAR", Text = Emission, Bar = -1f });
        GlassParts.Row(g, list.Row(2, 4, 0f), new GlassRow { Label = "LASER", Text = JammerState, Level = JammerLevel, Bar = Jammer });
        if (Drones >= 0) GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow { Label = "DRONES", Value = Drones, Bar = -1f });
        else GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow { Label = "DRONES", Text = "NO LINK", Bar = -1f });
        for (int i = 0; i < 6; i++)
        {
            GlassRect c = low.Row(i / 2, 3, 1.6f).Column(i % 2, 2, 1.6f);
            if (i == 5) { g.Fill(c, GlassInk.Card); if (Rounds >= 0) Pair(g, c, "RDS", Rounds); else GlassParts.State(g, c, "RDS", "---", GlassInk.Off); }
            else if (i == 4) { if (Stubs > 0) Pair(g, c, Names[i], Stubs); else GlassParts.State(g, c, Names[i], "OFF", GlassInk.Normal); }
            else GlassParts.State(g, c, Names[i], Open[i] ? "OPEN" : "SHUT", Open[i] ? GlassInk.Caution : GlassInk.Normal);
        }
    }

    private static void Pair(GlassPainter g, GlassRect c, string label, int value)
    {
        g.Fill(c, GlassInk.Card);
        g.Text(c.X + GlassRules.Pad, c.MidY, label, GlassRules.Small, GlassInk.Label);
        g.Number(c.Right - GlassRules.Pad, c.MidY, value, 0, GlassRules.Text, GlassInk.Data, GlassAlign.Right);
    }
}
