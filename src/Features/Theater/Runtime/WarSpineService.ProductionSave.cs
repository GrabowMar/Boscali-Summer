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
                ["side"] = c.Side, ["kind"] = (int)c.Kind, ["zone"] = c.TargetZoneId,
                ["link"] = c.TargetLinkId, ["tag"] = c.SourceTag, ["title"] = c.Title, ["detail"] = c.Detail,
                ["target"] = c.TargetName, ["x"] = c.X, ["z"] = c.Z, ["radius"] = c.RadiusM, ["money"] = c.Money, ["xp"] = c.Xp,
                ["progress"] = c.Progress, ["left"] = c.ExpiresAt - model.GameTime, ["holder"] = c.AcceptedByName,
            };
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
            if (side <= 0 || side > byte.MaxValue || (uint)kind > (uint)WarContractKind.VipStrike ||
                kind == (int)WarContractKind.StrikeHq || string.IsNullOrEmpty(tag) || // front headquarters are gone
                !TryCycleNumber(row["x"], out float x) || !TryCycleNumber(row["z"], out float z) ||
                !TryCycleNumber(row["radius"], out float radius) || !TryCycleNumber(row["progress"], out float progress) ||
                !TryCycleNumber(row["left"], out float left)) continue;
            // The loaded war may already offer the same job: the accepted one replaces it.
            for (int i = model.Contracts.Count - 1; i >= 0; i--)
                if (model.Contracts[i].Side == side && model.Contracts[i].SourceTag == tag) model.RemoveContract(model.Contracts[i].Id);
            // Saves are single player, so whoever loads is the pilot who accepted it.
            model.UpsertContract(new WarContract(model.AllocateContractId(), (byte)side, (WarContractKind)kind,
                SavedInt(row, "zone"), SavedInt(row, "link"), tag,
                (string)row["title"], (string)row["detail"], (string)row["target"], x, z, radius,
                SavedInt(row, "money"), SavedInt(row, "xp"), model.GameTime + left, WarContractStatus.Active, progress,
                LocalPlayerId(), (string)row["holder"]));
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
            if (row["frontHq"] != null) targetId = SavedInt(row, "frontHq"); // an older save names a front and its headquarters town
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
            if (g.IsAutoAdopted && g.Mission == WarGroupMission.Garrison) continue; // forms again around its posts
            var row = new JObject
            {
                ["id"] = g.Id,
                ["side"] = g.Side,
                ["name"] = g.Name,
                ["template"] = (int)g.Template,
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
            int targetZone = SavedInt(row, "targetZone");
            int mission = SavedInt(row, "mission");
            int stance = SavedInt(row, "stance");
            int maxCount = SavedInt(row, "maxCount");
            float readiness = TryCycleNumber(row["readiness"], out float r) ? r : 1f;
            float gx = TryCycleNumber(row["x"], out float x) ? x : 0f;
            float gz = TryCycleNumber(row["z"], out float z) ? z : 0f;
            float heading = TryCycleNumber(row["heading"], out float h) ? h : 0f;
            string name = row["name"]?.ToString() ?? string.Empty;

            if (targetZone > 0 && !model.TryGetZone(targetZone, out _))
                targetZone = FindNearestFriendlyZoneId((byte)side, gx, gz);

            WarGroupTemplate groupTemplate = (uint)tmpl < WarGroupCatalog.GroupTemplateCount
                ? (WarGroupTemplate)tmpl
                : WarGroupTemplate.Mechanized;
            // Older saves also have 0 and 1 for a front and a fallback line: the staff finds those a town.
            WarGroupMission groupMission = mission is (int)WarGroupMission.Garrison or (int)WarGroupMission.Reserve
                ? (WarGroupMission)mission
                : WarGroupMission.Objective;
            WarGroupStance groupStance = (uint)stance <= (uint)WarGroupStance.HoldFire
                ? (WarGroupStance)stance
                : WarGroupStance.Balanced;

            var group = new BattleGroup(
                id,
                (byte)side,
                name,
                groupTemplate,
                targetZoneId: targetZone,
                mission: groupMission,
                stance: groupStance,
                readiness: readiness,
                aliveCount: 0,
                maxCount: maxCount > 0 ? Math.Clamp(maxCount, 1, WarRules.MaxVehiclesPerGroup) : WarGroupCatalog.GetGroupTotalUnitCount(groupTemplate, (byte)side),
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

    /// <summary>Puts the saved orders back on their towns. A save from before the objectives keeps its attack orders.</summary>
    private void RestoreDirectives(JArray directives)
    {
        var restoredSides = new HashSet<byte>();
        var mainSides = new HashSet<byte>();
        foreach (JToken row in directives)
        {
            if (row is not JObject item) continue;
            bool older = item["zone"] == null;
            int side = SavedInt(item, "side"), zoneId = SavedInt(item, older ? "objective" : "zone");
            int intent = SavedInt(item, "intent"), priority = SavedInt(item, "priority"), support = SavedInt(item, "support");
            int tempo = SavedInt(item, "tempo");
            string name = item[older ? "objectiveName" : "zoneName"]?.ToString() ?? string.Empty;
            // An older save has no part of the map behind a name that several towns share.
            if (side <= 0 || side > byte.MaxValue || !model.TryGetZone(zoneId, out Zone town) || name.Length == 0 ||
                !(older ? town.Name.StartsWith(name, StringComparison.Ordinal) : town.Name == name) ||
                (uint)intent > (uint)WarIntent.Secure || (uint)priority > (uint)WarPriority.Economy ||
                (uint)support > (uint)WarSupport.Manual || (uint)tempo > (uint)WarAggressiveness.Rush ||
                item["airAssault"]?.Type != JTokenType.Boolean) continue;
            var directive = new WarDirective
            {
                Intent = (WarIntent)intent, Priority = (WarPriority)priority, Support = (WarSupport)support, AirAssault = (bool)item["airAssault"],
            };
            bool attack = directive.Intent == WarIntent.Secure;
            if (!directive.IsValid || (older && !attack) || (attack && (town.Owner == side ||
                WarOrders.BuildPathToZone(model, (byte)side, town.Id, directive.AirAssault).Length == 0))) continue;
            if (directive.Priority == WarPriority.Main && !mainSides.Add((byte)side)) directive.Priority = WarPriority.Normal;
            WarObjective objective = model.RequireObjective((byte)side, town.Id);
            objective.Directive = directive;
            objective.Aggressiveness = (WarAggressiveness)tempo;
            if (restoredSides.Add((byte)side)) generalAi.RequestReview((byte)side);
        }
        if (restoredSides.Count == 0) return;
        // Discard the provisional AI launches that ran before the save callback. They would
        // otherwise consume the pool and block the restored main effort's first review.
        for (int i = model.Offensives.Count - 1; i >= 0; i--)
        {
            Offensive provisional = model.Offensives[i];
            if (!restoredSides.Contains(provisional.Side)) continue;
            generalAi.CancelOperation(model, provisional);
            WarSupplyLogic.RefundPool(model, provisional.Side, WarSupplyLogic.OffensiveLaunchCost);
        }
        // The load leaves the AI general in command: a seat handed back turns HOLD and WITHDRAW into AUTO.
        foreach (byte side in restoredSides)
        {
            if (generalAi.IsPlayerSeated(side)) continue;
            generalAi.SetPlayerSeated(side, true);
            generalAi.SetPlayerSeated(side, false);
        }
        model.RefreshObjectives();
        model.MarkTopologyDirty();
    }

    private static bool TryCycleNumber(JToken token, out float value)
    {
        value = 0f;
        return token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) &&
            float.TryParse(token.ToString(Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value);
    }
}
