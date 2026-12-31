using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Deterministically clones vanilla UGV1_grenade into Q-UGV-4 Fenrir (VG_Fenrir) with zero added NetworkBehaviours
/// plus clones a compact micro-ATGM (VG_FenrirAT) for its dorsal RWS pod.
/// </summary>
internal static class FenrirVehicleStore
{
    private const string VehicleDonorKey = "UGV1_grenade";
    private const string HmgInfoName = "WI_VG_FenrirHmg";
    private const string FenrirName = "Q-UGV-4 Fenrir";
    private const string FenrirDescription =
        "Air-droppable armed quadruped scout. Carries a stabilized 12.7 mm RWS, two AT-145 micro-ATGMs, " +
        "a 3.5 km optical tracker, and an automatic 2.5 km laser designator. Cannot capture airbases.";
    private const string AtgmName = "AT-145 Micro-ATGM";
    private const string AtgmDescription = "Compact dorsal micro-ATGM launched by Q-UGV-4 Fenrir against armor, SAMs, and light vessels out to 2.2 km.";

    private static readonly string[] AtgmDonorKeys = { "AGM1", "ATGM1", "ATGM", "AGM_heavy" };
    private static readonly string[] DonorWheelNames = { "axle1", "axle2", "axle3" };

    private static VehicleDefinition vehicleDefinition;
    private static GameObject vehiclePrefab;
    private static WeaponInfo hmgInfo;

    private static MissileDefinition atgmDefinition;
    private static GameObject atgmPrefab;
    private static WeaponInfo atgmInfo;

    private static ClientObjectManager registeredWith;
    private static Sprite cachedVehicleIcon;
    private static bool iconAttempted;
    private static bool failed;

    internal static VehicleDefinition VehicleDefinition => vehicleDefinition;
    internal static MissileDefinition AtgmDefinition => atgmDefinition;

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (encyclopedia == null) return;
        encyclopedia.vehicles.RemoveAll(v => v != null && v.jsonKey == VanguardKeys.Fenrir);
        encyclopedia.missiles.RemoveAll(m => m != null && m.jsonKey == VanguardKeys.FenrirAt);
    }

    internal static void Register(Encyclopedia encyclopedia)
    {
        if (!ContentPack.Present || encyclopedia == null || Encyclopedia.Lookup == null || failed) return;
        try
        {
            if (atgmDefinition == null) BuildAtgm(encyclopedia);
            if (atgmDefinition != null) RuntimeStores.AppendMissile(atgmDefinition, encyclopedia);

            if (vehicleDefinition == null) BuildFenrir(encyclopedia);
            if (vehicleDefinition != null) RuntimeStores.AppendVehicle(vehicleDefinition, encyclopedia);

            EnsureRegistered(false);
        }
        catch (Exception error)
        {
            failed = true;
            PatchGuard.Report("Vanguard.FenrirVehicleStore.Register", error);
        }
    }

    internal static void EnsureRegistered(bool byGame)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null) return;
        if (byGame)
        {
            Encyclopedia e = GameAccess.EncyclopediaOrNull;
            if (e != null &&
                (vehicleDefinition == null || e.vehicles.Contains(vehicleDefinition)) &&
                (atgmDefinition == null || e.missiles.Contains(atgmDefinition)))
                registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        if (atgmPrefab != null && atgmPrefab.TryGetComponent(out NetworkIdentity atId))
            objects.RegisterPrefab(atId);
        if (vehiclePrefab != null && vehiclePrefab.TryGetComponent(out NetworkIdentity dogId))
            objects.RegisterPrefab(dogId);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allWeaponInfos)
    {
        Sprite mapIcon = LoadFenrirMapIcon();
        if (vehicleDefinition != null)
        {
            vehicleDefinition.unitName = FenrirName;
            vehicleDefinition.description = FenrirDescription;
            vehicleDefinition.value = VanguardPrices.Vehicle(VanguardKeys.Fenrir);
            if (mapIcon != null) vehicleDefinition.mapIcon = mapIcon;
        }
        if (atgmDefinition != null)
        {
            atgmDefinition.unitName = AtgmName;
            atgmDefinition.description = AtgmDescription;
            atgmDefinition.value = VanguardPrices.Munition(VanguardKeys.FenrirAt);
        }
        if (atgmInfo != null)
        {
            atgmInfo.weaponName = AtgmName;
            atgmInfo.shortName = "AT-145";
            atgmInfo.description = AtgmDescription;
            atgmInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.FenrirAt);
        }
        if (hmgInfo != null)
        {
            hmgInfo.weaponName = "12.7mm RWS";
            hmgInfo.shortName = "12.7MM";
        }
        if (allWeaponInfos != null)
        {
            for (int i = 0; i < allWeaponInfos.Length; i++)
            {
                WeaponInfo info = allWeaponInfos[i];
                if (info == null) continue;
                if (info.name == VanguardKeys.FenrirAtInfo)
                {
                    info.weaponName = AtgmName;
                    info.shortName = "AT-145";
                    info.description = AtgmDescription;
                    info.costPerRound = VanguardPrices.Munition(VanguardKeys.FenrirAt);
                }
                else if (info.name == HmgInfoName)
                {
                    info.weaponName = "12.7mm RWS";
                    info.shortName = "12.7MM";
                }
            }
        }
        _ = encyclopedia;
    }

    internal static void Reset()
    {
        registeredWith = null;
    }

    internal static GameObject BuildPayloadModel(Transform parent, string objectName)
    {
        GameObject art = StoreArt.Spawn(StoreArt.Fenrir, parent);
        if (art != null)
        {
            art.name = objectName;
            StripRuntimeScriptsForPayload(art);
            return art;
        }
        return BuildArticulatedProxy(parent, objectName, withChassis: true);
    }

    private static void BuildAtgm(Encyclopedia encyclopedia)
    {
        MissileDefinition donor = FindAtgmDonor(encyclopedia);
        if (donor == null || donor.unitPrefab == null) return;

        atgmPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.FenrirAt);
        atgmPrefab.transform.localScale *= 0.55f;
        Missile missile = atgmPrefab.GetComponent<Missile>();
        if (missile == null)
        {
            Object.DestroyImmediate(atgmPrefab);
            atgmPrefab = null;
            return;
        }

        WeaponInfo donorInfo = missile.GetWeaponInfo();
        atgmInfo = donorInfo != null ? Object.Instantiate(donorInfo) : ScriptableObject.CreateInstance<WeaponInfo>();
        atgmInfo.name = VanguardKeys.FenrirAtInfo;
        atgmInfo.weaponName = AtgmName;
        atgmInfo.shortName = "AT-145";
        atgmInfo.description = AtgmDescription;
        atgmInfo.massPerRound = 12f;
        atgmInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.FenrirAt);
        atgmInfo.blastDamage = 14f;
        atgmInfo.pierceDamage = 260f;
        atgmInfo.armorTierEffectiveness = 3f;
        atgmInfo.missile = true;
        atgmInfo.laserGuided = false;
        atgmInfo.targetRequirements = new TargetRequirements
        {
            lineOfSight = true,
            minRange = RobodogGaitDomain.AtgmMinRangeM,
            maxRange = RobodogGaitDomain.AtgmMaxRangeM,
            maxSpeed = 90f,
            minAlignment = 45f,
        };
        atgmInfo.effectiveness = new RoleIdentity { antiSurface = 0.85f, antiRadar = 0.70f };
        atgmInfo.weaponPrefab = atgmPrefab;

        atgmDefinition = Object.Instantiate(donor);
        atgmDefinition.name = atgmDefinition.jsonKey = VanguardKeys.FenrirAt;
        atgmDefinition.unitName = AtgmName;
        atgmDefinition.description = AtgmDescription;
        atgmDefinition.value = VanguardPrices.Munition(VanguardKeys.FenrirAt);
        atgmDefinition.mass = 12f;
        atgmDefinition.length = 1.05f;
        atgmDefinition.width = 0.14f;
        atgmDefinition.height = 0.14f;
        atgmDefinition.radarSize = 0.05f;
        atgmDefinition.unitPrefab = atgmPrefab;

        missile.definition = atgmDefinition;
        missile.info = atgmInfo;
        missile.mass = 12f;
        missile.blastYield = 14f;
        missile.pierceDamage = 260f;
        missile.gLimit = 18f;
        missile.maxTurnRate = 40f;
        if (missile.motors != null)
        {
            for (int i = 0; i < missile.motors.Length; i++)
            {
                missile.motors[i].thrust = 950f;
                missile.motors[i].burnTime = 3.2f;
                missile.motors[i].fuelMass = 3.5f;
            }
        }
        if (atgmPrefab.TryGetComponent(out NetworkIdentity id)) id.PrefabHash = VanguardPrefabHashes.FenrirAt;
    }

    private static void BuildFenrir(Encyclopedia encyclopedia)
    {
        VehicleDefinition donor = FindVehicleDonor(encyclopedia);
        if (donor == null || donor.unitPrefab == null) return;

        vehiclePrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Fenrir);
        GroundVehicle gv = vehiclePrefab.GetComponent<GroundVehicle>();
        if (gv == null)
        {
            Object.DestroyImmediate(vehiclePrefab);
            vehiclePrefab = null;
            return;
        }

        // Preserve Mirage SyncVar / RPC schema bit-identically: add ZERO NetworkBehaviours to VG_Fenrir.
        if (vehiclePrefab.TryGetComponent(out NetworkIdentity id))
            id.PrefabHash = VanguardPrefabHashes.Fenrir;

        vehicleDefinition = Object.Instantiate(donor);
        vehicleDefinition.name = vehicleDefinition.jsonKey = VanguardKeys.Fenrir;
        vehicleDefinition.unitName = FenrirName;
        vehicleDefinition.bogeyName = "UGV";
        vehicleDefinition.code = "Q-UGV";
        vehicleDefinition.description = FenrirDescription;
        vehicleDefinition.value = VanguardPrices.Vehicle(VanguardKeys.Fenrir);
        vehicleDefinition.mass = RobodogGaitDomain.SpecMassKg;
        vehicleDefinition.armorTier = RobodogGaitDomain.ArmorTier;
        vehicleDefinition.damageTolerance = RobodogGaitDomain.DamageTolerance;
        vehicleDefinition.visibleRange = RobodogGaitDomain.VisibleRange;
        vehicleDefinition.radarSize = RobodogGaitDomain.RadarSize;
        vehicleDefinition.captureCapacity = 0;
        vehicleDefinition.captureStrength = 0f;
        vehicleDefinition.captureDefense = 0f;
        vehicleDefinition.length = RobodogGaitDomain.ChassisLength;
        vehicleDefinition.width = RobodogGaitDomain.ChassisWidth;
        vehicleDefinition.height = RobodogGaitDomain.RwsCrownHeight;
        vehicleDefinition.spawnOffset = new Vector3(0f, RobodogGaitDomain.StandingHipHeight, 0f);
        vehicleDefinition.roleIdentity = new RoleIdentity { antiSurface = 0.65f, antiAir = 0.35f, antiRadar = 0.50f };
        vehicleDefinition.unitPrefab = vehiclePrefab;

        Sprite mapIcon = LoadFenrirMapIcon();
        if (mapIcon != null) vehicleDefinition.mapIcon = mapIcon;

        gv.definition = vehicleDefinition;
        ConfigureGroundVehiclePhysics(gv, vehiclePrefab);
        ConfigureSensorsAndWeapons(vehiclePrefab);
        AttachFenrirVisual(vehiclePrefab);

        // Plain MonoBehaviour (NOT NetworkBehaviour) drives client-side 16-joint IK legs & registers with FenrirScoutService.
        if (vehiclePrefab.GetComponent<RobodogGaitRig>() == null)
            vehiclePrefab.AddComponent<RobodogGaitRig>();

        Debug.Log("[Vanguard] Q-UGV-4 Fenrir registered from " + donor.jsonKey + " (hash 0x" +
            VanguardPrefabHashes.Fenrir.ToString("X8") + ", zero added NetworkBehaviours)");
    }

    private static void ConfigureGroundVehiclePhysics(GroundVehicle gv, GameObject prefab)
    {
        GameRefs.GroundPathingRefs.GroundVehicleWheels?.SetValue(gv, Array.Empty<GameObject>());
        GameRefs.GroundPathingRefs.GroundVehicleTracks?.SetValue(gv, null);
        GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOnroad?.SetValue(gv, RobodogGaitDomain.TopSpeedOnroadKmh);
        GameRefs.GroundPathingRefs.GroundVehicleTopSpeedOffroad?.SetValue(gv, RobodogGaitDomain.TopSpeedOffroadKmh);
        GameRefs.GroundPathingRefs.GroundVehicleSpringRate?.SetValue(gv, RobodogGaitDomain.SpringRate);
        GameRefs.GroundPathingRefs.GroundVehicleDampingRate?.SetValue(gv, RobodogGaitDomain.DampingRate);
        GameRefs.GroundPathingRefs.GroundVehicleSuspensionTravel?.SetValue(gv, RobodogGaitDomain.SuspensionTravel);

        Rigidbody rb = prefab.GetComponent<Rigidbody>();
        if (rb != null) rb.mass = RobodogGaitDomain.SpecMassKg;

        // Scale donor UGV1_grenade UnitPart masses (3000 kg total) down to SpecMassKg (340 kg) so
        // UnitDefinition.CacheMass() / GroundVehicle.GetOrCreateJobField() match the quadruped spring rate.
        UnitPart[] parts = prefab.GetComponentsInChildren<UnitPart>(true);
        float totalPartMass = 0f;
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != null && parts[i].mass > 0f) totalPartMass += parts[i].mass;
        if (totalPartMass > 0f)
        {
            float scale = RobodogGaitDomain.SpecMassKg / totalPartMass;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null && parts[i].mass > 0f) parts[i].mass *= scale;
        }

        // Donor UGV1_grenade has two root BoxColliders: [0] disabled sling collider (toggled by AttachOrDetachSlingHook)
        // and [1] enabled live chassis hitbox. Keep [0] disabled and keep [1] enabled, sized to Fenrir's upper chassis.
        BoxCollider[] boxes = prefab.GetComponents<BoxCollider>();
        for (int i = 0; i < boxes.Length; i++)
        {
            if (i == 0)
            {
                boxes[i].size = new Vector3(RobodogGaitDomain.ChassisWidth, 1.05f, RobodogGaitDomain.ChassisLength);
                boxes[i].center = new Vector3(0f, 0.25f, 0f);
                boxes[i].enabled = false;
            }
            else if (i == 1)
            {
                boxes[i].size = new Vector3(RobodogGaitDomain.ChassisWidth, 0.72f, RobodogGaitDomain.ChassisLength);
                boxes[i].center = new Vector3(0f, 0.30f, 0f);
                boxes[i].enabled = true;
            }
            else
            {
                boxes[i].enabled = false;
            }
        }
    }

    private static void ConfigureSensorsAndWeapons(GameObject prefab)
    {
        foreach (TargetDetector detector in prefab.GetComponentsInChildren<TargetDetector>(true))
        {
            if (detector == null) continue;
            detector.visualRange = RobodogGaitDomain.OpticalSpotRangeM;
            detector.magnification = 3.5f;
            detector.shared = true;
        }

        Gun gun = prefab.GetComponentInChildren<Gun>(true);
        if (gun != null)
        {
            WeaponInfo baseInfo = gun.info;
            hmgInfo = baseInfo != null ? Object.Instantiate(baseInfo) : ScriptableObject.CreateInstance<WeaponInfo>();
            hmgInfo.name = HmgInfoName;
            hmgInfo.weaponName = "12.7mm RWS";
            hmgInfo.shortName = "12.7MM";
            hmgInfo.description = "Stabilized 12.7 mm remote weapon station for anti-drone, rotary-wing, and light-armor defense.";
            hmgInfo.muzzleVelocity = 1050f;
            hmgInfo.maxSpeed = 1050f;
            hmgInfo.pierceDamage = 24f;
            hmgInfo.blastDamage = 0.6f;
            hmgInfo.armorTierEffectiveness = 0.6f;
            hmgInfo.dragCoef = 0.35f;
            hmgInfo.fireInterval = 0.12f;
            hmgInfo.costPerRound = 0.0002f;
            hmgInfo.massPerRound = 0.045f;
            hmgInfo.gun = true;
            hmgInfo.targetRequirements = new TargetRequirements
            {
                lineOfSight = true,
                minRange = 15f,
                maxRange = RobodogGaitDomain.HmgRangeM,
                maxSpeed = 240f,
                minAlignment = 6f,
            };
            hmgInfo.effectiveness = new RoleIdentity { antiSurface = 0.45f, antiAir = 0.40f, antiMissile = 0.20f };

            gun.info = hmgInfo;
            gun.fireRate = 500f;
            gun.bulletSpread = 1.6f;
            gun.magazineCapacity = 100;
            gun.magazines = 3;
            gun.reloadTime = 6f;
            gun.bulletSelfDestruct = 2.2f;
            gun.tracerColor = new Color(1f, 0.72f, 0.28f);
            gun.tracerSize = 0.55f;
        }

        Turret turret = prefab.GetComponentInChildren<Turret>(true);
        if (turret != null)
        {
            turret.traverseRate = 120f;
            turret.elevationRate = 90f;
            turret.maxElevation = 65f;
            turret.minElevation = -15f;
            if (hmgInfo != null && turret.weaponStations != null)
            {
                for (int i = 0; i < turret.weaponStations.Length; i++)
                    if (turret.weaponStations[i] != null) turret.weaponStations[i].WeaponInfo = hmgInfo;
            }
        }
    }

    private static void AttachFenrirVisual(GameObject prefab)
    {
        Transform root = prefab.transform;
        Transform traverse = FindChildByName(root, "traverse");
        Transform barrel = traverse != null ? FindChildByName(traverse, "barrel") : null;

        if (StoreArt.Prefab(StoreArt.Fenrir) != null)
        {
            foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                if (r != null && !(r is ParticleSystemRenderer)) r.enabled = false;

            GameObject art = StoreArt.Spawn(StoreArt.Fenrir, root);
            art.name = "FenrirVisual";

            // The donor turret drives the art: put its traverse and elevation pivots on the art's ring and trunnion first.
            // Look every joint up before the yaw joint (and its children) leaves the art.
            Transform yawJoint = StoreArt.Joint(art.transform, "TurretYaw");
            Transform pitchJoint = StoreArt.Joint(art.transform, "TurretPitch");
            Transform barrelJoint = StoreArt.Joint(art.transform, "Barrel");
            if (yawJoint != null && traverse != null)
            {
                traverse.position = yawJoint.position;
                yawJoint.SetParent(traverse, true);
            }
            if (pitchJoint != null && barrel != null)
            {
                barrel.position = pitchJoint.position;
                pitchJoint.SetParent(barrel, true);
            }
            if (barrelJoint != null && barrel != null && (pitchJoint == null || !barrelJoint.IsChildOf(pitchJoint)))
                barrelJoint.SetParent(barrel, true);

            RebuildLodGroup(prefab, art.transform);
            return;
        }

        // Graceful fallback before Sprint 3 Blender art bundle lands:
        // Hide donor wheeled axles & hull clutter, compact the turret, and add a clean articulated 16-joint proxy rig.
        foreach (Transform child in prefab.GetComponentsInChildren<Transform>(true))
        {
            if (child == null) continue;
            if (Array.IndexOf(DonorWheelNames, child.name) >= 0 || child.name == "cover" || child.name == "chassis_LOD1")
            {
                foreach (Renderer r in child.GetComponentsInChildren<Renderer>(true))
                    if (r != null) r.enabled = false;
            }
        }
        MeshRenderer rootRenderer = prefab.GetComponent<MeshRenderer>();
        if (rootRenderer != null) rootRenderer.enabled = false;

        GameObject proxy = BuildArticulatedProxy(root, "FenrirVisual", withChassis: true);
        if (traverse != null) traverse.localPosition = new Vector3(0f, 0.52f, -0.05f);
        RebuildLodGroup(prefab, proxy.transform);
    }

    /// <summary>
    /// Builds a lightweight matte-charcoal articulated quadruped proxy with the exact Spec 5.3 joint hierarchy
    /// ({FL,FR,RL,RR}_{Abduct,Hip,Knee,Paw} + AntennaL/R + ChassisBody) so RobodogGaitRig exercises all 16 joints
    /// cleanly even before the Sprint 3 Blender Fenrir mesh is packed into vanguard-stores.bundle.
    /// </summary>
    private static GameObject BuildArticulatedProxy(Transform parent, string objectName, bool withChassis)
    {
        var root = new GameObject(objectName);
        if (parent != null)
        {
            root.layer = parent.gameObject.layer;
            root.transform.SetParent(parent, false);
        }

        Material darkMat = CreateProxyMaterial(new Color(0.16f, 0.17f, 0.19f, 1f), 0.35f);
        Material jointMat = CreateProxyMaterial(new Color(0.28f, 0.30f, 0.32f, 1f), 0.55f);

        var bodyGo = new GameObject("ChassisBody") { layer = root.layer };
        bodyGo.transform.SetParent(root.transform, false);
        bodyGo.transform.localPosition = new Vector3(0f, 0.10f, 0f);

        if (withChassis)
        {
            AddBox(bodyGo.transform, "HullCore", new Vector3(0f, 0.14f, 0f), new Vector3(0.56f, 0.42f, 1.48f), darkMat);
            AddBox(bodyGo.transform, "NoseSensor", new Vector3(0f, 0.16f, 0.78f), new Vector3(0.42f, 0.30f, 0.22f), jointMat);
            AddBox(bodyGo.transform, "RearPack", new Vector3(0f, 0.20f, -0.78f), new Vector3(0.48f, 0.34f, 0.24f), darkMat);
            AddBox(bodyGo.transform, "AtgmPod", new Vector3(0.22f, 0.46f, -0.25f), new Vector3(0.20f, 0.18f, 0.72f), jointMat);
        }

        // Twin rear whip antennas
        CreateAntenna(bodyGo.transform, "AntennaL", new Vector3(-0.20f, 0.35f, -0.68f), jointMat);
        CreateAntenna(bodyGo.transform, "AntennaR", new Vector3(0.20f, 0.35f, -0.68f), jointMat);

        // Four articulated legs in exact Spec 5.3 joint naming: {FL,FR,RL,RR}_{Abduct,Hip,Knee,Paw}
        CreateLegProxy(bodyGo.transform, "FL", new Vector3(-0.34f, 0.02f, 0.56f), darkMat, jointMat);
        CreateLegProxy(bodyGo.transform, "FR", new Vector3(0.34f, 0.02f, 0.56f), darkMat, jointMat);
        CreateLegProxy(bodyGo.transform, "RL", new Vector3(-0.34f, 0.02f, -0.56f), darkMat, jointMat);
        CreateLegProxy(bodyGo.transform, "RR", new Vector3(0.34f, 0.02f, -0.56f), darkMat, jointMat);

        return root;
    }

    private static void CreateAntenna(Transform parent, string name, Vector3 localPos, Material mat)
    {
        var joint = new GameObject(name) { layer = parent.gameObject.layer };
        joint.transform.SetParent(parent, false);
        joint.transform.localPosition = localPos;
        AddBox(joint.transform, name + "_Mast", new Vector3(0f, 0.32f, 0f), new Vector3(0.018f, 0.64f, 0.018f), mat);
    }

    private static void CreateLegProxy(Transform body, string prefix, Vector3 hipOffset, Material darkMat, Material jointMat)
    {
        var abduct = new GameObject(prefix + "_Abduct") { layer = body.gameObject.layer };
        abduct.transform.SetParent(body, false);
        abduct.transform.localPosition = hipOffset;

        var hip = new GameObject(prefix + "_Hip") { layer = body.gameObject.layer };
        hip.transform.SetParent(abduct.transform, false);
        hip.transform.localPosition = Vector3.zero;
        AddBox(hip.transform, prefix + "_Thigh", new Vector3(0f, -RobodogGaitDomain.ThighLength * 0.5f, 0f),
            new Vector3(0.11f, RobodogGaitDomain.ThighLength, 0.13f), darkMat);

        var knee = new GameObject(prefix + "_Knee") { layer = body.gameObject.layer };
        knee.transform.SetParent(hip.transform, false);
        knee.transform.localPosition = new Vector3(0f, -RobodogGaitDomain.ThighLength, 0f);
        AddBox(knee.transform, prefix + "_Shin", new Vector3(0f, -RobodogGaitDomain.ShinLength * 0.5f, 0f),
            new Vector3(0.08f, RobodogGaitDomain.ShinLength, 0.10f), jointMat);

        var paw = new GameObject(prefix + "_Paw") { layer = body.gameObject.layer };
        paw.transform.SetParent(knee.transform, false);
        paw.transform.localPosition = new Vector3(0f, -RobodogGaitDomain.ShinLength, 0f);
        AddBox(paw.transform, prefix + "_Pad", new Vector3(0f, -0.03f, 0.02f), new Vector3(0.12f, 0.06f, 0.18f), darkMat);
    }

    private static void AddBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = name;
        box.layer = parent.gameObject.layer;
        Collider col = box.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        box.transform.SetParent(parent, false);
        box.transform.localPosition = localPos;
        box.transform.localScale = scale;
        if (mat != null && box.TryGetComponent(out Renderer r)) r.sharedMaterial = mat;
    }

    private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
    private static readonly int SmoothnessPropId = Shader.PropertyToID("_Smoothness");

    private static Material CreateProxyMaterial(Color color, float smoothness)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { color = color };
        if (mat.HasProperty(BaseColorPropId)) mat.SetColor(BaseColorPropId, color);
        if (mat.HasProperty(SmoothnessPropId)) mat.SetFloat(SmoothnessPropId, smoothness);
        return mat;
    }

    private static void RebuildLodGroup(GameObject prefab, Transform visualRoot)
    {
        LODGroup group = prefab.GetComponent<LODGroup>();
        if (group == null || visualRoot == null) return;
        // The store art brings its far meshes along (_LOD1, _LOD2). In one level they would all be drawn on top of each other.
        var levels = new[] { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer) continue;
            int level = r.name.EndsWith("_LOD1", StringComparison.Ordinal) ? 1 : r.name.EndsWith("_LOD2", StringComparison.Ordinal) ? 2 : 0;
            levels[level].Add(r);
        }
        if (levels[0].Count == 0) return;
        // A renderer may belong to one group only, and the vehicle's own group is the one the game knows.
        foreach (LODGroup own in visualRoot.GetComponentsInChildren<LODGroup>(true))
            if (own != group) Object.DestroyImmediate(own);
        group.SetLODs(levels[1].Count > 0 && levels[2].Count > 0
            ? new[] { new LOD(0.06f, levels[0].ToArray()), new LOD(0.015f, levels[1].ToArray()), new LOD(0.002f, levels[2].ToArray()) }
            : new[] { new LOD(0.002f, levels[0].ToArray()) });
        group.RecalculateBounds();
    }

    private static void StripRuntimeScriptsForPayload(GameObject root)
    {
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (AudioSource a in root.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(a);
        foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
    }

    private static VehicleDefinition FindVehicleDonor(Encyclopedia encyclopedia)
    {
        if (Encyclopedia.Lookup.TryGetValue(VehicleDonorKey, out UnitDefinition found) && found is VehicleDefinition vd)
            return vd;
        for (int i = 0; i < encyclopedia.vehicles.Count; i++)
            if (encyclopedia.vehicles[i] != null && encyclopedia.vehicles[i].jsonKey == VehicleDonorKey)
                return encyclopedia.vehicles[i];
        return null;
    }

    private static MissileDefinition FindAtgmDonor(Encyclopedia encyclopedia)
    {
        for (int k = 0; k < AtgmDonorKeys.Length; k++)
        {
            if (Encyclopedia.Lookup.TryGetValue(AtgmDonorKeys[k], out UnitDefinition found) && found is MissileDefinition md)
                return md;
        }
        for (int i = 0; i < encyclopedia.missiles.Count; i++)
        {
            MissileDefinition m = encyclopedia.missiles[i];
            if (m != null && m.unitPrefab != null && m.jsonKey != null &&
                (m.jsonKey.StartsWith("AGM", StringComparison.Ordinal) || m.jsonKey.StartsWith("ATGM", StringComparison.Ordinal)))
                return m;
        }
        return null;
    }

    private static Transform FindChildByName(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == name) return t;
        return null;
    }

    private static Sprite LoadFenrirMapIcon()
    {
        if (iconAttempted) return cachedVehicleIcon;
        iconAttempted = true;
        cachedVehicleIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Fenrir_MapIcon.png", 100f, 256 * 1024);
        return cachedVehicleIcon;
    }
}

/// <summary>
/// Server-authoritative recon, leak-proof 2.5 km auto-lase, and 2x AT-145 micro-ATGM controller for live Q-UGV-4 Fenrir units.
/// Uses explicit registration from RobodogGaitRig (zero scene-wide scans).
/// </summary>
internal sealed class FenrirScoutService : MonoBehaviour, ISceneService
{
    private const float ScanInterval = 0.5f;

    private sealed class DogState
    {
        public FactionHQ LasedHq;
        public Unit LasedTarget;
        public uint Source;
        public int AtgmAmmo = RobodogGaitDomain.AtgmCapacity;
        public float LastAtgmAt = -99f;
    }

    private static readonly Dictionary<GroundVehicle, DogState> Active = new Dictionary<GroundVehicle, DogState>();
    private static readonly Dictionary<(FactionHQ, Unit), int> LaseRefCounts = new Dictionary<(FactionHQ, Unit), int>();
    private static readonly List<GroundVehicle> StaleDogs = new List<GroundVehicle>();
    private static readonly List<Unit> Scratch = new List<Unit>(64);
    private static readonly HashSet<(FactionHQ, PersistentID)> Reported = new HashSet<(FactionHQ, PersistentID)>();

    private float nextScan;

    internal static void RegisterActive(GroundVehicle vehicle)
    {
        if (vehicle == null || Active.ContainsKey(vehicle)) return;
        Active[vehicle] = new DogState();
    }

    internal static void UnregisterActive(GroundVehicle vehicle)
    {
        if (ReferenceEquals(vehicle, null) || !Active.TryGetValue(vehicle, out DogState state)) return;
        ReleaseLase(state);
        Active.Remove(vehicle);
    }

    public void ResetForScene()
    {
        ReleaseAllLases();
        Active.Clear();
        LaseRefCounts.Clear();
        StaleDogs.Clear();
        Scratch.Clear();
        Reported.Clear();
        nextScan = 0f;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (Active.Count == 0 || !GameAccess.IsServer() || !MissionProfile.AllowsModule("vanguard")) return;
        float now = Time.time;
        if (now < nextScan) return;
        nextScan = now + ScanInterval;

        try
        {
            TickAll(now);
        }
        catch (Exception error)
        {
            PatchGuard.Report("Vanguard.FenrirScoutService", error);
        }
    }

    private static void TickAll(float now)
    {
        StaleDogs.Clear();
        Reported.Clear();
        Spawner spawner = NetworkSceneSingleton<Spawner>.i;

        foreach (KeyValuePair<GroundVehicle, DogState> pair in Active)
        {
            GroundVehicle dog = pair.Key;
            DogState state = pair.Value;
            if (dog == null)
            {
                ReleaseLase(state);
                StaleDogs.Add(dog);
                continue;
            }
            if (dog.disabled || dog.NetworkHQ == null)
            {
                ReleaseLase(state);
                continue;
            }
            ScanForDog(dog, state, spawner, now);
        }

        for (int i = 0; i < StaleDogs.Count; i++)
            Active.Remove(StaleDogs[i]);
    }

    private static void ScanForDog(GroundVehicle dog, DogState state, Spawner spawner, float now)
    {
        FactionHQ hq = dog.NetworkHQ;
        GlobalPosition origin = dog.GlobalPosition();
        Vector3 eyePos = dog.transform.position + Vector3.up * 1.45f;

        BattlefieldGrid.GetUnitsInRangeNonAlloc(origin, RobodogGaitDomain.OpticalSpotRangeM, Scratch);

        Unit bestLase = null;
        float bestLaseScore = 0f;
        Unit bestAtgm = null;
        float bestAtgmScore = 0f;

        for (int i = 0; i < Scratch.Count; i++)
        {
            Unit unit = Scratch[i];
            if (unit == null || unit.disabled || unit == dog || unit is Missile) continue;
            if (unit.NetworkHQ == null || unit.NetworkHQ == hq) continue;

            float dist = FastMath.Distance(origin, unit.GlobalPosition());
            if (dist > RobodogGaitDomain.OpticalSpotRangeM) continue;
            if (!unit.LineOfSight(eyePos, 1000f)) continue;

            if (Reported.Add((hq, unit.persistentID)))
                hq.RpcUpdateTrackingInfo(unit.persistentID);

            bool isAircraft = unit is Aircraft;
            bool isShip = unit is Ship;
            float armorTier = unit.definition != null ? unit.definition.armorTier : 0f;
            bool isRadarOrSam = unit.radar != null || unit.HasRadarEmission() ||
                (unit.definition != null && (unit.definition.typeIdentity.radar >= 0.3f || unit.definition.roleIdentity.antiAir >= 0.4f));

            float score = RobodogGaitDomain.TargetPriority(dist, armorTier, isRadarOrSam, isShip, isAircraft);
            if (score > bestLaseScore)
            {
                bestLaseScore = score;
                bestLase = unit;
            }

            if (score > bestAtgmScore &&
                RobodogGaitDomain.CanFireAtgm(state.AtgmAmmo, now - state.LastAtgmAt, dist, armorTier, isRadarOrSam, isShip))
            {
                bestAtgmScore = score;
                bestAtgm = unit;
            }
        }

        state.Source = dog.persistentID.Id;
        UpdateLase(state, hq, bestLase);

        if (bestAtgm != null && spawner != null && spawner.IsServer && FenrirVehicleStore.AtgmDefinition != null)
            FireMicroAtgm(dog, state, spawner, bestAtgm, now);
    }

    private static void FireMicroAtgm(GroundVehicle dog, DogState state, Spawner spawner, Unit target, float now)
    {
        Vector3 toTarget = target.transform.position - dog.transform.position;
        Vector3 flat = new Vector3(toTarget.x, 0f, toTarget.z);
        Vector3 dir = flat.sqrMagnitude > 1f ? flat.normalized : dog.transform.forward;
        // Loft 16 degrees upward from the dorsal AT-145 rail so the micro-ATGM clears nearby hills/shrubs.
        Vector3 launchDir = (dir + Vector3.up * 0.28f).normalized;
        Vector3 launchPos = dog.transform.position + Vector3.up * 1.55f + dir * 0.45f;
        Quaternion launchRot = Quaternion.LookRotation(launchDir, Vector3.up);
        Vector3 initVel = (dog.rb != null ? dog.rb.linearVelocity : Vector3.zero) + launchDir * 24f;

        Missile launched = spawner.SpawnMissile(FenrirVehicleStore.AtgmDefinition, launchPos, launchRot, initVel, target, dog);
        if (launched == null) return;
        state.AtgmAmmo = Math.Max(0, state.AtgmAmmo - 1);
        state.LastAtgmAt = now;
    }

    private static void UpdateLase(DogState state, FactionHQ hq, Unit next)
    {
        if (state.LasedTarget == next && state.LasedHq == hq) return;
        ReleaseLase(state);
        if (hq == null || next == null || next.disabled) return;
        state.LasedHq = hq;
        state.LasedTarget = next;
        var key = (hq, next);
        LaseRefCounts.TryGetValue(key, out int count);
        LaseRefCounts[key] = count + 1;
        if (count == 0) hq.UpdateLasedState(next, true);
        SensorLases.Publish(state.Source, new[] { next });
    }

    private static void ReleaseLase(DogState state)
    {
        if (ReferenceEquals(state.LasedHq, null) || ReferenceEquals(state.LasedTarget, null))
        {
            state.LasedHq = null;
            state.LasedTarget = null;
            return;
        }
        var key = (state.LasedHq, state.LasedTarget);
        if (LaseRefCounts.TryGetValue(key, out int count))
        {
            if (count <= 1)
            {
                LaseRefCounts.Remove(key);
                if (state.LasedHq != null && state.LasedTarget != null)
                    state.LasedHq.UpdateLasedState(state.LasedTarget, false);
            }
            else
            {
                LaseRefCounts[key] = count - 1;
            }
        }
        state.LasedHq = null;
        state.LasedTarget = null;
        SensorLases.Publish(state.Source, null);
    }

    private static void ReleaseAllLases()
    {
        foreach (KeyValuePair<GroundVehicle, DogState> pair in Active)
            ReleaseLase(pair.Value);
        LaseRefCounts.Clear();
    }
}
