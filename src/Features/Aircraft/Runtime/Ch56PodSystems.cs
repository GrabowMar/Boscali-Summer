using System;
using System.Collections.Generic;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Deterministic multiplayer modular pod coordinator attached to BS_CH56Condor.
/// Subscribes to WeaponManager.OnWeaponsLoaded to detect the mounted spine module from replicated Networkloadout
/// on host and all clients without extra SyncVars, then drives pod locks, umbilical, ramp/doors, FARP, and EW Hive.
/// </summary>
internal sealed class Ch56PodController : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Transform umbilicalTransform;
    [SerializeField] private Transform[] lockJawTransforms;
    [SerializeField] private Transform podBayTransform;
    [SerializeField] private Transform slingHookTransform;

    private const float CargoLowerRampOpenDeg = -102f;
    private const float CargoUpperDoorOpenDeg = 88f;
    private const float AssaultRearRampOpenDeg = -96f;

    private TandemRotorMixer mixer;
    private SkycraneFarpPod farpPod;
    private SkycraneEwHivePod ewPod;
    private SkycraneGunshipTurretGuard gunGuard;
    private Ch56SlingRigController slingRig;
    private UnitCargo activeUnitCargo;
    private Ch56CargoRampBayDoor cargoBayDoor;
    private Transform activePodRamp;
    private Quaternion activePodRampRest;
    private Vector3 activePodRampAxis = Vector3.right;
    private Transform activePodRampUpper;
    private Quaternion activePodRampUpperRest;
    private Vector3 activePodRampUpperAxis = Vector3.right;
    private Transform[] activePodDoors;
    private Vector3[] activePodDoorsRest;

    private Ch56PodKind activePod = Ch56PodKind.Bare;
    private Ch56PodKind lastBoundPod = Ch56PodKind.Bare;
    private GameObject boundPodRoot;
    private bool rampOrDoorsOpen;
    private bool podSystemDeployed;
    private bool remoteFarpAuraActive;
    private float remoteFarpFuelFrac = 1f;
    private float remoteFarpSupplyFrac = 1f;
    private int remoteEwDronesLeft = Ch56EwHiveMath.DroneTubeCount;
    private float rampAnim01;
    private DoorCue rampCue;
    private float lockAnim01;
    private int lastObservedCargoAmmo;
    private float cargoExitScanUntil;
    private bool cargoBayDoorBound;
    private bool spineCatastrophicHandled;

    internal Aircraft Owner => aircraft;
    internal Ch56PodKind ActivePod => activePod;
    internal bool RampOrDoorsOpen => rampOrDoorsOpen;
    internal float RampOpenFraction => rampAnim01;
    /// <summary>The four twistlocks and the lines: 0 open, 1 closed on a container.</summary>
    internal float LockFraction => lockAnim01;
    /// <summary>The gun would hit the aircraft and is held.</summary>
    internal bool GunHeld => gunGuard != null && gunGuard.BlockedBySelf;
    internal bool EwRadarOnline => ewPod != null && ewPod.RadarOnline;
    internal bool HasDualClamshellRamp => activePodRamp != null && activePodRampUpper != null;
    internal UnitCargo ActiveUnitCargo => activeUnitCargo;
    internal Ch56SlingRigController ActiveSlingRig => slingRig;
    internal bool PodSystemDeployed => podSystemDeployed;
    internal bool FarpAuraActive => farpPod != null ? farpPod.AuraActive : remoteFarpAuraActive;
    internal float FarpFuelFraction => farpPod != null ? farpPod.FuelFraction : remoteFarpFuelFrac;
    internal float FarpSupplyFraction => farpPod != null ? farpPod.SupplyFraction : remoteFarpSupplyFrac;
    internal int EwDronesRemaining => ewPod != null ? ewPod.TubesRemaining : remoteEwDronesLeft;

    internal void Configure(
        Aircraft owner,
        Transform umbilical,
        Transform[] lockJaws,
        Transform podBay = null,
        Transform slingHookNode = null)
    {
        aircraft = owner;
        umbilicalTransform = umbilical;
        lockJawTransforms = lockJaws;
        podBayTransform = podBay;
        slingHookTransform = slingHookNode;
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        mixer = GetComponent<TandemRotorMixer>();
        if (aircraft != null && aircraft.weaponManager != null)
            aircraft.weaponManager.OnWeaponsLoaded += RefreshFromWeapons;
    }

    private void OnEnable() => Ch56Net.Active.Add(this);

    private void OnDisable() => Ch56Net.Active.Remove(this);

    private void Start() => RefreshFromWeapons();

    private void OnDestroy()
    {
        if (aircraft != null && aircraft.weaponManager != null)
            aircraft.weaponManager.OnWeaponsLoaded -= RefreshFromWeapons;
    }

    internal void RefreshFromWeapons()
    {
        if (aircraft == null || aircraft.weaponManager == null || aircraft.weaponManager.hardpointSets == null)
            return;

        HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
        string s0 = sets.Length > Ch56Domain.CargoBaySlot && sets[Ch56Domain.CargoBaySlot].mount.WeaponMount != null
            ? sets[Ch56Domain.CargoBaySlot].mount.WeaponMount.jsonKey
            : null;
        string s1 = sets.Length > Ch56Domain.MissionPodSlot && sets[Ch56Domain.MissionPodSlot].mount.WeaponMount != null
            ? sets[Ch56Domain.MissionPodSlot].mount.WeaponMount.jsonKey
            : null;

        activePod = Ch56PodRules.DetectActivePod(s0, s1);
        BindActivePodComponents(sets);
    }

    private void BindActivePodComponents(HardpointSet[] sets)
    {
        int podSlot = activePod == Ch56PodKind.Cargo ? Ch56Domain.CargoBaySlot : Ch56Domain.MissionPodSlot;
        GameObject spawned = null;
        if (sets != null && podSlot < sets.Length && sets[podSlot] != null &&
            sets[podSlot].hardpoints != null && sets[podSlot].hardpoints.Count > 0)
            spawned = sets[podSlot].hardpoints[0].GetSpawnedPrefab();

        bool podChanged = activePod != lastBoundPod || spawned != boundPodRoot;
        if (podChanged)
        {
            rampOrDoorsOpen = false;
            podSystemDeployed = false;
            rampAnim01 = 0f;
            if (cargoBayDoor != null && activePod != Ch56PodKind.Cargo)
                cargoBayDoor.ResetClosed();
        }

        // Preserve already-captured rest transforms when RefreshFromWeapons fires twice for the same spawned pod root
        // (avoids overwriting rest pose if ramp/doors were already articulated!).
        bool keepExistingRampRest = !podChanged && boundPodRoot != null;
        Transform prevRamp = activePodRamp;
        Quaternion prevRampRest = activePodRampRest;
        Vector3 prevRampAxis = activePodRampAxis;
        Transform prevRampUpper = activePodRampUpper;
        Quaternion prevRampUpperRest = activePodRampUpperRest;
        Vector3 prevRampUpperAxis = activePodRampUpperAxis;
        Transform[] prevDoors = activePodDoors;
        Vector3[] prevDoorsRest = activePodDoorsRest;

        farpPod = null;
        ewPod = null;
        gunGuard = null;
        slingRig = null;
        activeUnitCargo = null;
        activePodRamp = null;
        activePodRampUpper = null;
        activePodDoors = null;
        activePodDoorsRest = null;
        lastObservedCargoAmmo = 0;

        if (!cargoBayDoorBound && sets != null && sets.Length > Ch56Domain.CargoBaySlot &&
            sets[Ch56Domain.CargoBaySlot] != null && sets[Ch56Domain.CargoBaySlot].hardpoints != null &&
            sets[Ch56Domain.CargoBaySlot].hardpoints.Count > 0)
        {
            BayDoor door = sets[Ch56Domain.CargoBaySlot].hardpoints[0].GetCargoDoor();
            if (door is Ch56CargoRampBayDoor ch56Door)
            {
                cargoBayDoor = ch56Door;
                cargoBayDoor.Bind(this);
                cargoBayDoorBound = true;
            }
        }

        lastBoundPod = activePod;
        boundPodRoot = spawned;
        if (spawned == null) return;

        if (activePod == Ch56PodKind.Bare)
        {
            slingRig = spawned.GetComponent<Ch56SlingRigController>();
            if (slingRig == null) slingRig = spawned.AddComponent<Ch56SlingRigController>();
            slingRig.Bind(aircraft, podBayTransform, slingHookTransform);
        }
        else if (activePod == Ch56PodKind.Farp)
        {
            farpPod = spawned.GetComponent<SkycraneFarpPod>();
            if (farpPod == null) farpPod = spawned.AddComponent<SkycraneFarpPod>();
            Hardpoint hp = sets[podSlot].hardpoints[0];
            farpPod.Attach(aircraft, hp);
        }
        else if (activePod == Ch56PodKind.Gunship)
        {
            gunGuard = spawned.GetComponent<SkycraneGunshipTurretGuard>();
            if (gunGuard == null) gunGuard = spawned.AddComponent<SkycraneGunshipTurretGuard>();
            gunGuard.Attach(aircraft);
        }
        else if (activePod == Ch56PodKind.EwDrone)
        {
            ewPod = spawned.GetComponent<SkycraneEwHivePod>();
            if (ewPod == null) ewPod = spawned.AddComponent<SkycraneEwHivePod>();
            ewPod.Attach(aircraft, mixer);
        }
        else if (activePod == Ch56PodKind.Cargo || activePod == Ch56PodKind.Assault)
        {
            if (activePod == Ch56PodKind.Cargo)
            {
                activeUnitCargo = spawned.GetComponent<UnitCargo>();
                if (activeUnitCargo == null) activeUnitCargo = spawned.GetComponentInChildren<UnitCargo>(true);
                lastObservedCargoAmmo = activeUnitCargo != null ? activeUnitCargo.GetAmmoLoaded() : 0;
            }

            if (keepExistingRampRest && (prevRamp != null || prevRampUpper != null || (prevDoors != null && prevDoors.Length > 0)))
            {
                activePodRamp = prevRamp;
                activePodRampRest = prevRampRest;
                activePodRampAxis = prevRampAxis;
                activePodRampUpper = prevRampUpper;
                activePodRampUpperRest = prevRampUpperRest;
                activePodRampUpperAxis = prevRampUpperAxis;
                activePodDoors = prevDoors;
                activePodDoorsRest = prevDoorsRest;
            }
            else
            {
                var doors = new List<Transform>(2);
                foreach (Transform t in spawned.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    string n = t.name;
                    if (n.IndexOf("RampUpper", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        activePodRampUpper = t;
                        activePodRampUpperRest = t.localRotation;
                        activePodRampUpperAxis = ResolveParentRightAxis(t, aircraft != null ? aircraft.transform : transform);
                    }
                    else if (n.IndexOf("RampLower", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             n.IndexOf("RampRear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             (activePodRamp == null &&
                              n.IndexOf("Ramp", StringComparison.OrdinalIgnoreCase) >= 0 &&
                              n.IndexOf("Hazard", StringComparison.OrdinalIgnoreCase) < 0 &&
                              n.IndexOf("BayDoor", StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        activePodRamp = t;
                        activePodRampRest = t.localRotation;
                        activePodRampAxis = ResolveParentRightAxis(t, aircraft != null ? aircraft.transform : transform);
                    }
                    else if (n.IndexOf("Door", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             n.IndexOf("BayDoor", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        doors.Add(t);
                    }
                }
                if (doors.Count > 0)
                {
                    activePodDoors = doors.ToArray();
                    activePodDoorsRest = new Vector3[activePodDoors.Length];
                    for (int i = 0; i < activePodDoors.Length; i++)
                        activePodDoorsRest[i] = activePodDoors[i].localPosition;
                }
            }
        }
    }

    private static Vector3 ResolveParentRightAxis(Transform target, Transform aircraftRoot)
    {
        if (target == null || target.parent == null || aircraftRoot == null) return Vector3.right;
        Vector3 axis = target.parent.InverseTransformDirection(aircraftRoot.right);
        return axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector3.right;
    }

    internal void SnapRampInstant(bool open)
    {
        rampAnim01 = open ? 1f : 0f;
        ApplyRampAndDoorPose();
    }

    internal void SetAuthoritativeRampOrDoors(bool open)
    {
        rampOrDoorsOpen = open;
        if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
        {
            string label = activePod == Ch56PodKind.Cargo ? "CARGO RO-RO RAMP" : "ASSAULT FAST-ROPE DOORS";
            SceneSingleton<AircraftActionsReport>.i.ReportText(label + (open ? ": OPEN" : ": CLOSED"), 2.5f);
        }
    }

    internal void SetAuthoritativePodDeploy(bool deployed)
    {
        if (activePod == Ch56PodKind.EwDrone && deployed)
        {
            bool landed = aircraft != null && aircraft.IsLanded();
            float alt = aircraft != null ? aircraft.radarAlt : 0f;
            float kneel = mixer != null ? mixer.KneelFraction : 0f;
            if (!Ch56EwHiveMath.CanDeployRadome(landed, alt, kneel))
            {
                if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
                    SceneSingleton<AircraftActionsReport>.i.ReportText("EW RADOME DEPLOY BLOCKED: AIRBORNE > 5 m AGL REQUIRED", 3f);
                return;
            }
        }
        podSystemDeployed = deployed;
        if (ewPod != null) ewPod.SetRadomeDeployed(deployed);
        if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
        {
            string sysName = activePod == Ch56PodKind.EwDrone ? "360° AESA RADOME" : "POD SYSTEM";
            SceneSingleton<AircraftActionsReport>.i.ReportText(sysName + (deployed ? ": DEPLOYED" : ": STOWED"), 2.5f);
        }
    }

    internal void TriggerAuthoritativeEwLaunch()
    {
        if (activePod != Ch56PodKind.EwDrone || ewPod == null) return;
        ewPod.TryLaunchNextTube();
    }

    internal void ApplyRemoteState(
        bool rampOpen,
        bool deployed,
        bool farpActive,
        float farpFuelFrac,
        float farpSupplyFrac,
        int dronesLeft)
    {
        rampOrDoorsOpen = rampOpen;
        podSystemDeployed = deployed;
        remoteFarpAuraActive = farpActive;
        remoteFarpFuelFrac = Mathf.Clamp01(farpFuelFrac);
        remoteFarpSupplyFrac = Mathf.Clamp01(farpSupplyFrac);
        remoteEwDronesLeft = Mathf.Clamp(dronesLeft, 0, Ch56EwHiveMath.DroneTubeCount);
        if (ewPod != null) ewPod.ApplyRemoteState(deployed, remoteEwDronesLeft);
    }

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) return;

        // Local pilot controls (zero Find* calls, zero LINQ).
        if (GameManager.IsLocalAircraft(aircraft) && GameManager.flightControlsEnabled && Ch56Settings.Current != null)
        {
            if (Input.GetKeyDown(Ch56Settings.Current.KneelKey.Value) && mixer != null)
                mixer.ToggleKneel();
            if (Input.GetKeyDown(Ch56Settings.Current.CraneViewKey.Value) && mixer != null)
                mixer.ToggleCraneCameraView();
            if (Input.GetKeyDown(Ch56Settings.Current.PodActionKey.Value))
                HandlePrimaryPodActionKey();
        }

        // Animate spine twistlocks, umbilical, and Cargo/Assault ramp & sliding doors.
        float dt = Time.deltaTime;
        bool podAttached = activePod != Ch56PodKind.Bare;
        lockAnim01 = Mathf.MoveTowards(lockAnim01, podAttached ? 1f : 0f, dt * 0.8f);
        if (umbilicalTransform != null)
            umbilicalTransform.localPosition = new Vector3(0f, -0.18f * lockAnim01, 0f);
        if (lockJawTransforms != null)
        {
            Quaternion jawRot = Quaternion.Euler(0f, 90f * lockAnim01, 0f);
            for (int i = 0; i < lockJawTransforms.Length; i++)
                if (lockJawTransforms[i] != null) lockJawTransforms[i].localRotation = jawRot;
        }

        bool bayDoorWantsOpen = activePod == Ch56PodKind.Cargo && cargoBayDoor != null && cargoBayDoor.IsCommandedOpen;
        bool hangarCargoPreviewOpen = !aircraft.networked && activePod == Ch56PodKind.Cargo &&
            activeUnitCargo != null && activeUnitCargo.GetAmmoLoaded() > 0;
        float targetRamp = (rampOrDoorsOpen || bayDoorWantsOpen || hangarCargoPreviewOpen) ? 1f : 0f;
        rampAnim01 = Mathf.MoveTowards(rampAnim01, targetRamp, dt * 0.65f);
        AirframeFoley.Door(aircraft, rampCue.Step(rampAnim01));
        ApplyRampAndDoorPose();

        // Detect live UnitCargo deploys and grant freshly spawned containers/vehicles a brief aft exit collision corridor.
        if (activePod == Ch56PodKind.Cargo && activeUnitCargo != null)
        {
            int curAmmo = activeUnitCargo.GetAmmoLoaded();
            if (curAmmo < lastObservedCargoAmmo)
                cargoExitScanUntil = Time.time + 3.5f;
            lastObservedCargoAmmo = curAmmo;

            if (Time.time < cargoExitScanUntil)
                ProtectFreshCargoExits();
        }
    }

    private void ApplyRampAndDoorPose()
    {
        float lowerDeg = activePod == Ch56PodKind.Cargo ? CargoLowerRampOpenDeg : AssaultRearRampOpenDeg;
        if (activePodRamp != null)
            activePodRamp.localRotation = Quaternion.AngleAxis(lowerDeg * rampAnim01, activePodRampAxis) * activePodRampRest;
        if (activePodRampUpper != null)
            activePodRampUpper.localRotation = Quaternion.AngleAxis(CargoUpperDoorOpenDeg * rampAnim01, activePodRampUpperAxis) * activePodRampUpperRest;
        if (activePodDoors != null && activePodDoorsRest != null)
        {
            for (int i = 0; i < activePodDoors.Length && i < activePodDoorsRest.Length; i++)
            {
                if (activePodDoors[i] == null) continue;
                Vector3 r = activePodDoorsRest[i];
                activePodDoors[i].localPosition = new Vector3(r.x, r.y, r.z - 1.15f * rampAnim01);
            }
        }
    }

    private void ProtectFreshCargoExits()
    {
        if (aircraft == null) return;
        GlobalPosition myPos = aircraft.GlobalPosition();
        Vector3 rampExitWorld = aircraft.transform.TransformPoint(new Vector3(0f, -1.60f, -3.60f));
        foreach (Unit u in BattlefieldGrid.GetUnitsInRangeEnumerable(myPos, 16f))
        {
            if (u == null || u == aircraft || u.disabled) continue;
            bool isDeployableCargo = (u is Container c && c.ownerID == aircraft.persistentID) ||
                (u is GroundVehicle && (u.transform.position - rampExitWorld).sqrMagnitude <= 10f * 10f);
            if (!isDeployableCargo) continue;
            if (u.gameObject.GetComponent<Ch56CargoExitCorridor>() == null)
                u.gameObject.AddComponent<Ch56CargoExitCorridor>().Bind(aircraft);
        }
    }

    internal void HandleSpineCatastrophicDamage()
    {
        if (spineCatastrophicHandled || aircraft == null) return;
        spineCatastrophicHandled = true;

        // Release any suspended slingload cleanly so ConfigurableJoint never dangles on a failing spine.
        if (slingRig != null && slingRig.Hook != null &&
            slingRig.Hook.deployState == SlingloadHook.DeployState.Connected)
        {
            slingRig.Hook.SetState();
        }

        if (ewPod != null)
        {
            ewPod.SetRadomeDeployed(false);
            ewPod.enabled = false;
        }
        if (farpPod != null)
            farpPod.enabled = false;

        // Gracefully separate any attached belly mission pod so it drops free without NREs.
        if (aircraft.weaponManager != null && aircraft.weaponManager.hardpointSets != null)
        {
            HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
            Vector3 inheritedVel = aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;
            Vector3 dropImpulse = -aircraft.transform.up * 2.2f;
            for (int slot = Ch56Domain.CargoBaySlot; slot <= Ch56Domain.MissionPodSlot; slot++)
            {
                if (slot >= sets.Length || sets[slot] == null || sets[slot].hardpoints == null) continue;
                for (int h = 0; h < sets[slot].hardpoints.Count; h++)
                {
                    Hardpoint hp = sets[slot].hardpoints[h];
                    if (hp == null) continue;
                    GameObject spawned = hp.GetSpawnedPrefab();
                    if (spawned == null || activePod == Ch56PodKind.Bare) continue;
                    spawned.transform.SetParent(null, true);
                    Rigidbody podRb = spawned.GetComponent<Rigidbody>();
                    if (podRb == null) podRb = spawned.AddComponent<Rigidbody>();
                    podRb.mass = Mathf.Max(500f, Ch56Domain.GetPodSpec(activePod).TareMassKg);
                    podRb.useGravity = true;
                    podRb.linearVelocity = inheritedVel + dropImpulse;
                    podRb.angularVelocity = aircraft.rb != null ? aircraft.rb.angularVelocity : Vector3.zero;
                    Destroy(spawned, 20f);
                }
            }
        }

        // Clear cached pod component references so Update() stays 100% NRE-free.
        farpPod = null;
        ewPod = null;
        gunGuard = null;
        slingRig = null;
        activeUnitCargo = null;
        activePodRamp = null;
        activePodRampUpper = null;
        activePodDoors = null;
        activePodDoorsRest = null;
        podSystemDeployed = false;
        rampOrDoorsOpen = false;

        if (GameManager.IsLocalAircraft(aircraft) && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText("SPINE STRUCTURAL FAILURE: BELLY POD JETTISONED", 3.5f);
    }

    private void HandlePrimaryPodActionKey()
    {
        if (activePod == Ch56PodKind.Cargo || activePod == Ch56PodKind.Assault)
        {
            Ch56Net.SendIntent(aircraft, Ch56Net.RampDoorsAction, (byte)(rampOrDoorsOpen ? 0 : 1));
        }
        else if (activePod == Ch56PodKind.EwDrone)
        {
            if (!podSystemDeployed)
                Ch56Net.SendIntent(aircraft, Ch56Net.PodDeployAction, 1);
            else
                Ch56Net.SendIntent(aircraft, Ch56Net.EwLaunchAction, 1);
        }
    }
}

/// <summary>
/// Host-authoritative landed Mobile FARP &amp; Tanker Pod runtime.
/// Handles rearming, refueling, and repairing nearby friendlies directly because vanilla Rearmer/Refueler/Repairer
/// subscribe to attachedUnit.onInitialize before Hardpoint.SpawnMount() runs.
/// Also transfers fuel into the host CH-56's internal tanks with live Hardpoint.ModifyMass burn-down.
/// </summary>
internal sealed class SkycraneFarpPod : MonoBehaviour
{
    private Aircraft carrier;
    private Hardpoint hardpoint;
    private float fuelPoolKg = Ch56FarpMath.FuelPoolMaxKg;
    private float supplyPoolKg = Ch56FarpMath.RearmRepairSupplyMaxKg;
    private float appliedPayloadMassKg;
    private float nextAuraTick;
    private float nextFeedbackTime;
    private bool auraActive;
    private bool prevAuraActive;
    private int[] rearmGrantScratch = new int[16];

    internal bool AuraActive => auraActive;
    internal float FuelPoolKg => fuelPoolKg;
    internal float SupplyPoolKg => supplyPoolKg;
    internal float FuelFraction => Mathf.Clamp01(fuelPoolKg / Ch56FarpMath.FuelPoolMaxKg);
    internal float SupplyFraction => Mathf.Clamp01(supplyPoolKg / Ch56FarpMath.RearmRepairSupplyMaxKg);

    internal void Attach(Aircraft owner, Hardpoint hp)
    {
        ReleaseDynamicMass();
        carrier = owner;
        hardpoint = hp;
        fuelPoolKg = Ch56FarpMath.FuelPoolMaxKg;
        supplyPoolKg = Ch56FarpMath.RearmRepairSupplyMaxKg;
        prevAuraActive = false;
        nextFeedbackTime = 0f;
        SyncDynamicMass();
    }

    internal void ReplenishAtAirbase()
    {
        fuelPoolKg = Ch56FarpMath.FuelPoolMaxKg;
        supplyPoolKg = Ch56FarpMath.RearmRepairSupplyMaxKg;
        SyncDynamicMass();
    }

    private void FixedUpdate()
    {
        if (carrier == null || carrier.disabled)
        {
            auraActive = false;
            prevAuraActive = false;
            return;
        }

        // Top up host CH-56 internal tanks live from the 5,000 kg FARP pool (AlbatrossTankUnit pattern).
        if (carrier.LocalSim && fuelPoolKg > 0.1f)
            TopUpCarrierInternalFuel(Time.fixedDeltaTime);

        if (!GameAccess.IsServer()) return;

        bool canAura = Ch56FarpMath.CanActivateAura(carrier.IsLanded(), carrier.radarAlt, carrier.speed, carrier.disabled);
        auraActive = canAura && (fuelPoolKg > 1f || supplyPoolKg > 1f);
        if (auraActive != prevAuraActive)
        {
            prevAuraActive = auraActive;
            if (GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
            {
                string msg = auraActive
                    ? "MOBILE FARP ACTIVE (65 m AURA · REFUEL / REARM / REPAIR)"
                    : (canAura ? "MOBILE FARP: FUEL & SUPPLY POOLS DEPLETED" : "MOBILE FARP: STANDBY (AIRBORNE)");
                SceneSingleton<AircraftActionsReport>.i.ReportText(msg, 3f);
            }
            Ch56Net.Broadcast(carrier);
        }

        if (!auraActive || Time.timeSinceLevelLoad < nextAuraTick) return;

        nextAuraTick = Time.timeSinceLevelLoad + Ch56FarpMath.RearmTickIntervalSec;
        ServiceNearbyFriendlies(Ch56FarpMath.RearmTickIntervalSec);
        SyncDynamicMass();
        Ch56Net.Broadcast(carrier);
    }

    private void TopUpCarrierInternalFuel(float dt)
    {
        List<FuelTank> tanks = carrier.GetFuelTanks();
        if (tanks == null || tanks.Count == 0) return;

        float transferred = 0f;
        for (int i = 0; i < tanks.Count && fuelPoolKg > 0.1f; i++)
        {
            FuelTank tank = tanks[i];
            if (tank == null) continue;
            float cap = tank.GetCapacity();
            if (cap <= 0f) continue;
            float deficit = cap - tank.GetLevel();
            if (deficit <= 1f) continue;
            float step = Ch56FarpMath.ComputeFuelTransferKg(fuelPoolKg, deficit, dt, Ch56FarpMath.SelfTopUpRateKgPerSec);
            if (step <= 0f) continue;
            if (tank.Refuel(Mathf.Clamp01((tank.GetLevel() + step) / cap)))
            {
                fuelPoolKg = Mathf.Max(0f, fuelPoolKg - step);
                transferred += step;
            }
        }
        if (transferred > 0f) SyncDynamicMass();
    }

    private void ServiceNearbyFriendlies(float tickSeconds)
    {
        if (carrier.NetworkHQ == null) return;
        GlobalPosition myPos = carrier.GlobalPosition();
        float totalSupplyCredit = 0f;
        float totalRefuelCredit = 0f;
        float servicedFuelKg = 0f;
        int servicedRounds = 0;
        float servicedRepairHp = 0f;

        foreach (Unit unit in BattlefieldGrid.GetUnitsInRangeEnumerable(myPos, Ch56FarpMath.AuraRadiusM))
        {
            if (unit == null || unit == carrier || unit.disabled || unit.NetworkHQ != carrier.NetworkHQ)
                continue;
            float dist = FastMath.Distance(unit.transform.position, carrier.transform.position);
            if (!Ch56FarpMath.IsTargetInRange(dist)) continue;

            Aircraft targetAc = unit as Aircraft;
            bool isAircraft = targetAc != null;
            if (!Ch56FarpMath.CanServiceUnit(unit.disabled, isAircraft, unit.radarAlt, unit.speed))
                continue;

            // 1) Refuel friendly unit from 5,000 kg FARP pool (works directly on fuelTanks up to full capacity,
            //    never stalled by vanilla Aircraft.CanRefuel's strict needsFuel / <= 1 m/s gate!).
            if (fuelPoolKg > 1f)
            {
                if (isAircraft)
                {
                    float transferred = RefuelFriendlyAircraft(targetAc, tickSeconds);
                    if (transferred > 0f)
                    {
                        servicedFuelKg += transferred;
                        if (carrier.Player != null && carrier.Player != unit.GetPlayer())
                            totalRefuelCredit += 0.12f * Mathf.Sqrt(Mathf.Max(1f, unit.definition != null ? unit.definition.value : 10f));
                    }
                }
                else if (unit is IRefuelable refuelable && refuelable.CanRefuel())
                {
                    float grant = Ch56FarpMath.ComputeFuelTransferKg(fuelPoolKg, 250f, tickSeconds);
                    if (grant > 0f)
                    {
                        refuelable.Refuel(carrier);
                        fuelPoolKg = Mathf.Max(0f, fuelPoolKg - grant);
                        servicedFuelKg += grant;
                        if (carrier.Player != null && carrier.Player != unit.GetPlayer())
                            totalRefuelCredit += 0.12f * Mathf.Sqrt(Mathf.Max(1f, unit.definition != null ? unit.definition.value : 10f));
                    }
                }
            }

            // 2) Rearm friendly unit within 3,200 kg FARP supply budget (zero allocation when nothing needs rearming).
            if (supplyPoolKg > 1f && unit.weaponStations != null && unit.weaponStations.Count > 0)
            {
                int stationCount = unit.weaponStations.Count;
                if (rearmGrantScratch.Length < stationCount)
                    rearmGrantScratch = new int[stationCount];
                bool anyRearm = false;
                for (int s = 0; s < stationCount; s++)
                {
                    rearmGrantScratch[s] = 0;
                    WeaponStation ws = unit.weaponStations[s];
                    if (ws == null || ws.WeaponInfo == null || ws.WeaponInfo.cargo || ws.WeaponInfo.nuclear) continue;
                    int needed = ws.FullAmmo - ws.GetAmmoTotal();
                    if (needed <= 0) continue;
                    int given = Ch56FarpMath.ComputeRearmRounds(supplyPoolKg, ws.WeaponInfo.massPerRound, needed, out float usedKg);
                    if (given <= 0) continue;
                    rearmGrantScratch[s] = given;
                    supplyPoolKg = Mathf.Max(0f, supplyPoolKg - usedKg);
                    totalSupplyCredit += given * ws.WeaponInfo.costPerRound;
                    servicedRounds += given;
                    anyRearm = true;
                }
                if (anyRearm)
                {
                    var grants = new int[stationCount];
                    Array.Copy(rearmGrantScratch, grants, stationCount);
                    unit.RpcRearm(new RearmEventArgs { Rearmer = carrier, Stations = grants });
                }
            }

            // 3) Repair damaged friendly buildings (IRepairable) AND aircraft / helicopters / ground vehicles / ships (UnitPart HP).
            if (supplyPoolKg > 1f)
            {
                if (unit is IRepairable repairable && repairable.NeedsRepair())
                {
                    float repairHp = Ch56FarpMath.ComputeRepairHp(supplyPoolKg, 100f, tickSeconds, out float usedKg);
                    if (repairHp > 0f)
                    {
                        repairable.Repair(carrier, repairHp);
                        foreach (UnitPart part in unit.partLookup)
                            if (part != null) FieldRepair.Set(part, part.hitPoints); // Building.Repair leaves the damage paint on
                        FieldRepair.Send(unit);
                        supplyPoolKg = Mathf.Max(0f, supplyPoolKg - usedKg);
                        servicedRepairHp += repairHp;
                    }
                }
                else
                {
                    float repaired = RepairFriendlyUnitParts(unit, tickSeconds);
                    if (repaired > 0f)
                    {
                        servicedRepairHp += repaired;
                        totalSupplyCredit += repaired * 0.25f;
                    }
                }
            }
        }

        if (carrier.Player != null)
        {
            if (totalRefuelCredit > 0f)
                carrier.NetworkHQ.ReportRefuelAction(carrier.Player, null, totalRefuelCredit);
            if (totalSupplyCredit > 0f)
                carrier.NetworkHQ.ReportSupplyAction(carrier.Player, carrier, totalSupplyCredit);
        }

        if ((servicedFuelKg > 0.5f || servicedRounds > 0 || servicedRepairHp > 0.5f) &&
            Time.timeSinceLevelLoad >= nextFeedbackTime &&
            GameManager.IsLocalAircraft(carrier) &&
            SceneSingleton<AircraftActionsReport>.i != null)
        {
            nextFeedbackTime = Time.timeSinceLevelLoad + 6f;
            int fuelPct = Mathf.RoundToInt(FuelFraction * 100f);
            int supPct = Mathf.RoundToInt(SupplyFraction * 100f);
            SceneSingleton<AircraftActionsReport>.i.ReportText(
                "FARP SERVICE: +" + Mathf.RoundToInt(servicedFuelKg) + " kg FUEL · +" + servicedRounds + " RND · +" +
                Mathf.RoundToInt(servicedRepairHp) + " HP  [FUEL " + fuelPct + "% · SUP " + supPct + "%]",
                4f);
        }

        SyncDynamicMass();
    }

    private float RefuelFriendlyAircraft(Aircraft targetAc, float tickSeconds)
    {
        List<FuelTank> tanks = targetAc.GetFuelTanks();
        if (tanks == null || tanks.Count == 0) return 0f;

        float totalDeficit = 0f;
        float totalCap = 0f;
        for (int i = 0; i < tanks.Count; i++)
        {
            FuelTank tank = tanks[i];
            if (tank == null || tank.part == null || tank.part.IsDetached()) continue;
            float cap = tank.GetCapacity();
            if (cap <= 0f) continue;
            totalCap += cap;
            totalDeficit += Mathf.Max(0f, cap - tank.GetLevel());
        }
        if (totalDeficit <= 1f || totalCap <= 0f) return 0f;

        float budgetKg = Ch56FarpMath.ComputeFuelTransferKg(fuelPoolKg, totalDeficit, tickSeconds);
        if (budgetKg <= 0f) return 0f;

        float transferred = 0f;
        float newTotalMass = 0f;
        for (int i = 0; i < tanks.Count; i++)
        {
            FuelTank tank = tanks[i];
            if (tank == null || tank.part == null || tank.part.IsDetached()) continue;
            float cap = tank.GetCapacity();
            if (cap <= 0f) continue;
            float cur = tank.GetLevel();
            float def = Mathf.Max(0f, cap - cur);
            if (def > 0.1f && transferred < budgetKg)
            {
                float share = Mathf.Min(def, budgetKg * (def / totalDeficit));
                float remaining = budgetKg - transferred;
                if (share > remaining) share = remaining;
                float targetRatio = Mathf.Clamp01((cur + share) / cap);
                if (tank.Refuel(targetRatio))
                {
                    float delta = Mathf.Max(0f, tank.GetLevel() - cur);
                    transferred += delta;
                    fuelPoolKg = Mathf.Max(0f, fuelPoolKg - delta);
                }
            }
            newTotalMass += tank.GetLevel();
        }

        if (transferred > 0f)
        {
            float newRatio = Mathf.Clamp01(newTotalMass / totalCap);
            targetAc.NetworkfuelLevel = Mathf.Max(targetAc.NetworkfuelLevel, newRatio);
            // Notify clients via vanilla RpcRefuel when the receiver has been topped off to its target level.
            if (newRatio >= 0.995f && targetAc.CanRefuel())
                targetAc.Refuel(carrier);
        }
        return transferred;
    }

    private float RepairFriendlyUnitParts(Unit unit, float tickSeconds)
    {
        if (unit.partLookup == null || unit.partLookup.Count == 0 || supplyPoolKg <= 1f) return 0f;

        float totalMissing = 0f;
        for (int i = 0; i < unit.partLookup.Count; i++)
        {
            UnitPart part = unit.partLookup[i];
            if (part == null || part.IsDetached() || part.hitPoints >= 99.5f) continue;
            totalMissing += 100f - Mathf.Max(0f, part.hitPoints);
        }
        if (totalMissing <= 0.5f) return 0f;

        float budgetHp = Ch56FarpMath.ComputeRepairHp(supplyPoolKg, totalMissing, tickSeconds, out _);
        if (budgetHp <= 0f) return 0f;

        float appliedHp = 0f;
        for (int i = 0; i < unit.partLookup.Count && appliedHp < budgetHp; i++)
        {
            UnitPart part = unit.partLookup[i];
            if (part == null || part.IsDetached() || part.hitPoints >= 99.5f) continue;
            float missing = 100f - Mathf.Max(0f, part.hitPoints);
            float grant = Mathf.Min(missing, budgetHp - appliedHp);
            if (grant <= 0f) continue;

            FieldRepair.Set(part, part.hitPoints + grant);
            appliedHp += grant;
        }

        if (appliedHp > 0f)
        {
            FieldRepair.Send(unit);
            float usedKg = appliedHp * Ch56FarpMath.RepairSupplyKgPerHp;
            supplyPoolKg = Mathf.Max(0f, supplyPoolKg - usedKg);
        }
        return appliedHp;
    }

    private void SyncDynamicMass()
    {
        if (hardpoint == null) return;
        float desired = fuelPoolKg + supplyPoolKg;
        float delta = desired - appliedPayloadMassKg;
        if (Mathf.Abs(delta) > 0.5f)
        {
            hardpoint.ModifyMass(delta);
            appliedPayloadMassKg = desired;
        }
    }

    private void ReleaseDynamicMass()
    {
        if (hardpoint != null && Mathf.Abs(appliedPayloadMassKg) > 0.5f)
            hardpoint.ModifyMass(-appliedPayloadMassKg);
        appliedPayloadMassKg = 0f;
    }

    private void OnDestroy() => ReleaseDynamicMass();
}

/// <summary>
/// Zero-allocation firing-clearance interlock for the CH-56 Gunship ventral 30 mm turret.
/// Runs after Turret.FixedUpdate so any line-of-fire intersecting own forward nose or straddle gear colliders
/// immediately engages Gun.Safety and halts the burst before a single bullet can self-hit the airframe.
/// </summary>
[DefaultExecutionOrder(200)]
internal sealed class SkycraneGunshipTurretGuard : MonoBehaviour
{
    private const float ClearanceCheckRangeM = 9.5f;
    private static readonly RaycastHit[] GuardHits = new RaycastHit[16];
    private static readonly int GuardMask =
        ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.IgnoreCollisionsMask | (int)PhysicsLayers.MusicAreaMask);

    private Aircraft carrier;
    private Turret turret;
    private Gun gun;
    private Transform[] muzzles;
    private bool blockedBySelf;

    internal bool BlockedBySelf => blockedBySelf;

    internal void Attach(Aircraft owner)
    {
        carrier = owner;
        turret = GetComponentInChildren<Turret>(true);
        gun = GetComponentInChildren<Gun>(true);
        muzzles = gun != null ? gun.muzzles : null;
        if (turret != null)
            turret.maxElevation = Mathf.Min(turret.maxElevation, -2f);
        blockedBySelf = false;
    }

    private void Awake()
    {
        if (turret == null) turret = GetComponentInChildren<Turret>(true);
        if (gun == null) gun = GetComponentInChildren<Gun>(true);
        if (gun != null) muzzles = gun.muzzles;
    }

    private void FixedUpdate()
    {
        if (carrier == null)
            carrier = AircraftParts.OwnerOf(this) as Aircraft;
        if (carrier == null || carrier.disabled || gun == null) return;

        bool masked = IsLineOfFireMaskedByOwnAirframe();
        if (masked)
        {
            gun.Safety = true;
            // Halt any already-active burst immediately inside Gun.FixedUpdate (ticksSinceTriggerPull >= 2 clears queuedBullets).
            if (gun.enabled)
                gun.ticksSinceTriggerPull = 99;
            blockedBySelf = true;
        }
        else if (blockedBySelf)
        {
            blockedBySelf = false;
            if (turret == null || turret.aimSafetyWeapon != gun)
                gun.Safety = false;
        }
    }

    private bool IsLineOfFireMaskedByOwnAirframe()
    {
        if (muzzles != null && muzzles.Length > 0)
        {
            for (int m = 0; m < muzzles.Length; m++)
            {
                Transform mz = muzzles[m];
                if (mz != null && CheckRayHitsSelf(mz.position, mz.forward))
                    return true;
            }
            return false;
        }
        Transform fallback = turret != null && turret.elevationTransform != null ? turret.elevationTransform : gun.transform;
        return fallback != null && CheckRayHitsSelf(fallback.position, fallback.forward);
    }

    private bool CheckRayHitsSelf(Vector3 origin, Vector3 dir)
    {
        int count = Physics.RaycastNonAlloc(origin, dir, GuardHits, ClearanceCheckRangeM, GuardMask);
        for (int i = 0; i < count; i++)
        {
            Collider col = GuardHits[i].collider;
            if (col == null) continue;
            if (col.transform.IsChildOf(carrier.transform)) return true;
            UnitPart up = col.GetComponentInParent<UnitPart>();
            if (up != null && up.parentUnit == carrier) return true;
        }
        return false;
    }
}

/// <summary>
/// EW / C4ISR &amp; 12-Tube UAV Hive Pod runtime:
/// controls the retractable -0.45 m 360° AESA radome (airborne interlock), Radar/RadarJammer activation &amp; power boost,
/// and 12-tube pneumatic loitering/UAV launch pacing.
/// </summary>
internal sealed class SkycraneEwHivePod : MonoBehaviour
{
    private Aircraft carrier;
    private TandemRotorMixer mixer;
    private Transform radomeTransform;
    private Vector3 radomeRestPos;
    private Transform radomeMastTransform;
    private Renderer radomeMastRenderer;
    private Vector3 radomeSaucerTopLocal;
    private Radar podRadar;
    private RadarJammer podJammer;
    private MissileLauncher[] hiveLaunchers;

    private bool radomeRestCaptured;
    private bool radomeDeployed;
    private float radomeAnim01;
    private int tubesRemaining = Ch56EwHiveMath.DroneTubeCount;
    private float lastLaunchTime = -100f;

    internal int TubesRemaining => tubesRemaining;
    internal bool RadomeDeployed => radomeDeployed;
    internal bool RadarOnline => podRadar != null && podRadar.activated;

    internal void Attach(Aircraft owner, TandemRotorMixer tandemMixer)
    {
        carrier = owner;
        mixer = tandemMixer;
        podRadar = GetComponentInChildren<Radar>(true);
        podJammer = GetComponentInChildren<RadarJammer>(true);
        hiveLaunchers = GetComponentsInChildren<MissileLauncher>(true);
        Transform fallbackRadome = null;
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            if (t.name.IndexOf("RadomeDish", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                radomeTransform = t;
                break;
            }
            if (fallbackRadome == null && t.name.IndexOf("Radome", StringComparison.OrdinalIgnoreCase) >= 0)
                fallbackRadome = t;
        }
        if (radomeTransform == null) radomeTransform = fallbackRadome;
        if (radomeTransform != null)
        {
            if (!radomeRestCaptured)
            {
                radomeRestPos = radomeTransform.localPosition;
                radomeRestCaptured = true;
            }
            EnsureTelescopingMast();
        }

        if (podRadar != null && carrier != null)
        {
            if (podRadar.attachedUnit == null) podRadar.AttachToUnit(carrier);
            if (radomeTransform != null) podRadar.scanner = radomeTransform;
            bool radarOn = radomeAnim01 > 0.75f;
            podRadar.activated = radarOn;
            podRadar.enabled = radarOn && !GameManager.IsHeadless;
        }
        if (podJammer != null && carrier != null && podJammer.aircraft == null)
        {
            podJammer.AttachToUnit(carrier);
        }
    }

    private void EnsureTelescopingMast()
    {
        if (radomeTransform == null || radomeTransform.parent == null || radomeMastTransform != null) return;
        Transform parent = radomeTransform.parent;

        // Measure the exact saucer top center in parent (+Y up) local space so the mast bridges cleanly from pod belly to saucer.
        Vector3 topLocal = radomeRestPos;
        if (radomeTransform.TryGetComponent(out MeshFilter mf) && mf != null && mf.sharedMesh != null)
        {
            Bounds lb = mf.sharedMesh.bounds;
            Vector3 c = lb.center;
            Vector3 e = lb.extents;
            float maxY = float.MinValue;
            Vector3 sum = Vector3.zero;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        Vector3 wp = radomeTransform.TransformPoint(new Vector3(c.x + sx * e.x, c.y + sy * e.y, c.z + sz * e.z));
                        Vector3 lp = parent.InverseTransformPoint(wp);
                        sum += lp;
                        if (lp.y > maxY) maxY = lp.y;
                    }
            Vector3 centerLocal = sum * 0.125f;
            topLocal = new Vector3(centerLocal.x, maxY, centerLocal.z);
        }
        radomeSaucerTopLocal = topLocal;

        Transform existingMast = parent.Find("PodEw_RadomeActuatorMast");
        GameObject mastGo;
        if (existingMast != null)
        {
            mastGo = existingMast.gameObject;
        }
        else
        {
            mastGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mastGo.name = "PodEw_RadomeActuatorMast";
            mastGo.layer = radomeTransform.gameObject.layer;
            if (mastGo.TryGetComponent(out Collider col) && col != null) Destroy(col);
            mastGo.transform.SetParent(parent, false);
            mastGo.transform.localRotation = Quaternion.identity;
        }

        Renderer mastRen = mastGo.GetComponent<Renderer>();
        if (mastRen != null)
        {
            if (radomeTransform.TryGetComponent(out Renderer dishRen) && dishRen != null && dishRen.sharedMaterial != null)
                mastRen.sharedMaterial = dishRen.sharedMaterial;
            mastRen.enabled = false;
        }
        mastGo.SetActive(false);
        radomeMastTransform = mastGo.transform;
        radomeMastRenderer = mastRen;
    }

    internal void SetRadomeDeployed(bool deployed) => radomeDeployed = deployed;

    internal void ApplyRemoteState(bool deployed, int remaining)
    {
        radomeDeployed = deployed;
        tubesRemaining = Mathf.Clamp(remaining, 0, Ch56EwHiveMath.DroneTubeCount);
    }

    internal bool TryLaunchNextTube()
    {
        float elapsed = Time.timeSinceLevelLoad - lastLaunchTime;
        if (!Ch56EwHiveMath.TryLaunchTube(tubesRemaining, elapsed, radomeDeployed, out int nextTubes))
        {
            if (carrier != null && GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
            {
                string msg = !radomeDeployed
                    ? "UAV HIVE: DEPLOY RADOME / BAY FIRST"
                    : (tubesRemaining <= 0 ? "UAV HIVE: ALL 12 TUBES EXPENDED" : "UAV HIVE: RECYCLING TUBE");
                SceneSingleton<AircraftActionsReport>.i.ReportText(msg, 2.5f);
            }
            return false;
        }

        lastLaunchTime = Time.timeSinceLevelLoad;
        tubesRemaining = nextTubes;

        // Fire an attached hive launcher if present; otherwise log telemetry for the pneumatic tube release.
        if (hiveLaunchers != null && carrier != null)
        {
            Unit target = carrier.weaponManager != null && carrier.weaponManager.GetTargetList().Count > 0
                ? carrier.weaponManager.GetTargetList()[0]
                : null;
            for (int i = 0; i < hiveLaunchers.Length; i++)
            {
                MissileLauncher ml = hiveLaunchers[i];
                if (ml == null || ml.GetAmmoLoaded() <= 0) continue;
                Vector3 vel = carrier.rb != null ? carrier.rb.linearVelocity : Vector3.zero;
                GlobalPosition aim = target != null ? target.GlobalPosition() : carrier.GlobalPosition() + carrier.transform.forward * 2000f;
                ml.Fire(carrier, target, vel, ml.weaponStation, aim);
                break;
            }
        }

        if (carrier != null && GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText("UAV HIVE LAUNCHED (" + tubesRemaining + "/12 REMAINING)", 2.5f);
        return true;
    }

    private void Update()
    {
        if (carrier == null || carrier.disabled) return;
        float kneel = mixer != null ? mixer.KneelFraction : 0f;
        if (radomeDeployed && !Ch56EwHiveMath.CanDeployRadome(carrier.IsLanded(), carrier.radarAlt, kneel))
        {
            radomeDeployed = false;
            if (GameManager.IsLocalAircraft(carrier) && SceneSingleton<AircraftActionsReport>.i != null)
                SceneSingleton<AircraftActionsReport>.i.ReportText("360° AESA RADOME: AUTO-STOWED (< 5 m AGL)", 3f);
            if (GameAccess.IsServer()) Ch56Net.Broadcast(carrier);
        }

        float rate = 1f / Ch56EwHiveMath.RadomeDeployDurationSec;
        radomeAnim01 = Mathf.MoveTowards(radomeAnim01, radomeDeployed ? 1f : 0f, Time.deltaTime * rate);
        float drop = Ch56EwHiveMath.RadomeDropM * radomeAnim01;
        if (radomeTransform != null)
            radomeTransform.localPosition = new Vector3(radomeRestPos.x, radomeRestPos.y - drop, radomeRestPos.z);

        if (radomeMastTransform != null && radomeMastRenderer != null)
        {
            bool showMast = radomeAnim01 > 0.01f;
            if (radomeMastTransform.gameObject.activeSelf != showMast)
                radomeMastTransform.gameObject.SetActive(showMast);
            if (radomeMastRenderer.enabled != showMast) radomeMastRenderer.enabled = showMast;
            if (showMast)
            {
                // Anchor top +0.35 m inside pod belly housing, bottom -0.12 m inside lowered saucer top (zero air gap);
                // slim 0.14 m shaft diameter stays cleanly inside the 0.24 m A-frame collar bore (zero Z-fighting!).
                float topY = radomeSaucerTopLocal.y + 0.35f;
                float botY = radomeSaucerTopLocal.y - drop - 0.12f;
                float height = Mathf.Max(0.10f, topY - botY);
                radomeMastTransform.localPosition = new Vector3(radomeSaucerTopLocal.x, (topY + botY) * 0.5f, radomeSaucerTopLocal.z);
                radomeMastTransform.localScale = new Vector3(0.14f, height * 0.5f, 0.14f);
            }
        }

        if (podRadar != null)
        {
            bool radarOnline = radomeAnim01 > 0.75f;
            if (podRadar.activated != radarOnline) podRadar.activated = radarOnline;
            bool wantEnabled = radarOnline && !GameManager.IsHeadless;
            if (podRadar.enabled != wantEnabled) podRadar.enabled = wantEnabled;
        }
    }

    private void OnDestroy()
    {
        if (podRadar == null) podRadar = GetComponentInChildren<Radar>(true);
        if (podRadar == null) return;

        podRadar.activated = false;
        Unit ownerUnit = carrier != null ? (Unit)carrier : podRadar.attachedUnit;
        if (ownerUnit != null && ownerUnit.NetworkHQ != null)
            ownerUnit.NetworkHQ.DeregisterRadar(podRadar);

        // Defensive sweep across all HQs in case pod was swapped in Hangar before Attach() bound carrier.
        foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
        {
            if (hq != null) hq.DeregisterRadar(podRadar);
        }

        Aircraft ownerAc = carrier != null ? carrier : ownerUnit as Aircraft;
        if (ownerAc != null && ownerAc.radar == podRadar)
            ownerAc.SetRadar(null);
    }
}

/// <summary>
/// Native Nuclear Option BayDoor adapter for CH-56's modular Cargo Hold RO-RO ramp.
/// Allows UnitCargo.Fire(), ServerCargoDrop(), and RpcSpringOpenBayDoors() to automatically lower
/// PodCargo_RampLower and open PodCargo_RampUpper before CarriedUnit.Deploy() slides containers out.
/// </summary>
internal sealed class Ch56CargoRampBayDoor : BayDoor
{
    private Ch56PodController podController;

    internal bool IsCommandedOpen => openTimer > 0f;

    internal void Bind(Ch56PodController controller) => podController = controller;

    internal void ResetClosed()
    {
        openAmount = 0f;
        openAmountPrev = 0f;
        openTimer = 0f;
        enabled = false;
    }

    public override void Awake()
    {
        openAmount = 0f;
        openAmountPrev = 0f;
        openTimer = 0f;
        enabled = false;
    }

    public override void OpenDoor(float duration)
    {
        openTimer = Mathf.Max(openTimer, duration);
        enabled = true;
    }

    public override bool IsOpen()
    {
        if (podController != null)
            return podController.RampOpenFraction >= 0.85f;
        return openAmount >= 0.85f;
    }

    public override void SetOpenInstant(bool open)
    {
        openAmount = open ? 1f : 0f;
        openAmountPrev = openAmount;
        openTimer = open ? 1f : 0f;
        if (podController != null)
            podController.SnapRampInstant(open);
    }

    public override void FixedUpdate()
    {
        if (openTimer > 0f)
            openTimer = Mathf.Max(0f, openTimer - Time.fixedDeltaTime);
        openAmount = podController != null
            ? podController.RampOpenFraction
            : Mathf.MoveTowards(openAmount, openTimer > 0f ? 1f : 0f, Time.fixedDeltaTime * 0.65f);
        openAmountPrev = openAmount;
        if (openTimer <= 0f && openAmount <= 0.001f)
            enabled = false;
    }
}

/// <summary>
/// Brief aft-ramp collision corridor so tall vanilla containers/vehicles deploying out of BS_CH56Pod_Cargo
/// never snag or take spurious impact damage against CH-56's spine/tail colliders while rolling down the ramp.
/// </summary>
internal sealed class Ch56CargoExitCorridor : MonoBehaviour
{
    private const float DurationSec = 2.6f;
    private const float ClearDistSq = 15f * 15f;

    private Aircraft carrier;
    private Collider[] ours;
    private Collider[] theirs;
    private float expiresAt;

    internal void Bind(Aircraft host)
    {
        if (host == null) { Destroy(this); return; }
        carrier = host;
        ours = GetComponentsInChildren<Collider>(true);
        theirs = AircraftParts.Find<Collider>(host).ToArray();
        expiresAt = Time.time + DurationSec;
        SetIgnored(true);
    }

    private void FixedUpdate()
    {
        if (carrier == null || Time.time >= expiresAt ||
            (transform.position - carrier.transform.position).sqrMagnitude >= ClearDistSq)
        {
            SetIgnored(false);
            Destroy(this);
        }
    }

    private void OnDestroy() => SetIgnored(false);

    private void SetIgnored(bool ignore)
    {
        if (ours == null || theirs == null) return;
        for (int i = 0; i < ours.Length; i++)
        {
            Collider a = ours[i];
            if (a == null) continue;
            for (int j = 0; j < theirs.Length; j++)
            {
                Collider b = theirs[j];
                if (b != null) Physics.IgnoreCollision(a, b, ignore);
            }
        }
    }
}

/// <summary>
/// Bare Skycrane SlingloadHook alignment &amp; active pendulum damping controller:
/// - Places SlingloadHook root at Fuselage_Spine origin and winch strictly clear beneath the spine collider
///   so SlingloadHook.ConnectedState's Physics.Linecast never self-snaps and ConfigurableJoint.anchor
///   coincides 1:1 with the visual hoist cable.
/// - Applies smooth tangential active pendulum damping while lifting heavy containers up to 11.5 t.
/// </summary>
internal sealed class Ch56SlingRigController : MonoBehaviour
{
    private const float DefaultWinchY = -0.40f;
    private const float MinClearanceBelowBellyM = 0.18f;
    private const float MinWinchY = -1.15f;
    private const float MaxWinchY = -0.22f;
    private const float TangentialDampGain = 0.45f;
    private const float AngularDampGain = 0.30f;

    private static readonly RaycastHit[] BellyHits = new RaycastHit[16];

    private Aircraft aircraft;
    private SlingloadHook hook;
    private LineRenderer lineRenderer;
    private Renderer[] hookRenderers;
    private Transform podBayNode;
    private Transform slingHookNode;
    private Vector3 configuredWinchLocalPos;
    private bool bound;
    private bool clearanceVerified;
    private bool hookVisualVisible = true;

    internal SlingloadHook Hook => hook;
    internal Vector3 WinchLocalPos => configuredWinchLocalPos;
    internal bool SafeClearanceVerified => bound && clearanceVerified && hook != null && hook.winch != null;

    internal void Bind(Aircraft owner, Transform podBay, Transform hookNode)
    {
        aircraft = owner;
        podBayNode = podBay;
        slingHookNode = hookNode;
        hook = GetComponentInChildren<SlingloadHook>(true);
        if (hook == null || aircraft == null) return;

        hook.breakForce = Ch56Domain.SlingBreakForceN;
        hook.lineMaxLength = Ch56Domain.SlingMaxLengthM;
        hook.reelingSpeed = 4.0f;
        hook.breakAngle = 125f;

        // Align SlingloadHook root with Fuselage_Spine origin so hook.winch.localPosition equals aircraft-root-local
        // position — making SlingloadHook.CreateJoint's joint.anchor coincide 1:1 with the visual winch point!
        transform.SetPositionAndRotation(aircraft.transform.position, aircraft.transform.rotation);
        transform.localScale = Vector3.one;
        if (hook.transform != transform)
            hook.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);

        Vector3 targetRefLocal = slingHookNode != null
            ? aircraft.transform.InverseTransformPoint(slingHookNode.position)
            : (podBayNode != null ? aircraft.transform.InverseTransformPoint(podBayNode.position) : new Vector3(0f, -0.10f, 0.85f));

        float safeY = ComputeSafeWinchLocalY(targetRefLocal);
        configuredWinchLocalPos = new Vector3(targetRefLocal.x, safeY, targetRefLocal.z);

        if (hook.winch != null)
        {
            hook.winch.SetParent(hook.transform, false);
            hook.winch.localPosition = configuredWinchLocalPos;
            hook.winch.localRotation = Quaternion.identity;
            hook.winch.localScale = Vector3.one;
        }
        // Step winch downward if an oblique spine collider still lies inside SlingloadHook's downward Linecast corridor.
        clearanceVerified = VerifyWinchClearOfSelf();
        for (int step = 0; !clearanceVerified && step < 8 && hook.winch != null; step++)
        {
            configuredWinchLocalPos.y = Mathf.Max(MinWinchY, configuredWinchLocalPos.y - 0.10f);
            hook.winch.localPosition = configuredWinchLocalPos;
            clearanceVerified = VerifyWinchClearOfSelf();
        }
        if (hook.hook != null)
        {
            hook.hook.localPosition = configuredWinchLocalPos;
            hookRenderers = hook.hook.GetComponentsInChildren<Renderer>(true);
        }
        else
        {
            hookRenderers = null;
        }

        lineRenderer = hook.GetComponentInChildren<LineRenderer>(true);
        if (lineRenderer != null)
        {
            lineRenderer.useWorldSpace = true;
            if (lineRenderer.positionCount < 10) lineRenderer.positionCount = 10;
            if (lineRenderer.widthMultiplier < 0.055f) lineRenderer.widthMultiplier = 0.055f;
        }

        bound = true;
        UpdateStowedHookVisual(force: true);
    }

    private void LateUpdate()
    {
        if (!bound || hook == null) return;
        UpdateStowedHookVisual(force: false);
    }

    private void UpdateStowedHookVisual(bool force)
    {
        if (hook == null) return;
        bool deployed = hook.deployState != SlingloadHook.DeployState.Retracted;
        if (hookRenderers != null && (force || hookVisualVisible != deployed))
        {
            hookVisualVisible = deployed;
            for (int i = 0; i < hookRenderers.Length; i++)
            {
                if (hookRenderers[i] != null)
                    hookRenderers[i].enabled = deployed;
            }
        }
        // Keep the top of the deployed cable visually anchored directly into the belly fairlead sheave.
        if (deployed && lineRenderer != null && lineRenderer.enabled &&
            lineRenderer.positionCount >= 2 && slingHookNode != null)
        {
            lineRenderer.SetPosition(0, slingHookNode.position);
        }
    }

    private void Start()
    {
        if (!bound)
        {
            Aircraft owner = AircraftParts.OwnerOf(this) as Aircraft;
            if (owner != null) Bind(owner, transform.parent, null);
        }
    }

    private float ComputeSafeWinchLocalY(Vector3 refLocal)
    {
        float lowestBellyY = refLocal.y;
        // Probe straight upward from beneath the under-spine bay to locate the lowest own-airframe collider face.
        Vector3 probeStart = aircraft.transform.TransformPoint(new Vector3(refLocal.x, -2.20f, refLocal.z));
        Vector3 probeDir = aircraft.transform.up;
        int hits = Physics.RaycastNonAlloc(probeStart, probeDir, BellyHits, 3.0f, ~(int)PhysicsLayers.ExclusionZonesMask);
        for (int i = 0; i < hits; i++)
        {
            Collider col = BellyHits[i].collider;
            if (col == null) continue;
            if (!IsOwnCollider(col)) continue;
            Vector3 hitLocal = aircraft.transform.InverseTransformPoint(BellyHits[i].point);
            if (hitLocal.y < lowestBellyY) lowestBellyY = hitLocal.y;
        }

        // Also check spine collider world bounds directly under refLocal in case convex mesh extends slightly lower.
        Collider[] rootCols = AircraftParts.Find<Collider>(aircraft).ToArray();
        for (int i = 0; i < rootCols.Length; i++)
        {
            Collider col = rootCols[i];
            if (col == null || !col.enabled || col.isTrigger) continue;
            Vector3 closest = col.ClosestPoint(probeStart);
            Vector3 closestLocal = aircraft.transform.InverseTransformPoint(closest);
            if (Mathf.Abs(closestLocal.x - refLocal.x) <= 0.45f &&
                Mathf.Abs(closestLocal.z - refLocal.z) <= 0.65f &&
                closestLocal.y < lowestBellyY && closestLocal.y > -1.0f)
            {
                lowestBellyY = closestLocal.y;
            }
        }

        float desired = Mathf.Min(DefaultWinchY, lowestBellyY - MinClearanceBelowBellyM);
        return Mathf.Clamp(desired, MinWinchY, MaxWinchY);
    }

    private static readonly Collider[] OverlapScratch = new Collider[16];

    private bool VerifyWinchClearOfSelf()
    {
        if (hook == null || hook.winch == null || aircraft == null) return false;
        Vector3 start = hook.winch.position;
        int mask = ~(int)PhysicsLayers.ExclusionZonesMask;
        // Guard against winch starting inside a convex spine collider (Physics.Raycast ignores inside backfaces!).
        int overlaps = Physics.OverlapSphereNonAlloc(start, 0.14f, OverlapScratch, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < overlaps; i++)
        {
            if (OverlapScratch[i] != null && IsOwnCollider(OverlapScratch[i]))
                return false;
        }
        int hits = Physics.RaycastNonAlloc(start, -aircraft.transform.up, BellyHits, 2.5f, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; i++)
        {
            if (BellyHits[i].collider != null && IsOwnCollider(BellyHits[i].collider))
                return false;
        }
        return true;
    }

    private bool IsOwnCollider(Collider col)
    {
        if (col == null || aircraft == null) return false;
        if (col.transform.IsChildOf(aircraft.transform)) return true;
        UnitPart up = col.GetComponentInParent<UnitPart>();
        return up != null && up.parentUnit == aircraft;
    }

    private void FixedUpdate()
    {
        if (!bound || aircraft == null || aircraft.disabled || !aircraft.LocalSim || hook == null) return;
        if (hook.deployState != SlingloadHook.DeployState.Connected || hook.winch == null) return;

        Unit slung = hook.GetSuspendedUnit();
        if (slung == null || slung.disabled || slung.rb == null || slung.rb.isKinematic || aircraft.rb == null) return;

        // Active tangential pendulum damping (matches CH-56 dual 6 t active-damped hoists):
        // damps swing perpendicular to the hoist cable without fighting vertical lift or release.
        Vector3 cable = slung.transform.position - hook.winch.position;
        float cableMagSq = cable.sqrMagnitude;
        if (cableMagSq < 0.25f) return;
        Vector3 cableDir = cable / Mathf.Sqrt(cableMagSq);

        Vector3 relVel = slung.rb.linearVelocity - aircraft.rb.linearVelocity;
        Vector3 radialVel = Vector3.Dot(relVel, cableDir) * cableDir;
        Vector3 tangentVel = relVel - radialVel;

        float mass = Mathf.Clamp(slung.rb.mass, 50f, Ch56Domain.MaxPayloadKg);
        float maxDampForce = mass * 9.81f * 0.35f;
        Vector3 dampForce = Vector3.ClampMagnitude(-tangentVel * (mass * TangentialDampGain), maxDampForce);
        if (dampForce.sqrMagnitude > 1f)
        {
            slung.rb.AddForce(dampForce, ForceMode.Force);
            aircraft.rb.AddForceAtPosition(-dampForce * 0.5f, hook.winch.position, ForceMode.Force);
        }

        // Gentle angular stabilization prevents wild container spinning during cruise turns.
        Vector3 angDamp = Vector3.ClampMagnitude(-slung.rb.angularVelocity * (mass * AngularDampGain), mass * 4.5f);
        if (angDamp.sqrMagnitude > 0.1f)
            slung.rb.AddTorque(angDamp, ForceMode.Force);
    }
}
