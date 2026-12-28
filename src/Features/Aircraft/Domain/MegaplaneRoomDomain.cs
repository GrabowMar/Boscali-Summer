using System;

namespace BoscaliSummer.Features.Airframes.Domain;

[Flags]
internal enum GrozaRooms { None = 0, Stern = 1, Cells = 2, Structure = 4, All = Stern | Cells | Structure }

// What is drawn of the Groza's inside. Nobody sees it behind shut doors: a room is drawn only while one of its own doors stands open,
// while somebody looks from within, or once a piece of the hull is gone. Whatever is not named here is always drawn; the gear hides
// its legs and wells itself (MegaplaneGear).
internal static class MegaplaneRoomDomain
{
    // The first prefix that fits counts. Some frames and bulkheads show through a room's open doors and go with that room.
    private static readonly (string Prefix, GrozaRooms Room)[] insides =
    {
        ("Int_AvionicsBezels", GrozaRooms.None), ("Int_BridgeLining", GrozaRooms.None),
        ("Hold_", GrozaRooms.Stern), ("AirDeck_", GrozaRooms.Stern), ("Detail_Bay_", GrozaRooms.Stern), ("Int_Frames_Aft", GrozaRooms.Stern),
        ("Int_Bulkhead_Fuselage_Aft", GrozaRooms.Stern), ("Int_Bulkhead_Fuselage_TailCone", GrozaRooms.Stern),
        ("FighterBay_", GrozaRooms.Cells), ("Detail_FighterBay_", GrozaRooms.Cells), ("Trapeze", GrozaRooms.Cells), ("Int_BellyGun_", GrozaRooms.Cells),
        ("Int_Railgun_Hall", GrozaRooms.Cells), ("Int_Laser_Hall", GrozaRooms.Cells), ("Int_Deck", GrozaRooms.Cells),
        ("Int_Bulkhead_Fuselage_Center", GrozaRooms.Cells), ("Int_Bulkhead_Fuselage_Forward", GrozaRooms.Cells),
        ("Int_", GrozaRooms.Structure), ("Detail_ForeBay_", GrozaRooms.Structure), ("Detail_CoolantHardware", GrozaRooms.Structure),
        ("Detail_HullServiceBay_", GrozaRooms.Structure), ("CoolantPack_", GrozaRooms.Structure), ("ReactorCore", GrozaRooms.Structure),
        ("Detail_ReactorServiceCover", GrozaRooms.Structure), ("Detail_ReactorWell", GrozaRooms.Structure),
    }, doors =
    {
        ("Ramp", GrozaRooms.Stern), ("AftDoor_", GrozaRooms.Stern), ("BayDoor_", GrozaRooms.Stern), ("FighterDoor_", GrozaRooms.Cells),
    };

    internal static GrozaRooms RoomOf(string node) => Find(insides, node);
    internal static GrozaRooms DoorOf(string node) => Find(doors, node);

    private static GrozaRooms Find((string Prefix, GrozaRooms Room)[] list, string node)
    {
        foreach ((string prefix, GrozaRooms room) in list)
            if (node.StartsWith(prefix, StringComparison.Ordinal)) return room;
        return GrozaRooms.None;
    }

    internal static GrozaRooms Seen(GrozaRooms open, GrozaRooms around, bool torn) => torn ? GrozaRooms.All : open | around;

    // From a seat aboard only the room around it is in sight. Any other eye within the hull may stand between two walls and gets everything.
    internal static GrozaRooms Around(float x, float y, float z, bool seated) =>
        !Within(x, y, z) ? GrozaRooms.None : !seated ? GrozaRooms.All :
        Math.Abs(x) < 15f && y > -12.5f && y < 9.5f && z > -82f && z < 1.5f ? GrozaRooms.Stern :
        Math.Abs(x) < 8f && y > -12.5f && y < -3f && z > -17f && z < 46.5f ? GrozaRooms.Cells : GrozaRooms.None;

    // A box a little larger than the hull, in the ship's metres: too much drawn close under the belly costs less than a missing wall.
    internal static bool Within(float x, float y, float z) => Math.Abs(x) < 17.5f && y > -13.5f && y < 14f && z > -107f && z < 147f;
}
