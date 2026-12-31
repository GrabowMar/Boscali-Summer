using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Presentation;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Runtime;

/// <summary>
/// Arms the Groza prefab with turrets borrowed from game ships and gun mounts: coil batteries, Bastion flank howitzers,
/// vertical launch silos, the Perun belly railgun and the Zarnitsa laser.
/// </summary>
internal static class MegaplaneGuns
{
    internal const string Prefix = "BS_Gun_";
    internal const string SideDonor = "turret_76mm_SideMount", LaserDonor = "laser_CargoJet1";
    internal const float SideScale = 2.5f;
    internal static string Picked { get; private set; }
    internal static string PickedSilo { get; private set; }
    internal static WeaponInfo Bastion { get; private set; }
    internal static WeaponInfo Perun { get; private set; }
    internal static WeaponInfo Zarnitsa { get; private set; }
    internal static WeaponInfo Coil { get; private set; }
    // Aircraft whose automatic turrets hang on battery mounts and share the fire, safety and network patches.
    internal static bool AnyLive => MegaplaneTemplate.LiveCount > 0 || Hc90Template.LiveCount > 0;
    internal static bool Carries(Unit unit) => MegaplaneTemplate.Is(unit) || Hc90Template.Is(unit as Aircraft);
    internal static bool IsBattery(WeaponInfo info) => info != null && (info == Coil || info == Bastion || info == Perun || info == Zarnitsa);
    // VLS missile types a silo pair can be loaded with (outfit kind, missile, rounds per cell), forward default first.
    internal static List<(string Kind, WeaponInfo Info, int Rounds)> SiloKinds { get; } = new List<(string, WeaponInfo, int)>();
    private static readonly Color CoilTracer = new Color(2.2f, 2.3f, 2.6f);

    // Every Groza gun is a coil/rail weapon: a private copy of the donor info (ship assets stay untouched), flat
    // fast rounds, and targeting that accepts ground units (minAltitude 0, antiSurface) at the given range.
    internal static WeaponInfo Railify(WeaponInfo donor, string key, string name, string shortName, string description,
        float velocity, float pierce, float blast, float interval, float range, float antiSurface)
    {
        WeaponInfo info = Object.Instantiate(donor);
        info.name = key;
        info.weaponName = name;
        info.shortName = shortName;
        info.description = description;
        info.muzzleVelocity = velocity;
        info.maxSpeed = velocity; // -1 on a gun prefab breaks the aim solver's lead
        info.gravMult = .5f;
        info.dragCoef = Mathf.Min(info.dragCoef, .05f); // CIWS donor drag (.5) bled rail rounds to half speed by 2 km
        info.pierceDamage = donor.pierceDamage * pierce;
        info.blastDamage = donor.blastDamage * blast;
        info.fireInterval = interval;
        info.effectiveness.antiSurface = Mathf.Max(info.effectiveness.antiSurface, antiSurface);
        info.targetRequirements.minAltitude = 0f;
        info.targetRequirements.minRange = 0f;
        info.targetRequirements.maxRange = range; // Turret.SetTarget copies this over turret.maxRange
        return info;
    }

    internal static void LoadRails(Gun gun, WeaponInfo info)
    {
        gun.info = info;
        gun.muzzleVelocity = info.muzzleVelocity;
        gun.guidedProjectile = null;
        gun.ejectionTransform = null;
        if (gun.recoilTransform == null) // the game counts shots only for a gun with a recoiling part; MegaplaneGunFx reads the count
        {
            gun.recoilTransform = new GameObject("RailRecoil").transform;
            gun.recoilTransform.SetParent(gun.transform, false);
            gun.recoilTravel = gun.recoilImpulse = 0f;
        }
        // The 5 s default would kill rounds short of the advertised range.
        gun.bulletSelfDestruct = Mathf.Max(gun.bulletSelfDestruct, 1.5f * info.targetRequirements.maxRange / info.muzzleVelocity);
    }

    private struct Donor { public Transform Root; public WeaponInfo Info; public float Rate; public string Ship; }

    internal static void Graft(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        if (nodes.TryGetValue("GrozaBatteryArt", out Transform library)) library.gameObject.SetActive(false);
        bool belly = nodes.ContainsKey("BellyGun_Elevator");
        var donors = new List<Donor>();
        var silos = new List<Donor>();
        foreach (ShipDefinition def in encyclopedia.ships)
        {
            GameObject prefab = def != null ? def.unitPrefab : null;
            if (prefab == null) continue;
            foreach (Turret turret in prefab.GetComponentsInChildren<Turret>(true))
            {
                if (!(turret.weaponStations is WeaponStation[] st) || st.Length == 0 || st[0].Weapons == null || st[0].Weapons.Count == 0) continue;
                Transform root = turret.transform;
                while (root.parent != null && root.parent.GetComponent<UnitPart>() == null) root = root.parent;
                if (root.parent == null) continue;
                bool allInRoot = true;
                int totalAmmo = 0;
                for (int sIdx = 0; sIdx < st.Length && allInRoot; sIdx++)
                {
                    List<Weapon> weapons = st[sIdx].Weapons;
                    for (int wIdx = 0; wIdx < weapons.Count; wIdx++)
                    {
                        Weapon w = weapons[wIdx];
                        if (w == null || !w.transform.IsChildOf(root)) { allInRoot = false; break; }
                        totalAmmo += w.ammo;
                    }
                }
                if (!allInRoot) continue;
                if (st[0].Weapons[0] is MissileLauncher ml && ml.info != null)
                {
                    silos.Add(new Donor { Root = root, Info = ml.info, Rate = totalAmmo, Ship = def.jsonKey });
                    continue;
                }
                if (!(st[0].Weapons[0] is Gun gun) || gun.info == null || gun.info.missile) continue;
                donors.Add(new Donor { Root = root, Info = gun.info, Rate = gun.fireRate, Ship = def.jsonKey });
            }
        }
        if (donors.Count == 0) { Debug.LogWarning("[Megaplane] no ship gun turret to borrow"); return; }
        Donor heavy = donors[0], ciws = donors[0];
        Gun stockRail = null, naval = null; // whose muzzle effects a rail shot is made of
        for (int i = 0; i < donors.Count; i++)
        {
            Donor d = donors[i];
            if (stockRail == null && d.Info.name == "Railgun1") stockRail = GunOf(d);
            if (naval == null && d.Info.name == "Gun127mm_Guided_Naval") naval = GunOf(d);
            if (d.Info.massPerRound > heavy.Info.massPerRound) heavy = d;
            if (d.Rate > ciws.Rate) ciws = d;
        }
        WeaponMount side = null;
        for (int i = 0; i < encyclopedia.weaponMounts.Count; i++)
        {
            WeaponMount m = encyclopedia.weaponMounts[i];
            if (m != null && (m.jsonKey == SideDonor || m.name == SideDonor)) { side = m; break; }
        }
        silos.Sort((a, b) =>
        {
            int cmp = b.Rate.CompareTo(a.Rate);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.Ship, b.Ship);
        });
        var siloTypesList = new List<Donor>();
        var seenSiloInfo = new HashSet<WeaponInfo>();
        for (int i = 0; i < silos.Count; i++)
            if (seenSiloInfo.Add(silos[i].Info)) siloTypesList.Add(silos[i]);
        Donor[] siloTypes = siloTypesList.ToArray();
        Donor forwardSilo = Silo(siloTypes, "NL-98");
        Donor aftSilo = Silo(siloTypes, "StratoLance R9", forwardSilo.Info);
        if (aftSilo.Root == null) aftSilo = forwardSilo;
        Picked = (side != null ? side.jsonKey + " x" + SideScale : "no side mount") + " + " + ciws.Ship + "/" + ciws.Root.name + (belly ? " + belly " + heavy.Ship + "/" + heavy.Root.name : "");

        var siloLoadsList = new List<Donor>(2);
        if (forwardSilo.Root != null) siloLoadsList.Add(forwardSilo);
        if (aftSilo.Root != null && aftSilo.Info != forwardSilo.Info) siloLoadsList.Add(aftSilo);
        var pickedSb = new StringBuilder();
        for (int i = 0; i < 2; i++)
        {
            Donor d = i == 0 ? forwardSilo : aftSilo;
            if (d.Root == null) continue;
            if (pickedSb.Length > 0) pickedSb.Append(", ");
            pickedSb.Append(d.Ship).Append('/').Append(d.Info.weaponName).Append(" x").Append(d.Rate);
        }
        PickedSilo = pickedSb.ToString();
        Debug.Log("[Megaplane] gun donors: " + Picked + "; silo donors: " + PickedSilo);
        if (Coil == null)
            Coil = Railify(ciws.Info, "WI_BS_Megaplane_Coil", "CR-30 Coil Battery",
                "COIL", "Turreted coilgun batteries. They guard against missiles first and rake soft ground targets below the wings.",
                CoilVelocity, 1.5f, 1f, ciws.Info.fireInterval, CoilRange, .5f);

        SiloKinds.Clear();
        var mountNodes = new List<KeyValuePair<string, Transform>>();
        foreach (KeyValuePair<string, Transform> node in nodes)
            if (node.Key.StartsWith("GunMount_") || node.Key.StartsWith("SiloMount_")) mountNodes.Add(node);
        for (int n = 0; n < mountNodes.Count; n++)
        {
            KeyValuePair<string, Transform> node = mountNodes[n];
            AeroPart host = node.Value.GetComponentInParent<AeroPart>(true);
            if (node.Key.StartsWith("GunMount_Side_"))
            {
                if (side != null) SideGun(aircraft, side, node.Key, node.Value, host, stockRail, naval);
                continue;
            }
            if (host == null) continue;
            bool down = node.Key.EndsWith("_Down", StringComparison.Ordinal);
            if (!node.Key.StartsWith("SiloMount_"))
            {
                float outward = node.Key.Contains("_L") ? -1f : node.Key.Contains("_R") ? 1f : 0f;
                if (ciws.Root != null) InstallBattery(aircraft, host, ciws, node.Key.Substring("GunMount_".Length), node.Value.position, down, outward);
                continue;
            }
            // Every silo cell carries each missile type, switched on by the VLS loadout rows (MegaplaneOutfit).
            string group = node.Key == "SiloMount_2" || node.Key == "SiloMount_3" ? MegaplaneOutfit.VlsAft : MegaplaneOutfit.VlsForward;
            for (int lIdx = 0; lIdx < siloLoadsList.Count; lIdx++)
            {
                Donor d = siloLoadsList[lIdx];
                string kind = SiloKind(d.Info);
                GameObject battery = InstallBattery(aircraft, host, d, node.Key + "_" + kind, node.Value.position, down, 0f);
                FitSiloCells(aircraft, battery, node.Value);
                MegaplaneOutfitPart part = battery.AddComponent<MegaplaneOutfitPart>();
                part.Group = group;
                part.Kind = kind;
                battery.SetActive(false);
                if (!SiloKinds.Exists(k => k.Kind == kind))
                {
                    int ammo = 0;
                    foreach (MissileLauncher ml in battery.GetComponentsInChildren<MissileLauncher>(true)) ammo += ml.ammo;
                    SiloKinds.Add((kind, d.Info, ammo));
                }
            }
        }
        if (side == null) Debug.LogWarning("[Megaplane] side gun donor absent: " + SideDonor);
        if (belly)
        {
            Railgun(aircraft, heavy, nodes, stockRail, naval);
            BeamWeapon(aircraft, heavy, nodes, MegaplaneStores.Mount(encyclopedia, LaserDonor));
            aircraft.gameObject.AddComponent<MegaplaneBellyGun>();
        }
        MegaplaneGunFx effects = aircraft.gameObject.AddComponent<MegaplaneGunFx>();
        effects.CoilFlash = Array.Find(GunOf(ciws).muzzleParticles, effect => effect.name.StartsWith("muzzleFlash", StringComparison.Ordinal));
    }

    private static Gun GunOf(Donor donor) => Array.Find(donor.Root.GetComponentsInChildren<Gun>(true), gun => gun.info == donor.Info);

    internal static string SiloKind(WeaponInfo info)
    {
        string raw = info.weaponName;
        var chars = new char[raw.Length];
        int len = 0;
        for (int i = 0; i < raw.Length; i++)
            if (char.IsLetterOrDigit(raw[i])) chars[len++] = raw[i];
        return new string(chars, 0, len);
    }

    private static Donor Silo(Donor[] donors, string name, WeaponInfo used = null)
    {
        Donor fallback = default;
        for (int i = 0; i < donors.Length; i++)
        {
            Donor d = donors[i];
            if (d.Info == used) continue;
            if (d.Info.weaponName == name) return d;
            if (fallback.Root == null) fallback = d;
        }
        return fallback;
    }

    private static void FitSiloCells(Aircraft aircraft, GameObject battery, Transform hatch)
    {
        // The ship batteries can carry their own deck art and spawn offsets. The
        // aircraft supplies both, on the same roof section as the native launcher.
        foreach (LODGroup donorLod in battery.GetComponentsInChildren<LODGroup>(true)) donorLod.enabled = false;
        foreach (MeshRenderer donorMesh in battery.GetComponentsInChildren<MeshRenderer>(true)) donorMesh.enabled = false;
        var cellList = new List<Transform>(SiloRounds);
        foreach (Transform t in hatch)
            if (t.name.StartsWith("SiloCell_", StringComparison.Ordinal)) cellList.Add(t);
        cellList.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        if (cellList.Count != SiloRounds) throw new InvalidOperationException("Incomplete Groza VLS deck at " + hatch.name);
        Quaternion up = Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward);
        for (int i = 0; i < cellList.Count; i++) cellList[i].rotation = up;
        int first = 0;
        foreach (MissileLauncher launcher in battery.GetComponentsInChildren<MissileLauncher>(true))
        {
            var slice = new Transform[launcher.ammo];
            for (int i = 0; i < slice.Length; i++) slice[i] = cellList[first + i];
            launcher.launchTransforms = slice;
            first += launcher.ammo;
        }
    }

    private static GameObject InstallBattery(Aircraft aircraft, AeroPart host, Donor donor, string name, Vector3 position, bool down, float outward)
    {
        Transform parent = host.transform;
        if (down)
        {
            parent = new GameObject(Prefix + name) { layer = host.gameObject.layer }.transform;
            parent.SetParent(host.transform, false);
            parent.SetPositionAndRotation(position, aircraft.transform.rotation * Quaternion.AngleAxis(180f, Vector3.forward));
        }
        GameObject clone = Clone(donor.Root.gameObject, parent, down ? donor.Root.name : Prefix + name);
        clone.transform.SetPositionAndRotation(position, down ? parent.rotation : aircraft.transform.rotation);
        Arm(aircraft, down ? parent.gameObject : clone, "datalink");
        clone.layer = host.gameObject.layer;
        CapSilo(clone);
        if (donor.Info.gun) MegaplaneBatteryArt.Fit(aircraft, clone, false);
        if (donor.Info.gun && Coil != null)
            foreach (Gun gun in clone.GetComponentsInChildren<Gun>(true))
            {
                LoadRails(gun, Coil);
                gun.tracerColor = CoilTracer;
                gun.tracerSize = 1.6f;
                gun.tracerRatio = 2;
                gun.recoilTravel = 0f;
                gun.muzzleParticles = Array.Empty<ParticleSystem>(); // MegaplaneGunFx draws one for all of them
            }
        foreach (Turret turret in clone.GetComponentsInChildren<Turret>(true))
        {
            if (donor.Info.gun)
            {
                var sector = new GameObject(name + "_Sector").transform;
                sector.SetParent(host.transform, false);
                sector.SetPositionAndRotation(position, Quaternion.LookRotation(aircraft.transform.TransformDirection(new Vector3(.35f * outward, down ? -.94f : .94f, .01f))));
                var cone = new FiringCone();
                cone.transform = sector;
                cone.coneAngle = 96f;
                turret.firingCones = new[] { cone };
                turret.traverseRange = 360f;
                turret.minElevation = -6f;
                turret.maxElevation = 88f;
                // The ship drive (42°/s, a 2 s search, .7 s to lock) took 5 s to answer a missile that arrives in 4.
                turret.traverseRate = 240f;
                turret.elevationRate = 160f;
                turret.targetAssessmentInterval = .5f;
                turret.lockTime = .1f;
            }
            else
            {
                turret.firingCones = Array.Empty<FiringCone>();
                turret.firesWithoutAiming = true;
            }
        }
        return down ? parent.gameObject : clone;
    }

    // A cloned ship silo keeps the ship's whole magazine (NL-98 160, R9 128 per battery); an aircraft carries a few.
    private const int SiloRounds = 12;

    private static void CapSilo(GameObject clone)
    {
        int left = SiloRounds;
        foreach (MissileLauncher l in clone.GetComponentsInChildren<MissileLauncher>(true))
        {
            l.ammo = Mathf.Min(l.ammo, left);
            left -= l.ammo;
            // OnEnable copies ammo into maxAmmo; set it too in case the clone was already enabled.
            GameRefs.AircraftRefs.MissileLauncherMaxAmmo?.SetValue(l, l.ammo);
        }
    }

    private static GameObject Clone(GameObject donor, Transform parent, string name)
    {
        GameObject clone = Object.Instantiate(donor, parent);
        clone.name = name;
        // NL-98 / R9 donors keep half their cells outside the turret; cloned, those still point at the donor prefab
        // (near the floating origin, i.e. beside the player), so missiles fired from them spawned there.
        foreach (MissileLauncher l in clone.GetComponentsInChildren<MissileLauncher>(true))
            if (l.launchTransforms != null)
            {
                var kept = new List<Transform>(l.launchTransforms.Length);
                for (int i = 0; i < l.launchTransforms.Length; i++)
                {
                    Transform lt = l.launchTransforms[i];
                    if (lt != null && lt.IsChildOf(clone.transform)) kept.Add(lt);
                }
                l.launchTransforms = kept.ToArray();
            }
        foreach (Joint j in clone.GetComponentsInChildren<Joint>(true)) Object.DestroyImmediate(j);
        foreach (Rigidbody rb in clone.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(rb);
        foreach (UnitPart part in clone.GetComponentsInChildren<UnitPart>(true)) Object.DestroyImmediate(part);
        foreach (Collider c in clone.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        return clone;
    }

    private static void Arm(Aircraft aircraft, GameObject clone, string mode)
    {
        var mount = clone.AddComponent<MegaplaneBatteryMount>();
        mount.Bind(clone.GetComponentInParent<AeroPart>(true), clone.GetComponentInChildren<Turret>(true));
        foreach (Turret turret in clone.GetComponentsInChildren<Turret>(true))
        {
            turret.attachedUnit = aircraft;

            AeroPart island = turret.GetComponentInParent<AeroPart>(true);
            turret.criticalParts = island != null && island.gameObject != aircraft.gameObject ? new UnitPart[] { island } : Array.Empty<UnitPart>();
            turret.fireControl = null;
            turret.targetDetectors = new List<TargetDetector>();
            turret.targetAcquisitionMode = (Turret.TargetAcquisitionMode)System.Enum.Parse(typeof(Turret.TargetAcquisitionMode), mode);
            Weapon weapon = turret.GetComponentInChildren<Weapon>(true);
            if (weapon is Gun || weapon is Laser) turret.aimSafetyWeapon = weapon;
        }
        foreach (Weapon weapon in clone.GetComponentsInChildren<Weapon>(true))
            if (weapon is Laser) weapon.attachedUnit = aircraft; // it wires itself to a power supply: MegaplaneBellyGun, on the live aircraft
            else weapon.AttachToUnit(aircraft);
    }

    private static void Station(Aircraft aircraft, Turret turret, Weapon weapon)
    {
        if (turret.weaponStations is WeaponStation[] st && st.Length > 0) return;
        var station = new WeaponStation(aircraft, false, false, false, false) { WeaponInfo = weapon.info };
        station.Weapons.Add(weapon);
        station.Turrets.Add(turret);
        turret.weaponStations = new[] { station };
    }

    private const float CoilVelocity = 1800f, CoilRange = 3000f;
    // Flat-shooting rail howitzer: more pierce, less blast than the old shell so the faster cadence stays fair.
    private const float BastionVelocity = 2200f, BastionRange = 9000f, BastionInterval = 2.5f, BastionPierce = 4f, BastionBlast = 3f, BastionMass = 7f;
    private const int BastionRounds = 60;

    private static void SideGun(Aircraft aircraft, WeaponMount side, string key, Transform mount, AeroPart host, Gun stockRail, Gun naval)
    {
        GameObject clone = Clone(side.prefab, host.transform, Prefix + key.Substring("GunMount_".Length));
        Transform t = clone.transform;
        t.localScale = Vector3.one * SideScale;
        t.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, key.EndsWith("_R") ? 180f : 0f, 0f);
        Transform plate = null;
        foreach (Transform x in clone.GetComponentsInChildren<Transform>(true))
            if (x.name == "angleOffset") { plate = x; break; }
        if (plate == null) plate = t;
        t.position += mount.position - plate.position;
        MegaplaneBatteryArt.Fit(aircraft, clone, true, mount);
        foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
            if (r.name.Contains("ammoRack", System.StringComparison.OrdinalIgnoreCase)) r.enabled = false;
        if (Bastion == null)
        {
            WeaponInfo d = side.info;
            Bastion = Railify(d, "WI_BS_Megaplane_Bastion", "BL-155 Bastion Rail", "155R",
                "Side-firing 155 mm rail howitzers in the flank ball mounts, two per side. Flat, fast rounds reach 9 km. Select it to lay the battery where you look, or let it fire on its own at ground targets.",
                BastionVelocity, BastionPierce, BastionBlast, BastionInterval, BastionRange, 1f);
            Bastion.massPerRound = d.massPerRound * BastionMass;
            Bastion.visibilityWhenFired = d.visibilityWhenFired * 2f;
        }
        foreach (Gun gun in clone.GetComponentsInChildren<Gun>(true))
        {
            LoadRails(gun, Bastion);
            if (gun.muzzles != null && gun.muzzles.Length > 0) MegaplaneRailShot.Fit(gun, stockRail, naval, gun.muzzles[0], false);
            gun.fireRate = 60f / BastionInterval;
            gun.fireInterval = BastionInterval;
            gun.magazineCapacity = BastionRounds;
            gun.maxMagazines = 0;
            gun.magazines = 0;
        }
        Arm(aircraft, clone, "fireSupport");
        foreach (Turret turret in clone.GetComponentsInChildren<Turret>(true))
        {
            turret.traverseRate = 36f;
            turret.elevationRate = 25f;
            turret.targetAssessmentInterval = 2f;
            FlatFire(turret);
            Gun gun = turret.GetComponentInChildren<Gun>(true);
            if (gun != null) Station(aircraft, turret, gun);
        }
        clone.layer = host.gameObject.layer;
    }

    // A ship gun's solver lobs shells and rakes its lead to and fro. A rail round flies flat to one point.
    private static void FlatFire(Turret turret)
    {
        turret.aimSolver.artillery = false;
        turret.aimSolver.allowHighTrajectory = false;
        turret.aimSolver.rakeAmount = 0f;
    }

    private const float RailVelocity = 4500f, RailRange = 30000f, LaserRange = 40000f;
    internal const float RailInterval = 6f;
    internal const int RailRounds = 32;
    // The laser's power in kW and its bank in kJ: ten seconds of beam. It cuts out at the reserve, waits for the
    // restart level, and takes LaserRecharge seconds to fill from a healthy reactor.
    internal const float LaserPower = 50000f, LaserBank = 500000f, LaserReserve = 25000f, LaserRestart = 150000f, LaserRecharge = 25f;
    internal const float LaserHeat = 1000f, BurnRadius = 1.5f;
    private const float BeamWidth = .55f;

    // Both belly guns hang upside down under the hoist, aimed by the heaviest ship turret with its own art taken off.
    private static MegaplaneBellyRig BellyTurret(Aircraft aircraft, Donor heavy, Dictionary<string, Transform> nodes,
        string art, string kind, float traverse, float elevate, float above)
    {
        Transform hoist = nodes["BellyGun_Elevator"], pitch = nodes[art + "_Pitch"], tip = nodes[art + "_Muzzle"];
        Transform frame = new GameObject(art + "_Traverse").transform; // named like the art: the loadout switches both by prefix
        frame.SetParent(hoist, false);
        frame.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, 0f, 180f);
        GameObject clone = Clone(heavy.Root.gameObject, frame, Prefix + art);
        clone.layer = hoist.gameObject.layer;
        clone.transform.localRotation = Quaternion.identity;
        Turret turret = clone.GetComponentInChildren<Turret>(true);
        // Some ship turrets leave this empty and elevate their first weapon instead; ours has no station yet to look it up in.
        if (turret.elevationTransform == null) turret.elevationTransform = turret.GetComponentInChildren<Gun>(true).transform;
        Transform elevation = turret.elevationTransform;
        elevation.position = turret.transform.TransformPoint(Vector3.up * turret.transform.InverseTransformPoint(elevation.position).y);
        clone.transform.position += pitch.position - elevation.position;
        foreach (MeshRenderer r in clone.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.enabled = false;
            if (r.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
        }
        Transform muzzle = new GameObject(art + "_Bore").transform;
        muzzle.SetParent(elevation, false);
        muzzle.SetPositionAndRotation(tip.position, tip.rotation);

        turret.weaponStations = null;
        turret.traverseRange = 360f;
        turret.traverseRate = traverse;
        turret.elevationRate = elevate;
        turret.minElevation = -above;
        turret.maxElevation = 88.5f; // as far as the cone below reaches, or it picks targets in a blind disc under the hull
        turret.targetAssessmentInterval = 1f;
        turret.lockTime = .2f;
        turret.stowed = true;
        FlatFire(turret);
        Transform sector = new GameObject(art + "_Sector").transform;
        sector.SetParent(frame, false);
        sector.rotation = Quaternion.LookRotation(-aircraft.transform.up, aircraft.transform.forward);
        turret.firingCones = new[] { new FiringCone { transform = sector, coneAngle = 90f + above } };

        MegaplaneBellyRig rig = frame.gameObject.AddComponent<MegaplaneBellyRig>();
        rig.Kind = kind;
        rig.Yaw = nodes[art + "_Yaw"];
        rig.Pitch = pitch;
        if (nodes.TryGetValue(art + "_Barrel", out Transform barrel)) rig.Barrel = barrel;
        if (nodes.TryGetValue("Detail_" + art + "_Bore", out Transform bore)) rig.Bore = bore.GetComponent<Renderer>();
        rig.ArtMuzzle = tip;
        rig.Elevation = elevation;
        rig.Muzzle = muzzle;
        rig.Turret = turret;
        return rig;
    }

    private static void Mount(Aircraft aircraft, MegaplaneBellyRig rig, Weapon weapon)
    {
        rig.Weapon = weapon;
        Station(aircraft, rig.Turret, weapon);
        Arm(aircraft, rig.gameObject, "fireSupport"); // this search also runs stowed: the gun finds a target and lowers itself
    }

    private static void Railgun(Aircraft aircraft, Donor heavy, Dictionary<string, Transform> nodes, Gun stockRail, Gun naval)
    {
        MegaplaneBellyRig rig = BellyTurret(aircraft, heavy, nodes, "Railgun", MegaplaneOutfit.Railgun, 60f, 45f, 4f);
        Gun gun = rig.GetComponentInChildren<Gun>(true);
        foreach (Gun other in rig.GetComponentsInChildren<Gun>(true)) if (other != gun) Object.DestroyImmediate(other);
        if (Perun == null)
        {
            WeaponInfo d = gun.info;
            Perun = Railify(d, "WI_BS_Megaplane_Perun", "RG-460 Perun", "RAIL",
                "Ventral railgun on the forward bay hoist. One shot crosses 30 km in seven seconds and goes through the heaviest armour. The flywheels in the aft bay need six seconds to recharge it.",
                RailVelocity, 9f, 1.2f, RailInterval, RailRange, 1f);
            Perun.armorTierEffectiveness = Mathf.Max(d.armorTierEffectiveness, 10f);
            Perun.visibilityWhenFired = d.visibilityWhenFired * 3f;
        }
        LoadRails(gun, Perun);
        gun.fireRate = 60f / RailInterval;
        gun.fireInterval = RailInterval;
        gun.magazineCapacity = RailRounds;
        gun.maxMagazines = 0;
        gun.magazines = 0;
        gun.bulletSpread = .01f;
        gun.tracerRatio = 1;
        gun.heatEnabled = false;
        gun.proximityTimer = false;
        gun.recoilTransform = new GameObject("RailRecoil").transform; // the donor's own is one of its barrels
        gun.recoilTransform.SetParent(rig.Elevation, false);
        gun.recoilImpulse = 210000f;
        gun.recoilTravel = 0f;
        gun.muzzles = new[] { rig.Muzzle };
        MegaplaneRailShot.Fit(gun, stockRail, naval, rig.Muzzle, true);
        Mount(aircraft, rig, gun);
    }

    private static void BeamWeapon(Aircraft aircraft, Donor heavy, Dictionary<string, Transform> nodes, WeaponMount donor)
    {
        Laser stock = donor != null && donor.prefab != null ? donor.prefab.GetComponentInChildren<Laser>(true) : null;
        if (stock == null) { Debug.LogWarning("[Megaplane] laser donor absent: " + LaserDonor); return; }
        MegaplaneBellyRig rig = BellyTurret(aircraft, heavy, nodes, "Laser", MegaplaneOutfit.Laser, 90f, 70f, 2f);
        foreach (Gun gun in rig.GetComponentsInChildren<Gun>(true)) Object.DestroyImmediate(gun);
        if (Zarnitsa == null)
        {
            Zarnitsa = Object.Instantiate(stock.info);
            Zarnitsa.name = "WI_BS_Megaplane_Zarnitsa";
            Zarnitsa.weaponName = "HEL-50 Zarnitsa";
            Zarnitsa.shortName = "LASER 50MW";
            Zarnitsa.description = "Ventral 50 MW laser on the forward bay hoist. Burns missiles and aircraft out of the sky at 40 km and cuts through vehicles. A full bank holds ten seconds of beam; the reactor refills it in 25.";
            Zarnitsa.useWeaponDoors = false;
            Zarnitsa.boresight = true; // without it the game calls a laser turret on target at any elevation
            Zarnitsa.effectiveness.antiMissile = 1f;
            Zarnitsa.effectiveness.antiAir = 1f;
            Zarnitsa.effectiveness.antiSurface = .6f;
            Zarnitsa.armorTierEffectiveness = 6f;
            Zarnitsa.pK = .5f;
            Zarnitsa.targetRequirements.maxRange = LaserRange;
            Zarnitsa.targetRequirements.minAlignment = 180f;
        }
        Laser laser = Object.Instantiate(stock, rig.Muzzle, false);
        Transform head = laser.transform;
        head.name = "Laser_Emitter";
        head.localPosition = Vector3.zero;
        head.localRotation = Quaternion.identity;
        Vector3 scale = rig.Muzzle.lossyScale; // the beam's length is set in its own units
        head.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        Object.DestroyImmediate(laser.GetComponent<MeshRenderer>());
        foreach (Collider c in laser.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        laser.info = Zarnitsa;
        laser.power = LaserPower;
        laser.minCharge = 0f; // MegaplaneBellyGun.Drained cuts the beam
        laser.fireDamage = laser.blastDamage = 0f; // MegaplaneBellyGun.Burn deals it
        laser.damageAtRange = AnimationCurve.Linear(0f, 1f, LaserRange, .4f);
        laser.beamRenderer.transform.localScale = new Vector3(BeamWidth, BeamWidth, 100f);
        Mount(aircraft, rig, laser);
    }

    internal static void Register(Aircraft aircraft)
    {
        var battery = new Dictionary<WeaponInfo, WeaponStation>();
        foreach (MegaplaneBatteryMount mount in AircraftParts.Find<MegaplaneBatteryMount>(aircraft))
        {
            Turret turret = mount.Turret;
            // A battery the loadout left out (a belly gun, an unloaded VLS type) is switched off and gets no station.
            if (turret == null || !mount.gameObject.activeInHierarchy) continue;
            if (!(turret.weaponStations is WeaponStation[] st) || st.Length == 0) continue;
            WeaponStation station = st[0];

            if (station.Weapons == null) continue;
            Weapon[] local = mount.LocalWeapons(station);
            if (local.Length == 0 || local[0] == null) continue;
            WeaponInfo info = local[0].info;
            turret.SetManual(false);
            if (!battery.TryGetValue(info, out WeaponStation into))
            {
                battery[info] = into = station;
                into.WeaponInfo = info;
                into.Weapons.Clear();
                into.Turrets.Clear();
            }
            foreach (Weapon w in local)
                if (w != null && w.gameObject.activeInHierarchy)
                {
                    into.Weapons.Add(w);
                    w.SetWeaponStation(into);
                }
            if (station != into)
            {
                turret.weaponStations = new[] { into };
                turret.currentWeaponStation = into;
            }
            // Every turret goes on the station's list, also a second turret already sharing it, so selecting the
            // station hands all of them to the pilot (vanilla SetStationActive; BOTE needs a SetActiveStation patch).
            if (into.Turrets == null || !into.Turrets.Contains(turret)) turret.turretIndex = into.AssignTurret(turret);
        }
        foreach (WeaponStation into in battery.Values)
        {
            if (into.Weapons.Count == 0 || aircraft.weaponStations.Contains(into)) continue;
            int fullAmmo = 0;
            for (int i = 0; i < into.Weapons.Count; i++) fullAmmo += into.Weapons[i].GetFullAmmo();
            into.Rearm(fullAmmo - into.GetAmmoTotal());
            aircraft.RegisterWeaponStation(into);
        }
    }
}

/// <summary>
/// The Groza's internal wing weapon bays: wires each cell's doors and service lamp, and sets loaded missiles and bombs to
/// drop down a rail, one round per cell in turn.
/// </summary>
internal sealed class MegaplaneWingBay : MonoBehaviour
{
    internal const string HardpointPrefix = "Hardpoint_WingBay_";
    internal const float DoorHold = 4f;
    private const float RailDelay = 1.15f, RailLength = 6.4f, RailSpeed = 9f, RackDrop = .9f;
    [SerializeField] private Transform[] points;
    private Aircraft aircraft;
    private WeaponManager manager;

    internal static void Install(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var points = new List<Transform>(6);
        var matched = new List<KeyValuePair<string, Transform>>(6);
        foreach (KeyValuePair<string, Transform> node in nodes)
            if (node.Key.StartsWith(HardpointPrefix, StringComparison.Ordinal)) matched.Add(node);
        matched.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        for (int i = 0; i < matched.Count; i++)
        {
            KeyValuePair<string, Transform> node = matched[i];
            string key = node.Key.Substring(HardpointPrefix.Length);
            Transform cell = node.Value.parent;
            Transform port = nodes["WingBayDoor_Port_" + key], starboard = nodes["WingBayDoor_Starboard_" + key];
            MeshRenderer indicator = nodes["WingBayIndicator_" + key].GetComponent<MeshRenderer>();
            var lamp = new GameObject("WingBayServiceLamp").transform;
            lamp.SetParent(cell, false);
            lamp.localPosition = new Vector3(0f, -.3f, 3.4f);
            lamp.localRotation = Quaternion.Euler(60f, 180f, 0f);
            Light service = lamp.gameObject.AddComponent<Light>();
            service.type = LightType.Spot;
            service.color = new Color(1f, .87f, .70f);
            service.intensity = 5f;
            service.range = 10f;
            service.spotAngle = 115f;
            service.shadows = LightShadows.None;
            service.enabled = false;
            cell.gameObject.AddComponent<MegaplaneWingCell>().Bind(port, starboard, service, indicator);
            points.Add(node.Value);
        }
        aircraft.gameObject.AddComponent<MegaplaneWingBay>().points = points.ToArray();
    }

    private void Awake()
    {
        aircraft = GetComponent<Aircraft>();
        manager = aircraft.weaponManager;
        manager.OnWeaponsLoaded += SetDropRails;
    }

    private void OnDestroy()
    {
        if (manager != null) manager.OnWeaponsLoaded -= SetDropRails;
    }

    private void SetDropRails()
    {
        var byRail = new HashSet<Weapon>();
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i] == null) continue;
            MountedMissile[] rounds = points[i].GetComponentsInChildren<MountedMissile>(true);
            // A many-round rack hangs clear of the cell's own shoe and empties from its lowest row up, one round a cell in turn.
            if (rounds.Length > 2) rounds[0].transform.parent.localPosition = RackDrop * Vector3.down;
            Array.Sort(rounds, (a, b) => a.transform.localPosition.y.CompareTo(b.transform.localPosition.y));
            for (int k = 0; k < rounds.Length; k++)
            {
                MountedMissile round = rounds[k];
                round.railDirection = MountedMissile.RailDirection.Down;
                round.railDelay = RailDelay;
                round.railLength = RailLength;
                round.railSpeed = RailSpeed;

                round.bayDoors = Array.Empty<BayDoor>();
                round.priority = k * points.Length + i;
                byRail.Add(round);
            }
        }
        foreach (WeaponStation station in aircraft.weaponStations)
        {
            for (int i = 0; i < station.Weapons.Count; i++)
                if (byRail.Contains(station.Weapons[i])) { station.SortWeapons(aircraft); break; }
        }
    }

}

internal sealed class MegaplaneWingCell : BayDoor
{
    [SerializeField] private Transform port, starboard;
    [SerializeField] private Light service;
    [SerializeField] private MeshRenderer lens;
    private MaterialPropertyBlock illuminated;
    internal float Open => openAmount;

    internal void Bind(Transform leftDoor, Transform rightDoor, Light lamp, MeshRenderer indicator)
    {
        port = leftDoor;
        starboard = rightDoor;
        service = lamp;
        lens = indicator;
        openSpeed = 1.2f;
        closeSpeed = .72f;
    }

    public override void OpenDoor(float duration) => base.OpenDoor(Mathf.Max(openTimer, duration));

    public override void FixedUpdate()  // game 0.35+: BayDoor animates in FixedUpdate
    {
        base.FixedUpdate();
        float angle = Mathf.SmoothStep(0f, 104f, openAmount);
        port.localRotation = Quaternion.AngleAxis(-angle, Vector3.forward);
        starboard.localRotation = Quaternion.AngleAxis(angle, Vector3.forward);
        bool warning = openAmount > .25f;
        if (service.enabled == warning) return;
        service.enabled = warning;
        if (illuminated == null)
        {
            illuminated = new MaterialPropertyBlock();
            illuminated.SetColor(ShaderIds.EmissionColor, new Color(3.1f, 1.1f, .14f));
        }
        lens.SetPropertyBlock(warning ? illuminated : null);
    }
}

/// <summary>
/// Marks one turret battery on the Groza: knows its own barrels and whether it still works, and tells when the line of fire
/// would hit the ship's own hull, terrain or a friend.
/// </summary>
internal sealed class MegaplaneBatteryMount : MonoBehaviour
{
    [SerializeField] private AeroPart part;
    [SerializeField] private Turret turret;
    private Weapon[] localWeapons;

    internal Turret Turret => turret;
    internal string PartName => part != null ? part.name : string.Empty;
    // Capture the donor's own barrels before its station is merged with other turrets.
    // Each refit can then restore a previously unloaded sibling battery.
    internal Weapon[] LocalWeapons(WeaponStation station)
    {
        if (localWeapons != null) return localWeapons;
        var list = new List<Weapon>(station.Weapons.Count);
        for (int i = 0; i < station.Weapons.Count; i++)
        {
            Weapon w = station.Weapons[i];
            if (w != null && w.transform.IsChildOf(transform)) list.Add(w);
        }
        return localWeapons = list.ToArray();
    }
    internal bool Available => turret != null && part != null && part.hitPoints > 0f && !part.IsDetached() && !turret.stowed;

    internal void Bind(AeroPart owner, Turret mount)
    {
        part = owner;
        turret = mount;
    }

    internal bool AimsAt(Unit target) => turret.manual || (target != null && turret.GetTarget() == target);

    private const float InterlockRadius = .12f;
    private static readonly RaycastHit[] Hits = new RaycastHit[64];
    // Weak keys: turrets die with their Groza, nothing to clear on rollback. Empty array = not a Groza battery turret.
    private static readonly ConditionalWeakTable<Turret, Weapon[]> Barrels = new ConditionalWeakTable<Turret, Weapon[]>();

    // Every weapon on this battery turret (BOTE TurretPatches.turretWeaponLookup).
    internal static Weapon[] BarrelsOf(Turret turret) => Barrels.GetValue(turret, t =>
        t.GetComponentInParent<MegaplaneBatteryMount>() != null ? t.GetComponentsInChildren<Weapon>(true) : Array.Empty<Weapon>());

    internal static Weapon AimWeapon(Turret turret, Weapon[] barrels) =>
        turret.aimSafetyWeapon != null ? turret.aimSafetyWeapon : barrels.Length > 0 ? barrels[0] : null;

    // True when the barrel sweep runs into our own hull within 230 m (CourierFireInterlock thin sphere sweep),
    // or hits terrain/friendly obstruction short of the target when obstacleCheckDistance > 1 m (BOTE TurretPatches).
    internal static bool HullMasked(Unit owner, Weapon aim, float obstacleCheckDistance = 0f)
    {
        if (aim == null) return false;
        Turret ownTurret = aim.GetComponentInParent<Turret>();
        Transform ownRoot = ownTurret != null ? ownTurret.transform : aim.transform;
        if (aim is Laser) return Masked(owner, aim.transform, ownRoot, obstacleCheckDistance);
        if (!(aim is Gun gun) || gun.muzzles == null) return false;
        foreach (Transform muzzle in gun.muzzles)
            if (muzzle != null && Masked(owner, muzzle, ownRoot, obstacleCheckDistance)) return true;
        return false;
    }

    private static bool Masked(Unit owner, Transform muzzle, Transform ownRoot, float obstacleCheckDistance)
    {
        float range = Mathf.Max(230f, Mathf.Min(obstacleCheckDistance, 500f));
        int hitCount = Physics.SphereCastNonAlloc(muzzle.position, InterlockRadius, muzzle.forward, Hits, range,
            ~((int)PhysicsLayers.ExclusionZonesMask | (int)PhysicsLayers.MusicAreaMask), QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hitCount; i++)
        {
            Collider col = Hits[i].collider;
            float dist = Hits[i].distance;
            if (col == null || dist <= 0f || col.transform.IsChildOf(ownRoot)) continue;

            if (dist <= 230f)
            {
                MegaplaneHitbox hull = col.GetComponent<MegaplaneHitbox>();
                if (hull != null && hull.Owner != null && hull.Owner.parentUnit == owner) return true;
                UnitPart part = col.GetComponentInParent<UnitPart>();
                if (part != null && part.parentUnit == owner) return true;
            }

            if (obstacleCheckDistance > 1f && dist > 2f && dist < obstacleCheckDistance)
            {
                if (col.gameObject.layer == PhysicsLayers.Statics) return true;
                Unit hitUnit = AircraftParts.OwnerOf(col);
                if (hitUnit != null && hitUnit != owner && owner.NetworkHQ != null && hitUnit.NetworkHQ == owner.NetworkHQ)
                    return true;
            }
        }
        return false;
    }
}

internal static class MegaplaneSiloBattery
{
    internal static bool IsSilo(WeaponStation station) => station != null && station.Weapons.Count > 0 && station.Weapons[0] is MissileLauncher;

    internal static bool CanLaunch(Aircraft aircraft, Unit target, WeaponStation station, bool replay)
    {
        // The pilot's own trigger on the selected silo station fires without a lock and at any range; the turrets' automatic fire keeps both checks.
        bool manual = aircraft.Player != null && aircraft.weaponManager != null && aircraft.weaponManager.currentWeaponStation == station;
        if (aircraft.disabled || station.SafetyIsOn(aircraft) || (target == null ? !manual : target.disabled || target.NetworkHQ == aircraft.NetworkHQ)) return false;
        if (replay) return true;
        if (manual) return station.Ready();
        if (aircraft.TryGetComponent(out MegaplaneFireControl fc) && !fc.AllowsAutoEngagement(station.Turrets.Count > 0 ? station.Turrets[0] : null, target))
            return false;
        float distance = Vector3.Distance(target.transform.position, aircraft.transform.position);
        TargetRequirements range = station.WeaponInfo.targetRequirements;
        return distance >= range.minRange && distance <= range.maxRange && station.Ready();
    }

    internal static bool CanUse(Aircraft aircraft, Unit target, WeaponStation station, MissileLauncher launcher)
    {
        if (launcher.ammo <= 0 || Time.timeSinceLevelLoad - launcher.lastFired < launcher.fireInterval) return false;
        MegaplaneBatteryMount mount = launcher.GetComponentInParent<MegaplaneBatteryMount>();

        return mount != null && mount.Available && (!aircraft.LocalSim || mount.AimsAt(target) || aircraft.weaponManager.currentWeaponStation == station);
    }
}
