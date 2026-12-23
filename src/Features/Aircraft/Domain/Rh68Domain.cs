using System;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum Rh68FlightRequestMode : byte
{
    Auto = 0,
    Hover = 1,
    Tilt = 2,
    Airplane = 3,
    DeckFold = 4,
}

internal enum Rh68TiltPhase : byte
{
    VtolHover = 0,
    TiltTransition = 1,
    AirplaneCruise = 2,
    DeckFolded = 3,
}

internal enum Rh68DriveMode : byte
{
    Auto = 0,
    Ev = 1,
    Hybrid = 2,
    Boost = 3,
}

internal enum Rh68EmconMode : byte
{
    PassiveLo = 0,
    ActiveAesa = 1,
    EmconSilent = 2,
}

internal enum Rh68LiveryKind : byte
{
    ColumbianNightSlate = 0,
    BdfMaritimeGhostHex = 1,
    PalaMatteObsidian = 2,
    PalaSereDesertSplinter = 3,
    HalyardOchreCharcoal = 4,
}

internal enum Rh68TerrainSurfaceKind : byte
{
    None = 0,
    Land = 1,
    Rooftop = 2,
    Water = 3,
}

internal readonly struct Rh68Vec3
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public Rh68Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public static Rh68Vec3 operator +(Rh68Vec3 a, Rh68Vec3 b) => new Rh68Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Rh68Vec3 operator -(Rh68Vec3 a, Rh68Vec3 b) => new Rh68Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Rh68Vec3 operator *(Rh68Vec3 v, float s) => new Rh68Vec3(v.X * s, v.Y * s, v.Z * s);

    public float SqrMagnitude => X * X + Y * Y + Z * Z;
    public float Magnitude => (float)Math.Sqrt(SqrMagnitude);

    public Rh68Vec3 Normalized
    {
        get
        {
            float m = Magnitude;
            return m > 1e-6f ? new Rh68Vec3(X / m, Y / m, Z / m) : new Rh68Vec3(0f, 0f, 0f);
        }
    }

    public static Rh68Vec3 Cross(Rh68Vec3 a, Rh68Vec3 b) =>
        new Rh68Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

    public static float Distance(Rh68Vec3 a, Rh68Vec3 b) => (a - b).Magnitude;
}

/// <summary>
/// Canonical engineering constants for RH-68 «Sparrowhawk» sourced directly from
/// `docs/design/rh68-sparrowhawk/art/blueprints/spec.json` and `RESEARCH.md`.
/// </summary>
internal static class Rh68Specs
{
    public const string JsonKey = "BS_RH68Sparrowhawk";
    public const string Code = "RH-68";
    public const string UnitName = "RH-68 Sparrowhawk";
    public const string Subsystem = "rh68";
    public const string DonorKey = "VTOLTrainer1";
    public const string HangarReferenceKey = "AttackHelo1";
    public const int PrefabHash = 0x42535238; // 'BSR8'

    // Survivability invariant: armorTier MUST stay 1.0f (flak proximity & AI priority rules).
    public const float ArmorTier = 1.0f;
    public const float ValueCredits = 60f;
    public const int Manpower = 1;
    public const int SupplyLimit = 3;

    // Principal dimensions (metres — 1.12x Shuriken heavy stealth gunship scale, synced 1:1 with art/stats.json)
    public const float ScaleFactor = 1.12f;
    public const float LengthHullM = 13.216f;
    public const float HeightVtailM = 4.358f;
    public const float HeightHoverM = 4.94f;
    public const float WidthFuseM = 2.0608f;
    public const float WidthWingsM = 11.088f;
    public const float WidthFoldedM = 12.50f;
    public const float WidthTurningM = 18.37f;
    public const float WheelbaseM = 4.0544f;
    public const float MainTrackM = 3.6288f;
    public const float RotorDiameterM = 7.28f;
    public const float RotorRadiusM = 3.64f;
    public const float SpawnOffsetY = 3.05f;

    // Wide-track trailing-link tricycle gear sizing (level stance through 9.2 t MTOW + carrier elevator surges)
    public const float GearSuspensionTravelM = 0.42f;
    public const float GearMaxCompressionRatio = 0.90f;
    public const float GearNoseSpringRate = 380000f;
    public const float GearMainSpringRate = 440000f;
    public const float GearNoseDampingRate = 38000f;
    public const float GearMainDampingRate = 44000f;

    // Masses (kg) — zero cargo, zero pax, zero upper main-wing pylons; 4 optional Shuriken lower stub-wing stations
    public const float EmptyMassKg = 4980f;
    public const float OewMannedKg = 5120f;
    public const float OewCcaKg = 4920f;
    public const float CcaSwapDeltaKg = 200f;
    public const float FuelCapacityKg = 1240f;       // 560 kg keel_mid + 680 kg aft_core JP-8
    public const float PrimaryStrikeMassKg = 7450f;  // DEEP_STRIKE (pure stealth)
    public const float MaxVtoMassKg = 8400f;
    public const float MaxStoMassKg = 9200f;
    public const int ExternalWingPylons = 0;         // Upper main proprotor wings stay 100% pylon-free
    public const int StubWingHardpoints = 4;         // Lower anhedral Shuriken stub weapon wings (empty on stealth presets)

    // Flight envelope & thrust sizing
    public const float CruiseSpeedSlMs = 152.27f;     // 296.0 kt SL MCP
    public const float CruiseSpeed12kMs = 157.78f;    // 306.7 kt @ 12k ft MCP
    public const float MaxDashSpeedMs = 165.60f;      // 321.9 kt @ 15k ft Max
    public const float VneKeasKt = 296.0f;
    public const float AircraftGLimit = 4.8f;
    public const float Maneuverability = 5.5f;
    public const float HoverMaxThrustN = 116000f;     // Sized for 1.12x heavy Shuriken Overkill VTO; BOOST +15% -> 133.4 kN
    public const float MinStoTiltDeg = 45.0f;         // 0 deg disk sweeps below belly; ground/STO floor >= 45 deg
}

/// <summary>
/// Pure-C# Optimum-Speed Tiltrotor (OSTR) nacelle tilt, RPM schedule, and ground-only 3-blade
/// 90°/210°/330° deck-fold state machine for RH-68 «Sparrowhawk».
/// Unlike SV-78, RH-68's twin wingtip electric proprotors remain spinning in airplane cruise
/// (76% RPM dash / 65% RPM silent EV NOE) and fold strictly on the ground/carrier deck.
/// </summary>
internal sealed class Rh68TiltRotorState
{
    public const int BladeCount = 3;
    public const float BladeIndexOffsetDeg = 90f;    // 90°, 210°, 330° deck-fold azimuth slots
    public const float BladeIndexStepDeg = 120f;
    public const float HoverTiltDeg = 90f;
    public const float MaxBrakeTiltDeg = 97.5f;
    public const float StowRollMaxDeg = 71f;         // spec.json proprotors.stow_deg = 71.0
    public const float FoldMaxDeg = 90f;

    // OSTR variable-RPM schedule (spec.json proprotors)
    public const float HoverRpmRatio = 1.00f;        // 681.7 rpm (232 m/s SL tip speed)
    public const float QuietHoverRpmRatio = 0.85f;   // EV silent hover
    public const float CruiseRpmRatio = 0.76f;       // 307 kt airplane dash
    public const float EvNoeRpmRatio = 0.65f;        // 155 kt silent zero-IR NOE cruise

    // Mechanical rates (14 s conversion in blueprint; snappy game feel)
    public const float TiltSlewDegPerSec = 18f;
    public const float FoldSlewDegPerSec = 36f;
    public const float StowSlewDegPerSec = 48f;
    public const float RpmSpoolPerSec = 0.60f;
    public const float RpmBrakePerSec = 0.55f;
    public const float NominalSpinDegPerSec = 1080f;

    // Flaperon hover download dump (+65° hover -> 0° cruise over 40–130 kt)
    public const float FlaperonMaxDroopDeg = 65f;
    public const float FlaperonDroopStartMs = 20.6f; // ~40 kt
    public const float FlaperonDroopEndMs = 66.9f;   // ~130 kt

    public Rh68TiltPhase Phase { get; private set; } = Rh68TiltPhase.VtolHover;
    public float TiltDeg { get; private set; } = HoverTiltDeg;
    public float FoldDeg { get; private set; }
    public float StowDeg { get; private set; }
    public float RotorRpmRatio { get; private set; } = HoverRpmRatio;
    public float RotorPhaseDeg { get; private set; } = BladeIndexOffsetDeg;
    public float FlaperonDroop01 { get; private set; } = 1f;

    public bool IsDeckFolded =>
        Phase == Rh68TiltPhase.DeckFolded &&
        RotorRpmRatio <= 1e-4f &&
        TiltDeg <= 0.5f &&
        FoldDeg >= FoldMaxDeg - 0.5f &&
        StowDeg >= StowRollMaxDeg - 0.5f;

    public bool IsIndexed => IsPhaseIndexed(RotorPhaseDeg);

    public void Reset(Rh68TiltPhase initialPhase, float tiltDeg = HoverTiltDeg)
    {
        Phase = initialPhase;
        switch (initialPhase)
        {
            case Rh68TiltPhase.VtolHover:
                TiltDeg = Clamp(tiltDeg, Rh68Specs.MinStoTiltDeg, MaxBrakeTiltDeg);
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = HoverRpmRatio;
                FlaperonDroop01 = 1f;
                break;
            case Rh68TiltPhase.TiltTransition:
                TiltDeg = Clamp(tiltDeg, 0f, HoverTiltDeg);
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = Lerp(CruiseRpmRatio, HoverRpmRatio, Clamp01(TiltDeg / HoverTiltDeg));
                FlaperonDroop01 = Clamp01(TiltDeg / HoverTiltDeg);
                break;
            case Rh68TiltPhase.AirplaneCruise:
                TiltDeg = 0f;
                FoldDeg = 0f;
                StowDeg = 0f;
                RotorRpmRatio = CruiseRpmRatio;
                FlaperonDroop01 = 0f;
                break;
            case Rh68TiltPhase.DeckFolded:
                TiltDeg = 0f;
                FoldDeg = FoldMaxDeg;
                StowDeg = StowRollMaxDeg;
                RotorRpmRatio = 0f;
                RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
                FlaperonDroop01 = 0f;
                break;
        }
    }

    public void Step(
        Rh68TiltPhase targetPhase,
        float dt,
        float speedMs,
        float hoverTiltTargetDeg = HoverTiltDeg,
        float minForwardTiltDeg = 0f,
        bool evSilent = false,
        bool onGround = false,
        bool powered = true)
    {
        if (dt <= 0f) return;

        // Deck folding is strictly ground-only. Reject airborne DeckFold targets safely.
        if (targetPhase == Rh68TiltPhase.DeckFolded && (!onGround || speedMs > 2.5f))
            targetPhase = Rh68TiltPhase.VtolHover;

        // Ground/STO clearance interlock: spinning rotors on/near ground cannot tilt below 45 deg
        // (0 deg cruise disk sweeps below belly; deck fold indexes blades 90/210/330 at rpm=0 first).
        float groundTiltFloor = onGround && targetPhase != Rh68TiltPhase.DeckFolded ? Rh68Specs.MinStoTiltDeg : 0f;
        float forwardTiltFloor = Clamp(Math.Max(minForwardTiltDeg, groundTiltFloor), 0f, HoverTiltDeg);

        float targetHoverRpm = !powered ? 0f : evSilent ? QuietHoverRpmRatio : HoverRpmRatio;
        float targetCruiseRpm = !powered ? 0f : evSilent ? EvNoeRpmRatio : CruiseRpmRatio;

        if (targetPhase == Rh68TiltPhase.DeckFolded)
        {
            StepIntoDeckFold(dt);
        }
        else if (Phase == Rh68TiltPhase.DeckFolded)
        {
            StepOutOfDeckFold(dt, targetPhase, targetHoverRpm);
        }
        else if (targetPhase == Rh68TiltPhase.VtolHover)
        {
            UnfoldAndSpin(dt, targetHoverRpm);
            float goalTilt = Clamp(hoverTiltTargetDeg, Rh68Specs.MinStoTiltDeg, MaxBrakeTiltDeg);
            TiltDeg = MoveTowards(TiltDeg, goalTilt, TiltSlewDegPerSec * dt);
            Phase = TiltDeg >= HoverTiltDeg - 8f ? Rh68TiltPhase.VtolHover : Rh68TiltPhase.TiltTransition;
        }
        else if (targetPhase == Rh68TiltPhase.AirplaneCruise)
        {
            float rpmGoal = Lerp(targetCruiseRpm, targetHoverRpm, Clamp01(TiltDeg / HoverTiltDeg));
            UnfoldAndSpin(dt, rpmGoal);
            TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
            Phase = TiltDeg <= 0.5f && forwardTiltFloor <= 0.5f
                ? Rh68TiltPhase.AirplaneCruise
                : Rh68TiltPhase.TiltTransition;
        }
        else
        {
            // TiltTransition
            float rpmGoal = Lerp(targetCruiseRpm, targetHoverRpm, Clamp01(TiltDeg / HoverTiltDeg));
            UnfoldAndSpin(dt, rpmGoal);
            TiltDeg = MoveTowards(TiltDeg, forwardTiltFloor, TiltSlewDegPerSec * dt);
            Phase = Rh68TiltPhase.TiltTransition;
        }

        // Flaperon schedule: +65 deg hover download dump -> 0 deg clean cruise over 40..130 kt (0 when folded).
        if (Phase == Rh68TiltPhase.DeckFolded)
        {
            FlaperonDroop01 = MoveTowards(FlaperonDroop01, 0f, 1.5f * dt);
        }
        else
        {
            float speedDroop = 1f - InverseLerp(FlaperonDroopStartMs, FlaperonDroopEndMs, speedMs);
            float tiltDroop = Clamp01(TiltDeg / HoverTiltDeg);
            float goalDroop = Clamp01(Math.Min(speedDroop, tiltDroop * 1.25f));
            FlaperonDroop01 = MoveTowards(FlaperonDroop01, goalDroop, 0.9f * dt);
        }
    }

    private void UnfoldAndSpin(float dt, float targetRpm)
    {
        FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
        if (FoldDeg <= 45f)
            StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
        if (FoldDeg <= 0.1f && StowDeg <= 0.1f)
        {
            // Winding down uses the brake rate, as the rotor visuals do, so both stop together.
            float slew = targetRpm > 0f ? RpmSpoolPerSec : RpmBrakePerSec;
            RotorRpmRatio = MoveTowards(RotorRpmRatio, targetRpm, slew * dt);
            RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
        }
    }

    private void StepIntoDeckFold(float dt)
    {
        // Clash-safe deck fold sequence:
        // 1) Brake rotor to 0 RPM and index blades cleanly to 90° / 210° / 330° BEFORE tilting below 45°!
        // 2) Tilt nacelles to 0° horizontal (indexed blades clear ground by +0.95 m).
        // 3) Roll blades to 71° stow pitch and fold 90° aft cleanly along the wing/nacelle.
        RotorRpmRatio = MoveTowards(RotorRpmRatio, 0f, RpmBrakePerSec * dt);
        AdvanceTowardBladeIndex(dt);

        if (RotorRpmRatio > 1e-4f || !IsIndexed)
        {
            TiltDeg = MoveTowards(TiltDeg, Math.Max(TiltDeg, Rh68Specs.MinStoTiltDeg), TiltSlewDegPerSec * dt);
            return;
        }

        RotorRpmRatio = 0f;
        RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
        TiltDeg = MoveTowards(TiltDeg, 0f, TiltSlewDegPerSec * dt);
        if (TiltDeg > 0.5f) return;

        TiltDeg = 0f;
        Phase = Rh68TiltPhase.DeckFolded;
        StowDeg = MoveTowards(StowDeg, StowRollMaxDeg, StowSlewDegPerSec * dt);
        float foldCap = StowDeg >= StowRollMaxDeg - 4f ? FoldMaxDeg : 48f;
        FoldDeg = MoveTowards(FoldDeg, foldCap, FoldSlewDegPerSec * dt);
    }

    private void StepOutOfDeckFold(float dt, Rh68TiltPhase targetPhase, float targetHoverRpm)
    {
        // Reverse clash-safe deck unfold:
        // 1) Swing blades OUT away from wing/nacelle first, then unroll stow pitch.
        // 2) Tilt nacelles up to >= 45° (hover 90°) while stopped so blades never clip ground.
        // 3) Once unfolded and tilted up, spool proprotors back up.
        RotorRpmRatio = 0f;
        RotorPhaseDeg = NearestIndexDeg(RotorPhaseDeg);
        FoldDeg = MoveTowards(FoldDeg, 0f, FoldSlewDegPerSec * dt);
        if (FoldDeg <= 48f)
            StowDeg = MoveTowards(StowDeg, 0f, StowSlewDegPerSec * dt);
        if (FoldDeg > 0.1f || StowDeg > 0.1f) return;

        FoldDeg = 0f;
        StowDeg = 0f;
        float minSafeTilt = targetPhase == Rh68TiltPhase.VtolHover ? HoverTiltDeg : Rh68Specs.MinStoTiltDeg;
        TiltDeg = MoveTowards(TiltDeg, minSafeTilt, TiltSlewDegPerSec * dt);
        if (TiltDeg < minSafeTilt - 1f) return;

        Phase = TiltDeg >= HoverTiltDeg - 8f ? Rh68TiltPhase.VtolHover : Rh68TiltPhase.TiltTransition;
        RotorRpmRatio = MoveTowards(RotorRpmRatio, targetHoverRpm, RpmSpoolPerSec * dt);
        RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
    }

    private void AdvanceTowardBladeIndex(float dt)
    {
        if (RotorRpmRatio > 0.10f)
        {
            RotorPhaseDeg = NormalizeAngle(RotorPhaseDeg + RotorRpmRatio * NominalSpinDegPerSec * dt);
            return;
        }

        // Low-RPM 3-blade indexing clutch: coast forward to next 90° + 120°*k slot (90, 210, 330).
        float norm = NormalizeAngle(RotorPhaseDeg);
        float shifted = NormalizeAngle(norm - BladeIndexOffsetDeg);
        float remainder = shifted % BladeIndexStepDeg;
        float deltaToSlot = remainder < 0.01f ? 0f : BladeIndexStepDeg - remainder;
        float step = Math.Max(140f, RotorRpmRatio * NominalSpinDegPerSec) * dt;
        RotorPhaseDeg = deltaToSlot <= step
            ? NormalizeAngle(norm + deltaToSlot)
            : NormalizeAngle(norm + step);
    }

    public static float NormalizeAngle(float deg)
    {
        float m = deg % 360f;
        return m < 0f ? m + 360f : m;
    }

    /// <summary>Snaps any azimuth angle to the nearest 3-blade deck-fold slot (90°, 210°, 330°).</summary>
    public static float NearestIndexDeg(float deg)
    {
        float shifted = NormalizeAngle(deg - BladeIndexOffsetDeg);
        int slot = ((int)Math.Round(shifted / BladeIndexStepDeg)) % BladeCount;
        return NormalizeAngle(BladeIndexOffsetDeg + slot * BladeIndexStepDeg);
    }

    public static bool IsPhaseIndexed(float deg, float toleranceDeg = 0.25f)
    {
        float norm = NormalizeAngle(deg);
        float nearest = NearestIndexDeg(norm);
        float diff = Math.Abs(norm - nearest);
        if (diff > 180f) diff = 360f - diff;
        return diff <= toleranceDeg;
    }

    private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    private static float Clamp01(float v) => Clamp(v, 0f, 1f);
    private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    private static float InverseLerp(float a, float b, float v)
    {
        float span = b - a;
        if (Math.Abs(span) < 1e-6f) return 0f;
        return Clamp01((v - a) / span);
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + Math.Sign(target - current) * maxDelta;
    }
}

/// <summary>
/// Auto-conversion corridor scheduler (55–145 kt / 28.3–74.6 m/s) with hysteresis and ground STO protection.
/// </summary>
internal static class Rh68AutoModeScheduler
{
    public const float EnterTiltSpeedMs = 28.3f;          // 55 kt corridor entry
    public const float ExitTiltToHoverSpeedMs = 22.0f;    // 43 kt hysteresis
    public const float EnterAirplaneSpeedMs = 74.6f;      // 145 kt wingborne airplane cruise (1.15 Vs = 141.9 kt)
    public const float ExitAirplaneSpeedMs = 64.0f;       // 124 kt hysteresis
    public const float GearHoverAltM = 14f;

    public static float ResolveTransitionTiltFloorDeg(float speedMs, bool onGround = false)
    {
        float floor;
        if (speedMs <= 20f) floor = 62f;
        else if (speedMs < 50f)
        {
            float t = (speedMs - 20f) / 30f;
            floor = 62f + (30f - 62f) * t;
        }
        else if (speedMs < 73f)
        {
            float t = (speedMs - 50f) / 23f;
            floor = 30f * (1f - t);
        }
        else
        {
            floor = 0f;
        }
        return onGround ? Math.Max(floor, Rh68Specs.MinStoTiltDeg) : floor;
    }

    public static Rh68TiltPhase ResolveTarget(
        Rh68FlightRequestMode request,
        Rh68TiltPhase currentPhase,
        float speedMs,
        float radarAltM,
        bool gearDown,
        bool onGround)
    {
        switch (request)
        {
            case Rh68FlightRequestMode.Hover: return Rh68TiltPhase.VtolHover;
            case Rh68FlightRequestMode.Tilt: return Rh68TiltPhase.TiltTransition;
            case Rh68FlightRequestMode.Airplane: return onGround ? Rh68TiltPhase.TiltTransition : Rh68TiltPhase.AirplaneCruise;
            case Rh68FlightRequestMode.DeckFold: return onGround && speedMs <= 2.5f ? Rh68TiltPhase.DeckFolded : Rh68TiltPhase.VtolHover;
            default: break;
        }

        if (onGround && speedMs < EnterTiltSpeedMs)
            return Rh68TiltPhase.VtolHover;

        if (gearDown && radarAltM < GearHoverAltM && speedMs < EnterTiltSpeedMs)
            return Rh68TiltPhase.VtolHover;

        if (currentPhase == Rh68TiltPhase.AirplaneCruise)
        {
            if (speedMs < ExitTiltToHoverSpeedMs) return Rh68TiltPhase.VtolHover;
            return speedMs < ExitAirplaneSpeedMs ? Rh68TiltPhase.TiltTransition : Rh68TiltPhase.AirplaneCruise;
        }

        if (speedMs >= EnterAirplaneSpeedMs && !onGround && (!gearDown || radarAltM > GearHoverAltM))
            return Rh68TiltPhase.AirplaneCruise;

        if (currentPhase == Rh68TiltPhase.VtolHover)
            return speedMs >= EnterTiltSpeedMs ? Rh68TiltPhase.TiltTransition : Rh68TiltPhase.VtolHover;

        return speedMs <= ExitTiltToHoverSpeedMs ? Rh68TiltPhase.VtolHover : Rh68TiltPhase.TiltTransition;
    }
}

/// <summary>
/// Pure-C# series hybrid-electric powertrain model for RH-68 «Sparrowhawk»:
///  - Central 2,200 kW max / 1,950 kW MCP turbogenerator (η_tg = 0.89, SFC = 0.235 kg/kW·h)
///  - Armored 650 kg / 204.75 kWh gross (184.28 kWh usable @ 90% DoD) high-C battery (6C cont / 10C burst)
///  - Twin 1,400 kW peak (1,150 kW MCP) wingtip SiC motor drives
///  - Modes: EV (0 fuel burn, ~0.18x IR, ~0.38x audio, closed dorsal louvers, 16.5 min NOE / 5.4 min hover + TG-out limp-home),
///           HYBRID (TG cruise + recharge), BOOST (+600 kW hot-day / burst surge, +15% thrust gain).
/// </summary>
internal sealed class Rh68HybridPowertrainState
{
    public const float TgMaxKw = 2200f;
    public const float TgMcpKw = 1950f;
    public const float MotorPeakKw = 1400f;
    public const float MotorMcpKw = 1150f;
    public const float EtaTg = 0.89f;
    public const float EtaBat = 0.92f;
    public const float EtaProp = 0.83f;
    public const float SfcKgPerKwh = 0.235f;

    public const float BatteryMassKg = 650f;
    public const float BatteryGrossKwh = 204.75f;
    public const float BatteryUsableKwh = 184.28f;
    public const float BatteryContKw = 1228.5f;      // 6C continuous
    public const float BatteryBurstKw = 2047.5f;     // 10C burst

    public const float EvNoeCruiseKw = 670f;         // 184.28 kWh / 670 kW = 16.50 min @ 155 kt (42.6 nm)
    public const float EvHoverBurstKw = 2031f;       // 184.28 kWh / 2031 kW = 5.44 min hover @ 6,680 kg
    public const float BoostSurgeKw = 600f;          // +600 kW hot-day / burst surge
    public const float HybridRechargeMaxKw = 650f;   // ~3.2C cruise recharge (within 5C fast-charge limit)

    public const float EvBatteryFloor = 0.06f;       // Auto-relights TG unless fuelOut / tgLost limp-home
    public const float AutoEvEnterCharge = 0.28f;
    public const float AutoEvEnterDemand = 0.42f;
    public const float AutoEvExitDemand = 0.56f;
    public const float BoostEnterCharge = 0.18f;
    public const float BoostFloorCharge = 0.08f;

    public const float EvThrustScale = 0.90f;
    public const float HybridThrustScale = 1.00f;
    public const float BoostThrustScale = 1.15f;

    public const float EvIrScale = 0.18f;
    public const float HybridIrScale = 0.62f;
    public const float BoostIrScale = 0.90f;

    public const float EvAudioScale = 0.38f;
    public const float EvTurbineAudioScale = 0.06f;
    public const float HybridAudioScale = 0.88f;
    public const float BoostAudioScale = 1.04f;

    public Rh68DriveMode RequestedMode { get; private set; } = Rh68DriveMode.Auto;
    public float BatterySoc { get; private set; } = 1f;
    public bool EvActive { get; private set; }
    public bool BoostActive { get; private set; }
    public bool LimpHomeActive { get; private set; }
    public bool DorsalLouversOpen { get; private set; }
    public float CurrentBatteryPowerKw { get; private set; } // >0 discharging, <0 charging
    public float CurrentTgPowerKw { get; private set; }
    public float ThrustScale { get; private set; } = HybridThrustScale;
    public float FuelBurnScale { get; private set; } = 1f;
    public float IrScale { get; private set; } = HybridIrScale;
    public float AudioScale { get; private set; } = HybridAudioScale;
    public float TurbineAudioScale { get; private set; } = 1f;

    public bool AutoFallbackTriggered { get; private set; }

    public void SetMode(Rh68DriveMode mode) => RequestedMode = mode;
    public void SyncSoc(float soc) => BatterySoc = Clamp01(soc);

    public float EstimatedEvMinutesRemaining
    {
        get
        {
            float drawKw = CurrentBatteryPowerKw > 50f ? CurrentBatteryPowerKw : EvNoeCruiseKw;
            return (BatterySoc * BatteryUsableKwh / drawKw) * 60f;
        }
    }

    public void Step(
        float dt,
        float throttleDemand,
        float tiltDeg,
        bool running,
        bool fuelEmpty,
        bool tgDamaged)
    {
        AutoFallbackTriggered = false;
        if (dt <= 0f) return;

        float demand = Clamp01(throttleDemand);
        float hoverFactor = Clamp01(tiltDeg / Rh68TiltRotorState.HoverTiltDeg);
        bool tgUnavailable = fuelEmpty || tgDamaged;

        if (!running)
        {
            EvActive = false;
            BoostActive = false;
            LimpHomeActive = false;
            DorsalLouversOpen = false;
            CurrentBatteryPowerKw = 0f;
            CurrentTgPowerKw = 0f;
            ThrustScale = 0f;
            FuelBurnScale = 0f;
            IrScale = 0.12f;
            AudioScale = 0.20f;
            TurbineAudioScale = 0f;
            return;
        }

        if (tgUnavailable)
        {
            // TG-out or dry-fuel emergency battery limp-home: runs battery all the way to 0%!
            LimpHomeActive = true;
            EvActive = BatterySoc > 0.0005f;
            BoostActive = false;
        }
        else
        {
            LimpHomeActive = false;
            if (RequestedMode == Rh68DriveMode.Ev)
            {
                if (BatterySoc <= EvBatteryFloor)
                {
                    RequestedMode = Rh68DriveMode.Hybrid;
                    EvActive = false;
                    AutoFallbackTriggered = true;
                }
                else
                {
                    EvActive = true;
                }
                BoostActive = false;
            }
            else if (RequestedMode == Rh68DriveMode.Boost)
            {
                EvActive = false;
                if (BatterySoc <= BoostFloorCharge)
                {
                    RequestedMode = Rh68DriveMode.Hybrid;
                    BoostActive = false;
                    AutoFallbackTriggered = true;
                }
                else
                {
                    // Explicit BOOST engages whenever running above the battery reserve floor,
                    // even in mid-throttle hover, so vertical pop-up surges never flicker off.
                    BoostActive = true;
                }
            }
            else if (RequestedMode == Rh68DriveMode.Hybrid)
            {
                EvActive = false;
                BoostActive = false;
            }
            else
            {
                // Auto mode: whisper EV at low NOE demand, BOOST on full-throttle surge, HYBRID otherwise.
                bool wantEv = EvActive
                    ? demand < AutoEvExitDemand && BatterySoc > EvBatteryFloor
                    : demand < AutoEvEnterDemand && BatterySoc > AutoEvEnterCharge;
                bool wantBoost = !wantEv && (BoostActive
                    ? demand > 0.86f && BatterySoc > BoostFloorCharge
                    : demand > 0.94f && BatterySoc > BoostEnterCharge);
                EvActive = wantEv;
                BoostActive = wantBoost;
            }
        }

        // Compute honest electrical power flow (kW) & SOC integration against 184.28 kWh usable pack
        if (EvActive)
        {
            // Blend between 670 kW NOE airplane cruise and 2,031 kW pure-battery hover burst
            float baseCruiseKw = Lerp(360f, EvNoeCruiseKw, Clamp01(demand / 0.45f));
            float hoverKw = Lerp(950f, EvHoverBurstKw, demand);
            float drawKw = Lerp(baseCruiseKw, hoverKw, hoverFactor);
            CurrentBatteryPowerKw = Clamp(drawKw, 240f, BatteryBurstKw);
            CurrentTgPowerKw = 0f;
            DorsalLouversOpen = false;
            FuelBurnScale = 0f;
            ThrustScale = EvThrustScale;
            IrScale = EvIrScale;
            AudioScale = EvAudioScale;
            TurbineAudioScale = EvTurbineAudioScale;
        }
        else if (tgUnavailable)
        {
            // Battery completely exhausted with no turbogenerator
            CurrentBatteryPowerKw = 0f;
            CurrentTgPowerKw = 0f;
            DorsalLouversOpen = false;
            FuelBurnScale = 0f;
            ThrustScale = 0f;
            IrScale = 0.14f;
            AudioScale = 0.25f;
            TurbineAudioScale = 0f;
        }
        else if (BoostActive)
        {
            CurrentTgPowerKw = TgMaxKw;
            CurrentBatteryPowerKw = Lerp(BoostSurgeKw, BatteryContKw, Clamp01(demand * (0.5f + 0.5f * hoverFactor)));
            DorsalLouversOpen = true;
            FuelBurnScale = 1.15f;
            ThrustScale = BoostThrustScale;
            IrScale = BoostIrScale;
            AudioScale = BoostAudioScale;
            TurbineAudioScale = 1.05f;
        }
        else
        {
            // HYBRID: central turbogenerator drives rotors and recharges pack from surplus MCP margin
            float propDemandKw = Lerp(620f, TgMaxKw, demand) * Lerp(0.85f, 1.05f, hoverFactor);
            float surplusKw = Math.Max(0f, TgMcpKw - propDemandKw);
            float chargeKw = BatterySoc < 0.999f ? Math.Min(HybridRechargeMaxKw, surplusKw) : 0f;
            CurrentTgPowerKw = Clamp(propDemandKw + chargeKw, 420f, TgMaxKw);
            CurrentBatteryPowerKw = -chargeKw;
            DorsalLouversOpen = true;
            FuelBurnScale = 1.0f;
            ThrustScale = HybridThrustScale;
            IrScale = HybridIrScale;
            AudioScale = HybridAudioScale;
            TurbineAudioScale = 1.0f;
        }

        // Exact energy integration: kWh = kW * dt / 3600
        float deltaSoc = -(CurrentBatteryPowerKw * (dt / 3600f)) / BatteryUsableKwh;
        BatterySoc = Clamp01(BatterySoc + deltaSoc);
    }

    public static float ComputeEvEnduranceMinutes(float powerKw, float soc = 1f)
    {
        if (powerKw <= 1f) return 0f;
        return (Clamp01(soc) * BatteryUsableKwh / powerKw) * 60f;
    }

    private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    private static float Clamp01(float v) => Clamp(v, 0f, 1f);
    private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
}

/// <summary>
/// Pure-C# 4-zone 100%-concealed internal weapon bay &amp; opaque cockpit hatch sequencer for RH-68 «Sparrowhawk».
/// Enforces all airspeed interlocks and clash-free door-before-arm / arm-before-door ordering from `spec.json`.
/// </summary>
internal sealed class Rh68WeaponBaysState
{
    // Speed interlocks from spec.json (knots -> m/s) + 10 kt auto-close hysteresis
    public const float FlankMaxSpeedMs = 113.18f;      // 220 kt
    public const float FlankAutoCloseMs = 118.32f;     // 230 kt
    public const float BellyMaxSpeedMs = 123.47f;      // 240 kt
    public const float BellyAutoCloseMs = 128.61f;     // 250 kt
    public const float VlsMaxSpeedMs = 102.89f;        // 200 kt
    public const float VlsAutoCloseMs = 108.03f;       // 210 kt
    public const float GunMaxSpeedMs = 108.03f;        // 210 kt
    public const float GunAutoCloseMs = 113.18f;       // 220 kt

    // Mechanical angles, drops & clearance gates (1.12x stats.json)
    public const float FlankDoorMaxDeg = 88f;
    public const float FlankArmGateDoor01 = 0.75f;
    public const float BellyDoorMaxDeg = 98f;
    public const float BellyRackDropM = 0.2688f;
    public const float BellyRackGateDoor01 = 0.70f;
    public const float GunDropM = 0.2688f;
    public const float GunDoorMaxDeg = 85f;
    public const float GunStowYawDeg = 180f;
    public const float CockpitHatchMaxDeg = 70f;

    // Pop-up strike cycle timings (snappy horizontal telescopic flank deploy ~0.92 s, clash-free door-before-arm)
    public const float FlankDoorCycleSec = 0.48f;
    public const float FlankArmCycleSec = 0.56f;
    public const float BellyDoorCycleSec = 0.48f;
    public const float BellyRackCycleSec = 0.58f;
    public const float VlsDoorCycleSec = 0.48f;
    public const float GunCycleSec = 0.72f;
    public const float EoirCycleSec = 0.45f;
    public const float HatchCycleSec = 1.40f;

    public float FlankDoor01 { get; private set; }
    public float FlankArm01 { get; private set; }
    public float BellyDoor01 { get; private set; }
    public float BellyRack01 { get; private set; }
    public float NoseVlsDoor01 { get; private set; }
    public float ChinGun01 { get; private set; }
    public float Eoir01 { get; private set; }
    public float CockpitHatch01 { get; private set; }

    public bool FlankOpen => FlankDoor01 > 0.05f || FlankArm01 > 0.05f;
    public bool FlankReadyToFire => FlankDoor01 >= 0.90f && FlankArm01 >= 0.90f;
    public bool BellyOpen => BellyDoor01 > 0.05f || BellyRack01 > 0.05f;
    public bool BellyReadyToFire => BellyDoor01 >= 0.90f && BellyRack01 >= 0.90f;
    public bool NoseVlsOpen => NoseVlsDoor01 > 0.05f;
    public bool NoseVlsReadyToFire => NoseVlsDoor01 >= 0.85f;
    public bool ChinGunOut => ChinGun01 > 0.05f;
    public bool ChinGunReadyToFire => ChinGun01 >= 0.92f;
    public bool EoirDeployed => Eoir01 > 0.50f;
    public bool AnyBayOpen => FlankOpen || BellyOpen || NoseVlsOpen || ChinGunOut;

    public bool IsZoneReadyToFire(int zoneIndex)
    {
        switch (zoneIndex)
        {
            case 0: return ChinGunReadyToFire;
            case 1: return FlankReadyToFire;
            case 2: return BellyReadyToFire;
            case 3: return NoseVlsReadyToFire;
            default: return true;
        }
    }

    public void SetInstantPreview(bool open)
    {
        float v = open ? 1f : 0f;
        FlankDoor01 = v;
        FlankArm01 = v;
        BellyDoor01 = v;
        BellyRack01 = v;
        NoseVlsDoor01 = v;
        ChinGun01 = v;
    }

    public static bool CanOpenFlank(float speedMs, bool hullIntact) => hullIntact && speedMs <= FlankMaxSpeedMs;
    public static bool CanOpenBelly(float speedMs, bool hullIntact) => hullIntact && speedMs <= BellyMaxSpeedMs;
    public static bool CanOpenNoseVls(float speedMs, bool noseIntact) => noseIntact && speedMs <= VlsMaxSpeedMs;
    public static bool CanDeployChinGun(float speedMs, bool noseIntact) => noseIntact && speedMs <= GunMaxSpeedMs;
    public static bool CanOpenCockpitHatch(bool onGround, float rotorRpmRatio, float speedMs) =>
        onGround && rotorRpmRatio <= 0.01f && speedMs <= 0.5f;

    public void Step(
        float dt,
        float speedMs,
        bool hullIntact,
        bool noseIntact,
        bool wantFlank,
        bool wantBelly,
        bool wantNoseVls,
        bool wantChinGun,
        bool wantEoir,
        bool wantHatch,
        bool onGround,
        float rotorRpmRatio)
    {
        if (dt <= 0f) return;

        // 1) Twin Thunder flank bays: door must reach >= 0.75 before swing-out arms extend,
        //    and arms must retract <= 0.08 before gull-flap doors close past 0.75!
        bool allowFlank = wantFlank && hullIntact && (FlankOpen ? speedMs <= FlankAutoCloseMs : speedMs <= FlankMaxSpeedMs);
        if (allowFlank)
        {
            FlankDoor01 = MoveTowards(FlankDoor01, 1f, dt / FlankDoorCycleSec);
            if (FlankDoor01 >= FlankArmGateDoor01)
                FlankArm01 = MoveTowards(FlankArm01, 1f, dt / FlankArmCycleSec);
        }
        else
        {
            FlankArm01 = MoveTowards(FlankArm01, 0f, dt / FlankArmCycleSec);
            float doorFloor = FlankArm01 > 0.08f ? FlankArmGateDoor01 : 0f;
            FlankDoor01 = MoveTowards(FlankDoor01, doorFloor, dt / FlankDoorCycleSec);
        }

        // 2) Shuriken ventral bay: split doors >= 0.70 before drop-trapeze lowers 0.24 m,
        //    and trapeze retracts <= 0.08 before doors close past 0.70!
        bool allowBelly = wantBelly && hullIntact && (BellyOpen ? speedMs <= BellyAutoCloseMs : speedMs <= BellyMaxSpeedMs);
        if (allowBelly)
        {
            BellyDoor01 = MoveTowards(BellyDoor01, 1f, dt / BellyDoorCycleSec);
            if (BellyDoor01 >= BellyRackGateDoor01)
                BellyRack01 = MoveTowards(BellyRack01, 1f, dt / BellyRackCycleSec);
        }
        else
        {
            BellyRack01 = MoveTowards(BellyRack01, 0f, dt / BellyRackCycleSec);
            float doorFloor = BellyRack01 > 0.08f ? BellyRackGateDoor01 : 0f;
            BellyDoor01 = MoveTowards(BellyDoor01, doorFloor, dt / BellyDoorCycleSec);
        }

        // 3) Thunder 3x4 dorsal-nose micro-VLS sliding hatch
        bool allowVls = wantNoseVls && noseIntact && (NoseVlsOpen ? speedMs <= VlsAutoCloseMs : speedMs <= VlsMaxSpeedMs);
        NoseVlsDoor01 = MoveTowards(NoseVlsDoor01, allowVls ? 1f : 0f, dt / VlsDoorCycleSec);

        // 4) Comanche 180-deg retractable 20 mm chin rotary cannon
        bool allowGun = wantChinGun && noseIntact && (ChinGunOut ? speedMs <= GunAutoCloseMs : speedMs <= GunMaxSpeedMs);
        ChinGun01 = MoveTowards(ChinGun01, allowGun ? 1f : 0f, dt / GunCycleSec);

        // 5) Shuriken recessed nose-beak EO/IR gimbal shroud
        Eoir01 = MoveTowards(Eoir01, wantEoir && noseIntact ? 1f : 0f, dt / EoirCycleSec);

        // 6) Opaque FSS-RAM XVS-4K dorsal clamshell hatch (ground only, rpm = 0)
        bool allowHatch = wantHatch && CanOpenCockpitHatch(onGround, rotorRpmRatio, speedMs);
        CockpitHatch01 = MoveTowards(CockpitHatch01, allowHatch ? 1f : 0f, dt / HatchCycleSec);
    }

    private static float MoveTowards(float current, float target, float maxDelta)
    {
        if (Math.Abs(target - current) <= maxDelta) return target;
        return current + Math.Sign(target - current) * maxDelta;
    }
}

/// <summary>
/// Pure-C# stealth signature (additive RCS delta invariants), dorsal DIRCM laser capacitor,
/// EMCON / conformal AESA / chine LED control, and NOE terrain-following state for RH-68 «Sparrowhawk».
/// </summary>
internal sealed class Rh68StealthSuiteState
{
    // Clean stealth cruise RCS = 0.0055 (0.005–0.006 per RESEARCH.md §4.2)
    public const float RcsCleanCruise = 0.0055f;
    public const float RcsChinGunPenalty = 0.0050f;
    public const float RcsFlankBaysPenalty = 0.0120f;
    public const float RcsBellyBayPenalty = 0.0080f;
    public const float RcsNoseVlsPenalty = 0.0040f;
    public const float RcsGearDownPenalty = 0.0100f;
    public const float RcsHoverDiskFlashPenalty = 0.0150f;
    public const float RcsEoirPenalty = 0.0010f;
    public const float RcsStubStorePenaltyPerStation = 0.0090f;
    public const float HoverFlashMinTiltDeg = 45f;

    // Dorsal Shuriken DIRCM laser turret capacitor
    public const float DircmRangeM = 3600f;
    public const float DircmLaseBreakSeconds = 0.85f;
    public const float DircmDrainPerSec = 0.22f;
    public const float DircmRechargePerSec = 0.14f;
    public const float DircmRecoverThreshold = 0.28f;

    // NOE Terrain-Following target clearance
    public const float TfrTargetAglM = 30f;
    public const float TfrMinSpeedMs = 55f;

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

    public void Step(
        float dt,
        bool powered,
        float tiltDeg,
        float rotorRpmRatio,
        bool flankOpen,
        bool bellyOpen,
        bool noseVlsOpen,
        bool chinGunOut,
        bool gearDown,
        bool eoirDeployed,
        bool irThreatPresent,
        int activeStubStations = 0)
    {
        if (dt <= 0f) return;

        CurrentRcs = ComputeRcs(tiltDeg, rotorRpmRatio, flankOpen, bellyOpen, noseVlsOpen, chinGunOut, gearDown, eoirDeployed, activeStubStations);
        // Forward chine formation LED bars dim/extinguish automatically in EMCON Silent mode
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

    public static float ComputeRcs(
        float tiltDeg,
        float rotorRpmRatio,
        bool flankOpen,
        bool bellyOpen,
        bool noseVlsOpen,
        bool chinGunOut,
        bool gearDown,
        bool eoirDeployed,
        int activeStubStations = 0)
    {
        float rcs = RcsCleanCruise;
        if (chinGunOut) rcs += RcsChinGunPenalty;
        if (flankOpen) rcs += RcsFlankBaysPenalty;
        if (bellyOpen) rcs += RcsBellyBayPenalty;
        if (noseVlsOpen) rcs += RcsNoseVlsPenalty;
        if (gearDown) rcs += RcsGearDownPenalty;
        if (eoirDeployed) rcs += RcsEoirPenalty;
        if (activeStubStations > 0) rcs += Math.Min(activeStubStations, Rh68Specs.StubWingHardpoints) * RcsStubStorePenaltyPerStation;
        if (tiltDeg > HoverFlashMinTiltDeg && rotorRpmRatio > 0.15f)
            rcs += RcsHoverDiskFlashPenalty;
        return rcs;
    }

    public static float ComputeTfrPitchCommand(float currentAglM, float aheadClearanceM, float verticalVelMs, float targetAglM = TfrTargetAglM)
    {
        float effectiveAgl = Math.Min(currentAglM, aheadClearanceM);
        float altError = targetAglM - effectiveAgl;
        float desiredVy = Math.Max(-6f, Math.Min(26f, altError * 0.55f)); // a steeper dive cannot be pulled out of in time
        float vyError = desiredVy - verticalVelMs;
        return Math.Max(-0.55f, Math.Min(0.85f, vyError * 0.055f));
    }
}

internal static class Rh68LinkageMath
{
    public static Rh68Vec3 SolveScissorElbow(Rh68Vec3 upperPivot, Rh68Vec3 lowerPivot, Rh68Vec3 hingeAxis,
        float upperLength, float lowerLength)
    {
        Rh68Vec3 span = lowerPivot - upperPivot;
        float dist = span.Magnitude;
        if (dist < 1e-4f || upperLength < 1e-4f || lowerLength < 1e-4f) return (upperPivot + lowerPivot) * 0.5f;

        float reach = (dist * dist + upperLength * upperLength - lowerLength * lowerLength) / (2f * dist);
        reach = Math.Max(-upperLength, Math.Min(upperLength, reach));
        float height = (float)Math.Sqrt(Math.Max(0f, upperLength * upperLength - reach * reach));

        Rh68Vec3 dir = span * (1f / dist);
        Rh68Vec3 ortho = Rh68Vec3.Cross(hingeAxis, dir).Normalized;
        if (ortho.SqrMagnitude < 1e-5f)
            ortho = Rh68Vec3.Cross(Math.Abs(dir.Y) > 0.9f
                ? new Rh68Vec3(1f, 0f, 0f) : new Rh68Vec3(0f, 1f, 0f), dir).Normalized;
        return upperPivot + dir * reach + ortho * height;
    }

    /// <summary>Resolves all 5 clean Summer-2070 liveries for RH-68 «Sparrowhawk».</summary>
    public static Rh68LiveryKind ResolveLivery(string factionName, string liveryKeyName)
    {
        if (!string.IsNullOrEmpty(liveryKeyName))
        {
            if (liveryKeyName.IndexOf("HALYARD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("OCHRE", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.HalyardOchreCharcoal;

            if (liveryKeyName.IndexOf("SERE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("DESERT", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("SPLINTER", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.PalaSereDesertSplinter;

            if (liveryKeyName.IndexOf("OBSIDIAN", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.PalaMatteObsidian;

            if (liveryKeyName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("MARITIME", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("GHOST", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("HEX", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("BOSCALI", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.BdfMaritimeGhostHex;

            if (liveryKeyName.IndexOf("COLUMB", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("SLATE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                liveryKeyName.IndexOf("NIGHT", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.ColumbianNightSlate;
        }

        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.PalaMatteObsidian;

            if (factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.BdfMaritimeGhostHex;

            if (factionName.IndexOf("Halyard", StringComparison.OrdinalIgnoreCase) >= 0)
                return Rh68LiveryKind.HalyardOchreCharcoal;
        }

        return Rh68LiveryKind.ColumbianNightSlate;
    }
}
