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
            new CockpitGlassScreen("MFD_3", 30f, 23.1f, 101f, "BAY", "ENG") { Chair = true },       // the co-pilot's pair
            new CockpitGlassScreen("MFD_4", 30f, 23.1f, 102f, "FLT", "TNK") { Chair = true },
            new CockpitGlassScreen("WsoDisplay", 40f, 30f, 85f, "SYS") { Chair = true },          // defence, loadmaster, stores, tanker, behind the pilots
            new CockpitGlassScreen("Crew_1", 40f, 30f, 85f, "BAY") { Chair = true },
            new CockpitGlassScreen("Crew_2", 40f, 30f, 85f, "STO") { Chair = true },
            new CockpitGlassScreen("Crew_3", 40f, 30f, 85f, "TNK") { Chair = true },
        },
        () => new GlassPage[] { new Cb43BayPage(), new Cb43TankerPage() });

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 72.00f, length: 72.17f,
        top: "-1 999 -20 987 -55 929 -87 755 -97 735 -93 692 -109 520 -101 377 -115 359 -119 327 -256 181 -288 176 -371 83 -635 -129 -681 -159 -712 -159 -729 -185 -955 -316 -991 -365 -997 -415 -976 -424 -627 -313 -601 -313 -589 -301 -509 -283 -444 -253 -420 -253 -375 -231 -276 -235 -263 -269 -249 -277 -223 -276 -208 -248 -191 -245 -176 -273 -135 -279 -124 -291 -95 -409 -48 -721 -133 -793 -291 -885 -319 -921 -315 -983 -272 -984 -29 -932 0 -944 29 -932 304 -987 319 -976 319 -921 304 -899 279 -876 132 -792 48 -721 95 -409 131 -281 172 -276 185 -249 197 -244 209 -249 223 -276 256 -276 276 -235 361 -228 407 -241 420 -253 496 -271 509 -283 589 -301 601 -313 627 -313 976 -424 996 -417 997 -388 969 -331 932 -297 733 -188 712 -159 684 -160 653 -143 351 103 288 176 256 181 119 327 115 359 101 377 108 549 80 807 48 945 17 991 -1 999;-101 391 -67 345 -63 41 -73 -215 -101 -236 -91 -461;-73 -536 -31 -536 -1 -489 19 -500 27 -535 56 -539;81 -527 101 -236 73 -215 63 251 67 336 101 391;91 629 -84 632;-359 92 -352 -227;-297 -220 -292 -4 -68 11;91 0 292 -4 297 -220;352 -227 360 91;363 -229 372 -165 392 -124 412 -120 627 -233 649 -287 679 -285 909 -368 937 -408;669 -175 387 35 365 35;-364 32 -385 32 -661 -171;-937 -408 -919 -372 -651 -285 -627 -233 -412 -120 -392 -124 -388 -155 -371 -167 -363 -229;131 -235 292 -229;-292 -229 -129 -235;88 737 19 749 17 783 -3 799 -37 780 -48 749 -96 736;-40 911 47 919;16 -716 17 -876 273 -951 291 -983;-291 -983 -273 -951 -17 -876 -16 -716;631 -267 399 -163 375 -168",
        side: "-937 220 -933 205 -903 200 -891 188 -832 0 -828 -43 -873 -59 -873 -80 -541 -145 -341 -216 -59 -228 884 -220 971 -195 999 -172 988 -148 908 -103 833 -44 669 -20 616 -27 539 -17 347 -16 233 -27 181 -16 97 -16 15 -27 -229 -28 -249 -21 -268 -28 -491 -32 -544 7 -700 171 -707 189 -697 212 -705 221 -923 231 -937 220;-523 -35 -537 -45 -539 -135;-252 -217 -371 -175 -361 -156 -205 -131 -316 -116 -317 -76 -269 -52 289 -37 375 -53 388 -81 320 -113 185 -129 185 -151 271 -208;380 -209 572 -208;632 -212 632 -37;927 -113 791 -115 777 -85 747 -71 737 -29;-840 196 -755 5 -764 -15 -823 -20;-823 -45 -524 -31;-720 195 -840 196;120 -221 248 -197;121 -129 -179 -128;79 -63 79 -84 52 -92 -169 -92 -151 -108 3 -121;-835 168 -873 176;67 -69 13 -57 -287 -89;-952 231 -867 203;-180 -103 -199 -88;-195 -121 -180 -103",
        front: "-1000 -89 -739 -87 -712 -103 -684 -85 -376 -91 -291 -115 -124 -116 -112 -121 -108 -136 -156 -175 -153 -216 -113 -223 -85 -212 0 -227 85 -212 113 -223 153 -216 156 -173 108 -136 112 -121 124 -116 291 -115 359 -92 684 -85 712 -103 739 -87 1000 -93 963 -83 680 -67 656 -59 641 -65 379 -53 303 -40 89 -40 21 -24 9 165 15 196 320 231 29 220 -320 231 -13 195 -16 -12 -27 -28 -56 -37 -301 -40 -380 -53 -641 -65 -656 -59 -679 -67 -1000 -89;-68 -47 -97 -105 -87 -204;80 -211 97 -187 99 -119 76 -55;361 -84 357 -53;-357 -53 -361 -84;376 -68 391 -89;-391 -89 -376 -68;1 -15 16 7");
}

/// <summary>The aircraft from the side with its three bays, hold and ramp: what lies in them and what stands open.</summary>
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
