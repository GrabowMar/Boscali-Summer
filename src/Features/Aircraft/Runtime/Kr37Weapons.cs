using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

internal sealed class Kr37ArmamentState : MonoBehaviour
{
    [SerializeField] private Aircraft aircraft;
    private WeaponStation dorsalStation;
    private WeaponStation gunStation;

    public int DorsalLoadedCount
    {
        get
        {
            ResolveStations();
            return dorsalStation != null ? dorsalStation.GetAmmoTotal() : 0;
        }
    }

    public int GunAmmoRemaining
    {
        get
        {
            ResolveStations();
            return gunStation != null ? gunStation.GetAmmoTotal() : 0;
        }
    }

    public string LastDorsalBlockReason { get; private set; }

    internal void SetLastDorsalBlockReason(string reason) => LastDorsalBlockReason = reason;

    private void Awake()
    {
        if (aircraft == null) aircraft = GetComponent<Aircraft>();
    }

    private void ResolveStations()
    {
        if (aircraft == null || aircraft.weaponStations == null) return;
        if (dorsalStation != null && gunStation != null) return;
        for (int i = 0; i < aircraft.weaponStations.Count; i++)
        {
            WeaponStation st = aircraft.weaponStations[i];
            if (st == null || st.WeaponInfo == null) continue;
            if (dorsalStation == null && st.WeaponInfo.shortName == "KRD-9") dorsalStation = st;
            else if (gunStation == null && !st.WeaponInfo.missile && !st.Cargo && st.WeaponInfo.boresight) gunStation = st;
        }
    }
}

/// <summary>
/// Flies the first seconds of a KRD-9 Kanyuk after its dorsal launch: unfolds the pivoting wing and holds the motor off
/// until the drone is well clear of the KR-37.
/// </summary>
internal sealed class Kr37KanyukFlight : MonoBehaviour
{
    private static readonly Dictionary<Missile, Kr37KanyukFlight> Active = new Dictionary<Missile, Kr37KanyukFlight>();

    [SerializeField] private Transform wingTransform;
    private Missile missile;
    private Vector3 launchOrigin;
    private float elapsedSinceLaunch;
    private bool wingUnfolded;
    private float wingAngleDeg = 90f;
    private bool motorLit;
    private float separationMeters;

    public float SeparationMeters => separationMeters;
    public bool MotorLit => motorLit;
    public bool WingUnfolded => wingUnfolded;
    public float WingUnfoldAngleDeg => wingAngleDeg;

    internal void BindVisuals(Transform wing)
    {
        wingTransform = wing;
        if (wingTransform != null)
            wingTransform.localEulerAngles = new Vector3(0f, 90f, 0f);
    }

    internal static bool TryGet(Missile ownerMissile, out Kr37KanyukFlight flight)
    {
        if (Active.Count == 0 || ownerMissile == null)
        {
            flight = null;
            return false;
        }
        return Active.TryGetValue(ownerMissile, out flight) && flight != null;
    }

    private void Awake()
    {
        missile = GetComponent<Missile>();
        if (missile != null) Active[missile] = this;
        if (wingTransform == null) wingTransform = FindChildRecursive(transform, "BS_KRD9_Wing");
        if (wingTransform != null) wingTransform.localEulerAngles = new Vector3(0f, 90f, 0f);
    }

    private void OnDestroy()
    {
        if (!ReferenceEquals(missile, null) && Active.TryGetValue(missile, out Kr37KanyukFlight cur) && ReferenceEquals(cur, this))
            Active.Remove(missile);
    }

    private void Start()
    {
        if (missile != null)
            launchOrigin = missile.owner != null ? missile.owner.transform.position : transform.position;
        else
            launchOrigin = transform.position;
        HoldMotors(true);
    }

    internal void StepFixedUpdate(Missile ownerMissile)
    {
        if (ownerMissile == null) return;
        missile = ownerMissile;
        elapsedSinceLaunch += Time.fixedDeltaTime;

        Vector3 carrierPos = ownerMissile.owner != null ? ownerMissile.owner.transform.position : launchOrigin;
        separationMeters = Vector3.Distance(ownerMissile.transform.position, carrierPos);

        // Smoothly pivot BS_KRD9_Wing from 90 deg stowed to 0 deg deployed starting at T+0.45 s.
        wingUnfolded = Kr37Domain.IsKrd9WingUnfolded(elapsedSinceLaunch);
        wingAngleDeg = Kr37Domain.ComputeKrd9WingStowDeg(elapsedSinceLaunch);
        if (wingTransform != null)
            wingTransform.localEulerAngles = new Vector3(0f, wingAngleDeg, 0f);

        // Hold turbojet ignition until safe >= 8.0 m clearance above carrier lift-jet louvres.
        if (!motorLit)
        {
            if (Kr37Domain.ShouldIgniteKrd9Motor(separationMeters))
            {
                motorLit = true;
                HoldMotors(false);
            }
            else
            {
                HoldMotors(true);
            }
        }
    }

    private void HoldMotors(bool hold)
    {
        if (missile == null || GameRefs.NativeCore.MissileMotorsGetter == null || GameRefs.NativeCore.MissileMotorDelayTimerRef == null)
            return;
        Array motors = GameRefs.NativeCore.MissileMotorsGetter(missile);
        if (motors == null) return;
        for (int i = 0; i < motors.Length; i++)
        {
            object motor = motors.GetValue(i);
            if (motor == null) continue;
            if (hold)
            {
                GameRefs.NativeCore.MissileMotorDelayTimerRef(motor) = 0.25f;
                if (GameRefs.NativeCore.MissileMotorActivatedRef != null)
                    GameRefs.NativeCore.MissileMotorActivatedRef(motor) = false;
            }
            else
            {
                GameRefs.NativeCore.MissileMotorDelayTimerRef(motor) = 0f;
            }
        }
    }

    private static Transform FindChildRecursive(Transform root, string targetName)
    {
        if (root == null) return null;
        if (root.name == targetName) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform found = FindChildRecursive(root.GetChild(i), targetName);
            if (found != null) return found;
        }
        return null;
    }
}

/// <summary>
/// Builds and registers the KR-37's own stores from game donors: the KRD-9 Kanyuk loitering missile, its dorsal bay mount
/// and the 30 mm keel cannon mount.
/// </summary>
internal static class Kr37Krd9Store
{
    internal const int Krd9PrefabHash = 0x42534B39;
    private const string DonorMissileKey = "AGM1";
    private const string DonorMountKey = "AGM1_single";

    private static GameObject krd9PrefabHolder;
    private static GameObject krd9UnitPrefab;
    private static GameObject krd9MountPrefab;
    private static GameObject gunMountPrefab;
    private static MissileDefinition krd9Def;
    private static WeaponInfo krd9Info;
    private static WeaponInfo gun30Info;
    private static WeaponMount krd9Mount;
    private static WeaponMount gun30Mount;
    private static NetworkManagerNuclearOption registeredMgr;

    internal static MissileDefinition Definition => krd9Def;
    internal static WeaponMount DorsalMount => krd9Mount;
    internal static WeaponMount GunMount => gun30Mount;
    internal static WeaponMount SourceGunPrefabMount => sourceGunPrefabMount;
    internal const string GunMountJsonKey = "BS_KR37_Gun30mm_Internal";
    private static WeaponMount sourceGunPrefabMount;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        if (krd9Def != null) encyclopedia.missiles.Remove(krd9Def);
        encyclopedia.missiles.RemoveAll(m => m != null && m.jsonKey == Kr37Domain.Krd9JsonKey);
        if (krd9Mount != null) encyclopedia.weaponMounts.Remove(krd9Mount);
        encyclopedia.weaponMounts.RemoveAll(m => m != null && (m.jsonKey == Kr37Domain.Krd9MountJsonKey || m.jsonKey == GunMountJsonKey));
        if (gun30Mount != null) encyclopedia.weaponMounts.Remove(gun30Mount);
    }

    internal static void EnsureBuilt(Encyclopedia encyclopedia, Aircraft donorAircraft)
    {
        if (encyclopedia == null || krd9Def != null && krd9Mount != null) return;
        if (!Encyclopedia.Lookup.TryGetValue(DonorMissileKey, out UnitDefinition baseDef) || !(baseDef is MissileDefinition donorMsl) || donorMsl.unitPrefab == null)
            return;

        WeaponMount donorMount = FindMount(encyclopedia.weaponMounts, DonorMountKey);
        if (donorMount == null || donorMount.prefab == null) return;

        if (krd9PrefabHolder == null)
        {
            krd9PrefabHolder = new GameObject("Kr37Krd9PrefabHolder");
            krd9PrefabHolder.transform.SetParent(AirframePrefabBank.Root, false);
        }

        // 1) Build KRD-9 flying missile prefab.
        krd9UnitPrefab = Object.Instantiate(donorMsl.unitPrefab, krd9PrefabHolder.transform, false);
        krd9UnitPrefab.name = Kr37Domain.Krd9JsonKey;
        NetworkIdentity mslId = krd9UnitPrefab.GetComponent<NetworkIdentity>();
        if (mslId != null) mslId.PrefabHash = Krd9PrefabHash;

        GameObject artPrefab = Kr37Visuals.LoadKrd9Prefab();
        Material krd9Skin = Kr37Visuals.BuildKrd9SkinMaterial(donorAircraft);
        Transform wingTf = AttachKrd9Visuals(krd9UnitPrefab.transform, artPrefab, krd9Skin, hideOld: true);

        Missile missile = krd9UnitPrefab.GetComponent<Missile>();
        krd9Info = Object.Instantiate(missile.GetWeaponInfo());
        krd9Info.name = "Info_" + Kr37Domain.Krd9JsonKey;
        krd9Info.weaponName = Kr37Domain.Krd9UnitName;
        krd9Info.shortName = "KRD-9";
        krd9Info.description =
            "Dorsal-launched autonomous loitering munition (140 kg, 20 kg warhead, 110-140 m/s, IIR seeker). " +
            "Cold-ejected 12 m/s upward; pivoting wing unfolds at T+0.45 s; turbojet ignites above 8.0 m clearance.";
        krd9Info.massPerRound = Kr37Domain.Krd9MassKg;
        krd9Info.blastDamage = 34f;
        krd9Info.pierceDamage = 28f;
        krd9Info.missile = true;
        krd9Info.boresight = false;
        krd9Info.overHorizon = true;
        krd9Info.useWeaponDoors = true;
        krd9Info.targetRequirements = new TargetRequirements { maxRange = 45000f, minRange = 400f, maxAltitude = 14000f };
        krd9Info.weaponPrefab = krd9UnitPrefab;

        krd9Def = Object.Instantiate(donorMsl);
        krd9Def.name = krd9Def.jsonKey = Kr37Domain.Krd9JsonKey;
        krd9Def.WorkshopTag = Kr37Domain.Krd9JsonKey;
        krd9Def.unitName = Kr37Domain.Krd9UnitName;
        krd9Def.code = "KRD-9";
        krd9Def.mass = Kr37Domain.Krd9MassKg;
        krd9Def.unitPrefab = krd9UnitPrefab;

        missile.definition = krd9Def;
        missile.info = krd9Info;
        missile.mass = Kr37Domain.Krd9MassKg;
        missile.blastYield = 34f;
        missile.pierceDamage = 28f;

        if (missile.motors != null && missile.motors.Length > 0 && missile.motors[0] != null)
        {
            Missile.Motor motor = missile.motors[0];
            motor.thrust = 1450f;
            motor.topSpeed = Kr37Domain.Krd9DashSpeedMs;
            motor.burnTime = 480f;
            motor.fuelMass = 26f;
            motor.delayTimer = 0.35f;
        }

        IRSeeker ir = krd9UnitPrefab.GetComponentInChildren<IRSeeker>(true);
        if (ir != null)
        {
            ir.topSpeed = Kr37Domain.Krd9DashSpeedMs;
            // 0.35 split rejection into a base plus a late ramp; keep the KRD-9's flat 0.85.
            ir.flareRejectionBase = 0.85f;
            ir.flareRejectionExtra = 0f;
            ir.tangibleDelay = 0.45f;
        }

        Kr37KanyukFlight flight = krd9UnitPrefab.GetComponent<Kr37KanyukFlight>();
        if (flight == null) flight = krd9UnitPrefab.AddComponent<Kr37KanyukFlight>();
        flight.BindVisuals(wingTf);

        // 2) Build dorsal WeaponMount prefab using RailDirection.Up and 12 m/s impulse.
        krd9MountPrefab = Object.Instantiate(donorMount.prefab, krd9PrefabHolder.transform, false);
        krd9MountPrefab.name = Kr37Domain.Krd9MountJsonKey + "_Prefab";
        Transform stowedWing = AttachKrd9Visuals(krd9MountPrefab.transform, artPrefab, krd9Skin, hideOld: true);
        if (stowedWing != null) stowedWing.localEulerAngles = new Vector3(0f, 90f, 0f);
        // The hidden AGM-1 shapes would spark and deflect rounds in the bay cells; the DorsalBay collider covers the stowed store.
        // The flying missile prefab keeps its collider, so the launched KRD-9 can still be shot down.
        foreach (Collider c in krd9MountPrefab.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        MountedMissile mm = krd9MountPrefab.GetComponentInChildren<MountedMissile>(true);
        if (mm != null)
        {
            mm.info = krd9Info;
            GameRefs.AircraftRefs.MountedMissileRailDirection?.SetValue(mm, MountedMissile.RailDirection.Up);
            GameRefs.AircraftRefs.MountedMissileRailVector?.SetValue(mm, Vector3.up);
            GameRefs.AircraftRefs.MountedMissileRailSpeed?.SetValue(mm, Kr37Domain.DorsalEjectionImpulseMs);
            GameRefs.AircraftRefs.MountedMissileRailLength?.SetValue(mm, 1.6f);
            GameRefs.AircraftRefs.MountedMissileRailDelay?.SetValue(mm, 0.25f);
            GameRefs.AircraftRefs.MountedMissileDoorOpenDuration?.SetValue(mm, 0.6f);
        }

        krd9Mount = Object.Instantiate(donorMount);
        krd9Mount.name = krd9Mount.jsonKey = Kr37Domain.Krd9MountJsonKey;
        krd9Mount.mountName = Kr37Domain.Krd9UnitName;
        krd9Mount.info = krd9Info;
        krd9Mount.prefab = krd9MountPrefab;
        krd9Mount.mass = Kr37Domain.Krd9MassKg;
        krd9Mount.emptyMass = 12f;
        krd9Mount.ammo = 1;
        krd9Mount.missileBay = true;
        krd9Mount.drag = 0f;
        krd9Mount.emptyDrag = 0f;
        krd9Mount.RCS = 0f;
        krd9Mount.emptyRCS = 0f;
        krd9Mount.Initialize();

        // 3) Build internal 30mm 6-barrel keel cannon WeaponMount (500 rounds, no external hanging pod prefab).
        WeaponMount baseGunMount = FindMount(encyclopedia.weaponMounts, "gun_20mm_internal_500");
        if (baseGunMount == null) baseGunMount = FindMount(encyclopedia.weaponMounts, "gun_27mm_internal");
        if (baseGunMount == null) baseGunMount = FindMount(encyclopedia.weaponMounts, "gun_30mm_rotary_pod");
        sourceGunPrefabMount = FindMount(encyclopedia.weaponMounts, "gun_30mm_rotary_pod");
        if (sourceGunPrefabMount == null || sourceGunPrefabMount.prefab == null || sourceGunPrefabMount.prefab.GetComponentInChildren<Gun>(true) == null)
            sourceGunPrefabMount = baseGunMount;
        WeaponMount ref30Info = FindMount(encyclopedia.weaponMounts, "gun_30mm_rotary_pod");
        if (baseGunMount != null)
        {
            WeaponInfo srcInfo = ref30Info != null && ref30Info.info != null ? ref30Info.info : baseGunMount.info;
            gun30Info = srcInfo != null ? Object.Instantiate(srcInfo) : null;
            if (gun30Info != null)
            {
                gun30Info.name = "Info_" + GunMountJsonKey;
                gun30Info.weaponName = "30mm GSh-6-30 Rotary Cannon";
                gun30Info.shortName = "30mm";
                gun30Info.description =
                    "Internal six-barrel 30 mm rotary cannon in the starboard keel. 1800 rounds per minute, " +
                    "500 rounds (420 kg).";
                gun30Info.massPerRound = 0.84f;
                gun30Info.boresight = true;
                gun30Info.missile = false;
            }
            gunMountPrefab = new GameObject(GunMountJsonKey + "_Prefab");
            gunMountPrefab.transform.SetParent(krd9PrefabHolder.transform, false);

            gun30Mount = Object.Instantiate(baseGunMount);
            gun30Mount.name = gun30Mount.jsonKey = GunMountJsonKey;
            gun30Mount.mountName = "30mm GSh-6-30";
            if (gun30Info != null) gun30Mount.info = gun30Info;
            gun30Mount.prefab = gunMountPrefab;
            gun30Mount.ammo = Kr37Domain.CannonAmmoRounds;
            gun30Mount.GunAmmo = true;
            gun30Mount.emptyMass = 0f;
            gun30Mount.mass = Kr37Domain.CannonAmmoRounds * 0.84f;
            gun30Mount.emptyDrag = 0f;
            gun30Mount.drag = 0f;
            gun30Mount.emptyRCS = 0f;
            gun30Mount.RCS = 0f;
            gun30Mount.Initialize();
        }
    }

    internal static void RegisterInEncyclopedia(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null || krd9Def == null || krd9Mount == null) return;

        if (!encyclopedia.missiles.Contains(krd9Def)) encyclopedia.missiles.Add(krd9Def);
        if (!encyclopedia.IndexLookup.Contains(krd9Def))
        {
            ((INetworkDefinition)krd9Def).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(krd9Def);
        }
        Encyclopedia.Lookup[Kr37Domain.Krd9JsonKey] = krd9Def;

        if (!encyclopedia.weaponMounts.Contains(krd9Mount)) encyclopedia.weaponMounts.Add(krd9Mount);
        if (!encyclopedia.IndexLookup.Contains(krd9Mount))
        {
            ((INetworkDefinition)krd9Mount).LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(krd9Mount);
        }
        Encyclopedia.WeaponLookup[Kr37Domain.Krd9MountJsonKey] = krd9Mount;

        if (gun30Mount != null)
        {
            if (!encyclopedia.weaponMounts.Contains(gun30Mount)) encyclopedia.weaponMounts.Add(gun30Mount);
            if (!encyclopedia.IndexLookup.Contains(gun30Mount))
            {
                ((INetworkDefinition)gun30Mount).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(gun30Mount);
            }
            Encyclopedia.WeaponLookup[GunMountJsonKey] = gun30Mount;
        }

        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        if (manager != null && manager.ClientObjectManager != null && registeredMgr != manager && krd9UnitPrefab != null)
        {
            manager.ClientObjectManager.RegisterPrefab(krd9UnitPrefab.GetComponent<NetworkIdentity>());
            registeredMgr = manager;
        }
    }

    internal static void Reset(Encyclopedia encyclopedia)
    {
        // Reverse of RegisterInEncyclopedia, so trailing IndexLookup slots are trimmed rather than nulled.
        AirframePrefabBank.DropNetworkIndex(encyclopedia, gun30Mount);
        AirframePrefabBank.DropNetworkIndex(encyclopedia, krd9Mount);
        AirframePrefabBank.DropNetworkIndex(encyclopedia, krd9Def);
        if (krd9Def != null) Encyclopedia.Lookup.Remove(Kr37Domain.Krd9JsonKey);
        if (krd9Mount != null) Encyclopedia.WeaponLookup.Remove(Kr37Domain.Krd9MountJsonKey);
        if (gun30Mount != null) Encyclopedia.WeaponLookup.Remove(GunMountJsonKey);
        if (registeredMgr != null && registeredMgr.ClientObjectManager != null && krd9UnitPrefab != null)
        {
            NetworkIdentity id = krd9UnitPrefab.GetComponent<NetworkIdentity>();
            if (id != null) registeredMgr.ClientObjectManager.UnregisterPrefab(id);
        }
        registeredMgr = null;
        if (gun30Info != null) { Object.Destroy(gun30Info); gun30Info = null; }
        if (gun30Mount != null) { Object.Destroy(gun30Mount); gun30Mount = null; }
        if (krd9Info != null) { Object.Destroy(krd9Info); krd9Info = null; }
        if (krd9Def != null) { Object.Destroy(krd9Def); krd9Def = null; }
        if (krd9Mount != null) { Object.Destroy(krd9Mount); krd9Mount = null; }
        if (krd9PrefabHolder != null) { Object.Destroy(krd9PrefabHolder); krd9PrefabHolder = null; }
        krd9UnitPrefab = null;
        krd9MountPrefab = null;
        gunMountPrefab = null;
    }

    private static Transform AttachKrd9Visuals(Transform parent, GameObject artPrefab, Material skinMat, bool hideOld)
    {
        if (hideOld)
        {
            foreach (Renderer r in parent.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;
        }
        if (artPrefab == null) return null;
        GameObject art = Object.Instantiate(artPrefab, parent, false);
        art.name = "KR37_KRD9_Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        if (skinMat != null)
        {
            foreach (Renderer r in art.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null || r.name.EndsWith("_Collider", StringComparison.Ordinal)) continue;
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("KR37_Skin", StringComparison.Ordinal))
                    r.sharedMaterial = skinMat;
            }
        }
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);
        Transform wing = null;
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == "BS_KRD9_Wing") { wing = t; break; }
        return wing;
    }

    private static WeaponMount FindMount(List<WeaponMount> mounts, string key)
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
/// Lays out the KR-37's hardpoints: keel gun, dorsal KRD-9 bay and wing, nacelle and keel stations, with the stores each
/// may carry and the preset loadouts such as MOLOT and GRAD.
/// </summary>
internal static class Kr37Weapons
{
    private static readonly string[] StationNames =
    {
        "Port wingtip rail (ST1)",
        "Port outer wing (ST2)",
        "Port inner wing (ST3)",
        "Port intake nacelle (ST4)",
        "Aft keel port (ST5)",
        "Aft keel stbd (ST6)",
        "Stbd intake nacelle (ST7)",
        "Stbd inner wing (ST8)",
        "Stbd outer wing (ST9)",
        "Stbd wingtip rail (ST10)",
    };

    private static readonly string[] StationGroups =
    {
        "Wingtip rails", "Outer wing", "Inner wing", "Nacelle wet", "Keel aft",
        "Keel aft", "Nacelle wet", "Inner wing", "Outer wing", "Wingtip rails",
    };

    private static readonly string[] WingtipOptions = { "AAM1_single", "IRMS1_single", "AAM2_single" };
    private static readonly string[] OuterWingOptions =
    {
        "AGM1_quad", "AGM1_double", "RocketPod1_single", "Rocket2_4Pod", "bomb_250_glide_single",
        "bomb_500_single", "AAM1_double", "IRMS1_double", "ECMPod1", "JammingPod1",
    };
    private static readonly string[] InnerWingOptions =
    {
        "AGM_heavy_single", "AGM1_triple", "ARM1_single", "RocketPod1_triple", "Rocket2_4Podx3",
        "bomb_500_glide_single", "bomb_glide1_single", "bomb_penetrator1", "bomb_cluster1_single",
        "FuelContainer3x1", "FuelContainer2x1", "AAM3_single",
    };
    private static readonly string[] NacelleOptions =
    {
        "AGM_heavy_single", "AGM1_quad", "ARM1_single", "ARM2_single",
        "bomb_500_glide_single", "bomb_glide1_single", "bomb_cluster1_single", "bomb_penetrator1",
        "FuelContainer3x1", "ECMPod1",
    };
    private static readonly string[] KeelOptions =
    {
        "bomb_500_single", "bomb_500_glide_single", "bomb_cluster1_single", "bomb_250_glide_single", "AGM1_double",
    };

    private static readonly (string Name, float Fuel, string[] Stores)[] Presets =
    {
        ("MOLOT", 1.00f, new[]
        {
            "AAM1_single", "AGM1_quad", "AGM_heavy_single", "AGM_heavy_single", "bomb_500_single",
            "bomb_500_single", "AGM_heavy_single", "AGM_heavy_single", "AGM1_quad", "AAM1_single",
        }),
        // The game disables bomb_cluster1_single, so the loadout screen would leave ST4-ST7 empty.
        ("GRAD", 1.00f, new[]
        {
            "AAM1_single", "RocketPod1_single", "RocketPod1_triple", "bomb_500_glide_single", "bomb_500_single",
            "bomb_500_single", "bomb_500_glide_single", "RocketPod1_triple", "RocketPod1_single", "AAM1_single",
        }),
        ("SHILO", 1.00f, new[]
        {
            "AAM1_single", null, "ARM1_single", "ARM1_single", null,
            null, "ARM1_single", "ARM1_single", null, "AAM1_single",
        }),
        ("KUVALDA", 1.00f, new[]
        {
            "AAM1_single", "bomb_500_single", "bomb_glide1_single", "bomb_glide1_single", null,
            null, "bomb_glide1_single", "bomb_glide1_single", "bomb_500_single", "AAM1_single",
        }),
        ("VAL", Kr37Domain.ValPresetFuelRatio, new[]
        {
            "AAM1_single", "RocketPod1_single", null, null, null,
            null, null, null, "RocketPod1_single", "AAM1_single",
        }),
    };

    internal static void Refit(
        Aircraft aircraft,
        AircraftParameters parameters,
        Dictionary<string, Transform> nodes,
        List<WeaponMount> mounts)
    {
        if (aircraft == null || aircraft.weaponManager == null) return;

        WeaponMount Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < mounts.Count; i++)
            {
                WeaponMount m = mounts[i];
                if (m != null && (m.jsonKey == key || m.name == key)) return m;
            }
            return null;
        }

        // Disable donor hardpoint weapons first, keeping the 1st rotary Gun component to refit onto the starboard keel gun pod.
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
                    {
                        if (w != null && w != donorGun) w.enabled = false;
                    }
                }
            }
        }

        var sets = new List<HardpointSet>(12);

        // 1) Internal 30mm 6-barrel cannon on starboard keel (BS_KR37_GunPod, 500 rds, spinning GunBarrels).
        HardpointSet gunSet = BuildKeelGun(aircraft, donorGun, nodes, Find);
        if (gunSet != null) sets.Add(gunSet);

        // 2) All three dorsal rows belong to one loadout set.
        HardpointSet dorsalSet = BuildDorsalBay(aircraft, nodes);
        if (dorsalSet != null) sets.Add(dorsalSet);

        // 3) 10 external stations (Hardpoint_ST1..ST10).
        int externalStartIndex = sets.Count;
        for (int i = 0; i < Kr37Domain.ExternalHardpointNames.Length; i++)
        {
            string hpName = Kr37Domain.ExternalHardpointNames[i];
            if (!nodes.TryGetValue(hpName, out Transform anchor) || anchor == null) continue;
            anchor.rotation = aircraft.transform.rotation;

            var hp = new Hardpoint
            {
                transform = anchor,
                part = anchor.GetComponentInParent<UnitPart>(true),
                bayDoors = Array.Empty<BayDoor>(),
                doorOpenDuration = 0f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
            string stCode = "BS_KR37_Pylon_ST" + (i + 1);
            if (nodes.TryGetValue(stCode, out Transform pylonTf) && pylonTf != null)
                hp.Pylon = pylonTf.GetComponent<Renderer>();

            string[] optionKeys = OptionsForStation(i);
            var options = new List<WeaponMount>(optionKeys.Length + 1) { null };
            for (int k = 0; k < optionKeys.Length; k++)
            {
                WeaponMount m = Find(optionKeys[k]);
                if (m != null) options.Add(m);
            }

            sets.Add(new HardpointSet
            {
                name = StationNames[i],
                precludingHardpointSets = new List<byte>(),
                // The game can only pair a set with the one before it: ST5/ST6 are the one mirror pair side by side.
                SymmetryWithPrev = i == 5 && sets.Count > externalStartIndex,
                SymmetryName = StationGroups[i],
                hardpoints = new List<Hardpoint> { hp },
                weaponOptions = options,
            });
        }

        aircraft.weaponManager.hardpointSets = sets.ToArray();
        aircraft.gameObject.AddComponent<Kr37ArmamentState>();

        BuildPresetLoadouts(parameters, sets, gunSet != null, dorsalSet != null, Find);
    }

    private static HardpointSet BuildKeelGun(
        Aircraft aircraft,
        Gun donorGun,
        Dictionary<string, Transform> nodes,
        Func<string, WeaponMount> findMount)
    {
        if (!nodes.TryGetValue("GunPosition", out Transform gunPos) || gunPos == null)
        {
            Transform gunPod = nodes.TryGetValue("BS_KR37_GunPod", out Transform gp) ? gp : aircraft.transform;
            var created = new GameObject("GunPosition");
            created.transform.SetParent(gunPod, false);
            gunPos = created.transform;
        }
        gunPos.rotation = aircraft.transform.rotation;

        WeaponMount gunMount = Kr37Krd9Store.GunMount;
        if (gunMount == null) gunMount = findMount("gun_20mm_internal_500");
        if (gunMount == null) gunMount = findMount("gun_27mm_internal");
        if (gunMount == null) gunMount = findMount("gun_30mm_rotary_pod");

        if (donorGun == null)
        {
            WeaponMount prefabSrc = Kr37Krd9Store.SourceGunPrefabMount;
            if (prefabSrc == null) prefabSrc = gunMount;
            if (prefabSrc != null && prefabSrc.prefab != null)
            {
                GameObject gunHost = Object.Instantiate(prefabSrc.prefab, gunPos, false);
                gunHost.name = "BS_KR37_KeelGun";
                foreach (Renderer r in gunHost.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
                foreach (Collider c in gunHost.GetComponentsInChildren<Collider>(true))
                    if (c != null) Object.DestroyImmediate(c);
                donorGun = gunHost.GetComponentInChildren<Gun>(true);
            }
        }
        if (donorGun == null) return null;

        UnitPart gunPart = gunPos.GetComponentInParent<UnitPart>(true);
        if (gunPart == null) gunPart = aircraft.GetComponent<UnitPart>();

        donorGun.transform.SetParent(gunPos, false);
        donorGun.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        donorGun.attachedUnit = aircraft;
        donorGun.ammo = Kr37Domain.CannonAmmoRounds;
        donorGun.magazineCapacity = Kr37Domain.CannonAmmoRounds;
        donorGun.magazines = 0;
        donorGun.maxMagazines = 0;
        donorGun.fireRate = 1800f;
        donorGun.muzzles = new[] { gunPos };
        if (nodes.TryGetValue("BS_KR37_GunBarrels", out Transform barrels) && barrels != null)
        {
            donorGun.spinTransform = barrels;
            donorGun.spinRate = 1500f;
        }

        if (gunMount != null && gunMount.info != null) donorGun.info = gunMount.info;

        var hp = new Hardpoint
        {
            transform = gunPos,
            part = gunPart,
            bayDoors = Array.Empty<BayDoor>(),
            BuiltInWeapons = new Weapon[] { donorGun },
            BuiltInTurrets = Array.Empty<Turret>(),
            pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
        };
        donorGun.hardpoint = hp;

        return new HardpointSet
        {
            name = "30mm Keel Cannon",
            precludingHardpointSets = new List<byte>(),
            SymmetryWithPrev = false,
            SymmetryName = "Internal gun",
            hardpoints = new List<Hardpoint> { hp },
            weaponOptions = gunMount != null ? new List<WeaponMount> { gunMount } : new List<WeaponMount>(),
        };
    }

    private static HardpointSet BuildDorsalBay(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        WeaponMount krd9Mount = Kr37Krd9Store.DorsalMount;
        var hardpoints = new List<Hardpoint>(Kr37Domain.DorsalCellCount);
        for (int i = 0; i < Kr37Domain.DorsalCellCount; i++)
        {
            string hpName = "Hardpoint_D" + (i + 1);
            if (!nodes.TryGetValue(hpName, out Transform anchor) || anchor == null) continue;
            anchor.rotation = aircraft.transform.rotation;

            // Hide static stowed proxy mesh so live MountedMissile models do not overlap when loaded.
            if (nodes.TryGetValue("BS_KR37_KRD9_Stowed_" + (i + 1), out Transform proxy) && proxy != null)
            {
                foreach (Renderer r in proxy.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
            }

            BayDoor[] doors = Array.Empty<BayDoor>();
            string hatchName = "BS_KR37_DorsalHatch_" + (i + 1);
            if (nodes.TryGetValue(hatchName, out Transform hatch) && hatch != null)
            {
                BayDoor bd = hatch.gameObject.GetComponent<BayDoor>();
                if (bd == null) bd = hatch.gameObject.AddComponent<BayDoor>();
                bd.hingeAngle = (i % 4) < 2 ? -95f : 95f;
                bd.openSpeed = 3.2f;
                bd.closeSpeed = 2.0f;
                doors = new[] { bd };
            }

            hardpoints.Add(new Hardpoint
            {
                transform = anchor,
                part = anchor.GetComponentInParent<UnitPart>(true),
                bayDoors = doors,
                doorOpenDuration = 0.6f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            });
        }
        if (hardpoints.Count == 0 || krd9Mount == null) return null;

        return new HardpointSet
        {
            name = $"Dorsal KRD-9 Bay (D1-D{hardpoints.Count})",
            precludingHardpointSets = new List<byte>(),
            SymmetryWithPrev = false,
            SymmetryName = "Dorsal VLS",
            hardpoints = hardpoints,
            weaponOptions = new List<WeaponMount> { null, krd9Mount },
        };
    }

    private static void BuildPresetLoadouts(
        AircraftParameters parameters,
        List<HardpointSet> sets,
        bool hasGun,
        bool hasDorsal,
        Func<string, WeaponMount> findMount)
    {
        if (parameters == null) return;
        WeaponMount gunMount = hasGun ? (sets[0].weaponOptions.Count > 0 ? sets[0].weaponOptions[0] : null) : null;
        WeaponMount krd9Mount = Kr37Krd9Store.DorsalMount;
        int externalStart = (hasGun ? 1 : 0) + (hasDorsal ? 1 : 0);

        var std = new StandardLoadout[Presets.Length];
        for (int p = 0; p < Presets.Length; p++)
        {
            var spec = Presets[p];
            var weapons = new List<Loadout.Mount>(sets.Count);
            if (hasGun) weapons.Add(Loadout.Mount.FromWeaponMountSafe(gunMount));
            if (hasDorsal) weapons.Add(Loadout.Mount.FromWeaponMountSafe(krd9Mount));
            for (int s = externalStart; s < sets.Count; s++)
            {
                int extIdx = s - externalStart;
                string key = extIdx < spec.Stores.Length ? spec.Stores[extIdx] : null;
                weapons.Add(Loadout.Mount.FromWeaponMountSafe(findMount(key)));
            }
            var lo = new Loadout(weapons);
            std[p] = new StandardLoadout { Name = spec.Name, loadout = lo, FuelRatio = spec.Fuel };
        }
        // GRAD stays the default player fit (it was loadouts[1] before 0.35).
        parameters.DefaultPlayerLoadout = std[1].loadout;
        parameters.StandardLoadouts = std;
    }

    private static string[] OptionsForStation(int idx)
    {
        switch (idx)
        {
            case 0:
            case 9:
                return WingtipOptions;
            case 1:
            case 8:
                return OuterWingOptions;
            case 2:
            case 7:
                return InnerWingOptions;
            case 3:
            case 6:
                return NacelleOptions;
            default:
                return KeelOptions;
        }
    }
}
