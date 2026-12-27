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
        top: "-44 1000 -45 971 -93 900 -107 899 -116 881 -116 853 -125 844 -167 711 -196 548 -203 328 -219 332 -563 643 -604 668 -656 759 -675 739 -667 667 -643 628 -603 604 -261 296 -205 255 -203 225 -257 107 -261 67 -413 9 -435 11 -447 59 -465 87 -480 79 -497 43 -512 43 -513 129 -547 132 -548 -131 -705 -221 -737 -251 -840 -272 -824 -296 -752 -309 -712 -299 -676 -268 -555 -197 -508 -197 -501 -271 -596 -276 -651 -312 -605 -303 -603 -312 -572 -299 -521 -299 -517 -312 -496 -309 -484 -339 -467 -355 -443 -309 -421 -312 -417 -299 -365 -299 -335 -312 -333 -303 -287 -312 -341 -276 -436 -271 -428 -173 -253 -148 -195 -241 -144 -291 -121 -296 -95 -456 -81 -673 -112 -713 -344 -872 -357 -909 -356 -979 -344 -987 -316 -983 -313 -1000 -307 -979 -273 -975 -271 -992 -267 -971 -225 -965 -224 -981 -221 -961 -179 -956 -176 -972 -175 -952 -72 -932 -5 -932 -1 -939 96 -952 97 -972 100 -955 143 -961 145 -981 148 -965 189 -971 193 -992 196 -975 229 -979 236 -1000 237 -983 265 -987 277 -979 279 -903 265 -871 112 -767 147 -693 148 -647 131 -608 67 -289 132 -221 173 -149 337 -169 352 -183 359 -271 264 -276 209 -312 255 -303 257 -312 287 -299 339 -299 343 -312 364 -309 388 -355 407 -337 417 -309 439 -312 443 -299 495 -299 524 -312 527 -303 572 -312 519 -276 421 -269 429 -199 465 -193 469 21 693 0 748 3 835 -39 840 -12 788 44 749 59 689 56 473 79 469 132 436 129 433 84 179 105 131 224 123 225 124 388 301 784 309 824 381 903 353 913 288 883 261 851 248 800 132 540 120 539 91 701 39 852 37 883 28 899 15 901 -33 971 -33 1000 -44 1000;23 -416 35 -417 76 -617 93 -657 85 -741 32 -712 3 -672 23 -416;276 43 357 36 357 13 320 15 277 31 276 43",
        side: "1000 -251 997 -239 907 -241 840 -233 839 -221 863 -216 867 -199 968 -167 969 -156 923 -136 915 -119 885 -120 855 -101 843 -103 813 -83 772 -72 743 -52 557 28 557 55 576 83 525 43 403 71 287 123 283 137 227 140 155 197 155 217 193 248 292 256 584 251 703 240 741 223 759 225 744 237 745 249 884 241 913 224 885 248 592 264 165 267 111 281 69 267 -389 264 -716 248 -764 225 -719 241 -311 257 -296 225 -284 223 -271 225 -259 247 -67 256 -31 248 -36 224 -15 223 15 240 41 241 80 216 77 195 -17 141 -289 72 -312 104 -303 60 -411 28 -436 33 -445 21 -484 23 -504 71 -524 71 -532 16 -695 11 -717 21 -872 155 -908 163 -979 160 -987 153 -985 137 -1000 136 -980 133 -977 113 -992 111 -972 109 -967 85 -981 83 -963 83 -957 57 -972 55 -952 53 -939 17 -935 -49 -911 -61 -804 -72 -804 -83 -831 -104 -872 -120 -845 -119 -777 -73 -661 -84 -652 -132 -632 -131 -613 -91 -425 -123 -301 -165 -312 -209 -301 -215 -312 -261 -277 -204 -184 -235 23 -252 25 -265 37 -253 53 -253 56 -267 67 -255 157 -256 165 -263 241 -256 247 -281 263 -281 277 -256 541 -252 695 -237 743 -281 727 -232 783 -220 800 -223 795 -259 1000 -251",
        front: "1000 269 940 295 559 315 101 317 45 336 -3 320 -543 315 -924 297 -973 289 -1000 265 -955 288 -519 307 -397 305 -399 293 -428 289 -453 268 -440 265 -373 288 -220 305 -177 304 -172 289 -113 265 -99 268 -101 296 -49 296 1 257 -9 188 -41 160 -116 165 -145 99 -328 193 -332 187 -125 60 -125 44 -365 -33 -367 -21 -325 24 -308 67 -357 32 -431 -45 -444 -45 -451 -35 -469 -31 -491 73 -521 124 -521 69 -489 -48 -516 -63 -528 -52 -548 -55 -616 -33 -671 -31 -681 -37 -628 -63 -561 -79 -551 -124 -539 -132 -539 -144 -595 -197 -625 -251 -580 -225 -499 -140 -464 -143 -443 -249 -408 -311 -409 -253 -440 -139 -421 -120 -311 -153 -261 -156 -248 -149 -313 -120 -413 -99 -415 -77 -113 12 -151 -131 -144 -185 -191 -187 -220 -232 -208 -295 -12 -304 -9 -316 3 -317 8 -305 44 -315 47 -336 49 -315 85 -305 91 -317 103 -316 105 -304 301 -295 313 -232 287 -188 237 -185 244 -132 207 12 508 -77 507 -99 403 -121 341 -149 355 -156 405 -153 500 -121 515 -121 533 -140 503 -252 501 -311 532 -260 557 -143 592 -140 672 -224 717 -252 688 -197 631 -144 631 -133 644 -124 653 -79 721 -63 775 -37 719 -32 641 -55 621 -52 609 -64 583 -48 615 71 615 124 584 73 563 -31 544 -35 539 -45 524 -45 463 21 403 67 401 53 460 -21 459 -33 219 44 219 60 425 187 421 193 237 99 209 165 135 160 101 189 92 256 147 295 251 305 511 305 757 291 791 265 803 267 803 295 927 288 985 265 1000 269");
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
