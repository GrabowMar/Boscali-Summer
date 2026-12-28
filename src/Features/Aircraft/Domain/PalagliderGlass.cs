using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>The Palaglider's one display: the flight computer strapped to the pilot's left thigh.</summary>
internal static class PalagliderGlass
{
    public static readonly CockpitGlassSpec Spec = new CockpitGlassSpec(
        PalagliderDomain.JsonKey, "PG-1", "PALAGLIDER", 0xE8743A, Outline(),
        new[]
        {
            "BATTERY|OWN CELL",
            "BARO|HEIGHT AND CLIMB",
            "PITOT|AIR SPEED",
            "FUEL|FLOAT IN THE TANK",
            "LINES|A B C, BRAKES",
            "TRIM|BOTH SIDES EVEN",
            "RESERVE|PACK DATE",
        },
        new[] { new CockpitGlassScreen("screen", 10f, 12f, 73f, "VAR") },
        () => new GlassPage[] { new PalagliderVarioPage() })
    {
        Battery = true, // it runs on in a glide with the engine cut
    };

    // Traced from the model by nomodkit-modelling's tools/outline.py: run it again when the shape changes. Seams and lines added by hand.
    private static CockpitOutline Outline() => new CockpitOutline(
        span: 9.70f, length: 2.84f,
        top: "-1000 24 -1000 0 -981 -35 -872 -136 -808 -175 -709 -213 -561 -249 -420 -271 -20 -293 384 -275 547 -252 692 -219 791 -183 863 -143 936 -71 972 -47 1000 0 1000 24 964 109 927 140 832 176 701 201 528 220 68 237 40 269 1 276 -40 269 -68 237 -511 221 -683 204 -827 177 -887 159 -948 125 -971 100 -977 64 -1000 24;-800 -178 -800 184;-600 -240 -600 212;-400 -272 -400 224;-200 -284 -200 232;0 -290 0 274;200 -283 200 232;400 -272 400 224;600 -238 600 212;800 -178 800 184",
        side: "-320 936 -328 919 -247 643 -185 487 -124 369 -67 289 -1 233 108 229 148 299 196 468 243 732 265 944 236 969 200 985 55 1000 -111 983 -320 936;-29 -549 -31 -657 -40 -668 -67 -671 -73 -696 -71 -801 -31 -821 -31 -901 -65 -945 -53 -985 -24 -1000 5 -993 25 -969 32 -933 69 -917 185 -909 231 -941 244 -977 260 -993 289 -1000 313 -991 331 -963 320 -923 268 -888 221 -889 187 -852 145 -837 136 -812 99 -773 104 -720 92 -679 92 -581 75 -579 67 -588 75 -609 67 -645 35 -649 7 -669 -8 -669 -17 -659 -23 -556 -29 -549;33 -731 35 -775 65 -815 99 -817 140 -877 171 -885;240 -951 265 -948 265 -927;68 -729 33 -731;-25 -717 -53 -744 -45 -800 -16 -811 -1 -792 -11 -728 -25 -717;29 -799 31 -863 77 -884 127 -885;15 -920 -25 -907;86 -690 -8 240;86 -690 110 240;86 -690 200 480;86 -690 -180 480",
        front: "-967 253 -959 235 -936 243 -833 395 -701 532 -611 603 -511 665 -375 728 -269 761 -151 785 1 796 115 789 269 761 409 715 511 665 643 580 728 508 833 395 936 243 952 233 967 244 956 297 843 477 732 599 608 697 463 781 343 829 183 869 28 884 -147 875 -304 841 -460 783 -569 723 -701 627 -817 509 -912 375 -957 295 -967 253;-96 -524 -137 -571 -163 -653 -137 -732 -99 -777 -71 -795 -67 -809 -103 -829 -140 -833 -152 -828 -156 -804 -164 -803 -173 -841 -165 -883 -156 -883 -156 -867 -140 -847 -71 -831 -49 -844 -1 -853 77 -832 140 -847 156 -867 156 -883 165 -883 165 -855 175 -844 165 -831 165 -804 156 -805 151 -828 132 -833 76 -820 67 -809 71 -795 124 -752 153 -695 163 -649 131 -560 80 -513 3 -487 -53 -501 -96 -524;49 -611 833 395;49 -611 511 665;49 -611 269 761;-49 -611 -833 395;-49 -611 -511 665;-49 -611 -269 761");
}

/// <summary>What a paramotor pilot looks for: how high, up or down, how fast through the air, and how long the petrol lasts.</summary>
internal sealed class PalagliderVarioPage : GlassPage
{
    private const float FullClimb = 4f; // m/s at the end of the bar
    private const float Low = 45f; // m over the ground, where sinking matters

    public override string Code => "VAR";
    public override string Title => "FLIGHT";

    /// <summary>The engine turns. Off, the time left would be a guess.</summary>
    public bool Running = true;

    public override void Sample() => Running = true;
    public override void Sample(int state) => Running = state != 1;

    public override void Draw(GlassPainter g, GlassData d, GlassRect a)
    {
        bool sinking = d.Climb < -3f && d.Height < Low;
        GlassInk climb = sinking ? GlassInk.Caution : d.Climb > .2f ? GlassInk.Normal : GlassInk.Data;
        // The last row is high enough for a name over its value, so both keep their units.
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

        GlassRect low = upper.Row(2, 3);
        GlassParts.Value(g, low, "AIR SPEED", d.SpeedShown, 0, d.SpeedUnit, GlassInk.Data, GlassRules.Large);

        GlassRect fuel = new GlassRect(a.X, a.Bottom - last, a.W, last), tank = fuel.Column(0, 2), time = fuel.Column(1, 2);
        bool timed = Running && !float.IsNaN(d.Endurance);
        GlassParts.Value(g, tank, "FUEL", d.Fuel * 100f, 0, "%", GlassParts.FuelInk(d.Fuel));
        if (timed) GlassParts.Value(g, time, "LASTS", System.Math.Min(d.Endurance / 60f, 999f), 0, "MIN", GlassParts.FuelInk(d.Fuel));
        else GlassParts.State(g, time, "ENGINE", Running ? "ON" : "OFF", Running ? GlassInk.Normal : GlassInk.Label);
    }
}
