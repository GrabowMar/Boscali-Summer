using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures and rules of the KR-41 Koshchei-II, a single-engine stealth air superiority fighter. From the design
/// (nomodkit mods/boscalisummer/docs/design/kr41-koshchei). Positions are metres in the aircraft's own frame: x to starboard, y up from
/// the wing roots' height, z ahead of the balance point.</summary>
internal static class Kr41Domain
{
    public const string JsonKey = "BS_KR41Koshchei";
    public const string Code = "KR-41";
    public const string UnitName = "KR-41 Koshchei-II";
    public const string Subsystem = "kr41";
    public const string DonorKey = "Fighter1";
    public const int PrefabHash = 0x42534B41; // "BSKA"

    public const string BundleName = "BoscaliSummer.KR41Koshchei.kr41-koshchei.bundle";
    public const string InternalsBundleName = "BoscaliSummer.KR41Koshchei.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.KR41Koshchei.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.KR41Koshchei.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.KR41Koshchei.AirframeDiagram";

    public const float LengthM = 15.00f, SpanM = 11.84f, HeightM = 3.67f;
    public const float OriginHeight = 1.95f; // above the ground, on loaded wheels
    public const float EmptyKg = 9600f, FuelKg = 5600f, MaxKg = 24000f;
    public const float MaxSpeedMs = 639f; // 2300 km/h, high up
    public const float StallKmh = 230f, TakeoffSpeed = 92f, TakeoffDistance = 700f, ApproachSpeed = 88f, LandingSpeed = 78f;
    public const float CornerSpeed = 165f, AiCornerSpeed = 190f, TurningRadius = 1300f, Maneuverability = 9f;
    public const float GLimit = 9f, AlphaLimit = 26f;
    public const float ValueM = 98f, ArmorTier = 1f;
    public const int Rank = 3;
    public const float RadarRangeM = 85000f; // the brief's 320 km, brought down to the game's own fighters

    // ---- parts ----

    public const string EnginePart = "engine";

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
    // in one physics mode and at the centre of mass in the other. The hull parts hold the wing between the roots and the flat forebody; flaps
    // and ailerons hold what a surface of their size commands, taken from the panel in front of them. The tailplanes hold six sevenths of
    // their size: the game knows no downwash.
    private static readonly PartSpec[] Layout =
    {
        new("Fuselage_M", null, 3000f, 0f, .05f, .95f, 13.00f, 0f, 0f),
        new("Fuselage_F", "Fuselage_M", 1470f, 0f, .05f, 3.95f, 5.40f, 980000f, 10f),
        new("Radome", "Fuselage_F", 450f, 0f, -.20f, 6.90f, .60f, 620000f, 0f),
        new("Fuselage_A", "Fuselage_M", 850f, 0f, .0f, -4.00f, 1.00f, 980000f, 4f),
        new(EnginePart, "Fuselage_A", 1800f, 0f, -.10f, -3.90f, 0f, 980000f, 8f),
        new("Wing", "Fuselage_M", 480f, 2.46f, .06f, .10f, 7.40f, 980000f, 3f),
        new("WingTip", "Wing", 150f, 4.61f, -.04f, -1.15f, 2.55f, 620000f, 0f),
        new("Flap", "Wing", 65f, 2.76f, .03f, -1.98f, 1.60f, 620000f, 0f),
        new("Aileron", "WingTip", 55f, 4.57f, -.05f, -2.15f, 1.15f, 620000f, 0f),
        new("Stab", "Fuselage_A", 165f, 2.06f, -.18f, -4.91f, 2.94f, 620000f, 0f),
        new("VTail", "Fuselage_A", 100f, 1.38f, .91f, -4.14f, 2.63f, 620000f, 0f),
    };

    public const float FinCant = 60f; // of the fins' own lift against the aircraft's up, degrees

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
                all.Add(new PartSpec(p.Name + tag, Paired(p.Parent) ? p.Parent + tag : p.Parent, p.Kg, side * p.X, p.Y, p.Z, p.WingArea, p.JointN, p.ArmourMm));
            }
        }
        return all.ToArray();
    }

    public static readonly (string part, float kg)[] Tanks =
        { ("Fuselage_M", 2500f), ("Fuselage_A", 900f), ("Wing_L", 1100f), ("Wing_R", 1100f) };

    // Angle of attack, lift and drag of the whole wing and body; mirrored for negative angles. The edges of the forebody hold the flow late.
    public static readonly float[] FoilDeg = { 0f, 2.5f, 5f, 7.5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .135f, .268f, .40f, .525f, .75f, .94f, 1.08f, 1.18f, 1.20f, 1.12f, .90f, 0f, 0f };
    public static readonly float[] FoilDrag = { .0212f, .0240f, .032f, .046f, .067f, .138f, .25f, .40f, .59f, .81f, 1.0f, 1.25f, 1.70f, .05f };

    public const float StabPitch = 24f, StabRoll = 4f, AileronRoll = 22f, FinYaw = 14f, FinPitch = 4f;
    public const float FlapDeg = 20f, FlapSpeed = 12f; // the game lowers them with the wheels
    public const float AirbrakeDeg = 52f, AirbrakeDrag = .8f; // half its drag area, m2

    // ---- engine: one turbofan with reheat behind a round nozzle ----

    public const float DryThrustN = 120000f, WetThrustN = 160000f;
    public const float ThrustFadeSpeed = 620f; // m/s; the game takes 5 % off for every 1 % above it
    public const float NozzleOpenM = 1.04f; // across, in reheat

    // ---- radar size ----

    public const float RadarClean = .002f, RadarPylons = .10f, RadarBay = .08f;

    /// <summary>Radar size without the stores, which the game adds itself: every pair of pylons and an open bay give the aircraft away.</summary>
    public static float RadarSize(int pylonPairs, bool bayOpen) => RadarClean + RadarPylons * pylonPairs / 2f + (bayOpen ? RadarBay : 0f);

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

    // Sag: how far the leg is already compressed in the modelled pose. The nose leg swings forward; the main legs turn about a leaning hinge
    // that lays the wheel in the side of the hull, ahead of the leg.
    public static readonly GearSpec NoseGear = new(.28f, .33f, .32f, .09f, 300000f, 55000f, .30f, .04f, 97f);
    public static readonly GearSpec MainGear = new(.37f, .24f, .42f, .11f, 720000f, 135000f, .39f, .07f, 131.58f);
    public const float GearSeconds = 5f, MainAxleZ = -1.02f, Wheelbase = 4.74f;
    public const float DoorDeg = 95f, SlotDoorDeg = 92f, BayDoorDeg = 95f, SideDoorDeg = 100f, BayDoorSpeed = 1.6f, LauncherDrop = .12f;
    public const float CanopyDeg = 66f;

    /// <summary>Nose wheel lock that keeps a turn under 0.5 g.</summary>
    public static float NoseSteerLock(float speed)
    {
        float v = Math.Max(Math.Abs(speed), .1f);
        return Clamp((float)(Math.Atan(.5 * 9.81 * Wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 50f);
    }

    // ---- stations: air to air only inside; the pylons under the wings carry anything and give the aircraft away ----

    public const int GunSet = 0, BaySet = 1, SideSet = 2, InnerSet = 3, OuterSet = 4;
    public const float RailRise = .04f; // the mounts' own racks sink into the launchers
    public const float BayHalfWidth = .78f, BayDepth = .43f, BayLength = 4.00f, RailX = .375f; // depth below the launchers

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(GunSet, "27 mm gun", "GunPosition", Array.Empty<byte>(), new[] { "gun_27mm_internal", "gun_20mm_internal_500" }),
        new(BaySet, "Main bay", "BayRail", Array.Empty<byte>(), new[] { "AAM4_double_internal_compact", "AAM4_single", "AAM2_single_internal", "AAM3_single_internal" }),
        new(SideSet, "Side bays", "Hardpoint_Side", Array.Empty<byte>(), new[] { "AAM3_single_internal" }),
        new(InnerSet, "Inner pylons", "Hardpoint_In", Array.Empty<byte>(), new[]
        {
            "AAM4_single", "AAM4_double", "AAM2_single", "ARM1_single", "ARM2_single", "AGM_heavy_single", "bomb_500_single", "bomb_500_glide_single",
            "bomb_250_glide_single", "ECMPod1", "VG_DropTank_Heavy",
        }),
        new(OuterSet, "Outer pylons", "Hardpoint_Out", Array.Empty<byte>(), new[]
        {
            "AAM4_single", "AAM2_single", "AAM3_single", "AAM1_single", "AAM1_double", "AGM1_single", "ARM1_single", "bomb_250_glide_single",
        }),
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
        new("AIR SUPERIORITY", .8f, "gun_27mm_internal", "AAM4_double_internal_compact", "AAM3_single_internal", null, null),
        new("INTERCEPT", 1f, "gun_27mm_internal", "AAM4_double_internal_compact", "AAM3_single_internal", "AAM4_single", "AAM4_single"),
        new("PATROL", 1f, "gun_27mm_internal", "AAM4_single", "AAM3_single_internal", null, null),
        new("SEAD", 1f, "gun_27mm_internal", "AAM4_double_internal_compact", "AAM3_single_internal", "ARM1_single", null),
    };

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
}
