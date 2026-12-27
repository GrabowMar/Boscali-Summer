using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the CH-56: its outline, its self-test, what each screen shows.</summary>
internal static class Ch56Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_CH56Condor", "CH-56", "CONDOR", 0xC9B690, Outline(),
        new[]
        {
            "BUS|TWO GENERATORS",
            "CONTROLS|BOTH ROTOR HEADS",
            "ENGINES|TWO TURBINES",
            "GEARBOX|SYNCHRONISING SHAFT",
            "LEGS|FOUR KNEELING JACKS",
            "LOCKS|FOUR TWISTLOCKS",
            "HOIST|LINE AND LOAD CELL",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("PilotPFD", 31.6f, 23.6f, 92f, "FLT", "STO"),
            new CockpitGlassScreen("Tacscreen", 31.6f, 23.6f, 90f),
            new CockpitGlassScreen("CenterSysDisplay", 27f, 20.6f, 103f, "ENG", "SYS"),
            new CockpitGlassScreen("NavDisplay", 31.6f, 23.6f, 130f, "LOAD", "SYS"),
            new CockpitGlassScreen("CopilotDisplay", 31.6f, 23.6f, 92f, "FLT", "ENG", "STO") { Chair = true },
            new CockpitGlassScreen("CraneDisplay", 31.4f, 22.1f, 102f, "LOAD", "SYS") { Chair = true },
            new CockpitGlassScreen("CduLeft", 15f, 9.6f, 92f, "STO", "SYS"),
            new CockpitGlassScreen("CduRight", 15f, 9.6f, 103f, "LOAD", "ENG"),
        },
        () => new GlassPage[] { new Ch56LoadPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 17.60f, length: 29.97f,
        top: "-15 997 -29 988 -35 960 -36 708 -56 691 -56 664 -75 643 -95 439 -124 428 -501 432 -569 416 -585 403 -577 385 -548 380 -203 379 -175 347 -95 344 -69 329 -69 279 -87 259 -85 244 -69 227 -69 144 -81 132 -155 108 -181 108 -191 75 -185 8 -107 0 -71 -25 -71 -108 -87 -129 -80 -200 -128 -228 -141 -291 -185 -311 -191 -372 -548 -379 -577 -384 -585 -401 -568 -416 -503 -431 -167 -428 -157 -439 -165 -472 -161 -539 -145 -543 -55 -525 -37 -531 -35 -959 -29 -988 -15 -997 3 -981 17 -917 13 -555 29 -528 157 -541 167 -521 164 -461 180 -449 540 -448 577 -443 585 -433 581 -419 568 -411 496 -395 176 -395 172 -380 192 -337 188 -316 172 -299 141 -291 127 -225 80 -200 87 -128 71 -108 69 -29 79 -15 107 0 185 8 189 99 181 108 155 108 71 141 69 227 85 244 87 259 69 279 69 329 95 344 176 348 193 392 208 401 496 396 567 411 587 425 579 443 541 449 95 448 87 505 92 545 72 621 75 644 57 661 52 681 13 701 17 917 3 981 -15 997;-68 136 -69 -107;-77 -195 -45 -212 -31 -201 -28 303 -55 340;55 336 33 312 37 -203 52 -213 80 -191;68 -7 69 227;-4 -488 -27 -505;13 -521 -4 -488;15 171 -3 155 -17 91 -13 -304 4 -337 27 -320 36 -263;-36 564 -27 507 -4 489 13 523;107 -400 76 -413 89 -439 153 -449;-127 -427 -75 -413 -88 -388 -149 -377;-147 379 -88 389 -75 415 -124 428;75 415 107 401;89 440 75 415;-19 -268 -35 -253 -55 -260 -48 -397 -23 -393 0 -356 24 -393 53 -387 65 -217;57 -435 27 -429 1 -467 -20 -436 -49 -432 -45 -489;3 -488 33 -508 57 -435",
        side: "-1000 211 -872 212 -455 185 -447 164 -495 141 -519 79 -539 60 -535 36 -556 13 -547 -49 -529 -79 -493 -79 -467 -64 -431 -65 -383 -79 -369 -99 -329 -120 -312 -119 -288 -97 -179 -107 -155 -119 -109 -107 224 -107 247 -116 329 -107 345 -119 365 -199 385 -211 443 -209 472 -200 499 -211 556 -204 576 -209 615 -197 641 -213 693 -175 680 -151 629 -128 591 -69 563 -44 523 -47 497 -39 475 -12 484 7 892 -11 1000 -25 915 -9 507 15 415 40 301 27 -91 52 -172 45 -23 44 -13 33 -19 0 -123 -5 -147 7 -184 -4 -213 1 -236 29 -285 41 -333 137 -363 159 -359 179 -303 185 173 160 79 173 -316 189 -412 213 -500 199 -900 216 -1000 211;-212 -37 -208 -103;336 -96 337 -39 312 -27 -197 -27 -212 -37",
        front: "1000 313 864 329 161 331 69 344 45 368 -21 365 -55 344 -133 339 -147 331 -875 333 -960 325 -1000 313 -853 325 -147 324 -105 312 -87 317 -64 307 -48 272 -59 235 -72 63 -84 48 -187 64 -235 35 -269 36 -277 44 -295 35 -847 35 -1000 16 -876 31 -291 23 -281 12 -277 -88 -285 -105 -309 -111 -324 -129 -321 -220 -276 -223 -264 -184 -235 -159 -167 -156 -152 -171 -155 -272 -147 -336 -100 -356 -25 -357 -1 -368 25 -357 87 -359 151 -329 152 -171 167 -156 240 -161 263 -183 280 -225 324 -217 324 -129 309 -111 288 -107 277 -88 281 16 291 27 856 29 1000 23 883 39 296 33 277 44 268 35 235 33 187 64 84 48 72 63 59 236 39 273 51 303 87 317 105 312 145 323 859 327 1000 313");
}

internal enum Ch56HookState : byte { Stowed, Moving, Lowered, Loaded }

/// <summary>What hangs under the spine and how it is held: the container with its locks, or the hook with its line and load.</summary>
internal sealed class Ch56LoadPage : GlassPage
{
    public override string Code => "LOAD";
    public override string Title => "LOAD";

    public Ch56PodKind Kind;
    /// <summary>0 open to 1 closed; 0 shut to 1 open; 0 standing to 1 kneeling; 0 straight to 1 swung aft.</summary>
    public float Locks, Ramp, Kneel, Tuck;
    /// <summary>All of the aircraft, kilograms.</summary>
    public float Gross;

    public Ch56HookState Hook;
    /// <summary>Metres of line and how far its end is under the aircraft; kilograms on it; degrees off the vertical, and forward in the side view.</summary>
    public float Line, Drop, Weight, Sway, Trail;
    public string LoadName;
    public float LoadLong, LoadHigh;

    public int Aboard, Drones;
    public float FuelShare, SupplyShare;
    public bool Serving, GunHeld, Radome, Radar;

    // Where things sit in the side view of the outline: metres forward of its middle and above its middle line.
    private const float Half = 14.985f, LockHigh = -1.72f, PodAt = 0.85f, PodHalf = 3.75f, PodHigh = 2.35f, Wheel = 0.5f;

    private readonly GlassRow[] rows = new GlassRow[GlassData.MaxRows];
    private int count;

    public override void Sample() => Sample(0);

    public override void Sample(int state)
    {
        Kind = state == 1 ? Ch56PodKind.Bare : state == 2 ? Ch56PodKind.EwDrone : Ch56PodKind.Cargo;
        Locks = 1f; Ramp = state == 0 ? 0.6f : 0f; Kneel = 0f; Tuck = state == 0 ? 0f : 1f; Gross = state == 1 ? 26900f : 19840f;
        Hook = Ch56HookState.Loaded; Line = 14.6f; Drop = 13.7f; Weight = 10940f; Sway = 24f; Trail = -21f; LoadName = "CONTAINER"; LoadLong = 6.1f; LoadHigh = 2.6f;
        Aboard = 2; Drones = 12; FuelShare = 0.64f; SupplyShare = 0.38f; Serving = true; GunHeld = false; Radome = true; Radar = true;
    }

    internal static string PodName(Ch56PodKind kind) => kind switch
    {
        Ch56PodKind.Cargo => "CARGO HOLD",
        Ch56PodKind.Assault => "ASSAULT POD",
        Ch56PodKind.Farp => "TANKER POD",
        Ch56PodKind.Gunship => "GUNSHIP POD",
        Ch56PodKind.EwDrone => "DRONE HIVE",
        _ => "CRANE HOOK",
    };

    internal string LocksWord => Locks >= 0.99f ? "4 LOCKED" : Locks <= 0.01f ? "OPEN" : "MOVING";
    internal GlassLevel LocksLevel => Locks >= 0.99f ? GlassLevel.Normal : GlassLevel.Caution;

    internal string LegsWord => Tuck > 0.01f ? (Tuck >= 0.99f ? "SWUNG AFT" : "MOVING") : Kneel <= 0.01f ? "STANDING" : Kneel >= 0.99f ? "KNEELING" : "MOVING";
    internal GlassLevel LegsLevel => (Tuck > 0.01f && Tuck < 0.99f) || (Kneel > 0.01f && Kneel < 0.99f) ? GlassLevel.Caution : GlassLevel.None;

    internal string RampWord => Ramp <= 0.01f ? "SHUT" : Ramp >= 0.99f ? "OPEN" : "MOVING";
    internal GlassLevel RampLevel => Ramp <= 0.01f ? GlassLevel.None : GlassLevel.Caution;

    internal static GlassLevel SwayLevel(float degrees) => degrees > 30f ? GlassLevel.Warning : degrees > 18f ? GlassLevel.Caution : GlassLevel.None;

    internal static GlassLevel MassLevel(float kilograms, float limit) =>
        kilograms > limit ? GlassLevel.Warning : kilograms > limit * 0.95f ? GlassLevel.Caution : GlassLevel.None;

    private string HookWord => Hook switch
    {
        Ch56HookState.Stowed => "STOWED",
        Ch56HookState.Lowered => "LOWERED",
        Ch56HookState.Loaded => "LOADED",
        _ => "MOVING",
    };

    private void Say(string label, string text, GlassLevel level = GlassLevel.None)
    {
        if (count < rows.Length) rows[count++] = new GlassRow { Label = label, Text = text, Level = level, Bar = -1f };
    }

    private void Say(string label, float value, string unit, int decimals = 0, GlassLevel level = GlassLevel.None, float bar = -1f)
    {
        if (count < rows.Length) rows[count++] = new GlassRow { Label = label, Value = value, Unit = unit, Decimals = decimals, Level = level, Bar = bar };
    }

    private void Fill(GlassData d)
    {
        count = 0;
        float feet = d.Imperial ? 3.28084f : 1f;
        int fine = d.Imperial ? 0 : 1;
        if (Kind == Ch56PodKind.Bare)
        {
            Say("HOOK", HookWord, Hook == Ch56HookState.Loaded ? GlassLevel.Normal : Hook == Ch56HookState.Moving ? GlassLevel.Caution : GlassLevel.None);
            if (Hook == Ch56HookState.Loaded)
            {
                Say("WEIGHT", Weight, "KG", 0, MassLevel(Weight, Ch56Domain.MaxPayloadKg), Weight / Ch56Domain.MaxPayloadKg);
                Say("SWAY", Sway, "DEG", 0, SwayLevel(Sway));
            }
            if (Hook != Ch56HookState.Stowed)
            {
                Say("LINE OUT", Line * feet, d.LengthUnit, fine);
                float under = Hook == Ch56HookState.Loaded ? LoadHigh : 0f;
                Say(under > 0f ? "LOAD HEIGHT" : "HOOK HEIGHT", Math.Max(0f, d.Height - Drop - under) * feet, d.LengthUnit, fine);
            }
        }
        else
        {
            Say("LOCKS", LocksWord, LocksLevel);
            switch (Kind)
            {
                case Ch56PodKind.Cargo:
                    Say("RAMP", RampWord, RampLevel);
                    Say("ABOARD", Aboard, null);
                    break;
                case Ch56PodKind.Assault:
                    Say("DOORS", RampWord, RampLevel);
                    break;
                case Ch56PodKind.Farp:
                    Say("SERVICE", Serving ? "ON" : "OFF", Serving ? GlassLevel.Normal : GlassLevel.None);
                    Say("FUEL TO GIVE", FuelShare * 100f, "%", 0, FuelShare < 0.1f ? GlassLevel.Caution : GlassLevel.None, FuelShare);
                    Say("SUPPLIES", SupplyShare * 100f, "%", 0, SupplyShare < 0.1f ? GlassLevel.Caution : GlassLevel.None, SupplyShare);
                    break;
                case Ch56PodKind.Gunship:
                    Say("GUN", GunHeld ? "HELD CLEAR" : "FREE", GunHeld ? GlassLevel.Caution : GlassLevel.Normal);
                    break;
                case Ch56PodKind.EwDrone:
                    Say("RADOME", Radome ? "LOWERED" : "STOWED");
                    Say("RADAR", Radar ? "ON" : "OFF", Radar ? GlassLevel.Normal : GlassLevel.None);
                    Say("DRONES", Drones, null, 0, Drones == 0 ? GlassLevel.Caution : GlassLevel.None, Drones / (float)Ch56EwHiveMath.DroneTubeCount);
                    break;
            }
        }
        Say("LEGS", LegsWord, LegsLevel);
        if (d.Height < 100f && Kind != Ch56PodKind.Bare) Say("CLEARANCE", d.Height * feet, d.LengthUnit, fine);
        Say("GROSS", Gross, "KG", 0, MassLevel(Gross, Ch56Domain.MtowKg), Gross / Ch56Domain.MtowKg);
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        Fill(d);
        if (a.W < 105f) { List(g, a); return; }
        float half = (g.Full ? 0.56f : 0.47f) * a.W;
        string name = Kind == Ch56PodKind.Bare && Hook == Ch56HookState.Loaded && !string.IsNullOrEmpty(LoadName) ? LoadName : PodName(Kind);
        Picture(g, d, GlassParts.Card(g, a.Left(half), name));
        List(g, a.AfterLeft(half));
    }

    private void List(GlassPainter g, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        GlassRect list = new GlassRect(r.X + GlassRules.Pad, r.Y + 1.6f, r.W - 2f * GlassRules.Pad, r.H - 3.2f);
        int fit = Math.Min(count, Math.Max(1, (int)(list.H / 8.6f)));
        float high = Math.Min(15f, list.H / fit);
        for (int i = 0; i < fit; i++) GlassParts.Row(g, new GlassRect(list.X, list.Y + i * high, list.W, high), rows[i]);
    }

    private void Picture(GlassPainter g, GlassData d, GlassRect p)
    {
        // The fuselage fills the width, the blades run out of the picture. With a line out the aircraft moves up to leave room for it.
        bool line = Kind == Ch56PodKind.Bare && Hook != Ch56HookState.Stowed;
        const float roof = 3.3f, ground0 = LockHigh - Ch56GearMath.SpineNormalM;
        float unit = Math.Min(p.W / 20.5f, p.H / (line ? 11f : roof - ground0 + 0.4f));
        float cx = p.MidX, top = line ? p.Y + roof * unit : p.MidY + (roof + ground0) * 0.5f * unit;
        float bay = top - LockHigh * unit, room = p.Bottom - bay;
        g.Clip(p);

        // What hangs on the line is drawn to scale as long as there is room for it.
        float below = line ? Line + (Hook == Ch56HookState.Loaded ? LoadHigh : 0.6f) : 0f;
        float scale = below * unit > room - 2f ? (room - 2f) / below : unit;
        float ground = bay + d.Height * scale;
        if (ground < p.Bottom - 0.5f) g.Line(p.X, ground, p.Right, ground, GlassInk.Line, GlassRules.Bold);

        Leg(g, cx + 5.8f * unit, bay + 0.2f * unit, Ch56GearMath.FrontLegM, unit);
        Leg(g, cx - 5.0f * unit, bay, Ch56GearMath.RearLegM, unit);
        CockpitOutline.Draw(g, d.Spec.Outline.Side, cx, top, Half * unit, GlassInk.Label, GlassRules.Thin);

        float x = cx + PodAt * unit;
        if (Kind != Ch56PodKind.Bare)
        {
            float x0 = x - PodHalf * unit, wide = 2f * PodHalf * unit, high = PodHigh * unit;
            g.Fill(x0, bay, wide, high, GlassInk.Accent, 0.22f);
            g.Box(x0, bay, wide, high, GlassInk.Data, GlassRules.Thin);
            if (Ramp > 0.01f)
            {
                double turn = Ramp * 102.0 * Math.PI / 180.0;
                g.Line(x0, bay + high, x0 - (float)Math.Sin(turn) * high, bay + high - (float)Math.Cos(turn) * high, GlassInk.Caution, GlassRules.Line);
            }
            GlassInk held = GlassRules.Ink(LocksLevel);
            float lockAt = 2.95f * unit, size = Math.Max(2.2f, 0.7f * unit);
            for (int side = -1; side <= 1; side += 2) g.Fill(x + side * lockAt - size * 0.5f, bay - size * 0.5f, size, size, held);
        }
        else if (line)
        {
            double off = Trail * Math.PI / 180.0;
            float ex = x + (float)Math.Sin(off) * Line * scale, ey = bay + (float)Math.Cos(off) * Line * scale;
            GlassInk ink = GlassRules.Ink(SwayLevel(Sway));
            g.Line(x, bay, ex, ey, ink, GlassRules.Line);
            if (Hook == Ch56HookState.Loaded)
            {
                float wide = Math.Max(4f, LoadLong * scale), high = Math.Max(2.4f, LoadHigh * scale);
                g.Fill(ex - wide * 0.5f, ey, wide, high, GlassInk.Accent, 0.22f);
                g.Box(ex - wide * 0.5f, ey, wide, high, GlassInk.Data, GlassRules.Thin);
            }
            g.Dot(ex, ey, 1.2f, ink);
        }
        g.NoClip();
    }

    private void Leg(GlassPainter g, float x, float y, float length, float unit)
    {
        double swing = (Ch56GearMath.KneelSwingDeg(Kneel, length) + Tuck * Ch56GearMath.TuckSwingAftDeg) * Math.PI / 180.0;
        float ax = x - (float)Math.Sin(swing) * length * unit, ay = y + (float)Math.Cos(swing) * length * unit;
        g.Line(x, y, ax, ay, GlassInk.Data, GlassRules.Line);
        g.Ring(ax, ay, Wheel * unit, GlassInk.Data, GlassRules.Line);
    }
}
