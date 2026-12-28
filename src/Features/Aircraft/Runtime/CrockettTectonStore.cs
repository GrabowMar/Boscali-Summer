using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Modules;
using BoscaliSummer.Features.Airframes.Domain;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Builds the M-54 Crockett mini-nuke missile and the GBU-88 Tecton bunker buster from stock weapons, with their racks,
/// labels, icons and network registration.
/// </summary>
internal static class CrockettTectonStore
{
    private static readonly string[] CrockettSingleCarriers =
    {
        "AGM1_single",
        "AGM_heavy_single",
        "bomb_250_single",
        "RocketPod1_single",
        "ARM1_single",
    };

    private static readonly string[] CrockettDoubleCarriers =
    {
        "AGM1_double",
        "AGM1_double_compact",
        "AGM1_triple",
        "AGM_heavy_double",
        "bomb_250_glide_double",
        "bomb_500_single",
    };

    private static readonly string[] TectonCarriers =
    {
        "bomb_penetrator1",
        "bomb_500_single",
        "bomb_500_glide_single",
        "AGM_heavy_single",
        "ARM1_single",
        "bomb_penetrator1_internalx2",
    };

    private static MissileDefinition crockettDef;
    private static WeaponInfo crockettInfo;
    private static GameObject crockettPrefab;
    private static bool crockettFailed;
    private static ClientObjectManager crockettRegisteredWith;

    private static MissileDefinition tectonDef;
    private static WeaponInfo tectonInfo;
    private static GameObject tectonPrefab;
    private static bool tectonFailed;
    private static ClientObjectManager tectonRegisteredWith;

    private static Sprite crockettIcon, tectonIcon;
    private static bool crockettIconLoaded, tectonIconLoaded;

    public static void Register(ModuleContext context)
    {
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.CrockettSingle,
            Donor = "AGM1_single",
            Carriers = CrockettSingleCarriers,
            Ready = BuildCrockettMissile,
            Build = mount => BuildCrockettMount(mount, CrockettProfile.SingleName, 1, CrockettProfile.EmptySingleKg),
            AiPicks = false,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.CrockettDouble,
            Donor = "AGM1_double",
            Carriers = CrockettDoubleCarriers,
            Ready = BuildCrockettMissile,
            Build = mount => BuildCrockettMount(mount, CrockettProfile.DoubleName, 2, CrockettProfile.EmptyDoubleKg),
            AiPicks = false,
        });
        RuntimeStores.Add(new StoreRecipe
        {
            Key = VanguardKeys.TectonMount,
            Donor = "bomb_penetrator1",
            Carriers = TectonCarriers,
            Ready = BuildTectonMissile,
            Build = BuildTectonMount,
            AiPicks = true,
        });
        context.AddSceneService<TectonAttenuationService>(60);
    }

    internal static void EnsureRegistered(bool byGame)
    {
        WaspHornetStore.RegisterNetworkPrefab(crockettDef, crockettPrefab, byGame, ref crockettRegisteredWith);
        WaspHornetStore.RegisterNetworkPrefab(tectonDef, tectonPrefab, byGame, ref tectonRegisteredWith);
    }

    internal static void ApplyLabels(Encyclopedia encyclopedia, WeaponInfo[] allInfos)
    {
        if (encyclopedia != null)
        {
            for (int i = 0; i < encyclopedia.missiles.Count; i++)
            {
                MissileDefinition def = encyclopedia.missiles[i];
                if (def == null) continue;
                if (def.jsonKey == VanguardKeys.Crockett)
                {
                    def.unitName = CrockettProfile.Name;
                    def.description = CrockettProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Crockett);
                }
                else if (def.jsonKey == VanguardKeys.Tecton)
                {
                    def.unitName = TectonProfile.Name;
                    def.description = TectonProfile.Description;
                    def.value = VanguardPrices.Munition(VanguardKeys.Tecton);
                }
            }
        }
        if (allInfos == null) return;
        for (int i = 0; i < allInfos.Length; i++)
        {
            WeaponInfo wi = allInfos[i];
            if (wi == null) continue;
            if (wi.name == VanguardKeys.CrockettInfo)
            {
                wi.weaponName = CrockettProfile.Name;
                wi.shortName = CrockettProfile.ShortName;
                wi.description = CrockettProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Crockett);
                Sprite icon = GetCrockettIcon();
                if (icon != null) wi.weaponIcon = icon;
            }
            else if (wi.name == VanguardKeys.TectonInfo)
            {
                wi.weaponName = TectonProfile.Name;
                wi.shortName = TectonProfile.ShortName;
                wi.description = TectonProfile.Description;
                wi.costPerRound = VanguardPrices.Munition(VanguardKeys.Tecton);
                Sprite icon = GetTectonIcon();
                if (icon != null) wi.weaponIcon = icon;
            }
        }
    }

    // Clears per-session registration handles and icon lookup caches on module teardown (definitions survive in the
    // encyclopedia/persistent template holder and are reused on reinstall).
    internal static void Reset()
    {
        crockettRegisteredWith = null;
        tectonRegisteredWith = null;
        crockettIconLoaded = tectonIconLoaded = false;
        crockettIcon = tectonIcon = null;
    }

    private static bool BuildCrockettMissile()
    {
        if (crockettDef != null) return true;
        if (crockettFailed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("AGM1", "AGM2", out MissileDefinition agmDonor)) return false;
        if (!WaspHornetStore.TryFindMissileDonor("NuclearBomb1", "nuclearBomb1", out MissileDefinition nukeDonor)) return false;

        try
        {
            crockettPrefab = RuntimeStores.Template(agmDonor.unitPrefab, VanguardKeys.Crockett);
            Missile m = crockettPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Crockett) != null)
                StoreArt.Replace(crockettPrefab.transform, StoreArt.Crockett, f => f.GetComponent<ParticleSystemRenderer>() != null);
            else
                WaspHornetStore.ScaleVisualChildren(crockettPrefab.transform, 0.48f);

            // Clone vanilla explosion_1kt effects and set MushroomCloud.yield = 50,000 kg TNT (0.05 kt -> 0.368x cube-root cloud).
            Missile nukeMissile = nukeDonor.unitPrefab.GetComponent<Missile>();
            if (nukeMissile != null && nukeMissile.warhead != null && m.warhead != null)
            {
                var cloned = new Dictionary<GameObject, GameObject>(4);
                GameObject airSource = nukeMissile.warhead.airEffect != null
                    ? nukeMissile.warhead.airEffect
                    : VanguardWarheadFx.FindRootPrefab("explosion_1kt");
                m.warhead.airEffect = CloneScaledNukeEffect(airSource, "VG_Crockett_AirFx", cloned);
                m.warhead.armorEffect = CloneScaledNukeEffect(nukeMissile.warhead.armorEffect, "VG_Crockett_ArmorFx", cloned);
                m.warhead.terrainEffect = CloneScaledNukeEffect(nukeMissile.warhead.terrainEffect, "VG_Crockett_TerrainFx", cloned);
                GameObject underwaterSource = nukeMissile.warhead.underwaterEffect != null
                    ? nukeMissile.warhead.underwaterEffect
                    : airSource;
                m.warhead.underwaterEffect = CloneScaledNukeEffect(underwaterSource, "VG_Crockett_UnderwaterFx", cloned);
                GameObject waterSource = nukeMissile.warhead.waterSurfaceEffect;
                if (waterSource == null)
                    waterSource = VanguardWarheadFx.FindRootPrefab("WaterSurfaceExplosion_1kt");
                if (waterSource == null)
                    waterSource = VanguardWarheadFx.FindRootPrefab("WaterSurfaceExplosion_1000kg");
                m.warhead.waterSurfaceEffect = CloneScaledNukeEffect(waterSource, "VG_Crockett_WaterFx", cloned);
                if (nukeMissile.warhead.fizzleEffect != null)
                    m.warhead.fizzleEffect = nukeMissile.warhead.fizzleEffect;
            }

            crockettInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            crockettInfo.name = VanguardKeys.CrockettInfo;
            crockettInfo.weaponName = CrockettProfile.Name;
            crockettInfo.shortName = CrockettProfile.ShortName;
            crockettInfo.description = CrockettProfile.Description;
            crockettInfo.massPerRound = CrockettProfile.MassKg;
            crockettInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Crockett);
            crockettInfo.blastDamage = CrockettProfile.BlastYieldKgTnt;
            crockettInfo.pierceDamage = 250f;
            crockettInfo.airburstHeight = CrockettProfile.AirburstHeightM;
            crockettInfo.maxSpeed = CrockettProfile.MaxSpeedMs;
            // Critical classification lock: guided tactical nuclear missile (NOT bomb, NOT strategic, zero SA-74N bleed).
            crockettInfo.missile = CrockettProfile.IsMissile;
            crockettInfo.bomb = CrockettProfile.IsBomb;
            crockettInfo.nuclear = CrockettProfile.IsNuclear;
            crockettInfo.strategic = CrockettProfile.IsStrategic;
            crockettInfo.glideBomb = crockettInfo.laserGuided = crockettInfo.boresight = false;
            crockettInfo.effectiveness = new RoleIdentity { antiSurface = 0.95f, antiAir = 0.25f, antiMissile = 0f };
            crockettInfo.targetRequirements = new TargetRequirements
            {
                minRange = CrockettProfile.MinRangeM,
                maxRange = CrockettProfile.MaxRangeM,
                maxSpeed = 120f,
            };
            crockettInfo.weaponPrefab = crockettPrefab;
            Sprite icon = GetCrockettIcon();
            if (icon != null) crockettInfo.weaponIcon = icon;

            crockettDef = UnityEngine.Object.Instantiate(agmDonor);
            crockettDef.name = crockettDef.jsonKey = VanguardKeys.Crockett;
            crockettDef.unitName = CrockettProfile.Name;
            crockettDef.description = CrockettProfile.Description;
            crockettDef.value = VanguardPrices.Munition(VanguardKeys.Crockett);
            crockettDef.mass = CrockettProfile.MassKg;
            crockettDef.length = 1.15f;
            crockettDef.width = 0.28f;
            crockettDef.height = 0.28f;
            crockettDef.radarSize = 0.04f;
            crockettDef.unitPrefab = crockettPrefab;

            m.definition = crockettDef;
            m.info = crockettInfo;
            m.mass = CrockettProfile.MassKg;
            m.blastYield = CrockettProfile.BlastYieldKgTnt;
            m.pierceDamage = 250f;
            m.impactFuse = true;
            m.impactFuseDelay = 0f;

            crockettPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Crockett;
            RuntimeStores.AppendMissile(crockettDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            crockettFailed = true;
            PatchGuard.Report("Vanguard.CrockettStore.Missile", ex);
            return false;
        }
    }

    private static void BuildCrockettMount(WeaponMount mount, string mountName, int rounds, float emptyMassKg)
    {
        mount.info = crockettInfo;
        mount.mountName = mountName;
        mount.ammo = rounds;
        mount.emptyMass = emptyMassKg;
        mount.mass = emptyMassKg + rounds * CrockettProfile.MassKg;
        mount.emptyCost = 0f;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = crockettInfo;
            if (StoreArt.Prefab(StoreArt.Crockett) != null)
                StoreArt.Replace(station.transform, StoreArt.Crockett);
            else
                station.transform.localScale *= 0.55f;
        }
    }

    private static bool BuildTectonMissile()
    {
        if (tectonDef != null) return true;
        if (tectonFailed || Encyclopedia.Lookup == null) return false;
        if (!WaspHornetStore.TryFindMissileDonor("Bomb_penetrator1", "bomb_penetrator1", out MissileDefinition donor)) return false;

        try
        {
            tectonPrefab = RuntimeStores.Template(donor.unitPrefab, VanguardKeys.Tecton);
            Missile m = tectonPrefab.GetComponent<Missile>();

            if (StoreArt.Prefab(StoreArt.Tecton) != null)
                StoreArt.Replace(tectonPrefab.transform, StoreArt.Tecton, f => f.GetComponent<ParticleSystemRenderer>() != null);

            // Attach OpticalSeekerCruiseMissile so VanguardInitializePatch/VanguardFlight drives Tecton's Penetrator role.
            foreach (MissileSeeker old in tectonPrefab.GetComponents<MissileSeeker>())
                UnityEngine.Object.DestroyImmediate(old);
            OpticalSeekerCruiseMissile seeker = tectonPrefab.AddComponent<OpticalSeekerCruiseMissile>();
            seeker.missile = m;
            seeker.triggerMissileWarning = false;
            m.seeker = seeker;

            tectonInfo = UnityEngine.Object.Instantiate(m.GetWeaponInfo());
            tectonInfo.name = VanguardKeys.TectonInfo;
            tectonInfo.weaponName = TectonProfile.Name;
            tectonInfo.shortName = TectonProfile.ShortName;
            tectonInfo.description = TectonProfile.Description;
            tectonInfo.massPerRound = TectonProfile.MassKg;
            tectonInfo.costPerRound = VanguardPrices.Munition(VanguardKeys.Tecton);
            tectonInfo.blastDamage = TectonProfile.BlastYield;
            tectonInfo.pierceDamage = TectonProfile.PierceDamage;
            tectonInfo.maxSpeed = 760f;
            tectonInfo.glideBomb = true;
            tectonInfo.bomb = true;
            tectonInfo.missile = false;
            tectonInfo.laserGuided = true;
            tectonInfo.nuclear = tectonInfo.strategic = false;
            tectonInfo.effectiveness = new RoleIdentity { antiSurface = 1f, antiAir = 0f, antiMissile = 0f };
            tectonInfo.targetRequirements = new TargetRequirements
            {
                minRange = TectonProfile.MinRangeM,
                maxRange = TectonProfile.MaxRangeM,
                maxSpeed = 25f,
            };
            tectonInfo.weaponPrefab = tectonPrefab;
            Sprite icon = GetTectonIcon();
            if (icon != null) tectonInfo.weaponIcon = icon;

            tectonDef = UnityEngine.Object.Instantiate(donor);
            tectonDef.name = tectonDef.jsonKey = VanguardKeys.Tecton;
            tectonDef.unitName = TectonProfile.Name;
            tectonDef.description = TectonProfile.Description;
            tectonDef.value = VanguardPrices.Munition(VanguardKeys.Tecton);
            tectonDef.mass = TectonProfile.MassKg;
            tectonDef.length = 3.85f;
            tectonDef.width = 0.34f;
            tectonDef.height = 0.34f;
            tectonDef.unitPrefab = tectonPrefab;

            m.definition = tectonDef;
            m.info = tectonInfo;
            m.mass = TectonProfile.MassKg;
            m.blastYield = TectonProfile.BlastYield;
            m.pierceDamage = TectonProfile.PierceDamage;
            m.impactFuse = true;
            m.impactFuseDelay = TectonProfile.FuseDelayS;
            m.finArea = Mathf.Max(m.finArea, 0.45f);
            m.gLimit = 12f;
            m.maxTurnRate = 28f;

            tectonPrefab.GetComponent<NetworkIdentity>().PrefabHash = VanguardPrefabHashes.Tecton;
            RuntimeStores.AppendMissile(tectonDef);
            EnsureRegistered(false);
            return true;
        }
        catch (Exception ex)
        {
            tectonFailed = true;
            PatchGuard.Report("Vanguard.TectonStore.Missile", ex);
            return false;
        }
    }

    private static void BuildTectonMount(WeaponMount mount)
    {
        mount.info = tectonInfo;
        mount.mountName = TectonProfile.Name;
        mount.ammo = 1;
        mount.emptyMass = TectonProfile.EmptyRackKg;
        mount.mass = TectonProfile.EmptyRackKg + TectonProfile.MassKg;
        mount.emptyCost = 0f;
        foreach (MountedMissile station in mount.prefab.GetComponentsInChildren<MountedMissile>(true))
        {
            station.info = tectonInfo;
            if (StoreArt.Prefab(StoreArt.Tecton) != null)
                StoreArt.Replace(station.transform, StoreArt.Tecton);
        }
    }

    private static GameObject CloneScaledNukeEffect(GameObject source, string name, Dictionary<GameObject, GameObject> cache)
    {
        if (source == null) return null;
        if (cache.TryGetValue(source, out GameObject existing)) return existing;
        GameObject copy = RuntimeStores.Template(source, name);
        MushroomCloud cloud = copy.GetComponentInChildren<MushroomCloud>(true);
        if (cloud != null && GameRefs.NativeCore.MushroomCloudYieldRef != null)
            GameRefs.NativeCore.MushroomCloudYieldRef(cloud) = CrockettProfile.BlastYieldKgTnt;
        else
            // Non-mushroom blasts (the water column) have no yield-driven scale of their own.
            copy.transform.localScale *= CrockettProfile.CloudScale;
        cache[source] = copy;
        return copy;
    }

    private static Sprite GetCrockettIcon()
    {
        if (crockettIconLoaded) return crockettIcon;
        crockettIconLoaded = true;
        crockettIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Crockett_Icon.png", 100f, 1024 * 1024);
        return crockettIcon;
    }

    private static Sprite GetTectonIcon()
    {
        if (tectonIconLoaded) return tectonIcon;
        tectonIconLoaded = true;
        tectonIcon = AssetStore.Sprite("BoscaliSummer.Vanguard.Icons.Tecton_Icon.png", 100f, 1024 * 1024);
        return tectonIcon;
    }
}

internal sealed class CrockettAirburst : MonoBehaviour
{
    private Missile missile;

    internal static void Attach(Missile missile)
    {
        if (missile == null || missile.definition == null || missile.definition.jsonKey != VanguardKeys.Crockett) return;
        if (missile.GetComponent<CrockettAirburst>() != null) return;
        CrockettAirburst fuse = missile.gameObject.AddComponent<CrockettAirburst>();
        fuse.missile = missile;
    }

    private void FixedUpdate()
    {
        if (missile == null || missile.disabled || !missile.LocalSim || !missile.IsArmed()) return;
        missile.UpdateRadarAlt();
        float vy = missile.rb != null ? missile.rb.linearVelocity.y : 0f;
        bool hasTarget = missile.target != null && !missile.target.disabled;
        float horizDist = float.MaxValue;
        if (hasTarget)
        {
            Vector3 d = missile.target.transform.position - missile.transform.position;
            horizDist = Mathf.Sqrt(d.x * d.x + d.z * d.z);
        }
        if (CrockettProfile.ShouldAirburst(missile.timeSinceSpawn, missile.radarAlt, vy, horizDist, hasTarget))
            missile.Detonate(Vector3.up, hitArmor: false, hitTerrain: false);
    }
}

/// <summary>
/// Flies the GBU-88 Tecton bunker buster: dive booster near the target, punching through the surface, burrowing down and
/// exploding after a delay.
/// </summary>
internal static class TectonRuntime
{
    private sealed class State
    {
        public Missile Missile;
        public Unit Target;
        public GlobalPosition Aimpoint;
        public bool BoosterLit;
        public float BoosterEndAt;
        public bool Burrowing;
        public Vector3 EntryNormal;
        public Vector3 BurrowDir;
        public float BurrowRemainingM;
        public float BuriedAt;
        public bool Detonated;
    }

    private static readonly Dictionary<Missile, State> Active = new Dictionary<Missile, State>();

    internal static void Clear() => Active.Clear();

    internal static void Init(Missile missile, Unit target, GlobalPosition aimpoint)
    {
        if (missile == null) return;
        GlobalPosition aim = target != null && !target.disabled ? target.GlobalPosition() : aimpoint;
        Active[missile] = new State
        {
            Missile = missile,
            Target = target,
            Aimpoint = aim,
        };
        missile.Arm();
        missile.onDisableUnit += OnDisabled;
    }

    internal static void Tick(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return;
        if (s.Burrowing)
        {
            StepBurrowing(s);
            return;
        }

        if (s.Target != null && !s.Target.disabled)
        {
            if (missile.NetworkHQ != null && missile.NetworkHQ.TryGetKnownPosition(s.Target, out GlobalPosition known))
                s.Aimpoint = known;
            else
                s.Aimpoint = s.Target.GlobalPosition();
        }

        Vector3 toAim = s.Aimpoint - missile.GlobalPosition();
        float slant = toAim.magnitude;
        if (TectonProfile.ShouldIgniteBooster(slant, missile.timeSinceSpawn, s.BoosterLit))
        {
            s.BoosterLit = true;
            s.BoosterEndAt = Time.time + TectonProfile.BoosterBurnS;
        }

        if (s.BoosterLit && Time.time <= s.BoosterEndAt && missile.rb != null)
        {
            float maxSpeed = TectonProfile.ImpactMach * Mathf.Max(295f, LevelInfo.GetSpeedOfSound(missile.GlobalPosition().y));
            if (missile.rb.linearVelocity.magnitude < maxSpeed)
            {
                float accel = TectonProfile.BoosterThrustN / Mathf.Max(100f, TectonProfile.MassKg);
                missile.rb.AddForce(missile.transform.forward * accel, ForceMode.Acceleration);
            }
        }

        missile.SetAimpoint(s.Aimpoint, Vector3.zero);
    }

    internal static void SlowCheck(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return;
        if (s.Burrowing) return;
        if (!missile.IsTangible() && missile.timeSinceSpawn > 1.2f) missile.SetTangible(true);
        if (missile.timeSinceSpawn > TectonProfile.LifetimeS)
            missile.Detonate(Vector3.up, hitArmor: false, hitTerrain: false);
    }

    internal static bool OwnsCollision(Missile missile)
    {
        if (missile == null || missile.disabled || !Active.TryGetValue(missile, out State s)) return false;
        if (!missile.LocalSim) return false;
        if (s.Burrowing)
        {
            StepBurrowing(s);
            return true;
        }
        if (!missile.IsArmed() || missile.rb == null) return false;

        // Water impact falls through to standard water handling.
        if (missile.transform.position.y < Datum.LocalSeaY) return false;

        Vector3 vel = missile.rb.linearVelocity;
        float stepDist = vel.magnitude * Time.fixedDeltaTime * 1.15f;
        if (stepDist < 0.05f) return false;

        int mask = missile.IsTangible() ? (~(PhysicsLayers.ExclusionZonesMask.value | PhysicsLayers.MusicAreaMask.value)) : PhysicsLayers.StaticsMask.value;
        if (!Physics.Linecast(missile.transform.position, missile.transform.position + vel.normalized * stepDist, out RaycastHit hit, mask))
            return true;

        // Ignore dynamic rigidbodies moving with the bomb (launcher wing/pylon safety).
        Rigidbody hitRb = hit.collider.attachedRigidbody;
        if (hitRb != null && !hitRb.isKinematic && FastMath.InRange(hitRb.linearVelocity, vel, 100f))
            return true;

        if (hit.point.y < Datum.LocalSeaY) return false;

        // Tandem precursor punch through roof/door armor before beginning 14 m burrow.
        if (GameAccess.IsServer())
            DamageEffects.ArmorPenetrate(hit.point - vel.normalized * 0.1f, vel, vel.magnitude, TectonProfile.PierceDamage, 0f, missile.ownerID);

        s.Burrowing = true;
        s.EntryNormal = hit.normal.sqrMagnitude > 1e-4f ? hit.normal.normalized : Vector3.up;
        s.BurrowDir = vel.sqrMagnitude > 1e-4f ? vel.normalized : missile.transform.forward;
        s.BurrowRemainingM = TectonProfile.BurrowDepthM;
        s.BuriedAt = Time.time;

        missile.impactFuse = false;
        missile.transform.position = hit.point;
        missile.rb.MovePosition(hit.point);
        missile.rb.linearVelocity = s.BurrowDir * Mathf.Clamp(vel.magnitude * 0.25f, 18f, 45f);

        if (GameAccess.IsServer())
            TectonNet.BroadcastImpact(TectonNet.StageBurrow, hit.point.ToGlobalPosition(), s.EntryNormal, TectonProfile.FuseDelayS);
        return true;
    }

    private static void StepBurrowing(State s)
    {
        if (s.Detonated || s.Missile == null || s.Missile.disabled) return;
        Missile m = s.Missile;
        if (s.BurrowRemainingM > 0f && m.rb != null)
        {
            float advance = Mathf.Min(s.BurrowRemainingM, Mathf.Max(14f, m.rb.linearVelocity.magnitude) * Time.fixedDeltaTime);
            s.BurrowRemainingM -= advance;
            Vector3 nextPos = m.transform.position + s.BurrowDir * advance;
            // Also punch any secondary interior structure layer encountered while burrowing.
            if (GameAccess.IsServer() && Physics.Linecast(m.transform.position, nextPos, out RaycastHit innerHit, PhysicsLayers.StaticsMask))
                DamageEffects.ArmorPenetrate(innerHit.point, s.BurrowDir * 500f, 500f, TectonProfile.PierceDamage, 0f, m.ownerID);
            m.transform.position = nextPos;
            m.rb.MovePosition(nextPos);
            if (s.BurrowRemainingM <= 0f)
            {
                m.rb.linearVelocity = Vector3.zero;
                m.rb.isKinematic = true;
            }
        }

        if (!TectonProfile.ReadyToDetonate(Time.time - s.BuriedAt)) return;
        s.Detonated = true;
        Vector3 blastLocal = m.transform.position;
        if (GameAccess.IsServer())
        {
            TectonNet.BroadcastImpact(TectonNet.StageBlast, blastLocal.ToGlobalPosition(), s.EntryNormal, 0f);
            TectonAttenuationService.AttenuateRadius(
                blastLocal,
                TectonProfile.AttenuationRadiusM,
                TectonProfile.BlastArmorFactor,
                TectonProfile.AttenuationWindowS);
        }
        m.Detonate(s.EntryNormal, hitArmor: true, hitTerrain: true);
    }

    private static void OnDisabled(Unit unit)
    {
        unit.onDisableUnit -= OnDisabled;
        if (unit is Missile m) Active.Remove(m);
    }
}

/// <summary>Weakens the blast armour of everything near a GBU-88 Tecton explosion for a short time on the host, then puts the original values back.</summary>
internal sealed class TectonAttenuationService : MonoBehaviour, ISceneService
{
    private sealed class AttenuatedPart
    {
        public UnitPart Part;
        public ArmorProperties Armor;
        public float OriginalBlastArmor;
        public float RestoreAt;
    }

    private static readonly Collider[] OverlapScratch = new Collider[128];
    private static readonly List<AttenuatedPart> Pending = new List<AttenuatedPart>(32);
    private static readonly HashSet<ArmorProperties> AttenuatedArmors = new HashSet<ArmorProperties>();

    internal static void AttenuateRadius(Vector3 localCenter, float radiusM, float blastArmorFactor, float durationS)
    {
        if (!GameAccess.IsServer() || GameRefs.NativeCore.UnitPartArmorPropertiesRef == null) return;
        int hits = Physics.OverlapSphereNonAlloc(localCenter, radiusM, OverlapScratch, ~(PhysicsLayers.ExclusionZonesMask.value | PhysicsLayers.MusicAreaMask.value), QueryTriggerInteraction.Ignore);
        float restoreAt = Time.time + durationS;
        for (int i = 0; i < hits; i++)
        {
            Collider c = OverlapScratch[i];
            if (c == null) continue;
            UnitPart part = c.GetComponentInParent<UnitPart>();
            if (part == null) continue;
            ArmorProperties armor = GameRefs.NativeCore.UnitPartArmorPropertiesRef(part);
            if (armor == null || !AttenuatedArmors.Add(armor)) continue;
            float originalBlast = armor.blastArmor;
            armor.blastArmor = originalBlast * blastArmorFactor;
            Pending.Add(new AttenuatedPart
            {
                Part = part,
                Armor = armor,
                OriginalBlastArmor = originalBlast,
                RestoreAt = restoreAt,
            });
        }
    }

    internal static void RestoreAll()
    {
        for (int i = 0; i < Pending.Count; i++)
        {
            AttenuatedPart entry = Pending[i];
            if (entry.Armor != null)
                entry.Armor.blastArmor = entry.OriginalBlastArmor;
        }
        Pending.Clear();
        AttenuatedArmors.Clear();
    }

    public void ResetForScene()
    {
        RestoreAll();
        TectonRuntime.Clear();
    }

    private void OnDestroy() => RestoreAll();

    private void Update()
    {
        if (Pending.Count == 0) return;
        float now = Time.time;
        for (int i = Pending.Count - 1; i >= 0; i--)
        {
            AttenuatedPart entry = Pending[i];
            if (entry.Part == null || now >= entry.RestoreAt)
            {
                if (entry.Armor != null)
                {
                    entry.Armor.blastArmor = entry.OriginalBlastArmor;
                    AttenuatedArmors.Remove(entry.Armor);
                }
                Pending.RemoveAt(i);
            }
        }
    }
}
