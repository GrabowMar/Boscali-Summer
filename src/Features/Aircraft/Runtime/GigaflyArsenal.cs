using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// GIGASTARE eye lasers (10x basegame laser), the rider's auto-locking AK-47 turret, and a single belly JSID-500 canister firing endless overclocked AGM-48 Sloplent missiles.
internal static class GigaflyArsenal
{
    internal const string AkKey = "BS_Gigafly_AK", LaserKey = "BS_Gigastare", BottleKey = "BS_SoyBottle", RoundKey = "BS_SoyBottle_Round";
    private const string AkDonor = "turret_30mm_rotary", LaserDonor = "laser_EW1", BottleDonor = "AGM1_quad", HeavyWarheadDonor = "AGM_heavy";
    private const float FallbackSoyMassKg = 48f, LaserGain = 10f;
    private const float SoyThrustGain = 2.4f, SoyBurnGain = 2.2f, SoySupersonicDragScale = 0.45f;
    private const float SoyBlastGain = 3.5f, SoyMinBlastYield = 220f, SoyPierceGain = 3.0f, SoyMinPierceDamage = 950f;
    private const float SoyGLimit = 45f, SoyMaxTurnRate = 180f, SoyTorqueGain = 1.45f;
    private const float SoyMinRange = 250f, SoyMaxRange = 22000f, SoyMaxTargetSpeed = 600f, SoyMinAlignment = 85f, SoyFireInterval = 0.12f;
    internal const float AkMaxRange = 2800f, AkArcAngle = 145f, AkMinElevation = -55f, AkMaxElevation = 70f;
    private const float AkMuzzleVelocity = 1100f, AkFireRate = 600f, AkTraverseRange = 150f;
    private const int AkRounds = 600;
    private const int RoundHash = 0x42534742;
    private static WeaponMount ak, laser, bottles;
    private static MissileDefinition round;
    private static Encyclopedia catalog;
    private static ClientObjectManager registeredWith;
    internal static WeaponInfo AkInfo { get; private set; }
    internal static WeaponInfo BottleInfo { get; private set; }

    internal static void Install(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> art, Transform holder)
    {
        if (!Encyclopedia.WeaponLookup.TryGetValue(AkDonor, out WeaponMount akDonor) || akDonor == null || akDonor.prefab == null ||
            akDonor.prefab.GetComponentInChildren<Turret>(true) == null || akDonor.prefab.GetComponentInChildren<Gun>(true) == null)
            throw new InvalidOperationException("Gigafly needs the " + AkDonor + " turret mount.");
        if (!Encyclopedia.WeaponLookup.TryGetValue(LaserDonor, out WeaponMount laserDonor) || laserDonor == null || laserDonor.prefab == null ||
            laserDonor.prefab.GetComponentInChildren<Laser>(true) == null)
            throw new InvalidOperationException("Gigafly needs the " + LaserDonor + " mount.");
        if (!Encyclopedia.WeaponLookup.TryGetValue(BottleDonor, out WeaponMount bombDonor) || bombDonor == null || bombDonor.prefab == null ||
            bombDonor.info == null || bombDonor.info.weaponPrefab == null || bombDonor.info.weaponPrefab.GetComponent<Missile>() == null)
            throw new InvalidOperationException("Gigafly needs the " + BottleDonor + " mount.");

        WeaponManager manager = aircraft.weaponManager;
        Transform root = aircraft.transform;
        Hardpoint first = null;
        if (manager.hardpointSets != null)
        {
            for (int i = 0; i < manager.hardpointSets.Length && first == null; i++)
            {
                HardpointSet set = manager.hardpointSets[i];
                if (set == null || set.hardpoints == null) continue;
                for (int j = 0; j < set.hardpoints.Count; j++)
                {
                    if (set.hardpoints[j] != null) { first = set.hardpoints[j]; break; }
                }
            }
        }
        UnitPart body = first != null && first.part != null ? first.part : aircraft.GetComponentInChildren<UnitPart>(true);
        Vector3 fallback = first != null ? first.transform.position : root.position;
        Vector3 At(string node) => art.TryGetValue(node, out Transform t) ? t.position : fallback;

        // Disable donor built-in fixed guns; the Gigafly uses the rider's auto-locking AK-47 turret instead.
        foreach (HardpointSet existingSet in manager.hardpointSets)
        {
            if (existingSet?.hardpoints == null) continue;
            foreach (Hardpoint point in existingSet.hardpoints)
            {
                if (point?.BuiltInWeapons == null) continue;
                foreach (Weapon built in point.BuiltInWeapons)
                    if (built != null) built.enabled = false;
            }
        }

        ak = CloneAk(akDonor, art, holder);
        laser = CloneLaser(laserDonor, holder);
        bottles = CloneSoyMissiles(bombDonor, holder);
        Hardpoint akAnchor = art.ContainsKey("GunMount_AK47") ? Anchor("GunMount_AK47") : Anchor("GunPosition");
        manager.hardpointSets = new[]
        {
            Set("AK-47", ak, akAnchor),
            Set("GIGASTARE", laser, Anchor("Gigastare_Origin_L"), Anchor("Gigastare_Origin_R")),
            Set("JSID-500", bottles, Anchor("Hardpoint_Soybomb")),
        };

        var fit = new List<WeaponMount> { ak, laser, bottles }.ConvertAll(Loadout.Mount.FromWeaponMountSafe);
        parameters.DefaultPlayerLoadout = new Loadout(new List<Loadout.Mount>(fit));
        parameters.StandardLoadouts = new[] { new StandardLoadout { Name = "FULL GIGA", FuelRatio = 1f, loadout = new Loadout(new List<Loadout.Mount>(fit)) } };

        InstallPower(aircraft);
        GigaflyRack rack = aircraft.gameObject.AddComponent<GigaflyRack>();
        rack.ConfigureVisuals(art);

        Hardpoint Anchor(string node)
        {
            var anchor = new GameObject(node + "_Mount").transform;
            anchor.SetParent(body.transform, false);
            anchor.gameObject.layer = body.gameObject.layer;
            anchor.SetPositionAndRotation(At(node), root.rotation);
            return new Hardpoint
            {
                transform = anchor, part = body, bayDoors = Array.Empty<BayDoor>(), doorOpenDuration = 1.5f,
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>(), pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
            };
        }
    }

    private static WeaponMount CloneAk(WeaponMount donor, Dictionary<string, Transform> art, Transform holder)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = AkKey;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.turret = true;

        WeaponInfo info = AkInfo = Object.Instantiate(donor.info);
        info.name = "WI_" + AkKey;
        info.weaponName = "AK-47";
        info.shortName = "AK-47";
        info.description = "GigaChad's personal AK-47. Automatically locks and leads targets across the front hemisphere.";
        info.gun = true;
        info.muzzleVelocity = AkMuzzleVelocity;
        info.maxSpeed = AkMuzzleVelocity;
        info.targetRequirements.minRange = 0f;
        info.targetRequirements.maxRange = AkMaxRange;
        info.targetRequirements.minAltitude = 0f;
        info.effectiveness.antiAir = Mathf.Max(info.effectiveness.antiAir, 1f);
        info.effectiveness.antiSurface = Mathf.Max(info.effectiveness.antiSurface, 0.8f);
        info.effectiveness.antiMissile = Mathf.Max(info.effectiveness.antiMissile, 0.5f);
        mount.info = info;

        mount.prefab = Object.Instantiate(donor.prefab, holder);
        mount.prefab.name = AkKey;
        mount.prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (MeshRenderer renderer in mount.prefab.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
        foreach (Collider collider in mount.prefab.GetComponentsInChildren<Collider>(true)) collider.enabled = false;

        Gun cannon = mount.prefab.GetComponentInChildren<Gun>(true);
        Turret turret = mount.prefab.GetComponentInChildren<Turret>(true);
        cannon.info = info;
        cannon.muzzleVelocity = AkMuzzleVelocity;
        cannon.magazineCapacity = AkRounds;
        cannon.magazines = 0;
        cannon.fireRate = AkFireRate;
        cannon.fireInterval = 60f / AkFireRate;
        cannon.bulletSpread = 0.08f;
        cannon.tracerRatio = 1;
        cannon.tracerSize = 0.45f;
        cannon.tracerColor = new Color(2f, 2f, 2f, 1f);
        cannon.spinRate = 0f;
        cannon.heatEnabled = false;

        turret.traverseRange = AkTraverseRange;
        turret.traverseRate = 240f;
        turret.elevationRate = 180f;
        turret.minElevation = AkMinElevation;
        turret.maxElevation = AkMaxElevation;
        turret.lockTime = 0.1f;
        turret.targetAssessmentInterval = 0.5f;
        turret.targetAcquisitionMode = Turret.TargetAcquisitionMode.datalink;
        turret.firingCones = new[]
        {
            new FiringCone { transform = mount.prefab.transform, coneAngle = AkArcAngle, exclusion = false }
        };

        turret.transform.localPosition = Vector3.zero;
        Transform elevation = turret.elevationTransform != null ? turret.elevationTransform : cannon.transform;
        turret.elevationTransform = elevation;
        elevation.localPosition = Vector3.zero;

        float barrelLength = art.TryGetValue("GunMount_AK47", out Transform pivot) && art.TryGetValue("GunPosition", out Transform tip)
            ? Vector3.Distance(pivot.position, tip.position)
            : 1.45f;
        Transform muzzle = new GameObject("GigaflyAkMuzzle").transform;
        muzzle.SetParent(cannon.transform, false);
        muzzle.localPosition = new Vector3(0f, 0f, barrelLength);
        muzzle.localRotation = Quaternion.identity;
        cannon.muzzles = new[] { muzzle };
        foreach (ParticleSystem particles in cannon.muzzleParticles ?? Array.Empty<ParticleSystem>())
            if (particles != null) particles.transform.position = muzzle.position;

        mount.emptyMass = 15f;
        mount.emptyDrag = 0f;
        mount.Initialize();
        mount.mountName = "AK-47 (auto-lock)";
        mount.mass = mount.emptyMass + mount.ammo * mount.info.massPerRound;
        mount.drag = 0f;
        return mount;
    }

    private static HardpointSet Set(string name, WeaponMount mount, params Hardpoint[] points)
    {
        return new HardpointSet
        {
            name = name, hardpoints = new List<Hardpoint>(points),
            weaponOptions = new List<WeaponMount> { null, mount }, precludingHardpointSets = new List<byte>(),
        };
    }

    // Laser.AttachToUnit calls unit.GetPowerSupply().AddUser(), and most airframes have none.
    // The GIGASTARE draws nothing (vehicular supply); GigaflyRack keeps this one full so AI and HUD see charge.
    private static void InstallPower(Aircraft aircraft)
    {
        if (aircraft.powerSupply != null) return;
        var cell = new GameObject("GigaflyPower");
        cell.transform.SetParent(aircraft.transform, false);
        AudioSource hum = cell.AddComponent<AudioSource>();
        hum.playOnAwake = false;
        PowerSupply power = cell.AddComponent<PowerSupply>();
        power.powerSources = Array.Empty<GameObject>();
        power.aircraft = aircraft;
        power.source = hum;
        power.maxCharge = power.maxPower = 1f;
        power.supplyAtCharge = AnimationCurve.Constant(0f, 1f, 1f);
        aircraft.powerSupply = power;
    }

    private static WeaponMount CloneLaser(WeaponMount donor, Transform holder)
    {
        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = LaserKey;
        WeaponInfo info = Object.Instantiate(donor.info);
        info.name = "WI_" + LaserKey;
        info.weaponName = info.shortName = "GIGASTARE";
        info.description = "Twin white-hot eye beams at 10x base laser output. Look at it. Keep looking at it.";
        info.blastDamage = donor.info.blastDamage * LaserGain;
        mount.info = info;
        mount.mountName = "GIGASTARE eye beams";
        mount.prefab = Object.Instantiate(donor.prefab, holder);
        mount.prefab.name = LaserKey;
        AudioClip zap = SfxClips.Get("gigafly-laser");
        foreach (Weapon weapon in mount.prefab.GetComponentsInChildren<Weapon>(true)) weapon.info = info;
        foreach (Laser beam in mount.prefab.GetComponentsInChildren<Laser>(true))
        {
            beam.vehicularPowerSupply = true;
            beam.blastDamage *= LaserGain;
            beam.fireDamage *= LaserGain;
            beam.color = new Color(8f, 8f, 8f, 1f);
            if (zap != null) beam.fireStart = zap;
        }
        return mount;
    }

    private static WeaponMount CloneSoyMissiles(WeaponMount donor, Transform holder)
    {
        Missile donorMissile = donor.info.weaponPrefab.GetComponent<Missile>();
        float roundMass = donorMissile.mass > 0f ? donorMissile.mass : (donor.info.massPerRound > 0f ? donor.info.massPerRound : FallbackSoyMassKg);
        float donorDeltaV = donorMissile.CalcDeltaV();
        GameObject art = GigaflyVisuals.Bottle;

        GameObject prefab = Object.Instantiate(donor.info.weaponPrefab, holder);
        prefab.name = RoundKey;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = RoundHash;
        if (art != null)
        {
            Reskin(prefab, null, art);
            AlignBottleExhaust(prefab.transform);
        }

        Missile missile = prefab.GetComponent<Missile>();
        if (missile.motors != null)
        {
            for (int i = 0; i < missile.motors.Length; i++)
            {
                if (missile.motors[i] == null) continue;
                missile.motors[i].thrust *= SoyThrustGain;
                missile.motors[i].burnTime *= SoyBurnGain;
            }
        }
        missile.supersonicDrag *= SoySupersonicDragScale;
        missile.gLimit = Mathf.Max(donorMissile.gLimit * 2.5f, SoyGLimit);
        missile.maxTurnRate = Mathf.Max(donorMissile.maxTurnRate * 2.2f, SoyMaxTurnRate);
        missile.torque = Mathf.Max(donorMissile.torque * SoyTorqueGain, 30f);
        missile.blastYield = Mathf.Max(donorMissile.blastYield * SoyBlastGain, SoyMinBlastYield);
        missile.pierceDamage = Mathf.Max(donorMissile.pierceDamage * SoyPierceGain, SoyMinPierceDamage);
        missile.impactFuse = true;
        missile.impactFuseDelay = 0f;
        UpgradeWarheadFx(missile);

        OpticalSeeker seeker = prefab.GetComponent<OpticalSeeker>();
        if (seeker != null)
        {
            seeker.useDatalink = true;
            seeker.terrainAvoidance = true;
            seeker.proximityFuse = true;
            seeker.searchRadius = Mathf.Max(seeker.searchRadius * 2.5f, 1200f);
            seeker.searchAngle = Mathf.Max(seeker.searchAngle, 140f);
            seeker.maxTargetSpeed = Mathf.Max(seeker.maxTargetSpeed, SoyMaxTargetSpeed);
            seeker.guidanceDelay = Mathf.Min(seeker.guidanceDelay, 0.15f);
            seeker.finDelay = Mathf.Min(seeker.finDelay, 0.10f);
            seeker.selfDestructAtSpeed = Mathf.Min(seeker.selfDestructAtSpeed, 90f);
            if (seeker.jinkEvasion != null)
                seeker.jinkEvasion.amount = Mathf.Max(seeker.jinkEvasion.amount * 1.25f, 0.08f);
        }

        WeaponInfo info = BottleInfo = Object.Instantiate(donor.info);
        info.name = "WI_" + BottleKey;
        info.weaponName = "JSID-500 Sloplent Missile";
        info.shortName = "JSID-500";
        info.description = "Belly-mounted JSID-500 quad-tube canister firing endless overclocked AGM-48 Sloplent missiles. Supersonic, 50G, datalinked, terrain-clearing, and packs a bunker-busting warhead.";
        info.weaponPrefab = prefab;
        info.massPerRound = roundMass;
        info.costPerRound = donor.info.costPerRound;
        info.blastDamage = missile.blastYield;
        info.pierceDamage = missile.pierceDamage;
        info.armorTierEffectiveness = Mathf.Max(donor.info.armorTierEffectiveness, 9.5f);
        info.fireInterval = SoyFireInterval;
        // Leave -1 so WeaponInfo.GetMaxSpeed computes the real boosted top speed once GameAssets.i is initialized.
        info.maxSpeed = -1f;
        info.pK = Mathf.Max(donor.info.pK * 2f, 3f);
        info.missile = true;
        info.bomb = info.glideBomb = info.boresight = info.laserGuided = info.nuclear = info.strategic = false;
        info.overHorizon = true;
        info.effectiveness = new RoleIdentity { antiSurface = 1f, antiAir = 0.85f, antiMissile = 0.25f, antiRadar = 0.75f };
        info.targetRequirements = new TargetRequirements
        {
            lineOfSight = false,
            minAltitude = 0f,
            maxAltitude = 100000f,
            minRange = SoyMinRange,
            maxRange = SoyMaxRange,
            maxSpeed = SoyMaxTargetSpeed,
            minAlignment = SoyMinAlignment,
            minOwnerSpeed = 0f,
        };

        round = Object.Instantiate((MissileDefinition)donorMissile.definition);
        round.name = round.jsonKey = RoundKey;
        round.unitName = "Sloplent Missile";
        round.description = info.description;
        round.mass = roundMass;
        round.value = info.costPerRound;
        round.unitPrefab = prefab;
        missile.definition = round;
        missile.info = info;
        missile.mass = roundMass;

        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = BottleKey;
        mount.disabled = false;
        mount.isEventContent = false;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder);
        mount.prefab.name = BottleKey;
        MountedMissile[] cells = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        foreach (MountedMissile cell in cells) cell.info = info;
        AlignCanisterTubes(mount.prefab.transform, cells);
        if (art != null) Reskin(mount.prefab, cells, art);
        AirframePrefabBank.SanitizeColorableMounts(mount.prefab);
        mount.emptyDrag = 0f;
        mount.Initialize();
        mount.mountName = "JSID-500 Sloplent Canister";
        mount.mass = mount.emptyMass + roundMass * mount.ammo;
        mount.drag = 0f;
        Debug.Log("[Gigafly] JSID-500 Sloplent Canister from " + donor.jsonKey + ": mass " + roundMass.ToString("0.#") + " kg, deltaV " +
            donorDeltaV.ToString("0.#") + " -> " + missile.CalcDeltaV().ToString("0.#") + " m/s, gLimit " +
            donorMissile.gLimit.ToString("0.#") + " -> " + missile.gLimit.ToString("0.#") + "G, blastYield " +
            donorMissile.blastYield.ToString("0.#") + " -> " + missile.blastYield.ToString("0.#") + ", pierce " +
            donorMissile.pierceDamage.ToString("0.#") + " -> " + missile.pierceDamage.ToString("0.#") + ", " +
            cells.Length + " tubes, art " + (art != null));
        return mount;
    }

    // Borrow AGM-68's heavier detonation effects when present so the OP warhead looks the part on impact.
    private static void UpgradeWarheadFx(Missile missile)
    {
        if (missile == null || missile.warhead == null || Encyclopedia.Lookup == null) return;
        if (!Encyclopedia.Lookup.TryGetValue(HeavyWarheadDonor, out UnitDefinition heavyDef) || heavyDef == null || heavyDef.unitPrefab == null)
            return;
        Missile heavy = heavyDef.unitPrefab.GetComponent<Missile>();
        if (heavy == null || heavy.warhead == null) return;
        if (heavy.warhead.airEffect != null) missile.warhead.airEffect = heavy.warhead.airEffect;
        if (heavy.warhead.armorEffect != null) missile.warhead.armorEffect = heavy.warhead.armorEffect;
        if (heavy.warhead.terrainEffect != null) missile.warhead.terrainEffect = heavy.warhead.terrainEffect;
        if (heavy.warhead.waterSurfaceEffect != null) missile.warhead.waterSurfaceEffect = heavy.warhead.waterSurfaceEffect;
        if (heavy.warhead.underwaterEffect != null) missile.warhead.underwaterEffect = heavy.warhead.underwaterEffect;
    }

    private static readonly Vector3[] CanisterTubeSlots =
    {
        new(-0.210f, -0.150f, 1.02f),
        new(+0.210f, -0.150f, 1.02f),
        new(-0.210f, -0.570f, 1.02f),
        new(+0.210f, -0.570f, 1.02f),
    };

    // Seat all 4 Sloplent missile cells dead-center inside the JSID-500 canister's 2x2 forward launch tubes.
    // Canister center sits 0.36 m below Hardpoint_Soybomb; bores are at x = +/-0.21, y_canister = +/-0.21, muzzle lip at z = +1.60.
    // At z = +1.02 each 1.40 m SoyBottle sits cleanly inside its 0.18 m bore with its cap peeking 12 cm proud and rail-launches forward.
    private static void AlignCanisterTubes(Transform mountRoot, MountedMissile[] cells)
    {
        var railDirRef = GameRefs.AircraftRefs.MountedMissileRailDirectionRef;
        var railLenRef = GameRefs.AircraftRefs.MountedMissileRailLengthRef;
        var railSpdRef = GameRefs.AircraftRefs.MountedMissileRailSpeedRef;
        var railDlyRef = GameRefs.AircraftRefs.MountedMissileRailDelayRef;
        for (int i = 0; i < cells.Length; i++)
        {
            MountedMissile cell = cells[i];
            Transform t = cell.transform;
            Vector3 slot = CanisterTubeSlots[i % CanisterTubeSlots.Length];
            t.position = mountRoot.TransformPoint(slot);
            t.rotation = mountRoot.rotation;
            if (railDirRef != null) railDirRef(cell) = MountedMissile.RailDirection.Forward;
            if (railLenRef != null) railLenRef(cell) = 1.25f;
            if (railSpdRef != null) railSpdRef(cell) = 32f;
            if (railDlyRef != null) railDlyRef(cell) = 0f;
        }
    }

    // Seat the AGM-48 rocket flame right behind the base of the 1.40 m SoyBottle (z = -0.70 m).
    private static void AlignBottleExhaust(Transform missileRoot)
    {
        Transform fire = missileRoot.Find("FireParticles");
        if (fire != null) fire.localPosition = new Vector3(0f, 0f, -0.71f);
        Transform smoke = missileRoot.Find("smokeParticles");
        if (smoke != null) smoke.localPosition = new Vector3(0f, 0f, -0.95f);
    }

    // Hide the donor missile and rack; a soy bottle rides each rail cell (or the flying rocket round).
    private static void Reskin(GameObject target, MountedMissile[] cells, GameObject art)
    {
        foreach (LODGroup lod in target.GetComponentsInChildren<LODGroup>(true)) lod.enabled = false;
        foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>(true))
            if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer) renderer.enabled = false;
        if (cells == null) Attach(target.transform);
        else foreach (MountedMissile cell in cells) Attach(cell.transform);

        void Attach(Transform at)
        {
            GameObject bottle = Object.Instantiate(art, at, false);
            bottle.name = "SoyBottle";
            foreach (Transform t in bottle.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = at.gameObject.layer;
            foreach (Collider collider in bottle.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
        }
    }

    internal static void Register(Encyclopedia encyclopedia, ClientObjectManager objects)
    {
        if (round == null || ak == null || laser == null || bottles == null) return;
        catalog = encyclopedia;
        round.CacheMass();
        if (!encyclopedia.missiles.Contains(round)) encyclopedia.missiles.Add(round);
        Encyclopedia.Lookup[RoundKey] = round;
        AddIndex(encyclopedia, round);
        if (objects != null)
        {
            objects.RegisterPrefab(round.unitPrefab.GetComponent<NetworkIdentity>());
            registeredWith = objects;
        }
        foreach (WeaponMount mount in new[] { ak, laser, bottles })
        {
            if (!encyclopedia.weaponMounts.Contains(mount)) encyclopedia.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup[mount.jsonKey] = mount;
            AddIndex(encyclopedia, mount);
        }
    }

    private static void AddIndex(Encyclopedia encyclopedia, INetworkDefinition definition)
    {
        int index = encyclopedia.IndexLookup.IndexOf(definition);
        if (index < 0)
        {
            index = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(definition);
        }
        definition.LookupIndex = index;
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (ak != null) encyclopedia.weaponMounts.Remove(ak);
        if (laser != null) encyclopedia.weaponMounts.Remove(laser);
        if (bottles != null) encyclopedia.weaponMounts.Remove(bottles);
        if (round != null) encyclopedia.missiles.Remove(round);
    }

    internal static void Reset()
    {
        if (catalog != null)
        {
            foreach (WeaponMount mount in new[] { bottles, laser, ak })
            {
                if (mount == null) continue;
                catalog.weaponMounts.Remove(mount);
                if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(mount.jsonKey, out WeaponMount current) && current == mount)
                    Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
                AirframePrefabBank.DropNetworkIndex(catalog, (INetworkDefinition)mount);
            }
            if (round != null)
            {
                catalog.missiles.Remove(round);
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(RoundKey, out UnitDefinition unit) && unit == round)
                    Encyclopedia.Lookup.Remove(RoundKey);
                AirframePrefabBank.DropNetworkIndex(catalog, (INetworkDefinition)round);
            }
        }
        if (registeredWith != null && round != null && round.unitPrefab != null)
            registeredWith.UnregisterPrefab(round.unitPrefab.GetComponent<NetworkIdentity>());
        // Mount and round prefabs live under the template holder, which GigaflyTemplate destroys.
        foreach (Object asset in new Object[] { AkInfo, ak, laser != null ? laser.info : null, laser, BottleInfo, bottles, round })
            if (asset != null) Object.Destroy(asset);
        ak = laser = bottles = null;
        round = null;
        AkInfo = null;
        BottleInfo = null;
        catalog = null;
        registeredWith = null;
    }
}

// Lives on every Gigafly. Keeps the laser capacitor topped up, refills the endless soy crate once rails settle,
// automatically locks the AK-47 turret onto targets, and swivels the visual AK-47 mesh to match.
internal sealed class GigaflyRack : MonoBehaviour
{
    // shortcut: a fixed margin, not RTT; past ~0.5 s one-way lag a held trigger can still drop a release the server rejects.
    // Upgrade to a server-sent RpcRearm if remote pilots report missing bottles.
    private const float RemoteRefillLag = 0.6f;
    private const float AkLockInterval = 0.2f;

    [SerializeField] private Transform akPivot;
    [SerializeField] private Transform[] akMeshes;
    [SerializeField] private Vector3[] akRestPositions;
    [SerializeField] private Quaternion[] akRestRotations;

    private Aircraft aircraft;
    private WeaponStation akStation;
    private Turret akTurret;
    private int spentBefore;
    private float refillAt = -1f;
    private float nextAkLock;

    internal void ConfigureVisuals(Dictionary<string, Transform> art)
    {
        art.TryGetValue("GunMount_AK47", out akPivot);
        var list = new List<Transform>(2);
        if (art.TryGetValue("BS_Gigafly_AK47", out Transform lod0)) list.Add(lod0);
        if (art.TryGetValue("BS_Gigafly_AK47_LOD", out Transform lod1)) list.Add(lod1);
        akMeshes = list.ToArray();
        akRestPositions = new Vector3[akMeshes.Length];
        akRestRotations = new Quaternion[akMeshes.Length];
        for (int i = 0; i < akMeshes.Length; i++)
        {
            akRestPositions[i] = akMeshes[i].localPosition;
            akRestRotations[i] = akMeshes[i].localRotation;
        }
    }

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) return;
        PowerSupply power = aircraft.powerSupply;
        if (power != null && power.GetCharge() < 1f) power.SetFullyCharged();

        List<WeaponStation> stations = aircraft.weaponStations;
        if (stations == null) return;

        TickAkAutoLock(stations);

        if (GigaflyArsenal.BottleInfo == null) return;
        int total = 0, left = 0;
        for (int s = 0; s < stations.Count; s++)
        {
            WeaponStation station = stations[s];
            if (station == null || station.WeaponInfo != GigaflyArsenal.BottleInfo) continue;
            int spent = 0;
            bool busy = false;
            List<Weapon> weapons = station.Weapons;
            for (int w = 0; w < weapons.Count; w++)
            {
                Weapon weapon = weapons[w];
                // A cell destroyed with its part cannot be rearmed (WeaponStation.Rearm would hit the null).
                if (weapon == null) { busy = true; continue; }
                if (weapon is MountedMissile cell && cell.GetAmmoLoaded() == 0)
                {
                    spent++;
                    // Re-arming a cell while its rail still animates leaves it hidden but loaded.
                    busy |= cell.gameObject.activeSelf;
                }
            }
            total += spent;
            if (spent > 0 && !busy && Settled()) station.Rearm(spent);
            else left += spent;
        }
        if (total > spentBefore) Drop();
        spentBefore = left;
    }

    private void LateUpdate()
    {
        if (akPivot == null || akMeshes == null || akMeshes.Length == 0 || akTurret == null) return;
        Transform elevation = akTurret.elevationTransform;
        float yaw = Mathf.DeltaAngle(0f, akTurret.transform.localEulerAngles.y);
        float pitch = elevation != null ? Mathf.DeltaAngle(0f, elevation.localEulerAngles.x) : 0f;
        Vector3 pivotPos = akPivot.position;
        Vector3 up = transform.up;
        Vector3 pitchAxis = Quaternion.AngleAxis(yaw, up) * transform.right;
        for (int i = 0; i < akMeshes.Length; i++)
        {
            Transform mesh = akMeshes[i];
            if (mesh == null) continue;
            mesh.SetLocalPositionAndRotation(akRestPositions[i], akRestRotations[i]);
            mesh.RotateAround(pivotPos, up, yaw);
            mesh.RotateAround(pivotPos, pitchAxis, pitch);
        }
    }

    private void RefreshAkStation(List<WeaponStation> stations)
    {
        if (akTurret != null && akStation != null && akStation.WeaponInfo == GigaflyArsenal.AkInfo) return;
        akStation = null;
        akTurret = null;
        if (GigaflyArsenal.AkInfo == null) return;
        for (int i = 0; i < stations.Count; i++)
        {
            WeaponStation station = stations[i];
            if (station == null || station.WeaponInfo != GigaflyArsenal.AkInfo || !station.HasTurret()) continue;
            akStation = station;
            akTurret = station.GetTurret();
            break;
        }
    }

    // Automatically locks the AK-47 turret onto the player's selected target (if in range/arc) or the best tracked enemy.
    private void TickAkAutoLock(List<WeaponStation> stations)
    {
        RefreshAkStation(stations);
        if (akStation == null || akTurret == null || !aircraft.networked || !aircraft.HasAuthority || aircraft.Player == null) return;
        if (!akTurret.manual) return; // When unselected (manual == false), Turret.DatalinkTargetSearch acquires automatically.
        if (Time.time < nextAkLock) return;
        nextAkLock = Time.time + AkLockInterval;

        FactionHQ hq = aircraft.NetworkHQ;
        if (hq == null) return;

        Transform root = aircraft.transform;
        Vector3 origin = akTurret.transform.position;
        Vector3 forward = root.forward;
        Vector3 up = root.up;
        Unit current = akTurret.GetTarget();
        Unit best = null;

        // 1. Respect the player's manually locked target if it is a live enemy within the AK's engagement envelope.
        List<Unit> selected = aircraft.weaponManager != null ? aircraft.weaponManager.GetTargetList() : null;
        if (selected != null)
        {
            for (int i = 0; i < selected.Count; i++)
            {
                Unit candidate = selected[i];
                if (IsValidAkTarget(candidate, hq, origin, forward, up, out _, out _))
                {
                    best = candidate;
                    break;
                }
            }
        }

        // 2. Otherwise automatically lock onto the highest-priority tracked enemy in range and arc.
        if (best == null && hq.trackingDatabase != null)
        {
            float bestScore = float.MaxValue;
            foreach (KeyValuePair<PersistentID, TrackingInfo> entry in hq.trackingDatabase)
            {
                if (!entry.Value.TryGetUnit(out Unit candidate)) continue;
                if (!IsValidAkTarget(candidate, hq, origin, forward, up, out float dist, out float angle)) continue;
                if (!candidate.LineOfSight(origin, 1000f)) continue;
                float score = dist * (0.35f + angle / 90f);
                if (candidate == current) score *= 0.75f;
                if (candidate is Aircraft || candidate is Missile) score *= 0.85f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
        }

        if (best == current) return;
        aircraft.SetStationTurretTarget(akStation.Number, 0, best != null ? best.persistentID : PersistentID.None);
    }

    private static bool IsValidAkTarget(Unit candidate, FactionHQ ownHq, Vector3 origin, Vector3 forward, Vector3 up, out float dist, out float angle)
    {
        dist = 0f;
        angle = 0f;
        if (candidate == null || candidate.disabled || candidate.NetworkHQ == null || candidate.NetworkHQ == ownHq) return false;
        Vector3 delta = candidate.transform.position - origin;
        float sqr = delta.sqrMagnitude;
        if (sqr < 25f || sqr > GigaflyArsenal.AkMaxRange * GigaflyArsenal.AkMaxRange) return false;
        dist = Mathf.Sqrt(sqr);
        Vector3 dir = delta / dist;
        angle = Vector3.Angle(forward, dir);
        if (angle > GigaflyArsenal.AkArcAngle) return false;
        float elev = Mathf.Asin(Mathf.Clamp(Vector3.Dot(dir, up), -1f, 1f)) * Mathf.Rad2Deg;
        return elev >= GigaflyArsenal.AkMinElevation && elev <= GigaflyArsenal.AkMaxElevation;
    }

    // A remote pilot refills later than its own rails end: the server starts its rails a trip later, and a Cmd that
    // reaches it before its own refill hits an empty station and drops nothing.
    private bool Settled()
    {
        if (aircraft.IsServer || !aircraft.HasAuthority) return true;
        if (refillAt < 0f) refillAt = Time.time + RemoteRefillLag;
        if (Time.time < refillAt) return false;
        refillAt = -1f;
        return true;
    }

    private void Drop()
    {
        AudioClip clip = SfxClips.Get("gigafly-drop");
        if (clip == null || SoundManager.i == null || GameManager.IsHeadless) return;
        AudioSource audio = gameObject.AddComponent<AudioSource>();
        AudioKit.Route(audio, AudioMixerKind.Effects);
        audio.clip = clip;
        audio.spatialBlend = 1f;
        audio.dopplerLevel = 0f;
        audio.minDistance = 10f;
        audio.maxDistance = 2000f;
        audio.Play();
        Destroy(audio, clip.length + .1f);
    }
}
