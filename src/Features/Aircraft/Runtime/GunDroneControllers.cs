using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class GlaiveDrone : MonoBehaviour
{
    private const float PlanSeconds = .2f;
    private const float HudSeconds = .2f;
    internal static readonly HashSet<GlaiveDrone> Active=new HashSet<GlaiveDrone>();
    private static readonly HashSet<int> RigRejected=new HashSet<int>();
    internal static void ResetScene() { Active.Clear(); RigRejected.Clear(); }
    private Missile missile;
    private Gun gun;
    private Transform visual,yaw,pitch,muzzle,propeller,wingL,wingR;
    private Quaternion visualRest,yawRest,pitchRest,propellerRest,wingLRest,wingRRest;
    private Vector2 rest;
    private BulletSim bullets;
    private Unit objectiveUnit, target, lastOrder, lased;
    private FactionHQ markedBy;
    private readonly List<Unit> groundContacts = new List<Unit>();
    private GlobalPosition objective,centre;
    private Vector3 departureDirection;
    private float enteredOrbit,departedAt,nextPlan,nextShot,nextSnapshot,nextSurvey;
    private float yawAngle,pitchAngle,desiredYaw,desiredPitch,bank;
    private uint shots,seenShots;
    private bool hasSnapshot,configured;
    private int spotted, surveyCursor;
    private ParticleSystem[] flashes;
    private string hudKey;
    private float nextHud;
    public GlaivePhase Phase { get; private set; }

    public float Slide { get; private set; }
    public int RoundsLeft => GlaiveProfile.Rounds-(int)shots;
    internal Transform PilotMuzzle => gun != null ? muzzle : null;
    public GlobalPosition Centre => centre;
    public float BankAngle => bank;

    public static GlaiveDrone Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Gunship) return null;
        if (missile.TryGetComponent<GlaiveDrone>(out var old)) return old;
        int id=missile.GetInstanceID();
        if (RigRejected.Contains(id)) return null;
        Transform visual=missile.transform.Find("VanguardVisual");
        var gun=missile.GetComponentInChildren<Gun>(true);
        if (visual == null || gun == null)
        {
            RigRejected.Add(id);
            Plugin.Logger?.LogWarning("[Vanguard] GLAIVE-2S has no visual or gun");
            return null;
        }
        var drone=missile.gameObject.AddComponent<GlaiveDrone>();
        drone.missile=missile; drone.gun=gun; drone.visual=visual; drone.visualRest=visual.localRotation;
        Transform breech=null;
        foreach (Transform part in visual.GetComponentsInChildren<Transform>(true))
            switch (part.name)
            {
                case "GunYaw": drone.yaw=part; break;
                case "GunPitch": drone.pitch=part; break;
                case "GlaiveMuzzle": drone.muzzle=part; break;
                case "GlaiveBreech": breech=part; break;
                case "Propeller": drone.propeller=part; break;
                case "WingL": drone.wingL=part; break;
                case "WingR": drone.wingR=part; break;
            }
        if (drone.muzzle == null)
        {
            drone.muzzle=new GameObject("GlaiveMuzzle").transform;
            drone.muzzle.SetParent(missile.transform,false);
            drone.muzzle.localPosition=new Vector3(-.4f,-.15f,0f);
            Plugin.Logger?.LogWarning("[Vanguard] GLAIVE-2S rig has no GlaiveMuzzle; firing from the hull");
        }
        Vector3 barrel=breech != null ? drone.muzzle.position-breech.position : missile.transform.forward;
        drone.rest=GlaiveProfile.GunAngles(missile.transform.InverseTransformDirection(barrel.normalized));
        drone.yawAngle=drone.desiredYaw=drone.rest.x; drone.pitchAngle=drone.desiredPitch=drone.rest.y;
        if (drone.yaw != null) drone.yawRest=drone.yaw.localRotation;
        if (drone.pitch != null) drone.pitchRest=drone.pitch.localRotation;
        if (drone.propeller != null) drone.propellerRest=drone.propeller.localRotation;
        if (drone.wingL != null) drone.wingLRest=drone.wingL.localRotation;
        if (drone.wingR != null) drone.wingRRest=drone.wingR.localRotation;
        drone.Wings();
        gun.AttachToUnit(missile); gun.ForceServerAuthority=true;
        drone.flashes=gun.muzzleParticles;
        if (drone.flashes != null) foreach (var flash in drone.flashes)
            if (flash != null) flash.transform.localScale*=.35f;
        missile.onDisableUnit += drone.ReleaseDesignation;
        Active.Add(drone);
        return drone;
    }

    public void Configure(Unit requested,GlobalPosition aim)
    {
        if (!missile.IsServer || configured) return;
        configured=true; objective=centre=aim;
        lastOrder = Order();
        objectiveUnit = GroundHostile(lastOrder) ? lastOrder : GroundHostile(requested) ? requested : null;

        if (objectiveUnit != null) objective=centre=objectiveUnit.GlobalPosition();
        else if (LandingZones.TryGet(missile.owner, out GlobalPosition mark)) objective = centre = mark;
        Phase=GlaivePhase.Launch;
    }

    public void TickHost()
    {
        if (!configured || !missile.IsServer || missile.disabled) return;
        float age=missile.timeSinceSpawn;
        if (Time.time >= nextPlan) { nextPlan=Time.time+PlanSeconds; Plan(age); if (missile.disabled) return; Aim(); }
        Pose(Time.fixedDeltaTime,true);
        if (Phase == GlaivePhase.Orbit)
        {
            if (Time.time >= nextSurvey) Survey();
            if (RoundsLeft > 0 && Time.time >= nextShot && GlaiveProfile.Burst(Time.time-enteredOrbit)) TryFire();
        }
        if (Time.time >= nextSnapshot) { nextSnapshot=Time.time+.2f; Publish(); }
    }

    private void Plan(float age)
    {
        GlobalPosition here=missile.GlobalPosition();
        missile.UpdateRadarAlt();
        if (GlaiveProfile.Crashing(missile.radarAlt,age)) { missile.Detonate(Vector3.up,false,false); return; }
        Designate();
        if (TryPosition(objectiveUnit,out GlobalPosition seen)) objective=seen;
        if (Phase == GlaivePhase.Orbit && GlaiveProfile.Retire(Time.time-enteredOrbit)) Depart();
        if (Phase == GlaivePhase.Depart)
        {
            GlobalPosition exit=here+departureDirection*1400f; exit.y=here.y+100f;
            missile.SetThrottle(.7f); missile.SetAimpoint(exit,Vector3.zero);
            if (Time.time-departedAt > 8f) missile.Detonate(Vector3.up,false,false);
            return;
        }
        if (age < GlaiveProfile.LaunchSeconds)
        {
            GlobalPosition climb=objective; climb.y=Mathf.Max(objective.y+GlaiveProfile.Height((objective-here).magnitude),here.y+80f);
            missile.SetThrottle(1f); missile.SetAimpoint(climb,Vector3.zero);
            return;
        }
        if (Phase == GlaivePhase.Launch) Phase=GlaivePhase.Ingress;
        Vector3 toObjective=objective-here;
        float flat=new Vector2(toObjective.x,toObjective.z).magnitude;
        if (Phase == GlaivePhase.Ingress && GlaiveProfile.Capture(flat,missile.radarAlt,age,missile.speed))
        {
            Phase=GlaivePhase.Orbit; centre=objective; enteredOrbit=Time.time;
        }
        missile.SetThrottle(GlaiveProfile.Throttle(missile.speed));
        if (Phase == GlaivePhase.Orbit)
        {
            centre+=GlaiveProfile.SlideStep(objective-centre,PlanSeconds);
            Vector3 left=objective-centre; Slide=new Vector2(left.x,left.z).magnitude;
            GlobalPosition waypoint=here+GlaiveProfile.OrbitOffset(here-centre,missile.transform.forward);
            waypoint.y=Mathf.Max(centre.y+GlaiveProfile.OrbitHeight,here.y-missile.radarAlt+GlaiveProfile.MinOrbitAgl);
            missile.SetAimpoint(waypoint,Vector3.zero);
        }
        else
        {
            GlobalPosition ingress=objective; ingress.y=objective.y+GlaiveProfile.Height(flat);
            missile.SetAimpoint(ingress,Vector3.zero);
        }
    }

    private void Depart()
    {
        Phase=GlaivePhase.Depart; departedAt=Time.time; Slide=0f;
        ReleaseDesignation(missile);
        spotted = 0;
        departureDirection=Vector3.ProjectOnPlane(missile.transform.forward,Vector3.up).normalized;
    }

    private Unit Order()
    {
        Unit launcher=missile.owner;
        Unit order=DroneOrders.StrikeTarget(launcher);
        if (order == null && launcher is Aircraft aircraft && aircraft.Player == null && aircraft.pilots != null &&
            aircraft.pilots.Length > 0 && aircraft.pilots[0] != null && aircraft.pilots[0].currentState is AIPilotCombatModes combat)
            order=GameAccess.GetAiCurrentTarget(combat);
        return order;
    }

    private void Designate()
    {
        Unit order=Order();
        if (order == lastOrder) return;
        lastOrder=order;
        objectiveUnit = GroundHostile(order) ? order : null;
        if (objectiveUnit != null) objective = objectiveUnit.GlobalPosition();
    }

    private bool Hostile(Unit unit) => unit != null && unit.definition != null && !unit.disabled &&
        missile.NetworkHQ != null && unit.NetworkHQ != null && unit.NetworkHQ != missile.NetworkHQ;
    private bool GroundHostile(Unit unit) => Hostile(unit) && !(unit is Aircraft) && !(unit is Missile);

    private bool TryPosition(Unit unit,out GlobalPosition position)
    {
        position=default;
        if (!Hostile(unit)) return false;
        if (missile.NetworkHQ.TryGetKnownPosition(unit,out position)) return true;
        position=unit.GlobalPosition();
        return FastMath.InRange(position,missile.GlobalPosition(),GlaiveProfile.GunRange+300f);
    }

    private bool TryAimpoint(Unit unit,out GlobalPosition aim)
    {
        if (!TryPosition(unit,out aim)) return false;
        Vector3 fromCentre=aim-centre; fromCentre.y=0f;
        if (fromCentre.magnitude > GlaiveProfile.Reach) return false;
        aim+=Vector3.up*Mathf.Clamp(unit.definition.height*.4f,.4f,3f);
        return true;
    }

    private bool ClearAimpoint(Unit unit, out GlobalPosition aim)
    {
        if (!TryAimpoint(unit, out aim)) return false;
        Vector3 from = muzzle.position;
        Vector3 to = aim.ToLocalPosition();
        Vector3 line = (to - from).normalized;
        return !Physics.Linecast(from + line * .15f, to - line * .4f, (int)PhysicsLayers.StaticsMask);
    }

    private void Survey()
    {
        FactionHQ faction = missile.NetworkHQ;
        spotted = 0;
        nextSurvey = Time.time + GlaiveProfile.SurveyInterval;
        if (faction == null) return;
        Vector3 eyePoint = missile.transform.position;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(centre, GlaiveProfile.SurveyRadius, groundContacts);
        int count = groundContacts.Count;
        int scanned = 0;
        for (; scanned < count && spotted < GlaiveProfile.SurveyCap; scanned++)
        {
            Unit candidate = groundContacts[(surveyCursor + scanned) % count];
            if (!GroundHostile(candidate)) continue;
            Vector3 offset = candidate.GlobalPosition() - centre;
            float flatRange = offset.x * offset.x + offset.z * offset.z;
            if (!GlaiveProfile.MaySurvey(flatRange, candidate is GroundVehicle, candidate is Ship) ||
                !candidate.LineOfSight(eyePoint, 1000f)) continue;
            faction.RpcUpdateTrackingInfo(candidate.persistentID);
            spotted++;
        }
        surveyCursor = count > 0 ? (surveyCursor + scanned) % count : 0;
    }

    private void UpdateDesignation()
    {
        Unit candidate = objectiveUnit;
        FactionHQ faction = missile.NetworkHQ;
        GlobalPosition here = missile.GlobalPosition();
        if (Phase != GlaivePhase.Orbit || faction == null || !GroundHostile(candidate) ||
            !FastMath.InRange(here, candidate.GlobalPosition(), GlaiveProfile.DesignationRange) ||
            !candidate.LineOfSight(missile.transform.position, 1000f)) candidate = null;
        SetDesignation(candidate, faction);
    }

    private void SetDesignation(Unit candidate, FactionHQ faction)
    {
        if (ReferenceEquals(candidate, lased) && (candidate == null || faction == markedBy)) return;
        ReleaseDesignation(missile);
        if (candidate == null || faction == null) return;
        lased = candidate;
        markedBy = faction;
        markedBy.UpdateLasedState(lased, true);
        lased.onDisableUnit += ReleaseDesignation;
    }

    private void ReleaseDesignation(Unit _)
    {
        if (!ReferenceEquals(lased, null))
        {
            lased.onDisableUnit -= ReleaseDesignation;
            if (markedBy != null) markedBy.UpdateLasedState(lased, false);
        }
        lased = null;
        markedBy = null;
    }

    private Vector3 Solution(Vector3 to)
    {
        float travel=Mathf.Clamp(to.magnitude/gun.info.muzzleVelocity,0f,2f);
        Vector3 velocity=target != null && target.rb != null ? target.rb.velocity : Vector3.zero;
        return (to+(velocity-missile.rb.velocity)*travel-Physics.gravity*(.5f*travel*travel)).normalized;
    }

    private Quaternion Frame() => missile.transform.rotation*Quaternion.AngleAxis(bank,Vector3.forward);

    private void Aim()
    {
        UpdateDesignation();
        if (Phase != GlaivePhase.Orbit) { desiredYaw=rest.x; desiredPitch=rest.y; return; }
        GlobalPosition from=muzzle.position.ToGlobalPosition();
        target = objectiveUnit;
        Vector3 dir = ClearAimpoint(target, out GlobalPosition aim) ? Solution(aim - from) : (centre - from).normalized;
        Vector2 angles=GlaiveProfile.ClampGun(GlaiveProfile.GunAngles(Quaternion.Inverse(Frame())*dir));
        desiredYaw=angles.x; desiredPitch=angles.y;
    }

    private void TryFire()
    {
        nextShot=Time.time+.1f;
        if (!ClearAimpoint(target, out GlobalPosition aim)) return;
        Vector3 to=aim-muzzle.position.ToGlobalPosition();
        if (!GlaiveProfile.CanFire(to.magnitude,-to.y,missile.speed,Vector3.Dot(muzzle.forward,Solution(to)))) return;
        FireRound(target);
    }

    internal void TickPiloted(bool trigger, Unit marked)
    {
        ReleaseDesignation(missile);
        spotted = 0;
        Vector2 pilotAim = GlaiveProfile.ClampGun(rest);
        desiredYaw = pilotAim.x;
        desiredPitch = pilotAim.y;
        Pose(Time.fixedDeltaTime, true);
        if (trigger && gun != null && RoundsLeft > 0 && Time.time >= nextShot) FireRound(marked);
        if (Time.time >= nextSnapshot) { nextSnapshot = Time.time + .2f; Publish(); }
    }

    private void FireRound(Unit aim)
    {
        Fire(aim); shots++; gun.ammo=RoundsLeft;
        missile.rb.AddForceAtPosition(-muzzle.forward*GlaiveProfile.RecoilImpulse,muzzle.position,ForceMode.Impulse);
        nextShot=Time.time+GlaiveProfile.ShotInterval;
    }

    private void Pose(float dt,bool slew)
    {
        if (slew)
        {
            yawAngle=Mathf.MoveTowardsAngle(yawAngle,desiredYaw,GlaiveProfile.AimRate*dt);
            pitchAngle=Mathf.MoveTowards(pitchAngle,desiredPitch,GlaiveProfile.AimRate*dt);
        }
        Quaternion frame=Frame();
        Vector3 up=frame*Vector3.up;
        Vector3 right=Quaternion.AngleAxis(yawAngle,up)*(frame*Vector3.right);
        if (yaw != null) yaw.localRotation=Quaternion.AngleAxis(yawAngle-rest.x,yaw.parent.InverseTransformDirection(up))*yawRest;
        if (pitch != null) pitch.localRotation=Quaternion.AngleAxis(pitchAngle-rest.y,pitch.parent.InverseTransformDirection(right))*pitchRest;
        Vector3 actual=frame*GlaiveProfile.Barrel(yawAngle,pitchAngle);
        muzzle.rotation=Quaternion.LookRotation(actual,up);
    }

    private void Fire(Unit at)
    {
        gun.ShotSound();
        if (flashes != null) foreach (var flash in flashes) if (flash != null)
        {
            flash.transform.SetPositionAndRotation(muzzle.position,muzzle.rotation);
            if (flash.TryGetComponent<ParticleSystemRenderer>(out var renderer)) renderer.enabled=true;
            flash.Play();
        }
        if (bullets == null) bullets=BulletSim.Create(missile,gun,null);

        bullets.AddBullet(muzzle,missile.rb.velocity+muzzle.forward*gun.info.muzzleVelocity,6f,2f,true,.7f,
            new Color(1f,.6f,.25f),0f,at);
    }

    private void Publish() { if (NetHub.Live != null) NetHub.Live.Broadcast(new GlaiveState
    {
        Protocol = GlaiveNet.ProtocolVersion, MissileId = missile.persistentID.Id, Phase = (byte)Phase,
        Yaw = yawAngle, Pitch = pitchAngle, Shots = shots, Slide = Slide,
        Spotted = (byte)spotted, LasedId = lased != null ? lased.persistentID.Id : 0u
    }, excludeLocalPlayer: true); }

    public void Receive(GlaiveState state)
    {
        if (missile.IsServer || state.Phase > (byte)GlaivePhase.Depart || !float.IsFinite(state.Yaw) ||
            !float.IsFinite(state.Pitch) || !float.IsFinite(state.Slide)) return;
        Phase=(GlaivePhase)state.Phase; Slide=Mathf.Clamp(state.Slide,0f,50000f);
        desiredYaw=Mathf.Clamp(state.Yaw,-180f,180f); desiredPitch=Mathf.Clamp(state.Pitch,-90f,90f);
        spotted = Mathf.Min(state.Spotted, GlaiveProfile.SurveyCap);
        Unit mark = Phase == GlaivePhase.Orbit && state.LasedId != 0 &&
            UnitRegistry.TryGetUnit(new PersistentID { Id = state.LasedId }, out Unit tracked) && GroundHostile(tracked)
            ? tracked : null;
        SetDesignation(mark, missile.NetworkHQ);
        if (hasSnapshot && state.Shots > seenShots)
            for (uint i=0;i<System.Math.Min(state.Shots-seenShots,5u);i++) Fire(null);
        seenShots=System.Math.Max(seenShots,state.Shots); shots=seenShots; hasSnapshot=true;
    }

    private void LateUpdate()
    {
        if (missile == null || missile.disabled) return;
        bank=Mathf.MoveTowards(bank,GlaiveProfile.Bank(Phase),GlaiveProfile.BankRate*Time.deltaTime);
        visual.localRotation=Quaternion.AngleAxis(bank,Vector3.forward)*visualRest;
        Pose(Time.deltaTime,!missile.IsServer);
        Wings();
        if (propeller != null)
        {
            Vector3 axis=propeller.parent.InverseTransformDirection(missile.transform.forward);
            propeller.localRotation=Quaternion.AngleAxis(Mathf.Max(0f,missile.timeSinceSpawn-GlaiveProfile.LaunchSeconds)*3600f,axis)*propellerRest;
        }

        if (Time.unscaledTime >= nextHud)
        {
            nextHud=Time.unscaledTime+HudSeconds;
            if (missile.persistentID.Id != 0 && GameManager.GetLocalAircraft(out Aircraft me) && me != null && missile.owner == me)
                Glaive2sHud.Show(hudKey ??= missile.persistentID.Id.ToString(), Phase, RoundsLeft, Slide,
                    spotted, lased != null);
        }
    }

    private void Wings()
    {
        float fold=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.3f,1.2f,missile.timeSinceSpawn));
        if (wingL != null) wingL.localRotation=Quaternion.AngleAxis(-90f*fold,wingL.parent.InverseTransformDirection(missile.transform.up))*wingLRest;
        if (wingR != null) wingR.localRotation=Quaternion.AngleAxis(90f*fold,wingR.parent.InverseTransformDirection(missile.transform.up))*wingRRest;
    }

    private void OnDestroy()
    {
        if (!ReferenceEquals(missile, null)) missile.onDisableUnit -= ReleaseDesignation;
        ReleaseDesignation(missile);
        Active.Remove(this);
    }
}

internal sealed partial class VanguardFlight
{
    private SentinelDrone sentinel;

    private void InitSentinel(Unit requested)
    {
        sentinel = SentinelDrone.Attach(missile);
        if (sentinel != null) sentinel.Configure(requested, bearing);
    }

    private void TickSentinel()
    {
        if (sentinel == null) Detonate();
        else sentinel.TickHost();
    }
}

internal sealed partial class SentinelDrone : MonoBehaviour
{
    private static readonly string[] ArmNames = { "ArmFL", "ArmFR", "ArmRL", "ArmRR" };
    private static readonly string[] RotorNames = { "RotorFL", "RotorFR", "RotorRL", "RotorRR" };

    private static bool soundBroken;
    private Missile missile;
    private Gun gun;
    private BulletSim bullets;
    private ParticleSystem[] flashes;
    private Transform yaw, pitch, muzzle;
    private Quaternion yawRest, pitchRest;
    private readonly Transform[] arms = new Transform[4], rotors = new Transform[4];
    private readonly Quaternion[] armRest = new Quaternion[4], rotorRest = new Quaternion[4];
    private readonly Vector3[] armAxis = new Vector3[4], rotorAxis = new Vector3[4];
    private readonly float[] armSwing = new float[4], rotorAngle = new float[4];

    public SentinelPhase Phase { get; private set; }
    public int Rounds { get; private set; } = SentinelProfile.Rounds;
    internal Transform PilotMuzzle => gun != null ? muzzle : null;
    private uint shots, seenShots;
    private bool configured, hasSnapshot;
    private Unit launchTarget, designated, engaged;
    private GlobalPosition launchPos, hold, desired;
    private float groundY, dwell, hoverTime, holdRange, hoverLeft = SentinelProfile.HoverSeconds;
    private float nextPlan, nextScan, nextShot, nextSnapshot, gazeYaw;
    private float deployAt = -1f, dropAt = -1f;
    private float yawAngle, pitchAngle, desiredYaw, desiredPitch;
    private Vector3 aimDir = Vector3.forward;

    public static SentinelDrone Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || VanguardKeys.RoleOf(missile.definition.jsonKey) != VanguardRole.Sentinel) return null;
        if (missile.TryGetComponent<SentinelDrone>(out var old)) return old;
        var drone = missile.gameObject.AddComponent<SentinelDrone>();
        drone.missile = missile;
        drone.Rig(missile.transform.Find("VanguardVisual"));
        drone.gun = missile.GetComponentInChildren<Gun>(true);
        if (drone.gun != null)
        {
            drone.gun.AttachToUnit(missile);
            drone.gun.ForceServerAuthority = true;
            drone.flashes = drone.gun.muzzleParticles;
            if (drone.flashes != null) foreach (var flash in drone.flashes)
                if (flash != null) flash.transform.localScale *= .3f;
        }
        else Plugin.Logger?.LogWarning("[Vanguard] SENTINEL has no gun (stale bundle?) - it will hover unarmed");
        return drone;
    }

    private void Rig(Transform visual)
    {
        Transform root = missile.transform;
        var found = new Dictionary<string, Transform>();
        if (visual != null)
            foreach (Transform part in visual.GetComponentsInChildren<Transform>(true))
                if (!found.ContainsKey(part.name)) found[part.name] = part;
        found.TryGetValue("TurretYaw", out yaw);
        found.TryGetValue("TurretPitch", out pitch);
        found.TryGetValue("Muzzle", out muzzle);
        if (yaw != null) yawRest = yaw.localRotation;
        if (pitch != null) pitchRest = pitch.localRotation;
        if (muzzle == null)
        {
            muzzle = new GameObject("SentinelMuzzle").transform;
            muzzle.SetParent(pitch != null ? pitch : yaw != null ? yaw : root, false);
        }
        for (int i = 0; i < 4; i++)
        {
            found.TryGetValue(ArmNames[i], out arms[i]);
            found.TryGetValue(RotorNames[i], out rotors[i]);
            if (rotors[i] != null)
            {
                rotorRest[i] = rotors[i].localRotation;
                rotorAxis[i] = rotors[i].parent.InverseTransformDirection(root.up);
            }
            if (arms[i] == null) continue;
            armRest[i] = arms[i].localRotation;
            armAxis[i] = arms[i].parent.InverseTransformDirection(root.up);

            bool front = ArmNames[i][3] == 'F';
            Vector3 tip = Vector3.ProjectOnPlane(rotors[i] != null ? rotors[i].position - arms[i].position : Vector3.zero, root.up);
            if (tip.sqrMagnitude < 1e-4f) tip = front ? -root.forward : root.forward;
            armSwing[i] = Vector3.SignedAngle(tip, ArmNames[i][4] == 'L' ? -root.right : root.right, root.up);
        }
        if (visual == null || yaw == null || pitch == null || arms[0] == null || rotors[0] == null)
            Plugin.Logger?.LogWarning("[Vanguard] SENTINEL rig incomplete (yaw=" + (yaw != null) + " pitch=" + (pitch != null) +
                " arms=" + (arms[0] != null) + " rotors=" + (rotors[0] != null) + ")");
    }

    public void Configure(Unit requested, Vector3 bearing)
    {
        if (!missile.IsServer || configured) return;
        configured = true;
        launchTarget = requested;
        launchPos = missile.GlobalPosition();
        bool hasStation = requested != null;
        Vector3 toStation = hasStation ? Known(requested) - launchPos : Vector3.zero;
        if (!hasStation && LandingZones.TryGet(missile.owner, out GlobalPosition mark))
        {
            toStation = mark - launchPos;
            hasStation = true;
        }
        hold = desired = launchPos + SentinelProfile.ParkOffset(toStation, hasStation, bearing);
        Phase = SentinelPhase.Launch;
    }

    public void TickHost()
    {
        if (!configured || !missile.IsServer || missile.disabled) return;
        float now = Time.time, dt = Time.fixedDeltaTime;
        if (now >= nextPlan)
        {
            nextPlan = now + .2f;
            Plan(now);
            if (missile.disabled) return;
        }
        if (Phase == SentinelPhase.Brake || Phase == SentinelPhase.Hover) Hold(dt);
        else if (Phase == SentinelPhase.Drop && !missile.rb.useGravity) missile.rb.AddForce(Physics.gravity, ForceMode.Acceleration);
        if (Phase == SentinelPhase.Hover)
        {
            hoverTime += dt;
            if (now >= nextScan)
            {
                nextScan = now + .5f;
                Scan();
            }
            Aim();
        }
        else desiredYaw = desiredPitch = 0f;
        Pose(dt);
        if (Phase == SentinelPhase.Hover) TryFire(now);
        hoverLeft = SentinelProfile.HoverSeconds - hoverTime;
        if (now >= nextSnapshot)
        {
            nextSnapshot = now + .2f;
            Publish();
        }
    }

    private void Plan(float now)
    {
        missile.UpdateRadarAlt();
        GlobalPosition here = missile.GlobalPosition();
        groundY = here.y - missile.radarAlt;
        if (Phase == SentinelPhase.Drop)
        {
            missile.SetThrottle(0f);
            if (missile.radarAlt <= 8f || now - dropAt >= SentinelProfile.DropFuse) missile.Detonate(Vector3.up, false, false);
            return;
        }
        if (missile.timeSinceSpawn > 5f && missile.radarAlt <= 15f)
        {
            missile.Detonate(Vector3.up, false, false);
            return;
        }
        Track();
        if (Phase <= SentinelPhase.Ingress) hold = desired;
        Vector3 toHold = hold - here;
        holdRange = new Vector2(toHold.x, toHold.z).magnitude;
        if (Phase == SentinelPhase.Brake)
        {
            Vector3 v = missile.rb.velocity;
            dwell = SentinelProfile.NextDwell(dwell, holdRange, new Vector2(v.x, v.z).magnitude, .2f);
        }
        SentinelPhase next = SentinelProfile.Next(Phase, missile.timeSinceSpawn, holdRange, dwell, Rounds, hoverTime);
        if (next != Phase) Enter(next, now);
        switch (Phase)
        {
            case SentinelPhase.Launch:
                missile.SetThrottle(1f);
                AimAt(hold, Mathf.Max(here.y, groundY + SentinelProfile.HoverHeight));
                break;
            case SentinelPhase.Ingress:
                missile.SetThrottle(SentinelProfile.Throttle(missile.speed));
                AimAt(hold, groundY + SentinelProfile.HoverHeight);
                break;
            default:
                missile.SetThrottle(0f);
                AimLevel(here);
                break;
        }
    }

    private void Enter(SentinelPhase next, float now)
    {
        Mark(next, now);
        if (next == SentinelPhase.Hover)
        {
            Vector3 f = missile.transform.forward;
            gazeYaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }
        else if (next == SentinelPhase.Drop)
        {
            engaged = null;
        }
        nextSnapshot = 0f;
    }

    private void Mark(SentinelPhase next, float now)
    {
        if (next >= SentinelPhase.Brake && deployAt < 0f) deployAt = now;
        if (next == SentinelPhase.Drop && dropAt < 0f) dropAt = now;
        Phase = next;
    }

    private void Track()
    {
        Unit launcher = missile.owner;
        Unit d = Alive(DroneOrders.StrikeTarget(launcher));
        if (d == null && launcher is Aircraft ai && ai.Player == null && ai.weaponManager != null)
        {
            List<Unit> targets = ai.weaponManager.GetTargetList();
            if (targets != null && targets.Count > 0) d = Alive(targets[0]);
        }
        if (d == null) d = Alive(launchTarget);
        if (d == null) return;
        if (d != designated)
        {
            designated = d;
        }
        desired = launchPos + SentinelProfile.ParkOffset(Known(d) - launchPos, true, Vector3.zero);
    }

    private static Unit Alive(Unit unit) => unit != null && !unit.disabled ? unit : null;

    private GlobalPosition Known(Unit unit) =>
        missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(unit, out GlobalPosition known) ? known : unit.GlobalPosition();

    private void Hold(float dt)
    {
        hold += SentinelProfile.Slide(desired - hold, dt);
        GlobalPosition here = missile.GlobalPosition();
        Vector3 toHold = hold - here;
        toHold.y = groundY + SentinelProfile.HoverHeight - here.y;
        Rigidbody rb = missile.rb;
        Vector3 accel = SentinelProfile.HoldAccel(toHold, rb.velocity);
        if (rb.useGravity) accel -= Physics.gravity;
        rb.AddForce(accel, ForceMode.Acceleration);
    }

    private void AimAt(GlobalPosition point, float altitude)
    {
        point.y = altitude;
        missile.SetAimpoint(point, Vector3.zero);
    }

    private void AimLevel(GlobalPosition here)
    {
        Vector3 v = missile.rb.velocity;
        Vector3 flat = new Vector3(v.x, 0f, v.z);
        Vector3 dir;
        if (Phase == SentinelPhase.Brake && flat.magnitude > 8f) dir = flat.normalized;
        else
        {
            if (Phase == SentinelPhase.Hover) gazeYaw += SentinelProfile.GazeRate * .2f;
            dir = Quaternion.Euler(0f, gazeYaw, 0f) * Vector3.forward;
        }
        AimAt(here + dir * 300f, here.y);
    }

    private void Scan()
    {
        if (engaged != null && engaged.disabled)
        {
            engaged = null;
        }
        FactionHQ own = missile.NetworkHQ;
        if (own == null) return;
        GlobalPosition here = missile.GlobalPosition();
        Vector3 myVel = missile.rb.velocity;
        Unit best = null;
        float bestTti = float.MaxValue, currentTti = float.MaxValue;

        List<Unit> units = UnitRegistry.allUnits;
        for (int i = 0; i < units.Count; i++)
        {
            Unit u = units[i];
            if (u == null || u.disabled || u == missile || u.NetworkHQ == null || u.NetworkHQ == own) continue;
            Vector3 to = u.GlobalPosition() - here;
            float d = to.magnitude;
            if (d > SentinelProfile.GunRange || d < SentinelProfile.GunMinRange) continue;
            if (!SentinelProfile.InArc(Mathf.Asin(Mathf.Clamp(to.y / d, -1f, 1f)) * Mathf.Rad2Deg)) continue;
            float tti;
            if (u is Missile m)
            {
                if (!UnitRegistry.TryGetUnit(m.targetID, out Unit victim) || victim == null || victim.NetworkHQ != own) continue;
                if (!SentinelProfile.Engageable(false, m.speed, 0f, true, FastMath.Distance(victim.GlobalPosition(), here))) continue;
                tti = SentinelProfile.TimeToImpact(FastMath.Distance(victim.GlobalPosition(), m.GlobalPosition()), m.speed);
            }
            else if (u is Aircraft a)
            {
                if (!SentinelProfile.Engageable(true, a.speed, a.radarAlt, false, 0f)) continue;
                Vector3 rel = (a.rb != null ? a.rb.velocity : Vector3.zero) - myVel;
                tti = SentinelProfile.TimeToImpact(d, -Vector3.Dot(rel, to / d));
            }
            else continue;
            if (u == engaged) currentTti = tti;
            if (tti < bestTti)
            {
                bestTti = tti;
                best = u;
            }
        }
        if (best == null)
        {
            engaged = null;
            return;
        }
        if (best == engaged || (currentTti < float.MaxValue && !SentinelProfile.Replaces(currentTti, bestTti))) return;
        engaged = best;
    }

    private void Aim()
    {
        if (engaged == null || engaged.disabled) return;
        Vector3 to = engaged.GlobalPosition() - muzzle.position.ToGlobalPosition();
        Vector3 rel = (engaged.rb != null ? engaged.rb.velocity : Vector3.zero) - missile.rb.velocity;
        aimDir = SentinelProfile.Lead(to, rel, gun != null ? gun.info.muzzleVelocity : 1100f, Physics.gravity).normalized;
        Vector2 angles = SentinelProfile.Angles(missile.transform.InverseTransformDirection(aimDir));
        desiredYaw = angles.x;
        desiredPitch = Mathf.Clamp(angles.y, SentinelProfile.PitchMin, SentinelProfile.PitchMax);
    }

    private void TryFire(float now)
    {
        if (gun == null || engaged == null || engaged.disabled || now < nextShot) return;
        Vector3 to = engaged.transform.position - muzzle.position;
        float pitchDeg = SentinelProfile.Angles(missile.transform.InverseTransformDirection(aimDir)).y;
        bool visible = !Physics.Linecast(muzzle.position + aimDir * .5f, engaged.transform.position - to.normalized * 3f, (int)PhysicsLayers.StaticsMask);
        if (!SentinelProfile.CanFire(to.magnitude, pitchDeg, Vector3.Dot(muzzle.forward, aimDir), visible, Spin(now), Rounds)) return;
        FireRound(now);
    }

    internal void TickPiloted(bool trigger, Unit marked)
    {
        engaged = marked;
        desiredYaw = desiredPitch = 0f;
        Pose(Time.fixedDeltaTime);
        float now = Time.time;
        if (trigger && gun != null && Rounds > 0 && now >= nextShot) FireRound(now);
        if (now >= nextSnapshot) { nextSnapshot = now + .2f; Publish(); }
    }

    private void FireRound(float now)
    {
        Fire(shots % SentinelProfile.BurstRounds == 0);
        Rounds--;
        shots++;
        gun.ammo = Rounds;
        nextShot = now + SentinelProfile.ShotDelay(shots);
    }

    private void Fire(bool sound)
    {
        if (sound && !soundBroken && gun != null)
            try { gun.ShotSound(); }
            catch (System.Exception ex) { soundBroken = true; ModLog.WarnOnce("SentinelFlight.ShotSound", ex); }
        if (flashes != null) foreach (var flash in flashes) if (flash != null)
        {
            flash.transform.SetPositionAndRotation(muzzle.position, muzzle.rotation);
            if (flash.TryGetComponent<ParticleSystemRenderer>(out var renderer)) renderer.enabled = true;
            flash.Play();
        }
        if (bullets == null) bullets = BulletSim.Create(missile, gun, null);
        bullets.AddBullet(muzzle, missile.rb.velocity + muzzle.forward * gun.info.muzzleVelocity, SentinelProfile.Spread,
            SentinelProfile.BulletLife, true, .6f, new Color(1f, .55f, .2f), 0f, engaged);
    }

    private void Pose(float dt)
    {
        yawAngle = Mathf.MoveTowardsAngle(yawAngle, desiredYaw, SentinelProfile.YawRate * dt);
        pitchAngle = Mathf.MoveTowards(pitchAngle, desiredPitch, SentinelProfile.PitchRate * dt);
        Transform root = missile.transform;
        Vector3 up = root.up;
        Vector3 right = Quaternion.AngleAxis(yawAngle, up) * root.right;
        if (yaw != null) yaw.localRotation = Quaternion.AngleAxis(yawAngle, yaw.parent.InverseTransformDirection(up)) * yawRest;
        if (pitch != null) pitch.localRotation = Quaternion.AngleAxis(-pitchAngle, pitch.parent.InverseTransformDirection(right)) * pitchRest;
        Vector3 barrel = Quaternion.AngleAxis(-pitchAngle, right) * Quaternion.AngleAxis(yawAngle, up) * root.forward;
        muzzle.rotation = Quaternion.LookRotation(barrel, up);
    }

    private float Spin(float now)
    {
        if (deployAt < 0f) return 0f;
        float spin = SentinelProfile.Spin(now - deployAt);
        return dropAt < 0f ? spin : spin * Mathf.Clamp01(1f - (now - dropAt) / SentinelProfile.SpinDownSeconds);
    }

    private void Publish() { if (NetHub.Live != null) NetHub.Live.Broadcast(new SentinelState
    {
        Protocol = SentinelNet.ProtocolVersion, MissileId = missile.persistentID.Id, Phase = (byte)Phase,
        HoverLeft = (byte)Mathf.Clamp(Mathf.CeilToInt(hoverLeft), 0, 255), Yaw = yawAngle, Pitch = pitchAngle,
        Shots = shots, Rounds = (uint)Mathf.Max(Rounds, 0), TargetId = engaged != null ? engaged.persistentID.Id : 0u,
        Range = (uint)Mathf.Clamp(holdRange, 0f, 1e6f),
    }, excludeLocalPlayer: true); }

    public void Receive(SentinelState state)
    {
        if (missile.IsServer) return;
        if ((SentinelPhase)state.Phase != Phase) Mark((SentinelPhase)state.Phase, Time.time);
        Rounds = (int)state.Rounds;
        hoverLeft = state.HoverLeft;
        holdRange = state.Range;
        desiredYaw = state.Yaw;
        desiredPitch = Mathf.Clamp(state.Pitch, SentinelProfile.PitchMin, SentinelProfile.PitchMax);
        engaged = state.TargetId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = state.TargetId }, out Unit unit) ? unit : null;
        if (hasSnapshot && gun != null && state.Shots > seenShots)
            for (uint i = 0; i < System.Math.Min(state.Shots - seenShots, 4u); i++) Fire(i == 0);
        seenShots = System.Math.Max(seenShots, state.Shots);
        hasSnapshot = true;
    }

    private void OnDestroy() => ReleaseHud();
}

internal sealed partial class SentinelDrone
{
    private const string HudOwner = "vanguard.glaive2a";
    private const string HudChannel = "vg.glaive2a";
    private HudLineHandle line;
    private float nextHud;

    private void LateUpdate()
    {
        if (missile == null || missile.disabled)
        {
            ReleaseHud();
            return;
        }
        float now = Time.time, dt = Time.deltaTime;
        if (!missile.IsServer) Pose(dt);
        float unfold = Unfold(now), spin = Spin(now);
        for (int i = 0; i < 4; i++)
        {
            if (arms[i] != null) arms[i].localRotation = Quaternion.AngleAxis(armSwing[i] * unfold, armAxis[i]) * armRest[i];
            if (rotors[i] == null) continue;

            rotorAngle[i] = (rotorAngle[i] + SentinelProfile.RotorRate * spin * dt * (i == 0 || i == 3 ? 1f : -1f)) % 360f;
            rotors[i].localRotation = Quaternion.AngleAxis(rotorAngle[i], rotorAxis[i]) * rotorRest[i];
        }
        Hud(now);
    }

    private float Unfold(float now)
    {
        if (deployAt < 0f) return 0f;
        float unfold = SentinelProfile.Unfold(now - deployAt);
        return dropAt < 0f ? unfold : unfold * (1f - SentinelProfile.Unfold(now - dropAt));
    }

    private void Hud(float now)
    {
        if (now < nextHud) return;
        nextHud = now + .25f;
        if (!HudBus.Bound) return;
        if (!GameManager.GetLocalAircraft(out Aircraft me) || me == null || me.disabled || missile.owner != me)
        {
            ReleaseHud();
            return;
        }
        VanguardHudFeeds.DeclareChannel(HudChannel, "SENTINEL");
        line ??= VanguardHudFeeds.Acquire( HudOwner, HudChannel, missile.persistentID.Id.ToString());
        if (line == null) return;
        float hold = Mathf.Clamp01(hoverLeft / SentinelProfile.HoverSeconds);
        switch (Phase)
        {
            case SentinelPhase.Launch:
            case SentinelPhase.Ingress:
                line.Set(HudTone.Info, "SENTINEL ENROUTE", (holdRange / 1000f).ToString("F1") + " KM", 0f);
                break;
            case SentinelPhase.Brake:
                line.Set(HudTone.Info, "SENTINEL ROTORS UP", "BRAKING " + (holdRange / 1000f).ToString("F1") + " KM", Spin(now));
                break;
            case SentinelPhase.Hover:
                if (engaged != null && !engaged.disabled)
                    line.Set(HudTone.Caution, "SENTINEL ENGAGING " + Label(engaged), Rounds + " RDS", hold);
                else
                    line.Set(HudTone.Info, "SENTINEL ON STATION", Rounds + " RDS  " + Mathf.CeilToInt(hoverLeft) + " S", hold);
                break;
            default:
                if (Rounds <= 0) line.Set(HudTone.Warning, "SENTINEL DRY", "SCUTTLING", 0f);
                else line.Set(HudTone.Info, "SENTINEL OFF STATION", Rounds + " RDS LEFT", 0f);
                break;
        }
    }

    private static string Label(Unit unit) =>
        unit is Missile ? "MISSILE" : unit.definition != null ? unit.definition.unitName.ToUpperInvariant() : "AIR";

    private void ReleaseHud()
    {
        line?.Release();
        line = null;
    }
}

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

internal sealed class KestrelDrone : MonoBehaviour
{
    private const float PlanSeconds = .2f;
    private const float HudSeconds = .2f;
    private readonly List<Unit> candidates = new List<Unit>();
    private readonly List<float> ranges = new List<float>();
    private Missile missile;
    private Unit objectiveUnit, lastOrder, hudLased;
    private FactionHQ markedBy;
    private GlobalPosition objective, centre;
    private float enteredOrbit, departedAt, nextPlan, nextSense, nextSnapshot, nextHud;
    private int cursor, hudSpotted;
    private bool configured, held;
    private bool zoneLocked;
    private string hudKey, hudDetail;

    public KestrelPhase Phase { get; private set; }

    public float StationLeft { get; private set; } = KestrelProfile.StationSeconds;

    public int Spotted { get; private set; }

    public Unit Lased { get; private set; }

    internal GlobalPosition Centre => centre;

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

    public void Configure(Unit requested, GlobalPosition launch, Vector3 bearing)
    {
        if (!missile.IsServer || configured) return;
        configured = true;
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
            objective = launch + SentinelProfile.ParkOffset(Vector3.zero, false, bearing);
            objective.y = launch.y - missile.radarAlt;
        }
        centre = objective;

        missile.SetTarget(null);
        missile.onDisableUnit += Unmark;
    }

    public void TickHost()
    {
        if (!configured || !missile.IsServer || missile.disabled) return;
        if (Time.time >= nextPlan) { nextPlan = Time.time + PlanSeconds; Plan(missile.timeSinceSpawn); if (missile.disabled) return; }
        if (Phase == KestrelPhase.Station && Time.time >= nextSense) { nextSense = Time.time + KestrelProfile.SpotInterval; Sense(); }
        if (Time.time >= nextSnapshot) { nextSnapshot = Time.time + PlanSeconds; Publish(); }
    }

    public void TickPiloted()
    {
        if (missile.timeSinceSpawn >= KestrelProfile.HardCap) { Remove(); return; }
        if (!held && Spotted == 0) return;
        Release();
        Spotted = 0;
        nextSense = 0f;
        Publish();
    }

    private void Plan(float age)
    {
        GlobalPosition here = missile.GlobalPosition();
        missile.UpdateRadarAlt();
        if (GlaiveProfile.Crashing(missile.radarAlt, age)) { Remove(); return; }
        Designate();
        if (GroundHostile(objectiveUnit) && missile.NetworkHQ.TryGetKnownPosition(objectiveUnit, out GlobalPosition seen)) objective = seen;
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
        missile.SetThrottle(age < KestrelProfile.ClearSeconds ? 0f : KestrelProfile.Throttle(missile.speed));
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

    private float DistanceFromCentre(Unit unit)
    {
        Vector3 offset = unit.GlobalPosition() - centre;
        return new Vector2(offset.x, offset.z).magnitude;
    }

    private bool CanLase(Unit unit, Vector3 eye) => GroundHostile(unit) &&
        DistanceFromCentre(unit) <= KestrelProfile.SpotRadius && unit.LineOfSight(eye, 1000f);

    private void Sense()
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
            float range = DistanceFromCentre(unit);
            if (!KestrelProfile.MaySpot(range, unit is GroundVehicle, unit is Ship) || !unit.LineOfSight(eye, 1000f)) continue;
            hq.RpcUpdateTrackingInfo(unit.persistentID);
            sent++;
            if (unit is GroundVehicle) { candidates.Add(unit); ranges.Add(range); }
        }
        cursor = all.Count > 0 ? (cursor + scanned) % all.Count : 0;
        Spotted = sent;

        Unit pick = CanLase(objectiveUnit, eye) ? objectiveUnit : CanLase(Lased, eye) ? Lased : null;
        if (pick == null)
        {
            int nearest = KestrelProfile.LasePick(-1, ranges);
            pick = nearest < 0 ? null : candidates[nearest];
        }
        if (held && ReferenceEquals(pick, Lased)) return;
        Release();
        if (pick == null) return;

        markedBy = hq;
        hq.UpdateLasedState(pick, true);
        Lased = pick; held = true;
        pick.onDisableUnit += Unmark;
    }

    private void Unmark(Unit _) => Release();

    private void Release()
    {
        if (!held) return;
        held = false;
        Unit unit = Lased; Lased = null;
        unit.onDisableUnit -= Unmark;
        if (markedBy != null) markedBy.UpdateLasedState(unit, false);
        markedBy = null;
    }

    private void Remove()
    {
        Release();
        VanguardFlight.RemoveQuietly(missile);
    }

    private void Publish() { if (NetHub.Live != null) NetHub.Live.Broadcast(new KestrelState
    {
        Protocol = KestrelNet.ProtocolVersion, MissileId = missile.persistentID.Id, Phase = (byte)Phase,
        StationLeft = (uint)Mathf.CeilToInt(StationLeft), Spotted = (byte)Spotted,
        LasedId = Lased != null ? Lased.persistentID.Id : 0u,
    }, excludeLocalPlayer: true); }

    public void Receive(KestrelState state)
    {
        if (missile.IsServer || state.Phase > (byte)KestrelPhase.Depart) return;
        Phase = (KestrelPhase)state.Phase;
        StationLeft = Mathf.Min(state.StationLeft, KestrelProfile.StationSeconds);
        Spotted = Mathf.Min(state.Spotted, KestrelProfile.SpotCap);
        Lased = state.LasedId != 0 && UnitRegistry.TryGetUnit(new PersistentID { Id = state.LasedId }, out Unit unit) ? unit : null;
    }

    private void Update()
    {
        if (missile == null || missile.disabled || Time.unscaledTime < nextHud) return;
        nextHud = Time.unscaledTime + HudSeconds;
        if (missile.persistentID.Id == 0 || !GameManager.GetLocalAircraft(out Aircraft me) || me == null || missile.owner != me) return;
        if (hudDetail == null || hudSpotted != Spotted || !ReferenceEquals(hudLased, Lased))
        {
            hudSpotted = Spotted; hudLased = Lased;
            hudDetail = Lased != null && Lased.definition != null
                ? "LASE " + Lased.definition.unitName.ToUpperInvariant()
                : KestrelProfile.HudDetail(Spotted, null);
        }
        KestrelHud.Show(hudKey ??= missile.persistentID.Id.ToString(), Phase, StationLeft, hudDetail);
    }

    private void OnDestroy() => Release();
}
