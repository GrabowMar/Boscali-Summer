using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain;

/// <summary>
/// The staff of every side. It looks at each town for what threatens it, decides who holds which one and which one to
/// take next, and spends what the side earns. A player in the seat takes over as much of that as the orders say.
/// </summary>
internal sealed partial class WarGeneralAi
{
    public const float DefaultPlanIntervalS = 30f;
    public const float DefaultBuildUpDurationS = 20f;
    /// <summary>0 = as long as the way to the town takes.</summary>
    public const float DefaultAttackMaxDurationS = 0f;
    public const float DefaultExhaustedDurationS = 45f;
    public const float DefaultCooldownDurationS = 25f;
    public const float IdleReadinessPerSec = 0.028f;
    public const float ContactDrainPerSec = 0.0015f;
    public const float LossShock = 0.6f;
    public const float ExhaustedReadinessThreshold = 0.18f;
    /// <summary>With this many groups a side can run the second attack that total war allows.</summary>
    private const int TotalWarGroups = 8;

    private sealed class SidePlannerState
    {
        public float NextPlanAt;
        public float NextOpsAt;
        public float NextEconomyPlanAt;
        public float NextGeneralPlanAt = 5f;
        public float NextDoctrineAt = 30f;
        public float NextCareAt;
        /// <summary>Since when the side has looked for its next attack, and the town it has in mind.</summary>
        public float LooksSince;
        public int GoalZoneId;
        /// <summary>A player has just given up the seat.</summary>
        public bool Released;
    }

    private readonly Dictionary<string, int> deficitScratch = new Dictionary<string, int>(16, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<byte, SidePlannerState> sideStates = new Dictionary<byte, SidePlannerState>(4);
    private readonly HashSet<byte> playerSeatedSides = new HashSet<byte>();
    private int nextOffensiveId = 1;

    /// <summary>What a side knows of enemy ground strength around a point (side, x, z, radius), in the units of BattleGroup.Power; NaN = nobody has looked.</summary>
    internal Func<byte, float, float, float, float> KnownEnemyPower;

    /// <summary>What the staff has to tell a side (side, sentence).</summary>
    internal Action<byte, string> Notify;

    public float PlanIntervalS { get; set; } = DefaultPlanIntervalS;
    public float BuildUpDurationS { get; set; } = DefaultBuildUpDurationS;
    public float AttackMaxDurationS { get; set; } = DefaultAttackMaxDurationS;
    public float ExhaustedDurationS { get; set; } = DefaultExhaustedDurationS;
    public float CooldownDurationS { get; set; } = DefaultCooldownDurationS;

    public void Reset()
    {
        sideStates.Clear();
        playerSeatedSides.Clear();
        operations.Clear();
        failedAt.Clear();
        heldBack.Clear();
        records.Clear();
        threatUntil.Clear();
        nextOffensiveId = 1;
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

    /// <summary>Has the staff of a side look at its plans and its groups again with the next tick.</summary>
    internal void RequestReview(byte side)
    {
        SidePlannerState st = GetSideState(side);
        st.NextPlanAt = st.NextCareAt = 0f;
    }

    internal void ChangeTempo(WarObjective objective, Offensive active, WarAggressiveness tempo)
    {
        if (objective.Aggressiveness == tempo) return;
        objective.Aggressiveness = tempo;
        if (active == null || active.Phase != WarOffensivePhase.BuildUp) return;
        active.BuildUpRemainingS = BuildUpDurationFor(tempo) * (1f - active.Progress);
    }

    /// <summary>Room for one more attack: a player has as many as the staff would have with the same groups, and what the doctrine allows.</summary>
    internal static bool HasCapacity(WarModel model, byte side)
    {
        float allowance = model.SideStat(side, "max_offensives");
        int groups = 0;
        for (int i = 0; i < model.Groups.Count; i++)
            if (IsFieldGroup(model, model.Groups[i], side)) groups++;
        int slots = Math.Max((int)MathF.Round(Math.Clamp(allowance, 1f, 3f)), WarAttackRules.AttacksAtATime(groups, allowance));
        return CountSideOffensives(model, side) < slots;
    }

    /// <summary>An attack of the staff's own that has not gone in yet: it makes way for one that the player orders.</summary>
    internal static Offensive StaffAttackInWaiting(WarModel model, byte side)
    {
        for (int i = 0; i < model.Offensives.Count; i++)
        {
            Offensive off = model.Offensives[i];
            if (off.Side == side && off.Phase == WarOffensivePhase.BuildUp &&
                model.FindObjective(side, off.GoalZoneId)?.Directive.Intent != WarIntent.Secure) return off;
        }
        return null;
    }

    public float BuildUpDurationFor(WarAggressiveness aggr) => aggr switch
    {
        WarAggressiveness.Careful => BuildUpDurationS * 1.4f,
        WarAggressiveness.Rush => BuildUpDurationS * 0.6f,
        _ => BuildUpDurationS,
    };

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
        WarReconIntel.DecayRecon(model, dt);
        WarTheaterRules.TickWorldEvents(model);
        WarSupplyLogic.TickSupplyAndPools(model, dt);
        WarTheaterRules.TickTrenches(model, dt);
        // Not living (read-only war): the model follows the battle and fills the OPS pools; nobody plans, spends or moves.
        if (!living) return;

        TickFocusAndEconomy(model, dt);
        bool counters = PruneEmptyGroups(model);
        TrackGroups(model);
        counters |= UpdateReadiness(model, dt);
        counters |= TrySpendReplacements(model);
        bool topology = AdvanceOffensives(model, dt);
        topology |= DropLostCauses(model);
        topology |= RunAiPlanners(model);
        WarTheaterRules.TickContracts(model);
        topology |= UpdateSentences(model);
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
            if (g.Restored) continue; // out of a save: the war service looks for its vehicles first, and drops it itself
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
            if (g.EmptySinceGameTime < 0f)
            {
                g.EmptySinceGameTime = now;
            }
            else if (now - g.EmptySinceGameTime >= EmptyDissolveDelayS)
            {
                model.RemoveGroup(g.Id);
                changed = true;
            }
        }
        return changed;
    }

    private static void TickFocusAndEconomy(WarModel model, float dt)
    {
        List<byte> sides = model.CollectOwners();
        for (int i = 0; i < sides.Count; i++)
        {
            WarFocusTree.TickFocus(model, sides[i], dt);
            WarEconomyModel.TickSide(model, sides[i], dt, advanceFundsLocally: true);
        }
    }

    private bool UpdateReadiness(WarModel model, float dt)
    {
        if (dt <= 0f) return false;
        bool changed = false;
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.AliveCount <= 0) continue;
            GroupRecord rec = RecordOf(g);
            float shock = LossShock * rec.LostShare;
            rec.LostShare = 0f;
            // Attacking under fire tires a group; holding under fire costs it no more than what it loses.
            float delta = g.Activity switch
            {
                WarGroupActivity.Fight or WarGroupActivity.Assault => IsAttacking(model, g) ? -ContactDrainPerSec * dt : 0f,
                WarGroupActivity.Deploy => 0f,
                _ => IdleReadinessPerSec * (0.25f + 0.75f * (model.HomeOf(g)?.Supply ?? 0.75f)) * dt,
            };
            float scale = model.EvaluateStat(WarEffectTargetKind.Side, g.Side, "readiness", 1f, out bool sideFrozen) *
                model.EvaluateStat(WarEffectTargetKind.Objective, WarObjectiveKey.Of(g.Side, g.TargetZoneId), "readiness", 1f, out bool townFrozen) *
                model.EvaluateStat(WarEffectTargetKind.Group, g.Id, "readiness", 1f, out bool groupFrozen);
            if (sideFrozen || townFrozen || groupFrozen) continue;
            float rate = Math.Clamp(scale, 0.1f, 3f);
            float next = Zone.Clamp01((delta >= 0f ? g.Readiness + delta * rate : g.Readiness + delta / MathF.Sqrt(rate)) - shock);
            if (MathF.Abs(next - g.Readiness) <= 1e-3f) continue;
            g.Readiness = next;
            changed = true;
        }
        return changed;
    }

    /// <summary>Buys tired groups back into shape out of the war pool, those of the main effort first.</summary>
    private static bool TrySpendReplacements(WarModel model)
    {
        bool changed = false;
        for (int rank = 0; rank < 3; rank++)
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.AliveCount <= 0 || g.Readiness >= 0.35f || g.Activity is WarGroupActivity.Fight or WarGroupActivity.Assault ||
                (model.FindObjective(g.Side, g.TargetZoneId)?.Directive.PriorityRank ?? 1) != rank ||
                model.HomeOf(g) is not { } home || home.Supply <= WarSupplyLogic.CutOffSupplyThreshold ||
                !WarSupplyLogic.TrySpendPool(model, g.Side, WarSupplyLogic.ReplacementCost)) continue;
            g.Readiness = Zone.Clamp01(g.Readiness + WarSupplyLogic.ReplacementReadinessBoost);
            changed = true;
        }
        return changed;
    }

    /// <summary>An order to take a town out of everyone's reach would stay queued for good; with nobody in the seat the staff takes it back.</summary>
    private bool DropLostCauses(WarModel model)
    {
        bool changed = false;
        for (int i = model.Objectives.Count - 1; i >= 0; i--)
        {
            WarObjective o = model.Objectives[i];
            if (o.Directive.Intent != WarIntent.Secure || IsPlayerSeated(o.Side) || WarOrders.OperationAt(model, o.Side, o.ZoneId) != null ||
                WarOrders.BuildPathToZone(model, o.Side, o.ZoneId, o.Directive.AirAssault).Length > 0) continue;
            o.Directive = default;
            Notify?.Invoke(o.Side, $"Our attack on {ZoneName(model, o.ZoneId)} is dropped: out of reach");
            changed = true;
        }
        if (changed) model.RefreshObjectives();
        return changed;
    }

    private bool RunAiPlanners(WarModel model)
    {
        bool changed = false;
        List<byte> sides = model.CollectOwners();
        for (int s = 0; s < sides.Count; s++)
        {
            byte side = sides[s];
            SidePlannerState st = GetSideState(side);
            if (st.Released)
            {
                st.Released = false;
                TakeOver(model, side);
                changed = true;
            }
            if (!IsPlayerSeated(side))
            {
                changed |= RunAiFocusAndProduction(model, side, st, deficitScratch);
                changed |= RunAiDoctrineSelection(model, side, st);
                changed |= RunAiGeneralAssignments(model, side, st);
            }
            LookAfterGroups(model, side, st);

            if (model.GameTime < st.NextPlanAt) continue;
            bool planned = false;
            while (HasRoomForAttack(model, side) && WarSupplyLogic.CanAfford(model, side, WarSupplyLogic.OffensiveLaunchCost) &&
                TryPickBestPlan(model, side, st, out WarObjective order, out int[] path) &&
                WarSupplyLogic.TrySpendPool(model, side, WarSupplyLogic.OffensiveLaunchCost))
            {
                MaybeInvokeAiOps(model, st, StartOperation(model, order, path));
                planned = changed = true;
            }
            st.NextPlanAt = model.GameTime + (planned ? PlanIntervalS : 5f);
        }
        return changed;
    }

    private bool RunAiDoctrineSelection(WarModel model, byte side, SidePlannerState st)
    {
        if (model.GameTime < st.NextDoctrineAt) return false;
        st.NextDoctrineAt = model.GameTime + 45f;
        if (model.GetDoctrine(side) != WarDoctrine.None) return false;

        int own = 0, enemy = 0;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            if (model.Zones[i].Owner == side) own++;
            else if (model.Zones[i].Owner != 0) enemy++;
        }
        CountGroups(model, side);
        WarDoctrine pick = own < enemy ? WarDoctrine.Fortress : fighting >= TotalWarGroups ? WarDoctrine.TotalWar : WarDoctrine.ShadowWar;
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

        // 2. The field officers to the towns we attack, then to those under threat. One out of the reserve is at his
        //    first post at once; to replace a fallen one, or to leave a quiet town, he has to travel by road.
        for (int rank = 0; rank < 2; rank++)
        for (int i = 0; i < model.Objectives.Count; i++)
        {
            WarObjective o = model.Objectives[i];
            if (o.Side != side || !(rank == 0 ? IsTarget(model, o) : o.Pressed) || model.CommanderAt(side, o.ZoneId) != null) continue;
            WarGeneral officer = FindUnassignedOfficer(model, side, WarGeneralAttachmentKind.Objective) ?? FindOfficerToSpare(model, side);
            if (officer == null) break;
            bool firstPost = officer.AttachmentKind == WarGeneralAttachmentKind.Unassigned && !WarTheaterRules.IsFrozen(model, o);
            changed |= WarTheaterRules.AssignGeneral(model, side, officer.Id, WarGeneralAttachmentKind.Objective, o.ZoneId, instant: firstPost).Accepted;
        }

        // 3. The factory and city specialists to a post of their kind.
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

    private static WarGeneral FindOfficerToSpare(WarModel model, byte side)
    {
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            if (g.Side == side && g.IsAlive && g.Status == WarGeneralStatus.Ready && g.AttachmentKind == WarGeneralAttachmentKind.Objective &&
                model.FindObjective(side, g.AttachmentTargetId) is { Pressed: false } quiet && !IsTarget(model, quiet)) return g;
        }
        return null;
    }

    /// <summary>Whether the side is after this town right now.</summary>
    private static bool IsTarget(WarModel model, WarObjective o) =>
        o.Task == WarObjectiveTask.Seize && WarOrders.OperationAt(model, o.Side, o.ZoneId) is { Phase: WarOffensivePhase.BuildUp or WarOffensivePhase.Attack };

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

        // Inspect depleted Battle Group replacement deficits so AI biases ArmorMech vs SamSupport accordingly.
        WarGroupCatalog.ComputeGroupDeficits(model, side, deficits);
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
        else if (econ.BudgetMarginPerMin < 5f)
            desiredIncrease = WarProductionCategory.Economy;
        else if (armorDeficit > 0 || samDeficit > 0)
            desiredIncrease = armorDeficit >= samDeficit ? WarProductionCategory.ArmorMech : WarProductionCategory.SamSupport;
        // A destroyed factory stays destroyed: it must not outrank the losses for the rest of the war.
        else if (prod.DamagedFactories > 0)
            desiredIncrease = WarProductionCategory.Economy;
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

    /// <summary>What a town is worth to a side with a road into it: what stands there, how weak it is, what lies behind it and where we would come from.</summary>
    private static float WorthOf(WarModel model, byte side, Zone town)
    {
        float kind = town.Kind switch
        {
            WarZoneKind.Airbase => 3f,
            WarZoneKind.Factory => 2.5f,
            WarZoneKind.Port => 2f,
            WarZoneKind.OpsSite => 1.6f,
            _ => 1.2f,
        };
        int behind = 0;
        float way = 0f;
        for (int i = 0; i < town.LinkIds.Length; i++)
        {
            if (!model.TryGetLink(town.LinkIds[i], out Link road) ||
                !model.TryGetZone(road.ZoneA == town.Id ? road.ZoneB : road.ZoneA, out Zone next)) continue;
            if (next.Owner != side) behind++;
            else if (!road.IsSeaOrAirFallback) way = MathF.Max(way, next.Strength * 0.8f + road.SupplyFlow * 0.4f);
        }
        return kind + 1.5f * (1f - town.Strength) + behind * 0.35f + (behind >= 2 ? 0.5f : 0f) + way;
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

        if (model.TryGetZone(targetZoneId, out Zone targetZone) && targetZone.Owner != 0)
        {
            byte opposingSide = targetZone.Owner == 1 ? (byte)2 : (byte)1;
            float slowdown = ModularBaseState.SectorSlowdownFactor(opposingSide, targetZone.X, targetZone.Z);
            if (slowdown > 0f)
            {
                atkBonusMult = Math.Clamp(atkBonusMult * (1f - 0.35f * slowdown), 0.35f, 3.0f);
                defModMult = Math.Clamp(defModMult * (1f + 0.50f * slowdown), 0.5f, 2.5f);
            }
        }
    }

    internal static string FormatEta(float seconds) { int s = Math.Max(0, (int)MathF.Ceiling(seconds)); return s >= 60 ? $"{(int)MathF.Ceiling(s / 60f)}m" : $"{s}s"; }

    private void MaybeInvokeAiOps(WarModel model, SidePlannerState st, Offensive off)
    {
        if (model.GameTime < st.NextOpsAt) return;
        WarSupport support = OrderOf(model, off)?.Directive.Support ?? WarSupport.Manual;
        // Strikes long before the groups are there would only warn the town.
        if (support == WarSupport.Manual || (off.Phase == WarOffensivePhase.BuildUp && off.Assembled < 0.5f) ||
            (support == WarSupport.Opening && off.Phase != WarOffensivePhase.BuildUp)) return;
        st.NextOpsAt = model.GameTime + 12f;
        int targetId = GetCurrentTargetZoneId(model, off);
        if (targetId != 0) WarState.InvokeAiOpsPlanner(off.Side, targetId);
    }

    /// <summary>The first town on an attack's path that is not ours; the last one when all are.</summary>
    internal static int GetCurrentTargetZoneId(WarModel model, Offensive off)
    {
        for (int i = 0; i < off.PathZoneIds.Length; i++)
            if (model.TryGetZone(off.PathZoneIds[i], out Zone z) && z.Owner != off.Side) return z.Id;
        return off.GoalZoneId;
    }

    private static bool IsPathTaken(WarModel model, Offensive off) =>
        !model.TryGetZone(GetCurrentTargetZoneId(model, off), out Zone last) || last.Owner == off.Side;

    private SidePlannerState GetSideState(byte side)
    {
        if (!sideStates.TryGetValue(side, out SidePlannerState st)) sideStates[side] = st = new SidePlannerState();
        return st;
    }

    private static int CountSideOffensives(WarModel model, byte side)
    {
        int n = 0;
        for (int i = 0; i < model.Offensives.Count; i++)
            if (model.Offensives[i].Side == side) n++;
        return n;
    }

    private static string ZoneName(WarModel model, int zoneId) =>
        model.TryGetZone(zoneId, out Zone zone) && !string.IsNullOrEmpty(zone.Name) ? zone.Name : $"Zone {zoneId}";
}
