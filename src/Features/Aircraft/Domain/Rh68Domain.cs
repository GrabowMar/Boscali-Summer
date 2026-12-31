using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Rh68EmconMode : byte
{
    PassiveLo = 0,
    ActiveAesa = 1,
    EmconSilent = 2,
}

internal enum Rh68LiveryKind : byte
{
    Bdf = 0,
    Pala = 1,
}

/// <summary>
/// Numbers of the RH-68 «Sparrowhawk», a light compound helicopter for fast raids: one rotor, two pusher propellers on a box wing, V-tail, two crew.
/// Its shape comes from `aircraft/rh68/tools/spec.py` in nomodkit. What is marked (est.) waits for the first flights.
/// </summary>
internal static class Rh68Specs
{
    public const string JsonKey = "BS_RH68Sparrowhawk";
    public const string Code = "RH-68";
    public const string UnitName = "RH-68 Sparrowhawk";
    public const string Subsystem = "rh68";
    public const string DonorKey = "UtilityHelo1";          // the game's own helicopter with two pushers
    public const string HangarReferenceKey = "AttackHelo1";
    public const int PrefabHash = 0x42535238; // 'BSR8'

    // Survivability invariant: armorTier MUST stay 1.0f (flak proximity & AI priority rules).
    public const float ArmorTier = 1.0f;
    public const float ValueCredits = 35f;
    public const int Manpower = 2;
    public const int SupplyLimit = 3;

    public const float LengthM = 11.3f;
    public const float HeightM = 3.7f;
    public const float RotorDiameterM = 10f;
    public const float RotorRadiusM = 5f;
    public const float PropRadiusM = 1.06f;
    public const float WheelbaseM = 3.12f;
    public const float SpawnOffsetY = 1.93f;

    public const float EmptyMassKg = 2638f;
    public const float CrewKg = 200f;
    public const float FuelCapacityKg = 600f;
    public const float MaxMassKg = 3900f;
    // The gun and twelve missiles hang 3.6 m ahead of the rotor, and at full back stick the nose still falls. Carried here, the centre of
    // mass stays within 0.15 m of the rotor with the nose full or empty.
    public const float NoseMassAheadM = 1f;

    public const float MaxSpeedMs = 111f;                   // 400 km/h
    public const float AircraftGLimit = 3.5f;
    public const float Maneuverability = 5f;

    public const float RotorRpm = 372f;                     // 195 m/s at the tip
    public const float EngineKw = 1000f;                    // each of two (est.)
    public const float RotorKw = 1250f;                     // what the gearbox lets through to the rotor (est.)
    public const float SfcKgPerKwh = 0.30f;
    public const float PropGear = 4.8f;                     // propeller turns per turn of the rotor

    public const float PropKw = 525f;                       // each propeller at full pitch (est.)
    public const float PropThrustN = 7000f;                 // each, standing still (est.)
    public const float PropArmM = 2.42f;                    // from the middle

    // Gear: a sprung nose leg, and trailing arms that turn with their spring
    public const float GearTravelM = 0.25f;
    public const float GearMaxCompressionM = 0.21f;
    public const float NoseLoadShare = 0.25f, NoseSpringRate = 170000f, NoseDampingRate = 17000f, NoseFoldDeg = 84.5f;
    public const float MainLoadShare = 0.375f, MainSpringRate = 200000f, MainDampingRate = 20000f, MainFoldDeg = 42f;
    public const float ArmLengthM = 0.756f, ArmRestDeg = 37.5f;

    public const int NoseCells = 12, GunRounds = 420, Stations = 8;
    public const float GunUpDeg = 8f, GunDownDeg = 40f, GunSideDeg = 100f;
    public const float CellLidOpenDeg = 95f, CellLidSeconds = 0.6f;
}

/// <summary>One part of the damage model. Its art is the node "BS_RH68_" + Name.</summary>
internal readonly struct Rh68PartSpec
{
    public readonly string Name, Parent;
    public readonly float MassKg, WingArea, DragArea, Toughness;
    public readonly bool Critical;

    public Rh68PartSpec(string name, string parent, float massKg, float wingArea, float dragArea, float toughness = 1f, bool critical = false)
    {
        Name = name;
        Parent = parent;
        MassKg = massKg;
        WingArea = wingArea;
        DragArea = dragArea;
        Toughness = toughness;
        Critical = critical;
    }
}

internal static class Rh68Parts
{
    public const string Root = "Fuselage_Center";

    /// <summary>Parents before their children. The masses add up to <see cref="Rh68Specs.EmptyMassKg"/>.</summary>
    public static readonly Rh68PartSpec[] All =
    {
        new Rh68PartSpec(Root, null, 560f, 0f, .15f, 1.3f, critical: true),
        new Rh68PartSpec("Fuselage_Cockpit", Root, 360f, 0f, .08f, 1.4f, critical: true),
        new Rh68PartSpec("Fuselage_Nose", "Fuselage_Cockpit", 160f, 0f, .06f),
        new Rh68PartSpec("Fuselage_Engines", Root, 552f, 0f, .10f, 1.2f),
        new Rh68PartSpec("RotorHub", "Fuselage_Engines", 260f, 0f, .10f, 1.2f),
        new Rh68PartSpec("Fuselage_Tail", Root, 160f, 0f, .06f),
        new Rh68PartSpec("VTail_L", "Fuselage_Tail", 22f, 1.55f, .015f, .8f),
        new Rh68PartSpec("VTail_R", "Fuselage_Tail", 22f, 1.55f, .015f, .8f),
        new Rh68PartSpec("Ruddervator_L", "VTail_L", 6f, .43f, .005f, .6f),
        new Rh68PartSpec("Ruddervator_R", "VTail_R", 6f, .43f, .005f, .6f),
        new Rh68PartSpec("WingUp_L", Root, 60f, 1.8f, .03f),
        new Rh68PartSpec("WingUp_R", Root, 60f, 1.8f, .03f),
        new Rh68PartSpec("Flap_L", "WingUp_L", 6f, .3f, .005f, .6f),
        new Rh68PartSpec("Flap_R", "WingUp_R", 6f, .3f, .005f, .6f),
        new Rh68PartSpec("WingLow_L", Root, 44f, 1.75f, .03f),
        new Rh68PartSpec("WingLow_R", Root, 44f, 1.75f, .03f),
        new Rh68PartSpec("Pod_L", "WingUp_L", 80f, 0f, .04f, 1.1f),
        new Rh68PartSpec("Pod_R", "WingUp_R", 80f, 0f, .04f, 1.1f),
        new Rh68PartSpec("Launcher_L", "Pod_L", 20f, 0f, .02f, .8f),
        new Rh68PartSpec("Launcher_R", "Pod_R", 20f, 0f, .02f, .8f),
        new Rh68PartSpec("Sponson_L", Root, 55f, 0f, .04f),
        new Rh68PartSpec("Sponson_R", Root, 55f, 0f, .04f),
    };
}

/// <summary>What the game does not know of a single rotor whose torque two propellers hold, and of a trailing arm.</summary>
internal static class Rh68Math
{
    /// <summary>
    /// The share of the rotor's torque that is held, 0 to 1. Each propeller holds half, less as it is damaged;
    /// at speed the tail takes over what they leave. With one shot away the aircraft turns in the hover and flies straight from about 180 km/h.
    /// </summary>
    public static float TorqueHeld(float propLeft, float propRight, float speedMs)
    {
        float props = .5f * (Clamp01(propLeft) + Clamp01(propRight));
        float tail = Clamp01((speedMs - 15f) / 35f);
        return props + (1f - props) * tail;
    }

    /// <summary>Thrust each propeller gives to hold the rotor, as a share of its full thrust; the port one pulls back. For the drive page.</summary>
    public static float HoldingThrust(float rotorTorqueNm, float armM, float fullThrustN) =>
        fullThrustN <= 0f ? 0f : Clamp01(Math.Abs(rotorTorqueNm) / (2f * armM * fullThrustN));

    /// <summary>
    /// Thrust of one propeller in newtons. Slow, the blades are the limit; fast, the power is. Pulling back it gives half as much.
    /// </summary>
    public static float PropThrust(float pitch, float rotorRatio, float health, float power, float speedMs)
    {
        const float efficiency = .8f;
        float full = Math.Min(Rh68Specs.PropThrustN, efficiency * Rh68Specs.PropKw * 1000f * Clamp01(power) / Math.Max(1f, speedMs));
        float turn = Clamp01(rotorRatio);
        return Math.Max(-1f, Math.Min(1f, pitch)) * (pitch < 0f ? .5f : 1f) * full * turn * turn * Clamp01(health);
    }

    /// <summary>
    /// The donor's lift number for this rotor. The game scales lift with the tip speed squared, so the number follows from what each rotor carries.
    /// </summary>
    public static float LiftScale(float donorLoadKg, float donorTipMs)
    {
        if (donorLoadKg <= 0f || donorTipMs <= 0f) return 1f;
        float tip = Rh68Specs.RotorRpm * (float)Math.PI / 30f * Rh68Specs.RotorRadiusM;
        return Math.Max(.6f, Math.Min(2.2f, 1.1f * Rh68Specs.MaxMassKg / donorLoadKg * donorTipMs * donorTipMs / (tip * tip)));
    }

    public static float TakeoffMass(float fuelRatio, float storesKg) =>
        Rh68Specs.EmptyMassKg + Rh68Specs.CrewKg + Rh68Specs.FuelCapacityKg * fuelRatio + storesKg;

    /// <summary>The fuel a preset may take, 0 to 1: what it asks for, or less when its stores leave less room under the greatest weight.</summary>
    public static float FuelThatFits(float wanted, float storesKg) =>
        Math.Min(Clamp01(wanted), Clamp01((Rh68Specs.MaxMassKg - TakeoffMass(0f, storesKg)) / Rh68Specs.FuelCapacityKg));

    /// <summary>How far a main leg's arm turns up when its wheel stands this much higher than in the model. Negative while it hangs.</summary>
    public static float ArmTurnDeg(float wheelUpM)
    {
        double rest = Rh68Specs.ArmRestDeg * Math.PI / 180.0;
        double sin = Math.Max(-.95, Math.Min(.95, Math.Sin(rest) - wheelUpM / Rh68Specs.ArmLengthM));
        return (float)((rest - Math.Asin(sin)) * 180.0 / Math.PI);
    }

    /// <summary>What terrain following adds to the collective: it steers the climb that brings the aircraft to its height over the ground ahead.</summary>
    public static float TerrainCollective(float aglM, float aheadClearanceM, float climbMs, float targetAglM)
    {
        float wanted = Math.Max(-4f, Math.Min(14f, (targetAglM - Math.Min(aglM, aheadClearanceM)) * .35f));
        return Math.Max(-.25f, Math.Min(.35f, (wanted - climbMs) * .05f));
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
}

/// <summary>Signature, laser against missiles, transmitter, light strip, terrain following and drone link of the RH-68.</summary>
internal sealed class Rh68StealthSuiteState
{
    public const float RcsCleanCruise = 0.03f;          // the UH-90's; the SAH-46 has 0.020
    public const float RcsLidsPenalty = 0.004f;
    public const float RcsGearDownPenalty = 0.010f;
    public const float RcsPylonPenalty = 0.009f;

    public const float DircmRangeM = 3600f;
    public const float DircmLaseBreakSeconds = 0.85f;
    public const float DircmDrainPerSec = 0.22f;
    public const float DircmRechargePerSec = 0.14f;
    public const float DircmRecoverThreshold = 0.28f;

    public const float TfrTargetAglM = 30f;
    public const float TfrMinSpeedMs = 25f;

    public Rh68EmconMode EmconMode { get; private set; } = Rh68EmconMode.PassiveLo;
    public bool TfrNoeEnabled { get; private set; }
    public bool CcaAutonomousLink { get; private set; }

    public float DircmCharge { get; private set; } = 1f;
    public bool DircmOverheated { get; private set; }
    public bool DircmLasing { get; private set; }

    public float CurrentRcs { get; private set; } = RcsCleanCruise;
    public bool ChineLedsLit { get; private set; } = true;
    public bool RadarAllowed => EmconMode == Rh68EmconMode.ActiveAesa;

    public void SetEmcon(Rh68EmconMode mode) => EmconMode = mode;

    /// <summary>The stock radar key switches the transmitter directly, so the mode follows what the radar does.</summary>
    public void FollowRadar(bool transmitting)
    {
        if (transmitting != RadarAllowed)
            EmconMode = transmitting ? Rh68EmconMode.ActiveAesa : Rh68EmconMode.PassiveLo;
    }

    public void SetTfrNoe(bool on) => TfrNoeEnabled = on;
    public void SetCcaLink(bool on) => CcaAutonomousLink = on;

    public void Step(float dt, bool powered, bool lidsOpen, bool gearDown, int loadedPylons, bool irThreatPresent)
    {
        if (dt <= 0f) return;
        CurrentRcs = ComputeRcs(lidsOpen, gearDown, loadedPylons);
        ChineLedsLit = powered && EmconMode != Rh68EmconMode.EmconSilent;

        if (!powered)
        {
            DircmLasing = false;
            return;
        }

        if (DircmOverheated)
        {
            DircmLasing = false;
            DircmCharge = Math.Min(1f, DircmCharge + DircmRechargePerSec * dt);
            if (DircmCharge >= DircmRecoverThreshold) DircmOverheated = false;
        }
        else if (irThreatPresent && DircmCharge > 0.01f)
        {
            DircmLasing = true;
            DircmCharge = Math.Max(0f, DircmCharge - DircmDrainPerSec * dt);
            if (DircmCharge <= 0.001f)
            {
                DircmOverheated = true;
                DircmLasing = false;
            }
        }
        else
        {
            DircmLasing = false;
            DircmCharge = Math.Min(1f, DircmCharge + DircmRechargePerSec * dt);
        }
    }

    public static float ComputeRcs(bool lidsOpen, bool gearDown, int loadedPylons) =>
        RcsCleanCruise + (lidsOpen ? RcsLidsPenalty : 0f) + (gearDown ? RcsGearDownPenalty : 0f)
        + Math.Max(0, Math.Min(2, loadedPylons)) * RcsPylonPenalty;
}

internal static class Rh68Liveries
{
    /// <summary>The name of the livery first, then the pilot's side. Anything unknown, such as a paint of an older version, becomes BDF.</summary>
    public static Rh68LiveryKind Resolve(string factionName, string liveryName)
    {
        if (Has(liveryName, "PALA")) return Rh68LiveryKind.Pala;
        if (Has(liveryName, "BDF")) return Rh68LiveryKind.Bdf;
        return Has(factionName, "Primeva") || Has(factionName, "PALA") ? Rh68LiveryKind.Pala : Rh68LiveryKind.Bdf;
    }

    private static bool Has(string text, string word) =>
        !string.IsNullOrEmpty(text) && text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
}
