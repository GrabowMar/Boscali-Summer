using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Assets;

namespace BoscaliSummer.Core.Fx
{
    internal static class ParticleFx
    {
        private const string Resource = "BoscaliSummer.Fx.particles.bundle";
        private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private static bool attempted;

        public static GameObject Spawn(string id, Vector3 world, Quaternion rotation, float scale = 1f, Transform parent = null)
        {
            GameObject prefab = Prefab(id);
            if (prefab == null || Datum.origin == null) return null;
            GameObject go = UnityEngine.Object.Instantiate(prefab, parent != null ? parent : Datum.origin, false);
            go.transform.SetPositionAndRotation(world, rotation);
            go.transform.localScale = prefab.transform.localScale * scale;
            float life = 0f;
            foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                if (main.simulationSpace == ParticleSystemSimulationSpace.World)
                {
                    main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                    main.customSimulationSpace = Datum.origin;
                }
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                life = Mathf.Max(life, main.duration + main.startDelay.constantMax + main.startLifetime.constantMax);
            }
            if (life > 0f) UnityEngine.Object.Destroy(go, life + 0.5f);
            return go;
        }

        internal static GameObject Prefab(string id)
        {
            if (prefabs.TryGetValue(id, out GameObject found)) return found;
            if (attempted) return null;
            attempted = true;
            try
            {
                AssetBundle bundle = ModAssets.Bundle(Resource, 64 * 1024 * 1024);
                if (bundle == null) return null;
                foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
                {
                    ModAssets.UseGameShaders(go);
                    prefabs[go.name] = go;
                }
                Debug.Log("[Fx] particles.bundle: " + prefabs.Count + " prefab(s)");
            }
            catch (Exception error) { Debug.LogError("[Fx] particles.bundle: " + error.Message); }
            prefabs.TryGetValue(id, out found);
            return found;
        }
    }
}
