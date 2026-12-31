using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

// Slots 8 and 9 belonged to the retired Glaive gun drones; slot 2 belonged to retired MaldJ. Keep all wire values stable; append >= 15 only.
internal enum VanguardRole
{
    None = 0,
    Decoy = 1,
    Jammer = 2,
    Drone = 3,
    Glider = 4,
    Interceptor = 5,
    Torpedo = 6,
    Screen = 7,
    Scout = 10,
    Lander = 11,
    Asat = 12,
    Dispenser = 13,
    Swarm = 14,
    Blackout = 15,
    BaitChute = 16,
    Penetrator = 17,
    Obscurant = 18,
    Thermobaric = 19,
    AirMine = 20,
}

// Collision-free Mirage NetworkIdentity.PrefabHash FourCCs ("VG.." = 0x5647....) for Vanguard 2.0 runtime prefabs.
internal static class VanguardPrefabHashes
{
    public const int BaitChute = 0x56474243;  // VGBC
    public const int Blackout = 0x5647424C;   // VGBL
    public const int Wasp = 0x56475753;       // VGWS
    public const int WaspEr = 0x56475745;     // VGWE
    public const int Hornet = 0x5647484E;     // VGHN
    public const int Crockett = 0x5647434B;   // VGCK
    public const int Tecton = 0x56475443;     // VGTC
    public const int Hadrian = 0x56474844;    // VGHD
    public const int Fenrir = 0x5647464E;     // VGFN
    public const int FenrirAt = 0x56474641;   // VGFA
    public const int DropTank = 0x56474454;   // VGDT
    public const int Veil = 0x5647564C;       // VGVL
    public const int Tempest = 0x5647544D;    // VGTM
    public const int Skyweb = 0x56475357;     // VGSW
    public const int Kraken = 0x56474B52;     // VGKR
    public const int KrakenDart = 0x56474B44; // VGKD

    public static readonly int[] All =
    {
        BaitChute, Blackout, Wasp, WaspEr, Hornet, Crockett, Tecton,
        Hadrian, Fenrir, FenrirAt, DropTank, Veil, Tempest, Skyweb,
        Kraken, KrakenDart,
    };
}

/// <summary>
/// Asset and catalogue names (VG_ keys) of the Vanguard weapons, drones, pods and their mounts, plus the lookup from a key
/// to its role and whether the player can steer it.
/// </summary>
internal static class VanguardKeys
{
    public const string MaldX = "VG_MaldX";
    public const string MaldJ = "VG_MaldJ";
    public const string Remora = "VG_Remora";
    public const string HawcX = "VG_HawcX";
    public const string AegisDart = "VG_AegisDart";
    public const string Glaive2A = "VG_Glaive2A";
    public const string Glaive2S = "VG_Glaive2S";
    public const string Glaive2D = "VG_Glaive2D";
    public const string GlaiveMicro = "VG_GlaiveMicro";
    public const string Glaive2DMount = "VG_Glaive2D_Sled";
    public const string Glaive2DPair = "VG_Glaive2D_CruiseMissile1_internalx2";
    public const string Orca = "VG_Orca";
    public const string AleX = "VG_AleX";
    public const string Kestrel = "VG_Kestrel";
    public const string KestrelMount = "VG_Kestrel_Sled";
    public const string Hamilcar = "VG_Hamilcar";
    public const string AegisInfo = "WI_VG_Aegis";
    public const string LanceInfo = "WI_VG_Lance";
    public const string SkywellInfo = "WI_VG_Skywell";
    public const string SkywellGrozaInfo = "WI_VG_Skywell_Groza";
    public const string SkywellMount = "VG_Skywell_Kit";

    public const string TorchMount = "VG_Torch";
    public const string SunspearMount = "VG_Sunspear";
    public const string StormcellMount = "VG_Stormcell";
    public const string StormcellInfo = "WI_VG_Stormcell";
    public const string WatchtowerMount = "VG_Watchtower";
    public const string Manta = "VG_Manta";
    public const string MantaMount = "VG_Manta_Wing";
    public const string Apogee = "VG_Apogee";
    public const string ApogeeMount = "VG_Apogee_Rail";

    // Vanguard 2.0 unit & munition keys
    public const string BaitChute = "VG_BaitChute";
    public const string Blackout = "VG_Blackout";
    public const string Wasp = "VG_Wasp";
    public const string WaspEr = "VG_WaspER";
    public const string Hornet = "VG_Hornet";
    public const string Crockett = "VG_Crockett";
    public const string Tecton = "VG_Tecton";
    public const string Hadrian = "VG_Hadrian";
    public const string Fenrir = "VG_Fenrir";
    public const string FenrirAt = "VG_FenrirAT";
    public const string DropTank = "VG_DropTank";
    public const string Veil = "VG_Veil";
    public const string Tempest = "VG_Tempest";
    public const string Skyweb = "VG_Skyweb";

    // Vanguard 2.0 weapon mount keys
    public const string BlackoutSingle = "VG_Blackout_Single";
    public const string BlackoutBay = "VG_Blackout_Bay";
    public const string HailstormMount = "VG_Hailstorm_Pod";
    public const string WaspMount = "VG_Wasp_Pod";
    public const string HornetMount = "VG_Hornet_Pod";
    public const string CrockettSingle = "VG_Crockett_Single";
    public const string CrockettDouble = "VG_Crockett_Double";
    public const string TectonMount = "VG_Tecton_Mount";
    public const string HadrianSingle = "VG_Hadrian_Single";
    public const string HadrianTwin = "VG_Hadrian_Twin";
    public const string HadrianBay = "VG_Hadrian_Bay";
    public const string HadrianPallet = "VG_Hadrian_Pallet";
    public const string DropTankLight = "VG_DropTank_Light";
    public const string DropTankHeavy = "VG_DropTank_Heavy";
    public const string VeilMount = "VG_Veil_Pod";
    public const string TempestMount = "VG_Tempest_Mount";
    public const string ViperMount = "VG_Viper_Mount";
    public const string SkywebMount = "VG_Skyweb_Pod";

    // Vanguard 2.0 WeaponInfo asset names
    public const string WatchtowerInfo = "WI_VG_Watchtower";
    public const string HailstormInfo = "WI_VG_Hailstorm";
    public const string BaitChuteInfo = "WI_VG_BaitChute";
    public const string BlackoutInfo = "WI_VG_Blackout";
    public const string WaspInfo = "WI_VG_Wasp";
    public const string HornetInfo = "WI_VG_Hornet";
    public const string CrockettInfo = "WI_VG_Crockett";
    public const string TectonInfo = "WI_VG_Tecton";
    public const string HadrianInfo = "WI_VG_Hadrian";
    public const string FenrirAtInfo = "WI_VG_FenrirAT";
    public const string DropTankLightInfo = "WI_VG_DropTank_L";
    public const string DropTankHeavyInfo = "WI_VG_DropTank_H";
    public const string VeilInfo = "WI_VG_Veil";
    public const string TempestInfo = "WI_VG_Tempest";
    public const string ViperInfo = "WI_VG_Viper";
    public const string SkywebInfo = "WI_VG_Skyweb";
    // XPB-7 Cathode particle-beam pod
    public const string CathodeMount = "VG_Cathode_Pod";
    public const string CathodeInfo = "WI_VG_Cathode";

    // AGM-166 Kraken: the carrier missile, its darts, the mount and both WeaponInfo names
    public const string Kraken = "VG_Kraken";
    public const string KrakenDart = "VG_KrakenDart";
    public const string KrakenMount = "VG_Kraken_Single";
    public const string KrakenInfo = "WI_VG_Kraken";
    public const string KrakenDartInfo = "WI_VG_KrakenDart";

    public static bool IsSteerable(VanguardRole role) =>
        role == VanguardRole.Decoy || role == VanguardRole.Drone || role == VanguardRole.Glider ||
        role == VanguardRole.Scout || role == VanguardRole.Lander;

    public static VanguardRole RoleOf(string jsonKey)
    {
        switch (jsonKey)
        {
            case MaldX: return VanguardRole.Decoy;
            case Remora:
            case Manta: return VanguardRole.Drone;
            case HawcX: return VanguardRole.Glider;
            case AegisDart: return VanguardRole.Interceptor;
            case Glaive2D: return VanguardRole.Dispenser;
            case GlaiveMicro: return VanguardRole.Swarm;
            case Orca: return VanguardRole.Torpedo;
            case AleX: return VanguardRole.Screen;
            case Kestrel: return VanguardRole.Scout;
            case Hamilcar:
            case Hadrian: return VanguardRole.Lander;
            case Apogee: return VanguardRole.Asat;
            case Blackout: return VanguardRole.Blackout;
            case BaitChute: return VanguardRole.BaitChute;
            case Tecton: return VanguardRole.Penetrator;
            case Veil: return VanguardRole.Obscurant;
            case Tempest: return VanguardRole.Thermobaric;
            case Skyweb: return VanguardRole.AirMine;
            default: return VanguardRole.None;
        }
    }
}

/// <summary>
/// Price list of the Vanguard kit in millions: cost of each munition, pod, Fenrir vehicle and gun shell by its key; some
/// stores take their price from their own rules instead.
/// </summary>
internal static class VanguardPrices
{
    // Gun.SpawnBullet bills costPerRound per child muzzle (12 muzzles x 24 shells = $0.35M pod).
    public static float HailstormShellCostPerMuzzle => VanguardMountMetadata.HailstormShellCostPerMuzzle;

    public static float Munition(string jsonKey)
    {
        switch (jsonKey)
        {
            case VanguardKeys.MaldX: return 0.8f;
            case VanguardKeys.Remora: return 2.8f;
            case VanguardKeys.HawcX: return 3f;
            case VanguardKeys.AegisDart: return 0.2f;
            case VanguardKeys.Glaive2D: return 3.2f;
            case VanguardKeys.Orca: return 1.8f;
            case VanguardKeys.AleX: return 0.1f;
            case VanguardKeys.Kestrel: return 2.4f;
            case VanguardKeys.Hamilcar: return 2f;
            case VanguardKeys.Manta: return 9.5f;
            case VanguardKeys.Apogee: return 4f;
            case VanguardKeys.Blackout: return 1.4f;
            case VanguardKeys.Wasp:
            case VanguardKeys.WaspEr: return 0.015f;
            case VanguardKeys.Hornet: return 0.006f;
            case VanguardKeys.Crockett: return 5f;
            case VanguardKeys.Tecton: return 0.85f;
            case VanguardKeys.Hadrian: return 0.65f;
            case VanguardKeys.FenrirAt: return 0.02f;
            case VanguardKeys.Veil: return 0.025f;
            case VanguardKeys.Tempest: return 0.65f;
            case VanguardKeys.Skyweb: return 0.05f;
            case VanguardKeys.Kraken: return 0.55f;
            case VanguardKeys.KrakenDart: return 0.03f;
            default: return 0f;
        }
    }

    public static float Mount(string jsonKey)
    {
        switch (jsonKey)
        {
            case VanguardKeys.WatchtowerMount: return 0.9f;
            case VanguardKeys.HailstormMount: return VanguardMountMetadata.HailstormEmptyCost;
            case VanguardKeys.DropTankLight: return 0.05f;
            case VanguardKeys.DropTankHeavy: return 0.09f;
            case VanguardKeys.VeilMount: return VeilProfile.PodCost;
            case VanguardKeys.ViperMount: return 0.75f;
            default: return 0f;
        }
    }

    public static float Vehicle(string jsonKey)
    {
        switch (jsonKey)
        {
            case VanguardKeys.Fenrir: return 0.45f;
            default: return 0f;
        }
    }

    public static float Gun(string infoName)
    {
        if (infoName == null) return 0f;
        if (infoName.Contains(VanguardKeys.LanceInfo)) return 0.08f;
        if (infoName.Contains(VanguardKeys.HailstormInfo)) return HailstormShellCostPerMuzzle;
        return 0f;
    }
}

internal static class PodRules
{
    public const float CapacityShare = 1f, MinExtra = 50f, MaxExtra = 300f;

    public const float ChargeRateScale = 1.5f;

    public const float IrstRangeM = 28000f, IrstConeDeg = 150f, IrstPeriodS = 1f;
    public const float EsmRangeM = 90000f, EsmPeriodS = 2f;

    public const float MawsRangeM = 12000f, RelayScale = 2.5f;

    public static float ExtraCapacity(float baseMax) => Mathf.Clamp(baseMax * CapacityShare, MinExtra, MaxExtra);

    public static bool InIrst(Vector3 forward, Vector3 toTarget, float rangeM) =>
        toTarget.sqrMagnitude <= rangeM * rangeM && Vector3.Angle(forward, toTarget) <= IrstConeDeg * 0.5f;

    public static float MawsRange(float baseM) => Mathf.Max(baseM, MawsRangeM);

    public static float LinkScale(bool relay) => relay ? RelayScale : 1f;
}

internal static class SunspearProfile
{
    public const string Info = "WI_VG_Sunspear";
    public const string Name = "HEL-60 Sunspear", ShortName = "LASER 60KW";
    public const float Power = 160f;
    public const float MaxAngleDeg = 60f;
    public const float FireDamage = 45f;
    public const float RangeM = 12000f;
    public const float MassKg = 420f;
    public const float Cost = 1.5f;
    public const float AntiMissile = 0.45f;
    public const float AntiAir = 0.08f;
    public const float MinBodyM = 2f;

    public static bool NeedsShell(bool hasBody, float bodyLengthM) => !hasBody || bodyLengthM < MinBodyM;
}

internal static class TorchProfile
{
    public const float BurnSeconds = 30f;
    public const float RampIn = .3f, RampOut = .4f;
    public const float Accel = 1.8f * 9.81f;
    public const float Steer = .12f;
    public const float HoldGrace = .15f;
    public const float ReplayInterval = .5f;
    public const float ReplayHold = .65f;
    public const float BottleLength = 3.2f;
    public const float FuelKg = 320f;
    public const float EmptyKg = 60f;
    public const float Cost = .08f;
    public const float IrIntensity = 3f;
    public const float DustAgl = 20f;
    public const float CasingLife = 20f;
    public const string Channel = "vg.torch";

    public static float FuelRate => FuelKg / BurnSeconds;

    public static float Throttle(float current, bool held, float dt) =>
        Mathf.MoveTowards(current, held ? 1f : 0f, dt / (held ? RampIn : RampOut));

    public static float Burn(float fuel, float throttle, float dt) => Mathf.Min(fuel, FuelRate * throttle * dt);

    public static float SecondsLeft(float fuel) => Mathf.Max(0f, fuel) / FuelRate;

    public static float Force(float aircraftMass, int lit, float throttle) => lit <= 0 ? 0f : Accel * aircraftMass * Mathf.Clamp01(throttle) / lit;

    public static string Words(float left) => "FUEL " + left.ToString("0.0", CultureInfo.InvariantCulture) + " S";

    public static string Detail(float throttle, int lit) =>
        lit + (lit == 1 ? " BOTTLE" : " BOTTLES") + ", THRUST " + Mathf.RoundToInt(throttle * 100f) + "%";
}

internal static class AlexScreenProfile
{
    public const string DisplayName = "ALE-X FLARE/ECM";
    public const string MountKey = "VG_AleX_Pod";
    public const float Lifetime = 10f;
    public const float TriggerGap = 0.18f;
    public const float EffectInterval = 0.25f;
    public const float HeatReach = 3200f;
    public const float RadarReach = 5200f;

    public static bool Covers(string seeker, float distance, float age) =>
        age >= 0f && age < Lifetime && distance >= 0f &&
        (seeker == "IR" ? distance <= HeatReach : SeductionRule.IsRadarSeeker(seeker) && distance <= RadarReach);
}

internal static class SeductionRule
{
    public const float Range = 6000f;
    public const float ChancePerCheck = 0.3f;

    public static bool IsRadarSeeker(string seekerType) => seekerType == "ARH" || seekerType == "SARH";

    public static bool Seduces(string seekerType, float decoyRange, float roll) =>
        IsRadarSeeker(seekerType) && decoyRange <= Range && roll < ChancePerCheck;
}

internal static class MaldxRules
{
    public const float Lifetime = 420f;
    public const float ChaffSeconds = 60f;

    public static bool AboveHorizon(float radarY, float baitY, float flatRange) =>
        Mathf.Sqrt(12742000f * Mathf.Max(radarY, 0f)) + Mathf.Sqrt(12742000f * Mathf.Max(baitY, 0f)) >= flatRange;

    public static Vector2 OrbitOffset(Vector2 fromCentre, float radius, float leadDeg)
    {
        float bearing = fromCentre.sqrMagnitude > 1f ? Mathf.Atan2(fromCentre.x, fromCentre.y) : 0f;
        float aim = bearing + leadDeg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Sin(aim), Mathf.Cos(aim)) * radius;
    }
}

internal static class DecoyRoute
{
    public const float Length = 80000f;
    public const float WeaveAmplitude = 1500f;
    public const float WeaveWavelength = 12000f;
    public const float Lookahead = 4000f;

    public static bool Outbound(float travelled) => travelled < Length;

    public static float Lateral(float travelled, float seed = 0f) =>
        WeaveAmplitude * (1f + 0.2f * Mathf.Sin(seed * 6.283185f)) *
        Mathf.Sin(2f * Mathf.PI * (travelled + Lookahead) / WeaveWavelength + seed * 6.283185f);
}

internal enum OrcaCall : byte { Running, Set, Awake, Hit, Expired }

internal static class OrcaSleeper
{
    public const float AttackRadius = 2000f;
    public const float DiveRange = 1500f;
    public const float SleepDepth = -35f;
    public const float SleepSeconds = 900f;
    public const float WakeRange = 1600f;
    public const float ScanInterval = 1f;
    public const float SettleRate = 1.5f;

    public static float DropRange(float launchAltitude) => Mathf.Clamp(launchAltitude * 2.5f, 3000f, 12000f);

    public static float RestDepth(float seabedY) => Mathf.Min(-8f, Mathf.Max(SleepDepth, seabedY + 4f));

    public static bool Expired(float slept) => slept >= SleepSeconds;

    public static Vector3 Settle(Vector3 flatVelocity, float dt) => flatVelocity * Mathf.Exp(-SettleRate * dt);

    public static float RotorDegPerSec(float speed) => speed < 2f ? 0f : Mathf.Clamp(speed * 16f, 180f, 1440f);

    public static bool Bubbles(float globalY, float speed) => globalY < 0f && speed > 20f;

    public static string Line(OrcaCall call, float km)
    {
        switch (call)
        {
            case OrcaCall.Set: return "SLEEPER SET " + km.ToString("F1", CultureInfo.InvariantCulture) + " KM";
            case OrcaCall.Awake: return "SLEEPER AWAKE. RUN";
            case OrcaCall.Hit: return "ORCA HIT";
            case OrcaCall.Expired: return "SLEEPER SCUTTLED";
            default: return "ORCA IN WATER. RUN";
        }
    }
}

internal static class WaterRun
{
    public const float Speed = 90f;
    public const float Accel = 30f;

    public const float Depth = -14f;
    public const float EntryRange = 5000f;
    public const float StopLeadRange = 300f;
    public const float LostLimit = 3f;
    public const float SearchTime = 10f;
    public const float SnakeAmplitude = 30f;
    public const float SnakePeriod = 4f;

    public static float RunDepth(float seabedY) => Mathf.Min(-2f, Mathf.Max(Depth, seabedY + 3f));

    public static float VerticalAccel(float globalY, float vy, float depth = Depth) => (depth - globalY) * 4f - vy * 3f;

    public static float RunSpeed(float flatSpeed, float dt) => Mathf.Min(Speed, flatSpeed + Accel * dt);

    public static bool Accepts(bool isShip) => isShip;

    public static bool UnderKeel(float flatDistance, float shipRadius) => flatDistance < Mathf.Max(12f, shipRadius * 0.5f);

    public static float SnakeYaw(float t, float seed = 0f) =>
        (seed > 0.5f ? -1f : 1f) * SnakeAmplitude * Mathf.Sin(2f * Mathf.PI * t / SnakePeriod + seed * 6.283185f);
}
