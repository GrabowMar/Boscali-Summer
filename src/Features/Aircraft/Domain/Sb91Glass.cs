using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Live CockpitGlass display layout, 3-view Needletail outline, and CARRIER DECK page for the SB-91 Needletail.</summary>
internal static class Sb91Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_SB91Needletail", "SB-91", "NEEDLETAIL", 0xE2705F, Outline(),
        new[]
        {
            "BUS|TWO AUX UNITS",
            "CONTROLS|SWING WINGS",
            "ENGINES|FOUR PODS, LIDS",
            "FUEL|FIVE TANKS",
            "ARMS|ARMS AND HOODS",
            "DOORS|36 FINGERS",
            "LINES|TWO STERN REELS",
            "AIRFRAME|STRAIN, LASERS",
        },
        new[]
        {
            new CockpitGlassScreen("Screen_Map", 42f, 29.5f, 98f),
            new CockpitGlassScreen("Screen_Flight", 42f, 29.5f, 98f, "FLT", "DECK"),
            new CockpitGlassScreen("Screen_Engines", 42f, 29.5f, 98f, "ENG", "SYS", "STO") { Chair = true },
            new CockpitGlassScreen("Screen_Deck", 42f, 29.5f, 98f, "DECK", "SYS") { Chair = true },
            new CockpitGlassScreen("Screen_Side_L", 29f, 20f, 96f, "STO", "SYS"),
            new CockpitGlassScreen("Screen_Side_R", 29f, 20f, 96f, "SYS", "ENG") { Chair = true },
            new CockpitGlassScreen("Chief_Screen_L", 42f, 29f, 92f, "DECK", "FLT") { Chair = true },
            new CockpitGlassScreen("Chief_Screen_R", 42f, 29f, 92f, "DECK", "SYS") { Chair = true },
            new CockpitGlassScreen("Gondola_Screen_L", 27f, 20f, 88f, "DECK", "FLT") { Chair = true },
            new CockpitGlassScreen("Gondola_Screen_R", 27f, 20f, 88f, "DECK", "SYS") { Chair = true },
        },
        () => new GlassPage[] { new Sb91DeckPage() });

    // Derived directly from sb91_spec.json (75.0 m span x 70.4 m length, twin booms, V-fins, dorsal pods, island, gondola, two belly bays; 121/76/72 = 269 segs).
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 75.00f, length: 70.40f,
        top: "-1 939 -8 912 -36 805 -51 736 -65 659 -77 565 -101 459 -133 352 -159 219 -188 85 -230 -16 -239 -101 -201 -208 -181 -352 -185 -533 -186 -693 -163 -819 -148 -872 148 -872 163 -819 186 -693 185 -533 181 -352 201 -208 239 -101 230 -16 188 85 159 219 133 352 101 459 77 565 65 659 51 736 36 805 8 912 1 939 -1 939;211 0 1000 -212 1000 -284 211 -213;-211 0 -1000 -212 -1000 -284 -211 -213;188 -5 206 -101 208 -336 204 -496 203 -688 196 -885 189 -939 188 -939 182 -885 171 -688 162 -496 157 -336 159 -101 184 -5 188 -5;-188 -5 -206 -101 -208 -336 -204 -496 -203 -688 -196 -885 -189 -939 -188 -939 -182 -885 -171 -688 -162 -496 -157 -336 -159 -101 -184 -5 -188 -5;185 -544 330 -767 330 -876 185 -827 185 -544;-185 -544 -330 -767 -330 -876 -185 -827 -185 -544;169 -85 174 -197 166 -395 158 -475 41 -475 37 -395 34 -197 39 -85 169 -85;-169 -85 -174 -197 -166 -395 -158 -475 -41 -475 -37 -395 -34 -197 -39 -85 -169 -85;39 795 81 761 81 747 39 748;-39 795 -81 761 -81 747 -39 748;-141 -872 141 -872 141 -925 -141 -925 -141 -872;-5 213 5 213 5 75 -5 75 -5 213;-85 512 85 512 85 69 -85 69 -85 512;-85 -13 85 -13 85 -456 -85 -456 -85 -13;0 737 -39 683 -32 608 32 608 39 683 0 737",
        side: "939 -55 912 -49 805 -32 736 -17 659 12 565 39 459 76 352 88 219 89 85 89 -16 89 -101 89 -208 85 -352 67 -533 41 -693 25 -819 23 -872 23 -872 -6 -819 -23 -693 -55 -533 -75 -352 -80 -208 -80 -101 -80 -16 -80 85 -80 219 -80 352 -80 459 -80 565 -80 659 -80 736 -80 805 -76 912 -61 939 -56 939 -55;-85 97 -197 101 -395 91 -475 83 -475 26 -395 24 -197 22 -85 41 -85 97;-5 -21 -101 -17 -336 -14 -496 7 -688 22 -885 18 -939 13 -939 12 -885 4 -688 -10 -496 -38 -336 -73 -101 -70 -5 -25 -5 -21;-544 8 -767 157 -876 157 -827 8 -544 8;213 88 192 125 85 125 75 88;615 -80 593 -110 535 -110 519 -80;0 11 -213 1 -213 -11 0 -15 0 11;737 -19 656 13 603 16 603 -13 737 -19",
        front: "0 89 34 35 146 24 243 14 243 -18 187 -30 154 -65 139 -80 0 -80 -139 -80 -154 -65 -187 -30 -243 -18 -243 14 -146 24 -34 35 0 89;211 10 1000 -13 1000 -19 211 -14;-211 10 -1000 -13 -1000 -19 -211 -14;174 61 161 84 126 99 82 99 47 84 34 61 47 38 82 24 126 24 161 38 174 61;-174 61 -161 84 -126 99 -82 99 -47 84 -34 61 -47 38 -82 24 -126 24 -161 38 -174 61;208 -45 200 -24 182 -15 164 -24 157 -45 164 -66 182 -75 200 -66 208 -45;-208 -45 -200 -24 -182 -15 -164 -24 -157 -45 -164 -66 -182 -75 -200 -66 -208 -45;185 8 330 157 323 157 176 8;-185 8 -330 157 -323 157 -176 8;-7 88 -5 125 5 125 7 88;-25 -80 -18 -110 18 -110 25 -80;39 -50 81 -61;-39 -50 -81 -61");
}

/// <summary>
/// Carrier Deck page for the SB-91 Needletail: 3 m belly catch alignment box,
/// four berth states (FWD/AFT fighters + L/R stern drones), arm/reel extension,
/// sweep lock, inner-engine sleep, and point-defense laser status. Zero per-draw GC allocations.
/// </summary>
internal sealed class Sb91DeckPage : GlassPage
{
    private static readonly string[] BerthNames = { "FWD", "AFT", "DRN L", "DRN R" };

    public override string Code => "DECK";
    public override string Title => "CARRIER DECK";

    public readonly Sb91BerthState[] BerthStates = new Sb91BerthState[Sb91Domain.TotalBerthCount];
    public readonly float[] BerthFuel = new float[Sb91Domain.TotalBerthCount];
    public readonly float[] BerthReadyS = new float[Sb91Domain.TotalBerthCount];

    public float SweepDeg = Sb91Domain.WingSweepMinDeg;
    public float SpeedMs = 150f;
    public bool CatchSpeedOk = true;
    public float ArmF, ArmA, ReelL, ReelR, HoodF, HoodA;
    public bool Sleeping;
    public string LaserLabel = "LASER RDY";
    public float LaserCharge = 1f;
    public bool HasIncoming;
    public float IncomingX, IncomingY, IncomingZ; // metres relative to catch box centre

    public override void Sample(int state)
    {
        if (state == 0)
        {
            BerthStates[0] = Sb91BerthState.Ready;
            BerthStates[1] = Sb91BerthState.Ready;
            BerthStates[2] = Sb91BerthState.Ready;
            BerthStates[3] = Sb91BerthState.Ready;
            for (int i = 0; i < 4; i++) { BerthFuel[i] = 1f; BerthReadyS[i] = 0f; }
            SweepDeg = 15f; SpeedMs = 152f; CatchSpeedOk = true;
            ArmF = 0f; ArmA = 0f; ReelL = 0f; ReelR = 0f; HoodF = 0f; HoodA = 0f;
            Sleeping = true; LaserLabel = "LASER RDY"; LaserCharge = 1f;
            HasIncoming = false; IncomingX = IncomingY = IncomingZ = 0f;
        }
        else if (state == 1)
        {
            BerthStates[0] = Sb91BerthState.Recovering;
            BerthStates[1] = Sb91BerthState.Servicing;
            BerthStates[2] = Sb91BerthState.Airborne;
            BerthStates[3] = Sb91BerthState.Launching;
            BerthFuel[0] = 0.28f; BerthFuel[1] = 0.64f; BerthFuel[2] = 0.45f; BerthFuel[3] = 1f;
            BerthReadyS[0] = 0f; BerthReadyS[1] = 42f; BerthReadyS[2] = 0f; BerthReadyS[3] = 0f;
            SweepDeg = 25f; SpeedMs = 118f; CatchSpeedOk = false;
            ArmF = 1f; ArmA = 0f; ReelL = 0f; ReelR = 0.85f; HoodF = 0f; HoodA = 0f;
            Sleeping = false; LaserLabel = "LASER COOL"; LaserCharge = 0.18f;
            HasIncoming = true; IncomingX = 1.4f; IncomingY = -0.9f; IncomingZ = -1.8f;
        }
        else
        {
            BerthStates[0] = Sb91BerthState.Boarding;
            BerthStates[1] = Sb91BerthState.Recovering;
            BerthStates[2] = Sb91BerthState.Recovering;
            BerthStates[3] = Sb91BerthState.Servicing;
            for (int i = 0; i < 4; i++) { BerthFuel[i] = 0.92f; BerthReadyS[i] = 89f; }
            SweepDeg = 62.5f; SpeedMs = 398f; CatchSpeedOk = false;
            ArmF = 0.6f; ArmA = 1f; ReelL = 1f; ReelR = 0.5f; HoodF = 1f; HoodA = 0f;
            Sleeping = false; LaserLabel = "LASER ENG"; LaserCharge = 0.72f;
            HasIncoming = true; IncomingX = -2.8f; IncomingY = 2.4f; IncomingZ = 2.6f;
        }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        if (a.W > a.H * 1.15f)
        {
            float leftW = a.W * 0.45f;
            GlassRect left = a.Left(leftW);
            GlassRect right = a.AfterLeft(leftW);
            DrawCatchBox(g, left);
            float splitH = right.H * 0.54f;
            DrawBerths(g, right.Top(splitH));
            DrawCarrierStats(g, right.AfterTop(splitH));
            return;
        }

        float upperH = a.H * 0.46f;
        GlassRect upper = a.Top(upperH);
        GlassRect lower = a.AfterTop(upperH);
        DrawCatchBox(g, upper.Left(upper.W * 0.48f));
        DrawCarrierStats(g, upper.AfterLeft(upper.W * 0.48f));
        DrawBerths(g, lower);
    }

    private void DrawCatchBox(GlassPainter g, GlassRect r)
    {
        GlassRect body = GlassParts.Card(g, r, "CATCH BOX 3M");
        float side = Math.Min(body.W, body.H - 10f);
        if (side < 14f) return;

        float cx = body.MidX;
        float cy = body.Y + side * 0.5f;
        float half = side * 0.44f;

        // Outer 6 m approach ring and inner 3 m lock box.
        g.Box(cx - half, cy - half, half * 2f, half * 2f, GlassInk.Line, GlassRules.Thin);
        float inner = half * 0.5f;
        bool inBox = HasIncoming &&
                     Math.Abs(IncomingX) <= Sb91Domain.CatchBoxHalfM &&
                     Math.Abs(IncomingZ) <= Sb91Domain.CatchBoxHalfM &&
                     Math.Abs(IncomingY) <= Sb91Domain.CatchBoxHalfM;
        GlassInk boxInk = !HasIncoming ? GlassInk.Label : inBox ? GlassInk.Normal : GlassInk.Caution;
        g.Box(cx - inner, cy - inner, inner * 2f, inner * 2f, boxInk, GlassRules.Line);
        g.Line(cx - half, cy, cx + half, cy, GlassInk.Line, GlassRules.Hair);
        g.Line(cx, cy - half, cx, cy + half, GlassInk.Line, GlassRules.Hair);

        // Arm hook marker at centre.
        g.Dot(cx, cy, Math.Max(1.6f, side * 0.045f), ArmF > 0.5f || ArmA > 0.5f ? GlassInk.Accent : GlassInk.Label);

        // Incoming fighter dot (clamped into outer 6 m square).
        if (HasIncoming)
        {
            float nx = Clamp(IncomingX / 6f, -1f, 1f);
            float nz = Clamp(IncomingZ / 6f, -1f, 1f);
            float fx = cx + nx * half;
            float fy = cy - nz * half;
            g.Dot(fx, fy, Math.Max(2.0f, side * 0.06f), inBox ? GlassInk.Normal : GlassInk.Caution);
        }

        // Bottom envelope readout: speed window & arm status.
        GlassRect foot = new GlassRect(body.X, body.Bottom - 8.5f, body.W, 8.5f);
        string status = !CatchSpeedOk ? "SPD OUT" : (ArmF > 0.5f || ArmA > 0.5f) ? "ARM DOWN" : "STOWED";
        GlassInk footInk = !CatchSpeedOk ? GlassInk.Caution : (ArmF > 0.5f || ArmA > 0.5f) ? GlassInk.Normal : GlassInk.Label;
        g.Text(foot.X, foot.MidY, status, GlassRules.Small, footInk, GlassAlign.Left, foot.W * 0.58f);
        g.Number(foot.Right, foot.MidY, SpeedMs, 0, GlassRules.Small, CatchSpeedOk ? GlassInk.Data : GlassInk.Caution, GlassAlign.Right, false, 0, null, foot.W * 0.40f);
    }

    private void DrawBerths(GlassPainter g, GlassRect r)
    {
        GlassRect body = GlassParts.Card(g, r, "BERTHS");
        for (int i = 0; i < Sb91Domain.TotalBerthCount; i++)
        {
            GlassRect row = body.Row(i, Sb91Domain.TotalBerthCount, 1.0f);
            Sb91BerthState st = BerthStates[i];
            GlassLevel lv = LevelFor(st);
            GlassInk ink = GlassRules.Ink(lv);
            string word = WordFor(st);

            g.Text(row.X, row.MidY, BerthNames[i], GlassRules.Small, GlassInk.Label, GlassAlign.Left, 18f);

            float textW = Math.Min(26f, row.W * 0.34f);
            float barX = row.X + 19f;
            float barW = row.W - 21f - textW;
            if (barW >= 10f)
            {
                float bh = Math.Min(3.4f, Math.Max(1.8f, row.H * 0.35f));
                GlassParts.Bar(g, new GlassRect(barX, row.MidY - bh * 0.5f, barW, bh), BerthFuel[i], GlassParts.FuelInk(BerthFuel[i]));
            }
            g.Text(row.Right, row.MidY, word, GlassRules.Small, ink, GlassAlign.Right, textW);
        }
    }

    private void DrawCarrierStats(GlassPainter g, GlassRect r)
    {
        g.Fill(r, GlassInk.Card);
        GlassRect list = r.Inset(GlassRules.Pad);
        bool opsOut = ArmF > 0.02f || ArmA > 0.02f || ReelL > 0.02f || ReelR > 0.02f;
        GlassParts.Row(g, list.Row(0, 4, 0f), new GlassRow
        {
            Label = "SWEEP",
            Value = SweepDeg,
            Unit = "\u00B0",
            Decimals = 1,
            Level = opsOut && SweepDeg > 24.5f ? GlassLevel.Caution : GlassLevel.None,
            Bar = (SweepDeg - Sb91Domain.WingSweepMinDeg) / Sb91Domain.WingSweepDeltaDeg,
        });
        GlassParts.Row(g, list.Row(1, 4, 0f), new GlassRow
        {
            Label = "REELS",
            Value = Math.Max(ReelL, ReelR) * Sb91Domain.SternLineLengthM,
            Unit = "M",
            Decimals = 0,
            Level = (ReelL > 0.05f || ReelR > 0.05f) ? GlassLevel.Caution : GlassLevel.None,
            Bar = Math.Max(ReelL, ReelR),
        });
        GlassParts.Row(g, list.Row(2, 4, 0f), new GlassRow
        {
            Label = "INNER",
            Text = Sleeping ? "ASLEEP" : "4 ENG",
            Level = Sleeping ? GlassLevel.Normal : GlassLevel.None,
            Bar = -1f,
        });
        GlassParts.Row(g, list.Row(3, 4, 0f), new GlassRow
        {
            Label = "LASER",
            Text = LaserLabel ?? "RDY",
            Level = LaserCharge < 0.25f ? GlassLevel.Caution : GlassLevel.Normal,
            Bar = LaserCharge,
        });
    }

    private static string WordFor(Sb91BerthState st) => st switch
    {
        Sb91BerthState.Ready => "RDY",
        Sb91BerthState.Servicing => "SVC",
        Sb91BerthState.Launching => "LNCH",
        Sb91BerthState.Airborne => "AWAY",
        Sb91BerthState.Recovering => "CATCH",
        Sb91BerthState.Stowing => "STOW",
        Sb91BerthState.Boarding => "BOARD",
        _ => "EMPTY",
    };

    private static GlassLevel LevelFor(Sb91BerthState st) => st switch
    {
        Sb91BerthState.Ready => GlassLevel.Normal,
        Sb91BerthState.Servicing or Sb91BerthState.Launching or Sb91BerthState.Recovering or Sb91BerthState.Stowing or Sb91BerthState.Boarding => GlassLevel.Caution,
        _ => GlassLevel.None,
    };

    private static float Clamp(float v, float lo, float hi) => v <= lo ? lo : v >= hi ? hi : v;
}
