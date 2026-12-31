namespace BoscaliSummer.Core.State;

/// <summary>What the player at the helm of a submarine sees of her.</summary>
internal struct SubmarineReading
{
    /// <summary>Metres from the waterline down to her keel.</summary>
    public float KeelDepth;
    public bool Dived;
    /// <summary>She is up, or on her way up.</summary>
    public bool GoesUp;
    /// <summary>Why a missile has not left yet, or why she comes up unasked; null when there is nothing to say.</summary>
    public string Notice;
}

internal interface ISubmarinePort
{
    /// <summary>False when the unit is no submarine.</summary>
    bool Read(Unit unit, out SubmarineReading reading);

    /// <summary>Host only: takes her up and keeps her there, or lets her dive. Returns the answer for the player.</summary>
    string Order(Unit unit, bool surface);
}

/// <summary>Diving and surfacing of submarines: World owns the boats, unit control gives the orders.</summary>
internal static class SubmarineState
{
    internal static readonly StateSlot<ISubmarinePort> Slot = new StateSlot<ISubmarinePort>("World.Submarine");

    public static bool Read(Unit unit, out SubmarineReading reading)
    {
        reading = default;
        ISubmarinePort port = Slot.Current;
        return port != null && unit != null && port.Read(unit, out reading);
    }

    public static string Order(Unit unit, bool surface)
    {
        ISubmarinePort port = Slot.Current;
        return port != null && unit != null ? port.Order(unit, surface) : string.Empty;
    }

    // An order belongs to the boat, which goes with the scene.
    public static void ResetForScene() { }

    public static void ClearBindings() => Slot.Unbind();
}
