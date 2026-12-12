using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed partial class WarSpineService
{
    private const int FactoryKeyLimit = 128;
    private readonly HashSet<int> idleFactories = new();
    private readonly Dictionary<int, (FactionHQ Owner, float Progress)> pausedJobs = new();
    private readonly Dictionary<Factory, (UnitDefinition Product, float Interval, string Name)> originalLines = new();
    private readonly List<WarFactoryView> productionLines = new(48);
    private readonly Dictionary<string, float> factoryIntervals = new(StringComparer.Ordinal);
    private readonly Dictionary<(byte Side, string Key), float> extraProducts = new();
    private readonly Dictionary<int, (string Key, float Interval)> lineProducts = new();
    private readonly Dictionary<WarResource, float> materialRates = new(3);
    private bool? hasProductionGate;

    private bool FactoryOrdersEnabled() =>
        IsAvailable() && MissionManager.CurrentMission != null && (hasProductionGate ??= WarProductionCyclePatch.Installed()) &&
        (!MissionState.TryReadDashboard(out MissionDashboardStatus mode) ||
            (mode.Name != "FUZZBALL" && mode.Name != "HEAVYWEIGHT"));

    private void ResetFactories()
    {
        // A module can shut down before its scene. Leave the stock jobs at their original cadence.
        if (originalLines.Count != 0 && MissionManager.IsRunning && GameAccess.IsServer())
        {
            float now = CurrentMissionTime();
            foreach (var entry in originalLines)
            {
                Factory factory = entry.Key;
                if (factory == null || !factory.IsServer || factory.attachedUnit == null || entry.Value.Product == null) continue;
                factory.NetworkproductionUnit = entry.Value.Product;
                factory.NetworkproductionInterval = entry.Value.Interval;
                factory.NetworklastProductionTime = now;
                factory.attachedUnit.NetworkunitName = entry.Value.Name;
            }
        }
        originalLines.Clear();
        idleFactories.Clear();
        pausedJobs.Clear();
        productionLines.Clear();
        factoryIntervals.Clear();
        extraProducts.Clear();
        lineProducts.Clear();
        materialRates.Clear();
        hasProductionGate = null;
    }

    private void ReadFactories(byte side, List<WarFactoryView> lines, List<WarProductView> products)
    {
        if (lines == null || side == 0 || side != GetLocalSide() || !FactoryOrdersEnabled()) return;
        FactionHQ hq = FindHqForSide(side);
        if (hq == null || hq.faction == null || sideMap.SideOf(hq) != side) return;

        CollectFactoryRoster(side, hq, model.ToSnapshotView(), lines, true);
        lines.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        if (products == null || lines.Count == 0) return;
        foreach (var entry in factoryIntervals)
        {
            if (!TryResolveProduct(hq, entry.Key, out UnitDefinition product)) continue;
            products.Add(ProductView(product, Math.Max(0, hq.GetUnitSupply(product)), entry.Value));
        }
        products.Sort(static (a, b) =>
        {
            int order = string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            return order != 0 ? order : string.CompareOrdinal(a.Key, b.Key);
        });
    }

    private static WarProductView ProductView(UnitDefinition product, int stock, float interval) => new()
    {
        Key = product.jsonKey, Label = ProductLabel(product), Aircraft = product is AircraftDefinition,
        Stock = stock, MinInterval = interval,
    };

    internal WarExtraProduct[] ExportExtraProducts()
    {
        if (extraProducts.Count == 0) return Array.Empty<WarExtraProduct>();
        var result = new WarExtraProduct[extraProducts.Count];
        int i = 0;
        foreach (var item in extraProducts)
            result[i++] = new WarExtraProduct { Side = item.Key.Side, Key = item.Key.Key, Interval = item.Value };
        Array.Sort(result, static (a, b) => a.Side != b.Side ? a.Side.CompareTo(b.Side) : string.CompareOrdinal(a.Key, b.Key));
        return result;
    }

    private void ImportExtraProducts(WarExtraProduct[] extra)
    {
        extraProducts.Clear();
        if (extra == null) return;
        foreach (WarExtraProduct item in extra) RecordExtraProduct(item.Side, item.Key, item.Interval);
    }

    private void RecordExtraProduct(byte side, string key, float interval)
    {
        if (side == 0 || !float.IsFinite(interval) || interval <= 0f ||
            string.IsNullOrWhiteSpace(key) || key.Length > FactoryKeyLimit) return;
        if (!extraProducts.TryGetValue((side, key), out float minimum) || interval < minimum)
            extraProducts[(side, key)] = interval;
    }

    // Product duration comes from the mission, independently of stock and of the physical line.
    private void CollectFactoryRoster(byte side, FactionHQ hq, in WarSnapshotView snapshot,
        List<WarFactoryView> lines, bool includeNames)
    {
        lines.Clear();
        factoryIntervals.Clear();
        var buildings = MissionManager.CurrentMission.buildings;
        if (buildings != null)
            for (int i = 0; i < buildings.Count; i++)
            {
                var saved = buildings[i];
                if (saved?.factoryOptions == null ||
                    !string.Equals(saved.faction, hq.faction.factionName, StringComparison.OrdinalIgnoreCase)) continue;
                string key = saved.factoryOptions.productionType;
                if (!string.IsNullOrEmpty(key) && Encyclopedia.Lookup != null && Encyclopedia.Lookup.ContainsKey(key))
                    RecordFactoryInterval(key, saved.factoryOptions.productionTime);
            }

        // Clients see a resource-adjusted native interval. Only the host can learn nominal rates
        // for generated or captured lines, including a product whose last line is later reassigned.
        bool host = GameAccess.IsServer();
        List<Unit> all = UnitRegistry.allUnits;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] is not Building building || !TryReadLine(building, hq, out Factory factory)) continue;
            UnitDefinition output = factory.ProductionUnit;
            GlobalPosition position = building.GlobalPosition();
            if (!float.IsFinite(position.x) || !float.IsFinite(position.z)) continue;
            int id = (int)building.persistentID.Id;
            float interval = factory.ProductionInterval;
            if (host && !factoryIntervals.ContainsKey(output.jsonKey))
            {
                float nominal = lineProducts.TryGetValue(id, out var prior) && prior.Key == output.jsonKey
                    ? prior.Interval : interval;
                RecordExtraProduct(side, output.jsonKey, nominal);
            }
            bool idle = idleFactories.Contains(id);
            lines.Add(new WarFactoryView
            {
                Id = id, Name = includeNames ? FactoryName(position, id) : null, X = position.x, Z = position.z,
                OutputKey = output.jsonKey, OutputLabel = ProductLabel(output), Aircraft = output is AircraftDefinition,
                Idle = idle, Interval = interval, Remaining = idle ? 0f : Math.Clamp(factory.GetNextProduction(true), 0f, interval),
                NominalInterval = interval,
                ProductionRate = 1f,
                Stock = Math.Max(0, hq.GetUnitSupply(output)),
            });
        }

        // Mission-defined durations take precedence. Product restrictions are still enforced
        // by TryResolveProduct when listing choices and again when applying an order.
        foreach (var pair in extraProducts)
            if (pair.Key.Side == side && !factoryIntervals.ContainsKey(pair.Key.Key))
                factoryIntervals.Add(pair.Key.Key, pair.Value);
        for (int i = 0; i < lines.Count; i++)
        {
            WarFactoryView line = lines[i];
            if (factoryIntervals.TryGetValue(line.OutputKey, out float seconds)) line.NominalInterval = seconds;
            if (host) lineProducts[line.Id] = (line.OutputKey, line.NominalInterval);
            lines[i] = line;
        }
        materialRates.Clear();
        for (int i = 0; i < lines.Count; i++)
        {
            WarFactoryView line = lines[i];
            if (line.Idle) continue;
            WarResource material = WarResources.Needs(line.Aircraft, line.OutputKey, line.NominalInterval);
            if (!materialRates.TryGetValue(material, out float rate))
            {
                var product = new WarProductView { Key = line.OutputKey, Aircraft = line.Aircraft, MinInterval = line.NominalInterval };
                rate = WarResources.Rate(snapshot, side, lines, product);
                materialRates[material] = rate;
            }
            line.ProductionRate = rate;
            lines[i] = line;
        }
    }

    private void RecordFactoryInterval(string key, float interval)
    {
        if (!float.IsFinite(interval) || interval <= 0f || string.IsNullOrWhiteSpace(key) || key.Length > FactoryKeyLimit) return;
        if (!factoryIntervals.TryGetValue(key, out float minimum) || interval < minimum)
            factoryIntervals[key] = interval;
    }

    private static bool TryReadLine(Building building, FactionHQ hq, out Factory factory)
    {
        factory = null;
        if (building == null || building.disabled || building.NetworkHQ != hq || !building.persistentID.IsValid ||
            building.persistentID.Id > int.MaxValue || !building.TryGetComponent(out factory) || factory == null ||
            !factory.isActiveAndEnabled || factory.attachedUnit != building ||
            factory.factoryType != Factory.FactoryType.AircraftAndVehicles ||
            !float.IsFinite(factory.ProductionInterval) || factory.ProductionInterval <= 0f ||
            !float.IsFinite(factory.lastProductionTime)) return false;
        UnitDefinition output = factory.ProductionUnit;
        return output != null && (output is AircraftDefinition || output is VehicleDefinition) &&
            !string.IsNullOrWhiteSpace(output.jsonKey) && output.jsonKey.Length <= FactoryKeyLimit;
    }

    private static bool TryResolveProduct(FactionHQ hq, string key, out UnitDefinition product)
    {
        product = null;
        if (string.IsNullOrWhiteSpace(key) || key.Length > FactoryKeyLimit || Encyclopedia.Lookup == null ||
            !Encyclopedia.Lookup.TryGetValue(key, out product) || product == null || product.unitPrefab == null ||
            !product.IsAllowed(MissionManager.AllowEventContent) || !string.Equals(product.jsonKey, key, StringComparison.Ordinal))
            return false;
        if (product is AircraftDefinition aircraft)
        {
            if (aircraft.aircraftParameters == null || (hq.restrictedAircraft != null && hq.restrictedAircraft.Contains(key)))
                return false;
        }
        else if (product is not VehicleDefinition) return false;

        // The native production SyncVar uses the encyclopedia's network index.
        Encyclopedia catalog = GameAccess.EncyclopediaOrNull;
        int index = ((INetworkDefinition)product).LookupIndex ?? -1;
        return catalog != null && catalog.IndexLookup != null && index >= 0 && index < catalog.IndexLookup.Count &&
            ReferenceEquals(catalog.IndexLookup[index], product);
    }

    private static bool ResolveLiveFactory(FactionHQ hq, in WarFactoryView line, out Factory factory)
    {
        factory = null;
        return line.Id > 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = (uint)line.Id }, out Unit unit) &&
            unit is Building building && building != null && building.persistentID.Id == (uint)line.Id &&
            TryReadLine(building, hq, out factory) && factory.IsServer &&
            string.Equals(factory.ProductionUnit.jsonKey, line.OutputKey, StringComparison.Ordinal);
    }

    private void RememberLine(Factory factory)
    {
        if (!originalLines.ContainsKey(factory))
            originalLines.Add(factory, (factory.ProductionUnit, factory.ProductionInterval, factory.attachedUnit.NetworkunitName));
    }

    private static float CycleProgress(Factory factory, float now) =>
        Math.Clamp((now - factory.lastProductionTime) / factory.ProductionInterval, 0f, 1f);

    private void SetProductionCycle(Factory factory, UnitDefinition product, float nominal, float progress, float now)
    {
        RememberLine(factory);
        factory.NetworkproductionUnit = product;
        factory.NetworkproductionInterval = nominal;
        factory.NetworklastProductionTime = now - progress * nominal;
        factory.attachedUnit.NetworkunitName = (string.IsNullOrWhiteSpace(product.code) ? ProductLabel(product) : product.code) + " factory";
        lineProducts[(int)factory.attachedUnit.persistentID.Id] = (product.jsonKey, nominal);
    }

    private WarOrderResult AdjustProductionHost(byte side, string productKey, int expectedCount, int delta)
    {
        if (!GameAccess.IsServer() || !FactoryOrdersEnabled() || side == 0)
            return new WarOrderResult(false, "Factory orders unavailable");
        if ((delta != -1 && delta != 1) || expectedCount < 0)
            return new WarOrderResult(false, "Invalid factory allocation");
        FactionHQ hq = FindHqForSide(side);
        if (hq == null || hq.faction == null || sideMap.SideOf(hq) != side ||
            !TryResolveProduct(hq, productKey, out UnitDefinition product))
            return new WarOrderResult(false, "Product unavailable to your faction");

        float now = CurrentMissionTime();
        CheckIdleOwnership(now);
        WarSnapshotView snapshot = model.ToSnapshotView();
        CollectFactoryRoster(side, hq, snapshot, productionLines, false);
        if (!factoryIntervals.TryGetValue(productKey, out float nominal))
            return new WarOrderResult(false, "Product unavailable to your faction");
        if (expectedCount != WarProduction.Count(productionLines, productKey))
            return new WarOrderResult(false, "Allocation changed. Review production");
        productionLines.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        int index = WarProduction.ChooseLine(productionLines, productKey, delta);
        if ((uint)index >= (uint)productionLines.Count)
            return new WarOrderResult(false, delta > 0 ? "Free a factory first" : "No factories assigned");
        WarFactoryView line = productionLines[index];
        if (!ResolveLiveFactory(hq, line, out Factory factory))
            return new WarOrderResult(false, "Factory no longer available to your faction");

        if (delta < 0)
        {
            RememberLine(factory);
            pausedJobs[line.Id] = (hq, CycleProgress(factory, now));
            idleFactories.Add(line.Id);
        }
        else
        {
            // A paused job can resume. Retooling for a different product starts a fresh job.
            float progress = line.Idle && line.OutputKey == productKey &&
                pausedJobs.TryGetValue(line.Id, out var saved) ? saved.Progress : 0f;
            idleFactories.Remove(line.Id);
            pausedJobs.Remove(line.Id);
            SetProductionCycle(factory, product, nominal, progress, now);
        }
        // Changing demand can also affect other products drawing from the same resource.
        UpdateProductionCycles(side, hq, snapshot, now, false);
        string feedback = delta < 0 ? $"Freed one factory from {ProductLabel(product)}"
            : line.Idle ? $"Assigned one factory to {ProductLabel(product)}"
            : $"Moved one factory from {line.OutputLabel} to {ProductLabel(product)}";
        return new WarOrderResult(true, feedback);
    }

    private void CheckIdleOwnership(float now)
    {
        List<int> released = null;
        foreach (int id in idleFactories)
        {
            if (UnitRegistry.TryGetUnit(new PersistentID { Id = (uint)id }, out Unit unit) &&
                unit is Building building && building != null &&
                TryReadLine(building, building.NetworkHQ, out Factory factory) && factory.IsServer)
            {
                if (!pausedJobs.TryGetValue(id, out var job))
                {
                    // A restored battle records idle IDs separately from the native production data.
                    RememberLine(factory);
                    pausedJobs[id] = (building.NetworkHQ, CycleProgress(factory, now));
                    continue;
                }
                if (job.Owner == building.NetworkHQ) continue;

                // A former owner's pause order does not follow a captured factory.
                factory.NetworklastProductionTime = now - job.Progress * factory.ProductionInterval;
            }
            (released ??= new List<int>()).Add(id);
        }
        if (released == null) return;
        foreach (int id in released)
        {
            idleFactories.Remove(id);
            pausedJobs.Remove(id);
        }
    }

    private void TickFactories()
    {
        if (!GameAccess.IsServer() || !FactoryOrdersEnabled()) return;
        var headquarters = FactionRegistry.GetAllHQs();
        if (headquarters == null) return;
        float now = CurrentMissionTime();
        CheckIdleOwnership(now);
        WarSnapshotView snapshot = model.ToSnapshotView();
        foreach (FactionHQ hq in headquarters)
        {
            byte side = sideMap.SideOf(hq);
            if (side != 0) UpdateProductionCycles(side, hq, snapshot, now, true);
        }
    }

    private void UpdateProductionCycles(byte side, FactionHQ hq, in WarSnapshotView snapshot, float now, bool deliver)
    {
        CollectFactoryRoster(side, hq, snapshot, productionLines, false);
        for (int i = 0; i < productionLines.Count; i++)
        {
            WarFactoryView line = productionLines[i];
            if (line.Idle || !ResolveLiveFactory(hq, line, out Factory factory)) continue;
            float interval = line.NominalInterval / line.ProductionRate;
            if (!float.IsFinite(interval) || interval <= 0f) continue;
            if (Math.Abs(interval - factory.ProductionInterval) > 0.001f)
            {
                RememberLine(factory);
                float progress = CycleProgress(factory, now);
                factory.NetworkproductionInterval = interval;
                factory.NetworklastProductionTime = now - interval * progress;
            }

            // SetFactory starts another permanent repeating job. Instead, use the existing native
            // delivery method when due. Its SyncVar timestamp also guards the stock scheduled call.
            if (!deliver || !originalLines.ContainsKey(factory) || now < factory.lastProductionTime + interval) continue;
            try { GameRefs.NativeCore.FactoryProduceUnit.Invoke(factory, null); }
            catch (Exception e) { PatchGuard.Report("Theater.FactoryDelivery", e); }
        }
    }

    internal bool AllowFactoryDelivery(Factory factory)
    {
        if (!GameAccess.IsServer() || !FactoryOrdersEnabled()) return true;
        Unit building = factory.attachedUnit;
        if (building != null && idleFactories.Contains((int)building.persistentID.Id)) return false;
        if (!originalLines.ContainsKey(factory)) return true;
        return building != null && !building.disabled && factory.isActiveAndEnabled &&
            CurrentMissionTime() >= factory.lastProductionTime + factory.ProductionInterval;
    }

    private static string ProductLabel(UnitDefinition product) =>
        !string.IsNullOrWhiteSpace(product.unitName) ? product.unitName :
        !string.IsNullOrWhiteSpace(product.code) ? product.code : product.jsonKey;

    private string FactoryName(GlobalPosition at, int id)
    {
        string area = "Factory";
        float nearest = float.MaxValue;
        for (int i = 0; i < model.Zones.Count; i++)
        {
            var zone = model.Zones[i];
            if (string.IsNullOrWhiteSpace(zone.Name)) continue;
            float dx = zone.X - at.x, dz = zone.Z - at.z;
            float distance = dx * dx + dz * dz;
            if (distance >= nearest) continue;
            nearest = distance;
            area = zone.Name;
        }
        return $"{area} #{id}";
    }
}

[HarmonyPatch]
internal static class WarProductionCyclePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.FactoryProduceUnit;
    private static bool Prepare() => TargetMethod() != null;

    // Fail closed on allocation if the native scheduler cannot be gated on this game build.
    internal static bool Installed()
    {
        if (!Prepare()) return false;
        var info = Harmony.GetPatchInfo(TargetMethod());
        if (info == null) return false;
        foreach (var prefix in info.Prefixes)
            if (prefix.PatchMethod?.DeclaringType == typeof(WarProductionCyclePatch)) return true;
        return false;
    }

    private static bool Prefix(Factory __instance)
    {
        try
        {
            WarSpineService service = WarSpineService.Active;
            return service == null || __instance == null || !__instance.IsServer || service.AllowFactoryDelivery(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Theater.FactoryCycle", e);
            return true;
        }
    }
}
