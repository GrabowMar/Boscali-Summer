using System;
using System.Linq;

namespace BoscaliSummer.Features.World.Domain;

// The numbers of Clause Nine that are not in her bundle, from the dossier (nomodkit docs/design/clause-nine/art). Metres; z runs
// forward from the ship's origin, which lies amidships and Freeboard over the waterline.
internal static class ClauseNineLayout
{
    internal const string Key = "BS_ClauseNine", Map = "clausenine";
    internal const float Freeboard = 6f, Mass = 27450500f, CentreOfMassY = 0.334f, CentreOfMassZ = 8.25f;

    // How far under water the game must count every hull part at the drawn draught of 7.17 m. With the shares and places below she
    // floats level there and rolls like the ship in the dossier (metacentric height 3.6 m).
    internal const float Under = 0.3565f;

    // Name in the bundle, the part of the stock Cursor that does its work, its share of weight and buoyancy, where that acts,
    // and the parts that flood with it.
    internal static readonly (string Name, string Donor, float Share, float Z, string Beside)[] Parts =
    {
        ("mid", "", 0.3582f, -27.1f, "hangar_port hangar_starboard aft_port aft_starboard"),
        ("bow", "bow", 0.1448f, 68.64f, "fore_port fore_starboard"),
        ("fore_port", "hull_FFL", 0.09175f, 40.11f, "bow fore_starboard hangar_port"),
        ("fore_starboard", "hull_FFR", 0.09175f, 40.11f, "bow fore_port hangar_starboard"),
        ("hangar_port", "hull_FL", 0.13595f, 12.24f, "fore_port hangar_starboard mid"),
        ("hangar_starboard", "hull_FR", 0.13595f, 12.24f, "fore_starboard hangar_port mid"),
        ("aft_port", "hull_RL", 0.0208f, -64.12f, "mid aft_starboard"),
        ("aft_starboard", "hull_RR", 0.0208f, -64.12f, "mid aft_port"),
        ("house", "bridge", 0f, 0f, ""),
        ("mast", "radar", 0f, 0f, ""),
        ("screw", "waterjet_L", 0f, 0f, ""),
        ("jump", "hull_F", 0f, 0f, ""),
    };

    // She has no wires, so a plane must stop on its brakes. The game's own rule for decks with wires fits them too: the closing speed
    // squared over 12. A ship under way is met further aft, which leaves more room. Speeds in m/s.
    internal static bool Stops(float landingSpeed, float shipSpeed, float strip)
    {
        float closing = landingSpeed - shipSpeed;
        return closing * closing / 12f < strip + 4f * shipSpeed;
    }

    // The breakers' island as her radar sees it: its near and its far shore, metres east of her, by metres north of her (cn_sea.py).
    internal static readonly (float North, float Near, float Far)[] Shore =
    {
        (4623f, -7344f, -7344f), (4303f, -7175f, -7373f), (3903f, -6872f, -7611f), (3503f, -6479f, -7904f), (3103f, -6104f, -8160f), (2703f, -5716f, -8586f),
        (2303f, -5418f, -9002f), (1903f, -5349f, -9100f), (1503f, -5417f, -9061f), (1103f, -5411f, -9149f), (703f, -5263f, -9174f), (303f, -5096f, -8953f),
        (-97f, -5046f, -8745f), (-497f, -5071f, -8747f), (-897f, -5042f, -8729f), (-1297f, -4972f, -8602f), (-1697f, -5000f, -8647f), (-2097f, -5162f, -8897f),
        (-2497f, -5396f, -8984f), (-2897f, -5701f, -8809f), (-3297f, -6140f, -8633f), (-3697f, -6737f, -8436f), (-4097f, -7324f, -8003f), (-4497f, -7559f, -7728f),
        (-4817f, -7522f, -7522f),
    };

    // What else lies in the roads: east and north of her, and whether it is a ship or a buoy.
    internal static readonly (float East, float North, bool Ship)[] Roads =
    {
        (2050f, -1547f, true), (-2350f, 2603f, true), (-1750f, -877f, true), (2300f, 2803f, true),
        (150f, 373f, false), (-160f, 373f, false), (190f, 1003f, false), (-200f, 1003f, false), (260f, 1903f, false), (-280f, 1903f, false), (260f, -317f, false), (-430f, -657f, false), (-1500f, 223f, false), (-2900f, -77f, false),
    };

    // ---- her inside, in the frame she is drawn in (hull.py): x aft from the stem, y to starboard, z up from the keel ----------------

    private const float Waterline = 7.17f, Length = 205.5f, WeatherDeck = 18.8f, MastTop = 47f;
    // Half her breadth at these heights, by every 10 m from the stem.
    private static readonly float[] Levels = { 2f, 4f, 6f, 8f, 10.6f, 14f, 18.8f };
    private static readonly float[,] Half =
    {
        { 0.0f, 1.3f, 4.0f, 6.6f, 9.0f, 11.2f, 13.2f, 14.9f, 16.0f, 16.0f, 16.0f, 15.8f, 14.8f, 13.3f, 11.3f, 8.9f, 6.2f, 3.2f, 0.0f, 0.0f, 0.0f },
        { 0.0f, 1.7f, 4.5f, 7.1f, 9.6f, 11.8f, 13.7f, 15.3f, 16.1f, 16.1f, 16.1f, 16.1f, 15.6f, 14.3f, 12.4f, 10.1f, 7.3f, 4.2f, 0.7f, 0.0f, 0.0f },
        { 0.0f, 2.0f, 4.9f, 7.6f, 10.0f, 12.2f, 14.1f, 15.5f, 16.1f, 16.1f, 16.1f, 16.1f, 16.0f, 15.1f, 13.4f, 11.1f, 8.2f, 4.8f, 1.0f, 0.0f, 0.0f },
        { 0.0f, 2.2f, 5.3f, 8.2f, 10.7f, 12.9f, 14.6f, 15.9f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 15.8f, 15.0f, 13.7f, 12.0f, 9.9f, 7.4f },
        { 0.0f, 2.6f, 6.3f, 9.6f, 12.2f, 14.3f, 15.7f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.0f, 15.7f, 15.3f },
        { 0.0f, 4.1f, 8.9f, 12.2f, 14.1f, 15.3f, 16.0f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f },
        { 0.0f, 8.6f, 13.6f, 15.8f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f, 16.1f },
    };

    internal static float HalfBreadth(float x, float z)
    {
        if (x <= 0f || x >= Length) return 0f;
        int i = Math.Min((int)(x / 10f), Half.GetLength(1) - 2), k = 0;
        while (k < Levels.Length - 2 && z > Levels[k + 1]) k++;
        float a = Math.Min(x / 10f - i, 1f), b = Math.Min(Math.Max((z - Levels[k]) / (Levels[k + 1] - Levels[k]), 0f), 1f);
        return (Half[k, i] * (1f - a) + Half[k, i + 1] * a) * (1f - b) + (Half[k + 1, i] * (1f - a) + Half[k + 1, i + 1] * a) * b;
    }

    // In one of her rooms or on one of her decks.
    internal static bool Aboard(float x, float y, float z) => z > 0f && z < MastTop && Math.Abs(y) < HalfBreadth(x, Math.Min(z, WeatherDeck)) + .4f;

    // So low in her that the sea's level would be drawn through the room: below the main deck, or on the stairs down to there.
    internal static bool BelowDeck(float x, float y, float z) => z > 1f && (z < 10.5f || (z < 13.5f && x > 122.8f && x < 127.4f && y > 9.1f && y < 13.4f)) && Math.Abs(y) < HalfBreadth(x, z);

    // Flat deck under a small robot, with a little room to the edge: not the ski-jump, and not the lift's well while the lift is down.
    internal static bool Drivable(float x, float y, bool liftUp) =>
        x > 14f && x < 200f && Math.Abs(y) < HalfBreadth(x, WeatherDeck) - 1.3f && !(x < 42.5f && y < .4f) && (liftUp || x < 51f || x > 71f || y < -.6f || y > 13.6f);

    // In the sea, or under her keel by some fault: not where a pilot can walk on.
    internal static bool Overboard(float x, float y, float z) => z < Waterline && (z < .5f || x <= 0f || x >= Length || Math.Abs(y) > HalfBreadth(x, z) + .2f);

    // Where the eyes of somebody lying in a bed are, and which way they look, in degrees from her bow to starboard.
    internal static readonly (string Name, float X, float Y, float Z, float Yaw)[] Beds =
    {
        ("bunk", 132.38f, 7.93f, 28.36f, 90.0f),
        ("bunk_3a", 132.38f, 7.94f, 25.46f, 90.0f),
        ("bunk_3b", 133.73f, 14.02f, 25.46f, 90.0f),
        ("bunk_4", 116.37f, 8.34f, 28.36f, 36.6f),
        ("bunk_5", 138.12f, 8.06f, 31.26f, 0.0f),
        ("hammock", 194.75f, 5.90f, 9.43f, 0.0f),
    };

    // The stern ramp: where it looks for ground, metres out from its hinge. Close together, because a quay higher than the hinge
    // touches the ramp at the quay's edge first; the last one is just inside its end.
    internal static readonly float[] RampReach = Enumerable.Range(6, 24).Select(i => i * 0.5f).ToArray();
    private const float RampLip = 0.12f, RampSteepest = 10f, RampHighest = -6.5f, RampHang = 2.5f;

    // Degrees the ramp dips to rest on a quay, NaN without one. below: how far under the hinge the ground is at each reach, NaN for none.
    internal static float RampDip(float[] below)
    {
        float dip = float.PositiveInfinity, needed = float.NaN;
        for (int i = 0; i < below.Length; i++)
        {
            needed = (float)(Math.Atan2(below[i] - RampLip, RampReach[i]) * 180.0 / Math.PI);
            if (needed < dip) dip = needed;
        }
        // needed is now what its end asks for: held up by an edge, that may hang 0.6 m over the ground.
        return needed <= RampSteepest && needed - dip <= RampHang && dip >= RampHighest ? dip : float.NaN;
    }
}
