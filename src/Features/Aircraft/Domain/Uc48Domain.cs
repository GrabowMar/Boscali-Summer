using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures and rules of the UC-48 Bustard, a rank-0 cargo plane with folding lift propellers. Positions are
/// blueprint metres: x aft of the nose tip, y to starboard, z above the ground on loaded wheels.</summary>
internal static class Uc48Domain
{
    public const string JsonKey = "BS_UC48Bustard";
    public const string Code = "UC-48";
    public const string UnitName = "UC-48 Bustard";
    public const string Subsystem = "uc48";
    public const string DonorKey = "COIN";
    public const string ShelterGuestKey = "CAS1"; // offered wherever the A-19 is: every shelter and hangar, no ship
    public const string RampDonorKey = "CargoJet1";
    public const string SeatDonorKey = "UtilityHelo1";
    public const int PrefabHash = 0x42535543; // "BSUC"

    public const string BundleName = "BoscaliSummer.UC48Bustard.uc48-bustard.bundle";
    public const string MapIconAsset = "BoscaliSummer.UC48Bustard.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.UC48Bustard.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.UC48Bustard.AirframeDiagram";
    public const string AirframePrefabName = "BS_UC48Bustard";
    public const string RigAssetName = "UC48Rig";

    public const float LengthM = 14.60f, SpanM = 17.20f, HeightM = 4.90f;
    public const float OriginX = 5.80f, OriginZ = 1.95f; // blueprint point that becomes the aircraft's own origin
    public const float SpawnForward = 2.5f;
    public const float EmptyKg = 5520f, FuelKg = 1900f, MaxKg = 10400f;
    public const float MaxSpeedMs = 124.5f, StallKmh = 95f;
    public const float TakeoffSpeed = 30f, TakeoffDistance = 256f, ApproachSpeed = 42f, LandingSpeed = 38f, ShortLandingSpeed = 34f;
    public const float CornerSpeed = 70f, TurningRadius = 700f, GLimit = 3.8f, Maneuverability = 4f;
    public const float ValueM = 15f, RadarSize = 1.2f, CaptureCapacity = 16f;
    public const int Flares = 48;

    // ---- parts ----

    internal readonly struct PartSpec
    {
        public readonly string Name, Parent, Toughness;
        public readonly float Kg, X, Y, Z, WingArea, DragArea, JointN;
        public readonly bool WingFoil;

        public PartSpec(string name, string parent, float kg, float x, float y, float z, float wingArea, bool wingFoil,
            float dragArea, float jointN, string toughness)
        {
            Name = name; Parent = parent; Kg = kg; X = x; Y = y; Z = z;
            WingArea = wingArea; WingFoil = wingFoil; DragArea = dragArea; JointN = jointN; Toughness = toughness;
        }
    }

    // Entries off the centreline are the starboard half of a pair. A lifting part's centre is its quarter chord: the game puts
    // lift there in one physics mode and at the centre of mass in the other. Drag areas count half in the game. The last
    // column names the Cricket part whose armour, sounds and debris the part takes over.
    private static readonly PartSpec[] Layout =
    {
        new("Fuselage_Mid", null, 1150f, 6.25f, 0f, 1.42f, 0f, false, .30f, 0f, "fuselage"),
        new("Fuselage_Cockpit", "Fuselage_Mid", 655f, 2.55f, 0f, 1.50f, 0f, false, .35f, 60000f, "cockpit_F"),
        new("Fuselage_Nose", "Fuselage_Cockpit", 415f, 1.25f, 0f, 1.05f, 0f, false, .55f, 30000f, "nose"),
        new("Fuselage_Tail", "Fuselage_Mid", 300f, 10.40f, 0f, 2.35f, 0f, false, .35f, 60000f, "fuselage"),
        new("Ramp", "Fuselage_Mid", 105f, 9.60f, 0f, 1.15f, 0f, false, .02f, 30000f, "pylon_L"),
        new("Fin", "Fuselage_Tail", 125f, 12.30f, 0f, 3.60f, 3.4f, false, .06f, 40000f, "vstab1_L"),
        new("Rudder", "Fin", 40f, 12.30f, 0f, 3.60f, 2.6f, false, 0f, 30000f, "rudder_L"),
        new("Tailplane", "Fin", 55f, 13.45f, 1.45f, 4.60f, 1.5f, false, .03f, 40000f, "hstab"),
        new("Elevator", "Tailplane", 25f, 13.45f, 1.50f, 4.60f, 2.0f, false, 0f, 30000f, "elevator"),
        new("Stub", "Fuselage_Mid", 150f, 6.44f, 1.45f, .62f, 0f, false, .26f, 60000f, "pylon_L"),
        new("Wing_Inner", "Fuselage_Mid", 230f, 5.63f, 2.10f, 2.80f, 7.0f, true, 0f, 130000f, "wing1_L"),
        new("Flap_In", "Wing_Inner", 50f, 5.63f, 2.63f, 2.75f, 2.576f, true, 0f, 30000f, "flap_L"),
        new("Strut", "Wing_Inner", 30f, 5.75f, 2.75f, 1.90f, 0f, false, .08f, 30000f, "tailboom_L"),
        new("Nacelle", "Wing_Inner", 420f, 4.35f, 2.66f, 2.36f, 0f, false, .20f, 60000f, "nacelle_L"),
        new("Prop", "Nacelle", 120f, 3.26f, 2.66f, 2.36f, 0f, false, .04f, 60000f, "propHub"),
        new("Wing_Outer", "Wing_Inner", 240f, 5.63f, 6.27f, 2.68f, 5.036f, true, .06f, 90000f, "wing2_L"),
        new("Flap_Out", "Wing_Outer", 45f, 5.63f, 6.20f, 2.66f, 3.5f, true, 0f, 30000f, "aileron_L"),
    };

    public static readonly PartSpec[] Parts = Expand();

    private static PartSpec[] Expand()
    {
        bool Paired(string name) => name != null && Array.Exists(Layout, p => p.Name == name && p.Y != 0f);
        var all = new List<PartSpec>();
        foreach (PartSpec p in Layout)
        {
            if (p.Y == 0f) { all.Add(p); continue; }
            foreach (float side in new[] { 1f, -1f })
            {
                string tag = side > 0f ? "_R" : "_L";
                string tough = p.Toughness.EndsWith("_L", StringComparison.Ordinal) ? p.Toughness.Substring(0, p.Toughness.Length - 2) + tag : p.Toughness;
                all.Add(new PartSpec(p.Name + tag, Paired(p.Parent) ? p.Parent + tag : p.Parent, p.Kg, p.X, side * p.Y, p.Z,
                    p.WingArea, p.WingFoil, p.DragArea, p.JointN, tough));
            }
        }
        return all.ToArray();
    }

    public static readonly (string part, float kg)[] Tanks =
        { ("Wing_Inner_L", 620f), ("Wing_Inner_R", 620f), ("Wing_Outer_L", 330f), ("Wing_Outer_R", 330f) };

    // ---- fixed gear ----

    internal readonly struct GearSpec
    {
        public readonly float Radius, Travel, Sag, Spring, Damping, MaxCompression, ContactArea;
        public GearSpec(float radius, float travel, float sag, float spring, float damping, float maxCompression, float contactArea)
        {
            Radius = radius; Travel = travel; Sag = sag; Spring = spring; Damping = damping;
            MaxCompression = maxCompression; ContactArea = contactArea;
        }
    }

    // Sag: how far the leg is already compressed in the modelled pose, which shows the plane standing on its wheels.
    public static readonly GearSpec NoseGear = new(.29f, .42f, .09f, 110000f, 12000f, .39f, .03f);
    public static readonly GearSpec MainGear = new(.40f, .50f, .12f, 300000f, 35000f, .47f, .05f);
    public const float LinkM = .150f; // each half of a torque link

    /// <summary>Lean of each half of a torque link, in degrees from the leg, for its pivots <paramref name="gap"/> metres apart
    /// along the leg. The gap turns negative when a hard landing pushes the lower pivot past the upper one.</summary>
    public static float LinkAngle(float gap) => (float)(Math.Acos(Clamp(gap / (2f * LinkM), -1f, 1f)) * 180.0 / Math.PI);

    /// <summary>Nose wheel lock that keeps a turn under 0.35 g on this short, high plane.</summary>
    public static float NoseSteerLock(float speed)
    {
        const float wheelbase = 5.42f;
        float v = Math.Max(Math.Abs(speed), .1f);
        return Clamp((float)(Math.Atan(.35 * 9.81 * wheelbase / (v * v)) * 180.0 / Math.PI), 2f, 40f);
    }

    // ---- stores ----

    public const float HoldWidth = 1.84f, HoldHeight = 1.70f, HoldLength = 5.00f, HoldKg = 3500f, HoldX = 6.25f, HoldFloorZ = .78f;
    public const string CargoMount = "UnitCargo";
    public const int HoldSet = 0, DoorSet = 1, InnerSet = 2, OuterLeftSet = 3, OuterRightSet = 4;

    private static readonly string[] OuterStores =
    {
        "RocketPod1_single", "AGM1_single", "AGM1_double_compact", "IRMS1_single", "IRMS1_double", "bomb_125_single",
        "bomb_glide1_single", "Gunpod12.7mm", "ECMPod1", "AGM_scanner1_double_compact",
    };

    internal readonly struct StoreSet
    {
        public readonly string Name;
        public readonly string[] Anchors, Mounts;
        public StoreSet(string name, string[] anchors, string[] mounts) { Name = name; Anchors = anchors; Mounts = mounts; }
    }

    public static readonly StoreSet[] StoreSets =
    {
        new("Cargo Hold", new[] { "Hold_Floor" }, new[] { CargoMount, "AB_Paratroopers_x16", "AB_Paratroopers_x8" }),
        new("Side Door Guns", new[] { "Hardpoint_Door_L", "Hardpoint_Door_R" }, new[] { "Turret_12.7mm_door", "Turret_40mm_grenade" }),
        new("Inner Wing Pylons", new[] { "Hardpoint_In_L", "Hardpoint_In_R" }, new[]
        {
            "RocketPod1_single", "Rocket2_4Pod", "AGM1_triple", "ATGM1_quad", "AGM_heavy_single", "IRMS1_double", "AAM3_single",
            "bomb_125_double", "bomb_250_single", "bomb_glide1_double", "Gunpod12.7mm", "gunpod_20mm", "ECMPod1",
            "AGM_scanner1_double_compact",
        }),
        new("Outer Left Pylon", new[] { "Hardpoint_Out_L" }, OuterStores),
        new("Outer Right Pylon", new[] { "Hardpoint_Out_R" }, OuterStores),
    };

    internal readonly struct Preset
    {
        public readonly string Name;
        public readonly bool FlownByAi;
        public readonly float Fuel;
        public readonly string Hold, Doors, Inner, Outer;
        public readonly string[] Cargo;

        public Preset(string name, bool flownByAi, float fuel, string hold, string doors, string inner, string outer, params string[] cargo)
        {
            Name = name; FlownByAi = flownByAi; Fuel = fuel; Hold = hold; Doors = doors; Inner = inner; Outer = outer; Cargo = cargo;
        }
    }

    // The first one is what a new pilot finds loaded. The AI only flies the ones it knows how to use.
    public static readonly Preset[] Presets =
    {
        new("ARMED TRANSPORT", true, .5f, "AB_Paratroopers_x8", "Turret_12.7mm_door", "RocketPod1_single", "IRMS1_double"),
        new("SUPPLY RUN", true, .5f, CargoMount, null, null, "IRMS1_single", "MunitionsPallet2", "FuelContainer1"),
        new("AIR DEFENCE DROP", true, .4f, CargoMount, null, null, "IRMS1_single", "UGV1_SAM"),
        new("ROBOT ASSAULT", true, .4f, CargoMount, null, null, "RocketPod1_single", "UGV1_grenade"),
        new("AIRBORNE", true, .6f, "AB_Paratroopers_x16", null, null, "IRMS1_double"),
        new("LIGHT ATTACK", true, .5f, null, null, "Rocket2_4Pod", "AGM1_double_compact"),
        new("ESCORT JAMMER", false, .7f, null, null, "ECMPod1", "IRMS1_double"),
        new("RESCUE", false, .8f, null, "Turret_12.7mm_door", null, "IRMS1_single"),
    };

    // ---- wing: clean chart, and what flaps and propeller wash add to it ----

    public const float InnerPanel = 9.576f, OuterPanel = 8.536f; // m2 a side
    public const float IncidenceDeg = 3f;
    private const float AspectTerm = 20.53f; // pi x aspect ratio x 0.80

    // Angle of attack of the wing itself, lift and drag; mirrored for negative angles.
    public static readonly float[] FoilDeg = { 0f, 5f, 10f, 14f, 17f, 19f, 22f, 30f, 45f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .44f, .88f, 1.23f, 1.50f, 1.60f, 1.30f, 1.00f, .90f, 0f, 0f };
    public static readonly float[] FoilDrag = { .010f, .0194f, .0477f, .0837f, .1196f, .170f, .300f, .550f, 1.00f, 1.80f, .050f };

    public const float FlapTakeoff = 45f / 98f;
    internal const float TailTravel = 25f, AileronTravel = 20f; // degrees at full stick, as in the rig table
    public const float WakeSpeed = 70f, FullFlapSpeed = 45f, FlapSeconds = 5f;

    // Highest lift coefficient, and the one at zero angle of attack, against thrust loading T / (q S), for a wing with full-span
    // flaps in the propeller wash (wind-tunnel figures of a 1960s four-propeller STOL transport).
    private static readonly float[] LandTc = { 0f, .2f, .4f, .6f, .8f, 1f, 1.2f, 1.4f, 1.6f, 1.8f, 2f, 2.4f, 2.6f };
    private static readonly float[] LandMax = { 2.72f, 3.42f, 3.95f, 4.36f, 4.72f, 5.02f, 5.32f, 5.55f, 5.78f, 5.98f, 6.17f, 6.50f, 6.68f };
    private static readonly float[] OffTc = { 0f, .2f, .4f, .6f, .8f, 1f, 1.2f, 1.4f, 1.6f, 1.8f, 1.9f, 2.6f };
    private static readonly float[] OffMax = { 2.35f, 2.76f, 3.11f, 3.42f, 3.72f, 3.98f, 4.24f, 4.46f, 4.67f, 4.88f, 4.97f, 5.60f };
    private static readonly float[] LevelTc = { 0f, .2f, .4f, .6f, .8f, 1f, 2.6f };
    private static readonly float[] LandLevel = { 2.25f, 2.69f, 3.10f, 3.34f, 3.57f, 3.79f, 5.55f };
    private const float MaxTc = 2.6f, CleanLevel = .264f, CleanMax = 1.60f;

    /// <summary>Flap setting (0 up, 1 landing) for a speed: they start out at 70 m/s and are full below 45. Full throttle asks
    /// for take-off flaps, and a parked or slowly taxiing plane carries none.</summary>
    public static float FlapTarget(float airspeed, float throttle, bool grounded)
    {
        if (grounded && airspeed < 12f && throttle < .3f) return 0f;
        float schedule = Clamp((WakeSpeed - airspeed) / (WakeSpeed - FullFlapSpeed), 0f, 1f);
        return throttle > .9f || (grounded && throttle >= .3f) ? Math.Min(schedule, FlapTakeoff) : schedule;
    }

    /// <summary>Lift coefficient that flaps and wash add to the clean wing at a body angle of attack.</summary>
    public static float ExtraLift(float alphaDeg, float tc, float flap)
    {
        if (flap <= 0f) return 0f;
        tc = Clamp(tc, 0f, MaxTc);
        float level = Table(CleanLevel, 1.45f + .84f * tc, Lookup(LevelTc, LandLevel, tc), flap) - CleanLevel;
        float top = Table(CleanMax, Lookup(OffTc, OffMax, tc), Lookup(LandTc, LandMax, tc), flap) - CleanMax;
        if (alphaDeg < 0f) return level * Clamp(1f + alphaDeg / 20f, 0f, 1f);
        if (alphaDeg < 14f) return Lerp(level, top, alphaDeg / 14f);
        return top * Lerp(1f, .4f, (alphaDeg - 16f) / 14f);

        static float Table(float up, float takeoff, float landing, float flap) => flap <= FlapTakeoff
            ? Lerp(up, takeoff, flap / FlapTakeoff)
            : Lerp(takeoff, landing, (flap - FlapTakeoff) / (1f - FlapTakeoff));
    }

    /// <summary>Drag coefficient on top of the clean wing's: flaps, the extra lift's own drag, and thrust lost in the turned wash.</summary>
    public static float ExtraDrag(float cleanLift, float extraLift, float tc, float flap)
    {
        if (flap <= 0f) return 0f;
        tc = Clamp(tc, 0f, MaxTc);
        float total = cleanLift + extraLift;
        float plate = flap <= FlapTakeoff ? .063f * flap / FlapTakeoff : Lerp(.063f, .16f, (flap - FlapTakeoff) / (1f - FlapTakeoff));
        float induced = total * total / (AspectTerm + 2f * tc) - cleanLift * cleanLift / AspectTerm;
        return plate + Math.Max(induced, 0f) + .15f * Math.Min(flap / FlapTakeoff, 1f) * tc;
    }

    public static float CleanLift(float bodyAlphaDeg)
    {
        float a = bodyAlphaDeg + IncidenceDeg;
        return Math.Sign(a) * Lookup(FoilDeg, FoilLift, Math.Abs(a));
    }

    // ---- lift propellers, spoilers, reverse ----

    public const int LiftPropsPerSide = 4;
    public const float LiftPropRadius = .54f;
    public const float UnfoldSeconds = .8f, SpoolSeconds = 1.2f;

    /// <summary>Blades out and turning: in the air below 70 m/s whatever the throttle, on the ground only for a take-off.</summary>
    public static bool LiftPropsWanted(bool grounded, float airspeed, float throttle, bool awake) =>
        grounded ? throttle > (awake ? .8f : .9f) : airspeed < (awake ? WakeSpeed + 4f : WakeSpeed);

    /// <summary>Thrust of one lift propeller at sea level, N: 80 kW through 0.92 m2 of disk.</summary>
    public static float LiftPropThrust(float airspeed)
    {
        float v = Math.Max(airspeed, 0f);
        return 1700f / (1f + .0121f * v + .000168f * v * v);
    }

    /// <summary>Spoiler on the wing going down in a roll, and both up to dump the lift after touchdown. Side is +1 to starboard.</summary>
    public static float SpoilerTarget(int side, float roll, float flap, bool dump) =>
        dump ? 1f : Clamp((roll * side - .1f) / .9f, 0f, 1f) * flap;

    public const float SpoilerRollLoss = .5f, SpoilerDumpLoss = .8f;

    public static bool LiftDump(bool grounded, float throttle, float speed) => grounded && throttle < .2f && speed > 4f;

    /// <summary>Rearward pull of one main propeller in reverse, N.</summary>
    public static float ReverseThrust(bool grounded, float throttle, float brake, float speed) =>
        grounded && throttle < .05f && brake > .5f ? .45f * 21800f * Clamp((speed - 2f) / 6f, 0f, 1f) : 0f;

    // ---- ramp ----

    public const float RampSeconds = 5f, RampLevel = 14.5f / (14.5f + 13.2f);

    /// <summary>Order in which the tail opens: aft door up into the roof, sill legs down (parked only), then the ramp.</summary>
    public static (float door, float legs, float ramp) TailDoors(float open, bool parked) =>
        (Clamp(open / .4f, 0f, 1f),
         parked ? Clamp((open - .15f) / .2f, 0f, 1f) : 0f,
         Clamp((open - .3f) / .6f, 0f, 1f) * (parked ? 1f : RampLevel));

    // ---- rig ----

    // What moves the model's joints. Sided names read their side from the node; each needle is its own drive.
    internal enum Drive
    {
        CrewDoor, SideOut, SideAft, Ramp, Door, Legs, LinkL, LinkR, Flap, AileronL, AileronR, SpoilerL, SpoilerR, Lift, Wake,
        Rudder, Trim, Elevator, Stick, Yoke, Throttle, Pedal, FirstNeedle,
    }

    public static readonly string[] Needles =
    {
        "Needle_ASI_L", "Needle_ASI_R", "Needle_ALT_L", "Needle_ALT_R", "Needle_ALK_L", "Needle_ALK_R", "Needle_VSI_L", "Needle_VSI_R",
        "Ball_L", "Ball_R", "Card_L", "Card_R", "Needle_TQ_1", "Needle_TQ_2", "Needle_NP_1", "Needle_NP_2", "Needle_ITT_1", "Needle_ITT_2",
        "Needle_FUEL", "Needle_FLAP",
    };

    public static int DriveCount => (int)Drive.FirstNeedle + Needles.Length;

    /// <summary>Drive of a joint in the model's rig table, or -1 where the game's own gear and propellers move it.</summary>
    public static int DriveFor(string by, string node)
    {
        bool left = node.EndsWith("_L", StringComparison.Ordinal);
        switch (by)
        {
            case "crewdoor": return (int)Drive.CrewDoor;
            case "side_out": return (int)Drive.SideOut;
            case "side_aft": return (int)Drive.SideAft;
            case "ramp": return (int)Drive.Ramp;
            case "door": return (int)Drive.Door;
            case "legs": return (int)Drive.Legs;
            case "link": return (int)(left ? Drive.LinkL : Drive.LinkR);
            case "flap": return (int)Drive.Flap;
            case "aileron": return (int)(left ? Drive.AileronL : Drive.AileronR);
            case "spoiler": return (int)(left ? Drive.SpoilerL : Drive.SpoilerR);
            case "lift": return (int)Drive.Lift;
            case "wake": return (int)Drive.Wake;
            case "rudder": return (int)Drive.Rudder;
            case "trim": return (int)Drive.Trim;
            case "elevator": return (int)Drive.Elevator;
            case "stick": return (int)Drive.Stick;
            case "yoke": return (int)Drive.Yoke;
            case "throttle": return (int)Drive.Throttle;
            case "pedal": return (int)Drive.Pedal;
            case "needle":
                int index = Array.IndexOf(Needles, node);
                return index < 0 ? throw new ArgumentException("UC-48 has no needle " + node) : (int)Drive.FirstNeedle + index;
            case "prop": case "pitch": case "roll": case "steer": case "nose": case "main": return -1;
            default: throw new ArgumentException("UC-48 has no drive " + by);
        }
    }

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);

    /// <summary>Straight lines through a table; the end values hold beyond it.</summary>
    internal static float Lookup(float[] xs, float[] ys, float x)
    {
        if (x <= xs[0]) return ys[0];
        for (int i = 1; i < xs.Length; i++)
            if (x <= xs[i]) return Lerp(ys[i - 1], ys[i], (x - xs[i - 1]) / (xs[i] - xs[i - 1]));
        return ys[ys.Length - 1];
    }
}
