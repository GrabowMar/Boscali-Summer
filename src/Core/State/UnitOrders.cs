namespace BoscaliSummer.Core.State;

/// <summary>Why a vehicle or ship cannot be bought. The number goes over the network.</summary>
public enum UnitOrderProblem : byte
{
    None = 0,
    NotHere = 1,
    SwitchedOff = 2,
    NoDepot = 3,
    DepotBusy = 4,
    NoFunds = 5,
    NoWater = 6,
    NoRoom = 7,
}

/// <summary>What the shop and the host that delivers have to agree on.</summary>
internal static class UnitOrders
{
    /// <summary>A longer vehicle, in metres, does not get through the gate of a depot and arrives in the open.</summary>
    public const float DepotLength = 20f;
}
