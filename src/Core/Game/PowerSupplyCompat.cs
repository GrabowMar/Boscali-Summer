using HarmonyLib;
using UnityEngine;

namespace BoscaliSummer.Core.Game;

// 0.35 kept PowerSupply.maxCharge as the stock capacity and moved modifiers into a private
// extraCapacitance field. Read both through GameRefs so gauges and clamps keep using total capacity.
internal static class PowerSupplyCompat
{
    internal static float ExtraCapacitance(PowerSupply supply)
    {
        if (supply == null) return 0f;
        AccessTools.FieldRef<object, float> read = GameRefs.NativeCore.PowerSupplyExtraCapacitance;
        return read != null ? read(supply) : 0f;
    }

    internal static float Capacity(PowerSupply supply)
    {
        if (supply == null) return 0f;
        float total = supply.maxCharge + ExtraCapacitance(supply);
        return total > 0f ? total : 0f;
    }

    internal static void SetChargeFraction(PowerSupply supply, float fraction)
    {
        if (supply == null) return;
        supply.charge = Mathf.Clamp01(fraction) * Capacity(supply);
    }

    internal static void Fill(PowerSupply supply)
    {
        if (supply == null) return;
        supply.charge = Capacity(supply);
    }
}
