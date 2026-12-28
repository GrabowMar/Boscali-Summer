using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Spawns a named particle prefab from the packed particle bundle at a world position, keeps it in place when the map
/// origin shifts and destroys it once it has burnt out.
/// </summary>
internal static class ParticleFx
{
    private const string Resource = "BoscaliSummer.Fx.particles.bundle";
    private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static readonly List<ParticleSystem> particleScratch = new List<ParticleSystem>(8);
    private static bool attempted;

    public static GameObject Spawn(string id, Vector3 world, Quaternion rotation, float scale = 1f, Transform parent = null)
    {
        GameObject prefab = Prefab(id);
        if (prefab == null || Datum.origin == null) return null;
        GameObject go = UnityEngine.Object.Instantiate(prefab, parent != null ? parent : Datum.origin, false);
        go.transform.SetPositionAndRotation(world, rotation);
        go.transform.localScale = prefab.transform.localScale * scale;
        float life = 0f;
        particleScratch.Clear();
        go.GetComponentsInChildren(true, particleScratch);
        for (int i = 0; i < particleScratch.Count; i++)
        {
            ParticleSystem ps = particleScratch[i];
            if (ps == null) continue;
            ParticleSystem.MainModule main = ps.main;
            if (main.simulationSpace == ParticleSystemSimulationSpace.World)
            {
                main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                main.customSimulationSpace = Datum.origin;
            }
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            life = Mathf.Max(life, main.duration + main.startDelay.constantMax + main.startLifetime.constantMax);
        }
        particleScratch.Clear();
        if (life > 0f) UnityEngine.Object.Destroy(go, life + 0.5f);
        return go;
    }

    internal static void Release()
    {
        prefabs.Clear();
        particleScratch.Clear();
        attempted = false;
    }

    internal static GameObject Prefab(string id)
    {
        if (prefabs.TryGetValue(id, out GameObject found)) return found;
        if (attempted) return null;
        attempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 64 * 1024 * 1024);
            if (bundle == null) return null;
            foreach (GameObject go in bundle.LoadAllAssets<GameObject>())
            {
                AssetStore.UseGameShaders(go);
                prefabs[go.name] = go;
            }
            Debug.Log("[Fx] particles.bundle: " + prefabs.Count + " prefab(s)");
        }
        catch (Exception error) { Debug.LogError("[Fx] particles.bundle: " + error.Message); }
        prefabs.TryGetValue(id, out found);
        return found;
    }
}
