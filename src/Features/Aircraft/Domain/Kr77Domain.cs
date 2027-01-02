using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Pure-domain figures, structural layout, kinematics, flight envelope, 6th-gen subsystem state rules,
/// and store stations of the KR-77 Krechet (Rev 5 compression-lift stealth fighter).
/// Positions are metres in Unity aircraft frame: +X starboard, +Y up from CG datum (1.72 m), +Z forward from CG datum (10.45 m aft of nose).
/// </summary>
internal static class Kr77Domain
{
    public const string JsonKey = "BS_KR77Krechet";
    public const string Code = "KR-77";
    public const string UnitName = "KR-77 Krechet";
    public const string Subsystem = "kr77";
    public const string DonorKey = "Multirole1";
    public const string HangarHostKey = "Multirole1";
    public const int PrefabHash = 0x42533737; // "BS77"

    public const string BundleName = "BoscaliSummer.KR77Krechet.kr77-krechet.bundle";
    public const string InternalsBundleName = "BoscaliSummer.KR77Krechet.internals.bundle";
    public const string MapIconAsset = "BoscaliSummer.KR77Krechet.MapIcon";
    public const string StoresProfileAsset = "BoscaliSummer.KR77Krechet.StoresProfile";
    public const string AirframeDiagramAsset = "BoscaliSummer.KR77Krechet.AirframeDiagram";
    public const string SoundId = "kr77";

    // ---- principal dimensions & envelope (spec.json) ----

    public const float LengthM = 18.20f, SpanFlatM = 14.20f, SpanDroopM = 11.45f, SpanStowM = 8.70f;
    public const float HeightM = 4.12f, HeightStowM = 4.614f;
    public const float OriginHeight = 1.72f; // CG datum above static ground (tyre contact y_u = -1.720 m)
    public const float SpawnForward = -1.35f; // the middle of the airframe in the middle of a hardened shelter, or the nose starts inside its closed door
    public const float EmptyKg = 12050f, FuelKg = 7200f, MaxKg = 26000f;
    public const float MaxSpeedMs = 705f;    // Mach 2.39 AB dash at 18 km (dry supercruise Mach 1.87)
    public const float FlatIasMaxMs = 1150f / 3.6f, DroopIasMaxMs = 1580f / 3.6f;
    public const float StallKmh = 205f, TakeoffSpeed = 76f, TakeoffDistance = 425f;
    public const float ApproachSpeed = 82f, LandingSpeed = 72f;
    public const float CornerSpeed = 165f, AiCornerSpeed = 188f, TurningRadius = 1250f, Maneuverability = 9.2f;
    public const float GLimit = 9.0f, BeastGLimit = 6.0f, CoandaTrimMaxG = 3.5f, AlphaLimit = 30f;
    public const float ValueM = 124f, ArmorTier = 1.0f;
    public const float MeanChordFlatM = 5.4553f;
    public const int VeilBursts = 64;

    // ---- 30 structural AeroParts (exact rig.json hierarchy, masses summing to 12,050 kg) ----

    public const string EnginePart = "Engine_Core_Case";

    internal readonly struct PartSpec
    {
        public readonly string Name, Parent;
        public readonly float Kg, X, Y, Z, WingArea, BreakForceN, BreakTorqueN, ArmourMm, Hp;
        public readonly bool Critical;

        public PartSpec(string name, string parent, float kg, float x, float y, float z,
            float wingArea, float hp, float breakForceN, float breakTorqueN, float armourMm, bool critical)
        {
            Name = name; Parent = parent; Kg = kg; X = x; Y = y; Z = z;
            WingArea = wingArea; Hp = hp; BreakForceN = breakForceN; BreakTorqueN = breakTorqueN;
            ArmourMm = armourMm; Critical = critical;
        }
    }

    // Unity coords: X = y_gen (stbd), Y = z_gen - 1.72 (up), Z = 10.45 - x_gen (fwd).
    // Lift areas sum to ~59.7 m2 effective flat reference area matching spec.json (59.66 m2).
    // All 30 parts match rig.json AERO_PART_DESTRUCT masses (sum = 12,050 kg), parents, and HP.
    public static readonly PartSpec[] Parts =
    {
        new("Fuselage_Centerbody",    null,                     2890f,  0.00f,  0.05f, -0.45f, 11.80f, 160f,      0f,      0f,  8f, true),
        new("Fuselage_Cockpit",       "Fuselage_Centerbody",    1180f,  0.00f,  0.14f,  6.20f,  3.60f, 110f, 880000f, 880000f, 14f, true),
        new("Fuselage_Radome",        "Fuselage_Cockpit",        420f,  0.00f, -0.06f,  9.20f,  0.60f,  45f, 520000f, 520000f,  0f, false),
        new("Intake_ChinDSI_L",       "Fuselage_Centerbody",     115f, -0.52f, -0.44f,  5.05f,  0.40f,  45f, 540000f, 540000f,  4f, false),
        new("Intake_ChinDSI_R",       "Fuselage_Centerbody",     115f,  0.52f, -0.44f,  5.05f,  0.40f,  45f, 540000f, 540000f,  4f, false),
        new("SDuct_YDuct_L",          "Fuselage_Centerbody",     165f, -0.91f, -0.22f,  1.95f,  0.00f,  55f, 620000f, 620000f,  4f, false),
        new("SDuct_YDuct_R",          "Fuselage_Centerbody",     165f,  0.91f, -0.22f,  1.95f,  0.00f,  55f, 620000f, 620000f,  4f, false),
        new("LERX_L",                 "Fuselage_Centerbody",     180f, -1.20f,  0.12f,  3.20f,  2.45f,  65f, 650000f, 650000f,  4f, false),
        new("LERX_R",                 "Fuselage_Centerbody",     370f,  1.20f,  0.12f,  3.20f,  2.45f,  65f, 650000f, 650000f,  6f, false),
        new("LEVCON_L",               "LERX_L",                   80f, -1.29f,  0.16f,  4.11f,  1.01f,  32f, 480000f, 480000f,  0f, false),
        new("LEVCON_R",               "LERX_R",                   80f,  1.29f,  0.16f,  4.11f,  1.01f,  32f, 480000f, 480000f,  0f, false),
        new("Wing_InnerDelta_L",      "Fuselage_Centerbody",     790f, -2.95f,  0.13f,  0.15f,  8.10f,  95f, 940000f, 940000f,  4f, false),
        new("Wing_InnerDelta_R",      "Fuselage_Centerbody",     790f,  2.95f,  0.13f,  0.15f,  8.10f,  95f, 940000f, 940000f,  4f, false),
        new("Flaperon_Inner_L",       "Wing_InnerDelta_L",        75f, -2.78f,  0.14f, -3.40f,  2.15f,  28f, 420000f, 420000f,  0f, false),
        new("Flaperon_Inner_R",       "Wing_InnerDelta_R",        75f,  2.78f,  0.14f, -3.40f,  2.15f,  28f, 420000f, 420000f,  0f, false),
        new("Wing_TipFold_L",         "Wing_InnerDelta_L",       345f, -5.55f,  0.15f, -2.55f,  3.85f,  55f, 680000f, 680000f,  0f, false),
        new("Wing_TipFold_R",         "Wing_InnerDelta_R",       345f,  5.55f,  0.15f, -2.55f,  3.85f,  55f, 680000f, 680000f,  0f, false),
        new("Flaperon_Outer_L",       "Wing_TipFold_L",           50f, -5.65f,  0.16f, -4.55f,  1.00f,  22f, 380000f, 380000f,  0f, false),
        new("Flaperon_Outer_R",       "Wing_TipFold_R",           50f,  5.65f,  0.16f, -4.55f,  1.00f,  22f, 380000f, 380000f,  0f, false),
        new("WeaponBay_Ventral",      "Fuselage_Centerbody",     245f,  0.00f, -0.40f,  1.75f,  0.00f,  80f, 720000f, 720000f,  4f, false),
        new("SideBay_L",              "Fuselage_Centerbody",      70f, -1.43f, -0.33f,  1.95f,  0.00f,  40f, 480000f, 480000f,  2f, false),
        new("SideBay_R",              "Fuselage_Centerbody",      70f,  1.43f, -0.33f,  1.95f,  0.00f,  40f, 480000f, 480000f,  2f, false),
        new("Engine_Core_Case",       "Fuselage_Centerbody",    2085f,  0.00f,  0.20f, -3.65f,  0.00f, 120f, 960000f, 960000f, 10f, false),
        new("Nozzle_3rdStreamShroud", "Engine_Core_Case",        390f,  0.00f,  0.20f, -5.80f,  0.00f,  60f, 620000f, 620000f,  6f, false),
        new("Tailboom_L",             "Fuselage_Centerbody",     235f, -1.08f,  0.16f, -5.35f,  1.05f,  65f, 640000f, 640000f,  4f, false),
        new("Tailboom_R",             "Fuselage_Centerbody",     235f,  1.08f,  0.16f, -5.35f,  1.05f,  65f, 640000f, 640000f,  4f, false),
        new("VTail_L",                "Tailboom_L",              120f, -1.88f,  1.38f, -5.45f,  3.80f,  45f, 540000f, 540000f,  0f, false),
        new("VTail_R",                "Tailboom_R",              120f,  1.88f,  1.38f, -5.45f,  3.80f,  45f, 540000f, 540000f,  0f, false),
        new("NoseBulkhead_Solid",     "Fuselage_Centerbody",     105f,  0.00f,  0.19f,  5.00f,  0.00f,  95f, 880000f, 880000f, 14f, false),
        new("Coanda_PlenumBox",       "Fuselage_Centerbody",      95f,  0.00f,  0.14f, -4.64f,  0.00f,  40f, 480000f, 480000f,  2f, false),
    };

    // 4 tank groups (spec.json: fwd_saddle 1600, center_spine 2700, wing_delta 1950, aft_saddle 950 -> 7,200 kg total).
    public static readonly (string part, float kg)[] Tanks =
    {
        ("LERX_L", 800f),
        ("LERX_R", 800f),
        ("Fuselage_Centerbody", 2700f),
        ("Wing_InnerDelta_L", 975f),
        ("Wing_InnerDelta_R", 975f),
        ("Engine_Core_Case", 950f),
    };

    // Cranked-lambda delta airfoil with LEVCON vortex lift + Coanda circulation margin.
    public static readonly float[] FoilDeg  = { 0f, 2.5f, 5f, 7.5f, 10f, 15f, 20f, 25f, 30f, 35f, 40f, 50f, 90f, 180f };
    public static readonly float[] FoilLift = { 0f, .148f, .295f, .440f, .580f, .84f, 1.06f, 1.24f, 1.38f, 1.44f, 1.36f, 1.08f, 0f, 0f };
    public static readonly float[] FoilDrag = { .0145f, .0172f, .025f, .038f, .056f, .118f, .215f, .35f, .52f, .72f, .92f, 1.18f, 1.65f, .045f };

    // Control surface deflection limits (spec.json / PARTS.md §4.1)
    public const float VTailCantDeg = 42f;
    public const float LevconDihedralDeg = 3f;
    public const float FlaperonMaxDeg = 24f;
    public const float InnerFlapPitch = 16f, InnerFlapRoll = 12f;
    public const float OuterFlapPitch = 10f, OuterFlapRoll = 16f;
    public const float LevconPitch = 15f, LevconBrakeDeg = -48f;
    public const float VTailPitch = 18f, VTailYaw = 18f, VTailMaxDeg = 25f;

    // ---- propulsion: single 3rd-stream adaptive-cycle engine + ceramic 3D-TVC ----

    public const float DryThrustN = 145000f, WetThrustN = 220000f;
    public const float TvcPitchDeg = 16f, TvcYawDeg = 14f;
    public const float NozzleExitDiameterM = 0.88f;

    // ---- 3-position compression-lift folding wingtips (spec.json / PARTS.md §2) ----

    internal enum WingtipMode { Stow = -1, Flat = 0, Droop = 1 }

    public const float TipFoldStowDeg = 90f;   // +90 deg shelter fold (8.70 m width, WOW ground-only)
    public const float TipFoldDroopDeg = -60f; // -60 deg compression-lift droop (11.45 m span, M >= 1.05)
    public const float TipFoldSeconds = 2.2f;
    public const float DroopEngageMach = 1.05f, DroopReleaseMach = 0.96f;

    /// <summary>Converts normalized tip_fold (-1..+1) to physical fold angle in degrees (+90 stow, 0 flat, -60 droop).</summary>
    public static float TipFoldAngleDeg(float tipFold)
    {
        float t = Clamp(tipFold, -1f, 1f);
        return t < 0f ? -t * TipFoldStowDeg : t * TipFoldDroopDeg;
    }

    /// <summary>Current wingspan in metres as a function of normalized tip_fold (-1..+1).</summary>
    public static float WingspanAt(float tipFold)
    {
        float rad = Math.Abs(TipFoldAngleDeg(tipFold)) * (float)(Math.PI / 180.0);
        return 8.70f + 5.50f * (float)Math.Cos(rad);
    }

    /// <summary>
    /// Resolves desired 3-position wingtip target enforcing WOW interlocks:
    /// - Stow (+90 deg) is ground-only (auto-unfolds on throttle or airborne).
    /// - Droop (-60 deg) is flight-only (blocked on ground/gear down; auto-engages at M >= 1.05 in clean flight).
    /// </summary>
    public static WingtipMode ResolveWingtipTarget(
        WingtipMode current,
        WingtipMode? manualOverride,
        bool grounded,
        bool gearDown,
        bool ignition,
        float speedMs,
        float mach,
        float throttle,
        int externalPylonCount)
    {
        if (grounded)
        {
            if (manualOverride == WingtipMode.Stow && throttle < 0.15f && speedMs < 2.0f) return WingtipMode.Stow;
            if (!ignition && speedMs < 0.5f && manualOverride != WingtipMode.Flat) return WingtipMode.Stow;
            return WingtipMode.Flat; // WOW interlock strictly blocks -60 deg droop on ground
        }

        if (gearDown) return WingtipMode.Flat;

        if (manualOverride == WingtipMode.Droop) return WingtipMode.Droop;
        if (manualOverride == WingtipMode.Flat) return WingtipMode.Flat;

        // Auto supersonic compression-lift droop (clean or light flight)
        if (externalPylonCount == 0)
        {
            if (mach >= DroopEngageMach) return WingtipMode.Droop;
            if (current == WingtipMode.Droop && mach >= DroopReleaseMach) return WingtipMode.Droop;
        }
        return WingtipMode.Flat;
    }

    /// <summary>Coanda CFC-3 fluidic trim engagement (0..1): active in -60 deg stealth supercruise (<= 3.5 g) and high-lift landing.</summary>
    public static float ComputeCoandaBlend(float tipFold, float loadG, bool gearDown, float speedMs, bool powered)
    {
        if (!powered) return 0f;
        if (tipFold > 0.70f && Math.Abs(loadG) <= CoandaTrimMaxG + 0.5f)
            return Clamp((tipFold - 0.70f) / 0.30f, 0f, 1f) * Clamp((CoandaTrimMaxG + 0.5f - Math.Abs(loadG)) / 0.5f, 0f, 1f);
        if (gearDown && speedMs < 115f && speedMs > 18f)
            return Clamp((115f - speedMs) / 25f, 0f, 1f);
        return 0f;
    }

    // ---- 3-tier dynamic radar cross-section (spec.json) ----

    public const float RcsDroop = 0.0014f;   // -60 deg compression-lift droop + Coanda flush
    public const float RcsFlat = 0.0048f;    // 0 deg flat agility dogfight
    public const float RcsBeast = 0.1100f;   // 4 external pylons fitted
    public const float RcsBayDelta = 0.032f; // ventral / side / VLS bay door open bloom
    public const float RcsGearDelta = 0.045f;

    /// <summary>Computes live radar signature (m2) from tip fold, external pylons (0..4), open bays, and landing gear.</summary>
    public static float ComputeRcs(float tipFold, int pylonCount, bool anyBayOpen, bool gearDown)
    {
        float droopT = Clamp(tipFold, 0f, 1f);
        float clean = Lerp(RcsFlat, RcsDroop, droopT);
        float pylonShare = Clamp(pylonCount / 4f, 0f, 1f);
        float baseRcs = Lerp(clean, RcsBeast, pylonShare);
        if (anyBayOpen) baseRcs += RcsBayDelta;
        if (gearDown) baseRcs += RcsGearDelta;
        return baseRcs;
    }

    /// <summary>Allowed structural G limit: 9.0 g clean, 6.0 g in Beast Mode with external pylons.</summary>
    public static float EffectiveGLimit(int pylonCount) => pylonCount > 0 ? BeastGLimit : GLimit;

    // ---- Vektor-R clamshell thrust reverser, LEVCON dump & forebody vortex strakes ----

    public const float ReverserOpenDeg = 62f;
    public const float ReverserMinSpeedMs = 15f, ReverserMaxSpeedMs = 105f;
    public const float ReverserForceN = 88000f;     // ~60% dry thrust reverse vectoring + clamshell drag
    public const float LevconBrakeDragArea = 2.8f;  // both LEVCONs at -48 deg airbrake dump
    public const float ForebodyStrakeDeg = 72f;

    public static bool ReverserActive(bool rolling, float speedMs, float throttle, float brake) =>
        rolling && speedMs > ReverserMinSpeedMs && speedMs < ReverserMaxSpeedMs && throttle < 0.12f && brake > 0.35f;

    public static bool LevconBrakeActive(bool rolling, float speedMs, float throttle, float brake) =>
        rolling && speedMs > 10f && throttle < 0.12f && brake > 0.35f;

    public static float ForebodyStrakeTarget(bool rolling, float mach, float alphaDeg, float tipFold)
    {
        if (rolling || mach > 0.92f || tipFold > 0.25f) return 0f;
        return Clamp((alphaDeg - 15f) / 10f, 0f, 1f);
    }

    // ---- Peresvet-K dorsal laser + DIRCM active missile defense & thermal radiator gills ----

    public const float PeresvetRangeM = 2400f;
    public const float PeresvetLaseBreakSeconds = 0.75f;
    public const float PeresvetDrainPerSec = 0.26f;
    public const float PeresvetRechargePerSec = 0.14f;
    public const float PeresvetRecoverThreshold = 0.30f;
    public const float PeresvetDoorDeg = 95f;
    public const float PeresvetStrokeM = 0.26f;
    public const float RadGillOpenDeg = 36f;
    public const float VlsDoorOpenDeg = 98f;
    public const float StingerCapOpenDeg = 95f;

    internal readonly struct LaserState
    {
        public readonly float Charge01;
        public readonly bool Overheated;
        public readonly bool Lasing;
        public readonly string StatusLabel;

        public LaserState(float charge01, bool overheated, bool lasing, string statusLabel)
        {
            Charge01 = charge01; Overheated = overheated; Lasing = lasing; StatusLabel = statusLabel;
        }
    }

    public static LaserState StepPeresvet(float charge01, bool overheated, bool enabled, bool hasThreat, bool powered, float dt)
    {
        float c = Clamp(charge01, 0f, 1f);
        if (!powered) return new LaserState(c, overheated, false, "OFFLINE");
        if (!enabled)
        {
            c = Clamp(c + PeresvetRechargePerSec * dt, 0f, 1f);
            bool hot = overheated && c < PeresvetRecoverThreshold;
            return new LaserState(c, hot, false, "STBY");
        }
        if (overheated)
        {
            c = Clamp(c + PeresvetRechargePerSec * dt, 0f, 1f);
            if (c >= PeresvetRecoverThreshold) return new LaserState(c, false, false, "READY");
            return new LaserState(c, true, false, "COOLING");
        }
        if (hasThreat && c > 0.02f)
        {
            c = Clamp(c - PeresvetDrainPerSec * dt, 0f, 1f);
            if (c <= 0.02f) return new LaserState(0f, true, false, "COOLING");
            return new LaserState(c, false, true, "LASING");
        }
        c = Clamp(c + PeresvetRechargePerSec * dt, 0f, 1f);
        return new LaserState(c, false, false, "READY");
    }

    /// <summary>Door-first Peresvet sequence matching check_kr77.py: doors reach 1.0 at p=0.333, turret rises from 0.35..1.0.</summary>
    public static (float doors, float turret) PeresvetKinematics(float deploy01)
    {
        float p = Clamp(deploy01, 0f, 1f);
        return (Clamp(p * 3f, 0f, 1f), Clamp((p - 0.35f) / 0.65f, 0f, 1f));
    }

    /// <summary>Thermal radiator gill louver demand (0..1) from Peresvet laser heat + afterburner + low-speed cooling.</summary>
    public static float ComputeRadGillTarget(float laserCharge01, bool lasing, float afterburner01, float speedMs)
    {
        float laserHeat = lasing ? 1f : Clamp((1f - laserCharge01) * 1.4f, 0f, 1f);
        float abHeat = afterburner01 * 0.75f;
        float taxiCool = speedMs < 40f ? 0.25f : 0f;
        return Clamp(Math.Max(laserHeat, Math.Max(abHeat, taxiCool)), 0f, 1f);
    }

    // ---- landing gear (spec.json / rig.json) ----

    internal readonly struct GearSpec
    {
        public readonly float Radius, Width, Travel, Sag, Spring, Damping, MaxCompression, ContactArea, FoldDeg;
        public GearSpec(float radius, float width, float travel, float sag, float spring, float damping,
            float maxCompression, float contactArea, float foldDeg)
        {
            Radius = radius; Width = width; Travel = travel; Sag = sag; Spring = spring; Damping = damping;
            MaxCompression = maxCompression; ContactArea = contactArea; FoldDeg = foldDeg;
        }
    }

    // Both NG (+95.5 deg) and MG (+94.0 deg + 90 deg flat twist) retract FORWARD (negative FoldDeg marks forward retraction).
    public static readonly GearSpec NoseGear = new(0.25f, 0.16f, 0.34f, 0.09f, 310000f,  58000f, 0.32f, 0.04f, -95.5f);
    public static readonly GearSpec MainGear = new(0.41f, 0.26f, 0.44f, 0.11f, 780000f, 148000f, 0.42f, 0.07f, -94.0f);
    public const float GearSeconds = 4.8f;
    public const float MainWheelTwistDeg = 90f;
    public const float NoseAxleZ = 6.35f, MainAxleZ = -1.00f, Wheelbase = 7.35f;
    public const float NoseDoorDeg = 88f, NoseAftDoorDeg = 65f, MainDoorInDeg = 86f, MainDoorOutDeg = 90f, MainDoorFwdOutDeg = 86f;
    public const float CanopyOpenDeg = 46f;
    public const float BayVentralDoorDeg = 92f, BaySideDoorDeg = 105f, BayDoorSpeed = 2.0f, SideBaySwingM = 0.48f;
    public const float AuxBlowInDoorDeg = 34f, LadderStowDeg = -95f, GunShutterSlideM = 0.07f, VeilDoorDropM = -0.08f, IfrProbeExtendM = 0.72f;

    /// <summary>Speed-scheduled nose wheel steering lock keeping turn lateral load under 0.35 g.</summary>
    public static float NoseSteerLock(float speedMs)
    {
        float v = Math.Max(Math.Abs(speedMs), 0.1f);
        return Clamp((float)(Math.Atan(0.35 * 9.81 * Wheelbase / (v * v)) * 180.0 / Math.PI), 1.5f, 50f);
    }

    // ---- weapon stations & standard loadouts ----

    public const int GunSet = 0, VentralAamSet = 1, VentralHeavySet = 2, SideBaySet = 3, InnerPylonSet = 4, OuterPylonSet = 5;
    public const float VentralBayZ = 1.75f, VentralHeavyX = 0.28f, VentralBayY = -0.44f, StoresBalanceZ = 0.15f;

    private static readonly string[] HeavyPylonMounts =
    {
        "AGM_heavy_single", "AGM_heavy_double", "AGM1_quad", "ARM1_single", "ARM2_single",
        "AShM2_single", "bomb_500_glide_single", "bomb_500_single", "bomb_250_glide_double",
        "bomb_penetrator1", "bomb_cluster1_single", "AAM4_double", "AAM4_single", "ECMPod1", "VG_DropTank_Heavy",
    };

    private static readonly string[] OuterPylonMounts =
    {
        "AAM4_single", "AAM4_double", "AAM2_single", "AAM3_single", "ARM1_single", "ARM2_single",
        "AGM1_double", "AGM_heavy_single", "bomb_250_glide_single", "bomb_250_glide_double",
        "bomb_500_glide_single", "ECMPod1",
    };

    public static readonly Cb43Domain.HardpointSetSpec[] Stations =
    {
        new(GunSet, "30 mm cannon", "GunPosition", Array.Empty<byte>(), new[] { "gun_27mm_internal", "gun_20mm_internal_500" }),
        new(VentralAamSet, "Ventral bay (4x AAM)", "Hardpoint_Ventral", new[] { (byte)VentralHeavySet },
            new[] { "AAM4_single", "AAM2_single_internal", "AAM3_single_internal", "AAM1_single" }),
        new(VentralHeavySet, "Ventral bay (strike)", "BayVentral_CassetteDatum", new[] { (byte)VentralAamSet },
            new[]
            {
                "bomb_500_glide_internalx1", "bomb_500_internal", "bomb_250_glide_internalx2",
                "bomb_glide1_quad_inernal", "bomb_cluster1_single_internal", "AShM2_internal_single",
                "AGM_heavy_internal", "ARM1_single", "nuclearBomb1_internal",
                "AAM4_double_internal_compact", "AAM2_double_internal",
            }),
        new(SideBaySet, "Side IR bays", "Hardpoint_Side", Array.Empty<byte>(),
            new[] { "AAM3_single_internal", "AAM1_single", "AAM2_single_internal" }),
        new(InnerPylonSet, "Inner pylons (Beast)", "Hardpoint_Ext_Fixed_In", Array.Empty<byte>(), HeavyPylonMounts),
        new(OuterPylonSet, "Outer pylons (Beast)", "Hardpoint_Ext_Fixed_Out", Array.Empty<byte>(), OuterPylonMounts),
    };

    internal readonly struct Preset
    {
        public readonly string Name;
        public readonly float Fuel;
        public readonly string[] Keys;
        public Preset(string name, float fuel, params string[] keys) { Name = name; Fuel = fuel; Keys = keys; }
    }

    public static readonly Preset[] Presets =
    {
        new("STEALTH CAP", 0.80f, "gun_27mm_internal", "AAM4_single", null, "AAM3_single_internal", null, null),
        new("DEEP STRIKE", 1.00f, "gun_27mm_internal", null, "bomb_500_glide_internalx1", "AAM3_single_internal", null, null),
        new("SEAD",        1.00f, "gun_27mm_internal", null, "ARM1_single", "AAM3_single_internal", null, null),
        new("BEAST MODE",  1.00f, "gun_27mm_internal", "AAM4_single", null, "AAM3_single_internal", "AGM_heavy_double", "bomb_250_glide_double"),
    };

    // ---- livery resolution ----

    public static int ResolveLiveryIndex(string faction, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return 1;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return 0;
        }
        if (!string.IsNullOrEmpty(faction) &&
            (faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
             faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0))
            return 1;
        return 0;
    }

    // ---- small maths ----

    internal static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    internal static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);
}
