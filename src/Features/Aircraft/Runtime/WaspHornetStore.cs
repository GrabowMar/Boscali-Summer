using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the MGR-40 Wasp guided and FFAR-40 Hornet unguided rockets with their pods, and holds the multi-tube pod and
/// network prefab steps that other Vanguard stores share.
/// </summary>
internal static class WaspHornetStore
{
    private const string DonorPod = "RocketPod1_single";
    private static readonly string[] WaspCarriers =
    {
        "RocketPod1_single",
        "RocketPod1_triple",
        "AGM1_single",
        "AGM1_double",
        "AGM2_6Pod",
        "gun_20mm_pod",
        "gun_20mm_VTOLTrainer1_pod",
    };

    private static readonly string[] HornetCarriers =
    {
        "RocketPod1_single",
        "RocketPod1_triple",
        "AGM1_single",
        "gun_20mm_pod",
        "gun_20mm_VTOLTrainer1_pod",
    };

    private static MissileDefinition waspDef;
    private static WeaponInfo waspInfo;
    private static GameObject waspPrefab;
    private static bool waspFailed;
    private static ClientObjectManager waspRegisteredWith;

    private static MissileDefinition hornetDef;
    private static WeaponInfo hornetInfo;
    private static GameObject hornetPrefab;
    private static bool hornetFailed;
    private static ClientObjectManager hornetRegisteredWith;

    private static Sprite waspIcon, hornetIcon;
    private static bool waspIconLoaded, hornetIconLoaded;

    internal static void Reset()
    {
        waspRegisteredWith = null;
        hornetRegisteredWith = null;
        waspIcon = hornetIcon = null;
        waspIconLoaded = hornetIconLoaded = false;
    }

    public static void Register()
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.WaspMount,
            Donor = DonorPod,
            Carriers = WaspCarriers,
            Ready = BuildWaspMissile,
            Build = BuildWaspPod,
            AiPicks = true,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.HornetMount,
            Donor = DonorPod,
            Carriers = HornetCarriers,
            Ready = BuildHornetMissile,
            Build = BuildHornetPod,
            AiPicks = true,
        });
    }

    internal static void EnsureRegistered(bool byGame)
    {
        RegisterNetworkPrefab(waspDef, waspPrefab, byGame, ref waspRegisteredWith);
        RegisterNetworkPrefab(hornetDef, hornetPrefab, byGame, ref hornetRegisteredWith);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allInfos)
    {
        if (encyclopedia != null)
        {
            for (int i = 0; i < encyclopedia.missiles.Count; i++)
            {
                MissileDefinition def = encyclopedia.missiles[i];
                if (def == null) continue;
                if (def.jsonKey == VanguardKeys.Wasp)
                {
                    def.unitName = WaspProfile.Name;
                    def.description = WaspProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Wasp);
                }
                else if (def.jsonKey == VanguardKeys.Hornet)
                {
                    def.unitName = HornetProfile.Name;
                    def.description = HornetProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Hornet);
                }
            }
        }
        if (allInfos == null) return;
        for (int i = 0; i < allInfos.Length; i++)
        {
            WeaponInfo wi = allInfos[i];
            if (wi == null) continue;
            if (wi.name == VanguardKeys.WaspInfo)
            {
                wi.weaponName = WaspProfile.Name;
                wi.shortName = WaspProfile.ShortName;
                wi.description = WaspProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Wasp);
                Sprite icon = GetWaspIcon();
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.HornetInfo)
            {
                wi.weaponName = HornetProfile.Name;
                wi.shortName = HornetProfile.ShortName;
                wi.description = HornetProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Hornet);
                Sprite icon = GetHornetIcon();
                if (icon != null) wi.weaponIcon = icon;
            }
        }
    }

    private static bool BuildWaspMissile()
    {
        if (waspDef != null) return true;
        if (waspFailed || Encyclopedia.Lookup == null) return false;
        if (!TryFindMissileDonor("AGM1", "Rocket1", out MissileDefinition donor)) return false;

        try
        {
            waspPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Wasp);
            Missile m = waspPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Wasp) != null)
            {
                StoreArt.Replace(waspPrefab.transform, StoreArt.Wasp, f => f.GetComponent<ParticleSystemRenderer>() != null);
            }
            else
            {
                ScaleVisualChildren(waspPrefab.transform, 0.42f);
            }

            foreach (MissileSeeker old in waspPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);

            WaspSmartSeeker seeker = waspPrefab.AddComponent<WaspSmartSeeker>();
            seeker.missile = m;
            seeker.proximityFuse = true;
            seeker.triggerMissileWarning = true;
            m.seeker = seeker;

            waspInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            waspInfo.name = VanguardKeys.WaspInfo;
            waspInfo.weaponName = WaspProfile.Name;
            waspInfo.shortName = WaspProfile.ShortName;
            waspInfo.description = WaspProfile.Description;
            waspInfo.massPerRound = WaspProfile.RoundMassKg;
            waspInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Wasp);
            waspInfo.blastDamage = WaspProfile.BlastYield;
            waspInfo.pierceDamage = WaspProfile.PierceDamage;
            waspInfo.fireInterval = WaspProfile.RippleIntervalS;
            waspInfo.maxSpeed = 540f;
            waspInfo.missile = true;
            waspInfo.bomb = waspInfo.glideBomb = waspInfo.nuclear = waspInfo.strategic = waspInfo.boresight = false;
            waspInfo.laserGuided = true;
            waspInfo.pK = 0.72f;
            waspInfo.effectiveness = new RoleIdentity { antiSurface = 0.68f, antiAir = 0.55f, antiMissile = 0.15f };
            waspInfo.targetRequirements = new TargetRequirements
            {
                minRange = WaspProfile.MinRangeM,
                maxRange = WaspProfile.LaserMaxRangeM,
                maxSpeed = WaspProfile.MaxTargetSpeedMs,
            };
            waspInfo.weaponPrefab = waspPrefab;
            Sprite icon = GetWaspIcon();
            if (icon != null) waspInfo.weaponIcon = icon;

            waspDef = UnityEngine.Object.Instantiate(donor);
            waspDef.name = waspDef.jsonKey = VanguardKeys.Wasp;
            waspDef.unitName = WaspProfile.Name;
            waspDef.description = WaspProfile.Description;
            waspDef.value = VanguardPrices.Munition(VanguardKeys.Wasp);
            waspDef.mass = WaspProfile.RoundMassKg;
            waspDef.length = 1.10f;
            waspDef.width = 0.08f;
            waspDef.height = 0.08f;
            waspDef.radarSize = 0.02f;
            waspDef.unitPrefab = waspPrefab;

            m.definition = waspDef;
            m.info = waspInfo;
            m.mass = WaspProfile.RoundMassKg;
            m.blastYield = WaspProfile.BlastYield;
            m.pierceDamage = WaspProfile.PierceDamage;
            m.gLimit = WaspProfile.GLimit;
            m.maxTurnRate = WaspProfile.MaxTurnRateDegS;
            m.impactFuse = true;
            m.impactFuseDelay = 0f;
            if (m.motors != null)
            {
                for (int i = 0; i < m.motors.Length; i++)
                {
                    m.motors[i].thrust = WaspProfile.ThrustN;
                    m.motors[i].burnTime = WaspProfile.BurnTimeS;
                    m.motors[i].fuelMass = WaspProfile.FuelMassKg;
                }
            }

            waspPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Wasp;
            RuntimeStores.AppendMissile(waspDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            waspFailed = true;
            PatchGuard.Report("Vanguard.WaspStore.Missile", ex);
            return false;
        }
    }

    private static void BuildWaspPod(WeaponMount mount)
    {
        BuildMultiTubePod(
            mount,
            waspInfo,
            WaspProfile.PodName,
            WaspProfile.TubeCount,
            WaspProfile.EmptyPodMassKg,
            WaspProfile.LoadedPodMassKg,
            StoreArt.WaspPod,
            i => WaspProfile.HoneycombTubeOffset(i));
    }

    private static bool BuildHornetMissile()
    {
        if (hornetDef != null) return true;
        if (hornetFailed || Encyclopedia.Lookup == null) return false;
        if (!TryFindMissileDonor("Rocket1", "AGM1", out MissileDefinition donor)) return false;

        try
        {
            hornetPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Hornet);
            Missile m = hornetPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Hornet) != null)
            {
                StoreArt.Replace(hornetPrefab.transform, StoreArt.Hornet, f => f.GetComponent<ParticleSystemRenderer>() != null);
            }
            else
            {
                ScaleVisualChildren(hornetPrefab.transform, 0.55f);
            }

            foreach (MissileSeeker old in hornetPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);

            BallisticRocketSeeker seeker = hornetPrefab.AddComponent<BallisticRocketSeeker>();
            seeker.missile = m;
            seeker.triggerMissileWarning = false;
            seeker.proximityFuse = false;
            seeker.ApplyDispersion = true;
            seeker.ArmOnLaunch = true;
            seeker.LifetimeS = HornetProfile.LifetimeS;
            m.seeker = seeker;

            hornetInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            hornetInfo.name = VanguardKeys.HornetInfo;
            hornetInfo.weaponName = HornetProfile.Name;
            hornetInfo.shortName = HornetProfile.ShortName;
            hornetInfo.description = HornetProfile.Description;
            hornetInfo.massPerRound = HornetProfile.RoundMassKg;
            hornetInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Hornet);
            hornetInfo.blastDamage = HornetProfile.BlastYield;
            hornetInfo.pierceDamage = HornetProfile.PierceDamage;
            hornetInfo.fireInterval = HornetProfile.RippleIntervalS;
            hornetInfo.maxSpeed = HornetProfile.MaxSpeedMs;
            hornetInfo.missile = true;
            hornetInfo.boresight = true;
            hornetInfo.bomb = hornetInfo.glideBomb = hornetInfo.laserGuided = hornetInfo.nuclear = hornetInfo.strategic = false;
            hornetInfo.pK = 0.25f;
            hornetInfo.effectiveness = new RoleIdentity { antiSurface = 0.65f, antiAir = 0.05f, antiMissile = 0f };
            hornetInfo.targetRequirements = new TargetRequirements
            {
                minRange = 150f,
                maxRange = HornetProfile.MaxRangeM,
                maxSpeed = 60f,
            };
            hornetInfo.weaponPrefab = hornetPrefab;
            Sprite icon = GetHornetIcon();
            if (icon != null) hornetInfo.weaponIcon = icon;

            hornetDef = UnityEngine.Object.Instantiate(donor);
            hornetDef.name = hornetDef.jsonKey = VanguardKeys.Hornet;
            hornetDef.unitName = HornetProfile.Name;
            hornetDef.description = HornetProfile.Description;
            hornetDef.value = VanguardPrices.Munition(VanguardKeys.Hornet);
            hornetDef.mass = HornetProfile.RoundMassKg;
            hornetDef.length = 0.95f;
            hornetDef.width = 0.06f;
            hornetDef.height = 0.06f;
            hornetDef.radarSize = 0.015f;
            hornetDef.unitPrefab = hornetPrefab;

            m.definition = hornetDef;
            m.info = hornetInfo;
            m.mass = HornetProfile.RoundMassKg;
            m.blastYield = HornetProfile.BlastYield;
            m.pierceDamage = HornetProfile.PierceDamage;
            m.gLimit = 2f;
            m.maxTurnRate = 0f;
            m.torque = 0f;
            m.impactFuse = true;
            m.impactFuseDelay = 0f;
            if (m.motors != null)
            {
                for (int i = 0; i < m.motors.Length; i++)
                {
                    m.motors[i].thrust = HornetProfile.ThrustN;
                    m.motors[i].burnTime = HornetProfile.BurnTimeS;
                    m.motors[i].fuelMass = HornetProfile.FuelMassKg;
                }
            }

            hornetPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Hornet;
            RuntimeStores.AppendMissile(hornetDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            hornetFailed = true;
            PatchGuard.Report("Vanguard.HornetStore.Missile", ex);
            return false;
        }
    }

    private static void BuildHornetPod(WeaponMount mount)
    {
        BuildMultiTubePod(
            mount,
            hornetInfo,
            HornetProfile.PodName,
            HornetProfile.TubeCount,
            HornetProfile.EmptyPodMassKg,
            HornetProfile.LoadedPodMassKg,
            StoreArt.HornetPod,
            i => HornetProfile.DrumTubeOffset(i));
    }

    internal static void BuildMultiTubePod(
        WeaponMount mount,
        WeaponInfo tubeInfo,
        string mountName,
        int tubeCount,
        float emptyMassKg,
        float loadedMassKg,
        string podArtName,
        Func<int, Vector2> offsetAt)
    {
        GameObject root = mount.prefab;
        MountedMissile[] existing = root.GetComponentsInChildren<MountedMissile>(true);
        if (existing.Length == 0) throw new InvalidOperationException(mountName + " donor has no MountedMissile tubes");

        MountedMissile template = existing[0];
        Transform tubeParent = template.transform.parent != null ? template.transform.parent : root.transform;
        Vector3 baseLocalPos = template.transform.localPosition;
        Quaternion baseLocalRot = template.transform.localRotation;

        for (int i = 1; i < existing.Length; i++)
            if (existing[i] != null) UnityEngine.Object.DestroyImmediate(existing[i].gameObject);

        bool replacedShell = StoreArt.Prefab(podArtName) != null;
        if (replacedShell)
        {
            StoreArt.Replace(root.transform, podArtName, f => f.transform.IsChildOf(template.transform));
        }

        // Hide individual donor rocket meshes on multi-tube pods (tubes sit inside pod housing cleanly).
        foreach (Renderer r in template.GetComponentsInChildren<Renderer>(true))
            r.enabled = false;
        template.info = tubeInfo;
        if (template.deploySound == null)
        {
            WeaponMount soundDonor = RuntimeStores.FindMount("AGM1_single");
            MountedMissile donorTube = soundDonor != null && soundDonor.prefab != null
                ? soundDonor.prefab.GetComponentInChildren<MountedMissile>(true)
                : null;
            if (donorTube != null && donorTube.deploySound != null)
            {
                template.deploySound = donorTube.deploySound;
                template.deployVolume = donorTube.deployVolume > 0f ? donorTube.deployVolume : 0.45f;
            }
        }

        Vector2 firstOffset = offsetAt(0);
        template.transform.localPosition = new Vector3(firstOffset.x, firstOffset.y, baseLocalPos.z);
        template.transform.localRotation = baseLocalRot;
        template.name = "Tube_00";

        for (int i = 1; i < tubeCount; i++)
        {
            GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, tubeParent, false);
            clone.name = "Tube_" + i.ToString("D2");
            Vector2 off = offsetAt(i);
            clone.transform.localPosition = new Vector3(off.x, off.y, baseLocalPos.z);
            clone.transform.localRotation = baseLocalRot;
            MountedMissile cell = clone.GetComponent<MountedMissile>();
            if (cell != null) cell.info = tubeInfo;
        }

        mount.info = tubeInfo;
        mount.mountName = mountName;
        mount.ammo = tubeCount;
        mount.emptyMass = emptyMassKg;
        mount.mass = loadedMassKg;
        mount.emptyCost = 0f;
    }

    internal static bool TryFindMissileDonor(string primaryKey, string fallbackKey, out MissileDefinition donor)
    {
        donor = null;
        if (Encyclopedia.Lookup == null) return false;
        if (Encyclopedia.Lookup.TryGetValue(primaryKey, out UnitDefinition first) && first is MissileDefinition m1 && m1.unitPrefab != null)
        {
            donor = m1;
            return true;
        }
        if (Encyclopedia.Lookup.TryGetValue(fallbackKey, out UnitDefinition second) && second is MissileDefinition m2 && m2.unitPrefab != null)
        {
            donor = m2;
            return true;
        }
        return false;
    }

    internal static void ScaleVisualChildren(Transform root, float factor)
    {
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.transform == root) continue;
            mf.transform.localScale *= factor;
        }
    }

    internal static void RegisterNetworkPrefab(MissileDefinition def, GameObject prefab, bool byGame, ref ClientObjectManager registeredWith)
    {
        NetworkManagerNuclearOption manager = GameAccess.NetworkManagerOrNull;
        ClientObjectManager objects = manager != null ? manager.ClientObjectManager : null;
        if (objects == null || prefab == null) return;
        if (byGame)
        {
            Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
            if (def != null && encyclopedia != null && encyclopedia.missiles.Contains(def)) registeredWith = objects;
            return;
        }
        if (objects == registeredWith || manager.Client == null || !manager.Client.Active) return;
        registeredWith = objects;
        objects.RegisterPrefab(prefab.GetComponent<NetworkIdentity>());
    }

    private static Sprite GetWaspIcon()
    {
        if (waspIconLoaded) return waspIcon;
        waspIconLoaded = true;
        waspIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Wasp_Icon.png", 100f, 1024 * 1024);
        return waspIcon;
    }

    private static Sprite GetHornetIcon()
    {
        if (hornetIconLoaded) return hornetIcon;
        hornetIconLoaded = true;
        hornetIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Hornet_Icon.png", 100f, 1024 * 1024);
        return hornetIcon;
    }
}

/// <summary>
/// Guides an MGR-40 Wasp rocket to its target, farther out and through smoke when the target is lased, bursts near
/// aircraft, and flies to the last known position once it loses track.
/// </summary>
internal sealed class WaspSmartSeeker : MissileSeeker
{
    private GlobalPosition lastKnownPos;
    private Vector3 lastKnownVel;
    private bool finsDeployed;
    private bool airTarget;
    private float nextCheckAt;
    private bool tracking;

    public override string GetSeekerType() => "Laser";

    public override float GetMinSpeed() => 60f;

    public override void Initialize(Unit target, GlobalPosition aimpoint)
    {
        targetUnit = target;
        lastKnownPos = target != null && !target.disabled ? target.GlobalPosition() : aimpoint;
        lastKnownVel = target != null && target.rb != null ? target.rb.linearVelocity : Vector3.zero;
        airTarget = target is Aircraft || target is Missile;
        tracking = target != null && !target.disabled;
        missile.seekerMode = tracking ? Missile.SeekerMode.activeLock : Missile.SeekerMode.passive;
        missile.Arm();
        if (airTarget && target != null && target.rb != null)
            missile.SetProxyFuse(target.transform, target.rb);
        missile.SetAimpoint(lastKnownPos, lastKnownVel);
    }

    public override void Seek()
    {
        if (missile == null || missile.disabled) return;
        float age = missile.timeSinceSpawn;
        if (!finsDeployed && age >= 0.15f)
        {
            missile.DeployFins();
            finsDeployed = true;
        }
        if (!missile.IsTangible() && age >= 0.35f)
            missile.SetTangible(true);

        if (age >= WaspProfile.LifetimeS || (age > 4.5f && missile.speed < 50f))
        {
            missile.Detonate(missile.rb != null ? missile.rb.linearVelocity : missile.transform.forward, false, false);
            return;
        }

        if (targetUnit != null && !targetUnit.disabled)
        {
            Vector3 selfPos = missile.transform.position;
            Vector3 targetPos = targetUnit.transform.position;
            Vector3 toTarget = targetPos - selfPos;
            float range = toTarget.magnitude;

            if (airTarget && missile.IsArmed() && range <= WaspProfile.AirProxyRadiusM)
            {
                missile.Detonate(missile.rb != null ? missile.rb.linearVelocity : toTarget, false, false);
                return;
            }

            if (age >= nextCheckAt)
            {
                nextCheckAt = age + 0.12f;
                bool lased = missile.NetworkHQ != null && missile.NetworkHQ.IsTargetLased(targetUnit);
                bool obscuredBySmoke = VeilCloudRegistry.HasActive && VeilCloudRegistry.IsObscured(selfPos, targetPos);
                float offBoresight = range > 1f ? Vector3.Angle(missile.transform.forward, toTarget) : 0f;
                Vector3 tVel = targetUnit.rb != null ? targetUnit.rb.linearVelocity : Vector3.zero;
                bool canTrack = WaspProfile.CanTrack(range, offBoresight, tVel.magnitude, lased, obscuredBySmoke);
                if (canTrack)
                {
                    // Laser-designated Wasp bypasses Veil smoke occlusion while still respecting solid terrain/buildings.
                    bool los = lased
                        ? !Physics.Linecast(selfPos, targetPos, out RaycastHit hit, PhysicsLayers.StaticsMask) ||
                          FastMath.InRange(hit.point, targetPos, targetUnit.maxRadius * 2f)
                        : targetUnit.LineOfSight(selfPos, 1000f);
                    tracking = los;
                }
                else
                {
                    tracking = false;
                }
            }

            if (tracking)
            {
                lastKnownPos = targetUnit.GlobalPosition();
                lastKnownVel = targetUnit.rb != null ? targetUnit.rb.linearVelocity : Vector3.zero;
                missile.SetAimpoint(lastKnownPos, lastKnownVel);
                return;
            }
        }
        missile.SetAimpoint(lastKnownPos, Vector3.zero);
    }
}

internal sealed class BallisticRocketSeeker : MissileSeeker
{
    public bool ApplyDispersion = true;
    public bool ArmOnLaunch = true;
    public float LifetimeS = HornetProfile.LifetimeS;

    private bool finsDeployed;
    private bool dispersionApplied;

    public override string GetSeekerType() => string.Empty;

    public override float GetMinSpeed() => 20f;

    public override void Initialize(Unit target, GlobalPosition aimpoint)
    {
        targetUnit = null;
        if (ArmOnLaunch) missile.Arm();
        if (ApplyDispersion && !dispersionApplied && missile.rb != null)
        {
            dispersionApplied = true;
            Vector2 disk = UnityEngine.Random.insideUnitCircle;
            Vector3 dir = HornetProfile.ApplyDispersion(
                missile.transform.forward,
                missile.transform.right,
                missile.transform.up,
                disk.x,
                disk.y);
            float speed = Mathf.Max(missile.rb.linearVelocity.magnitude, 20f);
            missile.rb.linearVelocity = dir * speed;
            missile.transform.rotation = Quaternion.LookRotation(dir, missile.transform.up);
        }
        missile.SetAimpoint(missile.GlobalPosition() + missile.transform.forward * 100000f, Vector3.zero);
    }

    public override void Seek()
    {
        if (missile == null || missile.disabled) return;
        float age = missile.timeSinceSpawn;
        if (!finsDeployed && age >= 0.12f)
        {
            missile.DeployFins();
            finsDeployed = true;
        }
        if (!missile.IsTangible() && age >= 0.30f)
            missile.SetTangible(true);

        if (age >= LifetimeS)
            missile.Detonate(missile.rb != null ? missile.rb.linearVelocity : Vector3.down, false, false);
    }
}
