using System;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Pure mount mass/cost accounting shared by the runtime store builders and the offline/QA audit.</summary>
internal static class VanguardMountMetadata
{
    public const string HailstormKey = "VG_Hailstorm_Pod";
    public const float HailstormEmptyMassKg = 145f;
    public const float HailstormLoadedMassKg = 188f;
    public const int HailstormShellCount = 24;
    public const int HailstormMuzzleCount = 12;
    public const float HailstormPodCost = 0.35f;

    public static float HailstormShellCostPerMuzzle => HailstormPodCost / (HailstormShellCount * (float)HailstormMuzzleCount);

    // WeaponChecker.GetMountCost sums emptyCost + costPerRound * ammo; the per-muzzle rate times 24 shells must total $0.35M.
    public static float HailstormEmptyCost => HailstormPodCost - HailstormShellCostPerMuzzle * HailstormShellCount;

    public static float HailstormShellMassKg => (HailstormLoadedMassKg - HailstormEmptyMassKg) / HailstormShellCount;

    public static float ExpectedMass(string key, float emptyMass, float massPerRound, int ammo)
    {
        // Hailstorm deliberately keeps info.massPerRound at zero (12 muzzles would deduct 12x per shell);
        // HailstormMassTracker accounts for the 43 kg of shells directly.
        if (key == HailstormKey) return HailstormLoadedMassKg;
        return emptyMass + massPerRound * Math.Max(1, ammo);
    }

    public static float DisplayedCost(float emptyCost, float costPerRound, int ammo) =>
        emptyCost + costPerRound * Math.Max(1, ammo);

    public static string Validate(string key, string name, float mass, float emptyMass, float massPerRound,
        float emptyCost, float costPerRound, int ammo)
    {
        if (string.IsNullOrEmpty(name)) return "empty mount name";
        if (ammo <= 0) return "ammo " + ammo + " must be positive";
        if (mass <= 0f) return "mass " + mass + " must be positive";
        if (emptyMass < 0f) return "emptyMass " + emptyMass + " must not be negative";
        float expectedMass = ExpectedMass(key, emptyMass, massPerRound, ammo);
        if (Math.Abs(mass - expectedMass) > 0.05f)
            return "mass " + mass.ToString("0.##") + " != expected " + expectedMass.ToString("0.##");
        if (emptyCost < 0f) return "emptyCost " + emptyCost + " must not be negative";
        if (costPerRound < 0f) return "costPerRound " + costPerRound + " must not be negative";
        if (key == HailstormKey)
        {
            float total = DisplayedCost(emptyCost, costPerRound, ammo);
            if (Math.Abs(total - HailstormPodCost) > 0.001f)
                return "loadout cost " + total.ToString("0.###") + " != " + HailstormPodCost;
        }
        return null;
    }
}
