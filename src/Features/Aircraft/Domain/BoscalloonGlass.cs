using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The Boscalloon's one display: the flight computer on the front rim of the basket, with a probe up in the crown.</summary>
internal static class BoscalloonGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        BoscalloonDomain.JsonKey, "BG-1", "BOSCALLOON", 0xE8743A, Outline(),
        new[]
        {
            "BATTERY|OWN CELL",
            "BARO|HEIGHT AND CLIMB",
            "PROBE|IN THE CROWN",
            "GAS|BOTH BOTTLES",
            "PILOT|BOTH LIT",
            "VENT|LINE RUNS FREE",
            "CASTORS|FOUR",
        },
        new[] { new CockpitGlassScreen("screen", 10f, 12f, 62f, "BAL") },
        () => new GlassPage[] { new BoscalloonBalloonPage() })
    {
        Battery = true, // there is no engine to run it
    };

    // The envelope's own table (BoscalloonDomain) with its seams, the basket and the fan.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 16.4f, length: 16.4f,
        top: "1000 0 991 131 966 259 924 383 866 500 793 609 707 707 609 793 500 866 383 924 259 966 131 991 0 1000 -131 991 -259 966 -383 924 -500 866 -609 793 -707 707 -793 609 -866 500 -924 383 -966 259 -991 131 -1000 0 -991 -131 -966 -259 -924 -383 -866 -500 -793 -609 -707 -707 -609 -793 -500 -866 -383 -924 -259 -966 -131 -991 0 -1000 131 -991 259 -966 383 -924 500 -866 609 -793 707 -707 793 -609 866 -500 924 -383 966 -259 991 -131 1000 0;120 0 114 37 97 71 71 97 37 114 0 120 -37 114 -71 97 -97 71 -114 37 -120 0 -114 -37 -97 -71 -71 -97 -37 -114 0 -120 37 -114 71 -97 97 -71 114 -37 120 0;120 0 1000 0;114 37 951 309;97 71 809 588;71 97 588 809;37 114 309 951;0 120 0 1000;-37 114 -309 951;-71 97 -588 809;-97 71 -809 588;-114 37 -951 309;-120 0 -1000 0;-114 -37 -951 -309;-97 -71 -809 -588;-71 -97 -588 -809;-37 -114 -309 -951;0 -120 0 -1000;37 -114 309 -951;71 -97 588 -809;97 -71 809 -588;114 -37 951 -309",
        side: "-143 -656 -154 -583 -188 -519 -230 -459 -272 -399 -317 -340 -365 -285 -416 -232 -465 -178 -513 -122 -559 -65 -602 -6 -637 59 -667 126 -694 194 -721 262 -739 333 -750 406 -750 479 -739 551 -719 622 -692 689 -656 753 -613 813 -561 864 -500 906 -434 936 -363 958 -292 974 -219 985 -147 993 -73 995 0 997 0 997 73 995 147 993 219 985 292 974 363 958 434 936 500 906 561 864 613 813 656 753 692 689 719 622 739 551 750 479 750 406 739 333 721 262 694 194 667 126 637 59 602 -6 559 -65 513 -122 465 -178 416 -232 365 -285 317 -340 272 -399 230 -459 188 -519 154 -583 143 -656 -143 -656;-57 -989 -57 -880 57 -880 57 -989 -57 -989;-57 -880 -33 -794 33 -794 57 -880;-33 -794 -143 -656;33 -794 143 -656;50 -656 66 -519 95 -399 128 -285 163 -178 196 -65 223 59 243 194 259 333 262 479 252 622 230 753 196 864 152 936 102 974 51 993 0 997;-50 -656 -66 -519 -95 -399 -128 -285 -163 -178 -196 -65 -223 59 -243 194 -259 333 -262 479 -252 622 -230 753 -196 864 -152 936 -102 974 -51 993 0 997;103 -656 135 -519 196 -399 263 -285 335 -178 402 -65 458 59 500 194 532 333 540 479 518 622 472 753 404 864 312 936 210 974 106 993 0 997;-103 -656 -135 -519 -196 -399 -263 -285 -335 -178 -402 -65 -458 59 -500 194 -532 333 -540 479 -518 622 -472 753 -404 864 -312 936 -210 974 -106 993 0 997;-94 -982 -94 -872 -119 -872 -119 -982 -94 -982",
        front: "-143 -656 -154 -583 -188 -519 -230 -459 -272 -399 -317 -340 -365 -285 -416 -232 -465 -178 -513 -122 -559 -65 -602 -6 -637 59 -667 126 -694 194 -721 262 -739 333 -750 406 -750 479 -739 551 -719 622 -692 689 -656 753 -613 813 -561 864 -500 906 -434 936 -363 958 -292 974 -219 985 -147 993 -73 995 0 997 0 997 73 995 147 993 219 985 292 974 363 958 434 936 500 906 561 864 613 813 656 753 692 689 719 622 739 551 750 479 750 406 739 333 721 262 694 194 667 126 637 59 602 -6 559 -65 513 -122 465 -178 416 -232 365 -285 317 -340 272 -399 230 -459 188 -519 154 -583 143 -656 -143 -656;-70 -989 -70 -880 70 -880 70 -989 -70 -989;-70 -880 -40 -794 40 -794 70 -880;-40 -794 -143 -656;40 -794 143 -656;50 -656 66 -519 95 -399 128 -285 163 -178 196 -65 223 59 243 194 259 333 262 479 252 622 230 753 196 864 152 936 102 974 51 993 0 997;-50 -656 -66 -519 -95 -399 -128 -285 -163 -178 -196 -65 -223 59 -243 194 -259 333 -262 479 -252 622 -230 753 -196 864 -152 936 -102 974 -51 993 0 997;103 -656 135 -519 196 -399 263 -285 335 -178 402 -65 458 59 500 194 532 333 540 479 518 622 472 753 404 864 312 936 210 974 106 993 0 997;-103 -656 -135 -519 -196 -399 -263 -285 -335 -178 -402 -65 -458 59 -500 194 -532 333 -540 479 -518 622 -472 753 -404 864 -312 936 -210 974 -106 993 0 997");
}

/// <summary>What a balloon pilot looks for: how high, up or down, how hot the crown is, how much gas is left, and how much cloth is gone.</summary>
internal sealed class BoscalloonBalloonPage : GlassPage
{
    private const float FullClimb = 6f; // m/s at the end of the bar
    private const float Hot = 112f, Low = 60f; // C, close to what ruins the cloth; m over the ground, where sinking matters

    public override string Code => "BAL";
    public override string Title => "BALLOON";

    public float Inside = 78f, Torn, Fill = 1f; // C in the crown; m2 of holes; 0 packed to 1 full
    public bool Burning;

    public override void Sample() => Set(78f, 0f, 1f, false);

    public override void Sample(int state)
    {
        if (state == 1) Set(117f, 12.4f, 1f, true);
        else if (state == 2) Set(31f, 0f, .42f, true);
        else Sample();
    }

    private void Set(float inside, float torn, float fill, bool burning)
    {
        Inside = inside;
        Torn = torn;
        Fill = fill;
        Burning = burning;
    }

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool sinking = d.Climb < -3.5f && d.Height < Low;
        GlassInk climb = sinking ? GlassInk.Caution : d.Climb > .2f ? GlassInk.Normal : GlassInk.Data;
        const float last = 20f;
        GlassRect upper = new GlassRect(a.X, a.Y, a.W, a.H - last - GlassRules.Gap);
        GlassParts.Value(g, upper.Row(0, 3), "HEIGHT", d.HeightShown, 0, d.LengthUnit, GlassInk.Data, GlassRules.Large);

        // The bar runs out from its middle: right is up.
        GlassRect vario = upper.Row(1, 3);
        GlassParts.Value(g, vario, "CLIMB", d.ClimbShown, d.Imperial ? 0 : 1, d.ClimbUnit, climb, GlassRules.Large, true);
        float x0 = vario.X + GlassRules.Pad, wide = vario.W - 2f * GlassRules.Pad, middle = x0 + wide * .5f, y = vario.Bottom - 2.6f;
        float reach = System.Math.Max(-1f, System.Math.Min(1f, d.Climb / FullClimb)) * wide * .5f;
        g.Fill(x0, y, wide, 1.6f, GlassInk.Line, .55f);
        g.Fill(System.Math.Min(middle, middle + reach), y, System.Math.Abs(reach), 1.6f, climb);
        g.Fill(middle - .4f, y - .8f, .8f, 3.2f, GlassInk.Data);

        // Filling on the ground, the share that stands counts; after that, how hot the crown is.
        GlassRect low = upper.Row(2, 3);
        if (Fill < 1f) GlassParts.Value(g, low, "ENVELOPE", Fill * 100f, 0, "%", GlassInk.Data, GlassRules.Large);
        else GlassParts.Value(g, low, "CROWN", Inside, 0, "C", Inside > Hot ? GlassInk.Caution : GlassInk.Data, GlassRules.Large);

        GlassRect foot = new GlassRect(a.X, a.Bottom - last, a.W, last), tank = foot.Column(0, 2), state = foot.Column(1, 2);
        GlassParts.Value(g, tank, "PROPANE", d.Fuel * 100f, 0, "%", GlassParts.FuelInk(d.Fuel));
        if (Torn > .1f) GlassParts.Value(g, state, "TORN", Torn, 1, "M2", GlassInk.Caution);
        else GlassParts.State(g, state, "BURNER", Burning ? "ON" : "OFF", Burning ? GlassInk.Normal : GlassInk.Label);
    }
}
