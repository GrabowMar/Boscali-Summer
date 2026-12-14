using System;
using System.Collections.Generic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

internal sealed class WarSideFocusState
{
    public int ActiveFocusId;
    public float ActiveElapsedSec;
    public ulong CompletedMask;

    public void Reset()
    {
        ActiveFocusId = 0;
        ActiveElapsedSec = 0f;
        CompletedMask = 0UL;
    }
}

internal struct WarFocusModifiers
{
    public float FactoryRateMult;
    public float ResourceYieldPct;
    public float EconomyIncomeMult;
    public float OpsIncomeMult;
    public float OpsCostMult;
    public float ContractPayoutMult;
    public float AttackPowerMult;
    public float DefenseMult;
    public float ReadinessMult;
    public float SupplyMult;
    public float TrenchSpeedMult;
    public float LightAirMult;
    public float HeavyAirMult;
    public float ArmorMechMult;
    public float SamSupportMult;
    public float ManpowerReplenishMult;
    public int ExtraMaxOffensives;

    public static WarFocusModifiers Identity => new WarFocusModifiers
    {
        FactoryRateMult = 1f,
        ResourceYieldPct = 0f,
        EconomyIncomeMult = 1f,
        OpsIncomeMult = 1f,
        OpsCostMult = 1f,
        ContractPayoutMult = 1f,
        AttackPowerMult = 1f,
        DefenseMult = 1f,
        ReadinessMult = 1f,
        SupplyMult = 1f,
        TrenchSpeedMult = 1f,
        LightAirMult = 1f,
        HeavyAirMult = 1f,
        ArmorMechMult = 1f,
        SamSupportMult = 1f,
        ManpowerReplenishMult = 1f,
        ExtraMaxOffensives = 0,
    };
}

internal sealed class WarFocusNodeDef
{
    public int Id;
    public string Code;
    public string Title;
    public string Branch;
    public string Lore;
    public string EffectsSummary;
    public int Col;
    public int Row;
    public int DurationSec;
    public int[] PrereqAll;
    public int[] PrereqAny;
    public int[] ExclusiveWith;

    // Modifiers applied permanently once completed
    public float FactoryRateBonus;
    public float ResourceYieldBonusPct;
    public float EconomyIncomeBonus;
    public float OpsIncomeBonus;
    public float OpsCostDelta;
    public float ContractPayoutBonus;
    public float AttackPowerBonus;
    public float DefenseBonus;
    public float ReadinessBonus;
    public float SupplyBonus;
    public float TrenchSpeedBonus;
    public float LightAirBonus;
    public float HeavyAirBonus;
    public float ArmorMechBonus;
    public float SamSupportBonus;
    public float ManpowerReplenishBonus;
    public int ExtraOffensives;

    // One-time completion grants
    public float SyntheticGrant;
    public float TreasuryGrant;
    public float PoolGrant;
    public float MoraleGrant;
    public int ManpowerGrant;

    // Optional National Spirit unlocked by this focus
    public string SpiritId;
    public string SpiritTitle;
    public string SpiritSummary;
    public byte SpiritTone;
}

internal static class WarFocusTree
{
    public const int FocusCountPerSide = 22;

    private static readonly WarFocusNodeDef[] BdfNodes = BuildBdfTree();
    private static readonly WarFocusNodeDef[] PalaNodes = BuildPalaTree();

    public static WarFocusNodeDef[] GetNodesForSide(byte side) =>
        side == 2 ? PalaNodes : BdfNodes;

    public static WarFocusNodeDef FindNode(byte side, int focusId)
    {
        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        for (int i = 0; i < nodes.Length; i++)
            if (nodes[i].Id == focusId) return nodes[i];
        return null;
    }

    public static bool IsCompleted(ulong mask, int focusId) =>
        focusId >= 1 && focusId <= 64 && (mask & (1UL << (focusId - 1))) != 0UL;

    public static ulong WithCompleted(ulong mask, int focusId) =>
        focusId >= 1 && focusId <= 64 ? (mask | (1UL << (focusId - 1))) : mask;

    public static WarFocusStatus EvaluateNodeStatus(WarSideFocusState state, WarFocusNodeDef node)
    {
        if (state == null || node == null) return WarFocusStatus.Locked;
        if (IsCompleted(state.CompletedMask, node.Id)) return WarFocusStatus.Completed;
        if (state.ActiveFocusId == node.Id) return WarFocusStatus.Active;

        if (node.ExclusiveWith != null)
        {
            for (int i = 0; i < node.ExclusiveWith.Length; i++)
            {
                int exId = node.ExclusiveWith[i];
                if (IsCompleted(state.CompletedMask, exId) || state.ActiveFocusId == exId)
                    return WarFocusStatus.MutuallyExcluded;
            }
        }

        if (node.PrereqAll != null)
        {
            for (int i = 0; i < node.PrereqAll.Length; i++)
                if (!IsCompleted(state.CompletedMask, node.PrereqAll[i]))
                    return WarFocusStatus.Locked;
        }

        if (node.PrereqAny != null && node.PrereqAny.Length > 0)
        {
            bool any = false;
            for (int i = 0; i < node.PrereqAny.Length; i++)
            {
                if (IsCompleted(state.CompletedMask, node.PrereqAny[i]))
                {
                    any = true;
                    break;
                }
            }
            if (!any) return WarFocusStatus.Locked;
        }

        return WarFocusStatus.Available;
    }

    public static WarOrderResult StartFocus(WarModel model, byte side, int focusId)
    {
        if (model == null || side == 0)
            return new WarOrderResult(false, "Focus tree unavailable");
        WarFocusNodeDef node = FindNode(side, focusId);
        if (node == null)
            return new WarOrderResult(false, "Unknown focus");

        WarSideState sideState = model.GetOrCreateSideState(side);
        WarSideFocusState focus = sideState.Focus;
        if (focus.ActiveFocusId != 0)
        {
            WarFocusNodeDef active = FindNode(side, focus.ActiveFocusId);
            return new WarOrderResult(false, $"Already pursuing {active?.Title ?? "a focus"}");
        }

        WarFocusStatus status = EvaluateNodeStatus(focus, node);
        switch (status)
        {
            case WarFocusStatus.Completed:
                return new WarOrderResult(false, $"{node.Title} already completed");
            case WarFocusStatus.MutuallyExcluded:
                return new WarOrderResult(false, $"{node.Title} locked by mutually exclusive branch");
            case WarFocusStatus.Locked:
                return new WarOrderResult(false, $"Prerequisites not met for {node.Title}");
        }

        focus.ActiveFocusId = node.Id;
        focus.ActiveElapsedSec = 0f;
        model.MarkDirty();
        return new WarOrderResult(true, $"Focus started: {node.Title} ({node.DurationSec}s)");
    }

    public static bool TickFocus(WarModel model, byte side, float dtSeconds)
    {
        if (model == null || side == 0 || dtSeconds <= 0f) return false;
        WarSideState st = model.GetOrCreateSideState(side);
        WarSideFocusState focus = st.Focus;
        if (focus.ActiveFocusId == 0) return false;

        WarFocusNodeDef node = FindNode(side, focus.ActiveFocusId);
        if (node == null)
        {
            focus.ActiveFocusId = 0;
            focus.ActiveElapsedSec = 0f;
            return true;
        }

        focus.ActiveElapsedSec += dtSeconds;
        if (focus.ActiveElapsedSec < node.DurationSec)
            return false;

        CompleteFocus(model, side, st, node);
        return true;
    }

    private static void CompleteFocus(WarModel model, byte side, WarSideState st, WarFocusNodeDef node)
    {
        st.Focus.CompletedMask = WithCompleted(st.Focus.CompletedMask, node.Id);
        st.Focus.ActiveFocusId = 0;
        st.Focus.ActiveElapsedSec = 0f;

        if (node.SyntheticGrant > 0f)
            st.Production.SyntheticCapacity += node.SyntheticGrant;
        if (node.ManpowerGrant > 0)
            st.Economy.ManpowerTotal += node.ManpowerGrant;
        if (node.TreasuryGrant > 0f)
            st.Economy.PendingTreasuryGrant += node.TreasuryGrant;
        if (node.PoolGrant > 0f && model.TryGetPool(side, out Pool pool))
        {
            pool.Balance += node.PoolGrant;
            model.SetPool(side, pool);
        }
        if (MathF.Abs(node.MoraleGrant) > 0.01f)
        {
            WarTheaterRules.AdjustMorale(model, side, node.MoraleGrant);
            WarTheaterRules.SyncMoraleEffect(model, side, model.GetMorale(side));
        }

        SyncFocusEffects(model, side, st.Focus.CompletedMask);
        WarCategoryProduction.RecomputeDerivedMetrics(model, side);
        model.MarkDirty();
    }

    public static void SyncFocusEffects(WarModel model, byte side, ulong completedMask)
    {
        if (model == null || side == 0) return;
        string prefix = "focus:side:" + side;
        model.RemoveEffectsBySource(prefix);

        WarFocusModifiers mods = ComputeModifiers(side, completedMask);
        if (MathF.Abs(mods.AttackPowerMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "attack_power", WarEffectOp.Multiply, mods.AttackPowerMult, "Focus: Attack Power");
        if (MathF.Abs(mods.DefenseMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "defense", WarEffectOp.Multiply, mods.DefenseMult, "Focus: Defense");
        if (MathF.Abs(mods.ReadinessMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "readiness", WarEffectOp.Multiply, mods.ReadinessMult, "Focus: Readiness");
        if (MathF.Abs(mods.SupplyMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "supply", WarEffectOp.Multiply, mods.SupplyMult, "Focus: Supply Flow");
        if (MathF.Abs(mods.TrenchSpeedMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "trench_speed", WarEffectOp.Multiply, mods.TrenchSpeedMult, "Focus: Entrench");
        if (MathF.Abs(mods.OpsIncomeMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "pool_income", WarEffectOp.Multiply, mods.OpsIncomeMult, "Focus: OPS Income");
        if (MathF.Abs(mods.OpsCostMult - 1f) > 1e-3f)
            AddFocusEff(model, prefix, side, "ops_cost", WarEffectOp.Multiply, mods.OpsCostMult, "Focus: OPS Cost");
        if (mods.ExtraMaxOffensives > 0)
            AddFocusEff(model, prefix, side, "max_offensives", WarEffectOp.Add, mods.ExtraMaxOffensives, "Focus: Extra Offensive");
    }

    public static WarFocusModifiers ComputeModifiers(byte side, ulong completedMask)
    {
        WarFocusModifiers mods = WarFocusModifiers.Identity;
        // Baseline faction flavor (non-Effect production/manpower traits; combat readiness unaffected at t=0).
        if (side == 2)
        {
            mods.ArmorMechMult += 0.05f;
            mods.ManpowerReplenishMult += 0.05f;
        }
        else
        {
            mods.LightAirMult += 0.05f;
            mods.EconomyIncomeMult += 0.05f;
        }

        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        for (int i = 0; i < nodes.Length; i++)
        {
            WarFocusNodeDef n = nodes[i];
            if (!IsCompleted(completedMask, n.Id)) continue;
            mods.FactoryRateMult += n.FactoryRateBonus;
            mods.ResourceYieldPct += n.ResourceYieldBonusPct;
            mods.EconomyIncomeMult += n.EconomyIncomeBonus;
            mods.OpsIncomeMult += n.OpsIncomeBonus;
            mods.OpsCostMult += n.OpsCostDelta;
            mods.ContractPayoutMult += n.ContractPayoutBonus;
            mods.AttackPowerMult += n.AttackPowerBonus;
            mods.DefenseMult += n.DefenseBonus;
            mods.ReadinessMult += n.ReadinessBonus;
            mods.SupplyMult += n.SupplyBonus;
            mods.TrenchSpeedMult += n.TrenchSpeedBonus;
            mods.LightAirMult += n.LightAirBonus;
            mods.HeavyAirMult += n.HeavyAirBonus;
            mods.ArmorMechMult += n.ArmorMechBonus;
            mods.SamSupportMult += n.SamSupportBonus;
            mods.ManpowerReplenishMult += n.ManpowerReplenishBonus;
            mods.ExtraMaxOffensives += n.ExtraOffensives;
        }

        mods.OpsCostMult = Math.Clamp(mods.OpsCostMult, 0.45f, 2.0f);
        return mods;
    }

    public static WarFocusTreeView BuildView(WarModel model, byte side)
    {
        if (model == null || side == 0)
            return new WarFocusTreeView { Nodes = Array.Empty<WarFocusNodeView>(), Spirits = Array.Empty<WarNationalSpiritView>() };

        WarSideState st = model.GetOrCreateSideState(side);
        WarSideFocusState focus = st.Focus;
        WarFocusNodeDef[] defs = GetNodesForSide(side);

        var nodeViews = new WarFocusNodeView[defs.Length];
        var spirits = new List<WarNationalSpiritView>(6);

        // Baseline faction spirit so the spirit strip is populated immediately.
        spirits.Add(side == 2
            ? new WarNationalSpiritView { Id = "pala_arsenal", Title = "Continental Arsenal", ModifiersSummary = "+5% Armor/Mech Prod · +5% Manpower Replenish", Tone = 1 }
            : new WarNationalSpiritView { Id = "bdf_republic", Title = "Maritime Republic", ModifiersSummary = "+5% Light Air Prod · +5% Economy Income", Tone = 1 });

        WarFocusNodeDef activeNode = null;
        for (int i = 0; i < defs.Length; i++)
        {
            WarFocusNodeDef d = defs[i];
            WarFocusStatus status = EvaluateNodeStatus(focus, d);
            if (status == WarFocusStatus.Active) activeNode = d;

            nodeViews[i] = new WarFocusNodeView
            {
                Id = d.Id,
                Code = d.Code,
                Title = d.Title,
                Branch = d.Branch,
                Lore = d.Lore,
                EffectsSummary = d.EffectsSummary,
                Col = d.Col,
                Row = d.Row,
                DurationSec = d.DurationSec,
                PrereqAll = d.PrereqAll ?? Array.Empty<int>(),
                PrereqAny = d.PrereqAny ?? Array.Empty<int>(),
                ExclusiveWith = d.ExclusiveWith ?? Array.Empty<int>(),
                Status = status,
            };

            if (status == WarFocusStatus.Completed && !string.IsNullOrEmpty(d.SpiritId))
            {
                spirits.Add(new WarNationalSpiritView
                {
                    Id = d.SpiritId,
                    Title = d.SpiritTitle,
                    ModifiersSummary = d.SpiritSummary,
                    Tone = d.SpiritTone,
                });
            }
        }

        float progress01 = 0f;
        float remainingSec = 0f;
        if (activeNode != null && activeNode.DurationSec > 0)
        {
            progress01 = Math.Clamp(focus.ActiveElapsedSec / activeNode.DurationSec, 0f, 1f);
            remainingSec = MathF.Max(0f, activeNode.DurationSec - focus.ActiveElapsedSec);
        }

        return new WarFocusTreeView
        {
            Side = side,
            ActiveFocusId = focus.ActiveFocusId,
            ActiveFocusTitle = activeNode != null ? activeNode.Title : string.Empty,
            ActiveProgress01 = progress01,
            RemainingSeconds = remainingSec,
            CompletedMask = focus.CompletedMask,
            Nodes = nodeViews,
            Spirits = spirits.ToArray(),
        };
    }

    public static int PickNextAiFocus(byte side, WarSideFocusState state, WarSideEconomyState econ)
    {
        if (side == 0 || state == null || state.ActiveFocusId != 0) return 0;
        WarFocusNodeDef[] nodes = GetNodesForSide(side);
        int bestId = 0;
        float bestScore = float.NegativeInfinity;

        bool lowResources = false;
        if (econ != null && econ.Resources != null)
        {
            for (int r = 0; r < econ.Resources.Length; r++)
                if (econ.Resources[r].TotalSupply < econ.Resources[r].Demand) { lowResources = true; break; }
        }

        for (int i = 0; i < nodes.Length; i++)
        {
            WarFocusNodeDef n = nodes[i];
            if (EvaluateNodeStatus(state, n) != WarFocusStatus.Available) continue;

            // Deterministic priority: Industry/Resources early -> Air/Ground tiers -> Capstones.
            float score = 100f - n.Row * 12f;
            if (string.Equals(n.Branch, "Industry", StringComparison.Ordinal)) score += 16f;
            if (lowResources && n.ResourceYieldBonusPct > 0f) score += 20f;
            if (n.SyntheticGrant > 0f) score += 12f;
            if (n.FactoryRateBonus > 0f) score += 10f;
            score += (FocusCountPerSide - n.Id) * 0.05f;

            if (score > bestScore)
            {
                bestScore = score;
                bestId = n.Id;
            }
        }
        return bestId;
    }

    private static void AddFocusEff(WarModel model, string source, byte side, string stat, WarEffectOp op, float factor, string label) =>
        model.AddOrUpdateEffect(new Effect(model.AllocateEffectId(), source, WarEffectTargetKind.Side, side, stat, op, factor, float.PositiveInfinity, label));

    private static WarFocusNodeDef Node(
        int id, string code, string title, string branch, int col, int row, int durationSec,
        string lore, string effectsSummary,
        int[] prereqAll = null, int[] prereqAny = null, int[] exclusiveWith = null) =>
        new()
        {
            Id = id, Code = code, Title = title, Branch = branch, Col = col, Row = row, DurationSec = durationSec,
            Lore = lore, EffectsSummary = effectsSummary,
            PrereqAll = prereqAll ?? Array.Empty<int>(),
            PrereqAny = prereqAny ?? Array.Empty<int>(),
            ExclusiveWith = exclusiveWith ?? Array.Empty<int>(),
        };

    private static WarFocusNodeDef[] BuildBdfTree()
    {
        var list = new List<WarFocusNodeDef>(22);

        // Industry Branch (Cols 0..1, Rows 0..4) — 7 nodes
        var n1 = Node(1, "BDF-IND-1", "Boscali Rearmament Act", "Industry", 0, 0, 45,
            "Convert coastal shipyards and municipal workshops into war-time defense contractors.",
            "+10% Factory Rate · +$120K Treasury Grant");
        n1.FactoryRateBonus = 0.10f; n1.TreasuryGrant = 120f;
        list.Add(n1);

        var n2 = Node(2, "BDF-IND-2A", "Synthetic Hydro-Refineries", "Industry", 0, 1, 60,
            "Build clean tidal synthesis complexes across the Boscali inner bays.",
            "+1.5 Synthetic Factories · +15% Resource Yield · Spirit: Green Synthetic Grid",
            prereqAll: new[] { 1 }, exclusiveWith: new[] { 3 });
        n2.SyntheticGrant = 1.5f; n2.ResourceYieldBonusPct = 15f;
        n2.SpiritId = "bdf_synth"; n2.SpiritTitle = "Green Synthetic Grid"; n2.SpiritSummary = "+1.5 Synthetic Fac · +15% Resource Yield"; n2.SpiritTone = 1;
        list.Add(n2);

        var n3 = Node(3, "BDF-IND-2B", "Archipelago Strip-Mining", "Industry", 1, 1, 60,
            "Open deep-seam mineral dredgers across outer Boscali islands for immediate raw ore.",
            "+35% Resource Yield · +12% OPS Income · Spirit: Emergency Extraction",
            prereqAll: new[] { 1 }, exclusiveWith: new[] { 2 });
        n3.ResourceYieldBonusPct = 35f; n3.OpsIncomeBonus = 0.12f;
        n3.SpiritId = "bdf_mining"; n3.SpiritTitle = "Emergency Extraction"; n3.SpiritSummary = "+35% Resource Yield · +12% OPS Income"; n3.SpiritTone = 2;
        list.Add(n3);

        var n4 = Node(4, "BDF-IND-3", "Republic Liberty Bonds", "Industry", 0, 2, 55,
            "Underwrite maritime trade bonds to sustain squadron airframe procurement.",
            "+20% Treasury Income · +20% Contract Payouts · +5 Morale",
            prereqAny: new[] { 2, 3 });
        n4.EconomyIncomeBonus = 0.20f; n4.ContractPayoutBonus = 0.20f; n4.MoraleGrant = 5f;
        list.Add(n4);

        var n5 = Node(5, "BDF-IND-4A", "Coastal Arsenal Automation", "Industry", 0, 3, 70,
            "Deploy robotic assembly gantries to double throughput in surviving plants.",
            "+18% Factory Rate · +1.0 Synthetic Factory · Spirit: Automated Dockyards",
            prereqAll: new[] { 4 });
        n5.FactoryRateBonus = 0.18f; n5.SyntheticGrant = 1.0f;
        n5.SpiritId = "bdf_auto"; n5.SpiritTitle = "Automated Dockyards"; n5.SpiritSummary = "+18% Factory Rate · +1.0 Synth Fac"; n5.SpiritTone = 1;
        list.Add(n5);

        var n6 = Node(6, "BDF-IND-4B", "Civilian Guard Conscription", "Industry", 1, 3, 60,
            "Activate coastal reserve registries to expand frontline replacement manpower.",
            "+30% Manpower Replenish · +2,500 Reserve Manpower",
            prereqAll: new[] { 4 });
        n6.ManpowerReplenishBonus = 0.30f; n6.ManpowerGrant = 2500;
        list.Add(n6);

        var n7 = Node(7, "BDF-IND-5", "Total Defense Economy", "Industry", 0, 4, 85,
            "Unify civilian logistics, refineries, and airframe plants under Federal Defense Authority.",
            "+25% Factory Rate · +2.0 Synth Fac · +15% Resource Yield · Spirit: Arsenal of Liberty",
            prereqAll: new[] { 5, 6 });
        n7.FactoryRateBonus = 0.25f; n7.SyntheticGrant = 2.0f; n7.ResourceYieldBonusPct = 15f;
        n7.SpiritId = "bdf_total"; n7.SpiritTitle = "Arsenal of Liberty"; n7.SpiritSummary = "+25% Factory Rate · +15% Yield"; n7.SpiritTone = 1;
        list.Add(n7);

        // Air & EW Branch (Cols 2..3, Rows 0..5) — 8 nodes
        var n8 = Node(8, "BDF-AIR-1", "Joint Air Wing Charter", "Air & EW", 2, 0, 45,
            "Standardize Boscali airbase turnarounds and forward rearming protocols.",
            "+12% Light & Heavy Air Production · +3 Morale");
        n8.LightAirBonus = 0.12f; n8.HeavyAirBonus = 0.12f; n8.MoraleGrant = 3f;
        list.Add(n8);

        var n9 = Node(9, "BDF-AIR-2A", "Agile Interceptor Wing", "Air & EW", 2, 1, 60,
            "Prioritize lightweight fighters and rapid scramble airframes for contested skies.",
            "+20% Light Air Production · +10% Readiness · Spirit: Sky-Shield Scramble",
            prereqAll: new[] { 8 }, exclusiveWith: new[] { 10 });
        n9.LightAirBonus = 0.20f; n9.ReadinessBonus = 0.10f;
        n9.SpiritId = "bdf_skyshield"; n9.SpiritTitle = "Sky-Shield Scramble"; n9.SpiritSummary = "+20% Light Air · +10% Readiness"; n9.SpiritTone = 1;
        list.Add(n9);

        var n10 = Node(10, "BDF-AIR-2B", "Tiltwing & Heavy Strike", "Air & EW", 3, 1, 60,
            "Invest in long-range heavy strike, EW, and rotary expeditionary airframes.",
            "+25% Heavy/Rotary Production · +12% Attack Power · Spirit: Long-Reach Wing",
            prereqAll: new[] { 8 }, exclusiveWith: new[] { 9 });
        n10.HeavyAirBonus = 0.25f; n10.AttackPowerBonus = 0.12f;
        n10.SpiritId = "bdf_longreach"; n10.SpiritTitle = "Long-Reach Wing"; n10.SpiritSummary = "+25% Heavy Air · +12% Attack"; n10.SpiritTone = 1;
        list.Add(n10);

        var n11 = Node(11, "BDF-AIR-3A", "Autonomous Escort Drones", "Air & EW", 2, 2, 65,
            "Integrate loyal-wingman drones into patrol and interdiction sorties.",
            "+15% Light Air Production · +15% Contract Payouts",
            prereqAll: new[] { 9 });
        n11.LightAirBonus = 0.15f; n11.ContractPayoutBonus = 0.15f;
        list.Add(n11);

        var n12 = Node(12, "BDF-AIR-3B", "Medusa Spectrum Dominance", "Air & EW", 3, 2, 65,
            "Coordinate airborne jamming pods with cyber and artillery targeting nets.",
            "-15% OPS Pool Cost · +15% Supply Flow",
            prereqAll: new[] { 10 });
        n12.OpsCostDelta = -0.15f; n12.SupplyBonus = 0.15f;
        list.Add(n12);

        var n13 = Node(13, "BDF-AIR-4", "Boscali Orbital Telemetry", "Air & EW", 2, 3, 75,
            "Link maritime airbases directly into low-orbit SAR and mover-tracking constellations.",
            "+20% OPS Income · -10% OPS Pool Cost · Spirit: Sky-Eye Telemetry",
            prereqAny: new[] { 11, 12 });
        n13.OpsIncomeBonus = 0.20f; n13.OpsCostDelta = -0.10f;
        n13.SpiritId = "bdf_skyeye"; n13.SpiritTitle = "Sky-Eye Telemetry"; n13.SpiritSummary = "+20% OPS Income · -10% OPS Cost"; n13.SpiritTone = 1;
        list.Add(n13);

        var n14 = Node(14, "BDF-AIR-5", "Wild Weasel Suppression", "Air & EW", 2, 4, 75,
            "Train specialized SEAD flights to dismantle enemy SAM corridors ahead of offensives.",
            "+15% Attack Power · +15% Contract Payouts · +40 OPS Pool",
            prereqAll: new[] { 13 });
        n14.AttackPowerBonus = 0.15f; n14.ContractPayoutBonus = 0.15f; n14.PoolGrant = 40f;
        list.Add(n14);

        var n15 = Node(15, "BDF-AIR-6", "Full-Spectrum Air Mastery", "Air & EW", 2, 5, 90,
            "Total aerospace integration across manned fighters, tiltwings, and orbital assets.",
            "+20% All Air Production · +15% Attack Power · +10 Morale · Spirit: Sovereign Skies",
            prereqAll: new[] { 14 });
        n15.LightAirBonus = 0.20f; n15.HeavyAirBonus = 0.20f; n15.AttackPowerBonus = 0.15f; n15.MoraleGrant = 10f;
        n15.SpiritId = "bdf_sovereign"; n15.SpiritTitle = "Sovereign Skies"; n15.SpiritSummary = "+20% All Air · +15% Attack Power"; n15.SpiritTone = 1;
        list.Add(n15);

        // Ground & Defense Branch (Cols 4..5, Rows 0..4) — 7 nodes
        var n16 = Node(16, "BDF-GND-1", "Frontier Logistics Corps", "Ground", 4, 0, 45,
            "Establish coastal highway convoy escorts and forward ammunition dumps.",
            "+12% Supply Flow · +10% Manpower Replenish");
        n16.SupplyBonus = 0.12f; n16.ManpowerReplenishBonus = 0.10f;
        list.Add(n16);

        var n17 = Node(17, "BDF-GND-2", "Combat Sapper Brigades", "Ground", 4, 1, 55,
            "Equip frontline regiments with earthmoving rigs and modular bunker kits.",
            "+25% Trench Speed · +10% Defense",
            prereqAll: new[] { 16 });
        n17.TrenchSpeedBonus = 0.25f; n17.DefenseBonus = 0.10f;
        list.Add(n17);

        var n18 = Node(18, "BDF-GND-3A", "Rapid Mechanized Corps", "Ground", 4, 2, 65,
            "Doctrine built around fast IFV/MBT spearheads exploiting coastal breakthroughs.",
            "+20% Armor/Mech Prod · +15% Attack · +10% Readiness · Spirit: Coastal Spearhead",
            prereqAll: new[] { 17 }, exclusiveWith: new[] { 19 });
        n18.ArmorMechBonus = 0.20f; n18.AttackPowerBonus = 0.15f; n18.ReadinessBonus = 0.10f;
        n18.SpiritId = "bdf_spearhead"; n18.SpiritTitle = "Coastal Spearhead"; n18.SpiritSummary = "+20% Armor · +15% Attack · +10% Ready"; n18.SpiritTone = 1;
        list.Add(n18);

        var n19 = Node(19, "BDF-GND-3B", "Integrated SAM & Bastion", "Ground", 5, 2, 65,
            "Turn every port and ridge into an interlocking radar-guided defensive bastion.",
            "+25% SAM/Support Prod · +25% Defense · +30% Trench · Spirit: Iron Littoral",
            prereqAll: new[] { 17 }, exclusiveWith: new[] { 18 });
        n19.SamSupportBonus = 0.25f; n19.DefenseBonus = 0.25f; n19.TrenchSpeedBonus = 0.30f;
        n19.SpiritId = "bdf_littoral"; n19.SpiritTitle = "Iron Littoral"; n19.SpiritSummary = "+25% SAM · +25% Defense · +30% Trench"; n19.SpiritTone = 1;
        list.Add(n19);

        var n20 = Node(20, "BDF-GND-4A", "Linebreaker Assault Teams", "Ground", 4, 3, 70,
            "Expand theater command staff to coordinate simultaneous multi-front offensives.",
            "+15% Armor/Mech Prod · +10% Attack Power · +1 Max Offensive",
            prereqAll: new[] { 18 });
        n20.ArmorMechBonus = 0.15f; n20.AttackPowerBonus = 0.10f; n20.ExtraOffensives = 1;
        list.Add(n20);

        var n21 = Node(21, "BDF-GND-4B", "Layered Air-Defense Grid", "Ground", 5, 3, 70,
            "Link mobile SPAAGs, medium SAM batteries, and convoy radar pickets.",
            "+20% SAM/Support Prod · +20% Defense · +15% Supply Flow",
            prereqAll: new[] { 19 });
        n21.SamSupportBonus = 0.20f; n21.DefenseBonus = 0.20f; n21.SupplyBonus = 0.15f;
        list.Add(n21);

        var n22 = Node(22, "BDF-GND-5", "Combined Arms Ascendancy", "Ground", 4, 4, 90,
            "Seamless air-ground battle management across every Boscali regiment.",
            "+15% Attack · +15% Defense · +15% Readiness · Spirit: Unified Republic Command",
            prereqAny: new[] { 20, 21 });
        n22.AttackPowerBonus = 0.15f; n22.DefenseBonus = 0.15f; n22.ReadinessBonus = 0.15f;
        n22.SpiritId = "bdf_unified"; n22.SpiritTitle = "Unified Republic Command"; n22.SpiritSummary = "+15% Attack, Defense & Readiness"; n22.SpiritTone = 1;
        list.Add(n22);

        return list.ToArray();
    }

    private static WarFocusNodeDef[] BuildPalaTree()
    {
        var list = new List<WarFocusNodeDef>(22);

        // Industry Branch (Cols 0..1, Rows 0..4) — 7 nodes
        var n1 = Node(1, "PALA-IND-1", "Emergency Five-Year Plan", "Industry", 0, 0, 45,
            "Place heavy machinery combines on round-the-clock wartime quotas.",
            "+12% Factory Rate · +1.0 Synthetic Factory");
        n1.FactoryRateBonus = 0.12f; n1.SyntheticGrant = 1.0f;
        list.Add(n1);

        var n2 = Node(2, "PALA-IND-2A", "Primeva Heavy Foundries", "Industry", 0, 1, 60,
            "Expand standardized steelworks and armored hull lines across inland basins.",
            "+20% Factory Rate · +15% Armor/Mech Prod · Spirit: State Mega-Foundries",
            prereqAll: new[] { 1 }, exclusiveWith: new[] { 3 });
        n2.FactoryRateBonus = 0.20f; n2.ArmorMechBonus = 0.15f;
        n2.SpiritId = "pala_foundries"; n2.SpiritTitle = "State Mega-Foundries"; n2.SpiritSummary = "+20% Factory Rate · +15% Armor Prod"; n2.SpiritTone = 1;
        list.Add(n2);

        var n3 = Node(3, "PALA-IND-2B", "Continental Basin Drilling", "Industry", 1, 1, 60,
            "Tap deep continental oilfields and rare-earth smelters under priority guard.",
            "+40% Resource Yield · +1.5 Synthetic Factories · Spirit: Resource Autarky",
            prereqAll: new[] { 1 }, exclusiveWith: new[] { 2 });
        n3.ResourceYieldBonusPct = 40f; n3.SyntheticGrant = 1.5f;
        n3.SpiritId = "pala_autarky"; n3.SpiritTitle = "Resource Autarky"; n3.SpiritSummary = "+40% Resource Yield · +1.5 Synth Fac"; n3.SpiritTone = 1;
        list.Add(n3);

        var n4 = Node(4, "PALA-IND-3", "Central War Requisition", "Industry", 0, 2, 55,
            "Redirect regional state surpluses directly into Primeva war coffers.",
            "+25% Treasury Income · +$150K Treasury Grant",
            prereqAny: new[] { 2, 3 });
        n4.EconomyIncomeBonus = 0.25f; n4.TreasuryGrant = 150f;
        list.Add(n4);

        var n5 = Node(5, "PALA-IND-4A", "Mobilized Labor Brigades", "Industry", 0, 3, 65,
            "Draft logistical and technical reserve cohorts to sustain high-tempo attrition.",
            "+35% Manpower Replenish · +3,500 Reserve Manpower",
            prereqAll: new[] { 4 });
        n5.ManpowerReplenishBonus = 0.35f; n5.ManpowerGrant = 3500;
        list.Add(n5);

        var n6 = Node(6, "PALA-IND-4B", "Coal-to-Fuel Liquefaction", "Industry", 1, 3, 70,
            "Synthetic fuel and alloy cracking plants immune to coastal blockade.",
            "+2.0 Synthetic Factories · +20% Resource Yield",
            prereqAll: new[] { 4 });
        n6.SyntheticGrant = 2.0f; n6.ResourceYieldBonusPct = 20f;
        list.Add(n6);

        var n7 = Node(7, "PALA-IND-5", "Industrial Juggernaut", "Industry", 0, 4, 85,
            "Full mobilization of the Primeva heartland into an unstoppable war engine.",
            "+25% Factory Rate · +2.5 Synth Fac · +15% Supply · Spirit: Primeva War Machine",
            prereqAll: new[] { 5, 6 });
        n7.FactoryRateBonus = 0.25f; n7.SyntheticGrant = 2.5f; n7.SupplyBonus = 0.15f;
        n7.SpiritId = "pala_juggernaut"; n7.SpiritTitle = "Primeva War Machine"; n7.SpiritSummary = "+25% Factory Rate · +15% Supply"; n7.SpiritTone = 1;
        list.Add(n7);

        // Air & EW Branch (Cols 2..3, Rows 0..5) — 8 nodes
        var n8 = Node(8, "PALA-AIR-1", "Primeva Air Directorate", "Air & EW", 2, 0, 45,
            "Centralize squadron allocations and ruggedized forward strip maintenance.",
            "+12% Light & Heavy Air Production · +3 Morale");
        n8.LightAirBonus = 0.12f; n8.HeavyAirBonus = 0.12f; n8.MoraleGrant = 3f;
        list.Add(n8);

        var n9 = Node(9, "PALA-AIR-2A", "Mass Interceptor Production", "Air & EW", 2, 1, 60,
            "Streamline high-volume Ifrit and Revoker airframe assembly lines.",
            "+22% Light Air Production · +10% Readiness · Spirit: Swarm Interceptor Doctrine",
            prereqAll: new[] { 8 }, exclusiveWith: new[] { 10 });
        n9.LightAirBonus = 0.22f; n9.ReadinessBonus = 0.10f;
        n9.SpiritId = "pala_swarm"; n9.SpiritTitle = "Swarm Interceptor Doctrine"; n9.SpiritSummary = "+22% Light Air · +10% Readiness"; n9.SpiritTone = 1;
        list.Add(n9);

        var n10 = Node(10, "PALA-AIR-2B", "Darkreach Strategic Command", "Air & EW", 3, 1, 60,
            "Form dedicated stealth bomber and heavy rotary strike wings.",
            "+25% Heavy/Rotary Prod · +15% Attack Power · Spirit: Iron Rain Command",
            prereqAll: new[] { 8 }, exclusiveWith: new[] { 9 });
        n10.HeavyAirBonus = 0.25f; n10.AttackPowerBonus = 0.15f;
        n10.SpiritId = "pala_ironrain"; n10.SpiritTitle = "Iron Rain Command"; n10.SpiritSummary = "+25% Heavy Air · +15% Attack Power"; n10.SpiritTone = 2;
        list.Add(n10);

        var n11 = Node(11, "PALA-AIR-3A", "Dispersed Forward Strips", "Air & EW", 2, 2, 65,
            "Operate ruggedized fighters from austere highway and desert runways.",
            "+15% Light Air Production · +15% Contract Payouts",
            prereqAll: new[] { 9 });
        n11.LightAirBonus = 0.15f; n11.ContractPayoutBonus = 0.15f;
        list.Add(n11);

        var n12 = Node(12, "PALA-AIR-3B", "Heavy Electronic Barrage", "Air & EW", 3, 2, 65,
            "Pair ground EW brigades with high-altitude jamming and cyber strikes.",
            "-15% OPS Pool Cost · +20% OPS Income",
            prereqAll: new[] { 10 });
        n12.OpsCostDelta = -0.15f; n12.OpsIncomeBonus = 0.20f;
        list.Add(n12);

        var n13 = Node(13, "PALA-AIR-4", "Primeva ASAT & Signal Shield", "Air & EW", 2, 3, 75,
            "Prioritize anti-satellite batteries and hardened strategic datalinks.",
            "-15% OPS Pool Cost · +20% OPS Income · Spirit: Orbital Denial Grid",
            prereqAny: new[] { 11, 12 });
        n13.OpsCostDelta = -0.15f; n13.OpsIncomeBonus = 0.20f;
        n13.SpiritId = "pala_asat"; n13.SpiritTitle = "Orbital Denial Grid"; n13.SpiritSummary = "+20% OPS Income · -15% OPS Cost"; n13.SpiritTone = 1;
        list.Add(n13);

        var n14 = Node(14, "PALA-AIR-5", "Deep Strike Interdiction", "Air & EW", 2, 4, 75,
            "Target enemy supply hubs and command posts behind the front.",
            "+15% Attack Power · +50 OPS Pool Grant",
            prereqAll: new[] { 13 });
        n14.AttackPowerBonus = 0.15f; n14.PoolGrant = 50f;
        list.Add(n14);

        var n15 = Node(15, "PALA-AIR-6", "Storm-Front Air Dominance", "Air & EW", 2, 5, 90,
            "Overwhelm enemy airspace through relentless sortie volume and heavy strike.",
            "+20% All Air Production · +15% Attack · +10 Morale · Spirit: Red Tempest Air Fleet",
            prereqAll: new[] { 14 });
        n15.LightAirBonus = 0.20f; n15.HeavyAirBonus = 0.20f; n15.AttackPowerBonus = 0.15f; n15.MoraleGrant = 10f;
        n15.SpiritId = "pala_tempest"; n15.SpiritTitle = "Red Tempest Air Fleet"; n15.SpiritSummary = "+20% All Air · +15% Attack Power"; n15.SpiritTone = 1;
        list.Add(n15);

        // Ground & Defense Branch (Cols 4..5, Rows 0..4) — 7 nodes
        var n16 = Node(16, "PALA-GND-1", "Strategic Rail & Convoy Net", "Ground", 4, 0, 45,
            "Harden inland supply corridors and mechanized depot replenishment.",
            "+18% Supply Flow · +10% Manpower Replenish");
        n16.SupplyBonus = 0.18f; n16.ManpowerReplenishBonus = 0.10f;
        list.Add(n16);

        var n17 = Node(17, "PALA-GND-2", "Massed Armor Formations", "Ground", 4, 1, 55,
            "Consolidate heavy tank and mechanized infantry battalions into breakthrough corps.",
            "+15% Armor/Mech Production · +10% Attack Power",
            prereqAll: new[] { 16 });
        n17.ArmorMechBonus = 0.15f; n17.AttackPowerBonus = 0.10f;
        list.Add(n17);

        var n18 = Node(18, "PALA-GND-3A", "Deep Operation Shock Army", "Ground", 4, 2, 65,
            "Unleash relentless multi-axis armored penetrations across contested fronts.",
            "+22% Attack Power · +1 Max Offensive · Spirit: Deep Battle Doctrine",
            prereqAll: new[] { 17 }, exclusiveWith: new[] { 19 });
        n18.AttackPowerBonus = 0.22f; n18.ExtraOffensives = 1;
        n18.SpiritId = "pala_deepbattle"; n18.SpiritTitle = "Deep Battle Doctrine"; n18.SpiritSummary = "+22% Attack · +1 Max Offensive"; n18.SpiritTone = 2;
        list.Add(n18);

        var n19 = Node(19, "PALA-GND-3B", "Stratolance & Firestorm Wall", "Ground", 5, 2, 65,
            "Anchor every sector behind heavy long-range SAMs and fortified artillery lines.",
            "+25% SAM/Support Prod · +25% Defense · +35% Trench · Spirit: God of War Artillery",
            prereqAll: new[] { 17 }, exclusiveWith: new[] { 18 });
        n19.SamSupportBonus = 0.25f; n19.DefenseBonus = 0.25f; n19.TrenchSpeedBonus = 0.35f;
        n19.SpiritId = "pala_artwall"; n19.SpiritTitle = "God of War Artillery"; n19.SpiritSummary = "+25% SAM · +25% Defense · +35% Trench"; n19.SpiritTone = 1;
        list.Add(n19);

        var n20 = Node(20, "PALA-GND-4A", "Vanguard Tank Armies", "Ground", 4, 3, 70,
            "Prioritize MBT and heavy IFV surges for sustained offensive momentum.",
            "+20% Armor/Mech Production · +15% Readiness",
            prereqAll: new[] { 18 });
        n20.ArmorMechBonus = 0.20f; n20.ReadinessBonus = 0.15f;
        list.Add(n20);

        var n21 = Node(21, "PALA-GND-4B", "Sovereign SAM Umbrella", "Ground", 5, 3, 70,
            "Mass-produce long-range radar SAMs and mobile anti-air screens.",
            "+25% SAM/Support Production · +20% Defense",
            prereqAll: new[] { 19 });
        n21.SamSupportBonus = 0.25f; n21.DefenseBonus = 0.20f;
        list.Add(n21);

        var n22 = Node(22, "PALA-GND-5", "Relentless Continental March", "Ground", 4, 4, 90,
            "Unbroken doctrinal synergy across armor, artillery, and air defense.",
            "+15% Attack · +15% Defense · +20% Manpower Replenish · Spirit: Unbroken Primeva",
            prereqAny: new[] { 20, 21 });
        n22.AttackPowerBonus = 0.15f; n22.DefenseBonus = 0.15f; n22.ManpowerReplenishBonus = 0.20f;
        n22.SpiritId = "pala_unbroken"; n22.SpiritTitle = "Unbroken Primeva"; n22.SpiritSummary = "+15% Attack & Defense · +20% Manpower"; n22.SpiritTone = 1;
        list.Add(n22);

        return list.ToArray();
    }
}
