using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Support.Domain;

internal sealed class OpsSiteRecord
{
    public int Id;
    public byte Side;
    public WarOpsSiteKind Kind;
    public WarOpsFamily Family;
    public int ZoneId;
    public float X;
    public float Z;
    public float Health01;
    public bool Alive;
    public bool HasActiveAction;
    public WarOpsActionId ActiveAction;
    public byte Mode;
    public float ActiveFrom;
    public bool FreezeReadiness;
    public string ActiveActionLabel = string.Empty;
    public float ActiveUntilGameTime;
    public float CooldownUntilGameTime;
    public int ActiveTargetZoneId;
    public float ActiveTargetX;
    public float ActiveTargetZ;
    public float ActiveTargetRadiusM;
    /// <summary>See <see cref="WarOpsSiteView.EffectAt"/>.</summary>
    public float EffectAt;
    /// <summary>See <see cref="WarOpsSiteView.TargetUnit"/>.</summary>
    public uint TargetUnit;
    /// <summary>Host only: the OP its running mission cost, and what its guns have destroyed on it.</summary>
    public float PaidOp;
    public int Kills;
    /// <summary>Host only, a data centre's: how far the other side has traced it, as of when (<see cref="OpsTrace"/>).</summary>
    public float Trace, TraceAt;
    /// <summary>Multi-step mission stage, see <see cref="WarOpsSiteView.Stage"/>.</summary>
    public byte Stage;
    /// <summary>The FOB branch's standing level (<see cref="OpsDoctrine"/>). The satellite counts as full tier.</summary>
    public byte Tier = OpsDefinitions.MaxTier;
    /// <summary>The FOB the site belongs to; 0 for the satellite.</summary>
    public int BaseId;
    /// <summary>See <see cref="WarOpsSiteView.Phase"/>.</summary>
    public byte Phase;
    public float PhaseUntil;

    public WarOpsSiteView ToView(float rebuildAt = 0f, bool rebuildPriority = false) => new WarOpsSiteView(
        Id, Side, Kind, Family, ZoneId, X, Z, Health01, Alive, ActiveActionLabel,
        HasActiveAction ? ActiveUntilGameTime : 0f, CooldownUntilGameTime, rebuildAt, rebuildPriority,
        ActiveTargetX, ActiveTargetZ, HasActiveAction ? Stage : (byte)0, Tier, Phase, PhaseUntil,
        ActiveAction, Mode, ActiveFrom, ActiveTargetRadiusM, HasActiveAction ? EffectAt : 0f, HasActiveAction ? TargetUnit : 0u);
}

/// <summary>
/// Pure rules for choosing OPS missions: which site can fire and why not, the few offered at a map point, and the AI
/// commander's best pick for an offensive.
/// </summary>
internal static class OpsPlanner
{
    public const int MaxContextualChoices = 4;

    private readonly struct ScoredChoice
    {
        public readonly WarOpsActionChoice Choice;
        public readonly float Score;

        public ScoredChoice(in WarOpsActionChoice choice, float score)
        {
            Choice = choice;
            Score = score;
        }
    }

    /// <summary>The zone nearest the spot belongs to another side. A neutral or contested zone does not count.</summary>
    public static bool EnemyHeld(IReadOnlyList<WarZoneView> zones, byte side, float x, float z)
    {
        float best = float.MaxValue;
        byte owner = 0;
        for (int i = 0; zones != null && i < zones.Count; i++)
        {
            float dx = zones[i].X - x, dz = zones[i].Z - z, d = dx * dx + dz * dz;
            if (d >= best) continue;
            best = d;
            owner = zones[i].Owner;
        }
        return owner != 0 && owner != side;
    }

    /// <summary>Metres from the spot to the nearest zone another side holds; infinite when there is none.</summary>
    public static float FrontDistanceM(IReadOnlyList<WarZoneView> zones, byte side, float x, float z)
    {
        float best = float.PositiveInfinity;
        for (int i = 0; zones != null && i < zones.Count; i++)
        {
            if (zones[i].Owner == 0 || zones[i].Owner == side) continue;
            float dx = zones[i].X - x, dz = zones[i].Z - z;
            best = MathF.Min(best, dx * dx + dz * dz);
        }
        return MathF.Sqrt(best);
    }

    private static string FormatPreviewWithCost(
        in OpsActionDef def,
        float effectiveCost,
        string targetName,
        bool available,
        string unavailableReason)
    {
        string target = string.IsNullOrEmpty(targetName) ? "target" : targetName;
        string costText = OpsEconomy.FormatOp(effectiveCost);
        int durInt = (int)MathF.Round(def.DurationS);
        if (available)
            return $"{def.Label} · -{costText} · {durInt}s · {def.EffectNote} ({target})";
        string why = string.IsNullOrEmpty(unavailableReason) ? "Unavailable" : unavailableReason;
        return $"{def.Label} · -{costText} · {why}";
    }

    public static bool TrySelectSite(
        IReadOnlyList<OpsSiteRecord> sites,
        byte side,
        in OpsActionDef def,
        float targetX,
        float targetZ,
        float gameTime,
        out OpsSiteRecord bestSite,
        out string unavailableReason)
    {
        bestSite = null;
        unavailableReason = "Site offline";
        if (sites == null || side == 0) return false;

        float rangeSq = def.RangeM * def.RangeM;
        float bestDistSq = float.MaxValue;
        OpsSiteRecord inRangeBusy = null;
        float inRangeWaitS = float.MaxValue;

        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || s.Side != side || !s.Alive || s.Kind != def.RequiredSite) continue;

            float dx = targetX - s.X;
            float dz = targetZ - s.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 > rangeSq)
            {
                if (inRangeBusy == null) unavailableReason = "Out of range";
                continue;
            }

            int tier = TierOf(sites, s);
            if (tier < def.MinTier)
            {
                if (inRangeBusy == null)
                    unavailableReason = tier > 0 ? "Needs " + OpsDoctrine.Def(OpsDoctrine.UnlockOf(def)).Name : s.Kind == WarOpsSiteKind.Satellite ? "Uplink offline" : "Setting up";
                continue;
            }

            if (s.HasActiveAction && gameTime < s.ActiveUntilGameTime)
            {
                float rem = s.ActiveUntilGameTime - gameTime;
                if (rem < inRangeWaitS) { inRangeWaitS = rem; inRangeBusy = s; }
                unavailableReason = $"Busy {(int)MathF.Ceiling(inRangeWaitS)}s";
                continue;
            }

            if (gameTime < s.CooldownUntilGameTime)
            {
                float rem = s.CooldownUntilGameTime - gameTime;
                if (rem < inRangeWaitS) { inRangeWaitS = rem; inRangeBusy = s; }
                unavailableReason = $"Cooldown {(int)MathF.Ceiling(inRangeWaitS)}s";
                continue;
            }

            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                bestSite = s;
            }
        }

        if (bestSite != null)
        {
            unavailableReason = string.Empty;
            return true;
        }
        return false;
    }

    /// <summary>The satellite is tasked through the launch site's uplink, so it works at that camp's tier.</summary>
    public static int TierOf(IReadOnlyList<OpsSiteRecord> sites, OpsSiteRecord site)
    {
        if (site.Kind != WarOpsSiteKind.Satellite) return site.Tier;
        int best = 0;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s != null && s.Side == site.Side && s.Alive && s.Kind == WarOpsSiteKind.LaunchPad && s.Tier > best) best = s.Tier;
        }
        return best;
    }

    public static void ComputeActionsAt(
        IReadOnlyList<OpsSiteRecord> sites,
        byte side,
        int zoneId,
        float targetX,
        float targetZ,
        float poolBalance,
        float gameTime,
        string targetName,
        bool isHostileOrContested,
        List<WarOpsActionChoice> results,
        bool m5Only = false,
        float costFactor = 1f,
        float[] familyCostFactor = null,
        OpsAuthority authority = null)
    {
        results.Clear();
        if (sites == null || side == 0) return;
        authority ??= OpsAuthority.Cleared;

        IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
        var candidates = new List<ScoredChoice>(all.Count);

        for (int i = 0; i < all.Count; i++)
        {
            // The player's mastery (reach, cost, duration, cooldown) is applied to offered missions;
            // OP cost combines authority and theater factors before clamping into [MinCostFactor, MaxCostFactor].
            OpsActionDef raw = all[i];
            OpsActionDef def = authority.Apply(raw);
            if (def.ActionId is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod) continue; // Manual release from the linked OPS page only.
            if (m5Only && def.ActionId != WarOpsActionId.JamRadar) continue;
            if (!def.Enabled) continue;
            if (!IsContextuallyEligible(def.ActionId, isHostileOrContested)) continue;
            if (!HasInRangeSite(sites, side, def.RequiredSite, def.RangeM, targetX, targetZ)) continue;

            float factor = costFactor * FamilyFactor(familyCostFactor, def.Family);
            float effectiveCost = OpsEconomy.EffectiveOpCost(raw.Cost, authority.CostFactor(raw.Family), factor);
            bool siteReady;
            string siteReason;
            if (authority.Clears(def.Family, def.MinTier))
                siteReady = TrySelectSite(sites, side, def, targetX, targetZ, gameTime, out _, out siteReason);
            else
            {
                siteReady = false;
                siteReason = authority.LockReason(def.Family, def.MinTier);
            }
            bool hasOp = poolBalance >= effectiveCost;
            bool available = siteReady && hasOp;
            string reason = !siteReady ? siteReason : !hasOp ? $"Need {OpsEconomy.FormatOp(effectiveCost)}" : string.Empty;

            float score = ScoreContextualAction(def, available, siteReady, hasOp, isHostileOrContested);
            var choice = new WarOpsActionChoice(
                def.ActionId,
                def.Family,
                def.Label,
                effectiveCost,
                def.DurationS,
                def.CooldownS,
                def.RangeM,
                available,
                FormatPreviewWithCost(in def, effectiveCost, targetName, available, reason));
            candidates.Add(new ScoredChoice(choice, score));
        }

        candidates.Sort((a, b) =>
        {
            int cmp = b.Score.CompareTo(a.Score);
            return cmp != 0 ? cmp : a.Choice.ActionId.CompareTo(b.Choice.ActionId);
        });

        // First pass: pick top choice per family so <= 4 picker stays balanced across Fires/Space/Cyber/SOF.
        int pickedFamilyMask = 0;
        ulong pickedIdMask = 0UL;
        for (int i = 0; i < candidates.Count && results.Count < MaxContextualChoices; i++)
        {
            int bit = 1 << (int)candidates[i].Choice.Family;
            if ((pickedFamilyMask & bit) != 0) continue;
            pickedFamilyMask |= bit;
            pickedIdMask |= 1UL << (int)candidates[i].Choice.ActionId;
            results.Add(candidates[i].Choice);
        }

        // Second pass: fill remaining slots up to MaxContextualChoices by score.
        for (int i = 0; i < candidates.Count && results.Count < MaxContextualChoices; i++)
        {
            if ((pickedIdMask & (1UL << (int)candidates[i].Choice.ActionId)) != 0UL) continue;
            results.Add(candidates[i].Choice);
        }
    }

    /// <summary>Guns with nothing found only plough the ground; a site that flew this mission last would rather fly another.</summary>
    private const float BlindGunsScore = -20f, SameAgainScore = -12f;

    /// <summary>The AI commander's next mission on a target. It waits until it can pay for the one it wants instead of buying the next best.</summary>
    /// <param name="blind">The side has found nobody round the target.</param>
    public static bool TryPlanForOffensive(
        IReadOnlyList<OpsSiteRecord> sites,
        in WarSnapshotView snap,
        byte side,
        int targetZoneId,
        float poolBalance,
        float gameTime,
        out WarOpsActionId actionId,
        out int resolvedZoneId,
        out float targetX,
        out float targetZ,
        float costFactor = 1f,
        float[] familyCostFactor = null,
        IReadOnlyList<OpsSiteRecord> enemySites = null, // when sites holds only the caller's own
        bool blind = false)
    {
        actionId = default;
        resolvedZoneId = targetZoneId;
        targetX = 0f;
        targetZ = 0f;
        if (sites == null || side == 0) return false;

        if (!TryResolveTargetZone(snap, side, ref resolvedZoneId, out targetX, out targetZ, out WarZoneView targetZone))
            return false;

        bool enemyHasSat = HasAliveEnemySiteKind(enemySites ?? sites, side, WarOpsSiteKind.Satellite);
        bool enemyHasOpsNear = HasAliveEnemySiteNear(enemySites ?? sites, side, targetX, targetZ, 28000f);
        int busyFamiliesMask = CollectBusyFamiliesMask(sites, side, gameTime);
        bool attackPhase = IsUnderAttack(snap.Offensives, side, resolvedZoneId);

        IReadOnlyList<OpsActionDef> all = OpsDefinitions.AllActions;
        float bestScore = float.NegativeInfinity, bestCost = 0f;
        WarOpsActionId bestAction = default;
        bool found = false;

        for (int i = 0; i < all.Count; i++)
        {
            OpsActionDef def = all[i];
            if (def.ActionId is WarOpsActionId.TungstenRod or WarOpsActionId.DropPod || !def.Enabled) continue;
            if (def.ActionId == WarOpsActionId.AsatLaunch && !enemyHasSat) continue;
            if (HasActiveEffectOnZone(snap.Effects, resolvedZoneId, def.EffectTag, gameTime)) continue;
            if (def.ActionId == WarOpsActionId.AsatLaunch && HasActiveEffectTagAnywhere(snap.Effects, def.EffectTag, gameTime)) continue;
            if (!TrySelectSite(sites, side, def, targetX, targetZ, gameTime, out OpsSiteRecord site, out _)) continue;
            // Giving the FOB away is a price for the attack itself, not for its build-up.
            if (!attackPhase && OpsTrace.Burns(OpsTrace.At(site.Trace, site.TraceAt, gameTime), def)) continue;

            float score = ScoreAiAction(
                def, targetZone, enemyHasSat, enemyHasOpsNear, attackPhase, busyFamiliesMask, blind);
            if (site.ActiveFrom > 0f && site.ActiveAction == def.ActionId) score += SameAgainScore;
            if (!found || score > bestScore || (MathF.Abs(score - bestScore) <= 1e-4f && def.ActionId < bestAction))
            {
                bestScore = score;
                bestAction = def.ActionId;
                bestCost = OpsDefinitions.EffectiveCost(def.Cost, costFactor * FamilyFactor(familyCostFactor, def.Family));
                found = true;
            }
        }

        if (!found || poolBalance < bestCost) return false;
        actionId = bestAction;
        return true;
    }

    /// <summary>Per-family cost factor override (defaults to 1).</summary>
    public static float FamilyFactor(float[] familyCostFactor, WarOpsFamily family) =>
        familyCostFactor != null && (uint)family < (uint)familyCostFactor.Length ? familyCostFactor[(int)family] : 1f;

    private static bool IsContextuallyEligible(WarOpsActionId id, bool isHostileOrContested)
    {
        if (isHostileOrContested) return true;
        return id == WarOpsActionId.WatchPost ||
               id == WarOpsActionId.ReconPass ||
               id == WarOpsActionId.MoverTracking ||
               id == WarOpsActionId.AsatLaunch;
    }

    private static float ScoreContextualAction(
        in OpsActionDef def,
        bool available,
        bool siteReady,
        bool hasPool,
        bool isHostileOrContested)
    {
        float score = available ? 100f : (siteReady ? 35f : (hasPool ? 20f : 5f));
        if (isHostileOrContested)
        {
            score += def.ActionId switch
            {
                WarOpsActionId.Barrage => 28f,
                WarOpsActionId.JamRadar => 26f,
                WarOpsActionId.ReconPass => 24f,
                WarOpsActionId.Lase => 23f,
                WarOpsActionId.AdNetDown => 22f,
                WarOpsActionId.PrecisionStrike => 21f,
                WarOpsActionId.Sabotage => 20f,
                WarOpsActionId.SmokeEmp => 19f,
                WarOpsActionId.CommsBlackout => 18f,
                WarOpsActionId.MoverTracking => 17f,
                WarOpsActionId.WatchPost => 15f,
                WarOpsActionId.AsatLaunch => 12f,
                _ => 10f,
            };
        }
        else
        {
            score += def.ActionId switch
            {
                WarOpsActionId.WatchPost => 26f,
                WarOpsActionId.ReconPass => 22f,
                WarOpsActionId.AsatLaunch => 20f,
                WarOpsActionId.MoverTracking => 18f,
                _ => 10f,
            };
        }
        return score;
    }

    private static float ScoreAiAction(
        in OpsActionDef def,
        in WarZoneView targetZone,
        bool enemyHasSat,
        bool enemyHasOpsNear,
        bool attackPhase,
        int busyFamiliesMask,
        bool blind)
    {
        float score = 20f;
        switch (def.ActionId)
        {
            case WarOpsActionId.AsatLaunch:
                score += enemyHasSat ? 34f : 0f;
                break;
            case WarOpsActionId.Barrage:
                score += 22f + targetZone.Strength * 16f + (attackPhase ? 8f : 0f) + (blind ? BlindGunsScore : 0f);
                break;
            case WarOpsActionId.PrecisionStrike:
                score += 24f + (enemyHasOpsNear ? 14f : 0f) + (targetZone.Kind == WarZoneKind.Airbase || targetZone.Kind == WarZoneKind.Factory ? 8f : 0f) + (blind ? BlindGunsScore : 0f);
                break;
            case WarOpsActionId.SmokeEmp:
                score += attackPhase ? 31f : 16f;
                break;
            case WarOpsActionId.ReconPass:
                score += blind ? 32f : 6f;
                break;
            case WarOpsActionId.MoverTracking:
                score += blind ? 24f : 14f;
                break;
            case WarOpsActionId.JamRadar:
                score += 26f + (targetZone.Kind == WarZoneKind.Airbase ? 8f : 0f);
                break;
            case WarOpsActionId.AdNetDown:
                score += 25f + (targetZone.Kind == WarZoneKind.Airbase || targetZone.Kind == WarZoneKind.OpsSite ? 9f : 0f);
                break;
            case WarOpsActionId.CommsBlackout:
                score += attackPhase ? 28f : 21f;
                break;
            case WarOpsActionId.Lase:
                score += 25f + (attackPhase ? 7f : 0f);
                break;
            case WarOpsActionId.Sabotage:
                score += 22f + targetZone.Supply * 14f + (enemyHasOpsNear ? 8f : 0f);
                break;
            case WarOpsActionId.WatchPost:
                score += blind ? 28f : 12f;
                break;
        }

        int famBit = 1 << (int)def.Family;
        if ((busyFamiliesMask & famBit) == 0)
            score += 14f;
        else
            score -= 8f;

        return score;
    }

    private static int CollectBusyFamiliesMask(IReadOnlyList<OpsSiteRecord> sites, byte side, float gameTime)
    {
        int mask = 0;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || s.Side != side || !s.Alive) continue;
            if (s.HasActiveAction && gameTime < s.ActiveUntilGameTime)
                mask |= 1 << (int)s.Family;
        }
        return mask;
    }

    private static bool HasAliveEnemySiteKind(IReadOnlyList<OpsSiteRecord> sites, byte side, WarOpsSiteKind kind)
    {
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s != null && s.Side != 0 && s.Side != side && s.Alive && s.Kind == kind)
                return true;
        }
        return false;
    }

    private static bool HasAliveEnemySiteNear(IReadOnlyList<OpsSiteRecord> sites, byte side, float x, float z, float radiusM)
    {
        float r2 = radiusM * radiusM;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || s.Side == 0 || s.Side == side || !s.Alive || s.Kind == WarOpsSiteKind.Satellite) continue;
            float dx = s.X - x;
            float dz = s.Z - z;
            if (dx * dx + dz * dz <= r2) return true;
        }
        return false;
    }

    private static bool IsUnderAttack(IReadOnlyList<WarOffensiveView> offs, byte side, int zoneId)
    {
        if (offs == null) return false;
        for (int i = 0; i < offs.Count; i++)
        {
            WarOffensiveView o = offs[i];
            if (o.Side == side && o.Phase == WarOffensivePhase.Attack && Array.IndexOf(o.PathZoneIds, zoneId) >= 0)
                return true;
        }
        return false;
    }

    private static bool HasInRangeSite(
        IReadOnlyList<OpsSiteRecord> sites,
        byte side,
        WarOpsSiteKind kind,
        float rangeM,
        float targetX,
        float targetZ)
    {
        float rangeSq = rangeM * rangeM;
        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || s.Side != side || !s.Alive || s.Kind != kind) continue;
            float dx = targetX - s.X;
            float dz = targetZ - s.Z;
            if (dx * dx + dz * dz <= rangeSq) return true;
        }
        return false;
    }

    private static bool HasActiveEffectOnZone(
        IReadOnlyList<WarEffectView> effects,
        int zoneId,
        string label,
        float gameTime)
    {
        if (effects == null || zoneId == 0 || string.IsNullOrEmpty(label)) return false;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.TargetKind != WarEffectTargetKind.Zone || e.TargetId != zoneId) continue;
            if (e.UntilGameTime > 0f && gameTime >= e.UntilGameTime) continue;
            if (string.Equals(e.Label, label, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool HasActiveEffectTagAnywhere(
        IReadOnlyList<WarEffectView> effects,
        string label,
        float gameTime)
    {
        if (effects == null || string.IsNullOrEmpty(label)) return false;
        for (int i = 0; i < effects.Count; i++)
        {
            WarEffectView e = effects[i];
            if (e.UntilGameTime > 0f && gameTime >= e.UntilGameTime) continue;
            if (string.Equals(e.Label, label, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>The asked zone if another side holds it; with none asked, the next town of the side's first attack on that front (0 = any).</summary>
    public static bool TryResolveTargetZone(
        in WarSnapshotView snap,
        byte side,
        ref int zoneId,
        out float x,
        out float z,
        out WarZoneView resolvedZone)
    {
        x = 0f;
        z = 0f;
        resolvedZone = default;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null) return false;

        if (zoneId > 0)
        {
            for (int i = 0; i < zones.Count; i++)
            {
                if (zones[i].Id == zoneId)
                {
                    resolvedZone = zones[i];
                    x = zones[i].X;
                    z = zones[i].Z;
                    return zones[i].Owner != side;
                }
            }
        }

        IReadOnlyList<WarOffensiveView> offs = snap.Offensives;
        if (offs != null)
        {
            for (int i = 0; i < offs.Count; i++)
            {
                WarOffensiveView o = offs[i];
                if (o.Side != side || o.PathZoneIds.Length == 0) continue;
                for (int p = 0; p < o.PathZoneIds.Length; p++)
                {
                    int pid = o.PathZoneIds[p];
                    for (int zi = 0; zi < zones.Count; zi++)
                    {
                        if (zones[zi].Id == pid && zones[zi].Owner != side)
                        {
                            zoneId = pid;
                            resolvedZone = zones[zi];
                            x = zones[zi].X;
                            z = zones[zi].Z;
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }
}
