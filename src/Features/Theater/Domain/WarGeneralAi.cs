using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// Sector-driven RTS AI staff (perceive -> decide -> path -> steer with hysteresis).
/// Runs identically for the enemy side and any open friendly command seat; handles auto-zone
/// resolution and column staging for player-ordered groups without overriding player intent.
/// </summary>
internal sealed partial class WarGeneralAi
{
    public const float DefaultPlanIntervalS = 15f;
    public const float IdleReadinessPerSec = 0.028f;
    public const float ContactDrainPerSec = 0.0015f;
    public const float LossShock = 0.6f;

    private sealed class SidePlannerState
    {
        public float NextPerceiveAt;
        public float NextPlanAt;
        public float NextEconomyPlanAt;
        public float NextGeneralPlanAt = 5f;
        public int PrimaryAttackSectorId;
        public float AttackWaitingSince;
        public bool Released;
    }

    private readonly Dictionary<string, int> deficitScratch = new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<byte, SidePlannerState> sideStates = new Dictionary<byte, SidePlannerState>(4);
    private readonly HashSet<byte> playerSeatedSides = new HashSet<byte>();
    private readonly List<byte> sidesScratch = new List<byte>(4);
    private readonly Dictionary<long, WarModel.WarStatAccum> statIndexScratch = new Dictionary<long, WarModel.WarStatAccum>(32);

    /// <summary>Known enemy ground strength around (x, z, radius) on BattleGroup.Power scale; NaN = unobserved.</summary>
    internal Func<byte, float, float, float, float> KnownEnemyPower;

    /// <summary>Optional hook returning true when a zone currently has live urban garrison nests (for SiegeSupport contracts).</summary>
    internal Func<int, bool> HasLiveUrbanNests;

    /// <summary>Optional radio/log callback (side, ASCII message).</summary>
    internal Action<byte, string> Notify;

    public float PlanIntervalS { get; set; } = DefaultPlanIntervalS;

    public void Reset()
    {
        sideStates.Clear();
        playerSeatedSides.Clear();
        records.Clear();
        failedSectorAt.Clear();
        sectorFacts.Clear();
        sidesScratch.Clear();
        statIndexScratch.Clear();
        deficitScratch.Clear();
        pathVisited.Clear();
        pathQueue.Clear();
        pathParent.Clear();
        idleGroups.Clear();
        goneScratch.Clear();
    }

    public void SetPlayerSeated(byte side, bool seated)
    {
        if (side == 0) return;
        if (seated)
        {
            playerSeatedSides.Add(side);
            GetSideState(side).Released = false;
        }
        else if (playerSeatedSides.Remove(side))
        {
            GetSideState(side).Released = true;
        }
    }

    public bool IsPlayerSeated(byte side) => playerSeatedSides.Contains(side);

    internal void RequestReview(byte side)
    {
        SidePlannerState st = GetSideState(side);
        st.NextPerceiveAt = st.NextPlanAt = 0f;
    }

    public void Tick(WarModel model, float dtSeconds, bool living = true)
    {
        if (model == null || !model.HasGraph) return;
        float dt = float.IsFinite(dtSeconds) && dtSeconds > 0f ? dtSeconds : 0f;
        int topologyBefore = model.TopologyRevision, countersBefore = model.CountersRevision;

        model.TickEffects(model.GameTime + dt);
        if (living)
        {
            WarTheaterRules.EnsureSideGeneralsAndEffects(model);
            WarTheaterRules.TickGeneralTransits(model, dt);
        }
        WarSupplyLogic.TickSupplyAndPools(model, dt);
        WarTheaterRules.TickTrenches(model, dt);
        if (!living) return;

        TickEconomy(model, dt);
        bool counters = PruneEmptyGroups(model);
        TrackGroups(model);
        counters |= UpdateReadiness(model, dt);
        counters |= TrySpendReplacements(model);
        bool topology = RunAiPlanners(model);
        WarTheaterRules.TickContracts(model, HasLiveUrbanNests);

        if (topology && model.TopologyRevision == topologyBefore) model.MarkTopologyDirty();
        if (counters && model.CountersRevision == countersBefore) model.MarkCountersDirty();
    }

    private static bool PruneEmptyGroups(WarModel model)
    {
        const float EmptyDissolveDelayS = 15f;
        bool changed = false;
        float now = model.GameTime;
        for (int i = model.Groups.Count - 1; i >= 0; i--)
        {
            BattleGroup g = model.Groups[i];
            if (g.Restored) continue;
            if (g.AliveCount > 0 || g.PendingSpawns > 0)
            {
                g.EmptySinceGameTime = -1f;
                continue;
            }
            if (g.IsAutoAdopted)
            {
                model.RemoveGroup(g.Id);
                changed = true;
                continue;
            }
            if (g.EmptySinceGameTime < 0f) g.EmptySinceGameTime = now;
            else if (now - g.EmptySinceGameTime >= EmptyDissolveDelayS)
            {
                model.RemoveGroup(g.Id);
                changed = true;
            }
        }
        return changed;
    }

    private void TickEconomy(WarModel model, float dt)
    {
        model.CollectOwnersInto(sidesScratch);
        for (int i = 0; i < sidesScratch.Count; i++)
            WarEconomyModel.TickSide(model, sidesScratch[i], dt, advanceFundsLocally: true);
    }

    private bool UpdateReadiness(WarModel model, float dt)
    {
        if (dt <= 0f || model.Groups.Count == 0) return false;
        bool changed = false;
        model.IndexEffectStat("readiness", statIndexScratch);
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.AliveCount <= 0) continue;
            GroupRecord rec = RecordOf(g);
            float shock = LossShock * rec.LostShare;
            rec.LostShare = 0f;
            float homeSupply = model.HomeOf(g)?.Supply ?? 0.75f;
            float delta = g.Activity switch
            {
                WarGroupActivity.Fight or WarGroupActivity.Assault => g.GoesIn ? -ContactDrainPerSec * dt : 0f,
                WarGroupActivity.Deploy => 0f,
                _ => IdleReadinessPerSec * (0.25f + 0.75f * homeSupply) * dt,
            };
            float scale = WarModel.EvalIndexed(statIndexScratch, WarEffectTargetKind.Side, g.Side, 1f, out bool sideFrozen) *
                WarModel.EvalIndexed(statIndexScratch, WarEffectTargetKind.Sector, g.AssignedSectorId, 1f, out bool secFrozen) *
                WarModel.EvalIndexed(statIndexScratch, WarEffectTargetKind.Group, g.Id, 1f, out bool grpFrozen);
            if (sideFrozen || secFrozen || grpFrozen) continue;
            float rate = Math.Clamp(scale, 0.1f, 3f);
            float next = Zone.Clamp01((delta >= 0f ? g.Readiness + delta * rate : g.Readiness + delta / MathF.Sqrt(rate)) - shock);
            if (MathF.Abs(next - g.Readiness) <= 1e-3f) continue;
            g.Readiness = next;
            changed = true;
        }
        return changed;
    }

    private static bool TrySpendReplacements(WarModel model)
    {
        bool changed = false;
        for (int pass = 0; pass < 2; pass++)
        {
            bool contestedOnly = pass == 0;
            for (int i = 0; i < model.Groups.Count; i++)
            {
                BattleGroup g = model.Groups[i];
                if (g.AliveCount <= 0 || g.Readiness >= 0.35f ||
                    g.Activity is WarGroupActivity.Fight or WarGroupActivity.Assault ||
                    !WarSupplyLogic.CanAfford(model, g.Side, WarSupplyLogic.ReplacementCost)) continue;
                bool contested = g.AssignedSectorId > 0 && model.TryGetSector(g.AssignedSectorId, out Sector sec) && sec.IsContested;
                if (contestedOnly != contested) continue;
                if (model.HomeOf(g) is not { } home || home.Supply <= WarSupplyLogic.CutOffSupplyThreshold) continue;
                if (!WarSupplyLogic.TrySpendPool(model, g.Side, WarSupplyLogic.ReplacementCost)) continue;
                g.Readiness = Zone.Clamp01(g.Readiness + WarSupplyLogic.ReplacementReadinessBoost);
                changed = true;
            }
        }
        return changed;
    }

    private bool RunAiPlanners(WarModel model)
    {
        bool changed = false;
        model.CollectOwnersInto(sidesScratch);
        for (int s = 0; s < sidesScratch.Count; s++)
        {
            byte side = sidesScratch[s];
            SidePlannerState st = GetSideState(side);
            if (st.Released)
            {
                st.Released = false;
                TakeOver(model, side);
                changed = true;
            }

            if (!IsPlayerSeated(side))
            {
                changed |= RunAiEconomy(model, side, st, deficitScratch);
                changed |= RunAiGenerals(model, side, st);
            }

            if (model.GameTime >= st.NextPerceiveAt)
            {
                PerceiveSectors(model, side);
                st.NextPerceiveAt = model.GameTime + PerceiveIntervalS;
                ResolveAllGroups(model, side, st);
            }

            if (model.GameTime >= st.NextPlanAt)
            {
                changed |= PlanSideSectors(model, side, st);
                st.NextPlanAt = model.GameTime + PlanIntervalS;
            }
        }
        return changed;
    }

    private SidePlannerState GetSideState(byte side)
    {
        if (!sideStates.TryGetValue(side, out SidePlannerState st))
            sideStates[side] = st = new SidePlannerState();
        return st;
    }

    private float KnownEnemyNear(byte side, float x, float z, float radiusM = 3000f)
    {
        float power = KnownEnemyPower != null ? KnownEnemyPower(side, x, z, radiusM) : 0f;
        return float.IsNaN(power) ? 0f : power;
    }

    private static float Distance(float ax, float az, float bx, float bz) =>
        MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
}
