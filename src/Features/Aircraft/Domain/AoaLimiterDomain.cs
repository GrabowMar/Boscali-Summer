using System;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Airframes.Domain;

// Pure-C# flight-control input snapshot for one FixedUpdate step of the AOA Limiter & FCS Paddle Override.
// Sign convention matches Nuclear Option's ControlsFilter.FlyByWire and AoADisplay:
//   AlphaDeg > 0        : nose above flight path (positive/nose-up AoA)
//   PitchInput < 0      : pilot pulling stick aft (nose-up pitch demand)
//   PitchAngularVel < 0 : aircraft pitching nose-up (localAngularVelocity.x)
internal struct AoaFlightInput
{
    public float AlphaDeg;
    public float BetaDeg;
    public float SpeedMps;
    public float AirDensityKgM3;
    public float CornerSpeedMps;
    public float StockAlphaLimiterDeg;
    public float PitchInput;
    public float PitchAngularVelRadS;
    public bool Airborne;
    public bool OverrideRequested;
    public float RecoveryTimer;
    public float Dt;
}

internal struct AoaControlSolution
{
    public float LimiterDeg;
    public float OverrideCeilingDeg;
    public float EffectiveAlphaLimiterDeg;
    public float EffectiveAlphaLimiterStrength;
    public float PitchAuthorityMultiplier;
    public float OverrideLimitFloor;
    public bool OverrideActive;
    public bool Recovering;
    public bool InPostStall;
    public float DynamicPressurePa;
    public float QRatio;
    public float ShapedPitchInput;
    public float InducedDragDecelMps2;
    public float EnergyBleed01;
    public float Buffet01;
    public float TvcGainMultiplier;
    public float VaporSurge01;
    public float VaporFrequencyMultiplier;
    public float NextRecoveryTimer;
    public float Recovery01;
}

// Realistic modern fighter AoA Limiter & FCS Paddle Override aerodynamics (F/A-18 / F-16 FLCS / Su-27 ASC style).
// Zero Unity or game dependencies so every aerodynamic law runs deterministically in offline unit tests.
internal static class AoaLimiterDomain
{
    public const float DefaultStockAlphaLimiterDeg = 25f;
    public const float DefaultCornerSpeedMps = 170f;
    public const float CarefreeMultiplier = 1.24f;
    public const float MinCarefreeLimiterDeg = 22f;
    public const float MaxCarefreeLimiterDeg = 35f;
    public const float CarefreeLimiterStrength = 0.10f;
    public const float OverrideLimiterStrength = 0.08f;
    public const float CarefreePitchAuthority = 1.15f;
    public const float OverridePitchAuthority = 1.30f;

    public const float AlphaCritDeg = 22f;
    public const float OverrideCeilingDeg = 75f;
    public const float OverrideSoftWallMaxDeg = 85f;

    public const float HighQStartRatio = 1.45f;
    public const float HighQFullClampRatio = 2.10f;
    public const float HighQMaxLimitFloor = 0.85f;

    public const float SeaLevelDensity = 1.225f;
    public const float QRefPa = 17700f; // 0.5 * 1.225 * 170^2
    public const float InducedDragPeakCoeff = 26f;
    public const float MaxInducedDragDecelMps2 = 32f;
    public const float MinDragAirspeedMps = 25f;

    public const float MinBuffetAirspeedMps = 40f;
    public const float BuffetOnsetDeg = 16f;
    public const float BuffetPeakStartDeg = 26f;
    public const float BuffetPeakEndDeg = 42f;
    public const float BuffetTaperEndDeg = 70f;
    public const float BuffetDeepFloor = 0.65f;
    public const float BuffetQScalePa = 12000f;

    public const float TvcStartAlphaDeg = 20f;
    public const float TvcFullAlphaDeg = 40f;
    public const float TvcMaxGainMultiplier = 1.35f;
    public const float TvcMaxAirspeedMultiplier = 1.15f;

    public const float VaporStartAlphaDeg = 18f;
    public const float VaporAlphaSpanDeg = 27f;
    public const float VaporStartSpeedMps = 55f;
    public const float VaporSpeedSpanMps = 110f;
    public const float VaporMaxFrequencyMultiplier = 2.20f;

    public const float RecoveryDurationSeconds = 0.90f;
    public const float RecoveryClearMarginDeg = 2f;

    private const float Deg2Rad = (float)(Math.PI / 180.0);
    private const float Rad2Deg = (float)(180.0 / Math.PI);
    private static readonly float Sin53Sq = (float)(Math.Sin((OverrideCeilingDeg - AlphaCritDeg) * Deg2Rad)
        * Math.Sin((OverrideCeilingDeg - AlphaCritDeg) * Deg2Rad));

    public static float CarefreeLimiterDeg(float stockAlphaLimiterDeg)
    {
        float stock = Finite(stockAlphaLimiterDeg) && stockAlphaLimiterDeg > 0f
            ? stockAlphaLimiterDeg
            : DefaultStockAlphaLimiterDeg;
        return Clamp(stock * CarefreeMultiplier, MinCarefreeLimiterDeg, MaxCarefreeLimiterDeg);
    }

    // Signed alpha matching AoADisplay: positive = nose above flight path, negative = nose below.
    public static float SignedAlphaDeg(float bodyVelY, float bodyVelZ)
    {
        if (!Finite(bodyVelY) || !Finite(bodyVelZ)) return 0f;
        float speedSq = bodyVelY * bodyVelY + bodyVelZ * bodyVelZ;
        if (speedSq < 4f) return 0f;
        return -(float)Math.Atan2(bodyVelY, bodyVelZ) * Rad2Deg;
    }

    public static float SignedBetaDeg(float bodyVelX, float bodyVelY, float bodyVelZ)
    {
        if (!Finite(bodyVelX) || !Finite(bodyVelY) || !Finite(bodyVelZ)) return 0f;
        float speedSq = bodyVelX * bodyVelX + bodyVelY * bodyVelY + bodyVelZ * bodyVelZ;
        if (speedSq < 4f) return 0f;
        float axial = (float)Math.Sqrt(bodyVelY * bodyVelY + bodyVelZ * bodyVelZ);
        return (float)Math.Atan2(bodyVelX, axial) * Rad2Deg;
    }

    public static float NormalizedAlpha(float alphaDeg, float limiterDeg)
    {
        float denom = Finite(limiterDeg) && limiterDeg > 1f ? limiterDeg : DefaultStockAlphaLimiterDeg;
        return Finite(alphaDeg) ? Math.Abs(alphaDeg) / denom : 0f;
    }

    public static float DynamicPressure(float airDensityKgM3, float speedMps)
    {
        if (!Finite(airDensityKgM3) || !Finite(speedMps)) return 0f;
        float rho = Math.Max(0f, airDensityKgM3);
        float v = Math.Max(0f, speedMps);
        return 0.5f * rho * v * v;
    }

    public static float DynamicPressureRatio(float airDensityKgM3, float speedMps, float cornerSpeedMps)
    {
        float c = Finite(cornerSpeedMps) && cornerSpeedMps > 1f ? cornerSpeedMps : DefaultCornerSpeedMps;
        float q = DynamicPressure(airDensityKgM3, speedMps);
        float qCorner = 0.5f * SeaLevelDensity * c * c;
        return qCorner > 0f ? q / qCorner : 0f;
    }

    // Induced + flow-separation drag deceleration (m/s^2) opposing velocity above critical alpha.
    public static float InducedDragDecel(float absAlphaDeg, float speedMps, float dynamicPressurePa,
        bool airborne, out float energyBleed01)
    {
        energyBleed01 = 0f;
        if (!airborne || !Finite(absAlphaDeg) || !Finite(speedMps) || !Finite(dynamicPressurePa)) return 0f;
        if (speedMps <= MinDragAirspeedMps || absAlphaDeg <= AlphaCritDeg) return 0f;

        float excessDeg = Clamp(absAlphaDeg - AlphaCritDeg, 0f, 90f);
        float s = (float)Math.Sin(excessDeg * Deg2Rad);
        float sin2 = s * s;
        energyBleed01 = Clamp01(sin2 / Sin53Sq);

        float speedRamp = SmoothStep(MinDragAirspeedMps, MinDragAirspeedMps + 15f, speedMps);
        float qNorm = Math.Max(0f, dynamicPressurePa) / QRefPa;
        float decel = InducedDragPeakCoeff * qNorm * sin2 * speedRamp;
        return Math.Min(MaxInducedDragDecelMps2, decel);
    }

    // Trans-stall aerodynamic buffet intensity [0..1]: ramps 16->26 deg, peaks 26->42 deg, tapers to 0.65 at 70 deg.
    public static float BuffetIntensity(float absAlphaDeg, float speedMps, float dynamicPressurePa, bool airborne)
    {
        if (!airborne || !Finite(absAlphaDeg) || !Finite(speedMps) || !Finite(dynamicPressurePa)) return 0f;
        if (speedMps < MinBuffetAirspeedMps || absAlphaDeg <= BuffetOnsetDeg) return 0f;

        float band;
        if (absAlphaDeg < BuffetPeakStartDeg)
            band = InverseLerp(BuffetOnsetDeg, BuffetPeakStartDeg, absAlphaDeg);
        else if (absAlphaDeg <= BuffetPeakEndDeg)
            band = 1f;
        else if (absAlphaDeg < BuffetTaperEndDeg)
            band = Lerp(1f, BuffetDeepFloor, InverseLerp(BuffetPeakEndDeg, BuffetTaperEndDeg, absAlphaDeg));
        else
            band = BuffetDeepFloor;

        float speedFade = SmoothStep(MinBuffetAirspeedMps, MinBuffetAirspeedMps + 15f, speedMps);
        float qScale = Clamp01(Math.Max(0f, dynamicPressurePa) / BuffetQScalePa);
        return Clamp01(band * qScale * speedFade);
    }

    public static float TvcGainFactor(float absAlphaDeg, bool airborne)
    {
        if (!airborne || !Finite(absAlphaDeg)) return 1f;
        return Lerp(1f, TvcMaxGainMultiplier, InverseLerp(TvcStartAlphaDeg, TvcFullAlphaDeg, absAlphaDeg));
    }

    public static float VaporSurge(float absAlphaDeg, float speedMps, float airDensityKgM3, bool airborne)
    {
        if (!airborne || !Finite(absAlphaDeg) || !Finite(speedMps) || !Finite(airDensityKgM3)) return 0f;
        float a = Clamp01((absAlphaDeg - VaporStartAlphaDeg) / VaporAlphaSpanDeg);
        float v = Clamp01((speedMps - VaporStartSpeedMps) / VaporSpeedSpanMps);
        float rho = Clamp01(Math.Max(0f, airDensityKgM3) / SeaLevelDensity);
        return a * v * rho;
    }

    public static float VaporFrequencyFactor(float vaporSurge01) =>
        Lerp(1f, VaporMaxFrequencyMultiplier, Clamp01(vaporSurge01));

    public static float StepRecoveryTimer(float currentTimer, bool overrideActive, bool wasOverrideActive,
        float absAlphaDeg, float limiterDeg, bool airborne, float dt)
    {
        if (!airborne || overrideActive) return 0f;
        float clearThreshold = Math.Max(0f, limiterDeg - RecoveryClearMarginDeg);
        if (wasOverrideActive && Finite(absAlphaDeg) && absAlphaDeg > clearThreshold)
            return RecoveryDurationSeconds;

        float timer = Finite(currentTimer) ? Math.Max(0f, currentTimer) : 0f;
        if (timer <= 0f) return 0f;
        if (!Finite(absAlphaDeg) || absAlphaDeg <= clearThreshold) return 0f;

        float step = Finite(dt) ? Math.Max(0f, dt) : 0f;
        return Math.Max(0f, timer - step);
    }

    public static AoaControlSolution Evaluate(in AoaFlightInput input, bool wasOverrideActive)
    {
        float alphaDeg = Finite(input.AlphaDeg) ? input.AlphaDeg : 0f;
        float absAlpha = Math.Abs(alphaDeg);
        float speed = Finite(input.SpeedMps) ? Math.Max(0f, input.SpeedMps) : 0f;
        float rho = Finite(input.AirDensityKgM3) ? Math.Max(0f, input.AirDensityKgM3) : SeaLevelDensity;
        float pitchIn = Finite(input.PitchInput) ? Clamp(input.PitchInput, -1f, 1f) : 0f;
        float pitchVel = Finite(input.PitchAngularVelRadS) ? input.PitchAngularVelRadS : 0f;

        float limiterDeg = CarefreeLimiterDeg(input.StockAlphaLimiterDeg);
        bool overrideActive = input.Airborne && input.OverrideRequested;
        float nextRecovery = StepRecoveryTimer(input.RecoveryTimer, overrideActive, wasOverrideActive,
            absAlpha, limiterDeg, input.Airborne, input.Dt);
        bool recovering = !overrideActive && nextRecovery > 0f;
        float recovery01 = recovering ? Clamp01(nextRecovery / RecoveryDurationSeconds) : 0f;

        float q = DynamicPressure(rho, speed);
        float qRatio = DynamicPressureRatio(rho, speed, input.CornerSpeedMps);
        float dragDecel = InducedDragDecel(absAlpha, speed, q, input.Airborne, out float bleed01);
        float buffet = BuffetIntensity(absAlpha, speed, q, input.Airborne);
        float tvcGain = TvcGainFactor(absAlpha, input.Airborne);
        float vaporSurge = VaporSurge(absAlpha, speed, rho, input.Airborne);

        float shapedPitch = pitchIn;
        float effectiveLimiter = limiterDeg;
        float effectiveStrength = CarefreeLimiterStrength;
        float pitchAuthority = CarefreePitchAuthority;
        float overrideFloor = 1f;

        // Direction in ControlInputs.pitch that pulls alpha further from zero:
        // alphaDeg > 0 (nose up) => pull further is pitch < 0 (pullSign = -1), restore is +1.
        float alphaSign = alphaDeg >= 0f ? 1f : -1f;
        float pullSign = -alphaSign;

        if (overrideActive)
        {
            float highQ = SmoothStep(HighQStartRatio, HighQFullClampRatio, qRatio);
            overrideFloor = HighQMaxLimitFloor * highQ;
            pitchAuthority = Lerp(OverridePitchAuthority, CarefreePitchAuthority, highQ);
            effectiveLimiter = OverrideCeilingDeg;
            effectiveStrength = OverrideLimiterStrength;

            // Soft post-stall boundary above 75 deg so Cobra/J-turn maneuvers do not tumble past 85 deg.
            if (absAlpha > OverrideCeilingDeg)
            {
                float wall01 = Clamp01((absAlpha - OverrideCeilingDeg) / (OverrideSoftWallMaxDeg - OverrideCeilingDeg));
                if (shapedPitch * pullSign > 0f)
                    shapedPitch *= 1f - wall01;
                shapedPitch += alphaSign * (0.35f * wall01);
            }
        }
        else if (recovering)
        {
            float excess01 = Clamp01((absAlpha - limiterDeg) / 25f);
            if (absAlpha > limiterDeg && shapedPitch * pullSign > 0f)
                shapedPitch *= 1f - 0.85f * recovery01;

            // Gentle nose-down restoring bias plus angular-rate damping against pitching deeper into stall.
            shapedPitch += alphaSign * (0.45f * excess01 * (0.35f + 0.65f * recovery01));
            if (pitchVel * pullSign > 0f)
                shapedPitch += alphaSign * Clamp(Math.Abs(pitchVel) * 0.25f, 0f, 0.30f) * recovery01;
        }
        else if (input.Airborne && absAlpha > limiterDeg)
        {
            // Carefree AoA wall across all dynamic pressures (vanilla alphaLimiter skips qRatio >= 1).
            float over01 = Clamp01((absAlpha - limiterDeg) / 8f);
            if (shapedPitch * pullSign > 0f)
                shapedPitch *= 1f - 0.85f * over01;
        }

        return new AoaControlSolution
        {
            LimiterDeg = limiterDeg,
            OverrideCeilingDeg = OverrideCeilingDeg,
            EffectiveAlphaLimiterDeg = effectiveLimiter,
            EffectiveAlphaLimiterStrength = effectiveStrength,
            PitchAuthorityMultiplier = pitchAuthority,
            OverrideLimitFloor = overrideFloor,
            OverrideActive = overrideActive,
            Recovering = recovering,
            InPostStall = input.Airborne && absAlpha > AlphaCritDeg,
            DynamicPressurePa = q,
            QRatio = qRatio,
            ShapedPitchInput = Clamp(shapedPitch, -1f, 1f),
            InducedDragDecelMps2 = dragDecel,
            EnergyBleed01 = bleed01,
            Buffet01 = buffet,
            TvcGainMultiplier = tvcGain,
            VaporSurge01 = vaporSurge,
            VaporFrequencyMultiplier = VaporFrequencyFactor(vaporSurge),
            NextRecoveryTimer = nextRecovery,
            Recovery01 = recovery01,
        };
    }

    public static AoaTelemetry BuildTelemetry(bool fitted, bool active, bool overrideLatched,
        in AoaFlightInput input, in AoaControlSolution sol) =>
        new AoaTelemetry
        {
            Fitted = fitted,
            Active = active,
            Airborne = input.Airborne,
            OverrideEngaged = active && sol.OverrideActive,
            OverrideLatched = active && overrideLatched,
            InPostStall = active && sol.InPostStall,
            Recovering = active && sol.Recovering,
            AlphaDeg = Finite(input.AlphaDeg) ? input.AlphaDeg : 0f,
            BetaDeg = Finite(input.BetaDeg) ? input.BetaDeg : 0f,
            LimiterDeg = sol.LimiterDeg > 0f ? sol.LimiterDeg : CarefreeLimiterDeg(input.StockAlphaLimiterDeg),
            AlphaCritDeg = AlphaCritDeg,
            OverrideCeilingDeg = OverrideCeilingDeg,
            Buffet01 = active ? sol.Buffet01 : 0f,
            EnergyBleed01 = active ? sol.EnergyBleed01 : 0f,
            SpeedMps = Finite(input.SpeedMps) ? Math.Max(0f, input.SpeedMps) : 0f,
            DynamicPressurePa = sol.DynamicPressurePa,
            Recovery01 = active ? sol.Recovery01 : 0f,
        };

    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    private static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

    private static float InverseLerp(float a, float b, float value)
    {
        if (Math.Abs(b - a) < 1e-6f) return value >= b ? 1f : 0f;
        return Clamp01((value - a) / (b - a));
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = InverseLerp(edge0, edge1, x);
        return t * t * (3f - 2f * t);
    }
}
