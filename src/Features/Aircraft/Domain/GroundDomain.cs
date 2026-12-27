using System;

namespace BoscaliSummer.Features.Airframes.Domain;

// Runtime ground-vehicle templates (nomodkit mods/boscalisummer/vehicles/DESIGN.md). Speeds in km/h like the game's
// GroundVehicle fields, masses in kg, lengths in metres. A size, armour, speed or acceleration of 0 keeps the donor's.
// Acceleration is GroundVehicleJob's drive multiplier (up to 5 m/s² per unit, mass-independent; 1.0 on every stock
// vehicle): it is also all the climbing force, and in the sandbox 0.6 and 0.15 stalled on a 16° slope that 0.8 climbed.
internal sealed class GroundSpec
{
    public string Id;            // vehicles/<Id> folder
    public string JsonKey;       // encyclopedia key and prefab name; never rename once shipped
    public string DonorKey;      // stock VehicleDefinition whose prefab and definition are cloned
    public string UnitName;
    public string Code;
    public string Description;
    public float LengthM, WidthM, HeightM;
    public float MassKg;
    public float Value;
    public float ArmorTier;
    public float RoadKph, OffroadKph;
    public float Acceleration;
    public float RideHeightM;    // physics root above the ground at rest = definition.spawnOffset.y
    public string ArtPrefix;     // textures are ArtPrefix + ".<material>_b|_n|_m"
    public string Model;         // BSMP logical name; missing => the template keeps the donor's visuals
    public GroundCockpit Cockpit; // the interior its crew sits in under unit control; null has none
    public GroundSeat Seat = GroundSeat.At(GroundCockpits.EyeNode);
    public int PrefabHash;

    // Bounding radius (metres) for Unit.maxRadius when the vehicle replaces the donor's dimensions.
    // Uses horizontal half-diagonal floored by height * 0.65 so tall walkers (MW-9), wide quadropods (QP-4) and huge
    // cruisers (Kolos) get accurate camera framing, obstacle clearance, and turret range-check margins.
    public float ComputeMaxRadius()
    {
        if (LengthM <= 0f && WidthM <= 0f && HeightM <= 0f) return 0f;
        float len = LengthM > 0f ? LengthM : WidthM;
        float wid = WidthM > 0f ? WidthM : LengthM;
        float horizRadius = 0.5f * (float)Math.Sqrt((double)len * len + (double)wid * wid);
        float heightRadius = HeightM * 0.65f;
        return Math.Max(2f, Math.Max(horizRadius, heightRadius));
    }
}

internal static class GroundSpecs
{
    public const string Subsystem = "ground";

    // Command posts keep the donor truck's size, armour, speeds and ride height; both donors weigh 20 t (+1 t shelter).
    // One shelter per truck: its own BSMP (the HLT one has a sub-frame) and its truck's paint on the shared UVs.
    public static readonly GroundSpec HltCommandPost = new GroundSpec
    {
        Id = "cp", JsonKey = "BS_HLTCommandPost", DonorKey = "HLT-R", UnitName = "HLT Command Post", Code = "HLT-CP",
        Description = "Stock HLT 8x8 carrying a command shelter. When it stops it raises a mast radar and two satcom " +
            "dishes and shares its radar picture over the datalink.",
        MassKg = 21000f, Value = 14f, RideHeightM = 0.9f,
        Cockpit = GroundCockpits.HltCab, Seat = GroundCockpits.HltSeat,
        ArtPrefix = "BoscaliSummer.Ground.CpHlt", Model = "BoscaliSummer.Ground.CpHlt.model", PrefabHash = 0x42534731, // 'BSG1'
    };

    public static readonly GroundSpec MsvCommandPost = new GroundSpec
    {
        Id = "cp", JsonKey = "BS_MSVCommandPost", DonorKey = "Truck2-R", UnitName = "MSV Command Post", Code = "MSV-CP",
        Description = "Stock MSV 8x8 carrying a command shelter. When it stops it raises a mast radar and two satcom " +
            "dishes and shares its radar picture over the datalink.",
        MassKg = 21000f, Value = 14f, RideHeightM = 1.26f,
        Cockpit = GroundCockpits.MsvCab, Seat = GroundCockpits.MsvSeat,
        ArtPrefix = "BoscaliSummer.Ground.CpMsv", Model = "BoscaliSummer.Ground.CpMsv.model", PrefabHash = 0x42534732, // 'BSG2'
    };

    public static readonly GroundSpec Rk6 = new GroundSpec
    {
        Id = "rk6", JsonKey = "BS_RK6Lasica", DonorKey = "AFV8_IFV", UnitName = "RK-6 Lasica", Code = "RK-6",
        Description = "Fast 6x6 scout with a 30 mm unmanned turret, two ATGM tubes and a mast sensor that sees out " +
            "to 9 km. Leads recon brigades.",
        LengthM = 7.3f, WidthM = 3.0f, HeightM = 2.9f, MassKg = 17000f, Value = 2.6f, ArmorTier = 2f,
        RoadKph = 120f, OffroadKph = 75f, Acceleration = 1.6f, RideHeightM = 1.4f,
        Cockpit = GroundCockpits.Ifv,
        ArtPrefix = "BoscaliSummer.Ground.Rk6", Model = "BoscaliSummer.Ground.Rk6.model", PrefabHash = 0x42534733, // 'BSG3'
    };

    public static readonly GroundSpec Mw9 = new GroundSpec
    {
        Id = "mw9", JsonKey = "BS_MW9Zubr", DonorKey = "AFV8_IFV", UnitName = "MW-9 Zubr", Code = "MW-9",
        Description = "Heavy biped assault walker with a casemate visor head, quad 30 mm shoulder autocannons and a " +
            "four-cell ATGM pod; dominates broken ground and urban approaches.",
        LengthM = 4.8f, WidthM = 4.6f, HeightM = 6.6f, MassKg = 29000f, Value = 5.2f, ArmorTier = 3.5f,
        RoadKph = 52f, OffroadKph = 46f, Acceleration = 0.9f, RideHeightM = 3.20f,
        Cockpit = GroundCockpits.Mech,
        ArtPrefix = "BoscaliSummer.Ground.Mw9", Model = "BoscaliSummer.Ground.Mw9.model", PrefabHash = 0x42534738, // 'BSG8'
    };

    public static readonly GroundSpec Qp4 = new GroundSpec
    {
        Id = "qp4", JsonKey = "BS_QP4Karakurt", DonorKey = "AFV8_IFV", UnitName = "QP-4 Karakurt", Code = "QP-4",
        Description = "Agile 12 t unmanned mountain and ruins spider combat robot. Narrow wasp-waisted core on an exposed " +
            "X-truss spine with slender crampon-claw legs, skeletal RWS, twin autocannons, six ATGMs and mast EO/IR.",
        LengthM = 5.0f, WidthM = 5.2f, HeightM = 2.62f, MassKg = 12000f, Value = 5.8f, ArmorTier = 3f,
        RoadKph = 76f, OffroadKph = 68f, Acceleration = 1.45f, RideHeightM = 1.40f,
        Cockpit = GroundCockpits.Remote, Seat = GroundSeat.At(GroundCockpits.SensorNode),
        ArtPrefix = "BoscaliSummer.Ground.Qp4", Model = "BoscaliSummer.Ground.Qp4.model", PrefabHash = 0x42534739, // 'BSG9'
    };

    public static readonly GroundSpec Ldc8 = new GroundSpec
    {
        Id = "ldc8", JsonKey = "BS_LDC8Roj", DonorKey = "Truck2-MLRS", UnitName = "LDC-8 Roj", Code = "LDC-8",
        Description = "Armoured 8-axle drone carrier. Its elevating 24-cell magazine fires salvos of loitering " +
            "munitions at datalink and fire-support targets.",
        LengthM = 16.5f, WidthM = 3.6f, HeightM = 4.0f, MassKg = 38000f, Value = 18f, ArmorTier = 2f,
        RoadKph = 80f, OffroadKph = 40f, Acceleration = 1f, RideHeightM = 1.25f,
        Cockpit = GroundCockpits.Ldc8Cab,
        ArtPrefix = "BoscaliSummer.Ground.Ldc8", Model = "BoscaliSummer.Ground.Ldc8.model", PrefabHash = 0x42534735, // 'BSG5'
    };

    // DESIGN.md asks for armour tier 7 once the tiers are checked. The game compares armorTier with each weapon's
    // WeaponInfo.armorTierEffectiveness (CombatAI.AnalyzeTarget, Turret target scoring), so a tier above every
    // weapon's would leave the cruiser untargetable by AI. Kept at the MBT's 6 until the weapon tiers are measured.
    public static readonly GroundSpec Kolos = new GroundSpec
    {
        Id = "kolos", JsonKey = "BS_KolosCruiser", DonorKey = "MBT", UnitName = "Kolos Land Cruiser", Code = "KOLOS",
        Description = "Tracked land warship on four independent track units: two twin 155 mm naval railgun turrets, " +
            "a 24-cell ship VLS (NL-98 SAM and AGM-48 strike), four 30 mm naval CIWS, an 80 kW naval air-defense " +
            "laser, and a 60 km naval radar. Slow, enormous, armed for everything.",
        LengthM = 42f, WidthM = 18f, HeightM = 15f, MassKg = 3800000f, Value = 120f, ArmorTier = 6f,
        RoadKph = 30f, OffroadKph = 22f, Acceleration = 1f, RideHeightM = 2.6f,
        Cockpit = GroundCockpits.Bridge,
        ArtPrefix = "BoscaliSummer.Ground.Kolos", Model = "BoscaliSummer.Ground.Kolos.model", PrefabHash = 0x42534736, // 'BSG6'
    };

    public static readonly GroundSpec Dlv2 = new GroundSpec
    {
        Id = "dlv2", JsonKey = "BS_DLV2Sokolnik", DonorKey = "Truck2-L", UnitName = "DLV-2 Sokolnik", Code = "DLV-2",
        Description = "Armoured 6-axle drone launcher. One sealed box holds a Hammerhead, a Manta, two Sakers or four " +
            "Remoras. Take control of the truck and launch: the box rises, the seal opens and you leave on rails.",
        LengthM = 15f, WidthM = 3.6f, HeightM = 4.0f, MassKg = 36000f, Value = 18f, ArmorTier = 2f,
        RoadKph = 80f, OffroadKph = 40f, Acceleration = 1f, RideHeightM = 1.25f,
        Cockpit = GroundCockpits.Dlv2Cab,
        ArtPrefix = "BoscaliSummer.Ground.Dlv2", Model = "BoscaliSummer.Ground.Dlv2.model", PrefabHash = 0x42534737, // 'BSG7'
    };

    // Registration order = network index order, identical on host and clients.
    public static readonly GroundSpec[] All = { HltCommandPost, MsvCommandPost, Rk6, Mw9, Qp4, Ldc8, Kolos, Dlv2 };
}

// Stock GroundVehicleJob suspension: one ray from the unit root along its down axis finds radarAlt (root height above
// the ground plane); the spring pushes springRate * max(suspensionTravel - radarAlt, 0) along the ground normal and
// the damper adds dampingRate * closing speed (compression only); nothing acts above 2 * suspensionTravel.
// Stock vehicles use springRate = 50 * mass and dampingRate = springRate / 10 (HLT-R and Truck2-R 20 t: 1e6; AFV8 30 t:
// 1.5e6; Linebreaker 40 t: 2e6; MBT 59 t: 3e6, travel 1.10 / 1.405 / 1.8 / 1.5 / 1.7, spawnOffset.y 0.9 / 1.26 / 1.6 /
// 1.35 / 1.55), so every vehicle sags g / 50 = 0.196 m, rings at sqrt(50) = 7.1 rad/s with damping ratio
// 5 / sqrt(50) = 0.35, whatever its mass. Sizing:
//     springRate = 50 * m,  dampingRate = 5 * m,  suspensionTravel = rideHeight + g / 50
// so the resting root sits exactly at rideHeight (= spawnOffset.y, where TryAttachToSurface places it).
internal readonly struct GroundSuspension
{
    public const float Gravity = 9.81f;
    public const float SpringPerKg = 50f;
    public const float DampingPerSpring = 0.1f;
    public const float Sag = Gravity / SpringPerKg;

    public readonly float Travel;
    public readonly float SpringRate;
    public readonly float DampingRate;

    public GroundSuspension(float travel, float springRate, float dampingRate)
    {
        Travel = travel;
        SpringRate = springRate;
        DampingRate = dampingRate;
    }

    public static GroundSuspension Size(float rideHeightM, float massKg)
    {
        if (!(rideHeightM > 0f) || !(massKg > 0f)) throw new ArgumentOutOfRangeException(nameof(massKg), "ride height and mass must be positive");
        float spring = SpringPerKg * massKg;
        return new GroundSuspension(rideHeightM + Sag, spring, spring * DampingPerSpring);
    }

    // Root height above the ground where the spring carries the weight.
    public static float RestHeight(float travel, float springRate, float massKg) => travel - massKg * Gravity / springRate;
}
