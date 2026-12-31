using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// UH-14 Heron: a light utility helicopter that can be armed. One engine, a three-blade rotor, a tail rotor on the port side,
// sliding doors with a folding machine gun in each, eight seats, outriggers for rocket pods and missiles.
// Numbers from the design (nomodkit mods/boscalisummer/docs/design/uh14-heron). Model origin: on the rotor axis, 1.55 m above the skids.
internal static class Uh14Domain
{
    public const string JsonKey = "BS_UH14Heron";
    public const string Code = "UH-14";
    public const string UnitName = "UH-14 Heron";
    public const string Subsystem = "uh14";
    public const string DonorKey = "UtilityHelo1";
    public const int PrefabHash = 0x42535534; // "BSU4"

    public const string BundleName = "BoscaliSummer.UH14Heron.uh14-heron.bundle";
    public const string InternalsBundleName = "BoscaliSummer.UH14Heron.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.UH14Heron.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.UH14Heron.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.UH14Heron.AirframeDiagram";
    public const string AirframePrefabName = "BS_UH14Heron";

    public const string DoorGunMountKey = "BS_UH14_DoorGuns";
    public const string TroopMountKey = "BS_UH14_Troops";
    public const string GunDonorMountKey = "turret_20mm_rotary";
    public const string GunDonorFallbackKey = "turret_30mm_chaingun";

    public const float LengthM = 12.9f;
    public const float WidthM = 3.0f;
    public const float HeightM = 4.55f;
    public const float SpawnOffsetY = 1.55f; // skids to origin

    public const float EmptyMassKg = 2460f;
    public const float MaxMassKg = 4400f;
    public const float FuelInternalKg = 624f;
    public const float MaxSpeedMs = 70f; // 136 kt, never to be exceeded
    public const float GLimit = 3f;
    public const float ValueCredits = 14f;
    public const float RadarSize = .28f;
    public const float ArmorTier = 1f;
    public const int RankRequired = 0;

    // One turboshaft; the gearbox takes less than the engine can give.
    public const float WattsPerShp = 745.7f;
    public const float EnginePowerW = 1500f * WattsPerShp;
    public const float GearboxPowerW = 1180f * WattsPerShp;
    public const float FuelMaxKgS = .32f * (EnginePowerW / 1000f) / 3600f;
    public const float HotPowerAt1Km = .86f; // share of the power left at 1,000 m

    public const float RotorRadiusM = 7.1f;
    public const float RotorRpm = 304f;
    public const float RotorTiltDeg = 5f;
    public const float RotorBlades = 3f;
    public const float TailRotorRpm = 1588f;
    public const float TailRotorMaxN = 7534f;
    public const float TailArmM = 8.85f; // rotor axis to tail rotor

    // The game's rotor lifts by tip speed and a lift number. Its coaxial pair stays as the engine of the flight model, both on one axis:
    // each half carries half the weight. Scaled from the CH-56, whose rotors hover 10 t each at 1.6 times the stock number and 212 m/s.
    public const float TipSpeedMs = 2f * (float)Math.PI * RotorRadiusM * RotorRpm / 60f;
    public const float LiftScale = 1.6f * (MaxMassKg / 2f / 10000f) * (212f / TipSpeedMs) * (212f / TipSpeedMs);

    // Skids: the legs turn on lugs under the belly. The game's landing gear knows wheels, so four small ones stand where the shoes are.
    public const float SkidTravelM = .16f;
    public const float SkidHalfTrackM = 1.34f;
    public const float SkidArmM = .89f; // hinge to skid
    // Outboard of the skid's hit shape: that swings up and out with its leg, and a ray under it reads the skid itself as ground and breaks.
    public const float SkidContactHalfM = 1.52f;
    public const float SkidContactFrontM = 1.75f; // ahead of the origin
    public const float SkidContactRearM = -.90f;
    public const float SkidSpringN = 160000f; // per contact: sinks 5 cm under the empty weight and reaches the stop at 2.6 g
    public const float SkidDampN = 14000f;

    public const float DoorSlideM = 1.5f;
    public const float DoorSeconds = 1.6f;
    public const float CrewDoorDeg = 75f;
    public const float CowlDoorDeg = 70f;
    public const float DoorsOpenBelowMs = 62f; // the doors stand open in slow flight and are shut for the dash

    public const float GlassUnderHood = .14f; // share of each display that the hood hides from the pilots

    public const float GunStowDeg = 118f; // the arm swings in behind the door post
    public const float GunStowRaiseDeg = 78f; // muzzle up
    public const float GunSeconds = 1.8f;
    public const int GunRounds = 400; // for each gun: the box on its yoke and one behind it
    public const float GunRpm = 850f;
    public const float GunMuzzleVelocity = 850f;
    public const float GunArcDeg = 35f;
    public const float GunUpDeg = 15f;
    public const float GunDownDeg = 20f;

    public const int TroopCount = 8;
    public const float TroopKg = 108f;

    public const int GunStation = 0;
    public const int CabinStation = 1;
    public const int PodStation = 2;
    public const int RailStation = 3;
    public const int StationCount = 4;

    // Exterior AeroParts, named like the model's nodes, parents first; they add up to the empty weight.
    public static readonly Cb43Domain.PartSpec[] ExteriorParts =
    {
        new Cb43Domain.PartSpec("Fuselage_Cabin", null, 660f, true, 3f, 1.20f, 1.15f),
        new Cb43Domain.PartSpec("Fuselage_Cockpit", "Fuselage_Cabin", 450f, true, 5f, 1.25f, 1.25f),
        new Cb43Domain.PartSpec("Fuselage_Nose", "Fuselage_Cockpit", 120f, false),
        new Cb43Domain.PartSpec("Fuselage_Engine", "Fuselage_Cabin", 255f, true, 2f, 1.10f, 1.10f),
        new Cb43Domain.PartSpec("Exhaust", "Fuselage_Engine", 30f, false),
        new Cb43Domain.PartSpec("CowlDoor_L", "Fuselage_Engine", 10f, false),
        new Cb43Domain.PartSpec("CowlDoor_R", "Fuselage_Engine", 10f, false),
        new Cb43Domain.PartSpec("Rotor_Mast", "Fuselage_Engine", 295f, true, 3f, 1.20f, 1.20f),
        new Cb43Domain.PartSpec("Fuselage_Aft", "Fuselage_Cabin", 100f, true, 3f, 1.10f, 1.10f),
        new Cb43Domain.PartSpec("Tailboom", "Fuselage_Aft", 150f, false),
        new Cb43Domain.PartSpec("Stabilizer_L", "Tailboom", 20f, false),
        new Cb43Domain.PartSpec("Stabilizer_R", "Tailboom", 20f, false),
        new Cb43Domain.PartSpec("TailBumper", "Tailboom", 10f, false),
        new Cb43Domain.PartSpec("Fin", "Tailboom", 55f, false),
        new Cb43Domain.PartSpec("TailRotorHub", "Fin", 40f, false),
        new Cb43Domain.PartSpec("Skid_L", "Fuselage_Cabin", 67.5f, false),
        new Cb43Domain.PartSpec("Skid_R", "Fuselage_Cabin", 67.5f, false),
        new Cb43Domain.PartSpec("CrewDoor_L", "Fuselage_Cockpit", 15f, false),
        new Cb43Domain.PartSpec("CrewDoor_R", "Fuselage_Cockpit", 15f, false),
        new Cb43Domain.PartSpec("Door_L", "Fuselage_Cabin", 35f, false),
        new Cb43Domain.PartSpec("Door_R", "Fuselage_Cabin", 35f, false),
    };

    // Two cells under the floor, three behind the cabin.
    public static readonly Cb43Domain.TankSpec[] FuelTanks =
    {
        new Cb43Domain.TankSpec("Fuselage_Cabin", 300f),
        new Cb43Domain.TankSpec("Fuselage_Aft", 324f),
    };

    // Stations with a left and a right half: the anchor gets "_L" and "_R". The outer rails need the pods' outriggers, not the pods.
    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new Cb43Domain.HardpointSetSpec(GunStation, "DOOR GUNS", "DoorGun_Arm", Array.Empty<byte>(), new[] { DoorGunMountKey }),
        new Cb43Domain.HardpointSetSpec(CabinStation, "CABIN", "Cabin_Seats", Array.Empty<byte>(), new[] { TroopMountKey }),
        new Cb43Domain.HardpointSetSpec(PodStation, "OUTRIGGERS", "Hardpoint_Pod", Array.Empty<byte>(), new[]
        {
            "RocketPod1_single", "Rocket2_4Pod", "gunpod_20mm", "AGM1_double", "IRMS1_double", "ECMPod1", "VG_DropTank_Light",
        }),
        new Cb43Domain.HardpointSetSpec(RailStation, "OUTER RAILS", "Hardpoint_ATGM", Array.Empty<byte>(), new[]
        {
            "AGM1_single", "AGM1_double", "IRMS1_single",
        }),
    };

    // The blueprint's four fits, one mount per station. Medevac flies light: the cabin is what the crew made of it.
    public static readonly (string Name, string[] Mounts, float Fuel)[] Presets =
    {
        ("UTILITY, 8 TROOPS", new[] { DoorGunMountKey, TroopMountKey, null, null }, 1f),
        ("BUSH GUNSHIP", new[] { DoorGunMountKey, null, "RocketPod1_single", "AGM1_double" }, 1f),
        ("MEDEVAC, LIGHT", new string[] { null, null, null, null }, 1f),
        ("FERRY", new[] { null, null, "VG_DropTank_Light", null }, .6f), // two full tanks of 665 kg; they refill the cells on the way
    };

    public static bool IsHangarHostKey(string jsonKey) => string.Equals(jsonKey, DonorKey, StringComparison.Ordinal);

    /// <summary>Weight of a preset at take-off, with two pilots and their fluids: what it may not exceed is <see cref="MaxMassKg"/>.</summary>
    public static float TakeOffKg(float storesKg, float fuelShare, int people) => EmptyMassKg + 220f + storesKg + FuelInternalKg * fuelShare + people * TroopKg;

    // Sideways push of the tail rotor (to port is positive) for a yaw order, nose right positive. It fades with the square of its speed.
    public static float TailRotorThrust(float yaw, float rpmRatio, float health)
    {
        float r = Clamp(rpmRatio, 0f, 1.1f);
        return TailRotorMaxN * Clamp(yaw, -1f, 1f) * r * r * Clamp(health, 0f, 1f);
    }

    // The collective's low end while the rotor is slow: the blades take less pitch until the engine has caught the rotor again. With the
    // lever held at the top the drag would otherwise run it down and leave it there.
    public static float DroopCollectiveMin(float builtMin, float rpmRatio) => builtMin - Clamp((.97f - rpmRatio) * 4f, 0f, .6f);

    // Without its tail rotor the hull turns against the main rotor, which goes round counter-clockwise from above: nose to starboard.
    public static float LostTailTorque(float powerW, float rpmRatio)
    {
        if (rpmRatio < .05f) return 0f;
        float omega = Math.Max(.4f, rpmRatio) * RotorRpm * (float)Math.PI / 30f;
        return Clamp(powerW, 0f, GearboxPowerW) / omega;
    }

    // The leg turns up by this much when its skid is pushed up, and hangs a little once it leaves the ground.
    public static float SkidLegDeg(float compressionM) =>
        (float)(Math.Asin(Clamp(compressionM, -.06f, SkidTravelM) / SkidArmM * 1.09) * 180.0 / Math.PI);

    // The stabilizer follows the stick, 12 degrees each way.
    public static float StabilizerDeg(float pitch) => 12f * Clamp(pitch, -1f, 1f);

    // Doors open on the ground and in slow flight, or whenever the guns are wanted; shut for the dash, and never while a gun stands in the way.
    public static bool DoorsWanted(float speedMs, bool gunsFitted, bool gunsStowed, bool parkedCold) =>
        !parkedCold && speedMs < DoorsOpenBelowMs || gunsFitted && !gunsStowed;

    public static float Angle(DialKind dial, float value) => dial switch
    {
        DialKind.Speed => Sweep(value, 0f, 140f, -135f, 135f),
        _ => value / 1000f * 360f % 360f,
    };

    private static float Sweep(float value, float low, float high, float from, float to) =>
        from + (to - from) * Clamp((value - low) / (high - low), 0f, 1.04f);

    private static float Clamp(float value, float min, float max) => value < min ? min : value > max ? max : value;
}

/// <summary>The standby instruments on the UH-14's dash. Their faces are painted, their needles turn.</summary>
internal enum DialKind : byte { Speed, Height }
