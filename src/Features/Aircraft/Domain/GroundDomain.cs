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
    public string KindKey;       // stock vehicle it counts as (type, role, icons, capture strength); null: the donor
    public string ArmorKey;      // stock vehicle whose hull armour it wears; null keeps the donor's
    public string UnitName;
    public string Code;
    public string Description;
    public float LengthM, WidthM, HeightM;
    public float RadiusM;        // what others steer around, where that is less than its size asks for; 0: its size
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
    public GroundGun Gun;        // its main gun where the donor's is another calibre; null keeps the donor's
    public GroundGunSector[] GunStops; // where its own body stands in the gun's way; null: nowhere
    public int PrefabHash;

    // Bounding radius (metres) for Unit.maxRadius when the vehicle replaces the donor's dimensions.
    // Uses horizontal half-diagonal floored by height * 0.65 so tall walkers (MW-9), wide quadropods (QP-4) and huge
    // cruisers (Kolos) get accurate camera framing, obstacle clearance, and turret range-check margins.
    public float ComputeMaxRadius()
    {
        if (RadiusM > 0f) return RadiusM;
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

    // The militias' three. The blueprints of the TK-79 and the KR-375 name other donors; they stand on the AFV8 all the same,
    // whose parts are known, and take their kind and their armour from the stock vehicle they are closest to.
    public static readonly GroundSpec Tk79 = new GroundSpec
    {
        Id = "tk79", JsonKey = "BS_TK79Sirocco", DonorKey = "AFV8_IFV", KindKey = "LCV45", ArmorKey = "LCV45",
        UnitName = "TK-79 Sirocco", Code = "TK-79",
        Description = "Plated 4x4 pickup with a 14.5 mm machine gun behind a shield on its bed. Fast and cheap, a danger to " +
            "trucks, helicopters and drones, and no match for anything with armour.",
        LengthM = 5.4f, WidthM = 2.02f, HeightM = 2.66f, MassKg = 3550f, Value = 0.85f, ArmorTier = 1f,
        RoadKph = 115f, OffroadKph = 78f, Acceleration = 1.65f, RideHeightM = 0.9f,
        Cockpit = GroundCockpits.Tk79Cab, Gun = GroundGuns.Tk79Hmg,
        GunStops = new[] { new GroundGunSector(0f, 42f, -3.9f) }, // the cab
        ArtPrefix = "BoscaliSummer.Ground.Tk79", Model = "BoscaliSummer.Ground.Tk79.model", PrefabHash = 0x42534741, // 'BSGA'
    };

    public static readonly GroundSpec Bv72 = new GroundSpec
    {
        Id = "bv72", JsonKey = "BS_BV72Jackal", DonorKey = "AFV8_IFV", UnitName = "BV-72 Jackal", Code = "BV-72",
        Description = "Low tracked infantry fighting vehicle in slat armour. Its 30 mm gun elevates to 72 degrees, high enough " +
            "for rooftops and helicopters, and a two-cell guided missile box rises out of the turret roof.",
        LengthM = 7.35f, WidthM = 3.52f, HeightM = 2.56f, MassKg = 15500f, Value = 2.2f, ArmorTier = 2f,
        RoadKph = 68f, OffroadKph = 48f, Acceleration = 1f, RideHeightM = 1.15f,
        Cockpit = GroundCockpits.Ifv,
        ArtPrefix = "BoscaliSummer.Ground.Bv72", Model = "BoscaliSummer.Ground.Bv72.model", PrefabHash = 0x42534743, // 'BSGC'
    };

    public static readonly GroundSpec Kr375 = new GroundSpec
    {
        Id = "kr375", JsonKey = "BS_KR375Barge", DonorKey = "AFV8_IFV", KindKey = "SPAAG1", ArmorKey = "Truck2-L",
        UnitName = "KR-375 Barge", Code = "KR-375",
        Description = "6x6 truck with twin 23 mm guns and two anti-aircraft missiles on its bed. It fires on the move, over its own " +
            "cab only from 13 degrees up, and below the horizon only once it has stopped and dropped its sides.",
        LengthM = 7.5f, WidthM = 2.54f, HeightM = 3.26f, MassKg = 11900f, Value = 1.7f, ArmorTier = 1.5f,
        RoadKph = 82f, OffroadKph = 52f, Acceleration = 1.05f, RideHeightM = 1.2f,
        Cockpit = GroundCockpits.Kr375Cab, Gun = GroundGuns.Kr375Twin23,
        // The cab; the bed's headboard; the tower behind the cab, in the way of the missiles that ride beside the guns.
        GunStops = new[] { new GroundGunSector(0f, 28f, 13f), new GroundGunSector(0f, 38f, 0f), new GroundGunSector(-37f, 9f, 12f) },
        ArtPrefix = "BoscaliSummer.Ground.Kr375", Model = "BoscaliSummer.Ground.Kr375.model", PrefabHash = 0x42534744, // 'BSGD'
    };

    // Five cars that follow the way of the first bogie and lay their own track (GroundTrainDomain). Its root is that bogie, so
    // its radius is a car's: at its real length every driver would keep 43 m away from its front and still run into its tail.
    public static readonly GroundSpec At86 = new GroundSpec
    {
        Id = "at86", JsonKey = "BS_AT86Bulwark", DonorKey = "MBT", UnitName = "AT-86 Bulwark", Code = "AT-86",
        Description = "Armoured train of five cars that lays its own track and takes it up again behind it. It carries a 57 mm " +
            "gun, a 155 mm railgun, 24 missile cells, a twin 30 mm point defence gun, an 80 kW laser, short-range anti-aircraft " +
            "missiles at both ends and a naval radar. It needs room to turn, and backs up only along the way it came.",
        LengthM = 85.2f, WidthM = 3.54f, HeightM = 5.96f, RadiusM = 11f, MassKg = 558000f, Value = 90f, ArmorTier = 4f,
        RoadKph = 110f, OffroadKph = 60f, Acceleration = 0.9f, RideHeightM = 1.5f,
        Cockpit = GroundCockpits.Bridge, Gun = GroundGuns.At86Dp57,
        ArtPrefix = "BoscaliSummer.Ground.At86", Model = "BoscaliSummer.Ground.At86.model", PrefabHash = 0x42534745, // 'BSGE'
    };

    public static readonly GroundSpec Od14 = new GroundSpec
    {
        Id = "od14", JsonKey = "BS_OD14Redoubt", DonorKey = "AFV8_IFV", UnitName = "OD-14 Redoubt", Code = "OD-14",
        Description = "Colossal 78-tonne orbital invasion bastion and beachhead citadel. Descends under hypersonic plasma, grid fins, " +
            "speedbrakes and eight canted retro thrusters, absorbs touchdown on crush-core outriggers, then unpacks a twin 30 mm turret, " +
            "4-cell ATGM box, 8-cell VLS SAM deck, 3D phased-array radar, two combat UGVs, four Fenrir scouts and three infantry nests.",
        LengthM = 15.3f, WidthM = 15.3f, HeightM = 16.8f, RadiusM = 10.8f, MassKg = 78000f, Value = 28.0f, ArmorTier = 4.5f,
        RoadKph = 0f, OffroadKph = 0f, Acceleration = 0f, RideHeightM = 4.20f,
        Cockpit = GroundCockpits.Remote, Seat = GroundSeat.At(GroundCockpits.SensorNode), Gun = GroundGuns.Od14Auto30,
        ArtPrefix = "BoscaliSummer.Ground.Od14", Model = "BoscaliSummer.Ground.Od14.model", PrefabHash = 0x42534747, // 'BSGG'
    };

    public static readonly GroundSpec Ex3 = new GroundSpec
    {
        Id = "ex3", JsonKey = "BS_EX3Rys", DonorKey = "AFV8_IFV", UnitName = "EX-3 Rys", Code = "EX-3",
        Description = "Compact 6.4 t jump-jet exo-mech: slab armour with 3+3 ERA bricks, a four-lens EO/IR head, a 20 mm autocannon in the " +
            "right forearm, six 70 mm micro-missiles at the rear right and a deflector emitter on the left arm. It leaps, dashes, " +
            "flies short hops on its jets, strafes in a hover and slams down on its target.",
        LengthM = 2.69f, WidthM = 2.60f, HeightM = 4.04f, MassKg = 6400f, Value = 4.2f, ArmorTier = 2.5f,
        RoadKph = 105f, OffroadKph = 88f, Acceleration = 2.2f, RideHeightM = 2.05f,
        Cockpit = GroundCockpits.Ex3Cab, Gun = GroundGuns.Ex3Auto20,
        ArtPrefix = "BoscaliSummer.Ground.Ex3", Model = "BoscaliSummer.Ground.Ex3.model", PrefabHash = 0x42534758, // 'BSGX'
    };

    // Registration order = network index order, identical on host and clients: new vehicles go to the end.
    public static readonly GroundSpec[] All = { HltCommandPost, MsvCommandPost, Rk6, Mw9, Qp4, Ldc8, Kolos, Dlv2, Tk79, Bv72, Kr375, At86, Od14, Ex3 };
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
