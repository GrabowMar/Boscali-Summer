using System;
using System.Linq;

namespace BoscaliSummer.Features.World.Domain;

// The numbers of Clause Nine that are not in her bundle, from the dossier (nomodkit docs/design/clause-nine/art). Metres; z runs
// forward from the ship's origin, which lies amidships and Freeboard over the waterline.
internal static class ClauseNineLayout
{
    internal const string Key = "BS_ClauseNine";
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
