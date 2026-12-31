using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal static class AlbatrossProfile
{
    public const string LightName = "FT-600 Albatross (600 kg)";
    public const string LightShort = "TANK 600";
    public const string HeavyName = "FT-1200 Albatross (1200 kg)";
    public const string HeavyShort = "TANK 1200";
    public const string CasingName = "Albatross Tank";
    public const string Description =
        "Supersonic jettisonable external fuel tank. Automatically transfers fuel into internal tanks at 35 kg/s as you burn it, " +
        "shedding weight live. Select and press Fire at any time to jettison the tank for combat.";

    public const float LightFuelKg = 600f;
    public const float LightEmptyKg = 65f;
    public const float HeavyFuelKg = 1200f;
    public const float HeavyEmptyKg = 110f;
    public const float TransferRateKgS = 35f;
    public const float JettisonLifetimeS = 25f;

    public static float ComputeTransferKg(float podFuelKg, float tankDeficitKg, float dtS)
    {
        if (podFuelKg <= 0f || tankDeficitKg <= 0f || dtS <= 0f) return 0f;
        return Mathf.Min(podFuelKg, Mathf.Min(tankDeficitKg, TransferRateKgS * dtS));
    }

    public static float RemainingTotalMassKg(float emptyKg, float fuelKg) =>
        Mathf.Max(0f, emptyKg) + Mathf.Max(0f, fuelKg);
}

/// <summary>
/// Numbers and pure rules of the OBS-12 Veil smoke pod: tube positions, where the smoke blooms behind the aircraft, cloud
/// size over time, and whether smoke blocks a line of sight.
/// </summary>
internal static class VeilProfile
{
    public const string Name = "OBS-12 Veil";
    public const string ShortName = "VEIL";
    public const string DisplayName = "VEIL SMOKE";
    public const string PodName = "OBS-12 Veil x8";
    public const string Description =
        "8-tube multispectral IR obscurant countermeasure pod. Select in Countermeasures to pop dense 180 m smoke screens " +
        "behind the aircraft that break IR, optical, and laser locks and conceal nearby assets.";

    public const int TubeCount = 8;
    public const float EmptyPodMassKg = 50f;
    public const float RoundMassKg = 10f;
    public const float LoadedPodMassKg = EmptyPodMassKg + TubeCount * RoundMassKg;
    public const float PodCost = 0.20f;
    // 180 m diameter multispectral smoke screen (90 m radius).
    public const float CloudRadiusM = 90f;
    public const float CloudDurationS = 40f;
    public const float DispenseIntervalS = 1.0f;
    public const float BloomRampS = 0.85f;
    public const float DissipateTailS = 7.0f;
    public const float HotDecoyDurationS = 2.5f;
    public const float HotDecoyIntensity = 2.4f;
    public const float MinAftOffsetM = 12f;
    public const float MaxAftOffsetM = 30f;
    public const float DownOffsetM = 2.5f;
    public const float MinGroundClearanceM = 8f;
    public const float WakeCarryFactor = 0.34f;
    public const float WakeDragRate = 1.55f;
    public const float WindDriftFactor = 0.65f;

    private static readonly float[] TubeZOffsets = { -0.435f, -0.145f, 0.145f, 0.435f };

    /// <summary>Pod-local muzzle origin for mortar tube index 0..7 (alternating port/starboard, aft to forward).</summary>
    public static Vector3 TubeLocalPosition(int index)
    {
        int clamped = ((index % TubeCount) + TubeCount) % TubeCount;
        float side = (clamped & 1) == 0 ? -1f : 1f;
        int pair = clamped >> 1;
        return new Vector3(side * 0.13f, -0.32f, TubeZOffsets[pair]);
    }

    /// <summary>Pod-local unit ejection vector (downward, aft, and slightly outward, matching Veil.py mortar tubes).</summary>
    public static Vector3 TubeLocalDirection(int index)
    {
        int clamped = ((index % TubeCount) + TubeCount) % TubeCount;
        float side = (clamped & 1) == 0 ? -1f : 1f;
        return new Vector3(side * 0.42f, -0.875f, -0.24f).normalized;
    }

    /// <summary>Computes world-space offset behind and slightly below the aircraft where the airburst IR smoke blooms.</summary>
    public static Vector3 ComputeBurstOffset(Vector3 aircraftForward, Vector3 aircraftVelocity)
    {
        float speed = aircraftVelocity.magnitude;
        Vector3 travelDir = speed > 15f
            ? aircraftVelocity / speed
            : (aircraftForward.sqrMagnitude > 1e-4f ? aircraftForward.normalized : Vector3.forward);
        float aft = Mathf.Clamp(MinAftOffsetM + speed * 0.09f, MinAftOffsetM, MaxAftOffsetM);
        return -travelDir * aft + Vector3.down * DownOffsetM;
    }

    /// <summary>Instantaneous obscuration radius: fast bloom to full radius, steady screen, then gentle tail fade.</summary>
    public static float EffectiveRadius(float ageS, float maxRadiusM = CloudRadiusM, float durationS = CloudDurationS)
    {
        if (maxRadiusM <= 0f || durationS <= 0f || ageS < 0f || ageS >= durationS) return 0f;
        float bloom = ageS < BloomRampS
            ? Mathf.Lerp(0.55f, 1f, Mathf.Clamp01(ageS / BloomRampS))
            : 1f;
        float remaining = durationS - ageS;
        float tail = remaining < DissipateTailS
            ? Mathf.Clamp01(remaining / DissipateTailS)
            : 1f;
        return maxRadiusM * bloom * tail;
    }

    public static bool SegmentIntersectsSphere(Vector3 start, Vector3 end, Vector3 center, float radius)
    {
        if (radius <= 0f) return false;
        float radiusSq = radius * radius;
        Vector3 toStart = start - center;
        if (toStart.sqrMagnitude <= radiusSq) return true;
        Vector3 toEnd = end - center;
        if (toEnd.sqrMagnitude <= radiusSq) return true;
        Vector3 seg = end - start;
        float segLenSq = seg.sqrMagnitude;
        if (segLenSq <= 1e-6f) return false;
        float t = Mathf.Clamp01(Vector3.Dot(center - start, seg) / segLenSq);
        Vector3 closest = start + seg * t;
        return (closest - center).sqrMagnitude <= radiusSq;
    }
}

internal static class TempestProfile
{
    public const string Name = "FAE-500 Tempest";
    public const string ShortName = "FAE-500";
    public const string Description =
        "Two-stage thermobaric fuel-air explosive bomb. Triggers at 18 m AGL to disperse a 90 m hydrocarbon aerosol cloud, " +
        "then ignites 0.6 s later in a massive overpressure blast that ignites multiple persistent ground fires.";

    public const float MassKg = 540f;
    public const float EmptyRackKg = 45f;
    public const float Stage1AglM = 18f;
    public const float AerosolRadiusM = 90f;
    public const float Stage2DelayS = 0.6f;
    public const float MinArmAgeS = 0.8f;
    public const float BlastYield = 2500f;
    public const float FireDamage = 420f;
    public const int IgnitionPointCount = 5;
    public const float IgnitionRingRadiusM = 36f;
    public const float LifetimeS = 180f;

    public static bool ShouldDisperse(float ageS, float radarAltM, float verticalVelMs) =>
        ageS >= MinArmAgeS && radarAltM <= Stage1AglM && verticalVelMs <= 5f;

    public static bool ShouldIgnite(float stage1ElapsedS) => stage1ElapsedS >= Stage2DelayS;

    public static Vector2 IgnitionPointOffset(int index, int count = IgnitionPointCount)
    {
        if (index <= 0 || count <= 1) return Vector2.zero;
        int ringCount = count - 1;
        float angle = ((index - 1) * (360f / ringCount)) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * IgnitionRingRadiusM;
    }
}

internal static class ViperProfile
{
    public const string Name = "TU-23 Viper";
    public const string ShortName = "VIPER 20";
    public const string Description =
        "Underwing 360° gimbal 20 mm auto-CIWS and off-axis gun turret pod. Automatically engages incoming missiles and close air/ground " +
        "threats inside 2.8 km, or tracks ±75° off-boresight targets manually when selected.";

    public const float MassKg = 260f;
    public const float Cost = 0.75f;
    public const float MaxRangeM = 2800f;
    public const float ManualOffAxisDeg = 75f;
    public const float TraverseRangeDeg = 360f;
    public const float MinElevationDeg = -85f;
    public const float MaxElevationDeg = 15f;
    public const int Ammo = 420;
    public const float FireRateRpm = 1200f;
    public const float FireIntervalS = 60f / FireRateRpm;
    public const float MuzzleVelocityMs = 1050f;
    // The game's own 20 mm round. A blast is kg of TNT and reaches twenty times its cube root: 2.5 blew up the aircraft that fired it.
    public const float PierceDamage = 400f;
    public const float BlastDamage = .015f;
    public const string ExcludedAircraft = "BS_Megaplane";

    public static bool IsCarrierAllowed(string aircraftJsonKey) =>
        !string.IsNullOrEmpty(aircraftJsonKey) && aircraftJsonKey != ExcludedAircraft;

    public static bool CanManualTrack(Vector3 forward, Vector3 toTarget, float rangeM = MaxRangeM)
    {
        if (toTarget.sqrMagnitude <= 1f || toTarget.sqrMagnitude > rangeM * rangeM) return false;
        return Vector3.Angle(forward, toTarget) <= ManualOffAxisDeg;
    }
}

internal static class SkywebProfile
{
    public const string Name = "AM-40 Skyweb";
    public const string ShortName = "SKYWEB";
    public const string PodName = "AM-40 Skyweb x8";
    public const string Description =
        "8-cell aerial proximity parachute-mine dispenser. Mines drift down at 6 m/s for 90-120 s with visible amber strobes, " +
        "arming after 4 s to trigger a directional 65 m fragmentation blast against hostile aircraft and missiles.";

    public const int CellCount = 8;
    public const float EmptyPodMassKg = 75f;
    public const float RoundMassKg = 15f;
    public const float LoadedPodMassKg = EmptyPodMassKg + CellCount * RoundMassKg;
    public const float RippleIntervalS = 0.35f;
    public const float SinkSpeedMs = 6f;
    public const float MinHangS = 90f;
    public const float MaxHangS = 120f;
    public const float ArmDelayS = 4f;
    public const float ProxRadiusM = 65f;
    public const float BlastYield = 18f;
    public const float PierceDamage = 300f;
    public const float StrobePeriodS = 1.2f;
    public const float StrobeDutyS = 0.18f;

    public static float HangLifetimeS(float seed01) => Mathf.Lerp(MinHangS, MaxHangS, Mathf.Clamp01(seed01));

    public static bool IsArmed(float ageS) => ageS >= ArmDelayS;

    public static bool ShouldTriggerProximity(float ageS, bool isHostile, bool isAirTarget, float distanceM) =>
        ageS >= ArmDelayS && isHostile && isAirTarget && distanceM >= 0f && distanceM <= ProxRadiusM;

    public static float StrobeIntensity(float timeS)
    {
        float phase = Mathf.Repeat(Mathf.Max(0f, timeS), StrobePeriodS);
        return phase <= StrobeDutyS ? 1f : 0.08f;
    }
}
