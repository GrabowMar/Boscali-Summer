using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Live CockpitGlass display spec, 3-view outline, and KR-77 6th-gen avionics pages (TIP morphing &amp; DEF Peresvet/Shtit-K).</summary>
internal static class Kr77Glass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        Kr77Domain.JsonKey, Kr77Domain.Code, "KRECHET", 0x5EC0F0, Outline(),
        new[]
        {
            "BUS|45 KW LIQUID LOOP",
            "WINGTIPS|7-KNUCKLE -60/0/+90",
            "COANDA|CFC-3 BLEED TRIM",
            "ENGINE|3RD-STRM 3D-TVC",
            "BAYS|VENTRAL & SIDE RAILS",
            "PERESVET|DORSAL LASER & DIRCM",
            "SHTIT-K|12-CELL VLS & VEIL",
            "VEKTOR-R|REVERSER & STRAKES",
        },
        new[]
        {
            // Three unobstructed panoramic MFDs (kr77_cockpit.py SCREEN_SPECS, eye 82.1..83.9 cm):
            // Screen_Main_R hosts the game's live tactical map; Screen_Main_L & Screen_Center host CockpitGlass.
            new CockpitGlassScreen("Screen_Main_L", 24.0f, 18.0f, 82.1f, "FLT", "ENG", "TIP", "SYS"),
            new CockpitGlassScreen("Screen_Main_R", 24.0f, 18.0f, 82.1f),
            new CockpitGlassScreen("Screen_Center", 15.0f, 12.0f, 83.9f, "STO", "DEF", "SYS"),
        },
        () => new GlassPage[]
        {
            new Kr77TipPage(),
            new Kr77DefPage(),
        });

    // Parametric 3-view wireframe from kr77_spec.py (83 top / 74 side / 55 front = 212 segments).
    private static CockpitOutline Outline() => new CockpitOutline(
        span: Kr77Domain.SpanFlatM, length: Kr77Domain.LengthM,
        top: "0 1000 28 912 67 797 97 670 116 527 144 398 176 289 170 108 478 -286 765 -653 780 -673 780 -765 765 -756 478 -581 308 -638 170 -684 152 -687 112 -930 101 -1000 79 -930 71 -863 49 -863 40 -955 0 -955 -40 -955 -49 -863 -71 -863 -79 -930 -101 -1000 -112 -930 -152 -687 -170 -684 -308 -638 -478 -581 -765 -756 -780 -765 -780 -673 -765 -653 -478 -286 -170 108 -176 289 -144 398 -116 527 -97 670 -67 797 -28 912 0 1000;0 695 40 695 50 643 53 577 51 511 45 445 38 390 0 385 -38 390 -45 445 -51 511 -53 577 -50 643 -40 695 0 695;478 -286 478 -581;-478 -286 -478 -581;119 -576 303 -904 303 -998 119 -833 119 -576;-119 -576 -303 -904 -303 -998 -119 -833 -119 -576;-44 225 -44 -148 44 -148 44 225 -44 225;-29 -181 -29 -269 29 -269 29 -181 -29 -181;189 -606 423 -528;500 -541 756 -724;-189 -606 -423 -528;-500 -541 -756 -724;-67 797 67 797",
        side: "1000 -22 934 -2 857 19 797 33 736 48 695 57 651 92 600 122 545 137 490 133 435 122 385 113 324 119 209 114 55 103 -121 94 -319 86 -538 82 -714 79 -863 74 -877 68 -955 62 -955 -18 -877 -24 -863 -31 -714 -40 -538 -43 -374 -51 -253 -75 -99 -81 121 -81 319 -81 443 -81 481 -22 459 -79 577 -79 692 -73 797 -48 907 -35 1000 -22;-576 59 -904 264 -998 244 -833 59;1000 -22 797 -13 560 -4 253 9 -99 17 -484 21 -863 22;695 52 600 64 490 71 385 77;-500 57 -813 35 -1000 4 -1000 -7 -813 -31 -500 -42;549 -55 549 -162;522 -162 530 -142 549 -134 569 -142 577 -162 569 -181 549 -189 530 -181 522 -162;-258 -57 -258 -144;-303 -144 -290 -112 -258 -99 -226 -112 -213 -144 -226 -176 -258 -189 -290 -176 -303 -144",
        front: "0 175 39 161 68 127 68 87 134 107 190 61 242 23 613 24 1000 27 1000 20 613 13 242 4 204 -68 134 -101 0 -104 -134 -101 -204 -68 -242 4 -613 13 -1000 20 -1000 27 -613 24 -242 23 -190 61 -134 107 -68 87 -68 127 -39 161 0 175;152 76 388 338 374 338 135 76;-152 76 -388 338 -374 338 -135 76;-97 -28 97 -28 79 -101 -79 -101 -97 -28;613 31 613 8;262 -73 262 -185;246 -127 283 -127 283 -242 246 -242 246 -127;-613 31 -613 8;-262 -73 -262 -185;-246 -127 -283 -127 -283 -242 -246 -242 -246 -127;0 -71 0 -207;-11 -172 11 -172 11 -242 -11 -242 -11 -172");
}

/// <summary>Live 3-position wingtip morphing diagram (+90 stow / 0 flat / -60 droop), Coanda trim, TVC &amp; live RCS.</summary>
internal sealed class Kr77TipPage : GlassPage
{
    private const float HalfSpanM = 7.10f, HingeM = 4.35f, TipLenM = 2.75f, VTailRootM = 1.08f, VTailSpanM = 2.50f;

    public override string Code => "TIP";
    public override string Title => "MORPH & STEALTH";

    public float TipFold;          // -1 stow (+90), 0 flat, +1 droop (-60)
    public float Coanda01;         // 0..1 CFC-3 bleed active
    public float LiveRcs = Kr77Domain.RcsFlat;
    public float LoadLimit = Kr77Domain.GLimit;
    public float Reverser01;
    public bool Manual;

    public override void Sample(int state)
    {
        if (state == 0) { TipFold = 1.0f; Coanda01 = 1.0f; LiveRcs = Kr77Domain.RcsDroop; LoadLimit = Kr77Domain.GLimit; Reverser01 = 0f; Manual = false; }
        else if (state == 1) { TipFold = 0.45f; Coanda01 = 0.35f; LiveRcs = Kr77Domain.RcsFlat + Kr77Domain.RcsBayDelta; LoadLimit = Kr77Domain.BeastGLimit; Reverser01 = 1f; Manual = true; }
        else { TipFold = -1.0f; Coanda01 = 0f; LiveRcs = Kr77Domain.RcsBeast + Kr77Domain.RcsBayDelta; LoadLimit = Kr77Domain.BeastGLimit; Reverser01 = 0f; Manual = true; }
    }

    private static string TipWord(float tip) =>
        tip > 0.90f ? "DROOP" : tip < -0.90f ? "STOW" : Math.Abs(tip) < 0.08f ? "FLAT" : "MOVING";

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        GlassRect view = a.Left(a.W * 0.48f);
        GlassRect side = a.AfterLeft(a.W * 0.48f);

        g.Fill(view, GlassInk.Card);
        float scale = Math.Min((view.W - 6f) * 0.5f / HalfSpanM, (view.H - 18f) / 6.2f);
        float cx = view.MidX, cy = view.Y + view.H * 0.62f;
        float foldRad = Kr77Domain.TipFoldAngleDeg(TipFold) * (float)(Math.PI / 180.0);
        bool moving = Math.Abs(TipFold) > 0.05f && Math.Abs(Math.Abs(TipFold) - 1f) > 0.05f;
        GlassInk tipInk = moving ? GlassInk.Caution : TipFold > 0.90f ? GlassInk.Normal : TipFold < -0.90f ? GlassInk.Info : GlassInk.Data;

        // Rear-view fuselage, 42-deg canted V-tails, inner delta & articulated 7-knuckle wingtips
        g.Line(cx - 1.55f * scale, cy, cx + 1.55f * scale, cy, GlassInk.Accent, GlassRules.Line);
        g.Line(cx - 0.95f * scale, cy + 0.72f * scale, cx + 0.95f * scale, cy + 0.72f * scale, GlassInk.Line, GlassRules.Thin);
        float cantRad = Kr77Domain.VTailCantDeg * (float)(Math.PI / 180.0);
        float vtDx = (float)Math.Sin(cantRad) * VTailSpanM * scale;
        float vtDy = (float)Math.Cos(cantRad) * VTailSpanM * scale;
        for (int s = -1; s <= 1; s += 2)
        {
            float hx = cx + s * HingeM * scale;
            g.Line(cx + s * 1.55f * scale, cy, hx, cy, GlassInk.Accent, GlassRules.Line);
            g.Dot(hx, cy, 1.5f, GlassInk.Label);
            float tx = hx + s * (float)Math.Cos(foldRad) * TipLenM * scale;
            float ty = cy - (float)Math.Sin(foldRad) * TipLenM * scale;
            g.Line(hx, cy, tx, ty, tipInk, GlassRules.Bold);
            float vx = cx + s * VTailRootM * scale;
            g.Line(vx, cy - 0.35f * scale, vx + s * vtDx, cy - 0.35f * scale - vtDy, GlassInk.Label, GlassRules.Thin);
        }
        g.Text(view.MidX, view.Y + 5.5f, Manual ? "MANUAL" : "AUTO", GlassRules.Small, Manual ? GlassInk.Info : GlassInk.Label, GlassAlign.Centre);
        g.Text(view.MidX, view.Bottom - 5.5f, Reverser01 > 0.1f ? "REV ACTIVE" : Coanda01 > 0.1f ? "COANDA CFC-3" : "MECH CTRL",
            GlassRules.Small, Reverser01 > 0.1f ? GlassInk.Caution : Coanda01 > 0.1f ? GlassInk.Normal : GlassInk.Label, GlassAlign.Centre);

        const float gap = 1.6f;
        GlassInk rcsInk = LiveRcs <= Kr77Domain.RcsDroop * 1.5f ? GlassInk.Normal : LiveRcs <= Kr77Domain.RcsFlat * 1.5f ? GlassInk.Data : GlassInk.Caution;
        GlassParts.State(g, side.Row(0, 4, gap), "TIPS", TipWord(TipFold), tipInk);
        GlassParts.Value(g, side.Row(1, 4, gap), "RCS", LiveRcs, 4, null, rcsInk);
        GlassParts.Value(g, side.Row(2, 4, gap), "COANDA", Coanda01 * 100f, 0, "%", Coanda01 > 0.1f ? GlassInk.Normal : GlassInk.Label);
        GlassParts.Value(g, side.Row(3, 4, gap), "G-LIM", LoadLimit, 1, "G", LoadLimit < Kr77Domain.GLimit - 0.1f ? GlassInk.Caution : GlassInk.Data);
    }
}

/// <summary>6th-gen defensive suite: Peresvet-K dorsal laser / DIRCM capacitor, radiator gills, Shtit-K VLS &amp; Tuman-K Veil.</summary>
internal sealed class Kr77DefPage : GlassPage
{
    public override string Code => "DEF";
    public override string Title => "PERESVET DEF";

    public float LaserCharge01 = 1f;
    public float RadGills01;
    public bool LaserActive;
    public bool LaserOverheated;
    public bool VlsOpen;
    public bool IrstUp = true;
    public int Defeated;

    public override void Sample(int state)
    {
        if (state == 0) { LaserCharge01 = 1f; RadGills01 = 0f; LaserActive = false; LaserOverheated = false; VlsOpen = false; IrstUp = false; Defeated = 0; }
        else if (state == 1) { LaserCharge01 = 0.22f; RadGills01 = 1f; LaserActive = true; LaserOverheated = true; VlsOpen = true; IrstUp = true; Defeated = 3; }
        else { LaserCharge01 = 0.85f; RadGills01 = 0.65f; LaserActive = true; LaserOverheated = false; VlsOpen = true; IrstUp = true; Defeated = 12; }
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        g.Fill(a, GlassInk.Card);
        GlassRect list = a.Inset(GlassRules.Pad);
        string laserText = LaserOverheated ? "COOL" : LaserActive ? "LASE" : "RDY";
        GlassLevel laserLv = LaserOverheated ? GlassLevel.Caution : LaserActive ? GlassLevel.Warning : GlassLevel.Normal;
        GlassParts.Row(g, list.Row(0, 5, 0f), new GlassRow { Label = "PERESVET", Text = laserText, Level = laserLv, Bar = LaserCharge01 });
        GlassParts.Row(g, list.Row(1, 5, 0f), new GlassRow { Label = "RAD GILL", Value = RadGills01 * 100f, Unit = "%", Level = RadGills01 > 0.7f ? GlassLevel.Caution : GlassLevel.None, Bar = RadGills01 });
        GlassParts.Row(g, list.Row(2, 5, 0f), new GlassRow { Label = "SHTIT VLS", Text = VlsOpen ? "ARMED" : "STOW", Level = VlsOpen ? GlassLevel.Caution : GlassLevel.Normal, Bar = -1f });
        GlassParts.Row(g, list.Row(3, 5, 0f), new GlassRow { Label = "IRST EYE", Text = IrstUp ? "OPEN" : "RAM", Level = IrstUp ? GlassLevel.None : GlassLevel.Normal, Bar = -1f });
        GlassParts.Row(g, list.Row(4, 5, 0f), new GlassRow { Label = "DEFEATED", Value = Defeated, Level = Defeated > 0 ? GlassLevel.Normal : GlassLevel.None, Bar = -1f });
    }
}
