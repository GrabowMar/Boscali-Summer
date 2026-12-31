using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Airframes.Domain;

// Which interior a ground vehicle shows under unit control and where its crew member's eyes are (nomodkit
// mods/boscalisummer/vehicles/COCKPITS.md). One shared model per class, on our own vehicles and on the game's. The light cars
// are such a class; each of the game's two truck families has its cab, and so has every truck of ours.
internal sealed class GroundCockpit
{
    public readonly string Art;           // its one map is Art + ".body_b": the light is painted in (GroundArt.Room)
    public readonly string Station;       // the view label
    public readonly UnitCockpitRide Ride;
    public readonly float Scale;          // drawn this much smaller round the eyes, so that it fits into any hull
    public readonly float WheelTurnDeg;   // steering wheel or yoke at full lock

    public GroundCockpit(string id, string station, UnitCockpitRide ride, float scale, float wheelTurnDeg)
    {
        Art = "BoscaliSummer.Ground." + id;
        Station = station;
        Ride = ride;
        Scale = scale;
        WheelTurnDeg = wheelTurnDeg;
    }

    public string Model => Art + ".model";
}

internal enum GroundSeatKind : byte
{
    Node = 0,   // an empty node of our own art marks the eyes
    Turret = 1, // the game's vehicles have no such node, so theirs are measured: inside the main turret, turning with it
    Hull = 2,   // behind the nose, under the hull's roof
    Cab = 3,    // the driver of the two truck families: every body is built on the same chassis, so one place fits all
}

// X, Y and Z by kind. Node: unused. Turret: X in half widths to the right, Y in heights above its foot, Z ahead of its
// middle in metres. Hull: X in half widths, Y above the roof in metres, Z behind the nose in vehicle lengths.
// Cab: metres in the truck's own frame.
internal readonly struct GroundSeat
{
    public readonly GroundSeatKind Kind;
    public readonly string Node;
    public readonly float X, Y, Z;

    private GroundSeat(GroundSeatKind kind, string node, float x, float y, float z)
    {
        Kind = kind;
        Node = node;
        X = x;
        Y = y;
        Z = z;
    }

    public static GroundSeat At(string node) => new GroundSeat(GroundSeatKind.Node, node, 0f, 0f, 0f);
    public static GroundSeat InTurret(float x, float y, float z) => new GroundSeat(GroundSeatKind.Turret, null, x, y, z);
    public static GroundSeat InHull(float x, float y, float z) => new GroundSeat(GroundSeatKind.Hull, null, x, y, z);
    public static GroundSeat InCab(float x, float y, float z) => new GroundSeat(GroundSeatKind.Cab, null, x, y, z);
}

internal static class GroundCockpits
{
    // A shared model is drawn at under half its size: its nearest part is then 12 cm from the eyes, still far outside the
    // near plane, and its walls stay inside a turret. An operator's room, round a camera head, is smaller still.
    public const float SharedScale = 0.45f, ConsoleScale = 0.3f;
    public const float WheelDeg = 140f, YokeDeg = 60f;
    public const string EyeNode = "cockpit", SensorNode = "sensor";

    public static readonly GroundCockpit Apc = new GroundCockpit("CockpitsApc", "DRIVER", UnitCockpitRide.Driver, SharedScale, YokeDeg);
    public static readonly GroundCockpit Ifv = new GroundCockpit("CockpitsIfv", "COMMANDER", UnitCockpitRide.Commander, SharedScale, YokeDeg);
    public static readonly GroundCockpit Tank = new GroundCockpit("CockpitsTank", "COMMANDER", UnitCockpitRide.Commander, SharedScale, YokeDeg);
    public static readonly GroundCockpit Mech = new GroundCockpit("CockpitsMech", "PILOT", UnitCockpitRide.Commander, SharedScale, YokeDeg);
    public static readonly GroundCockpit Bridge = new GroundCockpit("CockpitsBridge", "BRIDGE", UnitCockpitRide.Commander, SharedScale, YokeDeg);
    public static readonly GroundCockpit Remote = new GroundCockpit("CockpitsRemote", "OPERATOR", UnitCockpitRide.Operator, ConsoleScale, YokeDeg);
    public static readonly GroundCockpit LightTruck = new GroundCockpit("CockpitsLcv", "DRIVER", UnitCockpitRide.Driver, SharedScale, WheelDeg);
    public static readonly GroundCockpit Ex3Cab = new GroundCockpit("Ex3Cab", "PILOT", UnitCockpitRide.Commander, 1f, YokeDeg);

    public static readonly GroundCockpit HltCab = Cab("CpHltCab");
    public static readonly GroundCockpit MsvCab = Cab("CpMsvCab");
    public static readonly GroundCockpit Ldc8Cab = Cab("Ldc8Cab");
    public static readonly GroundCockpit Dlv2Cab = Cab("Dlv2Cab");
    public static readonly GroundCockpit Tk79Cab = Cab("Tk79Cab");
    public static readonly GroundCockpit Kr375Cab = Cab("Kr375Cab");

    public static readonly GroundSeat HltSeat = GroundSeat.InCab(-0.60f, 1.245f, 3.70f);
    public static readonly GroundSeat MsvSeat = GroundSeat.InCab(-0.58f, 1.107f, 2.76f);

    private static readonly Dictionary<string, KeyValuePair<GroundCockpit, GroundSeat>> Stock = BuildStock();

    // A truck's own cab is seen with its truck round it, so it keeps its size.
    private static GroundCockpit Cab(string id) => new GroundCockpit(id, "DRIVER", UnitCockpitRide.Driver, 1f, WheelDeg);

    // The launchers and radars seat their crew in the hull: their turrets are missile boxes.
    private static Dictionary<string, KeyValuePair<GroundCockpit, GroundSeat>> BuildStock()
    {
        var table = new Dictionary<string, KeyValuePair<GroundCockpit, GroundSeat>>(StringComparer.OrdinalIgnoreCase);
        void Add(GroundCockpit cockpit, GroundSeat seat, params string[] keys)
        {
            foreach (string key in keys) table.Add(key, new KeyValuePair<GroundCockpit, GroundSeat>(cockpit, seat));
        }

        GroundSeat turret = GroundSeat.InTurret(0.35f, 0.62f, 0f);
        Add(Tank, turret, "MBT", "MBT1");
        Add(Ifv, turret, "6x6_1_IFV", "AFV8_IFV", "Linebreaker_IFV", "SPAAG1", "SPAAG2");
        Add(Ifv, GroundSeat.InHull(0f, -0.30f, 0.27f), "6x6_1_AA", "6x6_1_AT", "AFV8_SAM", "Linebreaker_SAM", "RadarSAM1");
        Add(Apc, GroundSeat.InHull(-0.30f, -0.30f, 0.25f), "6x6_1_APC", "AFV8_APC", "Linebreaker_APC");
        Add(LightTruck, GroundSeat.InHull(-0.30f, -0.30f, 0.40f), "LCV45", "LightTruck1_AA", "LightTruck1_AT");
        Add(Remote, GroundSeat.InHull(0f, 0.40f, 0.15f), "UGV1_grenade", "UGV1_SAM", "UGVDozer1");
        Add(HltCab, HltSeat, "HLT-FC", "HLT-FT", "HLT-L", "HLT-M", "HLT-MART", "HLT-R", "HLT-T", "HLT-TBM", "HLT-TBM-N");
        Add(MsvCab, MsvSeat, "Truck2-CRAM", "Truck2-FC", "Truck2-FT", "Truck2-L", "Truck2-LADS", "Truck2-M", "Truck2-MLRS",
            "Truck2-MRAP", "Truck2-R", "Truck2-RSAM", "Truck2-T", "Truck2-TBM", "Truck2-TBM-N");
        return table;
    }

    public static bool TryGet(string jsonKey, out GroundCockpit cockpit, out GroundSeat seat)
    {
        cockpit = null;
        seat = default;
        if (string.IsNullOrEmpty(jsonKey)) return false;
        foreach (GroundSpec spec in GroundSpecs.All)
        {
            if (spec.JsonKey != jsonKey) continue;
            cockpit = spec.Cockpit;
            seat = spec.Seat;
            return cockpit != null;
        }
        if (!Stock.TryGetValue(jsonKey, out KeyValuePair<GroundCockpit, GroundSeat> found)) return false;
        cockpit = found.Key;
        seat = found.Value;
        return true;
    }
}
