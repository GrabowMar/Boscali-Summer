using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal struct RemoraView
{
    public uint Drone, Launcher;
    public byte Fired;
    public RemoraPhase Phase;
    public byte Flares;
    public byte Jams;
    public byte Shots;
    public bool BayOpen;
}

internal static class RemoraBoard
{
    public static readonly Dictionary<uint, RemoraView> Views = new Dictionary<uint, RemoraView>();
    public static Action<RemoraView> Changed;

    public static bool IsManta(Missile drone) => drone != null && drone.definition != null && drone.definition.jsonKey == VanguardKeys.Manta;

    public static bool IsManta(uint drone) => UnitRegistry.TryGetUnit(new PersistentID { Id = drone }, out Unit unit) && unit is Missile m && IsManta(m);

    public static int Left(RemoraView view) => IsManta(view.Drone) ? MantaRules.Left(view.Fired) : RemoraArcher.Left(view.Fired);

    public static int Capacity(uint drone) => IsManta(drone) ? MantaRules.Rounds : RemoraArcher.Rounds;

    public static void Set(RemoraView view)
    {
        Views[view.Drone] = view;
        Changed?.Invoke(view);
    }
}

/// <summary>
/// The part of the Vanguard missile brain that flies Remora and Manta drones on autopilot: formation, orders, target
/// choice, missiles, cannon, ramming, flares and jamming.
/// </summary>
internal sealed partial class VanguardFlight
{
    private const string ArcherRoundKey = "AAM2";
    private const float TargetedWeaponsSeconds = 35f;
    private const float TargetedRamSeconds = 20f;
    private const float DispersedTerrainClearance = 200f;
    private static MissileDefinition archerRound;

    private struct DroneTarget
    {
        public Unit Unit;
        public byte Cue;
        public float Range;
        public bool Designated;
    }

    private readonly bool manta;
    private int archerFired;
    private float archerLastShot = -99f;
    private RemoraPhase archerPhase;
    private bool archerPublished;
    private Unit volleyTarget;
    private int volleyCue = -1, pickCue = -1;
    private bool ramHoming;
    private int flareBursts = RemoraArcher.FlareBursts;
    private float lastFlarePop = -99f;
    private int jamBursts = RemoraArcher.JamBursts;
    private float lastJam = -99f;
    private readonly List<DroneTarget> droneScan = new List<DroneTarget>();
    private readonly List<Unit> droneGrid = new List<Unit>();
    private readonly List<Missile> droneRounds = new List<Missile>();
    private readonly List<Unit> droneAimed = new List<Unit>();
    private readonly List<float> droneShotAt = new List<float>();
    private float nextDroneScan, nextSense;
    private DroneTacticalOrder? tacticalOrder;
    private int tacticalSequence;
    private float tacticalStartedAt, targetedRamAt;
    private Unit dispersedTarget;

    private Gun gun;
    private bool gunLooked;
    private BulletSim gunBullets;
    private Transform gunAim;
    private int gunAmmo = RemoraArcher.GunRounds, gunShots;
    private float lastGunShot = -99f, lastShotPublish = -99f;

    private float mantaBayOpenUntil;
    private float mantaBayRcsDelta;
    private bool mantaBayOpen;

    public int Slot => slot;
    internal bool HasAirWeapons => role == VanguardRole.Drone && !manta && (RemoraArcher.Left(archerFired) > 0 || GunUsable);

    private void PlanDrone(GlobalPosition pos)
    {
        UpdateMantaBayWindow();
        if (launcher == null || launcher.disabled)
        {
            EscortDrone();
            PlanDecoy(pos);
            return;
        }
        DroneTacticalOrder? order = DroneOrders.Tactical(missile, out Unit objective, out int sequence);
        if (order != tacticalOrder || (order.HasValue && sequence != tacticalSequence))
        {
            tacticalOrder = order;
            tacticalSequence = sequence;
            tacticalStartedAt = Time.timeSinceLevelLoad;
            targetedRamAt = -1f;
            dispersedTarget = null;
            nextDroneScan = 0f;
            EscortDrone();
        }
        if (Recover(pos)) return;
        bool engaged = order switch
        {
            DroneTacticalOrder.TargetedAssault => manta ? MantaTargetedAssault(pos, objective) : TargetedAssault(pos, objective),
            DroneTacticalOrder.DispersedAssault => manta ? MantaDispersedAssault(pos) : DispersedAssault(pos),
            DroneTacticalOrder.Follow => FollowDrone(),
            DroneTacticalOrder.Ramming when !manta => RammingAssault(pos, objective),
            DroneTacticalOrder.GroundStrike => GroundStrike(pos, objective),
            DroneTacticalOrder.Cover => CoverDrone(pos),
            DroneTacticalOrder.RadarDecoy => RadarDecoyDrone(pos),
            null => DroneEngage(pos),
            _ => false,
        };
        if (engaged) return;
        if (!(launcher is Aircraft))
        {
            GlobalPosition centre = launcher.GlobalPosition(), watch = pos + RemoraArcher.Watch(pos - centre, missile.transform.forward);
            watch.y = Mathf.Max(centre.y + RemoraArcher.WatchHeight + 60f * slot, pos.y - missile.radarAlt + DispersedTerrainClearance);
            missile.SetThrottle(Mathf.Clamp(0.55f + (RemoraArcher.WatchSpeed - missile.speed) / 100f, 0f, RemoraArcher.Boost));
            missile.SetAimpoint(watch, Vector3.zero);
            return;
        }
        Transform lt = launcher.transform;
        GlobalPosition slotPos = launcher.GlobalPosition() +
            FormationSlot.World(Vector3.zero, lt.forward, lt.right, lt.up, slot, manta, launcher.definition != null ? launcher.definition.width : 0f);
        FlyDroneStation(pos, slotPos, lt.forward);
    }

    private bool TargetedAssault(GlobalPosition pos, Unit objective)
    {
        if (!TryAirContact(objective, launcher.GlobalPosition(), out _)) return FinishTacticalAssault();
        float now = Time.timeSinceLevelLoad;
        int left = RemoraArcher.Left(archerFired);
        bool gunReady = GunUsable;
        bool weaponsFailed = now - tacticalStartedAt >= TargetedWeaponsSeconds || (left == 0 && !gunReady);
        if (targetedRamAt < 0f && weaponsFailed && SinceRound(objective, now) >= RemoraArcher.LookSeconds)
            targetedRamAt = now;
        if (targetedRamAt >= 0f && now - targetedRamAt >= TargetedRamSeconds) return FinishTacticalAssault();

        RemoraPhase phase = targetedRamAt >= 0f ? RemoraPhase.Ram : RemoraPhase.Engage;
        return EngageDrone(pos, objective, phase, left, gunReady);
    }

    private bool DispersedAssault(GlobalPosition pos)
    {
        int left = RemoraArcher.Left(archerFired);
        bool gunReady = GunUsable;
        if (left == 0 && !gunReady) return FinishTacticalAssault();

        GlobalPosition home = launcher.GlobalPosition();
        float now = Time.timeSinceLevelLoad;
        if (now >= nextDroneScan)
        {
            nextDroneScan = now + RemoraArcher.ScanInterval;
            if (!TryAirContact(dispersedTarget, home, out _)) dispersedTarget = FindDispersedTarget(pos, home);
        }
        if (TryAirContact(dispersedTarget, home, out _))
            return EngageDrone(pos, dispersedTarget, RemoraPhase.Engage, left, gunReady);

        EscortDrone();
        FlyDispersedPatrol(pos, home);
        return true;
    }

    private bool FollowDrone()
    {
        EscortDrone();
        return false;
    }

    private bool RammingAssault(GlobalPosition pos, Unit objective)
    {
        GlobalPosition home = launcher.GlobalPosition();
        Unit quarry = TryRamContact(objective, home, out _) ? objective : null;
        if (quarry == null)
        {
            float now = Time.timeSinceLevelLoad;
            if (now >= nextDroneScan)
            {
                nextDroneScan = now + RemoraArcher.ScanInterval;
                if (!TryRamContact(dispersedTarget, home, out _))
                {
                    dispersedTarget = FindDispersedTarget(pos, home);
                    if (dispersedTarget == null) dispersedTarget = FindNearestAirTarget(pos, home);
                }
            }
            if (TryRamContact(dispersedTarget, home, out _)) quarry = dispersedTarget;
        }
        if (quarry != null)
            return EngageDrone(pos, quarry, RemoraPhase.Ram, 0, gunReady: false);

        EscortDrone();
        FlyDispersedPatrol(pos, home);
        return true;
    }

    private bool MantaTargetedAssault(GlobalPosition pos, Unit objective)
    {
        int left = MantaRules.Left(archerFired);
        if (left <= 0 || !TryGroundContact(objective, launcher.GlobalPosition(), out _)) return FinishTacticalAssault();
        return EngageDrone(pos, objective, RemoraPhase.Engage, left, gunReady: false);
    }

    private bool MantaDispersedAssault(GlobalPosition pos)
    {
        int left = MantaRules.Left(archerFired);
        if (left <= 0) return FinishTacticalAssault();

        GlobalPosition home = launcher.GlobalPosition();
        float now = Time.timeSinceLevelLoad;
        if (now >= nextDroneScan)
        {
            nextDroneScan = now + MantaRules.ScanInterval;
            if (!TryGroundContact(dispersedTarget, home, out _)) dispersedTarget = FindDispersedGroundTarget(pos, home);
        }
        if (TryGroundContact(dispersedTarget, home, out _))
            return EngageDrone(pos, dispersedTarget, RemoraPhase.Engage, left, gunReady: false);

        EscortDrone();
        FlyDispersedPatrol(pos, home);
        return true;
    }

    private void FlyDispersedPatrol(GlobalPosition pos, GlobalPosition home)
    {
        Transform lead = launcher.transform;
        Vector3 forward = Vector3.ProjectOnPlane(lead.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.Cross(lead.right, Vector3.up);
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        int rank = slot / 2;
        float side = slot % 2 == 0 ? 1f : -1f;
        float ahead = 2500f + 1500f * (rank % 3);
        float lateral = side * Mathf.Min(3000f + 1200f * rank, 9000f);
        GlobalPosition patrol = home + forward * ahead + right * lateral;
        patrol.y = Mathf.Max(patrol.y, pos.y - missile.radarAlt + DispersedTerrainClearance);
        FlyDroneStation(pos, patrol, forward);
    }

    private Unit FindNearestAirTarget(GlobalPosition pos, GlobalPosition home)
    {
        BattlefieldGrid.GetUnitsInRangeNonAlloc(home, RemoraArcher.LockerRange, droneGrid);
        Unit best = null;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < droneGrid.Count; i++)
        {
            Unit candidate = droneGrid[i];
            if (!TryAirContact(candidate, home, out GlobalPosition known)) continue;
            float distance = (known - pos).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            best = candidate;
        }
        return best;
    }

    private Unit FindDispersedGroundTarget(GlobalPosition pos, GlobalPosition home)
    {
        BattlefieldGrid.GetUnitsInRangeNonAlloc(home, MantaRules.AiLeash, droneGrid);
        Unit best = null;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < droneGrid.Count; i++)
        {
            Unit candidate = droneGrid[i];
            if (!TryGroundContact(candidate, home, out GlobalPosition known) || DroneOrders.Claimed(candidate, missile, droneRounds)) continue;
            float distance = (known - pos).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            best = candidate;
        }
        return best;
    }

    private bool TryGroundContact(Unit candidate, GlobalPosition home, out GlobalPosition known)
    {
        known = default;
        FactionHQ faction = missile.NetworkHQ;
        return faction != null && IsGroundTarget(candidate) && Hostile(candidate, faction) &&
            faction.TryGetKnownPosition(candidate, out known) && FastMath.InRange(known, home, MantaRules.AiLeash);
    }

    private bool TryRamContact(Unit candidate, GlobalPosition home, out GlobalPosition known)
    {
        if (TryAirContact(candidate, home, out known)) return true;
        FactionHQ faction = missile.NetworkHQ;
        return faction != null && IsGroundTarget(candidate) && Hostile(candidate, faction) &&
            faction.TryGetKnownPosition(candidate, out known) && FastMath.InRange(known, home, RemoraArcher.LockerRange);
    }

    private void FlyDroneStation(GlobalPosition pos, GlobalPosition station, Vector3 forward)
    {
        Vector3 leadVel = launcher.rb != null ? launcher.rb.linearVelocity : launcher.transform.forward * 200f;
        float along = Vector3.Dot(station - pos, forward);
        missile.SetThrottle(Mathf.Clamp(0.55f + along / 300f, 0f, RemoraArcher.Boost));
        missile.SetAimpoint(station + leadVel * 1.5f, leadVel);
    }

    private Unit FindDispersedTarget(GlobalPosition pos, GlobalPosition home)
    {
        BattlefieldGrid.GetUnitsInRangeNonAlloc(pos, RemoraArcher.AreaRange, droneGrid);
        Unit best = null;
        float nearest = RemoraArcher.AreaRange * RemoraArcher.AreaRange;
        for (int i = 0; i < droneGrid.Count; i++)
        {
            Unit candidate = droneGrid[i];
            if (!TryAirContact(candidate, home, out GlobalPosition known) || DroneOrders.Claimed(candidate, missile, droneRounds)) continue;
            float distance = (known - pos).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            best = candidate;
        }
        return best;
    }

    private bool TryAirContact(Unit candidate, GlobalPosition home, out GlobalPosition known)
    {
        known = default;
        FactionHQ faction = missile.NetworkHQ;
        return faction != null && candidate is Aircraft aircraft && Hostile(candidate, faction) && aircraft.radarAlt >= 5f &&
            faction.TryGetKnownPosition(candidate, out known) && FastMath.InRange(known, home, RemoraArcher.LockerRange);
    }

    private bool FinishTacticalAssault()
    {
        DroneOrders.CompleteTactical(missile);
        EscortDrone();
        return false;
    }

    private bool TacticalPlanIsCurrent()
    {
        if (tacticalOrder.HasValue && (launcher == null || launcher.disabled)) return false;
        DroneTacticalOrder? order = DroneOrders.Tactical(missile, out _, out int sequence);
        return order == tacticalOrder && (!order.HasValue || sequence == tacticalSequence);
    }

    private bool recovering;
    private bool Recover(GlobalPosition pos)
    {
        recovering = missile.speed < (recovering ? RemoraArcher.RecoveredSpeed : RemoraArcher.RecoverSpeed);
        if (!recovering) return false;
        Vector3 track = Vector3.ProjectOnPlane(missile.rb.linearVelocity.sqrMagnitude > 1f ? missile.rb.linearVelocity : missile.transform.forward, Vector3.up).normalized;
        missile.SetThrottle(RemoraArcher.Boost);
        missile.SetAimpoint(pos + track * 2000f + Vector3.down * (missile.radarAlt > 400f ? 300f : missile.radarAlt < RemoraArcher.ClimbOutHeight ? -2000f * RemoraArcher.ClimbOut : 0f), Vector3.zero);
        return true;
    }

    private bool DroneEngage(GlobalPosition pos)
    {
        if (launcher == null || launcher.disabled) return false;
        float now = Time.timeSinceLevelLoad;
        if (now >= nextDroneScan)
        {
            nextDroneScan = now + (manta ? MantaRules.ScanInterval : RemoraArcher.ScanInterval);
            if (manta) ScanGround(pos); else ScanAir(pos);
        }
        int left = manta ? MantaRules.Left(archerFired) : RemoraArcher.Left(archerFired);
        bool ram = !manta && DroneOrders.RamMode(launcher);
        bool found = PickDrone(pos, left, ram, out DroneTarget pick, out int cue);
        bool gunReady = found && GunUsable && pick.Unit is Aircraft;
        RemoraPhase phase = manta
            ? MantaRules.Decide(found, left, found && pick.Designated)
            : RemoraArcher.Decide(found, left, found && pick.Designated, found && pick.Unit == volleyTarget && cue == volleyCue, ram, gunReady);
        if (phase == RemoraPhase.Escort)
        {
            EscortDrone();
            return false;
        }
        return EngageDrone(pos, pick.Unit, phase, left, gunReady, pick.Designated ? cue : -1);
    }

    private bool EngageDrone(GlobalPosition pos, Unit objective, RemoraPhase phase, int left, bool gunReady, int cue = -1)
    {
        if (archerPhase == RemoraPhase.Ram && (phase != RemoraPhase.Ram || target != objective))
        {
            missile.SetTarget(null);
            ramHoming = false;
        }
        target = objective;
        pickCue = cue;
        if (phase != archerPhase || !archerPublished) EnterPhase(phase, objective);
        DroneOrders.Claim(missile, objective);
        if (phase == RemoraPhase.Ram) missile.SetTarget(target);
        GlobalPosition aim = TargetPosition(out Vector3 vel);
        missile.SetThrottle(RemoraArcher.Boost);

        if (phase == RemoraPhase.Engage && gunReady && FastMath.InRange(aim, pos, RemoraArcher.GunRange * 1.3f)) aim = GunLead(aim, vel, pos);
        if (!ramHoming) missile.SetAimpoint(aim, vel);
        if (phase == RemoraPhase.Engage && left > 0) TryDroneShot(target, aim - pos);
        return true;
    }

    private void EscortDrone()
    {
        if (archerPhase == RemoraPhase.Ram) missile.SetTarget(null);
        if (archerPhase != RemoraPhase.Escort || target != null) DroneOrders.Claim(missile, null);
        target = null;
        pickCue = -1;
        ramHoming = false;
        if (archerPhase != RemoraPhase.Escort || !archerPublished) EnterPhase(RemoraPhase.Escort, null);
    }

    private void ScanAir(GlobalPosition pos)
    {
        droneScan.Clear();
        FactionHQ mine = missile.NetworkHQ;
        GlobalPosition home = launcher.GlobalPosition();
        ThreatScan.Inbound(launcher, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            if (threat.NetworkHQ == mine) continue;
            float range = FastMath.Distance(threat.GlobalPosition(), pos);
            if (range <= RemoraArcher.DefendRange) droneScan.Add(new DroneTarget { Unit = threat, Cue = (byte)AirCue.Missile, Range = range });
        }
        BattlefieldGrid.GetUnitsInRangeNonAlloc(home, RemoraArcher.LockerRange, droneGrid);
        for (int i = 0; i < droneGrid.Count; i++)
        {
            if (!(droneGrid[i] is Aircraft foe) || !Hostile(foe, mine)) continue;
            List<Unit> picks = foe.weaponManager != null ? foe.weaponManager.GetTargetList() : null;
            bool locks = picks != null && picks.Count > 0 && picks[0] == launcher;
            if (!locks && FastMath.Distance(foe.GlobalPosition(), home) > RemoraArcher.GuardRange) continue;
            droneScan.Add(new DroneTarget { Unit = foe, Cue = (byte)(locks ? AirCue.Locker : AirCue.Nearest), Range = FastMath.Distance(foe.GlobalPosition(), pos) });
        }
    }

    private static bool Hostile(Unit unit, FactionHQ mine) => unit != null && !unit.disabled && unit.NetworkHQ != null && unit.NetworkHQ != mine;

    private bool PickDrone(GlobalPosition pos, int left, bool ram, out DroneTarget best, out int cue)
    {
        best = default;
        bool found = false;
        Unit cued = DroneOrders.StrikeTarget(launcher, out cue);
        bool air = cued is Aircraft || cued is Missile;
        if (cued != null && (manta == air || !Hostile(cued, missile.NetworkHQ))) cued = null;

        if (cued != null && cue == 0 && FastMath.Distance(launcher.GlobalPosition(), cued.GlobalPosition()) > (manta ? MantaRules.AiLeash : RemoraArcher.AiLeash)) cued = null;
        byte designated = manta ? (byte)GroundCue.Designated : (byte)AirCue.Designated;
        float now = Time.timeSinceLevelLoad;
        for (int pass = 0; pass < 2 && !found; pass++)
            for (int i = -1; i < droneScan.Count; i++)
            {
                DroneTarget c;
                if (i < 0)
                {
                    if (cued == null) continue;
                    c = new DroneTarget { Unit = cued, Cue = designated, Range = FastMath.Distance(cued.GlobalPosition(), pos), Designated = true };
                }
                else c = droneScan[i];
                if (c.Unit == null || c.Unit.disabled || (!ram && left <= 0 && !c.Designated && !(GunUsable && c.Unit is Aircraft))) continue;
                bool claimed = !c.Designated && DroneOrders.Claimed(c.Unit, missile, droneRounds);
                if (claimed && c.Unit is Missile) continue;
                if (pass == 0 && (claimed || (!ram && SinceRound(c.Unit, now) < float.MaxValue))) continue;
                if (!found || c.Cue < best.Cue || (c.Cue == best.Cue && c.Range < best.Range)) { best = c; found = true; }
            }
        return found;
    }

    private float SinceRound(Unit unit, float now)
    {
        float since = float.MaxValue;
        for (int i = droneRounds.Count - 1; i >= 0; i--)
        {
            if (droneRounds[i] == null || droneRounds[i].disabled)
            {
                droneRounds.RemoveAt(i);
                droneAimed.RemoveAt(i);
                droneShotAt.RemoveAt(i);
            }
            else if (droneAimed[i] == unit) since = Mathf.Min(since, now - droneShotAt[i]);
        }
        return since;
    }

    private void EnterPhase(RemoraPhase phase, Unit cued)
    {
        if (phase == RemoraPhase.Ram)
        {
            if (!tacticalOrder.HasValue || tacticalOrder == DroneTacticalOrder.Ramming) missile.Arm();
            Plugin.Logger?.LogInfo("[Vanguard] " + (manta ? "MANTA" : "REMORA") + " ram on " + (cued != null ? cued.unitName : "?"));
        }
        archerPhase = phase;
        PublishArcher();
    }

    private void TryDroneShot(Unit target, Vector3 toTarget, bool manual = false)
    {
        int rounds = manta ? MantaRules.Rounds : RemoraArcher.Rounds;
        int left = DroneRounds.Left(archerFired, rounds);
        bool tracked = missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(target, out _);
        float now = Time.timeSinceLevelLoad;
        float range = toTarget.magnitude, offNose = Vector3.Angle(missile.transform.forward, toTarget);

        int round = manta
            ? MantaRules.PickRound(archerFired, target is Building || target is Ship)
            : DroneRounds.Next(archerFired, rounds);
        float maxRange = manta ? MantaRules.RangeForRound(round) : RemoraArcher.FireRange;
        bool canFire = manta
            ? MantaRules.CanFire(range, offNose, now - archerLastShot, left, tracked, maxRange)
            : RemoraArcher.CanFire(range, offNose, now - archerLastShot, left, tracked, target is Missile ? RemoraArcher.DefenceCone : RemoraArcher.FireCone);
        if (!canFire || (!manual && (launcher == null || launcher.disabled))) return;
        float since = SinceRound(target, now);

        if (!(target is Missile) && DroneRounds.HoldForResult(since < float.MaxValue, since, manta ? MantaRules.LookSeconds : RemoraArcher.LookSeconds)) return;
        MissileDefinition def = manta ? StrikeRoundFor(round) : ArcherRound();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (round < 0 || def == null || spawner == null) return;
        int pylon = manta ? (MantaRules.IsGlideRound(round) ? 0 : 1) : DroneRounds.PylonOf(round);
        float scale = manta ? MantaRules.Scale : 1f;
        Transform t = missile.transform;
        // The belly inventory uses the model centre, independent of the hidden wing meshes.
        bool internalSlot = !manta && RemoraArcher.IsInternal(round);
        Transform rail = internalSlot ? t : RemoraVisuals.Pylon(missile, pylon);
        Vector3 from = (rail != null ? rail.position : t.position + (pylon == 0 ? -1.0f : 1.0f) * t.right) - t.up * (manta ? 0.8f : 0.5f * scale);

        Quaternion launchRot = toTarget.sqrMagnitude > 1f
            ? Quaternion.RotateTowards(t.rotation, Quaternion.LookRotation(toTarget, t.up), RemoraArcher.LaunchTurn)
            : t.rotation;

        if (manta) OpenMantaBay(now);
        Missile shot = spawner.SpawnMissile(def, from, launchRot, missile.rb.linearVelocity, target, missile);
        if (shot == null) return;
        archerFired |= 1 << round;
        archerLastShot = now;
        volleyTarget = target;
        volleyCue = pickCue;
        Plugin.Logger?.LogInfo("[Vanguard] " + (manta ? "MANTA " + def.jsonKey : "REMORA ARCHER") + " round " + (round + 1) + " (" + (pylon == 0 ? "L" : "R") +
            ") at " + target.unitName + " " + (range / 1000f).ToString("F1") + " km");
        droneRounds.Add(shot);
        droneAimed.Add(target);
        droneShotAt.Add(now);
        DroneOrders.Claim(shot, target);
        PublishArcher();
    }

    private bool GunUsable
    {
        get
        {
            if (manta) return false;
            if (!gunLooked)
            {
                gunLooked = true;
                gun = missile.GetComponentInChildren<Gun>(true);
                if (gun != null)
                {
                    gun.AttachToUnit(missile);
                    gun.ForceServerAuthority = true;
                    gunAim = new GameObject("RemoraGunAim").transform;
                    gunAim.SetParent(missile.transform, false);
                }
            }
            return gun != null && gunAmmo > 0;
        }
    }

    private GlobalPosition GunLead(GlobalPosition aim, Vector3 targetVel, GlobalPosition pos)
    {
        float speed = (gun != null ? gun.info.muzzleVelocity : 1100f) + (missile.rb != null ? missile.rb.linearVelocity.magnitude : 0f);
        return aim + targetVel * (FastMath.Distance(aim, pos) / Mathf.Max(speed, 1f));
    }

    private void GunTick()
    {
        if (manta || archerPhase != RemoraPhase.Engage || !(target is Aircraft) || target.disabled || !GunUsable || !TacticalPlanIsCurrent()) return;
        GlobalPosition pos = missile.GlobalPosition();
        Vector3 to = GunLead(TargetPosition(out Vector3 vel), vel, pos) - pos;
        float now = Time.timeSinceLevelLoad;
        if (!RemoraArcher.CanGun(true, to.magnitude, Vector3.Angle(missile.transform.forward, to), gunAmmo, now - lastGunShot, gunShots)) return;
        FireRemoraGun(now, target);
    }

    private void FireRemoraGun(float now, Unit aimTarget)
    {
        gunAim.SetPositionAndRotation(gun.transform.position, Quaternion.LookRotation(missile.transform.forward, missile.transform.up));
        FireGun(gun, ref gunBullets, gunAim, missile, aimTarget, gunShots % RemoraArcher.GunBurst == 0);
        gunAmmo--;
        gunShots++;
        gun.ammo = gunAmmo;
        lastGunShot = now;
        if (now - lastShotPublish >= 0.2f || gunAmmo == 0) { lastShotPublish = now; PublishArcher(); }
    }

    internal static void FireGun(Gun gun, ref BulletSim bullets, Transform aim, Missile shooter, Unit target, bool sound)
    {
        if (gun == null) return;
        if (sound)
            try { gun.ShotSound(); }
            catch (Exception ex) { ModLog.WarnOnce("DroneTacticalFlight.ShotSound", ex); }
        ParticleSystem[] flashes = gun.muzzleParticles;
        if (flashes != null) foreach (ParticleSystem flash in flashes) if (flash != null)
        {
            flash.transform.SetPositionAndRotation(aim.position, aim.rotation);
            flash.Play();
        }
        if (bullets == null) bullets = BulletSim.Create(shooter, gun, null);
        bullets.AddBullet(aim, shooter.rb.linearVelocity + aim.forward * gun.info.muzzleVelocity, RemoraArcher.GunSpread, 3f, true, .6f,
            new Color(1f, .55f, .2f), 0f, target);
    }

    private void DroneSense()
    {
        float now = Time.timeSinceLevelLoad;
        FactionHQ hq = missile.NetworkHQ;
        if (now < nextSense || hq == null) return;
        nextSense = now + (manta ? MantaRules.SensorInterval : RemoraArcher.SensorInterval);
        float reach = manta ? MantaRules.SensorRange : RemoraArcher.SensorRange;
        GlobalPosition pos = missile.GlobalPosition();
        Vector3 eye = missile.transform.position;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(pos, reach, droneGrid);
        for (int i = 0; i < droneGrid.Count; i++)
        {
            Unit foe = droneGrid[i];
            if (!(manta ? IsGroundTarget(foe) : foe is Aircraft) || !Hostile(foe, hq) ||
                !FastMath.InRange(foe.GlobalPosition(), pos, reach) || !foe.LineOfSight(eye, 1000f)) continue;
            hq.RpcUpdateTrackingInfo(foe.persistentID);
        }
    }

    private void PopFlares()
    {
        if (flareBursts <= 0) return;
        float now = Time.timeSinceLevelLoad;
        if (now - lastFlarePop < RemoraArcher.FlareInterval) return;
        Aircraft frame = DroneAirframe.FrameOf(missile); // flown as an airframe, threats lock that, not the drone
        if (!FlareThreat(missile) && !FlareThreat(frame) && !FlareThreat(launcher)) return;
        flareBursts--;
        lastFlarePop = now;
        DropIrAround(missile);
        DropIrAround(frame);
        DropIrAround(launcher);
        PublishArcher();
    }

    private void PopJam()
    {
        if (manta || jamBursts <= 0) return;
        float now = Time.timeSinceLevelLoad;
        if (now - lastJam < RemoraArcher.JamInterval) return;
        Aircraft frame = DroneAirframe.FrameOf(missile);
        if (!JamThreat(missile, now) && !JamThreat(frame, now) && !JamThreat(launcher, now)) return;
        jamBursts--;
        lastJam = now;
        for (int pass = 0; pass < 3; pass++)
        {
            ThreatScan.Inbound(pass == 0 ? (Unit)missile : pass == 1 ? frame : launcher, inbound);
            for (int i = 0; i < inbound.Count; i++)
            {
                Missile threat = inbound[i];
                if (threat.NetworkHQ == missile.NetworkHQ || !SeductionRule.IsRadarSeeker(threat.GetSeekerType()) ||
                    FastMath.Distance(threat.GlobalPosition(), missile.GlobalPosition()) > RemoraArcher.JamRange) continue;
                if (UnityEngine.Random.value < RemoraArcher.JamChance) { SeekerCapture.Drop(threat); }
            }
        }
        PublishArcher();
    }

    private float ClosingOn(Missile threat, out float range)
    {
        Vector3 to = missile.GlobalPosition() - threat.GlobalPosition();
        range = to.magnitude;
        if (range <= 0.01f || threat.rb == null) return 0f;
        return Vector3.Dot(threat.rb.linearVelocity - (missile.rb != null ? missile.rb.linearVelocity : Vector3.zero), to / range);
    }

    private bool JamThreat(Unit host, float now)
    {
        if (host == null || host.disabled) return false;
        ThreatScan.Inbound(host, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            if (threat.NetworkHQ == missile.NetworkHQ) continue;
            float closing = ClosingOn(threat, out float range);
            if (RemoraArcher.ShouldJam(SeductionRule.IsRadarSeeker(threat.GetSeekerType()), range, closing, jamBursts, now - lastJam)) return true;
        }
        return false;
    }

    private bool FlareThreat(Unit host)
    {
        if (host == null || host.disabled) return false;
        ThreatScan.Inbound(host, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            if (threat.NetworkHQ == missile.NetworkHQ || threat.GetSeekerType() != "IR") continue;
            float closing = ClosingOn(threat, out float range);
            if (RemoraArcher.ShouldFlare(range, closing, flareBursts, RemoraArcher.FlareInterval)) return true;
        }
        return false;
    }

    private void DropIrAround(Unit host)
    {
        if (host == null || host.disabled) return;
        ThreatScan.Inbound(host, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            if (threat.NetworkHQ == missile.NetworkHQ || threat.GetSeekerType() != "IR") continue;
            if (FastMath.Distance(threat.GlobalPosition(), missile.GlobalPosition()) > RemoraArcher.FlareRange) continue;
            if (UnityEngine.Random.value < RemoraArcher.FlareChance) SeekerCapture.Drop(threat);
        }
    }

    private void RamFuse()
    {
        ramHoming = false;
        if (archerPhase != RemoraPhase.Ram || target == null || target.disabled || !TacticalPlanIsCurrent()) return;
        Vector3 to = target.GlobalPosition() - missile.GlobalPosition();
        float dist = to.magnitude;
        Vector3 targetVel = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        Vector3 rel = missile.rb.linearVelocity - targetVel;
        float closing = dist > 0.01f ? Vector3.Dot(rel, to / dist) : 0f;

        ramHoming = dist < RemoraArcher.RamHoming && closing > 1f;
        if (ramHoming) missile.SetAimpoint(target.GlobalPosition() + targetVel * (dist / closing), targetVel);

        if (dist > RemoraArcher.FuseRadius(closing, Time.fixedDeltaTime)) return;
        missile.Arm();
        Detonate();
    }

    private void PublishArcher()
    {
        archerPublished = true;
        RemoraBoard.Set(new RemoraView
        {
            Drone = missile.persistentID.Id,
            Launcher = launcher != null ? launcher.persistentID.Id : 0u,
            Fired = (byte)archerFired,
            Phase = archerPhase,
            Flares = (byte)flareBursts,
            Jams = (byte)(manta ? 0 : jamBursts),
            Shots = (byte)gunShots,
            BayOpen = manta && mantaBayOpen,
        });
    }

    private static MissileDefinition ArcherRound()
    {
        if (archerRound != null) return archerRound;
        if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(ArcherRoundKey, out UnitDefinition def) &&
            def is MissileDefinition scythe) return archerRound = scythe;

        Encyclopedia e = Encyclopedia.i;
        if (e == null) return null;
        foreach (MissileDefinition m in e.missiles)
            if (m != null && m.unitPrefab != null && m.jsonKey != null && m.jsonKey.StartsWith("AAM", StringComparison.Ordinal) &&
                m.unitPrefab.GetComponent<ARHSeeker>() != null) return archerRound = m;
        return null;
    }
}

/// <summary>
/// The part of the Vanguard missile brain for the Manta bomber drone: bay doors that raise its radar signature, ground
/// strike orders, and which glide bomb or missile it drops.
/// </summary>
internal sealed partial class VanguardFlight
{
    private const string StrikeRoundKey = "AGM1";
    private const string GlideMountKey = "bomb_250_glide_double";
    private const float GroundStrikeWeaponsSeconds = 70f, GroundStrikeTimeout = 110f;
    private static MissileDefinition strikeRound;
    private static MissileDefinition glideRound;

    private void OpenMantaBay(float now)
    {
        if (!manta) return;
        mantaBayOpenUntil = now + MantaRules.BayOpenSeconds;
        if (mantaBayOpen) return;
        mantaBayOpen = true;
        float delta = MantaRules.BayOpenRadarSize - MantaRules.RadarSize;
        missile.ModifyRCS(delta);
        mantaBayRcsDelta += delta;
    }

    private void UpdateMantaBayWindow()
    {
        if (!manta || !mantaBayOpen) return;
        if (Time.timeSinceLevelLoad < mantaBayOpenUntil) return;
        CloseMantaBay();
        PublishArcher();
    }

    private void CloseMantaBay()
    {
        if (!mantaBayOpen) return;
        mantaBayOpen = false;
        if (mantaBayRcsDelta != 0f)
        {
            missile.ModifyRCS(-mantaBayRcsDelta);
            mantaBayRcsDelta = 0f;
        }
    }

    private bool GroundStrike(GlobalPosition pos, Unit objective)
    {
        float now = Time.timeSinceLevelLoad;
        int left = manta ? MantaRules.Left(archerFired) : 0;
        if (!IsGroundTarget(objective) || !Hostile(objective, missile.NetworkHQ) ||
            now - tacticalStartedAt >= GroundStrikeTimeout ||
            !FastMath.InRange(objective.GlobalPosition(), launcher.GlobalPosition(), MantaRules.AiLeash)) return FinishTacticalAssault();

        if (left > 0 && now - tacticalStartedAt < GroundStrikeWeaponsSeconds)
            return EngageDrone(pos, objective, RemoraPhase.Engage, left, gunReady: false);

        if (SinceRound(objective, now) < MantaRules.LookSeconds)
            return EngageDrone(pos, objective, RemoraPhase.Engage, 0, gunReady: false);

        // Option A: Manta never suicide-rams when Winchester; returns cleanly to stealth recon / escort.
        return manta ? FinishTacticalAssault() : EngageDrone(pos, objective, RemoraPhase.Ram, 0, gunReady: false);
    }

    private void ScanGround(GlobalPosition pos)
    {
        droneScan.Clear();
        FactionHQ mine = missile.NetworkHQ;
        ThreatScan.Inbound(launcher, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Unit shooter = inbound[i].owner;
            if (!IsGroundTarget(shooter) || !Hostile(shooter, mine)) continue;
            float range = FastMath.Distance(shooter.GlobalPosition(), pos);
            if (range <= MantaRules.ShooterRange) droneScan.Add(new DroneTarget { Unit = shooter, Cue = (byte)GroundCue.Shooter, Range = range });
        }
    }

    private static bool IsGroundTarget(Unit unit) => unit != null && !(unit is Aircraft) && !(unit is Missile);

    private static MissileDefinition StrikeRoundFor(int roundIndex)
    {
        if (MantaRules.IsGlideRound(roundIndex))
        {
            MissileDefinition glide = GlideRound();
            if (glide != null) return glide;
        }
        return StrikeRound();
    }

    private static MissileDefinition GlideRound()
    {
        if (glideRound != null) return glideRound;
        if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(GlideMountKey, out WeaponMount mount) &&
            mount != null && mount.info != null && mount.info.weaponPrefab != null &&
            mount.info.weaponPrefab.TryGetComponent(out Missile m) && m.definition is MissileDefinition glideDef)
            return glideRound = glideDef;
        if (Encyclopedia.Lookup != null)
        {
            if (Encyclopedia.Lookup.TryGetValue("bomb_250_glide", out UnitDefinition d1) && d1 is MissileDefinition m1) return glideRound = m1;
            if (Encyclopedia.Lookup.TryGetValue("bomb_glide1", out UnitDefinition d2) && d2 is MissileDefinition m2) return glideRound = m2;
        }
        return null;
    }

    private static MissileDefinition StrikeRound()
    {
        if (strikeRound != null) return strikeRound;
        if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(StrikeRoundKey, out UnitDefinition def) &&
            def is MissileDefinition agm && agm.unitPrefab != null && agm.unitPrefab.GetComponent<OpticalSeeker>() != null) return Picked(agm);
        Encyclopedia e = Encyclopedia.i;
        if (e == null) return null;
        MissileDefinition any = null;
        foreach (MissileDefinition m in e.missiles)
        {
            if (m == null || m.unitPrefab == null || m.jsonKey == null || m.jsonKey.StartsWith("VG_", StringComparison.Ordinal) ||
                m.unitPrefab.GetComponent<OpticalSeeker>() == null) continue;
            if (m.jsonKey.StartsWith("AGM", StringComparison.Ordinal)) return Picked(m);
            if (any == null) any = m;
        }
        return any != null ? Picked(any) : null;
    }

    private static MissileDefinition Picked(MissileDefinition m)
    {
        Plugin.Logger?.LogInfo("[Vanguard] MANTA strike round: " + m.jsonKey);
        return strikeRound = m;
    }
}

/// <summary>
/// Turns a pilot's drone squad order (follow, attack, spread out, ram, ground strike) into tasks on the host and picks
/// which drone goes; the pilot's own machine uses it to pick the target.
/// </summary>
internal static class DroneTactics
{
    private static bool Available(DroneRoster.Entry entry, Aircraft aircraft) =>
        entry.Alive && !entry.Occupied && (entry.Role == VanguardRole.Drone || entry.Role == VanguardRole.Scout) &&
        entry.Missile.owner == aircraft && entry.Missile.NetworkHQ == aircraft.NetworkHQ;

    public static bool HasDrones(Aircraft aircraft, bool airOnly = false)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            if (Available(entry, aircraft) && (!airOnly || entry.Role == VanguardRole.Scout || !RemoraBoard.IsManta(entry.Missile))) return true;
        return false;
    }

    public static bool HasRemora(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            if (Available(entry, aircraft) && entry.Role == VanguardRole.Drone && !RemoraBoard.IsManta(entry.Missile)) return true;
        return false;
    }

    public static bool HasGroundCapable(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            if (Available(entry, aircraft) && (entry.Role == VanguardRole.Scout || RemoraBoard.IsManta(entry.Missile))) return true;
        return false;
    }

    private static bool Hostile(Unit contact, Aircraft aircraft) => contact != null && !contact.disabled &&
        contact.NetworkHQ != null && contact.NetworkHQ != aircraft.NetworkHQ;

    public static bool IsAirTarget(Unit contact, Aircraft aircraft) => contact is Aircraft fighter && Hostile(fighter, aircraft) &&
        fighter.radarAlt >= 5f && aircraft.NetworkHQ.TryGetKnownPosition(fighter, out GlobalPosition position) &&
        FastMath.InRange(position, aircraft.GlobalPosition(), RemoraArcher.LockerRange);

    public static bool IsGroundTargetInRange(Unit contact, Aircraft aircraft) => contact != null && !(contact is Aircraft) && !(contact is Missile) &&
        Hostile(contact, aircraft) && aircraft.NetworkHQ.TryGetKnownPosition(contact, out GlobalPosition position) &&
        FastMath.InRange(position, aircraft.GlobalPosition(), MantaRules.AiLeash);

    public static Unit AirTarget(Aircraft aircraft)
    {
        List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (selected != null)
            foreach (Unit contact in selected)
                if (IsAirTarget(contact, aircraft)) return contact;

        Unit nearest = null;
        float range = RemoraArcher.LockerRange;
        GlobalPosition origin = aircraft.GlobalPosition();
        foreach (TrackingInfo track in aircraft.NetworkHQ.trackingDatabase.Values)
        {
            if (track == null || !track.TryGetUnit(out Unit contact) || !IsAirTarget(contact, aircraft)) continue;
            float distance = FastMath.Distance(origin, track.lastKnownPosition);
            if (distance > range) continue;
            nearest = contact;
            range = distance;
        }
        return nearest;
    }

    public static Unit GroundTargetAny(Aircraft aircraft)
    {
        List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (selected != null)
            foreach (Unit contact in selected)
                if (IsGroundTargetInRange(contact, aircraft)) return contact;

        Unit nearest = null;
        float range = MantaRules.AiLeash;
        GlobalPosition origin = aircraft.GlobalPosition();
        foreach (TrackingInfo track in aircraft.NetworkHQ.trackingDatabase.Values)
        {
            if (track == null || !track.TryGetUnit(out Unit contact) || !IsGroundTargetInRange(contact, aircraft)) continue;
            float distance = FastMath.Distance(origin, track.lastKnownPosition);
            if (distance > range) continue;
            nearest = contact;
            range = distance;
        }
        return nearest;
    }

    public static Unit TargetedAssaultTarget(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return null;
        bool hasAir = HasDrones(aircraft, airOnly: true);
        bool hasGround = HasGroundCapable(aircraft);
        List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                Unit contact = selected[i];
                if (hasAir && IsAirTarget(contact, aircraft)) return contact;
                if (hasGround && IsGroundTargetInRange(contact, aircraft)) return contact;
            }
        }
        if (hasAir)
        {
            Unit air = AirTarget(aircraft);
            if (air != null) return air;
        }
        return hasGround ? GroundTargetAny(aircraft) : null;
    }

    public static Unit RammingTarget(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return null;
        List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                Unit contact = selected[i];
                if (IsAirTarget(contact, aircraft) || IsGroundTargetInRange(contact, aircraft)) return contact;
            }
        }
        return AirTarget(aircraft);
    }

    public static Unit GroundThreat(Aircraft aircraft)
    {
        Unit nearest = null;
        float range = MantaRules.ShooterRange;
        GlobalPosition origin = aircraft.GlobalPosition();

        foreach (Unit unit in UnitRegistry.allUnits)
        {
            if (!(unit is Missile shot) || shot.disabled || shot.targetID != aircraft.persistentID ||
                !GroundTarget(shot.owner, aircraft)) continue;
            float distance = FastMath.Distance(origin, shot.owner.GlobalPosition());
            if (distance > range) continue;
            nearest = shot.owner;
            range = distance;
        }
        if (nearest != null) return nearest;

        foreach (TrackingInfo track in aircraft.NetworkHQ.trackingDatabase.Values)
        {
            if (track == null || !track.TryGetUnit(out Unit contact) || !GroundTarget(contact, aircraft) ||
                (contact.weaponStations.Count == 0 && !(contact.radar is Radar))) continue;
            float distance = FastMath.Distance(origin, track.lastKnownPosition);
            if (distance > range || !contact.CheckIsTarget(aircraft)) continue;
            nearest = contact;
            range = distance;
        }
        return nearest;
    }

    private static bool GroundTarget(Unit unit, Aircraft aircraft) => Hostile(unit, aircraft) &&
        (unit is GroundVehicle || unit is Building);

    public static bool Issue(Aircraft aircraft, DroneTacticalOrder order, Unit target)
    {
        if (aircraft == null || aircraft.disabled || aircraft.NetworkHQ == null) return false;

        if (order == DroneTacticalOrder.Follow)
        {
            if (!HasDrones(aircraft)) return false;
            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
                if (Available(entry, aircraft)) DroneOrders.AssignTactical(entry.Missile, DroneTacticalOrder.Follow, null);
            return true;
        }

        if (order == DroneTacticalOrder.DispersedAssault)
        {
            if (!HasDrones(aircraft)) return false;
            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
                if (Available(entry, aircraft)) DroneOrders.AssignTactical(entry.Missile, DroneTacticalOrder.DispersedAssault, null);
            return true;
        }

        if (order == DroneTacticalOrder.Ramming)
        {
            if (!HasRemora(aircraft)) return false;
            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            {
                if (!Available(entry, aircraft)) continue;
                if (entry.Role == VanguardRole.Drone && !RemoraBoard.IsManta(entry.Missile))
                    DroneOrders.AssignTactical(entry.Missile, DroneTacticalOrder.Ramming, target);
            }
            return true;
        }

        if (order == DroneTacticalOrder.TargetedAssault)
        {
            bool isAir = IsAirTarget(target, aircraft);
            bool isGround = !isAir && IsGroundTargetInRange(target, aircraft);
            if (!isAir && !isGround) return false;
            Missile picked = SelectDrone(aircraft, target, ground: isGround);
            if (picked == null) return false;
            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            {
                if (!Available(entry, aircraft)) continue;
                bool chosen = entry.Missile == picked;
                DroneOrders.AssignTactical(entry.Missile, chosen ? DroneTacticalOrder.TargetedAssault : DroneTacticalOrder.Follow, chosen ? target : null);
            }
            return true;
        }

        if (order == DroneTacticalOrder.GroundStrike)
        {
            target = GroundThreat(aircraft);
            if (target == null) return false;
            Missile selected = SelectDrone(aircraft, target, ground: true);
            if (selected == null) return false;
            DroneOrders.Order(aircraft, null);
            foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            {
                if (!Available(entry, aircraft)) continue;
                bool chosen = entry.Missile == selected;
                DroneOrders.AssignTactical(entry.Missile, chosen ? DroneTacticalOrder.GroundStrike : DroneTacticalOrder.Follow, chosen ? target : null);
            }
            return true;
        }

        if (!HasDrones(aircraft)) return false;
        DroneOrders.Order(aircraft, null);
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            if (Available(entry, aircraft)) DroneOrders.AssignTactical(entry.Missile, order, null);
        return true;
    }

    private static Missile SelectDrone(Aircraft aircraft, Unit target, bool ground)
    {
        Missile best = null;
        float bestRange = float.PositiveInfinity;
        int bestPriority = -1;
        GlobalPosition position = target.GlobalPosition();
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
        {
            if (!Available(entry, aircraft)) continue;
            Missile drone = entry.Missile;
            bool isScout = entry.Role == VanguardRole.Scout;
            bool manta = !isScout && RemoraBoard.IsManta(drone);
            if (!ground && manta) continue;
            if (ground && !manta && !isScout) continue;

            int priority;
            if (isScout)
            {
                bool hasAmmo = drone.TryGetComponent(out KestrelDrone kd) && kd.AmmoLeft > 0;
                priority = hasAmmo ? 1 : 0;
            }
            else
            {
                if (!VanguardRegistry.TryGet(drone, out VanguardFlight flight)) continue;
                priority = ground ? (manta ? 2 : 0) : (flight.HasAirWeapons ? 2 : 1);
            }
            float range = FastMath.Distance(drone.GlobalPosition(), position);
            if (priority < bestPriority || (priority == bestPriority && range >= bestRange)) continue;
            best = drone;
            bestRange = range;
            bestPriority = priority;
        }
        return best;
    }
}
