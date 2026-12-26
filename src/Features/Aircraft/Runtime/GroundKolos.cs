using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// Kolos-class land cruiser on the MBT (Type-12) chassis: all old ground-donor weapons (MBT_turret, MBT_gun, mgTurret)
// are stripped and replaced with 100% ship-derived weapons + twin 155mm naval railguns:
//   [1] 2x Twin 155mm Naval Railgun turrets (Destroyer1/Railgun1, fore + aft, alternating barrels via GroundGunAlternator)
//   [2] 16-cell Air-Defense VLS (Frigate1/NL-98 active-radar BVR SAM)
//   [3] 8-cell Tactical Strike VLS (Corvette1/AGM-48 vertical strike missile)
//   [4] 4x 30mm Naval CIWS turrets (Destroyer1/CIWS_FL Gun30mm_SPAAG, corner mounts with bridge/mast exclusion cones)
//   [5] 1x Dorsal 80kW Naval Air-Defense Laser (SmallCarrier1/Laser_APS2, vehicularPowerSupply=true)
//   Sensors: Frigate1 60 km naval search/fire-control Radar (spinning radar_spin) + Destroyer1 9 km bridge Lookout.
// Art contract: nomodkit mods/boscalisummer/vehicles/kolos/art/SPEC.md & DESIGN.md Section 5.
internal sealed class GroundKolos : GroundTemplate
{
    private const string DestroyerKey = "Destroyer1";
    private const string FrigateKey = "Frigate1";
    private const string CorvetteKey = "Corvette1";
    private const string SmallCarrierKey = "SmallCarrier1";

    private const string DestroyerRailgunPath = "Hull_CF/Hull_CFF/turret_F";
    private const string DestroyerCiwsPath = "Hull_CF/Hull_FL/CIWS_FL";
    private const string DestroyerLookoutPath = "Hull_Bridge/Lookout";
    private const string FrigateVlsPath = "VLS_midship/SAMLauncherMidship";
    private const string FrigateRadarPath = "frigate1_hull_F/frigate1_radar/frigate1_antenna";
    private const string CorvetteStrikeVlsPath = "bow1/missileStation2";
    private const string SmallCarrierLaserPath = "smallCarrier1_hull_R/smallCarrier1_hull_RL/smallCarrier1_hull_RRL/laser_turret";

    private const float RailgunVelocityMs = 2380f;
    private const float RailgunIntervalS = 2.5f;   // 24 RPM alternating twin rails = 5.0 s recharge per barrel
    private const float RailgunFireRateRpm = 24f;
    private const float RailgunMinRangeM = 50f;
    private const float RailgunMaxRangeM = 45000f;
    private const float RailgunSpread = 0.08f;
    private const float RailgunSelfDestructS = 35f;
    private const float RailgunRecoilImpulse = 150000f;
    private const int RailgunAmmoPerTurret = 120;
    private const float RailgunTraverseRate = 30f;
    private const float RailgunTraverseRange = 120f;
    private const float RailgunElevationRate = 25f;
    private const float RailgunMinElevation = -3f;
    private const float RailgunMaxElevation = 60f;
    private const float TurretPartMassKg = 6000f;

    private const int SamVlsAmmo = 16;
    private const float SamVlsIntervalS = 2.0f;
    private const float SamVlsReloadS = 40f;

    private const int SsmVlsAmmo = 8;
    private const float SsmVlsIntervalS = 1.5f;
    private const float SsmVlsReloadS = 30f;

    private const float CiwsTraverseRate = 120f;
    private const float CiwsElevationRate = 100f;
    private const float CiwsMinElevation = -8f;
    private const float CiwsMaxElevation = 85f;

    private const float LaserTraverseRate = 150f;
    private const float LaserElevationRate = 120f;
    private const float LaserMinElevation = -5f;
    private const float LaserMaxElevation = 88f;

    private const float OpticalVisualRangeM = 9000f;
    private const float RadarSpinDegPerSec = 90f;

    private static readonly CiwsSlot[] CiwsSlots =
    {
        new CiwsSlot("ciws_FL", new Vector3(-3.6f, 6.8f,  5.50f),  135f, 36f),
        new CiwsSlot("ciws_FR", new Vector3( 3.6f, 6.8f,  5.50f), -135f, 36f),
        new CiwsSlot("ciws_AL", new Vector3(-3.6f, 6.8f, -1.75f),   38f, 24f),
        new CiwsSlot("ciws_AR", new Vector3( 3.6f, 6.8f, -1.75f),  -38f, 24f),
    };

    private static WeaponInfo railgunInfo;

    // Build-time handles cleared once AddBehaviour finishes (never retained past template registration).
    private KolosRig rig;

    internal GroundKolos() : base(GroundSpecs.Kolos) { }

    protected override void Configure(GroundBuild build)
    {
        rig = new KolosRig();
        build.Definition.CanSlingLoad = false;

        UnitPart hullPart = build.Prefab.GetComponent<UnitPart>();
        TurretArmorTemplate turretArmor = StripDonorGroundWeapons(build);

        GraftSensors(build, hullPart);

        // Graft weapons in UnitControl priority order [1]..[5]:
        //   [1] 155MM RAIL x2 -> [2] NL-98 -> [3] AGM-48 -> [4] 30MM CIWS x4 -> [5] LASER 80KW
        GraftRailguns(build, turretArmor);
        GraftVls(build, hullPart);
        GraftCiws(build, hullPart);
        GraftLaser(build, hullPart);
    }

    protected override void BindArt(GroundBuild build)
    {
        GroundBinding.HideDonor(build);
        GroundBinding.RemoveLods(build.Prefab);
        GroundBinding.SetTracks(build);
        BindSensors(build);
        BindRailguns(build);
        BindVls(build);
        BindCiws(build);
        BindLaser(build);
        // ReplaceColliders runs last so col_turret / col_turret_aft inherit their railgun turret UnitParts.
        GroundBinding.ReplaceColliders(build);
    }

    protected override void AddBehaviour(GroundBuild build)
    {
        RefreshGlobalParticles(build.Prefab);
        rig = null;
    }

    protected override void OnReset()
    {
        if (railgunInfo != null)
        {
            Object.Destroy(railgunInfo);
            railgunInfo = null;
        }
        rig = null;
    }

    // ---- donor cleanup ----

    // Removes MBT_turret (and its MBT_gun, mgTurret, mbt_turretAmmo, and old MBT optical detector) so zero
    // ground-donor weapons remain on Kolos; returns its armor settings for the two new railgun turret UnitParts.
    private static TurretArmorTemplate StripDonorGroundWeapons(GroundBuild build)
    {
        var template = default(TurretArmorTemplate);
        Transform mbtTurret = build.Prefab.transform.Find("MBT_turret");
        if (mbtTurret == null) return template;

        UnitPart donorPart = mbtTurret.GetComponent<UnitPart>();
        if (donorPart != null)
        {
            template = new TurretArmorTemplate
            {
                Valid = true,
                Armor = donorPart.armorProperties,
                StructuralThreshold = donorPart.structuralThreshold,
                IntegrityThreshold = donorPart.integrityThreshold,
                HitSound = donorPart.hitSound,
                DisintegrationEffects = donorPart.disintegrationEffects,
            };
        }

        Object.DestroyImmediate(mbtTurret.gameObject);
        return template;
    }

    // ---- sensors & naval radar ----

    private void GraftSensors(GroundBuild build, UnitPart hullPart)
    {
        Transform root = build.Prefab.transform;

        GameObject radarClone = CloneShipNode(FrigateKey, FrigateRadarPath, root, "kolos_radar");
        if (radarClone != null)
        {
            StripShipPhysicsAndParts(radarClone, stripUnitParts: true);
            radarClone.transform.SetLocalPositionAndRotation(new Vector3(0f, 11.25f, -0.20f), Quaternion.identity);
            Radar radar = radarClone.GetComponentInChildren<Radar>(true);
            if (radar != null)
            {
                radar.attachedUnit = build.Vehicle;
                radar.part = hullPart;
                radar.shared = true;
                radar.powerDraw = 0f;
                radar.rotators = Array.Empty<TargetDetector.Rotator>();
                EnsureLocalScanner(radar, radarClone.transform, "radar_scanner");
                rig.Radar = radar;
                rig.Sensors.Add(radar);
            }
        }

        GameObject lookoutClone = CloneShipNode(DestroyerKey, DestroyerLookoutPath, root, "kolos_optical");
        if (lookoutClone != null)
        {
            StripShipPhysicsAndParts(lookoutClone, stripUnitParts: true);
            lookoutClone.transform.SetLocalPositionAndRotation(new Vector3(-1.50f, 8.95f, 4.00f), Quaternion.identity);
            TargetDetector optical = lookoutClone.GetComponentInChildren<TargetDetector>(true);
            if (optical != null)
            {
                optical.attachedUnit = build.Vehicle;
                optical.part = hullPart;
                GroundBinding.SetVisualRange(optical, OpticalVisualRangeM);
                EnsureLocalScanner(optical, lookoutClone.transform, "optical_scanner");
                rig.Optical = optical;
                rig.Sensors.Add(optical);
            }
        }
    }

    // ---- main battery: 2x twin 155mm naval railgun turrets ----

    private void GraftRailguns(GroundBuild build, in TurretArmorTemplate armor)
    {
        Transform root = build.Prefab.transform;

        GameObject fwdClone = CloneShipNode(DestroyerKey, DestroyerRailgunPath, root, "kolos_railgun_F");
        if (fwdClone != null)
        {
            fwdClone.transform.SetLocalPositionAndRotation(new Vector3(0f, 4.00f, 11.00f), Quaternion.identity);
            SetupRailgunTurret(build, fwdClone, armor, out rig.FwdRailTurret, out rig.FwdRailGun);
        }

        // Aft turret rides on a 180-deg wrapper so vanilla Turret.AimTurret (clamped to +-traverseRange around local
        // yaw 0) and UnitControl's BuildTurretEnvelope both treat stern (-Z) as rest 0 deg natively.
        var aftMountGo = new GameObject("kolos_railgun_A_mount") { layer = build.Prefab.layer };
        Transform aftMount = aftMountGo.transform;
        aftMount.SetParent(root, false);
        aftMount.SetLocalPositionAndRotation(new Vector3(0f, 4.00f, -13.60f), Quaternion.Euler(0f, 180f, 0f));
        rig.AftRailMount = aftMount;

        GameObject aftClone = CloneShipNode(DestroyerKey, DestroyerRailgunPath, aftMount, "kolos_railgun_A");
        if (aftClone != null)
        {
            aftClone.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            SetupRailgunTurret(build, aftClone, armor, out rig.AftRailTurret, out rig.AftRailGun);
        }
    }

    private static void SetupRailgunTurret(GroundBuild build, GameObject clone, in TurretArmorTemplate armor,
        out Turret turret, out Gun gun)
    {
        StripShipPhysicsAndParts(clone, stripUnitParts: true);
        turret = clone.GetComponentInChildren<Turret>(true);
        gun = clone.GetComponentInChildren<Gun>(true);
        if (turret == null || gun == null) return;

        // Destroy any secondary guns if the donor hierarchy ever grows another barrel component.
        foreach (Gun other in clone.GetComponentsInChildren<Gun>(true))
            if (other != gun) Object.DestroyImmediate(other);

        UnitPart turretPart = CreateTurretUnitPart(turret.gameObject, build.Vehicle, armor);
        WeaponInfo info = GetOrCreateRailgunInfo(gun.info);

        gun.attachedUnit = build.Vehicle;
        gun.velocityInherit = build.Prefab.GetComponent<Rigidbody>();
        gun.info = info;
        gun.muzzleVelocity = info.muzzleVelocity;
        gun.fireRate = RailgunFireRateRpm;
        gun.fireInterval = RailgunIntervalS;
        gun.startLoaded = true;
        gun.magazineCapacity = RailgunAmmoPerTurret;
        gun.magazines = 0;
        gun.maxMagazines = 0;
        gun.ammo = RailgunAmmoPerTurret;
        gun.bulletSpread = RailgunSpread;
        gun.bulletSelfDestruct = RailgunSelfDestructS;
        gun.recoilImpulse = RailgunRecoilImpulse;
        gun.recoilTravel = 0f;
        gun.guidedProjectile = null;
        gun.Rearmable = true;

        WireTurret(build.Vehicle, turret, gun, info,
            Turret.TargetAcquisitionMode.datalink,
            detectors: null,
            criticalParts: new[] { turretPart },
            firingCones: Array.Empty<FiringCone>(),
            traverseRate: RailgunTraverseRate,
            traverseRange: RailgunTraverseRange,
            elevationRate: RailgunElevationRate,
            minElevation: RailgunMinElevation,
            maxElevation: RailgunMaxElevation,
            firesWithoutAiming: false,
            onlyDefensive: false,
            lockTime: 0.4f,
            assessInterval: 1.5f);

        if (turret.aimSolver != null)
        {
            turret.aimSolver.artillery = false;
            turret.aimSolver.allowHighTrajectory = false;
            turret.aimSolver.rakeAmount = 0f;
        }
    }

    private static WeaponInfo GetOrCreateRailgunInfo(WeaponInfo donor)
    {
        if (railgunInfo != null) return railgunInfo;
        if (donor == null) return null;

        WeaponInfo info = Object.Instantiate(donor);
        info.name = "WI_BS_Kolos_Railgun155";
        info.weaponName = "Twin 155mm Railgun";
        info.shortName = "155MM RAIL";
        info.description = "Twin 155mm naval electromagnetic railgun turret derived from the Dynamo-class destroyer. " +
            "Fires Mach 7 hypersonic slugs out to 45 km capable of defeating the heaviest armor.";
        info.fireInterval = RailgunIntervalS;
        info.muzzleVelocity = RailgunVelocityMs;
        info.maxSpeed = RailgunVelocityMs;
        info.dragCoef = Mathf.Min(info.dragCoef, 0.025f);
        info.gravMult = 1.0f;
        info.pierceDamage = Mathf.Max(info.pierceDamage, 3000f);
        info.blastDamage = Mathf.Max(info.blastDamage, 20f);
        info.armorTierEffectiveness = Mathf.Max(info.armorTierEffectiveness, 9f);
        info.targetRequirements.minRange = RailgunMinRangeM;
        info.targetRequirements.maxRange = RailgunMaxRangeM;
        info.targetRequirements.minAltitude = 0f;
        info.effectiveness.antiSurface = Mathf.Max(info.effectiveness.antiSurface, 0.85f);
        info.gun = true;
        railgunInfo = info;
        return railgunInfo;
    }

    // ---- 24-cell ship VLS: 16x NL-98 BVR SAM + 8x AGM-48 tactical strike ----

    private void GraftVls(GroundBuild build, UnitPart hullPart)
    {
        Transform root = build.Prefab.transform;

        GameObject samClone = CloneShipNode(FrigateKey, FrigateVlsPath, root, "kolos_vls_sam");
        if (samClone != null)
        {
            samClone.transform.SetLocalPositionAndRotation(new Vector3(0f, 5.56f, -4.80f), Quaternion.identity);
            SetupVlsBank(build, samClone, hullPart, SamVlsAmmo, SamVlsIntervalS, SamVlsReloadS,
                out rig.SamVlsTurret, out rig.SamVlsLauncher);
        }

        GameObject ssmClone = CloneShipNode(CorvetteKey, CorvetteStrikeVlsPath, root, "kolos_vls_ssm");
        if (ssmClone != null)
        {
            ssmClone.transform.SetLocalPositionAndRotation(new Vector3(0f, 5.56f, -6.20f), Quaternion.identity);
            SetupVlsBank(build, ssmClone, hullPart, SsmVlsAmmo, SsmVlsIntervalS, SsmVlsReloadS,
                out rig.SsmVlsTurret, out rig.SsmVlsLauncher);
        }
    }

    private static void SetupVlsBank(GroundBuild build, GameObject clone, UnitPart hullPart,
        int ammo, float fireIntervalS, float reloadS, out Turret turret, out MissileLauncher launcher)
    {
        StripShipPhysicsAndParts(clone, stripUnitParts: true);
        turret = clone.GetComponentInChildren<Turret>(true);
        launcher = clone.GetComponentInChildren<MissileLauncher>(true);
        if (turret == null || launcher == null) return;

        foreach (MissileLauncher other in clone.GetComponentsInChildren<MissileLauncher>(true))
            if (other != launcher) Object.DestroyImmediate(other);

        // Keep launchTransforms strictly local to our clone (ship VLS donors can point outside their own subtree).
        launcher.attachedUnit = build.Vehicle;
        launcher.Rearmable = true;
        launcher.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        if (launcher.launchParticles != null)
        {
            launcher.launchParticles.transform.SetParent(clone.transform, false);
            launcher.launchParticles.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
        }
        GroundBinding.SetLauncher(launcher, ammo, fireIntervalS, reloadS);
        var fallbackCell = new GameObject("vls_fallback_cell") { layer = clone.layer };
        fallbackCell.transform.SetParent(clone.transform, false);
        fallbackCell.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
        GroundBinding.SetCells(launcher, new[] { fallbackCell.transform });

        WireTurret(build.Vehicle, turret, launcher, launcher.info,
            Turret.TargetAcquisitionMode.datalink,
            detectors: null,
            criticalParts: hullPart != null ? new[] { hullPart } : Array.Empty<UnitPart>(),
            firingCones: Array.Empty<FiringCone>(),
            traverseRate: 0f,
            traverseRange: 360f,
            elevationRate: 0f,
            minElevation: 0f,
            maxElevation: 90f,
            firesWithoutAiming: true,
            onlyDefensive: false,
            lockTime: 0.3f,
            assessInterval: 1.5f);
    }

    // ---- 4x corner 30mm naval CIWS turrets (Destroyer1/CIWS_FL) ----

    private void GraftCiws(GroundBuild build, UnitPart hullPart)
    {
        Transform root = build.Prefab.transform;
        Rigidbody body = build.Prefab.GetComponent<Rigidbody>();
        UnitPart[] crit = hullPart != null ? new[] { hullPart } : Array.Empty<UnitPart>();

        for (int i = 0; i < CiwsSlots.Length; i++)
        {
            CiwsSlot slot = CiwsSlots[i];
            GameObject clone = CloneShipNode(DestroyerKey, DestroyerCiwsPath, root, "kolos_" + slot.Node);
            if (clone == null) continue;

            StripShipPhysicsAndParts(clone, stripUnitParts: true);
            clone.transform.SetLocalPositionAndRotation(slot.FallbackLocalPos, Quaternion.identity);

            Turret turret = clone.GetComponentInChildren<Turret>(true);
            Gun gun = clone.GetComponentInChildren<Gun>(true);
            if (turret == null || gun == null) continue;

            gun.attachedUnit = build.Vehicle;
            gun.velocityInherit = body;
            gun.recoilTravel = 0f;
            gun.Rearmable = true;

            // Hull-fixed exclusion cone prevents this corner mount from aiming or firing through the bridge/mast.
            var exclGo = new GameObject("kolos_" + slot.Node + "_excl") { layer = build.Prefab.layer };
            Transform exclTf = exclGo.transform;
            exclTf.SetParent(root, false);
            exclTf.SetLocalPositionAndRotation(slot.FallbackLocalPos, Quaternion.Euler(0f, slot.ExclusionYawDeg, 0f));
            var exclusionCone = new FiringCone
            {
                transform = exclTf,
                coneAngle = slot.ExclusionHalfAngleDeg,
                exclusion = true,
            };

            WireTurret(build.Vehicle, turret, gun, gun.info,
                Turret.TargetAcquisitionMode.assignedTargetDetectors,
                detectors: rig.Sensors,
                criticalParts: crit,
                firingCones: new[] { exclusionCone },
                traverseRate: CiwsTraverseRate,
                traverseRange: 360f,
                elevationRate: CiwsElevationRate,
                minElevation: CiwsMinElevation,
                maxElevation: CiwsMaxElevation,
                firesWithoutAiming: false,
                onlyDefensive: false,
                lockTime: 0.15f,
                assessInterval: 0.5f);

            rig.Ciws.Add(new CiwsMount(slot.Node, turret, gun, exclTf));
        }
    }

    // ---- 1x dorsal bridge 80kW naval air-defense laser (SmallCarrier1/Laser_APS2) ----

    private void GraftLaser(GroundBuild build, UnitPart hullPart)
    {
        Transform root = build.Prefab.transform;
        GameObject clone = CloneShipNode(SmallCarrierKey, SmallCarrierLaserPath, root, "kolos_laser");
        if (clone == null) return;

        StripShipPhysicsAndParts(clone, stripUnitParts: true);
        clone.transform.SetLocalPositionAndRotation(new Vector3(1.50f, 8.40f, 4.00f), Quaternion.identity);

        Turret turret = clone.GetComponentInChildren<Turret>(true);
        Laser laser = clone.GetComponentInChildren<Laser>(true);
        if (turret == null || laser == null) return;

        // Do NOT call laser.AttachToUnit(build.Vehicle): Laser.AttachToUnit calls unit.GetPowerSupply().AddUser(),
        // which NREs on a GroundVehicle. Setting attachedUnit directly with vehicularPowerSupply=true mirrors vanilla
        // SmallCarrier1, and KolosLaserGuard disables beamRenderer on unit death. Laser inherits Weapon.GetFullAmmo()=1
        // and never spends ammo, so ammo=1 keeps WeaponStation Ammo/FullAmmo at 1/1 instead of 1000/1.
        laser.attachedUnit = build.Vehicle;
        laser.vehicularPowerSupply = true;
        laser.ammo = 1;
        laser.gameObject.AddComponent<KolosLaserGuard>().Configure(laser);

        WireTurret(build.Vehicle, turret, laser, laser.info,
            Turret.TargetAcquisitionMode.assignedTargetDetectors,
            detectors: rig.Sensors,
            criticalParts: hullPart != null ? new[] { hullPart } : Array.Empty<UnitPart>(),
            firingCones: Array.Empty<FiringCone>(),
            traverseRate: LaserTraverseRate,
            traverseRange: 360f,
            elevationRate: LaserElevationRate,
            minElevation: LaserMinElevation,
            maxElevation: LaserMaxElevation,
            firesWithoutAiming: false,
            onlyDefensive: false,
            lockTime: 0.10f,
            assessInterval: 0.5f);

        rig.LaserTurret = turret;
        rig.Laser = laser;
    }

    // ---- art binding ----

    private void BindSensors(GroundBuild build)
    {
        if (rig.Optical != null)
            GroundBinding.MoveScanner(rig.Optical, build.Node("sensor"));

        Transform spin = build.Node("radar_spin");
        if (rig.Radar != null && spin != null)
        {
            rig.Radar.transform.position = spin.position;
            GroundBinding.MoveScanner(rig.Radar, spin);
            rig.Radar.rotators = new[]
            {
                new TargetDetector.Rotator { transform = spin, axis = new Vector3(0f, RadarSpinDegPerSec, 0f) },
            };
        }
    }

    private void BindRailguns(GroundBuild build)
    {
        if (rig.FwdRailTurret != null && rig.FwdRailGun != null)
        {
            GroundBinding.TakeTurret(build, rig.FwdRailTurret, "turret");
            GroundBinding.TakeGun(build, rig.FwdRailGun, "gun", "muzzle_");
            GroundBinding.AlternateMuzzles(rig.FwdRailGun, rig.FwdRailTurret);
        }

        Transform aftTurretNode = build.Node("turret_aft");
        Transform aftGunNode = build.Node("gun_aft");
        if (rig.AftRailMount != null && rig.AftRailTurret != null && rig.AftRailGun != null && aftTurretNode != null)
        {
            Quaternion aftWorldRot = build.Prefab.transform.rotation * Quaternion.Euler(0f, 180f, 0f);
            rig.AftRailMount.SetPositionAndRotation(aftTurretNode.position, aftWorldRot);
            rig.AftRailTurret.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            aftTurretNode.SetParent(rig.AftRailTurret.transform, true);

            if (aftGunNode != null)
            {
                rig.AftRailGun.transform.SetPositionAndRotation(aftGunNode.position, rig.AftRailTurret.transform.rotation);
                aftGunNode.SetParent(rig.AftRailGun.transform, true);
            }

            List<Transform> aftMuzzles = build.Numbered("muzzle_aft_");
            for (int i = 0; i < aftMuzzles.Count; i++)
                aftMuzzles[i].rotation = rig.AftRailGun.transform.rotation;

            GroundBinding.SetMuzzles(rig.AftRailGun, aftMuzzles);
            GroundBinding.AlternateMuzzles(rig.AftRailGun, rig.AftRailTurret);
        }
    }

    private void BindVls(GroundBuild build)
    {
        Transform vlsNode = build.Node("vls");
        if (vlsNode != null)
        {
            if (rig.SamVlsTurret != null) rig.SamVlsTurret.transform.position = vlsNode.position;
            if (rig.SsmVlsTurret != null) rig.SsmVlsTurret.transform.position = vlsNode.position;
        }

        List<Transform> samCells = build.Numbered("vls_cell_");
        for (int i = 0; i < samCells.Count; i++)
            samCells[i].localRotation = Quaternion.Euler(-90f, 0f, 0f);

        List<Transform> ssmCells = build.Numbered("vls_ssm_cell_");
        for (int i = 0; i < ssmCells.Count; i++)
            ssmCells[i].localRotation = Quaternion.Euler(-90f, 0f, 0f);

        if (rig.SamVlsLauncher != null && samCells.Count > 0)
            GroundBinding.SetCells(rig.SamVlsLauncher, samCells);

        if (rig.SsmVlsLauncher != null)
        {
            if (ssmCells.Count > 0)
            {
                GroundBinding.SetCells(rig.SsmVlsLauncher, ssmCells);
            }
            else if (samCells.Count > 0)
            {
                // Graceful fallback for older 16-cell BSMPs: clone dedicated leaf cell transforms at the aft half of
                // the VLS block (never share Transform objects across two MissileLaunchers because OnEnable deactivates them).
                int start = samCells.Count >= 16 ? 8 : 0;
                int count = samCells.Count - start;
                var dedicated = new List<Transform>(count);
                Transform parent = rig.SsmVlsTurret != null ? rig.SsmVlsTurret.transform : build.Prefab.transform;
                for (int i = 0; i < count; i++)
                {
                    var cell = new GameObject("vls_ssm_fallback_" + i) { layer = build.Prefab.layer };
                    cell.transform.SetParent(parent, false);
                    cell.transform.SetPositionAndRotation(samCells[start + i].position, samCells[start + i].rotation);
                    dedicated.Add(cell.transform);
                }
                GroundBinding.SetCells(rig.SsmVlsLauncher, dedicated);
            }
        }
    }

    private void BindCiws(GroundBuild build)
    {
        for (int i = 0; i < rig.Ciws.Count; i++)
        {
            CiwsMount mount = rig.Ciws[i];
            GroundBinding.TakeTurret(build, mount.Turret, mount.Node);
            GroundBinding.TakePivot(mount.Gun.transform, build.Node(mount.Node + "_gun"));
            Transform muzzle = build.Node(mount.Node + "_muzzle");
            if (muzzle != null) GroundBinding.SetMuzzles(mount.Gun, new[] { muzzle });
            if (mount.Exclusion != null && mount.Turret != null)
                mount.Exclusion.position = mount.Turret.transform.position;
        }
    }

    private void BindLaser(GroundBuild build)
    {
        if (rig.LaserTurret == null || rig.Laser == null) return;

        // Primary contract nodes (laser/laser_gun/laser_muzzle), with fallback to legacy bridge mount (mg/mg_gun/mg_muzzle).
        bool hasLaserNodes = build.Node("laser") != null;
        string baseName = hasLaserNodes ? "laser" : "mg";
        Transform turretNode = build.Node(baseName);
        Transform gunNode = build.Node(baseName + "_gun");
        Transform muzzleNode = build.Node(baseName + "_muzzle");

        if (turretNode != null) GroundBinding.TakeTurret(build, rig.LaserTurret, baseName);
        if (gunNode != null) GroundBinding.TakePivot(rig.Laser.transform, gunNode);

        if (muzzleNode != null)
        {
            Transform dir = rig.Laser.directionTransform;
            if (dir != null)
            {
                dir.SetParent(rig.Laser.transform, true);
                dir.SetPositionAndRotation(muzzleNode.position, muzzleNode.rotation);
            }
            Transform anchor = dir != null ? dir : rig.Laser.transform;
            Renderer beam = rig.Laser.beamRenderer;
            if (beam != null && beam.transform != rig.Laser.transform)
            {
                Vector3 beamLocalScale = beam.transform.localScale;
                beam.transform.SetParent(anchor, false);
                if (dir != null)
                    beam.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                else
                    beam.transform.SetPositionAndRotation(muzzleNode.position, muzzleNode.rotation);
                beam.transform.localScale = beamLocalScale;
            }
            ParticleSystem[] flash = rig.Laser.muzzleParticles;
            if (flash != null)
            {
                for (int i = 0; i < flash.Length; i++)
                {
                    ParticleSystem ps = flash[i];
                    if (ps == null || ps.transform == rig.Laser.transform) continue;
                    ps.transform.SetParent(anchor, false);
                    if (dir != null)
                        ps.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    else
                        ps.transform.SetPositionAndRotation(muzzleNode.position, muzzleNode.rotation);
                }
            }
        }
    }

    // ---- helpers ----

    private static GameObject CloneShipNode(string shipKey, string path, Transform parent, string name)
    {
        if (!Encyclopedia.Lookup.TryGetValue(shipKey, out UnitDefinition def) || def == null || def.unitPrefab == null)
        {
            ModLog.WarnOnce("kolos.donor." + shipKey, "Kolos ship donor '" + shipKey + "' not found in Encyclopedia");
            return null;
        }

        Transform source = string.IsNullOrEmpty(path) ? def.unitPrefab.transform : def.unitPrefab.transform.Find(path);
        if (source == null)
        {
            ModLog.WarnOnce("kolos.donor." + shipKey + "." + path, "Kolos ship donor path '" + shipKey + "/" + path + "' not found");
            return null;
        }

        GameObject clone = Object.Instantiate(source.gameObject, parent, false);
        clone.name = name;
        SetLayerRecursive(clone, parent.gameObject.layer);
        return clone;
    }

    private static void StripShipPhysicsAndParts(GameObject clone, bool stripUnitParts)
    {
        foreach (Joint j in clone.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
        foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
        foreach (LODGroup lod in clone.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
        foreach (Collider col in clone.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);

        // ShipPart.Awake casts parentUnit as Ship and dereferences parentShip.parts — always strip on GroundVehicle.
        if (stripUnitParts)
        {
            foreach (UnitPart part in clone.GetComponentsInChildren<UnitPart>(true)) Object.DestroyImmediate(part);
        }
        else
        {
            foreach (ShipPart part in clone.GetComponentsInChildren<ShipPart>(true)) Object.DestroyImmediate(part);
        }
    }

    private static UnitPart CreateTurretUnitPart(GameObject host, Unit owner, in TurretArmorTemplate armor)
    {
        UnitPart part = host.AddComponent<UnitPart>();
        // UnitPart.Awake() only checks xform.parent.parent for the parent UnitPart when parentUnit == null.
        // Leave parentUnit unset for turrets mounted under a non-UnitPart wrapper (kolos_railgun_A_mount)
        // whose parent is a valid UnitPart so CreateAttachInfo binds to the hull with attachInfo.Valid == true.
        Transform parent = host.transform.parent;
        bool hasDirectParentPart = parent != null && parent.GetComponent<UnitPart>() != null;
        UnitPart grandparentPart = !hasDirectParentPart && parent != null && parent.parent != null
            ? parent.parent.GetComponent<UnitPart>()
            : null;
        part.parentUnit = grandparentPart != null && grandparentPart.parentUnit != null ? null : owner;
        part.mass = TurretPartMassKg;
        part.hitPoints = 100f;
        part.criticalPart = false;
        part.damageMaterial = new DamageMaterial();
        part.impactDamage = new ImpactDamage();
        part.damageEffects = new List<DamageEffect>();
        part.disintegrateObjects = Array.Empty<GameObject>();
        part.disintegrationEffects = Array.Empty<GameObject>();

        if (armor.Valid)
        {
            part.armorProperties = armor.Armor;
            part.structuralThreshold = armor.StructuralThreshold;
            part.integrityThreshold = armor.IntegrityThreshold;
            part.hitSound = armor.HitSound;
            if (armor.DisintegrationEffects != null)
                part.disintegrationEffects = armor.DisintegrationEffects;
        }
        return part;
    }

    private static void WireTurret(
        Unit owner,
        Turret turret,
        Weapon weapon,
        WeaponInfo info,
        Turret.TargetAcquisitionMode mode,
        List<TargetDetector> detectors,
        UnitPart[] criticalParts,
        FiringCone[] firingCones,
        float traverseRate,
        float traverseRange,
        float elevationRate,
        float minElevation,
        float maxElevation,
        bool firesWithoutAiming,
        bool onlyDefensive,
        float lockTime,
        float assessInterval)
    {
        turret.attachedUnit = owner;
        turret.aircraft = null;
        turret.fireControl = null;
        turret.targetAcquisitionMode = mode;
        turret.targetDetectors = detectors != null ? new List<TargetDetector>(detectors) : new List<TargetDetector>();
        turret.criticalParts = criticalParts ?? Array.Empty<UnitPart>();
        turret.firingCones = firingCones ?? Array.Empty<FiringCone>();
        turret.traverseRate = traverseRate;
        turret.traverseRange = traverseRange;
        turret.elevationRate = elevationRate;
        turret.minElevation = minElevation;
        turret.maxElevation = maxElevation;
        turret.elevationTransform = weapon.transform;
        turret.firesWithoutAiming = firesWithoutAiming;
        turret.onlyDefensive = onlyDefensive;
        turret.lockTime = lockTime;
        turret.targetAssessmentInterval = assessInterval;
        turret.aimSafetyWeapon = firesWithoutAiming ? null : weapon;
        turret.manual = false;
        turret.stowed = false;

        var station = new WeaponStation(owner, false, false, false, false)
        {
            WeaponInfo = info,
            Ammo = weapon.ammo,
            FullAmmo = weapon.ammo,
        };
        station.Weapons.Add(weapon);
        turret.weaponStations = new[] { station };
        turret.currentWeaponStation = station;
    }

    private static void EnsureLocalScanner(TargetDetector detector, Transform cloneRoot, string fallbackName)
    {
        Transform scanner = GameRefs.GroundRefs.DetectorScannerRef != null
            ? GameRefs.GroundRefs.DetectorScannerRef(detector)
            : null;
        if (scanner != null && scanner.IsChildOf(cloneRoot)) return;

        var local = new GameObject(fallbackName) { layer = cloneRoot.gameObject.layer };
        local.transform.SetParent(cloneRoot, false);
        local.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        if (GameRefs.GroundRefs.DetectorScannerRef != null)
            GameRefs.GroundRefs.DetectorScannerRef(detector) = local.transform;
    }

    private static void RefreshGlobalParticles(GameObject prefab)
    {
        SetGlobalParticles holder = prefab.GetComponent<SetGlobalParticles>();
        if (holder == null) return;

        var kept = new List<ParticleSystem>();
        var seen = new HashSet<ParticleSystem>();
        if (holder.systems != null)
        {
            for (int i = 0; i < holder.systems.Count; i++)
            {
                ParticleSystem ps = holder.systems[i];
                if (ps != null && ps.transform.IsChildOf(prefab.transform) && seen.Add(ps))
                    kept.Add(ps);
            }
        }

        foreach (ParticleSystem ps in prefab.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps == null || seen.Contains(ps)) continue;
            bool worldWake = ps.main.simulationSpace == ParticleSystemSimulationSpace.Custom ||
                             ps.name == "smokeLine" || ps.name == "flamesLine" || ps.name == "sparksLine";
            if (worldWake && seen.Add(ps)) kept.Add(ps);
        }

        holder.systems = kept;
    }

    private static void SetLayerRecursive(GameObject root, int layer)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = layer;
    }

    private struct TurretArmorTemplate
    {
        public bool Valid;
        public ArmorProperties Armor;
        public float StructuralThreshold;
        public float IntegrityThreshold;
        public AudioClip HitSound;
        public GameObject[] DisintegrationEffects;
    }

    private readonly struct CiwsSlot
    {
        public readonly string Node;
        public readonly Vector3 FallbackLocalPos;
        public readonly float ExclusionYawDeg;
        public readonly float ExclusionHalfAngleDeg;

        public CiwsSlot(string node, Vector3 fallbackLocalPos, float exclusionYawDeg, float exclusionHalfAngleDeg)
        {
            Node = node;
            FallbackLocalPos = fallbackLocalPos;
            ExclusionYawDeg = exclusionYawDeg;
            ExclusionHalfAngleDeg = exclusionHalfAngleDeg;
        }
    }

    private readonly struct CiwsMount
    {
        public readonly string Node;
        public readonly Turret Turret;
        public readonly Gun Gun;
        public readonly Transform Exclusion;

        public CiwsMount(string node, Turret turret, Gun gun, Transform exclusion)
        {
            Node = node;
            Turret = turret;
            Gun = gun;
            Exclusion = exclusion;
        }
    }

    private sealed class KolosRig
    {
        public Radar Radar;
        public TargetDetector Optical;
        public readonly List<TargetDetector> Sensors = new List<TargetDetector>(2);
        public Turret FwdRailTurret;
        public Gun FwdRailGun;
        public Transform AftRailMount;
        public Turret AftRailTurret;
        public Gun AftRailGun;
        public Turret SamVlsTurret;
        public MissileLauncher SamVlsLauncher;
        public Turret SsmVlsTurret;
        public MissileLauncher SsmVlsLauncher;
        public readonly List<CiwsMount> Ciws = new List<CiwsMount>(4);
        public Turret LaserTurret;
        public Laser Laser;
    }
}

// Ensures the grafted vehicular-power naval laser disables its beam cleanly when Kolos is destroyed
// (Laser.AttachToUnit cannot be called on a GroundVehicle because GetPowerSupply() is null).
internal sealed class KolosLaserGuard : MonoBehaviour
{
    [SerializeField] private Laser laser;
    private Unit unit;

    internal void Configure(Laser targetLaser) => laser = targetLaser;

    private void OnEnable()
    {
        if (laser == null) laser = GetComponent<Laser>();
        if (laser == null) return;
        unit = laser.attachedUnit;
        if (unit != null) unit.onDisableUnit += OnUnitDisabled;
    }

    private void OnDisable()
    {
        if (unit != null) unit.onDisableUnit -= OnUnitDisabled;
        unit = null;
    }

    private void OnUnitDisabled(Unit disabledUnit)
    {
        if (laser != null && laser.beamRenderer != null)
            laser.beamRenderer.enabled = false;
    }
}
