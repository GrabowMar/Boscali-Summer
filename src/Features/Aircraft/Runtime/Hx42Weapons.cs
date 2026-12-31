using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using NuclearOption.SavedMission;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the HX-42's EM-42 Tempest coilgun as a weapon mount, and copies stock missiles and bombs into bay versions that
/// add no drag or radar signature.
/// </summary>
internal static class Hx42GunStore
{
    private static GameObject gunPrefabHolder;
    private static GameObject gunMountPrefab;
    private static WeaponInfo gunInfo;
    private static WeaponMount gunMount;
    private static WeaponMount sourceGunPrefabMount;
    private static readonly Dictionary<string, WeaponMount> internalMounts = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);

    internal static WeaponInfo GunInfo => gunInfo;
    internal static WeaponMount GunMount => gunMount;
    internal static WeaponMount SourceGunPrefabMount => sourceGunPrefabMount;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        if (gunMount != null) encyclopedia.weaponMounts.Remove(gunMount);
        foreach (WeaponMount m in internalMounts.Values)
            if (m != null) encyclopedia.weaponMounts.Remove(m);
        encyclopedia.weaponMounts.RemoveAll(m =>
            m != null && (m.jsonKey == Hx42Domain.GunMountJsonKey ||
                          (m.jsonKey != null && m.jsonKey.StartsWith("hx42_bay_", StringComparison.Ordinal))));
    }

    internal static WeaponMount GetOrCreateInternalMount(List<WeaponMount> mounts, string donorKey)
    {
        if (string.IsNullOrEmpty(donorKey)) return null;
        if (internalMounts.TryGetValue(donorKey, out WeaponMount cached) && cached != null)
            return cached;

        WeaponMount donor = FindMount(mounts, donorKey);
        if (donor == null) return null;

        string key = "hx42_bay_" + donorKey;
        WeaponMount clone = Object.Instantiate(donor);
        clone.name = key;
        clone.jsonKey = key;
        clone.emptyDrag = 0f;
        clone.drag = 0f;
        clone.emptyRCS = 0f;
        clone.RCS = 0f;
        clone.missileBay = true;
        clone.dontAutomaticallyAddToEncyclopedia = true;
        internalMounts[donorKey] = clone;
        return clone;
    }

    internal static void EnsureBuilt(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || encyclopedia.weaponMounts == null) return;
        if (gunMount != null) return;

        List<WeaponMount> mounts = encyclopedia.weaponMounts;
        WeaponMount baseGun = FindMount(mounts, "gun_27mm_internal");
        if (baseGun == null) baseGun = FindMount(mounts, "gun_20mm_internal_500");
        if (baseGun == null) baseGun = FindMount(mounts, "gun_30mm_rotary_pod");

        sourceGunPrefabMount = FindMount(mounts, "gun_27mm_internal");
        if (sourceGunPrefabMount == null || sourceGunPrefabMount.prefab == null ||
            sourceGunPrefabMount.prefab.GetComponentInChildren<Gun>(true) == null)
        {
            sourceGunPrefabMount = FindMount(mounts, "gun_30mm_rotary_pod");
        }
        if (sourceGunPrefabMount == null) sourceGunPrefabMount = baseGun;
        if (baseGun == null) return;

        if (gunPrefabHolder == null)
        {
            gunPrefabHolder = new GameObject("Hx42GunPrefabHolder");
            gunPrefabHolder.transform.SetParent(AirframePrefabBank.Root, false);
        }

        WeaponMount ref30 = FindMount(mounts, "gun_30mm_rotary_pod");
        WeaponInfo srcInfo = ref30 != null && ref30.info != null ? ref30.info : baseGun.info;
        gunInfo = srcInfo != null ? Object.Instantiate(srcInfo) : null;
        if (gunInfo != null)
        {
            gunInfo.name = "Info_" + Hx42Domain.GunMountJsonKey;
            gunInfo.weaponName = "EM-42 «Tempest» 35mm Coilgun";
            gunInfo.shortName = "EM-42 35MM";
            gunInfo.description =
                "Twin conformal 35mm electromagnetic linear-induction coilguns firing 1,950 m/s mid-course ProNav steerable darts " +
                "with programmable 22 m CPA tungsten-shrapnel airburst flak and kinetic APFSDS-EM penetrator modes (360 twin salvos).";
            gunInfo.muzzleVelocity = Hx42Domain.CoilgunMuzzleVelocityMps;
            gunInfo.maxSpeed = Hx42Domain.CoilgunMuzzleVelocityMps;
            gunInfo.pierceDamage = Hx42Domain.CoilgunPierceDamage;
            gunInfo.blastDamage = Hx42Domain.CoilgunFlakBlastDamage;
            gunInfo.dragCoef = Hx42Domain.CoilgunDragCoef;
            gunInfo.gravMult = Hx42Domain.CoilgunGravMult;
            gunInfo.massPerRound = Hx42Domain.CoilgunMassPerRoundKg;
            gunInfo.armorTierEffectiveness = 2.8f;
            gunInfo.pK = 0.68f;
            gunInfo.fireInterval = 0f;
            gunInfo.useWeaponDoors = false;
            gunInfo.boresight = true;
            gunInfo.gun = true;
            gunInfo.energy = false;
            gunInfo.missile = false;
        }

        gunMountPrefab = new GameObject(Hx42Domain.GunMountJsonKey + "_Prefab");
        gunMountPrefab.transform.SetParent(gunPrefabHolder.transform, false);

        gunMount = Object.Instantiate(baseGun);
        gunMount.name = Hx42Domain.GunMountJsonKey;
        gunMount.jsonKey = Hx42Domain.GunMountJsonKey;
        gunMount.mountName = "EM-42 «Tempest» 35mm Guided Coilgun";
        if (gunInfo != null) gunMount.info = gunInfo;
        gunMount.prefab = gunMountPrefab;
        gunMount.ammo = Hx42Domain.CannonAmmoRounds;
        gunMount.GunAmmo = true;
        gunMount.emptyMass = 0f;
        gunMount.mass = Hx42Domain.CannonAmmoRounds * Hx42Domain.CoilgunMassPerRoundKg;
        gunMount.emptyDrag = 0f;
        gunMount.drag = 0f;
        gunMount.emptyRCS = 0f;
        gunMount.RCS = 0f;
        gunMount.Initialize();
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        RegisterMount(encyclopedia, gunMount);
        foreach (WeaponMount m in internalMounts.Values)
            RegisterMount(encyclopedia, m);
    }

    private static void RegisterMount(Encyclopedia encyclopedia, WeaponMount mount)
    {
        if (encyclopedia == null || mount == null) return;
        if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
        if (!encyclopedia.IndexLookup.Contains(mount))
        {
            ((INetworkDefinition)mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(mount);
        }
        if (!string.IsNullOrEmpty(mount.jsonKey))
            Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        AirframePrefabBank.DropNetworkIndex(encyclopedia, gunMount);
        if (gunMount != null) Encyclopedia.WeaponLookup.Remove(Hx42Domain.GunMountJsonKey);
        foreach (WeaponMount m in internalMounts.Values)
        {
            if (m == null) continue;
            AirframePrefabBank.DropNetworkIndex(encyclopedia, m);
            if (!string.IsNullOrEmpty(m.jsonKey)) Encyclopedia.WeaponLookup.Remove(m.jsonKey);
            Object.Destroy(m);
        }
        internalMounts.Clear();
        if (gunInfo != null) { Object.Destroy(gunInfo); gunInfo = null; }
        if (gunMount != null) { Object.Destroy(gunMount); gunMount = null; }
        if (gunPrefabHolder != null) { Object.Destroy(gunPrefabHolder); gunPrefabHolder = null; }
        gunMountPrefab = null;
        sourceGunPrefabMount = null;
    }

    internal static WeaponMount FindMount(List<WeaponMount> mounts, string key)
    {
        if (mounts == null || string.IsNullOrEmpty(key)) return null;
        for (int i = 0; i < mounts.Count; i++)
        {
            WeaponMount m = mounts[i];
            if (m != null && (m.jsonKey == key || m.name == key)) return m;
        }
        return null;
    }
}

/// <summary>
/// Moves the HX-42's weapon bay doors and missile trapezes in flight, shows only loaded wing pylons, shuts the bays when
/// too fast, and hides stores behind closed doors.
/// </summary>
internal sealed class Hx42WeaponState : MonoBehaviour
{
    private const float TrapezeExtendOutM = 0.28f;
    private const float TrapezeExtendDownM = 0.14f;
    private const float TrapezeRate = 4.5f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private BayDoor[] mainBayDoors;
    [SerializeField] private BayDoor sideBayDoorL;
    [SerializeField] private BayDoor sideBayDoorR;
    [SerializeField] private Transform trapezeL;
    [SerializeField] private Transform trapezeR;
    [SerializeField] private Transform[] mainBayAnchors;
    [SerializeField] private Transform[] sideBayAnchorsL;
    [SerializeField] private Transform[] sideBayAnchorsR;
    [SerializeField] private GameObject[] externalPylonObjects;
    [SerializeField] private int[] externalSetIndices;

    private Hx42Propulsion propulsion;
    private UnitPart trapezePartL;
    private UnitPart trapezePartR;
    private Vector3 trapezeRestL;
    private Vector3 trapezeRestR;
    private float trapezeAmountL;
    private float trapezeAmountR;
    private bool mainStoresHidden;
    private bool sideStoresHiddenL;
    private bool sideStoresHiddenR;
    private bool externalPylonsLoaded;
    private bool manualBaysOpen;
    private float nextStoreScanTime;
    private bool subscribedStationFired;

    // Track every Renderer concealed by closed internal bays so launched/unparented ordnance is restored immediately.
    private readonly HashSet<Renderer> hiddenStoreRenderers = new HashSet<Renderer>();
    private readonly List<Renderer> scratchReleaseList = new List<Renderer>(32);
    private readonly List<Renderer> scratchScanBuffer = new List<Renderer>(16);

    public bool AnyBayOpen { get; private set; }
    public bool MainBayOpen { get; private set; }
    public bool SideBayOpenL { get; private set; }
    public bool SideBayOpenR { get; private set; }
    public bool ExternalPylonsLoaded => externalPylonsLoaded;

    internal void Bind(
        Aircraft owner,
        BayDoor[] mainDoors,
        BayDoor leftSideDoor,
        BayDoor rightSideDoor,
        Transform leftTrapeze,
        Transform rightTrapeze,
        Transform[] mainAnchors,
        Transform[] leftSideAnchors,
        Transform[] rightSideAnchors,
        GameObject[] extPylons,
        int[] extSetIdx)
    {
        aircraft = owner;
        mainBayDoors = mainDoors;
        sideBayDoorL = leftSideDoor;
        sideBayDoorR = rightSideDoor;
        trapezeL = leftTrapeze;
        trapezeR = rightTrapeze;
        mainBayAnchors = mainAnchors;
        sideBayAnchorsL = leftSideAnchors;
        sideBayAnchorsR = rightSideAnchors;
        externalPylonObjects = extPylons;
        externalSetIndices = extSetIdx;
    }

    public void SetManualBaysOpen(bool open)
    {
        if (open && propulsion != null && propulsion.Mach > Hx42Domain.BayMaxOpenMach)
            open = false;
        manualBaysOpen = open;
        ApplyDoorCommand(mainBayDoors, open);
        if (sideBayDoorL != null) ApplySingleDoor(sideBayDoorL, open);
        if (sideBayDoorR != null) ApplySingleDoor(sideBayDoorR, open);
        UpdateBayOpenFlags();
        SyncConcealment(force: true);
    }

    internal void OnWeaponsSpawned()
    {
        SubscribeWeaponManager();
        RefreshExternalPylons();
        UpdateBayOpenFlags();
        SyncConcealment(force: true);
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        propulsion = GetComponent<Hx42Propulsion>();
        if (trapezeL != null)
        {
            trapezeRestL = trapezeL.localPosition;
            trapezePartL = trapezeL.GetComponentInParent<UnitPart>(true);
        }
        if (trapezeR != null)
        {
            trapezeRestR = trapezeR.localPosition;
            trapezePartR = trapezeR.GetComponentInParent<UnitPart>(true);
        }
    }

    private void OnEnable()
    {
        SubscribeWeaponManager();
    }

    private void Start()
    {
        SubscribeWeaponManager();
        RefreshExternalPylons();
        UpdateBayOpenFlags();
        SyncConcealment(force: true);
    }

    private void OnDisable()
    {
        UnsubscribeWeaponManager();
        RestoreAllHiddenRenderers();
    }

    private void OnDestroy()
    {
        UnsubscribeWeaponManager();
        RestoreAllHiddenRenderers();
    }

    private void SubscribeWeaponManager()
    {
        if (subscribedStationFired || aircraft == null || aircraft.weaponManager == null) return;
        aircraft.weaponManager.OnStationFired += HandleStationFired;
        subscribedStationFired = true;
    }

    private void UnsubscribeWeaponManager()
    {
        if (!subscribedStationFired) return;
        if (aircraft != null && aircraft.weaponManager != null)
            aircraft.weaponManager.OnStationFired -= HandleStationFired;
        subscribedStationFired = false;
    }

    private void HandleStationFired()
    {
        UpdateBayOpenFlags();
        SyncConcealment(force: true);
        ReleaseLaunchedOrOpenStoreRenderers();
    }

    private void Update()
    {
        if (aircraft == null) return;
        if (propulsion == null) propulsion = GetComponent<Hx42Propulsion>();
        if (!subscribedStationFired) SubscribeWeaponManager();

        bool overspeed = propulsion != null && propulsion.Mach > Hx42Domain.BayMaxOpenMach;
        if (overspeed)
        {
            manualBaysOpen = false;
            if (AnyBayOpen)
            {
                ApplyDoorCommand(mainBayDoors, false);
                if (sideBayDoorL != null) ApplySingleDoor(sideBayDoorL, false);
                if (sideBayDoorR != null) ApplySingleDoor(sideBayDoorR, false);
            }
        }
        else if (manualBaysOpen)
        {
            ApplyDoorCommand(mainBayDoors, true);
            if (sideBayDoorL != null) ApplySingleDoor(sideBayDoorL, true);
            if (sideBayDoorR != null) ApplySingleDoor(sideBayDoorR, true);
        }

        UpdateBayOpenFlags();

        float sideOpenL = DoorFraction(sideBayDoorL);
        float sideOpenR = DoorFraction(sideBayDoorR);

        // Smoothly extend lateral IR launch trapezes into the slipstream as side doors open.
        float targetTrapL = sideOpenL > 0.12f ? Mathf.Clamp01((sideOpenL - 0.12f) / 0.65f) : 0f;
        float targetTrapR = sideOpenR > 0.12f ? Mathf.Clamp01((sideOpenR - 0.12f) / 0.65f) : 0f;
        trapezeAmountL = Mathf.MoveTowards(trapezeAmountL, targetTrapL, TrapezeRate * Time.deltaTime);
        trapezeAmountR = Mathf.MoveTowards(trapezeAmountR, targetTrapR, TrapezeRate * Time.deltaTime);

        if (trapezeL != null && (trapezePartL == null || !trapezePartL.IsDetached()))
            trapezeL.localPosition = trapezeRestL + new Vector3(-TrapezeExtendOutM * trapezeAmountL, -TrapezeExtendDownM * trapezeAmountL, 0f);
        if (trapezeR != null && (trapezePartR == null || !trapezePartR.IsDetached()))
            trapezeR.localPosition = trapezeRestR + new Vector3(TrapezeExtendOutM * trapezeAmountR, -TrapezeExtendDownM * trapezeAmountR, 0f);

        SyncConcealment(force: false);
        ReleaseLaunchedOrOpenStoreRenderers();

        if (Time.unscaledTime >= nextStoreScanTime)
        {
            nextStoreScanTime = Time.unscaledTime + 0.25f;
            RefreshExternalPylons();
            SyncConcealment(force: true);
        }
    }

    private void LateUpdate()
    {
        if (aircraft == null) return;
        UpdateBayOpenFlags();
        SyncConcealment(force: false);
        ReleaseLaunchedOrOpenStoreRenderers();
    }

    private void UpdateBayOpenFlags()
    {
        MainBayOpen = AnyDoorOpenOrCommanded(mainBayDoors);
        SideBayOpenL = SingleDoorOpenOrCommanded(sideBayDoorL);
        SideBayOpenR = SingleDoorOpenOrCommanded(sideBayDoorR);
        AnyBayOpen = MainBayOpen || SideBayOpenL || SideBayOpenR;
    }

    private void SyncConcealment(bool force)
    {
        bool hideMain = !MainBayOpen;
        if (force || hideMain != mainStoresHidden)
        {
            mainStoresHidden = hideMain;
            SetAnchorsHidden(mainBayAnchors, hideMain);
        }

        bool hideSideL = !SideBayOpenL;
        if (force || hideSideL != sideStoresHiddenL)
        {
            sideStoresHiddenL = hideSideL;
            SetAnchorsHidden(sideBayAnchorsL, hideSideL);
        }

        bool hideSideR = !SideBayOpenR;
        if (force || hideSideR != sideStoresHiddenR)
        {
            sideStoresHiddenR = hideSideR;
            SetAnchorsHidden(sideBayAnchorsR, hideSideR);
        }
    }

    private void SetAnchorsHidden(Transform[] anchors, bool hidden)
    {
        if (anchors == null) return;
        for (int i = 0; i < anchors.Length; i++)
        {
            Transform anchor = anchors[i];
            if (anchor == null) continue;
            scratchScanBuffer.Clear();
            anchor.GetComponentsInChildren(true, scratchScanBuffer);
            for (int r = 0; r < scratchScanBuffer.Count; r++)
            {
                Renderer ren = scratchScanBuffer[r];
                if (ren == null) continue;
                if (hidden && !IsFiredStoreRenderer(ren))
                {
                    ren.forceRenderingOff = true;
                    hiddenStoreRenderers.Add(ren);
                }
                else
                {
                    ren.forceRenderingOff = false;
                    hiddenStoreRenderers.Remove(ren);
                }
            }
            scratchScanBuffer.Clear();
        }
    }

    private void ReleaseLaunchedOrOpenStoreRenderers()
    {
        if (hiddenStoreRenderers.Count == 0) return;
        scratchReleaseList.Clear();
        foreach (Renderer ren in hiddenStoreRenderers)
        {
            if (ren == null || IsFiredStoreRenderer(ren) || !IsDescendantOfClosedBayAnchor(ren.transform))
                scratchReleaseList.Add(ren);
        }
        for (int i = 0; i < scratchReleaseList.Count; i++)
        {
            Renderer ren = scratchReleaseList[i];
            if (ren != null) ren.forceRenderingOff = false;
            hiddenStoreRenderers.Remove(ren);
        }
        scratchReleaseList.Clear();
    }

    private void RestoreAllHiddenRenderers()
    {
        if (hiddenStoreRenderers.Count == 0) return;
        foreach (Renderer ren in hiddenStoreRenderers)
        {
            if (ren != null) ren.forceRenderingOff = false;
        }
        hiddenStoreRenderers.Clear();
    }

    private static bool IsFiredStoreRenderer(Renderer ren)
    {
        if (ren == null) return false;
        MountedMissile mm = ren.GetComponentInParent<MountedMissile>(true);
        if (mm != null && mm.fired) return true;
        Missile liveMissile = ren.GetComponentInParent<Missile>(true);
        return liveMissile != null;
    }

    private bool IsDescendantOfClosedBayAnchor(Transform tf)
    {
        Transform cur = tf;
        while (cur != null)
        {
            if (!MainBayOpen && ContainsAnchor(mainBayAnchors, cur)) return true;
            if (!SideBayOpenL && ContainsAnchor(sideBayAnchorsL, cur)) return true;
            if (!SideBayOpenR && ContainsAnchor(sideBayAnchorsR, cur)) return true;
            cur = cur.parent;
        }
        return false;
    }

    private static bool ContainsAnchor(Transform[] anchors, Transform candidate)
    {
        if (anchors == null || candidate == null) return false;
        for (int i = 0; i < anchors.Length; i++)
            if (anchors[i] == candidate) return true;
        return false;
    }

    internal void RefreshExternalPylons()
    {
        bool anyLoaded = false;
        if (externalPylonObjects == null || externalSetIndices == null ||
            aircraft == null || aircraft.weaponManager == null || aircraft.weaponManager.hardpointSets == null)
        {
            externalPylonsLoaded = false;
            return;
        }

        HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
        Loadout loadout = aircraft.Networkloadout;
        List<Loadout.Mount> mounts = loadout != null ? loadout.mounts : null;

        for (int i = 0; i < externalPylonObjects.Length && i < externalSetIndices.Length; i++)
        {
            int setIdx = externalSetIndices[i];
            bool fitted = false;
            if (mounts != null && setIdx >= 0 && setIdx < mounts.Count)
            {
                Loadout.Mount m = mounts[setIdx];
                fitted = m.WeaponMount != null;
            }
            else if (setIdx >= 0 && setIdx < sets.Length && sets[setIdx] != null && sets[setIdx].hardpoints != null)
            {
                for (int h = 0; h < sets[setIdx].hardpoints.Count; h++)
                {
                    Hardpoint hp = sets[setIdx].hardpoints[h];
                    if (hp != null && hp.transform != null && hp.transform.childCount > 0)
                    {
                        fitted = true;
                        break;
                    }
                }
            }

            anyLoaded |= fitted;
            GameObject pylonGo = externalPylonObjects[i];
            if (pylonGo != null)
            {
                if (pylonGo.activeSelf != fitted) pylonGo.SetActive(fitted);
                if (pylonGo.TryGetComponent(out Renderer ren) && ren != null)
                {
                    ren.enabled = fitted;
                    ren.forceRenderingOff = !fitted;
                }
            }
        }

        externalPylonsLoaded = anyLoaded;
    }

    private static void ApplyDoorCommand(BayDoor[] doors, bool open)
    {
        if (doors == null) return;
        for (int i = 0; i < doors.Length; i++)
            if (doors[i] != null) ApplySingleDoor(doors[i], open);
    }

    private static void ApplySingleDoor(BayDoor door, bool open)
    {
        if (door == null) return;
        if (open)
        {
            door.OpenDoor(2.5f);
        }
        else
        {
            door.openTimer = 0f;
            door.enabled = true;
        }
    }

    private static bool AnyDoorOpenOrCommanded(BayDoor[] doors)
    {
        if (doors == null) return false;
        for (int i = 0; i < doors.Length; i++)
            if (SingleDoorOpenOrCommanded(doors[i])) return true;
        return false;
    }

    private static bool SingleDoorOpenOrCommanded(BayDoor door) =>
        door != null && (door.openTimer > 0.001f || DoorFraction(door) > 0.03f);

    private static float DoorFraction(BayDoor door)
    {
        if (door == null) return 0f;
        float angle = Quaternion.Angle(Quaternion.identity, door.transform.localRotation);
        float maxAngle = Mathf.Max(15f, Mathf.Abs(door.hingeAngle));
        return Mathf.Clamp01(Mathf.Max(door.openAmount, angle / maxAngle));
    }
}

/// <summary>
/// Runtime controller for HX-42's twin conformal 35mm EM-42 «Tempest» steerable airburst electromagnetic coilguns:
///  - Smooth ±68° outward/upward serrated stealth cheek shutter articulation (stowed flush at cruise).
///  - Target lock / ±14° boresight auto-acquisition &amp; automated FireSalvo driver.
///  - Crisp electric-blue electromagnetic muzzle arc flash with zero propellant smoke &amp; full OnDestroy cleanup.
/// </summary>
internal sealed class Hx42CoilgunController : MonoBehaviour
{
    private const float ShutterOpenRate = 8.2f;
    private const float ShutterCloseRate = 4.6f;
    private const float PostFireHoldSec = 1.15f;
    private const float TargetScanIntervalSec = 0.07f;
    private const float MuzzleArcDurationSec = 0.052f;
    private const float MuzzleRingDurationSec = 0.12f;

    [SerializeField] private Aircraft aircraft;
    [SerializeField] private Gun gun;
    [SerializeField] private Transform doorL;
    [SerializeField] private Transform doorR;
    [SerializeField] private Transform muzzleL;
    [SerializeField] private Transform muzzleR;

    private UnitPart cockpitPart;
    private WeaponStation gunStation;
    private Quaternion doorRestL = Quaternion.identity;
    private Quaternion doorRestR = Quaternion.identity;
    private Vector3 doorAxisL = Vector3.forward;
    private Vector3 doorAxisR = Vector3.forward;
    private float doorSignL = 1f;
    private float doorSignR = -1f;
    private bool doorsCalibrated;

    private int shutterOverrideMode = -1; // -1 = auto, 0 = force stowed, 1 = force open
    private float shutterOpen01;
    private float holdOpenTimer;
    private float salvoTimer;
    private Unit salvoTarget;
    private Unit cachedTarget;
    private float nextTargetScan;
    private Hx42CoilgunGuidanceMode lastSteeredMode = Hx42CoilgunGuidanceMode.Ballistic;
    private float lastSteerTime = -10f;

    private GameObject arcObjL;
    private GameObject arcObjR;
    private Renderer arcRenL;
    private Renderer arcRenR;
    private Light arcLightL;
    private Light arcLightR;
    private float arcTimerL;
    private float arcTimerR;
    private Mesh ownedArcMesh;
    private Material ownedArcMaterial;
    private MaterialPropertyBlock arcBlock;
    private GameObject ringObjL;
    private GameObject ringObjR;
    private Renderer ringRenL;
    private Renderer ringRenR;
    private float ringTimerL;
    private float ringTimerR;
    private Mesh ownedRingMesh;
    private Material ownedRingMaterial;

    public int ShotsFired { get; private set; }
    public int SteeredTicks { get; private set; }
    public int FlakBursts { get; private set; }
    public float ShutterOpen01 => shutterOpen01;
    public string ActiveModeLabel { get; private set; } = "STOWED";

    // Reflection aliases matching SimHooks Status / CoilgunAudit keys.
    public int CoilgunShots => ShotsFired;
    public int CoilgunSteeredTicks => SteeredTicks;
    public int CoilgunFlakBursts => FlakBursts;
    public float CoilgunShutterOpen01 => shutterOpen01;
    public string CoilgunMode => ActiveModeLabel;

    internal Aircraft Owner => aircraft;
    internal Unit CurrentGuidanceTarget => cachedTarget;
    internal Vector3 OwnerVelocity => aircraft != null && aircraft.rb != null ? aircraft.rb.linearVelocity : Vector3.zero;

    internal void Bind(Aircraft owner, Gun internalGun, Transform leftDoor, Transform rightDoor, Transform leftMuzzle, Transform rightMuzzle)
    {
        aircraft = owner;
        gun = internalGun;
        doorL = leftDoor;
        doorR = rightDoor;
        muzzleL = leftMuzzle;
        muzzleR = rightMuzzle;
    }

    public void SetShutterOverride(int mode)
    {
        shutterOverrideMode = mode < 0 ? -1 : (mode > 0 ? 1 : 0);
    }

    public void FireSalvo(float durationSec)
    {
        FireSalvo(null, durationSec);
    }

    public void FireSalvo(Unit target, float durationSec = 1.4f)
    {
        if (aircraft == null || aircraft.disabled) return;
        salvoTarget = target;
        salvoTimer = Mathf.Clamp(durationSec, 0.05f, 15f);
        holdOpenTimer = Mathf.Max(holdOpenTimer, salvoTimer + PostFireHoldSec);
        shutterOpen01 = Mathf.Max(shutterOpen01, 0.72f);
        ApplyShutterTransforms();

        EnsureGunStation();
        if (target != null && !target.disabled)
        {
            cachedTarget = target;
            if (aircraft.weaponManager != null && !aircraft.weaponManager.CheckIsTarget(target))
                aircraft.weaponManager.AddTargetList(target);
            if (gun != null) gun.SetTarget(target);
        }
        if (gunStation != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation != gunStation)
            aircraft.weaponManager.SetActiveStation(gunStation.Number);

        DriveSalvoTrigger();
    }

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (doorL != null)
        {
            doorRestL = doorL.localRotation;
            cockpitPart = doorL.GetComponentInParent<UnitPart>(true);
        }
        if (doorR != null)
        {
            doorRestR = doorR.localRotation;
            if (cockpitPart == null) cockpitPart = doorR.GetComponentInParent<UnitPart>(true);
        }
        if (cockpitPart == null && muzzleL != null)
            cockpitPart = muzzleL.GetComponentInParent<UnitPart>(true);
        arcBlock = new MaterialPropertyBlock();
    }

    private void OnEnable()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
        if (aircraft != null) Hx42CoilgunGuidance.RegisterController(aircraft, this);
    }

    private void Start()
    {
        CalibrateDoorsIfNeeded();
        EnsureGunStation();
        if (!Application.isBatchMode && !GameManager.IsHeadless)
            BuildMuzzleArcVisuals();
    }

    private void OnDisable()
    {
        if (!ReferenceEquals(aircraft, null))
            Hx42CoilgunGuidance.UnregisterController(aircraft, this);
        SetArcVisible(arcRenL, arcLightL, false, 0f);
        SetArcVisible(arcRenR, arcLightR, false, 0f);
        if (ringRenL != null) ringRenL.enabled = false;
        if (ringRenR != null) ringRenR.enabled = false;
    }

    private void OnDestroy()
    {
        if (!ReferenceEquals(aircraft, null))
            Hx42CoilgunGuidance.UnregisterController(aircraft, this);
        if (arcObjL != null) { Destroy(arcObjL); arcObjL = null; }
        if (arcObjR != null) { Destroy(arcObjR); arcObjR = null; }
        if (ownedArcMesh != null) { Destroy(ownedArcMesh); ownedArcMesh = null; }
        if (ownedArcMaterial != null) { Destroy(ownedArcMaterial); ownedArcMaterial = null; }
        if (ringObjL != null) { Destroy(ringObjL); ringObjL = null; }
        if (ringObjR != null) { Destroy(ringObjR); ringObjR = null; }
        if (ownedRingMesh != null) { Destroy(ownedRingMesh); ownedRingMesh = null; }
        if (ownedRingMaterial != null) { Destroy(ownedRingMaterial); ownedRingMaterial = null; }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        UpdateMuzzleArcs(dt);   // first: a flash lit as the airframe is lost still has to go out
        if (aircraft == null || aircraft.disabled) return;
        CalibrateDoorsIfNeeded();
        EnsureGunStation();

        if (Time.time >= nextTargetScan)
        {
            nextTargetScan = Time.time + TargetScanIntervalSec;
            cachedTarget = AcquireGuidanceTarget();
        }
        else if (cachedTarget != null && cachedTarget.disabled)
        {
            cachedTarget = null;
        }

        if (salvoTimer > 0f)
        {
            salvoTimer = Mathf.Max(0f, salvoTimer - dt);
            DriveSalvoTrigger();
        }

        if (gun != null && gun.enabled && Time.timeSinceLevelLoad - gun.lastFired < 0.22f)
            holdOpenTimer = Mathf.Max(holdOpenTimer, PostFireHoldSec);
        else if (holdOpenTimer > 0f)
            holdOpenTimer = Mathf.Max(0f, holdOpenTimer - dt);

        bool gunSelected = gunStation != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation == gunStation;
        bool combatReadyOpen = !aircraft.IsLanded() && aircraft.Ignition && gunSelected && cachedTarget != null;
        bool wantOpen = shutterOverrideMode > 0 ||
                        (shutterOverrideMode < 0 && (salvoTimer > 0f || holdOpenTimer > 0f || combatReadyOpen));

        float rate = wantOpen ? ShutterOpenRate : ShutterCloseRate;
        shutterOpen01 = Mathf.MoveTowards(shutterOpen01, wantOpen ? 1f : 0f, rate * dt);
        ApplyShutterTransforms();
        UpdateModeLabel(wantOpen);
    }

    private void FixedUpdate()
    {
        if (aircraft == null || aircraft.disabled || salvoTimer <= 0f) return;
        DriveSalvoTrigger();
    }

    private void DriveSalvoTrigger()
    {
        EnsureGunStation();
        Unit tgt = salvoTarget != null && !salvoTarget.disabled ? salvoTarget : cachedTarget;
        if (gun != null)
        {
            gun.Safety = false;
            gun.SetTarget(tgt);
        }
        if (gunStation != null)
        {
            Vector3 vel = OwnerVelocity;
            GlobalPosition aim = tgt != null ? tgt.GlobalPosition() : (aircraft.GlobalPosition() + aircraft.transform.forward * 1200f);
            if (gun != null && gun.IsAttached())
                gun.Fire(aircraft, tgt, vel, gunStation, aim);
            else
                gunStation.Fire(aircraft, tgt);
        }
        else if (gun != null)
        {
            gun.Fire(aircraft, tgt, OwnerVelocity, gun.weaponStation, default);
        }
    }

    internal Unit ResolveTargetForShot(Transform muzzle, Unit incomingTarget)
    {
        if (salvoTarget != null && !salvoTarget.disabled) return salvoTarget;
        if (incomingTarget != null && !incomingTarget.disabled) return incomingTarget;
        if (cachedTarget == null || cachedTarget.disabled)
            cachedTarget = AcquireGuidanceTarget();
        return cachedTarget;
    }

    internal void NotifyShotFired(Transform muzzle)
    {
        ShotsFired++;
        holdOpenTimer = Mathf.Max(holdOpenTimer, PostFireHoldSec);
        bool right = muzzle != null && muzzle == muzzleR;
        bool left = muzzle != null && muzzle == muzzleL;
        if (!left) { arcTimerR = MuzzleArcDurationSec; ringTimerR = MuzzleRingDurationSec; }
        if (!right) { arcTimerL = MuzzleArcDurationSec; ringTimerL = MuzzleRingDurationSec; }
    }

    internal void RecordSteeredTick(Hx42CoilgunGuidanceMode mode)
    {
        SteeredTicks++;
        lastSteeredMode = mode;
        lastSteerTime = Time.time;
    }

    internal void RecordFlakBurst()
    {
        FlakBursts++;
    }

    private void UpdateModeLabel(bool activeOrOpen)
    {
        if (!activeOrOpen && shutterOpen01 < 0.05f && Time.time - lastSteerTime > 0.75f)
        {
            ActiveModeLabel = "STOWED";
            return;
        }

        Unit tgt = salvoTarget != null && !salvoTarget.disabled ? salvoTarget : cachedTarget;
        if (tgt != null && !tgt.disabled)
        {
            float armor = tgt.definition != null ? tgt.definition.armorTier : 0f;
            ActiveModeLabel = armor > Hx42Domain.CoilgunFlakMaxArmorTier ? "AP-EM" : "FLAK-PN";
            return;
        }

        if (Time.time - lastSteerTime <= 0.75f)
        {
            ActiveModeLabel = lastSteeredMode switch
            {
                Hx42CoilgunGuidanceMode.ProNavAp => "AP-EM",
                Hx42CoilgunGuidanceMode.ProNavFlak => "FLAK-PN",
                _ => "BEAM-PN",
            };
            return;
        }

        ActiveModeLabel = "BEAM-PN";
    }

    private Unit AcquireGuidanceTarget()
    {
        if (aircraft == null || aircraft.disabled) return null;
        if (salvoTarget != null && !salvoTarget.disabled && IsTargetInForwardEnvelope(salvoTarget, 26f, 3600f))
            return salvoTarget;

        // 1) Check aircraft WeaponManager designated target list (works for AI, player, and SimHooks).
        if (aircraft.weaponManager != null)
        {
            List<Unit> wmTargets = aircraft.weaponManager.GetTargetList();
            if (wmTargets != null)
            {
                for (int i = 0; i < wmTargets.Count; i++)
                {
                    Unit u = wmTargets[i];
                    if (u != null && u != aircraft && !u.disabled && IsTargetInForwardEnvelope(u, 24f, 3400f))
                        return u;
                }
            }
        }

        // 2) Check local player CombatHUD target list per Cardinal Rule #5.
        if (GameManager.IsLocalAircraft(aircraft))
        {
            CombatHUD hud = SceneSingleton<CombatHUD>.i;
            if (hud != null)
            {
                List<Unit> hudTargets = hud.GetTargetList();
                if (hudTargets != null)
                {
                    for (int i = 0; i < hudTargets.Count; i++)
                    {
                        Unit u = hudTargets[i];
                        if (u != null && u != aircraft && !u.disabled && IsTargetInForwardEnvelope(u, 24f, 3400f))
                            return u;
                    }
                }
            }
        }

        // 3) Auto-acquire highest-priority hostile target inside ±14° boresight cone out to 2,800 m via UnitRegistry.allUnits.
        List<Unit> allUnits = UnitRegistry.allUnits;
        if (allUnits == null || allUnits.Count == 0) return null;

        Vector3 origin = aircraft.transform.position;
        Vector3 fwd = aircraft.transform.forward;
        float cosMax = Mathf.Cos(Hx42Domain.CoilgunAutoAcquireDeg * Mathf.Deg2Rad);
        float maxRangeSq = Hx42Domain.CoilgunAutoAcquireRangeM * Hx42Domain.CoilgunAutoAcquireRangeM;
        Unit best = null;
        float bestScore = float.NegativeInfinity;

        for (int i = 0; i < allUnits.Count; i++)
        {
            Unit u = allUnits[i];
            if (u == null || u == aircraft || u.disabled) continue;
            if (aircraft.NetworkHQ != null && u.NetworkHQ == aircraft.NetworkHQ) continue;
            if (u.NetworkHQ == null) continue;

            Vector3 to = u.transform.position - origin;
            float dSq = to.sqrMagnitude;
            if (dSq < 900f || dSq > maxRangeSq) continue;
            float dist = Mathf.Sqrt(dSq);
            float dot = Vector3.Dot(to / dist, fwd);
            if (dot < cosMax) continue;

            float airBonus = (u is Aircraft || u is Missile) ? 0.35f : 0f;
            float score = dot * 2.5f - (dist / Hx42Domain.CoilgunAutoAcquireRangeM) + airBonus;
            if (score > bestScore)
            {
                bestScore = score;
                best = u;
            }
        }
        return best;
    }

    private bool IsTargetInForwardEnvelope(Unit u, float maxConeDeg, float maxRangeM)
    {
        if (u == null || aircraft == null) return false;
        Vector3 to = u.transform.position - aircraft.transform.position;
        float dSq = to.sqrMagnitude;
        if (dSq < 100f || dSq > maxRangeM * maxRangeM) return false;
        float dot = Vector3.Dot(to.normalized, aircraft.transform.forward);
        return dot >= Mathf.Cos(maxConeDeg * Mathf.Deg2Rad);
    }

    private void EnsureGunStation()
    {
        if (gunStation != null || aircraft == null || aircraft.weaponStations == null) return;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation ws = aircraft.weaponStations[i];
            if (ws == null) continue;
            if ((gun != null && ws.Weapons != null && ws.Weapons.Contains(gun)) ||
                (ws.WeaponInfo != null && ReferenceEquals(ws.WeaponInfo, Hx42GunStore.GunInfo)))
            {
                gunStation = ws;
                break;
            }
        }
    }

    private void CalibrateDoorsIfNeeded()
    {
        if (doorsCalibrated || aircraft == null) return;
        doorsCalibrated = true;
        CalibrateSingleDoor(doorL, doorRestL, -1f, out doorAxisL, out doorSignL);
        CalibrateSingleDoor(doorR, doorRestR, 1f, out doorAxisR, out doorSignR);
    }

    private void CalibrateSingleDoor(Transform doorTf, Quaternion restRot, float sideSign, out Vector3 localAxis, out float rotSign)
    {
        localAxis = Vector3.forward;
        rotSign = sideSign < 0f ? 1f : -1f;
        if (doorTf == null || aircraft == null) return;

        doorTf.localRotation = restRot;
        Vector3 axis = doorTf.InverseTransformDirection(aircraft.transform.forward);
        if (axis.sqrMagnitude > 1e-5f) localAxis = axis.normalized;

        if (doorTf.TryGetComponent(out MeshFilter mf) && mf != null && mf.sharedMesh != null)
        {
            Vector3 c = mf.sharedMesh.bounds.center;
            Vector3 restLocal = aircraft.transform.InverseTransformPoint(doorTf.TransformPoint(c));

            doorTf.localRotation = restRot * Quaternion.AngleAxis(Hx42Domain.CoilgunShutterOpenDeg, localAxis);
            Vector3 posLocal = aircraft.transform.InverseTransformPoint(doorTf.TransformPoint(c)) - restLocal;

            doorTf.localRotation = restRot * Quaternion.AngleAxis(-Hx42Domain.CoilgunShutterOpenDeg, localAxis);
            Vector3 negLocal = aircraft.transform.InverseTransformPoint(doorTf.TransformPoint(c)) - restLocal;

            doorTf.localRotation = restRot;

            // Choose sign that swings the serrated cheek shutter outward (x * sideSign > 0) and upward (y > 0).
            float scorePos = posLocal.x * sideSign + posLocal.y * 1.15f;
            float scoreNeg = negLocal.x * sideSign + negLocal.y * 1.15f;
            rotSign = scorePos >= scoreNeg ? 1f : -1f;
        }
    }

    private void ApplyShutterTransforms()
    {
        if (cockpitPart != null && cockpitPart.IsDetached()) return;
        float deg = Hx42Domain.CoilgunShutterOpenDeg * shutterOpen01;
        if (doorL != null)
            doorL.localRotation = doorRestL * Quaternion.AngleAxis(doorSignL * deg, doorAxisL);
        if (doorR != null)
            doorR.localRotation = doorRestR * Quaternion.AngleAxis(doorSignR * deg, doorAxisR);
    }

    private void BuildMuzzleArcVisuals()
    {
        if (ownedArcMesh != null) return;
        ownedArcMesh = Hx42CoilgunGuidance.CreateCrossedStarQuadMesh("HX42_MuzzleArcMesh", 0.24f, 0.95f);
        ownedArcMaterial = Hx42CoilgunGuidance.CreateUnlitVfxMaterial("HX42_MuzzleArcMat", additive: true);
        if (ownedArcMaterial == null) return;

        if (muzzleL != null) CreateSingleMuzzleArc(muzzleL, "HX42_CoilgunArc_L", out arcObjL, out arcRenL, out arcLightL);
        if (muzzleR != null) CreateSingleMuzzleArc(muzzleR, "HX42_CoilgunArc_R", out arcObjR, out arcRenR, out arcLightR);

        // the ring a linear-induction shot throws: one camera-facing quad per muzzle, spreading as it fades
        ownedRingMesh = Hx42CoilgunGuidance.CreateQuadMesh("HX42_MuzzleRingMesh");
        ownedRingMaterial = Hx42CoilgunGuidance.CreateUnlitVfxMaterial("HX42_MuzzleRingMat", additive: true,
            Hx42CoilgunGuidance.EnsureArcRingTexture());
        if (ownedRingMaterial == null) return;
        if (muzzleL != null) CreateMuzzleRing(muzzleL, "HX42_CoilgunRing_L", out ringObjL, out ringRenL);
        if (muzzleR != null) CreateMuzzleRing(muzzleR, "HX42_CoilgunRing_R", out ringObjR, out ringRenR);
    }

    private void CreateMuzzleRing(Transform muzzle, string name, out GameObject host, out Renderer ren)
    {
        host = new GameObject(name) { layer = muzzle.gameObject.layer };
        host.transform.SetParent(muzzle, false);
        host.transform.localPosition = new Vector3(0f, 0f, 0.55f);
        host.AddComponent<MeshFilter>().sharedMesh = ownedRingMesh;
        MeshRenderer mr = host.AddComponent<MeshRenderer>();
        mr.sharedMaterial = ownedRingMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.enabled = false;
        ren = mr;
    }

    private void UpdateMuzzleRing(GameObject host, Renderer ren, ref float timer, float dt)
    {
        if (timer <= 0f || host == null || ren == null) return;
        timer = Mathf.Max(0f, timer - dt);
        float left = timer / MuzzleRingDurationSec;
        Camera cam = Camera.main;
        ren.enabled = timer > 0f && cam != null;
        if (!ren.enabled || arcBlock == null) return;
        // faces the camera; a fresh roll every frame makes the arcs crackle
        host.transform.rotation = cam.transform.rotation * Quaternion.Euler(0f, 0f, UnityEngine.Random.value * 360f);
        float size = Mathf.Lerp(2.1f, 0.5f, left);
        host.transform.localScale = new Vector3(size, size, size);
        Color c = new Color(0.9f * left, 2.0f * left, 3.4f * left, left);
        arcBlock.SetColor(ShaderIds.BaseColor, c);
        arcBlock.SetColor(ShaderIds.Color, c);
        ren.SetPropertyBlock(arcBlock);
    }

    private void CreateSingleMuzzleArc(Transform muzzle, string name, out GameObject host, out Renderer ren, out Light ptLight)
    {
        host = new GameObject(name) { layer = muzzle.gameObject.layer };
        host.transform.SetParent(muzzle, false);
        host.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 0.42f), Quaternion.identity);
        MeshFilter mf = host.AddComponent<MeshFilter>();
        mf.sharedMesh = ownedArcMesh;
        MeshRenderer mr = host.AddComponent<MeshRenderer>();
        mr.sharedMaterial = ownedArcMaterial;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.enabled = false;
        ren = mr;

        ptLight = host.AddComponent<Light>();
        ptLight.type = LightType.Point;
        ptLight.shadows = LightShadows.None;
        ptLight.color = new Color(0.55f, 0.86f, 1.00f, 1f);
        ptLight.range = 3.4f;
        ptLight.intensity = 0f;
        ptLight.enabled = false;
    }

    private void UpdateMuzzleArcs(float dt)
    {
        UpdateMuzzleRing(ringObjL, ringRenL, ref ringTimerL, dt);
        UpdateMuzzleRing(ringObjR, ringRenR, ref ringTimerR, dt);
        if (arcTimerL > 0f)
        {
            arcTimerL = Mathf.Max(0f, arcTimerL - dt);
            float t01 = arcTimerL / MuzzleArcDurationSec;
            if (arcObjL != null)
            {
                arcObjL.transform.localRotation = Quaternion.Euler(0f, 0f, Time.time * 920f);
                arcObjL.transform.localScale = new Vector3(0.75f + 0.5f * t01, 0.75f + 0.5f * t01, 0.85f + 0.65f * t01);
            }
            SetArcVisible(arcRenL, arcLightL, arcTimerL > 0f, t01);
        }
        if (arcTimerR > 0f)
        {
            arcTimerR = Mathf.Max(0f, arcTimerR - dt);
            float t01 = arcTimerR / MuzzleArcDurationSec;
            if (arcObjR != null)
            {
                arcObjR.transform.localRotation = Quaternion.Euler(0f, 0f, -Time.time * 920f);
                arcObjR.transform.localScale = new Vector3(0.75f + 0.5f * t01, 0.75f + 0.5f * t01, 0.85f + 0.65f * t01);
            }
            SetArcVisible(arcRenR, arcLightR, arcTimerR > 0f, t01);
        }
    }

    private void SetArcVisible(Renderer ren, Light ptLight, bool visible, float strength01)
    {
        if (ren != null)
        {
            ren.enabled = visible;
            if (visible && arcBlock != null)
            {
                Color c = new Color(1.25f * strength01, 2.10f * strength01, 3.45f * strength01, strength01);
                arcBlock.SetColor(ShaderIds.BaseColor, c);
                arcBlock.SetColor(ShaderIds.Color, c);
                ren.SetPropertyBlock(arcBlock);
            }
        }
        if (ptLight != null)
        {
            ptLight.enabled = visible;
            ptLight.intensity = visible ? 3.2f * strength01 : 0f;
        }
    }
}

/// <summary>
/// Zero-allocation mid-course guidance state tracker &amp; pooled grounded Minor-Flak Airburst VFX
/// (white-hot tungsten fragmentation spark flash + multi-lobed dark charcoal flak puff) for EM-42 35mm coilgun darts.
/// </summary>
internal static class Hx42CoilgunGuidance
{
    private const int MaxTrackedBullets = 512;
    private const int FlakPoolSize = 20;

    internal sealed class BulletTrack
    {
        public Unit Owner;
        public Hx42CoilgunController Controller;
        public Unit Target;
        public Vector3 LaunchDir;
        public float DistTraveledM;
        public float PrevDistToTargetM;
        public float SpawnTime;
    }

    private static readonly Dictionary<Unit, Hx42CoilgunController> controllersByUnit = new Dictionary<Unit, Hx42CoilgunController>();
    private static readonly Dictionary<BulletSim.Bullet, BulletTrack> trackedBullets = new Dictionary<BulletSim.Bullet, BulletTrack>(128);
    internal static int ActiveCount => controllersByUnit.Count + trackedBullets.Count;
    internal static int TrackedBulletCount => trackedBullets.Count;
    private static readonly Stack<BulletTrack> trackPool = new Stack<BulletTrack>(128);
    private static readonly List<BulletSim.Bullet> staleKeys = new List<BulletSim.Bullet>(32);
    private static float nextPruneTime;

    private static GameObject flakPoolHost;
    private static Hx42FlakPoolRunner flakRunner;
    private static Texture2D sharedSoftRadialTex;
    private static Texture2D sharedArcRingTex;
    private static Mesh sharedFlashMesh;
    private static Mesh sharedSmokeCloudMesh;
    private static Material sharedFlashMat;
    private static Material sharedSmokeMat;

    internal static void RegisterController(Unit unit, Hx42CoilgunController controller)
    {
        if (unit != null && controller != null)
            controllersByUnit[unit] = controller;
    }

    internal static void UnregisterController(Unit unit, Hx42CoilgunController controller)
    {
        if (ReferenceEquals(unit, null)) return;
        if (controllersByUnit.TryGetValue(unit, out Hx42CoilgunController existing) && existing == controller)
            controllersByUnit.Remove(unit);
    }

    internal static bool TryGetController(Unit unit, out Hx42CoilgunController controller)
    {
        controller = null;
        return unit != null && controllersByUnit.TryGetValue(unit, out controller) && controller != null;
    }

    internal static void RegisterBullet(
        BulletSim.Bullet bullet,
        Unit owner,
        Hx42CoilgunController controller,
        Vector3 boresightDir,
        Unit target)
    {
        if (bullet == null) return;
        if (Time.time >= nextPruneTime || trackedBullets.Count >= MaxTrackedBullets)
        {
            nextPruneTime = Time.time + 0.5f;
            PruneInactiveBullets();
        }
        if (trackedBullets.Count >= MaxTrackedBullets && !trackedBullets.ContainsKey(bullet))
            return;

        if (!trackedBullets.TryGetValue(bullet, out BulletTrack track))
        {
            track = trackPool.Count > 0 ? trackPool.Pop() : new BulletTrack();
            trackedBullets[bullet] = track;
        }

        Vector3 bPos = bullet.position.ToLocalPosition();
        Vector3 dir = boresightDir.sqrMagnitude > 1e-5f ? boresightDir.normalized
            : (bullet.velocity.sqrMagnitude > 1e-3f ? bullet.velocity.normalized : Vector3.forward);

        track.Owner = owner;
        track.Controller = controller;
        track.Target = target;
        track.LaunchDir = dir;
        track.DistTraveledM = bullet.velocity.magnitude * Time.fixedDeltaTime;
        track.PrevDistToTargetM = target != null && !target.disabled
            ? Vector3.Distance(bPos, GetTargetAimPoint(target))
            : float.PositiveInfinity;
        track.SpawnTime = Time.time;
    }

    internal static bool TryGetTrack(BulletSim.Bullet bullet, out BulletTrack track) =>
        trackedBullets.TryGetValue(bullet, out track);

    internal static void ReleaseBullet(BulletSim.Bullet bullet)
    {
        if (bullet == null) return;
        if (trackedBullets.TryGetValue(bullet, out BulletTrack track))
        {
            trackedBullets.Remove(bullet);
            ClearAndPool(track);
        }
    }

    private static void PruneInactiveBullets()
    {
        if (trackedBullets.Count == 0) return;
        staleKeys.Clear();
        float now = Time.time;
        foreach (KeyValuePair<BulletSim.Bullet, BulletTrack> kv in trackedBullets)
        {
            if (kv.Key == null || !kv.Key.active || now - kv.Value.SpawnTime > 6f)
                staleKeys.Add(kv.Key);
        }
        for (int i = 0; i < staleKeys.Count; i++)
            ReleaseBullet(staleKeys[i]);
        staleKeys.Clear();
    }

    private static void ClearAndPool(BulletTrack track)
    {
        if (track == null) return;
        track.Owner = null;
        track.Controller = null;
        track.Target = null;
        if (trackPool.Count < 256) trackPool.Push(track);
    }

    internal static Vector3 GetTargetAimPoint(Unit target)
    {
        if (target == null) return Vector3.zero;
        if (target.rb != null) return target.rb.worldCenterOfMass;
        return target.transform.position;
    }

    internal static void SpawnFlakBurst(Vector3 worldPos, Vector3 velocity, float proximityScale01)
    {
        if (Application.isBatchMode || GameManager.IsHeadless) return;
        EnsureFlakPool();
        if (flakRunner != null)
            flakRunner.Trigger(worldPos, velocity, proximityScale01);
    }

    internal static void ClearTrackedBullets()
    {
        foreach (BulletTrack t in trackedBullets.Values)
            ClearAndPool(t);
        trackedBullets.Clear();
        staleKeys.Clear();
        nextPruneTime = 0f;
    }

    internal static void Reset()
    {
        controllersByUnit.Clear();
        foreach (BulletTrack t in trackedBullets.Values)
            ClearAndPool(t);
        trackedBullets.Clear();
        staleKeys.Clear();

        if (flakPoolHost != null) { Object.Destroy(flakPoolHost); flakPoolHost = null; }
        flakRunner = null;
        if (sharedFlashMesh != null) { Object.Destroy(sharedFlashMesh); sharedFlashMesh = null; }
        if (sharedSmokeCloudMesh != null) { Object.Destroy(sharedSmokeCloudMesh); sharedSmokeCloudMesh = null; }
        if (sharedFlashMat != null) { Object.Destroy(sharedFlashMat); sharedFlashMat = null; }
        sharedSmokeMat = null;
        if (sharedSoftRadialTex != null) { Object.Destroy(sharedSoftRadialTex); sharedSoftRadialTex = null; }
        if (sharedArcRingTex != null) { Object.Destroy(sharedArcRingTex); sharedArcRingTex = null; }
    }

    private static void EnsureFlakPool()
    {
        if (flakRunner != null && flakPoolHost != null) return;
        if (sharedFlashMesh == null)
            sharedFlashMesh = CreateCrossedStarQuadMesh("HX42_FlakSparkStar", 1.0f, 1.35f);
        if (sharedSmokeCloudMesh == null)
            sharedSmokeCloudMesh = CreateFlakCloudPuffMesh("HX42_FlakCharcoalCloud");
        if (sharedFlashMat == null)
            sharedFlashMat = CreateUnlitVfxMaterial("HX42_FlakFlashMat", additive: true);
        if (sharedSmokeMat == null)
            sharedSmokeMat = SmokeFx.Puff;
        if (sharedFlashMat == null || sharedSmokeMat == null) return;

        flakPoolHost = new GameObject("HX42_CoilgunFlakPool");
        if (Datum.origin != null) flakPoolHost.transform.SetParent(Datum.origin, false);
        flakRunner = flakPoolHost.AddComponent<Hx42FlakPoolRunner>();
        flakRunner.Initialize(FlakPoolSize, sharedFlashMesh, sharedSmokeCloudMesh, sharedFlashMat, sharedSmokeMat);
    }

    internal static Material CreateUnlitVfxMaterial(string name, bool additive, Texture2D texture = null)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) return null;

        Texture2D radial = texture != null ? texture : EnsureSoftRadialTexture();
        var m = new Material(shader) { name = name };
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent + (additive ? 15 : 5);
        SetFloatIfPresent(m, ShaderIds.Surface, 1f);
        SetFloatIfPresent(m, ShaderIds.Blend, additive ? 2f : 0f);
        SetFloatIfPresent(m, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        SetFloatIfPresent(m, ShaderIds.DstBlend, (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        SetFloatIfPresent(m, ShaderIds.ZWrite, 0f);
        SetFloatIfPresent(m, ShaderIds.Cull, (float)CullMode.Off);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, radial);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, radial);
        return m;
    }

    private static void SetFloatIfPresent(Material m, int propId, float value)
    {
        if (m != null && m.HasProperty(propId)) m.SetFloat(propId, value);
    }

    private static Texture2D EnsureSoftRadialTexture()
    {
        if (sharedSoftRadialTex != null) return sharedSoftRadialTex;
        const int size = 64;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "HX42_SoftFlakRadial",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var pixels = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            float dy = (y - half) / half;
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float r2 = dx * dx + dy * dy;
                float falloff = Mathf.Clamp01(1f - r2);
                // Organic multi-ring flak density falloff with zero hard square border
                float alpha = falloff * falloff * (0.78f + 0.22f * falloff);
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        sharedSoftRadialTex = tex;
        return tex;
    }

    // A ragged ring with seven jagged spokes and a hot centre: the discharge off a linear-induction muzzle.
    internal static Texture2D EnsureArcRingTexture()
    {
        if (sharedArcRingTex != null) return sharedArcRingTex;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
        {
            name = "HX42_ArcRing",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        var pixels = new Color32[size * size];
        float half = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            float dy = (y - half) / half;
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy), th = Mathf.Atan2(dy, dx);
                float a = Gauss((r - 0.76f - 0.04f * Mathf.Sin(th * 11f + 1.7f) - 0.02f * Mathf.Sin(th * 23f)) / 0.045f);
                float fade = Mathf.Clamp01((0.95f - r) / 0.6f);
                for (int k = 0; k < 7; k++)
                {
                    float spoke = k * Mathf.PI * 2f / 7f + 0.35f * Mathf.Sin(k * 12.9f);
                    float jitter = 0.2f * Mathf.Sin(r * 19f + k * 4.1f) + 0.1f * Mathf.Sin(r * 47f + k);
                    float off = Mathf.DeltaAngle(0f, (th - spoke - jitter) * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    a += 0.9f * Gauss(off * r / 0.022f) * fade;
                }
                a += 0.55f * Gauss(r / 0.16f);
                byte alpha = r < 1f ? (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f) : (byte)0;
                pixels[y * size + x] = new Color32(255, 255, 255, alpha);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: true);
        sharedArcRingTex = tex;
        return tex;
    }

    private static float Gauss(float x) => Mathf.Exp(-x * x);

    internal static Mesh CreateQuadMesh(string name)
    {
        var mesh = new Mesh { name = name };
        mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
        mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
        mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        mesh.RecalculateBounds();
        return mesh;
    }

    internal static Mesh CreateCrossedStarQuadMesh(string name, float radius, float axialLength)
    {
        // 3 crossed quads (2 axial + 1 transverse) for 360-deg visibility from any camera angle
        var verts = new Vector3[12]
        {
            new Vector3(-radius, 0f, -axialLength * 0.35f),
            new Vector3(radius, 0f, -axialLength * 0.35f),
            new Vector3(radius, 0f, axialLength * 0.65f),
            new Vector3(-radius, 0f, axialLength * 0.65f),

            new Vector3(0f, -radius, -axialLength * 0.35f),
            new Vector3(0f, radius, -axialLength * 0.35f),
            new Vector3(0f, radius, axialLength * 0.65f),
            new Vector3(0f, -radius, axialLength * 0.65f),

            new Vector3(-radius, -radius, 0f),
            new Vector3(radius, -radius, 0f),
            new Vector3(radius, radius, 0f),
            new Vector3(-radius, radius, 0f),
        };
        var uvs = new Vector2[12]
        {
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
        };
        var cols = new Color32[12];
        for (int i = 0; i < 12; i++) cols[i] = new Color32(255, 255, 255, 255);
        var tris = new int[18]
        {
            0, 1, 2, 0, 2, 3,
            4, 5, 6, 4, 6, 7,
            8, 9, 10, 8, 10, 11,
        };
        var mesh = new Mesh { name = name };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors32 = cols;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh CreateFlakCloudPuffMesh(string name)
    {
        // 5 angled intersecting puff quads at offset lobe centers so every airburst reads as a volumetric dark flak cloud
        Vector3[] offsets =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0.26f, 0.16f, 0.18f),
            new Vector3(-0.24f, -0.14f, 0.22f),
            new Vector3(0.14f, -0.24f, -0.18f),
            new Vector3(-0.18f, 0.22f, -0.14f),
        };
        Quaternion[] rots =
        {
            Quaternion.Euler(15f, 25f, 0f),
            Quaternion.Euler(68f, -35f, 22f),
            Quaternion.Euler(-42f, 55f, -18f),
            Quaternion.Euler(32f, 112f, 48f),
            Quaternion.Euler(84f, 15f, -54f),
        };

        var verts = new Vector3[20];
        var uvs = new Vector2[20];
        var cols = new Color32[20];
        var tris = new int[30];
        for (int q = 0; q < 5; q++)
        {
            int v0 = q * 4;
            float r = q == 0 ? 0.68f : 0.54f;
            verts[v0 + 0] = offsets[q] + rots[q] * new Vector3(-r, -r, 0f);
            verts[v0 + 1] = offsets[q] + rots[q] * new Vector3(r, -r, 0f);
            verts[v0 + 2] = offsets[q] + rots[q] * new Vector3(r, r, 0f);
            verts[v0 + 3] = offsets[q] + rots[q] * new Vector3(-r, r, 0f);
            uvs[v0 + 0] = new Vector2(0f, 0f);
            uvs[v0 + 1] = new Vector2(1f, 0f);
            uvs[v0 + 2] = new Vector2(1f, 1f);
            uvs[v0 + 3] = new Vector2(0f, 1f);
            for (int k = 0; k < 4; k++) cols[v0 + k] = new Color32(255, 255, 255, 255);

            int t0 = q * 6;
            tris[t0 + 0] = v0 + 0; tris[t0 + 1] = v0 + 1; tris[t0 + 2] = v0 + 2;
            tris[t0 + 3] = v0 + 0; tris[t0 + 4] = v0 + 2; tris[t0 + 5] = v0 + 3;
        }
        var mesh = new Mesh { name = name };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors32 = cols;
        mesh.triangles = tris;
        // Each lobe lit as its own puff by the smoke shader.
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }
}

/// <summary>
/// Draws the airburst puffs of the HX-42's coilgun rounds, a white-hot flash and drifting dark smoke, from a fixed pool
/// that reuses the oldest burst.
/// </summary>
internal sealed class Hx42FlakPoolRunner : MonoBehaviour
{
    private const float FlashLifeSec = 0.12f;
    private const float SmokeLifeSec = 1.65f;

    private struct BurstSlot
    {
        public Transform Root;
        public Transform FlashTf;
        public Renderer FlashRen;
        public Transform SmokeTf;
        public Renderer SmokeRen;
        public Vector3 DriftVel;
        public float Age;
        public float ScaleBias;
        public bool Active;
    }

    private BurstSlot[] slots;
    private int cursor;
    private MaterialPropertyBlock propBlock;

    internal void Initialize(int count, Mesh flashMesh, Mesh smokeMesh, Material flashMat, Material smokeMat)
    {
        propBlock = new MaterialPropertyBlock();
        slots = new BurstSlot[count];
        for (int i = 0; i < count; i++)
        {
            var rootGo = new GameObject("HX42_FlakBurst_" + i);
            rootGo.transform.SetParent(transform, false);
            rootGo.SetActive(false);

            var flashGo = new GameObject("SparkFlash");
            flashGo.transform.SetParent(rootGo.transform, false);
            flashGo.AddComponent<MeshFilter>().sharedMesh = flashMesh;
            MeshRenderer flashMr = flashGo.AddComponent<MeshRenderer>();
            flashMr.sharedMaterial = flashMat;
            flashMr.shadowCastingMode = ShadowCastingMode.Off;
            flashMr.receiveShadows = false;

            var smokeGo = new GameObject("CharcoalCloud");
            smokeGo.transform.SetParent(rootGo.transform, false);
            smokeGo.AddComponent<MeshFilter>().sharedMesh = smokeMesh;
            MeshRenderer smokeMr = smokeGo.AddComponent<MeshRenderer>();
            smokeMr.sharedMaterial = smokeMat;
            smokeMr.shadowCastingMode = ShadowCastingMode.Off;
            smokeMr.receiveShadows = false;

            slots[i] = new BurstSlot
            {
                Root = rootGo.transform,
                FlashTf = flashGo.transform,
                FlashRen = flashMr,
                SmokeTf = smokeGo.transform,
                SmokeRen = smokeMr,
                Active = false,
            };
        }
    }

    internal void Trigger(Vector3 worldPos, Vector3 dartVelocity, float proximityScale01)
    {
        if (slots == null || slots.Length == 0) return;
        int idx = cursor;
        cursor = (cursor + 1) % slots.Length;

        ref BurstSlot s = ref slots[idx];
        if (s.Root == null) return;
        Vector3 dir = dartVelocity.sqrMagnitude > 1f ? dartVelocity.normalized : Vector3.forward;
        s.Root.position = worldPos;
        s.Root.rotation = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 0f, idx * 47f);
        s.DriftVel = dir * 18f + Vector3.up * 1.4f;
        s.Age = 0f;
        s.ScaleBias = Mathf.Lerp(0.85f, 1.30f, Mathf.Clamp01(proximityScale01));
        s.Active = true;
        s.FlashRen.enabled = true;
        s.SmokeRen.enabled = true;
        s.Root.gameObject.SetActive(true);
        UpdateSlotVisual(ref s);
    }

    private void Update()
    {
        if (slots == null) return;
        float dt = Time.deltaTime;
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].Active) continue;
            ref BurstSlot s = ref slots[i];
            if (s.Root == null) { s.Active = false; continue; }

            s.Age += dt;
            if (s.Age >= SmokeLifeSec)
            {
                s.Active = false;
                s.Root.gameObject.SetActive(false);
                continue;
            }
            s.Root.position += s.DriftVel * dt;
            s.DriftVel *= Mathf.Max(0f, 1f - 2.6f * dt);
            UpdateSlotVisual(ref s);
        }
    }

    private void UpdateSlotVisual(ref BurstSlot s)
    {
        if (propBlock == null) return;
        if (s.Age < FlashLifeSec)
        {
            float ft = s.Age / FlashLifeSec;
            float expand = Mathf.Lerp(0.65f, 4.4f, Mathf.Sqrt(ft)) * s.ScaleBias;
            s.FlashTf.localScale = new Vector3(expand * 0.85f, expand * 0.85f, expand * 1.35f);
            float fade = 1f - ft * ft;
            // White-hot tungsten shrapnel spark core transitioning to warm orange-amber fragments
            Color fc = new Color(3.3f * fade, 2.35f * fade * (1f - 0.35f * ft), 1.35f * fade * (1f - 0.6f * ft), fade);
            propBlock.SetColor(ShaderIds.BaseColor, fc);
            propBlock.SetColor(ShaderIds.Color, fc);
            s.FlashRen.SetPropertyBlock(propBlock);
            s.FlashRen.enabled = true;
        }
        else if (s.FlashRen.enabled)
        {
            s.FlashRen.enabled = false;
        }

        float st = Mathf.Clamp01(s.Age / SmokeLifeSec);
        float puffScale = Mathf.Lerp(1.1f, 6.4f, 1f - (1f - st) * (1f - st) * (1f - st)) * s.ScaleBias;
        s.SmokeTf.localScale = Vector3.one * puffScale;
        s.SmokeTf.localRotation = Quaternion.Euler(st * 22f, st * 34f, -st * 18f);
        float smokeAlpha = 0.82f * (1f - st) * (1f - 0.55f * st);
        // Grounded matte dark-charcoal flak smoke puff
        Color sc = new Color(0.10f, 0.105f, 0.115f, smokeAlpha);
        propBlock.SetColor(ShaderIds.BaseColor, sc);
        propBlock.SetColor(ShaderIds.Color, sc);
        s.SmokeRen.SetPropertyBlock(propBlock);
    }
}

/// <summary>
/// Fits the HX-42's weapon stations when its prefab is built: coilgun, belly bay, side missile bays, wing pylons, allowed
/// weapons per station and the preset loadouts.
/// </summary>
internal static class Hx42Weapons
{
    private static readonly string[] MainBayOptions =
    {
        "AAM2_single",
        "AAM3_single",
        "ARM1_single",
        "bomb_250_glide_single",
        "bomb_500_glide_single",
        "bomb_500_single",
        "bomb_125_double",
        "AGM1_double",
        "AGM_heavy_single",
    };

    private static readonly string[] SideBayOptions =
    {
        "AAM1_single",
        "IRMS1_single",
        "AAM2_single",
    };

    private static readonly string[] ExtWingInOptions =
    {
        "AAM2_double",
        "AAM2_single",
        "AAM3_single",
        "ARM1_single",
        "ARM2_single",
        "AGM_heavy_single",
        "bomb_500_glide_single",
        "bomb_glide1_single",
        "bomb_500_single",
        "FuelContainer2x1",
        "ECMPod1",
        "JammingPod1",
    };

    private static readonly string[] ExtWingOutOptions =
    {
        "AAM2_single",
        "AAM1_double",
        "IRMS1_double",
        "AAM1_single",
        "IRMS1_single",
        "ARM1_single",
        "bomb_250_glide_single",
        "AGM1_double",
        "ECMPod1",
    };

    // 6 Rev 5 / Block IV operational presets; index 0 (AIR-DOM) is the default clean stealth air-dominance fit.
    // Station indices after [0] EM-42 35mm Guided Coilgun:
    //   [0]=MainInner(x2), [1]=MainMid(x2), [2]=MainCenter(x2),
    //   [3]=SideL(x2), [4]=SideR(x2),
    //   [5]=WingInL, [6]=WingInR, [7]=WingOutL, [8]=WingOutR
    private static readonly (string Name, float Fuel, string[] Stores)[] Presets =
    {
        ("AIR-DOM", 1.00f, new[]
        {
            "AAM2_single", "AAM2_single", "AAM2_single",
            "AAM1_single", "AAM1_single",
            null, null, null, null,
        }),
        ("INTERCEPT", 0.85f, new[]
        {
            "AAM3_single", "AAM3_single", null,
            "IRMS1_single", "IRMS1_single",
            null, null, null, null,
        }),
        ("BEAST-AA", 1.00f, new[]
        {
            "AAM2_single", "AAM2_single", "AAM2_single",
            "AAM1_single", "AAM1_single",
            "AAM2_single", "AAM2_single", "AAM2_single", "AAM2_single",
        }),
        ("SEAD-DEAD", 1.00f, new[]
        {
            "ARM1_single", "ARM1_single", "AAM2_single",
            "AAM1_single", "AAM1_single",
            null, null, null, null,
        }),
        ("STRIKE", 1.00f, new[]
        {
            "bomb_250_glide_single", "bomb_500_glide_single", "AAM2_single",
            "AAM1_single", "AAM1_single",
            null, null, null, null,
        }),
        ("FERRY", 1.00f, new[]
        {
            "AAM2_single", null, null,
            "AAM1_single", "AAM1_single",
            null, null, null, null,
        }),
    };

    internal static void Refit(
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        List<WeaponMount> mounts)
    {
        if (aircraft == null || aircraft.weaponManager == null) return;

        WeaponMount Find(string key) => Hx42GunStore.FindMount(mounts, key);
        WeaponMount FindInternal(string key) => Hx42GunStore.GetOrCreateInternalMount(mounts, key);

        // Preserve donor bay audio clips and audio source settings before removing old donor hardpoint sets.
        BayDoor donorDoor = aircraft.GetComponentInChildren<BayDoor>(true);
        AudioClip openClip = donorDoor != null ? donorDoor.openStartSound : null;
        AudioClip closeClip = donorDoor != null ? donorDoor.closeStartSound : null;
        AudioSource donorAudio = donorDoor != null ? donorDoor.doorAudioSource : null;

        Gun donorGun = aircraft.GetComponentInChildren<Gun>(true);
        if (aircraft.weaponManager.hardpointSets != null)
        {
            foreach (HardpointSet oldSet in aircraft.weaponManager.hardpointSets)
            {
                if (oldSet == null || oldSet.hardpoints == null) continue;
                foreach (Hardpoint oldHp in oldSet.hardpoints)
                {
                    if (oldHp == null || oldHp.BuiltInWeapons == null) continue;
                    foreach (Weapon w in oldHp.BuiltInWeapons)
                        if (w != null && w != donorGun) w.enabled = false;
                }
            }
        }

        // Remove donor BayDoors so only HX-42's 4 articulated weapon bay doors exist.
        foreach (BayDoor oldDoor in aircraft.GetComponentsInChildren<BayDoor>(true))
            if (oldDoor != null) Object.DestroyImmediate(oldDoor);

        // Configure HX-42 bay doors (main belly L/R at 95 deg, lateral trapeze L/R at 85 deg).
        BayDoor mainL = SetupBayDoor(nodes, "BS_HX42_BayDoor_Main_L", Hx42Domain.BayMainOpenDeg, preferDown: true, sideSign: -1f, openClip, closeClip, donorAudio);
        BayDoor mainR = SetupBayDoor(nodes, "BS_HX42_BayDoor_Main_R", Hx42Domain.BayMainOpenDeg, preferDown: true, sideSign: 1f, openClip, closeClip, donorAudio);
        BayDoor sideL = SetupBayDoor(nodes, "BS_HX42_BayDoor_Side_L", Hx42Domain.BaySideOpenDeg, preferDown: false, sideSign: -1f, openClip, closeClip, donorAudio);
        BayDoor sideR = SetupBayDoor(nodes, "BS_HX42_BayDoor_Side_R", Hx42Domain.BaySideOpenDeg, preferDown: false, sideSign: 1f, openClip, closeClip, donorAudio);

        var mainDoorsList = new List<BayDoor>(2);
        if (mainL != null) mainDoorsList.Add(mainL);
        if (mainR != null) mainDoorsList.Add(mainR);
        BayDoor[] mainDoors = mainDoorsList.ToArray();
        BayDoor[] sideDoorsL = sideL != null ? new[] { sideL } : Array.Empty<BayDoor>();
        BayDoor[] sideDoorsR = sideR != null ? new[] { sideR } : Array.Empty<BayDoor>();

        // Parent side bay hardpoints onto the extending trapeze assemblies so stores swing cleanly out on launch.
        Transform trapL = nodes.TryGetValue("BS_HX42_Trapeze_L", out Transform tl) ? tl : null;
        Transform trapR = nodes.TryGetValue("BS_HX42_Trapeze_R", out Transform tr) ? tr : null;
        ReparentIfPresent(nodes, "Hardpoint_Side_L1", trapL);
        ReparentIfPresent(nodes, "Hardpoint_Side_L2", trapL);
        ReparentIfPresent(nodes, "Hardpoint_Side_R1", trapR);
        ReparentIfPresent(nodes, "Hardpoint_Side_R2", trapR);

        var sets = new List<HardpointSet>(10);

        // [0] Twin Conformal 35mm EM-42 «Tempest» Steerable Airburst Electromagnetic Coilguns
        HardpointSet gunSet = BuildInternalGun(aircraft, donorGun, nodes, Find, out Gun builtGun, out Transform muzzleL, out Transform muzzleR);
        if (gunSet != null) sets.Add(gunSet);

        // [1..3] Main internal weapons bay (6 BVR missiles in 3 symmetric pairs; zero-RCS/zero-drag internal bay mounts)
        var mainAnchors = new List<Transform>(6);
        AddInternalPairSet(sets, aircraft, nodes, "Main Bay Inner (2x)", "Main Bay", false, mainDoors, MainBayOptions, FindInternal, mainAnchors, "Hardpoint_Main_2", "Hardpoint_Main_5");
        AddInternalPairSet(sets, aircraft, nodes, "Main Bay Mid (2x)", "Main Bay", false, mainDoors, MainBayOptions, FindInternal, mainAnchors, "Hardpoint_Main_1", "Hardpoint_Main_6");
        AddInternalPairSet(sets, aircraft, nodes, "Main Bay Center (2x)", "Main Bay", false, mainDoors, MainBayOptions, FindInternal, mainAnchors, "Hardpoint_Main_3", "Hardpoint_Main_4");

        // [4..5] Twin lateral IR trapeze bays (2x2 IR AAMs; zero-RCS/zero-drag internal bay mounts)
        var sideAnchorsL = new List<Transform>(2);
        var sideAnchorsR = new List<Transform>(2);
        AddInternalPairSet(sets, aircraft, nodes, "Port Side IR Bay (2x)", "Lateral IR Bays", false, sideDoorsL, SideBayOptions, FindInternal, sideAnchorsL, "Hardpoint_Side_L1", "Hardpoint_Side_L2");
        AddInternalPairSet(sets, aircraft, nodes, "Stbd Side IR Bay (2x)", "Lateral IR Bays", true, sideDoorsR, SideBayOptions, FindInternal, sideAnchorsR, "Hardpoint_Side_R1", "Hardpoint_Side_R2");

        // [6..9] 4 Optional Beast-Mode external FSW pylons (hidden when clean for 0.0008 m^2 VLO RCS)
        var extPylonGos = new List<GameObject>(4);
        var extSetIndices = new List<int>(4);
        AddExternalStation(sets, aircraft, nodes, "Port Inner Wing Pylon", "Inner Wing Pylons", false, "Hardpoint_Wing_L1", "BS_HX42_ExtPylon_In_L", ExtWingInOptions, Find, extPylonGos, extSetIndices);
        AddExternalStation(sets, aircraft, nodes, "Stbd Inner Wing Pylon", "Inner Wing Pylons", true, "Hardpoint_Wing_R1", "BS_HX42_ExtPylon_In_R", ExtWingInOptions, Find, extPylonGos, extSetIndices);
        AddExternalStation(sets, aircraft, nodes, "Port Outer Wing Pylon", "Outer Wing Pylons", false, "Hardpoint_Wing_L2", "BS_HX42_ExtPylon_Out_L", ExtWingOutOptions, Find, extPylonGos, extSetIndices);
        AddExternalStation(sets, aircraft, nodes, "Stbd Outer Wing Pylon", "Outer Wing Pylons", true, "Hardpoint_Wing_R2", "BS_HX42_ExtPylon_Out_R", ExtWingOutOptions, Find, extPylonGos, extSetIndices);

        for (int s = 0; s < sets.Count; s++)
        {
            List<Hardpoint> hps = sets[s].hardpoints;
            if (hps == null) continue;
            for (int h = 0; h < hps.Count; h++)
                if (hps[h] != null) hps[h].HardpointIndex = s;
        }

        aircraft.weaponManager.hardpointSets = sets.ToArray();

        Hx42WeaponState state = aircraft.gameObject.AddComponent<Hx42WeaponState>();
        state.Bind(
            aircraft,
            mainDoors,
            sideL,
            sideR,
            trapL,
            trapR,
            mainAnchors.ToArray(),
            sideAnchorsL.ToArray(),
            sideAnchorsR.ToArray(),
            extPylonGos.ToArray(),
            extSetIndices.ToArray());

        Transform coilDoorL = nodes.TryGetValue("BS_HX42_CoilgunDoor_L", out Transform cdl) ? cdl : null;
        Transform coilDoorR = nodes.TryGetValue("BS_HX42_CoilgunDoor_R", out Transform cdr) ? cdr : null;
        Hx42CoilgunController coilgunCtrl = aircraft.gameObject.AddComponent<Hx42CoilgunController>();
        coilgunCtrl.Bind(aircraft, builtGun, coilDoorL, coilDoorR, muzzleL, muzzleR);

        BuildPresetLoadouts(parameters, sets, gunSet != null, FindInternal, Find);
    }

    private static BayDoor SetupBayDoor(
        Dictionary<string, Transform> nodes,
        string nodeName,
        float openDegrees,
        bool preferDown,
        float sideSign,
        AudioClip openClip,
        AudioClip closeClip,
        AudioSource donorAudio)
    {
        if (!nodes.TryGetValue(nodeName, out Transform doorTf) || doorTf == null) return null;

        float angle = openDegrees;
        if (doorTf.TryGetComponent(out MeshFilter mf) && mf != null && mf.sharedMesh != null)
        {
            Vector3 center = mf.sharedMesh.bounds.center;
            Vector3 posRot = Quaternion.Euler(0f, 0f, openDegrees) * center;
            Vector3 negRot = Quaternion.Euler(0f, 0f, -openDegrees) * center;
            if (preferDown)
            {
                angle = negRot.y < posRot.y ? -openDegrees : openDegrees;
            }
            else
            {
                float scorePos = posRot.x * sideSign - posRot.y * 0.35f;
                float scoreNeg = negRot.x * sideSign - negRot.y * 0.35f;
                angle = scoreNeg > scorePos ? -openDegrees : openDegrees;
            }
        }
        else
        {
            angle = sideSign < 0f ? -openDegrees : openDegrees;
        }

        BayDoor door = doorTf.gameObject.GetComponent<BayDoor>();
        if (door == null) door = doorTf.gameObject.AddComponent<BayDoor>();
        door.hingeAngle = angle;
        door.openSpeed = 3.6f;
        door.closeSpeed = 2.4f;
        door.openStartSound = openClip;
        door.closeStartSound = closeClip;
        if ((openClip != null || closeClip != null) && door.doorAudioSource == null)
        {
            AudioSource src = doorTf.gameObject.GetComponent<AudioSource>();
            if (src == null) src = doorTf.gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = donorAudio != null ? donorAudio.spatialBlend : 1f;
            src.minDistance = donorAudio != null ? donorAudio.minDistance : 5f;
            src.maxDistance = donorAudio != null ? donorAudio.maxDistance : 80f;
            src.rolloffMode = donorAudio != null ? donorAudio.rolloffMode : AudioRolloffMode.Logarithmic;
            src.volume = donorAudio != null ? donorAudio.volume : 0.85f;
            if (donorAudio != null && donorAudio.outputAudioMixerGroup != null)
                src.outputAudioMixerGroup = donorAudio.outputAudioMixerGroup;
            door.doorAudioSource = src;
        }
        return door;
    }

    private static void ReparentIfPresent(Dictionary<string, Transform> nodes, string childKey, Transform newParent)
    {
        if (newParent == null) return;
        if (nodes.TryGetValue(childKey, out Transform child) && child != null)
            child.SetParent(newParent, true);
    }

    private static HardpointSet BuildInternalGun(
        Aircraft aircraft,
        Gun donorGun,
        Dictionary<string, Transform> nodes,
        Func<string, WeaponMount> findMount,
        out Gun builtGun,
        out Transform muzzleL,
        out Transform muzzleR)
    {
        builtGun = null;
        Transform cockpitAnchor = nodes.TryGetValue("BS_HX42_Fuselage_Cockpit", out Transform cp) && cp != null
            ? cp
            : aircraft.transform;
        UnitPart gunPart = cockpitAnchor.GetComponentInParent<UnitPart>(true);
        if (gunPart == null) gunPart = aircraft.GetComponent<UnitPart>();
        Transform hostParent = gunPart != null ? gunPart.transform : aircraft.transform;

        muzzleL = EnsureMuzzleNode(aircraft, nodes, "CoilgunMuzzle_L", hostParent, new Vector3(-0.818f, 0.160f, 7.980f));
        muzzleR = EnsureMuzzleNode(aircraft, nodes, "CoilgunMuzzle_R", hostParent, new Vector3(0.818f, 0.160f, 7.980f));

        Transform gunPos = nodes.TryGetValue("GunPosition", out Transform gp) && gp != null ? gp : null;
        if (gunPos == null)
        {
            var created = new GameObject("GunPosition") { layer = hostParent.gameObject.layer };
            created.transform.SetParent(hostParent, false);
            created.transform.position = 0.5f * (muzzleL.position + muzzleR.position);
            gunPos = created.transform;
            nodes["GunPosition"] = gunPos;
        }
        gunPos.rotation = aircraft.transform.rotation;

        WeaponMount gunMount = Hx42GunStore.GunMount;
        if (gunMount == null) gunMount = findMount("gun_27mm_internal");
        if (gunMount == null) gunMount = findMount("gun_20mm_internal_500");

        if (donorGun == null)
        {
            WeaponMount prefabSrc = Hx42GunStore.SourceGunPrefabMount;
            if (prefabSrc == null) prefabSrc = gunMount;
            if (prefabSrc != null && prefabSrc.prefab != null)
            {
                GameObject gunHost = Object.Instantiate(prefabSrc.prefab, gunPos, false);
                gunHost.name = "BS_HX42_Em42Coilgun";
                foreach (Renderer r in gunHost.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
                foreach (Collider c in gunHost.GetComponentsInChildren<Collider>(true))
                    if (c != null) Object.DestroyImmediate(c);
                donorGun = gunHost.GetComponentInChildren<Gun>(true);
            }
        }
        if (donorGun == null) return null;

        // Strip any black-powder propellant smoke particle systems & caseless brass ejection so firing stays pure electromagnetic.
        foreach (ParticleSystem ps in donorGun.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps == null) continue;
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (ps.TryGetComponent(out ParticleSystemRenderer psr) && psr != null)
                psr.enabled = false;
        }

        donorGun.transform.SetParent(gunPos, false);
        donorGun.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        donorGun.attachedUnit = aircraft;
        donorGun.velocityInherit = aircraft.rb;
        donorGun.ammo = Hx42Domain.CannonAmmoRounds;
        donorGun.magazineCapacity = Hx42Domain.CannonAmmoRounds;
        donorGun.bulletsLoaded = Hx42Domain.CannonAmmoRounds;
        donorGun.magazines = 0;
        donorGun.maxMagazines = 0;
        donorGun.fireRate = Hx42Domain.CoilgunFireRatePerBarrelRpm;
        donorGun.fireInterval = 60f / Hx42Domain.CoilgunFireRatePerBarrelRpm;
        donorGun.muzzleVelocity = Hx42Domain.CoilgunMuzzleVelocityMps;
        donorGun.bulletSpread = 0.035f;
        donorGun.bulletSelfDestruct = 3.2f;
        donorGun.tracerRatio = 1;
        donorGun.tracerSeed = 1;
        donorGun.tracerSize = 1.25f;
        donorGun.tracerColor = new Color(1.35f, 2.25f, 3.60f, 1f);
        donorGun.muzzles = new[] { muzzleL, muzzleR };
        donorGun.muzzleParticles = Array.Empty<ParticleSystem>();
        donorGun.ejectionTransform = null;
        donorGun.ejectionPrefab = null;
        donorGun.heatEnabled = false;
        donorGun.proximityTimer = false;
        donorGun.recoilImpulse = 240f;
        if (gunMount != null && gunMount.info != null) donorGun.info = gunMount.info;

        builtGun = donorGun;

        var hp = new Hardpoint
        {
            transform = gunPos,
            part = gunPart,
            bayDoors = Array.Empty<BayDoor>(),
            doorOpenDuration = 0f,
            BuiltInWeapons = new Weapon[] { donorGun },
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };
        donorGun.hardpoint = hp;

        return new HardpointSet
        {
            name = "EM-42 35mm Guided Coilgun",
            precludingHardpointSets = new List<byte>(),
            SymmetryWithPrev = false,
            SymmetryName = "Internal Gun",
            hardpoints = new List<Hardpoint> { hp },
            weaponOptions = gunMount != null ? new List<WeaponMount> { gunMount } : new List<WeaponMount>(),
        };
    }

    private static Transform EnsureMuzzleNode(
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string key,
        Transform parent,
        Vector3 fallbackLocalPos)
    {
        if (nodes.TryGetValue(key, out Transform existing) && existing != null)
        {
            existing.rotation = aircraft.transform.rotation;
            return existing;
        }
        var go = new GameObject(key) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.position = aircraft.transform.TransformPoint(fallbackLocalPos);
        go.transform.rotation = aircraft.transform.rotation;
        nodes[key] = go.transform;
        return go.transform;
    }

    private static void AddInternalPairSet(
        List<HardpointSet> sets,
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string setName,
        string symName,
        bool symWithPrev,
        BayDoor[] doors,
        string[] optionKeys,
        Func<string, WeaponMount> findMount,
        List<Transform> anchorAccumulator,
        params string[] anchorNames)
    {
        var hardpoints = new List<Hardpoint>(anchorNames.Length);
        for (int i = 0; i < anchorNames.Length; i++)
        {
            if (!nodes.TryGetValue(anchorNames[i], out Transform anchor) || anchor == null) continue;
            anchor.rotation = aircraft.transform.rotation;
            UnitPart part = anchor.GetComponentInParent<UnitPart>(true);
            if (part == null) part = aircraft.GetComponent<UnitPart>();

            hardpoints.Add(new Hardpoint
            {
                transform = anchor,
                part = part,
                bayDoors = doors,
                doorOpenDuration = 1.10f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
            anchorAccumulator.Add(anchor);
        }
        if (hardpoints.Count == 0) return;

        var options = BuildOptions(optionKeys, findMount);
        sets.Add(new HardpointSet
        {
            name = setName,
            precludingHardpointSets = new List<byte>(),
            SymmetryWithPrev = symWithPrev,
            SymmetryName = symName,
            hardpoints = hardpoints,
            weaponOptions = options,
        });
    }

    private static void AddExternalStation(
        List<HardpointSet> sets,
        Aircraft aircraft,
        Dictionary<string, Transform> nodes,
        string setName,
        string symName,
        bool symWithPrev,
        string anchorName,
        string pylonName,
        string[] optionKeys,
        Func<string, WeaponMount> findMount,
        List<GameObject> extPylonGos,
        List<int> extSetIndices)
    {
        if (!nodes.TryGetValue(anchorName, out Transform anchor) || anchor == null) return;
        anchor.rotation = aircraft.transform.rotation;
        UnitPart part = anchor.GetComponentInParent<UnitPart>(true);
        if (part == null) part = aircraft.GetComponent<UnitPart>();

        var hp = new Hardpoint
        {
            transform = anchor,
            part = part,
            bayDoors = Array.Empty<BayDoor>(),
            doorOpenDuration = 0f,
            BuiltInWeapons = Array.Empty<Weapon>(),
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };

        if (nodes.TryGetValue(pylonName, out Transform pylonTf) && pylonTf != null)
        {
            hp.Pylon = pylonTf.GetComponent<Renderer>();
            extPylonGos.Add(pylonTf.gameObject);
            extSetIndices.Add(sets.Count);
        }

        sets.Add(new HardpointSet
        {
            name = setName,
            precludingHardpointSets = new List<byte>(),
            SymmetryWithPrev = symWithPrev,
            SymmetryName = symName,
            hardpoints = new List<Hardpoint> { hp },
            weaponOptions = BuildOptions(optionKeys, findMount),
        });
    }

    private static List<WeaponMount> BuildOptions(string[] keys, Func<string, WeaponMount> findMount)
    {
        var options = new List<WeaponMount>(keys.Length + 1) { null };
        for (int i = 0; i < keys.Length; i++)
        {
            WeaponMount m = findMount(keys[i]);
            if (m != null && !options.Contains(m)) options.Add(m);
        }
        return options;
    }

    private static void BuildPresetLoadouts(
        AircraftParameters parameters,
        List<HardpointSet> sets,
        bool hasGun,
        Func<string, WeaponMount> findInternal,
        Func<string, WeaponMount> findExternal)
    {
        if (parameters == null) return;
        WeaponMount gunMount = hasGun && sets.Count > 0 && sets[0].weaponOptions.Count > 0 ? sets[0].weaponOptions[0] : null;
        int startIdx = hasGun ? 1 : 0;

        var std = new StandardLoadout[Presets.Length];
        for (int p = 0; p < Presets.Length; p++)
        {
            var spec = Presets[p];
            var weapons = new List<Loadout.Mount>(sets.Count);
            if (hasGun) weapons.Add(Loadout.Mount.FromWeaponMountSafe(gunMount));
            for (int s = startIdx; s < sets.Count; s++)
            {
                int storeIdx = s - startIdx;
                string key = storeIdx < spec.Stores.Length ? spec.Stores[storeIdx] : null;
                Func<string, WeaponMount> resolver = storeIdx < 5 ? findInternal : findExternal;
                WeaponMount chosen = ResolvePresetOption(sets[s], key, resolver);
                weapons.Add(Loadout.Mount.FromWeaponMountSafe(chosen));
            }
            var lo = new Loadout(weapons);
            std[p] = new StandardLoadout { Name = spec.Name, loadout = lo, FuelRatio = spec.Fuel };
        }

        // AIR-DOM (index 0: clean 6x BVR + 4x IR internal, 0 external pylons) is the default player fit.
        parameters.DefaultPlayerLoadout = std[0].loadout;
        parameters.StandardLoadouts = std;
    }

    private static WeaponMount ResolvePresetOption(HardpointSet set, string key, Func<string, WeaponMount> findMount)
    {
        if (string.IsNullOrEmpty(key)) return null;
        WeaponMount found = findMount(key);
        if (found != null && set.weaponOptions != null && set.weaponOptions.Contains(found)) return found;
        // Fallback to first compatible non-null store on the station if a named variant is absent in this game build.
        if (set.weaponOptions != null)
        {
            for (int i = 0; i < set.weaponOptions.Count; i++)
                if (set.weaponOptions[i] != null) return set.weaponOptions[i];
        }
        return null;
    }
}
