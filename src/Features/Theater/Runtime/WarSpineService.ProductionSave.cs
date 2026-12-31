using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain;

namespace BoscaliSummer.Features.Theater.Runtime;

/// <summary>
/// BattleSaves "war" v2 persistence: zones, sectors, links, OPS pools, category production/economy,
/// generals (legacy posts mapped to owning sector), army groups, accepted contracts, and plants.
/// Removed v1 keys (sides/morale/doctrine, directives, airDoctrines, activeFocus, completedMask) are silently ignored.
/// </summary>
internal sealed partial class WarSpineService
{
    private static int SavedInt(JObject item, string key) =>
        item[key] is JValue { Type: JTokenType.Integer } value && int.TryParse(value.ToString(), out int parsed) ? parsed : -1;

    private void ApplySaveStub(JObject obj)
    {
        if (obj["zones"] is JArray savedZones)
        {
            for (int i = 0; i < savedZones.Count; i++)
            {
                if (!(savedZones[i] is JObject item)) continue;
                int id = SavedInt(item, "id");
                if (!model.TryGetZone(id, out Zone z)) continue;
                int savedOwner = SavedInt(item, "owner");
                byte owner = (uint)savedOwner <= byte.MaxValue ? (byte)savedOwner : z.Owner;
                if (z.Kind == WarZoneKind.Airbase)
                    owner = zoneAirbases.TryGetValue(id, out Airbase airbase) && airbase != null && !airbase.UnitDestroyed()
                        ? sideMap.SideOf(airbase.CurrentHQ) : z.Owner;
                if (owner != z.Owner) model.SetZoneOwner(z.Id, owner);
                model.UpdateZoneMetrics(z.Id,
                    TryCycleNumber(item["strength"], out float strength) ? strength : z.Strength,
                    TryCycleNumber(item["supply"], out float supply) ? supply : z.Supply);
            }
        }
        if (obj["sectors"] is JArray savedSectors) RestoreSectors(savedSectors, GetLocalSide());
        if (obj["links"] is JArray savedLinks)
            for (int i = 0; i < savedLinks.Count; i++)
                if (savedLinks[i] is JObject l && TryCycleNumber(l["entrench"], out float entrench))
                    model.UpdateLinkEntrench(SavedInt(l, "id"), entrench);

        idleFactories.Clear();
        if (obj["idleFactories"] is JArray idle)
            foreach (JToken item in idle)
                if (item.Type == JTokenType.Integer && int.TryParse(item.ToString(), out int id) && id > 0)
                    idleFactories.Add(id);

        bool isV2Save = SavedInt(obj, "version") >= 2;
        if ((obj["category"] ?? obj["categoryFocus"]) is JArray catArr) RestoreCategoryAndEconomy(catArr);
        if (obj["pools"] is JArray pools) RestorePools(pools);
        if (obj["generals"] is JArray savedGens) RestoreGenerals(savedGens, isV2Save);
        if (obj["groups"] is JArray savedGroups) RestoreBattleGroups(savedGroups);
        if (obj["contracts"] is JArray savedContracts) RestoreContracts(savedContracts);
        if (plantService != null && obj["plants"] is JArray savedPlants) plantService.RestoreSave(savedPlants);
        if (fortressService != null && obj["fortresses"] is JArray savedFortresses) fortressService.RestoreSave(savedFortresses);

        model.RefreshSectorRollups();
        SyncSectorEconomies();
        byte local = GetLocalSide();
        if (local != 0 && SavedInt(obj, "seat") == local) TakeSeatLocal();
        Restores++;
    }

    private JArray SaveSectors(byte localSide)
    {
        var arr = new JArray();
        for (int i = 0; i < model.Sectors.Count; i++)
        {
            Sector s = model.Sectors[i];
            arr.Add(new JObject
            {
                ["id"] = s.Id,
                ["anchorZoneId"] = s.AnchorZoneId,
                ["owner"] = s.Owner,
                ["contender"] = s.ContenderOwner,
                ["holdS"] = s.CaptureHoldSeconds,
                ["order"] = localSide != 0 ? (int)model.GetSectorOrder(localSide, s.Id) : 0,
            });
        }
        return arr;
    }

    private void RestoreSectors(JArray saved, byte localSide)
    {
        for (int i = 0; i < saved.Count; i++)
        {
            if (!(saved[i] is JObject row)) continue;
            int anchorZone = SavedInt(row, "anchorZoneId");
            Sector sec = null;
            if (anchorZone > 0)
            {
                for (int s = 0; s < model.Sectors.Count; s++)
                    if (model.Sectors[s].AnchorZoneId == anchorZone) { sec = model.Sectors[s]; break; }
            }
            if (sec == null)
            {
                int sid = SavedInt(row, "id");
                if (sid > 0) model.TryGetSector(sid, out sec);
            }
            if (sec == null) continue;
            int savedOwner = SavedInt(row, "owner");
            if ((uint)savedOwner <= byte.MaxValue) sec.Owner = (byte)savedOwner;
            int savedCont = SavedInt(row, "contender");
            sec.ContenderOwner = (uint)savedCont <= byte.MaxValue ? (byte)savedCont : (byte)0;
            if (TryCycleNumber(row["holdS"], out float holdS) && holdS >= 0f)
            {
                sec.CaptureHoldSeconds = holdS;
                sec.CaptureProgress01 = sec.ZoneIds.Length <= 1
                    ? 0f
                    : Zone.Clamp01(holdS / ZoneCaptureRules.SectorCaptureHoldSeconds);
            }
            int savedOrd = SavedInt(row, "order");
            if (localSide != 0 && (uint)savedOrd <= (uint)WarSectorOrderKind.Reserve)
                model.SetSectorOrder(localSide, sec.Id, (WarSectorOrderKind)savedOrd);
        }
    }

    private JArray SavePools()
    {
        var saved = new JArray();
        foreach (KeyValuePair<byte, Pool> entry in model.Pools)
            saved.Add(new JObject { ["side"] = entry.Key, ["balance"] = entry.Value.Balance, ["spent"] = Math.Max(0f, entry.Value.SpentTotal) });
        return saved;
    }

    private void RestorePools(JArray saved)
    {
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int side = SavedInt(row, "side");
            if (side <= 0 || side > byte.MaxValue ||
                !TryCycleNumber(row["balance"], out float balance) || balance < 0f ||
                !TryCycleNumber(row["spent"], out float spent) || spent < 0f) continue;
            model.SetPool((byte)side, new Pool(balance, WarSupplyLogic.ComputeIncomePerMin(model, (byte)side), spent));
        }
    }

    private JArray SaveContracts()
    {
        var saved = new JArray();
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status != WarContractStatus.Active) continue;
            saved.Add(new JObject
            {
                ["side"] = c.Side, ["kind"] = (int)c.Kind, ["zone"] = c.TargetZoneId, ["sector"] = c.SectorId,
                ["link"] = c.TargetLinkId, ["tag"] = c.SourceTag, ["title"] = c.Title, ["detail"] = c.Detail,
                ["target"] = c.TargetName, ["x"] = c.X, ["z"] = c.Z, ["radius"] = c.RadiusM, ["money"] = c.Money, ["xp"] = c.Xp,
                ["progress"] = c.Progress, ["left"] = c.ExpiresAt - model.GameTime, ["holder"] = c.AcceptedByName,
            });
        }
        return saved;
    }

    private void RestoreContracts(JArray saved)
    {
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int side = SavedInt(row, "side"), kind = SavedInt(row, "kind");
            string tag = (string)row["tag"];
            if (side <= 0 || side > byte.MaxValue || (uint)kind > (uint)WarContractKind.PlantStrike ||
                kind == (int)WarContractKind.StrikeHq || string.IsNullOrEmpty(tag) ||
                !TryCycleNumber(row["x"], out float x) || !TryCycleNumber(row["z"], out float z) ||
                !TryCycleNumber(row["radius"], out float radius) || !TryCycleNumber(row["progress"], out float progress) ||
                !TryCycleNumber(row["left"], out float left)) continue;
            for (int i = model.Contracts.Count - 1; i >= 0; i--)
                if (model.Contracts[i].Side == side && model.Contracts[i].SourceTag == tag) model.RemoveContract(model.Contracts[i].Id);
            int zoneId = SavedInt(row, "zone");
            int secId = SavedInt(row, "sector");
            if (secId <= 0 && zoneId > 0) secId = model.GetSectorIdOfZone(zoneId);
            model.UpsertContract(new WarContract(model.AllocateContractId(), (byte)side, (WarContractKind)kind,
                zoneId, SavedInt(row, "link"), tag,
                (string)row["title"], (string)row["detail"], (string)row["target"], x, z, radius,
                SavedInt(row, "money"), SavedInt(row, "xp"), model.GameTime + left, WarContractStatus.Active, progress,
                LocalPlayerId(), (string)row["holder"], secId));
        }
    }

    private JArray SaveGenerals()
    {
        var arr = new JArray();
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            arr.Add(new JObject
            {
                ["id"] = g.Id, ["side"] = g.Side, ["status"] = (int)g.Status,
                ["attachKind"] = (int)g.AttachmentKind, ["attachTarget"] = g.AttachmentTargetId,
                ["x"] = g.X, ["z"] = g.Z,
            });
        }
        return arr;
    }

    private void RestoreGenerals(JArray saved, bool isV2Save)
    {
        if (saved == null) return;
        WarTheaterRules.EnsureSideGeneralsAndEffects(model);
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int id = (int?)row["id"] ?? 0;
            WarGeneral g = model.FindGeneral(id);
            if (g == null) continue;
            int statusVal = (int?)row["status"] ?? 0;
            if (statusVal == (int)WarGeneralStatus.Kia)
            {
                g.Status = WarGeneralStatus.Kia;
                g.AttachmentKind = WarGeneralAttachmentKind.Unassigned;
                g.AttachmentTargetId = 0;
                g.PhysicalUnitId = 0;
                model.RemoveEffectsBySource(WarGeneralCatalog.EffectSourceKey(g.Id));
                continue;
            }
            if (TryCycleNumber(row["x"], out float gx) && TryCycleNumber(row["z"], out float gz)) { g.X = gx; g.Z = gz; }
            int kindVal = (int?)row["attachKind"] ?? 0;
            int targetId = (int?)row["attachTarget"] ?? 0;
            if (row["frontHq"] != null) targetId = SavedInt(row, "frontHq");
            if (!isV2Save)
            {
                // Legacy v1 enums: Objective=1, Factory=2, City=3 -> Sector; TheaterHq=4 -> TheaterHq.
                if (kindVal == 4)
                    WarTheaterRules.AssignGeneral(model, g.Side, g.Id, WarGeneralAttachmentKind.TheaterHq, 0, instant: true);
                else if (kindVal is 1 or 2 or 3 && targetId > 0)
                {
                    int mappedSec = model.GetSectorIdOfZone(targetId);
                    if (mappedSec > 0)
                        WarTheaterRules.AssignGeneral(model, g.Side, g.Id, WarGeneralAttachmentKind.Sector, mappedSec, instant: true);
                }
            }
            else if (kindVal == (int)WarGeneralAttachmentKind.Sector)
            {
                int resolvedSec = model.TryGetSector(targetId, out _) ? targetId : model.GetSectorIdOfZone(targetId);
                if (resolvedSec > 0)
                    WarTheaterRules.AssignGeneral(model, g.Side, g.Id, WarGeneralAttachmentKind.Sector, resolvedSec, instant: true);
            }
            else if (kindVal == (int)WarGeneralAttachmentKind.Group)
            {
                WarTheaterRules.AssignGeneral(model, g.Side, g.Id, WarGeneralAttachmentKind.Group, targetId, instant: true);
            }
            else if (kindVal == (int)WarGeneralAttachmentKind.TheaterHq)
            {
                WarTheaterRules.AssignGeneral(model, g.Side, g.Id, WarGeneralAttachmentKind.TheaterHq, targetId, instant: true);
            }
        }
        WarTheaterRules.EnsureSideGeneralsAndEffects(model);
    }

    private JArray SaveCategoryAndEconomy()
    {
        var arr = new JArray();
        foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates)
        {
            WarSideState st = kv.Value;
            var pts = new JArray();
            for (int i = 0; i < WarCategoryProduction.CategoryCount; i++) pts.Add(st.Production.Points[i]);
            arr.Add(new JObject
            {
                ["side"] = st.Side,
                ["points"] = pts,
                ["synthetic"] = st.Production.SyntheticCapacity,
                ["factories"] = st.Production.PeakFactories,
                ["gdp"] = st.Economy.GdpMillions,
                ["mpTotal"] = st.Economy.ManpowerTotal,
                ["mpCasualties"] = st.Economy.ManpowerCasualties,
            });
        }
        return arr;
    }

    private void RestoreCategoryAndEconomy(JArray saved)
    {
        if (saved == null) return;
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int savedSide = SavedInt(row, "side");
            if (savedSide <= 0 || savedSide > byte.MaxValue) continue;
            byte side = (byte)savedSide;
            WarSideState st = model.GetOrCreateSideState(side);
            if (row["points"] is JArray pts && pts.Count == WarCategoryProduction.CategoryCount)
            {
                int sum = 0;
                for (int i = 0; i < WarCategoryProduction.CategoryCount; i++)
                {
                    int v = Math.Clamp((int?)pts[i] ?? 0, 0, WarCategoryProduction.MaxPointsPerCategory);
                    st.Production.Points[i] = v;
                    sum += v;
                }
                if (sum < WarCategoryProduction.MinTotalPoints) st.Production.ResetDefaults();
            }
            if (TryCycleNumber(row["synthetic"], out float synth) && synth >= 0f) st.Production.SyntheticCapacity = synth;
            st.Production.PeakFactories = Math.Max(0, (int?)row["factories"] ?? 0);
            if (TryCycleNumber(row["gdp"], out float gdp) && gdp > 0f) st.Economy.GdpMillions = gdp;
            int mpTotal = (int?)row["mpTotal"] ?? 0;
            if (mpTotal > 0) st.Economy.ManpowerTotal = mpTotal;
            int mpCas = (int?)row["mpCasualties"] ?? 0;
            if (mpCas >= 0) st.Economy.ManpowerCasualties = mpCas;
            WarCategoryProduction.RecomputeDerivedMetrics(model, side);
        }
    }

    private JArray SaveBattleGroups()
    {
        var arr = new JArray();
        for (int i = 0; i < model.Groups.Count; i++)
        {
            BattleGroup g = model.Groups[i];
            if (g.IsAutoAdopted && g.Mission == WarGroupMission.Garrison) continue;
            arr.Add(new JObject
            {
                ["id"] = g.Id, ["side"] = g.Side, ["name"] = g.Name, ["template"] = (int)g.Template,
                ["targetZone"] = g.TargetZoneId, ["targetSector"] = g.AssignedSectorId, ["sectorOrder"] = (int)g.SectorOrder,
                ["mission"] = (int)g.Mission, ["stance"] = (int)g.Stance, ["readiness"] = g.Readiness,
                ["maxCount"] = g.MaxCount, ["x"] = g.X, ["z"] = g.Z, ["heading"] = g.HeadingDeg, ["auto"] = g.IsAutoAdopted,
            });
        }
        return arr;
    }

    private void RestoreBattleGroups(JArray saved)
    {
        if (saved == null) return;
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int side = SavedInt(row, "side");
            if (side <= 0 || side > byte.MaxValue) continue;
            int id = SavedInt(row, "id"); if (id <= 0) id = model.AllocateGroupId();
            int tmpl = SavedInt(row, "template"), targetZone = SavedInt(row, "targetZone");
            int targetSector = SavedInt(row, "targetSector"), secOrder = SavedInt(row, "sectorOrder");
            int mission = SavedInt(row, "mission"), stance = SavedInt(row, "stance"), maxCount = SavedInt(row, "maxCount");
            float readiness = TryCycleNumber(row["readiness"], out float r) ? r : 1f;
            float gx = TryCycleNumber(row["x"], out float x) ? x : 0f;
            float gz = TryCycleNumber(row["z"], out float z) ? z : 0f;
            float heading = TryCycleNumber(row["heading"], out float h) ? h : 0f;
            string name = row["name"]?.ToString() ?? string.Empty;

            if (targetZone > 0 && !model.TryGetZone(targetZone, out _))
                targetZone = FindNearestFriendlyZoneId((byte)side, gx, gz);
            if (targetSector <= 0 || !model.TryGetSector(targetSector, out _))
                targetSector = targetZone > 0 ? model.GetSectorIdOfZone(targetZone) : 0;

            WarGroupTemplate groupTemplate = (uint)tmpl < WarGroupCatalog.GroupTemplateCount ? (WarGroupTemplate)tmpl : WarGroupTemplate.Mechanized;
            WarGroupMission groupMission = mission is (int)WarGroupMission.Garrison or (int)WarGroupMission.Reserve ? (WarGroupMission)mission : WarGroupMission.Objective;
            WarGroupStance groupStance = (uint)stance <= (uint)WarGroupStance.HoldFire ? (WarGroupStance)stance : WarGroupStance.Balanced;
            WarSectorOrderKind resolvedOrder = (uint)secOrder <= (uint)WarSectorOrderKind.Reserve
                ? (WarSectorOrderKind)secOrder
                : (groupMission == WarGroupMission.Reserve ? WarSectorOrderKind.Reserve : WarSectorOrderKind.Garrison);

            var group = new BattleGroup(
                id, (byte)side, name, groupTemplate, targetZone, groupMission, groupStance, readiness, 0,
                maxCount > 0 ? Math.Clamp(maxCount, 1, WarRules.MaxVehiclesPerGroup) : WarGroupCatalog.GetGroupTotalUnitCount(groupTemplate, (byte)side),
                gx, gz, heading, 0, (bool?)row["auto"] ?? false, false, 0, Array.Empty<int>(),
                assignedSectorId: targetSector, sectorOrder: resolvedOrder) { Restored = true };
            model.UpsertGroup(group, topologyChange: true);
        }
        loadGroupRebindUntil = Time.time + 25f;
        nextStrayAdoptAt = 0f;
    }

    private static bool TryCycleNumber(JToken token, out float value)
    {
        value = 0f;
        return token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) &&
            float.TryParse(token.ToString(Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value);
    }
}
