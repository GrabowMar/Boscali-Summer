using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed partial class WarSpineService
{
    // A battle save starts the mission again. Its registry IDs may change and its building
    // templates describe initial production, so bind the live job to the named building.
    private JArray SaveAllocations()
    {
        var saved = new JArray();
        if (!GameAccess.IsServer() || !FactoryOrdersEnabled()) return saved;
        var headquarters = FactionRegistry.GetAllHQs();
        if (headquarters == null) return saved;
        float now = CurrentMissionTime();
        CheckIdleOwnership(now);
        WarSnapshotView snapshot = model.ToSnapshotView();
        foreach (FactionHQ hq in headquarters)
        {
            byte side = sideMap.SideOf(hq);
            if (side == 0) continue;
            CollectFactoryRoster(side, hq, snapshot, productionLines, false);
            foreach (WarFactoryView line in productionLines)
            {
                if (!ResolveLiveFactory(hq, line, out Factory factory)) continue;
                string name = factory.attachedUnit.UniqueName;
                if (string.IsNullOrWhiteSpace(name)) continue;
                float fraction = line.Idle && pausedJobs.TryGetValue(line.Id, out var job)
                    ? job.Progress : CycleProgress(factory, now);
                saved.Add(new JObject
                {
                    ["name"] = name, ["owner"] = hq.faction.factionName, ["product"] = line.OutputKey,
                    ["nominal"] = line.NominalInterval, ["idle"] = line.Idle, ["progress"] = fraction,
                });
            }
        }
        return saved;
    }

    private void RestoreAllocations(JArray saved)
    {
        if (saved == null || !GameAccess.IsServer() || !FactoryOrdersEnabled()) return;
        var headquarters = FactionRegistry.GetAllHQs();
        if (headquarters == null) return;
        idleFactories.Clear();
        pausedJobs.Clear();
        var named = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (JToken token in saved)
            if (token is JObject entry && entry["name"]?.Type == JTokenType.String &&
                !string.IsNullOrWhiteSpace((string)entry["name"]))
                named[(string)entry["name"]] = entry;
        if (named.Count == 0) return;

        float now = CurrentMissionTime();
        WarSnapshotView snapshot = model.ToSnapshotView();
        foreach (FactionHQ hq in headquarters)
        {
            byte side = sideMap.SideOf(hq);
            if (side == 0) continue;
            CollectFactoryRoster(side, hq, snapshot, productionLines, false);
            foreach (WarFactoryView line in productionLines)
            {
                if (!ResolveLiveFactory(hq, line, out Factory factory)) continue;
                string name = factory.attachedUnit.UniqueName;
                if (string.IsNullOrEmpty(name) || !named.TryGetValue(name, out JObject row) ||
                    row["owner"]?.Type != JTokenType.String ||
                    !string.Equals((string)row["owner"], hq.faction.factionName, StringComparison.OrdinalIgnoreCase) ||
                    row["product"]?.Type != JTokenType.String || row["idle"]?.Type != JTokenType.Boolean ||
                    !TryCycleNumber(row["progress"], out float progress) || progress < 0f || progress > 1f ||
                    !TryResolveProduct(hq, (string)row["product"], out UnitDefinition product)) continue;

                // A destroyed original factory may have been the last mission entry for this
                // product. Recover its nominal duration from the surviving assignment only.
                if (!factoryIntervals.TryGetValue(product.jsonKey, out float nominal))
                {
                    if (!TryCycleNumber(row["nominal"], out nominal) || nominal <= 0f) continue;
                    RecordExtraProduct(side, product.jsonKey, nominal);
                }
                SetProductionCycle(factory, product, nominal, progress, now);
                named.Remove(name);
                if (!(bool)row["idle"]) continue;
                idleFactories.Add(line.Id);
                pausedJobs[line.Id] = (hq, progress);
            }
            UpdateProductionCycles(side, hq, snapshot, now, false);
        }
    }

    private static bool TryCycleNumber(JToken token, out float value)
    {
        value = 0f;
        return token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) &&
            float.TryParse(token.ToString(Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value);
    }
}
