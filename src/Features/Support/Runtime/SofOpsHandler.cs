using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

internal sealed class SofOpsHandler : IOpsFamilyHandler
{
    private static readonly string[] CampKeys = { "HLT-L", "Truck2-L", "Truck2-MRAP", "HLT-R" };
    private static readonly string[] TeamKeys = { "HLT-L", "Truck2-L", "Truck2-MRAP", "LightTruck1_AA" };
    private static readonly string[] HeliKeys = { "UH-90", "Ibis", "VL-49", "Tarantula", "SAH-46", "Chicane" };

    private const float InsertionArrivalRadiusM = 1800f;
    private const float InsertionMaxFlightS = 22f;
    private const float WatchPulseIntervalS = 2.0f;
    private const float SabotageBlastDamage = 55f;

    private enum MissionStage : byte
    {
        Inserting = 0,
        OnStation = 1,
    }

    private sealed class SofMission
    {
        public int SiteId;
        public byte Side;
        public FactionHQ OwnerHq;
        public WarOpsActionId ActionId;
        public int ZoneId;
        public int LinkId;
        public float TargetX;
        public float TargetZ;
        public float RadiusM;
        public string TargetName;
        public string SourceId;
        public float StartedNow;
        public float UntilGameTime;
        public MissionStage Stage;
        public Aircraft Heli;
        public GroundVehicle TeamUnit;
        public Unit LasedTarget;
        public bool SabotageApplied;
        public float NextWatchPulseAt;
        public GlobalPosition ReturnOrigin;
        public GlobalPosition HeliGoal;
        public bool HasHeliGoal;
    }

    private static readonly List<SofMission> activeMissions = new List<SofMission>(8);
    private static OpsService staticOps;

    internal static bool HasActiveHeliWaypoints => activeMissions.Count > 0;

    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private VehicleDefinition campDef;
    private VehicleDefinition teamDef;
    private AircraftDefinition heliDef;
    private int serial;
    private int missionSerial;

    public WarOpsFamily Family => WarOpsFamily.Sof;

    public void Initialize(OpsService opsService)
    {
        ops = opsService;
        staticOps = opsService;
        ops.RegisterSiteFactory(WarOpsSiteKind.SofCamp, TrySpawnSofCamp);
    }

    public void Reset()
    {
        for (int i = 0; i < activeMissions.Count; i++)
            CleanupMission(activeMissions[i], despawnUnits: true);
        activeMissions.Clear();
        cachedEncyclopedia = null;
        campDef = null;
        teamDef = null;
        heliDef = null;
        serial = 0;
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefs();
        SpawnMissingCamps();

        float gameTime = WarState.GameTime;
        for (int i = activeMissions.Count - 1; i >= 0; i--)
        {
            SofMission m = activeMissions[i];
            if (!ops.TryGetSite(m.SiteId, out OpsSiteRecord siteRec, out _) || !siteRec.Alive)
            {
                AbortMission(i, "SOF camp lost — team recalled");
                continue;
            }

            if (gameTime >= m.UntilGameTime)
            {
                CompleteMission(i);
                continue;
            }

            if (m.Stage == MissionStage.Inserting)
            {
                if (m.Heli == null || m.Heli.disabled)
                {
                    AbortMission(i, $"SOF insertion heli shot down near {m.TargetName} — mission aborted");
                    continue;
                }

                GlobalPosition hp = m.Heli.GlobalPosition();
                float dx = hp.x - m.TargetX;
                float dz = hp.z - m.TargetZ;
                if (dx * dx + dz * dz <= InsertionArrivalRadiusM * InsertionArrivalRadiusM ||
                    now - m.StartedNow >= InsertionMaxFlightS)
                {
                    DeployTeamOnLz(m, now);
                }
            }
            else
            {
                if (m.TeamUnit != null && m.TeamUnit.disabled)
                {
                    AbortMission(i, $"SOF team eliminated near {m.TargetName} — effect lost");
                    continue;
                }
                StepOnStationEffect(m, now);
            }
        }
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = activeMissions.Count - 1; i >= 0; i--)
        {
            if (activeMissions[i].SiteId == siteId)
                AbortMission(i, null);
        }
    }

    internal static void NotifyTrackedUnitDisabled(Unit unit)
    {
        if (unit == null || staticOps == null || activeMissions.Count == 0) return;
        for (int i = activeMissions.Count - 1; i >= 0; i--)
        {
            SofMission m = activeMissions[i];
            if (m.Stage == MissionStage.Inserting && m.Heli != null && ReferenceEquals(m.Heli, unit))
            {
                AbortMissionStatic(i, $"SOF insertion heli shot down near {m.TargetName} — mission aborted");
            }
            else if (m.TeamUnit != null && ReferenceEquals(m.TeamUnit, unit))
            {
                AbortMissionStatic(i, $"SOF team eliminated near {m.TargetName} — effect lost");
            }
            else if (m.LasedTarget != null && ReferenceEquals(m.LasedTarget, unit))
            {
                UnlaseTarget(m);
            }
        }
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        EnsureDefs();
        string missionSourceId = ctx.SourceId + "_m" + (++missionSerial);
        ApplyZoneEffect(ctx, missionSourceId);
        if (ctx.Def.ActionId == WarOpsActionId.Sabotage)
            ApplySabotageLinkEffects(ctx, missionSourceId);
        else if (ctx.Def.ActionId == WarOpsActionId.WatchPost)
            ApplyWatchPostReconEffect(ctx, missionSourceId);

        var m = new SofMission
        {
            SiteId = ctx.Site.Id,
            Side = ctx.Side,
            OwnerHq = ctx.OwnerHq,
            ActionId = ctx.Def.ActionId,
            ZoneId = ctx.ZoneId,
            LinkId = ctx.LinkId,
            TargetX = ctx.TargetX,
            TargetZ = ctx.TargetZ,
            RadiusM = ctx.TargetRadiusM,
            TargetName = ctx.TargetName,
            SourceId = missionSourceId,
            StartedNow = ctx.Now,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
            Stage = MissionStage.Inserting,
            ReturnOrigin = ctx.SiteUnit != null
                ? ctx.SiteUnit.GlobalPosition()
                : new GlobalPosition(ctx.Site.X, 120f, ctx.Site.Z),
        };

        m.Heli = SpawnInsertionHeli(m, ctx.Site);
        if (m.Heli == null)
        {
            // Shortcut: if no helicopter definition/spawner available in headless/custom mission, deploy ground team directly; upgrade when helicopter prefab guaranteed.
            DeployTeamOnLz(m, ctx.Now);
        }
        else
        {
            NotifyHeliLaunch(m, ctx.IsAi);
        }

        activeMissions.Add(m);
        if (m.Stage == MissionStage.OnStation)
            StepOnStationEffect(m, ctx.Now);

        causalSentence = m.ActionId switch
        {
            WarOpsActionId.Lase => $"SOF heli inserting laser team at {ctx.TargetName} ({(int)MathF.Round(ctx.Def.DurationS)}s)",
            WarOpsActionId.Sabotage => $"SOF sabotage raid inbound to {ctx.TargetName} (supply cut -55%)",
            WarOpsActionId.WatchPost => $"SOF watch post inserting at {ctx.TargetName} ({(int)MathF.Round(ctx.Def.DurationS)}s)",
            _ => $"SOF team inserted at {ctx.TargetName}",
        };
        return true;
    }

    private Aircraft SpawnInsertionHeli(SofMission m, OpsSiteRecord site)
    {
        if (heliDef == null || Spawner.i == null || m.OwnerHq == null) return null;

        Vector3 siteLocal = m.ReturnOrigin.ToLocalPosition();
        if (Physics.Raycast(siteLocal + Vector3.up * 500f, Vector3.down, out RaycastHit hit, 1500f))
            siteLocal.y = hit.point.y + 160f;
        else
            siteLocal.y = Mathf.Max(siteLocal.y, Datum.LocalSeaY) + 160f;

        Vector3 lzLocal = new GlobalPosition(m.TargetX, siteLocal.y, m.TargetZ).ToLocalPosition();
        Vector3 dir = lzLocal - siteLocal;
        dir.y = 0f;
        Quaternion rot = dir.sqrMagnitude > 1f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;
        Vector3 vel = (rot * Vector3.forward) * 35f;

        Loadout loadout = null;
        if (heliDef.aircraftParameters != null && heliDef.aircraftParameters.StandardLoadouts != null)
        {
            StandardLoadout[] std = heliDef.aircraftParameters.StandardLoadouts;
            for (int i = 0; i < std.Length; i++)
            {
                if (std[i] != null && !std[i].disabled && std[i].loadout != null)
                {
                    loadout = std[i].loadout;
                    break;
                }
            }
        }

        Aircraft heli = Spawner.i.SpawnAircraft(
            null,
            heliDef.unitPrefab,
            loadout,
            1f,
            default,
            siteLocal.ToGlobalPosition(),
            rot,
            vel,
            null,
            m.OwnerHq,
            "BS_SOF_HELI_" + m.Side + "_" + (++serial),
            1f,
            0.5f);

        if (heli == null) return null;

        WakeHeliAi(heli);
        m.HeliGoal = new GlobalPosition(m.TargetX, siteLocal.y, m.TargetZ);
        m.HasHeliGoal = true;

        RevealToEnemies(m.OwnerHq, heli);
        return heli;
    }

    private void DeployTeamOnLz(SofMission m, float now)
    {
        m.Stage = MissionStage.OnStation;
        if (teamDef != null && Spawner.i != null && m.OwnerHq != null)
        {
            Vector3 spawnPos = new Vector3(m.TargetX, 0f, m.TargetZ);
            if (OpsService.TryFindSpawnSpot(m.TargetX, m.TargetZ, out GlobalPosition gp, 550f, 300f))
                spawnPos = gp.ToLocalPosition();

            GroundVehicle team = Spawner.i.SpawnVehicle(
                teamDef.unitPrefab,
                spawnPos.ToGlobalPosition(),
                Quaternion.identity,
                Vector3.zero,
                m.OwnerHq,
                "BS_SOF_TEAM_" + m.Side + "_" + (++serial),
                1f,
                true,
                null);
            if (team != null)
            {
                team.SetHoldPosition(true);
                m.TeamUnit = team;
            }
        }

        if (m.Heli != null && !m.Heli.disabled)
            m.HeliGoal = m.ReturnOrigin;

        if (m.Side == WarState.LocalSide && !Application.isBatchMode && HudBus.Bound)
            HudBus.Notice("support", HudTone.Ready, $"SOF team on ground at {m.TargetName}", null);

        StepOnStationEffect(m, now);
    }

    private void StepOnStationEffect(SofMission m, float now)
    {
        if (m.OwnerHq == null) return;
        switch (m.ActionId)
        {
            case WarOpsActionId.Lase:
                StepLase(m);
                break;
            case WarOpsActionId.Sabotage:
                if (!m.SabotageApplied)
                {
                    m.SabotageApplied = true;
                    ExecuteSabotageStrike(m);
                }
                break;
            case WarOpsActionId.WatchPost:
                if (now >= m.NextWatchPulseAt)
                {
                    m.NextWatchPulseAt = now + WatchPulseIntervalS;
                    PulseWatchContacts(m);
                }
                break;
        }
    }

    private void StepLase(SofMission m)
    {
        if (m.LasedTarget != null && !m.LasedTarget.disabled && IsInsideTargetZone(m, m.LasedTarget))
        {
            m.OwnerHq.UpdateLasedState(m.LasedTarget, true);
            m.OwnerHq.RpcUpdateTrackingInfo(m.LasedTarget.persistentID);
            return;
        }

        UnlaseTarget(m);
        Unit best = FindHighestValueEnemyUnit(m, preferRadarOrSam: true);
        if (best == null) return;

        m.LasedTarget = best;
        m.OwnerHq.UpdateLasedState(best, true);
        m.OwnerHq.RpcUpdateTrackingInfo(best.persistentID);
    }

    private void ExecuteSabotageStrike(SofMission m)
    {
        Unit targetUnit = FindEnemyOpsSiteUnitNear(m);
        if (targetUnit == null)
            targetUnit = FindHighestValueEnemyUnit(m, preferRadarOrSam: false);
        if (targetUnit == null || targetUnit.disabled) return;

        m.OwnerHq.RpcUpdateTrackingInfo(targetUnit.persistentID);
        ApplySabotageDamage(targetUnit, SabotageBlastDamage);
        if (ops != null && ops.Logger != null)
            ops.Logger.LogInfo($"[Support.Sof] Side-{m.Side} sabotaged {targetUnit.unitName} near {m.TargetName}");
    }

    private void PulseWatchContacts(SofMission m)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) return;
        float r2 = m.RadiusM * m.RadiusM;
        int revealed = 0;

        for (int i = 0; i < all.Count && revealed < 8; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == m.OwnerHq) continue;
            if (u is Aircraft || u is Missile) continue;
            if (ops.SideOf(u.NetworkHQ) == m.Side) continue;

            GlobalPosition gp = u.GlobalPosition();
            float dx = gp.x - m.TargetX;
            float dz = gp.z - m.TargetZ;
            if (dx * dx + dz * dz > r2) continue;

            TrackingInfo existing = m.OwnerHq.GetTrackingData(u.persistentID);
            if (existing != null) existing.UpdateInfo(gp);
            else m.OwnerHq.RpcUpdateTrackingInfo(u.persistentID);
            revealed++;
        }
    }

    private Unit FindEnemyOpsSiteUnitNear(SofMission m)
    {
        if (ops == null) return null;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        float r2 = MathF.Max(m.RadiusM, 15000f);
        r2 *= r2;
        Unit best = null;
        float bestD2 = float.MaxValue;

        for (int i = 0; i < sites.Count; i++)
        {
            OpsSiteRecord s = sites[i];
            if (s == null || !s.Alive || s.Side == 0 || s.Side == m.Side) continue;
            float dx = s.X - m.TargetX;
            float dz = s.Z - m.TargetZ;
            float d2 = dx * dx + dz * dz;
            if (d2 > r2 || d2 >= bestD2) continue;
            if (ops.TryGetSiteUnit(s.Id, out Unit u) && u != null && !u.disabled)
            {
                bestD2 = d2;
                best = u;
            }
        }
        return best;
    }

    private Unit FindHighestValueEnemyUnit(SofMission m, bool preferRadarOrSam)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) return null;

        float r2 = m.RadiusM * m.RadiusM;
        Unit best = null;
        float bestScore = float.NegativeInfinity;

        for (int i = 0; i < all.Count; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == m.OwnerHq) continue;
            if (u is Aircraft || u is Missile) continue;
            if (ops.SideOf(u.NetworkHQ) == m.Side) continue;

            GlobalPosition gp = u.GlobalPosition();
            float dx = gp.x - m.TargetX;
            float dz = gp.z - m.TargetZ;
            if (dx * dx + dz * dz > r2) continue;

            float score = u.definition != null ? u.definition.value : 1f;
            if (preferRadarOrSam && u.definition is VehicleDefinition vd &&
                (vd.vehicleType == VehicleType.R_SAM || vd.vehicleType == VehicleType.IR_SAM || vd.vehicleType == VehicleType.RDR))
                score += 500f;
            if (u is Building) score += 100f;

            if (score > bestScore)
            {
                bestScore = score;
                best = u;
            }
        }
        return best;
    }

    private static bool IsInsideTargetZone(SofMission m, Unit unit)
    {
        GlobalPosition gp = unit.GlobalPosition();
        float dx = gp.x - m.TargetX;
        float dz = gp.z - m.TargetZ;
        return dx * dx + dz * dz <= m.RadiusM * m.RadiusM;
    }

    private static void ApplyZoneEffect(in OpsActionContext ctx, string sourceId)
    {
        string stat = ctx.Def.EffectStat;
        if (ctx.Def.ActionId == WarOpsActionId.WatchPost &&
            WarState.TryGetZone(ctx.ZoneId, out WarZoneView zv) && zv.Owner != ctx.Side)
            stat = "recon";

        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = sourceId,
            TargetKind = WarEffectTargetKind.Zone,
            TargetId = ctx.ZoneId,
            Stat = stat,
            Op = ctx.Def.EffectOp,
            Factor = ctx.Def.EffectFactor,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
            Label = ctx.Def.EffectTag,
        });
    }

    private static void ApplySabotageLinkEffects(in OpsActionContext ctx, string sourceId)
    {
        float until = ctx.GameTime + ctx.Def.DurationS;
        if (ctx.LinkId > 0)
        {
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = sourceId,
                TargetKind = WarEffectTargetKind.Link,
                TargetId = ctx.LinkId,
                Stat = "supply",
                Op = WarEffectOp.Multiply,
                Factor = ctx.Def.EffectFactor,
                UntilGameTime = until,
                Label = ctx.Def.EffectTag,
            });
            return;
        }

        IReadOnlyList<WarLinkView> links = WarState.Snapshot.Links;
        for (int i = 0; i < links.Count; i++)
        {
            WarLinkView l = links[i];
            if (l.ZoneA != ctx.ZoneId && l.ZoneB != ctx.ZoneId) continue;
            WarState.AddOrUpdateEffect(new WarEffectSpec
            {
                SourceId = sourceId,
                TargetKind = WarEffectTargetKind.Link,
                TargetId = l.Id,
                Stat = "supply",
                Op = WarEffectOp.Multiply,
                Factor = ctx.Def.EffectFactor,
                UntilGameTime = until,
                Label = ctx.Def.EffectTag,
            });
        }
    }

    private static void ApplyWatchPostReconEffect(in OpsActionContext ctx, string sourceId)
    {
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = sourceId,
            TargetKind = WarEffectTargetKind.Zone,
            TargetId = ctx.ZoneId,
            Stat = "recon",
            Op = WarEffectOp.Add,
            Factor = 1f,
            UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
            Label = ctx.Def.EffectTag + "_recon",
        });
    }

    private static void ApplySabotageDamage(Unit unit, float blastDamage)
    {
        var parts = unit.damageables;
        if (parts == null || parts.Count == 0) return;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Removed) continue;
            if (parts[i].Damageable is UnitPart part && part != null)
            {
                part.ApplyDamage(0f, blastDamage, 15f, 0f);
                return;
            }
        }
    }

    private void NotifyHeliLaunch(SofMission m, bool isAi)
    {
        byte localSide = WarState.LocalSide;
        if (localSide != 0 && m.Side != localSide)
        {
            ops.BroadcastFeedback(m.Side, m.ZoneId, "SOF helicopter", null, isAi, HudTone.Caution);
        }
        else if (!Application.isBatchMode && HudBus.Bound && (!isAi || localSide == 0 || m.Side == localSide))
        {
            HudBus.Notice("support", HudTone.Info, $"SOF chopper departing for {m.TargetName} — escort!", null);
        }
    }

    private void AbortMission(int index, string reason) => AbortMissionStatic(index, reason);

    private static void AbortMissionStatic(int index, string reason)
    {
        SofMission m = activeMissions[index];
        activeMissions.RemoveAt(index);
        CleanupMission(m, despawnUnits: false);
        WarState.RemoveEffectsBySource(m.SourceId);

        if (staticOps != null && staticOps.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _) &&
            rec.HasActiveAction && rec.ActiveAction == m.ActionId)
        {
            rec.HasActiveAction = false;
            rec.ActiveActionLabel = string.Empty;
            rec.ActiveUntilGameTime = 0f;
            staticOps.MarkDirtyAndSync();
        }

        if (!string.IsNullOrEmpty(reason) && (m.Side == WarState.LocalSide || WarState.LocalSide == 0))
        {
            WarState.RecordCausalFeedback(reason, WarState.GameTime);
            if (!Application.isBatchMode) ChatterBus.Chime();
            if (HudBus.Bound) HudBus.Notice("support", HudTone.Warning, reason, null);
        }
    }

    internal static bool TryGetHeliWaypoint(Unit unit, out GlobalPosition destination)
    {
        destination = default;
        if (unit == null || activeMissions.Count == 0) return false;
        for (int i = 0; i < activeMissions.Count; i++)
        {
            SofMission m = activeMissions[i];
            if (m.HasHeliGoal && m.Heli != null && ReferenceEquals(m.Heli, unit))
            {
                destination = m.HeliGoal;
                return true;
            }
        }
        return false;
    }

    private void CompleteMission(int index)
    {
        SofMission m = activeMissions[index];
        activeMissions.RemoveAt(index);
        CleanupMission(m, despawnUnits: false);
        DespawnServerUnit(m.TeamUnit);
        m.TeamUnit = null;
        m.HasHeliGoal = false;
    }

    private static void CleanupMission(SofMission m, bool despawnUnits)
    {
        UnlaseTarget(m);
        if (!despawnUnits) return;
        DespawnServerUnit(m.TeamUnit);
        DespawnServerUnit(m.Heli);
        m.TeamUnit = null;
        m.Heli = null;
    }

    private static void UnlaseTarget(SofMission m)
    {
        if (m.LasedTarget != null && !m.LasedTarget.disabled && m.OwnerHq != null)
        {
            if (m.OwnerHq.IsTargetLased(m.LasedTarget))
                m.OwnerHq.UpdateLasedState(m.LasedTarget, false);
        }
        m.LasedTarget = null;
    }

    private static void DespawnServerUnit(Unit unit)
    {
        if (unit == null) return;
        NetworkManagerNuclearOption netMgr = GameAccess.NetworkManagerOrNull;
        var som = netMgr != null ? netMgr.ServerObjectManager : null;
        if (som != null && unit.Identity != null)
            som.Destroy(unit.Identity, !unit.Identity.IsSceneObject);
        else if (unit.gameObject != null)
            UnityEngine.Object.Destroy(unit.gameObject);
    }

    private static void WakeHeliAi(Aircraft heli)
    {
        if (heli == null || heli.pilots == null || heli.pilots.Length == 0) return;
        Pilot pilot = heli.pilots[0];
        if (pilot == null) return;
        if (pilot.AIHeloCombatState != null) pilot.SwitchState(pilot.AIHeloCombatState);
        else if (pilot.AICombatState != null) pilot.SwitchState(pilot.AICombatState);
    }

    private static void RevealToEnemies(FactionHQ ownerHq, Unit unit)
    {
        if (unit == null) return;
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null) return;
        foreach (FactionHQ hq in hqs)
        {
            if (hq != null && hq != ownerHq)
                hq.RpcUpdateTrackingInfo(unit.persistentID);
        }
    }

    private void SpawnMissingCamps()
    {
        var hqs = FactionRegistry.GetAllHQs();
        if (hqs == null || campDef == null) return;

        foreach (FactionHQ hq in hqs)
        {
            if (hq == null) continue;
            byte side = ops.SideOf(hq);
            if (side == 0) continue;

            if (!ops.HasSiteOfKind(side, WarOpsSiteKind.SofCamp) &&
                !ops.IsReplenishPending(side, WarOpsSiteKind.SofCamp))
                TrySpawnSofCamp(side, 0);
        }
    }

    private bool TrySpawnSofCamp(byte side, int preferredZoneId)
    {
        if (ops == null || campDef == null || Spawner.i == null) return false;
        FactionHQ hq = ops.FindHqForSide(side);
        if (hq == null) return false;

        WarZoneView zone = default;
        bool hasZone = preferredZoneId > 0 && WarState.TryGetZone(preferredZoneId, out zone) && zone.Owner == side;
        if (!hasZone)
            hasZone = OpsService.TryPickFrontSpawnZone(WarState.Snapshot, side, out zone);
        if (!hasZone) return false;

        if (!OpsService.TryFindSpawnSpot(zone.X, zone.Z, out GlobalPosition pos)) return false;

        GroundVehicle unit = Spawner.i.SpawnVehicle(
            campDef.unitPrefab, pos, Quaternion.identity, Vector3.zero, hq,
            "BS_OPS_SOF_" + side + "_" + (ops.SitesSpawnedCount + 1), 1f, true, null);
        if (unit == null) return false;

        unit.SetHoldPosition(true);
        OpsSiteRecord rec = ops.RegisterSite(side, WarOpsSiteKind.SofCamp, zone.Id, unit, pos.x, pos.z, tracksUnit: true);
        ops.Logger?.LogInfo($"[Support.Sof] Spawned side-{side} SOF CAMP #{rec.Id} near {zone.Name}");
        return true;
    }

    private void EnsureDefs()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
        campDef = OpsService.FindVehicleDef(CampKeys, VehicleType.TRUCK, VehicleType.AFV, VehicleType.LCV);
        teamDef = OpsService.FindVehicleDef(TeamKeys, VehicleType.AFV, VehicleType.LCV, VehicleType.TRUCK);
        heliDef = FindHeliDef(enc);
    }

    private static AircraftDefinition FindHeliDef(Encyclopedia enc)
    {
        if (enc == null || enc.aircraft == null) return null;
        for (int k = 0; k < HeliKeys.Length; k++)
        {
            for (int i = 0; i < enc.aircraft.Count; i++)
            {
                AircraftDefinition a = enc.aircraft[i];
                if (a == null || a.unitPrefab == null || a.disabled) continue;
                string key = a.jsonKey ?? string.Empty;
                string name = a.unitName ?? string.Empty;
                if (key.IndexOf(HeliKeys[k], StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf(HeliKeys[k], StringComparison.OrdinalIgnoreCase) >= 0)
                    return a;
            }
        }
        for (int i = 0; i < enc.aircraft.Count; i++)
        {
            AircraftDefinition a = enc.aircraft[i];
            if (a != null && a.unitPrefab != null && !a.disabled &&
                a.aircraftParameters != null && a.aircraftParameters.takeoffSpeed < 5f)
                return a;
        }
        return null;
    }
}
