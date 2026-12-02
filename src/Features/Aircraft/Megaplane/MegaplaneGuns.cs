using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Megaplane
{
    internal static class MegaplaneGuns
    {
        internal const string Prefix = "BS_Gun_";
        internal const string SideDonor = "turret_76mm_SideMount";
        internal const float SideScale = 2.5f;
        internal static string Picked { get; private set; }
        internal static string PickedSilo { get; private set; }
        internal static WeaponInfo Bastion { get; private set; }
        internal static WeaponInfo Trident { get; private set; }
        internal static WeaponInfo Coil { get; private set; }
        // VLS missile types a silo pair can be loaded with (outfit kind, missile, rounds per cell), forward default first.
        internal static List<(string Kind, WeaponInfo Info, int Rounds)> SiloKinds { get; } = new List<(string, WeaponInfo, int)>();
        private static readonly Color RailTracer = new Color(.4f, 1.4f, 3f);

        // Every Groza gun is a coil/rail weapon: a private copy of the donor info (ship assets stay untouched), flat
        // fast rounds, and targeting that accepts ground units (minAltitude 0, antiSurface) at the given range.
        private static WeaponInfo Railify(WeaponInfo donor, string key, string name, string shortName, string description,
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

        private static void LoadRails(Gun gun, WeaponInfo info)
        {
            gun.info = info;
            gun.muzzleVelocity = info.muzzleVelocity;
            gun.tracerColor = RailTracer;
            gun.guidedProjectile = null;
            // The 5 s default would kill rounds short of the advertised range.
            gun.bulletSelfDestruct = Mathf.Max(gun.bulletSelfDestruct, 1.5f * info.targetRequirements.maxRange / info.muzzleVelocity);
        }

        private struct Donor { public Transform Root; public WeaponInfo Info; public float Rate; public string Ship; }

        internal static void Graft(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes)
        {
            if (nodes.TryGetValue("GrozaBatteryArt", out Transform library)) library.gameObject.SetActive(false);
            bool railgun = nodes.ContainsKey("Railgun_Pitch");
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
                    if (root.parent == null || !st.All(s => s.Weapons.All(w => w != null && w.transform.IsChildOf(root)))) continue;
                    if (st[0].Weapons[0] is MissileLauncher ml && ml.info != null)
                    {
                        silos.Add(new Donor { Root = root, Info = ml.info, Rate = st.Sum(s => s.Weapons.Sum(w => w.ammo)), Ship = def.jsonKey });
                        continue;
                    }
                    if (!(st[0].Weapons[0] is Gun gun) || gun.info == null || gun.info.missile) continue;
                    donors.Add(new Donor { Root = root, Info = gun.info, Rate = gun.fireRate, Ship = def.jsonKey });
                }
            }
            if (donors.Count == 0) { Debug.LogWarning("[Megaplane] no ship gun turret to borrow"); return; }
            Donor railDonor = donors.FirstOrDefault(d => d.Info.name == "Railgun1");
            Gun stockRail = railDonor.Root == null ? null : railDonor.Root.GetComponentsInChildren<Gun>(true).FirstOrDefault(g => g.info == railDonor.Info);
            Donor heavy = donors.OrderByDescending(d => d.Info.massPerRound).First();
            Donor ciws = donors.OrderByDescending(d => d.Rate).First();
            WeaponMount side = encyclopedia.weaponMounts.FirstOrDefault(m => m != null && (m.jsonKey == SideDonor || m.name == SideDonor));
            Donor[] siloTypes = silos.OrderByDescending(d => d.Rate).ThenBy(d => d.Ship, StringComparer.Ordinal).GroupBy(d => d.Info).Select(g => g.First()).ToArray();
            Donor forwardSilo = Silo(siloTypes, "NL-98");
            Donor aftSilo = Silo(siloTypes, "StratoLance R9", forwardSilo.Info);
            if (aftSilo.Root == null) aftSilo = forwardSilo;
            Picked = (side != null ? side.jsonKey + " x" + SideScale : "no side mount") + " + " + ciws.Ship + "/" + ciws.Root.name + (railgun ? " + rail " + heavy.Ship + "/" + heavy.Root.name : "");
            PickedSilo = string.Join(", ", new[] { forwardSilo, aftSilo }.Where(d => d.Root != null).Select(d => d.Ship + "/" + d.Info.weaponName + " x" + d.Rate));
            Debug.Log("[Megaplane] gun donors: " + Picked + "; silo donors: " + PickedSilo);
            if (Coil == null)
                Coil = Railify(ciws.Info, "WI_BS_Megaplane_Coil", "CR-30 Coil Battery",
                    "COIL", "Turreted coilgun batteries. They guard against missiles first and rake soft ground targets below the wings.",
                    CoilVelocity, 1.5f, 1f, ciws.Info.fireInterval, CoilRange, .5f);

            Donor[] siloLoads = new[] { forwardSilo, aftSilo }.Where(d => d.Root != null).GroupBy(d => d.Info).Select(g => g.First()).ToArray();
            SiloKinds.Clear();
            foreach (KeyValuePair<string, Transform> node in nodes.Where(n => n.Key.StartsWith("GunMount_") || n.Key.StartsWith("SiloMount_")).ToList())
            {
                AeroPart host = node.Value.GetComponentInParent<AeroPart>(true);
                if (node.Key.StartsWith("GunMount_Side_"))
                {
                    if (side != null) SideGun(aircraft, side, node.Key, node.Value, host, stockRail);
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
                foreach (Donor d in siloLoads)
                {
                    string kind = SiloKind(d.Info);
                    GameObject battery = InstallBattery(aircraft, host, d, node.Key + "_" + kind, node.Value.position, down, 0f);
                    FitSiloCells(aircraft, battery, node.Value);
                    MegaplaneOutfitPart part = battery.AddComponent<MegaplaneOutfitPart>();
                    part.Group = group;
                    part.Kind = kind;
                    battery.SetActive(false);
                    if (!SiloKinds.Exists(k => k.Kind == kind))
                        SiloKinds.Add((kind, d.Info, battery.GetComponentsInChildren<MissileLauncher>(true).Sum(l => l.ammo)));
                }
            }
            if (side == null) Debug.LogWarning("[Megaplane] side gun donor absent: " + SideDonor);
            if (railgun && nodes.TryGetValue("Railgun_Pitch", out Transform pitch)) Rail(aircraft, heavy, nodes, pitch, stockRail);
        }

        internal static string SiloKind(WeaponInfo info) => new string(info.weaponName.Where(char.IsLetterOrDigit).ToArray());

        private static Donor Silo(Donor[] donors, string name, WeaponInfo used = null)
        {
            Donor preferred = donors.FirstOrDefault(d => d.Info != used && d.Info.weaponName == name);
            return preferred.Root != null ? preferred : donors.FirstOrDefault(d => d.Info != used);
        }

        private static void FitSiloCells(Aircraft aircraft, GameObject battery, Transform hatch)
        {
            // The ship batteries can carry their own deck art and spawn offsets. The
            // aircraft supplies both, on the same roof section as the native launcher.
            foreach (LODGroup donorLod in battery.GetComponentsInChildren<LODGroup>(true)) donorLod.enabled = false;
            foreach (MeshRenderer donorMesh in battery.GetComponentsInChildren<MeshRenderer>(true)) donorMesh.enabled = false;
            Transform[] cells = hatch.Cast<Transform>().Where(t => t.name.StartsWith("SiloCell_", StringComparison.Ordinal))
                .OrderBy(t => t.name, StringComparer.Ordinal).ToArray();
            if (cells.Length != SiloRounds) throw new InvalidOperationException("Incomplete Groza VLS deck at " + hatch.name);
            foreach (Transform cell in cells) cell.rotation = Quaternion.LookRotation(aircraft.transform.up, aircraft.transform.forward);
            int first = 0;
            foreach (MissileLauncher launcher in battery.GetComponentsInChildren<MissileLauncher>(true))
            {
                launcher.launchTransforms = cells.Skip(first).Take(launcher.ammo).ToArray();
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
                foreach (Gun gun in clone.GetComponentsInChildren<Gun>(true)) LoadRails(gun, Coil);
            foreach (Turret turret in clone.GetComponentsInChildren<Turret>(true))
            {
                if (donor.Info.gun)
                {
                    var sector = new GameObject(name + "_Sector").transform;
                    sector.SetParent(host.transform, false);
                    sector.SetPositionAndRotation(position, Quaternion.LookRotation(aircraft.transform.TransformDirection(new Vector3(.35f * outward, down ? -.94f : .94f, .01f))));
                    var cone = new FiringCone();
                    cone.transform = sector;
                    cone.coneAngle = 90f;
                    turret.firingCones = new[] { cone };
                    turret.traverseRange = 360f;
                    turret.maxElevation = 88f;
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
        private static readonly System.Reflection.FieldInfo LauncherMaxAmmo = AccessTools.Field(typeof(MissileLauncher), "maxAmmo");

        private static void CapSilo(GameObject clone)
        {
            int left = SiloRounds;
            foreach (MissileLauncher l in clone.GetComponentsInChildren<MissileLauncher>(true))
            {
                l.ammo = Mathf.Min(l.ammo, left);
                left -= l.ammo;
                // OnEnable copies ammo into maxAmmo; set it too in case the clone was already enabled.
                LauncherMaxAmmo?.SetValue(l, l.ammo);
            }
        }

        private static GameObject Clone(GameObject donor, Transform parent, string name)
        {
            GameObject clone = Object.Instantiate(donor, parent);
            clone.name = name;
            // NL-98 / R9 donors keep half their cells outside the turret; cloned, those still point at the donor prefab
            // (near the floating origin, i.e. beside the player), so missiles fired from them spawned there.
            foreach (MissileLauncher l in clone.GetComponentsInChildren<MissileLauncher>(true))
                if (l.launchTransforms != null) l.launchTransforms = l.launchTransforms.Where(t => t != null && t.IsChildOf(clone.transform)).ToArray();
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
                Gun gun = turret.GetComponentInChildren<Gun>(true);
                if (gun != null && gun.info != Trident) turret.aimSafetyWeapon = gun;
            }
            foreach (Weapon weapon in clone.GetComponentsInChildren<Weapon>(true)) weapon.AttachToUnit(aircraft);
        }

        private static void Station(Aircraft aircraft, Turret turret, Gun gun)
        {
            if (turret.weaponStations is WeaponStation[] st && st.Length > 0) return;
            var station = new WeaponStation(aircraft, false, false, false, false) { WeaponInfo = gun.info };
            station.Weapons.Add(gun);
            station.Turrets.Add(turret);
            turret.weaponStations = new[] { station };
        }

        private const float CoilVelocity = 1800f, CoilRange = 3000f; // 3 km: the game rejects client hit claims beyond that
        // Flat-shooting rail howitzer: more pierce, less blast than the old shell so the faster cadence stays fair.
        private const float BastionVelocity = 2200f, BastionRange = 9000f, BastionInterval = 2.5f, BastionPierce = 4f, BastionBlast = 3f, BastionMass = 7f;
        private const int BastionRounds = 60;

        private static void SideGun(Aircraft aircraft, WeaponMount side, string key, Transform mount, AeroPart host, Gun stockRail)
        {
            GameObject clone = Clone(side.prefab, host.transform, Prefix + key.Substring("GunMount_".Length));
            Transform t = clone.transform;
            t.localScale = Vector3.one * SideScale;
            t.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, key.EndsWith("_R") ? 180f : 0f, 0f);
            Transform plate = clone.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "angleOffset");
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
                if (gun.muzzles != null && gun.muzzles.Length > 0) MegaplaneRailShot.Fit(gun, stockRail, gun.muzzles[0], false);
                gun.fireRate = 60f / BastionInterval;
                gun.fireInterval = BastionInterval;
                gun.magazineCapacity = BastionRounds;
                gun.maxMagazines = 0;
                gun.magazines = 0;
            }
            Arm(aircraft, clone, "fireSupport");
            foreach (Turret turret in clone.GetComponentsInChildren<Turret>(true))
            {
                Gun gun = turret.GetComponentInChildren<Gun>(true);
                if (gun != null) Station(aircraft, turret, gun);
            }
            clone.layer = host.gameObject.layer;
        }

        private const float RailVelocity = 3000f, RailRange = 20000f;
        internal const float RailInterval = 8f;
        internal const int RailRounds = 40;

        private static void Rail(Aircraft aircraft, Donor heavy, Dictionary<string, Transform> nodes, Transform pitch, Gun stockRail)
        {
            Transform elevator = nodes.TryGetValue("Railgun_Elevator", out Transform e) ? e : pitch.parent;

            var frame = new GameObject("RailgunTraverseFrame").transform;
            frame.SetParent(elevator, false);
            frame.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, 0f, 180f);
            GameObject clone = Clone(heavy.Root.gameObject, frame, Prefix + "Railgun");
            clone.transform.localRotation = Quaternion.identity;
            Turret turret = clone.GetComponentInChildren<Turret>(true);
            Gun gun = clone.GetComponentInChildren<Gun>(true);
            Transform elevation = turret.elevationTransform;
            if (elevation == null) elevation = gun.transform;

            if (elevation != turret.transform && elevation.IsChildOf(turret.transform))
            {
                float height = turret.transform.InverseTransformPoint(elevation.position).y;
                elevation.position = turret.transform.TransformPoint(Vector3.up * height);
            }
            clone.transform.position += pitch.position - elevation.position;
            foreach (MeshRenderer r in clone.GetComponentsInChildren<MeshRenderer>(true))
            {
                r.enabled = false;
                if (r.TryGetComponent(out MeshFilter filter)) filter.sharedMesh = null;
            }
            foreach (Gun other in clone.GetComponentsInChildren<Gun>(true).Where(g => g != gun))
            {
                if (turret.weaponStations is WeaponStation[] st) foreach (WeaponStation s in st) s.Weapons.Remove(other);
                Object.DestroyImmediate(other);
            }
            if (Trident == null)
            {
                WeaponInfo d = gun.info;
                Trident = Railify(d, "WI_BS_Megaplane_Trident", "RG-240 Trident", "RAIL",
                    "Ventral railgun. The doors and elevator must clear before the battery can fire. Reaches 20 km and punches through the heaviest armour. The coils recharge for eight seconds after each shot.",
                    RailVelocity, 6f, .8f, RailInterval, RailRange, 1f);
                Trident.armorTierEffectiveness = Mathf.Max(d.armorTierEffectiveness, 10f);
                Trident.visibilityWhenFired = d.visibilityWhenFired * 3f;
            }
            LoadRails(gun, Trident);
            gun.fireRate = 60f / RailInterval;
            gun.fireInterval = RailInterval;
            gun.magazineCapacity = RailRounds;
            gun.maxMagazines = 0;
            gun.magazines = 0;
            gun.bulletSpread = .01f;
            gun.tracerRatio = 1;
            gun.heatEnabled = false;
            gun.proximityTimer = false;
            gun.ejectionTransform = null;

            var recoil = new GameObject("RailRecoil").transform;
            recoil.SetParent(elevation, false);
            gun.recoilTransform = recoil;
            gun.recoilImpulse = 210000f;
            gun.recoilTravel = 0f;
            turret.traverseRange = 150f;
            turret.traverseRate = 45f;
            turret.elevationRate = 30f;
            turret.minElevation = 1.5f;
            // Matches the ground cone below; 65 left a blind disc (0.47 x altitude wide) the cone still picked targets in.
            turret.maxElevation = 88.5f;
            turret.maxRange = RailRange;
            turret.stowed = true;

            var sector = new GameObject("RailgunGroundSector").transform;
            sector.SetParent(frame, false);
            sector.rotation = Quaternion.LookRotation(-aircraft.transform.up, aircraft.transform.forward);
            var cone = new FiringCone();
            cone.transform = sector;
            cone.coneAngle = 88.5f;
            turret.firingCones = new[] { cone };
            Transform muzzle = null;
            if (nodes.TryGetValue("Railgun_Muzzle", out Transform tip))
            {
                muzzle = new GameObject("RailMuzzle").transform;
                muzzle.SetParent(elevation, false);
                muzzle.SetPositionAndRotation(tip.position, tip.rotation);
                gun.muzzles = new[] { muzzle };
                MegaplaneRailShot.Fit(gun, stockRail, muzzle, true);
            }
            Arm(aircraft, clone, "fireSupport");
            clone.layer = elevator.gameObject.layer;
            MegaplaneRailgun rail = aircraft.gameObject.AddComponent<MegaplaneRailgun>();
            rail.Bind(nodes, turret, gun, elevation, muzzle);
        }

        internal static void Register(Aircraft aircraft)
        {
            var battery = new Dictionary<WeaponInfo, WeaponStation>();
            foreach (MegaplaneBatteryMount mount in aircraft.GetComponentsInChildren<MegaplaneBatteryMount>(true))
            {
                Turret turret = mount.Turret;
                // A battery the loadout left out (Trident, an unloaded VLS type) is switched off and gets no station.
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
                into.Rearm(into.Weapons.Sum(w => w.GetFullAmmo()) - into.GetAmmoTotal());
                aircraft.RegisterWeaponStation(into);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponManager), "OrganizeWeaponStations")]
    internal static class MegaplaneTurretPatch
    {
        private static void Prefix(WeaponManager __instance)
        {
            if (!MegaplaneModule.Is(__instance.aircraft)) return;
            if (__instance.aircraft.TryGetComponent(out MegaplaneOutfit outfit)) outfit.ClearEmptyRows(__instance.hardpointSets);
            MegaplaneGuns.Register(__instance.aircraft);
        }
    }
}
