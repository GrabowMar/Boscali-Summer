using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Domain;

internal enum BaitDrfmMode : byte
{
    Passive = 0,
    Fighter = 1,
    Heavy = 2,
}

// The mode event can arrive before the corresponding unit is registered on a client.
internal sealed class BaitClientModes
{
    internal const float SweepSeconds = 5f;
    private readonly Dictionary<uint, (BaitDrfmMode Mode, float Received)> modes = new();
    private readonly List<uint> stale = new();
    private float nextSweep;

    internal BaitDrfmMode Read(uint id) => modes.TryGetValue(id, out var item) ? item.Mode : BaitDrfmMode.Fighter;

    internal void Apply(uint id, BaitDrfmMode mode, bool retired, float now)
    {
        if (id == 0) return;
        if (retired) modes.Remove(id);
        else modes[id] = (mode, now);
    }

    internal void Prune(float now, System.Func<uint, bool> alive)
    {
        if (modes.Count == 0 || now < nextSweep) return;
        nextSweep = now + SweepSeconds;
        stale.Clear();
        foreach (var pair in modes)
            if (now - pair.Value.Received >= SweepSeconds && !alive(pair.Key)) stale.Add(pair.Key);
        foreach (uint id in stale) modes.Remove(id);
    }

    internal void Clear()
    {
        modes.Clear();
        stale.Clear();
        nextSweep = 0f;
    }
}

/// <summary>
/// Numbers and pure rules of the ADM-160X Bait decoy: false radar signature and its battery, chance to draw a radar missile
/// away, chaff corridor, parachute decoys and flight speeds.
/// </summary>
internal static class BaitRules
{
    public const string Name = "ADM-160X Bait";
    public const string ShortName = "ADM-160X";
    public const string Description =
        "Expendable DRFM decoy and parachute ECM dispenser. Emulates fighter or heavy RCS signatures on a finite repeater capacitor, drops six parachute radar decoys to draw and expose hostile SAM/SHORAD shooters, and lays eight notch-assisted chaff corridor bursts.";

    public const float Price = 0.8f;
    public const float Lifetime = 240f;
    public const float CruiseSpeed = 215f;
    public const float DashSpeed = 235f;
    public const float GLimit = 4f;
    public const float SpoofDelay = 1.5f;
    public const float MinCruiseAltitude = 1500f;
    public const float MinClearance = 500f;
    public const float OrbitEnter = 4000f;
    public const float OrbitRadius = 3000f;
    public const float OrbitLeadDeg = 35f;
    public const float ScanInterval = 1f;

    // DRFM repeater capacitor: finite active duty.
    public const float PassiveRcs = 0.8f;
    public const float FighterRcs = 8f;
    public const float HeavyRcs = 25f;
    public const float FighterChargeSeconds = 120f;
    public const float HeavyChargeSeconds = 60f;

    // Active probabilistic seduction envelopes (no 100% deterministic hijack).
    public const float SpoofMinRange = 300f;
    public const float SpoofMaxRange = 6500f;
    public const float SpoofScreenRadius = 2000f;
    public const float SpoofMinDot = 0.9510565f; // cos(18 deg)
    public const float RcsRatioMin = 1.5f;
    public const float BaitMinChance = 0.35f;
    public const float BaitMaxChance = 0.65f;
    public const float SeduceCooldownSeconds = 4f;

    // Finite corridor chaff bursts (notch-scaled angular jam, not instant 100% blind).
    public const int ChaffBursts = 8;
    public const float ChaffRadius = 300f;
    public const float ChaffSeconds = 22f;
    public const float ChaffInterval = 0.5f;
    public const float ChaffAutoSpacing = 1200f;
    public const float ChaffNotchScale = 0.45f;
    public const float ChaffMaxSeekerRange = 18000f;

    // Parachute ECM/radar decoys (VG_BaitChute — merged SB-8 Tripwire capability).
    public const int ChuteCapacity = 6;
    public const float ChuteDropSpacing = 1200f;
    public const float ChuteLockCooldown = 4f;
    public const float ChuteSinkSpeed = 5.5f;
    public const float ChuteHangSeconds = 85f;
    public const float ChuteRcs = 18f;
    public const float ChuteMass = 12f;
    public const float ChuteScreenRadius = 2500f;
    public const float ChuteMinDot = 0.9396926f; // cos(20 deg)
    public const float ChuteMinChance = 0.40f;
    public const float ChuteMaxChance = 0.65f;
    public const float ChuteSpotRadius = 4500f;
    public const float ChuteSpotInterval = 2f;

    // Shooter & 2-Bait triangulation emitter exposure (replaces 3s passive global map-hack).
    public const float ExposeSeconds = 25f;
    public const int MaxExposedPerBait = 3;
    public const float CrossFixMinAngleDeg = 20f;

    public static BaitDrfmMode CycleMode(BaitDrfmMode current) => current switch
    {
        BaitDrfmMode.Passive => BaitDrfmMode.Fighter,
        BaitDrfmMode.Fighter => BaitDrfmMode.Heavy,
        _ => BaitDrfmMode.Passive,
    };

    public static string ModeLabel(BaitDrfmMode mode) => mode switch
    {
        BaitDrfmMode.Fighter => "FIGHTER 8M2",
        BaitDrfmMode.Heavy => "HEAVY 25M2",
        _ => "PASSIVE",
    };

    public static float DrainPerSecond(BaitDrfmMode mode) => mode switch
    {
        BaitDrfmMode.Fighter => 1f / FighterChargeSeconds,
        BaitDrfmMode.Heavy => 1f / HeavyChargeSeconds,
        _ => 0f,
    };

    public static float StepCharge(float charge01, BaitDrfmMode mode, float dt)
    {
        if (dt <= 0f || !float.IsFinite(charge01)) return Mathf.Clamp01(float.IsFinite(charge01) ? charge01 : 0f);
        float drain = DrainPerSecond(mode);
        return drain <= 0f ? Mathf.Clamp01(charge01) : Mathf.Clamp01(charge01 - drain * dt);
    }

    public static float RcsForMode(BaitDrfmMode mode, float charge01)
    {
        if (charge01 <= 0f) return PassiveRcs;
        return mode switch
        {
            BaitDrfmMode.Fighter => FighterRcs,
            BaitDrfmMode.Heavy => HeavyRcs,
            _ => PassiveRcs,
        };
    }

    public static float Throttle(float speed, bool dashing = false) =>
        Mathf.Clamp01(0.5f + ((dashing ? DashSpeed : CruiseSpeed) - speed) / 40f);

    public static float CruiseAltitude(float launchY, float groundY) =>
        Mathf.Max(Mathf.Max(launchY, MinCruiseAltitude), groundY + MinClearance);

    public static float SeductionChance(float decoyRcs, float targetRcs, float alignDot, bool isChute)
    {
        float minDot = isChute ? ChuteMinDot : SpoofMinDot;
        if (alignDot < minDot || decoyRcs <= 0f) return 0f;
        float safeTargetRcs = Mathf.Max(targetRcs, 0.5f);
        float ratio = decoyRcs / safeTargetRcs;
        if (!isChute && ratio < RcsRatioMin) return 0f;
        float ratioFactor = Mathf.Clamp01((ratio - 1f) / 4f);
        float alignFactor = Mathf.Clamp01((alignDot - minDot) / (1f - minDot));
        float t = 0.6f * ratioFactor + 0.4f * alignFactor;
        return Mathf.Lerp(isChute ? ChuteMinChance : BaitMinChance, isChute ? ChuteMaxChance : BaitMaxChance, t);
    }

    public static bool CanSeduce(
        Vector3 toTarget, Vector3 toDecoy, Vector3 seekerForward, float closing,
        float decoyRcs, float targetRcs, bool isChute, out float chance)
    {
        chance = 0f;
        float range = toDecoy.magnitude;
        if (range < SpoofMinRange || range > SpoofMaxRange || closing <= 20f) return false;
        if (range > toTarget.magnitude + 750f) return false;
        float screenRadius = isChute ? ChuteScreenRadius : SpoofScreenRadius;
        if ((toTarget - toDecoy).sqrMagnitude > screenRadius * screenRadius) return false;
        float dot = Vector3.Dot(seekerForward.normalized, toDecoy / range);
        chance = SeductionChance(decoyRcs, targetRcs, dot, isChute);
        return chance > 0f;
    }

    public static bool ScreensCloud(Vector3 toCloud, Vector3 toTarget)
    {
        float along = toTarget.sqrMagnitude > 1e-3f ? Mathf.Clamp01(Vector3.Dot(toCloud, toTarget) / toTarget.sqrMagnitude) : 0f;
        return (toTarget * along - toCloud).sqrMagnitude <= ChaffRadius * ChaffRadius;
    }

    // Mirrors ARHSeeker_OnChaff angular-notch physics: beaming/notching across the corridor maximizes jam.
    public static float NotchJamDelta(float targetDistM, float maxRangeM, Vector3 missileToTargetDir, Vector3 cloudToTargetDir)
    {
        if (maxRangeM <= 1f || targetDistM < 0f || targetDistM >= maxRangeM) return 0f;
        float rangeCoef = Mathf.Clamp01(1f - targetDistM / maxRangeM);
        float mSqr = missileToTargetDir.sqrMagnitude;
        float cSqr = cloudToTargetDir.sqrMagnitude;
        if (mSqr < 1e-6f || cSqr < 1e-6f) return 0f;
        float dot = Vector3.Dot(missileToTargetDir / Mathf.Sqrt(mSqr), cloudToTargetDir / Mathf.Sqrt(cSqr));
        float notch = Mathf.Clamp01(1f - Mathf.Abs(dot));
        return rangeCoef * notch * ChaffNotchScale;
    }

    public static bool ShouldAutoDropChute(int chutesLeft, float distSinceLastDrop, float sinceLastDrop, bool inTargetZone, bool underLock)
    {
        if (chutesLeft <= 0 || sinceLastDrop < ChuteLockCooldown) return false;
        if (underLock) return true;
        return inTargetZone && distSinceLastDrop >= ChuteDropSpacing;
    }

    public static bool CrossFixBaselineMet(Vector3 dirFromSiteA, Vector3 dirFromSiteB)
    {
        if (dirFromSiteA.sqrMagnitude < 1e-6f || dirFromSiteB.sqrMagnitude < 1e-6f) return false;
        return Vector3.Angle(dirFromSiteA, dirFromSiteB) >= CrossFixMinAngleDeg;
    }
}

/// <summary>
/// One faction's list, kept by the host, of enemy radars and shooters given away by locking or firing at a Bait decoy, or
/// by crossing bearings from two decoys, and how long each stays exposed.
/// </summary>
internal sealed class BaitExposureLedger
{
    private struct Observation
    {
        public uint ObserverId;
        public Vector3 DirFromSite;
        public float ObservedAt;
    }

    private sealed class Site
    {
        public float Until = float.NegativeInfinity;
        public float LastObservedAt = float.NegativeInfinity;
        public readonly List<Observation> Observations = new List<Observation>(4);
    }

    private readonly Dictionary<uint, Site> sites = new Dictionary<uint, Site>();

    public bool RecordShooter(uint siteId, float now)
    {
        if (siteId == 0u) return false;
        if (!sites.TryGetValue(siteId, out Site s)) sites[siteId] = s = new Site();
        s.LastObservedAt = now;
        if (s.Until > now)
        {
            s.Until = now + BaitRules.ExposeSeconds;
            return false;
        }
        if (ExposedCount(now) >= BaitRules.MaxExposedPerBait) return false;
        s.Until = now + BaitRules.ExposeSeconds;
        return true;
    }

    public bool RecordObservation(uint siteId, uint observerId, Vector3 dirFromSite, float now)
    {
        if (siteId == 0u || observerId == 0u || dirFromSite.sqrMagnitude < 1e-6f) return false;
        if (!sites.TryGetValue(siteId, out Site s)) sites[siteId] = s = new Site();
        s.LastObservedAt = now;

        float window = BaitRules.ScanInterval * 2.5f;
        bool crossFixed = false;
        var updated = new Observation { ObserverId = observerId, DirFromSite = dirFromSite, ObservedAt = now };
        bool refreshed = false;
        for (int i = s.Observations.Count - 1; i >= 0; i--)
        {
            Observation obs = s.Observations[i];
            if (now - obs.ObservedAt > window)
            {
                s.Observations.RemoveAt(i);
                continue;
            }
            if (obs.ObserverId == observerId)
            {
                // Removing older entries later in this reverse pass can shift this index.
                s.Observations[i] = updated;
                refreshed = true;
            }
            else if (BaitRules.CrossFixBaselineMet(obs.DirFromSite, dirFromSite))
            {
                crossFixed = true;
            }
        }

        if (!refreshed && s.Observations.Count < 8) s.Observations.Add(updated);

        if (s.Until > now)
        {
            s.Until = now + BaitRules.ExposeSeconds;
            return false;
        }
        if (!crossFixed || ExposedCount(now) >= BaitRules.MaxExposedPerBait) return false;
        s.Until = now + BaitRules.ExposeSeconds;
        return true;
    }

    public int ExposedCount(float now)
    {
        int n = 0;
        foreach (Site s in sites.Values)
            if (s.Until > now) n++;
        return n;
    }

    public void Live(float now, List<uint> into)
    {
        into.Clear();
        List<uint> lapsed = null;
        foreach (KeyValuePair<uint, Site> pair in sites)
        {
            if (pair.Value.Until > now) into.Add(pair.Key);
            else if (now - pair.Value.LastObservedAt > BaitRules.ExposeSeconds)
                (lapsed ??= new List<uint>()).Add(pair.Key);
        }
        if (lapsed != null)
            for (int i = 0; i < lapsed.Count; i++) sites.Remove(lapsed[i]);
    }

    public void Forget(uint siteId) => sites.Remove(siteId);
}
