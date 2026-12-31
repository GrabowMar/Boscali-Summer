using System;

namespace BoscaliSummer.Features.World.Domain;

// Everything on a Caret that is driven, each by one number: 0 as she lies in harbour, 1 at the end of its travel. Carousel counts
// half turns and the two indexes count tubes.
internal enum Drive
{
    Flap, Shot, Deflector, Lift, Carousel, Fetch, Lane, Feed, Spread, Nets, Arm, Reach, Approach, Return, DoorP, DoorS, TorpedoP, TorpedoS, IndexP, IndexS,
    Kneel, Gate, Ramps, Boat1, Boat2, Boat3, Swarm, Tip, Cells, RunOut, Mast, Fins, Radar, ScrewP, ScrewS, Count,
}

// The numbers of the Caret class drone carrier that are not in her bundle, from her blueprint (nomodkit docs/design/caret/tools/caret.py).
// Metres; x to starboard, y up, z forward from the ship's origin, which lies amidships and Freeboard over the waterline.
internal static class CaretLayout
{
    internal const string Key = "BS_Caret";
    internal const float Freeboard = 5f, Mass = 1008000f, CentreOfMassY = -1.5f, Deck = 3f, Table = -0.9f;

    // How far under water the game must count a leg at the drawn draught, how far she kneels, and how far out from her middle the legs
    // lift: less than they stand, or she would snap upright like a cork.
    internal const float Under = 0.42f, KneelDepth = 1.4f, LeverAcross = 0.5f, LeverAlong = 0.7f;

    // Seconds from 0 to 1 for each drive, in the order of the enum; for Carousel and the indexes one half turn or tube.
    internal static readonly float[] Seconds =
    {
        7f, 0.8f, 4f, 11f, 14f, 7f, 3f, 5f, 4f, 6f, 10f, 6f, 12f, 8f, 5f, 5f, 6f, 6f, 1.5f, 1.5f,
        25f, 14f, 10f, 8f, 8f, 8f, 5f, 4f, 1f, 3f, 12f, 1f, 2f, 1f, 1f,
    };

    // Name in the bundle, the part of the stock corvette that does its work, its share of the weight, of the lift under way, of the lift
    // it adds once it is in the water, and the parts that flood with it.
    internal static readonly (string Name, string Donor, float Weight, float Lift, float Reserve, string Beside)[] Parts =
    {
        ("mid", "", 0.26f, 0f, 0.35f, "prow stern"),
        ("prow", "bow1", 0.13f, 0f, 0.15f, "mid"),
        ("stern", "stern1", 0.13f, 0f, 0.15f, "mid"),
        ("leg_fp", "sideL", 0.12f, 0.25f, 0f, ""),
        ("leg_fs", "sideR", 0.12f, 0.25f, 0f, ""),
        ("leg_ap", "stern2", 0.12f, 0.25f, 0f, ""),
        ("leg_as", "bow2", 0.12f, 0.25f, 0f, ""),
    };

    // What a joint hangs on, and its moves in the order they add up: a turn in degrees or a shift in metres along an axis at 1. Pivots are
    // the origins of the objects in the bundle.
    internal readonly struct Step
    {
        internal readonly bool Turn;
        internal readonly float X, Y, Z, Amount;
        internal readonly Drive By;
        internal Step(bool turn, float x, float y, float z, float amount, Drive by) { Turn = turn; X = x; Y = y; Z = z; Amount = amount; By = by; }
    }

    private static Step Turn(float x, float y, float z, float degrees, Drive by) => new Step(true, x, y, z, degrees, by);
    private static Step Shift(float x, float y, float z, float metres, Drive by) => new Step(false, x, y, z, metres, by);

    internal static readonly (string Name, string On, Step[] Steps)[] Joints =
    {
        ("flap", "prow", new[] { Turn(1, 0, 0, -12f, Drive.Flap) }),
        ("deflector", "stern", new[] { Turn(1, 0, 0, 55f, Drive.Deflector) }),
        ("lift", "mid", new[] { Shift(0, 1, 0, Table - Deck, Drive.Lift) }),
        ("shuttle", "lift", new[] { Shift(0, 0, 1, Stroke, Drive.Shot) }),
        ("feeder", "mid", new[] { Shift(1, 0, 0, CatX - Lane, Drive.Feed), Shift(1, 0, 0, OuterLane - Lane, Drive.Lane), Shift(0, 0, 1, HubZ - CatZ, Drive.Fetch) }),
        ("carousel", "mid", new[] { Turn(0, 1, 0, -180f, Drive.Carousel) }),
        ("gate", "stern", new[] { Turn(1, 0, 0, 100f, Drive.Gate) }),
        ("arm", "stern", new[] { Turn(0, 1, 0, -90f, Drive.Arm), Turn(1, 0, 0, -26f, Drive.Arm) }),
        ("tele", "arm", new[] { Shift(0, 0, 1, 4f, Drive.Reach) }),
        ("rail", "tele", new[] { Turn(0, 1, 0, 90f, Drive.Arm), Turn(0, 0, 1, 26f, Drive.Arm) }),
        ("swarmlift", "stern", new[] { Shift(0, 1, 0, 2.4f, Drive.Swarm) }),
        ("swarm", "swarmlift", new[] { Turn(1, 0, 0, 40f, Drive.Tip) }),
        ("vls_in", "prow", new[] { Turn(0, 0, 1, 105f, Drive.Cells) }),
        ("vls_out", "prow", new[] { Turn(0, 0, 1, -105f, Drive.Cells) }),
        ("mast", "mid", new[] { Shift(0, 1, 0, 3.6f, Drive.Mast) }),
        ("radar", "mid", new[] { Turn(0, 1, 0, -360f, Drive.Radar) }),
        ("net_p", "mid", new[] { Turn(0, 0, 1, 95f, Drive.Nets) }),
        ("net_s", "mid", new[] { Turn(0, 0, 1, -95f, Drive.Nets) }),
        ("door_p", "mid", new[] { Turn(0, 0, 1, -112f, Drive.DoorP) }),
        ("door_s", "mid", new[] { Turn(0, 0, 1, 112f, Drive.DoorS) }),
        ("cradle_p", "mid", new[] { Shift(1, 0, 0, -1.3f, Drive.TorpedoP), Turn(0, 1, 0, -35f, Drive.TorpedoP) }),
        ("cradle_s", "mid", new[] { Shift(1, 0, 0, 1.3f, Drive.TorpedoS), Turn(0, 1, 0, 35f, Drive.TorpedoS) }),
        ("drum_p", "cradle_p", new[] { Turn(0, 0, 1, -60f, Drive.IndexP) }),
        ("drum_s", "cradle_s", new[] { Turn(0, 0, 1, -60f, Drive.IndexS) }),
        ("prop_p", "leg_ap", new[] { Turn(0, 0, 1, 360f, Drive.ScrewP) }),
        ("prop_s", "leg_as", new[] { Turn(0, 0, 1, -360f, Drive.ScrewS) }),
        ("fin_fp", "leg_fp", new[] { Turn(1, 0, 0, -20f, Drive.Fins) }),
        ("fin_fs", "leg_fs", new[] { Turn(1, 0, 0, -20f, Drive.Fins) }),
        ("fin_ap", "leg_ap", new[] { Turn(1, 0, 0, 20f, Drive.Fins) }),
        ("fin_as", "leg_as", new[] { Turn(1, 0, 0, 20f, Drive.Fins) }),
        ("ramp_1", "stern", new[] { Turn(1, 0, 0, -RampDrop, Drive.Ramps) }),
        ("ramp_2", "stern", new[] { Turn(1, 0, 0, -RampDrop, Drive.Ramps) }),
        ("ramp_3", "stern", new[] { Turn(1, 0, 0, -RampDrop, Drive.Ramps) }),
    };

    // The rams: which joints or parts their two ends are pinned to. Each half has its origin on its own pin and points at the other's.
    internal static readonly (string Name, string Foot, string Head, Drive[] By)[] Rams =
    {
        ("ram_flap", "prow", "flap", new[] { Drive.Flap }),
        ("ram_gate_p", "stern", "gate", new[] { Drive.Gate }),
        ("ram_gate_s", "stern", "gate", new[] { Drive.Gate }),
        ("ram_tip_p", "swarmlift", "swarm", new[] { Drive.Tip }),
        ("ram_tip_s", "swarmlift", "swarm", new[] { Drive.Tip }),
        ("ram_door_p1", "mid", "door_p", new[] { Drive.DoorP }),
        ("ram_door_p2", "mid", "door_p", new[] { Drive.DoorP }),
        ("ram_door_s1", "mid", "door_s", new[] { Drive.DoorS }),
        ("ram_door_s2", "mid", "door_s", new[] { Drive.DoorS }),
    };

    // Catapult: where the drone stands on the shuttle, which is also the middle of the lift, and how far and how fast it is thrown.
    internal const float CatX = -8.75f, CatZ = -10.15f, Stroke = 28.5f, CatSpeed = 85f;
    // The hub of the carousel, the two lanes to port of it where the feeder runs under the drones, and the wheels' depth under a drone's middle.
    // Four stand side by side: stations 0 and 1 over the lanes, 2 and 3 opposite them, tail first, until the table has turned round.
    internal const float HubZ = 7.9f, Lane = -1.6f, OuterLane = -4.75f, Stance = 1.25f;
    internal const int Lanes = 2, Stations = 2 * Lanes, DrumTubes = 6, Boats = 3, BoatTubes = 2;
    // Where a tube of a drum is loosed: straight under the drum's axis, at the mouth.
    internal const float DrumX = 9.9f, TubeY = 0.18f, TubeMouth = 3.7f, TubeSpeed = 14f;
    internal const float RampDrop = 13f, BoatSlide = 6.35f, BoatAstern = 13f, BoatMiddle = -6.9f, BoatKeel = 0.16f;

    // The scissor under the lift: its legs carry the underside of the platform.
    private const float ScissorFoot = -1.38f, ScissorLength = 7.3f;
    internal static float ScissorDegrees(float lift) =>
        (float)(Math.Asin((Deck + (Table - Deck) * lift - 0.28f - ScissorFoot) / ScissorLength) * 180.0 / Math.PI);
    internal static float ScissorMiddle(float lift) => (Deck + (Table - Deck) * lift - 0.28f + ScissorFoot) / 2f;

    internal static float Ease(float t) => t <= 0f ? 0f : t >= 1f ? 1f : t * t * (3f - 2f * t);

    // How much of the way each drive has gone in the picture. The shuttle gathers speed; what turns for ever does not slow down.
    internal static float Shown(Drive drive, float at) => drive switch
    {
        Drive.Shot => at * at,
        Drive.Carousel or Drive.IndexP or Drive.IndexS => (float)Math.Floor(at) + Ease(at - (float)Math.Floor(at)),
        Drive.Fins or Drive.Radar or Drive.ScrewP or Drive.ScrewS => at,
        _ => Ease(at),
    };

    // Extra weight that sets her down by KneelDepth, as a share of her own. reach: half the height of a leg, which is what the game floats it by.
    internal static float KneelLoad(float reach) => KneelDepth / reach / Under;
}
