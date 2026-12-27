using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The displays of the CB-43: its outline, its self-test, what each screen shows.</summary>
internal static class Cb43Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        "BS_CB43Petrel", "CB-43", "PETREL", 0x8FB8D8, Outline(),
        new[]
        {
            "BUS|FOUR GENERATORS",
            "CONTROLS|WING, TAIL, SPOILERS",
            "ENGINES|FOUR, WATER INJECTION",
            "FUEL|TANKS, HOSE REELS",
            "HOLD|TEN DOORS, RAMP, LOCKS",
            "STORES|RACKS AND RELEASES",
            "DEFENCE|LASER, JAMMER, FLARES",
            "AIRFRAME|STRAIN GAUGES",
        },
        new[]
        {
            new CockpitGlassScreen("Tacscreen", 30f, 23.1f, 101f),
            new CockpitGlassScreen("PfdDisplay_L", 30f, 23.1f, 102f, "FLT", "SYS"),
            new CockpitGlassScreen("SalvoDisplay", 30f, 23.1f, 120f, "BAY", "STO", "TNK"),
            new CockpitGlassScreen("PfdDisplay_R", 30f, 23.1f, 143f, "ENG", "SYS"),
            new CockpitGlassScreen("MFD_3", 30f, 23.1f, 101f, "BAY", "ENG"),       // the co-pilot's pair
            new CockpitGlassScreen("MFD_4", 30f, 23.1f, 102f, "FLT", "TNK"),
            new CockpitGlassScreen("WsoDisplay", 40f, 28.9f, 85f, "SYS"),          // defence, loadmaster, stores, tanker, behind the pilots
            new CockpitGlassScreen("Crew_1", 40f, 28.9f, 85f, "BAY"),
            new CockpitGlassScreen("Crew_2", 40f, 28.9f, 85f, "STO"),
            new CockpitGlassScreen("Crew_3", 40f, 28.9f, 85f, "TNK"),
        },
        () => new GlassPage[] { new Cb43BayPage(), new Cb43TankerPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 72.00f, length: 72.17f,
        top: "-3 1000 -20 987 -37 953 -48 952 -48 932 -56 931 -88 744 -97 739 -101 375 -115 361 -115 328 -268 168 -280 169 -280 184 -371 83 -635 -129 -684 -160 -721 -159 -721 -181 -955 -316 -991 -365 -997 -436 -917 -400 -895 -401 -891 -392 -872 -387 -851 -389 -848 -380 -819 -371 -807 -376 -804 -367 -763 -363 -760 -353 -605 -311 -600 -321 -593 -303 -525 -280 -508 -291 -504 -273 -425 -252 -420 -261 -415 -244 -375 -231 -268 -233 -263 -277 -216 -277 -211 -235 -188 -232 -179 -277 -121 -277 -100 -335 -87 -492 -47 -724 -137 -796 -291 -885 -319 -920 -319 -989 -305 -995 -304 -987 -281 -981 -268 -988 -260 -977 -229 -980 -227 -971 -204 -967 -191 -973 -184 -963 -153 -965 -149 -956 -9 -932 1 -1000 8 -933 29 -932 151 -956 153 -965 189 -964 191 -973 204 -967 227 -971 229 -980 265 -979 268 -988 269 -981 300 -985 305 -995 319 -989 319 -920 285 -880 137 -796 48 -724 87 -492 100 -335 121 -277 179 -277 184 -235 192 -231 211 -235 216 -277 263 -277 268 -233 361 -228 415 -244 420 -261 427 -252 504 -273 508 -291 515 -281 593 -303 600 -321 607 -311 759 -353 763 -363 804 -367 807 -376 845 -379 851 -389 872 -387 891 -392 895 -401 927 -403 937 -415 959 -415 997 -436 997 -388 971 -332 927 -293 723 -181 721 -159 685 -161 653 -143 351 103 280 184 280 169 268 168 115 328 115 361 101 375 99 632 80 807 48 952 37 955 16 992 -3 1000;-88 387 -67 353 -73 -224 -101 -228;-80 -537 -24 -539 -17 -485 16 -484 24 -539 80 -537;101 -228 73 -224 67 337 87 385;99 631 -97 632",
        side: "-1000 213 -893 197 -884 167 -889 155 -879 151 -877 119 -868 116 -861 95 -867 83 -856 79 -855 47 -845 44 -839 23 -844 11 -835 9 -827 -29 -829 -52 -891 -60 -891 -85 -760 -99 -547 -144 -341 -219 -63 -223 -61 -231 -49 -223 96 -223 104 -229 111 -221 348 -221 357 -231 363 -221 607 -221 609 -229 620 -221 892 -221 897 -212 971 -195 1000 -169 988 -148 908 -103 833 -44 679 -27 672 -16 664 -16 661 -27 481 -27 476 -17 465 -27 228 -27 181 -16 97 -16 16 -27 -20 -20 -27 -27 -239 -28 -253 -17 -256 -28 -489 -33 -544 7 -715 187 -713 199 -680 204 -671 213 -729 225 -995 228 -1000 213;-529 -35 -536 -148;-241 -209 -343 -180 111 -164 217 -191 209 -209;365 -209 585 -208;632 -219 632 -27;393 -63 364 -103 223 -125 -140 -112 -160 -124 -340 -121 -341 -95 -437 -91 -279 -68 -276 -52 -73 -37 268 -36 393 -63",
        front: "-1000 -89 -717 -87 -723 -115 -712 -123 -699 -113 -708 -88 -376 -91 -291 -115 -116 -116 -103 -124 -103 -164 -153 -171 -160 -192 -155 -216 -109 -223 -80 -212 -3 -223 0 -232 3 -223 80 -212 109 -223 153 -217 156 -173 103 -164 103 -124 116 -116 291 -115 376 -91 708 -88 699 -113 711 -123 723 -115 717 -87 1000 -93 963 -83 657 -65 656 -59 641 -65 359 -52 357 -43 343 -49 303 -40 88 -40 19 -25 11 200 320 231 29 220 3 227 -29 220 -320 231 -9 199 -17 -20 -59 -39 -301 -40 -356 -49 -357 -43 -360 -52 -641 -65 -656 -59 -657 -65 -1000 -89;-68 -47 -97 -105 -87 -204;79 -212 97 -189;99 -119 76 -55;-88 -116 -71 -65 -5 -35 55 -56 88 -117 4 -104 -88 -116");
}

/// <summary>The aircraft from the side with its two bomb bays, hold and ramp: what lies in them and what stands open.</summary>
internal sealed class Cb43BayPage : GlassPage
{
    public override string Code => "BAY";
    public override string Title => "BAYS AND HOLD";

    public Cb43Role Role;
    public string Name1, Name2, Name3;
    public int Count1, Count2, Count3;
    public bool Joined, Open1, Open2, Open3, Ramp, Held;
    public float Echo;

    public override void Sample()
    {
        Role = Cb43Role.Bomber;
        Name1 = "ALND-4"; Count1 = 8; Open1 = true;
        Name2 = "AGM-99"; Count2 = 8;
        Name3 = "PAB-250"; Count3 = 0;
        Echo = 4.5f;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect plan = a.Top(a.H * 0.5f), rest = a.AfterTop(a.H * 0.5f);
        g.Fill(plan, GlassInk.Card);
        // Nose to the right, as on the loading plan by the ramp.
        GlassRect hull = plan.Inset(GlassRules.Pad);
        float ramp = hull.W * 0.13f, nose = hull.W * 0.10f, body = hull.W - ramp - nose, top = hull.Y, bottom = hull.Bottom;
        g.Line(hull.X, top, hull.Right - nose, top, GlassInk.Accent, GlassRules.Line);
        g.Line(hull.Right - nose, top, hull.Right, hull.MidY, GlassInk.Accent, GlassRules.Line);
        g.Line(hull.Right, hull.MidY, hull.Right - nose, bottom, GlassInk.Accent, GlassRules.Line);
        g.Line(hull.X, top, hull.X, top + hull.H * 0.35f, GlassInk.Accent, GlassRules.Line);
        GlassInk rampInk = Ramp ? GlassInk.Caution : GlassInk.Accent;
        g.Line(hull.X + ramp, bottom, hull.X, Ramp ? bottom : top + hull.H * 0.35f, rampInk, GlassRules.Bold);

        float hold = body * 0.46f, bay = (body - hold) * 0.5f, x = hull.X + ramp;
        Room(g, new GlassRect(x, top, hold, hull.H), Role == Cb43Role.Bomber ? "BAY 3" : "HOLD", Name3, Count3, Open3, Role == Cb43Role.Bomber);
        Room(g, new GlassRect(x + hold, top, bay, hull.H), "BAY 2", Name2, Count2, Open2, !Joined);
        Room(g, new GlassRect(x + hold + bay, top, bay, hull.H), "BAY 1", Name1, Count1, Open1, true);

        GlassParts.State(g, rest.Row(0, 2).Column(0, 2), "ROLE", Cb43Domain.RoleLabel(Role), GlassInk.Data);
        GlassParts.State(g, rest.Row(0, 2).Column(1, 2), "RAMP", Ramp ? "DOWN" : "UP", Ramp ? GlassInk.Caution : GlassInk.Normal);
        GlassParts.State(g, rest.Row(1, 2).Column(0, 2), "DOORS", Held ? "HELD OPEN" : "AUTO", Held ? GlassInk.Caution : GlassInk.Normal);
        GlassParts.Value(g, rest.Row(1, 2).Column(1, 2), "RADAR ECHO", Echo, 1, "M2", Echo > Cb43Domain.RcsClean + 1.5f ? GlassInk.Caution : GlassInk.Data);
    }

    private static void Room(GlassPainter g, GlassRect r, string label, string name, int count, bool open, bool counted)
    {
        GlassRect c = r.Inset(1.6f);
        bool full = name != null;
        g.Fill(c, GlassInk.Ground);
        g.Box(c.X, c.Y, c.W, c.H, full ? GlassInk.Normal : GlassInk.Line, GlassRules.Thin);
        g.Line(c.X, c.Bottom, c.Right, c.Bottom, open ? GlassInk.Caution : GlassInk.Normal, GlassRules.Bold);
        float room = c.W - 3f;
        g.Text(c.MidX, c.Y + 5f, label, GlassRules.Small, GlassInk.Label, GlassAlign.Centre, room);
        g.Text(c.MidX, c.MidY + 1f, full ? name : "EMPTY", GlassRules.Small, full ? GlassInk.Data : GlassInk.Off, GlassAlign.Centre, room);
        if (open) g.Text(c.MidX, c.Bottom - 5f, "OPEN", GlassRules.Small, GlassInk.Caution, GlassAlign.Centre, room);
        else if (full && counted) g.Number(c.MidX, c.Bottom - 6f, count, 0, GlassRules.Text, count > 0 ? GlassInk.Data : GlassInk.Off, GlassAlign.Centre, false, 0, null, room);
    }
}

/// <summary>The Skywell kit in the hold: what is left to give away, and whether somebody is taking it.</summary>
internal sealed class Cb43TankerPage : GlassPage
{
    public override string Code => "TNK";
    public override string Title => "TANKER";

    public bool Aboard, TenderOut, Receiver, Ramp;
    public float GiveKg;
    public int Rounds;

    public override void Sample() { Aboard = true; TenderOut = true; Receiver = true; Ramp = true; GiveKg = 27400f; Rounds = 6; }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect give = a.Top(a.H * 0.5f), rest = a.AfterTop(a.H * 0.5f);
        float share = Math.Max(0f, Math.Min(1f, GiveKg / Cb43Domain.TankerStockKg));
        GlassInk ink = !Aboard ? GlassInk.Off : share <= 0.1f ? GlassInk.Warning : share <= 0.25f ? GlassInk.Caution : GlassInk.Data;
        g.Fill(give, GlassInk.Card);
        GlassRect c = give.Inset(GlassRules.Pad);
        g.Text(c.X, c.Y + 3f, "TO GIVE AWAY", GlassRules.Small, GlassInk.Label);
        g.Number(c.MidX + 14f, c.MidY + 1f, GiveKg * 0.001f, 1, GlassRules.Huge, ink);
        g.Text(c.MidX + 17f, c.MidY + 3f, "T", GlassRules.Text, GlassInk.Label);
        GlassParts.Bar(g, new GlassRect(c.X, c.Bottom - 6f, c.W, 5f), share, Aboard ? GlassInk.Accent : GlassInk.Off);
        GlassParts.State(g, rest.Row(0, 2).Column(0, 2), "TENDER", !Aboard ? "NO KIT" : TenderOut ? "OUT" : "STOWED", !Aboard ? GlassInk.Off : TenderOut ? GlassInk.Info : GlassInk.Normal);
        GlassParts.State(g, rest.Row(0, 2).Column(1, 2), "RECEIVER", Receiver ? "ON STATION" : "NONE", Receiver ? GlassInk.Normal : GlassInk.Off);
        GlassParts.State(g, rest.Row(1, 2).Column(0, 2), "RAMP", Ramp ? "DOWN" : "UP", Ramp ? GlassInk.Caution : GlassInk.Normal);
        GlassParts.Value(g, rest.Row(1, 2).Column(1, 2), "REARM LOADS", Rounds, 0, null, Rounds > 0 ? GlassInk.Data : GlassInk.Off);
    }
}
