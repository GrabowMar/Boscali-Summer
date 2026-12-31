using System;
using System.Collections.Generic;
using UnityEngine;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Spawns a named particle prefab from the packed particle bundle at a world position, keeps it in place when the map
/// origin shifts, culls distant/off-screen bursts via <see cref="FxFrame"/>, scales particle counts by
/// <see cref="FxBus.Profile"/>, and recycles instances through a bounded per-prefab pool to eliminate Instantiate/Destroy GC hitches.
/// </summary>
internal static class ParticleFx
{
    private const string Resource = "BoscaliSummer.Fx.particles.bundle";
    private const int MaxPooledPerPrefab = 24;
    private const int MaxActiveTracked = 128;

    private sealed class PooledBurst
    {
        public string Id;
        public GameObject Root;
        public ParticleSystem[] Systems;
        public int[] BaseMaxParticles;
        public short[][] BaseBurstCounts;
        public Vector3 BaseLocalScale;
        public float BaseLifetime;
        public float ReleaseAt;
        public float AppliedParticleScale;
    }

    private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    private static readonly Dictionary<string, Stack<PooledBurst>> idlePools = new Dictionary<string, Stack<PooledBurst>>(StringComparer.Ordinal);
    private static readonly List<PooledBurst> activeBursts = new List<PooledBurst>(32);
    private static readonly List<ParticleSystem> particleScratch = new List<ParticleSystem>(8);
    private static bool attempted;
    private static int lastSweepFrame = -1;

    public static GameObject Spawn(string id, Vector3 world, Quaternion rotation, float scale = 1f, Transform parent = null)
    {
        if (GameManager.IsHeadless || Application.isBatchMode || Datum.origin == null) return null;

        ref readonly VisualProfile profile = ref FxBus.Profile;
        float cullM = profile.ImpactCullM > 0f ? profile.ImpactCullM : profile.VanillaParticleCullM;
        if (cullM > 0f && FxFrame.ShouldCull(world, cullM, checkBehind: true, behindMarginM: 320f))
            return null;

        SweepExpired();

        bool canPool = parent == null || ReferenceEquals(parent, Datum.origin);
        if (canPool)
        {
            PooledBurst pooled = Acquire(id);
            if (pooled == null || pooled.Root == null) return null;

            Transform t = pooled.Root.transform;
            if (t.parent != Datum.origin) t.SetParent(Datum.origin, false);
            t.SetPositionAndRotation(world, rotation);
            t.localScale = pooled.BaseLocalScale * scale;
            ApplyScale(pooled, profile.ParticleScale);

            pooled.Root.SetActive(true);
            for (int i = 0; i < pooled.Systems.Length; i++)
            {
                ParticleSystem ps = pooled.Systems[i];
                if (ps == null) continue;
                ps.Clear(false);
                ps.Play(false);
            }
            pooled.ReleaseAt = Time.unscaledTime + (pooled.BaseLifetime > 0f ? pooled.BaseLifetime + 0.5f : 5f);
            activeBursts.Add(pooled);
            return pooled.Root;
        }

        // Attached to a transient custom transform: instantiate directly (never pool under a parent that may be destroyed).
        GameObject prefab = Prefab(id);
        if (prefab == null) return null;
        GameObject go = UnityEngine.Object.Instantiate(prefab, parent, false);
        go.transform.SetPositionAndRotation(world, rotation);
        go.transform.localScale = prefab.transform.localScale * scale;
        float life = ConfigureParticles(go, profile.ParticleScale);
        if (life > 0f) UnityEngine.Object.Destroy(go, life + 0.5f);
        return go;
    }

    internal static void ResetForScene()
    {
        for (int i = 0; i < activeBursts.Count; i++)
        {
            PooledBurst b = activeBursts[i];
            if (b != null && b.Root != null) UnityEngine.Object.Destroy(b.Root);
        }
        activeBursts.Clear();
        foreach (Stack<PooledBurst> stack in idlePools.Values)
        {
            while (stack.Count > 0)
            {
                PooledBurst b = stack.Pop();
                if (b != null && b.Root != null) UnityEngine.Object.Destroy(b.Root);
            }
        }
        idlePools.Clear();
        lastSweepFrame = -1;
    }

    internal static void Release()
    {
        ResetForScene();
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

    private static PooledBurst Acquire(string id)
    {
        if (idlePools.TryGetValue(id, out Stack<PooledBurst> stack))
        {
            while (stack.Count > 0)
            {
                PooledBurst candidate = stack.Pop();
                if (candidate != null && candidate.Root != null)
                    return candidate;
            }
        }

        // If too many active bursts are alive at once, recycle the oldest instance of this id,
        // or evict the oldest active burst to enforce a strict ceiling of MaxActiveTracked.
        if (activeBursts.Count >= MaxActiveTracked)
        {
            for (int i = 0; i < activeBursts.Count; i++)
            {
                if (string.Equals(activeBursts[i].Id, id, StringComparison.Ordinal) && activeBursts[i].Root != null)
                {
                    PooledBurst reused = activeBursts[i];
                    activeBursts.RemoveAt(i);
                    return reused;
                }
            }
            while (activeBursts.Count >= MaxActiveTracked)
            {
                PooledBurst oldest = activeBursts[0];
                activeBursts.RemoveAt(0);
                ReturnOrDestroy(oldest);
            }
        }

        GameObject prefab = Prefab(id);
        if (prefab == null) return null;
        GameObject go = UnityEngine.Object.Instantiate(prefab, Datum.origin, false);
        go.SetActive(false);

        particleScratch.Clear();
        go.GetComponentsInChildren(true, particleScratch);
        int count = particleScratch.Count;
        var systems = new ParticleSystem[count];
        var baseMax = new int[count];
        var baseBursts = new short[count][];
        float life = 0f;

        for (int i = 0; i < count; i++)
        {
            ParticleSystem ps = particleScratch[i];
            systems[i] = ps;
            if (ps == null) continue;
            ParticleSystem.MainModule main = ps.main;
            if (main.simulationSpace == ParticleSystemSimulationSpace.World)
            {
                main.simulationSpace = ParticleSystemSimulationSpace.Custom;
                main.customSimulationSpace = Datum.origin;
            }
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            baseMax[i] = main.maxParticles;

            ParticleSystem.EmissionModule emission = ps.emission;
            int burstCount = emission.burstCount;
            if (burstCount > 0)
            {
                var counts = new short[burstCount];
                for (int b = 0; b < burstCount; b++)
                    counts[b] = emission.GetBurst(b).maxCount;
                baseBursts[i] = counts;
            }
            life = Mathf.Max(life, main.duration + main.startDelay.constantMax + main.startLifetime.constantMax);
        }
        particleScratch.Clear();

        return new PooledBurst
        {
            Id = id,
            Root = go,
            Systems = systems,
            BaseMaxParticles = baseMax,
            BaseBurstCounts = baseBursts,
            BaseLocalScale = prefab.transform.localScale,
            BaseLifetime = life,
            AppliedParticleScale = 1f,
        };
    }

    private static void ApplyScale(PooledBurst burst, float particleScale)
    {
        float clamped = Mathf.Clamp(particleScale, 0.35f, 1.25f);
        if (Mathf.Abs(clamped - burst.AppliedParticleScale) < 0.04f) return;
        burst.AppliedParticleScale = clamped;
        for (int i = 0; i < burst.Systems.Length; i++)
        {
            ParticleSystem ps = burst.Systems[i];
            if (ps == null) continue;
            ParticleSystem.MainModule main = ps.main;
            if (burst.BaseMaxParticles[i] > 0)
                main.maxParticles = Mathf.Max(2, FxBudget.ScaleCount(burst.BaseMaxParticles[i], clamped));
            short[] counts = burst.BaseBurstCounts[i];
            if (counts != null && counts.Length > 0)
            {
                ParticleSystem.EmissionModule emission = ps.emission;
                int limit = Mathf.Min(counts.Length, emission.burstCount);
                for (int b = 0; b < limit; b++)
                {
                    ParticleSystem.Burst entry = emission.GetBurst(b);
                    short scaled = (short)Mathf.Clamp(FxBudget.ScaleCount(counts[b], clamped), 1, short.MaxValue);
                    entry.count = scaled;
                    emission.SetBurst(b, entry);
                }
            }
        }
    }

    public static void SweepExpired()
    {
        int frame = Time.frameCount;
        if (frame == lastSweepFrame || activeBursts.Count == 0) return;
        lastSweepFrame = frame;
        float now = Time.unscaledTime;
        for (int i = activeBursts.Count - 1; i >= 0; i--)
        {
            PooledBurst burst = activeBursts[i];
            if (burst == null || burst.Root == null)
            {
                activeBursts.RemoveAt(i);
                continue;
            }
            if (now < burst.ReleaseAt) continue;
            activeBursts.RemoveAt(i);
            ReturnOrDestroy(burst);
        }
    }

    private static void ReturnOrDestroy(PooledBurst burst)
    {
        if (burst == null || burst.Root == null) return;
        for (int s = 0; s < burst.Systems.Length; s++)
        {
            if (burst.Systems[s] != null)
                burst.Systems[s].Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        burst.Root.SetActive(false);
        if (!idlePools.TryGetValue(burst.Id, out Stack<PooledBurst> stack))
        {
            stack = new Stack<PooledBurst>(8);
            idlePools[burst.Id] = stack;
        }
        if (stack.Count < MaxPooledPerPrefab) stack.Push(burst);
        else UnityEngine.Object.Destroy(burst.Root);
    }

    private static float ConfigureParticles(GameObject go, float particleScale)
    {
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
            if (main.maxParticles > 0 && particleScale < 0.99f)
                main.maxParticles = Mathf.Max(2, FxBudget.ScaleCount(main.maxParticles, particleScale));
            life = Mathf.Max(life, main.duration + main.startDelay.constantMax + main.startLifetime.constantMax);
        }
        particleScratch.Clear();
        return life;
    }
}
