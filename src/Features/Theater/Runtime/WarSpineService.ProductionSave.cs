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
/// The part of the war spine that writes and reloads OPS pools, accepted contracts, drawn fronts, generals, production,
/// national focuses, battle groups and air doctrine in a saved battle.
/// </summary>
internal sealed partial class WarSpineService
{
    private static int SavedInt(JObject item, string key) =>
        item[key] is JValue { Type: JTokenType.Integer } value && int.TryParse(value.ToString(), out int parsed) ? parsed : -1;

    private JArray SavePools()
    {
        var saved = new JArray();
        foreach (KeyValuePair<byte, Pool> entry in model.Pools)
        {
            // Offensives are not saved: give a running one's launch cost back, so ordering it again is not paid twice.
            float back = 0f;
            for (int i = 0; i < model.Offensives.Count; i++)
                if (model.Offensives[i].Side == entry.Key &&
                    model.Offensives[i].Phase is WarOffensivePhase.BuildUp or WarOffensivePhase.Attack)
                    back += WarSupplyLogic.OffensiveLaunchCost;
            saved.Add(new JObject
            {
                ["side"] = entry.Key, ["balance"] = entry.Value.Balance + back, ["spent"] = Math.Max(0f, entry.Value.SpentTotal - back),
            });
        }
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

    // Only accepted contracts are the player's own; offered ones are made again from the loaded war.
    private JArray SaveContracts()
    {
        var saved = new JArray();
        for (int i = 0; i < model.Contracts.Count; i++)
        {
            WarContract c = model.Contracts[i];
            if (c.Status != WarContractStatus.Active) continue;
            var row = new JObject
            {
                ["side"] = c.Side, ["kind"] = (int)c.Kind, ["zone"] = c.TargetZoneId, ["front"] = c.TargetFrontId,
                ["link"] = c.TargetLinkId, ["tag"] = c.SourceTag, ["title"] = c.Title, ["detail"] = c.Detail,
                ["target"] = c.TargetName, ["x"] = c.X, ["z"] = c.Z, ["radius"] = c.RadiusM, ["money"] = c.Money, ["xp"] = c.Xp,
                ["progress"] = c.Progress, ["left"] = c.ExpiresAt - model.GameTime, ["holder"] = c.AcceptedByName,
            };
            SaveFrontKey(row, c.TargetFrontId);
            saved.Add(row);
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
            if (side <= 0 || side > byte.MaxValue || (uint)kind > (uint)WarContractKind.VipStrike || string.IsNullOrEmpty(tag) ||
                !TryCycleNumber(row["x"], out float x) || !TryCycleNumber(row["z"], out float z) ||
                !TryCycleNumber(row["radius"], out float radius) || !TryCycleNumber(row["progress"], out float progress) ||
                !TryCycleNumber(row["left"], out float left)) continue;
            // The loaded war may already offer the same job: the accepted one replaces it.
            for (int i = model.Contracts.Count - 1; i >= 0; i--)
                if (model.Contracts[i].Side == side && model.Contracts[i].SourceTag == tag) model.RemoveContract(model.Contracts[i].Id);
            // Saves are single player, so whoever loads is the pilot who accepted it.
            model.UpsertContract(new WarContract(model.AllocateContractId(), (byte)side, (WarContractKind)kind,
                SavedInt(row, "zone"), ResolveSavedFront(row, (byte)side, SavedInt(row, "front")), SavedInt(row, "link"), tag,
                (string)row["title"], (string)row["detail"], (string)row["target"], x, z, radius,
                SavedInt(row, "money"), SavedInt(row, "xp"), model.GameTime + left, WarContractStatus.Active, progress,
                LocalPlayerId(), (string)row["holder"]));
        }
    }

    // Saved drawn front id to the id it has after the load.
    private readonly Dictionary<int, int> drawnFrontIds = new Dictionary<int, int>(4);

    private void SaveFrontKey(JObject row, int frontId)
    {
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (f.Id != frontId || f.LinkIds.Length == 0) continue;
            row["frontHq"] = f.HqZoneId;
            row["frontLink"] = f.LinkIds[0];
            return;
        }
    }

    // Automatic fronts are renumbered while a save is applied: find them again by side, HQ and boundary.
    private int ResolveSavedFront(JObject row, byte side, int savedId)
    {
        if (savedId <= 0) return savedId;
        if (drawnFrontIds.TryGetValue(savedId, out int drawnId)) return drawnId;
        int hq = SavedInt(row, "frontHq"), link = SavedInt(row, "frontLink");
        if (hq < 0 || link < 0) return savedId; // older save
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (!f.IsPlayerDrawn && f.Side == side && f.HqZoneId == hq && Array.IndexOf(f.LinkIds, link) >= 0) return f.Id;
        }
        return 0;
    }

    private JArray SaveDrawnFronts()
    {
        var arr = new JArray();
        for (int i = 0; i < model.Fronts.Count; i++)
        {
            Front f = model.Fronts[i];
            if (!f.IsPlayerDrawn || f.ControlPoints == null || f.ControlPoints.Length < 2) continue;
            var pts = new JArray();
            for (int p = 0; p < f.ControlPoints.Length; p++)
                pts.Add(new JArray { f.ControlPoints[p].X, f.ControlPoints[p].Z });
            var linkIds = new JArray();
            if (f.LinkIds != null)
                for (int l = 0; l < f.LinkIds.Length; l++)
                    linkIds.Add(f.LinkIds[l]);
            WarDirective d = f.Directive;
            arr.Add(new JObject
            {
                ["id"] = f.Id,
                ["side"] = f.Side,
                ["fallback"] = f.IsFallbackLine,
                ["posture"] = (int)f.Posture,
                ["tempo"] = (int)f.Aggressiveness,
                ["intent"] = (int)d.Intent,
                ["priority"] = (int)d.Priority,
                ["support"] = (int)d.Support,
                ["objective"] = d.ObjectiveId,
                ["airAssault"] = d.AirAssault,
                ["linkIds"] = linkIds,
                ["points"] = pts,
            });
        }
        return arr;
    }

    private void RestoreDrawnFronts(JArray saved)
    {
        drawnFrontIds.Clear();
        if (saved == null) return;
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int side = SavedInt(row, "side");
            if (side <= 0 || side > byte.MaxValue) continue;
            if (row["points"] is not JArray ptsArr || ptsArr.Count < 2 || ptsArr.Count > WarRules.MaxFrontControlPoints) continue;
            var pts = new WarPoint[ptsArr.Count];
            bool ok = true;
            for (int p = 0; p < ptsArr.Count; p++)
            {
                if (ptsArr[p] is JArray pair && pair.Count >= 2 &&
                    TryCycleNumber(pair[0], out float px) && TryCycleNumber(pair[1], out float pz))
                    pts[p] = new WarPoint(px, pz);
                else { ok = false; break; }
            }
            if (!ok) continue;

            int[] restoredLinks = Array.Empty<int>();
            if (row["linkIds"] is JArray linkArr && linkArr.Count > 0)
            {
                var validLinks = new List<int>(linkArr.Count);
                for (int l = 0; l < linkArr.Count; l++)
                {
                    if (linkArr[l] is JValue { Type: JTokenType.Integer } lv &&
                        int.TryParse(lv.ToString(), out int lid) && model.TryGetLink(lid, out _))
                        validLinks.Add(lid);
                }
                if (validLinks.Count > 0) restoredLinks = validLinks.ToArray();
            }

            int savedId = SavedInt(row, "id");
            bool taken = false;
            for (int f = 0; f < model.Fronts.Count; f++)
                taken |= model.Fronts[f].Id == savedId &&
                    (!model.Fronts[f].IsPlayerDrawn || drawnFrontIds.ContainsValue(savedId));
            int id = savedId <= 0 || savedId == int.MaxValue || taken ? model.AllocateFrontId() : savedId;
            if (savedId > 0) drawnFrontIds[savedId] = id;
            bool isFallback = row["fallback"]?.Type == JTokenType.Boolean && (bool)row["fallback"];
            int posture = SavedInt(row, "posture"), tempo = SavedInt(row, "tempo");
            WarPosture resolvedPosture = (uint)posture <= (uint)WarPosture.Breakthrough
                ? (WarPosture)posture
                : (isFallback ? WarPosture.FallBack : WarPosture.Hold);
            WarDirective directive = new WarDirective
            {
                Intent = isFallback ? WarIntent.Withdraw : WarIntent.Hold,
                Priority = WarPriority.Normal,
                Support = WarSupport.Auto,
            };
            int intentVal = SavedInt(row, "intent");
            int prioVal = SavedInt(row, "priority");
            int supVal = SavedInt(row, "support");
            if ((uint)intentVal <= (uint)WarIntent.Secure &&
                (uint)prioVal <= (uint)WarPriority.Economy &&
                (uint)supVal <= (uint)WarSupport.Manual)
            {
                int objId = SavedInt(row, "objective");
                if (objId < 0) objId = 0;
                bool airAssault = row["airAssault"]?.Type == JTokenType.Boolean && (bool)row["airAssault"];
                var candidate = new WarDirective
                {
                    Intent = (WarIntent)intentVal,
                    Priority = (WarPriority)prioVal,
                    Support = (WarSupport)supVal,
                    ObjectiveId = objId,
                    AirAssault = airAssault,
                };
                if (candidate.IsValid &&
                    (candidate.Intent != WarIntent.Secure ||
                     (model.TryGetZone(candidate.ObjectiveId, out Zone objZone) && objZone.Owner != (byte)side)))
                    directive = candidate;
            }

            var fr = new Front(
                id,
                (byte)side,
                componentId: 0,
                linkIds: restoredLinks,
                regimentIds: Array.Empty<int>(),
                posture: resolvedPosture,
                aggressiveness: (uint)tempo <= (uint)WarAggressiveness.Rush ? (WarAggressiveness)tempo : WarAggressiveness.Balanced,
                hqZoneId: FindNearestFriendlyZoneId((byte)side, pts[pts.Length / 2].X, pts[pts.Length / 2].Z),
                isPlayerDrawn: true,
                isFallbackLine: isFallback,
                controlPoints: pts,
                executePlan: !isFallback)
            {
                Directive = directive,
            };
            model.UpsertPlayerFront(fr);
        }
    }

    private JArray SaveGenerals()
    {
        var arr = new JArray();
        for (int i = 0; i < model.Generals.Count; i++)
        {
            WarGeneral g = model.Generals[i];
            var row = new JObject
            {
                ["id"] = g.Id,
                ["side"] = g.Side,
                ["status"] = (int)g.Status,
                ["attachKind"] = (int)g.AttachmentKind,
                ["attachTarget"] = g.AttachmentTargetId,
                ["x"] = g.X,
                ["z"] = g.Z,
            };
            if (g.AttachmentKind == WarGeneralAttachmentKind.Front) SaveFrontKey(row, g.AttachmentTargetId);
            arr.Add(row);
        }
        return arr;
    }

    private void RestoreGenerals(JArray saved)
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
            if (TryCycleNumber(row["x"], out float gx) && TryCycleNumber(row["z"], out float gz))
            {
                g.X = gx;
                g.Z = gz;
            }
            int kindVal = (int?)row["attachKind"] ?? 0;
            int targetId = (int?)row["attachTarget"] ?? 0;
            if (kindVal == (int)WarGeneralAttachmentKind.Front) targetId = ResolveSavedFront(row, g.Side, targetId);
            if (kindVal > 0 && kindVal <= (int)WarGeneralAttachmentKind.TheaterHq)
                WarTheaterRules.AssignGeneral(model, g.Side, g.Id, (WarGeneralAttachmentKind)kindVal, targetId, instant: true);
        }
        WarTheaterRules.EnsureSideGeneralsAndEffects(model);
    }

    private JArray SaveCategoryAndFocus()
    {
        var arr = new JArray();
        foreach (KeyValuePair<byte, WarSideState> kv in model.SideStates)
        {
            WarSideState st = kv.Value;
            var pts = new JArray();
            for (int i = 0; i < WarCategoryProduction.CategoryCount; i++)
                pts.Add(st.Production.Points[i]);

            arr.Add(new JObject
            {
                ["side"] = st.Side,
                ["points"] = pts,
                ["synthetic"] = st.Production.SyntheticCapacity,
                ["factories"] = st.Production.PeakFactories,
                ["activeFocus"] = st.Focus.ActiveFocusId,
                ["activeElapsed"] = st.Focus.ActiveElapsedSec,
                ["completedMask"] = st.Focus.CompletedMask.ToString(CultureInfo.InvariantCulture),
                ["gdp"] = st.Economy.GdpMillions,
                ["mpTotal"] = st.Economy.ManpowerTotal,
                ["mpCasualties"] = st.Economy.ManpowerCasualties,
            });
        }
        return arr;
    }

    private void RestoreCategoryAndFocus(JArray saved)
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
                if (sum < WarCategoryProduction.MinTotalPoints)
                    st.Production.ResetDefaults();
            }

            if (TryCycleNumber(row["synthetic"], out float synth) && synth >= 0f)
                st.Production.SyntheticCapacity = synth;
            st.Production.PeakFactories = Math.Max(0, (int?)row["factories"] ?? 0);

            st.Focus.ActiveFocusId = Math.Clamp((int?)row["activeFocus"] ?? 0, 0, WarFocusTree.FocusCountPerSide);
            if (TryCycleNumber(row["activeElapsed"], out float elapsed) && elapsed >= 0f)
                st.Focus.ActiveElapsedSec = elapsed;

            if (row["completedMask"]?.Type == JTokenType.String &&
                ulong.TryParse((string)row["completedMask"], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong mask))
            {
                st.Focus.CompletedMask = mask;
                WarFocusTree.SyncFocusEffects(model, side, mask);
            }

            if (TryCycleNumber(row["gdp"], out float gdp) && gdp > 0f)
                st.Economy.GdpMillions = gdp;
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
            if (g.IsAutoAdopted && g.FrontId <= 0) continue;
            var row = new JObject
            {
                ["id"] = g.Id,
                ["side"] = g.Side,
                ["name"] = g.Name,
                ["template"] = (int)g.Template,
                ["frontId"] = g.FrontId,
                ["slot"] = g.FrontSlotIndex,
                ["targetZone"] = g.TargetZoneId,
                ["mission"] = (int)g.Mission,
                ["stance"] = (int)g.Stance,
                ["readiness"] = g.Readiness,
                ["maxCount"] = g.MaxCount,
                ["x"] = g.X,
                ["z"] = g.Z,
                ["heading"] = g.HeadingDeg,
                ["auto"] = g.IsAutoAdopted,
            };
            SaveFrontKey(row, g.FrontId);
            arr.Add(row);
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
            int id = SavedInt(row, "id");
            if (id <= 0) id = model.AllocateGroupId();
            int tmpl = SavedInt(row, "template");
            int frontId = ResolveSavedFront(row, (byte)side, SavedInt(row, "frontId"));
            int slot = SavedInt(row, "slot");
            int targetZone = SavedInt(row, "targetZone");
            int mission = SavedInt(row, "mission");
            int stance = SavedInt(row, "stance");
            int maxCount = SavedInt(row, "maxCount");
            float readiness = TryCycleNumber(row["readiness"], out float r) ? r : 1f;
            float gx = TryCycleNumber(row["x"], out float x) ? x : 0f;
            float gz = TryCycleNumber(row["z"], out float z) ? z : 0f;
            float heading = TryCycleNumber(row["heading"], out float h) ? h : 0f;
            string name = row["name"]?.ToString() ?? string.Empty;

            if (frontId >= 0 && WarOrders.FindSideFront(model, (byte)side, frontId) == null)
            {
                frontId = 0;
                slot = -1;
            }
            if (targetZone > 0 && !model.TryGetZone(targetZone, out _))
                targetZone = FindNearestFriendlyZoneId((byte)side, gx, gz);

            WarGroupTemplate groupTemplate = (uint)tmpl < WarBrigadeCatalog.GroupTemplateCount
                ? (WarGroupTemplate)tmpl
                : WarGroupTemplate.Mechanized;
            WarGroupMission groupMission = (uint)mission <= (uint)WarGroupMission.Reserve
                ? (WarGroupMission)mission
                : (frontId > 0 ? WarGroupMission.Frontline : WarGroupMission.Reserve);
            WarGroupStance groupStance = (uint)stance <= (uint)WarGroupStance.HoldFire
                ? (WarGroupStance)stance
                : WarGroupStance.Balanced;

            var group = new BattleGroup(
                id,
                (byte)side,
                name,
                groupTemplate,
                frontId: frontId,
                frontSlotIndex: slot,
                targetZoneId: targetZone,
                mission: groupMission,
                stance: groupStance,
                readiness: readiness,
                aliveCount: 0,
                maxCount: maxCount > 0 ? Math.Clamp(maxCount, 1, WarRules.MaxVehiclesPerGroup) : WarBrigadeCatalog.GetGroupTotalUnitCount(groupTemplate, (byte)side),
                x: gx,
                z: gz,
                headingDeg: heading,
                leaderUnitId: 0,
                isAutoAdopted: (bool?)row["auto"] ?? false,
                isSettledHold: false,
                spottedByMask: 0,
                unitIds: Array.Empty<int>()) { Restored = true };
            model.UpsertGroup(group, topologyChange: true);
        }
        drawnFrontIds.Clear();
        loadGroupRebindUntil = Time.time + 25f;
        nextStrayAdoptAt = 0f;
    }

    private JArray SaveAirDoctrines()
    {
        var arr = new JArray();
        for (int i = 0; i < model.AirDoctrines.Count; i++)
        {
            WarAirDoctrineState d = model.AirDoctrines[i];
            arr.Add(new JObject
            {
                ["side"] = d.Side,
                ["priority"] = (int)d.Priority,
                ["size"] = (int)d.FormationSize,
            });
        }
        return arr;
    }

    private void RestoreAirDoctrines(JArray saved)
    {
        if (saved == null) return;
        foreach (JToken token in saved)
        {
            if (token is not JObject row) continue;
            int side = SavedInt(row, "side");
            if (side <= 0 || side > byte.MaxValue) continue;
            int prio = SavedInt(row, "priority");
            int size = SavedInt(row, "size");
            WarAirDoctrineState doc = model.GetOrCreateAirDoctrine((byte)side);
            doc.Priority = (uint)prio <= (uint)WarAirPriority.AirAssault
                ? (WarAirPriority)prio
                : WarAirPriority.Balanced;
            doc.FormationSize = size switch
            {
                (int)WarFormationSize.Pair2 => WarFormationSize.Pair2,
                (int)WarFormationSize.Package6 => WarFormationSize.Package6,
                _ => WarFormationSize.Flight4,
            };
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
