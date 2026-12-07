using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Menu;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class OpsRadialBridge
{
    private const float LookConeCos = 0.766f; // ~40 degrees half-angle cone
    private const float GroundFlatThresholdM = 50f;
    private const float MarkZoneSnapMinM = 4000f;

    private static int activeSide;
    private static int activeZoneId;
    private static int activeLinkId;
    private static int activeUnitId;
    private static float activeX;
    private static float activeZ;

    private static string pendingToast;
    private static bool pendingToastFailed;

    public static void Reset()
    {
        activeSide = 0;
        activeZoneId = 0;
        activeLinkId = 0;
        activeUnitId = 0;
        activeX = 0f;
        activeZ = 0f;
        pendingToast = null;
        pendingToastFailed = false;
    }

    public static string ConsumeToast(out bool failed)
    {
        failed = pendingToastFailed;
        string msg = pendingToast;
        pendingToast = null;
        pendingToastFailed = false;
        return msg;
    }

    public static void Read(MenuWorld w)
    {
        w.OpsActions.Clear();
        w.OpsTargetZoneId = 0;
        w.OpsTargetName = string.Empty;
        w.OpsTargetDistanceKm = -1f;
        w.OpsTargetSource = OpsTargetSource.None;
        w.OpsTargetLinkId = 0;
        w.OpsTargetUnitId = 0;
        w.OpsTargetX = 0f;
        w.OpsTargetZ = 0f;

        if (!WarState.Available)
        {
            w.OpsAvailable = false;
            return;
        }

        byte side = WarState.LocalSide;
        if (side == 0)
        {
            w.OpsAvailable = false;
            return;
        }

        w.OpsAvailable = true;
        activeSide = side;

        WarSnapshotView snap = WarState.Snapshot;
        bool hasOrigin = TryGetViewerPose(
            out float ox,
            out float oy,
            out float oz,
            out Vector3 fwd,
            out float acX,
            out float acZ,
            out bool hasAc);
        float viewerX = hasAc ? acX : ox;
        float viewerZ = hasAc ? acZ : oz;

        int zoneId = 0;
        int linkId = 0;
        int unitId = 0;
        float tx = viewerX;
        float tz = viewerZ;
        string targetName = string.Empty;
        OpsTargetSource source = OpsTargetSource.None;

        if (TryGetCameraMark(out float markX, out float markZ))
        {
            tx = markX;
            tz = markZ;
            source = OpsTargetSource.Mark;
            zoneId = ResolveZoneNearPoint(snap, side, tx, tz, MarkZoneSnapMinM, out string zName);
            targetName = !string.IsNullOrEmpty(zName) ? zName : "CAM MARK";
        }
        else if (TryGetMapMark(out float mapX, out float mapZ, out int mapUnitId, out string mapLabel))
        {
            tx = mapX;
            tz = mapZ;
            unitId = mapUnitId;
            source = OpsTargetSource.Map;
            zoneId = ResolveZoneNearPoint(snap, side, tx, tz, MarkZoneSnapMinM, out string zName);
            targetName = !string.IsNullOrEmpty(zName) ? zName : (!string.IsNullOrEmpty(mapLabel) ? mapLabel : "MAP MARK");
        }
        else if (TryResolveZoneFromLookOrNearest(
            snap, side, ox, oy, oz, fwd, viewerX, viewerZ, hasOrigin,
            out WarZoneView pickedZone, out OpsTargetSource zoneSource))
        {
            zoneId = pickedZone.Id;
            tx = pickedZone.X;
            tz = pickedZone.Z;
            targetName = pickedZone.Name;
            source = zoneSource;
        }

        if (zoneId > 0)
            linkId = ResolveLinkForZone(snap, zoneId, tx, tz);

        activeZoneId = zoneId;
        activeLinkId = linkId;
        activeUnitId = unitId;
        activeX = tx;
        activeZ = tz;

        w.OpsTargetZoneId = zoneId;
        w.OpsTargetName = targetName ?? string.Empty;
        w.OpsTargetSource = source;
        w.OpsTargetLinkId = linkId;
        w.OpsTargetUnitId = unitId;
        w.OpsTargetX = tx;
        w.OpsTargetZ = tz;

        if (hasOrigin && source != OpsTargetSource.None)
        {
            float dx = tx - viewerX;
            float dz = tz - viewerZ;
            w.OpsTargetDistanceKm = Mathf.Sqrt(dx * dx + dz * dz) / 1000f;
        }

        IReadOnlyList<WarOpsActionChoice> choices = WarState.GetOpsActionsAt(side, zoneId, linkId, unitId, tx, tz);
        if (choices == null || choices.Count == 0) return;

        // Smart target-aware selection (<= 4):
        // 1) If targeting a specific unit (TGP/map unit), prioritize Lase/Precision/Jam/Sabotage first.
        if (unitId != 0)
        {
            TryAddActionById(w.OpsActions, choices, WarOpsActionId.Lase, availableOnly: true);
            TryAddActionById(w.OpsActions, choices, WarOpsActionId.PrecisionStrike, availableOnly: true);
            TryAddActionById(w.OpsActions, choices, WarOpsActionId.JamRadar, availableOnly: true);
            TryAddActionById(w.OpsActions, choices, WarOpsActionId.Sabotage, availableOnly: true);
        }

        // 2) Balance across all 4 families (one best available per family) before filling remaining slots.
        for (int fam = 0; fam < 4 && w.OpsActions.Count < OpsRadialPage.MaxChoices; fam++)
        {
            for (int i = 0; i < choices.Count; i++)
            {
                WarOpsActionChoice c = choices[i];
                if (!c.Available || (int)c.Family != fam || HasWorldAction(w.OpsActions, c.ActionId)) continue;
                w.OpsActions.Add(ToWorldAction(c));
                break;
            }
        }

        for (int i = 0; i < choices.Count && w.OpsActions.Count < OpsRadialPage.MaxChoices; i++)
        {
            WarOpsActionChoice c = choices[i];
            if (!c.Available || HasWorldAction(w.OpsActions, c.ActionId)) continue;
            w.OpsActions.Add(ToWorldAction(c));
        }

        for (int i = 0; i < choices.Count && w.OpsActions.Count < OpsRadialPage.MaxChoices; i++)
        {
            WarOpsActionChoice c = choices[i];
            if (c.Available || HasWorldAction(w.OpsActions, c.ActionId)) continue;
            w.OpsActions.Add(ToWorldAction(c));
        }
    }

    private static void TryAddActionById(List<WorldOpsAction> into, IReadOnlyList<WarOpsActionChoice> choices, WarOpsActionId id, bool availableOnly)
    {
        if (into.Count >= OpsRadialPage.MaxChoices || HasWorldAction(into, id)) return;
        for (int i = 0; i < choices.Count; i++)
        {
            WarOpsActionChoice c = choices[i];
            if (c.ActionId == id && (!availableOnly || c.Available))
            {
                into.Add(ToWorldAction(c));
                return;
            }
        }
    }

    private static bool HasWorldAction(List<WorldOpsAction> list, WarOpsActionId id)
    {
        for (int i = 0; i < list.Count; i++)
            if (list[i].ActionId == id) return true;
        return false;
    }

    public static Action Bind(MenuRow row)
    {
        if (row == null || string.IsNullOrEmpty(row.Id)) return null;
        if (!row.Id.StartsWith("ops/call/", StringComparison.Ordinal)) return null;

        int rawId = row.Index;
        if (rawId < 0 || rawId > byte.MaxValue) return null;
        WarOpsActionId actionId = (WarOpsActionId)rawId;
        return () => ExecuteCall(actionId);
    }

    private static void ExecuteCall(WarOpsActionId actionId)
    {
        byte side = activeSide != 0 ? (byte)activeSide : WarState.LocalSide;
        if (side == 0 || !WarState.Available)
        {
            RecordResult(new WarOpsResult(false, "OPS NOT ACTIVE"));
            return;
        }

        WarOpsResult result = WarState.CallOpsAction(
            side,
            actionId,
            activeZoneId,
            activeLinkId,
            activeUnitId,
            activeX,
            activeZ);

        if (string.IsNullOrEmpty(result.CausalSentence) && !string.IsNullOrEmpty(WarState.LastCausalSentence))
            result = new WarOpsResult(result.Accepted, WarState.LastCausalSentence);

        RecordResult(result);
    }

    private static void RecordResult(WarOpsResult result)
    {
        pendingToastFailed = !result.Accepted;
        string sentence = !string.IsNullOrEmpty(result.CausalSentence)
            ? result.CausalSentence
            : (result.Accepted ? "OPS ACTION DISPATCHED" : "OPS ACTION UNAVAILABLE");

        pendingToast = MenuText.Upper(sentence, 52);
        AvUiSound.Play(result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (HudBus.Bound)
            HudBus.Notice("ops", result.Accepted ? HudTone.Ready : HudTone.Caution, sentence, null);
    }

    private static WorldOpsAction ToWorldAction(in WarOpsActionChoice c) => new WorldOpsAction
    {
        ActionId = c.ActionId,
        Family = c.Family,
        Label = c.Label ?? string.Empty,
        Cost = c.Cost,
        DurationS = c.DurationS,
        CooldownS = c.CooldownS,
        RangeM = c.RangeM,
        Available = c.Available,
        PreviewLine = c.PreviewLine ?? string.Empty,
    };

    private static bool TryGetCameraMark(out float x, out float z)
    {
        if (SupportFrontState.CameraTarget.Available && SupportFrontState.CameraTarget.HasMark)
        {
            ObservationPoint mark = SupportFrontState.CameraTarget.Mark;
            if (float.IsFinite(mark.X) && float.IsFinite(mark.Z))
            {
                x = mark.X;
                z = mark.Z;
                return true;
            }
        }

        if (ObservationState.Available && ObservationState.TryGet(out ObservationPoint obs))
        {
            if (float.IsFinite(obs.X) && float.IsFinite(obs.Z))
            {
                x = obs.X;
                z = obs.Z;
                return true;
            }
        }

        x = 0f;
        z = 0f;
        return false;
    }

    private static bool TryGetMapMark(out float x, out float z, out int unitId, out string label)
    {
        x = 0f;
        z = 0f;
        unitId = 0;
        label = string.Empty;

        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0)
            return false;

        for (int i = 0; i < map.selectedIcons.Count; i++)
        {
            MapIcon icon = map.selectedIcons[i];
            if (icon == null) continue;

            if (icon is UnitMapIcon uIcon && uIcon.unit != null && !uIcon.unit.disabled)
            {
                GlobalPosition pos = uIcon.unit.GlobalPosition();
                if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;
                x = pos.x;
                z = pos.z;
                unitId = uIcon.unit.GetInstanceID();
                label = uIcon.unit.definition != null ? uIcon.unit.definition.unitName : "UNIT";
                return true;
            }

            if (icon is AirbaseMapIcon abIcon && abIcon.airbase != null)
            {
                Transform anchor = abIcon.airbase.center != null ? abIcon.airbase.center : abIcon.airbase.transform;
                if (anchor == null) continue;
                GlobalPosition pos = anchor.GlobalPosition();
                if (!float.IsFinite(pos.x) || !float.IsFinite(pos.z)) continue;
                x = pos.x;
                z = pos.z;
                label = abIcon.airbase.SavedAirbase != null && !string.IsNullOrEmpty(abIcon.airbase.SavedAirbase.DisplayName)
                    ? abIcon.airbase.SavedAirbase.DisplayName
                    : abIcon.airbase.name;
                return true;
            }
        }

        return false;
    }

    private static int ResolveZoneNearPoint(WarSnapshotView snap, byte side, float x, float z, float maxDistM, out string name)
    {
        name = string.Empty;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null || zones.Count == 0) return 0;

        int bestHostileId = 0;
        string bestHostileName = string.Empty;
        float bestHostileDistSq = float.MaxValue;

        int bestAnyId = 0;
        string bestAnyName = string.Empty;
        float bestAnyDistSq = float.MaxValue;

        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView zv = zones[i];
            float dx = zv.X - x;
            float dz = zv.Z - z;
            float d2 = dx * dx + dz * dz;
            float snapR = Mathf.Max(zv.RadiusM * 1.75f, maxDistM);
            if (d2 > snapR * snapR) continue;

            bool enemyOrContested = zv.Owner != side || IsContestedZone(snap, zv);
            if (enemyOrContested && d2 < bestHostileDistSq)
            {
                bestHostileDistSq = d2;
                bestHostileId = zv.Id;
                bestHostileName = zv.Name;
            }

            if (d2 < bestAnyDistSq)
            {
                bestAnyDistSq = d2;
                bestAnyId = zv.Id;
                bestAnyName = zv.Name;
            }
        }

        if (bestHostileId > 0)
        {
            name = bestHostileName;
            return bestHostileId;
        }

        name = bestAnyName;
        return bestAnyId;
    }

    private static bool TryResolveZoneFromLookOrNearest(
        WarSnapshotView snap,
        byte side,
        float ox,
        float oy,
        float oz,
        Vector3 fwd,
        float viewerX,
        float viewerZ,
        bool hasOrigin,
        out WarZoneView picked,
        out OpsTargetSource source)
    {
        picked = default;
        source = OpsTargetSource.None;
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        if (zones == null || zones.Count == 0) return false;

        int bestLookIdx = -1;
        float bestLookDistSq = float.MaxValue;

        int bestEnemyIdx = -1;
        float bestEnemyDistSq = float.MaxValue;

        int bestAnyIdx = -1;
        float bestAnyDistSq = float.MaxValue;

        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView zv = zones[i];
            float dxV = zv.X - viewerX;
            float dzV = zv.Z - viewerZ;
            float distSq = hasOrigin ? dxV * dxV + dzV * dzV : 0f;

            bool enemyOrContested = zv.Owner != side || IsContestedZone(snap, zv);

            if (hasOrigin && enemyOrContested)
            {
                float dx = zv.X - ox;
                float dz = zv.Z - oz;
                float dy = Mathf.Abs(oy) > GroundFlatThresholdM ? -oy : 0f;
                float len = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len > 1f)
                {
                    float dot = (dx * fwd.x + dy * fwd.y + dz * fwd.z) / len;
                    if (dot > LookConeCos && distSq < bestLookDistSq)
                    {
                        bestLookDistSq = distSq;
                        bestLookIdx = i;
                    }
                }
            }

            if (enemyOrContested && distSq < bestEnemyDistSq)
            {
                bestEnemyDistSq = distSq;
                bestEnemyIdx = i;
            }

            if (distSq < bestAnyDistSq)
            {
                bestAnyDistSq = distSq;
                bestAnyIdx = i;
            }
        }

        if (bestLookIdx >= 0)
        {
            picked = zones[bestLookIdx];
            source = OpsTargetSource.Look;
            return true;
        }

        if (bestEnemyIdx >= 0)
        {
            picked = zones[bestEnemyIdx];
            source = OpsTargetSource.Near;
            return true;
        }

        if (bestAnyIdx >= 0)
        {
            picked = zones[bestAnyIdx];
            source = OpsTargetSource.Near;
            return true;
        }

        return false;
    }

    private static bool IsContestedZone(WarSnapshotView snap, in WarZoneView zone)
    {
        if (zone.CandidateOwner != zone.Owner) return true;
        IReadOnlyList<WarLinkView> links = snap.Links;
        if (links == null) return false;
        for (int i = 0; i < links.Count; i++)
        {
            WarLinkView link = links[i];
            if (link.IsContested && (link.ZoneA == zone.Id || link.ZoneB == zone.Id))
                return true;
        }
        return false;
    }

    private static int ResolveLinkForZone(WarSnapshotView snap, int zoneId, float tx, float tz)
    {
        IReadOnlyList<WarLinkView> links = snap.Links;
        if (links == null || links.Count == 0 || zoneId <= 0) return 0;

        int contestedId = 0;
        int fallbackId = 0;
        float bestContestedDistSq = float.MaxValue;
        float bestFallbackDistSq = float.MaxValue;

        for (int i = 0; i < links.Count; i++)
        {
            WarLinkView link = links[i];
            if (link.ZoneA != zoneId && link.ZoneB != zoneId) continue;

            float mx = 0f;
            float mz = 0f;
            if (link.RoadPath != null && link.RoadPath.Length > 0)
            {
                WarPoint mid = link.RoadPath[link.RoadPath.Length / 2];
                mx = mid.X;
                mz = mid.Z;
            }
            float dx = mx - tx;
            float dz = mz - tz;
            float d2 = dx * dx + dz * dz;

            if (link.IsContested)
            {
                if (contestedId == 0 || d2 < bestContestedDistSq)
                {
                    bestContestedDistSq = d2;
                    contestedId = link.Id;
                }
            }
            else if (fallbackId == 0 || d2 < bestFallbackDistSq)
            {
                bestFallbackDistSq = d2;
                fallbackId = link.Id;
            }
        }

        return contestedId > 0 ? contestedId : fallbackId;
    }

    private static bool TryGetViewerPose(
        out float ox,
        out float oy,
        out float oz,
        out Vector3 forward,
        out float acX,
        out float acZ,
        out bool hasAc)
    {
        hasAc = GameManager.GetLocalAircraft(out Aircraft ac) && ac != null && !ac.disabled;
        if (hasAc)
        {
            GlobalPosition ap = ac.GlobalPosition();
            acX = ap.x;
            acZ = ap.z;
        }
        else
        {
            acX = 0f;
            acZ = 0f;
        }

        Camera cam = Camera.main;
        if (cam != null)
        {
            GlobalPosition cp = cam.transform.position.ToGlobalPosition();
            ox = cp.x;
            oy = cp.y;
            oz = cp.z;
            forward = cam.transform.forward;
            return true;
        }

        if (hasAc)
        {
            GlobalPosition ap = ac.GlobalPosition();
            ox = ap.x;
            oy = ap.y;
            oz = ap.z;
            forward = ac.transform.forward;
            return true;
        }

        ox = oy = oz = 0f;
        forward = Vector3.forward;
        return false;
    }
}
