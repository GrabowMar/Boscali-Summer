using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Flight.Game;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// EX-3 Rys jump-jet light exo-mech built on AFV8_IFV:
// - 20x102 mm revolver autocannon (GroundGuns.Ex3Auto20, muzzle_0) + 6-cell 70 mm micro-missile pod (cell_0..5)
// - CanSlingLoad = false and ImpactDetector stripped so rocket jumps and ground slams never trigger instakill G-limit
// - Split leg colliders clearing |x| < 0.30 m so GroundVehicle's downward suspension ray never hits legs
// - Works cleanly with or without ground-ex3.bsa packed (donor visuals fallback, zero NREs)
internal sealed class GroundEx3 : GroundTemplate
{
    private const string TurretPath = "turret";
    private const string GunPath = "turret/gun";
    private const string LauncherPath = "turret/missileLauncher";
    private const float LegGap = 0.30f; // exact locked #70 spec.json leg_tunnel_half_m (2x RayClear 0.15 m)

    internal GroundEx3() : base(GroundSpecs.Ex3) { }

    protected override void Configure(GroundBuild build)
    {
        build.Definition.CanSlingLoad = false;
        StripImpactDetectors(build.Prefab);

        Turret torso = build.Find<Turret>(TurretPath);
        Gun gun = build.Find<Gun>(GunPath);
        MissileLauncher launcher = build.Find<MissileLauncher>(LauncherPath);
        GroundBinding.SetTraverse(torso, Ex3Rig.TurretTraverseDps);
        GroundBinding.SetElevation(torso, Ex3Rig.GunElevMinDeg, Ex3Rig.GunElevMaxDeg);
        GroundArms.SetGun(torso, gun, GroundGuns.Ex3Auto20);
        GroundBinding.SetVisualRange(build.Find<TargetDetector>(TurretPath), 6000f);
        GroundBinding.SetLauncher(launcher, 6, 0.8f, 28f);
        GroundArms.SetRounds(torso, launcher, 6);
    }

    protected override void BindArt(GroundBuild build)
    {
        Turret torso = build.Find<Turret>(TurretPath);
        Gun gun = build.Find<Gun>(GunPath);
        MissileLauncher pod = build.Find<MissileLauncher>(LauncherPath);
        TargetDetector detector = build.Find<TargetDetector>(TurretPath);
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.TakeTurret(build, torso);
        // Stabilized waist keeps Turret yaw accurate even when the pelvis pitches/rolls in sprint, slide, or flight.
        Transform pelvis = build.Node("pelvis");
        if (torso != null && pelvis != null)
        {
            Transform waist = new GameObject("waist").transform;
            waist.SetParent(pelvis.parent, false);
            waist.localPosition = pelvis.localPosition;
            torso.transform.SetParent(waist, true);
        }
        GroundBinding.TakeGun(build, gun);
        GroundBinding.TakeLauncher(build, pod);
        if (gun != null) foreach (Transform muzzle in build.Numbered("muzzle_")) muzzle.SetParent(gun.transform, true);
        if (pod != null) foreach (Transform cell in build.Numbered("cell_")) cell.SetParent(pod.transform, true);
        GroundBinding.MoveScanner(detector, build.Node("sensor"));
        GroundBinding.ClearWheels(build.Vehicle);
        GroundBinding.ReplaceColliders(build);
        SplitLegBox(build.Prefab);
    }

    protected override void AddBehaviour(GroundBuild build) => GroundEx3Controller.Attach(build);

    internal static void StripImpactDetectors(GameObject go)
    {
        if (go == null) return;
        foreach (ImpactDetector det in go.GetComponentsInChildren<ImpactDetector>(true))
            if (det != null) Object.DestroyImmediate(det);
    }

    private static void SplitLegBox(GameObject hull)
    {
        foreach (BoxCollider box in hull.GetComponents<BoxCollider>())
        {
            Vector3 c = box.center, half = box.size * 0.5f;
            if (c.y + half.y > 0f || Mathf.Abs(c.x) >= half.x || Mathf.Abs(c.z) >= half.z) continue;
            float left = c.x - half.x, right = c.x + half.x;
            if (left > -LegGap || right < LegGap) continue;
            box.center = new Vector3((left - LegGap) * 0.5f, c.y, c.z);
            box.size = new Vector3(-LegGap - left, box.size.y, box.size.z);
            BoxCollider other = hull.AddComponent<BoxCollider>();
            other.sharedMaterial = box.sharedMaterial;
            other.center = new Vector3((LegGap + right) * 0.5f, c.y, c.z);
            other.size = new Vector3(right - LegGap, box.size.y, box.size.z);
        }
    }
}

// Singleton IEx3ControlPort implementation wired to Ex3ControlState.Slot inside AirframeCatalogueUnit.
internal sealed class Ex3Runtime : IEx3ControlPort
{
    internal static readonly Ex3Runtime Instance = new Ex3Runtime();

    private static readonly Dictionary<uint, GroundEx3Controller> Active = new Dictionary<uint, GroundEx3Controller>(16);
    private static readonly List<GroundEx3Controller> AllList = new List<GroundEx3Controller>(16);

    private Ex3Runtime() { }

    internal static void Register(GroundEx3Controller ctrl)
    {
        if (ctrl == null) return;
        if (!AllList.Contains(ctrl)) AllList.Add(ctrl);
        uint id = ctrl.UnitId;
        if (id != 0) Active[id] = ctrl;
    }

    internal static void Reindex(GroundEx3Controller ctrl, uint id)
    {
        if (ctrl == null || id == 0) return;
        Active[id] = ctrl;
    }

    internal static void Unregister(GroundEx3Controller ctrl)
    {
        if (ctrl == null) return;
        AllList.Remove(ctrl);
        uint id = ctrl.UnitId;
        if (id != 0 && Active.TryGetValue(id, out GroundEx3Controller cur) && cur == ctrl)
            Active.Remove(id);
    }

    internal static void Reset()
    {
        Active.Clear();
        AllList.Clear();
        Ex3Net.Reset();
        Ex3Fx.ReleaseShared();
    }

    internal static void ApplyRemoteState(in Ex3StateMsg msg)
    {
        if (TryFind(msg.UnitId, out GroundEx3Controller ctrl))
            ctrl.ApplyRemoteState(in msg);
    }

    internal static void SubmitRemoteIntent(uint unitId, in Ex3AbilityInput input)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
            ctrl.SubmitInput(in input);
    }

    internal static void ReplayStatesTo(INetworkPlayer peer)
    {
        if (peer == null || NetHub.Live == null) return;
        for (int i = 0; i < AllList.Count; i++)
        {
            GroundEx3Controller ctrl = AllList[i];
            if (ctrl != null && ctrl.UnitId != 0)
                NetHub.Live.SendTo(peer, ctrl.BuildStateMsg());
        }
    }

    public bool IsEx3(uint unitId) => TryFind(unitId, out _);

    public void OnPossess(uint unitId)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
            ctrl.SetPossessed(true);
    }

    public void OnRelease(uint unitId)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
            ctrl.SetPossessed(false);
    }

    public void SetControllerPeer(uint unitId, ulong peerKey)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
            ctrl.SetControllerPeer(peerKey);
    }

    public bool IsAuthorizedPeer(uint unitId, ulong peerKey)
    {
        return peerKey != 0 && TryFind(unitId, out GroundEx3Controller ctrl) && ctrl.IsAuthorizedPeer(peerKey);
    }

    public void SubmitInput(uint unitId, in Ex3AbilityInput input)
    {
        if (!TryFind(unitId, out GroundEx3Controller ctrl)) return;
        ctrl.SubmitInput(in input);
        if (!GameAccess.IsServer())
        {
            bool immediate = (input.Flags & (Ex3ActionFlags.JumpPressed | Ex3ActionFlags.DashPressed |
                Ex3ActionFlags.SlamPressed | Ex3ActionFlags.DeflectorPressed |
                Ex3ActionFlags.HoverTogglePressed | Ex3ActionFlags.CruiseTogglePressed)) != 0;
            Ex3Net.SendIntent(unitId, in input, immediate);
        }
    }

    public bool TryGetTelemetry(uint unitId, out Ex3Telemetry telemetry)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
        {
            telemetry = ctrl.CurrentTelemetry;
            return telemetry.Valid;
        }
        telemetry = default;
        return false;
    }

    public bool TryGetDriveOverride(uint unitId, out Ex3DriveOverride driveOverride)
    {
        if (TryFind(unitId, out GroundEx3Controller ctrl))
        {
            driveOverride = ctrl.CurrentDriveOverride;
            return true;
        }
        driveOverride = default;
        return false;
    }

    private static bool TryFind(uint unitId, out GroundEx3Controller ctrl)
    {
        ctrl = null;
        if (unitId == 0) return false;
        if (Active.TryGetValue(unitId, out ctrl) && ctrl != null) return true;
        for (int i = AllList.Count - 1; i >= 0; i--)
        {
            GroundEx3Controller c = AllList[i];
            if (c == null)
            {
                AllList.RemoveAt(i);
                continue;
            }
            uint cid = c.UnitId;
            if (cid != 0) Active[cid] = c;
            if (cid == unitId)
            {
                ctrl = c;
                return true;
            }
        }
        ctrl = null;
        return false;
    }
}

// Per-unit runtime controller for EX-3 Rys:
// - Server FixedUpdate runs player mobility state machine or conservative AI rocket-hop planner
// - Client/Host LateUpdate drives procedural biped gait, hydraulic rams, thruster gimbals, and Ex3Fx
internal sealed class GroundEx3Controller : MonoBehaviour
{
    private const float GroundProbeUpM = 0.8f;
    private const float GroundProbeMaxM = 600f;
    private const float SyncIntervalS = 0.10f;

    [SerializeField] private GroundVehicle vehicle;
    [SerializeField] private Rigidbody body;
    [SerializeField] private bool hasArt;
    [SerializeField] private Transform pelvis, waist, shell;
    [SerializeField] private Transform turret, gun, launcher;            // the donor's: the game aims them
    [SerializeField] private Transform armL, armR, forearmL, thrusterL, thrusterR, heelJetL, heelJetR;
    [SerializeField] private Transform[] thighs, shins, feet, toes;
    [SerializeField] private Transform[] cylinders, rods;
    [SerializeField] private Vector3[] cylinderAxes, rodAxes;
    [SerializeField] private Vector3 pelvisRest, waistRest;
    [SerializeField] private Vector3 gunInArm, launcherRest;             // the elbow in the arm's frame, the pod in the turret's
    [SerializeField] private Quaternion thrusterLRest, thrusterRRest;
    [SerializeField] private Quaternion armLRest, armRRest, forearmLRest;

    private readonly Ex3MobilityMachine mobility = new Ex3MobilityMachine();
    private readonly RaycastHit[] rayBuffer = new RaycastHit[8];
    private readonly Collider[] slamBuffer = new Collider[32];
    private readonly HashSet<Unit> slamHitUnits = new HashSet<Unit>();

    private GroundFeet ground;
    private Ex3GaitSolver gait;
    private GroundWalk walk;
    private Ex3Footing footing;
    private bool leftDown, rightDown;
    private float airborne01, shownDorsal, shownHeel;

    private Ex3Fx fx;
    private Ex3AbilityInput latestInput;
    private Ex3DriveOverride currentOverride;
    private Ex3Telemetry currentTelemetry;
    private bool possessed;
    private ulong controllerPeerKey;
    private uint registeredId;
    private float nextSyncTime;
    private float nextImpactSweepTime;
    private byte pendingFxEvent;
    private ushort fxSeq;
    private ushort lastRemoteFxSeq;
    private float lastDamageTime = -100f;
    private float aiNextHopReadyS = 6f;
    private int aiHopIndex;
    private float aiStuckS;
    private float dorsalThrust01;
    private float heelThrust01;
    private UnitPart[] damageParts = Array.Empty<UnitPart>();
    private float[] partMaxHp = Array.Empty<float>();
    private Action<UnitPart.OnApplyDamage>[] partHandlers = Array.Empty<Action<UnitPart.OnApplyDamage>>();
    private Ex3FlightMode lastSentMode;

    internal uint UnitId => vehicle != null ? vehicle.persistentID.Id : 0;
    internal Ex3Telemetry CurrentTelemetry => currentTelemetry;
    internal Ex3DriveOverride CurrentDriveOverride => currentOverride;

    internal static void Attach(GroundBuild build)
    {
        GroundEx3Controller ctrl = build.Prefab.AddComponent<GroundEx3Controller>();
        ctrl.vehicle = build.Vehicle;
        ctrl.body = build.Prefab.GetComponent<Rigidbody>();
        ctrl.hasArt = build.HasArt;

        if (build.HasArt)
        {
            Transform pelvis = build.Node("pelvis");
            Transform shell = build.Node("turret");
            Transform turret = shell != null ? shell.parent : null;
            Transform gun = build.Node("gun"), launcher = build.Node("launcher");
            ctrl.pelvis = pelvis;
            ctrl.shell = shell;
            ctrl.waist = turret != null ? turret.parent : null;
            ctrl.armL = build.Node("arm_L");
            ctrl.armR = build.Node("arm_R");
            ctrl.forearmL = build.Node("forearm_L");
            ctrl.turret = turret;
            ctrl.gun = gun != null ? gun.parent : null;
            ctrl.launcher = launcher != null ? launcher.parent : null;
            ctrl.thrusterL = build.Node("thruster_L");
            ctrl.thrusterR = build.Node("thruster_R");
            ctrl.heelJetL = build.Node("heel_jet_L");
            ctrl.heelJetR = build.Node("heel_jet_R");
            ctrl.thighs = new[] { build.Node("thigh_L"), build.Node("thigh_R") };
            ctrl.shins = new[] { build.Node("shin_L"), build.Node("shin_R") };
            ctrl.feet = new[] { build.Node("foot_L"), build.Node("foot_R") };
            ctrl.toes = new[] { build.Node("toe_L"), build.Node("toe_R") };

            if (pelvis != null) ctrl.pelvisRest = pelvis.localPosition;
            if (ctrl.waist != null) ctrl.waistRest = ctrl.waist.localPosition;
            if (ctrl.thrusterL != null) ctrl.thrusterLRest = ctrl.thrusterL.localRotation;
            if (ctrl.thrusterR != null) ctrl.thrusterRRest = ctrl.thrusterR.localRotation;
            if (ctrl.armL != null) ctrl.armLRest = ctrl.armL.localRotation;
            if (ctrl.armR != null) ctrl.armRRest = ctrl.armR.localRotation;
            if (ctrl.forearmL != null) ctrl.forearmLRest = ctrl.forearmL.localRotation;
            if (ctrl.armR != null && ctrl.gun != null) ctrl.gunInArm = ctrl.armR.InverseTransformPoint(ctrl.gun.position);
            if (turret != null && ctrl.launcher != null) ctrl.launcherRest = turret.InverseTransformPoint(ctrl.launcher.position);

            string[] ramNames = { "piston_knee_L", "piston_knee_R", "piston_ankle_L", "piston_ankle_R" };
            ctrl.cylinders = new Transform[ramNames.Length];
            ctrl.rods = new Transform[ramNames.Length];
            ctrl.cylinderAxes = new Vector3[ramNames.Length];
            ctrl.rodAxes = new Vector3[ramNames.Length];
            for (int i = 0; i < ramNames.Length; i++)
            {
                Transform cyl = build.Node(ramNames[i]);
                Transform rod = build.Node(ramNames[i] + "_rod");
                if (cyl == null || rod == null || cyl.parent == null || rod.parent == null) continue;
                Vector3 span = rod.position - cyl.position;
                if (span.sqrMagnitude < 1e-6f) continue;
                ctrl.cylinders[i] = cyl;
                ctrl.rods[i] = rod;
                ctrl.cylinderAxes[i] = cyl.parent.InverseTransformDirection(span).normalized;
                ctrl.rodAxes[i] = rod.parent.InverseTransformDirection(-span).normalized;
            }
        }
    }

    internal void SetPossessed(bool value)
    {
        possessed = value;
        if (!value)
        {
            controllerPeerKey = 0;
            latestInput = default;
        }
    }

    internal void SetControllerPeer(ulong peerKey) => controllerPeerKey = peerKey;

    internal bool IsAuthorizedPeer(ulong peerKey) => possessed && controllerPeerKey != 0 && controllerPeerKey == peerKey;

    internal void SubmitInput(in Ex3AbilityInput input) => latestInput = mobility.Keep(in latestInput, input);

    internal Ex3StateMsg BuildStateMsg()
    {
        byte flags = 0;
        if (currentTelemetry.Grounded) flags |= 1;
        if (currentTelemetry.Overheated) flags |= 2;
        if (currentTelemetry.DeflectorActive) flags |= 4;
        return new Ex3StateMsg
        {
            Protocol = Ex3Net.ProtocolVersion,
            UnitId = UnitId,
            Mode = (byte)currentTelemetry.Mode,
            StateFlags = flags,
            FuelByte = (byte)Mathf.Clamp(Mathf.RoundToInt(currentTelemetry.Fuel01 * 255f), 0, 255),
            HeatByte = (byte)Mathf.Clamp(Mathf.RoundToInt(currentTelemetry.Heat01 * 255f), 0, 255),
            DashCharges = currentTelemetry.DashCharges,
            PelvisDropCm = (sbyte)Mathf.Clamp(Mathf.RoundToInt(currentOverride.PivotHeightOffsetM * 100f), -120, 120),
            DorsalByte = (byte)Mathf.Clamp(Mathf.RoundToInt(dorsalThrust01 * 255f), 0, 255),
            HeelByte = (byte)Mathf.Clamp(Mathf.RoundToInt(heelThrust01 * 255f), 0, 255),
            FxEvent = pendingFxEvent,
            FxSeq = fxSeq,
        };
    }

    internal void ApplyRemoteState(in Ex3StateMsg msg)
    {
        Ex3FlightMode mode = (Ex3FlightMode)Mathf.Min(msg.Mode, (byte)Ex3FlightMode.Overheated);
        currentTelemetry.Valid = true;
        currentTelemetry.Mode = mode;
        currentTelemetry.Grounded = (msg.StateFlags & 1) != 0;
        currentTelemetry.Overheated = (msg.StateFlags & 2) != 0;
        currentTelemetry.DeflectorActive = (msg.StateFlags & 4) != 0;
        currentTelemetry.Fuel01 = msg.FuelByte / 255f;
        currentTelemetry.Heat01 = msg.HeatByte / 255f;
        currentTelemetry.DashCharges = msg.DashCharges;
        currentTelemetry.MaxDashCharges = Ex3MobilityConfig.MaxDashCharges;
        currentOverride.PivotHeightOffsetM = msg.PelvisDropCm * 0.01f;
        dorsalThrust01 = msg.DorsalByte / 255f;
        heelThrust01 = msg.HeelByte / 255f;

        if (msg.FxSeq != lastRemoteFxSeq)
        {
            lastRemoteFxSeq = msg.FxSeq;
            PlayFxEvent(msg.FxEvent, transform.position - Vector3.up * Ex3Rig.RideHeight);
        }
    }

    private void Awake()
    {
        if (vehicle == null) vehicle = GetComponent<GroundVehicle>();
        if (body == null) body = GetComponent<Rigidbody>();
        ground = new GroundFeet(transform, Ex3Rig.RideHeight);
        gait = new Ex3GaitSolver(ground.Under);
        GroundEx3.StripImpactDetectors(gameObject);
        HookDamageParts();
        if (Ex3Fx.IsVisualRuntime)
        {
            fx = gameObject.AddComponent<Ex3Fx>();
            fx.Setup(transform, thrusterL, thrusterR, heelJetL, heelJetR, forearmL);
        }
        currentTelemetry = new Ex3Telemetry
        {
            Valid = true,
            Grounded = true,
            Mode = Ex3FlightMode.Walk,
            Fuel01 = 1f,
            DashCharges = Ex3MobilityConfig.MaxDashCharges,
            MaxDashCharges = Ex3MobilityConfig.MaxDashCharges,
            DashCooldown01 = 1f,
            DeflectorCooldown01 = 1f,
        };
    }

    private void OnEnable()
    {
        GroundEx3.StripImpactDetectors(gameObject);
        Ex3Runtime.Register(this);
        registeredId = UnitId;
    }

    private void OnDisable()
    {
        Ex3Runtime.Unregister(this);
        registeredId = 0;
    }

    private void OnDestroy()
    {
        UnhookDamageParts();
        Ex3Runtime.Unregister(this);
    }

    private void FixedUpdate()
    {
        if (vehicle == null || body == null || vehicle.disabled) return;
        uint id = UnitId;
        if (id != 0 && id != registeredId)
        {
            registeredId = id;
            Ex3Runtime.Reindex(this, id);
        }

        // Defensively sweep any ImpactDetector added dynamically (airdrop / sling hook).
        float now = Time.time;
        if (now >= nextImpactSweepTime)
        {
            nextImpactSweepTime = now + 2f;
            if (TryGetComponent(out ImpactDetector det)) Destroy(det);
        }

        if (!GameAccess.IsServer()) return;

        float dt = Time.fixedDeltaTime;
        Transform root = vehicle.transform;
        float aglM = ProbeAgl(root.position, out Vector3 groundPoint, out Vector3 groundNormal);
        float seaClearM = root.position.y - Datum.LocalSeaY - Ex3Rig.RideHeight;
        Ex3FlightMode was = currentTelemetry.Mode;
        bool grounded = footing.Step(dt, aglM, was == Ex3FlightMode.Walk || was == Ex3FlightMode.Slide || was == Ex3FlightMode.Overheated && currentTelemetry.Grounded);
        // The game's own righting force is too weak to stop a hull that trips on landing, so the mech catches itself.
        bool toppling = grounded && Ex3Footing.Toppling(
            Vector3.Angle(root.up, Vector3.up), Vector3.Angle(root.up, groundNormal), Vector3.Angle(groundNormal, Vector3.up));

        if (possessed)
        {
            var env = new Ex3EnvSample
            {
                Grounded = grounded,
                PlayerControlled = true,
                AglMeters = aglM,
                HeightAboveSeaM = seaClearM,
                SpeedMps = body.linearVelocity.magnitude,
                VerticalSpeedMps = body.linearVelocity.y,
                AltitudeM = root.position.y,
                Velocity = body.linearVelocity.ToVec3(),
                Forward = root.forward.ToVec3(),
                Right = root.right.ToVec3(),
            };
            mobility.Step(dt, in latestInput, in env, out Ex3MobilityCommand cmd);
            currentOverride = cmd.DriveOverride;
            currentTelemetry = cmd.Telemetry;
            currentTelemetry.AglMeters = Mathf.Min(aglM, Mathf.Max(seaClearM, 0f));
            dorsalThrust01 = cmd.DorsalThrust01;
            heelThrust01 = cmd.HeelThrust01;

            if (cmd.DriveOverride.ForceWake && body.isKinematic)
                body.isKinematic = false;

            if (cmd.VerticalImpulseMps > 0f && !body.isKinematic)
            {
                Vector3 v = body.linearVelocity;
                body.linearVelocity = new Vector3(v.x, Mathf.Max(v.y, 0f) + cmd.VerticalImpulseMps, v.z);
            }
            if (cmd.OverrideVelocity && !body.isKinematic)
            {
                float rate = cmd.Mode == Ex3FlightMode.Dash || cmd.Mode == Ex3FlightMode.Slam ? 140f : 65f;
                body.linearVelocity = Vector3.MoveTowards(body.linearVelocity, cmd.TargetVelocity.ToUnity(), rate * dt);
            }
            if ((cmd.DriveOverride.SkipUprightTorque || toppling) && !body.isKinematic)
                HoldLevel(dt, root, !toppling && latestInput.Seq != 0 ? latestInput.LookYawDeg : (float?)null);

            if (cmd.TriggerJumpFx) QueueFx(1, groundPoint);
            else if (cmd.TriggerDashFx) QueueFx(2, groundPoint);
            if (cmd.TriggerDeflectorFx) QueueFx(4, root.position);
            if (cmd.TriggerSlamImpact)
            {
                ExecuteSlamImpact(groundPoint, cmd.SlamImpactSpeedMps);
                QueueFx(3, groundPoint);
            }
        }
        else
        {
            StepAiHop(now, dt, root, aglM, grounded);
            if ((!grounded || toppling) && !body.isKinematic) HoldLevel(dt, root, null);
        }

        if (Time.unscaledTime >= nextSyncTime || currentTelemetry.Mode != lastSentMode)
        {
            nextSyncTime = Time.unscaledTime + SyncIntervalS;
            lastSentMode = currentTelemetry.Mode;
            Ex3Net.BroadcastState(BuildStateMsg());
            pendingFxEvent = 0;
        }
    }

    // In the air nothing but the jets holds the hull: they keep it level, and turn it to where the pilot looks.
    private void HoldLevel(float dt, Transform root, float? lookYawDeg)
    {
        body.angularVelocity = Vector3.Lerp(body.angularVelocity, Vector3.zero, Mathf.Clamp01(dt * 12f));
        Vector3 nose = root.forward;
        float yaw = Mathf.Atan2(nose.x, nose.z) * Mathf.Rad2Deg, most = Ex3MobilityConfig.AirTurnDps * dt;
        float turn = lookYawDeg.HasValue ? Mathf.Clamp(Mathf.DeltaAngle(yaw, lookYawDeg.Value) * Mathf.Min(5f * dt, 1f), -most, most) : 0f;
        Quaternion level = Quaternion.Slerp(body.rotation, Quaternion.Euler(0f, yaw, 0f), Mathf.Clamp01(dt * 8f));
        body.MoveRotation(Quaternion.AngleAxis(turn, Vector3.up) * level);
    }

    private void StepAiHop(float now, float dt, Transform root, float aglM, bool grounded)
    {
        float throttle = vehicle.JobFields.IsCreated ? vehicle.JobFields.Ref().inputs.throttle : 0f;
        aiStuckS = Ex3AiJumpDomain.StuckFor(aiStuckS, dt, grounded && !body.isKinematic, throttle, body.linearVelocity.magnitude);

        if (!grounded)
        {
            currentOverride = new Ex3DriveOverride
            {
                SuppressGroundDrive = true,
                SuppressStationarySleep = true,
                SkipUprightTorque = true,
                ClearSuspensionRay = true,
                ForceWake = true,
            };
            dorsalThrust01 = body.linearVelocity.y > 0f || aglM < 6f ? 0.7f : 0.3f; // up, and again to break the fall
            heelThrust01 = dorsalThrust01 * 0.5f;
            currentTelemetry.Mode = Ex3FlightMode.Jump;
        }
        else
        {
            currentOverride = default;
            dorsalThrust01 = 0f;
            heelThrust01 = 0f;
            currentTelemetry.Mode = Ex3FlightMode.Walk;
        }
        currentTelemetry.Grounded = grounded;
        currentTelemetry.AglMeters = aglM;
        currentTelemetry.SpeedMps = body.linearVelocity.magnitude;

        if (!grounded || body.isKinematic) return;
        Vector3 fwd = root.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        float flankSign = (aiHopIndex & 1) == 0 ? 1f : -1f;

        var query = new Ex3AiHopQuery
        {
            UnitId = UnitId,
            NowS = now,
            Grounded = true,
            HasTarget = false,
            TargetRangeM = 0f,
            StuckS = aiStuckS,
            TimeSinceDamageS = now - lastDamageTime,
            ObstacleAhead = false,
            ForwardDir = fwd.ToVec3(),
            FlankDir = (right * flankSign + fwd * 0.4f).normalized.ToVec3(),
        };

        Ex3AiHopPlan plan = Ex3AiJumpDomain.Evaluate(in query, aiNextHopReadyS, aiHopIndex, ProbeAiLanding);
        if (plan.ShouldHop)
        {
            aiHopIndex++;
            aiNextHopReadyS = now + plan.NextCooldownS;
            aiStuckS = 0f;
            body.linearVelocity = plan.LaunchVelocity.ToUnity();
            QueueFx(1, root.position - Vector3.up * Ex3Rig.RideHeight);
        }
    }

    private (bool Valid, float HeightAboveSeaM, float DropM, float SlopeDeg) ProbeAiLanding(Vec3 offset)
    {
        Vector3 origin = vehicle.transform.position + new Vector3(offset.X, 18f, offset.Z);
        int count = Physics.RaycastNonAlloc(origin, Vector3.down, rayBuffer, 45f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        if (count <= 0) return (false, -100f, 999f, 90f);
        RaycastHit best = rayBuffer[0];
        float bestDist = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            if (rayBuffer[i].distance < bestDist)
            {
                bestDist = rayBuffer[i].distance;
                best = rayBuffer[i];
            }
        }
        float aboveSea = best.point.y - Datum.LocalSeaY;
        float drop = Mathf.Max(0f, (vehicle.transform.position.y - Ex3Rig.RideHeight) - best.point.y);
        float slope = Vector3.Angle(Vector3.up, best.normal);
        return (true, aboveSea, drop, slope);
    }

    private float ProbeAgl(Vector3 rootPos, out Vector3 groundPoint, out Vector3 groundNormal)
    {
        Vector3 start = rootPos + Vector3.up * GroundProbeUpM;
        int count = Physics.RaycastNonAlloc(start, Vector3.down, rayBuffer, GroundProbeMaxM, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        float closest = GroundProbeMaxM;
        groundPoint = rootPos - Vector3.up * Ex3Rig.RideHeight;
        groundNormal = Vector3.up;
        for (int i = 0; i < count; i++)
        {
            Collider col = rayBuffer[i].collider;
            if (col == null || col.transform.IsChildOf(transform)) continue;
            if (rayBuffer[i].distance < closest)
            {
                closest = rayBuffer[i].distance;
                groundPoint = rayBuffer[i].point;
                groundNormal = rayBuffer[i].normal;
            }
        }
        return Mathf.Max(0f, (closest - GroundProbeUpM) - Ex3Rig.RideHeight);
    }

    private void ExecuteSlamImpact(Vector3 groundPoint, float impactSpeedMps)
    {
        float speedScale = Mathf.Clamp(impactSpeedMps / Ex3MobilityConfig.SlamDiveSpeedMps, 0.55f, 1.35f);
        float radius = Ex3MobilityConfig.SlamBlastRadiusM;
        int count = Physics.OverlapSphereNonAlloc(groundPoint, radius, slamBuffer, ~0, QueryTriggerInteraction.Ignore);
        slamHitUnits.Clear();
        for (int i = 0; i < count; i++)
        {
            Collider col = slamBuffer[i];
            if (col == null) continue;
            UnitPart part = col.GetComponentInParent<UnitPart>();
            if (part == null || part.parentUnit == null || part.parentUnit == vehicle) continue;
            Unit target = part.parentUnit;
            if (target.NetworkHQ != null && vehicle.NetworkHQ != null && target.NetworkHQ == vehicle.NetworkHQ) continue;
            if (!slamHitUnits.Add(target)) continue;

            float dist = Vector3.Distance(groundPoint, target.transform.position);
            float falloff = Mathf.Clamp01(1f - dist / radius);
            if (falloff <= 0.02f) continue;

            part.TakeDamage(0f, Ex3MobilityConfig.SlamBaseDamage * speedScale, falloff, 0f, 0f, vehicle.persistentID);
            if (target.rb != null && !target.rb.isKinematic)
            {
                Vector3 push = (target.transform.position - groundPoint).normalized + Vector3.up * 0.45f;
                target.rb.AddForce(push.normalized * (6.5f * falloff * speedScale), ForceMode.VelocityChange);
            }
        }
        slamHitUnits.Clear();
    }

    private void LateUpdate()
    {
        if (vehicle == null || body == null || vehicle.disabled)
        {
            if (fx != null) fx.UpdateFx(Time.deltaTime, 0f, 0f, 0f, Ex3FlightMode.Walk, 0f, true, true);
            return;
        }
        float dt = Time.deltaTime;
        if (!(dt > 0f)) return;

        // Clients hear of the thrust ten times a second.
        float ease = 1f - Mathf.Exp(-dt * 14f);
        shownDorsal += (dorsalThrust01 - shownDorsal) * ease;
        shownHeel += (heelThrust01 - shownHeel) * ease;

        // Past 1 km the legs rest like stock wheels, but one that flies is seen further off, and must land before it may rest.
        bool aloft = !currentTelemetry.Grounded || airborne01 > 0.01f;
        Vector3 at = vehicle.transform.position;
        float heightM = currentTelemetry.Grounded ? 0f : ProbeAgl(at, out _, out _);
        if (!GameAccess.IsServer()) currentTelemetry.AglMeters = Mathf.Min(heightM, Mathf.Max(at.y - Datum.LocalSeaY - Ex3Rig.RideHeight, 0f));
        if (hasArt && pelvis != null && vehicle.displayDetail >= (aloft ? 0.25f : 1f)) PoseBody(dt, heightM);
        else walk.Pause();

        if (fx != null)
        {
            float buckler = currentTelemetry.DeflectorActive ? 1f : 0f;
            fx.UpdateFx(dt, shownDorsal, shownHeel, buckler, currentTelemetry.Mode, currentTelemetry.AglMeters, currentTelemetry.Grounded, false);
        }
    }

    private void PoseBody(float dt, float heightM)
    {
        Transform root = vehicle.transform;
        bool known = walk.Follow(root, body, dt, Ex3Rig.RideHeight - Ex3Rig.Biped.PivotHeight, out Vector3 moved, out float turned);
        ground.Step = known ? dt : 1f;
        Vector3 velocity = root.InverseTransformDirection(walk.Velocity);
        Ex3Pose pose = gait.Step(dt, new Ex3Motion
        {
            Mode = currentTelemetry.Mode,
            HeightM = heightM,
            Forward = velocity.z,
            Right = velocity.x,
            Up = walk.Velocity.y,
            YawRate = walk.Turning * Mathf.Rad2Deg,
            MovedX = moved.x,
            MovedZ = moved.z,
            Turned = turned,
            Crouch = currentTelemetry.Mode == Ex3FlightMode.Walk && currentOverride.PivotHeightOffsetM < -0.2f,
            Deflector = currentTelemetry.DeflectorActive,
        });
        airborne01 = pose.Air;

        pelvis.localPosition = pelvisRest + new Vector3(pose.X, pose.Y, pose.Z);
        pelvis.localRotation = Quaternion.Euler(pose.Pitch, pose.Yaw, pose.Roll);
        PoseLeg(0, in pose.Left, pose.ToePitchL, pose.ToeYawL, pose.Air);
        PoseLeg(1, in pose.Right, pose.ToePitchR, pose.ToeYawR, pose.Air);
        if (cylinders != null)
            for (int i = 0; i < cylinders.Length; i++) AimRam(i);
        PoseTorso(in pose);

        if (fx != null && (pose.LeftDown && !leftDown || pose.RightDown && !rightDown)) fx.TriggerFootstep(gait.Pace);
        leftDown = pose.LeftDown;
        rightDown = pose.RightDown;
    }

    private void PoseLeg(int side, in Ex3LegPose leg, float toePitch, float toeYaw, float air)
    {
        if (thighs[side] == null || shins[side] == null || feet[side] == null || toes[side] == null) return;
        thighs[side].localRotation = Quaternion.Euler(0f, 0f, leg.Splay) * Pitch(leg.Hip);
        shins[side].localRotation = Pitch(leg.Knee);
        feet[side].localRotation = Pitch(leg.Hock);
        // On the ground a foot lies on it whatever the leg above does; in the air it hangs from the leg.
        Quaternion flat = vehicle.transform.rotation * Quaternion.FromToRotation(Vector3.up, ground.Slope[side]) * Quaternion.Euler(-toePitch, toeYaw, 0f);
        toes[side].rotation = Quaternion.Slerp(flat, feet[side].rotation * Pitch(leg.Ankle), air);
    }

    private static Quaternion Pitch(float degrees) => Quaternion.Euler(-degrees, 0f, 0f);

    // The torso leans in the hull's axes whichever way the turret looks. The gun hangs from the right elbow and keeps its aim;
    // the pod sits on the shell. Both belong to the donor's turret, which stays level, so they are carried along here.
    private void PoseTorso(in Ex3Pose pose)
    {
        if (waist == null || turret == null || shell == null) return;
        waist.localPosition = waistRest + new Vector3(0f, pose.WaistRise, 0f);
        Quaternion yaw = Quaternion.Euler(0f, turret.localEulerAngles.y, 0f);
        Quaternion tip = Quaternion.Inverse(yaw) * Quaternion.Euler(pose.Lean, 0f, pose.Bank) * yaw;
        shell.localRotation = tip;
        if (launcher != null) launcher.SetPositionAndRotation(turret.TransformPoint(tip * launcherRest), turret.rotation * tip);
        if (armL != null) armL.localRotation = armLRest * Quaternion.Euler(pose.ArmL, 0f, 0f);
        if (forearmL != null) forearmL.localRotation = forearmLRest * Quaternion.Euler(pose.ForearmL, 0f, 0f);
        if (armR != null)
        {
            armR.localRotation = armRRest * Quaternion.Euler(pose.ArmR, 0f, 0f);
            if (gun != null) gun.position = armR.TransformPoint(gunInArm);
        }
        Quaternion gimbal = Quaternion.Euler(pose.Gimbal, 0f, 0f);
        if (thrusterL != null) thrusterL.localRotation = thrusterLRest * gimbal;
        if (thrusterR != null) thrusterR.localRotation = thrusterRRest * gimbal;
    }

    private void AimRam(int i)
    {
        Transform cylinder = cylinders[i], rod = rods[i];
        if (cylinder == null || rod == null || cylinder.parent == null || rod.parent == null) return;
        Vector3 span = rod.position - cylinder.position;
        if (span.sqrMagnitude < 1e-6f) return;
        cylinder.localRotation = Quaternion.FromToRotation(cylinderAxes[i], cylinder.parent.InverseTransformDirection(span));
        rod.localRotation = Quaternion.FromToRotation(rodAxes[i], rod.parent.InverseTransformDirection(-span));
    }

    private void QueueFx(byte ev, Vector3 worldPos)
    {
        pendingFxEvent = ev;
        fxSeq++;
        PlayFxEvent(ev, worldPos);
    }

    private void PlayFxEvent(byte ev, Vector3 worldPos)
    {
        if (fx == null) return;
        if (ev == 1) fx.TriggerJumpBurst();
        else if (ev == 2) fx.TriggerDashBurst();
        else if (ev == 3) fx.TriggerSlamShockwave(worldPos);
        else if (ev == 4) fx.TriggerDeflectorPulse();
    }

    private void HookDamageParts()
    {
        damageParts = GetComponentsInChildren<UnitPart>(true);
        partMaxHp = new float[damageParts.Length];
        partHandlers = new Action<UnitPart.OnApplyDamage>[damageParts.Length];
        for (int i = 0; i < damageParts.Length; i++)
        {
            UnitPart part = damageParts[i];
            if (part == null) continue;
            float maxHp = part.hitPoints > 0f ? part.hitPoints : 100f;
            partMaxHp[i] = maxHp;
            Action<UnitPart.OnApplyDamage> handler = dmg => OnPartDamage(part, maxHp, dmg);
            partHandlers[i] = handler;
            part.onApplyDamage += handler;
        }
    }

    private void UnhookDamageParts()
    {
        for (int i = 0; i < damageParts.Length; i++)
        {
            if (damageParts[i] != null && partHandlers[i] != null)
                damageParts[i].onApplyDamage -= partHandlers[i];
        }
        damageParts = Array.Empty<UnitPart>();
        partMaxHp = Array.Empty<float>();
        partHandlers = Array.Empty<Action<UnitPart.OnApplyDamage>>();
    }

    private void OnPartDamage(UnitPart part, float maxHp, UnitPart.OnApplyDamage dmg)
    {
        lastDamageTime = Time.time;
        // Apply deflector kinetic mitigation on non-lethal, non-detached hits when the buckler is raised.
        if (GameAccess.IsServer() && mobility.DeflectorActive && vehicle != null && !vehicle.disabled &&
            !dmg.detached && part != null && part.hitPoints > 0f)
        {
            float taken = dmg.pierceDamage + dmg.blastDamage + dmg.fireDamage + dmg.impactDamage;
            float refund = taken * Ex3MobilityConfig.DeflectorDamageReduction;
            if (refund > 0f)
                part.hitPoints = Mathf.Min(maxHp, part.hitPoints + refund);
        }
    }
}
