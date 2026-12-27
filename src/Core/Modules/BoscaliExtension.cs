using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace BoscaliSummer.Core.Modules;

/// <summary>
/// Declarative extension base over <see cref="FeatureModule"/>, dropping manual <see cref="ModuleMetadata"/> ceremony
/// and adding an idempotent <see cref="ConfigureSettings"/> hook plus optional <see cref="ExtensionUnit"/> composition.
/// </summary>
internal abstract class BoscaliExtension : FeatureModule
{
    private bool settingsConfigured;
    private ExtensionUnit[] cachedUnits;
    private SettingsRegistry lastSettings;
    private Type[] activePatchTypes;

    protected virtual void ConfigureSettings(SettingsRegistry settings) { }

    protected virtual bool IsEnabled(SettingsRegistry settings) => true;

    protected virtual ExtensionUnit[] CreateUnits() => Array.Empty<ExtensionUnit>();

    protected virtual Type[] OwnPatchTypes => Array.Empty<Type>();

    internal IReadOnlyList<ExtensionUnit> GetUnits()
    {
        if (cachedUnits != null) return cachedUnits;
        ExtensionUnit[] created = CreateUnits();
        cachedUnits = created ?? Array.Empty<ExtensionUnit>();
        return cachedUnits;
    }

    internal void EnsureSettings(SettingsRegistry settings)
    {
        if (settings != null) lastSettings = settings;
        if (settingsConfigured || settings == null) return;
        settingsConfigured = true;
        ConfigureSettings(settings);

        IReadOnlyList<ExtensionUnit> units = GetUnits();
        for (int i = 0; i < units.Count; i++)
            units[i]?.EnsureSettings(settings);
    }

    public override bool IsAvailable(SettingsRegistry settings)
    {
        EnsureSettings(settings);
        return IsEnabled(settings);
    }

    public override Type[] PatchTypes
    {
        get
        {
            IReadOnlyList<ExtensionUnit> units = GetUnits();
            if (units.Count == 0) return OwnPatchTypes ?? Array.Empty<Type>();
            return activePatchTypes ?? BuildActivePatchTypes(lastSettings);
        }
    }

    public override void Install(ModuleContext ctx) => InstallUnits(ctx);

    protected void InstallUnits(ModuleContext ctx)
    {
        if (ctx == null) throw new ArgumentNullException(nameof(ctx));
        SettingsRegistry registry = ctx.Registry;
        if (registry != null) lastSettings = registry;

        IReadOnlyList<ExtensionUnit> units = GetUnits();
        if (units.Count == 0)
        {
            activePatchTypes = null;
            return;
        }

        var activeUnits = new List<ExtensionUnit>(units.Count);
        activePatchTypes = BuildActivePatchTypes(registry, activeUnits);

        int activeCursor = 0;
        var clock = new Stopwatch();
        for (int i = 0; i < units.Count; i++)
        {
            ExtensionUnit unit = units[i];
            if (unit == null) continue;
            string unitId = ResolveUnitId(unit);
            bool isActive = activeCursor < activeUnits.Count && ReferenceEquals(activeUnits[activeCursor], unit);
            if (!isActive)
            {
                ExtensionDiagnostics.RecordUnit(Id, unitId, UnitHealthStatus.Disabled, 0L, 0);
                continue;
            }
            activeCursor++;

            int patchCount = unit.PatchTypes?.Length ?? 0;
            clock.Restart();
            try
            {
                unit.Install(ctx);
                clock.Stop();
                ctx.RecordUnitInstalled();
                ExtensionDiagnostics.RecordUnit(Id, unitId, UnitHealthStatus.Loaded, clock.ElapsedMilliseconds, patchCount);
                DiagnosticTimeline.Record(DiagnosticEventKind.UnitLoaded, Id + "/" + unitId, patchCount + " patches");
            }
            catch
            {
                clock.Stop();
                activePatchTypes = null;
                ExtensionDiagnostics.MarkExtensionUnits(Id, UnitHealthStatus.Failed);
                ExtensionDiagnostics.RecordUnit(Id, unitId, UnitHealthStatus.Failed, clock.ElapsedMilliseconds, patchCount);
                DiagnosticTimeline.Record(DiagnosticEventKind.UnitFailed, Id + "/" + unitId, clock.ElapsedMilliseconds + "ms");
                throw;
            }
        }
    }

    private Type[] BuildActivePatchTypes(SettingsRegistry settings, List<ExtensionUnit> activeOut = null)
    {
        IReadOnlyList<ExtensionUnit> units = GetUnits();
        if (units.Count == 0) return OwnPatchTypes ?? Array.Empty<Type>();

        var declaredIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < units.Count; i++)
        {
            ExtensionUnit unit = units[i];
            if (unit != null) declaredIds.Add(ResolveUnitId(unit));
        }

        var seen = new HashSet<Type>();
        var seenUnitIds = new HashSet<string>(StringComparer.Ordinal);
        var activeUnitIds = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Type>();
        AppendPatchTypes(OwnPatchTypes, Id, null, seen, result);
        for (int i = 0; i < units.Count; i++)
        {
            ExtensionUnit unit = units[i];
            if (unit == null) continue;
            string unitId = ResolveUnitId(unit);
            bool active = settings != null
                ? unit.IsActive(settings)
                : !(unit.ClientOnly && Application.isBatchMode);
            ValidateUnitDependencies(unit, unitId, active, declaredIds, seenUnitIds, activeUnitIds);
            seenUnitIds.Add(unitId);
            if (!active) continue;
            AppendPatchTypes(unit.PatchTypes, Id, unitId, seen, result);
            activeUnitIds.Add(unitId);
            activeOut?.Add(unit);
        }
        return result.Count == 0 ? Array.Empty<Type>() : result.ToArray();
    }

    private void ValidateUnitDependencies(
        ExtensionUnit unit,
        string unitId,
        bool active,
        HashSet<string> declaredIds,
        HashSet<string> seenUnitIds,
        HashSet<string> activeUnitIds)
    {
        string[] deps = unit.DependsOnUnits;
        if (deps == null || deps.Length == 0) return;
        for (int i = 0; i < deps.Length; i++)
        {
            string depId = deps[i];
            if (string.IsNullOrEmpty(depId))
                throw new InvalidOperationException(
                    "Extension '" + Id + "' unit '" + unitId + "' declares a null or empty unit dependency.");
            if (!declaredIds.Contains(depId))
                throw new InvalidOperationException(
                    "Extension '" + Id + "' unit '" + unitId + "' depends on unknown unit '" + depId + "'.");
            if (!seenUnitIds.Contains(depId))
                throw new InvalidOperationException(
                    "Extension '" + Id + "' unit '" + unitId + "' depends on unit '" + depId + "', which must appear earlier.");
            if (active && !activeUnitIds.Contains(depId))
                throw new InvalidOperationException(
                    "Extension '" + Id + "' unit '" + unitId + "' depends on unit '" + depId + "', which is disabled.");
        }
    }

    private static string ResolveUnitId(ExtensionUnit unit) =>
        string.IsNullOrEmpty(unit.UnitId) ? unit.GetType().Name : unit.UnitId;

    private static void AppendPatchTypes(
        Type[] patchTypes, string extensionId, string unitId, HashSet<Type> seen, List<Type> result)
    {
        if (patchTypes == null || patchTypes.Length == 0) return;
        string owner = unitId == null ? extensionId : extensionId + "/" + unitId;
        for (int i = 0; i < patchTypes.Length; i++)
        {
            Type patchType = patchTypes[i];
            if (patchType == null)
                throw new InvalidOperationException(
                    "Extension '" + owner + "' contains a null patch type.");
            if (!seen.Add(patchType))
                throw new InvalidOperationException(
                    "Extension '" + extensionId + "' registers duplicate patch type: " + patchType.FullName);
            result.Add(patchType);
        }
    }
}
