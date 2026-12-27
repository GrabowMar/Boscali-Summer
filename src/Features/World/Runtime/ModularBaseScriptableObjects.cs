using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.World.Domain;

namespace BoscaliSummer.Features.World.Runtime;

// UnityTechnologies/PaddleGameSO-inspired ScriptableObject architecture:
//   1. SO Enums/Tags      (BaseGeographyTagSO, BaseModuleRoleTagSO)
//   2. SO Data Containers  (BaseArchetypeConfigSO, BaseTierConfigSO, BaseModuleConfigSO)
//   3. SO Delegates        (BaseRepairPolicySO, BaseSynergyPolicySO, BaseDestructionPolicySO)
//   4. SO Event Channels   (BaseEventChannelSO<T> + 4 typed channels)
//   5. SO Runtime Set      (RuntimeSetSO<T>, ModularBaseRuntimeSetSO) — zero FindObjectsOfType

internal interface IBaseRuntimeEntry
{
    string BaseId { get; }
    byte Side { get; }
    Vector3 GlobalPos { get; }
    ModularBaseView SnapshotView();
    bool TickRepair(float dtSeconds);
    bool TryAddExternalRepairReserve(float amount);
}

internal sealed class BaseGeographyTagSO : ScriptableObject
{
    public BaseGeography Geography;
    public string Key = string.Empty;
    public string DisplayName = string.Empty;
    public bool GroundedOnWater;
    public float MaxSlopeDeg;
    public float PierDepthM;
}

internal sealed class BaseModuleRoleTagSO : ScriptableObject
{
    public BaseModuleRole Role;
    public string Token = string.Empty;
    public string DisplayName = string.Empty;
    public bool IsCritical;
    public bool ProvidesPower;
    public bool ProvidesRadar;
    public bool ProvidesRepair;
    public bool ProvidesMunitions;
    public bool IsPad;
}

internal sealed class BaseArchetypeConfigSO : ScriptableObject
{
    public BaseGeographyTagSO GeographyTag;
    public string MasterAsset = string.Empty;
    public string MasterFile = string.Empty;
    public string MaterialName = string.Empty;
    public bool FreezePhysics;
    public bool DisableWaterEffects;
}

internal sealed class BaseTierConfigSO : ScriptableObject
{
    public BaseTier Tier;
    public string DisplayName = string.Empty;
    public int ExpectedOuterModules;
    public float HpMultiplier = 1f;
    public float ArmorMultiplier = 1f;
    public float RepairReserveMultiplier = 1.5f;
    public int MaxRebuilds = 2;
    public float[] RebuildCeilings = Array.Empty<float>();
    public int StrategicValue;
    public float SlowdownFactor;
    public float SlowdownRadiusM;

    public BaseTierSpec ToSpec() => new BaseTierSpec(
        Tier,
        DisplayName,
        ExpectedOuterModules,
        HpMultiplier,
        ArmorMultiplier,
        RepairReserveMultiplier,
        MaxRebuilds,
        RebuildCeilings,
        StrategicValue,
        SlowdownFactor,
        SlowdownRadiusM);
}

internal sealed class BaseModuleConfigSO : ScriptableObject
{
    public BaseModuleRoleTagSO RoleTag;
    public float BaseHp = 180f;
    public float ArmorScale = 1f;
    public bool RequiredForCoreSurvival;
}

internal abstract class BaseRepairPolicySO : ScriptableObject
{
    public abstract bool EvaluateTick(
        ModularBaseRepairState state,
        float dtSeconds,
        List<int> rebuiltModulesOut,
        out bool newlyExhausted);
}

internal sealed class BoundedFatigueRepairPolicySO : BaseRepairPolicySO
{
    public override bool EvaluateTick(
        ModularBaseRepairState state,
        float dtSeconds,
        List<int> rebuiltModulesOut,
        out bool newlyExhausted)
    {
        if (state == null)
        {
            newlyExhausted = false;
            return false;
        }
        return state.Tick(dtSeconds, rebuiltModulesOut, out newlyExhausted);
    }
}

internal abstract class BaseSynergyPolicySO : ScriptableObject
{
    public abstract BaseSynergyState Evaluate(IReadOnlyList<BaseModuleState> modules);
}

internal sealed class FortressSynergyPolicySO : BaseSynergyPolicySO
{
    public override BaseSynergyState Evaluate(IReadOnlyList<BaseModuleState> modules) =>
        BaseSynergyEvaluator.Evaluate(modules);
}

internal abstract class BaseDestructionPolicySO : ScriptableObject
{
    public abstract bool ShouldDestroy(ModularBaseRepairState state, int brokenIndex, BaseModuleRoleTagSO roleTag);

    public bool ShouldDestroy(int brokenIndex, int coreIndex, BaseModuleRoleTagSO roleTag) =>
        ShouldDestroyCoreLegacy(brokenIndex, coreIndex, roleTag);

    protected virtual bool ShouldDestroyCoreLegacy(int brokenIndex, int coreIndex, BaseModuleRoleTagSO roleTag) => false;
}

internal sealed class AllModulesNeutralizedDestructionPolicySO : BaseDestructionPolicySO
{
    public override bool ShouldDestroy(ModularBaseRepairState state, int brokenIndex, BaseModuleRoleTagSO roleTag) =>
        state != null && state.AllModulesDestroyed;
}

internal sealed class CoreCitadelDestructionPolicySO : BaseDestructionPolicySO
{
    public override bool ShouldDestroy(ModularBaseRepairState state, int brokenIndex, BaseModuleRoleTagSO roleTag) =>
        ShouldDestroyCoreLegacy(brokenIndex, state != null ? state.CoreIndex : -1, roleTag);

    protected override bool ShouldDestroyCoreLegacy(int brokenIndex, int coreIndex, BaseModuleRoleTagSO roleTag)
    {
        if (coreIndex >= 0 && brokenIndex == coreIndex) return true;
        return coreIndex < 0 && roleTag != null && roleTag.IsCritical;
    }
}

internal readonly struct BaseModuleDamagedEvent
{
    public readonly string BaseId;
    public readonly BaseGeography Geography;
    public readonly BaseTier Tier;
    public readonly int ModuleIndex;
    public readonly BaseModuleRole Role;
    public readonly float HealthFraction;

    public BaseModuleDamagedEvent(
        string baseId,
        BaseGeography geography,
        BaseTier tier,
        int moduleIndex,
        BaseModuleRole role,
        float healthFraction)
    {
        BaseId = baseId ?? string.Empty;
        Geography = geography;
        Tier = tier;
        ModuleIndex = moduleIndex;
        Role = role;
        HealthFraction = healthFraction;
    }
}

internal readonly struct BaseModuleStateChangedEvent
{
    public readonly string BaseId;
    public readonly int ModuleIndex;
    public readonly BaseModuleRole Role;
    public readonly bool Broken;
    public readonly bool Reconstructed;
    public readonly float StructuralCap01;

    public BaseModuleStateChangedEvent(
        string baseId,
        int moduleIndex,
        BaseModuleRole role,
        bool broken,
        bool reconstructed,
        float structuralCap01)
    {
        BaseId = baseId ?? string.Empty;
        ModuleIndex = moduleIndex;
        Role = role;
        Broken = broken;
        Reconstructed = reconstructed;
        StructuralCap01 = structuralCap01;
    }
}

internal readonly struct BaseDestroyedEvent
{
    public readonly string BaseId;
    public readonly string DisplayName;
    public readonly BaseGeography Geography;
    public readonly BaseTier Tier;
    public readonly byte Side;
    public readonly int StrategicValue;
    public readonly float X;
    public readonly float Y;
    public readonly float Z;

    public BaseDestroyedEvent(
        string baseId,
        string displayName,
        BaseGeography geography,
        BaseTier tier,
        byte side,
        int strategicValue,
        float x,
        float y,
        float z)
    {
        BaseId = baseId ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        Geography = geography;
        Tier = tier;
        Side = side;
        StrategicValue = strategicValue;
        X = x;
        Y = y;
        Z = z;
    }
}

internal readonly struct BaseRepairExhaustedEvent
{
    public readonly string BaseId;
    public readonly string DisplayName;
    public readonly BaseGeography Geography;
    public readonly BaseTier Tier;
    public readonly byte Side;
    public readonly int RebuildsUsed;
    public readonly int MaxRebuilds;

    public BaseRepairExhaustedEvent(
        string baseId,
        string displayName,
        BaseGeography geography,
        BaseTier tier,
        byte side,
        int rebuildsUsed,
        int maxRebuilds)
    {
        BaseId = baseId ?? string.Empty;
        DisplayName = displayName ?? string.Empty;
        Geography = geography;
        Tier = tier;
        Side = side;
        RebuildsUsed = rebuildsUsed;
        MaxRebuilds = maxRebuilds;
    }
}

internal abstract class BaseEventChannelSO<T> : ScriptableObject
{
    private readonly List<Action<T>> listeners = new List<Action<T>>(8);

    public int ListenerCount => listeners.Count;

    public void Subscribe(Action<T> listener)
    {
        if (listener != null && !listeners.Contains(listener))
            listeners.Add(listener);
    }

    public void Unsubscribe(Action<T> listener)
    {
        if (listener != null)
            listeners.Remove(listener);
    }

    public void Raise(T payload)
    {
        for (int i = listeners.Count - 1; i >= 0; i--)
        {
            Action<T> listener = listeners[i];
            if (listener == null) continue;
            try
            {
                listener(payload);
            }
            catch (Exception ex)
            {
                PatchGuard.Report("ModularBaseEvent." + name, ex);
            }
        }
    }

    public void ClearListeners() => listeners.Clear();
}

internal sealed class BaseModuleDamagedChannelSO : BaseEventChannelSO<BaseModuleDamagedEvent> { }
internal sealed class BaseModuleStateChangedChannelSO : BaseEventChannelSO<BaseModuleStateChangedEvent> { }
internal sealed class BaseDestroyedChannelSO : BaseEventChannelSO<BaseDestroyedEvent> { }
internal sealed class BaseRepairExhaustedChannelSO : BaseEventChannelSO<BaseRepairExhaustedEvent> { }

internal abstract class RuntimeSetSO<T> : ScriptableObject where T : class
{
    private readonly List<T> items = new List<T>(16);

    public IReadOnlyList<T> Items => items;
    public int Count => items.Count;
    public event Action Changed;

    public void Add(T item)
    {
        if (item == null || items.Contains(item)) return;
        items.Add(item);
        Changed?.Invoke();
    }

    public void Remove(T item)
    {
        if (item == null || !items.Remove(item)) return;
        Changed?.Invoke();
    }

    public void Clear()
    {
        if (items.Count == 0) return;
        items.Clear();
        Changed?.Invoke();
    }
}

internal sealed class ModularBaseRuntimeSetSO : RuntimeSetSO<IBaseRuntimeEntry> { }

internal sealed class ModularBaseSoGraph
{
    public readonly BaseGeographyTagSO[] GeographyTags = new BaseGeographyTagSO[3];
    public readonly BaseArchetypeConfigSO[] Archetypes = new BaseArchetypeConfigSO[3];
    public readonly BaseTierConfigSO[] Tiers = new BaseTierConfigSO[3];
    public readonly Dictionary<BaseModuleRole, BaseModuleRoleTagSO> RoleTags = new Dictionary<BaseModuleRole, BaseModuleRoleTagSO>(9);
    public readonly Dictionary<BaseModuleRole, BaseModuleConfigSO> ModuleConfigs = new Dictionary<BaseModuleRole, BaseModuleConfigSO>(9);

    public BaseRepairPolicySO RepairPolicy;
    public BaseSynergyPolicySO SynergyPolicy;
    public BaseDestructionPolicySO DestructionPolicy;

    public BaseModuleDamagedChannelSO ModuleDamagedChannel;
    public BaseModuleStateChangedChannelSO ModuleStateChangedChannel;
    public BaseDestroyedChannelSO DestroyedChannel;
    public BaseRepairExhaustedChannelSO RepairExhaustedChannel;

    public ModularBaseRuntimeSetSO RuntimeSet;

    private readonly List<ScriptableObject> owned = new List<ScriptableObject>(40);

    public static ModularBaseSoGraph CreateDefault()
    {
        var graph = new ModularBaseSoGraph();

        foreach (BaseGeography geo in new[] { BaseGeography.Sea, BaseGeography.Flat, BaseGeography.Mountain })
        {
            var tag = graph.New<BaseGeographyTagSO>("BaseGeo_" + ModularBaseCatalogDomain.GeoName(geo));
            tag.Geography = geo;
            tag.Key = ModularBaseCatalogDomain.GeoName(geo).ToLowerInvariant();
            tag.DisplayName = ModularBaseCatalogDomain.GeoName(geo);
            tag.GroundedOnWater = geo == BaseGeography.Sea;
            tag.MaxSlopeDeg = ModularBaseGeoRules.MaxSlopeDeg(geo);
            tag.PierDepthM = ModularBaseGeoRules.MaxPierDepth(geo);
            graph.GeographyTags[(int)geo] = tag;

            var arch = graph.New<BaseArchetypeConfigSO>("BaseArchetype_" + ModularBaseCatalogDomain.GeoName(geo));
            arch.GeographyTag = tag;
            arch.MasterAsset = ModularBaseCatalogDomain.MasterAssetOf(geo);
            arch.MasterFile = ModularBaseCatalogDomain.MasterFileOf(geo);
            arch.MaterialName = ModularBaseCatalogDomain.MaterialNameOf(geo);
            arch.FreezePhysics = geo != BaseGeography.Sea;
            arch.DisableWaterEffects = geo != BaseGeography.Sea;
            graph.Archetypes[(int)geo] = arch;
        }

        foreach (BaseTier tier in new[] { BaseTier.T1, BaseTier.T2, BaseTier.T3 })
        {
            BaseTierSpec spec = ModularBaseCatalogDomain.SpecOf(tier);
            var cfg = graph.New<BaseTierConfigSO>("BaseTier_" + tier);
            cfg.Tier = tier;
            cfg.DisplayName = spec.Label;
            cfg.ExpectedOuterModules = spec.ExpectedOuterModules;
            cfg.HpMultiplier = spec.HpMultiplier;
            cfg.ArmorMultiplier = spec.ArmorMultiplier;
            cfg.RepairReserveMultiplier = spec.RepairReserveMultiplier;
            cfg.MaxRebuilds = spec.MaxRebuilds;
            cfg.RebuildCeilings = (float[])spec.RebuildCeilings.Clone();
            cfg.StrategicValue = spec.Value;
            cfg.SlowdownFactor = spec.Slowdown;
            cfg.SlowdownRadiusM = spec.SlowdownRadiusM;
            graph.Tiers[(int)tier - 1] = cfg;
        }

        graph.AddRole(BaseModuleRole.Foundation, "FOUNDATION", "Foundation", false, false, false, false, false, false, 1.4f, false);
        graph.AddRole(BaseModuleRole.CoreCitadel, "CORE", "Core Citadel", true, false, false, false, false, false, 1.2f, true);
        graph.AddRole(BaseModuleRole.PowerCore, "POWER", "Power Core", false, true, false, false, false, false, 1.0f, false);
        graph.AddRole(BaseModuleRole.RadarEw, "RADAR", "Radar / EW Mast", false, false, true, false, false, false, 0.85f, false);
        graph.AddRole(BaseModuleRole.RepairBay, "REPAIR", "Repair Bay", false, false, false, true, false, false, 1.05f, false);
        graph.AddRole(BaseModuleRole.SamVls, "SAM", "SAM VLS Battery", false, false, false, false, false, false, 1.05f, false);
        graph.AddRole(BaseModuleRole.CiwsGun, "CIWS", "CIWS Bastion", false, false, false, false, false, false, 1.0f, false);
        graph.AddRole(BaseModuleRole.VtolPad, "PAD", "VTOL Pad", false, false, false, false, false, true, 1.1f, false);
        graph.AddRole(BaseModuleRole.MunitionsVault, "MUNITIONS", "Munitions Vault", false, false, false, false, true, false, 1.15f, false);

        graph.RepairPolicy = graph.New<BoundedFatigueRepairPolicySO>("BasePolicy_BoundedFatigueRepair");
        graph.SynergyPolicy = graph.New<FortressSynergyPolicySO>("BasePolicy_FortressSynergy");
        graph.DestructionPolicy = graph.New<AllModulesNeutralizedDestructionPolicySO>("BasePolicy_AllModulesNeutralized");

        graph.ModuleDamagedChannel = graph.New<BaseModuleDamagedChannelSO>("BaseEvent_ModuleDamaged");
        graph.ModuleStateChangedChannel = graph.New<BaseModuleStateChangedChannelSO>("BaseEvent_ModuleStateChanged");
        graph.DestroyedChannel = graph.New<BaseDestroyedChannelSO>("BaseEvent_Destroyed");
        graph.RepairExhaustedChannel = graph.New<BaseRepairExhaustedChannelSO>("BaseEvent_RepairExhausted");

        graph.RuntimeSet = graph.New<ModularBaseRuntimeSetSO>("BaseRuntimeSet_Active");
        return graph;
    }

    public BaseArchetypeConfigSO ArchetypeOf(BaseGeography geo)
    {
        int idx = (int)geo;
        return idx >= 0 && idx < Archetypes.Length ? Archetypes[idx] : Archetypes[0];
    }

    public BaseTierConfigSO TierOf(BaseTier tier)
    {
        int idx = (int)ModularBaseCatalogDomain.ClampTier((int)tier) - 1;
        return Tiers[idx];
    }

    public BaseModuleRoleTagSO RoleTagOf(BaseModuleRole role) =>
        RoleTags.TryGetValue(role, out BaseModuleRoleTagSO tag) ? tag : RoleTags[BaseModuleRole.CiwsGun];

    public BaseModuleConfigSO ModuleConfigOf(BaseModuleRole role) =>
        ModuleConfigs.TryGetValue(role, out BaseModuleConfigSO cfg) ? cfg : ModuleConfigs[BaseModuleRole.CiwsGun];

    public void ClearEventListeners()
    {
        if (ModuleDamagedChannel != null) ModuleDamagedChannel.ClearListeners();
        if (ModuleStateChangedChannel != null) ModuleStateChangedChannel.ClearListeners();
        if (DestroyedChannel != null) DestroyedChannel.ClearListeners();
        if (RepairExhaustedChannel != null) RepairExhaustedChannel.ClearListeners();
    }

    public void Dispose()
    {
        ClearEventListeners();
        if (RuntimeSet != null) RuntimeSet.Clear();
        for (int i = 0; i < owned.Count; i++)
            if (owned[i] != null) UnityEngine.Object.DestroyImmediate(owned[i]);
        owned.Clear();
    }

    private void AddRole(
        BaseModuleRole role,
        string token,
        string displayName,
        bool isCritical,
        bool power,
        bool radar,
        bool repair,
        bool munitions,
        bool isPad,
        float armorScale,
        bool requiredForCore)
    {
        var tag = New<BaseModuleRoleTagSO>("BaseRole_" + role);
        tag.Role = role;
        tag.Token = token;
        tag.DisplayName = displayName;
        tag.IsCritical = isCritical;
        tag.ProvidesPower = power;
        tag.ProvidesRadar = radar;
        tag.ProvidesRepair = repair;
        tag.ProvidesMunitions = munitions;
        tag.IsPad = isPad;
        RoleTags[role] = tag;

        var cfg = New<BaseModuleConfigSO>("BaseModule_" + role);
        cfg.RoleTag = tag;
        cfg.BaseHp = ModularBaseCatalogDomain.BaseModuleHp(role);
        cfg.ArmorScale = armorScale;
        cfg.RequiredForCoreSurvival = requiredForCore;
        ModuleConfigs[role] = cfg;
    }

    private T New<T>(string assetName) where T : ScriptableObject
    {
        var instance = ScriptableObject.CreateInstance<T>();
        instance.name = assetName;
        instance.hideFlags = HideFlags.DontUnloadUnusedAsset;
        owned.Add(instance);
        return instance;
    }
}
