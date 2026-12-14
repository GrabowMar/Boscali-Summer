using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain.Menu;

namespace BoscaliSummer.Features.Cockpit.Runtime;

internal static class GeneralRadialBridge
{
    private const float LookConeCos = 0.766f; // ~40 degrees half-angle cone
    private const float GroundFlatThresholdM = 50f;
    private const int MaxCandidateZones = 12;

    private struct FrontCandidate
    {
        public WarFrontView Front;
        public string Name;
        public float Cx;
        public float Cz;
        public float DistKm;
        public float DistSq;
        public float LookDot;
    }

    private struct ZoneCandidate
    {
        public WarZoneView Zone;
        public float DistSq;
    }

    private static readonly List<FrontCandidate> frontScratch = new List<FrontCandidate>(8);
    private static readonly List<ZoneCandidate> zoneScratch = new List<ZoneCandidate>(32);
    private static readonly List<WarRegimentView> regScratch = new List<WarRegimentView>(16);
    private static readonly List<WarBrigadeView> brigadeScratch = new List<WarBrigadeView>(16);

    private static int manualFrontId;
    private static int lastAutoFrontId;
    private static int lastMapIconId;
    private static int activeSide;
    private static int activeFrontId;

    private static string lastPreviewRowId;
    private static int lastPreviewFrontId;
    private static int lastPreviewRevision = -1;
    private static bool ownsActivePreview;

    private static string pendingToast;
    private static bool pendingToastFailed;

    public static void Reset()
    {
        frontScratch.Clear();
        zoneScratch.Clear();
        regScratch.Clear();
        brigadeScratch.Clear();
        manualFrontId = 0;
        lastAutoFrontId = 0;
        lastMapIconId = 0;
        activeSide = 0;
        activeFrontId = 0;
        pendingToast = null;
        pendingToastFailed = false;
        ClearPreview();
    }

    public static void ClearPreview()
    {
        lastPreviewRowId = null;
        lastPreviewFrontId = 0;
        lastPreviewRevision = -1;
        if (ownsActivePreview)
        {
            ownsActivePreview = false;
            WarState.ClearActivePreview();
        }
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
        w.WarFronts.Clear();
        w.WarTargets.Clear();
        w.WarRegiments.Clear();
        GeneralRadialPage.WarExtras extras = GeneralRadialPage.ExtrasOf(w);
        extras.Reset();

        if (!WarState.Available)
        {
            w.WarAvailable = false;
            return;
        }

        byte side = WarState.LocalSide;
        if (side == 0)
        {
            w.WarAvailable = false;
            return;
        }

        WarSnapshotView snap = WarState.Snapshot;
        WarSeatView seat = WarState.GetSeat(side);
        ulong localId = LocalPlayerId();

        w.WarAvailable = true;
        w.WarSide = side;
        w.WarSeated = seat.HasPlayerSeat && (seat.HolderPlayerId == localId || seat.LocalCanTake);
        w.WarCanTakeSeat = seat.LocalCanTake && (!seat.SeatLocked || seat.CanAppointSeat);
        w.WarSeatHolder = seat.HolderName ?? string.Empty;
        w.WarAfterSentence = WarState.LastCausalSentence ?? string.Empty;
        extras.SeatLocked = seat.SeatLocked;
        activeSide = side;

        CollectFriendlyFronts(snap, side, out float viewerX, out float viewerZ);
        if (frontScratch.Count == 0)
        {
            w.WarSelectedFrontId = 0;
            w.WarSelectedFrontName = string.Empty;
            w.WarFrontSource = WarFrontSource.Auto;
            activeFrontId = 0;
            return;
        }

        int lookFrontId = FindLookFront();
        int mapFrontId = FindMapFront();
        int selectedId = SelectActiveFront(lookFrontId, mapFrontId, out WarFrontSource source);

        activeFrontId = selectedId;
        w.WarSelectedFrontId = selectedId;
        w.WarFrontSource = source;

        SortFrontsForDisplay(selectedId);
        int frontCount = Math.Min(frontScratch.Count, GeneralRadialPage.MaxChoices);
        FrontCandidate selectedCand = frontScratch[0];

        for (int i = 0; i < frontCount; i++)
        {
            FrontCandidate fc = frontScratch[i];
            bool isSelected = fc.Front.Id == selectedId;
            if (isSelected)
            {
                selectedCand = fc;
                w.WarSelectedFrontName = fc.Name;
                w.WarSelectedPosture = fc.Front.Posture;
                w.WarSelectedAggressiveness = fc.Front.Aggressiveness;
            }

            var wf = new WorldWarFront
            {
                Directive = fc.Front.Directive,
                Id = fc.Front.Id,
                Name = fc.Name,
                Posture = fc.Front.Posture,
                Aggressiveness = fc.Front.Aggressiveness,
                Regiments = fc.Front.RegimentCount,
                DistanceKm = fc.DistKm,
                IsLookTarget = fc.Front.Id == lookFrontId,
                Selected = isSelected,
            };

            if (isSelected)
            {
                wf.PreviewPostureHold = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = selectedId, Posture = WarPosture.Hold });
                wf.PreviewPostureAttack = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = selectedId, Posture = WarPosture.Attack });
                wf.PreviewPostureFallBack = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = selectedId, Posture = WarPosture.FallBack });
                wf.PreviewAggrCareful = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = selectedId, Aggressiveness = WarAggressiveness.Careful });
                wf.PreviewAggrBalanced = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = selectedId, Aggressiveness = WarAggressiveness.Balanced });
                wf.PreviewAggrRush = PreviewSummary(new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = selectedId, Aggressiveness = WarAggressiveness.Rush });
            }

            w.WarFronts.Add(wf);
        }

        PopulateTargets(w, snap, side, selectedCand);
        PopulateRegiments(w, extras, snap, side, selectedId);
    }

    public static void SyncPreview(bool menuOpen, string catId, string focusedRowId)
    {
        if (!menuOpen || catId != "general" || string.IsNullOrEmpty(focusedRowId) || !WarState.Available || activeSide == 0)
        {
            ClearPreview();
            return;
        }

        int rev = WarState.Revision;
        if (string.Equals(lastPreviewRowId, focusedRowId, StringComparison.Ordinal) &&
            lastPreviewFrontId == activeFrontId &&
            lastPreviewRevision == rev)
        {
            return;
        }

        lastPreviewRowId = focusedRowId;
        lastPreviewFrontId = activeFrontId;
        lastPreviewRevision = rev;

        if (TryBuildOrderForRow(focusedRowId, out WarOrder order))
        {
            WarOrderPreview preview = WarState.PreviewOrder(order);
            if (preview.Valid)
            {
                WarState.SetActivePreview(preview);
                ownsActivePreview = true;
                return;
            }
        }

        if (ownsActivePreview)
        {
            ownsActivePreview = false;
            WarState.ClearActivePreview();
        }
    }

    public static Action Bind(MenuRow row)
    {
        if (row == null || string.IsNullOrEmpty(row.Id)) return null;
        string id = row.Id;

        if (id == "general/seat/take") return () => RecordResult(WarState.TakeSeat());
        if (id == "general/seat/release") return () => RecordResult(WarState.ReleaseSeat());
        if (id == "general/front/auto") return () => { manualFrontId = 0; lastAutoFrontId = 0; };

        if (id.StartsWith("general/front/pick/", StringComparison.Ordinal))
        {
            int pickedId = row.Index;
            return () =>
            {
                manualFrontId = manualFrontId == pickedId ? 0 : pickedId;
            };
        }

        const string RejoinPrefix = "general/verb/brigade/rejoin/";
        if (id.StartsWith(RejoinPrefix, StringComparison.Ordinal))
        {
            return () =>
            {
                if (!int.TryParse(id.Substring(RejoinPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int brigadeId) || brigadeId <= 0)
                    return;
                TryAutoClaimSeatIfUnlocked();
                RecordResult(WarState.RejoinFront(brigadeId));
            };
        }

        const string ReassignPrefix = "general/verb/reassign/";
        if (id.StartsWith(ReassignPrefix, StringComparison.Ordinal))
        {
            return () =>
            {
                if (!TryParseReassign(id.Substring(ReassignPrefix.Length), out int entityId, out int destFrontId))
                    return;
                byte side = activeSide != 0 ? (byte)activeSide : WarState.LocalSide;
                TryAutoClaimSeatIfUnlocked();
                if (side != 0 && TryFindBrigade(side, entityId, out WarBrigadeView brigade))
                {
                    RecordResult(WarState.CommandBrigade(brigade.Id, WarBrigadeMission.Frontline, destFrontId, brigade.Stance));
                    return;
                }
                if (!TryBuildOrderForRow(id, out WarOrder order)) return;
                RecordResult(WarState.SubmitOrder(order));
            };
        }

        if (id.StartsWith("general/verb/", StringComparison.Ordinal))
        {
            return () =>
            {
                if (!TryBuildOrderForRow(id, out WarOrder order)) return;
                TryAutoClaimSeatIfUnlocked();
                RecordResult(WarState.SubmitOrder(order));
            };
        }

        return null;
    }

    private static void TryAutoClaimSeatIfUnlocked()
    {
        byte side = activeSide != 0 ? (byte)activeSide : WarState.LocalSide;
        if (side == 0) return;
        WarSeatView seat = WarState.GetSeat(side);
        if (!seat.SeatLocked && (!seat.HasPlayerSeat || seat.HolderPlayerId != LocalPlayerId()) && seat.LocalCanTake)
            WarState.TakeSeat();
    }

    private static bool TryParseReassign(string tail, out int entityId, out int destFrontId)
    {
        entityId = 0;
        destFrontId = 0;
        if (string.IsNullOrEmpty(tail)) return false;
        int slash = tail.IndexOf('/');
        return slash > 0 &&
            int.TryParse(tail.Substring(0, slash), NumberStyles.Integer, CultureInfo.InvariantCulture, out entityId) &&
            int.TryParse(tail.Substring(slash + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out destFrontId) &&
            entityId > 0 && destFrontId > 0;
    }

    private static bool TryFindBrigade(byte side, int brigadeId, out WarBrigadeView brigade)
    {
        brigade = default;
        if (side == 0 || brigadeId <= 0 || !WarState.Available) return false;
        WarBrigadeView[] brigades = WarState.Snapshot.Brigades;
        if (brigades == null) return false;
        for (int i = 0; i < brigades.Length; i++)
        {
            if (brigades[i].Id == brigadeId && brigades[i].Side == side)
            {
                brigade = brigades[i];
                return true;
            }
        }
        return false;
    }

    private static void RecordResult(WarOrderResult result)
    {
        pendingToastFailed = !result.Accepted;
        AvUiSound.Play(result.Accepted ? AvUiCue.Confirm : AvUiCue.Caution);
        if (!string.IsNullOrEmpty(result.CausalSentence))
        {
            pendingToast = MenuText.Upper(result.CausalSentence, 48);
            if (HudBus.Bound)
                HudBus.Notice("theater", result.Accepted ? HudTone.Ready : HudTone.Caution, result.CausalSentence, null);
        }
    }

    private static bool TryBuildOrderForRow(string rowId, out WarOrder order)
    {
        order = default;
        byte side = activeSide != 0 ? (byte)activeSide : WarState.LocalSide;
        if (side == 0) return false;

        if (rowId.StartsWith("general/verb/staff/", StringComparison.Ordinal))
        {
            var fronts = WarState.Snapshot.Fronts;
            for (int i = 0; i < fronts.Count; i++)
            {
                WarFrontView f = fronts[i];
                if (f.Id != activeFrontId || f.Side != side) continue;
                WarDirective plan = f.Directive;
                switch (rowId)
                {
                    case "general/verb/staff/main": plan.Priority = WarPriority.Main; break;
                    case "general/verb/staff/normal": plan.Priority = WarPriority.Normal; break;
                    case "general/verb/staff/economy": plan.Priority = WarPriority.Economy; break;
                    case "general/verb/staff/ops": plan.Support = GeneralRadialPage.NextSupport(plan.Support); break;
                    case "general/verb/staff/delegate":
                        plan.Intent = WarIntent.Auto;
                        plan.ObjectiveId = 0;
                        plan.AirAssault = false;
                        break;
                    default: return false;
                }
                order = new WarOrder { Side = side, Verb = WarVerbKind.Directive, FrontId = f.Id,
                    Directive = plan, Aggressiveness = f.Aggressiveness };
                return true;
            }
            return false;
        }

        switch (rowId)
        {
            case "general/verb/posture/hold":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = activeFrontId, Posture = WarPosture.Hold };
                return activeFrontId > 0;
            case "general/verb/posture/attack":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = activeFrontId, Posture = WarPosture.Attack };
                return activeFrontId > 0;
            case "general/verb/posture/fallback":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = activeFrontId, Posture = WarPosture.FallBack };
                return activeFrontId > 0;
            case "general/verb/aggr/careful":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = activeFrontId, Aggressiveness = WarAggressiveness.Careful };
                return activeFrontId > 0;
            case "general/verb/aggr/balanced":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = activeFrontId, Aggressiveness = WarAggressiveness.Balanced };
                return activeFrontId > 0;
            case "general/verb/aggr/rush":
                order = new WarOrder { Side = side, Verb = WarVerbKind.Aggressiveness, FrontId = activeFrontId, Aggressiveness = WarAggressiveness.Rush };
                return activeFrontId > 0;
        }

        const string OffPrefix = "general/verb/offensive/";
        if (rowId.StartsWith(OffPrefix, StringComparison.Ordinal))
        {
            if (activeFrontId > 0 && int.TryParse(rowId.Substring(OffPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int zoneId) && zoneId > 0)
            {
                order = new WarOrder { Side = side, Verb = WarVerbKind.Offensive, FrontId = activeFrontId, ZoneId = zoneId };
                return true;
            }
            return false;
        }

        const string RejoinPrefix = "general/verb/brigade/rejoin/";
        if (rowId.StartsWith(RejoinPrefix, StringComparison.Ordinal))
        {
            if (int.TryParse(rowId.Substring(RejoinPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int brigadeId) &&
                TryFindBrigade(side, brigadeId, out WarBrigadeView b) && b.FrontId > 0)
            {
                WarPosture p = WarPosture.Hold;
                for (int i = 0; i < frontScratch.Count; i++)
                    if (frontScratch[i].Front.Id == b.FrontId) { p = frontScratch[i].Front.Posture; break; }
                order = new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = b.FrontId, Posture = p };
                return true;
            }
            return false;
        }

        const string ReassignPrefix = "general/verb/reassign/";
        if (rowId.StartsWith(ReassignPrefix, StringComparison.Ordinal))
        {
            if (TryParseReassign(rowId.Substring(ReassignPrefix.Length), out int regId, out int destFrontId))
            {
                order = new WarOrder { Side = side, Verb = WarVerbKind.Reassign, RegimentId = regId, TargetFrontId = destFrontId };
                return true;
            }
            return false;
        }

        if (rowId.StartsWith("general/front/pick/", StringComparison.Ordinal))
        {
            string tail = rowId.Substring("general/front/pick/".Length);
            if (int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out int fId) && fId > 0)
            {
                WarPosture p = WarPosture.Hold;
                for (int i = 0; i < frontScratch.Count; i++)
                    if (frontScratch[i].Front.Id == fId) { p = frontScratch[i].Front.Posture; break; }
                order = new WarOrder { Side = side, Verb = WarVerbKind.Posture, FrontId = fId, Posture = p };
                return true;
            }
        }

        return false;
    }

    private static void CollectFriendlyFronts(WarSnapshotView snap, byte side, out float viewerX, out float viewerZ)
    {
        frontScratch.Clear();
        bool hasOrigin = TryGetViewerPose(out float ox, out float oy, out float oz, out Vector3 fwd, out float acX, out float acZ, out bool hasAc);
        viewerX = hasAc ? acX : ox;
        viewerZ = hasAc ? acZ : oz;

        IReadOnlyList<WarFrontView> fronts = snap.Fronts;
        for (int i = 0; i < fronts.Count; i++)
        {
            WarFrontView f = fronts[i];
            if (f.Side != side) continue;

            ComputeFrontCentroid(snap, f, out float cx, out float cz);
            float dxAc = cx - viewerX;
            float dzAc = cz - viewerZ;
            float distSq = hasOrigin ? dxAc * dxAc + dzAc * dzAc : 0f;
            float distKm = hasOrigin ? Mathf.Sqrt(distSq) / 1000f : -1f;

            float lookDot = -1f;
            if (hasOrigin)
            {
                float dx = cx - ox;
                float dz = cz - oz;
                float dy = Mathf.Abs(oy) > GroundFlatThresholdM ? -oy : 0f;
                float len = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                if (len > 1f)
                    lookDot = (dx * fwd.x + dy * fwd.y + dz * fwd.z) / len;
            }

            frontScratch.Add(new FrontCandidate
            {
                Front = f,
                Name = FormatFrontName(f),
                Cx = cx,
                Cz = cz,
                DistKm = distKm,
                DistSq = distSq,
                LookDot = lookDot,
            });
        }
    }

    private static int FindLookFront()
    {
        int bestId = 0;
        float bestDot = LookConeCos;
        for (int i = 0; i < frontScratch.Count; i++)
        {
            if (frontScratch[i].LookDot > bestDot)
            {
                bestDot = frontScratch[i].LookDot;
                bestId = frontScratch[i].Front.Id;
            }
        }
        return bestId;
    }

    private static int FindMapFront()
    {
        DynamicMap map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.selectedIcons == null || map.selectedIcons.Count == 0)
        {
            lastMapIconId = 0;
            return 0;
        }

        Unit unit = null;
        for (int i = 0; i < map.selectedIcons.Count; i++)
        {
            if (map.selectedIcons[i] is UnitMapIcon uIcon && uIcon != null && uIcon.unit != null && !uIcon.unit.disabled)
            {
                unit = uIcon.unit;
                break;
            }
        }

        if (unit == null)
        {
            lastMapIconId = 0;
            return 0;
        }

        int uid = unit.GetInstanceID();
        if (uid != lastMapIconId)
        {
            lastMapIconId = uid;
            manualFrontId = 0;
        }

        GlobalPosition pos = unit.GlobalPosition();
        int bestId = 0;
        float bestDistSq = float.MaxValue;
        for (int i = 0; i < frontScratch.Count; i++)
        {
            float dx = frontScratch[i].Cx - pos.x;
            float dz = frontScratch[i].Cz - pos.z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestDistSq)
            {
                bestDistSq = d2;
                bestId = frontScratch[i].Front.Id;
            }
        }
        return bestId;
    }

    private static int SelectActiveFront(int lookFrontId, int mapFrontId, out WarFrontSource source)
    {
        if (manualFrontId > 0 && HasFront(manualFrontId))
        {
            source = WarFrontSource.Manual;
            return manualFrontId;
        }
        manualFrontId = 0;

        if (lookFrontId > 0)
        {
            source = WarFrontSource.Look;
            lastAutoFrontId = lookFrontId;
            return lookFrontId;
        }

        if (mapFrontId > 0)
        {
            source = WarFrontSource.Map;
            lastAutoFrontId = mapFrontId;
            return mapFrontId;
        }

        if (lastAutoFrontId > 0 && HasFront(lastAutoFrontId))
        {
            source = WarFrontSource.Auto;
            return lastAutoFrontId;
        }

        int nearestIdx = 0;
        for (int i = 1; i < frontScratch.Count; i++)
            if (frontScratch[i].DistSq < frontScratch[nearestIdx].DistSq) nearestIdx = i;

        source = WarFrontSource.Auto;
        lastAutoFrontId = frontScratch[nearestIdx].Front.Id;
        return lastAutoFrontId;
    }

    private static bool HasFront(int frontId)
    {
        for (int i = 0; i < frontScratch.Count; i++)
            if (frontScratch[i].Front.Id == frontId) return true;
        return false;
    }

    private static void SortFrontsForDisplay(int selectedId)
    {
        frontScratch.Sort((a, b) =>
        {
            int cmp = a.DistSq.CompareTo(b.DistSq);
            return cmp != 0 ? cmp : a.Front.Id.CompareTo(b.Front.Id);
        });

        int selIdx = -1;
        for (int i = 0; i < frontScratch.Count; i++)
            if (frontScratch[i].Front.Id == selectedId) { selIdx = i; break; }

        if (selIdx >= GeneralRadialPage.MaxChoices)
        {
            FrontCandidate picked = frontScratch[selIdx];
            frontScratch.RemoveAt(selIdx);
            frontScratch.Insert(0, picked);
        }
    }

    private static void PopulateTargets(MenuWorld w, WarSnapshotView snap, byte side, in FrontCandidate selFront)
    {
        zoneScratch.Clear();
        IReadOnlyList<WarZoneView> zones = snap.Zones;
        for (int i = 0; i < zones.Count; i++)
        {
            WarZoneView z = zones[i];
            if (z.Owner == side) continue;
            float dx = z.X - selFront.Cx;
            float dz = z.Z - selFront.Cz;
            zoneScratch.Add(new ZoneCandidate { Zone = z, DistSq = dx * dx + dz * dz });
        }

        zoneScratch.Sort((a, b) =>
        {
            int cmp = a.DistSq.CompareTo(b.DistSq);
            return cmp != 0 ? cmp : a.Zone.Id.CompareTo(b.Zone.Id);
        });

        int limit = Math.Min(zoneScratch.Count, MaxCandidateZones);
        for (int i = 0; i < limit && w.WarTargets.Count < GeneralRadialPage.MaxChoices; i++)
        {
            WarZoneView z = zoneScratch[i].Zone;
            WarOrderPreview prev = WarState.PreviewOrder(new WarOrder
            {
                Side = side,
                Verb = WarVerbKind.Offensive,
                FrontId = selFront.Front.Id,
                ZoneId = z.Id,
            });
            if (!prev.Valid) continue;

            string eta = FormatShortEta(prev.EtaSeconds);
            w.WarTargets.Add(new WorldWarTarget
            {
                ZoneId = z.Id,
                Name = z.Name,
                PreviewLine = prev.OddsRatio.ToString("0.0", CultureInfo.InvariantCulture) + "X ODDS \u00b7 " + eta + " BUILDUP",
                OddsRatio = prev.OddsRatio,
                EtaSeconds = prev.EtaSeconds,
            });
        }
    }

    private static void PopulateRegiments(MenuWorld w, GeneralRadialPage.WarExtras extras, WarSnapshotView snap, byte side, int selectedFrontId)
    {
        brigadeScratch.Clear();
        WarBrigadeView[] brigades = snap.Brigades;
        if (brigades != null)
        {
            for (int i = 0; i < brigades.Length; i++)
            {
                WarBrigadeView b = brigades[i];
                if (b.Side == side && b.AliveCount > 0) brigadeScratch.Add(b);
            }
        }

        if (brigadeScratch.Count > 0)
        {
            brigadeScratch.Sort((a, b) =>
            {
                bool aSel = a.FrontId == selectedFrontId;
                bool bSel = b.FrontId == selectedFrontId;
                if (aSel != bSel) return aSel ? -1 : 1;
                bool aMicro = a.Mission == WarBrigadeMission.MicroOverride || a.HasMicroOrder;
                bool bMicro = b.Mission == WarBrigadeMission.MicroOverride || b.HasMicroOrder;
                if (aMicro != bMicro) return aMicro ? -1 : 1;
                int cmp = b.AliveCount.CompareTo(a.AliveCount);
                return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
            });

            int bLimit = Math.Min(brigadeScratch.Count, GeneralRadialPage.MaxChoices);
            for (int i = 0; i < bLimit; i++)
            {
                WarBrigadeView b = brigadeScratch[i];
                bool inMicro = b.Mission == WarBrigadeMission.MicroOverride || b.HasMicroOrder;
                string frontName = FindFrontName(b.FrontId);
                var entry = new GeneralRadialPage.BrigadeEntry
                {
                    Id = b.Id,
                    Callsign = !string.IsNullOrEmpty(b.Name) ? b.Name : "B" + b.Id.ToString(CultureInfo.InvariantCulture),
                    Template = b.Template,
                    Mission = b.Mission,
                    FrontName = frontName,
                    AliveCount = b.AliveCount,
                    MaxCount = b.MaxCount > 0 ? b.MaxCount : b.AliveCount,
                    InMicroOverride = inMicro,
                };

                var wr = new WorldWarRegiment
                {
                    Id = b.Id,
                    Role = RoleForTemplate(b.Template),
                    FrontName = frontName,
                    UnitCount = b.AliveCount,
                };

                for (int f = 0; f < frontScratch.Count && entry.Destinations.Count < GeneralRadialPage.MaxChoices; f++)
                {
                    FrontCandidate dest = frontScratch[f];
                    if (dest.Front.Id == b.FrontId) continue;

                    WarOrderPreview prev = WarState.PreviewOrder(new WarOrder
                    {
                        Side = side,
                        Verb = WarVerbKind.Reassign,
                        RegimentId = b.Id,
                        TargetFrontId = dest.Front.Id,
                    });

                    string previewLine;
                    bool gapWarn = false;
                    if (prev.Valid)
                    {
                        string eta = FormatShortEta(prev.EtaSeconds);
                        previewLine = prev.HasGapWarning ? eta + " \u00b7 ORIGIN GAP!" : eta + " TRAVEL";
                        gapWarn = prev.HasGapWarning;
                    }
                    else
                    {
                        float dx = dest.Cx - b.X;
                        float dz = dest.Cz - b.Z;
                        float distKm = Mathf.Sqrt(dx * dx + dz * dz) / 1000f;
                        previewLine = distKm > 0.1f
                            ? distKm.ToString("0.0", CultureInfo.InvariantCulture) + "KM \u00b7 ASSIGN FRONT"
                            : "ASSIGN TO " + dest.Name;
                    }

                    var destFront = new WorldWarDestFront
                    {
                        FrontId = dest.Front.Id,
                        Name = dest.Name,
                        PreviewLine = previewLine,
                        HasGapWarning = gapWarn,
                    };
                    entry.Destinations.Add(destFront);
                    wr.Destinations.Add(destFront);
                }

                extras.Brigades.Add(entry);
                w.WarRegiments.Add(wr);
            }
            return;
        }

        regScratch.Clear();
        IReadOnlyList<WarRegimentView> regs = snap.Regiments;
        for (int i = 0; i < regs.Count; i++)
        {
            WarRegimentView r = regs[i];
            if (r.Side == side && r.UnitCount > 0) regScratch.Add(r);
        }

        regScratch.Sort((a, b) =>
        {
            bool aSel = a.FrontId == selectedFrontId;
            bool bSel = b.FrontId == selectedFrontId;
            if (aSel != bSel) return aSel ? -1 : 1;
            int cmp = b.UnitCount.CompareTo(a.UnitCount);
            return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
        });

        int regLimit = Math.Min(regScratch.Count, GeneralRadialPage.MaxChoices);
        for (int i = 0; i < regLimit; i++)
        {
            WarRegimentView r = regScratch[i];
            var wr = new WorldWarRegiment
            {
                Id = r.Id,
                Role = r.Role,
                FrontName = FindFrontName(r.FrontId),
                UnitCount = r.UnitCount,
            };

            for (int f = 0; f < frontScratch.Count && wr.Destinations.Count < GeneralRadialPage.MaxChoices; f++)
            {
                FrontCandidate dest = frontScratch[f];
                if (dest.Front.Id == r.FrontId) continue;

                WarOrderPreview prev = WarState.PreviewOrder(new WarOrder
                {
                    Side = side,
                    Verb = WarVerbKind.Reassign,
                    RegimentId = r.Id,
                    TargetFrontId = dest.Front.Id,
                });
                if (!prev.Valid) continue;

                string eta = FormatShortEta(prev.EtaSeconds);
                wr.Destinations.Add(new WorldWarDestFront
                {
                    FrontId = dest.Front.Id,
                    Name = dest.Name,
                    PreviewLine = prev.HasGapWarning ? eta + " \u00b7 ORIGIN GAP!" : eta + " TRAVEL",
                    HasGapWarning = prev.HasGapWarning,
                });
            }

            w.WarRegiments.Add(wr);
        }
    }

    private static WarRegimentRole RoleForTemplate(WarBrigadeTemplate template) => template switch
    {
        WarBrigadeTemplate.Armored or WarBrigadeTemplate.UrbanAssault => WarRegimentRole.Strike,
        WarBrigadeTemplate.Logistics or WarBrigadeTemplate.Engineer or WarBrigadeTemplate.ConvoyEscort => WarRegimentRole.Reserve,
        _ => WarRegimentRole.Line,
    };

    private static string FindFrontName(int frontId)
    {
        for (int i = 0; i < frontScratch.Count; i++)
            if (frontScratch[i].Front.Id == frontId) return frontScratch[i].Name;
        return frontId > 0 ? "Front " + frontId : "Reserve";
    }

    private static string FormatFrontName(in WarFrontView f)
    {
        if (f.HqZoneId > 0 && WarState.TryGetZone(f.HqZoneId, out WarZoneView hq) && !string.IsNullOrEmpty(hq.Name))
            return hq.Name;
        return "Front " + f.Id;
    }

    private static void ComputeFrontCentroid(WarSnapshotView snap, in WarFrontView front, out float cx, out float cz)
    {
        IReadOnlyList<WarFrontLineView> lines = snap.FrontLines;
        for (int i = 0; i < lines.Count; i++)
        {
            WarFrontLineView fl = lines[i];
            if (fl.ComponentId != front.ComponentId || fl.Points == null || fl.Points.Length == 0) continue;
            float sumX = 0f, sumZ = 0f;
            for (int p = 0; p < fl.Points.Length; p++)
            {
                sumX += fl.Points[p].X;
                sumZ += fl.Points[p].Z;
            }
            cx = sumX / fl.Points.Length;
            cz = sumZ / fl.Points.Length;
            return;
        }

        if (front.HqZoneId > 0 && WarState.TryGetZone(front.HqZoneId, out WarZoneView hq))
        {
            cx = hq.X;
            cz = hq.Z;
            return;
        }

        cx = 0f;
        cz = 0f;
    }

    private static string PreviewSummary(WarOrder order)
    {
        WarOrderPreview p = WarState.PreviewOrder(order);
        if (!p.Valid) return string.Empty;

        if (order.Verb == WarVerbKind.Posture)
        {
            string odds = p.OddsRatio.ToString("0.0", CultureInfo.InvariantCulture) + "X";
            return order.Posture switch
            {
                WarPosture.Hold => "DIG IN & HOLD \u00b7 " + odds,
                WarPosture.Attack => "PRESS FORWARD \u00b7 " + odds,
                WarPosture.FallBack => "YIELD GROUND \u00b7 " + odds,
                _ => p.SummaryLine,
            };
        }

        if (order.Verb == WarVerbKind.Aggressiveness)
        {
            string eta = FormatShortEta(p.EtaSeconds);
            return order.Aggressiveness switch
            {
                WarAggressiveness.Careful => "SLOWER \u00b7 LOW LOSS \u00b7 " + eta,
                WarAggressiveness.Rush => "FAST \u00b7 HIGH LOSS \u00b7 " + eta,
                _ => "STANDARD TEMPO \u00b7 " + eta,
            };
        }

        return p.SummaryLine;
    }

    private static string FormatShortEta(float seconds)
    {
        int s = Math.Max(0, (int)Math.Ceiling(seconds));
        if (s >= 60) return ((int)Math.Ceiling(s / 60f)).ToString(CultureInfo.InvariantCulture) + "M";
        return s.ToString(CultureInfo.InvariantCulture) + "S";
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

    private static ulong LocalPlayerId()
    {
        if (GameManager.GetLocalPlayer(out NuclearOption.Networking.Player p) && p != null)
            return PlayerIdentity.Of(p);
        return GameAccess.IsServer() ? 1UL : 0UL;
    }
}
