using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// KM-24 Kaiman: an armoured assault helicopter with two stepped cockpits and a bay for eight soldiers. One five-blade rotor, a tail rotor
// on the port side of the fin, stub wings that carry a quarter of the weight at speed.
// Numbers from the design (nomodkit mods/boscalisummer/docs/design/km24-kaiman). Model origin: on the mast, 2 m above the ground.
internal static class Km24Domain
{
    public const string JsonKey = "BS_KM24Kaiman";
    public const string Code = "KM-24";
    public const string UnitName = "KM-24 Kaiman";
    public const string Subsystem = "km24";
    public const string DonorKey = "AttackHelo1";
    public const string HangarHostKey = "UtilityHelo1"; // the 17 m rotor needs the places the bigger stock helicopter has
    public const int PrefabHash = 0x42534B34; // "BSK4"

    public const string BundleName = "BoscaliSummer.KM24Kaiman.km24-kaiman.bundle";
    public const string InternalsBundleName = "BoscaliSummer.KM24Kaiman.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.KM24Kaiman.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.KM24Kaiman.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.KM24Kaiman.AirframeDiagram";
    public const string AirframePrefabName = "BS_KM24Kaiman";

    public const string ChinMountKey = "BS_KM24_Chin127";
    public const string ChinDonorMountKey = "turret_30mm_chaingun";
    public const string ChinDonorFallbackKey = "turret_20mm_rotary";
    public const string TroopMountKey = "AB_Paratroopers_x8";
    public const int SquadSize = 8;

    public const float LengthM = 18.35f; // with the probe, without the rotors
    public const float SpanM = 7.02f;
    public const float HeightM = 5.4f;
    public const float SpawnOffsetY = 2f; // wheels to origin

    public const float EmptyMassKg = 8520f;
    public const float MaxMassKg = 11700f;
    public const float FuelInternalKg = 1472f;
    public const float DefaultFuelLevel = .8f;
    public const float MaxSpeedMs = 95.7f; // 186 kt clean
    public const float GLimit = 3f;
    public const float ValueCredits = 24f;
    public const float RadarSize = .36f;
    public const float ArmorTier = 1f; // toughness is in the parts, never here

    // ---- drive ----

    public const int EngineCount = 2;
    public const float EngineMaxWatts = 1640500f; // 2,200 shp
    public const float GearboxMaxWatts = 2721900f; // 3,650 shp
    public const float MainRotorMaxWatts = 2450000f; // what the tail rotor and the pumps leave over
    public const float FuelMaxKgS = .141f; // each engine flat out, at 0.31 kg/kWh
    public const float RotorRadiusM = 8.5f;
    public const float RotorRpm = 247.2f;
    public const float RotorTipSpeedMs = RotorRpm * (float)Math.PI / 30f * RotorRadiusM;
    public const float MastLeanDeg = 2.5f; // ahead and to starboard, against the push of the tail rotor
    public const int RotorBlades = 5;
    public const float DroopSpringNmPerRad = 900000f; // holds an unloaded blade off the deck; the donor's short blade has 40000
    public const float DroopStopRad = .157f; // 9 degrees down; the intakes are 14 under the blades
    public const float RotorLowRatio = .88f; // the displays warn below this

    public const float TailRotorRpm = 1273f;
    public const float TailRotorArmM = 11.225f;
    public const float TailRotorMaxN = 17000f;
    public const float TailRotorPedalN = 7000f;

    /// <summary>
    /// The game's rotor lifts by its number times the square of the tip speed. This is the factor on the donor's number that gives our
    /// heavier aircraft, on a rotor of another tip speed, the reserve of lift the donor has.
    /// </summary>
    public static float LiftScale(float donorMassKg, float donorTipSpeedMs)
    {
        float weight = donorMassKg > 1000f ? Clamp(EmptyMassKg / donorMassKg * 1.12f, 1f, 2f) : 1.4f; // 1.12: it also carries more over its empty weight
        float speed = donorTipSpeedMs > 50f ? donorTipSpeedMs / RotorTipSpeedMs : 1f;
        return weight * Clamp(speed * speed, .5f, 2f);
    }

    /// <summary>
    /// Factor on the lift number that keeps the rotor's lift when its blades, on hinges this far from the mast, are cut to end at the
    /// rotor's radius: the game lifts by the square of each station's speed, whatever the blade's length.
    /// </summary>
    public static float HingeLift(float hingeM)
    {
        float Mean(float blade) => ((blade + hingeM) * (blade + hingeM) * (blade + hingeM) - hingeM * hingeM * hingeM) / (3f * blade);
        return Mean(RotorRadiusM) / Mean(RotorRadiusM - hingeM);
    }

    /// <summary>
    /// Sideways push of the tail rotor in newtons, to port when positive. The main rotor turns clockwise seen from above and twists the
    /// nose to the left; the push holds against it and adds what the pedals ask for. `health` is 1, less when damaged, 0 when gone.
    /// </summary>
    public static float TailRotorThrust(float mainTorqueNm, float pedal, float rpmRatio, float health)
    {
        float hold = Math.Max(0f, mainTorqueNm) / TailRotorArmM;
        float speed = Clamp(rpmRatio, 0f, 1.1f);
        float limit = TailRotorMaxN * speed * speed * Clamp(health, 0f, 1f);
        return Clamp((hold + TailRotorPedalN * Clamp(pedal, -1f, 1f) * speed * speed) * Clamp(health, 0f, 1f), -limit, limit);
    }

    // One engine carries on alone at its full power; both together stop at what the gearbox takes.
    public static float DriveWatts(int enginesRunning) => enginesRunning <= 0 ? 0f : Math.Min(GearboxMaxWatts, enginesRunning * EngineMaxWatts);

    // The blades cone up under load and feather with the collective, as the eye expects of a rotor that lifts eleven tonnes.
    public static float ConingDeg(float rpmRatio, float collective)
    {
        float speed = Clamp(rpmRatio, 0f, 1f);
        return speed * speed * (2f + 3f * Clamp(collective, 0f, 1f));
    }

    public static float FeatherDeg(float collective) => 9f * Clamp(collective, 0f, 1f) - 2f;

    // Solid blades fade into the disc between 35 and 80 % of full speed.
    public static float BlurAlpha(float rpmRatio)
    {
        float t = Clamp((rpmRatio - .35f) / .45f, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // ---- gun ----

    public const int ChinRounds = 1470;
    public const float ChinRpm = 3600f;
    public const float ChinMuzzleVelocity = 860f;
    public const float ChinRangeM = 2000f;
    public const float ChinRoundKg = .13f;
    // 12.7 mm beside the donor's 30 mm: the energy of a tenth the shell, and no charge in it.
    public const float ChinPierceShare = .28f;
    public const float ChinBlastShare = .04f;
    public const float ChinArcDeg = 60f;
    public const float ChinUpDeg = 20f;
    public const float ChinDownDeg = 40f;

    // ---- doors ----

    public const float DoorUpperDeg = 95f;
    public const float DoorLowerDeg = 115f;
    public const float HatchDeg = 70f;
    public const float EngineDoorDeg = 75f;

    // The mechanics' doors on the engine deck stand open while the aircraft is parked dead: nothing turns, nothing moves.
    public static bool EngineDoorsOpen(bool ignition, float rotorRpmRatio, float speedMs, float radarAltM) =>
        !ignition && rotorRpmRatio < .02f && speedMs < .5f && radarAltM < 1f;

    // ---- dials ----

    /// <summary>Angle of a needle: the dials run over 270 degrees, clockwise, and start at the lower left.</summary>
    public static float NeedleDeg(float value, float lowest, float highest) =>
        -135f + 270f * Clamp((value - lowest) / (highest - lowest), 0f, 1f);

    // ---- stations ----

    public const int ChinStation = 0;
    public const int TroopStation = 1;
    public const int InnerStation = 2;
    public const int OuterStation = 3;
    public const int TipStation = 4;
    public const int StationCount = 5;

    // ---- parts ----

    // Named like the model's nodes, parents first. The guns, legs, hatches and doors are carried by the part they hang from, so the masses
    // add up to the design's empty weight and balance on the mast.
    public static readonly Cb43Domain.PartSpec[] ExteriorParts =
    {
        new Cb43Domain.PartSpec("Fuselage_Cabin", null, 2600f, true, 12f, 1.70f, 1.60f),
        new Cb43Domain.PartSpec("Fuselage_Cockpit", "Fuselage_Cabin", 1500f, true, 18f, 2.10f, 1.90f),
        new Cb43Domain.PartSpec("Engine_Deck", "Fuselage_Cabin", 2350f, true, 14f, 1.80f, 1.60f),
        new Cb43Domain.PartSpec("IrDiffuser_L", "Engine_Deck", 60f, false),
        new Cb43Domain.PartSpec("IrDiffuser_R", "Engine_Deck", 60f, false),
        new Cb43Domain.PartSpec("TailBoom", "Fuselage_Cabin", 420f, true, 6f, 1.30f, 1.20f),
        new Cb43Domain.PartSpec("HStab_L", "TailBoom", 40f, false),
        new Cb43Domain.PartSpec("HStab_R", "TailBoom", 40f, false),
        new Cb43Domain.PartSpec("TailFin", "TailBoom", 300f, true, 6f, 1.30f, 1.20f),
        new Cb43Domain.PartSpec("StubWing_L", "Fuselage_Cabin", 200f, false, 8f, 1.35f, 1.25f),
        new Cb43Domain.PartSpec("StubWing_R", "Fuselage_Cabin", 200f, false, 8f, 1.35f, 1.25f),
        new Cb43Domain.PartSpec("WingtipPod_L", "StubWing_L", 45f, false),
        new Cb43Domain.PartSpec("WingtipPod_R", "StubWing_R", 45f, false),
        new Cb43Domain.PartSpec("Sponson_L", "Fuselage_Cabin", 330f, false, 10f, 1.45f, 1.30f),
        new Cb43Domain.PartSpec("Sponson_R", "Fuselage_Cabin", 330f, false, 10f, 1.45f, 1.30f),
    };

    // Lift area in m2 and drag area in m2 of each part; the drag adds up to the 1.9 m2 of the armed aircraft in the design.
    public static (float Wing, float Drag) Aero(string part)
    {
        string kind = part.EndsWith("_L", StringComparison.Ordinal) || part.EndsWith("_R", StringComparison.Ordinal) ? part.Substring(0, part.Length - 2) : part;
        return kind switch
        {
            "Fuselage_Cabin" => (1.2f, .60f),
            "Fuselage_Cockpit" => (.6f, .27f),
            "Engine_Deck" => (.5f, .36f),
            "IrDiffuser" => (0f, .03f),
            "TailBoom" => (.5f, .10f),
            "HStab" => (1.2f, .02f),
            "TailFin" => (4.1f, .06f),
            "StubWing" => (3.4f, .08f),
            "WingtipPod" => (0f, .03f),
            "Sponson" => (.2f, .10f),
            _ => (0f, .02f),
        };
    }

    public const float WingIncidenceDeg = 15f;

    public static readonly Cb43Domain.TankSpec[] FuelTanks =
    {
        new Cb43Domain.TankSpec("Fuselage_Cabin", 1072f),
        new Cb43Domain.TankSpec("Sponson_L", 200f),
        new Cb43Domain.TankSpec("Sponson_R", 200f),
    };

    public static readonly Cb43Domain.GearSpec NoseGear = new Cb43Domain.GearSpec(
        wheelRadius: .24f, loadShare: .15f, travel: .28f,
        springRate: 160000f, dampingRate: 24000f, maxCompression: .24f,
        contactArea: .10f, foldDegrees: 90f);

    public static readonly Cb43Domain.GearSpec MainGear = new Cb43Domain.GearSpec(
        wheelRadius: .38f, loadShare: .425f, travel: .34f,
        springRate: 380000f, dampingRate: 52000f, maxCompression: .30f,
        contactArea: .16f, foldDegrees: 85.1f);

    // The skewed pin of the starboard main leg, in the aircraft's axes (right, up, ahead): a positive turn folds the wheel forward, in and
    // up beside the hull. The port leg turns about the same pin mirrored.
    public static readonly float[] MainPin = { -.8859f, -.3220f, .3337f };

    // Pylon and tip stations are left/right pairs: the anchor gets "_L" and "_R".
    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new Cb43Domain.HardpointSetSpec(ChinStation, "CHIN GUN (12.7 mm)", "ChinTurret_Yaw", Array.Empty<byte>(), new[] { ChinMountKey }),
        new Cb43Domain.HardpointSetSpec(TroopStation, "TROOP BAY", "Cabin_Interior", Array.Empty<byte>(), new[] { TroopMountKey }),
        new Cb43Domain.HardpointSetSpec(InnerStation, "INNER PYLONS", "Hardpoint_Inner", Array.Empty<byte>(), new[]
        {
            "RocketPod_70mm_x19", "RocketPod1_single", "Rocket2_4Pod", "AGM1_double", "AGM1_quad", "gunpod_20mm",
            "bomb_250_glide_single", "bomb_500_single", "VG_DropTank_Helo", "VG_DropTank_Light",
        }),
        new Cb43Domain.HardpointSetSpec(OuterStation, "OUTER PYLONS", "Hardpoint_Outer", Array.Empty<byte>(), new[]
        {
            "RocketPod_70mm_x19", "RocketPod1_single", "Rocket2_4Pod", "AGM1_double", "AGM1_quad", "AAM1_single", "IRMS1_double", "ECMPod1",
        }),
        new Cb43Domain.HardpointSetSpec(TipStation, "WINGTIP RAILS", "Hardpoint_Tip", Array.Empty<byte>(), new[]
        {
            "AGM1_single", "AAM1_single", "IRMS1_single",
        }),
    };

    /// <summary>The four ways the design is armed: a key for each station (null for an empty one) and the fuel in kilograms.</summary>
    public static readonly (string Name, float FuelKg, string[] Keys)[] Presets =
    {
        ("HEAVY GUNSHIP", 1472f, new[] { ChinMountKey, null, "RocketPod_70mm_x19", "RocketPod_70mm_x19", "AGM1_single" }),
        ("ASSAULT SQUAD", 1178f, new[] { ChinMountKey, TroopMountKey, "RocketPod_70mm_x19", null, "AGM1_single" }),
        ("ANTI ARMOR", 1472f, new[] { ChinMountKey, null, "RocketPod_70mm_x19", "AGM1_double", "AGM1_single" }),
        ("FERRY", 1472f, new[] { null, null, "VG_DropTank_Helo", null, null }),
    };

    // ---- liveries ----

    // The mod's two skins, in the order of the paint sheets.
    public static readonly string[] LiveryNames = { "BDF", "PALA" };

    /// <summary>The livery picked by name; without a known one the faction decides, and anything else is BDF.</summary>
    public static int LiveryIndex(string faction, string livery)
    {
        int i = livery == null ? -1 : Array.IndexOf(LiveryNames, livery);
        if (i >= 0) return i;
        return faction != null && (faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) ? 1 : 0;
    }

    public static bool IsHangarHostKey(string jsonKey) => string.Equals(jsonKey, HangarHostKey, StringComparison.Ordinal);

    private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
}
