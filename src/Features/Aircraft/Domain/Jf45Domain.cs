using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures and rules of the JF-45 Lanner, the militias' twin-engine fighter-bomber for short, broken strips. From the design
/// (nomodkit mods/boscalisummer/docs/design/jf45-lanner). Positions are metres in the aircraft's own frame: x to starboard, y up from
/// the wing roots' height, z ahead of the balance point.</summary>
internal static class Jf45Domain
{
    public const string JsonKey = "BS_JF45Lanner";
    public const string Code = "JF-45";
    public const string UnitName = "JF-45 Lanner";
    public const string Subsystem = "jf45";
    public const string DonorKey = "Fighter1";
    public const int PrefabHash = 0x42534A35; // "BSJ5"

    public const string BundleName = "BoscaliSummer.JF45Lanner.jf45-lanner.bundle";
    public const string InternalsBundleName = "BoscaliSummer.JF45Lanner.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.JF45Lanner.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.JF45Lanner.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.JF45Lanner.AirframeDiagram";

    public const float LengthM = 16.50f, SpanM = 11.20f, HeightM = 4.42f;
    public const float OriginHeight = 1.95f; // above the ground, on loaded wheels
    public const float EmptyKg = 10700f, FuelKg = 4800f, MaxKg = 23500f;
    public const float MaxSpeedMs = 566f; // Mach 1.92 at 11 km
    public const float StallKmh = 225f, TakeoffSpeed = 82f, TakeoffDistance = 450f, ApproachSpeed = 88f, LandingSpeed = 78f;
    public const float CornerSpeed = 155f, AiCornerSpeed = 180f, TurningRadius = 1300f, Maneuverability = 8f;
    public const float GLimit = 8f, AlphaLimit = 26f;
    public const float ValueM = 54f, ArmorTier = 1f;

    // ---- parts ----

    public const string EnginePart = "engine"; // the HUD's gauges look for parts named engine_L and engine_R

    internal readonly struct PartSpec
    {
        public readonly string Name, Parent;
        public readonly float Kg, X, Y, Z, WingArea, JointN, ArmourMm;

        public PartSpec(string name, string parent, float kg, float x, float y, float z, float wingArea, float jointN, float armourMm)
        {
            Name = name; Parent = parent; Kg = kg; X = x; Y = y; Z = z; WingArea = wingArea; JointN = jointN; ArmourMm = armourMm;
        }
    }

    // Entries off the centreline are the starboard half of a pair. Each part sits at its quarter chord, because the game puts the lift there
    // in one physics mode and at the centre of mass in the other. The hull parts hold the wing's reference area between the roots; the
    // elevons hold what a flap of their size commands, taken from the panel in front of them.
    private static readonly PartSpec[] Layout =
    {
        new("Fuselage_M", null, 3130f, 0f, .05f, .85f, 19.60f, 0f, 0f),
        new("Fuselage_F", "Fuselage_M", 1980f, 0f, .05f, 4.50f, 3.00f, 980000f, 10f),
        new("Radome", "Fuselage_F", 380f, 0f, -.40f, 6.60f, .60f, 620000f, 0f),
        new("Fuselage_A", "Fuselage_M", 900f, 0f, .05f, -4.30f, 2.40f, 980000f, 4f),
        new(EnginePart, "Fuselage_A", 1250f, .88f, -.17f, -3.95f, 0f, 980000f, 8f),
        new("Wing", "Fuselage_M", 470f, 2.45f, -.12f, -.45f, 6.80f, 980000f, 3f),
        new("WingTip", "Wing", 125f, 4.45f, -.19f, -2.35f, 2.90f, 620000f, 0f),
        new("ElevonIn", "Wing", 55f, 2.65f, -.14f, -3.40f, 2.50f, 620000f, 0f),
        new("ElevonOut", "WingTip", 35f, 4.40f, -.19f, -3.70f, 1.05f, 620000f, 0f),
        new("Canard", "Fuselage_F", 95f, 1.55f, .30f, 4.02f, 1.48f, 620000f, 0f),
        new("VTail", "Fuselage_A", 125f, 1.85f, 1.32f, -6.05f, 3.80f, 620000f, 0f),
    };

    public const float FinCant = 60f; // of the fins' own lift against the aircraft's up, degrees

    public static readonly PartSpec[] Parts = Expand(Layout);

    internal static PartSpec[] Expand(PartSpec[] layout)
    {
        bool Paired(string name) => name != null && Array.Exists(layout, p => p.Name == name && p.X != 0f);
        var all = new List<PartSpec>();
        foreach (PartSpec p in layout)
        {
            if (p.X == 0f) { all.Add(p); continue; }
            foreach (float side in new[] { 1f, -1f })
            {
                string tag = side > 0f ? "_R" : "_L";
                all.Add(new PartSpec(p.Name + tag, Paired(p.Parent) ? p.Parent + tag : p.Parent, p.Kg, side * p.X, p.Y, p.Z, p.WingArea, p.JointN, p.ArmourMm));
            }
        }
        return all.ToArray();
    }

    public static readonly (string part, float kg)[] Tanks =
        { ("Fuselage_M", 2800f), ("Fuselage_A", 700f), ("Wing_L", 650f), ("Wing_R", 650f) };

    // Angle of attack, lift and drag of the whole cranked wing and body; mirrored for negative angles. The strakes hold the flow late.
    public static readonly float[] FoilDeg = { 0f, 2.5f, 5f, 7.5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .136f, .272f, .405f, .535f, .77f, .97f, 1.13f, 1.25f, 1.30f, 1.22f, .95f, 0f, 0f };
    public static readonly float[] FoilDrag = { .020f, .0228f, .031f, .045f, .065f, .135f, .24f, .39f, .58f, .80f, 1.0f, 1.25f, 1.70f, .05f };

    public const float SurfaceTravel = 25f; // elevons, either way
    public const float InnerPitch = 15f, InnerRoll = 10f, OuterPitch = 10f, OuterRoll = 15f;
    public const float CanardPitch = 12f, FinYaw = 14f, FinPitch = 4f;

    // ---- engines: two turbofans behind flat nozzles that turn up and down ----

    public const float DryThrustN = 60000f, WetThrustN = 95000f;
    public const float JetPitch = 18f;
    public const float NozzleW = .74f, NozzleH = .46f; // of the flame between the flaps
    public const float FlapOpenDeg = 3.4f; // each flap, in reheat

    // ---- landing: brake chute, foreplanes as air brakes ----

    internal enum Chute { Packed, Out, Cut }

    public const float ChuteMaxSpeed = 320f / 3.6f, ChuteMinSpeed = 25f, ChuteCutSpeed = 55f / 3.6f;
    public const float ChuteDragArea = 12.2f;  // 5 m ribbon chute, drag coefficient 0.62
    public const float CanardDragArea = 3.3f;  // both foreplanes 60 degrees down
    public const float CanardBrake = 60f;
    private const float Idle = .1f, Go = .4f, Braking = .4f, RepackHeight = 30f;

    /// <summary>What the brake chute does next. One chute per landing: it opens under braking, falls off when slow or when the pilot goes
    /// around, and is packed again once the aircraft has flown.</summary>
    public static Chute NextChute(Chute now, bool rolling, float height, float speed, float throttle, float brake) => now switch
    {
        Chute.Packed when rolling && speed < ChuteMaxSpeed && speed > ChuteMinSpeed && throttle < Idle && brake > Braking => Chute.Out,
        Chute.Out when !rolling || speed < ChuteCutSpeed || throttle > Go => Chute.Cut,
        Chute.Cut when height > RepackHeight => Chute.Packed,
        _ => now,
    };

    /// <summary>Whether the foreplanes stand on edge to brake.</summary>
    public static bool CanardsBrake(bool rolling, float speed, float throttle, float brake) =>
        rolling && speed > 8f && throttle < Idle && brake > Braking;

    // ---- radar size ----

    public const float RadarClean = .042f, RadarPylons = .168f, RadarBay = .25f;

    /// <summary>Radar size without the stores, which the game adds itself: six bare pylons and the sight pod make it five times larger,
    /// with the heaviest load it comes to about 0.42.</summary>
    public static float RadarSize(int pylonPairs, bool bayOpen) => RadarClean + RadarPylons * pylonPairs / 3f + (bayOpen ? RadarBay : 0f);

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

    // Sag: how far the leg is already compressed in the modelled pose. The nose leg swings aft; the main legs turn about a leaning hinge
    // that lays the wheel flat beside the weapon bay.
    public static readonly GearSpec NoseGear = new(.27f, .41f, .32f, .09f, 300000f, 55000f, .30f, .04f, 98.2f);
    public static readonly GearSpec MainGear = new(.42f, .28f, .42f, .12f, 720000f, 135000f, .39f, .07f, 137.76f);
    public const float GearSeconds = 5f, MainAxleZ = -1.12f, Wheelbase = 6.62f;
    public const float DoorDeg = 95f, SlotDoorDeg = 92f, BayDoorDeg = 95f, BayDoorSpeed = 1.6f, LauncherDrop = .18f;
    public const float CanopyDeg = 66f, ChuteDoorDeg = 105f, LadderFoldDeg = 153.93f, LadderSlide = .72f;

    /// <summary>Nose wheel lock that keeps a turn under 0.5 g.</summary>
    public static float NoseSteerLock(float speed)
    {
        float v = Math.Max(Math.Abs(speed), .1f);
        return Clamp((float)(Math.Atan(.5 * 9.81 * Wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 50f);
    }

    /// <summary>The ladder folds up first and then slides together: angle share and slide share at <paramref name="stowed"/> 0 to 1.</summary>
    public static (float fold, float slide) Ladder(float stowed) =>
        (Clamp((stowed - .3f) / .7f, 0f, 1f), Clamp(stowed / .3f, 0f, 1f));

    // ---- stations: left and right pairs, except the gun. The bay holds missiles on its two launchers, or bombs under its roof. ----

    public const int GunSet = 0, BaySet = 1, BombSet = 2, InnerSet = 3, MiddleSet = 4, OuterSet = 5, TipSet = 6;
    public const float BayRoof = -.455f, BayZ = -.35f, BombX = .235f;
    public const float BayHalfWidth = .475f, BayDepth = .445f, BayLength = 4.20f, RailRise = .04f; // the mounts' own racks sink into the launchers

    private static readonly string[] Heavy =
    {
        "AGM_heavy_single", "AGM_heavy_double", "AGM1_quad", "AGM1_triple", "ARM1_single", "ARM2_single", "bomb_500_single", "bomb_500_glide_single",
        "bomb_250_glide_single", "bomb_250_glide_double", "bomb_cluster1_single", "bomb_penetrator1", "RocketPod1_triple", "Rocket2_4Pod", "ECMPod1", "VG_DropTank_Heavy",
    };

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(GunSet, "27 mm gun", "GunPosition", Array.Empty<byte>(), new[] { "gun_27mm_internal", "gun_20mm_internal_500" }),
        new(BaySet, "Weapon bay, missiles", "BayRail", new[] { (byte)BombSet }, new[] { "AAM4_single", "AAM2_single_internal", "AAM3_single_internal", "AAM1_single" }),
        new(BombSet, "Weapon bay, bombs", "BayRoof", new[] { (byte)BaySet }, new[] { "bomb_500_internal", "nuclearBomb1_internal" }),
        new(InnerSet, "Inner pylons", "Hardpoint_In", Array.Empty<byte>(), Heavy),
        new(MiddleSet, "Middle pylons", "Hardpoint_Mid", Array.Empty<byte>(), new[]
        {
            "ARM1_single", "ARM2_single", "AGM_heavy_single", "AGM1_double", "AGM1_quad", "bomb_500_single", "bomb_500_glide_single", "bomb_250_glide_single",
            "bomb_250_glide_double", "bomb_125_double", "bomb_cluster1_single", "RocketPod1_single", "RocketPod1_triple", "AAM4_single", "AAM2_single", "ECMPod1",
        }),
        new(OuterSet, "Outer pylons", "Hardpoint_Out", Array.Empty<byte>(), new[]
        {
            "AAM4_single", "AAM2_single", "AAM3_single", "AAM1_single", "AAM1_double", "AGM1_single", "AGM1_double", "ARM1_single", "RocketPod1_single", "bomb_250_glide_single",
        }),
        new(TipSet, "Wing tip rails", "Hardpoint_Tip", Array.Empty<byte>(), new[] { "AAM1_single", "AAM3_single" }),
    };

    internal readonly struct Preset
    {
        public readonly string Name;
        public readonly float Fuel;
        public readonly string[] Keys; // one per station
        public Preset(string name, float fuel, params string[] keys) { Name = name; Fuel = fuel; Keys = keys; }
    }

    // The first one is what a new pilot finds loaded.
    public static readonly Preset[] Presets =
    {
        new("SCRAMBLE", .65f, "gun_27mm_internal", "AAM4_single", null, "bomb_250_glide_single", null, null, "AAM1_single"),
        new("CAP", 1f, "gun_27mm_internal", "AAM4_single", null, null, null, null, "AAM1_single"),
        new("SEAD", 1f, "gun_27mm_internal", "AAM4_single", null, "bomb_250_glide_single", "ARM1_single", null, "AAM1_single"),
        new("STRIKE", 1f, "gun_27mm_internal", null, "bomb_500_internal", "AGM_heavy_double", "bomb_500_glide_single", "AAM4_single", "AAM1_single"),
    };

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
}
