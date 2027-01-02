using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures and rules of the FS-9B Lawin, an old two-seat Mach 2 trainer. Positions are metres in the aircraft's own frame:
/// x to starboard, y up from the engine's axis, z ahead of the wing's quarter chord.</summary>
internal static class Fs9Domain
{
    public const string JsonKey = "BS_FS9Lawin";
    public const string Code = "FS-9B";
    public const string UnitName = "FS-9B Lawin";
    public const string Subsystem = "fs9";
    public const string DonorKey = "Fighter1";
    public const int PrefabHash = 0x42534C57; // "BSLW"

    public const string BundleName = "BoscaliSummer.FS9Lawin.fs9-lawin.bundle";
    public const string MapIconAsset = "BoscaliSummer.FS9Lawin.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.FS9Lawin.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.FS9Lawin.AirframeDiagram";
    public const string RigAssetName = "FS9Rig";

    public const float LengthM = 16.80f, SpanM = 8.70f, HeightM = 4.74f;
    public const float AxisHeight = 2.12f; // of the aircraft's origin above the ground, on loaded wheels
    public const float SpawnForward = -2.05f; // the middle of the airframe in the middle of a hardened shelter, or the nose starts inside its closed door
    public const float EmptyKg = 7420f, FuelKg = 2270f, MaxKg = 13600f;
    public const float MaxSpeedMs = 608f, StallKmh = 270f;
    // The game's pilots land at LandingSpeed times the root of their share of the greatest weight: about 78 m/s for a Lawin coming home.
    public const float TakeoffSpeed = 100f, TakeoffDistance = 900f, ApproachSpeed = 110f, LandingSpeed = 94f;
    public const float CornerSpeed = 190f, TurningRadius = 1800f, Maneuverability = 5f;
    public const float LoadLimit = 6.5f, AlphaLimit = 22f;
    public const float ValueM = 11f, RadarSize = .38f;
    public const int Flares = 32;

    // ---- parts ----

    internal readonly struct PartSpec
    {
        public readonly string Name, Parent;
        public readonly float Kg, X, Y, Z, WingArea, JointN;

        public PartSpec(string name, string parent, float kg, float x, float y, float z, float wingArea, float jointN)
        {
            Name = name; Parent = parent; Kg = kg; X = x; Y = y; Z = z; WingArea = wingArea; JointN = jointN;
        }
    }

    // Entries off the centreline are the starboard half of a pair. The body's share of the lift stands on the body's own parts.
    // The fin's area lifts sideways, so it is not part of the wing sum.
    private static readonly PartSpec[] Layout =
    {
        new("Fuselage_Mid", null, 1520f, 0f, .05f, 1.30f, 8.0f, 0f),
        new("Fuselage_Cockpit", "Fuselage_Mid", 1030f, 0f, .15f, 4.35f, 3.0f, 900000f),
        new("Fuselage_Nose", "Fuselage_Cockpit", 510f, 0f, -.05f, 6.85f, 1.5f, 700000f),
        new("Fuselage_Engine", "Fuselage_Mid", 2230f, 0f, 0f, -2.35f, 1.5f, 900000f),
        new("Fuselage_Tail", "Fuselage_Engine", 180f, 0f, 0f, -3.90f, 0f, 700000f),
        new("Fin", "Fuselage_Tail", 120f, 0f, 1.52f, -3.40f, 3.35f, 500000f),
        new("Rudder", "Fin", 30f, 0f, .95f, -4.35f, .90f, 300000f),
        new("Wing", "Fuselage_Mid", 520f, 1.90f, .32f, .55f, 5.80f, 800000f),
        new("Flap", "Wing", 50f, 1.75f, .30f, -1.90f, .75f, 300000f),
        new("Wing_Outer", "Wing", 180f, 3.55f, .24f, -1.35f, 1.90f, 450000f),
        new("Aileron", "Wing_Outer", 30f, 3.35f, .23f, -2.60f, .55f, 250000f),
        new("Tailplane", "Fuselage_Tail", 120f, 1.45f, -.14f, -4.60f, 3.20f, 500000f),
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

    public static bool Upright(string part) => part == "Fin" || part == "Rudder";

    // Port and starboard wing tanks are parts of their own; the saddle tank sits round the engine's intake.
    public static readonly (string part, float kg)[] Tanks =
        { ("Fuselage_Mid", 1190f), ("Fuselage_Engine", 220f), ("Wing_L", 430f), ("Wing_R", 430f) };

    // Angle of attack against lift and drag of the whole aircraft, spread over the parts' areas; mirrored for negative angles.
    public static readonly float[] FoilDeg = { 0f, 5f, 10f, 15f, 20f, 24f, 30f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .22f, .44f, .645f, .79f, .84f, .80f, .70f, .56f, 0f, 0f };
    public static readonly float[] FoilDrag = { .0156f, .0234f, .0535f, .118f, .195f, .296f, .45f, .72f, .95f, 1.4f, .05f };

    public const float TailplaneTravel = 25f, AileronTravel = 20f, RudderTravel = 25f, FlapTravel = 45f; // degrees, as in the rig table

    // ---- speed of sound: wave drag, and one turbojet that likes to go fast ----

    public const float WingArea = 29.88f;
    private const float SubsonicDrag = .0200f;
    private static readonly float[] DragMach = { .8f, .9f, .95f, 1f, 1.05f, 1.1f, 1.2f, 1.5f, 2f, 2.4f };
    private static readonly float[] DragCd = { .0200f, .0215f, .0265f, .0365f, .0400f, .0410f, .0405f, .0350f, .0280f, .0262f };

    /// <summary>Drag area in square metres that the sound barrier adds; the game's own charts know no Mach number.</summary>
    public static float WaveDragArea(float mach) => (Curve(DragMach, DragCd, mach) - SubsonicDrag) * WingArea;

    public const float DryN = 52800f, ReheatN = 79400f;
    public const float FuelIdle = .12f, FuelDry = 1.26f, FuelReheat = 3.16f; // kg/s; reheat comes on top
    public const float ReheatFrom = .90f; // of the throttle
    private const float ThetaBreak = 1.05f;

    /// <summary>Thrust in newtons at full throttle without reheat (Mattingly's turbojet lapse in the standard atmosphere).</summary>
    public static float DryThrust(float mach, float height)
    {
        Total(mach, height, out double theta, out double delta);
        double lapse = 1 - .16 * Math.Sqrt(mach) - (theta > ThetaBreak ? 24 * (theta - ThetaBreak) / ((9 + mach) * theta) : 0);
        return (float)(DryN * delta * Math.Max(lapse, 0));
    }

    /// <summary>Thrust in newtons with full reheat.</summary>
    public static float FullThrust(float mach, float height)
    {
        Total(mach, height, out double theta, out double delta);
        double lapse = 1 - .3 * (theta - 1) - .1 * Math.Sqrt(mach) - (theta > ThetaBreak ? 1.5 * (theta - ThetaBreak) / theta : 0);
        return (float)(ReheatN * delta * Math.Max(lapse, 0));
    }

    private static void Total(float mach, float height, out double theta, out double delta)
    {
        double h = Math.Max(height, 0f), rise = 1 + .2 * mach * mach;
        double t = h < 11000 ? 1 - 2.25577e-5 * h : .751865;
        double p = h < 11000 ? Math.Pow(t, 5.25588) : .223361 * Math.Exp(-(h - 11000) / 6341.62);
        theta = t * rise;
        delta = p * Math.Pow(rise, 3.5);
    }

    // ---- moving intake, nozzle and brakes ----

    /// <summary>How far the intake ramps stand out: flat below Mach 1.2, all the way out at Mach 2.</summary>
    public static float Ramp(float mach) => Clamp((mach - 1.2f) / .8f, 0f, 1f);

    /// <summary>The spring-loaded side doors feed the engine while the aircraft is slow and the engine is pulling.</summary>
    public static float AuxDoor(float speed, float rpm) => Clamp((120f - speed) / 40f, 0f, 1f) * Clamp((rpm - .4f) / .3f, 0f, 1f);

    public const float FlapsFull = 95f, FlapsUp = 135f; // m/s with the wheels out

    public static float FlapsWanted(bool gearDown, float speed) => gearDown ? Clamp((FlapsUp - speed) / (FlapsUp - FlapsFull), 0f, 1f) : 0f;

    // Lift the blown flaps add at the same angle of attack, as an area at a lift coefficient of one, and where it acts ahead of a flap.
    public const float FlapLiftArea = .15f * WingArea, FlapDragArea = .012f * WingArea, FlapLiftAhead = 1.95f; // for each side
    public const float AirbrakeArea = .60f;
    public const float ChuteArea = .55f * 15.9f, ChuteOpenBelow = 83f, ChuteCutBelow = 14f;

    /// <summary>Whether the brake chute is out: after a touchdown with the throttle shut, until the aircraft is nearly at taxi speed.</summary>
    public static bool ChuteWanted(bool open, bool landed, bool grounded, float throttle, float speed) =>
        landed && grounded && throttle < .05f && speed > ChuteCutBelow && (open || speed < ChuteOpenBelow);

    // ---- gear ----

    internal readonly struct GearSpec
    {
        public readonly float Radius, Width, Travel, Sag, Spring, Damping, MaxCompression, ContactArea;
        public GearSpec(float radius, float width, float travel, float sag, float spring, float damping, float maxCompression, float contactArea)
        {
            Radius = radius; Width = width; Travel = travel; Sag = sag; Spring = spring; Damping = damping;
            MaxCompression = maxCompression; ContactArea = contactArea;
        }
    }

    // Sag: how far the leg is already compressed in the modelled pose. A leg pressed past MaxCompression breaks.
    public static readonly GearSpec NoseGear = new(.27f, .18f, .34f, .08f, 150000f, 24000f, .32f, .02f);
    public static readonly GearSpec MainGear = new(.39f, .22f, .42f, .11f, 380000f, 60000f, .40f, .035f);
    public const float GearSeconds = 6f, MainFold = 122.04f, NoseFold = 86.05f, OleoTwist = 30f;

    /// <summary>Nose wheel lock that keeps a turn under 0.5 g.</summary>
    public static float NoseSteerLock(float speed)
    {
        const float wheelbase = 7.05f;
        float v = Math.Max(Math.Abs(speed), .1f);
        return Clamp((float)(Math.Atan(.5 * 9.81 * wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 45f);
    }

    // ---- stores ----

    internal readonly struct StoreSet
    {
        public readonly string Name;
        public readonly string[] Anchors, Mounts;
        public StoreSet(string name, string[] anchors, params string[] mounts) { Name = name; Anchors = anchors; Mounts = mounts; }
    }

    public const string Gun = "gunpod_20mm", Missile = "IRMS1_single", Rockets = "RocketPod1_single", Bomb = "bomb_250_single";
    public const int GunSet = 0, CentreSet = 1, InnerSet = 2, OuterSet = 3, TipSet = 4;

    // The mod's drop tank adds itself to every set that takes the 250 kg bomb.
    public static readonly StoreSet[] StoreSets =
    {
        new("Gun Pack", new[] { "GunMount" }, Gun),
        new("Centreline", new[] { "Hardpoint_Centre" }, Bomb),
        new("Inner Wing Pylons", new[] { "Hardpoint_In_L", "Hardpoint_In_R" }, Rockets, Bomb),
        new("Outer Wing Pylons", new[] { "Hardpoint_Out_L", "Hardpoint_Out_R" }, Missile, Rockets, Bomb),
        new("Wingtips", new[] { "Hardpoint_Tip_L", "Hardpoint_Tip_R" }, Missile),
    };

    internal readonly struct Preset
    {
        public readonly string Name;
        public readonly float Fuel;
        public readonly string[] Mounts; // one for each set, null = empty
        public Preset(string name, float fuel, params string[] mounts) { Name = name; Fuel = fuel; Mounts = mounts; }
    }

    // The first one is what a new pilot finds loaded.
    public static readonly Preset[] Presets =
    {
        new("CAP", 1f, Gun, null, null, Missile, Missile),
        new("ROCKETS", 1f, Gun, null, Rockets, null, Missile),
        new("BOMBS", 1f, Gun, null, Bomb, Bomb, Missile),
        new("STOLEN", .5f, Gun, null, null, null, Missile),
    };

    // ---- rig: what moves the model's joints; sided names read their side from the node ----

    internal enum Drive
    {
        PeriscopeUp, Throttle, Ramp, Aux, Flaps, AileronL, AileronR, Rudder, Chute, TailplaneL, TailplaneR, Airbrake, Nozzle, Count,
    }

    /// <summary>Drive of a joint in the model's rig table, or -1 where one of the game's own components moves it.</summary>
    public static int DriveFor(string by, string node)
    {
        bool left = node.EndsWith("_L", StringComparison.Ordinal);
        switch (by)
        {
            case "periscope": return (int)Drive.PeriscopeUp;
            case "throttle": return (int)Drive.Throttle;
            case "ramp": return (int)Drive.Ramp;
            case "aux": return (int)Drive.Aux;
            case "flaps": return (int)Drive.Flaps;
            case "aileron": return (int)(left ? Drive.AileronL : Drive.AileronR);
            case "rudder": return (int)Drive.Rudder;
            case "chute": return (int)Drive.Chute;
            case "tailplane": return (int)(left ? Drive.TailplaneL : Drive.TailplaneR);
            case "airbrake": return (int)Drive.Airbrake;
            case "nozzle": return (int)Drive.Nozzle;
            case "gear": case "door": case "canopy_f": case "canopy_r": case "spin": case "stick": return -1;
            default: throw new ArgumentException("FS-9B has no drive " + by);
        }
    }

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    private static float Curve(float[] at, float[] value, float x)
    {
        if (x <= at[0]) return value[0];
        for (int i = 1; i < at.Length; i++)
            if (x < at[i]) return value[i - 1] + (value[i] - value[i - 1]) * (x - at[i - 1]) / (at[i] - at[i - 1]);
        return value[value.Length - 1];
    }
}
