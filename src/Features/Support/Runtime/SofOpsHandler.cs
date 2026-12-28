using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Support.Domain;

namespace BoscaliSummer.Features.Support.Runtime;

/// <summary>
/// SOF: a truck camp sends a real transport heli to a landing zone short of the objective.
/// The team is dropped there and only then does its effect start; the heli flies home, lands and is stood down.
/// Its job done, the team stays hidden where it stands for a while: the next call in its reach starts at once.
/// </summary>
internal sealed class SofOpsHandler : IOpsFamilyHandler
{
    internal const string TeamUniquePrefix = SupportFrontState.SofPrefix + "TEAM_";
    private static readonly string[] TeamKeys = { "HLT-L", "Truck2-L", "Truck2-MRAP", "LightTruck1_AA" };
    private static readonly string[] HeliKeys = { "UH-90", "Ibis", "VL-49", "Tarantula", "SAH-46", "Chicane" };

    private const float CruiseMps = 60f, SpinUpS = 20f, InsertSlackS = 60f, LzStandoffM = 1500f, LzStepBackM = 1500f;
    private const int LzRings = 5;
    private const float DropRadiusM = 150f, DropAltM = 15f, ApproachRadiusM = 400f, ForcedDropAfterS = 25f;
    private const float HomeRadiusM = 300f, LandedAltM = 5f, HomeOffsetM = 90f, ExfilTimeoutS = 900f;
    // After a loss: the AI must not feed helis down a route it has just lost one on; a player has paid enough already.
    private const float AiLossRecoveryS = 180f, LossRecoveryS = 60f, ProvenReachMarginM = 1500f;
    // Clearance kept from known enemy air defence on the way in (a corvette's SAMs downed a heli from 14.5 km, Boltstrikes one after the other from 10.7 km);
    // the dog-leg turns for the LZ this far out from its corner.
    private const float ShipThreatM = 18000f, RadarSamThreatM = 12000f, ShortThreatM = 4000f, ViaTurnM = 1500f, LzHalfM = 20f;
    // Each pulse refreshes what is due, so a post keeps two pulses' worth of contacts current (a track lasts 4 s).
    private const float WatchPulseIntervalS = 2.0f, WatchTrackAgeS = 3f;
    private const int WatchPerPulse = 12;

    // Values double as WarOpsSiteView.Stage; names are read by the kit's SOF probe.
    private enum MissionStage : byte { Inserting = 1, OnStation = 2 }

    private sealed class SofMission
    {
        public int SiteId;
        public byte Side;
        public FactionHQ OwnerHq;
        public OpsActionDef Def;
        public WarOpsActionId ActionId;
        public int ZoneId, LinkId, MarkedUnitId;
        public float TargetX, TargetZ, RadiusM;
        public string TargetName, SourceId;
        public GlobalPosition Lz, Home, Via;
        public bool ViaPending;
        public float InsertDeadline, UntilGameTime, NearLzSince;
        public MissionStage Stage;
        public Aircraft Heli;
        public SofHeliPilotState Flight;
        public GroundVehicle TeamUnit;
        public Unit LasedTarget;
        public bool ToldNoTarget;
        public Unit ChargedTarget;
        public float ChargeAt;
        public bool SabotageApplied;
        public float NextWatchPulseAt;
    }

    private sealed class ReturningHeli
    {
        public Aircraft Heli;
        public SofHeliPilotState Flight;
        public float Deadline;
    }

    private static readonly List<SofMission> activeMissions = new List<SofMission>(8);
    /// <summary>Teams whose job is done, waiting where they stand until <see cref="SofMission.UntilGameTime"/>.</summary>
    private static readonly List<SofMission> holding = new List<SofMission>(4);
    private static readonly List<ReturningHeli> returning = new List<ReturningHeli>(4);
    private static readonly List<(float X, float Z, float R)> threats = new List<(float X, float Z, float R)>(16);
    // How far each enemy that downed an insertion heli was firing from (plus a margin): planning keeps that far off.
    private static readonly Dictionary<PersistentID, float> provenReachM = new Dictionary<PersistentID, float>();
    private static OpsService staticOps;

    internal static void ClearStaticRefs() => staticOps = null;

    private OpsService ops;
    private Encyclopedia cachedEncyclopedia;
    private VehicleDefinition teamDef;
    private AircraftDefinition heliDef;
    private int serial;

    public WarOpsFamily Family => WarOpsFamily.Sof;

    public void Initialize(OpsService opsService)
    {
        ops = opsService;
        staticOps = opsService;
    }

    public void Reset()
    {
        for (int i = 0; i < activeMissions.Count; i++)
        {
            UnlaseTarget(activeMissions[i]);
            OpsService.DespawnServerUnit(activeMissions[i].TeamUnit);
            OpsService.DespawnServerUnit(activeMissions[i].Heli);
        }
        for (int i = 0; i < holding.Count; i++) OpsService.DespawnServerUnit(holding[i].TeamUnit);
        for (int i = 0; i < returning.Count; i++) OpsService.DespawnServerUnit(returning[i].Heli);
        activeMissions.Clear();
        holding.Clear();
        returning.Clear();
        provenReachM.Clear();
        cachedEncyclopedia = null;
        teamDef = null;
        heliDef = null;
        serial = 0;
    }

    public void Tick(float dt, float now)
    {
        if (ops == null) return;
        EnsureDefs();

        float gameTime = WarState.GameTime;
        for (int i = activeMissions.Count - 1; i >= 0; i--)
        {
            SofMission m = activeMissions[i];
            if (!ops.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _) || !rec.Alive)
            {
                AbortMission(i, "SOF camp lost, team recalled");
                continue;
            }

            if (m.Stage == MissionStage.Inserting)
            {
                if (m.Heli == null || m.Heli.disabled)
                {
                    AbortMission(i, $"SOF heli for {m.TargetName} lost, mission aborted", 0.5f);
                    continue;
                }
                if (gameTime >= m.InsertDeadline)
                {
                    AbortMission(i, $"SOF heli could not reach the LZ near {m.TargetName}, mission aborted", 1f);
                    continue;
                }
                m.Flight.Keep(m.Heli);
                if (m.ViaPending && FastMath.InRange(m.Heli.GlobalPosition(), m.Via, ViaTurnM))
                {
                    m.ViaPending = false;
                    m.Flight.SetGoal(m.Lz, "SOF insertion");
                }
                if (ReadyToDrop(m, gameTime)) DeployTeam(i, rec, gameTime, now);
                else KeepBusy(rec, m, gameTime);
                continue;
            }

            if (m.TeamUnit != null && m.TeamUnit.disabled)
            {
                AbortMission(i, $"SOF team eliminated near {m.TargetName}, effect lost");
                continue;
            }
            if (gameTime >= m.UntilGameTime)
            {
                CompleteMission(i);
                continue;
            }
            StepOnStationEffect(m, now);
        }
        for (int i = holding.Count - 1; i >= 0; i--)
            if (gameTime >= holding[i].UntilGameTime || holding[i].TeamUnit == null || holding[i].TeamUnit.disabled)
                Dismiss(i, $"SOF team near {holding[i].TargetName} has slipped out");
        TickReturning(gameTime);
    }

    public void OnSiteDestroyed(int siteId)
    {
        for (int i = activeMissions.Count - 1; i >= 0; i--)
            if (activeMissions[i].SiteId == siteId) AbortMission(i, null);
        int held = Holding(siteId);
        if (held >= 0) Dismiss(held, $"SOF team near {holding[held].TargetName} withdrawn, its hide is gone");
    }

    private static int Holding(int siteId)
    {
        for (int i = 0; i < holding.Count; i++) if (holding[i].SiteId == siteId) return i;
        return -1;
    }

    /// <summary>The team this camp has waiting in the field, if any.</summary>
    internal static bool TryHeldTeam(int siteId, out GlobalPosition at, out float until)
    {
        int i = Holding(siteId);
        bool held = i >= 0 && holding[i].TeamUnit != null;
        at = held ? holding[i].TeamUnit.GlobalPosition() : default;
        until = held ? holding[i].UntilGameTime : 0f;
        return held;
    }

    private static void Dismiss(int index, string reason)
    {
        SofMission m = holding[index];
        holding.RemoveAt(index);
        OpsService.DespawnServerUnit(m.TeamUnit);
        m.TeamUnit = null;
        if (staticOps == null) return;
        if (reason != null) staticOps.NotifySiteOwner(m.SiteId, m.Side, HudTone.Info, reason);
        staticOps.MarkDirtyAndSync();
    }

    internal static void NotifyTrackedUnitDisabled(Unit unit)
    {
        if (unit == null || staticOps == null) return;
        for (int i = holding.Count - 1; i >= 0; i--)
        {
            SofMission m = holding[i];
            if (!ReferenceEquals(m.TeamUnit, unit)) continue;
            holding.RemoveAt(i);
            RestCamp(m);
            staticOps.MarkDirtyAndSync();
            staticOps.NotifySiteOwner(m.SiteId, m.Side, HudTone.Warning, $"SOF team waiting near {m.TargetName} was found and lost");
        }
        for (int i = activeMissions.Count - 1; i >= 0; i--)
        {
            SofMission m = activeMissions[i];
            if (m.Stage == MissionStage.Inserting && ReferenceEquals(m.Heli, unit))
                AbortMission(i, $"SOF heli for {m.TargetName} lost, mission aborted", 0.5f);
            else if (m.TeamUnit != null && ReferenceEquals(m.TeamUnit, unit))
                AbortMission(i, $"SOF team eliminated near {m.TargetName}, effect lost");
            else if (m.LasedTarget != null && ReferenceEquals(m.LasedTarget, unit))
                UnlaseTarget(m);
        }
    }

    public bool TryExecute(OpsActionContext ctx, out string causalSentence)
    {
        causalSentence = string.Empty;
        EnsureDefs();
        if (ctx.SiteUnit == null || ctx.SiteUnit.disabled) { causalSentence = "SOF team hide offline"; return false; }

        // The camp is free, so a mission of its still listed here is over and only waits for the next tick.
        for (int i = activeMissions.Count - 1; i >= 0; i--)
            if (activeMissions[i].SiteId == ctx.Site.Id) CompleteMission(i);
        int held = Holding(ctx.Site.Id);
        if (held >= 0 && TakeFromField(holding[held], ctx))
        {
            causalSentence = $"SOF team in the field takes {ctx.TargetName}";
            return true;
        }

        // The heli lifts the team off the FOB's air cell landing zone when it has one, else beside the hide.
        GlobalPosition camp = ops.TryGetSofLift(ctx.Site.Id, out GlobalPosition lift) ? lift : ctx.SiteUnit.GlobalPosition();
        CollectThreats(ctx.OwnerHq, ctx.Side);
        GlobalPosition lz = PickLz(camp, ctx.TargetX, ctx.TargetZ, ctx.TargetRadiusM);
        // Helis are not sent under known air defence: no clear LZ, or no way to it, refuses the call.
        if (!OpsRoute.LegClear(lz.x, lz.z, lz.x, lz.z, threats) ||
            !OpsRoute.TryRoute(camp.x, camp.z, lz.x, lz.z, threats, out bool dogLeg, out float viaX, out float viaZ))
        {
            ops.Logger?.LogInfo($"[Support.Sof] Side-{ctx.Side} {ctx.Def.ActionId} refused: {threats.Count} known threats cover every approach to {ctx.TargetName}");
            causalSentence = $"No safe approach to {ctx.TargetName}. Known air defense covers it";
            return false;
        }
        Vector3 back = camp - lz;
        back.y = 0f;
        var m = new SofMission
        {
            SiteId = ctx.Site.Id,
            Side = ctx.Side,
            OwnerHq = ctx.OwnerHq,
            Def = ctx.Def,
            ActionId = ctx.Def.ActionId,
            ZoneId = ctx.ZoneId,
            LinkId = ctx.LinkId,
            MarkedUnitId = ctx.UnitId,
            TargetX = ctx.TargetX,
            TargetZ = ctx.TargetZ,
            RadiusM = ctx.TargetRadiusM,
            TargetName = ctx.TargetName,
            SourceId = ctx.SourceId,
            Lz = lz,
            Home = camp + (back.sqrMagnitude > 1f ? back.normalized : Vector3.forward) * HomeOffsetM,
            Stage = MissionStage.Inserting,
        };
        m.ViaPending = dogLeg;
        m.Via = new GlobalPosition(viaX, camp.y, viaZ);
        ops.Logger?.LogInfo($"[Support.Sof] Side-{ctx.Side} {ctx.Def.ActionId} route: {threats.Count} known threats, {(dogLeg ? "dog-leg" : "direct")}");

        if (!SpawnInsertionHeli(m, camp))
        {
            causalSentence = "No SOF helicopter available";
            return false;
        }

        // The site stays busy for the flight plus time on target; DeployTeam re-times it on arrival.
        float routeM = m.ViaPending ? FastMath.Distance(camp, m.Via) + FastMath.Distance(m.Via, lz) : FastMath.Distance(camp, lz);
        float flightS = routeM / CruiseMps + SpinUpS;
        m.InsertDeadline = ctx.GameTime + flightS * 1.5f + InsertSlackS;
        ctx.Site.EffectAt = ctx.GameTime + flightS;
        ctx.Site.ActiveUntilGameTime = ctx.Site.EffectAt + ctx.Def.DurationS;
        ctx.Site.Stage = (byte)MissionStage.Inserting;
        activeMissions.Add(m);
        if (held >= 0) Dismiss(held, null); // out of its reach: another team flies in, and this one slips out
        NotifyHeliLaunch(m, ctx.IsAi);

        int minutes = Math.Max(1, (int)MathF.Round(flightS / 60f));
        causalSentence = $"SOF heli lifting off for {ctx.TargetName} (~{minutes} min to LZ). Escort it";
        return true;
    }

    /// <summary>A team already in the field takes a call within its reach from where it stands: no flight, no landing zone.</summary>
    private static bool TakeFromField(SofMission held, in OpsActionContext ctx)
    {
        if (held.TeamUnit == null || held.TeamUnit.disabled) return false;
        GlobalPosition at = held.TeamUnit.GlobalPosition();
        float dx = at.x - ctx.TargetX, dz = at.z - ctx.TargetZ, reach = OpsOrders.TeamReachM(ctx.Def.RangeM);
        if (dx * dx + dz * dz > reach * reach) return false;
        holding.Remove(held);
        var m = new SofMission
        {
            SiteId = held.SiteId, Side = held.Side, OwnerHq = held.OwnerHq, TeamUnit = held.TeamUnit, Lz = held.Lz, Home = held.Home,
            Def = ctx.Def, ActionId = ctx.Def.ActionId, ZoneId = ctx.ZoneId, LinkId = ctx.LinkId, MarkedUnitId = ctx.UnitId,
            TargetX = ctx.TargetX, TargetZ = ctx.TargetZ, RadiusM = ctx.TargetRadiusM, TargetName = ctx.TargetName, SourceId = ctx.SourceId,
            Stage = MissionStage.OnStation, UntilGameTime = ctx.GameTime + ctx.Def.DurationS,
        };
        activeMissions.Add(m);
        ctx.Site.Stage = (byte)MissionStage.OnStation;
        ApplyEffects(m, ctx.GameTime);
        if (staticOps != null) staticOps.Logger?.LogInfo($"[Support.Sof] Side-{m.Side} {m.ActionId} taken by the team in the field, {MathF.Sqrt(dx * dx + dz * dz):0} m from {m.TargetName}");
        return true;
    }

    private bool SpawnInsertionHeli(SofMission m, GlobalPosition camp)
    {
        if (heliDef == null || Spawner.i == null || m.OwnerHq == null) return false;

        Vector3 from = camp.ToLocalPosition();
        from.y = (PathfindingAgent.RaycastTerrain(from, out RaycastHit ground) ? ground.point.y : MathF.Max(from.y, Datum.LocalSeaY)) + 120f;
        Vector3 dir = (m.ViaPending ? m.Via : m.Lz).ToLocalPosition() - from;
        dir.y = 0f;
        Quaternion rot = dir.sqrMagnitude > 1f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;

        Aircraft heli = Spawner.i.SpawnAircraft(
            null, heliDef.unitPrefab, FirstLoadout(heliDef), 1f, default, from.ToGlobalPosition(), rot, rot * Vector3.forward * 30f,
            null, m.OwnerHq, SupportFrontState.SofPrefix + "HELI_" + m.Side + "_" + (++serial), 1f, 0.5f);
        if (heli == null || heli.pilots == null || heli.pilots.Length == 0 || heli.pilots[0] == null)
        {
            OpsService.DespawnServerUnit(heli);
            return false;
        }

        m.Heli = heli;
        m.Flight = new SofHeliPilotState(heli.pilots[0]);
        m.Flight.SetGoal(m.ViaPending ? m.Via : m.Lz, "SOF insertion");
        m.Flight.Keep(heli);
        return true;
    }

    private static bool ReadyToDrop(SofMission m, float gameTime)
    {
        Vector3 off = m.Heli.GlobalPosition() - m.Lz;
        off.y = 0f;
        float d2 = off.sqrMagnitude;
        if (d2 > ApproachRadiusM * ApproachRadiusM) { m.NearLzSince = 0f; return false; }
        if (m.NearLzSince <= 0f) m.NearLzSince = gameTime;
        // Settled on the LZ, or hovering nearby long enough for the team to fast-rope.
        return (d2 <= DropRadiusM * DropRadiusM && m.Heli.radarAlt <= DropAltM) || gameTime - m.NearLzSince >= ForcedDropAfterS;
    }

    private void KeepBusy(OpsSiteRecord rec, SofMission m, float gameTime)
    {
        // Still flying: the estimate moves along, so the busy window always holds the team's full time on target.
        if (rec.EffectAt - gameTime >= 10f) return;
        rec.HasActiveAction = true;
        rec.EffectAt = gameTime + 30f;
        rec.ActiveUntilGameTime = rec.EffectAt + m.Def.DurationS;
        if (ops != null) ops.MarkDirtyAndSync();
    }

    private void DeployTeam(int index, OpsSiteRecord rec, float gameTime, float now)
    {
        SofMission m = activeMissions[index];
        GlobalPosition drop = m.Heli.GlobalPosition();
        if (teamDef != null && teamDef.unitPrefab != null && Spawner.i != null && m.OwnerHq != null &&
            (OpsService.TryFindSpawnSpot(drop.x, drop.z, out GlobalPosition spot, 40f, 30f) ||
             OpsService.TryFindSpawnSpot(m.Lz.x, m.Lz.z, out spot, 0f, 200f)))
            m.TeamUnit = Spawner.i.SpawnVehicle(
                teamDef.unitPrefab, OpsService.OnWheels(spot, teamDef), m.Heli.transform.rotation, Vector3.zero, m.OwnerHq,
                TeamUniquePrefix + m.Side + "_" + (++serial), 1f, true, ops.SitePlayer(m.SiteId));
        if (m.TeamUnit == null)
        {
            // No team, no mission: an effect nobody stands behind could not be fought either.
            AbortMission(index, $"SOF heli found no room to land the team near {m.TargetName}, mission aborted", 1f);
            return;
        }
        m.TeamUnit.SetHoldPosition(true);
        m.Stage = MissionStage.OnStation;
        m.UntilGameTime = gameTime + m.Def.DurationS;
        ops.Logger?.LogInfo($"[Support.Sof] Side-{m.Side} {m.ActionId} team down near {m.TargetName}");

        ApplyEffects(m, gameTime);
        SendHome(m, gameTime);
        rec.HasActiveAction = true;
        rec.ActiveUntilGameTime = m.UntilGameTime;
        rec.ActiveFrom = rec.EffectAt = gameTime;
        rec.Stage = (byte)MissionStage.OnStation;
        if (ops != null) ops.MarkDirtyAndSync();

        ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Ready, $"SOF team on the ground near {m.TargetName}");
        StepOnStationEffect(m, now);
    }

    /// <summary>Hands the heli back to a "fly home and land" leg; it is stood down once it is down at the camp.</summary>
    private static void SendHome(SofMission m, float gameTime)
    {
        if (m.Heli != null && !m.Heli.disabled && m.Flight != null)
        {
            m.Flight.SetGoal(m.Home, "SOF exfil");
            m.Flight.Keep(m.Heli);
            returning.Add(new ReturningHeli { Heli = m.Heli, Flight = m.Flight, Deadline = gameTime + ExfilTimeoutS });
        }
        m.Heli = null;
    }

    private static void TickReturning(float gameTime)
    {
        for (int i = returning.Count - 1; i >= 0; i--)
        {
            ReturningHeli r = returning[i];
            if (r.Heli == null || r.Heli.disabled || r.Flight == null) { returning.RemoveAt(i); continue; }
            // A player has taken it over: leave it to them, with a full run home once they hand it back.
            if (r.Heli.Player != null) { r.Deadline = gameTime + ExfilTimeoutS; continue; }
            r.Flight.Keep(r.Heli);
            Vector3 off = r.Heli.GlobalPosition() - r.Flight.Goal;
            off.y = 0f;
            bool landed = off.sqrMagnitude <= HomeRadiusM * HomeRadiusM && r.Heli.radarAlt <= LandedAltM;
            if (!landed && gameTime < r.Deadline) continue;
            returning.RemoveAt(i);
            OpsService.DespawnServerUnit(r.Heli);
        }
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
                if (m.Def.Mode == 0 && !m.SabotageApplied) StepCharge(m, WarState.GameTime);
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
            // The HQ counts lases per call: the target was counted once when picked, so only the track is refreshed.
            m.OwnerHq.RpcUpdateTrackingInfo(m.LasedTarget.persistentID);
            return;
        }

        UnlaseTarget(m);
        Unit best = MarkedUnit(m);
        if (best == null) best = FindHighestValueEnemyUnit(m, preferRadarOrSam: m.Def.Mode == 0);
        if (best == null)
        {
            if (!m.ToldNoTarget) ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Info, $"SOF team has no target to lase near {m.TargetName} yet");
            m.ToldNoTarget = true;
            return;
        }

        m.LasedTarget = best;
        ShowLased(m, best.persistentID.Id);
        ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Ready, $"{best.unitName} lased near {m.TargetName}");
        m.OwnerHq.UpdateLasedState(best, true);
        m.OwnerHq.RpcUpdateTrackingInfo(best.persistentID);
    }

    /// <summary>Sets the charge, then blows it when its fuse is out: a team lost in between never does.</summary>
    private void StepCharge(SofMission m, float gameTime)
    {
        if (m.ChargeAt <= 0f)
        {
            Unit target = MarkedUnit(m);
            if (target == null) target = FindEnemyOpsSiteUnitNear(m);
            if (target == null) target = FindHighestValueEnemyUnit(m, preferRadarOrSam: false);
            if (target == null || target.disabled)
            {
                m.SabotageApplied = true;
                ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Info, $"SOF team found nothing to sabotage near {m.TargetName}");
                return;
            }
            m.ChargedTarget = target;
            m.ChargeAt = gameTime + OpsOrders.ChargeFuseS;
            m.OwnerHq.RpcUpdateTrackingInfo(target.persistentID);
            ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Ready, $"SOF charge set at {target.unitName} near {m.TargetName}, {OpsOrders.ChargeFuseS:0}s");
            return;
        }
        if (gameTime < m.ChargeAt) return;
        m.SabotageApplied = true;
        Unit hit = m.ChargedTarget;
        if (hit == null || hit.disabled) return; // something else got it first
        Unit team = m.TeamUnit;
        if (team == null) ops.TryGetSiteUnit(m.SiteId, out team);
        // On top of it: a unit's origin is at half its height, and a blast inside a building never reaches its walls.
        FiresOpsHandler.Active?.DetonateCharge(team, m.OwnerHq, hit.GlobalPosition() + Vector3.up * (hit.definition.height * 0.5f));
        OpsService.RevealToEnemies(m.OwnerHq, m.TeamUnit); // the blast tells them where to look: raid last, watch first
        ops.Logger?.LogInfo($"[Support.Sof] Side-{m.Side} sabotaged {hit.unitName} near {m.TargetName}");
    }

    private void PulseWatchContacts(SofMission m)
    {
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null) return;
        float r2 = m.RadiusM * m.RadiusM;
        int revealed = 0;

        for (int i = 0; i < all.Count && revealed < WatchPerPulse; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == m.OwnerHq) continue;
            if (u is Aircraft || u is Missile || u is PilotDismounted) continue;
            if (ops.SideOf(u.NetworkHQ) == m.Side) continue;
            if (m.Def.Mode == 1 && (!(u is GroundVehicle) || MathF.Abs(u.speed) < 1.5f)) continue;

            GlobalPosition gp = u.GlobalPosition();
            float dx = gp.x - m.TargetX;
            float dz = gp.z - m.TargetZ;
            if (dx * dx + dz * dz > r2) continue;

            TrackingInfo track = m.OwnerHq.GetTrackingData(u.persistentID);
            if (track != null && Time.timeSinceLevelLoad - track.lastSpottedTime < WatchTrackAgeS) continue;
            m.OwnerHq.RpcUpdateTrackingInfo(u.persistentID); // every player keeps their own copy of the track
            revealed++;
        }
    }

    /// <summary>What the pilot pointed at when they called, if it is still in the team's reach.</summary>
    private Unit MarkedUnit(SofMission m) =>
        ops.TryGetMarked(m.MarkedUnitId, m.Side, m.OwnerHq, m.TargetX, m.TargetZ, m.RadiusM, out Unit unit) ? unit : null;

    private Unit FindEnemyOpsSiteUnitNear(SofMission m)
    {
        if (ops == null) return null;
        IReadOnlyList<OpsSiteRecord> sites = ops.DomainSites;
        float r2 = m.RadiusM * m.RadiusM;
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
            if (u is Aircraft || u is Missile || u is PilotDismounted) continue;
            if (ops.SideOf(u.NetworkHQ) == m.Side) continue;

            GlobalPosition gp = u.GlobalPosition();
            float dx = gp.x - m.TargetX;
            float dz = gp.z - m.TargetZ;
            if (dx * dx + dz * dz > r2) continue;

            float score = u.definition != null ? u.definition.value : 1f;
            if (m.ActionId == WarOpsActionId.Lase && m.Def.Mode == 1 && u is GroundVehicle && MathF.Abs(u.speed) >= 1.5f)
                score += 1000f;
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

    /// <summary>Effects start when the team is on the ground and last its time on target.</summary>
    private static void ApplyEffects(SofMission m, float gameTime)
    {
        float until = gameTime + m.Def.DurationS;
        string stat = m.Def.EffectStat;
        if (m.ActionId == WarOpsActionId.WatchPost && WarState.TryGetZone(m.ZoneId, out WarZoneView zv) && zv.Owner != m.Side)
            stat = "recon";
        AddEffect(m, WarEffectTargetKind.Zone, m.ZoneId, stat, m.Def.EffectOp, m.Def.EffectFactor, until, m.Def.EffectTag);

        if (m.ActionId == WarOpsActionId.WatchPost)
            AddEffect(m, WarEffectTargetKind.Zone, m.ZoneId, "recon", WarEffectOp.Add, 1f, until, m.Def.EffectTag + "_recon");
        if (m.ActionId != WarOpsActionId.Sabotage || WarState.TryGetZone(m.ZoneId, out WarZoneView own) && own.Owner == m.Side) return;

        if (m.LinkId > 0)
        {
            AddEffect(m, WarEffectTargetKind.Link, m.LinkId, "supply", WarEffectOp.Multiply, m.Def.EffectFactor, until, m.Def.EffectTag);
            return;
        }
        IReadOnlyList<WarLinkView> links = WarState.Snapshot.Links;
        if (links == null) return;
        for (int i = 0; i < links.Count; i++)
            if (links[i].ZoneA == m.ZoneId || links[i].ZoneB == m.ZoneId)
                AddEffect(m, WarEffectTargetKind.Link, links[i].Id, "supply", WarEffectOp.Multiply, m.Def.EffectFactor, until, m.Def.EffectTag);
    }

    private static void AddEffect(SofMission m, WarEffectTargetKind kind, int targetId, string stat, WarEffectOp op, float factor, float until, string label) =>
        WarState.AddOrUpdateEffect(new WarEffectSpec
        {
            SourceId = m.SourceId,
            TargetKind = kind,
            TargetId = targetId,
            Stat = stat,
            Op = op,
            Factor = factor,
            UntilGameTime = until,
            Label = label,
        });

    private void NotifyHeliLaunch(SofMission m, bool isAi)
    {
        ops.BroadcastFeedback(m.Side, m.ZoneId, "SOF helicopter", null, isAi, HudTone.Caution); // the other sides get a hunt
    }

    /// <summary>Where the insertion heli was when the mission ended and who hit it (no hits = it crashed or stalled), for the log.</summary>
    private static string HeliLossDetail(SofMission m)
    {
        if (m.Stage != MissionStage.Inserting || m.Heli == null) return string.Empty;
        var hits = new System.Text.StringBuilder();
        GlobalPosition at = m.Heli.GlobalPosition();
        if (m.Heli.damageCredit != null)
            foreach (KeyValuePair<PersistentID, float> kv in m.Heli.damageCredit)
            {
                if (kv.Value < 1f) continue;
                if (hits.Length > 0) hits.Append(", ");
                if (UnitRegistry.TryGetUnit(kv.Key, out Unit u) && u != null)
                    hits.Append(u.unitName).Append(' ').Append(kv.Value.ToString("0")).Append(" from ").Append((FastMath.Distance(u.GlobalPosition(), at) / 1000f).ToString("0.0")).Append(" km");
                else
                    hits.Append("? ").Append(kv.Value.ToString("0"));
            }
        return $" [{FastMath.Distance(m.Heli.GlobalPosition(), m.Lz):0} m from LZ, radar alt {m.Heli.radarAlt:0} m, {m.Heli.speed:0} m/s, hits: {(hits.Length > 0 ? hits.ToString() : "none")}]";
    }

    private static void AbortMission(int index, string reason, float refundShare = 0f)
    {
        SofMission m = activeMissions[index];
        activeMissions.RemoveAt(index);
        if (staticOps != null) staticOps.Logger?.LogInfo($"[Support.Sof] Side-{m.Side} {m.ActionId} aborted ({m.Stage}): {reason ?? "camp destroyed"}{HeliLossDetail(m)}");
        RevealKiller(m);
        UnlaseTarget(m);
        WarState.RemoveEffectsBySource(m.SourceId);
        SendHome(m, WarState.GameTime);
        if (m.TeamUnit != null && !m.TeamUnit.disabled) OpsService.DespawnServerUnit(m.TeamUnit);
        m.TeamUnit = null;

        if (staticOps != null && staticOps.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _))
        {
            if (rec.HasActiveAction && rec.ActiveAction == m.ActionId)
            {
                rec.HasActiveAction = false;
                rec.ActiveActionLabel = string.Empty;
                rec.ActiveUntilGameTime = 0f;
                rec.Stage = 0;
            }
            RestCamp(m);
            float refunded = staticOps.RefundSiteOp(rec, refundShare);
            if (refunded > 0f && !string.IsNullOrEmpty(reason)) reason += $" · {OpsEconomy.FormatOp(refunded)} refunded";
            staticOps.MarkDirtyAndSync();
        }

        if (!string.IsNullOrEmpty(reason) && staticOps != null)
        {
            staticOps.NotifySiteOwner(m.SiteId, m.Side, HudTone.Warning, reason);
        }
    }

    /// <summary>A lost heli or team is replaced before the camp sends another.</summary>
    private static void RestCamp(SofMission m)
    {
        if (staticOps.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _))
            rec.CooldownUntilGameTime = MathF.Max(rec.CooldownUntilGameTime,
                WarState.GameTime + (staticOps.SitePlayer(m.SiteId) != null ? LossRecoveryS : AiLossRecoveryS));
    }

    /// <summary>Time on target is over: the effects lapse on their own, and the team stays hidden for the next call.</summary>
    private void CompleteMission(int index)
    {
        SofMission m = activeMissions[index];
        activeMissions.RemoveAt(index);
        UnlaseTarget(m);
        if (ops.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _)) rec.Stage = 0;
        if (m.TeamUnit == null || m.TeamUnit.disabled) return;
        m.UntilGameTime = WarState.GameTime + OpsOrders.TeamHoldS;
        holding.Add(m);
        ops.MarkDirtyAndSync();
        ops.NotifySiteOwner(m.SiteId, m.Side, HudTone.Info, $"SOF team done near {m.TargetName}, staying hidden for the next call");
    }

    private static void ShowLased(SofMission m, uint unitId)
    {
        if (staticOps == null || !staticOps.TryGetSite(m.SiteId, out OpsSiteRecord rec, out _) || rec.TargetUnit == unitId) return;
        rec.TargetUnit = unitId;
        staticOps.MarkDirtyAndSync();
    }

    private static void UnlaseTarget(SofMission m)
    {
        // Reference check, not Unity's: a destroyed target must still leave the HQ's lase list, or every laser
        // seeker that faction fires afterwards throws on it (FactionHQ.TryGetLasedTargetInView).
        if (!ReferenceEquals(m.LasedTarget, null) && m.OwnerHq != null && m.OwnerHq.IsTargetLased(m.LasedTarget))
            m.OwnerHq.UpdateLasedState(m.LasedTarget, false);
        if (!ReferenceEquals(m.LasedTarget, null)) ShowLased(m, 0);
        m.LasedTarget = null;
    }

    /// <summary>The enemy air defence this side knows about: ships, SAM and AAA vehicles on its tracking list, and
    /// anything that has already shot an insertion heli down, at the range it did so from.</summary>
    private static void CollectThreats(FactionHQ ownerHq, byte side)
    {
        threats.Clear();
        List<Unit> all = UnitRegistry.allUnits;
        if (all == null || ownerHq == null || staticOps == null) return;
        for (int i = 0; i < all.Count; i++)
        {
            Unit u = all[i];
            if (u == null || u.disabled || u.NetworkHQ == null || staticOps.SideOf(u.NetworkHQ) == side) continue;
            float r = u is Ship ? ShipThreatM
                : u.definition is VehicleDefinition vd ? vd.vehicleType switch
                {
                    VehicleType.R_SAM => RadarSamThreatM,
                    VehicleType.IR_SAM or VehicleType.AAA => ShortThreatM,
                    _ => 0f,
                }
                : 0f;
            if (provenReachM.TryGetValue(u.persistentID, out float proven)) r = MathF.Max(r, proven);
            if (r <= 0f || ownerHq.GetTrackingData(u.persistentID) == null) continue;
            GlobalPosition p = u.GlobalPosition();
            threats.Add((p.x, p.z, r));
        }
    }

    /// <summary>The crew's last call: whatever hit the heli goes on this side's tracking list, and a ground or sea
    /// shooter's range is remembered, so the next insertion is planned around it.</summary>
    private static void RevealKiller(SofMission m)
    {
        if (m.Stage != MissionStage.Inserting || m.Heli == null || !m.Heli.disabled || m.Heli.damageCredit == null || m.OwnerHq == null) return;
        GlobalPosition at = m.Heli.GlobalPosition();
        foreach (KeyValuePair<PersistentID, float> kv in m.Heli.damageCredit)
        {
            if (kv.Value < 1f || !UnitRegistry.TryGetUnit(kv.Key, out Unit shooter) || shooter == null || shooter.disabled) continue;
            m.OwnerHq.RpcUpdateTrackingInfo(shooter.persistentID);
            if (shooter is Aircraft) continue; // a jet moves on: where it fired from says nothing about the next route
            float reach = FastMath.Distance(shooter.GlobalPosition(), at) + ProvenReachMarginM;
            provenReachM[kv.Key] = provenReachM.TryGetValue(kv.Key, out float known) ? MathF.Max(known, reach) : reach;
        }
    }

    /// <summary>Sets down short of the objective on the approach side, outside its defended core, on open dry ground.</summary>
    private static GlobalPosition PickLz(GlobalPosition camp, float tx, float tz, float targetRadiusM)
    {
        float dx = camp.x - tx, dz = camp.z - tz, d = MathF.Sqrt(dx * dx + dz * dz);
        float ux = d > 1f ? dx / d : 0f, uz = d > 1f ? dz / d : 1f;
        float standoff = MathF.Min(MathF.Max(LzStandoffM, targetRadiusM * 0.6f), d * 0.6f);
        // Outside known air defence with a way in first, then anywhere (the call is then refused); clear level
        // ground (a heli settling into roofs or a slope crashes) before merely dry ground. Outside the defences
        // the LZ steps back toward the camp ring by ring: the team watches from further out rather than land
        // under a SAM (effects act on the zone).
        for (int pass = 0; pass < 4; pass++)
        for (int ring = 0; ring < (pass < 2 ? LzRings : 1); ring++)
        {
            float r = standoff + ring * LzStepBackM;
            if (ring > 0 && r > d - LzStepBackM) break;
            for (int i = 0; i < 9; i++)
            {
                // 0, -20, +20, -40, +40 ... degrees around the approach line.
                float a = ((i + 1) / 2) * 0.35f * ((i & 1) == 0 ? 1f : -1f);
                float ca = MathF.Cos(a), sa = MathF.Sin(a);
                float px = tx + (ux * ca - uz * sa) * r, pz = tz + (ux * sa + uz * ca) * r;
                var spot = new GlobalPosition(px, 0f, pz);
                if (pass < 2 && (!OpsRoute.LegClear(px, pz, px, pz, threats) ||
                    !OpsRoute.TryRoute(camp.x, camp.z, px, pz, threats, out _, out _, out _))) continue;
                if (PathfindingAgent.RaycastTerrain(spot, out RaycastHit probe) &&
                    ((pass & 1) == 0 ? OpsPlacement.OpenGround(probe.point, LzHalfM, out Vector3 ground) : GroundPlacement.DryGround(probe.point, out ground)))
                    return ground.ToGlobalPosition();
            }
        }
        return PathfindingAgent.RaycastTerrain(new GlobalPosition(tx, 0f, tz), out RaycastHit hit)
            ? hit.point.ToGlobalPosition() : new GlobalPosition(tx, 0f, tz);
    }

    private static Loadout FirstLoadout(AircraftDefinition def)
    {
        StandardLoadout[] std = def.aircraftParameters != null ? def.aircraftParameters.StandardLoadouts : null;
        if (std == null) return null;
        for (int i = 0; i < std.Length; i++)
            if (std[i] != null && !std[i].disabled && std[i].loadout != null) return std[i].loadout;
        return null;
    }

    private void EnsureDefs()
    {
        Encyclopedia enc = Encyclopedia.i;
        if (enc == null || ReferenceEquals(enc, cachedEncyclopedia)) return;
        cachedEncyclopedia = enc;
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

/// <summary>
/// Flies an OPS transport heli with the game's own autopilot: cruise to the goal, then settle onto it.
/// Replaces the stock combat brain so the heli never wanders off to fight or to an airbase.
/// </summary>
internal sealed class SofHeliPilotState : PilotBaseState
{
    private const float SettleRadiusM = 300f, ApproachFloorM = 35f;
    private float hoverHeight = 20f;
    private float dispenserPickedAt = -10f;
    private bool flareThreat;

    internal GlobalPosition Goal { get; private set; }

    internal SofHeliPilotState(Pilot pilot)
    {
        Initialize(pilot);
        this.pilot = pilot;
    }

    internal void SetGoal(GlobalPosition goal, string label)
    {
        Goal = goal;
        stateDisplayName = label;
    }

    /// <summary>Re-asserts this state; spawn-time pilot setup can switch it back to the stock AI.</summary>
    internal void Keep(Aircraft heli)
    {
        // A takeover puts a player on the aircraft; it takes no unit control lease.
        if (heli == null || heli.Player != null) return;
        Pilot p = heli.pilots != null && heli.pilots.Length > 0 ? heli.pilots[0] : null;
        if (p != null && !ReferenceEquals(p.currentState, this)) p.SwitchState(this);
    }

    public override void EnterState(Pilot p)
    {
        pilot = p;
        aircraft = p != null ? p.aircraft : null;
        if (aircraft == null) return;
        controlInputs = aircraft.GetInputs();
        aircraft.SetFlightAssistToDefault();
        aircraft.SetGear(false);
    }

    public override void UpdateState(Pilot p) { }

    public override void LeaveState() { }

    // Mirrors AIHeloTransportState.FixedUpdateState, minus its airdrop and ship cases.
    public override void FixedUpdateState(Pilot p)
    {
        if (aircraft == null || aircraft.autopilot == null) return;
        Countermeasures();
        Vector3 to = Goal - aircraft.GlobalPosition();
        to.y = 0f;
        float dist = to.magnitude;
        float alt = aircraft.GetAircraftParameters().minimumRadarAlt;
        // The stock approach drops to 0.3x for an airbase; over open country that flies into trees short of the LZ.
        if (dist < 1500f) alt = Mathf.Max(alt * 0.3f, ApproachFloorM);
        bool gear = dist < 1000f;
        if (aircraft.gearDeployed != gear) aircraft.SetGear(gear);
        aircraft.SetFlightAssist(enabled: true);

        if (dist >= SettleRadiusM)
        {
            // Leaving the LZ: the hover filter would fight the cruise autopilot.
            if (aircraft.IsAutoHoverEnabled()) aircraft.GetControlsFilter().SetAutoHover(enabled: false);
            hoverHeight = 20f;
            aircraft.autopilot.AutoAim(Goal, alt, Vector3.zero, Vector3.zero, followTerrain: dist > 200f);
            return;
        }

        if (!aircraft.IsAutoHoverEnabled())
        {
            aircraft.GetControlsFilter().SetAutoHover(enabled: true);
            aircraft.SetFlightAssist(enabled: false);
        }
        hoverHeight = dist > 20f ? 20f : hoverHeight - 2f * Time.fixedDeltaTime;
        aircraft.autopilot.Hover(Goal, hoverHeight, dist > 50f ? Goal - aircraft.GlobalPosition() : aircraft.cockpit.xform.forward);
        if (aircraft.radarAlt < 2f)
        {
            controlInputs.brake = 1f;
            controlInputs.throttle = 0f;
            controlInputs.pitch = 0f;
            controlInputs.yaw = 0f;
            controlInputs.roll = 0f;
        }
    }

    // As AIHeloTransportState: flare while an IR missile is inbound. ChooseCountermeasure also stops the
    // dispenser, so the station is re-picked every 2 s, not every tick.
    private void Countermeasures()
    {
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        CountermeasureManager cm = aircraft.countermeasureManager;
        if (warning == null || cm == null) return;
        if (warning.knownMissiles.Count == 0)
        {
            if (aircraft.countermeasureTrigger) aircraft.Countermeasures(active: false, cm.activeIndex);
            return;
        }
        if (Time.timeSinceLevelLoad - dispenserPickedAt > 2f)
        {
            dispenserPickedAt = Time.timeSinceLevelLoad;
            flareThreat = cm.ChooseCountermeasure(warning.knownMissiles[0]) == "IR";
        }
        if (flareThreat && !aircraft.countermeasureTrigger) aircraft.Countermeasures(active: true, cm.activeIndex);
    }
}
