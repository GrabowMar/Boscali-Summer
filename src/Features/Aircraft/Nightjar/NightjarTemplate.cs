using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Diagnostics;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Util;
using Mirage;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Nightjar
{
    internal static class NightjarTemplate
    {
        internal const string Key = "BS_Nightjar";
        internal const string DonorKey = "Multirole1";
        internal const float UnboostedTopSpeed = 1450f;
        private const int PrefabHash = 0x42534E4A;
        internal static AircraftDefinition Definition { get; private set; }
        private static Encyclopedia catalogue;
        private static GameObject holder;
        private static ClientObjectManager registeredManager;
        private static Sprite mapIcon;
        private static Texture2D mapTexture;
        private static bool building;

        internal static void Register(Encyclopedia encyclopedia)
        {
            if (building || encyclopedia == null || encyclopedia.IndexLookup == null || Encyclopedia.Lookup == null ||
                Encyclopedia.WeaponLookup == null || Encyclopedia.Lookup.ContainsKey(Key)) return;
            if (!Encyclopedia.Lookup.TryGetValue(DonorKey, out UnitDefinition donor) || donor is not AircraftDefinition ifrit) return;
            building = true;
            try
            {
                catalogue = encyclopedia;
                if (Definition == null) Build(ifrit);
                var manager = GameAccess.NetworkManagerOrNull;
                if (manager != null && manager.ClientObjectManager != null)
                {
                    manager.ClientObjectManager.RegisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                    registeredManager = manager.ClientObjectManager;
                }
                encyclopedia.aircraft.Add(Definition);
                ((INetworkDefinition)Definition).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(Definition);
                Encyclopedia.Lookup.Add(Key, Definition);
                encyclopedia.aircraftAndVehiclesCache = null;
                NightjarBooster.Register(encyclopedia);
                Debug.Log("[Nightjar] Registered " + Definition.unitName + " as " + Key + " with " +
                    Definition.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets.Length + " stations.");
            }
            catch (Exception e)
            {
                Reset();
                PatchGuard.Report("Nightjar.Registration", e);
            }
            finally { building = false; }
        }

        private static void Build(AircraftDefinition donor)
        {
            holder = new GameObject("NightjarTemplates");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            GameObject prefab = Object.Instantiate(donor.unitPrefab, holder.transform);
            prefab.name = Key;
            prefab.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            prefab.GetComponent<NetworkIdentity>().PrefabHash = PrefabHash;
            Definition = Object.Instantiate(donor);
            Definition.aircraftParameters = Object.Instantiate(donor.aircraftParameters);
            Definition.name = Key;
            Definition.jsonKey = Key;
            Definition.WorkshopTag = Key;
            Definition.code = "XF-72";
            Definition.unitName = "XF-72 Nightjar";
            Definition.bogeyName = "High-altitude fighter";
            Definition.description = "A 2080 experimental stratospheric interceptor. Twin air-breathing engines carry a ceramic-skinned chine delta to the edge of the atmosphere. Fit the optional rocket pack for a short exoatmospheric sortie, then return to a conventional runway.";
            Definition.value = 158f;
            Definition.maxEditorHeight = 120000f;
            Definition.unitPrefab = prefab;
            byte[] silhouette = EmbeddedResources.ReadAll(typeof(NightjarTemplate).Assembly, "BoscaliSummer.Nightjar.MapIcon", 256 * 1024);
            if (PngSprites.TryLoad(silhouette, 512, Key + "_Icon", out mapTexture, out mapIcon)) Definition.mapIcon = mapIcon;
            Aircraft aircraft = prefab.GetComponent<Aircraft>();
            ((Unit)aircraft).definition = Definition;
            ConfigureFlight(aircraft, donor);
            Bounds exterior = NightjarVisuals.Install(aircraft);
            NightjarCockpit.Install(aircraft);
            Definition.length = exterior.size.z;
            Definition.width = exterior.size.x;
            Definition.height = exterior.max.y - Mathf.Min(exterior.min.y, -Definition.spawnOffset.y);
            AlignWingPylons(aircraft);
            NightjarBays.Install(aircraft);
            NightjarBooster.Install(aircraft, Definition);
            prefab.AddComponent<NightjarOrbitalSortie>();
        }

        private static void AlignWingPylons(Aircraft aircraft)
        {
            // Move each stock pylon and its blanking plug to the underside of the swept wing.
            // The hardpoint is a child of the pylon and follows it, including mounted live stores.
            foreach (HardpointSet station in aircraft.weaponManager.hardpointSets)
            foreach (Hardpoint point in station.hardpoints)
            {
                Transform anchor = point.transform;
                if (anchor == null || !anchor.name.StartsWith("hardpoint_pylon_", StringComparison.Ordinal)) continue;
                bool outer = anchor.name.EndsWith("2", StringComparison.Ordinal);
                Transform root = aircraft.transform;
                float side = Mathf.Sign(root.InverseTransformPoint(anchor.position).x);
                Vector3 seat = outer ? new Vector3(side * 4.89f, .069f, -6.66f) : new Vector3(side * 3.76f, .045f, -5.44f);
                Vector3 offset = root.TransformPoint(seat - .30f * Vector3.up) - anchor.position;
                Transform pylon = anchor.parent;
                Transform plug = pylon.parent.Find(pylon.name + "_plug");
                pylon.position += offset;
                if (plug != null) plug.position += offset;
            }
        }

        private static void ConfigureFlight(Aircraft aircraft, AircraftDefinition donor)
        {
            AircraftParameters parameters = Definition.aircraftParameters;
            parameters.name = Key + "_Parameters";
            parameters.aircraftName = Definition.unitName;
            // Airfoil IDs are allocated by the native jobs system on the original airfoil instances.
            parameters.airfoils = donor.aircraftParameters.airfoils;
            parameters.maxSpeed = UnboostedTopSpeed;
            parameters.liveries = new List<AircraftParameters.Livery> { new AircraftParameters.Livery {
                name = "Midnight ceramic", assetReference = donor.aircraftParameters.liveries[0].assetReference } };
            Definition.aircraftInfo.maxSpeed = UnboostedTopSpeed * 3.6f;

            // Ifrit has two native Turbojets. Their altitude curves multiply available thrust while maxSpeed
            // rolls thrust off at high true airspeed. Both still use the stock fuel, spool and engine damage paths.
            Turbojet[] engines = aircraft.GetComponentsInChildren<Turbojet>(true);
            if (engines.Length != 2) throw new InvalidOperationException("The KR-67 donor no longer has a pair of turbojets.");
            foreach (Turbojet engine in engines)
            {
                engine.maxThrust *= 1.12f;
                engine.maxSpeed = UnboostedTopSpeed;
                engine.minDensity = 0.001f;
                engine.altitudeThrust = new AnimationCurve(new Keyframe(0, 1f), new Keyframe(9000, 1f),
                    new Keyframe(20000, 1.85f), new Keyframe(26000, 1.3f), new Keyframe(NightjarIntakes.CutoffHeight, 0f));
            }
            aircraft.gameObject.AddComponent<NightjarIntakes>().Engines = engines;
        }

        internal static void Reset()
        {
            NightjarBooster.Reset();
            if (Definition != null)
            {
                if (catalogue != null)
                {
                    catalogue.aircraft.Remove(Definition);
                    catalogue.aircraftAndVehiclesCache = null;
                    if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(Key, out UnitDefinition unit) && unit == Definition)
                        Encyclopedia.Lookup.Remove(Key);
                    int index = catalogue.IndexLookup.IndexOf(Definition);
                    if (index >= 0)
                    {
                        if (index == catalogue.IndexLookup.Count - 1) catalogue.IndexLookup.RemoveAt(index);
                        else catalogue.IndexLookup[index] = null;
                    }
                    ((INetworkDefinition)Definition).LookupIndex = null;
                }
                if (registeredManager != null && Definition.unitPrefab != null)
                    registeredManager.UnregisterPrefab(Definition.unitPrefab.GetComponent<NetworkIdentity>());
                if (Definition.unitPrefab != null)
                {
                    NightjarVisuals.Release(Definition.unitPrefab);
                    if (Definition.unitPrefab.TryGetComponent(out NightjarCockpit deck)) deck.Release();
                }
                Object.Destroy(Definition.aircraftParameters);
                Object.Destroy(Definition);
                Definition = null;
            }
            if (holder != null) Object.Destroy(holder);
            if (mapIcon != null) Object.Destroy(mapIcon);
            if (mapTexture != null) Object.Destroy(mapTexture);
            holder = null;
            mapIcon = null;
            mapTexture = null;
            registeredManager = null;
            catalogue = null;
        }
    }

    internal sealed class NightjarIntakes : MonoBehaviour
    {
        internal const float CutoffHeight = 34000f;
        [SerializeField] internal Turbojet[] Engines;
        private bool closed;

        private void OnEnable() => InvokeRepeating(nameof(CheckAltitude), 0f, .5f);
        private void OnDisable() => CancelInvoke();

        private void CheckAltitude()
        {
            // The game's density chart ends at 30 km. Shutting the intake in the upper envelope also
            // spools down the native afterburners, which calculate their thrust separately from the curve.
            bool shut = transform.position.GlobalY() >= CutoffHeight;
            if (shut == closed) return;
            closed = shut;
            foreach (Turbojet engine in Engines)
                if (engine != null) engine.minDensity = shut ? float.MaxValue : .001f;
        }
    }
}
