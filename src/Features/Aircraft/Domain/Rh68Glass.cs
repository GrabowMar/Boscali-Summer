using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the RH-68: four screens in one bow, the pilot's two on the left, the gunner's two on the right.</summary>
internal static class Rh68Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_RH68Sparrowhawk", "RH-68", "SPARROWHAWK", 0x5CC8E8, Outline(),
        new[]
        {
            "ENGINES|TWO TURBINES, ONE GEARBOX",
            "ROTOR|FIVE BLADES, SWASHPLATE",
            "PUSHERS|PITCH, TORQUE BALANCE",
            "FLAPS|WING AND V-TAIL",
            "CELLS|FOUR LIDS, TWELVE IGNITERS",
            "GUN|30 MM, CHIN TURRET",
            "LASER JAMMER|TURRET, COOLING",
            "TERRAIN|RADAR HEIGHT, STEERING",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 30f, 22.2f, 86f),
            new CockpitGlassScreen("CenterSysDisplay", 30f, 22.2f, 99f, "RAID", "DRV", "FLT"),
            new CockpitGlassScreen("SysDisplay_Flight", 30f, 22.2f, 78f, "FLT", "DRV", "SYS"),
            new CockpitGlassScreen("SysDisplay_Weapons", 30f, 22.2f, 119f, "HIDE", "STO", "ENG"),
        },
        () => new GlassPage[] { new Rh68DrivePage(), new Rh68RaidPage(), new Rh68HidePage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 5.73f, length: 11.26f,
        top: "0 973 -12 968 -77 880 -79 855 -125 720 -160 511 -163 232 -217 109 -224 71 -381 9 -396 19 -419 77 -437 80 -452 64 -465 64 -475 75 -479 127 -501 129 -509 120 -505 -185 -467 -209 -464 -288 -441 -344 -419 -344 -404 -316 -385 -173 -229 -148 -211 -155 -153 -244 -109 -287 -85 -296 -72 -343 -51 -508 -43 -672 -71 -712 -303 -869 -317 -900 -317 -969 -301 -985 -27 -933 76 -940 280 -987 312 -981 317 -900 303 -869 73 -713 43 -672 55 -465 79 -312 87 -295 109 -287 153 -244 211 -155 229 -148 385 -173 399 -255 395 -287 417 -343 437 -347 464 -288 467 -209 505 -185 505 127 491 131 476 121 475 75 465 64 452 64 437 80 419 77 396 19 381 9 233 61 223 73 217 109 163 232 160 511 125 720 79 855 77 880 12 968 0 973;-47 411 -99 343 -112 291 -157 272;-160 209 -137 16 -77 -151 -16 -437 5 -441 25 -416 77 -151 137 16 160 267 112 291 100 340 57 407 -47 411;-97 704 -137 641;-152 423 -116 412 -81 425 -68 515 -4 527 68 515 81 425 116 412 151 423;137 641 97 704 12 743 -49 733 -97 704;-95 -153 -115 -175 -64 -387;-43 -652 -17 -700 -27 -912;9 -935 28 -885 17 -700 43 -652;64 -387 115 -165 95 -153;-391 5 -385 -165;-360 -165 -347 -113 -205 -84 -180 -140 -91 -149;91 -149 180 -140 205 -84 347 -113 360 -165;385 -165 391 5;67 -935 71 -887 87 -875 276 -940 289 -981;-289 -981 -276 -940 -87 -875 -71 -887 -67 -935;0 679 -5 532;-161 388 -84 381 -72 415;84 380 155 380;5 532 0 679;104 755 -104 755;-431 81 -468 24 -471 -167;-461 -252 -412 -260;401 -256 448 -260;468 -208 468 25 429 81;171 176 160 99 212 76;-212 76 -160 99 -171 176",
        side: "1000 -251 997 -239 909 -241 867 -232 863 -216 871 -199 948 -173 956 -164 952 -149 911 -120 879 -117 572 21 547 49 513 43 404 71 295 120 280 136 227 140 155 200 152 227 173 245 171 264 125 281 89 277 64 264 60 248 83 227 79 199 -17 141 -208 93 -328 52 -352 72 -372 72 -393 33 -452 21 -483 24 -499 60 -512 68 -525 60 -529 28 -539 17 -699 12 -873 155 -969 161 -983 156 -992 139 -977 87 -939 17 -935 -44 -927 -53 -825 -69 -803 -88 -772 -73 -671 -83 -659 -95 -655 -123 -641 -131 -603 -91 -431 -121 -300 -164 -277 -197 -241 -219 -192 -233 5 -251 32 -261 111 -255 191 -263 228 -256 256 -275 285 -256 541 -252 684 -237 715 -249 737 -229 776 -221 792 -227 797 -249 811 -257 1000 -251",
        front: "-1000 -148 -985 -203 -961 -220 -945 -220 -919 -203 -875 -235 -813 -235 -767 -192 -763 -135 -752 -123 -272 19 -263 -1 -324 -212 -311 -285 -324 -307 -397 -312 -437 -377 -441 -397 -420 -484 -407 -492 -203 -492 -104 -504 -80 -520 -51 -505 0 -524 51 -505 80 -520 104 -504 159 -503 183 -493 407 -492 420 -484 441 -397 437 -377 397 -312 324 -307 311 -285 324 -212 263 -1 272 19 752 -123 763 -135 767 -192 813 -235 876 -235 919 -203 943 -219 961 -220 985 -203 1000 -159 981 -99 952 -87 912 -104 861 -55 827 -55 793 -88 773 -91 287 73 280 83 287 100 624 308 617 320 343 168 320 164 309 176 285 253 268 272 192 273 153 261 96 305 77 368 75 409 55 451 103 475 107 509 48 547 9 553 -48 547 -107 509 -107 480 -93 463 -96 443 -75 423 -68 399 -96 305 -153 261 -192 273 -268 272 -285 255 -320 163 -336 164 -617 320 -624 308 -287 100 -280 91 -285 73 -773 -91 -793 -88 -827 -55 -861 -55 -912 -104 -952 -87 -981 -99 -1000 -148");
}

/// <summary>One gearbox drives a rotor and two pushers: how fast the rotor turns, what each pusher gives, which way its torque turns the nose.</summary>
internal sealed class Rh68DrivePage : GlassPage
{
    public override string Code => "DRV";
    public override string Title => "DRIVE";

    /// <summary>Rotor speed as a share of its normal one; power of an engine 0 to 1; thrust of a pusher -1 (full reverse) to 1; push the pilot asks for -1 to 1.</summary>
    public float Rotor = 1f, Left, Right, PushLeft, PushRight, Push;
    public bool LostLeft, LostRight;

    public override void Sample(int state)
    {
        Rotor = state == 1 ? 0.84f : 1f; Left = state == 1 ? 0f : 0.72f; Right = state == 1 ? 1.04f : 0.71f;
        PushLeft = state == 0 ? -0.31f : state == 1 ? 0f : 0.92f; PushRight = state == 0 ? 0.31f : 1f; Push = state == 0 ? 0f : 0.96f;
        LostLeft = state == 1; LostRight = false;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.52f), right = a.AfterLeft(a.W * 0.52f);
        g.Fill(left, GlassInk.Card);
        GlassInk turn = Rotor < 0.88f ? GlassInk.Warning : Rotor < 0.94f || Rotor > 1.06f ? GlassInk.Caution : GlassInk.Accent;
        float half = System.Math.Min(left.W * 0.5f, left.H * 0.5f) - 5f, cx = left.MidX, cy = left.MidY;
        CockpitOutline.Draw(g, d.Spec.Outline.Top, cx, cy, half, GlassInk.Label, GlassRules.Hair);
        float disc = half * 0.89f, hub = cy - half * 0.05f;
        // The disc as a gauge that fills with the rotor's speed, a full circle at 110 per cent
        g.Arc(cx, hub, disc, 0f, 360f, GlassInk.Line, GlassRules.Thin);
        g.Arc(cx, hub, disc, 90f, 90f + 360f * System.Math.Min(1f, System.Math.Max(0f, Rotor) / 1.1f), turn, 1.8f);
        g.Dot(cx, hub, 1.6f, turn);
        float px = half * 0.43f, py = cy + half * 0.35f, reach = half * 0.34f;
        Arrow(g, cx - px, py, PushLeft * reach, LostLeft);
        Arrow(g, cx + px, py, PushRight * reach, LostRight);

        GlassRect top = right.Top(right.H * 0.36f), low = right.AfterTop(right.H * 0.36f);
        g.Fill(top, GlassInk.Card);
        g.Text(top.X + GlassRules.Pad, top.Y + 5f, "ROTOR", GlassRules.Small, GlassInk.Label);
        g.Number(top.Right - GlassRules.Pad, top.MidY + 3f, Rotor * 100f, 0, GlassRules.Huge, turn == GlassInk.Accent ? GlassInk.Data : turn, GlassAlign.Right, false, 0, "%", top.W - 6f);
        g.Fill(low, GlassInk.Card);
        GlassRect list = low.Inset(GlassRules.Pad);
        GlassParts.Row(g, list.Row(0, 5, 0f), Engine("ENGINE L", Left));
        GlassParts.Row(g, list.Row(1, 5, 0f), Engine("ENGINE R", Right));
        GlassParts.Row(g, list.Row(2, 5, 0f), Pusher("PUSH L", PushLeft, LostLeft));
        GlassParts.Row(g, list.Row(3, 5, 0f), Pusher("PUSH R", PushRight, LostRight));
        GlassParts.Row(g, list.Row(4, 5, 0f), new GlassRow { Label = "ASKED", Value = Push * 100f, Unit = "%", Level = GlassLevel.None, Bar = System.Math.Abs(Push) });
    }

    private static GlassRow Engine(string label, float power) =>
        new GlassRow { Label = label, Value = power * 100f, Unit = "%", Level = power < 0.02f ? GlassLevel.Warning : power > 1f ? GlassLevel.Caution : GlassLevel.None, Bar = System.Math.Min(1f, power) };

    private static GlassRow Pusher(string label, float push, bool lost) => lost
        ? new GlassRow { Label = label, Text = "LOST", Level = GlassLevel.Warning, Bar = -1f }
        : new GlassRow { Label = label, Value = push * 100f, Unit = "%", Bar = System.Math.Min(1f, System.Math.Abs(push)) };

    // Up is forward thrust, down is reverse.
    private static void Arrow(GlassPainter g, float x, float y, float length, bool lost)
    {
        if (lost)
        {
            g.Line(x - 3f, y - 3f, x + 3f, y + 3f, GlassInk.Warning, GlassRules.Bold);
            g.Line(x - 3f, y + 3f, x + 3f, y - 3f, GlassInk.Warning, GlassRules.Bold);
            return;
        }
        g.Line(x - 4f, y, x + 4f, y, GlassInk.Label, GlassRules.Thin);
        if (System.Math.Abs(length) < 1.5f) return;
        float s = length > 0f ? -1f : 1f, tip = y - length;
        GlassInk ink = length > 0f ? GlassInk.Accent : GlassInk.Caution;
        g.Line(x, y, x, tip - s * 3f, ink, 1.8f);
        g.Triangle(x, tip, x - 2.8f, tip - s * 4f, x + 2.8f, tip - s * 4f, ink);
    }
}

/// <summary>What is left for the raid: twelve cells in the nose, four tubes on the pods, two pylons, the gun.</summary>
internal sealed class Rh68RaidPage : GlassPage
{
    public override string Code => "RAID";
    public override string Title => "RAID";

    /// <summary>-1 where nothing is hung. Lids 0 to 1; seconds on target, negative = none.</summary>
    public int Cells = -1, Rounds = -1, Pylons = -1;
    public readonly bool[] Tubes = new bool[4];
    public bool HasTubes, GunHurt;
    public float Lids;

    public override void Sample(int state)
    {
        Cells = state == 0 ? 12 : state == 1 ? 5 : -1; Rounds = state == 1 ? 34 : 420; Pylons = state == 0 ? -1 : 38; HasTubes = state != 2; GunHurt = state == 1; Lids = state == 1 ? 1f : 0f;
        for (int i = 0; i < 4; i++) Tubes[i] = state == 0 || i == 2;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect left = a.Left(a.W * 0.5f), right = a.AfterLeft(a.W * 0.5f);
        g.Fill(left, GlassInk.Card);
        // The cells as they lie in the nose, first row ahead. The salvo starts there.
        g.Text(left.X + GlassRules.Pad, left.Y + 5f, "CELLS", GlassRules.Small, GlassInk.Label);
        if (Cells >= 0) g.Number(left.Right - GlassRules.Pad, left.Y + 7f, Cells, 0, GlassRules.Value, Cells == 0 ? GlassInk.Warning : GlassInk.Data, GlassAlign.Right);
        else g.Text(left.Right - GlassRules.Pad, left.Y + 5f, "NOT LOADED", GlassRules.Small, GlassInk.Off, GlassAlign.Right, left.W * 0.6f);
        float room = left.H - 16f, side = System.Math.Min((left.W - 2f * GlassRules.Pad - 4f) / 3f, (room - 6f) / 4f);
        float x0 = left.MidX - side * 1.5f - 2f, y0 = left.Y + 13f + (room - side * 4f - 6f) * 0.5f;
        for (int i = 0; i < 12; i++)
        {
            float x = x0 + i % 3 * (side + 2f), y = y0 + i / 3 * (side + 2f);
            bool full = Cells >= 0 && i >= 12 - Cells;
            g.Box(x, y, side, side, full ? GlassInk.Accent : GlassInk.Line, GlassRules.Thin);
            if (!full) continue;
            g.Ring(x + side * 0.5f, y + side * 0.5f, side * 0.28f, GlassInk.Accent, GlassRules.Thin);
            g.Dot(x + side * 0.5f, y + side * 0.5f, side * 0.12f, GlassInk.Data);
        }

        GlassRect pods = right.Top(right.H * 0.4f), rest = right.AfterTop(right.H * 0.4f);
        g.Fill(pods, GlassInk.Card);
        g.Text(pods.X + GlassRules.Pad, pods.Y + 5f, "TUBES", GlassRules.Small, GlassInk.Label);
        float w = (pods.W - 2f * GlassRules.Pad - 6f) / 4f, h = pods.H - 14f;
        for (int i = 0; i < 4; i++)
        {
            float x = pods.X + GlassRules.Pad + i * (w + 2f), mid = x + w * 0.5f, y = pods.Y + 11f;
            bool full = HasTubes && Tubes[i];
            g.Box(x, y, w, h, full ? GlassInk.Accent : GlassInk.Line, GlassRules.Thin);
            if (!full) continue;
            g.Fill(mid - 1.2f, y + h * 0.32f, 2.4f, h * 0.5f, GlassInk.Data);
            g.Triangle(mid, y + h * 0.14f, mid - 1.8f, y + h * 0.32f, mid + 1.8f, y + h * 0.32f, GlassInk.Data);
        }
        g.Fill(rest, GlassInk.Card);
        GlassRect list = rest.Inset(GlassRules.Pad);
        GlassParts.Row(g, list.Row(0, 3, 0f), GunHurt ? new GlassRow { Label = "30 MM", Text = "JAMMED", Level = GlassLevel.Warning, Bar = -1f }
            : Rounds < 0 ? new GlassRow { Label = "30 MM", Text = "NONE", Bar = -1f }
            : new GlassRow { Label = "30 MM", Value = Rounds, Level = Rounds < 60 ? GlassLevel.Caution : GlassLevel.None, Bar = System.Math.Min(1f, Rounds / 420f) });
        GlassParts.Row(g, list.Row(1, 3, 0f), Pylons < 0 ? new GlassRow { Label = "PYLONS", Text = "CLEAN", Bar = -1f } : new GlassRow { Label = "PYLONS", Value = Pylons, Bar = -1f });
        GlassParts.Row(g, list.Row(2, 3, 0f), new GlassRow { Label = "LIDS", Text = Lids > 0.95f ? "OPEN" : Lids > 0.05f ? "MOVING" : "SHUT", Level = Lids > 0.05f ? GlassLevel.Caution : GlassLevel.Normal, Bar = -1f });
    }
}

/// <summary>How well it hides on the way in and out: size on a radar, its own transmissions, the laser against missiles, the ground below.</summary>
internal sealed class Rh68HidePage : GlassPage
{
    public override string Code => "HIDE";
    public override string Title => "HIDE";

    public float RadarSize, Jammer, Heat;
    public string Emission = "PASSIVE", JammerState = "READY";
    public GlassLevel JammerLevel;
    public int Broken, Drones = -1;
    public bool Silent, Nap;

    public override void Sample(int state)
    {
        RadarSize = state == 0 ? 0.021f : 0.046f; Jammer = state == 0 ? 1f : 0.35f; Heat = state == 0 ? 0.42f : 0.96f; Silent = state == 0; Nap = state != 2;
        Emission = state == 0 ? "SILENT" : state == 1 ? "TRANSMITTING" : "PASSIVE"; JammerState = state == 0 ? "READY" : state == 1 ? "FIRING" : "COOLING";
        JammerLevel = state == 0 ? GlassLevel.Normal : state == 1 ? GlassLevel.Warning : GlassLevel.Caution; Broken = state == 0 ? 0 : 12; Drones = state == 0 ? -1 : 2;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect top = a.Top(a.H * 0.42f), low = a.AfterTop(a.H * 0.42f);
        // Height over the ground on a scale that ends at 150 m, where a radar behind the hills begins to see the aircraft
        g.Fill(top, GlassInk.Card);
        g.Text(top.X + GlassRules.Pad, top.Y + 5f, "OVER GROUND", GlassRules.Small, GlassInk.Label);
        float seen = System.Math.Min(1f, System.Math.Max(0f, d.Height / 150f)), x0 = top.X + GlassRules.Pad, w = top.W - 2f * GlassRules.Pad, y1 = top.Bottom - 4f, y0 = top.Y + 14f;
        g.Dashed(x0, y0, x0 + w * 0.62f, y0, GlassInk.Caution, GlassRules.Thin);
        g.Text(top.Right - GlassRules.Pad, top.Y + 5f, "SEEN ABOVE THE LINE", GlassRules.Small, GlassInk.Caution, GlassAlign.Right, w * 0.55f);
        float[] ground = Ground;
        for (int i = 0; i + 1 < ground.Length; i++)
        {
            float u = w * 0.62f / (ground.Length - 1), h = (y1 - y0) * 0.45f;
            g.Quad(x0 + i * u, y1, x0 + i * u, y1 - ground[i] * h, x0 + (i + 1) * u, y1 - ground[i + 1] * h, x0 + (i + 1) * u, y1, GlassInk.Line);
        }
        float ay = y1 - (y1 - y0) * (0.2f + 0.8f * seen), ax = x0 + w * 0.2f;
        GlassInk height = seen >= 1f ? GlassInk.Caution : GlassInk.Accent;
        g.Triangle(ax + 5f, ay, ax - 3f, ay - 2.6f, ax - 3f, ay + 2.6f, height);
        g.Number(top.Right - GlassRules.Pad, top.Bottom - 11f, d.HeightShown, 0, GlassRules.Huge, seen >= 1f ? GlassInk.Caution : GlassInk.Data, GlassAlign.Right, false, 0, d.LengthUnit, w * 0.36f);

        g.Fill(low, GlassInk.Card);
        GlassRect list = low.Inset(GlassRules.Pad), l = list.Column(0, 2, 6f), r = list.Column(1, 2, 6f);
        GlassParts.Row(g, l.Row(0, 4, 0f), new GlassRow { Label = "RADAR", Text = Emission, Level = Silent ? GlassLevel.Normal : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, l.Row(1, 4, 0f), new GlassRow { Label = "SIZE", Value = RadarSize, Unit = "M2", Decimals = 3, Level = RadarSize > 0.04f ? GlassLevel.Caution : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, l.Row(2, 4, 0f), new GlassRow { Label = "HEAT", Value = Heat * 100f, Unit = "%", Level = Heat > 0.9f ? GlassLevel.Caution : GlassLevel.None, Bar = Heat });
        GlassParts.Row(g, l.Row(3, 4, 0f), new GlassRow { Label = "LIGHTS", Text = Silent ? "OUT" : "ON", Level = Silent ? GlassLevel.Normal : GlassLevel.None, Bar = -1f });
        GlassParts.Row(g, r.Row(0, 4, 0f), new GlassRow { Label = "LASER", Text = JammerState, Level = JammerLevel, Bar = Jammer });
        GlassParts.Row(g, r.Row(1, 4, 0f), new GlassRow { Label = "BROKEN", Value = Broken, Bar = -1f });
        GlassParts.Row(g, r.Row(2, 4, 0f), new GlassRow { Label = "TERRAIN", Text = Nap ? "FOLLOW" : "OFF", Level = Nap ? GlassLevel.Normal : GlassLevel.None, Bar = -1f });
        if (Drones >= 0) GlassParts.Row(g, r.Row(3, 4, 0f), new GlassRow { Label = "DRONES", Value = Drones, Bar = -1f });
        else GlassParts.Row(g, r.Row(3, 4, 0f), new GlassRow { Label = "DRONES", Text = "NO LINK", Bar = -1f });
    }

    private static readonly float[] Ground = { 0.35f, 0.5f, 0.42f, 0.7f, 0.95f, 0.6f, 0.4f, 0.55f, 0.8f, 0.5f, 0.3f };
}
