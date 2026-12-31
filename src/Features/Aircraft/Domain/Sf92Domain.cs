using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>Figures of the SF-92 Dagger, the space fighter of the airless maps. From the blueprint (nomodkit
/// mods/boscalisummer/docs/design/space-combatants). Positions are metres in the ship's own frame: x to starboard, y up from the thrust
/// line, z ahead of the balance point.</summary>
internal static class Sf92Domain
{
    public const string JsonKey = "BS_SF92Dagger";
    public const string Code = "SF-92";
    public const string UnitName = "SF-92 Dagger";
    public const string Subsystem = "sf92";
    public const string DonorKey = "Fighter1";
    public const int PrefabHash = 0x42535339; // "BSS9"

    public const string BundleName = "BoscaliSummer.SF92Dagger.sf92-dagger.bundle";
    public const string InternalsBundleName = "BoscaliSummer.SF92Dagger.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.SF92Dagger.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.SF92Dagger.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.SF92Dagger.AirframeDiagram";

    public const float LengthM = 19f, SpanM = 11.28f, HeightM = 5.16f, OriginHeight = 2.65f;
    public const float EmptyKg = 12585f, FuelKg = 16000f, MaxKg = 30600f;
    public const float ValueM = 96f, ArmorTier = 2f, RadarSize = .35f;

    // Two methane engines of 98 kN each, 362 s, as Relativity's and Rocket Lab's upper stages; 24 steering jets of 3.9 kN, twice the size of the
    // Shuttle's. The jets are drawn five times as strong as they are: a fight on a map 60 km wide has no room for the real ones.
    public const float EngineN = 98000f, ExhaustMs = 362f * 9.807f;
    public static readonly SpaceHull Hull = new()
    {
        TopMs = 300f, MainN = 2f * EngineN, SideMs2 = 9f, RetroMs2 = 7f, PitchRate = .85f, YawRate = .6f, RollRate = 1.7f, TurnMs2 = 2.4f, LiftMs = 38f,
    };
    public const float BurnKgS = EngineN / ExhaustMs; // of one engine at full thrust

    // ---- parts ----

    public const string EnginePart = Jf45Domain.EnginePart;

    private static readonly (string name, string parent, float kg, float x, float y, float z, float armour)[] Layout =
    {
        ("Fuselage_M", null, 3465f, 0f, -.40f, 1.10f, 6f),
        ("Fuselage_F", "Fuselage_M", 3600f, 0f, -.20f, 6.60f, 12f),
        ("Fuselage_A", "Fuselage_M", 2580f, 0f, -.30f, -4.10f, 6f),
        (EnginePart, "Fuselage_A", 520f, 1.47f, 0f, -5.20f, 8f),
        ("Wing", "Fuselage_A", 700f, 4.13f, -.95f, -2.80f, 3f),
        ("VTail", "Fuselage_A", 250f, 2.15f, 1.52f, -4.73f, 0f),
    };

    public static readonly Jf45Domain.PartSpec[] Parts = Expand();

    private static Jf45Domain.PartSpec[] Expand()
    {
        var all = new List<Jf45Domain.PartSpec>();
        foreach ((string name, string parent, float kg, float x, float y, float z, float armour) in Layout)
        {
            if (x == 0f) all.Add(new Jf45Domain.PartSpec(name, parent, kg, x, y, z, 0f, parent == null ? 0f : 1600000f, armour));
            else
                foreach (string side in new[] { "_R", "_L" })
                    all.Add(new Jf45Domain.PartSpec(name + side, parent, kg, side == "_R" ? x : -x, y, z, 0f, 1100000f, armour));
        }
        return all.ToArray();
    }

    public const float BalanceY = -.30f, BellLength = 1.65f, FlameScale = 1.35f, PuffScale = .15f;

    // Methane ahead of the bay, oxygen in two tanks behind it: the balance point hardly moves as they empty.
    public static readonly (string part, float kg)[] Tanks = { ("Fuselage_F", 3700f), ("Fuselage_M", 6200f), ("Fuselage_A", 6100f) };

    // Mouths of the steering jets, starboard half: ahead and astern, up, down and sideways.
    public static readonly (float x, float y, float z, float dx, float dy, float dz)[] Jets =
    {
        (.55f, .12f, 10.1f, 0f, 1f, 0f), (.62f, -1.18f, 10.1f, 0f, -1f, 0f), (.88f, -.55f, 10.1f, 1f, 0f, 0f), (.40f, -.45f, 11.45f, .3f, 0f, 1f),
        (2.45f, .50f, -5.0f, 0f, 1f, 0f), (2.45f, -1.12f, -5.0f, 0f, -1f, 0f), (2.72f, -.35f, -5.0f, 1f, 0f, 0f),
    };

    // ---- gear and doors ----

    public static readonly Jf45Domain.GearSpec NoseGear = new(.26f, .30f, .30f, .09f, 420000f, 80000f, .28f, .04f, 101f);
    public static readonly Jf45Domain.GearSpec MainGear = new(.31f, .40f, .40f, .12f, 1000000f, 190000f, .37f, .07f, 98f);
    public const float DoorDeg = 95f, BayDoorDeg = 140f, BayDoorSpeed = 1.4f, RadDoorDeg = 105f, IntakeDoorDeg = 100f, CanopyDeg = 58f;
    public const float MainAxleZ = -1.20f, NoseAxleZ = 8.70f;
    public const float RailRise = 1.28f, RailOut = .30f; // the launch rail swings its missiles up through the open shoulder

    /// <summary>The radiators open to cruise and shut to fight, to land and while a bay is open: they are the thinnest thing on the ship.</summary>
    public static bool RadiatorsOpen(bool flying, bool legsOut, bool bayOpen, bool threatened) => flying && !legsOut && !bayOpen && !threatened;

    // ---- stations: a bay in each shoulder, three interceptors or one torpedo ----

    public const int GunSet = 0, MissilesL = 1, MissilesR = 2, TorpedoL = 3, TorpedoR = 4;
    public const float BayX = 1.40f, BayY = -.62f, BayZ = 2.75f, BayRow = .46f, TorpedoY = -.25f, MuzzleAhead = .62f;

    private static readonly string[] Interceptors = { "AAM4_single", "AAM2_single_internal", "AAM3_single_internal", "AAM1_single" };
    private static readonly string[] Torpedoes = { "AGM_heavy_single", "AShM2_internal_single", "ARM2_single" };

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(GunSet, "Gun, port shoulder", "GunBarrel", Array.Empty<byte>(), new[] { "gun_27mm_internal", "gun_20mm_internal_500" }),
        new(MissilesL, "Port bay, interceptors", "BayRail_L", new[] { (byte)TorpedoL }, Interceptors),
        new(MissilesR, "Starboard bay, interceptors", "BayRail_R", new[] { (byte)TorpedoR }, Interceptors),
        new(TorpedoL, "Port bay, torpedo", "BayRail_L", new[] { (byte)MissilesL }, Torpedoes),
        new(TorpedoR, "Starboard bay, torpedo", "BayRail_R", new[] { (byte)MissilesR }, Torpedoes),
    };

    public static int Rows(int set) => set is MissilesL or MissilesR ? 3 : 1;
    public static float RowHeight(int set, int row) => set is MissilesL or MissilesR ? BayY + row * BayRow : TorpedoY;

    private const string Gun = "gun_27mm_internal", Interceptor = "AAM4_single", Torpedo = "AGM_heavy_single";

    public static readonly Jf45Domain.Preset[] Presets =
    {
        new("PATROL", 1f, Gun, Interceptor, Interceptor, null, null),
        new("STRIKE", 1f, Gun, null, null, Torpedo, Torpedo),
        new("MIXED", 1f, Gun, Interceptor, null, null, Torpedo),
        new("GUN", .8f, Gun, null, null, null, null),
    };
}
