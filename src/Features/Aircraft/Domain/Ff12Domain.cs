using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures of the FF-12 Lance, the space frigate of the airless maps. From the blueprint (nomodkit
/// mods/boscalisummer/docs/design/space-combatants). Positions are metres in the ship's own frame: x to starboard, y up, z ahead of
/// the middle of its 110 m.</summary>
internal static class Ff12Domain
{
    public const string JsonKey = "BS_FF12Lance";
    public const string Code = "FF-12";
    public const string UnitName = "FF-12 Lance";
    public const string Subsystem = "ff12";
    public const string DonorKey = Sf92Domain.DonorKey;
    public const int PrefabHash = 0x4253464C; // "BSFL"

    public const string BundleName = "BoscaliSummer.FF12Lance.ff12-lance.bundle";
    public const string InternalsBundleName = "BoscaliSummer.FF12Lance.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.FF12Lance.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.FF12Lance.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.FF12Lance.AirframeDiagram";

    public const float LengthM = 110f, SpanM = 15.4f, HeightM = 15.4f;
    public const float FuelKg = 240000f, MaxKg = 600000f;
    public const float ValueM = 420f, ArmorTier = 5f, RadarSize = 6f, StartMs = 80f;

    // Seven reactor engines of 111.6 kN, 2.75 times that with oxygen in the exhaust. The turn is the blueprint's 29 s for half a circle; the
    // steering jets push harder sideways than real ones would, as on the Dagger, so that a map 60 km wide is enough.
    public const int Engines = 7;
    public const float EngineN = 111600f * 2.75f, ExhaustMs = 6300f;
    public static readonly SpaceHull Hull = new()
    {
        TopMs = 250f, MainN = Engines * EngineN, SideMs2 = 1.5f, RetroMs2 = 1.5f, PitchRate = .12f, YawRate = .12f, RollRate = .16f, TurnMs2 = .06f, LiftMs = 0f,
    };
    public const float BurnKgS = Engines * EngineN / 2f / ExhaustMs; // the game sees two engines, one per half of the block

    // ---- parts ----

    public const string EnginePart = Jf45Domain.EnginePart;
    private const float JointN = 6e7f;

    public static readonly Jf45Domain.PartSpec[] Parts =
    {
        new("Fuselage_M", null, 45000f, 0f, 0f, 12.5f, 0f, 0f, 14f),
        new("Fuselage_F", "Fuselage_M", 75000f, 0f, 0f, 31f, 0f, JointN, 30f),
        new("Bow", "Fuselage_F", 60000f, 0f, 0f, 47f, 0f, JointN, 45f),
        new("Tanks", "Fuselage_M", 45000f, 0f, 0f, -9f, 0f, JointN, 10f),
        new("Truss", "Tanks", 45000f, 0f, 0f, -27f, 0f, JointN, 12f),
        new("Fuselage_A", "Truss", 40000f, 0f, 0f, -42f, 0f, JointN, 16f),
        new(EnginePart + "_R", "Fuselage_A", 15000f, 2f, 0f, -51f, 0f, JointN, 14f),
        new(EnginePart + "_L", "Fuselage_A", 15000f, -2f, 0f, -51f, 0f, JointN, 14f),
    };

    public static float DryKg
    {
        get
        {
            float kg = 0f;
            foreach (Jf45Domain.PartSpec part in Parts) kg += part.Kg;
            return kg;
        }
    }

    public static readonly (string part, float kg)[] Tanks = { ("Tanks", FuelKg) };

    public const float FlameScale = 2.6f, PuffScale = .8f;

    // Mouths of the steering jets: four blocks on the hull's slanted faces ahead, four on the truss astern.
    public static List<(float x, float y, float z, float dx, float dy, float dz)> Jets()
    {
        const float ahead = 38.6f, astern = -32.2f, hull = 3.25f, truss = 2.7f;
        var all = new List<(float, float, float, float, float, float)>(24);
        foreach (float x in new[] { 1f, -1f })
        {
            foreach (float y in new[] { 1f, -1f })
            {
                all.Add((x * hull, y * hull, ahead, x, 0f, 0f));
                all.Add((x * hull, y * hull, ahead, 0f, y, 0f));
                all.Add((x * hull, y * hull, ahead + .4f, 0f, 0f, 1f));
                all.Add((x * truss, 0f, astern, 0f, y, 0f));
                all.Add((0f, y * truss, astern, x, 0f, 0f));
            }
            all.Add((x * truss, 0f, astern, x, 0f, 0f));
            all.Add((0f, x * truss, astern, 0f, x, 0f));
        }
        return all;
    }

    /// <summary>The outer radiator leaves fold in behind the tanks for a fight.</summary>
    public const float RadFoldDeg = 172f, RadFoldSec = 6f;

    // ---- weapons ----

    public const string CoilMountKey = "BS_FF12_Coilgun", TurretMountKey = "BS_FF12_Turret", LaserMountKey = "BS_FF12_Laser";

    public const float CoilMs = 4000f, CoilKg = 4f, CoilIntervalSec = 14.5f, CoilRangeM = 40000f, CoilPierce = 3000f, CoilBlast = 25f, CoilRecoil = CoilKg * CoilMs;
    public const int CoilRounds = 400, TurretRounds = 2400;
    public const float TurretRangeM = 6000f, TurretDownDeg = -4f, TurretUpDeg = 86f; // never below the cupola ahead of it
    public const float LaserRangeM = 12000f, LaserHalfAngleDeg = 86f;

    public const int CoilSet = 0, TurretSet = 1, LaserSet = 2, CellsFore = 3, CellsAft = 4;
    public const int CellRows = 2, CellColumns = 6;
    public const float CellMiddleX = .30f, CellY = .86f, CellDoorDeg = 120f, CellDoorSpeed = 1.6f, CellRailM = 7f, CellRailMs = 28f, CellRailDelaySec = .5f;

    private static readonly string[] Torpedoes = { "AGM_heavy_single", "AShM2_internal_single", "ARM2_single", "AAM4_single", "AAM2_single_internal" };

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(CoilSet, "Coilgun, 51 m", "Muzzle", Array.Empty<byte>(), new[] { CoilMountKey }),
        new(TurretSet, "Turrets, top and bottom", "Turret", Array.Empty<byte>(), new[] { TurretMountKey }),
        new(LaserSet, "Lasers, top and bottom", "Laser", Array.Empty<byte>(), new[] { LaserMountKey }),
        new(CellsFore, "Twelve cells, forward", "Cell", Array.Empty<byte>(), Torpedoes),
        new(CellsAft, "Twelve cells, aft", "Cell", Array.Empty<byte>(), Torpedoes),
    };

    /// <summary>The cells of a station in firing order: starboard and port by turns, so that the ship is not pushed off its line. 1 to 24, the
    /// starboard ones first; odd numbers are the upper row.</summary>
    public static int[] Cells(int set)
    {
        const int each = CellRows * CellColumns / 2;
        int first = set == CellsFore ? 1 : 1 + each;
        var cells = new int[2 * each];
        for (int i = 0; i < each; i++)
        {
            cells[2 * i] = first + i;
            cells[2 * i + 1] = first + i + CellRows * CellColumns;
        }
        return cells;
    }

    public static bool Starboard(int cell) => cell <= CellRows * CellColumns;
    public static bool Upper(int cell) => cell % 2 == 1;

    /// <summary>Which way a lid turns about the ship's length to swing outboard: its hinge is at the far edge from its neighbour.</summary>
    public static float DoorTurn(int cell) => CellDoorDeg * (Starboard(cell) == Upper(cell) ? 1f : -1f);

    private const string Torpedo = "AGM_heavy_single", Interceptor = "AAM4_single";

    public static readonly Jf45Domain.Preset[] Presets =
    {
        new("LINE", 1f, CoilMountKey, TurretMountKey, LaserMountKey, Torpedo, Interceptor),
        new("SIEGE", 1f, CoilMountKey, TurretMountKey, LaserMountKey, Torpedo, Torpedo),
        new("SCREEN", 1f, CoilMountKey, TurretMountKey, LaserMountKey, Interceptor, Interceptor),
        new("GUNS", .7f, CoilMountKey, TurretMountKey, LaserMountKey, null, null),
    };
}
