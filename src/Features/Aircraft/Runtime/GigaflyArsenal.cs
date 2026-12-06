using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Presentation;
using Mirage;
using NuclearOption.SavedMission;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

// GIGASTARE eye lasers, the rider's gun moved to the AK, and an endless belly rack of soy bottles.
internal static class GigaflyArsenal
{
    internal const string LaserKey = "BS_Gigastare", BottleKey = "BS_SoyBottle", RoundKey = "BS_SoyBottle_Round";
    private const string LaserDonor = "laser_EW1", BottleDonor = "bomb_125_quad";
    private const float BottleKg = 36.3f, LaserGain = 4f;
    private const int RoundHash = 0x42534742;
    private static WeaponMount laser, bottles;
    private static MissileDefinition round;
    private static Encyclopedia catalog;
    private static ClientObjectManager registeredWith;
    internal static WeaponInfo BottleInfo { get; private set; }

    internal static void Install(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> art, Transform holder)
    {
        if (!Encyclopedia.WeaponLookup.TryGetValue(LaserDonor, out WeaponMount laserDonor) || laserDonor == null || laserDonor.prefab == null ||
            laserDonor.prefab.GetComponentInChildren<Laser>(true) == null)
            throw new InvalidOperationException("Gigafly needs the " + LaserDonor + " mount.");
        if (!Encyclopedia.WeaponLookup.TryGetValue(BottleDonor, out WeaponMount bombDonor) || bombDonor == null || bombDonor.prefab == null ||
            bombDonor.info == null || bombDonor.info.weaponPrefab == null || bombDonor.info.weaponPrefab.GetComponent<Missile>() == null)
            throw new InvalidOperationException("Gigafly needs the " + BottleDonor + " mount.");

        WeaponManager manager = aircraft.weaponManager;
        // The COIN's gun is not flagged GunAmmo; accept any gun mount or a built-in Gun on a hardpoint.
        bool IsGun(WeaponMount w) => w != null && (w.GunAmmo || w.info != null && w.info.gun);
        Transform root = aircraft.transform;
        HardpointSet gun = Array.Find(manager.hardpointSets, s => s.hardpoints.Count > 0 &&
            (s.weaponOptions.Exists(IsGun) || s.hardpoints.Exists(h => h.BuiltInWeapons != null && Array.Exists(h.BuiltInWeapons, b => b is Gun))));
        WeaponMount gunMount = gun?.weaponOptions.Find(IsGun);
        Hardpoint first = gun != null ? gun.hardpoints[0] : manager.hardpointSets.SelectMany(s => s.hardpoints).FirstOrDefault();
        UnitPart body = first?.part != null ? first.part : aircraft.GetComponentInChildren<UnitPart>(true);
        Vector3 fallback = first != null ? first.transform.position : root.position;
        Vector3 At(string node) => art.TryGetValue(node, out Transform t) ? t.position : fallback;

        Vector3 muzzle = At("GunPosition");
        if (gun == null)
        {
            // shortcut: no donor gun found, so hang a vanilla 12.7 mm pod on the AK muzzle; model a proper built-in gun if this shows up.
            gunMount = Encyclopedia.WeaponLookup.TryGetValue("Gunpod12.7mm", out WeaponMount pod) ? pod : null;
            if (gunMount == null) throw new InvalidOperationException("The " + GigaflyTemplate.DonorKey + " donor has no gun and Gunpod12.7mm is missing.");
            Debug.LogWarning("[Gigafly] No donor gun set found; using Gunpod12.7mm at GunPosition.");
            gun = Set("AK", gunMount, Anchor("GunPosition"));
        }
        foreach (Hardpoint point in gun.hardpoints)
        {
            point.transform.SetPositionAndRotation(muzzle, root.rotation);
            if (point.BuiltInWeapons != null)
                foreach (Weapon built in point.BuiltInWeapons)
                    if (built != null) built.transform.SetPositionAndRotation(muzzle, root.rotation);
        }

        laser = CloneLaser(laserDonor, holder);
        bottles = CloneBottles(bombDonor, holder);
        manager.hardpointSets = new[]
        {
            gun,
            Set("GIGASTARE", laser, Anchor("Gigastare_Origin_L"), Anchor("Gigastare_Origin_R")),
            Set("SOY BOTTLES", bottles, Anchor("Hardpoint_Soybomb")),
        };

        var fit = new List<WeaponMount> { gunMount, laser, bottles };
        parameters.loadouts = new List<Loadout> { new Loadout { weapons = new List<WeaponMount>(fit) }, new Loadout { weapons = new List<WeaponMount>(fit) } };
        parameters.StandardLoadouts = new[] { new StandardLoadout { Name = "FULL GIGA", FuelRatio = 1f, loadout = new Loadout { weapons = new List<WeaponMount>(fit) } } };

        InstallPower(aircraft);
        aircraft.gameObject.AddComponent<GigaflyRack>();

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
        info.description = "Twin white-hot eye beams. Look at it. Keep looking at it.";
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

    private static WeaponMount CloneBottles(WeaponMount donor, Transform holder)
    {
        Missile donorMissile = donor.info.weaponPrefab.GetComponent<Missile>();
        float donorKg = donor.info.massPerRound;
        float scale = donorKg > 0f ? BottleKg / donorKg : 1f;
        GameObject art = GigaflyVisuals.Bottle;

        GameObject prefab = Object.Instantiate(donor.info.weaponPrefab, holder);
        prefab.name = RoundKey;
        prefab.GetComponent<NetworkIdentity>().PrefabHash = RoundHash;
        if (art != null) Reskin(prefab, null, art);

        WeaponInfo info = BottleInfo = Object.Instantiate(donor.info);
        info.name = "WI_" + BottleKey;
        info.weaponName = "Soy bottle";
        info.shortName = "SOY";
        info.description = "A family-size bottle of soy, dropped with conviction. Hits like an 80 lb bomb. The crate never runs dry.";
        info.weaponPrefab = prefab;
        info.massPerRound = BottleKg;
        info.blastDamage = donor.info.blastDamage * scale;
        info.costPerRound = donor.info.costPerRound * scale;

        round = Object.Instantiate((MissileDefinition)donorMissile.definition);
        round.name = round.jsonKey = RoundKey;
        round.unitName = "Soy bottle";
        round.description = info.description;
        round.mass = BottleKg;
        round.value = info.costPerRound;
        round.unitPrefab = prefab;
        Missile missile = prefab.GetComponent<Missile>();
        missile.definition = round;
        missile.info = info;
        missile.mass = BottleKg;
        missile.blastYield = donorMissile.blastYield * scale;

        WeaponMount mount = Object.Instantiate(donor);
        mount.name = mount.jsonKey = BottleKey;
        mount.info = info;
        mount.prefab = Object.Instantiate(donor.prefab, holder);
        mount.prefab.name = BottleKey;
        MountedMissile[] cells = mount.prefab.GetComponentsInChildren<MountedMissile>(true);
        foreach (MountedMissile cell in cells) cell.info = info;
        if (art != null) Reskin(mount.prefab, cells, art);
        mount.Initialize();
        mount.mountName = "Soy bottles x" + cells.Length;
        mount.mass = mount.emptyMass + BottleKg * mount.ammo;
        Debug.Log("[Gigafly] Soy bottle from " + donor.jsonKey + ": " + donorKg.ToString("0.#") + " kg -> " + BottleKg + " kg (x" + scale.ToString("0.###") +
            "), blastDamage " + donor.info.blastDamage.ToString("0.#") + " -> " + info.blastDamage.ToString("0.#") +
            ", blastYield " + donorMissile.blastYield.ToString("0.###") + " -> " + missile.blastYield.ToString("0.###") +
            ", " + cells.Length + " per load, art " + (art != null));
        return mount;
    }

    // Hide the donor bomb and rack; a bottle rides each cell (or the free-falling round).
    private static void Reskin(GameObject target, MountedMissile[] cells, GameObject art)
    {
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
        if (round == null || laser == null || bottles == null) return;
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
        foreach (WeaponMount mount in new[] { laser, bottles })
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

    internal static void DropIndex(Encyclopedia encyclopedia, INetworkDefinition definition)
    {
        int index = encyclopedia.IndexLookup.IndexOf(definition);
        if (index >= 0)
        {
            if (index == encyclopedia.IndexLookup.Count - 1) encyclopedia.IndexLookup.RemoveAt(index);
            else encyclopedia.IndexLookup[index] = null;
        }
        definition.LookupIndex = null;
    }

    internal static void Unlist(Encyclopedia encyclopedia)
    {
        if (laser != null) encyclopedia.weaponMounts.Remove(laser);
        if (bottles != null) encyclopedia.weaponMounts.Remove(bottles);
        if (round != null) encyclopedia.missiles.Remove(round);
    }

    internal static void Reset()
    {
        if (catalog != null)
        {
            foreach (WeaponMount mount in new[] { bottles, laser })
            {
                if (mount == null) continue;
                catalog.weaponMounts.Remove(mount);
                if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(mount.jsonKey, out WeaponMount current) && current == mount)
                    Encyclopedia.WeaponLookup.Remove(mount.jsonKey);
                DropIndex(catalog, mount);
            }
            if (round != null)
            {
                catalog.missiles.Remove(round);
                if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(RoundKey, out UnitDefinition unit) && unit == round)
                    Encyclopedia.Lookup.Remove(RoundKey);
                DropIndex(catalog, round);
            }
        }
        if (registeredWith != null && round != null && round.unitPrefab != null)
            registeredWith.UnregisterPrefab(round.unitPrefab.GetComponent<NetworkIdentity>());
        // Mount and round prefabs live under the template holder, which GigaflyTemplate destroys.
        foreach (Object asset in new Object[] { laser != null ? laser.info : null, laser, BottleInfo, bottles, round })
            if (asset != null) Object.Destroy(asset);
        laser = bottles = null;
        round = null;
        BottleInfo = null;
        catalog = null;
        registeredWith = null;
    }
}

// Lives on every Gigafly. Each peer replays the release (WeaponStation.LaunchMount runs on owner, server and observers),
// so rearming locally once the rail animation has hidden the cell keeps the crate full everywhere without an RPC.
internal sealed class GigaflyRack : MonoBehaviour
{
    // shortcut: a fixed margin, not RTT; past ~0.5 s one-way lag a held trigger can still drop a release the server rejects.
    // Upgrade to a server-sent RpcRearm if remote pilots report missing bottles.
    private const float RemoteRefillLag = 0.6f;
    private Aircraft aircraft;
    private int spentBefore;
    private float refillAt = -1f;

    private void Awake() => aircraft = GetComponent<Aircraft>();

    private void Update()
    {
        if (aircraft == null || aircraft.disabled) return;
        PowerSupply power = aircraft.powerSupply;
        if (power != null && power.GetCharge() < 1f) power.SetFullyCharged();
        List<WeaponStation> stations = aircraft.weaponStations;
        if (stations == null || GigaflyArsenal.BottleInfo == null) return;
        int total = 0, left = 0;
        foreach (WeaponStation station in stations)
        {
            if (station == null || station.WeaponInfo != GigaflyArsenal.BottleInfo) continue;
            int spent = 0;
            bool busy = false;
            foreach (Weapon weapon in station.Weapons)
            {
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
        audio.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        audio.clip = clip;
        audio.spatialBlend = 1f;
        audio.dopplerLevel = 0f;
        audio.minDistance = 10f;
        audio.maxDistance = 2000f;
        audio.Play();
        Destroy(audio, clip.length + .1f);
    }
}
