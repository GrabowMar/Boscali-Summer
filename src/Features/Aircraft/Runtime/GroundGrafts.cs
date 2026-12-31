using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// A node of a stock unit's prefab that carries a weapon or a sensor.
internal readonly struct GroundDonor
{
    public readonly string Key, Path;

    public GroundDonor(string key, string path)
    {
        Key = key;
        Path = path;
    }

    public static readonly GroundDonor
        Railgun = new GroundDonor("Destroyer1", "Hull_CF/Hull_CFF/turret_F"),
        Ciws = new GroundDonor("Destroyer1", "Hull_CF/Hull_FL/CIWS_FL"),
        Lookout = new GroundDonor("Destroyer1", "Hull_Bridge/Lookout"),
        SamCells = new GroundDonor("Frigate1", "VLS_midship/SAMLauncherMidship"),
        Radar = new GroundDonor("Frigate1", "frigate1_hull_F/frigate1_radar/frigate1_antenna"),
        StrikeCells = new GroundDonor("Corvette1", "bow1/missileStation2"),
        SamMount = new GroundDonor("Destroyer1", "Hull_CF/SAM_mount_F"),
        Laser = new GroundDonor("SmallCarrier1", "smallCarrier1_hull_R/smallCarrier1_hull_RL/smallCarrier1_hull_RRL/laser_turret"),
        IfvTurret = new GroundDonor("AFV8_IFV", "turret"),
        IfvLauncher = new GroundDonor("AFV8_IFV", "turret/missileLauncher");
}

// How a grafted turret turns, looks and decides, and what it dies with.
internal sealed class GroundMount
{
    public List<TargetDetector> Detectors; // it aims by these; null: at what the datalink gives
    public UnitPart[] Parts = Array.Empty<UnitPart>(); // one of them shot away, it is dead
    public FiringCone[] Cones = Array.Empty<FiringCone>();
    public float TraverseRate, TraverseRange = 360f;
    public float ElevationRate, MinElevation, MaxElevation = 90f;
    public bool Unaimed; // launch cells: they fire whichever way they point
    public float LockS, AssessS;
}

// What a part of the donor vehicle withstands, for the parts we add.
internal readonly struct GroundPartArmor
{
    public readonly bool Valid;
    public readonly ArmorProperties Armor;
    public readonly float Structural, Integrity;
    public readonly AudioClip HitSound;
    public readonly GameObject[] Effects;

    // tougher: how many times the donor part's hits it takes.
    public GroundPartArmor(UnitPart part, float tougher = 1f)
    {
        Valid = part != null;
        Armor = Valid ? part.armorProperties : null;
        Structural = Valid ? part.structuralThreshold : 0f;
        Integrity = Valid ? part.integrityThreshold : 0f;
        HitSound = Valid ? part.hitSound : null;
        Effects = Valid ? part.disintegrationEffects : null;
        if (Armor == null || Mathf.Approximately(tougher, 1f)) return;
        Armor = new ArmorProperties
        {
            pierceArmor = Armor.pierceArmor,
            blastArmor = Armor.blastArmor,
            fireArmor = Armor.fireArmor,
            pierceTolerance = Armor.pierceTolerance * tougher,
            blastTolerance = Armor.blastTolerance * tougher,
            fireTolerance = Armor.fireTolerance * tougher,
            overpressureLimit = Armor.overpressureLimit,
        };
    }
}

// Weapons and sensors of stock ships and vehicles on one of ours (the Kolos, the AT-86): a copy of the donor's node, rid of its
// physics and parts, wired to our unit. Runs once on the inactive template prefab. A donor that is not found leaves its place empty.
internal static class GroundGrafts
{
    private const float RadarIdentity = 0.6f; // how much of a radar the AI takes a unit for that carries the frigate's

    // ---- copies and parts ----

    // A copy of the node, square to its new parent and at its origin.
    internal static GameObject Clone(GroundBuild build, GroundDonor donor, Transform parent, string name) =>
        Clone(build.Spec.UnitName, donor, parent, name);

    internal static GameObject Clone(string unitName, GroundDonor donor, Transform parent, string name)
    {
        Transform source = Encyclopedia.Lookup.TryGetValue(donor.Key, out UnitDefinition def) && def != null && def.unitPrefab != null
            ? def.unitPrefab.transform.Find(donor.Path) : null;
        if (source == null)
        {
            ModLog.WarnOnce("graft." + unitName + "." + name,
                unitName + ": stock part " + donor.Key + "/" + donor.Path + " not found; it does without");
            return null;
        }
        GameObject clone = Object.Instantiate(source.gameObject, parent, false);
        clone.name = name;
        clone.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        foreach (Transform t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = parent.gameObject.layer;
        foreach (Joint j in clone.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
        foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
        foreach (LODGroup lod in clone.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(lod);
        foreach (Collider col in clone.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
        // A ShipPart casts its unit to a Ship when it wakes up, and any other part still belongs to the donor.
        foreach (UnitPart part in clone.GetComponentsInChildren<UnitPart>(true)) Object.DestroyImmediate(part);
        return clone;
    }

    // The turret and its one weapon of this kind on a copy. Both or neither: false when the copy failed or lacks one.
    internal static bool Find<T>(GameObject clone, out Turret turret, out T weapon) where T : Weapon
    {
        turret = clone != null ? clone.GetComponentInChildren<Turret>(true) : null;
        weapon = clone != null ? clone.GetComponentInChildren<T>(true) : null;
        if (turret == null || weapon == null)
        {
            turret = null;
            weapon = null;
            return false;
        }
        foreach (T other in clone.GetComponentsInChildren<T>(true))
            if (other != weapon) Object.DestroyImmediate(other);
        return true;
    }

    // Takes the stock battle tank's turret, guns and optics off it; what its armour withstood is left.
    internal static GroundPartArmor StripTank(GroundBuild build)
    {
        Transform turret = build.Prefab.transform.Find("MBT_turret");
        if (turret == null) return default;
        var armor = new GroundPartArmor(turret.GetComponent<UnitPart>());
        Object.DestroyImmediate(turret.gameObject);
        return armor;
    }

    // A part of our unit that takes hits and dies by itself. It is not critical: losing it does not kill the unit.
    internal static UnitPart AddPart(GameObject host, Unit owner, in GroundPartArmor armor, float massKg)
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
        part.mass = massKg;
        part.hitPoints = 100f;
        part.criticalPart = false;
        part.damageMaterial = new DamageMaterial();
        part.impactDamage = new ImpactDamage();
        part.damageEffects = new List<DamageEffect>();
        part.disintegrateObjects = Array.Empty<GameObject>();
        part.disintegrationEffects = armor.Effects ?? Array.Empty<GameObject>();
        if (!armor.Valid) return part;
        part.armorProperties = armor.Armor;
        part.structuralThreshold = armor.Structural;
        part.integrityThreshold = armor.Integrity;
        part.hitSound = armor.HitSound;
        return part;
    }

    // ---- turrets ----

    internal static void Wire(Unit owner, Turret turret, Weapon weapon, WeaponInfo info, GroundMount mount)
    {
        turret.attachedUnit = owner;
        turret.aircraft = null;
        turret.fireControl = null;
        turret.targetAcquisitionMode = mount.Detectors != null
            ? Turret.TargetAcquisitionMode.assignedTargetDetectors : Turret.TargetAcquisitionMode.datalink;
        turret.targetDetectors = mount.Detectors != null ? new List<TargetDetector>(mount.Detectors) : new List<TargetDetector>();
        turret.criticalParts = mount.Parts;
        turret.firingCones = mount.Cones;
        turret.traverseRate = mount.TraverseRate;
        turret.traverseRange = mount.TraverseRange;
        turret.elevationRate = mount.ElevationRate;
        turret.minElevation = mount.MinElevation;
        turret.maxElevation = mount.MaxElevation;
        turret.elevationTransform = weapon.transform;
        turret.firesWithoutAiming = mount.Unaimed;
        turret.onlyDefensive = false;
        turret.lockTime = mount.LockS;
        turret.targetAssessmentInterval = mount.AssessS;
        turret.aimSafetyWeapon = mount.Unaimed ? null : weapon;
        turret.manual = false;
        turret.stowed = false;

        WeaponStation station = Station(owner, weapon, info);
        turret.weaponStations = new[] { station };
        turret.currentWeaponStation = station;
    }

    // Missiles of a stock launcher as a second weapon on a wired turret.
    internal static void AddMissiles(GroundBuild build, Turret turret, MissileLauncher launcher, string stockKey, int rounds)
    {
        GroundArms.SetMissile(turret, launcher, stockKey, rounds);
        launcher.attachedUnit = build.Vehicle;
        launcher.Rearmable = true;
        ParticleSystem smoke = launcher.launchParticles; // a launcher copied by itself may still have the donor's
        if (smoke != null && !smoke.transform.IsChildOf(build.Prefab.transform))
            launcher.launchParticles = Object.Instantiate(smoke, launcher.transform, false);
        var stations = new List<WeaponStation>(turret.weaponStations) { Station(build.Vehicle, launcher, launcher.info) };
        turret.weaponStations = stations.ToArray();
    }

    private static WeaponStation Station(Unit owner, Weapon weapon, WeaponInfo info)
    {
        var station = new WeaponStation(owner, false, false, false, false)
        {
            WeaponInfo = info,
            Ammo = weapon.ammo,
            FullAmmo = weapon.ammo,
        };
        station.Weapons.Add(weapon);
        return station;
    }

    // A cone fixed to `parent`, not to the turret, into which the AI never aims it: our own superstructure stands there. A
    // player's shots are held back by the hit boxes instead.
    internal static FiringCone Exclude(Transform parent, string name, Vector3 at, float yawDeg, float upDeg, float halfDeg)
    {
        var cone = new GameObject(name) { layer = parent.gameObject.layer };
        cone.transform.SetParent(parent, false);
        cone.transform.SetLocalPositionAndRotation(at, Quaternion.Euler(-upDeg, yawDeg, 0f));
        return new FiringCone { transform = cone.transform, coneAngle = halfDeg, exclusion = true };
    }

    // ---- weapons ----

    // A gun as the donor has it.
    internal static void SetGun(Unit owner, Turret turret, Gun gun, GroundMount mount)
    {
        gun.attachedUnit = owner;
        gun.velocityInherit = owner.GetComponent<Rigidbody>();
        gun.recoilTravel = 0f;
        gun.Rearmable = true;
        Wire(owner, turret, gun, gun.info, mount);
    }

    // The destroyer's railgun with a weapon info, magazine and rate of its own. It fires flat, on what it sees.
    internal static void SetRailgun(GroundBuild build, Turret turret, Gun gun, GroundRailgun rail, GroundMount mount)
    {
        GroundArms.SetRailgun(gun, rail);
        SetGun(build.Vehicle, turret, gun, mount);
        if (turret.aimSolver == null) return;
        turret.aimSolver.artillery = false;
        turret.aimSolver.allowHighTrajectory = false;
        turret.aimSolver.rakeAmount = 0f;
    }

    // A bank of a ship's launch cells. Its missiles leave upwards, from our cells once StandCells has bound them.
    internal static void SetCells(Unit owner, GameObject clone, Turret turret, MissileLauncher launcher, int rounds,
        float intervalS, float reloadS, float lockS, UnitPart[] parts)
    {
        launcher.attachedUnit = owner;
        launcher.Rearmable = true;
        launcher.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        if (launcher.launchParticles != null)
        {
            launcher.launchParticles.transform.SetParent(clone.transform, false);
            launcher.launchParticles.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
        }
        GroundBinding.SetLauncher(launcher, rounds, intervalS, reloadS);
        // Keep launchTransforms strictly local to our clone (ship VLS donors can point outside their own subtree).
        var fallback = new GameObject("vls_fallback_cell") { layer = clone.layer };
        fallback.transform.SetParent(clone.transform, false);
        fallback.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(-90f, 0f, 0f));
        GroundBinding.SetCells(launcher, new[] { fallback.transform });
        Wire(owner, turret, launcher, launcher.info, new GroundMount { Parts = parts, Unaimed = true, LockS = lockS, AssessS = 1.5f });
    }

    // Our cell nodes for such a bank, turned upwards.
    internal static void StandCells(MissileLauncher launcher, IList<Transform> cells)
    {
        foreach (Transform cell in cells) cell.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        GroundBinding.SetCells(launcher, cells);
    }

    // Do NOT call Laser.AttachToUnit: it calls unit.GetPowerSupply().AddUser(), which NREs on a GroundVehicle. Setting
    // attachedUnit directly with vehicularPowerSupply=true mirrors vanilla SmallCarrier1, and GroundLaserGuard disables
    // beamRenderer on unit death. Laser inherits Weapon.GetFullAmmo()=1 and never spends ammo, so ammo=1 keeps WeaponStation
    // Ammo/FullAmmo at 1/1 instead of 1000/1.
    internal static void SetLaser(Unit owner, Turret turret, Laser laser, GroundMount mount)
    {
        laser.attachedUnit = owner;
        laser.vehicularPowerSupply = true;
        laser.ammo = 1;
        laser.gameObject.AddComponent<GroundLaserGuard>().Configure(laser);
        Wire(owner, turret, laser, laser.info, mount);
    }

    // The beam, its direction and its glow leave our muzzle node (+Z), once the laser itself is bound.
    internal static void BindLaser(Laser laser, Transform muzzle)
    {
        if (laser == null || muzzle == null) return;
        Transform dir = laser.directionTransform;
        if (dir != null)
        {
            dir.SetParent(laser.transform, true);
            dir.SetPositionAndRotation(muzzle.position, muzzle.rotation);
        }
        Transform anchor = dir != null ? dir : laser.transform;
        Renderer beam = laser.beamRenderer;
        if (beam != null && beam.transform != laser.transform)
        {
            Vector3 scale = beam.transform.localScale;
            Carry(beam.transform, anchor, dir != null, muzzle);
            beam.transform.localScale = scale;
        }
        if (laser.muzzleParticles == null) return;
        foreach (ParticleSystem glow in laser.muzzleParticles)
            if (glow != null && glow.transform != laser.transform) Carry(glow.transform, anchor, dir != null, muzzle);
    }

    private static void Carry(Transform what, Transform anchor, bool anchored, Transform muzzle)
    {
        what.SetParent(anchor, false);
        if (anchored) what.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        else what.SetPositionAndRotation(muzzle.position, muzzle.rotation);
    }

    // ---- sensors ----

    // The frigate's search radar. It is the unit's own: warning receivers and anti-radiation missiles find it by that.
    internal static Radar AddRadar(GroundBuild build, Transform parent, Vector3 at, UnitPart part)
    {
        GameObject clone = Clone(build, GroundDonor.Radar, parent, build.Spec.Id + "_radar");
        Radar radar = clone != null ? clone.GetComponentInChildren<Radar>(true) : null;
        if (radar == null) return null;
        clone.transform.SetLocalPositionAndRotation(at, Quaternion.identity);
        radar.attachedUnit = build.Vehicle;
        radar.part = part;
        radar.shared = true;
        radar.powerDraw = 0f;
        radar.rotators = Array.Empty<TargetDetector.Rotator>();
        OwnScanner(radar, clone.transform, "radar_scanner");
        build.Vehicle.radar = radar;
        build.Definition.typeIdentity.radar = Mathf.Max(build.Definition.typeIdentity.radar, RadarIdentity);
        return radar;
    }

    // It looks from our spinning antenna.
    internal static void BindRadar(Radar radar, Transform spin, float degPerSecond)
    {
        if (radar == null || spin == null) return;
        radar.transform.position = spin.position;
        GroundBinding.MoveScanner(radar, spin);
        radar.rotators = new[] { new TargetDetector.Rotator { transform = spin, axis = new Vector3(0f, degPerSecond, 0f) } };
    }

    // The destroyer's optical lookout.
    internal static TargetDetector AddLookout(GroundBuild build, Transform parent, Vector3 at, UnitPart part, float rangeM)
    {
        GameObject clone = Clone(build, GroundDonor.Lookout, parent, build.Spec.Id + "_optical");
        TargetDetector optical = clone != null ? clone.GetComponentInChildren<TargetDetector>(true) : null;
        if (optical == null) return null;
        clone.transform.SetLocalPositionAndRotation(at, Quaternion.identity);
        optical.attachedUnit = build.Vehicle;
        optical.part = part;
        GroundBinding.SetVisualRange(optical, rangeM);
        OwnScanner(optical, clone.transform, "optical_scanner");
        return optical;
    }

    // The detector that came with a turret's copy, as that turret's sight: it looks from `at` on the turret.
    internal static TargetDetector KeepSight(GroundBuild build, Turret turret, Vector3 at, UnitPart part, float rangeM)
    {
        TargetDetector sight = turret.GetComponentInChildren<TargetDetector>(true);
        if (sight == null) return null;
        sight.attachedUnit = build.Vehicle;
        sight.part = part;
        GroundBinding.SetVisualRange(sight, rangeM);
        if (GameRefs.GroundRefs.DetectorScannerRef != null)
            GameRefs.GroundRefs.DetectorScannerRef(sight) = Spot(turret.transform, turret.name + "_sight", at);
        return sight;
    }

    // A detector whose scanner sits elsewhere on the donor would look from the donor's prefab.
    private static void OwnScanner(TargetDetector detector, Transform clone, string name)
    {
        if (GameRefs.GroundRefs.DetectorScannerRef == null) return;
        Transform scanner = GameRefs.GroundRefs.DetectorScannerRef(detector);
        if (scanner != null && scanner.IsChildOf(clone)) return;
        GameRefs.GroundRefs.DetectorScannerRef(detector) = Spot(clone, name, Vector3.zero);
    }

    private static Transform Spot(Transform parent, string name, Vector3 at)
    {
        var spot = new GameObject(name) { layer = parent.gameObject.layer };
        spot.transform.SetParent(parent, false);
        spot.transform.localPosition = at;
        return spot.transform;
    }

    // ---- effects ----

    // Smoke and tracers that stay behind in the world, on the unit's list of them: the copies' too, the stripped ones not.
    internal static void RefreshGlobalParticles(GameObject prefab)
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
}

// Switches a grafted laser's beam off when its vehicle dies: Laser itself would do that through the power supply it has none of.
internal sealed class GroundLaserGuard : MonoBehaviour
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
