using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>
/// Numbers of the SC-70 Hailstorm flechette gun pod: muzzles, shells, rate of fire, spread, damage, self-destruct time and
/// pod weight, with a check against the game's hit-angle limit.
/// </summary>
internal static class HailstormProfile
{
    public const string Name = "SC-70 Hailstorm";
    public const string ShortName = "HAILSTORM";
    public const string Description =
        "70 mm revolving tungsten-flechette canister gunpod. Fires 12 high-velocity flechettes per shell at 120 RPM (24 shells) in a wide 5° pattern " +
        "that shreds drones, helicopters, missiles, and soft vehicles inside 800 m before self-destructing.";

    public const int MuzzleCount = VanguardMountMetadata.HailstormMuzzleCount;
    public const int ShellCount = VanguardMountMetadata.HailstormShellCount;
    public const float FireIntervalS = 0.50f;
    public const float FireRateRpm = 120f;
    public const float MuzzleVelocityMs = 680f;
    public const float BulletSpreadMs = 55f;
    public const float DragCoef = 1.85f;
    public const float SelfDestructS = 1.65f;
    public const float PierceDamage = 175f;
    public const float BlastDamage = 1.5f;
    public const float RecoilImpulse = 1200f;
    public const float EmptyMassKg = VanguardMountMetadata.HailstormEmptyMassKg;
    public const float LoadedMassKg = VanguardMountMetadata.HailstormLoadedMassKg;
    public static float ShellMassKg => VanguardMountMetadata.HailstormShellMassKg;
    public const float HitValidatorMaxAngleDeg = 10f;
    public const float RemoteSingleFireThresholdS = 0.20f;

    public static float CostPerMuzzle => VanguardMountMetadata.HailstormShellCostPerMuzzle;

    public static float HalfSpreadDeg => Mathf.Atan2(BulletSpreadMs, MuzzleVelocityMs) * Mathf.Rad2Deg;

    public static bool WithinHitValidatorTolerance => HalfSpreadDeg < HitValidatorMaxAngleDeg;

    public static bool UsesNativeSingleRemoteFire => FireIntervalS > RemoteSingleFireThresholdS;

    public static float RemainingAmmoMassKg(int remainingShells) =>
        Mathf.Clamp(remainingShells, 0, ShellCount) * ShellMassKg;

    public static float EstimateRangeM(float elapsedS)
    {
        float t = Mathf.Clamp(elapsedS, 0f, SelfDestructS);
        // Smooth ballistic deceleration matching high-drag tungsten flechettes (~750-850 m at 1.65 s).
        const float k = DragCoef * 0.00055f;
        return Mathf.Log(1f + k * MuzzleVelocityMs * t) / k;
    }

    public static Vector3 MuzzleRingOffset(int index, float radiusM = 0.032f)
    {
        int i = ((index % MuzzleCount) + MuzzleCount) % MuzzleCount;
        if (i < 4)
        {
            float innerAngle = (i * 90f + 45f) * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(innerAngle) * (radiusM * 0.45f), Mathf.Sin(innerAngle) * (radiusM * 0.45f), 0f);
        }
        float outerAngle = ((i - 4) * 45f) * Mathf.Deg2Rad;
        return new Vector3(Mathf.Cos(outerAngle) * radiusM, Mathf.Sin(outerAngle) * radiusM, 0f);
    }
}

internal static class WaspProfile
{
    public const string Name = "MGR-40 Wasp";
    public const string ShortName = "WASP";
    public const string PodName = "MGR-40 Wasp x16";
    public const string Description =
        "16-tube 40 mm laser/optical smart micro-rocket launcher. Ripples surgical precision micro-missiles out to 6.5 km optically " +
        "(or 9.0 km through smoke and flares onto any laser-designated target) with an air proximity fuse for drones and helicopters.";

    public const int TubeCount = 16;
    public const float RoundMassKg = 3.8f;
    public const float EmptyPodMassKg = 65f;
    public const float LoadedPodMassKg = EmptyPodMassKg + TubeCount * RoundMassKg;
    public const float BlastYield = 0.65f;
    public const float PierceDamage = 135f;
    public const float RippleIntervalS = 0.12f;

    public const float OpticalFovDeg = 35f;
    public const float GLimit = 28f;
    public const float MaxTurnRateDegS = 45f;
    public const float MaxTargetSpeedMs = 140f;
    public const float MinRangeM = 250f;
    public const float OpticalMaxRangeM = 6500f;
    public const float LaserMaxRangeM = 9000f;
    public const float AirProxyRadiusM = 8.5f;
    public const float ThrustN = 2800f;
    public const float BurnTimeS = 2.8f;
    public const float FuelMassKg = 1.25f;
    public const float LifetimeS = 28f;

    public static float EffectiveMaxRangeM(bool targetLased) => targetLased ? LaserMaxRangeM : OpticalMaxRangeM;

    public static bool IgnoresSmokeAndFlares(bool targetLased) => targetLased;

    public static bool CanTrack(float rangeM, float offBoresightDeg, float targetSpeedMs, bool targetLased, bool obscuredBySmoke)
    {
        if (rangeM < 0f || rangeM > EffectiveMaxRangeM(targetLased)) return false;
        if (offBoresightDeg > OpticalFovDeg) return false;
        if (targetSpeedMs > MaxTargetSpeedMs) return false;
        if (obscuredBySmoke && !IgnoresSmokeAndFlares(targetLased)) return false;
        return true;
    }

    public static Vector2 HoneycombTubeOffset(int index, float pitchM = 0.068f)
    {
        // 16-cell compact hexagonal honeycomb rows: 3, 4, 5, 4 (sum = 16).
        int i = Mathf.Clamp(index, 0, TubeCount - 1);
        float rowPitch = pitchM * 0.8660254f;
        if (i < 3) return new Vector2((i - 1f) * pitchM, 1.5f * rowPitch);
        if (i < 7) return new Vector2((i - 4.5f) * pitchM, 0.5f * rowPitch);
        if (i < 12) return new Vector2((i - 9f) * pitchM, -0.5f * rowPitch);
        return new Vector2((i - 13.5f) * pitchM, -1.5f * rowPitch);
    }
}

internal static class HornetProfile
{
    public const string Name = "FFAR-40 Hornet";
    public const string ShortName = "HORNET";
    public const string PodName = "FFAR-40 Hornet x32";
    public const string Description =
        "32-tube cylindrical unguided 40 mm saturation rocket drum. Unloads a dense 1.8° area-denial barrage in under 1.5 seconds " +
        "out to 3.5 km to blanket convoys, artillery batteries, and soft positions.";

    public const int TubeCount = 32;
    public const float RoundMassKg = 2.6f;
    public const float EmptyPodMassKg = 60f;
    public const float LoadedPodMassKg = EmptyPodMassKg + TubeCount * RoundMassKg;
    public const float BlastYield = 0.8f;
    public const float PierceDamage = 95f;
    public const float RippleIntervalS = 0.045f;
    public const float DispersionConeDeg = 1.8f;
    public const float MaxSpeedMs = 560f;
    public const float BurnTimeS = 1.4f;
    public const float ThrustN = 1850f;
    public const float FuelMassKg = 0.85f;
    public const float MaxRangeM = 3500f;
    public const float LifetimeS = 14f;

    public static float FullSalvoDurationS => TubeCount * RippleIntervalS;

    public static Vector2 DrumTubeOffset(int index, float outerRadiusM = 0.155f)
    {
        // 1 + 6 + 11 + 14 = 32 concentric drum rings.
        int i = Mathf.Clamp(index, 0, TubeCount - 1);
        if (i == 0) return Vector2.zero;
        if (i <= 6)
        {
            float a = (i - 1) * (360f / 6f) * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (outerRadiusM * 0.34f);
        }
        if (i <= 17)
        {
            float a = (i - 7) * (360f / 11f) * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (outerRadiusM * 0.67f);
        }
        float outer = (i - 18) * (360f / 14f) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(outer), Mathf.Sin(outer)) * outerRadiusM;
    }

    public static Vector3 ApplyDispersion(Vector3 forward, Vector3 right, Vector3 up, float xUnit, float yUnit)
    {
        Vector2 disk = new Vector2(xUnit, yUnit);
        if (disk.sqrMagnitude > 1f) disk.Normalize();
        float maxTan = Mathf.Tan(DispersionConeDeg * Mathf.Deg2Rad);
        Vector3 dir = forward.normalized + right.normalized * (disk.x * maxTan) + up.normalized * (disk.y * maxTan);
        return dir.sqrMagnitude > 1e-6f ? dir.normalized : forward.normalized;
    }
}

internal static class CrockettProfile
{
    public const string Name = "M-54 Crockett";
    public const string ShortName = "M-54";
    public const string SingleName = "M-54 Crockett";
    public const string DoubleName = "M-54 Crockett x2";
    public const string Description =
        "Ultra-compact 55 kg tactical mini-nuke missile (0.05 kt W54-class). Optical rocket guidance out to 5.5 km with a 40 m airburst " +
        "producing a 479 m shockwave and localized tactical blast without strategic fallout.";

    public const float MassKg = 55f;
    public const float EmptySingleKg = 18f;
    public const float EmptyDoubleKg = 34f;
    public const float BlastYieldKgTnt = 50000f;
    public const float ReferenceYieldKgTnt = 1000000f;
    public const float ShockwaveRadiusM = 479f;
    public const float AirburstHeightM = 40f;
    public const float MinArmAgeS = 1.5f;
    public const float MinRangeM = 600f;
    public const float MaxRangeM = 5500f;
    public const float MaxSpeedMs = 450f;

    public const bool IsMissile = true;
    public const bool IsBomb = false;
    public const bool IsNuclear = true;
    public const bool IsStrategic = false;

    public static float CloudScale => Mathf.Pow(BlastYieldKgTnt / ReferenceYieldKgTnt, 1f / 3f);

    public static bool ShouldAirburst(float ageS, float radarAltM, float verticalVelMs, float horizontalTargetDistM, bool hasTarget)
    {
        if (ageS < MinArmAgeS || radarAltM <= 1f || radarAltM > AirburstHeightM) return false;
        return (hasTarget && horizontalTargetDistM <= 75f) || verticalVelMs <= -6f;
    }
}

internal static class TectonProfile
{
    public const string Name = "GBU-88 Tecton";
    public const string ShortName = "GBU-88";
    public const string Description =
        "Rocket-assisted tandem deep-earth bunker buster. Glides up to 18 km before igniting a 45 kN terminal dive booster at 1.2 km slant range, " +
        "burrowing 14 m through concrete and soil for a 1.6 s delayed seismic blast that collapses hardened aircraft shelters and bunkers.";

    public const float MassKg = 950f;
    public const float EmptyRackKg = 60f;
    public const float MinRangeM = 2000f;
    public const float MaxRangeM = 18000f;
    public const float BoosterTriggerSlantM = 1200f;
    public const float BoosterMinAgeS = 0.8f;
    public const float BoosterThrustN = 45000f;
    public const float BoosterBurnS = 2.5f;
    public const float ImpactMach = 2.2f;
    public const float PierceDamage = 4500f;
    public const float BurrowDepthM = 14f;
    public const float FuseDelayS = 1.6f;
    public const float BlastYield = 1400f;
    public const float AttenuationRadiusM = 28f;
    public const float BlastArmorFactor = 0.15f;
    public const float AttenuationWindowS = 0.20f;
    public const float LifetimeS = 240f;

    public static bool ShouldIgniteBooster(float slantRangeM, float ageS, bool alreadyLit) =>
        !alreadyLit && ageS >= BoosterMinAgeS && slantRangeM <= BoosterTriggerSlantM;

    public static float AttenuatedBlastArmor(float originalArmor, float distanceM, bool windowActive) =>
        windowActive && distanceM <= AttenuationRadiusM ? originalArmor * BlastArmorFactor : originalArmor;

    public static float BurrowProgress(float buriedElapsedS) =>
        FuseDelayS > 0f ? Mathf.Clamp01(buriedElapsedS / FuseDelayS) : 1f;

    public static bool ReadyToDetonate(float buriedElapsedS) => buriedElapsedS >= FuseDelayS;
}
