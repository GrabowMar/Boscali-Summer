using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.World.Domain;

internal sealed class BaseModuleState
{
    public readonly int Index;
    public readonly BaseModuleRole Role;
    public readonly bool Required;
    public readonly float MaxHp;
    public float Hp;
    public bool Broken;
    public int RebuildsUsed;
    public float StructuralCap01;

    public BaseModuleState(int index, BaseModuleRole role, bool required, float maxHp)
    {
        Index = index;
        Role = role;
        Required = required;
        MaxHp = maxHp > 0f ? maxHp : 100f;
        Hp = MaxHp;
        Broken = false;
        RebuildsUsed = 0;
        StructuralCap01 = 1f;
    }

    public float Fraction01 => MaxHp > 0f ? Math.Clamp(Hp / MaxHp, 0f, 1f) : 0f;
    public float MaxAllowedHp => MaxHp * Math.Clamp(StructuralCap01, 0f, 1f);
}

internal static class BaseSynergyEvaluator
{
    public static BaseSynergyState Evaluate(IReadOnlyList<BaseModuleState> modules)
    {
        if (modules == null || modules.Count == 0)
            return new BaseSynergyState(false, false, false, false, 0f, 0.4f, 0.6f, 1.85f);

        bool anyPower = false, alivePower = false;
        bool anyRadar = false, aliveRadar = false;
        bool anyRepair = false, aliveRepair = false;
        bool anyMunitions = false, aliveMunitions = false;

        for (int i = 0; i < modules.Count; i++)
        {
            BaseModuleState m = modules[i];
            if (m == null) continue;
            bool standing = !m.Broken && m.Hp > 0f;
            switch (m.Role)
            {
                case BaseModuleRole.PowerCore:
                    anyPower = true;
                    if (standing) alivePower = true;
                    break;
                case BaseModuleRole.RadarEw:
                    anyRadar = true;
                    if (standing) aliveRadar = true;
                    break;
                case BaseModuleRole.RepairBay:
                    anyRepair = true;
                    if (standing) aliveRepair = true;
                    break;
                case BaseModuleRole.MunitionsVault:
                    anyMunitions = true;
                    if (standing) aliveMunitions = true;
                    break;
            }
        }

        bool hasPower = !anyPower || alivePower;
        bool hasRadar = hasPower && (!anyRadar || aliveRadar);
        bool hasRepair = hasPower && (!anyRepair || aliveRepair);
        bool hasMunitions = !anyMunitions || aliveMunitions;

        float repairRate = !hasPower ? 0f : (hasRepair ? 1f : 0.35f);
        float radarRange = hasRadar ? 1f : 0.40f;
        float ammoMult = hasMunitions ? 1f : 0.60f;
        float reloadMult = (hasPower && hasMunitions) ? 1f
            : (!hasPower && !hasMunitions) ? 1.85f
            : (!hasPower ? 1.50f : 1.25f);

        return new BaseSynergyState(
            hasPower, hasRadar, hasRepair, hasMunitions,
            repairRate, radarRange, ammoMult, reloadMult);
    }
}

internal sealed class ModularBaseRepairState
{
    public const float CombatCooldownSeconds = 35f;
    public const float BaseRepairHpPerSecond = 8f;
    public const float MinRebuildReserveRatio = 0.5f;

    private readonly List<BaseModuleState> modules = new List<BaseModuleState>(32);

    public BaseTierSpec Spec { get; }
    public IReadOnlyList<BaseModuleState> Modules => modules;
    public int CoreIndex { get; private set; } = -1;
    public float TotalActiveMaxHp { get; private set; }
    public float RepairReserveMax { get; }
    public float RepairReserveRemaining { get; private set; }
    public float TimeSinceLastDamage { get; private set; }
    public int TotalRebuildsUsed { get; private set; }
    public bool CoreDestroyed { get; private set; }
    public bool BaseNeutralized { get; private set; }
    public bool RepairExhausted { get; private set; }
    public BaseSynergyState Synergy { get; private set; }

    public bool AllModulesDestroyed => TotalTrackedModuleCount > 0 && ActiveModuleCount == 0;

    public ModularBaseRepairState(BaseTierSpec spec, IReadOnlyList<BaseModuleState> initialModules)
    {
        Spec = spec;
        float activeTotal = 0f;
        if (initialModules != null)
        {
            for (int i = 0; i < initialModules.Count; i++)
            {
                BaseModuleState m = initialModules[i];
                if (m == null) continue;
                modules.Add(m);
                if (m.Role == BaseModuleRole.CoreCitadel && CoreIndex < 0) CoreIndex = i;
                if (m.Role != BaseModuleRole.Foundation) activeTotal += m.MaxHp;
            }
        }
        TotalActiveMaxHp = activeTotal > 0f ? activeTotal : 100f;
        RepairReserveMax = TotalActiveMaxHp * Math.Max(0f, spec.RepairReserveMultiplier);
        RepairReserveRemaining = RepairReserveMax;
        TimeSinceLastDamage = CombatCooldownSeconds;
        Synergy = BaseSynergyEvaluator.Evaluate(modules);
    }

    public float Reserve01 => RepairReserveMax > 0f ? Math.Clamp(RepairReserveRemaining / RepairReserveMax, 0f, 1f) : 0f;

    public float Integrity01
    {
        get
        {
            if (BaseNeutralized) return 0f;
            float sum = 0f;
            for (int i = 0; i < modules.Count; i++)
            {
                BaseModuleState m = modules[i];
                if (m.Role == BaseModuleRole.Foundation || m.Broken) continue;
                sum += Math.Clamp(m.Hp, 0f, m.MaxHp);
            }
            return TotalActiveMaxHp > 0f ? Math.Clamp(sum / TotalActiveMaxHp, 0f, 1f) : 0f;
        }
    }

    public float AverageCap01
    {
        get
        {
            if (BaseNeutralized) return 0f;
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                BaseModuleState m = modules[i];
                if (m.Role == BaseModuleRole.Foundation) continue;
                sum += Math.Clamp(m.StructuralCap01, 0f, 1f);
                count++;
            }
            return count > 0 ? sum / count : 0f;
        }
    }

    public int ActiveModuleCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                BaseModuleState m = modules[i];
                if (m.Role != BaseModuleRole.Foundation && !m.Broken && m.Hp > 0f) count++;
            }
            return count;
        }
    }

    public int TotalTrackedModuleCount
    {
        get
        {
            int count = 0;
            for (int i = 0; i < modules.Count; i++)
                if (modules[i].Role != BaseModuleRole.Foundation) count++;
            return count;
        }
    }

    public void OnDamage(int moduleIndex, float newHp, bool isNowBroken)
    {
        if (moduleIndex < 0 || moduleIndex >= modules.Count) return;
        BaseModuleState m = modules[moduleIndex];
        if (m.Role == BaseModuleRole.Foundation) return;
        float clamped = Math.Clamp(newHp, 0f, m.MaxHp);
        bool damaged = clamped < m.Hp - 0.001f || (isNowBroken && !m.Broken);
        m.Hp = isNowBroken ? 0f : clamped;
        m.Broken = isNowBroken || m.Hp <= 0f;
        if (damaged) TimeSinceLastDamage = 0f;
        if (m.Broken && (moduleIndex == CoreIndex || m.Role == BaseModuleRole.CoreCitadel))
            CoreDestroyed = true;
        if (AllModulesDestroyed)
            BaseNeutralized = true;
        Synergy = BaseSynergyEvaluator.Evaluate(modules);
    }

    public void ForceCoreDestroyed()
    {
        CoreDestroyed = true;
        if (CoreIndex >= 0 && CoreIndex < modules.Count)
        {
            modules[CoreIndex].Hp = 0f;
            modules[CoreIndex].Broken = true;
        }
        if (AllModulesDestroyed)
            BaseNeutralized = true;
        Synergy = BaseSynergyEvaluator.Evaluate(modules);
    }

    public void ForceBaseNeutralized()
    {
        BaseNeutralized = true;
        CoreDestroyed = true;
        for (int i = 0; i < modules.Count; i++)
        {
            BaseModuleState m = modules[i];
            if (m.Role == BaseModuleRole.Foundation) continue;
            m.Hp = 0f;
            m.Broken = true;
        }
        Synergy = BaseSynergyEvaluator.Evaluate(modules);
    }

    public bool TryAddExternalRepairReserve(float amount)
    {
        if (BaseNeutralized || RepairExhausted || amount <= 0f || !float.IsFinite(amount)) return false;
        float next = Math.Min(RepairReserveMax, RepairReserveRemaining + amount);
        bool added = next > RepairReserveRemaining + 0.001f;
        RepairReserveRemaining = next;
        return added;
    }

    public bool Tick(float dtSeconds, List<int> rebuiltModulesOut, out bool newlyExhausted)
    {
        newlyExhausted = false;
        if (rebuiltModulesOut != null) rebuiltModulesOut.Clear();
        if (dtSeconds <= 0f || !float.IsFinite(dtSeconds)) return false;

        TimeSinceLastDamage += dtSeconds;
        Synergy = BaseSynergyEvaluator.Evaluate(modules);
        if (BaseNeutralized) return false;
        if (TimeSinceLastDamage < CombatCooldownSeconds) return false;
        if (RepairExhausted) return false;
        if (RepairReserveRemaining <= 0.001f)
        {
            RepairExhausted = true;
            newlyExhausted = true;
            return false;
        }
        if (Synergy.RepairRateMultiplier <= 0f) return false;

        float budget = BaseRepairHpPerSecond * (0.5f + 0.5f * (float)Spec.Tier) * Synergy.RepairRateMultiplier * dtSeconds;
        bool anyChange = false;

        // Pass 1: repair standing damaged modules up to their fatigued structural cap.
        for (int i = 0; i < modules.Count && budget > 0f && RepairReserveRemaining > 0.001f; i++)
        {
            BaseModuleState m = modules[i];
            if (m.Role == BaseModuleRole.Foundation || m.Broken) continue;
            float capHp = m.MaxAllowedHp;
            if (m.Hp >= capHp - 0.01f) continue;

            float need = capHp - m.Hp;
            float heal = Math.Min(need, Math.Min(budget, RepairReserveRemaining));
            if (heal <= 0f) continue;
            m.Hp += heal;
            budget -= heal;
            RepairReserveRemaining -= heal;
            anyChange = true;
        }

        // Pass 2: bounded reconstruction of broken non-core modules with progressive fatigue ratchet.
        bool hadBrokenRebuildable = false;
        bool couldAffordAny = false;
        for (int i = 0; i < modules.Count; i++)
        {
            BaseModuleState m = modules[i];
            if (m.Role == BaseModuleRole.Foundation || m.Role == BaseModuleRole.CoreCitadel || !m.Broken)
                continue;
            hadBrokenRebuildable = true;
            if (TotalRebuildsUsed >= Spec.MaxRebuilds) continue;

            float ceiling = Spec.CeilingAtRebuild(TotalRebuildsUsed);
            float nextCap = Math.Min(m.StructuralCap01, ceiling);
            float targetHp = m.MaxHp * nextCap;
            float minRequiredReserve = targetHp * MinRebuildReserveRatio;
            if (targetHp <= 0.01f || RepairReserveRemaining < minRequiredReserve) continue;

            couldAffordAny = true;
            float cost = Math.Min(RepairReserveRemaining, targetHp);
            float restoreHp = Math.Min(targetHp, cost);
            m.StructuralCap01 = nextCap;
            m.Hp = restoreHp;
            m.Broken = false;
            m.RebuildsUsed++;
            TotalRebuildsUsed++;
            RepairReserveRemaining -= cost;
            if (rebuiltModulesOut != null) rebuiltModulesOut.Add(m.Index);
            anyChange = true;
        }

        if (RepairReserveRemaining <= 0.001f || (hadBrokenRebuildable && !couldAffordAny && !anyChange))
        {
            if (RepairReserveRemaining <= 0.001f) RepairReserveRemaining = 0f;
            RepairExhausted = true;
            newlyExhausted = true;
        }

        if (anyChange) Synergy = BaseSynergyEvaluator.Evaluate(modules);
        return anyChange;
    }

    public void RefreshSynergy() => Synergy = BaseSynergyEvaluator.Evaluate(modules);
}
