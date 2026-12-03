using System;
using System.Collections.Generic;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Support.Visuals;

namespace BoscaliSummer.Features.Support.Runtime
{
    /// <summary>Builds and registers the air-launched ASAT-79 Apogee missile mount inside Support without cross-module dependencies.</summary>
    internal static class AsatAirStore
    {
        public const string MountKey = "BS_AsatAir_single";
        public const string DefKey = "BS_AsatAir";
        private const int PrefabHash = 0x42534153; // "BSAS"
        private const float MassKg = 920f;

        private static readonly string[] SupportedAircraft = { "Fighter1", "Multirole1", "SmallFighter1", "FastBomber1" };
        private static readonly string[] CompatibleDonors = { "AAM3_single", "ARM1_single", "AGM_heavy_single", "AAM4_single", "AAM2_single" };

        private static Transform holder;
        private static GameObject missilePrefab;
        private static MissileDefinition definition;
        private static WeaponInfo info;
        private static WeaponMount mount;
        private static bool built;

        internal static bool Is(Missile m) =>
            m != null && m.definition != null && string.Equals(m.definition.jsonKey, DefKey, StringComparison.Ordinal);

        internal static bool Is(WeaponMount m) =>
            m != null && string.Equals(m.jsonKey, MountKey, StringComparison.Ordinal);

        internal static bool AircraftCarriesAsat(Aircraft ac)
        {
            if (ac == null || ac.disabled || ac.weaponStations == null) return false;
            foreach (WeaponStation station in ac.weaponStations)
            {
                if (station == null || station.Ammo <= 0 || station.WeaponInfo == null) continue;
                if (station.WeaponInfo == info) return true;
                if (station.WeaponInfo.weaponPrefab != null &&
                    string.Equals(station.WeaponInfo.weaponPrefab.name, DefKey, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        internal static void ResetSession()
        {
            built = false;
            mount = null;
            definition = null;
            info = null;
            missilePrefab = null;
            if (holder != null) UnityEngine.Object.Destroy(holder.gameObject);
            holder = null;
        }

        internal static void EnsureRegistered()
        {
            TryBuild();
            RegisterNetworkPrefab();
        }

        internal static void TryInstall()
        {
            TryBuild();
            if (!built || mount == null) return;
            RegisterNetworkPrefab();
            InjectAircraftOptions();
        }

        private static Transform EnsureHolder()
        {
            if (holder != null) return holder;
            var go = new GameObject("BoscaliAsatStoreHolder");
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            holder = go.transform;
            return holder;
        }

        private static WeaponMount FindMount(Encyclopedia e, string key)
        {
            if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out WeaponMount byKey) && byKey != null)
                return byKey;
            if (e != null && e.weaponMounts != null)
                foreach (WeaponMount wm in e.weaponMounts)
                    if (wm != null && (string.Equals(wm.jsonKey, key, StringComparison.Ordinal) || string.Equals(wm.name, key, StringComparison.Ordinal)))
                        return wm;
            return null;
        }

        private static void TryBuild()
        {
            Encyclopedia e = GameAccess.EncyclopediaOrNull;
            if (e == null || Encyclopedia.WeaponLookup == null) return;

            if (built && mount != null && definition != null && missilePrefab != null)
            {
                if (!Encyclopedia.WeaponLookup.ContainsKey(MountKey)) Encyclopedia.WeaponLookup[MountKey] = mount;
                if (Encyclopedia.Lookup != null && !Encyclopedia.Lookup.ContainsKey(DefKey)) Encyclopedia.Lookup[DefKey] = definition;
                return;
            }

            WeaponMount donor = FindMount(e, "AAM3_single");
            if (donor == null) donor = FindMount(e, "ARM1_single");
            if (donor == null) donor = FindMount(e, "AAM2_single");
            if (donor == null || donor.prefab == null || donor.info == null || donor.info.weaponPrefab == null) return;

            Missile donorMissile = donor.info.weaponPrefab.GetComponent<Missile>();
            MountedMissile donorRail = donor.prefab.GetComponentInChildren<MountedMissile>(true);
            if (donorMissile == null || !(donorMissile.definition is MissileDefinition donorDef) || donorRail == null) return;

            Transform storeHolder = EnsureHolder();

            missilePrefab = UnityEngine.Object.Instantiate(donor.info.weaponPrefab, storeHolder);
            missilePrefab.name = DefKey;
            NetworkIdentity netId = missilePrefab.GetComponent<NetworkIdentity>();
            if (netId != null) netId.PrefabHash = PrefabHash;

            info = UnityEngine.Object.Instantiate(donor.info);
            info.name = "WI_" + DefKey;
            info.weaponName = "ASAT-79 Apogee";
            info.shortName = "ASAT-79";
            info.description = "Air-launched anti-satellite interceptor. Zoom-climb above 8.5 km at Mach 1.0+ (20-75 deg pitch) within 55 km of a tracked hostile satellite and fire boresight.";
            info.massPerRound = MassKg;
            info.costPerRound = Mathf.Max(0.15f, donor.info.costPerRound * 2f);
            info.boresight = true;
            info.missile = true;
            info.laserGuided = false;
            info.overHorizon = false;
            info.targetRequirements = new TargetRequirements { minRange = 0f, maxRange = 65000f, minAltitude = 0f, maxAltitude = 100000f };
            info.weaponPrefab = missilePrefab;

            definition = UnityEngine.Object.Instantiate(donorDef);
            definition.name = definition.jsonKey = DefKey;
            definition.unitName = "ASAT-79 Apogee";
            definition.description = info.description;
            definition.mass = MassKg;
            definition.value = Mathf.Max(150000f, donorDef.value * 2f);
            definition.unitPrefab = missilePrefab;

            Missile missile = missilePrefab.GetComponent<Missile>();
            missile.definition = definition;
            missile.info = info;
            missile.mass = MassKg;
            missile.blastYield = 0f;
            missile.pierceDamage = 0f;
            missile.impactFuse = true;
            missile.impactFuseDelay = 0f;
            if (missile.motors != null)
            {
                foreach (Missile.Motor motor in missile.motors)
                {
                    if (motor == null) continue;
                    motor.thrust *= 1.35f;
                    motor.fuelMass *= 1.5f;
                }
            }
            ReplaceVisualMesh(missilePrefab, "Asat_Air", 1.15f);

            mount = UnityEngine.Object.Instantiate(donor);
            mount.name = MountKey;
            mount.jsonKey = MountKey;
            mount.mountName = "ASAT-79 Apogee";
            mount.info = info;
            mount.ammo = 1;
            mount.mass = MassKg;
            mount.emptyMass = 95f;
            mount.drag = 6f;
            mount.RCS = 1.6f;

            GameObject mountRoot = UnityEngine.Object.Instantiate(donor.prefab, storeHolder);
            mountRoot.name = MountKey + "_Mount";
            foreach (MountedMissile rail in mountRoot.GetComponentsInChildren<MountedMissile>(true))
            {
                rail.info = info;
                ReplaceVisualMesh(rail.gameObject, "Asat_Air", 1.15f);
            }
            mount.prefab = mountRoot;

            e.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup[MountKey] = mount;
            ((INetworkDefinition)mount).LookupIndex = e.IndexLookup.Count;
            e.IndexLookup.Add(mount);

            if (!e.missiles.Contains(definition)) e.missiles.Add(definition);
            if (Encyclopedia.Lookup != null) Encyclopedia.Lookup[DefKey] = definition;
            ((INetworkDefinition)definition).LookupIndex = e.IndexLookup.Count;
            e.IndexLookup.Add(definition);

            built = true;
            Debug.Log("[Support.AsatAirStore] Built BS_AsatAir_single (ASAT-79 Apogee) from " + donor.jsonKey);
        }

        private static void ReplaceVisualMesh(GameObject root, string prefabName, float scale)
        {
            if (root == null) return;
            GameObject spawned = SpaceModelArt.Spawn(prefabName, root.transform, prefabName + "_Mesh", stripColliders: true);
            if (spawned == null) return;
            foreach (MeshRenderer mr in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr == null || mr.transform.IsChildOf(spawned.transform)) continue;
                mr.enabled = false;
            }
            spawned.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.Euler(90f, 0f, 0f));
            spawned.transform.localScale = Vector3.one * scale;
        }

        private static void RegisterNetworkPrefab()
        {
            if (missilePrefab == null) return;
            NetworkManagerNuclearOption netMgr = NetworkManagerNuclearOption.i;
            ClientObjectManager objects = netMgr != null ? netMgr.ClientObjectManager : null;
            if (objects == null) return;
            NetworkIdentity netId = missilePrefab.GetComponent<NetworkIdentity>();
            if (netId != null) objects.RegisterPrefab(netId);
        }

        private static void InjectAircraftOptions()
        {
            Encyclopedia e = GameAccess.EncyclopediaOrNull;
            if (e == null || e.aircraft == null || mount == null) return;

            var allowed = new HashSet<string>(SupportedAircraft, StringComparer.OrdinalIgnoreCase);
            foreach (AircraftDefinition ac in e.aircraft)
            {
                if (ac == null || ac.unitPrefab == null || !allowed.Contains(ac.jsonKey)) continue;
                WeaponManager wm = ac.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (wm == null || wm.hardpointSets == null) continue;
                foreach (HardpointSet set in wm.hardpointSets)
                {
                    if (set == null || set.weaponOptions == null || !HasCompatibleOption(set.weaponOptions)) continue;
                    if (!set.weaponOptions.Contains(mount)) set.weaponOptions.Add(mount);
                }
            }

            foreach (Aircraft live in UnityEngine.Object.FindObjectsOfType<Aircraft>(true))
            {
                if (live == null || live.definition == null || !allowed.Contains(live.definition.jsonKey)) continue;
                WeaponManager wm = live.weaponManager;
                if (wm == null || wm.hardpointSets == null) continue;
                foreach (HardpointSet set in wm.hardpointSets)
                {
                    if (set == null || set.weaponOptions == null || !HasCompatibleOption(set.weaponOptions)) continue;
                    if (!set.weaponOptions.Contains(mount)) set.weaponOptions.Add(mount);
                }
            }
        }

        private static bool HasCompatibleOption(List<WeaponMount> options)
        {
            foreach (WeaponMount opt in options)
            {
                if (opt == null) continue;
                foreach (string key in CompatibleDonors)
                    if (string.Equals(opt.jsonKey, key, StringComparison.Ordinal) || string.Equals(opt.name, key, StringComparison.Ordinal))
                        return true;
            }
            return false;
        }
    }

    internal sealed class AsatAirStoreService : MonoBehaviour, ISceneService
    {
        private bool installed;

        public void Configure(SupportManager manager) { }

        public void ResetForScene()
        {
            installed = false;
            AsatAirStore.TryInstall();
        }

        private void Update()
        {
            if (installed) return;
            AsatAirStore.TryInstall();
            if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.ContainsKey(AsatAirStore.MountKey))
                installed = true;
        }
    }
}
