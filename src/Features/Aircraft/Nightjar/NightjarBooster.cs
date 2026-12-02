using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarBooster
    {
        internal const string Key = "BS_Nightjar_Apogee";
        internal const string Name = "ARP-7 Apogee";
        private static WeaponMount mount;
        private static Encyclopedia catalog;

        internal static void Install(Aircraft aircraft, AircraftDefinition definition)
        {
            WeaponManager manager = aircraft.weaponManager;
            Transform art = aircraft.transform.Find("NightjarBooster");
            if (art == null) throw new InvalidOperationException("Nightjar booster artwork is missing.");

            mount = ScriptableObject.CreateInstance<WeaponMount>();
            var info = ScriptableObject.CreateInstance<WeaponInfo>();
            mount.info = info;
            info.name = Key + "_Info";
            info.weaponName = Name;
            info.shortName = "APOGEE";
            info.description = "Twin conformal rocket packs for a stratospheric climb. Select APOGEE and hold fire to burn. Release to coast. The count shows seconds of boost remaining. Attitude jets respond to flight controls in thin air. Ground crews replenish the pack on rearm.";
            info.targetRequirements = new TargetRequirements { maxRange = 1f };
            info.massPerRound = 9f;
            info.costPerRound = .003f;
            info.useWeaponDoors = false;
            WeaponMount iconSource = manager.hardpointSets.SelectMany(s => s.weaponOptions)
                .FirstOrDefault(w => w != null && w.info != null && w.info.missile && w.info.weaponIcon != null);
            if (iconSource != null) info.weaponIcon = iconSource.info.weaponIcon;

            // The authored pair is one store at the airframe origin. The native mount owns its lifetime,
            // so changing fits updates the hangar preview and removes both bottles from the live aircraft.
            art.SetParent(aircraft.transform.parent, false);
            mount.prefab = art.gameObject;
            art.gameObject.SetActive(true);
            var rocket = art.gameObject.AddComponent<NightjarRocket>();
            rocket.info = info;
            rocket.ammo = NightjarRocket.Endurance;
            NightjarPlumes.Install(art, aircraft);

            mount.name = mount.jsonKey = Key;
            mount.mountName = Name;
            mount.emptyMass = 240f;
            mount.emptyCost = .12f;
            mount.emptyDrag = mount.drag = .015f;
            mount.emptyRCS = mount.RCS = .015f;
            mount.ammo = NightjarRocket.Endurance;
            mount.mass = mount.emptyMass + info.massPerRound * mount.ammo;
            mount.GearSafety = false;
            mount.GroundSafety = true;

            Transform anchor = new GameObject("ApogeeMount").transform;
            anchor.SetParent(aircraft.transform, false);
            // Both cassettes sit beside the aft engines. Their mass and damage follow that structural
            // section, including during ejection or loss of the front fuselage.
            UnitPart fuselage = aircraft.GetComponentsInChildren<UnitPart>(true).First(p => p.name == "fuselage_R");
            anchor.SetParent(fuselage.transform, true);
            var point = new Hardpoint
            {
                transform = anchor, part = fuselage, bayDoors = Array.Empty<BayDoor>(),
                pylonOptions = Array.Empty<Hardpoint.HardpointPylon>(),
                BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()
            };
            var slot = new HardpointSet
            {
                name = "Special module", hardpoints = new List<Hardpoint> { point },
                precludingHardpointSets = new List<byte>(), weaponOptions = new List<WeaponMount> { null, mount }
            };
            var native = manager.hardpointSets;
            if (native.Length >= 16) throw new InvalidOperationException("Too many Nightjar hardpoint sets for a network loadout.");
            manager.hardpointSets = native.Append(slot).ToArray();
            BuildPresets(definition.aircraftParameters, native);
        }

        private static void BuildPresets(AircraftParameters parameters, HardpointSet[] native)
        {
            // Some game builds leave the Ifrit's standard presets empty. Compose these fits from
            // the actual native bay options, preserving the aircraft's clean external planform.
            var patrol = new Loadout { weapons = new List<WeaponMount>(new WeaponMount[native.Length + 1]) };
            for (int i = 0; i < native.Length; i++)
            {
                var row = native[i];
                if (row.BlockedByOtherHardpoint(patrol)) continue;
                bool bay = row.hardpoints.Any(h => h.bayDoors?.Length > 0 ||
                    h.transform.name.IndexOf("bay", StringComparison.OrdinalIgnoreCase) >= 0);
                if (bay)
                {
                    var missiles = row.weaponOptions.Where(w => w != null && w.info != null && !w.info.nuclear &&
                        (w.jsonKey.StartsWith("AAM", StringComparison.OrdinalIgnoreCase) ||
                         w.jsonKey.StartsWith("IRMS", StringComparison.OrdinalIgnoreCase) ||
                         w.info.missile && w.info.effectiveness.antiAir > 0f));
                    patrol.weapons[i] = missiles.OrderByDescending(w => w.info.targetRequirements.maxRange)
                        .ThenByDescending(w => w.ammo).FirstOrDefault();
                }
                if (patrol.weapons[i] == null)
                    patrol.weapons[i] = row.weaponOptions.FirstOrDefault(w => w != null && w.GunAmmo);
            }
            var climb = new Loadout { weapons = new List<WeaponMount>(patrol.weapons) };
            climb.weapons[native.Length] = mount;
            parameters.StandardLoadouts = new[]
            {
                new StandardLoadout { Name = "Air patrol", FuelRatio = .8f, loadout = patrol },
                new StandardLoadout { Name = "Stratospheric intercept", FuelRatio = .9f, loadout = climb }
            };
            parameters.loadouts = new List<Loadout> { patrol, climb };
        }

        internal static void Register(Encyclopedia encyclopedia)
        {
            catalog = encyclopedia;
            if (!catalog.weaponMounts.Contains(mount)) catalog.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup[Key] = mount;
            int index = catalog.IndexLookup.IndexOf(mount);
            if (index < 0)
            {
                index = catalog.IndexLookup.Count;
                catalog.IndexLookup.Add(mount);
            }
            ((INetworkDefinition)mount).LookupIndex = index;
        }

        internal static bool IsFitted(Aircraft aircraft)
        {
            if (aircraft == null || aircraft.weaponManager == null) return false;
            foreach (HardpointSet slot in aircraft.weaponManager.hardpointSets)
                if (slot.weaponMount != null && slot.weaponMount.jsonKey == Key && slot.hardpoints.Count > 0)
                {
                    UnitPart part = slot.hardpoints[0].part;
                    return part != null && !part.IsDetached();
                }
            return false;
        }

        internal static void Reset()
        {
            if (mount != null)
            {
                if (catalog != null)
                {
                    catalog.weaponMounts.Remove(mount);
                    int index = catalog.IndexLookup.IndexOf(mount);
                    if (index >= 0)
                    {
                        if (index == catalog.IndexLookup.Count - 1) catalog.IndexLookup.RemoveAt(index);
                        else catalog.IndexLookup[index] = null;
                    }
                }
                if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(Key, out WeaponMount current) && current == mount)
                    Encyclopedia.WeaponLookup.Remove(Key);
                if (mount.prefab != null && mount.prefab.TryGetComponent(out NightjarPlumes fx)) fx.Release();
                Object.Destroy(mount.prefab);
                Object.Destroy(mount.info);
                Object.Destroy(mount);
            }
            mount = null;
            catalog = null;
        }
    }
}
