using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Theater.Domain.War;

namespace BoscaliSummer.Features.Theater.Runtime.War;

internal sealed partial class WarSpineService
{
    private static int SavedInt(JObject item, string key) =>
        item[key] is JValue { Type: JTokenType.Integer } value && int.TryParse(value.ToString(), out int parsed) ? parsed : -1;

    private JArray SavePools()
    {
        var saved = new JArray();
        foreach (KeyValuePair<byte, Pool> entry in model.Pools)
            saved.Add(new JObject
            {
                ["side"] = entry.Key, ["balance"] = entry.Value.Balance, ["spent"] = entry.Value.SpentTotal,
            });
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

    private JArray SaveAllocations() => new JArray();

    private void RestoreAllocations(JArray saved)
    {
        // Legacy per-factory allocations are superseded by unified category production.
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
            arr.Add(new JObject
            {
                ["id"] = f.Id,
                ["side"] = f.Side,
                ["fallback"] = f.IsFallbackLine,
                ["execute"] = f.ExecutePlan,
                ["posture"] = (int)f.Posture,
                ["tempo"] = (int)f.Aggressiveness,
                ["points"] = pts,
            });
        }
        return arr;
    }

    private void RestoreDrawnFronts(JArray saved)
    {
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

            int id = SavedInt(row, "id");
            if (id <= 0 || id == int.MaxValue) id = model.AllocateFrontId();
            bool isFallback = row["fallback"]?.Type == JTokenType.Boolean && (bool)row["fallback"];
            bool execute = row["execute"]?.Type == JTokenType.Boolean ? (bool)row["execute"] : !isFallback;
            int posture = SavedInt(row, "posture"), tempo = SavedInt(row, "tempo");
            var fr = new Front(
                id,
                (byte)side,
                componentId: -id,
                linkIds: Array.Empty<int>(),
                regimentIds: Array.Empty<int>(),
                posture: (uint)posture <= (uint)WarPosture.FallBack ? (WarPosture)posture :
                    isFallback ? WarPosture.FallBack : WarPosture.Hold,
                aggressiveness: (uint)tempo <= (uint)WarAggressiveness.Rush ? (WarAggressiveness)tempo : WarAggressiveness.Balanced,
                hqZoneId: FindNearestFriendlyZoneId((byte)side, pts[pts.Length / 2].X, pts[pts.Length / 2].Z),
                isPlayerDrawn: true,
                isFallbackLine: isFallback,
                controlPoints: pts,
                executePlan: execute);
            model.UpsertPlayerFront(fr);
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
                ["id"] = g.Id,
                ["side"] = g.Side,
                ["status"] = (int)g.Status,
                ["attachKind"] = (int)g.AttachmentKind,
                ["attachTarget"] = g.AttachmentTargetId,
                ["x"] = g.X,
                ["z"] = g.Z,
            });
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

    private static bool TryCycleNumber(JToken token, out float value)
    {
        value = 0f;
        return token != null && (token.Type == JTokenType.Float || token.Type == JTokenType.Integer) &&
            float.TryParse(token.ToString(Formatting.None), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
            float.IsFinite(value);
    }
}
