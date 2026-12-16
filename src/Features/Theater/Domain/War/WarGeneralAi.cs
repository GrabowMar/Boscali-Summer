using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal readonly struct WarUnitInput
{
    public readonly int UnitId;
    public readonly byte Side;
    public readonly WarRegimentRole RoleHint;
    public readonly float X;
    public readonly float Z;
    public readonly float Strength;

    public WarUnitInput(int unitId, byte side, WarRegimentRole roleHint, float x, float z, float strength = 1f)
    {
        UnitId = unitId;
        Side = side;
        RoleHint = roleHint;
        X = x;
        Z = z;
        Strength = strength > 0f ? strength : 1f;
    }
}

internal sealed class WarGeneralAi
{
    public const int MaxUnitsPerRegiment = 8;
    public const float DefaultPlanIntervalS = 30f;
    public const float DefaultBuildUpDurationS = 20f;
    public const float DefaultAttackMaxDurationS = 45f;
    public const float DefaultExhaustedDurationS = 8f;
    public const float DefaultCooldownDurationS = 15f;
    public const float DefaultMarchSpeedMps = 12f;
    public const float IdleReadinessPerSec = 0.028f;
    public const float AttackDrainPerSec = 0.032f;
    public const float ExhaustedReadinessThreshold = 0.18f;
    public const float BuildUpStallTimeoutS = 18f;

    private sealed class SidePlannerState
    {
        public float NextPlanAt;
        public float NextOpsAt;
        public float NextEconomyPlanAt;
        public float NextGeneralPlanAt = 5f;
        public float NextDoctrineAt = 30f;
    }

    private readonly Dictionary<string, int> deficitScratch = new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<byte, SidePlannerState> sideStates = new Dictionary<byte, SidePlannerState>(4);
    private readonly Dictionary<int, float> offensiveTimers = new Dictionary<int, float>(8);
    private readonly HashSet<byte> playerSeatedSides = new HashSet<byte>();
    private readonly Dictionary<int, int> pinnedRegiments = new Dictionary<int, int>();
    private readonly List<WarUnitInput> unitScratch = new List<WarUnitInput>(256);
    private readonly List<Regiment> nextRegiments = new List<Regiment>(64);
    private readonly List<byte> activeSides = new List<byte>(4);
    private readonly HashSet<int> usedOldIdsScratch = new HashSet<int>();
    private readonly Dictionary<(byte Side, WarRegimentRole Role, int ZoneId), List<WarUnitInput>> groupScratch =
        new Dictionary<(byte Side, WarRegimentRole Role, int ZoneId), List<WarUnitInput>>(32);
    private readonly List<(byte Side, WarRegimentRole Role, int ZoneId)> sortedKeysScratch =
        new List<(byte Side, WarRegimentRole Role, int ZoneId)>(32);
    private readonly Stack<List<WarUnitInput>> groupListPool = new Stack<List<WarUnitInput>>(32);
    private int nextRegimentId = 1;
    private int nextOffensiveId = 1;

    public float PlanIntervalS { get; set; } = DefaultPlanIntervalS;
    public float BuildUpDurationS { get; set; } = DefaultBuildUpDurationS;
    public float AttackMaxDurationS { get; set; } = DefaultAttackMaxDurationS;
    public float ExhaustedDurationS { get; set; } = DefaultExhaustedDurationS;
    public float CooldownDurationS { get; set; } = DefaultCooldownDurationS;

    public void Reset()
    {
        sideStates.Clear();
        offensiveTimers.Clear();
        playerSeatedSides.Clear();
        pinnedRegiments.Clear();
        unitScratch.Clear();
        nextRegiments.Clear();
        activeSides.Clear();
        usedOldIdsScratch.Clear();
        foreach (List<WarUnitInput> list in groupScratch.Values)
        {
            list.Clear();
            if (groupListPool.Count < 64) groupListPool.Push(list);
        }
        groupScratch.Clear();
        sortedKeysScratch.Clear();
        nextRegimentId = 1;
        nextOffensiveId = 1;
    }

    public void SetPlayerSeated(byte side, bool seated)
    {
        if (side == 0) return;
        if (seated) playerSeatedSides.Add(side);
        else playerSeatedSides.Remove(side);
    }

    public bool IsPlayerSeated(byte side) => playerSeatedSides.Contains(side);

    public void MarkPinnedRegiment(int regimentId, int frontId)
    {
        if (regimentId > 0 && frontId > 0) pinnedRegiments[regimentId] = frontId;
    }

    internal void RequestReview(byte side) => GetSideState(side).NextPlanAt = 0f;

    internal void ChangeTempo(Front front, Offensive active, WarAggressiveness tempo)
    {
        if (front.Aggressiveness == tempo) return;
        front.Aggressiveness = tempo;
        if (active == null || active.Phase != WarOffensivePhase.BuildUp) return;
        float duration = BuildUpDurationFor(tempo);
        active.BuildUpRemainingS = duration * (1f - active.Progress);
        offensiveTimers[active.Id] = duration * active.Progress;
    }

    internal void CancelOperation(WarModel model, Offensive active)
    {
        offensiveTimers.Remove(active.Id);
        model.RemoveOffensive(active.Id);
        RequestReview(active.Side);
    }

    internal static bool HasCapacity(WarModel model, byte side)
    {
        float capacity = model.EvaluateStat(WarEffectTargetKind.Side, side, "max_offensives", 1f, out _);
        return CountSideOffensives(model, side) < (int)MathF.Round(Math.Clamp(capacity, 1f, 3f));
    }

    internal void RequestObjective(WarModel model, Front front, Offensive active, int[] path)
    {
        // Retarget a funded operation without paying twice. Regrouping still owns its
        // slot until cooldown ends. The standing order survives both kinds of wait.
        if (active != null)
        {
            if (active.Phase == WarOffensivePhase.Exhausted || active.Phase == WarOffensivePhase.Cooldown) return;
            CancelOperation(model, active);
        }
        else
        {
            if (!HasCapacity(model, front.Side) || WarTheaterRules.IsFrontPlanFrozen(model, front.Id)) return;
            if (!model.TryGetPool(front.Side, out _))
                model.SetPool(front.Side, new Pool(WarSupplyLogic.StartingPoolBalance, WarSupplyLogic.ComputeIncomePerMin(model, front.Side), 0f));
            if (!WarSupplyLogic.TrySpendPool(model, front.Side, WarSupplyLogic.OffensiveLaunchCost)) return;
        }
        StartOperation(model, front, path);
    }

    private Offensive StartOperation(WarModel model, Front front, int[] path)
    {
        front.Posture = WarPosture.Attack;
        int id = AllocateOffensiveId(model.Offensives);
        var operation = new Offensive(id, front.Side, front.Id, path, WarOffensivePhase.BuildUp,
            0f, BuildUpDurationFor(front.Aggressiveness), front.Directive.AirAssault);
        ReassignStrikeRegiments(model, front.Side, front, pinnedRegiments);
        offensiveTimers[id] = 0f;
        model.UpsertOffensive(operation);
        return operation;
    }

    public float BuildUpDurationFor(WarAggressiveness aggr) => aggr switch
    {
        WarAggressiveness.Careful => BuildUpDurationS * 1.4f,
        WarAggressiveness.Rush => BuildUpDurationS * 0.6f,
        _ => BuildUpDurationS,
    };

    public void Tick(
        WarModel model,
        IReadOnlyList<WarUnitInput> units,
        float dtSeconds,
        bool applyDomainCombat = false,
        Action<Offensive, Front> requestOpsForPlan = null,
        bool living = true)
    {
        if (model == null || !model.HasGraph) return;
        float dt = float.IsFinite(dtSeconds) && dtSeconds > 0f ? dtSeconds : 0f;
        float nextTime = model.GameTime + dt;
        model.TickEffects(nextTime);

        // Not living (read-only war): the model follows the battle and fills the OPS pools; nobody plans, spends or moves.
        int revBefore = model.Revision;
        if (living)
        {
            WarTheaterRules.EnsureFrontCommanders(model);
            WarTheaterRules.TickGeneralTransits(model, dt);
        }
        WarReconIntel.DecayRecon(model, dt);
        WarTheaterRules.TickWorldEvents(model);
        WarSupplyLogic.TickSupplyAndPools(model, dt);
        WarTheaterRules.TickTrenches(model, dt);
        if (living) TickFocusAndEconomy(model, dt);
        SyncRegiments(model, units);
        bool changed = false;
        if (living)
        {
            changed |= UpdateReadiness(model, dt);
            changed |= TrySpendReplacements(model);
            changed |= AdvanceOffensives(model, dt, applyDomainCombat);
            changed |= ResolveObjectives(model);
            changed |= RunAiPlanners(model, requestOpsForPlan);
            WarTheaterRules.TickContracts(model);
        }
        changed |= UpdateFrontSentences(model);
        if (changed && model.Revision == revBefore)
            model.MarkGeometryDirty();
    }

    private void TickFocusAndEconomy(WarModel model, float dt)
    {
        CollectActiveSides(model, activeSides);
        for (int i = 0; i < activeSides.Count; i++)
        {
            byte side = activeSides[i];
            WarFocusTree.TickFocus(model, side, dt);
            WarEconomyModel.TickSide(model, side, dt, advanceFundsLocally: true);
        }
    }

    public void SyncRegiments(WarModel model, IReadOnlyList<WarUnitInput> units)
    {
        if (model == null || !model.HasGraph) return;
        unitScratch.Clear();
        if (units != null)
        {
            for (int i = 0; i < units.Count; i++)
            {
                WarUnitInput u = units[i];
                if (u.Side != 0 && float.IsFinite(u.X) && float.IsFinite(u.Z))
                    unitScratch.Add(u);
            }
        }

        unitScratch.Sort((a, b) =>
        {
            int c = a.Side.CompareTo(b.Side);
            if (c != 0) return c;
            c = a.RoleHint.CompareTo(b.RoleHint);
            if (c != 0) return c;
            return a.UnitId.CompareTo(b.UnitId);
        });

        // Bucket by (Side, RoleHint, NearestZoneId) and split into bounded chunks of MaxUnitsPerRegiment.
        nextRegiments.Clear();
        var oldRegiments = model.Regiments;
        usedOldIdsScratch.Clear();
        foreach (List<WarUnitInput> existingList in groupScratch.Values)
        {
            existingList.Clear();
            if (groupListPool.Count < 64) groupListPool.Push(existingList);
        }
        groupScratch.Clear();

        for (int i = 0; i < unitScratch.Count; i++)
        {
            WarUnitInput u = unitScratch[i];
            int zoneId = FindNearestZoneId(model, u.Side, u.X, u.Z);
            var key = (u.Side, u.RoleHint, zoneId);
            if (!groupScratch.TryGetValue(key, out List<WarUnitInput> list))
            {
                list = groupListPool.Count > 0 ? groupListPool.Pop() : new List<WarUnitInput>(MaxUnitsPerRegiment);
                groupScratch.Add(key, list);
            }
            list.Add(u);
        }

        sortedKeysScratch.Clear();
        foreach ((byte Side, WarRegimentRole Role, int ZoneId) key in groupScratch.Keys)
            sortedKeysScratch.Add(key);
        sortedKeysScratch.Sort((a, b) =>
        {
            int c = a.Side.CompareTo(b.Side);
            if (c != 0) return c;
            c = a.Role.CompareTo(b.Role);
            if (c != 0) return c;
            return a.ZoneId.CompareTo(b.ZoneId);
        });

        for (int k = 0; k < sortedKeysScratch.Count; k++)
        {
            var key = sortedKeysScratch[k];
            List<WarUnitInput> list = groupScratch[key];
            for (int offset = 0; offset < list.Count; offset += MaxUnitsPerRegiment)
            {
                int count = Math.Min(MaxUnitsPerRegiment, list.Count - offset);
                var unitIds = new int[count];
                float sumX = 0f;
                float sumZ = 0f;
                for (int j = 0; j < count; j++)
                {
                    WarUnitInput u = list[offset + j];
                    unitIds[j] = u.UnitId;
                    sumX += u.X;
                    sumZ += u.Z;
                }
                float cx = sumX / count;
                float cz = sumZ / count;

                Regiment prev = MatchPreviousRegiment(oldRegiments, usedOldIdsScratch, key.Side, key.Role, key.ZoneId, unitIds);
                int regId = prev != null ? prev.Id : AllocateRegimentId(oldRegiments);
                if (prev != null) usedOldIdsScratch.Add(prev.Id);

                int frontId = PickAssignedFront(model, key.Side, prev, cx, cz, pinnedRegiments);
                float eta = ComputeFrontEta(model, frontId, cx, cz);
                float readiness = prev != null ? prev.Readiness : 0.85f;
                int targetFrontId = frontId;

                nextRegiments.Add(new Regiment(regId, key.Side, frontId, key.Role, readiness, key.ZoneId, targetFrontId, eta, unitIds));
            }
        }

        ApplyRegimentList(model, nextRegiments);
    }

    private int AllocateRegimentId(IReadOnlyList<Regiment> existing)
    {
        while (true)
        {
            int candidate = nextRegimentId++; bool collision = false;
            for (int i = 0; i < existing.Count; i++) if (existing[i].Id == candidate) { collision = true; break; }
            if (!collision) for (int i = 0; i < nextRegiments.Count; i++) if (nextRegiments[i].Id == candidate) { collision = true; break; }
            if (!collision) return candidate;
        }
    }

    private static Regiment MatchPreviousRegiment(IReadOnlyList<Regiment> oldRegiments, HashSet<int> usedIds, byte side, WarRegimentRole role, int zoneId, int[] unitIds)
    {
        Regiment best = null; int bestScore = 0;
        for (int i = 0; i < oldRegiments.Count; i++)
        {
            Regiment r = oldRegiments[i];
            if (usedIds.Contains(r.Id) || r.Side != side || r.Role != role) continue;
            int score = CountOverlap(r.UnitIds, unitIds) * 10 + (r.ZoneId == zoneId ? 1 : 0);
            if (score > bestScore) { bestScore = score; best = r; }
        }
        return best;
    }

    private static int CountOverlap(int[] a, int[] b)
    {
        if (a == null || b == null) return 0;
        int hits = 0;
        for (int i = 0; i < a.Length; i++) for (int j = 0; j < b.Length; j++) if (a[i] == b[j]) { hits++; break; }
        return hits;
    }

    private void ApplyRegimentList(WarModel model, List<Regiment> target)
    {
        var current = model.Regiments;
        for (int i = current.Count - 1; i >= 0; i--)
        {
            int id = current[i].Id; bool keep = false;
            for (int j = 0; j < target.Count; j++) if (target[j].Id == id) { keep = true; break; }
            if (!keep) { pinnedRegiments.Remove(id); model.RemoveRegiment(id); }
        }
        for (int i = 0; i < target.Count; i++)
        {
            Regiment next = target[i], existing = FindRegiment(model.Regiments, next.Id);
            if (existing == null || !SameRegimentLayout(existing, next)) model.UpsertRegiment(next);
        }
    }

    private static Regiment FindRegiment(IReadOnlyList<Regiment> list, int id)
    { for (int i = 0; i < list.Count; i++) if (list[i].Id == id) return list[i]; return null; }

    private static bool SameRegimentLayout(Regiment a, Regiment b)
    {
        if (a.Side != b.Side || a.FrontId != b.FrontId || a.Role != b.Role || a.ZoneId != b.ZoneId ||
            a.TargetFrontId != b.TargetFrontId || MathF.Abs(a.EtaSeconds - b.EtaSeconds) > 0.5f || a.UnitIds.Length != b.UnitIds.Length)
            return false;
        for (int i = 0; i < a.UnitIds.Length; i++) if (a.UnitIds[i] != b.UnitIds[i]) return false;
        return true;
    }

    private static bool UpdateReadiness(WarModel model, float dt)
    {
        if (dt <= 0f) return false;
        bool changed = false; var regs = model.Regiments; var offs = model.Offensives;
        for (int i = 0; i < regs.Count; i++)
        {
            Regiment r = regs[i]; bool attacking = false;
            for (int o = 0; o < offs.Count; o++)
            {
                Offensive off = offs[o];
                if (off.Side == r.Side && off.FrontId == r.FrontId && off.Phase == WarOffensivePhase.Attack)
                {
                    Front front = WarOrders.FindSideFront(model, r.Side, r.FrontId);
                    attacking = front != null && CommittedToOperation(model, front, r) &&
                        !WarTheaterRules.IsFrontPlanFrozen(model, front.Id) &&
                        WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front) >= WarSupplyLogic.StallSupplyThreshold;
                    break;
                }
            }
            float supply = model.TryGetZone(r.ZoneId, out Zone z) ? z.Supply : 0.7f;
            float delta = attacking ? -AttackDrainPerSec * dt : IdleReadinessPerSec * (0.25f + 0.75f * supply) * dt;
            float sideScale = model.EvaluateStat(WarEffectTargetKind.Side, r.Side, "readiness", 1f, out bool sideFrozen);
            bool frontFrozen = false;
            float frontScale = r.FrontId != 0 ? model.EvaluateStat(WarEffectTargetKind.Front, r.FrontId, "readiness", 1f, out frontFrozen) : 1f;
            float regScale = model.EvaluateStat(WarEffectTargetKind.Regiment, r.Id, "readiness", 1f, out bool regFrozen);
            if (sideFrozen || frontFrozen || regFrozen) continue;
            float rate = Math.Clamp(sideScale * frontScale * regScale, 0.1f, 3f);
            float next = Zone.Clamp01(delta >= 0f ? r.Readiness + delta * rate : r.Readiness + delta / MathF.Sqrt(rate));
            if (MathF.Abs(next - r.Readiness) > 1e-4f) { r.Readiness = next; changed = true; }
        }
        return changed;
    }

    private bool AdvanceOffensives(WarModel model, float dt, bool applyDomainCombat)
    {
        var offs = model.Offensives;
        if (offs.Count == 0) return false;
        bool changed = false;
        for (int i = offs.Count - 1; i >= 0; i--)
        {
            Offensive off = offs[i]; SidePlannerState st = GetSideState(off.Side);
            Front front = WarOrders.FindSideFront(model, off.Side, off.FrontId);
            if (front == null || (!front.Directive.AllowsOffensive && off.Phase != WarOffensivePhase.Cooldown))
            {
                CancelOperation(model, off);
                changed = true;
                continue;
            }
            if ((off.Phase == WarOffensivePhase.Attack || off.Phase == WarOffensivePhase.BuildUp) &&
                ArePathObjectivesCaptured(model, off))
            {
                off.Phase = WarOffensivePhase.Cooldown;
                off.Progress = 1f;
                off.BuildUpRemainingS = CooldownDurationS;
                offensiveTimers[off.Id] = 0f;
                changed = true;
                continue;
            }
            offensiveTimers.TryGetValue(off.Id, out float phaseTimer);
            switch (off.Phase)
            {
                case WarOffensivePhase.BuildUp:
                    if ((front != null && !front.ExecutePlan) || WarTheaterRules.IsFrontPlanFrozen(model, off.FrontId) || WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front) < WarSupplyLogic.StallSupplyThreshold) break;
                    MaybeInvokeAiOps(model, st, off);
                    off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt);
                    float buildDur = MathF.Max(1f, BuildUpDurationFor(front != null ? front.Aggressiveness : WarAggressiveness.Balanced));
                    off.Progress = Zone.Clamp01(1f - (off.BuildUpRemainingS / buildDur));
                    offensiveTimers[off.Id] = phaseTimer += dt; changed = true;
                    if (off.BuildUpRemainingS <= 0f)
                    {
                        if (CanLaunchOffensive(model, off, front)) { off.Phase = WarOffensivePhase.Attack; off.Progress = 0f; offensiveTimers[off.Id] = 0f; }
                        else if (phaseTimer >= buildDur + BuildUpStallTimeoutS)
                        { off.Phase = WarOffensivePhase.Exhausted; off.BuildUpRemainingS = ExhaustedDurationS; offensiveTimers[off.Id] = 0f; }
                    }
                    break;
                case WarOffensivePhase.Attack:
                    if ((front != null && !front.ExecutePlan) || WarTheaterRules.IsFrontPlanFrozen(model, off.FrontId)) break;
                    float atkSupply = WarSupplyLogic.GetOffensiveSupplyFactor(model, off, front);
                    if (atkSupply < WarSupplyLogic.StallSupplyThreshold) break;
                    MaybeInvokeAiOps(model, st, off);
                    float effDt = dt * Math.Clamp(atkSupply, 0.5f, 1.2f);
                    offensiveTimers[off.Id] = phaseTimer += effDt; changed = true;
                    if (applyDomainCombat) ApplyOffensiveCombat(model, off, effDt);
                    float strikeReadiness = AverageFrontStrikeReadiness(model, off.Side, off.FrontId);
                    if (ArePathObjectivesCaptured(model, off))
                    { off.Phase = WarOffensivePhase.Cooldown; off.Progress = 1f; off.BuildUpRemainingS = CooldownDurationS; offensiveTimers[off.Id] = 0f; }
                    else if (strikeReadiness <= ExhaustedReadinessThreshold || phaseTimer >= AttackMaxDurationS)
                    {
                        off.Phase = WarOffensivePhase.Exhausted; off.BuildUpRemainingS = ExhaustedDurationS; offensiveTimers[off.Id] = 0f;
                    }
                    else off.Progress = Zone.Clamp01(phaseTimer / MathF.Max(1f, AttackMaxDurationS));
                    break;
                case WarOffensivePhase.Exhausted:
                    off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt); changed = true;
                    if (off.BuildUpRemainingS <= 0f) { off.Phase = WarOffensivePhase.Cooldown; off.BuildUpRemainingS = CooldownDurationS; offensiveTimers[off.Id] = 0f; }
                    break;
                case WarOffensivePhase.Cooldown:
                    off.BuildUpRemainingS = MathF.Max(0f, off.BuildUpRemainingS - dt); changed = true;
                    if (off.BuildUpRemainingS <= 0f)
                    { offensiveTimers.Remove(off.Id); model.RemoveOffensive(off.Id); st.NextPlanAt = MathF.Min(st.NextPlanAt, model.GameTime + 1f); }
                    break;
            }
        }
        return changed;
    }

    private bool ResolveObjectives(WarModel model)
    {
        bool changed = false;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front front = model.Fronts[i];
            WarDirective plan = front.Directive;
            if (plan.Intent != WarIntent.Secure ||
                (model.TryGetZone(plan.ObjectiveId, out Zone zone) && zone.Owner != front.Side)) continue;
            Offensive active = WarOrders.ActiveOperation(model, front);
            if (active != null && active.Phase != WarOffensivePhase.Cooldown) CancelOperation(model, active);
            plan.Intent = WarIntent.Hold;
            plan.ObjectiveId = 0;
            plan.AirAssault = false;
            front.Directive = plan;
            front.Posture = WarPosture.Hold;
            changed = true;
        }
        return changed;
    }

    private bool RunAiPlanners(WarModel model, Action<Offensive, Front> requestOpsForPlan)
    {
        bool changed = false;
        CollectActiveSides(model, activeSides);
        for (int s = 0; s < activeSides.Count; s++)
        {
            byte side = activeSides[s];
            SidePlannerState st = GetSideState(side);
            if (!IsPlayerSeated(side))
            {
                changed |= RunAiFocusAndProduction(model, side, st, deficitScratch);
                changed |= RunAiDoctrineSelection(model, side, st);
                changed |= RunAiGeneralAssignments(model, side, st);
                changed |= RunAiBrigadeMissions(model, side);
            }

            if (model.GameTime < st.NextPlanAt) continue;
            bool plannedAny = false;
            while (HasCapacity(model, side))
            {
                if (!WarSupplyLogic.CanAfford(model, side, WarSupplyLogic.OffensiveLaunchCost) ||
                    !TryPickBestPlan(model, side, out Front front, out int[] path) ||
                    !WarSupplyLogic.TrySpendPool(model, side, WarSupplyLogic.OffensiveLaunchCost)) break;
                Offensive offensive = StartOperation(model, front, path);
                MaybeInvokeAiOps(model, st, offensive);
                plannedAny = changed = true;
                requestOpsForPlan?.Invoke(offensive, front);
            }
            st.NextPlanAt = model.GameTime + (plannedAny ? PlanIntervalS : 5f);
        }
        return changed;
    }

    private static bool RunAiDoctrineSelection(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextDoctrineAt) return false;
        st.NextDoctrineAt = model.GameTime + 45f;
        if (model.GetDoctrine(side) != WarDoctrine.None) return false;

        int ownZones = 0, enemyZones = 0, ownFronts = 0;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            byte o = model.Zones[i].Owner;
            if (o == side) ownZones++;
            else if (o != 0) enemyZones++;
        }
        for (int i = 0; i < model.Fronts.Count; i++)
            if (model.Fronts[i].Side == side && !model.Fronts[i].IsFallbackLine) ownFronts++;

        WarDoctrine pick = ownZones < enemyZones
            ? WarDoctrine.Fortress
            : ownFronts >= 2 ? WarDoctrine.TotalWar : WarDoctrine.ShadowWar;
        return WarTheaterRules.SetDoctrine(model, side, pick).Accepted;
    }

    private static bool RunAiGeneralAssignments(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextGeneralPlanAt) return false;
        st.NextGeneralPlanAt = model.GameTime + 15f;
        bool changed = false;

        // 1. Attach an unassigned Theater HQ officer if none holds Theater HQ.
        if (!HasGeneralOnPost(model, side, WarGeneralAttachmentKind.TheaterHq, 0))
        {
            WarGeneral hqOfficer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.TheaterHq);
            if (hqOfficer != null && WarTheaterRules.AssignGeneral(model, side, hqOfficer.Id, WarGeneralAttachmentKind.TheaterHq, 0).Accepted)
                changed = true;
        }

        // 2. Attach unassigned Front officers to uncovered fronts.
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Side != side || f.IsFallbackLine || f.AssignedGeneralId != 0) continue;
            WarGeneral frontOfficer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.Front);
            if (frontOfficer == null) break;
            if (WarTheaterRules.AssignGeneral(model, side, frontOfficer.Id, WarGeneralAttachmentKind.Front, f.Id).Accepted)
                changed = true;
        }

        // 3. Attach Factory / City specialists to owned factories and frontline towns.
        WarGeneral facOfficer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.Factory);
        if (facOfficer != null)
        {
            for (int i = 0; i < model.Zones.Count; i++)
            {
                Zone z = model.Zones[i];
                if (z.Owner != side || z.Kind != WarZoneKind.Factory) continue;
                if (HasGeneralOnPost(model, side, WarGeneralAttachmentKind.Factory, z.Id)) continue;
                if (WarTheaterRules.AssignGeneral(model, side, facOfficer.Id, WarGeneralAttachmentKind.Factory, z.Id).Accepted)
                    changed = true;
                break;
            }
        }

        WarGeneral cityOfficer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.City);
        if (cityOfficer != null)
        {
            for (int i = 0; i < model.Zones.Count; i++)
            {
                Zone z = model.Zones[i];
                if (z.Owner != side || (z.Kind != WarZoneKind.Town && z.Kind != WarZoneKind.Port)) continue;
                if (HasGeneralOnPost(model, side, WarGeneralAttachmentKind.City, z.Id)) continue;
                if (WarTheaterRules.AssignGeneral(model, side, cityOfficer.Id, WarGeneralAttachmentKind.City, z.Id).Accepted)
                    changed = true;
                break;
            }
        }

        return changed;
    }

    private static bool RunAiBrigadeMissions(WarModel model, byte side)
    {
        bool changed = false;
        Front primaryFront = null;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Side != side || f.IsFallbackLine) continue;
            if (primaryFront == null || f.Directive.Priority == WarPriority.Main)
                primaryFront = f;
        }
        if (primaryFront == null) return false;

        for (int i = 0; i < model.Brigades.Count; i++)
        {
            Brigade b = model.Brigades[i];
            if (b.Side != side || b.HasMicroOrder || b.Mission == WarBrigadeMission.MicroOverride) continue;
            if (b.Mission == WarBrigadeMission.Reserve && b.FrontId == 0)
            {
                b.FrontId = primaryFront.Id;
                b.Mission = b.Template == WarBrigadeTemplate.ShoradSam || b.Template == WarBrigadeTemplate.UrbanAssault
                    ? WarBrigadeMission.Garrison
                    : WarBrigadeMission.Frontline;
                if (b.Mission == WarBrigadeMission.Garrison && primaryFront.HqZoneId != 0)
                    b.TargetZoneId = primaryFront.HqZoneId;
                changed = true;
            }
        }
        return changed;
    }

    private static bool HasGeneralOnPost(WarModel model, byte side, WarGeneralAttachmentKind kind, int targetId)
    {
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side != side || !g.IsAlive || g.AttachmentKind != kind) continue;
            if (kind == WarGeneralAttachmentKind.TheaterHq || g.AttachmentTargetId == targetId) return true;
        }
        return false;
    }

    private static WarGeneral FindUnassignedOfficer(WarModel model, byte side, WarGeneralAttachmentKind preferredRole)
    {
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side == side && g.IsAlive && g.Status == WarGeneralStatus.Ready &&
                g.AttachmentKind == WarGeneralAttachmentKind.Unassigned && g.PreferredRole == preferredRole)
                return g;
        }
        return null;
    }

    private static bool RunAiFocusAndProduction(WarModel model, byte side, SidePlannerState st, Dictionary<string, int> deficits)
    {
        bool changed = false;
        WarSideState sideState = model.GetOrCreateSideState(side);
        if (sideState.Focus.ActiveFocusId == 0)
        {
            int nextFocus = WarFocusTree.PickNextAiFocus(side, sideState.Focus, sideState.Economy);
            if (nextFocus != 0 && WarFocusTree.StartFocus(model, side, nextFocus).Accepted)
                changed = true;
        }

        if (model.GameTime < st.NextEconomyPlanAt)
            return changed;
        st.NextEconomyPlanAt = model.GameTime + 30f;

        WarSideCategoryState prod = sideState.Production;
        WarSideEconomyState econ = sideState.Economy;

        // Check resource bottlenecks first; boost Resources if any material efficiency < 85%.
        float minEff = 1f;
        for (int r = 0; r < econ.Resources.Length; r++)
            if (econ.Resources[r].Efficiency < minEff) minEff = econ.Resources[r].Efficiency;

        // Inspect depleted brigade replacement deficits so AI biases ArmorMech vs SamSupport accordingly.
        WarBrigadeCatalog.ComputeBrigadeDeficits(model, side, deficits);
        int armorDeficit = 0, samDeficit = 0;
        foreach (KeyValuePair<string, int> kv in deficits)
        {
            WarProductionCategory cat = WarCategoryProduction.ClassifyUnit(isAircraft: false, massOrCost: 0f, keyOrCategory: kv.Key);
            if (cat == WarProductionCategory.SamSupport) samDeficit += kv.Value;
            else armorDeficit += kv.Value;
        }

        WarProductionCategory desiredIncrease;
        if (minEff < 0.85f && prod.Points[(int)WarProductionCategory.Resources] < 6)
            desiredIncrease = WarProductionCategory.Resources;
        else if (prod.DamagedFactories > 0 || econ.NetCashflowPerMin < 5f)
            desiredIncrease = WarProductionCategory.Economy;
        else if (armorDeficit > 0 || samDeficit > 0)
            desiredIncrease = armorDeficit >= samDeficit ? WarProductionCategory.ArmorMech : WarProductionCategory.SamSupport;
        else if (CountSideOffensives(model, side) > 0)
            desiredIncrease = prod.Points[(int)WarProductionCategory.ArmorMech] <= prod.Points[(int)WarProductionCategory.LightAir]
                ? WarProductionCategory.ArmorMech
                : WarProductionCategory.LightAir;
        else
            desiredIncrease = prod.Points[(int)WarProductionCategory.SamSupport] < 3
                ? WarProductionCategory.SamSupport
                : WarProductionCategory.HeavyRotaryAir;

        // Keep total points near 14..18 by trimming the largest non-target armament bucket when total >= 16.
        if (prod.TotalPoints() >= 16)
        {
            WarProductionCategory trimCat = desiredIncrease;
            int highest = 1;
            for (int c = 0; c < WarCategoryProduction.CategoryCount; c++)
            {
                if (c == (int)desiredIncrease) continue;
                if (prod.Points[c] > highest)
                {
                    highest = prod.Points[c];
                    trimCat = (WarProductionCategory)c;
                }
            }
            if (trimCat != desiredIncrease && WarCategoryProduction.AdjustPoints(model, side, trimCat, -1).Accepted)
                changed = true;
        }

        if (prod.Points[(int)desiredIncrease] < 6 && WarCategoryProduction.AdjustPoints(model, side, desiredIncrease, 1).Accepted)
            changed = true;

        return changed;
    }

    internal int AllocateOffensiveId(IReadOnlyList<Offensive> existing)
    {
        while (true)
        {
            int candidate = nextOffensiveId++; bool used = false;
            for (int i = 0; i < existing.Count; i++) if (existing[i].Id == candidate) { used = true; break; }
            if (!used) return candidate;
        }
    }

    private static bool TryPickBestPlan(WarModel model, byte side, out Front bestFront, out int[] path)
    {
        bestFront = null; path = Array.Empty<int>();
        float bestScore = float.NegativeInfinity; int bestTargetId = 0;
        for (int f = 0; f < model.Fronts.Count; f++)
        {
            Front front = model.Fronts[f];
            WarDirective plan = front.Directive;
            if (front.Side != side || !front.ExecutePlan || front.IsFallbackLine || !plan.AllowsOffensive || WarTheaterRules.IsFrontPlanFrozen(model, front.Id) ||
                HasSideOffensiveOnFront(model, side, front.Id)) continue;
            // Explicit objectives outrank staff proposals. Priority breaks ties between
            // fronts with the same intent. Never substitute another goal for Secure.
            float priority = (1 - plan.PriorityRank) * 20f;
            if (plan.Intent == WarIntent.Secure)
            {
                int[] route = WarOrders.BuildPathToZone(model, side, front, plan.ObjectiveId);
                if (route.Length > 0 && 150f + priority > bestScore)
                {
                    bestScore = 150f + priority;
                    bestFront = front;
                    bestTargetId = plan.ObjectiveId;
                    path = route;
                }
                continue;
            }
            if (plan.Intent == WarIntent.Advance) priority += 60f;
            for (int l = 0; l < front.LinkIds.Length; l++)
            {
                if (!model.TryGetLink(front.LinkIds[l], out Link link) || !model.TryGetZone(link.ZoneA, out Zone za) || !model.TryGetZone(link.ZoneB, out Zone zb)) continue;
                Zone enemy = za.Owner == side ? zb : (zb.Owner == side ? za : null);
                Zone friendly = za.Owner == side ? za : (zb.Owner == side ? zb : null);
                if (enemy == null || friendly == null || enemy.Owner == side) continue;
                float score = priority + ScoreTargetZone(model, side, enemy, friendly, link);
                if (score > bestScore || (MathF.Abs(score - bestScore) <= 1e-4f && enemy.Id < bestTargetId))
                { bestScore = score; bestFront = front; bestTargetId = enemy.Id; }
            }
        }
        if (bestFront == null || bestTargetId == 0) return false;
        if (bestFront.Directive.Intent != WarIntent.Secure) path = BuildAttackPath(model, side, bestTargetId);
        return path.Length > 0;
    }

    private static float ScoreTargetZone(WarModel model, byte side, Zone enemy, Zone friendly, Link link)
    {
        float kindValue = enemy.Kind switch { WarZoneKind.Airbase => 3.0f, WarZoneKind.Factory => 2.5f, WarZoneKind.Port => 2.0f, WarZoneKind.OpsSite => 1.6f, _ => 1.2f };
        int enemyLinks = 0;
        for (int i = 0; i < enemy.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(enemy.LinkIds[i], out Link adj)) continue;
            if (model.TryGetZone(adj.ZoneA == enemy.Id ? adj.ZoneB : adj.ZoneA, out Zone oz) && oz.Owner != side) enemyLinks++;
        }
        return kindValue + 1.5f * (1f - enemy.Strength) + enemyLinks * 0.35f + (enemyLinks >= 2 ? 0.5f : 0f) + friendly.Strength * 0.8f + link.SupplyFlow * 0.4f;
    }

    internal static int[] BuildAttackPath(WarModel model, byte side, int firstZoneId)
    {
        var path = new List<int>(3) { firstZoneId };
        int curId = firstZoneId;
        for (int hop = 1; hop < 3; hop++)
        {
            if (!model.TryGetZone(curId, out Zone cur)) break;
            int nextId = 0; float best = -1f;
            for (int i = 0; i < cur.LinkIds.Length; i++)
            {
                if (!model.TryGetLink(cur.LinkIds[i], out Link l)) continue;
                int candId = l.ZoneA == curId ? l.ZoneB : l.ZoneA;
                if (path.Contains(candId) || !model.TryGetZone(candId, out Zone cz) || cz.Owner == side) continue;
                float val = (cz.Kind == WarZoneKind.Airbase ? 2f : 1f) + (1f - cz.Strength);
                if (val > best || (MathF.Abs(val - best) <= 1e-4f && candId < nextId)) { best = val; nextId = candId; }
            }
            if (nextId == 0) break;
            path.Add(nextId); curId = nextId;
        }
        return path.ToArray();
    }

    private static void ReassignStrikeRegiments(WarModel model, byte side, Front destination, Dictionary<int, int> pinned)
    {
        // Borrow spare formations only. A holding front, a player transfer, or the
        // last formation covering another front is never silently reassigned.
        if (destination.Directive.Priority == WarPriority.Economy ||
            (destination.Directive.Priority == WarPriority.Normal && HasStrikeOnFront(model.Regiments, side, destination.Id))) return;
        int borrowed = 0;
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Side != side || r.FrontId == destination.Id || r.Role != WarRegimentRole.Strike || pinned.ContainsKey(r.Id)) continue;
            Front source = WarOrders.FindSideFront(model, side, r.FrontId);
            if (source == null || source.Directive.Intent != WarIntent.Auto || source.Directive.Priority == WarPriority.Main ||
                HasSideOffensiveOnFront(model, side, r.FrontId) || source.RegimentIds.Length <= 1) continue;
            r.FrontId = r.TargetFrontId = destination.Id;
            model.SyncRegimentLinksToFronts();
            if (++borrowed >= (destination.Directive.Priority == WarPriority.Main ? 2 : 1)) break;
        }
    }

    internal static void EvaluateTargetCombatModifiers(WarModel model, int targetZoneId, out float atkBonusMult, out float defModMult)
    {
        atkBonusMult = 1f;
        defModMult = 1f;
        if (model == null || targetZoneId == 0) return;

        float oddsMult = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "attack_odds", 1f, out _), 0.5f, 2.5f);
        float strikeAcc = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "strike_accuracy", 0f, out _), -0.35f, 1.0f);
        float recon = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "recon", 0f, out _), 0f, 3f);
        float tracking = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "tracking", 0f, out _), 0f, 3f);
        atkBonusMult = Math.Clamp(oddsMult * (1f + strikeAcc + (recon > 0f ? 0.08f : 0f) + (tracking > 0f ? 0.06f : 0f)), 0.5f, 3.0f);

        float airDef = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "air_defense", 1f, out _), 0.1f, 2.0f);
        float airDefScale = Math.Clamp(0.55f + 0.45f * airDef, 0.55f, 1.5f);
        float earlyWarn = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetZoneId, "early_warning", 0f, out _), 0f, 3f);
        defModMult = Math.Clamp(airDefScale * (earlyWarn > 0f ? 1.15f : 1f), 0.5f, 2.0f);
    }

    private static bool CanLaunchOffensive(WarModel model, Offensive off, Front front)
    {
        WarAggressiveness aggr = front != null ? front.Aggressiveness : WarAggressiveness.Balanced;
        (float minReady, float minOdds) = aggr switch { WarAggressiveness.Careful => (0.75f, 1.20f), WarAggressiveness.Rush => (0.35f, 0.65f), _ => (0.55f, 0.90f) };
        float readiness = AverageFrontStrikeReadiness(model, off.Side, off.FrontId);
        if (readiness < minReady) return false;
        float friendlyStr = 0.01f, enemyStr = 0.01f;
        if (front != null && model.TryGetZone(front.HqZoneId, out Zone hq)) friendlyStr += hq.Strength * (0.5f + readiness);
        if (model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone target))
        {
            EvaluateTargetCombatModifiers(model, target.Id, out float atkBonusMult, out float defModMult);
            friendlyStr *= atkBonusMult;
            enemyStr += target.Strength * defModMult;
        }
        return (friendlyStr / enemyStr) >= minOdds;
    }

    private static void ApplyOffensiveCombat(WarModel model, Offensive off, float dt)
    {
        int targetId = GetCurrentTargetZoneId(model, off);
        if (targetId == 0 || !model.TryGetZone(targetId, out Zone target)) return;
        float attackPower = AverageFrontStrikeReadiness(model, off.Side, off.FrontId);
        EvaluateTargetCombatModifiers(model, targetId, out float opsAtkMult, out float opsDefMult);
        float atkMult = model.EvaluateStat(WarEffectTargetKind.Side, off.Side, "attack_power", 1f, out _)
            * model.EvaluateStat(WarEffectTargetKind.Front, off.FrontId, "attack_power", 1f, out _)
            * opsAtkMult;
        float defMult = model.EvaluateStat(WarEffectTargetKind.Zone, targetId, "defense", 1f, out _)
            * (target.Owner != 0 ? model.EvaluateStat(WarEffectTargetKind.Side, target.Owner, "defense", 1f, out _) : 1f)
            * opsDefMult;
        Front front = FindFront(model, off.FrontId);
        if (front != null)
            for (int l = 0; l < front.LinkIds.Length; l++)
                if (model.TryGetLink(front.LinkIds[l], out Link link) && (link.ZoneA == targetId || link.ZoneB == targetId))
                { defMult *= model.EvaluateStat(WarEffectTargetKind.Link, link.Id, "defense", 1f, out _); break; }
        float ratio = Math.Clamp(atkMult / MathF.Max(0.4f, defMult), 0.35f, 2.5f);
        float effectiveStr = Math.Clamp(model.EvaluateStat(WarEffectTargetKind.Zone, targetId, "strength", target.Strength, out _), 0.05f, 1f);
        float nextDefenderStr = MathF.Max(0.10f, target.Strength - MathF.Max(0.015f, attackPower * 0.03f) * ratio * dt);
        model.UpdateZoneMetrics(targetId, nextDefenderStr, target.Supply);
        model.StepZoneCapture(targetId, off.Side, Math.Clamp((0.45f + attackPower * 0.55f) * ratio, 0.25f, 1f), MathF.Min(nextDefenderStr, effectiveStr), dt);
    }

    private bool UpdateFrontSentences(WarModel model)
    {
        bool changed = false;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            Offensive match = WarOrders.ActiveOperation(model, f);
            string frontLabel = FormatFrontLabel(model, f, f.Id), target = match != null ? GetTargetZoneName(model, match) : string.Empty;
            bool stalled = match != null && (match.Phase == WarOffensivePhase.BuildUp || match.Phase == WarOffensivePhase.Attack) &&
                WarSupplyLogic.GetOffensiveSupplyFactor(model, match, f) < WarSupplyLogic.StallSupplyThreshold;
            string nextSentence = WarTheaterRules.IsFrontPlanFrozen(model, f.Id)
                ? $"{frontLabel} HQ destroyed — plan frozen ({FormatEta(MathF.Max(0f, f.FrozenUntilGameTime - model.GameTime))})"
                : !f.ExecutePlan
                ? $"{frontLabel} · plan paused (standby)"
                : match != null
                ? stalled ? $"{frontLabel} stalled — low supply to {target}" : match.Phase switch
                {
                    WarOffensivePhase.BuildUp when match.BuildUpRemainingS <= 0f => $"{frontLabel} waiting for readiness or better odds at {target}",
                    WarOffensivePhase.BuildUp => $"{frontLabel} building up for {target} ({FormatEta(match.BuildUpRemainingS)})",
                    WarOffensivePhase.Attack => $"{frontLabel} attacking {target}",
                    WarOffensivePhase.Exhausted => $"{frontLabel} regrouping after {target}",
                    _ => $"{frontLabel} holding after {target}",
                }
                : IdlePlan(model, f, frontLabel);
            if (!string.Equals(f.PlanSentence, nextSentence, StringComparison.Ordinal)) { f.PlanSentence = nextSentence; changed = true; }
        }
        return changed;
    }

    private string IdlePlan(WarModel model, Front front, string label)
    {
        WarDirective plan = front.Directive;
        if (plan.Intent == WarIntent.Hold) return $"{label} holding the line";
        if (plan.Intent == WarIntent.Withdraw) return $"{label} falling back";
        string objective = "advance";
        if (plan.Intent == WarIntent.Secure && model.TryGetZone(plan.ObjectiveId, out Zone zone))
        {
            if (WarOrders.BuildPathToZone(model, front.Side, front, zone.Id).Length == 0)
                return $"{label} · route to {zone.Name} lost, choose another objective";
            objective = $"secure {zone.Name}";
        }
        else if (plan.Intent == WarIntent.Auto) return $"{label} · delegated to staff";
        return $"{label} · {objective} · " + WarOrders.LaunchStatus(model, front, null, BuildUpDurationFor(front.Aggressiveness));
    }

    internal static string FormatFrontLabel(WarModel model, Front front, int fallbackFrontId = 0) =>
        front != null && model != null && model.TryGetZone(front.HqZoneId, out Zone hq) && !string.IsNullOrEmpty(hq.Name)
            ? $"{hq.Name} Front" : $"Front {(front != null ? front.Id : fallbackFrontId)}";

    internal static string FormatEta(float seconds) { int s = Math.Max(0, (int)MathF.Ceiling(seconds)); return s >= 60 ? $"{(int)MathF.Ceiling(s / 60f)}m" : $"{s}s"; }

    private static bool TrySpendReplacements(WarModel model)
    {
        bool changed = false;
        for (int rank = 0; rank < 3; rank++)
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Readiness >= 0.35f || !model.TryGetZone(r.ZoneId, out Zone z) || z.Owner != r.Side || z.Supply <= WarSupplyLogic.CutOffSupplyThreshold) continue;
            if ((WarOrders.FindSideFront(model, r.Side, r.FrontId)?.Directive.PriorityRank ?? 1) != rank) continue;
            if (!WarSupplyLogic.TrySpendPool(model, r.Side, WarSupplyLogic.ReplacementCost)) continue;
            r.Readiness = Zone.Clamp01(r.Readiness + WarSupplyLogic.ReplacementReadinessBoost); changed = true;
        }
        return changed;
    }

    private static void MaybeInvokeAiOps(WarModel model, SidePlannerState st, Offensive off)
    {
        if (model.GameTime < st.NextOpsAt) return;
        Front front = WarOrders.FindSideFront(model, off.Side, off.FrontId);
        if (front == null || front.Directive.Support == WarSupport.Manual ||
            (front.Directive.Support == WarSupport.Opening && off.Phase != WarOffensivePhase.BuildUp)) return;
        st.NextOpsAt = model.GameTime + 12f;
        int targetId = GetCurrentTargetZoneId(model, off);
        if (targetId != 0) WarState.InvokeAiOpsPlanner(off.Side, off.FrontId, targetId);
    }

    private static string GetTargetZoneName(WarModel model, Offensive off)
    { int id = GetCurrentTargetZoneId(model, off); return model.TryGetZone(id, out Zone z) && !string.IsNullOrEmpty(z.Name) ? z.Name : $"Zone {id}"; }

    internal static int GetCurrentTargetZoneId(WarModel model, Offensive off)
    {
        for (int i = 0; i < off.PathZoneIds.Length; i++) if (model.TryGetZone(off.PathZoneIds[i], out Zone z) && z.Owner != off.Side) return off.PathZoneIds[i];
        return off.PathZoneIds.Length > 0 ? off.PathZoneIds[off.PathZoneIds.Length - 1] : 0;
    }

    private static bool ArePathObjectivesCaptured(WarModel model, Offensive off)
    {
        for (int i = 0; i < off.PathZoneIds.Length; i++) if (model.TryGetZone(off.PathZoneIds[i], out Zone z) && z.Owner != off.Side) return false;
        return true;
    }

    private static float AverageFrontStrikeReadiness(WarModel model, byte side, int frontId)
    {
        Front front = WarOrders.FindSideFront(model, side, frontId);
        if (front == null) return 0f;
        float sum = 0f;
        int count = 0;
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment r = model.Regiments[i];
            if (r.Side != side || r.FrontId != frontId || !CommittedToOperation(model, front, r)) continue;
            sum += r.Readiness;
            count++;
        }
        return count > 0 ? sum / count : 0.6f;
    }

    internal static bool CommittedToOperation(WarModel model, Front front, Regiment regiment)
    {
        if (front.Directive.Priority == WarPriority.Main || front.RegimentIds.Length <= 1) return true;
        if (regiment.Role == WarRegimentRole.Strike) return true;
        if (front.Directive.Priority == WarPriority.Normal && regiment.Role == WarRegimentRole.Line) return true;

        // Without a strike group use one line formation, or one reserve as a last resort.
        // Keep the choice stable when the simulation reorders regiments.
        for (int i = 0; i < model.Regiments.Count; i++)
        {
            Regiment other = model.Regiments[i];
            if (other.Side != front.Side || other.FrontId != front.Id) continue;
            if (other.Role == WarRegimentRole.Strike ||
                (other.Role == WarRegimentRole.Line && regiment.Role == WarRegimentRole.Reserve) ||
                (other.Role == regiment.Role && other.Id < regiment.Id)) return false;
        }
        return true;
    }

    private static bool HasStrikeOnFront(IReadOnlyList<Regiment> regs, byte side, int frontId)
    {
        for (int i = 0; i < regs.Count; i++)
            if (regs[i].Side == side && regs[i].FrontId == frontId && regs[i].Role == WarRegimentRole.Strike) return true;
        return false;
    }

    private SidePlannerState GetSideState(byte side)
    { if (!sideStates.TryGetValue(side, out SidePlannerState st)) { st = new SidePlannerState(); sideStates[side] = st; } return st; }

    private static void CollectActiveSides(WarModel model, List<byte> sides)
    { sides.Clear(); for (int i = 0; i < model.Fronts.Count; i++) { byte s = model.Fronts[i].Side; if (s != 0 && !sides.Contains(s)) sides.Add(s); } sides.Sort(); }

    private static int CountSideOffensives(WarModel model, byte side)
    { int n = 0; for (int i = 0; i < model.Offensives.Count; i++) if (model.Offensives[i].Side == side) n++; return n; }

    private static bool HasSideOffensiveOnFront(WarModel model, byte side, int frontId)
    { for (int i = 0; i < model.Offensives.Count; i++) if (model.Offensives[i].Side == side && model.Offensives[i].FrontId == frontId) return true; return false; }

    private static Front FindFront(WarModel model, int frontId)
    { for (int i = 0; i < model.Fronts.Count; i++) if (model.Fronts[i].Id == frontId) return model.Fronts[i]; return null; }

    private static int FindNearestZoneId(WarModel model, byte side, float x, float z)
    {
        int bestFriendly = 0, bestAny = 0; float bestFriendlyD2 = float.MaxValue, bestAnyD2 = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            Zone zone = model.Zones[i]; float dx = zone.X - x, dz = zone.Z - z, d2 = dx * dx + dz * dz;
            if (d2 < bestAnyD2) { bestAnyD2 = d2; bestAny = zone.Id; }
            if (zone.Owner == side && d2 < bestFriendlyD2) { bestFriendlyD2 = d2; bestFriendly = zone.Id; }
        }
        return bestFriendly != 0 ? bestFriendly : bestAny;
    }

    private static int PickAssignedFront(WarModel model, byte side, Regiment prev, float x, float z, Dictionary<int, int> pinned)
    {
        if (prev != null && pinned.TryGetValue(prev.Id, out int pinnedFront))
        {
            if (WarOrders.FindSideFront(model, side, pinnedFront) != null) return pinnedFront;
            pinned.Remove(prev.Id);
        }
        if (prev != null && prev.FrontId != 0 && WarOrders.FindSideFront(model, side, prev.FrontId) != null) return prev.FrontId;
        int bestFront = 0; float bestD2 = float.MaxValue;
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i]; if (f.Side != side) continue;
            float d2 = model.TryGetZone(f.HqZoneId, out Zone hq) ? (hq.X - x) * (hq.X - x) + (hq.Z - z) * (hq.Z - z) : 0f;
            d2 *= f.Directive.Priority switch { WarPriority.Main => 0.45f, WarPriority.Economy => 2f, _ => 1f };
            if (d2 < bestD2) { bestD2 = d2; bestFront = f.Id; }
        }
        return bestFront;
    }

    private static float ComputeFrontEta(WarModel model, int frontId, float x, float z)
    {
        Front f = FindFront(model, frontId);
        if (f == null || !model.TryGetZone(f.HqZoneId, out Zone hq)) return 0f;
        float dist = MathF.Sqrt((hq.X - x) * (hq.X - x) + (hq.Z - z) * (hq.Z - z));
        return dist <= hq.RadiusM ? 0f : dist / DefaultMarchSpeedMps;
    }
}
