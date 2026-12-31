using System;

namespace BoscaliSummer.Features.World.Domain;

// The numbers of the Fathom class submarine that are not in her bundle, from her blueprint (nomodkit docs/design/fathom/art). Metres;
// z runs forward from the ship's origin, which lies amidships and Freeboard over the waterline when she is surfaced.
internal static class FathomLayout
{
    internal const string Key = "BS_Fathom";
    internal const float Freeboard = 3.208f, Mass = 3595000f, CentreOfMassY = -4.14f, CentreOfMassZ = 4.71f;

    // How far under water the game must count every room at her surfaced draught. What is left over is her reserve of buoyancy.
    internal const float Under = 0.6f;

    // Depth of the origin when her keel is at 30 m, where she launches; the least that hides the lowered masts; and where the hull gives in.
    internal const float LaunchDepth = 19.55f, LeastDepth = 6.5f, CrushDepth = 60f;

    // Water she wants under the origin: 10.45 m down to the keel and 8 m to spare.
    internal const float Floor = 18.45f, MostSpeed = 0.9f;

    internal const float HatchTime = 6f, HatchOpen = 105f, MastTravel = 5.4f, PlaneMost = 25f, RudderMost = 28f;

    // Name in the bundle, the part of the stock corvette that does its work, its share of weight and buoyancy, where that acts, and the
    // rooms that flood with it.
    internal static readonly (string Name, string Donor, float Share, float Z, string Beside)[] Parts =
    {
        ("missiles", "", 0.193f, 1.1f, "mid aft"),
        ("mid", "sideL", 0.2263f, 15.55f, "fore missiles"),
        ("fore", "bow1", 0.0866f, 26.59f, "bow mid"),
        ("bow", "bow2", 0.1456f, 35.42f, "fore"),
        ("aft", "stern1", 0.2085f, -12.8f, "missiles stern"),
        ("stern", "stern2", 0.14f, -27.24f, "aft"),
    };

    // Where she goes, as the depth of her origin: to launch depth, or as deep as the sea floor allows; in water too shallow to hide in
    // she stays up. water: least depth here and ahead. A boat already down does not come up for the last two metres.
    internal static float Target(float water, bool down)
    {
        float depth = Math.Min(LaunchDepth, water - Floor);
        return depth >= (down ? LeastDepth : LeastDepth + 2f) ? depth : -Freeboard;
    }

    // Acceleration downward that takes her to a depth and holds her there. sinking: her speed downward.
    internal static float Trim(float depth, float target, float sinking, float drag)
    {
        float wanted = Clamp((target - depth) * 0.15f, MostSpeed);
        return Clamp(wanted - sinking + drag * wanted * Math.Abs(wanted), 1.5f);
    }

    // Is she beyond saving? whole: what is left of her buoyancy, 1 when no room has flooded; upright: up against the sky, 1 on an even keel.
    internal static bool Lost(float whole, float depth, float upright) => whole < Under * 0.95f || depth > CrushDepth || upright < 0.7f;

    // May a missile leave now? At any speed and on the way up or down, but not from so deep that it would not reach the air, nor from a hull that lies over.
    internal static bool CanLaunch(float depth, float upright) => depth < LaunchDepth + 2f && upright > 0.95f;

    // The tubes are emptied from forward: which cell the next missile leaves from, and which still hold one.
    internal static int NextCell(int cells, int loaded) => cells - loaded;
    internal static bool Loaded(int cell, int cells, int loaded) => cell >= cells - loaded;

    // The cold launch. Gas throws the missile out of its tube; the water and the bubble around it take about half its weight off it on
    // the way up. Its motor lights when the tail is this far over the sea, or when it will not get there.
    internal const float Eject = 24f, Lift = 5f, HalfMissile = 3.5f, LightHeight = 8.2f;

    // height: of the missile's middle over the sea; rising: its speed upward; time since launch.
    internal static bool Lights(float height, float rising, float time) =>
        height - HalfMissile > LightHeight || (height > HalfMissile && rising < 3f) || time > 3.2f;

    private static float Clamp(float value, float most) => value < -most ? -most : value > most ? most : value;
}
