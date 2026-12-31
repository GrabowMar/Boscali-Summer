using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Pure rules for taking a town: how much stronger the attacker must be and how long he must hold it; also adds up timed
/// war effects on a stat and drops expired ones.
/// </summary>
internal static class ZoneCaptureRules
{
    // About 1.5 to 1, whatever the size of the battle.
    public const float CaptureShareLead = 0.2f;
    // A badly damaged truck takes nothing, not even an empty town.
    public const float MinCapturePower = 1.4f;

    // Sector ownership hysteresis prevents flip-flop flicker at 50/50 borders.
    public const float SectorCaptureHoldSeconds = 18f;
    public const float SectorCaptureDecayRate = 0.5f;
    public const float SectorOwnershipGraceSeconds = 6f;

    public static float SectorZoneWeight(WarZoneKind kind) => kind switch
    {
        WarZoneKind.Airbase => 3.0f,
        WarZoneKind.Factory => 2.0f,
        WarZoneKind.Port => 2.0f,
        WarZoneKind.Town => 1.0f,
        _ => 0.5f,
    };

    /// <summary>
    /// Evaluates which side qualifies to own a sector: weighted majority (&gt;50%), except an intact
    /// enemy-held Airfield or Fortress anchor requires taking/breaching the anchor OR holding &gt;=75% weight
    /// with &gt;=2 non-anchor zones (when the sector has &gt;=3 zones).
    /// </summary>
    public static byte EvaluateSectorTargetOwner(
        IReadOnlyList<Zone> memberZones, int anchorZoneId, out bool allOwnedByTarget,
        bool anchorIsFortressIntact = false, byte fortressOwner = 0)
    {
        allOwnedByTarget = false;
        if (memberZones == null || memberZones.Count == 0) return 0;

        float totalWeight = 0f;
        byte anchorOwner = 0;
        bool anchorIsAirbase = false;
        int nonZeroTotal = 0;

        // Track up to all sides cleanly via small fixed list.
        var sides = new byte[4];
        var weights = new float[4];
        var nonAnchors = new int[4];
        var zoneCounts = new int[4];
        int sideCount = 0;

        for (int i = 0; i < memberZones.Count; i++)
        {
            Zone z = memberZones[i];
            if (z == null) continue;
            float w = SectorZoneWeight(z.Kind);
            totalWeight += w;
            if (z.Id == anchorZoneId)
            {
                anchorOwner = z.Owner;
                anchorIsAirbase = z.Kind == WarZoneKind.Airbase;
            }
            if (z.Owner == 0) continue;
            nonZeroTotal++;

            int slot = -1;
            for (int s = 0; s < sideCount; s++)
                if (sides[s] == z.Owner) { slot = s; break; }
            if (slot < 0)
            {
                if (sideCount >= sides.Length)
                {
                    Array.Resize(ref sides, sides.Length * 2);
                    Array.Resize(ref weights, weights.Length * 2);
                    Array.Resize(ref nonAnchors, nonAnchors.Length * 2);
                    Array.Resize(ref zoneCounts, zoneCounts.Length * 2);
                }
                slot = sideCount++;
                sides[slot] = z.Owner;
            }
            weights[slot] += w;
            zoneCounts[slot]++;
            if (z.Id != anchorZoneId && z.Kind != WarZoneKind.Airbase) nonAnchors[slot]++;
        }

        if (totalWeight <= 0f || sideCount == 0) return 0;

        // Find highest weight side (tie -> no qualifying owner).
        int best = -1;
        bool tied = false;
        for (int s = 0; s < sideCount; s++)
        {
            if (best < 0 || weights[s] > weights[best] + 1e-4f)
            {
                best = s;
                tied = false;
            }
            else if (MathF.Abs(weights[s] - weights[best]) <= 1e-4f)
            {
                tied = true;
            }
        }
        if (best < 0 || tied) return 0;

        byte cand = sides[best];
        float candW = weights[best];

        if (candW <= totalWeight * 0.5f + 1e-4f) return 0;

        byte holdOwner = anchorIsAirbase
            ? anchorOwner
            : (anchorIsFortressIntact ? (fortressOwner != 0 ? fortressOwner : anchorOwner) : (byte)0);
        if (holdOwner != 0 && cand != holdOwner)
        {
            bool encirclement = candW >= totalWeight * 0.75f - 1e-4f
                && (memberZones.Count < 3 || nonAnchors[best] >= 2);
            if (!encirclement) return 0;
        }

        allOwnedByTarget = zoneCounts[best] == memberZones.Count && nonZeroTotal == memberZones.Count;
        return cand;
    }

    /// <summary>
    /// Advances sector ownership capture with hold hysteresis, 0.5x decay when disrupted,
    /// and a 6s post-flip grace window (bypassed if contender holds 100% of member zones).
    /// Single-zone sectors flip immediately (0s hold) so they do not double-wait 12s + 18s.
    /// </summary>
    public static bool StepSectorCapture(
        Sector sector,
        byte targetOwner,
        bool allOwnedByTarget,
        int zoneCount,
        float dtSeconds,
        float gameTime)
    {
        if (sector == null || !float.IsFinite(dtSeconds) || dtSeconds <= 0f) return false;

        if (targetOwner == 0 || targetOwner == sector.Owner)
        {
            if (sector.CaptureHoldSeconds > 0f)
            {
                sector.CaptureHoldSeconds = MathF.Max(0f, sector.CaptureHoldSeconds - dtSeconds * SectorCaptureDecayRate);
                sector.CaptureProgress01 = zoneCount <= 1
                    ? 0f
                    : Zone.Clamp01(sector.CaptureHoldSeconds / SectorCaptureHoldSeconds);
                if (sector.CaptureHoldSeconds <= 0f)
                {
                    sector.ContenderOwner = 0;
                    sector.CaptureProgress01 = 0f;
                }
            }
            else
            {
                sector.ContenderOwner = 0;
                sector.CaptureProgress01 = 0f;
            }
            return false;
        }

        // Single-zone sector mirrors its zone immediately without stacking an extra 18s timer.
        if (zoneCount <= 1)
        {
            sector.Owner = targetOwner;
            sector.ContenderOwner = 0;
            sector.CaptureHoldSeconds = 0f;
            sector.CaptureProgress01 = 0f;
            sector.OwnershipGraceUntil = gameTime + SectorOwnershipGraceSeconds;
            return true;
        }

        // Grace window prevents immediate reverse-flip ping-pong unless contender holds every zone.
        if (!allOwnedByTarget && gameTime < sector.OwnershipGraceUntil)
            return false;

        if (sector.ContenderOwner != targetOwner)
        {
            sector.ContenderOwner = targetOwner;
            sector.CaptureHoldSeconds = dtSeconds;
        }
        else
        {
            sector.CaptureHoldSeconds += dtSeconds;
        }

        sector.CaptureProgress01 = Zone.Clamp01(sector.CaptureHoldSeconds / SectorCaptureHoldSeconds);
        if (sector.CaptureHoldSeconds >= SectorCaptureHoldSeconds)
        {
            sector.Owner = targetOwner;
            sector.ContenderOwner = 0;
            sector.CaptureHoldSeconds = 0f;
            sector.CaptureProgress01 = 0f;
            sector.OwnershipGraceUntil = gameTime + SectorOwnershipGraceSeconds;
            return true;
        }
        return false;
    }

    /// <summary>Does the attacker outweigh the defenders enough to be taking the zone? Powers are the sums of unit power in it.</summary>
    public static bool HasCaptureLead(float attackPower, float defencePower) =>
        attackPower >= MinCapturePower &&
        attackPower - defencePower > CaptureShareLead * (attackPower + defencePower);

    public static bool StepCapture(
        Zone zone,
        byte contenderOwner,
        float contenderStrength,
        float ownerStrength,
        float dtSeconds)
    {
        if (zone == null) return false;

        float margin = contenderStrength - ownerStrength;
        if (contenderOwner == 0 ||
            contenderOwner == zone.Owner ||
            !float.IsFinite(margin) ||
            margin <= WarRules.CaptureHoldMargin ||
            !float.IsFinite(dtSeconds) ||
            dtSeconds <= 0f)
        {
            zone.CandidateOwner = 0;
            zone.CaptureHoldSeconds = 0f;
            return false;
        }

        if (zone.CandidateOwner != contenderOwner)
        {
            zone.CandidateOwner = contenderOwner;
            zone.CaptureHoldSeconds = dtSeconds;
        }
        else
        {
            zone.CaptureHoldSeconds += dtSeconds;
        }

        if (zone.CaptureHoldSeconds >= WarRules.CaptureHoldSecondsThreshold)
        {
            zone.Owner = contenderOwner;
            zone.CandidateOwner = 0;
            zone.CaptureHoldSeconds = 0f;
            return true;
        }

        return false;
    }

    public static bool IsExpired(Effect effect, float gameTime) =>
        effect != null && !float.IsPositiveInfinity(effect.UntilGameTime) && gameTime >= effect.UntilGameTime;

    public static int PruneExpiredEffects(List<Effect> effects, float gameTime)
    {
        if (effects == null || effects.Count == 0) return 0;
        int removed = 0;
        for (int i = effects.Count - 1; i >= 0; i--)
        {
            if (IsExpired(effects[i], gameTime))
            {
                effects.RemoveAt(i);
                removed++;
            }
        }
        return removed;
    }

    public static float EvaluateStat(
        IReadOnlyList<Effect> effects,
        WarEffectTargetKind targetKind,
        int targetId,
        string stat,
        float baseValue,
        float gameTime,
        out bool frozen)
    {
        frozen = false;
        if (effects == null || effects.Count == 0 || string.IsNullOrEmpty(stat))
            return baseValue;

        float addSum = 0f;
        float multProd = 1f;
        for (int i = 0; i < effects.Count; i++)
        {
            Effect e = effects[i];
            if (e == null || IsExpired(e, gameTime)) continue;
            if (e.TargetKind != targetKind || e.TargetId != targetId) continue;
            if (!string.Equals(e.Stat, stat, StringComparison.OrdinalIgnoreCase)) continue;

            switch (e.Op)
            {
                case WarEffectOp.Add:
                    if (float.IsFinite(e.Factor)) addSum += e.Factor;
                    break;
                case WarEffectOp.Multiply:
                    if (float.IsFinite(e.Factor)) multProd *= e.Factor;
                    break;
                case WarEffectOp.Freeze:
                    frozen = true;
                    break;
            }
        }

        return (baseValue + addSum) * multProd;
    }
}
