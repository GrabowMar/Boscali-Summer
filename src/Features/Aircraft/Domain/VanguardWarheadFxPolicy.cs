namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Effect prefab names for one warhead yield class; every field is a root prefab name in the game content.</summary>
internal sealed class WarheadFxSpec
{
    public readonly string Air, Armor, Terrain, Water, Underwater, Fizzle;
    public readonly string AirFallback, ArmorFallback, TerrainFallback, WaterFallback, UnderwaterFallback;

    public WarheadFxSpec(
        string air, string armor, string terrain, string water, string underwater, string fizzle,
        string airFallback = null, string armorFallback = null, string terrainFallback = null,
        string waterFallback = null, string underwaterFallback = null)
    {
        Air = air; Armor = armor; Terrain = terrain; Water = water; Underwater = underwater; Fizzle = fizzle;
        AirFallback = airFallback; ArmorFallback = armorFallback; TerrainFallback = terrainFallback;
        WaterFallback = waterFallback; UnderwaterFallback = underwaterFallback;
    }
}

internal enum WarheadFxResolution : byte
{
    None = 0,
    Known = 1,
    Custom = 2,
    YieldFallback = 3,
}

/// <summary>
/// Pure policy mapping a Vanguard missile key to its basegame detonation class. Runtime code only resolves prefabs
/// and assigns them; keeping the table here lets offline tests guard every yield class, water/underwater pairing, and
/// fizzle size without loading Unity.
/// </summary>
internal static class VanguardWarheadFxPolicy
{
    public const string MicroKey = "micro-1kg";
    public const string ZeroKey = "zero-fragments";
    public const string HadrianKey = "hadrian-zero";
    public const string VeilKey = "veil-canister";
    public const string DropTankKey = "drop-tank";
    public const string LightKey = "light-10kg";
    public const string MediumKey = "medium-100kg";
    public const string HeavyKey = "heavy-1000kg";
    public const string TempestKey = "tempest-thermobaric";
    public const string CrockettKey = "crockett-custom-nuclear";

    public static readonly WarheadFxSpec Micro = new WarheadFxSpec(
        "explosion_1kg", "explosion_1kg_armor", "explosion_1kg_dusty", "WaterSurfaceExplosion_1kg",
        "WaterSurfaceExplosion_1kg", "fizzle_small");

    public static readonly WarheadFxSpec Zero = new WarheadFxSpec(
        "fragments_small", "explosion_1kg", "explosion_1kg_dusty", "waterSplashSmall",
        "WaterSurfaceExplosion_1kg", "fizzle_small", terrainFallback: "explosion_1kg_dusty");

    public static readonly WarheadFxSpec Hadrian = new WarheadFxSpec(
        "fragments_small", "explosion_1kg", "explosion_1kg_dusty", "waterSplashSmall",
        "WaterSurfaceExplosion_1kg", "fizzle_medium", terrainFallback: "explosion_1kg_dusty");

    public static readonly WarheadFxSpec Veil = new WarheadFxSpec(
        "fragments_small", "fragments_small", "40mm_hit_dusty", "waterSplashSmall",
        "WaterSurfaceExplosion_1kg", "fizzle_small", terrainFallback: "explosion_1kg_dusty");

    public static readonly WarheadFxSpec DropTank = new WarheadFxSpec(
        "fragments_small", "explosion_10kg", "explosion_10kg_dusty", "waterSplashMed",
        "WaterSurfaceExplosion_10kg", "fizzle_medium", waterFallback: "WaterSurfaceExplosion_10kg");

    public static readonly WarheadFxSpec Light = new WarheadFxSpec(
        "explosion_10kg", "explosion_10kg_armor", "explosion_10kg_dusty", "WaterSurfaceExplosion_10kg",
        "WaterSurfaceExplosion_10kg", "fizzle_small");

    public static readonly WarheadFxSpec Medium = new WarheadFxSpec(
        "explosion_100kg", "explosion_100kg", "explosion_100kg_dusty", "WaterSurfaceExplosion_100kg",
        "WaterSurfaceExplosion_100kg", "fizzle_medium");

    public static readonly WarheadFxSpec Heavy = new WarheadFxSpec(
        "explosion_1000kg", "explosion_1000kg", "explosion_1000kg_dusty", "WaterSurfaceExplosion_1000kg",
        "UnderwaterExplosion_1000kg", "fizzle_medium");

    public static readonly WarheadFxSpec Tempest = new WarheadFxSpec(
        "explosion_100kg_thermobaric", "explosion_100kg_thermobaric", "explosion_100kg_dusty_thermobaric",
        "WaterSurfaceExplosion_1000kg", "UnderwaterExplosion_1000kg", "fizzle_medium",
        airFallback: "explosion_1000kg", armorFallback: "explosion_1000kg",
        terrainFallback: "explosion_1000kg_dusty", waterFallback: "WaterSurfaceExplosion_1000kg");

    public static readonly string[] KnownKeys =
    {
        "VG_AegisDart", "VG_GlaiveMicro", "VG_Wasp", "VG_WaspER", "VG_Hornet", "VG_AleX", "VG_MaldX", "VG_Hamilcar",
        "VG_Blackout", "VG_Glaive2D", "VG_Kestrel", "VG_Apogee", "VG_BaitChute", "VG_Sa74N",
        "VG_Hadrian", "VG_Veil", "VG_DropTank",
        "VG_Skyweb", "VG_FenrirAT",
        "VG_Remora", "VG_Manta", "VG_HawcX",
        "VG_Orca", "VG_Tecton", "VG_Tempest",
        "VG_Kraken", "VG_KrakenDart",
    };

    public static WarheadFxResolution Resolve(string key, float blastYieldKg, out WarheadFxSpec spec, out string className)
    {
        spec = null;
        className = null;
        if (string.IsNullOrEmpty(key)) return WarheadFxResolution.None;
        if (key == "VG_Crockett")
        {
            className = CrockettKey;
            return WarheadFxResolution.Custom;
        }
        switch (key)
        {
            case "VG_AegisDart":
            case "VG_GlaiveMicro":
            case "VG_Wasp":
            case "VG_WaspER":
            case "VG_Hornet":
            case "VG_AleX":
            case "VG_MaldX":
            case "VG_Hamilcar":
                spec = Micro; className = MicroKey; return WarheadFxResolution.Known;
            case "VG_Blackout":
            case "VG_Glaive2D":
            case "VG_Kestrel":
            case "VG_Apogee":
            case "VG_BaitChute":
            case "VG_Sa74N":
                spec = Zero; className = ZeroKey; return WarheadFxResolution.Known;
            case "VG_Hadrian":
                spec = Hadrian; className = HadrianKey; return WarheadFxResolution.Known;
            case "VG_Veil":
                spec = Veil; className = VeilKey; return WarheadFxResolution.Known;
            case "VG_DropTank":
                spec = DropTank; className = DropTankKey; return WarheadFxResolution.Known;
            case "VG_Skyweb":
            case "VG_FenrirAT":
            case "VG_Kraken":
            case "VG_KrakenDart":
                spec = Light; className = LightKey; return WarheadFxResolution.Known;
            case "VG_Remora":
            case "VG_Manta":
            case "VG_HawcX":
                spec = Medium; className = MediumKey; return WarheadFxResolution.Known;
            case "VG_Orca":
            case "VG_Tecton":
                spec = Heavy; className = HeavyKey; return WarheadFxResolution.Known;
            case "VG_Tempest":
                spec = Tempest; className = TempestKey; return WarheadFxResolution.Known;
        }
        // Unlisted Vanguard-prefixed munition: pick the warhead class its blast yield belongs to so a new store cannot
        // silently keep a heavy donor's 1000 kg fireball. Unknown strategic-yield shapes are left untouched for review.
        if (key.StartsWith("VG_", System.StringComparison.Ordinal) && blastYieldKg <= 5000f)
        {
            spec = ForYield(blastYieldKg);
            className = YieldClassOf(blastYieldKg);
            return WarheadFxResolution.YieldFallback;
        }
        return WarheadFxResolution.None;
    }

    public static WarheadFxSpec ForYield(float blastYieldKg)
    {
        if (blastYieldKg <= 0f) return Zero;
        if (blastYieldKg <= 2f) return Micro;
        if (blastYieldKg <= 25f) return Light;
        if (blastYieldKg <= 200f) return Medium;
        return Heavy;
    }

    public static string YieldClassOf(float blastYieldKg)
    {
        if (blastYieldKg <= 0f) return ZeroKey;
        if (blastYieldKg <= 2f) return MicroKey;
        if (blastYieldKg <= 25f) return LightKey;
        if (blastYieldKg <= 200f) return MediumKey;
        return HeavyKey;
    }

    public static bool Describes(WarheadFxSpec spec, string prefab, string primary, string fallback) =>
        spec != null && (prefab == primary || (!string.IsNullOrEmpty(fallback) && prefab == fallback));

    public static bool FieldsPresent(string key, string air, string armor, string terrain, string water, string underwater, string fizzle) =>
        !string.IsNullOrEmpty(air) && !string.IsNullOrEmpty(armor) && !string.IsNullOrEmpty(terrain) &&
        !string.IsNullOrEmpty(water) && !string.IsNullOrEmpty(underwater) && !string.IsNullOrEmpty(fizzle);

    public static bool Matches(WarheadFxSpec spec, string air, string armor, string terrain, string water, string underwater, string fizzle) =>
        spec != null &&
        Describes(spec, air, spec.Air, spec.AirFallback) &&
        Describes(spec, armor, spec.Armor, spec.ArmorFallback) &&
        Describes(spec, terrain, spec.Terrain, spec.TerrainFallback) &&
        Describes(spec, water, spec.Water, spec.WaterFallback) &&
        Describes(spec, underwater, spec.Underwater, spec.UnderwaterFallback) &&
        fizzle == spec.Fizzle;
}
