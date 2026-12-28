using System.Collections.Generic;
using System;
using UnityEngine;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal static class VanguardRegistry
{
    private static readonly Dictionary<Missile, VanguardFlight> Flights = new Dictionary<Missile, VanguardFlight>();

    public static bool TryGet(Missile missile, out VanguardFlight flight) => Flights.TryGetValue(missile, out flight);

    public static bool IsAegisTargeting(Unit launcher, Missile threat)
    {
        if (launcher == null || threat == null) return false;
        foreach (VanguardFlight flight in Flights.Values)
            if (flight.Role == VanguardRole.Interceptor && flight.Launcher == launcher && flight.Target == threat &&
                flight.Missile != null && !flight.Missile.disabled) return true;
        return false;
    }

    public static void Add(Missile missile, VanguardFlight flight)
    {
        Flights[missile] = flight;
        missile.onDisableUnit += OnDisabled;
    }

    public static int NextDroneSlot(Unit launcher)
    {
        var used = new HashSet<int>();
        foreach (VanguardFlight flight in Flights.Values)
            if (flight.Role == VanguardRole.Drone && flight.Launcher == launcher) used.Add(flight.Slot);
        return FormationSlot.FirstFree(used);
    }

    public static void Clear()
    {
        foreach (VanguardFlight flight in Flights.Values) flight.RestoreDroneRadarSignature();
        Flights.Clear();
    }

    private static void OnDisabled(Unit unit)
    {
        unit.onDisableUnit -= OnDisabled;
        if (unit is Missile missile && Flights.TryGetValue(missile, out VanguardFlight flight))
        {
            flight.RestoreDroneRadarSignature();
            Flights.Remove(missile);
            DroneOrders.ForgetTactical(missile);
        }
    }
}

/// <summary>
/// Remembers what each drone was told to do: the launcher's strike target, a tactical order per drone, ram mode, and which
/// target a drone has claimed so two do not chase the same one.
/// </summary>
internal static class DroneOrders
{
    private struct Cue
    {
        public Unit Target;
        public int Seq;
    }

    private struct TacticalCue
    {
        public DroneTacticalOrder Order;
        public Unit Target;
        public int Seq;
    }

    private static readonly Dictionary<Unit, Cue> Cues = new Dictionary<Unit, Cue>();
    private static readonly Dictionary<Missile, TacticalCue> TacticalCues = new Dictionary<Missile, TacticalCue>();
    private static readonly List<Unit> Stale = new List<Unit>();
    private static int nextSeq;

    public static Unit StrikeTarget(Unit launcher) => StrikeTarget(launcher, out _);

    public static Unit StrikeTarget(Unit launcher, out int cue)
    {
        cue = 0;
        if (launcher == null) return null;
        if (Cues.TryGetValue(launcher, out Cue order))
        {
            if (Alive(launcher) && Alive(order.Target))
            {
                cue = order.Seq;
                return order.Target;
            }
            Cues.Remove(launcher);
        }

        if (!(launcher is Aircraft ai) || ai.disabled || ai.Player != null || ai.weaponManager == null) return null;
        List<Unit> picks = ai.weaponManager.GetTargetList();
        Unit pick = picks != null && picks.Count > 0 ? picks[0] : null;
        return Alive(pick) && pick.NetworkHQ != ai.NetworkHQ ? pick : null;
    }

    public static void Order(Unit launcher, Unit strikeTarget)
    {
        if (launcher == null) return;
        foreach (DroneRoster.Entry entry in DroneRoster.LiveEntries)
            if (entry.Alive && entry.Missile.owner == launcher) ForgetTactical(entry.Missile);
        Stale.Clear();
        foreach (KeyValuePair<Unit, Cue> pair in Cues)
            if (!Alive(pair.Key) || !Alive(pair.Value.Target)) Stale.Add(pair.Key);
        foreach (Unit gone in Stale) Cues.Remove(gone);
        if (strikeTarget == null) Cues.Remove(launcher);
        else Cues[launcher] = new Cue { Target = strikeTarget, Seq = ++nextSeq };
    }

    public static void AssignTactical(Missile drone, DroneTacticalOrder order, Unit target = null) =>
        TacticalCues[drone] = new TacticalCue { Order = order, Target = target, Seq = ++nextSeq };

    public static DroneTacticalOrder? Tactical(Missile drone, out Unit target) => Tactical(drone, out target, out _);

    public static DroneTacticalOrder? Tactical(Missile drone, out Unit target, out int sequence)
    {
        bool assigned = TacticalCues.TryGetValue(drone, out TacticalCue cue);
        target = cue.Target;
        sequence = cue.Seq;
        return assigned ? cue.Order : null;
    }

    public static void CompleteTactical(Missile drone) => AssignTactical(drone, DroneTacticalOrder.Follow);

    public static void ForgetTactical(Missile drone) => TacticalCues.Remove(drone);

    public static void Clear()
    {
        Cues.Clear();
        TacticalCues.Clear();
        Rammers.Clear();
        Claims.Clear();
    }

    private static bool Alive(Unit unit) => unit != null && !unit.disabled;

    private static readonly HashSet<Unit> Rammers = new HashSet<Unit>();

    private static readonly Dictionary<Missile, Unit> Claims = new Dictionary<Missile, Unit>();
    private static readonly List<Missile> StaleClaims = new List<Missile>();

    public static bool RamMode(Unit launcher) => launcher != null && Rammers.Contains(launcher);

    public static void SetRamMode(Unit launcher, bool on)
    {
        if (launcher == null) return;
        if (on) Rammers.Add(launcher); else Rammers.Remove(launcher);
    }

    public static bool Claimed(Unit target, Missile by, List<Missile> own = null)
    {
        if (target == null) return false;
        foreach (KeyValuePair<Missile, Unit> claim in Claims)
            if (claim.Key != by && claim.Value == target && Alive(claim.Key) && (own == null || !own.Contains(claim.Key))) return true;
        return false;
    }

    public static void Claim(Missile by, Unit target)
    {
        if (by == null) return;
        StaleClaims.Clear();
        foreach (Missile drone in Claims.Keys) if (!Alive(drone)) StaleClaims.Add(drone);
        foreach (Missile drone in StaleClaims) Claims.Remove(drone);
        if (target == null || by.disabled) Claims.Remove(by); else Claims[by] = target;
    }
}

internal static class ThreatScan
{
    private static readonly List<Missile> activeMissiles = new List<Missile>();
    private static int cachedFrame = -1;
    private static int cachedSceneHandle = -1;

    public static void Clear()
    {
        activeMissiles.Clear();
        cachedFrame = -1;
        cachedSceneHandle = -1;
    }

    public static List<Missile> ActiveMissiles()
    {
        int frame = Time.frameCount;
        int sceneHandle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
        if (cachedFrame != frame || cachedSceneHandle != sceneHandle)
        {
            cachedFrame = frame;
            cachedSceneHandle = sceneHandle;
            activeMissiles.Clear();
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; i < units.Count; i++)
                if (units[i] is Missile m && m != null && !m.disabled) activeMissiles.Add(m);
        }
        return activeMissiles;
    }

    public static void Inbound(Unit host, List<Missile> into)
    {
        into.Clear();
        if (host == null) return;
        List<Missile> missiles = ActiveMissiles();
        for (int i = 0; i < missiles.Count; i++)
        {
            Missile m = missiles[i];
            if (m != null && !m.disabled && m.targetID == host.persistentID) into.Add(m);
        }
    }
}

internal static class SeekerCapture
{
    public static void Retarget(Missile threat, Unit decoy)
    {
        threat.SetTarget(decoy);
        if (threat.TryGetComponent<MissileSeeker>(out var seeker)) seeker.targetUnit = decoy;
        if (decoy.rb != null) threat.SetProxyFuse(decoy.transform, decoy.rb);
    }

    public static void Drop(Missile threat)
    {
        threat.SetTarget(null);
        if (threat.TryGetComponent<MissileSeeker>(out var seeker)) seeker.targetUnit = null;
    }

    public static bool Blind(Missile threat, Unit decoy)
    {
        MissileSeeker seeker = threat.GetComponent<MissileSeeker>();
        if (seeker is ARHSeeker)
        {
            threat.SetTarget(null);
            seeker.targetUnit = null;
            return true;
        }
        if (decoy == null || decoy.disabled) return false;
        Retarget(threat, decoy);
        return true;
    }
}

/// <summary>
/// The common part of the flight of every Vanguard drone, decoy, glider and torpedo: chooses the behaviour for its role,
/// yields to a player piloting it, and ends its life.
/// </summary>
internal sealed partial class VanguardFlight
{
    private const float PlanInterval = 0.2f;
    private const float EffectInterval = 0.5f;

    private const float DropPhase = AegisEnvelope.SlewEnd;
    private const float DropSlewDegPerSec = 1000f;


    private readonly Missile missile;
    private readonly VanguardRole role;
    private readonly Unit launcher;
    private readonly float seed;
    private readonly int slot;
    private readonly GlobalPosition launchPos;
    private readonly GlobalPosition fallbackAim;
    private readonly Vector3 bearing;
    private readonly float cruiseAltitude;
    private Unit target;

    private readonly GlobalPosition? landingZone;
    private bool fins;
    private Vector3 previousInterceptRelative;
    private bool hasInterceptSample;
    private float nextPlan;
    private float nextEffect;
    private bool underwater;
    private Vector3 swimHeading;
    private float lostFor;
    private float searchFor = -1f;
    private bool piloted, crashFuse, keptImpactFuse, keptArmed;
    private readonly System.Collections.Generic.List<Missile> inbound = new System.Collections.Generic.List<Missile>();

    public VanguardFlight(Missile missile, VanguardRole role, Unit target, GlobalPosition aimpoint, int slot)
    {
        this.missile = missile;
        this.role = role;
        this.target = target;
        this.slot = slot;
        seed = unchecked((uint)missile.GetInstanceID()) % 997 / 997f;
        launcher = missile.owner;
        manta = RemoraBoard.IsManta(missile);
        if (manta) flareBursts = MantaRules.FlareBursts;
        if (role == VanguardRole.Interceptor) InitAegis();
        fallbackAim = aimpoint;
        launchPos = missile.GlobalPosition();
        cruiseAltitude = Mathf.Max(launchPos.y, 300f);
        Vector3 forward = missile.transform.forward;
        forward.y = 0f;
        bearing = forward.sqrMagnitude > 1e-4f ? forward.normalized : Vector3.forward;
        if ((role == VanguardRole.Glider || role == VanguardRole.Lander) &&
            LandingZones.TryGet(launcher, out GlobalPosition zone)) landingZone = zone;
        if (role == VanguardRole.Scout) InitScout(target);
        if (role == VanguardRole.Lander && !Vanguard2GroundWiring.InitLander(missile, target, launchPos, bearing, landingZone)) InitHamilcar();
        if (role == VanguardRole.Asat) InitAsat();
        if (role is VanguardRole.Blackout or VanguardRole.BaitChute)
            Vanguard2EwWiring.InitRole(missile, role, target, aimpoint, launchPos, bearing);
        if (role is VanguardRole.Penetrator or VanguardRole.Thermobaric or VanguardRole.AirMine)
            Vanguard2OrdnanceWiring.InitRole(missile, role, target, aimpoint, launchPos, bearing);
    }

    public VanguardRole Role => role;
    public Unit Launcher => launcher;
    public Missile Missile => missile;
    public Unit Target => target;

    public void Tick()
    {
        if (missile.disabled || role == VanguardRole.Screen) return;
        if (!fins && missile.timeSinceSpawn > 0.3f)
        {
            missile.DeployFins();
            fins = true;
        }
        bool pilotInControl = DronePilot.IsPiloting(missile);
        if (pilotInControl != crashFuse && role != VanguardRole.Lander) CrashFuse(pilotInControl);
        if (copiedRadarSignature && (pilotInControl || launcher == null || launcher.disabled ||
            DroneOrders.Tactical(missile, out _) != DroneTacticalOrder.RadarDecoy)) RestoreDroneRadarSignature();
        if (pilotInControl)
        {
            TakeOver();
            TickPilotWeapons();
            if (role == VanguardRole.Scout && scout != null) scout.TickPiloted();
            if (role == VanguardRole.Drone) EffectsWhenDue();
            return;
        }
        if (piloted)
        {
            piloted = false;
            nextPlan = 0f;
        }
        if (role == VanguardRole.Scout)
        {
            TickScout();
            return;
        }
        if (role == VanguardRole.Lander)
        {
            if (!Vanguard2GroundWiring.TickLander(missile)) TickHamilcar();
            return;
        }
        if (role is VanguardRole.Blackout or VanguardRole.BaitChute)
        {
            Vanguard2EwWiring.TickRole(missile, role);
            return;
        }
        if (role is VanguardRole.Penetrator or VanguardRole.Thermobaric or VanguardRole.AirMine)
        {
            Vanguard2OrdnanceWiring.TickRole(missile, role);
            return;
        }
        if (role == VanguardRole.Interceptor)
        {
            if (missile.timeSinceSpawn >= AegisEnvelope.DropClearSeconds && missile.timeSinceSpawn < DropPhase) SlewDuringDrop();
            CheckIntercept();
            if (missile.disabled) return;

            if (missile.IsServer && missile.timeSinceSpawn >= DropPhase) PlanIntercept(missile.GlobalPosition());
        }
        if (role == VanguardRole.Drone)
        {
            RamFuse();
            if (missile.disabled) return;
            GunTick();
        }
        float now = Time.timeSinceLevelLoad;
        if (now >= nextPlan)
        {
            nextPlan = now + PlanInterval;
            Plan(missile.timeSinceSpawn);
        }
        EffectsWhenDue();
    }

    // Flown as an airframe, the parked missile skips its seeker and Tick with it: keep its eyes, laser and
    // countermeasures working. It never steers or fires here; the airframe carries the weapons.
    internal void TickParked()
    {
        if (missile.disabled) return;
        TakeOver();
        RestoreDroneRadarSignature();
        if (scout != null) scout.TickPiloted(parked: true);
        if (role == VanguardRole.Drone) EffectsWhenDue();
    }

    private void TakeOver()
    {
        if (piloted) return;
        piloted = true;
        DroneOrders.Claim(missile, null);
        missile.SetTarget(null);
    }

    private void EffectsWhenDue()
    {
        if (Time.timeSinceLevelLoad < nextEffect) return;
        nextEffect = Time.timeSinceLevelLoad + EffectInterval;
        Effects();
    }

    public void SlowCheck()
    {
        // Parked inside its airframe: no lifetime, speed or tangibility checks until it flies again.
        if (missile.disabled || DroneAirframe.Parked(missile)) return;
        missile.UpdateRadarAlt();
        if (role == VanguardRole.Screen) return;
        if (role is VanguardRole.Blackout or VanguardRole.BaitChute)
        {
            Vanguard2EwWiring.SlowCheckRole(missile, role);
            return;
        }
        if (role is VanguardRole.Penetrator or VanguardRole.Thermobaric or VanguardRole.AirMine)
        {
            Vanguard2OrdnanceWiring.SlowCheckRole(missile, role);
            return;
        }
        if (role == VanguardRole.Lander && Vanguard2GroundWiring.SlowCheckLander(missile)) return;
        float age = missile.timeSinceSpawn;
        if (!missile.IsTangible() && age > (role == VanguardRole.Scout ? KestrelProfile.ClearSeconds : role == VanguardRole.Lander ? 2.5f : 1.5f)) missile.SetTangible(true);
        if (role == VanguardRole.Scout) return;
        float minimumSpeed = role == VanguardRole.Lander ? HamilcarMinSpeed()
            : role == VanguardRole.Drone ? 25f : 60f;
        if (age > Lifetime() || (age > 10f && missile.speed < minimumSpeed && !underwater)) Detonate();
    }

    private float Lifetime()
    {
        switch (role)
        {
            case VanguardRole.Decoy: return MaldxRules.Lifetime;
            case VanguardRole.Drone: return manta ? MantaRules.Lifetime : RemoraArcher.Lifetime;
            case VanguardRole.Interceptor: return AegisLifetime();
            case VanguardRole.Torpedo: return OrcaLifetime();
            case VanguardRole.Glider: return 900f;
            case VanguardRole.Lander: return HamilcarLifetime();
            case VanguardRole.Asat: return ApogeeRules.Lifetime;
            default: return 600f;
        }
    }

    private void Plan(float age)
    {
        GlobalPosition pos = missile.GlobalPosition();
        switch (role)
        {
            case VanguardRole.Glider: PlanHawcx(pos, age); break;
            case VanguardRole.Decoy: PlanBait(pos); break;
            case VanguardRole.Drone: PlanDrone(pos); break;
            case VanguardRole.Interceptor: PlanIntercept(pos); break;
            case VanguardRole.Torpedo: PlanTorpedo(pos); break;
            case VanguardRole.Asat: PlanAsat(pos, age); break;
        }
    }

    private GlobalPosition TargetPosition(out Vector3 velocity)
    {
        velocity = Vector3.zero;
        if (target == null || target.disabled) return fallbackAim;
        velocity = target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        if (missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(target, out GlobalPosition known))
            return known;
        return target.GlobalPosition();
    }

    private void PlanDecoy(GlobalPosition pos)
    {
        Vector3 flown = pos - launchPos;
        float travelled = Vector3.Dot(new Vector3(flown.x, 0f, flown.z), bearing);
        GlobalPosition point;
        if (DecoyRoute.Outbound(travelled))
        {
            Vector3 right = new Vector3(bearing.z, 0f, -bearing.x);
            point = launchPos + bearing * (travelled + DecoyRoute.Lookahead) + right * DecoyRoute.Lateral(travelled, seed);
        }
        else
        {
            Vector3 fwd = missile.transform.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : bearing;
            point = pos + fwd * 3000f + new Vector3(fwd.z, 0f, -fwd.x) * 3000f;
        }
        point.y = cruiseAltitude;
        missile.SetAimpoint(point, Vector3.zero);
    }

    private void Effects()
    {
        if (role == VanguardRole.Decoy) { CountDrawn(); return; }
        if (role == VanguardRole.Drone)
        { SeduceThreats(); PopFlares(); PopJam(); DroneSense(); }
    }

    private void SeduceThreats()
    {
        if (!(launcher is Aircraft aircraft) || aircraft.disabled) return;
        GlobalPosition self = missile.GlobalPosition();
        ThreatScan.Inbound(aircraft, inbound);
        for (int i = 0; i < inbound.Count; i++)
        {
            Missile threat = inbound[i];
            float range = FastMath.Distance(threat.GlobalPosition(), self);
            if (manta ? MantaRules.Seduces(threat.GetSeekerType(), range, UnityEngine.Random.value) : SeductionRule.Seduces(threat.GetSeekerType(), range, UnityEngine.Random.value))
                SeekerCapture.Retarget(threat, missile);
        }
    }

    private void Detonate() => missile.Detonate(missile.rb.linearVelocity, false, false);

    // A steered drone is flown into things on purpose: it goes off on contact instead of stopping dead or bouncing, until handed back.
    private void CrashFuse(bool on)
    {
        crashFuse = on;
        if (!on)
        {
            missile.impactFuse = keptImpactFuse;
            missile.warhead.Armed = keptArmed;
            return;
        }
        keptImpactFuse = missile.impactFuse;
        keptArmed = missile.IsArmed();
        missile.impactFuse = true;
        missile.Arm();
        // Far from the old aimpoint, so the game's near-aimpoint hit test never runs on a stale target velocity.
        missile.SetAimpoint(missile.GlobalPosition() + missile.transform.forward * 100000f, Vector3.zero);
    }
}

/// <summary>
/// The part of the Vanguard flight with two drone orders: Cover shoots at missiles closing on the launch aircraft, Radar
/// Decoy copies its radar signature and flies out to the side.
/// </summary>
internal sealed partial class VanguardFlight
{
    private const float DecoyLateralSpacing = 700f;
    private const float DecoyRankSpacing = 350f;
    private const float DecoyTrailSpacing = 250f;
    private const float DecoyTerrainClearance = 200f;
    private float originalRadarSignature;
    private bool copiedRadarSignature;

    private bool CoverDrone(GlobalPosition pos)
    {
        int left = RemoraArcher.Left(archerFired);
        FactionHQ faction = missile.NetworkHQ;
        if (!manta && left > 0 && faction != null)
        {
            ThreatScan.Inbound(launcher, inbound);
            Missile closest = null;
            float closestRange = RemoraArcher.DefendRange;
            foreach (Missile threat in inbound)
            {
                if (!Hostile(threat, faction) || DroneOrders.Claimed(threat, missile) ||
                    !faction.TryGetKnownPosition(threat, out GlobalPosition known)) continue;
                float range = FastMath.Distance(pos, known);
                if (range > closestRange) continue;
                closest = threat;
                closestRange = range;
            }

            if (closest != null) return EngageDrone(pos, closest, RemoraPhase.Engage, left, gunReady: false);
        }

        EscortDrone();
        return false;
    }

    private bool RadarDecoyDrone(GlobalPosition pos)
    {
        EscortDrone();
        float radarSignature = launcher.RCS;
        if (float.IsFinite(radarSignature) && radarSignature >= 0f)
        {
            if (!copiedRadarSignature)
            {
                originalRadarSignature = missile.RCS;
                copiedRadarSignature = true;
            }
            missile.RCS = radarSignature;
        }

        Vector3 forward = Vector3.ProjectOnPlane(launcher.transform.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.1f) forward = bearing;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        int rank = slot / 2;
        float side = slot % 2 == 0 ? 1f : -1f;
        GlobalPosition station = launcher.GlobalPosition()
            + right * (side * (DecoyLateralSpacing + rank * DecoyRankSpacing))
            - forward * ((rank + 1) * DecoyTrailSpacing);
        station.y = Mathf.Max(station.y, pos.y - missile.radarAlt + DecoyTerrainClearance);
        FlyDroneStation(pos, station, forward);
        return true;
    }

    internal void RestoreDroneRadarSignature()
    {
        if (!copiedRadarSignature) return;
        copiedRadarSignature = false;
        if (missile != null) missile.RCS = originalRadarSignature;
    }
}
