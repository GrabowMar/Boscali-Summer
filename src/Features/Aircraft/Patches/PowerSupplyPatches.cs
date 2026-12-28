using HarmonyLib;

namespace BoscaliSummer.Features.Airframes.Patches;

[HarmonyPatch(typeof(PowerSupply), nameof(PowerSupply.SetFullyCharged))]
internal static class PowerSupplySetFullyChargedPatch
{
    private static bool Prefix(PowerSupply __instance)
    {
        if (__instance == null) return true;
        PowerSupplyCompat.Fill(__instance);
        return false;
    }
}

/// <summary>Fills the electrical power supply of an aircraft that spawns in the air; one that spawns on the ground keeps the charge the game gave it.</summary>
[HarmonyPatch(typeof(PowerSupply), "PowerSupply_OnSpawnedInPosition")]
internal static class PowerSupplySpawnChargePatch
{
    private static void Postfix(PowerSupply __instance, Aircraft ___aircraft)
    {
        if (__instance == null || ___aircraft == null || ___aircraft.definition == null) return;
        if (___aircraft.radarAlt <= ___aircraft.definition.spawnOffset.y + 1f) return;
        float capacity = PowerSupplyCompat.Capacity(__instance);
        if (capacity > __instance.charge) __instance.charge = capacity;
    }
}
