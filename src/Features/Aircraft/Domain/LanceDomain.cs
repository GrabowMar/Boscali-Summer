using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum LanceTier : byte { Snap, Punch, Through, Full }

/// <summary>
/// Charge rules of the RG-12 Lance railgun: how holding the trigger becomes shot power, penetration, recoil and recharge
/// time, and the most charge the host accepts from a client.
/// </summary>
internal static class LanceCapacitor
{
    public const float FullChargeSeconds = 2.5f;

    public const float ReleaseGap = 0.15f;
    public const float MuzzleVelocity = 3000f;

    public const float AssetPierce = 3007f;
    public const float AssetBlast = 0.6f;

    public const float ThroughMinPower = 0.78f;
    public const float AiReleaseCharge = 0.85f;
    public const float CyclingSeconds = 0.25f;

    public const float ServerSlack = 0.35f;

    public const float UnmatchedPower = 0.05f;
    public const float PendingTtl = 4f;

    public static float Charge(float holdSeconds) => Mathf.Clamp01(holdSeconds / FullChargeSeconds);

    public static float Power01(float charge01)
    {
        float c = Mathf.Clamp01(charge01);
        return c * c * (3f - 2f * c);
    }

    public static LanceTier TierOf(float charge01) =>
        charge01 < 0.25f ? LanceTier.Snap : charge01 < 0.70f ? LanceTier.Punch : charge01 < 0.995f ? LanceTier.Through : LanceTier.Full;

    public static float Pierce(float power01) => 180f + 2827f * power01;
    public static float Blast(float power01) => 0.05f + 0.55f * power01 * power01;
    public static float Tracer(float power01) => 0.6f + 0.5f * power01;

    public static float RechargeSeconds(float power01) => 1f + 2.5f * power01;

    public static float ServerChargeBound(float secondsSinceReady) => Charge(secondsSinceReady + ServerSlack);

    public static void Kick(float power01, out float backSpeed, out float noseUp)
    {
        backSpeed = 0.10f + 0.55f * power01;
        noseUp = 0.04f + 0.22f * power01;
    }

    public static void Shake(float power01, out float low, out float high)
    {
        low = 0.25f + 0.9f * power01;
        high = 0.40f + 1.4f * power01;
    }

    public static bool IsSignature(float pierce, float muzzleVelocity, float blast) =>
        Math.Abs(pierce - AssetPierce) < 0.01f && Math.Abs(muzzleVelocity - MuzzleVelocity) < 0.01f && Math.Abs(blast - AssetBlast) < 0.001f;
}

internal static class LanceDraw
{
    public const float MaxSag = 0.30f, ChargeOnset = 0.20f, TailDraw = 0.45f, AiScale = 0.5f;
    public const float SpeedLo = 70f, SpeedHi = 130f, LowAgl = 80f;

    public static float ChargeDraw(float charge01) => Scalar.SmoothStep(ChargeOnset, 1f, charge01);

    public static float RechargeDraw(float lastPower01, float elapsed01) => TailDraw * lastPower01 * (1f - Mathf.Clamp01(elapsed01));

    public static float EnergyGate(float speedMps, float aglMeters) =>
        Mathf.Clamp01((speedMps - SpeedLo) / (SpeedHi - SpeedLo)) * (aglMeters < LowAgl ? 0.5f : 1f);

    public static float Sag(float draw01, float gate01, bool ai) => MaxSag * draw01 * gate01 * (ai ? AiScale : 1f);

    public static float JetLossNewtons(float dryThrustN, float sag) => sag * dryThrustN;

    public static float TurbineThrottleFactor(float sag) => 1f - sag;

    public static float FlickerLevel(float charge01) => Scalar.SmoothStep(0.35f, 1f, charge01);
}

internal enum HeatBand : byte { Cool, Warm, Hot, Derated, Fault }

internal static class LanceHeat
{
    public const float WarmAt = 0.30f, HotAt = 0.60f, DerateStart = 0.75f, DerateEnd = 1.10f;
    public const float DerateFloor = 0.35f, FaultPower = 0.15f, FaultLockout = 3.0f;

    public static float ShotHeat(float effectivePower01) => 0.06f + 0.49f * effectivePower01 * effectivePower01;

    public static float Cool(float tasMps) => 0.018f + 0.022f * Mathf.Clamp01(tasMps / 300f);

    public static float Step(float heat, float tasMps, float dt) => Mathf.Max(0f, heat - Cool(tasMps) * dt);

    public static float Derate(float heatBeforeShot)
    {
        if (heatBeforeShot < DerateStart) return 1f;
        if (heatBeforeShot >= DerateEnd) return FaultPower;
        return 1f - (1f - DerateFloor) * (heatBeforeShot - DerateStart) / (DerateEnd - DerateStart);
    }

    public static bool IsFault(float heat) => heat >= DerateEnd;

    public static HeatBand BandOf(float heat) =>
        heat < WarmAt ? HeatBand.Cool : heat < HotAt ? HeatBand.Warm : heat < DerateStart ? HeatBand.Hot : heat < DerateEnd ? HeatBand.Derated : HeatBand.Fault;
}

internal enum LanceClaim : byte { Matched, Duplicate, Unmatched }

internal sealed class LancePending
{
    private sealed class Entry
    {
        public float Power, At, UsedAt;
        public bool Used;
    }

    public const int Capacity = 8;

    public const float DuplicateWindow = 0.5f;

    public const float StaleSeconds = 1.5f;

    private readonly List<Entry> entries = new List<Entry>(Capacity);

    public void Add(float power, float now)
    {
        entries.Add(new Entry { Power = power, At = now });
        if (entries.Count > Capacity) entries.RemoveAt(0);
    }

    public LanceClaim Claim(float now, out float power)
    {
        Entry open = null, recent = null;
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            Entry entry = entries[i];
            if (now - entry.At > LanceCapacitor.PendingTtl) break;
            if (!entry.Used) open ??= entry;
            else if (recent == null && now - entry.UsedAt < DuplicateWindow) recent = entry;
        }
        power = LanceCapacitor.UnmatchedPower;
        bool stale = open != null && recent != null && open.At < recent.At - 0.01f && now - open.At >= StaleSeconds;
        if (open != null && !stale)
        {
            open.Used = true;
            open.UsedAt = now;
            power = open.Power;
            return LanceClaim.Matched;
        }
        return recent != null ? LanceClaim.Duplicate : LanceClaim.Unmatched;
    }
}

internal static class LancePose
{
    public const int Strips = 7;
    public const float TravelMin = 0.10f, TravelMax = 0.25f, PeakSeconds = 0.07f, DecaySeconds = 0.35f;
    public const float PulseHz = 6f;

    public static float BarrelTravel(float power01) => TravelMin + (TravelMax - TravelMin) * Mathf.Clamp01(power01);

    public static float BarrelOffset(float secondsSinceShot, float power01)
    {
        if (secondsSinceShot <= 0f) return 0f;
        float travel = BarrelTravel(power01);
        return secondsSinceShot < PeakSeconds
            ? travel * secondsSinceShot / PeakSeconds
            : travel * Mathf.Exp(-(secondsSinceShot - PeakSeconds) / DecaySeconds);
    }

    public static float StripFill(int stage, float charge01) => Mathf.Clamp01(charge01 * Strips - stage);

    public static float StripIntensity(int stage, float charge01, bool charging, float t, float secondsSinceShot, float lastPower01, float recharge01)
    {
        float v = 0f;
        if (charging)
            v += StripFill(stage, charge01) * 3.2f * (charge01 >= 0.995f ? 0.8f + 0.2f * Mathf.Sin(2f * Mathf.PI * PulseHz * t) : 1f);
        if (secondsSinceShot >= 0f) v += lastPower01 * 2f * Mathf.Exp(-secondsSinceShot / 0.9f);
        if (recharge01 >= 0f) v += 0.35f * Mathf.Clamp01(recharge01 * Strips - stage);
        return v;
    }

    public static float HeatBlend(float heat01) => Scalar.SmoothStep(0.5f, 1.1f, heat01);
}

internal sealed class LanceRail
{
    public float Heat, HeatAt, ReadyAt;

    public int LastAmmo = -1;

    public bool TryRelease(float requested01, float now, float airspeed, int ammo, out float power)
    {
        power = 0f;
        if (LastAmmo >= 0 && ammo > LastAmmo)
        {
            Heat = 0f;
            ReadyAt = 0f;
        }
        LastAmmo = ammo;
        if (now < ReadyAt - LanceCapacitor.ServerSlack) return false;
        float bound = LanceCapacitor.Power01(LanceCapacitor.ServerChargeBound(now - ReadyAt));
        Heat = LanceHeat.Step(Heat, airspeed, now - HeatAt);
        HeatAt = now;
        bool fault = LanceHeat.IsFault(Heat);
        power = Mathf.Min(requested01, bound) * (fault ? LanceHeat.FaultPower : LanceHeat.Derate(Heat));
        Heat += LanceHeat.ShotHeat(power);
        float recharge = LanceCapacitor.RechargeSeconds(power);
        ReadyAt = now + (fault ? Mathf.Max(recharge, LanceHeat.FaultLockout) : recharge);
        return true;
    }
}

internal static class LanceSlug
{
    public const int MaxUnits = 6, MaxParts = 20;
    public const float UnitFalloff = 0.75f;

    public static bool ThroughEnabled(float power01) => power01 >= LanceCapacitor.ThroughMinPower;

    public static float ThroughReach(float power01)
    {
        if (power01 < LanceCapacitor.ThroughMinPower) return 14f;
        float t = (power01 - LanceCapacitor.ThroughMinPower) / (1f - LanceCapacitor.ThroughMinPower);
        return 14f + 1486f * Mathf.Pow(Mathf.Clamp01(t), 1.3f);
    }

    public static float HitPierce(float power01, float speed, float dot, int unitIndex) =>
        LanceCapacitor.Pierce(power01) * (speed / LanceCapacitor.MuzzleVelocity) * Mathf.Max(dot, 0.5f) * Mathf.Pow(UnitFalloff, unitIndex);

    public static float Residual(float speed, float hitPierce, float pierceArmor) =>
        hitPierce <= pierceArmor * 2f ? 0f : speed * (hitPierce - 2f * pierceArmor) / hitPierce;

    public static bool Continues(float speed) => speed * speed > 0.1f * LanceCapacitor.MuzzleVelocity * LanceCapacitor.MuzzleVelocity;
}
