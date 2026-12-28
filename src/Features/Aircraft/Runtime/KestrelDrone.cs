using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed partial class VanguardFlight
{
    private KestrelDrone scout;

    private void InitScout(Unit requested)
    {
        scout = KestrelDrone.Attach(missile);
        if (scout != null) scout.Configure(requested, launchPos, bearing);
    }

    private void TickScout()
    {
        if (scout != null) scout.TickHost();
    }
}

/// <summary>
/// Brain of the MQ-14 Saker drone: orbits, spots and lases ground targets, fires its Wasp rockets, follows orders or a
/// linked pilot, and shows status to its owner.
/// </summary>
internal sealed class KestrelDrone : MonoBehaviour
{
    private const float PlanSeconds = .2f;
    private const float HudSeconds = .2f;
    private const string FallbackStrikeKey = "AGM1";

    private readonly List<Unit> candidates = new List<Unit>();
    private readonly List<float> ranges = new List<float>();
    private readonly List<Missile> liveShots = new List<Missile>();
    private readonly List<Unit> shotTargets = new List<Unit>();
    private readonly List<float> shotTimes = new List<float>();
    private readonly List<Unit> tacticalGrid = new List<Unit>();

    private Missile missile;
    private Unit objectiveUnit, lastOrder, hudLased, tacticalTarget;
    private FactionHQ markedBy;
    private GlobalPosition objective, centre;
    private float enteredOrbit, departedAt, nextPlan, nextSense, nextSnapshot, nextHud, lastShotAt = -99f, nextTacticalScan;
    private DroneTacticalOrder? tacticalOrder;
    private int tacticalSequence;
    private int cursor, hudSpotted, hudAmmo = -1;
    private int ammoLeft = KestrelProfile.Rounds;
    private bool configured, held, orbitHold, weaponsFree, zoneLocked;
    private string hudKey, hudDetail;

    public KestrelPhase Phase { get; private set; }

    public float StationLeft { get; private set; } = KestrelProfile.StationSeconds;

    public int Spotted { get; private set; }

    public Unit Lased { get; private set; }

    public int AmmoLeft => ammoLeft;

    public GlobalPosition LookPoint
    {
        get
        {
            if (Lased != null) return Lased.GlobalPosition();
            if (configured) return centre;
            Transform body = missile.transform;
            Vector3 flat = Vector3.ProjectOnPlane(Phase == KestrelPhase.Station ? -body.right : body.forward, Vector3.up).normalized;
            return missile.GlobalPosition() + flat * KestrelProfile.OrbitRadius - Vector3.up * KestrelProfile.OrbitHeight;
        }
    }

    public static KestrelDrone Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Scout) return null;
        if (missile.TryGetComponent<KestrelDrone>(out var old)) return old;
        var drone = missile.gameObject.AddComponent<KestrelDrone>();
        drone.missile = missile;
        KestrelVisuals.Attach(missile, drone);
        return drone;
    }

    internal static bool ToggleOrbitHold(Missile missile)
    {
        if (missile == null || !missile.TryGetComponent(out KestrelDrone drone)) return false;
        drone.orbitHold = !drone.orbitHold;
        if (drone.orbitHold) drone.centre = missile.GlobalPosition();
        drone.Publish();
        return true;
    }

    internal static bool ToggleWeaponsFree(Missile missile)
    {
        if (missile == null || !missile.TryGetComponent(out KestrelDrone drone)) return false;
        drone.weaponsFree = !drone.weaponsFree;
        drone.Publish();
        return true;
    }

    public void Configure(Unit requested, GlobalPosition launch, Vector3 bearing)
    {
        if (!missile.IsServer || configured) return;
        configured = true;
        ApplySakerPhysics(missile);
        lastOrder = DroneOrders.StrikeTarget(missile.owner);
        objectiveUnit = GroundHostile(lastOrder) ? lastOrder : GroundHostile(requested) ? requested : null;

        if (LandingZones.TryGet(missile.owner, out GlobalPosition zone))
        {
            objectiveUnit = null;
            objective = zone;
            zoneLocked = true;
        }
        else if (objectiveUnit != null) objective = objectiveUnit.GlobalPosition();
        else
        {
            missile.UpdateRadarAlt();
            objective = launch + bearing * KestrelProfile.FallbackRange;
            objective.y = launch.y - missile.radarAlt;
        }
        centre = objective;

        missile.SetTarget(null);
        missile.onDisableUnit += Unmark;
        Publish();
    }

    internal static void ApplySakerPhysics(Missile m)
    {
        if (m == null) return;
        m.mass = KestrelProfile.Mass;
        m.RCS = KestrelProfile.RadarSize;
        AudioSource[] rootAudio = null;
        if (m.motors != null)
        {
            for (int i = 0; i < m.motors.Length; i++)
            {
                Missile.Motor motor = m.motors[i];
                if (motor == null) continue;
                motor.thrust = KestrelProfile.Thrust;
                motor.burnTime = KestrelProfile.HardCap;
                if (motor.fuelMass <= 0f)
                    motor.fuelMass = KestrelProfile.Mass * 0.25f;

                if (i == 0 && (motor.audioSources == null || motor.audioSources.Length == 0))
                {
                    if (rootAudio == null) rootAudio = m.GetComponents<AudioSource>();
                    if (rootAudio != null && rootAudio.Length > 0)
                    {
                        int loopCount = 0;
                        AudioSource startSrc = null;
                        for (int a = 0; a < rootAudio.Length; a++)
                        {
                            AudioSource src = rootAudio[a];
                            if (src == null) continue;
                            if (src.loop) loopCount++;
                            else if (startSrc == null) startSrc = src;
                        }
                        if (loopCount > 0)
                        {
                            var loops = new AudioSource[loopCount];
                            int w = 0;
                            for (int a = 0; a < rootAudio.Length; a++)
                            {
                                AudioSource src = rootAudio[a];
                                if (src != null && src.loop) loops[w++] = src;
                            }
                            motor.audioSources = loops;
                        }
                        if (motor.startupSource == null && startSrc != null)
                            motor.startupSource = startSrc;
                    }
                }
            }
        }
    }

    public void TickHost()
    {
        if (!configured || !missile.IsServer || missile.disabled) return;
        DroneTacticalOrder? order = DroneOrders.Tactical(missile, out Unit tacticalObj, out int seq);
        if (order != tacticalOrder || (order.HasValue && seq != tacticalSequence))
        {
            tacticalOrder = order;
            tacticalSequence = seq;
            tacticalTarget = null;
            nextTacticalScan = 0f;
            if (order.HasValue)
            {
                zoneLocked = false;
                orbitHold = false;
                DroneOrders.Claim(missile, null);
            }
        }
        if (order.HasValue && missile.owner is Aircraft owner && owner != null && !owner.disabled)
        {
            if (Time.time >= nextPlan)
            {
                nextPlan = Time.time + PlanSeconds;
                PlanTactical(order.Value, tacticalObj, owner, missile.timeSinceSpawn);
                if (missile.disabled) return;
            }
            if (Time.time >= nextSense)
            {
                nextSense = Time.time + KestrelProfile.SpotInterval;
                Sense(aroundSelf: true);
            }
            if (Time.time >= nextSnapshot)
            {
                nextSnapshot = Time.time + PlanSeconds;
                Publish();
            }
            return;
        }
        if (Time.time >= nextPlan)
        {
            nextPlan = Time.time + PlanSeconds;
            Plan(missile.timeSinceSpawn);
            if (missile.disabled) return;
        }
        if (Phase == KestrelPhase.Station && Time.time >= nextSense)
        {
            nextSense = Time.time + KestrelProfile.SpotInterval;
            Sense(aroundSelf: false);
            TryAutonomousStrike();
        }
        if (Time.time >= nextSnapshot)
        {
            nextSnapshot = Time.time + PlanSeconds;
            Publish();
        }
    }

    private void PlanTactical(DroneTacticalOrder order, Unit objectiveTarget, Aircraft owner, float age)
    {
        GlobalPosition here = missile.GlobalPosition();
        missile.UpdateRadarAlt();
        if (GlaiveProfile.Crashing(missile.radarAlt, age)) { Release(); missile.Detonate(missile.rb.linearVelocity, false, true); return; }
        if (age >= KestrelProfile.HardCap - KestrelProfile.DepartSeconds) { Remove(); return; }
        StationLeft = Mathf.Max(0f, KestrelProfile.HardCap - age);

        if (order == DroneTacticalOrder.Follow || order == DroneTacticalOrder.Cover)
        {
            DroneOrders.Claim(missile, null);
            FlyFollowOwner(here, owner);
            return;
        }

        if (order == DroneTacticalOrder.TargetedAssault)
        {
            if (ammoLeft <= 0 || !TrySakerContact(objectiveTarget, owner.GlobalPosition(), out GlobalPosition known))
            {
                DroneOrders.CompleteTactical(missile);
                FlyFollowOwner(here, owner);
                return;
            }
            EngageSakerTarget(here, objectiveTarget, known);
            return;
        }

        if (order == DroneTacticalOrder.DispersedAssault)
        {
            if (ammoLeft <= 0)
            {
                DroneOrders.CompleteTactical(missile);
                FlyFollowOwner(here, owner);
                return;
            }
            GlobalPosition home = owner.GlobalPosition();
            if (Time.timeSinceLevelLoad >= nextTacticalScan)
            {
                nextTacticalScan = Time.timeSinceLevelLoad + 0.8f;
                if (!TrySakerContact(tacticalTarget, home, out _))
                    tacticalTarget = FindSakerDispersedTarget(here, home);
            }
            if (TrySakerContact(tacticalTarget, home, out GlobalPosition known))
            {
                EngageSakerTarget(here, tacticalTarget, known);
                return;
            }
            FlySakerPatrol(here, owner);
            return;
        }

        FlyFollowOwner(here, owner);
    }

    private void FlyFollowOwner(GlobalPosition here, Aircraft owner)
    {
        Transform lt = owner.transform;
        int slot = (int)(missile.persistentID.Id & 3u);
        GlobalPosition station = owner.GlobalPosition() +
            FormationSlot.World(Vector3.zero, lt.forward, lt.right, lt.up, slot, big: true, owner.definition != null ? owner.definition.width : 0f);
        float groundY = here.y - missile.radarAlt;
        station.y = Mathf.Max(station.y, groundY + KestrelProfile.MinAgl);
        Vector3 leadVel = owner.rb != null ? owner.rb.linearVelocity : lt.forward * KestrelProfile.CruiseSpeed;
        float dist = FastMath.Distance(station, here);
        missile.SetThrottle(KestrelProfile.Throttle(missile.speed, dashing: dist > 600f));
        missile.SetAimpoint(station + leadVel * 1.2f, leadVel);
    }

    private void FlySakerPatrol(GlobalPosition here, Aircraft owner)
    {
        Transform lt = owner.transform;
        Vector3 forward = Vector3.ProjectOnPlane(lt.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        int slot = (int)(missile.persistentID.Id & 3u);
        float side = (slot & 1) == 0 ? 1f : -1f;
        GlobalPosition patrol = owner.GlobalPosition() + forward * (2800f + 800f * (slot / 2)) + right * (side * (2600f + 900f * (slot / 2)));
        float groundY = here.y - missile.radarAlt;
        patrol.y = Mathf.Max(patrol.y, groundY + KestrelProfile.OrbitHeight * 0.6f);
        missile.SetThrottle(KestrelProfile.Throttle(missile.speed, dashing: true));
        missile.SetAimpoint(patrol, Vector3.zero);
    }

    private void EngageSakerTarget(GlobalPosition here, Unit targetUnit, GlobalPosition known)
    {
        DroneOrders.Claim(missile, targetUnit);
        Vector3 targetVel = targetUnit.rb != null ? targetUnit.rb.linearVelocity : Vector3.zero;
        GlobalPosition aim = known;
        float groundY = here.y - missile.radarAlt;
        if (targetUnit is Aircraft)
            aim.y = Mathf.Max(known.y, groundY + KestrelProfile.MinAgl);
        else
        {
            aim.y = Mathf.Max(known.y + 450f, groundY + KestrelProfile.MinAgl);
            if (CanLase(targetUnit, missile.transform.position, aroundSelf: true)) SetLased(targetUnit);
        }
        missile.SetThrottle(KestrelProfile.Throttle(missile.speed, dashing: true));
        missile.SetAimpoint(aim, targetVel);
        TryFireWasp(targetUnit, manual: false);
    }

    private bool TrySakerContact(Unit candidate, GlobalPosition home, out GlobalPosition known)
    {
        known = default;
        FactionHQ hq = missile.NetworkHQ;
        if (hq == null || !Hostile(candidate) || candidate is Missile) return false;
        if (candidate is Aircraft ac && ac.radarAlt < 5f) return false;
        return hq.TryGetKnownPosition(candidate, out known) && FastMath.InRange(known, home, KestrelProfile.SpotRadius * 2.5f);
    }

    private Unit FindSakerDispersedTarget(GlobalPosition here, GlobalPosition home)
    {
        float searchRadius = KestrelProfile.SpotRadius * 2.5f;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(home, searchRadius, tacticalGrid);
        Unit best = null;
        float bestDistSq = float.PositiveInfinity;
        for (int i = 0; i < tacticalGrid.Count; i++)
        {
            Unit candidate = tacticalGrid[i];
            if (!TrySakerContact(candidate, home, out GlobalPosition known) || DroneOrders.Claimed(candidate, missile, liveShots)) continue;
            float d2 = (known - here).sqrMagnitude;
            if (d2 >= bestDistSq) continue;
            bestDistSq = d2;
            best = candidate;
        }
        return best;
    }

    // Piloted MQ-14 Saker keeps optical spotting + ref-counted laser designation ACTIVE, supports Orbit Hold, and fires 4x Wasp.
    // Flown as an airframe (parked), it only spots and lases: the airframe does the flying and firing.
    public void TickPiloted(bool parked = false)
    {
        if (!configured || !missile.IsServer || missile.disabled) return;
        // Not while parked: removing it would take the airframe out from under the pilot. It goes once handed back.
        if (!parked && missile.timeSinceSpawn >= KestrelProfile.HardCap) { Remove(); return; }
        // Plan does not run under a pilot, so keep the HUD countdown moving.
        if (Phase == KestrelPhase.Station) StationLeft = KestrelProfile.StationLeft(Phase, Time.time - enteredOrbit, missile.timeSinceSpawn);

        if (!parked && orbitHold && Time.time >= nextPlan)
        {
            nextPlan = Time.time + PlanSeconds;
            FlyOrbitHold(missile.GlobalPosition());
        }

        if (Time.time >= nextSense)
        {
            nextSense = Time.time + KestrelProfile.SpotInterval;
            Sense(aroundSelf: true);
        }

        DroneWeapon trigger = DronePilot.Trigger(missile, out Unit chosen);
        if (chosen != null && CanLase(chosen, missile.transform.position, aroundSelf: true))
            SetLased(chosen);

        if (!parked && trigger == DroneWeapon.Guided && ammoLeft > 0)
        {
            Unit fireTarget = chosen != null && GroundHostile(chosen) ? chosen : Lased;
            if (fireTarget != null && GroundHostile(fireTarget))
            {
                if (!ReferenceEquals(fireTarget, Lased) && CanLase(fireTarget, missile.transform.position, aroundSelf: true))
                    SetLased(fireTarget);
                TryFireWasp(fireTarget, manual: true);
            }
        }

        if (Time.time >= nextSnapshot)
        {
            nextSnapshot = Time.time + PlanSeconds;
            Publish();
        }
    }

    private void FlyOrbitHold(GlobalPosition here)
    {
        missile.UpdateRadarAlt();
        Vector3 nose = missile.transform.forward; nose.y = 0f;
        nose = nose.sqrMagnitude > .01f ? nose.normalized : Vector3.forward;
        Vector3 step = KestrelProfile.OrbitOffset(here - centre, nose);
        GlobalPosition waypoint = here + step;
        waypoint.y = KestrelProfile.AimHeight(centre.y, here.y - missile.radarAlt, here.y);
        missile.SetThrottle(KestrelProfile.Throttle(missile.speed));
        missile.SetAimpoint(waypoint, Vector3.zero);
    }

    private void Plan(float age)
    {
        GlobalPosition here = missile.GlobalPosition();
        missile.UpdateRadarAlt();
        // Crashes instead of vanishing: DroneWreckPatch drops the airframe as debris or kicks up dirt (yield 0, so no blast).
        if (GlaiveProfile.Crashing(missile.radarAlt, age)) { Release(); missile.Detonate(missile.rb.linearVelocity, false, true); return; }
        Designate();
        if (GroundHostile(objectiveUnit) && missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(objectiveUnit, out GlobalPosition seen))
            objective = seen;
        Vector3 toObjective = objective - here; toObjective.y = 0f;
        float flat = toObjective.magnitude;
        float onStation = Phase == KestrelPhase.Station ? Time.time - enteredOrbit : 0f;
        KestrelPhase next = KestrelProfile.Next(Phase, KestrelProfile.Capture(flat, missile.radarAlt, age, missile.speed), onStation, age);
        if (next != Phase) Enter(next);
        StationLeft = KestrelProfile.StationLeft(Phase, onStation, age);
        if (Phase == KestrelPhase.Depart && Time.time - departedAt > KestrelProfile.DepartSeconds) { Remove(); return; }
        if (Phase == KestrelPhase.Station) centre += GlaiveProfile.SlideStep(objective - centre, PlanSeconds);
        else if (Phase == KestrelPhase.Transit) centre = objective;

        Vector3 nose = missile.transform.forward; nose.y = 0f;
        nose = nose.sqrMagnitude > .01f ? nose.normalized : Vector3.forward;

        bool coast = Phase == KestrelPhase.Depart || age < KestrelProfile.ClearSeconds;
        Vector3 step = coast ? nose * GlaiveProfile.Lookahead
            : Phase == KestrelPhase.Station ? KestrelProfile.OrbitOffset(here - centre, nose)
            : flat > 1f ? toObjective * (GlaiveProfile.Lookahead / flat) : nose * GlaiveProfile.Lookahead;
        GlobalPosition waypoint = here + step;
        waypoint.y = coast ? here.y : KestrelProfile.AimHeight(centre.y, here.y - missile.radarAlt, here.y);
        bool dashing = Phase == KestrelPhase.Transit && flat > KestrelProfile.OrbitRadius * 2f;
        missile.SetThrottle(age < KestrelProfile.ClearSeconds ? 0f : KestrelProfile.Throttle(missile.speed, dashing));
        missile.SetAimpoint(waypoint, Vector3.zero);
    }

    private void Enter(KestrelPhase next)
    {
        Phase = next;
        nextSnapshot = 0f;
        if (next == KestrelPhase.Station) { enteredOrbit = Time.time; return; }
        departedAt = Time.time; Spotted = 0;
        Release();
    }

    private void Designate()
    {
        if (zoneLocked) return;
        Unit order = DroneOrders.StrikeTarget(missile.owner);
        if (order == lastOrder) return;
        lastOrder = order;
        if (order == objectiveUnit || !GroundHostile(order)) return;
        objectiveUnit = order;
        objective = order.GlobalPosition();
        Release();
    }

    private bool Hostile(Unit unit) => unit != null && unit.definition != null && !unit.disabled &&
        missile.NetworkHQ != null && unit.NetworkHQ != null && unit.NetworkHQ != missile.NetworkHQ;

    private bool GroundHostile(Unit unit) => Hostile(unit) && !(unit is Aircraft) && !(unit is Missile);

    private float DistanceFromOrigin(Unit unit, bool aroundSelf)
    {
        GlobalPosition anchor = aroundSelf ? missile.GlobalPosition() : centre;
        Vector3 offset = unit.GlobalPosition() - anchor;
        return new Vector2(offset.x, offset.z).magnitude;
    }

    private bool CanLase(Unit unit, Vector3 eye, bool aroundSelf) => GroundHostile(unit) &&
        DistanceFromOrigin(unit, aroundSelf) <= KestrelProfile.SpotRadius && unit.LineOfSight(eye, 1000f);

    private void Sense(bool aroundSelf)
    {
        FactionHQ hq = missile.NetworkHQ;
        if (hq == null) return;
        Vector3 eye = missile.transform.position;
        List<Unit> all = UnitRegistry.allUnits;
        candidates.Clear(); ranges.Clear();
        int sent = 0, scanned = 0;
        for (; scanned < all.Count && sent < KestrelProfile.SpotCap; scanned++)
        {
            Unit unit = all[(cursor + scanned) % all.Count];
            if (unit == null || unit.disabled || unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;
            float range = DistanceFromOrigin(unit, aroundSelf);
            if (!KestrelProfile.MaySpot(range, unit is GroundVehicle, unit is Ship) || !unit.LineOfSight(eye, 1000f)) continue;
            hq.RpcUpdateTrackingInfo(unit.persistentID);
            sent++;
            if (unit is GroundVehicle || unit is Ship) { candidates.Add(unit); ranges.Add(range); }
        }
        cursor = all.Count > 0 ? (cursor + scanned) % all.Count : 0;
        Spotted = sent;

        Unit pick = CanLase(objectiveUnit, eye, aroundSelf) ? objectiveUnit : CanLase(Lased, eye, aroundSelf) ? Lased : null;
        if (pick == null) pick = PickPriorityCandidate();
        SetLased(pick);
    }

    private Unit PickPriorityCandidate()
    {
        Unit best = null;
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            Unit u = candidates[i];
            bool radarOrSam = u.radar != null || u.weaponStations.Count > 0;
            float score = KestrelProfile.PriorityScore(radarOrSam, u is GroundVehicle, u is Ship, ranges[i]);
            if (score <= bestScore) continue;
            bestScore = score;
            best = u;
        }
        return best;
    }

    private void SetLased(Unit pick)
    {
        if (held && ReferenceEquals(pick, Lased)) return;
        Release();
        if (pick == null || missile.NetworkHQ == null) return;
        markedBy = missile.NetworkHQ;
        markedBy.UpdateLasedState(pick, true);
        Lased = pick;
        held = true;
        pick.onDisableUnit += Unmark;
    }

    private void TryAutonomousStrike()
    {
        if (ammoLeft <= 0) return;
        bool hasDesignate = GroundHostile(objectiveUnit);
        if (!hasDesignate && !weaponsFree) return;
        Unit strikeTarget = hasDesignate ? objectiveUnit : Lased;
        if (strikeTarget == null || !GroundHostile(strikeTarget)) return;
        TryFireWasp(strikeTarget, manual: false);
    }

    private void TryFireWasp(Unit strikeTarget, bool manual)
    {
        if (ammoLeft <= 0 || strikeTarget == null || strikeTarget.disabled) return;
        float now = Time.timeSinceLevelLoad;
        Vector3 toTarget = strikeTarget.GlobalPosition() - missile.GlobalPosition();
        float range = toTarget.magnitude;
        float offNose = Vector3.Angle(missile.transform.forward, toTarget);
        bool tracked = missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(strikeTarget, out _);
        float allowedCone = manual ? 90f : KestrelProfile.FireCone;
        if (!tracked || range > KestrelProfile.FireRange || offNose > allowedCone || now - lastShotAt < KestrelProfile.FireInterval) return;

        float sinceTargetShot = SinceShotAt(strikeTarget, now);
        if (!manual && sinceTargetShot < KestrelProfile.LookSeconds) return;

        MissileDefinition roundDef = ResolveWaspOrFallback();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;
        if (roundDef == null || spawner == null) return;

        int slotIndex = KestrelProfile.Rounds - ammoLeft;
        float side = (slotIndex & 1) == 0 ? -0.85f : 0.85f;
        Transform t = missile.transform;
        Vector3 launchPos = t.position + t.right * side - t.up * 0.35f;
        Quaternion launchRot = toTarget.sqrMagnitude > 1f
            ? Quaternion.RotateTowards(t.rotation, Quaternion.LookRotation(toTarget, t.up), 35f)
            : t.rotation;
        Vector3 inheritedVel = missile.rb != null ? missile.rb.linearVelocity : t.forward * KestrelProfile.CruiseSpeed;
        Unit owner = missile.owner != null && !missile.owner.disabled ? missile.owner : missile;

        Missile shot = spawner.SpawnMissile(roundDef, launchPos, launchRot, inheritedVel, strikeTarget, owner);
        if (shot == null) return;

        ammoLeft--;
        lastShotAt = now;
        liveShots.Add(shot);
        shotTargets.Add(strikeTarget);
        shotTimes.Add(now);
        Plugin.Logger?.LogInfo("[Vanguard] SAKER fired " + roundDef.jsonKey + " (" + ammoLeft + " left) at " + strikeTarget.unitName);
        Publish();
    }

    private float SinceShotAt(Unit targetUnit, float now)
    {
        float since = float.MaxValue;
        for (int i = liveShots.Count - 1; i >= 0; i--)
        {
            if (liveShots[i] == null || liveShots[i].disabled)
            {
                liveShots.RemoveAt(i);
                shotTargets.RemoveAt(i);
                shotTimes.RemoveAt(i);
            }
            else if (shotTargets[i] == targetUnit)
                since = Mathf.Min(since, now - shotTimes[i]);
        }
        return since;
    }

    private static MissileDefinition ResolveWaspOrFallback()
    {
        if (Encyclopedia.Lookup != null)
        {
            if (Encyclopedia.Lookup.TryGetValue(VanguardKeys.Wasp, out UnitDefinition waspDef) && waspDef is MissileDefinition wasp && wasp.unitPrefab != null)
                return wasp;
            if (Encyclopedia.Lookup.TryGetValue(FallbackStrikeKey, out UnitDefinition agmDef) && agmDef is MissileDefinition agm && agm.unitPrefab != null)
                return agm;
        }
        return null;
    }

    private void Unmark(Unit _) => Release();

    private void Release()
    {
        if (!held) return;
        held = false;
        Unit unit = Lased; Lased = null;
        if (unit != null) unit.onDisableUnit -= Unmark;
        if (markedBy != null && unit != null) markedBy.UpdateLasedState(unit, false);
        markedBy = null;
    }

    private void Remove()
    {
        Release();
        VanguardFlight.RemoveQuietly(missile);
    }

    private void Publish()
    {
        if (NetHub.Live == null) return;
        byte flags = (byte)((orbitHold ? 1 : 0) | (weaponsFree ? 2 : 0));
        NetHub.Live.Broadcast(new KestrelState
        {
            Protocol = KestrelNet.ProtocolVersion,
            MissileId = missile.persistentID.Id,
            Phase = (byte)Phase,
            StationLeft = (uint)Mathf.CeilToInt(StationLeft),
            Spotted = (byte)Spotted,
            LasedId = Lased != null ? Lased.persistentID.Id : 0u,
            WaspAmmo = (byte)Mathf.Clamp(ammoLeft, 0, KestrelProfile.Rounds),
            Flags = flags,
        }, excludeLocalPlayer: true);
    }

    // Wasps the airframe's bays fired while a pilot flew the Saker as one.
    internal void SpendTo(int left)
    {
        ammoLeft = Mathf.Clamp(left, 0, ammoLeft);
        Publish();
    }

    public void Receive(KestrelState state)
    {
        if (missile.IsServer || state.Phase > (byte)KestrelPhase.Depart) return;
        Phase = (KestrelPhase)state.Phase;
        StationLeft = Mathf.Min(state.StationLeft, KestrelProfile.StationSeconds);
        Spotted = Mathf.Min(state.Spotted, KestrelProfile.SpotCap);
        // Marked on this machine too: the game keeps its lase list per machine.
        SetLased(state.LasedId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = state.LasedId }, out Unit unit) &&
            unit != null && !unit.disabled ? unit : null);
        ammoLeft = Mathf.Min(state.WaspAmmo, KestrelProfile.Rounds);
        orbitHold = (state.Flags & 1) != 0;
        weaponsFree = (state.Flags & 2) != 0;
    }

    private void Update()
    {
        if (missile == null || missile.disabled || Time.unscaledTime < nextHud) return;
        nextHud = Time.unscaledTime + HudSeconds;
        if (missile.persistentID.Id == 0 || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || missile.owner != me) return;
        // Flown as an airframe, its weapon panel counts the rounds; ammoLeft is only settled on the way back.
        int ammo = DroneAirframe.FrameOf(missile) != null ? -1 : ammoLeft;
        if (hudDetail == null || hudSpotted != Spotted || hudAmmo != ammo || !ReferenceEquals(hudLased, Lased))
        {
            hudSpotted = Spotted;
            hudAmmo = ammo;
            hudLased = Lased;
            hudDetail = Lased != null && Lased.definition != null
                ? "LASE " + Lased.definition.unitName.ToUpperInvariant()
                : KestrelProfile.HudDetail(Spotted, null, ammo);
        }
        KestrelHud.Show(hudKey ??= missile.persistentID.Id.ToString(), Phase, StationLeft, hudDetail);
    }

    private void OnDestroy() => Release();
}
