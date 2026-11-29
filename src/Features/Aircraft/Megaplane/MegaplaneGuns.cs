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
        internal const float SideScale = 3.2f;
        internal static string Picked { get; private set; }
        internal static string PickedSilo { get; private set; }
        internal static WeaponInfo Bastion { get; private set; }
        internal static WeaponInfo Trident { get; private set; }

        private struct Donor { public Transform Root; public WeaponInfo Info; public float Rate; public string Ship; }

        internal static void Graft(Encyclopedia encyclopedia, Aircraft aircraft, Dictionary<string, Transform> nodes, bool railgun)
        {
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
                        // A launch point outside the clone keeps pointing at the donor prefab, whose position is near the
                        // floating origin, i.e. next to the player (modded ships). Only donors whose cells come along.
                        foreach (WeaponStation s in st) foreach (Weapon w in s.Weapons) if (w is MissileLauncher l)
                            Debug.Log("[Megaplane] probe " + def.jsonKey + "/" + l.info.weaponName + " root=" + root.name + " launcher=" + l.name +
                                " cells=" + (l.launchTransforms == null ? "null" : string.Join("|", l.launchTransforms.Select(t => t == null ? "NULL" : t.name + (t.IsChildOf(root) ? "" : "!OUT:" + t.root.name + "@" + t.position + (t.gameObject.scene.IsValid() ? "" : "(asset)"))))));
                        silos.Add(new Donor { Root = root, Info = ml.info, Rate = st.Sum(s => s.Weapons.Sum(w => w.ammo)), Ship = def.jsonKey });
                        continue;
                    }
                    if (!(st[0].Weapons[0] is Gun gun) || gun.info == null || gun.info.missile) continue;
                    donors.Add(new Donor { Root = root, Info = gun.info, Rate = gun.fireRate, Ship = def.jsonKey });
                }
            }
            if (donors.Count == 0) { Debug.LogWarning("[Megaplane] no ship gun turret to borrow"); return; }
            Donor heavy = donors.OrderByDescending(d => d.Info.massPerRound).First();
            Donor ciws = donors.OrderByDescending(d => d.Rate).First();
            WeaponMount side = encyclopedia.weaponMounts.FirstOrDefault(m => m != null && (m.jsonKey == SideDonor || m.name == SideDonor));
            Donor[] siloTypes = silos.OrderByDescending(d => d.Rate).ThenBy(d => d.Ship, StringComparer.Ordinal).GroupBy(d => d.Info).Select(g => g.First()).ToArray();
            Donor forwardSilo = Silo(siloTypes, "NL-98");
            Donor aftSilo = Silo(siloTypes, "StratoLance R9", forwardSilo.Info);
            if (aftSilo.Root == null) aftSilo = forwardSilo;
            Picked = (side != null ? side.jsonKey + " x" + SideScale : "no side mount") + " + " + ciws.Ship + "/" + ciws.Root.name + (railgun ? " + rail " + heavy.Ship + "/" + heavy.Root.name : "");
            PickedSilo = string.Join(", ", new[] { forwardSilo, aftSilo }.Where(d => d.Root != null).Select(d => d.Ship + "/" + d.Info.weaponName + " x" + d.Rate));
            Debug.Log("[Megaplane] silo donors: " + PickedSilo);

            foreach (KeyValuePair<string, Transform> node in nodes.Where(n => n.Key.StartsWith("GunMount_") || n.Key.StartsWith("SiloMount_")).ToList())
            {
                AeroPart host = node.Value.GetComponentInParent<AeroPart>(true);
                if (node.Key.StartsWith("GunMount_Side_"))
                {
                    if (side != null) SideGun(aircraft, side, node.Key, node.Value, host);
                    continue;
                }
                bool isSilo = node.Key.StartsWith("SiloMount_");
                bool secondPair = node.Key == "SiloMount_2" || node.Key == "SiloMount_3";
                Donor d = isSilo ? (secondPair ? aftSilo : forwardSilo) : ciws;
                if (d.Root == null || host == null) continue;
                bool down = node.Key.EndsWith("_Down", StringComparison.Ordinal);
                InstallBattery(aircraft, host, d, isSilo ? node.Key : node.Key.Substring("GunMount_".Length), node.Value.position, down, 0f);
            }
            foreach (int sign in new[] { -1, 1 })
            {
                string sideSuffix = sign < 0 ? "_L" : "_R";
                AddWingBattery(aircraft, nodes, ciws, "Wing_Inner" + sideSuffix, "CIWS_Inner" + sideSuffix + "_Down", new Vector3(72f * sign, 3.07f, -17f), true, sign);
                AddWingBattery(aircraft, nodes, ciws, "Wing_Mid" + sideSuffix, "CIWS_Mid" + sideSuffix, new Vector3(117f * sign, 6.57f, -26f), false, sign);
            }
            if (side == null) Debug.LogWarning("[Megaplane] side gun donor absent: " + SideDonor);
            if (railgun && nodes.TryGetValue("Railgun_Pitch", out Transform pitch)) Rail(aircraft, heavy, nodes, pitch);
        }

        private static Donor Silo(Donor[] donors, string name, WeaponInfo used = null)
        {
            Donor preferred = donors.FirstOrDefault(d => d.Info != used && d.Info.weaponName == name);
            return preferred.Root != null ? preferred : donors.FirstOrDefault(d => d.Info != used);
        }

        private static void AddWingBattery(Aircraft aircraft, Dictionary<string, Transform> nodes, Donor donor,
            string wingName, string name, Vector3 skinPoint, bool down, int sign)
        {
            if (!nodes.TryGetValue(wingName, out Transform wing)) return;
            AeroPart host = wing.GetComponentInParent<AeroPart>(true);
            if (host == null) return;

            string pedestalName = down ? "VentralBarbette_2" : "DorsalBarbette_0";
            if (nodes.TryGetValue(pedestalName, out Transform pedestal) && pedestal.GetComponent<MeshFilter>() is MeshFilter mesh && pedestal.GetComponent<MeshRenderer>() is MeshRenderer renderer)
            {
                var foundation = new GameObject("Groza_" + name + "_Base") { layer = host.gameObject.layer };
                foundation.transform.SetParent(host.transform, false);
                foundation.transform.SetPositionAndRotation(aircraft.transform.TransformPoint(skinPoint), aircraft.transform.rotation);
                foundation.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                foundation.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
            }
            InstallBattery(aircraft, host, donor, name, aircraft.transform.TransformPoint(skinPoint), down, sign);
        }

        private static void InstallBattery(Aircraft aircraft, AeroPart host, Donor donor, string name, Vector3 position, bool down, float outward)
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
        }

        private static GameObject Clone(GameObject donor, Transform parent, string name)
        {
            GameObject clone = Object.Instantiate(donor, parent);
            clone.name = name;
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

        private const float BastionInterval = 2f, BastionPierce = 2.5f, BastionBlast = 5f, BastionMass = 7f;
        private const int BastionRounds = 60;

        private static void SideGun(Aircraft aircraft, WeaponMount side, string key, Transform mount, AeroPart host)
        {
            GameObject clone = Clone(side.prefab, host.transform, Prefix + key.Substring("GunMount_".Length));
            Transform t = clone.transform;
            t.localScale = Vector3.one * SideScale;
            t.rotation = aircraft.transform.rotation * Quaternion.Euler(0f, key.EndsWith("_R") ? 180f : 0f, 0f);
            Transform plate = clone.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == "angleOffset");
            if (plate == null) plate = t;
            t.position += mount.position - plate.position;
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true))
                if (r.name.Contains("ammoRack", System.StringComparison.OrdinalIgnoreCase)) r.enabled = false;
            if (Bastion == null)
            {
                WeaponInfo d = side.info;
                Bastion = Object.Instantiate(d);
                Bastion.name = "WI_BS_Megaplane_Bastion";
                Bastion.weaponName = "BL-155 Bastion";
                Bastion.shortName = "155";
                Bastion.description = "Side-firing 155 mm gunship howitzer in the flank ball mounts, two per side. Select it to lay the battery where you look, or let it fire on its own at ground targets.";
                Bastion.pierceDamage = d.pierceDamage * BastionPierce;
                Bastion.blastDamage = d.blastDamage * BastionBlast;
                Bastion.massPerRound = d.massPerRound * BastionMass;
                Bastion.fireInterval = BastionInterval;
                Bastion.visibilityWhenFired = d.visibilityWhenFired * 2f;
            }
            foreach (Gun gun in clone.GetComponentsInChildren<Gun>(true))
            {
                gun.info = Bastion;

                gun.guidedProjectile = null;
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

        private const float RailVelocity = 3000f;
        internal const float RailInterval = 12f;
        private const int RailRounds = 40;

        private static void Rail(Aircraft aircraft, Donor heavy, Dictionary<string, Transform> nodes, Transform pitch)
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
            foreach (Renderer r in clone.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (Gun other in clone.GetComponentsInChildren<Gun>(true).Where(g => g != gun))
            {
                if (turret.weaponStations is WeaponStation[] st) foreach (WeaponStation s in st) s.Weapons.Remove(other);
                Object.DestroyImmediate(other);
            }
            if (Trident == null)
            {
                WeaponInfo d = gun.info;
                Trident = Object.Instantiate(d);
                Trident.name = "WI_BS_Megaplane_Trident";
                Trident.weaponName = "RG-240 Trident";
                Trident.shortName = "RAIL";
                Trident.description = "Ventral railgun. The doors and elevator must clear before the battery can fire. The coils recharge for twelve seconds after each shot.";
                Trident.muzzleVelocity = RailVelocity;
                Trident.maxSpeed = RailVelocity;
                Trident.pierceDamage = d.pierceDamage * 6f;
                Trident.blastDamage = d.blastDamage * .6f;
                Trident.fireInterval = RailInterval;
                Trident.visibilityWhenFired = d.visibilityWhenFired * 3f;
                Trident.gravMult = .5f;
            }
            gun.info = Trident;
            gun.muzzleVelocity = RailVelocity;
            gun.fireRate = 60f / RailInterval;
            gun.fireInterval = RailInterval;
            gun.magazineCapacity = RailRounds;
            gun.maxMagazines = 0;
            gun.magazines = 0;
            gun.bulletSpread = .01f;
            gun.tracerRatio = 1;
            gun.tracerColor = new Color(.4f, 1.4f, 3f);
            gun.heatEnabled = false;
            gun.proximityTimer = false;
            gun.guidedProjectile = null;
            gun.ejectionTransform = null;

            var recoil = new GameObject("RailRecoil").transform;
            recoil.SetParent(elevation, false);
            gun.recoilTransform = recoil;
            gun.recoilImpulse = 210000f;
            gun.recoilTravel = 0f;
            turret.traverseRange = 150f;
            turret.traverseRate = 32f;
            turret.elevationRate = 19f;
            turret.minElevation = 1.5f;
            turret.maxElevation = 65f;
            turret.maxRange = 30000f;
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
                foreach (ParticleSystem p in clone.GetComponentsInChildren<ParticleSystem>(true))
                    if (p.transform.parent.GetComponentInParent<ParticleSystem>() == null)
                    {
                        p.transform.SetParent(muzzle, true);
                        p.transform.position = muzzle.position;
                    }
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
                if (turret == null) continue;
                if (!(turret.weaponStations is WeaponStation[] st) || st.Length == 0) continue;
                WeaponStation station = st[0];

                if (station.Weapons == null || station.Weapons.Count == 0 || station.Weapons[0] == null) continue;
                WeaponInfo info = station.Weapons[0].info;
                turret.SetManual(false);
                if (!battery.TryGetValue(info, out WeaponStation into))
                {
                    battery[info] = into = station;
                    into.WeaponInfo = info;
                }
                else if (station != into)
                {
                    foreach (Weapon w in station.Weapons) if (w != null && !into.Weapons.Contains(w)) { into.Weapons.Add(w); w.SetWeaponStation(into); }
                    turret.weaponStations = new[] { into };
                    turret.currentWeaponStation = into;
                    into.FullAmmo = 0;
                }
                // Every turret goes on the station's list, also a second turret already sharing it, so selecting the
                // station hands all of them to the pilot (vanilla SetStationActive; BOTE needs a SetActiveStation patch).
                if (into.Turrets == null || !into.Turrets.Contains(turret)) turret.turretIndex = into.AssignTurret(turret);
            }
            foreach (WeaponStation into in battery.Values)
            {
                if (aircraft.weaponStations.Contains(into)) continue;
                if (into.FullAmmo == 0) into.Rearm(into.Weapons.Sum(w => w != null ? w.GetFullAmmo() : 0) - into.GetAmmoTotal());
                aircraft.RegisterWeaponStation(into);
            }
        }
    }

    [HarmonyPatch(typeof(WeaponManager), "OrganizeWeaponStations")]
    internal static class MegaplaneTurretPatch
    {
        private static void Prefix(WeaponManager __instance)
        {
            if (MegaplaneModule.Is(__instance.aircraft)) MegaplaneGuns.Register(__instance.aircraft);
        }
    }
}
