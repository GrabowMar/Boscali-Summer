using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Core.Net;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds and labels the Albatross drop tanks, Veil smoke pod, Tempest fuel-air bomb, Viper gun turret pod and Skyweb air
/// mine pod, and says which stations may carry them.
/// </summary>
internal static class UtilitiesWildcardsStore
{
    private static readonly string[] DropTankLightCarriers =
    {
        "bomb_250_single",
        "bomb_250_glide_single",
        "AGM1_single",
        "AGM_heavy_single",
        "RocketPod1_single",
        "ECMPod1",
    };

    private static readonly string[] DropTankHeavyCarriers =
    {
        "bomb_500_single",
        "bomb_500_glide_single",
        "AGM_heavy_single",
        "ARM1_single",
        "bomb_penetrator1",
    };

    private static readonly string[] VeilCarriers =
    {
        "SpecialFlarePod",
        "ECMPod1",
        "JammingPod1",
        "RocketPod1_single",
        "AGM1_single",
        "gun_20mm_pod",
    };

    private static readonly string[] TempestCarriers =
    {
        "bomb_500_single",
        "bomb_500_glide_single",
        "AGM_heavy_single",
        "bomb_penetrator1",
        "ARM1_single",
    };

    private static readonly string[] ViperCarriers =
    {
        "gun_57mm_pod",
        "gun_30mm_rotary_pod",
        "gun_20mm_pod",
        "AGM_heavy_single",
        "ARM1_single",
        "turret_25mm_flexpod",
    };

    private static readonly string[] SkywebCarriers =
    {
        "RocketPod1_single",
        "AGM1_single",
        "AGM2_6Pod",
        "bomb_250_single",
        "gun_20mm_pod",
    };

    private static MissileDefinition dropTankDef;
    private static GameObject dropTankPrefab;
    private static bool dropTankFailed;
    private static ClientObjectManager dropTankRegisteredWith;

    private static WeaponInfo veilInfo;

    private static MissileDefinition tempestDef;
    private static WeaponInfo tempestInfo;
    private static GameObject tempestPrefab;
    private static bool tempestFailed;
    private static ClientObjectManager tempestRegisteredWith;

    private static MissileDefinition skywebDef;
    private static WeaponInfo skywebInfo;
    private static GameObject skywebPrefab;
    private static bool skywebFailed;
    private static ClientObjectManager skywebRegisteredWith;

    private static Sprite albatrossIcon, veilIcon, tempestIcon, viperIcon, skywebIcon;
    private static bool albatrossIconLoaded, veilIconLoaded, tempestIconLoaded, viperIconLoaded, skywebIconLoaded;

    internal static void Reset()
    {
        dropTankRegisteredWith = tempestRegisteredWith = skywebRegisteredWith = null;
        albatrossIcon = veilIcon = tempestIcon = viperIcon = skywebIcon = null;
        albatrossIconLoaded = veilIconLoaded = tempestIconLoaded = viperIconLoaded = skywebIconLoaded = false;
    }

    internal static Sprite VeilIcon => GetIcon(ref veilIcon, ref veilIconLoaded, "Veil");

    internal static MissileDefinition DropTankCasing => dropTankDef;

    public static void Register(ModuleContext context)
    {
        // Exact deterministic order: DropTank -> Veil -> Tempest -> Viper -> Skyweb.
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.DropTankLight,
            Donor = "bomb_250_single",
            Carriers = DropTankLightCarriers,
            Ready = BuildDropTankCasing,
            Build = mount => BuildDropTankMount(mount, VanguardKeys.DropTankLightInfo, AlbatrossProfile.LightName, AlbatrossProfile.LightShort, AlbatrossProfile.LightFuelKg, AlbatrossProfile.LightEmptyKg, VanguardPrices.Mount(VanguardKeys.DropTankLight), 1f),
            AiPicks = false,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.DropTankHeavy,
            Donor = "bomb_500_single",
            Carriers = DropTankHeavyCarriers,
            Ready = BuildDropTankCasing,
            Build = mount => BuildDropTankMount(mount, VanguardKeys.DropTankHeavyInfo, AlbatrossProfile.HeavyName, AlbatrossProfile.HeavyShort, AlbatrossProfile.HeavyFuelKg, AlbatrossProfile.HeavyEmptyKg, VanguardPrices.Mount(VanguardKeys.DropTankHeavy), 1.18f),
            AiPicks = false,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.VeilMount,
            Donor = "ECMPod1",
            Carriers = VeilCarriers,
            Build = BuildVeilPod,
            AiPicks = false,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.TempestMount,
            Donor = "bomb_500_single",
            Carriers = TempestCarriers,
            Ready = BuildTempestMissile,
            Build = BuildTempestMount,
            AiPicks = true,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.ViperMount,
            Donor = "turret_25mm_flexpod",
            Carriers = ViperCarriers,
            Build = BuildViperMount,
            AiPicks = true,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.SkywebMount,
            Donor = "RocketPod1_single",
            Carriers = SkywebCarriers,
            Ready = BuildSkywebMissile,
            Build = BuildSkywebPod,
            AiPicks = false,
        });

        context.AddSceneService<VeilService>(60);
        context.AddSceneService<ViperCarrierService>(60);
    }

    internal static void EnsureRegistered(bool byGame)
    {
        WaspHornetStore.RegisterNetworkPrefab(dropTankDef, dropTankPrefab, byGame, ref dropTankRegisteredWith);
        WaspHornetStore.RegisterNetworkPrefab(tempestDef, tempestPrefab, byGame, ref tempestRegisteredWith);
        WaspHornetStore.RegisterNetworkPrefab(skywebDef, skywebPrefab, byGame, ref skywebRegisteredWith);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allInfos)
    {
        if (encyclopedia != null)
        {
            for (int i = 0; i < encyclopedia.missiles.Count; i++)
            {
                MissileDefinition def = encyclopedia.missiles[i];
                if (def == null) continue;
                if (def.jsonKey == VanguardKeys.Tempest)
                {
                    def.unitName = TempestProfile.Name;
                    def.description = TempestProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Tempest);
                }
                else if (def.jsonKey == VanguardKeys.Skyweb)
                {
                    def.unitName = SkywebProfile.Name;
                    def.description = SkywebProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Skyweb);
                }
            }
        }

        if (allInfos == null) return;
        for (int i = 0; i < allInfos.Length; i++)
        {
            WeaponInfo wi = allInfos[i];
            if (wi == null) continue;
            if (wi.name == VanguardKeys.DropTankLightInfo)
            {
                wi.weaponName = AlbatrossProfile.LightName;
                wi.shortName = AlbatrossProfile.LightShort;
                wi.description = AlbatrossProfile.Description;
                Sprite icon = GetIcon(ref albatrossIcon, ref albatrossIconLoaded, "Albatross");
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.DropTankHeavyInfo)
            {
                wi.weaponName = AlbatrossProfile.HeavyName;
                wi.shortName = AlbatrossProfile.HeavyShort;
                wi.description = AlbatrossProfile.Description;
                Sprite icon = GetIcon(ref albatrossIcon, ref albatrossIconLoaded, "Albatross");
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.VeilInfo)
            {
                wi.weaponName = VeilProfile.Name;
                wi.shortName = VeilProfile.ShortName;
                wi.description = VeilProfile.Description;
                wi.costPerRound = 0f;
                wi.massPerRound = 0f;
                Sprite icon = GetIcon(ref veilIcon, ref veilIconLoaded, "Veil");
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.TempestInfo)
            {
                wi.weaponName = TempestProfile.Name;
                wi.shortName = TempestProfile.ShortName;
                wi.description = TempestProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Tempest);
                Sprite icon = GetIcon(ref tempestIcon, ref tempestIconLoaded, "Tempest");
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.ViperInfo)
            {
                wi.weaponName = ViperProfile.Name;
                wi.shortName = ViperProfile.ShortName;
                wi.description = ViperProfile.Description;
                Sprite icon = GetIcon(ref viperIcon, ref viperIconLoaded, "Viper");
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.SkywebInfo)
            {
                wi.weaponName = SkywebProfile.Name;
                wi.shortName = SkywebProfile.ShortName;
                wi.description = SkywebProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Skyweb);
                Sprite icon = GetIcon(ref skywebIcon, ref skywebIconLoaded, "Skyweb");
                if (icon != null) wi.weaponIcon = icon;
            }
        }
    }

    private static bool BuildDropTankCasing()
    {
        if (dropTankDef != null) return true;
        if (dropTankFailed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("bomb_250_1", "bomb_125_1", out MissileDefinition donor)) return false;

        try
        {
            dropTankPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.DropTank);
            Missile m = dropTankPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Albatross) != null)
                StoreArt.Replace(dropTankPrefab.transform, StoreArt.Albatross, f => f.GetComponent<ParticleSystemRenderer>() != null);

            foreach (MissileSeeker old in dropTankPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);

            BallisticRocketSeeker seeker = dropTankPrefab.AddComponent<BallisticRocketSeeker>();
            seeker.missile = m;
            seeker.triggerMissileWarning = false;
            seeker.proximityFuse = false;
            seeker.ApplyDispersion = false;
            seeker.ArmOnLaunch = false;
            seeker.LifetimeS = AlbatrossProfile.JettisonLifetimeS;
            m.seeker = seeker;

            WeaponInfo casingInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            casingInfo.name = "WI_" + VanguardKeys.DropTank;
            casingInfo.weaponName = AlbatrossProfile.CasingName;
            casingInfo.shortName = "TANK";
            casingInfo.massPerRound = AlbatrossProfile.LightEmptyKg;
            casingInfo.costPerRound = 0f;
            casingInfo.blastDamage = 0f;
            casingInfo.pierceDamage = 0f;
            casingInfo.weaponPrefab = dropTankPrefab;

            dropTankDef = UnityEngine.Object.Instantiate(donor);
            dropTankDef.name = dropTankDef.jsonKey = VanguardKeys.DropTank;
            dropTankDef.unitName = AlbatrossProfile.CasingName;
            dropTankDef.value = 0f;
            dropTankDef.mass = AlbatrossProfile.LightEmptyKg;
            dropTankDef.length = 3.60f;
            dropTankDef.width = 0.62f;
            dropTankDef.height = 0.62f;
            dropTankDef.unitPrefab = dropTankPrefab;

            m.definition = dropTankDef;
            m.info = casingInfo;
            m.mass = AlbatrossProfile.LightEmptyKg;
            m.blastYield = 0f;
            m.pierceDamage = 0f;
            m.impactFuse = false;
            m.torque = 0f;
            m.motors = Array.Empty<Missile.Motor>();

            dropTankPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.DropTank;
            RuntimeStores.AppendMissile(dropTankDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            dropTankFailed = true;
            PatchGuard.Report("Vanguard.DropTankStore.Casing", ex);
            return false;
        }
    }

    private static void BuildDropTankMount(WeaponMount mount, string infoName, string mountName, string shortName, float fuelKg, float emptyMassKg, float cost, float scale)
    {
        GameObject root = mount.prefab;
        RuntimeStores.DestroyComponents<Weapon>(root);
        RuntimeStores.DestroyComponents<Countermeasure>(root);

        GameObject art = StoreArt.Replace(root.transform, StoreArt.Albatross);
        if (art != null) art.transform.localScale *= scale;
        else if (!Mathf.Approximately(scale, 1f)) WaspHornetStore.ScaleVisualChildren(root.transform, scale);

        WeaponInfo info = mount.info != null ? UnityEngine.Object.Instantiate(mount.info) : ScriptableObject.CreateInstance<WeaponInfo>();
        info.name = infoName;
        info.weaponPrefab = null;
        info.weaponName = mountName;
        info.shortName = shortName;
        info.description = AlbatrossProfile.Description;
        info.effectiveness = default;
        info.targetRequirements = new TargetRequirements { maxRange = 1000f };
        info.pK = 0f;
        info.fireInterval = 0.5f;
        info.massPerRound = fuelKg;
        info.costPerRound = 0f;
        info.blastDamage = 0f;
        info.pierceDamage = 0f;
        info.missile = info.bomb = info.glideBomb = info.boresight = info.laserGuided = info.nuclear = info.strategic = false;
        info.gun = info.cargo = info.troops = info.sling = info.useWeaponDoors = false;
        Sprite icon = GetIcon(ref albatrossIcon, ref albatrossIconLoaded, "Albatross");
        if (icon != null) info.weaponIcon = icon;

        AlbatrossTankUnit unit = root.AddComponent<AlbatrossTankUnit>();
        unit.info = info;
        unit.ammo = 1;
        unit.Rearmable = true;
        unit.FuelCapacityKg = fuelKg;
        unit.EmptyMassKg = emptyMassKg;
        unit.EmptyDrag = mount.emptyDrag;

        mount.info = info;
        mount.mountName = mountName;
        mount.ammo = 1;
        mount.emptyMass = emptyMassKg;
        mount.mass = emptyMassKg + fuelKg;
        mount.emptyCost = cost;
        mount.countermeasure = mount.radar = mount.turret = false;
    }

    private static void BuildVeilPod(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        RuntimeStores.DestroyComponents<Weapon>(root);
        RuntimeStores.DestroyComponents<Countermeasure>(root);
        RuntimeStores.DestroyComponents<PowerSupply>(root);
        RuntimeStores.DestroyComponents<Radar>(root);
        RuntimeStores.DestroyComponents<Turret>(root);

        StoreArt.Replace(root.transform, StoreArt.Veil);

        Sprite icon = GetIcon(ref veilIcon, ref veilIconLoaded, "Veil");

        veilInfo = mount.info != null ? UnityEngine.Object.Instantiate(mount.info) : ScriptableObject.CreateInstance<WeaponInfo>();
        veilInfo.name = VanguardKeys.VeilInfo;
        veilInfo.weaponPrefab = null;
        veilInfo.weaponName = VeilProfile.Name;
        veilInfo.shortName = VeilProfile.ShortName;
        veilInfo.description = VeilProfile.Description;
        veilInfo.massPerRound = 0f;
        veilInfo.costPerRound = 0f;
        veilInfo.blastDamage = 0f;
        veilInfo.pierceDamage = 0f;
        veilInfo.pK = 0f;
        veilInfo.fireInterval = VeilProfile.DispenseIntervalS;
        veilInfo.muzzleVelocity = 0f;
        veilInfo.maxSpeed = 0f;
        veilInfo.visibilityWhenFired = 0f;
        veilInfo.effectiveness = default;
        veilInfo.targetRequirements = default;
        veilInfo.missile = veilInfo.bomb = veilInfo.glideBomb = veilInfo.boresight = veilInfo.laserGuided = false;
        veilInfo.overHorizon = veilInfo.nuclear = veilInfo.strategic = veilInfo.gun = veilInfo.energy = false;
        veilInfo.cargo = veilInfo.troops = veilInfo.sling = veilInfo.useWeaponDoors = false;
        if (icon != null) veilInfo.weaponIcon = icon;

        VeilCountermeasure cm = root.AddComponent<VeilCountermeasure>();
        cm.displayName = VeilProfile.DisplayName;
        cm.displayImage = icon;
        cm.chargeable = false;
        cm.ammo = VeilProfile.TubeCount;

        mount.info = veilInfo;
        mount.mountName = VeilProfile.PodName;
        mount.description = VeilProfile.Description;
        mount.ammo = VeilProfile.TubeCount;
        mount.emptyMass = VeilProfile.LoadedPodMassKg;
        mount.mass = VeilProfile.LoadedPodMassKg;
        mount.emptyCost = VanguardPrices.Mount(VanguardKeys.VeilMount);
        mount.countermeasure = true;
        mount.radar = mount.turret = false;
    }

    private static bool BuildTempestMissile()
    {
        if (tempestDef != null) return true;
        if (tempestFailed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("bomb_500_glide", "bomb_250_glide", out MissileDefinition donor)) return false;

        try
        {
            tempestPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Tempest);
            Missile m = tempestPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Tempest) != null)
                StoreArt.Replace(tempestPrefab.transform, StoreArt.Tempest, f => f.GetComponent<ParticleSystemRenderer>() != null);

            foreach (MissileSeeker old in tempestPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);
            OpticalSeekerCruiseMissile seeker = tempestPrefab.AddComponent<OpticalSeekerCruiseMissile>();
            seeker.missile = m;
            seeker.triggerMissileWarning = false;
            m.seeker = seeker;

            tempestInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            tempestInfo.name = VanguardKeys.TempestInfo;
            tempestInfo.weaponName = TempestProfile.Name;
            tempestInfo.shortName = TempestProfile.ShortName;
            tempestInfo.description = TempestProfile.Description;
            tempestInfo.massPerRound = TempestProfile.MassKg;
            tempestInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Tempest);
            tempestInfo.blastDamage = TempestProfile.BlastYield;
            tempestInfo.pierceDamage = 80f;
            tempestInfo.bomb = true;
            tempestInfo.glideBomb = true;
            tempestInfo.missile = tempestInfo.nuclear = tempestInfo.strategic = false;
            tempestInfo.effectiveness = new RoleIdentity { antiSurface = 0.98f, antiAir = 0.05f, antiMissile = 0f };
            tempestInfo.targetRequirements = new TargetRequirements { minRange = 500f, maxRange = 14000f, maxSpeed = 40f };
            tempestInfo.weaponPrefab = tempestPrefab;
            Sprite icon = GetIcon(ref tempestIcon, ref tempestIconLoaded, "Tempest");
            if (icon != null) tempestInfo.weaponIcon = icon;

            tempestDef = UnityEngine.Object.Instantiate(donor);
            tempestDef.name = tempestDef.jsonKey = VanguardKeys.Tempest;
            tempestDef.unitName = TempestProfile.Name;
            tempestDef.description = TempestProfile.Description;
            tempestDef.value = VanguardPrices.Munition(VanguardKeys.Tempest);
            tempestDef.mass = TempestProfile.MassKg;
            tempestDef.length = 2.90f;
            tempestDef.width = 0.52f;
            tempestDef.height = 0.52f;
            tempestDef.unitPrefab = tempestPrefab;

            m.definition = tempestDef;
            m.info = tempestInfo;
            m.mass = TempestProfile.MassKg;
            m.blastYield = TempestProfile.BlastYield;
            m.pierceDamage = 80f;
            m.impactFuse = true;

            tempestPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Tempest;
            RuntimeStores.AppendMissile(tempestDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            tempestFailed = true;
            PatchGuard.Report("Vanguard.TempestStore.Missile", ex);
            return false;
        }
    }

    private static void BuildTempestMount(WeaponMount mount)
    {
        mount.info = tempestInfo;
        mount.mountName = TempestProfile.Name;
        mount.ammo = 1;
        mount.emptyMass = TempestProfile.EmptyRackKg;
        mount.mass = TempestProfile.EmptyRackKg + TempestProfile.MassKg;
        mount.emptyCost = 0f;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = tempestInfo;
            if (StoreArt.Prefab(StoreArt.Tempest) != null)
                StoreArt.Replace(station.transform, StoreArt.Tempest);
        }
    }

    private static void BuildViperMount(WeaponMount mount)
    {
        GameObject root = mount.prefab;
        Turret turret = root.GetComponentInChildren<Turret>(true);
        Gun gun = root.GetComponentInChildren<Gun>(true);
        if (turret == null || gun == null)
            throw new InvalidOperationException("turret_25mm_flexpod donor missing Turret or Gun");

        WeaponInfo info = UnityEngine.Object.Instantiate(mount.info != null ? mount.info : gun.info);
        info.name = VanguardKeys.ViperInfo;
        info.weaponName = ViperProfile.Name;
        info.shortName = ViperProfile.ShortName;
        info.description = ViperProfile.Description;
        info.gun = true;
        info.missile = info.bomb = info.glideBomb = info.nuclear = info.strategic = false;
        info.fireInterval = ViperProfile.FireIntervalS;
        info.muzzleVelocity = ViperProfile.MuzzleVelocityMs;
        info.maxSpeed = ViperProfile.MuzzleVelocityMs;
        info.pierceDamage = ViperProfile.PierceDamage;
        info.blastDamage = ViperProfile.BlastDamage;
        info.costPerRound = 0.0005f;
        info.massPerRound = 0.14f;
        info.effectiveness = new RoleIdentity { antiMissile = 0.88f, antiAir = 0.72f, antiSurface = 0.45f };
        info.targetRequirements = new TargetRequirements { minRange = 50f, maxRange = ViperProfile.MaxRangeM, maxSpeed = 900f };
        Sprite icon = GetIcon(ref viperIcon, ref viperIconLoaded, "Viper");
        if (icon != null) info.weaponIcon = icon;

        gun.info = info;
        gun.ammo = ViperProfile.Ammo;
        gun.magazineCapacity = ViperProfile.Ammo;
        gun.maxMagazines = 0;
        gun.magazines = 0;
        gun.fireRate = ViperProfile.FireRateRpm;
        gun.fireInterval = ViperProfile.FireIntervalS;
        gun.muzzleVelocity = ViperProfile.MuzzleVelocityMs;
        gun.bulletSelfDestruct = 3.2f;
        gun.guidedProjectile = null;

        // Mandatory datalink acquisition mode (never parentUnitTargetDetector).
        turret.targetAcquisitionMode = Turret.TargetAcquisitionMode.datalink;
        turret.targetDetectors = new List<TargetDetector>();
        turret.fireControl = null;
        turret.traverseRange = ViperProfile.TraverseRangeDeg;
        turret.minElevation = ViperProfile.MinElevationDeg;
        turret.maxElevation = ViperProfile.MaxElevationDeg;
        turret.maxRange = ViperProfile.MaxRangeM;
        turret.aimSafetyWeapon = gun;

        if (StoreArt.Prefab(StoreArt.Viper) != null)
            StoreArt.Replace(root.transform, StoreArt.Viper, f => f.transform.IsChildOf(turret.transform));

        if (root.GetComponent<ViperManualTracker>() == null)
            root.AddComponent<ViperManualTracker>();

        mount.info = info;
        mount.mountName = ViperProfile.Name;
        mount.ammo = ViperProfile.Ammo;
        mount.emptyMass = ViperProfile.MassKg - ViperProfile.Ammo * info.massPerRound;
        mount.mass = ViperProfile.MassKg;
        mount.emptyCost = ViperProfile.Cost;
        mount.turret = true;
        mount.countermeasure = mount.radar = false;
    }

    private static bool BuildSkywebMissile()
    {
        if (skywebDef != null) return true;
        if (skywebFailed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("bomb_125_1", "Rocket1", out MissileDefinition donor)) return false;

        try
        {
            skywebPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Skyweb);
            Missile m = skywebPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Skyweb) != null)
                StoreArt.Replace(skywebPrefab.transform, StoreArt.Skyweb, f => f.GetComponent<ParticleSystemRenderer>() != null);
            else
                WaspHornetStore.ScaleVisualChildren(skywebPrefab.transform, 0.42f);

            foreach (MissileSeeker old in skywebPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);
            OpticalSeekerCruiseMissile seeker = skywebPrefab.AddComponent<OpticalSeekerCruiseMissile>();
            seeker.missile = m;
            seeker.triggerMissileWarning = false;
            m.seeker = seeker;

            skywebInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            skywebInfo.name = VanguardKeys.SkywebInfo;
            skywebInfo.weaponName = SkywebProfile.Name;
            skywebInfo.shortName = SkywebProfile.ShortName;
            skywebInfo.description = SkywebProfile.Description;
            skywebInfo.massPerRound = SkywebProfile.RoundMassKg;
            skywebInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Skyweb);
            skywebInfo.blastDamage = SkywebProfile.BlastYield;
            skywebInfo.pierceDamage = SkywebProfile.PierceDamage;
            skywebInfo.fireInterval = SkywebProfile.RippleIntervalS;
            skywebInfo.missile = true;
            skywebInfo.boresight = true;
            skywebInfo.bomb = skywebInfo.glideBomb = skywebInfo.nuclear = skywebInfo.strategic = false;
            skywebInfo.effectiveness = new RoleIdentity { antiAir = 0.65f, antiMissile = 0.35f, antiSurface = 0f };
            skywebInfo.targetRequirements = new TargetRequirements { minRange = 100f, maxRange = 3000f };
            skywebInfo.weaponPrefab = skywebPrefab;
            Sprite icon = GetIcon(ref skywebIcon, ref skywebIconLoaded, "Skyweb");
            if (icon != null) skywebInfo.weaponIcon = icon;

            skywebDef = UnityEngine.Object.Instantiate(donor);
            skywebDef.name = skywebDef.jsonKey = VanguardKeys.Skyweb;
            skywebDef.unitName = SkywebProfile.Name;
            skywebDef.description = SkywebProfile.Description;
            skywebDef.value = VanguardPrices.Munition(VanguardKeys.Skyweb);
            skywebDef.mass = SkywebProfile.RoundMassKg;
            skywebDef.length = 0.85f;
            skywebDef.width = 0.16f;
            skywebDef.height = 0.16f;
            skywebDef.unitPrefab = skywebPrefab;

            m.definition = skywebDef;
            m.info = skywebInfo;
            m.mass = SkywebProfile.RoundMassKg;
            m.blastYield = SkywebProfile.BlastYield;
            m.pierceDamage = SkywebProfile.PierceDamage;
            m.impactFuse = true;
            m.motors = Array.Empty<Missile.Motor>();
            m.torque = 0f;
            m.finArea = 0.05f;

            skywebPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Skyweb;
            RuntimeStores.AppendMissile(skywebDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            skywebFailed = true;
            PatchGuard.Report("Vanguard.SkywebStore.Missile", ex);
            return false;
        }
    }

    private static void BuildSkywebPod(WeaponMount mount)
    {
        WaspHornetStore.BuildMultiTubePod(
            mount,
            skywebInfo,
            SkywebProfile.PodName,
            SkywebProfile.CellCount,
            SkywebProfile.EmptyPodMassKg,
            SkywebProfile.LoadedPodMassKg,
            StoreArt.Skyweb,
            i => RingTubeOffset(i, SkywebProfile.CellCount, 0.135f));
    }

    private static Vector2 RingTubeOffset(int index, int total, float radius)
    {
        float angle = (index * (360f / Mathf.Max(1, total))) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
    }

    private static Sprite GetIcon(ref Sprite field, ref bool loaded, string name)
    {
        if (loaded) return field;
        loaded = true;
        field = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons." + name + "_Icon.png", 100f, 1024 * 1024);
        return field;
    }
}

/// <summary>
/// One mounted Albatross drop tank: feeds its fuel into the internal tanks as they empty, keeps the aircraft's weight
/// right, and drops the casing when the pilot fires it.
/// </summary>
internal sealed class AlbatrossTankUnit : DetachedPartPod
{
    public float FuelCapacityKg = AlbatrossProfile.LightFuelKg;
    public float EmptyMassKg = AlbatrossProfile.LightEmptyKg;
    public float EmptyDrag;

    private float remainingFuelKg;
    private float appliedFuelMassKg;
    private bool jettisoned;
    private bool emptyMassRemoved;
    private Renderer[] cachedRenderers;

    public override void AttachToHardpoint(Aircraft aircraft, Hardpoint point, WeaponMount weaponMount)
    {
        ReleaseFuelMass();
        base.AttachToHardpoint(aircraft, point, weaponMount);
        ammo = 1;
        jettisoned = false;
        emptyMassRemoved = false;
        remainingFuelKg = FuelCapacityKg;
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
        SetVisualsVisible(true);
        if (point != null)
        {
            point.ModifyMass(remainingFuelKg);
            appliedFuelMassKg = remainingFuelKg;
        }
    }

    public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation station, GlobalPosition aimpoint)
    {
        if (jettisoned || carrier == null || !IsAttached()) return;
        jettisoned = true;
        ammo = 0;
        // The game sends no launch for this store: the pilot's drop goes to the host, and the host passes it on.
        if (station != null)
        {
            if (carrier.IsServer) carrier.RpcLaunchMissile(station.Number, target, aimpoint);
            else if (carrier.LocalSim && carrier.HasAuthority) carrier.CmdLaunchMissile(station.Number, target, aimpoint);
        }
        ReleaseFuelMass();
        if (hardpoint != null && !emptyMassRemoved)
        {
            emptyMassRemoved = true;
            hardpoint.ModifyMass(-EmptyMassKg);
            if (EmptyDrag > 0f) hardpoint.ModifyDrag(-EmptyDrag);
        }
        SetVisualsVisible(false);

        Vector3 releaseVel = inheritedVelocity - transform.up * 4.5f;
        Vector3 releasePos = transform.position - transform.up * 0.55f;
        // The host spawns the casing everyone sees; debris is only for a game that has none.
        if (UtilitiesWildcardsStore.DropTankCasing != null && NetworkSceneSingleton<Spawner>.i != null)
        {
            if (GameAccess.IsServer())
                NetworkSceneSingleton<Spawner>.i.SpawnMissile(
                    UtilitiesWildcardsStore.DropTankCasing,
                    releasePos,
                    transform.rotation,
                    releaseVel,
                    null,
                    owner);
        }
        else if (!Application.isBatchMode)
        {
            SpawnLocalDebris(releaseVel);
        }
    }

    public override void Rearm(int ammoToRearm, WeaponStation station)
    {
        if (hardpoint == null || !IsAttached()) return;
        if (emptyMassRemoved)
        {
            emptyMassRemoved = false;
            hardpoint.ModifyMass(EmptyMassKg);
            if (EmptyDrag > 0f) hardpoint.ModifyDrag(EmptyDrag);
        }
        float needed = FuelCapacityKg - appliedFuelMassKg;
        if (Mathf.Abs(needed) > 1e-3f)
        {
            hardpoint.ModifyMass(needed);
            appliedFuelMassKg = FuelCapacityKg;
        }
        remainingFuelKg = FuelCapacityKg;
        jettisoned = false;
        ammo = 1;
        SetVisualsVisible(true);
        if (station != null) station.weaponIndex = 0;
        ReportReloading(false);
    }

    public override int GetAmmoLoaded() => ammo;

    public override int GetAmmoTotal() => ammo;

    public override int GetFullAmmo() => 1;

    private void FixedUpdate()
    {
        if (jettisoned || remainingFuelKg <= 0f || carrier == null || carrier.disabled || !carrier.LocalSim || !IsAttached()) return;
        List<FuelTank> tanks = carrier.GetFuelTanks();
        if (tanks == null || tanks.Count == 0) return;

        float budgetKg = AlbatrossProfile.TransferRateKgS * Time.fixedDeltaTime;
        float transferredTotal = 0f;
        for (int i = 0; i < tanks.Count && budgetKg > 1e-3f && remainingFuelKg > 0f; i++)
        {
            FuelTank tank = tanks[i];
            if (tank == null) continue;
            float cap = tank.GetCapacity();
            if (cap <= 0f) continue;
            float level = tank.GetLevel();
            float deficit = cap - level;
            if (deficit <= 0.05f) continue;
            float step = Mathf.Min(budgetKg, AlbatrossProfile.ComputeTransferKg(remainingFuelKg, deficit, Time.fixedDeltaTime));
            if (step <= 0f) continue;
            float nextRatio = Mathf.Clamp01((level + step) / cap);
            if (tank.Refuel(nextRatio))
            {
                remainingFuelKg = Mathf.Max(0f, remainingFuelKg - step);
                budgetKg -= step;
                transferredTotal += step;
            }
        }

        if (transferredTotal > 0f && hardpoint != null)
        {
            float delta = remainingFuelKg - appliedFuelMassKg;
            if (Mathf.Abs(delta) > 1e-4f)
            {
                hardpoint.ModifyMass(delta);
                appliedFuelMassKg = remainingFuelKg;
            }
        }
    }

    protected override void OnPodDetached()
    {
        base.OnPodDetached();
        ReleaseFuelMass();
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        ReleaseFuelMass();
    }

    private void ReleaseFuelMass()
    {
        if (hardpoint != null && appliedFuelMassKg > 0f)
            hardpoint.ModifyMass(-appliedFuelMassKg);
        appliedFuelMassKg = 0f;
        remainingFuelKg = 0f;
    }

    private void SetVisualsVisible(bool visible)
    {
        if (cachedRenderers == null) return;
        for (int i = 0; i < cachedRenderers.Length; i++)
            if (cachedRenderers[i] != null) cachedRenderers[i].enabled = visible;
    }

    private void SpawnLocalDebris(Vector3 velocity)
    {
        if (cachedRenderers == null || cachedRenderers.Length == 0) return;
        var ghost = new GameObject("AlbatrossCasingDebris");
        ghost.transform.SetPositionAndRotation(transform.position, transform.rotation);
        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            Renderer r = cachedRenderers[i];
            if (r == null || !r.TryGetComponent(out MeshFilter mf) || mf.sharedMesh == null) continue;
            var part = new GameObject(r.name);
            part.transform.SetParent(ghost.transform, false);
            part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            part.transform.localScale = r.transform.lossyScale;
            part.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            part.AddComponent<MeshRenderer>().sharedMaterials = r.sharedMaterials;
        }
        VfxBuild.DetachDebris(ghost.transform, EmptyMassKg, 0.2f, 0.4f, velocity, UnityEngine.Random.insideUnitSphere * 1.5f, AlbatrossProfile.JettisonLifetimeS);
    }
}

/// <summary>
/// One mounted Veil smoke pod as the countermeasure menu sees it: tubes left, the HUD count, rearming, and the mortar pop
/// with its sound; the firing itself is shared per aircraft.
/// </summary>
internal sealed class VeilCountermeasure : Countermeasure, ICountermeasureCapacity
{
    private UnitPart mountPart;
    private AudioSource mortarAudio;
    private AudioClip popClip;
    private bool clipChecked, ownPop;
    private int nextTube;
    private bool registered;

    public int MaxAmmo => VeilProfile.TubeCount;
    public int PodIndex { get; internal set; }

    public override List<string> GetThreatTypes() =>
        threatTypes ??= new List<string> { "IR", "Optical", "Laser" };

    public override void AttachToUnit(Aircraft unit)
    {
        if (unit == null || aircraft != null) return;
        displayName = VeilProfile.DisplayName;
        if (displayImage == null) displayImage = UtilitiesWildcardsStore.VeilIcon;
        chargeable = false;
        ammo = MaxAmmo;
        nextTube = 0;
        mountPart = GetComponentInParent<UnitPart>();
        if (mountPart != null) mountPart.OnDetach += OnPartDetached;
        VeilPodService.Add(unit, this);
        registered = true;
        base.AttachToUnit(unit);
    }

    public override void Fire() => VeilPodService.Fire(aircraft);

    public override void UpdateHUD()
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (hud != null && aircraft != null && hud.aircraft == aircraft &&
            AircraftReadout.ActiveCountermeasure(aircraft) is VeilCountermeasure)
            hud.DisplayCountermeasures(displayName, displayImage, VeilPodService.TotalAmmo(aircraft));
    }

    public override void Rearm(Aircraft carrier, Unit rearmer)
    {
        bool changed = ammo < MaxAmmo;
        ammo = MaxAmmo;
        nextTube = 0;
        RefreshSelectedHud();
        if (changed && rearmer != null && carrier != null && GameManager.IsLocalAircraft(carrier) &&
            SceneSingleton<AircraftActionsReport>.i != null)
            SceneSingleton<AircraftActionsReport>.i.ReportText("Veil smoke rearmed by " + rearmer.unitName, 5f);
    }

    internal int ConsumeRound()
    {
        if (ammo <= 0) return -1;
        int tube = nextTube % VeilProfile.TubeCount;
        nextTube = (nextTube + 1) % VeilProfile.TubeCount;
        ammo--;
        return tube;
    }

    internal void MirrorConsume(int tubeIndex, int remainingAmmo, Vector3 carrierVel)
    {
        ammo = Mathf.Clamp(remainingAmmo, 0, MaxAmmo);
        PlayMortarDischarge(tubeIndex, carrierVel);
        RefreshSelectedHud();
    }

    internal void PlayMortarDischarge(int tubeIndex, Vector3 carrierVel)
    {
        if (Application.isBatchMode) return;
        Vector3 worldPos = transform.TransformPoint(VeilProfile.TubeLocalPosition(tubeIndex));
        Vector3 worldDir = transform.TransformDirection(VeilProfile.TubeLocalDirection(tubeIndex));
        VeilCloudFx.PlayMortarPop(worldPos, worldDir, carrierVel);
        PlayMortarAudio();
    }

    internal void RefreshSelectedHud()
    {
        if (aircraft != null && GameManager.IsLocalAircraft(aircraft) &&
            AircraftReadout.ActiveCountermeasure(aircraft) is VeilCountermeasure)
            aircraft.countermeasureManager.UpdateHUD();
    }

    private void PlayMortarAudio()
    {
        if (!clipChecked)
        {
            clipChecked = true;
            popClip = SfxClips.Get("vg-veil-pop");
            ownPop = popClip != null;
            if (!ownPop && aircraft != null && aircraft.countermeasureManager != null &&
                aircraft.countermeasureManager.TryGetFlareEjector(out FlareEjector ejector) && ejector != null)
                popClip = ejector.ejectionSound;
        }
        if (popClip == null) return;
        if (mortarAudio == null)
        {
            mortarAudio = gameObject.AddComponent<AudioSource>();
            if (SoundManager.i != null) mortarAudio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
            mortarAudio.clip = popClip;
            mortarAudio.spatialBlend = 1f;
            mortarAudio.dopplerLevel = 0f;
            mortarAudio.spread = 15f;
            mortarAudio.minDistance = 8f;
            mortarAudio.maxDistance = 120f;
            mortarAudio.volume = 0.85f;
        }
        mortarAudio.pitch = ownPop ? UnityEngine.Random.Range(.94f, 1.06f) : UnityEngine.Random.Range(0.54f, 0.68f); // a flare's pop is too light
        mortarAudio.PlayOneShot(popClip, 0.85f);
    }

    private void OnPartDetached(UnitPart part)
    {
        if (part != null && part.attachInfo.Broken) Destroy(this);
    }

    public override void OnDestroy()
    {
        if (mountPart != null) mountPart.OnDetach -= OnPartDetached;
        mountPart = null;
        if (registered && aircraft != null) VeilPodService.Remove(aircraft, this);
        registered = false;
        base.OnDestroy();
    }
}

internal sealed class VeilHotDecoy : MonoBehaviour
{
    private Aircraft carrier;
    private IRSource source;
    private Vector3 wakeVelocity;
    private float expiresAt;

    internal static IRSource Spawn(Aircraft aircraft, GlobalPosition position, Vector3 carrierVelocity)
    {
        if (aircraft == null || Datum.origin == null) return null;
        var go = new GameObject("VeilHotDecoy");
        go.transform.SetParent(Datum.origin, false);
        go.transform.position = position.ToLocalPosition();
        var decoy = go.AddComponent<VeilHotDecoy>();
        decoy.carrier = aircraft;
        decoy.wakeVelocity = carrierVelocity * VeilProfile.WakeCarryFactor;
        decoy.expiresAt = Time.time + VeilProfile.HotDecoyDurationS;
        decoy.source = new IRSource(go.transform, VeilProfile.HotDecoyIntensity, flare: true);
        aircraft.AddIRSource(decoy.source);
        return decoy.source;
    }

    private void Update()
    {
        if (Time.time >= expiresAt)
        {
            Destroy(gameObject);
            return;
        }
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        wakeVelocity *= Mathf.Exp(-VeilProfile.WakeDragRate * dt);
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.GetWind() * VeilProfile.WindDriftFactor : Vector3.zero;
        transform.position += (wakeVelocity + wind) * dt;
    }

    private void OnDestroy()
    {
        if (carrier != null && source != null)
            carrier.RemoveIRSource(source);
        carrier = null;
        source = null;
    }
}

/// <summary>
/// Fires Veil smoke from an aircraft's pods in turn on the host, which places the smoke cloud and a hot decoy and breaks
/// the lock of incoming heat, optical and laser missiles.
/// </summary>
internal static class VeilPodService
{
    private sealed class Rack
    {
        public readonly List<VeilCountermeasure> Pods = new List<VeilCountermeasure>(2);
        public int NextPodIndex;
        public int LastFrame = -1;
        public float NextFireAt;
    }

    private static readonly Dictionary<Aircraft, Rack> Racks = new Dictionary<Aircraft, Rack>();
    private static readonly List<Missile> InboundScratch = new List<Missile>(16);

    internal static void Clear()
    {
        Racks.Clear();
        InboundScratch.Clear();
    }

    internal static void Add(Aircraft aircraft, VeilCountermeasure pod)
    {
        if (aircraft == null || pod == null) return;
        if (!Racks.TryGetValue(aircraft, out Rack rack))
            Racks[aircraft] = rack = new Rack();
        if (!rack.Pods.Contains(pod))
            rack.Pods.Add(pod);
        Reindex(rack);
    }

    internal static void Remove(Aircraft aircraft, VeilCountermeasure pod)
    {
        if (aircraft == null || !Racks.TryGetValue(aircraft, out Rack rack)) return;
        rack.Pods.Remove(pod);
        if (rack.Pods.Count == 0) Racks.Remove(aircraft);
        else Reindex(rack);
    }

    internal static bool HasPods(Aircraft aircraft) =>
        aircraft != null && Racks.TryGetValue(aircraft, out Rack rack) && rack.Pods.Count > 0;

    internal static int TotalAmmo(Aircraft aircraft)
    {
        if (aircraft == null || !Racks.TryGetValue(aircraft, out Rack rack)) return 0;
        int total = 0;
        for (int i = 0; i < rack.Pods.Count; i++)
            if (rack.Pods[i] != null) total += rack.Pods[i].ammo;
        return total;
    }

    internal static void Fire(Aircraft aircraft)
    {
        if (aircraft == null || aircraft.disabled || !aircraft.IsServer) return;
        if (!Racks.TryGetValue(aircraft, out Rack rack) || rack.Pods.Count == 0) return;
        int frame = Time.frameCount;
        if (frame == rack.LastFrame) return;
        float now = Time.timeSinceLevelLoad;
        if (now < rack.NextFireAt) return;

        VeilCountermeasure chosen = null;
        int chosenIdx = -1;
        int count = rack.Pods.Count;
        for (int i = 0; i < count; i++)
        {
            int idx = (rack.NextPodIndex + i) % count;
            VeilCountermeasure candidate = rack.Pods[idx];
            if (candidate != null && candidate.ammo > 0)
            {
                chosen = candidate;
                chosenIdx = idx;
                break;
            }
        }
        if (chosen == null) return;

        int tube = chosen.ConsumeRound();
        if (tube < 0) return;

        rack.LastFrame = frame;
        rack.NextFireAt = now + VeilProfile.DispenseIntervalS;
        rack.NextPodIndex = (chosenIdx + 1) % count;

        Vector3 carrierVel = aircraft.rb != null ? aircraft.rb.linearVelocity : aircraft.transform.forward * aircraft.speed;
        Vector3 burstLocal = aircraft.transform.position + VeilProfile.ComputeBurstOffset(aircraft.transform.forward, carrierVel);
        GlobalPosition burstGlobal = burstLocal.ToGlobalPosition();
        float groundY = 0f;
        if (Physics.Raycast(burstLocal + Vector3.up * 250f, Vector3.down, out RaycastHit hit, 500f, PhysicsLayers.StaticsMask))
            groundY = Mathf.Max(0f, hit.point.GlobalY());
        if (burstGlobal.y < groundY + VeilProfile.MinGroundClearanceM)
            burstGlobal.y = groundY + VeilProfile.MinGroundClearanceM;

        chosen.PlayMortarDischarge(tube, carrierVel);
        chosen.RefreshSelectedHud();

        VeilCloudRegistry.SpawnServer(
            burstGlobal,
            carrierVel,
            VeilProfile.CloudRadiusM,
            VeilProfile.CloudDurationS,
            aircraft.persistentID.Id,
            (byte)Mathf.Clamp(chosen.PodIndex, 0, byte.MaxValue),
            (byte)tube,
            (byte)Mathf.Clamp(chosen.ammo, 0, byte.MaxValue));

        IRSource hotDecoy = VeilHotDecoy.Spawn(aircraft, burstGlobal, carrierVel);
        BreakInboundLocks(aircraft, burstGlobal.ToLocalPosition(), VeilProfile.CloudRadiusM, hotDecoy);
    }

    internal static void MirrorFire(Aircraft aircraft, int podIndex, int tubeIndex, int remainingAmmo, Vector3 carrierVel)
    {
        if (aircraft == null || aircraft.IsServer || !Racks.TryGetValue(aircraft, out Rack rack)) return;
        if (podIndex < 0 || podIndex >= rack.Pods.Count) return;
        VeilCountermeasure pod = rack.Pods[podIndex];
        if (pod != null) pod.MirrorConsume(tubeIndex, remainingAmmo, carrierVel);
    }

    private static void BreakInboundLocks(Aircraft aircraft, Vector3 cloudLocal, float radiusM, IRSource hotDecoy)
    {
        InboundScratch.Clear();
        ThreatScan.Inbound(aircraft, InboundScratch);
        Vector3 acPos = aircraft.transform.position;
        float immediateRadius = Mathf.Max(radiusM * 0.72f, 60f);
        for (int i = 0; i < InboundScratch.Count; i++)
        {
            Missile threat = InboundScratch[i];
            if (threat == null || threat.disabled || threat.seeker == null) continue;
            if (threat.NetworkHQ != null && threat.NetworkHQ == aircraft.NetworkHQ) continue;
            if (!VeilProfile.SegmentIntersectsSphere(threat.transform.position, acPos, cloudLocal, immediateRadius)) continue;

            if (threat.seeker is IRSeeker ir)
            {
                if (ir.IRTarget != null && ir.IRTarget.flare) continue;
                ir.LoseLock();
                ir.targetUnit = null;
                ir.IRTarget = hotDecoy;
            }
            else if (threat.seeker is OpticalSeeker opt)
            {
                opt.hasVisual = false;
                opt.targetObstructed = true;
            }
            else if (threat.seeker is LaserSeeker las)
            {
                las.hasLock = false;
            }
        }
    }

    private static void Reindex(Rack rack)
    {
        for (int i = 0; i < rack.Pods.Count; i++)
            if (rack.Pods[i] != null) rack.Pods[i].PodIndex = i;
    }
}

/// <summary>
/// The list of live Veil smoke clouds: whether one blocks a line of sight, their drift with the wind, their expiry, and the
/// copy sent to a late joiner.
/// </summary>
internal static class VeilCloudRegistry
{
    private struct Cloud
    {
        public uint Id;
        public GlobalPosition Position;
        public Vector3 WakeVelocity;
        public float MaxRadius;
        public float SpawnedAt;
        public float DurationS;
        public float ExpiresAt;
    }

    private static readonly List<Cloud> Clouds = new List<Cloud>(16);
    private static uint nextCloudId;

    // O(1) static fast-path checked by every Veil Harmony patch when no smoke cloud exists.
    public static bool HasActive { get; private set; }

    public static bool IsObscured(Vector3 localA, Vector3 localB)
    {
        if (!HasActive) return false;
        float now = Time.time;
        for (int i = 0; i < Clouds.Count; i++)
        {
            Cloud c = Clouds[i];
            float r = VeilProfile.EffectiveRadius(now - c.SpawnedAt, c.MaxRadius, c.DurationS);
            if (r > 0f && VeilProfile.SegmentIntersectsSphere(localA, localB, c.Position.ToLocalPosition(), r))
                return true;
        }
        return false;
    }

    internal static uint SpawnServer(
        GlobalPosition position,
        Vector3 carrierVelocity = default,
        float radius = VeilProfile.CloudRadiusM,
        float durationS = VeilProfile.CloudDurationS,
        uint aircraftId = 0u,
        byte podIndex = 0,
        byte tubeIndex = 0,
        byte podAmmo = 0)
    {
        uint id = ++nextCloudId;
        if (id == 0u) id = ++nextCloudId;
        float now = Time.time;
        Clouds.Add(new Cloud
        {
            Id = id,
            Position = position,
            WakeVelocity = carrierVelocity * VeilProfile.WakeCarryFactor,
            MaxRadius = radius,
            SpawnedAt = now,
            DurationS = durationS,
            ExpiresAt = now + durationS,
        });
        HasActive = Clouds.Count > 0;
        VeilCloudFx.Sync(id, position, carrierVelocity, radius, durationS, active: true, isSnapshot: false);
        VeilNet.BroadcastCloud(id, position, carrierVelocity, radius, durationS, active: true, isSnapshot: false, aircraftId, podIndex, tubeIndex, podAmmo);
        return id;
    }

    internal static void SyncFromServer(uint cloudId, GlobalPosition position, Vector3 carrierVelocity, float radius, float remainingS, bool active, bool isSnapshot)
    {
        int idx = FindIndex(cloudId);
        if (!active)
        {
            if (idx >= 0) Clouds.RemoveAt(idx);
            HasActive = Clouds.Count > 0;
            return;
        }
        float now = Time.time;
        float fullDuration = Mathf.Max(remainingS, VeilProfile.CloudDurationS);
        var entry = new Cloud
        {
            Id = cloudId,
            Position = position,
            WakeVelocity = isSnapshot ? Vector3.zero : carrierVelocity * VeilProfile.WakeCarryFactor,
            MaxRadius = radius,
            SpawnedAt = isSnapshot ? now - Mathf.Max(0f, fullDuration - remainingS) : now,
            DurationS = fullDuration,
            ExpiresAt = now + remainingS,
        };
        if (idx >= 0) Clouds[idx] = entry;
        else Clouds.Add(entry);
        HasActive = Clouds.Count > 0;
    }

    internal static void StepDrift(float dt)
    {
        if (!HasActive || dt <= 0f) return;
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 wind = level != null ? level.GetWind() * VeilProfile.WindDriftFactor : Vector3.zero;
        float decay = Mathf.Exp(-VeilProfile.WakeDragRate * dt);
        for (int i = 0; i < Clouds.Count; i++)
        {
            Cloud c = Clouds[i];
            c.WakeVelocity *= decay;
            Vector3 move = (c.WakeVelocity + wind) * dt;
            c.Position = new GlobalPosition(c.Position.x + move.x, c.Position.y + move.y, c.Position.z + move.z);
            Clouds[i] = c;
            VeilCloudFx.UpdateAnchor(c.Id, c.Position);
        }
    }

    internal static void SendSnapshots(INetworkPlayer peer)
    {
        if (peer == null || NetHub.Live == null) return;
        float now = Time.time;
        for (int i = 0; i < Clouds.Count; i++)
        {
            Cloud c = Clouds[i];
            float remaining = c.ExpiresAt - now;
            if (remaining <= 0.5f) continue;
            NetHub.Live.SendTo(peer, new VeilCloudSync
            {
                Protocol = VeilNet.ProtocolVersion,
                CloudId = c.Id,
                Position = c.Position.AsVector3(),
                Velocity = Vector3.zero,
                Radius = c.MaxRadius,
                RemainingS = remaining,
                Active = true,
                IsSnapshot = true,
            });
        }
    }

    internal static void PruneExpired()
    {
        if (!HasActive) return;
        float now = Time.time;
        bool isServer = GameAccess.IsServer();
        for (int i = Clouds.Count - 1; i >= 0; i--)
        {
            Cloud c = Clouds[i];
            if (now < c.ExpiresAt) continue;
            Clouds.RemoveAt(i);
            VeilCloudFx.Sync(c.Id, c.Position, Vector3.zero, c.MaxRadius, 0f, active: false, isSnapshot: false);
            if (isServer) VeilNet.BroadcastCloud(c.Id, c.Position, Vector3.zero, c.MaxRadius, 0f, active: false, isSnapshot: false);
        }
        HasActive = Clouds.Count > 0;
    }

    internal static void Clear()
    {
        Clouds.Clear();
        HasActive = false;
        nextCloudId = 0u;
        VeilCloudFx.ClearAll();
    }

    private static int FindIndex(uint id)
    {
        for (int i = 0; i < Clouds.Count; i++)
            if (Clouds[i].Id == id) return i;
        return -1;
    }
}

internal sealed class VeilService : MonoBehaviour, ISceneService
{
    private float nextPrune;

    public void ResetForScene()
    {
        VeilPodService.Clear();
        VeilCloudRegistry.Clear();
        TempestRuntime.Clear();
        SkywebRuntime.Clear();
        nextPrune = 0f;
    }

    private void OnDestroy() => ResetForScene();

    private void Update()
    {
        if (!VeilCloudRegistry.HasActive) return;
        VeilCloudRegistry.StepDrift(Time.deltaTime);
        if (Time.time < nextPrune) return;
        nextPrune = Time.time + 0.5f;
        VeilCloudRegistry.PruneExpired();
    }
}

/// <summary>
/// Steers each falling FAE-500 Tempest fuel-air bomb, spreads its aerosol cloud above the ground, then ignites it; the host
/// adds the fire damage and the ground fires.
/// </summary>
internal static class TempestRuntime
{
    private sealed class State
    {
        public Unit Target;
        public GlobalPosition Aimpoint;
        public GlobalPosition CloudCenter;
        public bool Dispersed;
        public float DispersedAt;
        public bool Ignited;
    }

    private static readonly Dictionary<Missile, State> Active = new Dictionary<Missile, State>();
    private static readonly Collider[] FireOverlapScratch = new Collider[96];
    private static readonly HashSet<UnitPart> ScorchedParts = new HashSet<UnitPart>();

    internal static void Clear()
    {
        Active.Clear();
        ScorchedParts.Clear();
    }

    internal static void Init(Missile missile, Unit target, GlobalPosition aimpoint)
    {
        if (missile == null) return;
        Active[missile] = new State
        {
            Target = target,
            Aimpoint = target != null && !target.disabled ? target.GlobalPosition() : aimpoint,
        };
        missile.Arm();
        missile.onDisableUnit += OnDisabled;
    }

    internal static void Tick(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return;
        if (!s.Dispersed)
        {
            if (s.Target != null && !s.Target.disabled) s.Aimpoint = s.Target.GlobalPosition();
            missile.SetAimpoint(s.Aimpoint, Vector3.zero);
            missile.UpdateRadarAlt();
            float vy = missile.rb != null ? missile.rb.linearVelocity.y : 0f;
            if (TempestProfile.ShouldDisperse(missile.timeSinceSpawn, missile.radarAlt, vy))
                BeginDisperse(missile, s);
            return;
        }

        if (!s.Ignited && TempestProfile.ShouldIgnite(Time.time - s.DispersedAt))
            Ignite(missile, s);
    }

    internal static void SlowCheck(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return;
        if (!missile.IsTangible() && missile.timeSinceSpawn > 1.2f) missile.SetTangible(true);
        if (!s.Dispersed && missile.timeSinceSpawn >= TempestProfile.LifetimeS)
            BeginDisperse(missile, s);
    }

    private static void BeginDisperse(Missile missile, State s)
    {
        s.Dispersed = true;
        s.DispersedAt = Time.time;
        s.CloudCenter = missile.GlobalPosition();
        missile.impactFuse = false;
        if (missile.rb != null)
        {
            missile.rb.linearVelocity *= 0.15f;
            missile.rb.useGravity = false;
        }
        if (GameAccess.IsServer())
            TempestNet.BroadcastStage(TempestNet.StageDisperse, s.CloudCenter, TempestProfile.AerosolRadiusM);
    }

    private static void Ignite(Missile missile, State s)
    {
        s.Ignited = true;
        if (GameAccess.IsServer())
        {
            TempestNet.BroadcastStage(TempestNet.StageIgnite, s.CloudCenter, TempestProfile.AerosolRadiusM);
            ApplyThermobaricFire(s.CloudCenter, missile.ownerID);
            IgniteGroundFires(s.CloudCenter);
        }
        missile.Detonate(Vector3.up, hitArmor: false, hitTerrain: false);
    }

    private static void ApplyThermobaricFire(GlobalPosition center, PersistentID dealer)
    {
        Vector3 localCenter = center.ToLocalPosition();
        float radius = TempestProfile.AerosolRadiusM * 0.7f;
        int count = Physics.OverlapSphereNonAlloc(localCenter, radius, FireOverlapScratch, ~(PhysicsLayers.ExclusionZonesMask.value | PhysicsLayers.MusicAreaMask.value), QueryTriggerInteraction.Ignore);
        ScorchedParts.Clear();
        for (int i = 0; i < count; i++)
        {
            Collider c = FireOverlapScratch[i];
            if (c == null) continue;
            UnitPart part = c.GetComponentInParent<UnitPart>();
            if (part == null || part.parentUnit == null || part.parentUnit.disabled || !ScorchedParts.Add(part)) continue;
            float dist = Vector3.Distance(localCenter, part.transform.position);
            float falloff = Mathf.Clamp01(1f - dist / radius);
            if (falloff <= 0.05f) continue;
            part.TakeDamage(0f, 0f, 1f, TempestProfile.FireDamage * falloff, 0f, dealer);
        }
        ScorchedParts.Clear();
    }

    private static void IgniteGroundFires(GlobalPosition center)
    {
        for (int i = 0; i < TempestProfile.IgnitionPointCount; i++)
        {
            Vector2 offset = TempestProfile.IgnitionPointOffset(i, TempestProfile.IgnitionPointCount);
            GlobalPosition pt = center + new Vector3(offset.x, 0f, offset.y);
            WorldFireService.TryIgnite(pt);
        }
    }

    private static void OnDisabled(Unit unit)
    {
        unit.onDisableUnit -= OnDisabled;
        if (unit is Missile m && Active.TryGetValue(m, out State s))
        {
            if (!s.Ignited && GameAccess.IsServer())
                IgniteGroundFires(m.GlobalPosition());
            Active.Remove(m);
        }
    }
}

internal sealed class ViperCarrierService : MonoBehaviour, ISceneService
{
    private float nextSweep;

    public void ResetForScene()
    {
        nextSweep = 0f;
        PruneExcludedCarriers();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextSweep) return;
        nextSweep = Time.unscaledTime + 1.5f;
        PruneExcludedCarriers();
    }

    internal static void PruneExcludedCarriers()
    {
        WeaponMount viper = RuntimeStores.Mount(VanguardKeys.ViperMount);
        Encyclopedia e = GameAccess.EncyclopediaOrNull;
        if (viper == null || e == null) return;
        for (int i = 0; i < e.aircraft.Count; i++)
        {
            AircraftDefinition def = e.aircraft[i];
            if (def == null || ViperProfile.IsCarrierAllowed(def.jsonKey) || def.unitPrefab == null) continue;
            WeaponManager wm = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (wm == null || wm.hardpointSets == null) continue;
            for (int s = 0; s < wm.hardpointSets.Length; s++)
                wm.hardpointSets[s].weaponOptions.Remove(viper);
        }
        for (int i = 0; i < UnitRegistry.allAircraft.Count; i++)
        {
            Aircraft ac = UnitRegistry.allAircraft[i];
            if (ac == null || ac.definition == null || ViperProfile.IsCarrierAllowed(ac.definition.jsonKey)) continue;
            if (ac.weaponManager == null || ac.weaponManager.hardpointSets == null) continue;
            for (int s = 0; s < ac.weaponManager.hardpointSets.Length; s++)
                ac.weaponManager.hardpointSets[s].weaponOptions.Remove(viper);
        }
    }

    internal static bool Blocks(HardpointSet set, Loadout loadout)
    {
        if (set == null || loadout == null || loadout.mounts == null) return false;
        WeaponMount viper = RuntimeStores.Mount(VanguardKeys.ViperMount);
        if (viper == null || !loadout.mounts.Exists(m => m.WeaponMount == viper)) return false;
        if (Encyclopedia.Lookup != null &&
            Encyclopedia.Lookup.TryGetValue(ViperProfile.ExcludedAircraft, out UnitDefinition def) &&
            def is AircraftDefinition ad && ad.unitPrefab != null)
        {
            WeaponManager wm = ad.unitPrefab.GetComponentInChildren<WeaponManager>(true);
            if (wm != null && wm.hardpointSets != null && Array.IndexOf(wm.hardpointSets, set) >= 0)
                return true;
        }
        return false;
    }
}

internal sealed class ViperManualTracker : MonoBehaviour
{
    private Turret turret;
    private Aircraft aircraft;
    private float nextTrack;

    private void Awake()
    {
        turret = GetComponentInChildren<Turret>(true);
        aircraft = AircraftParts.OwnerOf(this) as Aircraft;
    }

    private void Update()
    {
        if (turret == null || aircraft == null || aircraft.disabled || !aircraft.LocalSim) return;
        if (Time.time < nextTrack) return;
        nextTrack = Time.time + 0.15f;

        WeaponManager wm = aircraft.weaponManager;
        WeaponStation selected = wm != null ? wm.currentWeaponStation : null;
        if (selected == null || selected.WeaponInfo == null || selected.WeaponInfo.name != VanguardKeys.ViperInfo) return;

        List<Unit> targets = wm.GetTargetList();
        if (targets == null || targets.Count == 0) return;
        Unit pick = targets[0];
        if (pick == null || pick.disabled || pick.NetworkHQ == aircraft.NetworkHQ) return;
        Vector3 toTarget = pick.transform.position - transform.position;
        if (ViperProfile.CanManualTrack(aircraft.transform.forward, toTarget, ViperProfile.MaxRangeM) &&
            aircraft.weaponStations != null && selected.Number < aircraft.weaponStations.Count)
            turret.SetTarget(pick.persistentID, selected.Number);
    }
}

/// <summary>
/// Flies each AM-40 Skyweb parachute air mine: slows it to a gentle descent, sets it off when a hostile aircraft or missile
/// comes close, and ends it when its hang time runs out.
/// </summary>
internal static class SkywebRuntime
{
    private sealed class State
    {
        public float HangLifetimeS;
        public float NextProxCheckAt;
        public bool Triggered;
    }

    private static readonly Dictionary<Missile, State> Active = new Dictionary<Missile, State>();
    private static readonly List<Unit> GridScratch = new List<Unit>(32);

    internal static void Clear()
    {
        Active.Clear();
        GridScratch.Clear();
    }

    internal static void Init(Missile missile)
    {
        if (missile == null) return;
        float seed = unchecked((uint)missile.GetInstanceID()) % 997 / 997f;
        Active[missile] = new State
        {
            HangLifetimeS = SkywebProfile.HangLifetimeS(seed),
            NextProxCheckAt = SkywebProfile.ArmDelayS,
        };
        missile.Arm();
        missile.onDisableUnit += OnDisabled;
    }

    internal static void Tick(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s) || s.Triggered) return;
        float age = missile.timeSinceSpawn;

        // Parachute retardation: brake horizontal velocity and settle cleanly to 6 m/s descent.
        if (missile.rb != null)
        {
            Vector3 desired = new Vector3(0f, -SkywebProfile.SinkSpeedMs, 0f);
            Vector3 accel = (desired - missile.rb.linearVelocity) * 3.5f;
            if (missile.rb.useGravity) accel -= Physics.gravity;
            missile.rb.AddForce(accel, ForceMode.Acceleration);
        }

        if (!SkywebProfile.IsArmed(age) || age < s.NextProxCheckAt) return;
        s.NextProxCheckAt = age + 0.15f;

        GlobalPosition selfPos = missile.GlobalPosition();
        FactionHQ ownHq = missile.NetworkHQ;
        BattlefieldGrid.GetUnitsInRangeNonAlloc(selfPos, SkywebProfile.ProxRadiusM, GridScratch);
        for (int i = 0; i < GridScratch.Count; i++)
        {
            Unit candidate = GridScratch[i];
            if (candidate == null || candidate == missile || candidate.disabled) continue;
            bool isHostile = ownHq == null || (candidate.NetworkHQ != null && candidate.NetworkHQ != ownHq);
            bool isAir = candidate is Aircraft || candidate is Missile;
            float dist = FastMath.Distance(selfPos, candidate.GlobalPosition());
            if (!SkywebProfile.ShouldTriggerProximity(age, isHostile, isAir, dist)) continue;

            s.Triggered = true;
            Vector3 toTarget = candidate.transform.position - missile.transform.position;
            Vector3 fragDir = toTarget.sqrMagnitude > 1e-4f ? toTarget.normalized : Vector3.up;
            if (GameAccess.IsServer())
                DamageEffects.ArmorPenetrate(missile.transform.position, fragDir * 950f, 950f, SkywebProfile.PierceDamage, 0f, missile.ownerID);
            missile.Detonate(fragDir, hitArmor: false, hitTerrain: false);
            return;
        }
    }

    internal static void SlowCheck(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return;
        if (!missile.IsTangible() && missile.timeSinceSpawn > 1.0f) missile.SetTangible(true);
        if (missile.timeSinceSpawn >= s.HangLifetimeS || missile.GlobalPosition().y <= 0.5f)
            missile.Detonate(Vector3.up, hitArmor: false, hitTerrain: false);
    }

    private static void OnDisabled(Unit unit)
    {
        unit.onDisableUnit -= OnDisabled;
        if (unit is Missile m) Active.Remove(m);
    }
}
