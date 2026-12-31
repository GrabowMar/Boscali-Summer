using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Wing.Domain;

/// <summary>Who may buy a vehicle or ship at an airfield, and how much room each needs on arrival.</summary>
internal static class UnitDeliveryRules
{
    public static bool FromDepot(float lengthM) => lengthM <= UnitOrders.DepotLength;

    public static UnitOrderProblem Check(bool offered, bool allowed, bool ownField, bool needsDepot, bool hasDepot, float price, float funds)
    {
        if (!offered || !ownField || !float.IsFinite(price) || price <= 0f) return UnitOrderProblem.NotHere;
        if (!allowed) return UnitOrderProblem.SwitchedOff;
        if (needsDepot && !hasDepot) return UnitOrderProblem.NoDepot;
        return float.IsFinite(funds) && funds >= price ? UnitOrderProblem.None : UnitOrderProblem.NoFunds;
    }

    /// <summary>Metres of water a ship of this length needs under it.</summary>
    public static float ShipDepth(float lengthM) => System.Math.Clamp(lengthM * 0.1f, 8f, 20f);

    /// <summary>Half the width of the basin it needs to turn round in.</summary>
    public static float ShipRoom(float lengthM) => System.Math.Max(200f, lengthM * 2f);
}
