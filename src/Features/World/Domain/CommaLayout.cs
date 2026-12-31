using System;

namespace BoscaliSummer.Features.World.Domain;

// Everything on a Comma that is driven, each by one number: 0 as she lies on her slip, 1 at the end of its travel. Steer runs from -1 to 1.
internal enum CommaDrive { Mast, Tubes, Caps, Gun, Tabs, Reverse, Hook, Steer, Radar, Count }

// The numbers of the Comma drone boat that are not in her bundle, from her blueprint (nomodkit docs/design/comma/tools/comma.py).
// Metres; x to starboard, y up, z forward from her origin, which lies amidships and Freeboard over the waterline.
internal static class CommaLayout
{
    internal const string Key = "BS_Comma";
    internal const float Freeboard = 0.5f, Mass = 7500f, Draught = 0.62f, CentreOfMassY = -1.15f;

    // How far under water the game must count a hull part at the drawn draught, and her drag and thrust per kilogram: 40 kn flat out.
    internal const float Under = 0.42f, Drag = 0.0085f, Push = 1.5f, Turn = 0.75f;

    internal const int Tubes = 2, Rounds = 600;
    internal const float TubeSpeed = 14f, TorpedoRange = 4500f, FiringRange = 4000f, GunRange = 1500f;

    // Seconds from 0 to 1 for each drive, in the order of the enum.
    internal static readonly float[] Seconds = { 3f, 2f, 1f, 1.5f, 0.8f, 0.6f, 1.5f, 0.5f, 1.5f };

    // Name in the bundle, the part of the stock patrol boat that does its work, its share of the weight and of the lift, and the parts that flood with it.
    internal static readonly (string Name, string Donor, float Weight, float Lift, string Beside)[] Parts =
    {
        ("mid", "", 0.42f, 0.44f, "bow stern"),
        ("bow", "bow", 0.18f, 0.24f, "mid"),
        ("stern", "stern", 0.32f, 0.32f, "mid"),
        ("cover", "bridge", 0.08f, 0f, ""),
    };

    // What a joint hangs on, and its moves in the order they add up: a turn in degrees or a shift in metres along an axis at 1.
    internal readonly struct Step
    {
        internal readonly bool Turn;
        internal readonly float X, Y, Z, Amount;
        internal readonly CommaDrive By;
        internal Step(bool turn, float x, float y, float z, float amount, CommaDrive by) { Turn = turn; X = x; Y = y; Z = z; Amount = amount; By = by; }
    }

    internal static readonly (string Name, string On, Step Move)[] Joints =
    {
        ("tube_p", "stern", new Step(true, 0, 1, 0, -16f, CommaDrive.Tubes)),
        ("tube_s", "stern", new Step(true, 0, 1, 0, 16f, CommaDrive.Tubes)),
        ("cap_p", "tube_p", new Step(true, 1, 0, 0, -110f, CommaDrive.Caps)),
        ("cap_s", "tube_s", new Step(true, 1, 0, 0, -110f, CommaDrive.Caps)),
        ("mast", "cover", new Step(true, 1, 0, 0, 90f, CommaDrive.Mast)),
        ("radar", "mast", new Step(true, 0, 0, 1, -360f, CommaDrive.Radar)),
        ("gunlift", "bow", new Step(false, 0, 1, 0, 0.46f, CommaDrive.Gun)),
        ("hook", "bow", new Step(true, 1, 0, 0, 165f, CommaDrive.Hook)),
        ("nozzle_p", "stern", new Step(true, 0, 1, 0, -25f, CommaDrive.Steer)),
        ("nozzle_s", "stern", new Step(true, 0, 1, 0, -25f, CommaDrive.Steer)),
        ("bucket_p", "nozzle_p", new Step(true, 1, 0, 0, 180f, CommaDrive.Reverse)),
        ("bucket_s", "nozzle_s", new Step(true, 1, 0, 0, 180f, CommaDrive.Reverse)),
        ("tab_p", "stern", new Step(true, 1, 0, 0, -12f, CommaDrive.Tabs)),
        ("tab_s", "stern", new Step(true, 1, 0, 0, -12f, CommaDrive.Tabs)),
    };

    internal static float Shown(CommaDrive drive, float at) => drive is CommaDrive.Radar or CommaDrive.Steer ? at : CaretLayout.Ease(at);
}
