using BoscaliSummer.Core.Math;
using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures and rules of the FS-76 Black Kite, a faceted stealth fighter whose fins fold flat to hide it. Positions are metres
/// in the aircraft's own frame: x to starboard, y up from the chine, z ahead of the balance point.</summary>
internal static class Fs76Domain
{
    public const string JsonKey = "BS_FS76BlackKite";
    public const string Code = "FS-76";
    public const string UnitName = "FS-76 Black Kite";
    public const string Subsystem = "fs76";
    public const string DonorKey = "Multirole1";
    public const int PrefabHash = 0x42534653; // "BSFS"

    public const string BundleName = "BoscaliSummer.FS76BlackKite.fs76-black-kite.bundle";
    public const string MapIconAsset = "BoscaliSummer.FS76BlackKite.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.FS76BlackKite.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.FS76BlackKite.AirframeDiagram";
    public const string RigAssetName = "FS76Rig";

    public const float LengthM = 18.22f, SpanM = 11.80f, HeightM = 3.86f;
    public const float ChineHeight = 1.90f; // of the aircraft's origin above the ground, on loaded wheels
    public const float EmptyKg = 13500f, FuelKg = 6060f, MaxKg = 22400f;
    public const float MaxSpeedMs = 333f, StallKmh = 270f;
    // Approach and landing at full weight. Measured: 20.7 t fly level at 100 m/s only with the nose 15 degrees up.
    public const float TakeoffSpeed = 95f, TakeoffDistance = 653f, ApproachSpeed = 120f, LandingSpeed = 110f;
    // The controls are tuned to the corner speed. AI pilots fight and circle at theirs, which is that of the game's fighters.
    public const float CornerSpeed = 156f, AiCornerSpeed = 180f, TurningRadius = 1500f, Maneuverability = 7f;
    public const float ValueM = 168f;
    public const int Flares = 64;

    // ---- parts ----

    public const string EnginePart = "engine"; // the HUD's gauges look for parts named engine_L and engine_R

    internal readonly struct PartSpec
    {
        public readonly string Name, Parent;
        public readonly float Kg, X, Y, Z, WingArea, JointN;

        public PartSpec(string name, string parent, float kg, float x, float y, float z, float wingArea, float jointN)
        {
            Name = name; Parent = parent; Kg = kg; X = x; Y = y; Z = z; WingArea = wingArea; JointN = jointN;
        }
    }

    // Entries off the centreline are the starboard half of a pair. Each part sits at its quarter chord, because the game puts the
    // lift there in one physics mode and at the centre of mass in the other. Areas add up to the measured outline; the trailing-edge
    // parts hold what a flap of their size commands, taken from the panel in front of them.
    private static readonly PartSpec[] Layout =
    {
        new("Fuselage_M", null, 3620f, 0f, .15f, 2.50f, 13.99f, 0f),
        new("Fuselage_F", "Fuselage_M", 1300f, 0f, .10f, 6.10f, 7.60f, 980000f),
        new("Fuselage_A", "Fuselage_M", 3080f, 0f, .15f, -1.90f, 31.57f, 980000f),
        new(EnginePart, "Fuselage_A", 1250f, .62f, 0f, -3.20f, 0f, 980000f),
        new("Wing", "Fuselage_M", 950f, 3.50f, -.10f, .30f, 8.92f, 980000f),
        new("Elevon", "Wing", 80f, 4.86f, -.19f, -2.45f, 3.00f, 620000f),
        new("Fin", "Wing", 400f, 2.56f, .30f, -2.45f, 5.38f, 620000f),
        new("Ruddervator", "Fin", 70f, 2.83f, .43f, -4.75f, 2.80f, 620000f),
    };

    public static readonly PartSpec[] Parts = Expand();

    private static PartSpec[] Expand()
    {
        bool Paired(string name) => name != null && Array.Exists(Layout, p => p.Name == name && p.X != 0f);
        var all = new List<PartSpec>();
        foreach (PartSpec p in Layout)
        {
            if (p.X == 0f) { all.Add(p); continue; }
            foreach (float side in new[] { 1f, -1f })
            {
                string tag = side > 0f ? "_R" : "_L";
                all.Add(new PartSpec(p.Name + tag, Paired(p.Parent) ? p.Parent + tag : p.Parent, p.Kg, side * p.X, p.Y, p.Z, p.WingArea, p.JointN));
            }
        }
        return all.ToArray();
    }

    public static readonly (string part, float kg)[] Tanks =
        { ("Fuselage_M", 2000f), ("Fuselage_A", 1820f), ("Wing_L", 1120f), ("Wing_R", 1120f) };

    // Angle of attack, lift and drag of the whole blended body; mirrored for negative angles. The sharp edges make vortex lift, so
    // the curve bends over late and costs a lot of drag.
    public static readonly float[] FoilDeg = { 0f, 2.5f, 5f, 7.5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .084f, .168f, .252f, .337f, .50f, .67f, .83f, .98f, 1.10f, 1.12f, .95f, 0f, 0f };
    public static readonly float[] FoilDrag = { .0093f, .0117f, .019f, .032f, .050f, .105f, .21f, .34f, .52f, .74f, .93f, 1.15f, 1.70f, .05f };

    public const float SurfaceTravel = 25f, SplitTravel = 35f; // degrees, as in the rig table
    public const float ElevonPitch = 20f, ElevonRoll = 16f;
    public const float Weathervane = .05f; // yaw command per degree of sideslip
    public const float SplitDrag = .8f / SplitTravel;          // one open elevon pulls 0.8 rho v2

    // ---- engines: two buried turbofans without afterburner ----

    public const float ThrustN = 82000f;
    public const float ThrustFadeSpeed = 296f; // m/s; the game takes 5 % off for every 1 % above it
    public const float FuelIdle = .16f, FuelFull = 1.69f; // kg/s each
    public const float JetPitch = 14f, JetYaw = 8f; // degrees the deck flaps and the slot vanes turn the exhaust
    public static readonly float[] ThrustAltitude = { 0f, 5000f, 9000f, 11000f, 13000f, 16750f, 20000f };
    public static readonly float[] ThrustShare = { 1f, .74f, .52f, .42f, .31f, .16f, .05f };

    // ---- fins: flat hides the aircraft, raised fights ----

    public const float FinTravel = 56.7f, FinAnhedral = 3.7f, FoldSeconds = 2.5f;
    public const float FightG = 9f, KiteG = 4f;
    private const float RaiseBelow = 140f, FoldAbove = 155f, HardG = 2f, HoldSeconds = 5f, Rolling = .5f;

    /// <summary>Whether a turn pulls more than 2 g on top of level flight: flat fins allow 3, so the pilot can ask for them.
    /// A fast roll shows pitch rate of its own, and fins that move in its middle shake the aircraft.</summary>
    public static bool HardTurn(float pitchRate, float rollRate, float speed) =>
        Math.Abs(rollRate) < Rolling && Math.Abs(pitchRate) * speed > HardG * 9.81f;

    /// <summary>Whether the automatic wants the fins up: on the ground, with the wheels out, slow, and for as long as the fight lasts.</summary>
    public static bool FinsWanted(bool raised, bool grounded, bool gearDown, float airspeed, float sinceHardTurn) =>
        grounded || gearDown || airspeed < (raised ? FoldAbove : RaiseBelow) || sinceHardTurn < HoldSeconds;

    public static float LoadLimit(float fins) => Lerp(KiteG, FightG, fins);

    /// <summary>Angle of a fin above the horizon, degrees.</summary>
    public static float FinAngle(float fins) => fins * FinTravel - FinAnhedral;

    // ---- tail ----

    /// <summary>The tail touches the runway 13 degrees nose up on the main wheels.</summary>
    public const float NoseUpMost = 10.5f;

    /// <summary>Tail strike protection near the ground: the pitch command (nose up is negative) may ask for no more nose-up rate
    /// than what is left of the clearance allows.</summary>
    public static float TailGuard(float command, float noseDeg, float fullRate) =>
        Math.Max(command, Clamp((noseDeg - NoseUpMost) * .8f * (float)(Math.PI / 180.0) / Math.Max(fullRate, .1f), -1f, 1f));

    // ---- radar size ----

    public const float RadarFlat = .0004f, RadarRaised = .0012f, RadarDoor = .006f, RadarReflectors = .05f;

    /// <summary>Radar size for a pose. The door only shows while it turns: both of its faces are absorber.</summary>
    public static float RadarSize(float fins, float door, bool reflectors) =>
        (door > .01f && door < .99f ? RadarDoor : Lerp(RadarFlat, RadarRaised, fins)) + (reflectors ? RadarReflectors : 0f);

    // ---- gear ----

    internal readonly struct GearSpec
    {
        public readonly float Radius, Width, Travel, Sag, Spring, Damping, MaxCompression, ContactArea, FoldDeg;
        public GearSpec(float radius, float width, float travel, float sag, float spring, float damping, float maxCompression,
            float contactArea, float foldDeg)
        {
            Radius = radius; Width = width; Travel = travel; Sag = sag; Spring = spring; Damping = damping;
            MaxCompression = maxCompression; ContactArea = contactArea; FoldDeg = foldDeg;
        }
    }

    // Sag: how far the leg is already compressed in the modelled pose. The nose leg swings forward, the main legs aft.
    // A leg pressed past MaxCompression breaks: the damping lets these short legs take a landing as hard as the FS-12's.
    public static readonly GearSpec NoseGear = new(.27f, .20f, .36f, .09f, 390000f, 100000f, .34f, .03f, -95f);
    public static readonly GearSpec MainGear = new(.36f, .28f, .40f, .12f, 800000f, 120000f, .38f, .05f, 96.5f);
    public const float GearSeconds = 5f;

    /// <summary>Nose wheel lock that keeps a turn under 0.5 g.</summary>
    public static float NoseSteerLock(float speed)
    {
        const float wheelbase = 4.50f;
        float v = Math.Max(Math.Abs(speed), .1f);
        return Clamp((float)(Math.Atan(.5 * Scalar.Pull * wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 45f);
    }

    // ---- stores: they hang under a door that turns over ----

    public const float DoorSeconds = 1.4f;
    public const float BayX = .35f, RailX = .71f, DoorSkin = .07f, BayRadius = .85f, BayLength = 4.10f;
    public const int BaySet = 0, RailSet = 1;

    internal readonly struct Store
    {
        public readonly string Key;
        public readonly float Kg, W, H, L; // loaded mass and box of the game's own mount
        public Store(string key, float kg, float w, float h, float l) { Key = key; Kg = kg; W = w; H = h; L = l; }
    }

    public static readonly Store[] BayStores =
    {
        new("bomb_500_glide_internalx1", 500f, .45f, .51f, 4.07f),
        new("bomb_500_internal", 500f, .42f, .44f, 2.73f),
        new("bomb_250_glide_internalx2", 540f, .64f, .34f, 2.25f),
        new("bomb_glide1_quad_inernal", 500f, .55f, .28f, 3.60f), // the game's own spelling
        new("bomb_cluster1_single_internal", 500f, .44f, .48f, 2.43f),
        new("AGM_heavy_internal", 250f, .49f, .49f, 2.47f),
        new("AShM2_internal_single", 480f, .59f, .37f, 3.79f),
        new("AAM2_double_internal", 320f, .68f, .33f, 3.63f),
        new("AAM4_double_internal_compact", 400f, .68f, .28f, 3.64f),
        new("AAM1_double_internal", 200f, .65f, .35f, 2.87f),
        new("nuclearBomb1_internal", 320f, .37f, .37f, 3.60f),
    };

    public static readonly Store[] RailStores = { new("AAM3_single_internal", 90f, .23f, .23f, 2.55f) };

    internal readonly struct Preset
    {
        public readonly string Name, Bay, Rail;
        public Preset(string name, string bay, string rail) { Name = name; Bay = bay; Rail = rail; }
    }

    // The first one is what a new pilot finds loaded.
    public static readonly Preset[] Presets =
    {
        new("STRIKE", "bomb_500_glide_internalx1", "AAM3_single_internal"),
        new("AIR", "AAM4_double_internal_compact", "AAM3_single_internal"),
        new("STANDOFF", "AShM2_internal_single", "AAM3_single_internal"),
        new("SWARM", "bomb_glide1_quad_inernal", "AAM3_single_internal"),
    };

    // ---- rig: what moves the model's joints; sided names read their side from the node ----

    internal enum Drive
    {
        Fins, Needles, Reflectors, VanesL, VanesR, ElevonL, ElevonR, SplitL, SplitR, RuddervatorL, RuddervatorR, DeckL, DeckR,
        Throttle, PedalL, PedalR, GearLever, Count,
    }

    /// <summary>Drive of a term in the model's rig table, or -1 where one of the game's own components moves the joint.</summary>
    public static int DriveFor(string by, string node)
    {
        bool left = node.EndsWith("_L", StringComparison.Ordinal);
        switch (by)
        {
            case "fins": return (int)Drive.Fins;
            case "probes": return (int)Drive.Needles;
            case "reflect": return (int)Drive.Reflectors;
            case "vanes": return (int)(left ? Drive.VanesL : Drive.VanesR);
            case "elevon": return (int)(left ? Drive.ElevonL : Drive.ElevonR);
            case "split": return (int)(left ? Drive.SplitL : Drive.SplitR);
            case "ruddervator": return (int)(left ? Drive.RuddervatorL : Drive.RuddervatorR);
            case "deck": return (int)(left ? Drive.DeckL : Drive.DeckR);
            case "throttle": return (int)Drive.Throttle;
            case "pedals": return (int)(left ? Drive.PedalL : Drive.PedalR);
            case "gear": return node == "GearLever" ? (int)Drive.GearLever : -1;
            case "bay": case "door": case "canopy": case "spin": case "stick": return -1;
            default: throw new ArgumentException("FS-76 has no drive " + by);
        }
    }

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
}
