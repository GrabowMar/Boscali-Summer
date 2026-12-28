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
