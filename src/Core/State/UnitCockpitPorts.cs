using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.State;

/// <summary>Interiors of the units a player can take over: built by the vehicle art, sat in by unit control.</summary>
internal interface IUnitCockpitPort
{
    /// <summary>Whether the unit has an interior; asked once, when it is taken over.</summary>
    bool Has(Unit unit);

    /// <summary>Loads the interior, inactive and riding on the unit; null when it cannot be shown. The caller closes it.</summary>
    UnitCockpit Open(Unit unit);

    void Close(UnitCockpit cockpit);
}

/// <summary>
/// One open interior. Its root sits at the crew member's eyes, +Z ahead; every length in it counts times <see cref="Scale"/>.
/// The parts a unit does not have stay null.
/// </summary>
internal sealed class UnitCockpit
{
    public GameObject Root;

    /// <summary>Where the eyes are on the unit, and which way is ahead.</summary>
    public Transform Seat;

    public UnitCockpitRide Ride;

    /// <summary>Drawn smaller round the eyes the picture is the same, but the interior fits into any hull.</summary>
    public float Scale = 1f;

    /// <summary>Who sits here, for the view label.</summary>
    public string Station = string.Empty;

    public Transform Wheel;

    /// <summary>From the hub towards the crew member, in the root's space.</summary>
    public Vector3 WheelAxis;

    /// <summary>How far the wheel turns at full lock.</summary>
    public float WheelTurnDeg;

    public Transform LeftStick;
    public Transform RightStick;
    public Transform Lever;

    public readonly List<UnitCockpitScreen> Screens = new List<UnitCockpitScreen>(4);
}

/// <summary>What an interior and the look from it turn with.</summary>
internal enum UnitCockpitRide : byte
{
    /// <summary>Fixed to the seat; the driver's look turns and leans with the vehicle.</summary>
    Driver = 0,

    /// <summary>Follows its turret softly; the look keeps its aim while the vehicle turns under it.</summary>
    Commander = 1,

    /// <summary>A console somewhere else: the camera on the vehicle turns and the room stays round the view.</summary>
    Operator = 2,
}

/// <summary>A blank display: its face in the root's space, from the middle to the right edge and to the top edge.</summary>
internal struct UnitCockpitScreen
{
    public UnitCockpitScreenUse Use;
    public Vector3 Centre;
    public Vector3 Right;
    public Vector3 Up;
}

internal enum UnitCockpitScreenUse : byte
{
    Drive = 0,
    Weapon = 1,
    Status = 2,
    Turret = 3,
}
