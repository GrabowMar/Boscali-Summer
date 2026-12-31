using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Fire;

/// <summary>
/// Lends out the tall smoke plumes over building and forest fires, copied from the destruction smoke of the game's Fuel
/// Depot and tinted, sized and bent by the wind.
/// </summary>
internal sealed class FuelDepotSmokePool
{
    internal enum SmokeProfile
    {
        Building,
        Forest,
        Ruin
    }

    internal sealed class Visual : ParticleVisual
    {
        public float[] BaseVelocityXMin;
        public float[] BaseVelocityXMax;
        public float[] BaseVelocityZMin;
        public float[] BaseVelocityZMax;
        public Transform[] SourceRoots;
        public int[] SourceIndices;
        public float[] SourceIntensity;
        public float[] SourceDelay;
        public ParticleSystem.MinMaxGradient[] BaseColors;
        public ParticleSystem.MinMaxGradient[][] ProfileColors;
        public ParticleSystem.MinMaxGradient[] ActiveColors;
        public int ActiveSourceCount;
        public SmokeProfile Profile;
        public float IntensityScale;
        public float DriftScale;
        public float StartLag;
        public float Buoyancy;
        public float Yaw;
        public float PulseSeed;
        public float ExternalIntensity = 1f;
        public float ForestClusterScale = 1f;
        public float CameraDistance;
        internal Vector2 footprintRadius = Vector2.one;

        internal bool constantsApplied;
        private float appliedSize, appliedSizeComp, appliedLifetime, appliedCluster, appliedBuoyancy;
        private Vector3 appliedWind;

        public void SetForestFootprint(Vector2 halfExtents)
        {
            if (Profile != SmokeProfile.Forest || SourceRoots == null) return;
            var radius = new Vector2(Mathf.Clamp(halfExtents.x * 0.85f, 2.5f, 36f),
                Mathf.Clamp(halfExtents.y * 0.85f, 2.5f, 36f));
            for (int i = 0; i < SourceRoots.Length; i++)
            {
                if (SourceRoots[i] == null) continue;
                Vector3 p = SourceRoots[i].localPosition;
                SourceRoots[i].localPosition = new Vector3(p.x * radius.x / footprintRadius.x,
                    p.y, p.z * radius.y / footprintRadius.y);
            }
            footprintRadius = radius;
        }

        public void SetForestClusterScale(float scale)
        {
            ForestClusterScale = Profile == SmokeProfile.Forest
                ? Mathf.Clamp(scale, 1f, 3f)
                : 1f;
        }

        public void SetPhase(float ageSeconds, float remainingFraction, Vector3 wind)
        {
            if (Systems == null || BaseRates == null) return;
            Transform rootTransform = Root != null ? (RootTransform != null ? RootTransform : Root.transform) : null;
            if (rootTransform != null && Deck != null)
                BehindDeck = Deck.Sync(Systems, Renderers, rootTransform.position, BehindDeck);
            float now = Time.timeSinceLevelLoad;
            float fade = Smooth01(remainingFraction / 0.055f);
            float flameSupport = Mathf.Lerp(0.58f, 1f, Smooth01(remainingFraction / 0.22f));
            float pulse = 0.78f + Mathf.PerlinNoise(PulseSeed,
                now * 0.085f) * 0.28f;
            float clusterT = Profile == SmokeProfile.Forest
                ? Mathf.Clamp01((ForestClusterScale - 1f) / 2f)
                : 0f;
            float distT = Mathf.InverseLerp(1500f, 6500f, CameraDistance);
            float smokeLod = Mathf.Lerp(1f, 0.42f, distT);
            float sizeComp = Mathf.Lerp(1f, 1.22f, distT);
            float baseIntensity = fade * flameSupport * IntensityScale * pulse * ExternalIntensity *
                Mathf.Lerp(1f, 1.30f, clusterT);

            bool refresh = !constantsApplied || appliedSize != SizeScale ||
                Mathf.Abs(sizeComp - appliedSizeComp) > 0.04f ||
                appliedLifetime != LifetimeScale || appliedCluster != clusterT || appliedBuoyancy != Buoyancy;

            bool windChanged = refresh || Mathf.Abs(wind.x - appliedWind.x) > 0.25f ||
                Mathf.Abs(wind.z - appliedWind.z) > 0.25f;

            Vector3 horizontalWind = new Vector3(wind.x, 0f, wind.z);
            float windStrength = Mathf.Min(horizontalWind.magnitude, 18f);
            if (Root != null && (windChanged || refresh))
            {
                Vector3 tiltedUp = (Vector3.up + horizontalWind * (0.018f * DriftScale)).normalized;
                Root.transform.rotation = Quaternion.FromToRotation(Vector3.up, tiltedUp) *
                    Quaternion.Euler(0f, Yaw, 0f);
                if (Profile == SmokeProfile.Forest)
                    Root.transform.localScale = new Vector3(
                        Mathf.Lerp(1.45f, 2.20f, clusterT),
                        Mathf.Lerp(1.40f, 2.15f, clusterT),
                        Mathf.Lerp(1.45f, 2.20f, clusterT));
            }

            bool distantPrimaryOnly = CameraDistance > 6500f;
            int effectiveSources = Profile == SmokeProfile.Forest && ForestClusterScale < 1.25f
                ? Mathf.Min(2, ActiveSourceCount)
                : ActiveSourceCount;
            for (int i = 0; i < Systems.Length && i < BaseRates.Length; i++)
            {
                ParticleSystem system = Systems[i];
                if (system == null) continue;
                int sourceIndex = SourceIndices[i];
                if (sourceIndex >= ActiveSourceCount ||
                    SourceRoots[sourceIndex] == null || !SourceRoots[sourceIndex].gameObject.activeSelf)
                    continue;
                ParticleSystem.EmissionModule emission = system.emission;

                bool silenced = BaseRates[i] <= 0f || sourceIndex >= effectiveSources || (distantPrimaryOnly && sourceIndex > 0);
                float rate = 0f;
                if (!silenced)
                {
                    float sourceGrowth = Smooth01(
                        (ageSeconds - StartLag - SourceDelay[sourceIndex]) /
                        Mathf.Max(GrowthSeconds, 1f));
                    float sourcePulse = 0.82f + Mathf.PerlinNoise(
                        PulseSeed + sourceIndex * 3.17f,
                        now * 0.11f) * 0.26f;
                    rate = BaseRates[i] * baseIntensity *
                        sourceGrowth * SourceIntensity[sourceIndex] * sourcePulse * smokeLod * FxBus.Profile.ParticleScale;
                }
                if (BaseRates[i] > 0f) emission.rateOverTimeMultiplier = rate;
                bool active = !silenced && rate > 0f;
                if (!active && !refresh && !windChanged)
                {
                    if (system.particleCount == 0 && system.isPlaying) system.Pause(false);
                    continue;
                }

                ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
                if (refresh)
                {
                    velocity.enabled = true;
                    velocity.space = ParticleSystemSimulationSpace.World;
                }
                float drift = DriftScale * Mathf.Lerp(0.16f, 0.34f, windStrength / 18f);
                ParticleSystem.MinMaxCurve vertical = windChanged ? velocity.y : default;
                if (windChanged && vertical.mode == ParticleSystemCurveMode.Constant)
                    velocity.y = new ParticleSystem.MinMaxCurve(vertical.constant, vertical.constant);

                if (windChanged && (vertical.mode == ParticleSystemCurveMode.Constant || vertical.mode == ParticleSystemCurveMode.TwoConstants))
                {
                    velocity.x = new ParticleSystem.MinMaxCurve(
                        BaseVelocityXMin[i] + wind.x * drift,
                        BaseVelocityXMax[i] + wind.x * drift);
                    velocity.z = new ParticleSystem.MinMaxCurve(
                        BaseVelocityZMin[i] + wind.z * drift,
                        BaseVelocityZMax[i] + wind.z * drift);
                }

                if (refresh)
                {
                    ParticleSystem.MainModule main = system.main;
                    main.startSizeMultiplier = SizeScale * sizeComp *
                        (Profile == SmokeProfile.Forest ? Mathf.Lerp(1f, 1.15f, clusterT) : 1f);
                    main.startLifetimeMultiplier = LifetimeScale;
                    if (ActiveColors != null && i < ActiveColors.Length)
                        main.startColor = ActiveColors[i];
                    ParticleSystem.ForceOverLifetimeModule force = system.forceOverLifetime;
                    force.enabled = true;
                    force.space = ParticleSystemSimulationSpace.World;
                    force.x = new ParticleSystem.MinMaxCurve(0f);
                    force.y = new ParticleSystem.MinMaxCurve(Buoyancy *
                        (Profile == SmokeProfile.Forest ? Mathf.Lerp(1f, 1.35f, clusterT) : 1f));
                    force.z = new ParticleSystem.MinMaxCurve(0f);
                }
                if (active)
                {
                    if (!Sleeping && !system.isPlaying) system.Play(false);
                }
                else if (system.particleCount == 0 && system.isPlaying)
                {
                    system.Pause(false);
                }
            }
            constantsApplied = true;
            if (windChanged) appliedWind = wind;
            appliedSize = SizeScale; appliedSizeComp = sizeComp; appliedLifetime = LifetimeScale;
            appliedCluster = clusterT; appliedBuoyancy = Buoyancy;
        }

        private static float Smooth01(float value) => Scalar.SmoothStep(0f, 1f, value);
    }

    private sealed class Template
    {
        public GameObject Prefab;
        public readonly HashSet<string> SmokePaths = new HashSet<string>(StringComparer.Ordinal);
    }

    private readonly int maximumVisuals;
    private readonly List<Visual> visuals;
    private readonly CloudDeckSorting deck = new CloudDeckSorting();
    private Template template;
    private float nextResolveAttempt;
    private bool warnedUnavailable;

    public FuelDepotSmokePool(int maximumVisuals)
    {
        this.maximumVisuals = maximumVisuals > 0 ? maximumVisuals : 24;
        visuals = new List<Visual>(System.Math.Min(16, this.maximumVisuals));
    }

    public Visual Acquire(
        GlobalPosition position, Vector2 halfExtents,
        SmokeProfile profile = SmokeProfile.Building)
    {
        if (!TryResolveTemplate()) return null;
        for (int i = 0; i < visuals.Count; i++)
        {
            if (Idle(visuals[i]))
            {
                Activate(visuals[i], position, halfExtents, profile);
                return visuals[i];
            }
        }

        if (visuals.Count >= maximumVisuals) return null;
        Visual visual = CreateVisual();
        if (visual == null) return null;
        visuals.Add(visual);
        Activate(visual, position, halfExtents, profile);
        return visual;
    }

    public void Release(Visual visual)
    {
        if (visual == null || !visual.Active) return;

        if (visual.Sleeping || visual.Root == null || !visual.Root.activeSelf) { visual.Retire(); return; }
        visual.Active = false;
        for (int i = 0; i < visual.Systems.Length; i++)
            if (visual.Systems[i] != null) visual.Systems[i].Stop(true, ParticleSystemStopBehavior.StopEmitting);
    }

    private static bool Idle(Visual visual)
    {
        if (visual.Active) return false;
        if (visual.Root == null || !visual.Root.activeSelf) return true;
        for (int i = 0; i < visual.Systems.Length; i++)
            if (visual.Systems[i] != null && visual.Systems[i].particleCount > 0) return false;
        visual.Retire();
        return true;
    }

    public void Warm()
    {
        for (int i = 0; i < visuals.Count; i++) if (Idle(visuals[i])) return;
        if (visuals.Count >= maximumVisuals || !TryResolveTemplate()) return;
        Visual visual = CreateVisual();
        if (visual != null) visuals.Add(visual);
    }

    public void Clear()
    {
        for (int i = 0; i < visuals.Count; i++)
            if (visuals[i].Root != null) UnityEngine.Object.Destroy(visuals[i].Root);
        visuals.Clear();
        deck.Clear();
        if (template == null || template.Prefab == null)
        {
            template = null;
            nextResolveAttempt = 0f;
            warnedUnavailable = false;
        }
    }

    private bool TryResolveTemplate()
    {
        if (template != null && template.Prefab != null) return true;
        if (Time.unscaledTime < nextResolveAttempt) return false;
        nextResolveAttempt = Time.unscaledTime + 2f;

        BuildingDefinition fuelDepot = FindFuelDepot();
        if (fuelDepot == null || fuelDepot.unitPrefab == null) return false;

        var candidates = new HashSet<GameObject>();
        UnitPart[] parts = fuelDepot.unitPrefab.GetComponentsInChildren<UnitPart>(true);
        for (int i = 0; i < parts.Length; i++)
        {
            List<DamageEffect> damageEffects = parts[i].damageEffects;
            if (damageEffects != null)
                foreach (DamageEffect effect in damageEffects)
                    if (effect != null && effect.prefab != null) candidates.Add(effect.prefab);

            GameObject[] disintegration = parts[i].disintegrationEffects;
            if (disintegration != null)
                for (int e = 0; e < disintegration.Length; e++)
                    if (disintegration[e] != null) candidates.Add(disintegration[e]);
        }

        Building building = fuelDepot.unitPrefab.GetComponentInChildren<Building>(true);
        GameObject wreckage = building == null ? null : building.wreckage;
        if (wreckage != null) candidates.Add(wreckage);

        int bestScore = int.MinValue;
        GameObject bestPrefab = null;
        ParticleSystem bestSystem = null;
        ParticleSystem[] bestSystems = null;
        foreach (GameObject candidate in candidates)
        {
            if (candidate == null) continue;
            ParticleSystem[] systems = candidate.GetComponentsInChildren<ParticleSystem>(true);
            for (int i = 0; i < systems.Length; i++)
            {
                int score = ScoreSystem(candidate.transform, systems[i]);
                if (score <= bestScore) continue;
                bestScore = score;
                bestPrefab = candidate;
                bestSystem = systems[i];
                bestSystems = systems;
            }
        }

        if (bestPrefab == null || bestSystem == null || bestSystems == null)
        {
            if (!warnedUnavailable)
            {
                warnedUnavailable = true;
                Plugin.Logger.LogWarning(
                    "Fuel Depot definition was found, but its destruction smoke prefab could not be resolved.");
            }
            return false;
        }

        var resolved = new Template { Prefab = bestPrefab };
        for (int i = 0; i < bestSystems.Length; i++)
        {
            string descriptor = DescribeLayer(bestPrefab.transform, bestSystems[i]);

            if (IsExplicitSmoke(descriptor) && !IsTransientExplosionLayer(descriptor))
                resolved.SmokePaths.Add(GetPath(bestPrefab.transform, bestSystems[i].transform));
        }
        if (resolved.SmokePaths.Count == 0)
            resolved.SmokePaths.Add(GetPath(bestPrefab.transform, bestSystem.transform));

        template = resolved;
        Plugin.Logger.LogInfo(
            "Fire and ruin smoke using vanilla Fuel Depot destruction prefab '" +
            bestPrefab.name + "' (" + string.Join(", ", resolved.SmokePaths) + ").");
        return true;
    }

    private static BuildingDefinition FindFuelDepot()
    {
        if (Encyclopedia.i == null || Encyclopedia.i.buildings == null) return null;
        BuildingDefinition fallback = null;
        for (int i = 0; i < Encyclopedia.i.buildings.Count; i++)
        {
            BuildingDefinition definition = Encyclopedia.i.buildings[i];
            if (definition == null) continue;
            string key = definition.jsonKey ?? string.Empty;
            string name = definition.unitName ?? string.Empty;
            if (key.Equals("FuelContainer2x1", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Fuel Depot", StringComparison.OrdinalIgnoreCase))
                return definition;
            if ((ContainsIgnoreCase(key, "fuel") || ContainsIgnoreCase(name, "fuel")) &&
                (ContainsIgnoreCase(key, "depot") || ContainsIgnoreCase(key, "container") || ContainsIgnoreCase(key, "silo") ||
                 ContainsIgnoreCase(name, "depot") || ContainsIgnoreCase(name, "container") || ContainsIgnoreCase(name, "silo")))
                fallback = definition;
        }
        return fallback;
    }

    private const int MaximumSmokeSources = 3;

    private readonly List<AudioSource> audioScratch = new List<AudioSource>(4);
    private readonly List<Light> lightScratch = new List<Light>(4);
    private readonly List<Collider> colliderScratch = new List<Collider>(8);
    private readonly List<Rigidbody> rigidbodyScratch = new List<Rigidbody>(4);
    private readonly List<Renderer> rendererScratch = new List<Renderer>(8);
    private readonly List<MonoBehaviour> behaviourScratch = new List<MonoBehaviour>(8);
    private readonly List<ParticleSystem> systemScratch = new List<ParticleSystem>(16);

    private Visual CreateVisual()
    {
        if (template == null || template.Prefab == null) return null;
        var root = new GameObject("BoscaliSummer.FuelDepotSmokeSources");
        root.transform.SetParent(Datum.origin, false);

        root.SetActive(false);

        var retained = new List<ParticleSystem>(template.SmokePaths.Count * MaximumSmokeSources);
        var retainedRenderers = new List<ParticleSystemRenderer>(retained.Capacity);
        var rates = new List<float>(retained.Capacity);
        var velocityXMin = new List<float>(retained.Capacity);
        var velocityXMax = new List<float>(retained.Capacity);
        var velocityZMin = new List<float>(retained.Capacity);
        var velocityZMax = new List<float>(retained.Capacity);
        var baseColors = new List<ParticleSystem.MinMaxGradient>(retained.Capacity);
        var sourceIndices = new List<int>(retained.Capacity);
        var sourceRoots = new Transform[MaximumSmokeSources];

        for (int source = 0; source < MaximumSmokeSources; source++)
        {
            GameObject clone = UnityEngine.Object.Instantiate(template.Prefab, root.transform, false);
            clone.name = "FuelDepotSmokeSource" + source;
            sourceRoots[source] = clone.transform;
            PrepareSmokeSource(clone, source, retained, retainedRenderers, rates,
                velocityXMin, velocityXMax, velocityZMin, velocityZMax, baseColors, sourceIndices);
            clone.SetActive(false);
        }

        if (retained.Count == 0)
        {
            UnityEngine.Object.Destroy(root);
            return null;
        }
        ParticleSystem.MinMaxGradient[] baseArr = baseColors.ToArray();
        var profileColors = new ParticleSystem.MinMaxGradient[3][];
        profileColors[(int)SmokeProfile.Building] = PrecomputeProfileColors(baseArr, SmokeProfile.Building);
        profileColors[(int)SmokeProfile.Forest] = PrecomputeProfileColors(baseArr, SmokeProfile.Forest);
        profileColors[(int)SmokeProfile.Ruin] = PrecomputeProfileColors(baseArr, SmokeProfile.Ruin);
        return new Visual
        {
            Root = root,
            RootTransform = root.transform,
            Systems = retained.ToArray(),
            Renderers = retainedRenderers.ToArray(),
            Deck = deck,
            BaseRates = rates.ToArray(),
            BaseVelocityXMin = velocityXMin.ToArray(),
            BaseVelocityXMax = velocityXMax.ToArray(),
            BaseVelocityZMin = velocityZMin.ToArray(),
            BaseVelocityZMax = velocityZMax.ToArray(),
            BaseColors = baseArr,
            ProfileColors = profileColors,
            ActiveColors = profileColors[(int)SmokeProfile.Building],
            SourceRoots = sourceRoots,
            SourceIndices = sourceIndices.ToArray(),
            SourceIntensity = new float[MaximumSmokeSources],
            SourceDelay = new float[MaximumSmokeSources]
        };
    }

    private static ParticleSystem.MinMaxGradient[] PrecomputeProfileColors(
        ParticleSystem.MinMaxGradient[] baseColors, SmokeProfile profile)
    {
        bool forest = profile == SmokeProfile.Forest;
        bool ruin = profile == SmokeProfile.Ruin;
        Color tint = forest
            ? new Color(0.75f, 0.71f, 0.64f)
            : ruin ? new Color(0.52f, 0.49f, 0.43f) : new Color(0.15f, 0.145f, 0.14f);
        float tintAmount = forest ? 0.60f : ruin ? 0.60f : 0.18f;
        var tinted = new ParticleSystem.MinMaxGradient[baseColors.Length];
        for (int i = 0; i < baseColors.Length; i++)
            tinted[i] = Tint(baseColors[i], tint, tintAmount);
        return tinted;
    }

    private void PrepareSmokeSource(
        GameObject root, int sourceIndex,
        List<ParticleSystem> retained, List<ParticleSystemRenderer> retainedRenderers, List<float> rates,
        List<float> velocityXMin, List<float> velocityXMax,
        List<float> velocityZMin, List<float> velocityZMax,
        List<ParticleSystem.MinMaxGradient> baseColors, List<int> sourceIndices)
    {
        audioScratch.Clear();
        root.GetComponentsInChildren(true, audioScratch);
        for (int i = 0; i < audioScratch.Count; i++)
        {
            AudioSource source = audioScratch[i];
            source.Stop();
            source.enabled = false;
            UnityEngine.Object.Destroy(source);
        }
        audioScratch.Clear();

        lightScratch.Clear();
        root.GetComponentsInChildren(true, lightScratch);
        for (int i = 0; i < lightScratch.Count; i++)
        {
            Light light = lightScratch[i];
            light.enabled = false;
            if (light.TryGetComponent(out UnityEngine.Rendering.Universal.UniversalAdditionalLightData urpData))
                UnityEngine.Object.DestroyImmediate(urpData);
            UnityEngine.Object.Destroy(light);
        }
        lightScratch.Clear();

        colliderScratch.Clear();
        root.GetComponentsInChildren(true, colliderScratch);
        for (int i = 0; i < colliderScratch.Count; i++)
        {
            Collider collider = colliderScratch[i];
            collider.enabled = false;
            UnityEngine.Object.Destroy(collider);
        }
        colliderScratch.Clear();

        rigidbodyScratch.Clear();
        root.GetComponentsInChildren(true, rigidbodyScratch);
        for (int i = 0; i < rigidbodyScratch.Count; i++)
        {
            Rigidbody body = rigidbodyScratch[i];
            body.detectCollisions = false;
            body.isKinematic = true;
            UnityEngine.Object.Destroy(body);
        }
        rigidbodyScratch.Clear();

        rendererScratch.Clear();
        root.GetComponentsInChildren(true, rendererScratch);
        for (int i = 0; i < rendererScratch.Count; i++)
        {
            Renderer r = rendererScratch[i];
            if (!(r is ParticleSystemRenderer))
            {
                r.enabled = false;
                UnityEngine.Object.Destroy(r);
            }
        }
        rendererScratch.Clear();

        behaviourScratch.Clear();
        root.GetComponentsInChildren(true, behaviourScratch);
        for (int i = 0; i < behaviourScratch.Count; i++)
            if (behaviourScratch[i] != null) UnityEngine.Object.Destroy(behaviourScratch[i]);
        behaviourScratch.Clear();

        systemScratch.Clear();
        root.GetComponentsInChildren(true, systemScratch);
        for (int i = 0; i < systemScratch.Count; i++)
        {
            ParticleSystem system = systemScratch[i];
            string path = GetPath(root.transform, system.transform);
            bool keep = template.SmokePaths.Contains(path);
            ParticleSystem.EmissionModule emission = system.emission;
            if (!keep)
            {
                emission.enabled = false;
                system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (system.TryGetComponent<ParticleSystemRenderer>(out var renderer))
                {
                    renderer.enabled = false;
                    UnityEngine.Object.Destroy(renderer);
                }
                UnityEngine.Object.Destroy(system);
                continue;
            }

            ParticleSystem.MainModule main = system.main;
            main.playOnAwake = false;
            main.loop = true;
            main.stopAction = ParticleSystemStopAction.None;
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.maxParticles = Mathf.Min(main.maxParticles, 72);
            ParticleSystemRenderer sysRenderer;
            if (system.TryGetComponent<ParticleSystemRenderer>(out sysRenderer))
            {
                sysRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                sysRenderer.receiveShadows = false;
            }
            emission.enabled = true;
            retained.Add(system);
            retainedRenderers.Add(sysRenderer);
            rates.Add(emission.rateOverTimeMultiplier);
            baseColors.Add(main.startColor);
            sourceIndices.Add(sourceIndex);
            ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
            velocityXMin.Add(velocity.x.constantMin);
            velocityXMax.Add(velocity.x.constantMax);
            velocityZMin.Add(velocity.z.constantMin);
            velocityZMax.Add(velocity.z.constantMax);
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        systemScratch.Clear();
    }

    private static void Activate(
        Visual visual, GlobalPosition position, Vector2 halfExtents, SmokeProfile profile)
    {
        visual.Active = true;
        visual.Sleeping = false;
        visual.Profile = profile;
        visual.ExternalIntensity = 1f;
        visual.ForestClusterScale = 1f;
        visual.CameraDistance = 0f;
        visual.constantsApplied = false;
        bool forest = profile == SmokeProfile.Forest;
        bool ruin = profile == SmokeProfile.Ruin;
        float a = Signature(position, 0.013f, 0.029f);
        float b = Signature(position, -0.037f, 0.021f);
        float c = Signature(position, 0.047f, 0.011f);
        visual.ActiveSourceCount = forest ? 3 : ruin ? 1 : (a > 0.46f ? 3 : 2);

        visual.IntensityScale = forest
            ? Mathf.Lerp(0.18f, 0.28f, a)
            : ruin ? Mathf.Lerp(0.07f, 0.11f, a) : Mathf.Lerp(0.16f, 0.24f, a);
        visual.DriftScale = forest
            ? Mathf.Lerp(1.70f, 2.30f, b)
            : ruin ? Mathf.Lerp(0.82f, 1.28f, b) : Mathf.Lerp(0.72f, 1.22f, b);
        visual.Buoyancy = forest
            ? Mathf.Lerp(0.9f, 2.2f, b)
            : ruin ? 0.15f : Mathf.Lerp(0.25f, 0.45f, b);
        visual.SizeScale = forest ? 1.12f : ruin ? 0.8f : 1f;
        visual.LifetimeScale = forest ? 1.25f : ruin ? 0.8f : 1.02f;
        visual.GrowthSeconds = forest
            ? Mathf.Lerp(7f, 13f, c)
            : ruin ? Mathf.Lerp(7f, 15f, c) : Mathf.Lerp(15f, 27f, c);
        visual.StartLag = Mathf.Lerp(0f, 3.5f, b);
        visual.Yaw = a * 360f;
        visual.PulseSeed = b * 17.3f + c * 31.7f;

        int profileIdx = (int)profile;
        if (visual.ProfileColors != null && profileIdx >= 0 && profileIdx < visual.ProfileColors.Length)
            visual.ActiveColors = visual.ProfileColors[profileIdx];

        visual.Root.SetActive(true);
        visual.SetPosition(position);
        visual.Root.transform.localScale = Vector3.one;

        float radiusX = Mathf.Clamp(halfExtents.x * (forest ? 0.85f : 0.52f),
            2.5f, forest ? 36f : 16f);
        float radiusZ = Mathf.Clamp(halfExtents.y * (forest ? 0.85f : 0.52f),
            2.5f, forest ? 36f : 16f);
        visual.footprintRadius = new Vector2(radiusX, radiusZ);
        float baseAngle = b * Mathf.PI * 2f;
        for (int source = 0; source < visual.SourceRoots.Length; source++)
        {
            Transform sourceRoot = visual.SourceRoots[source];
            bool active = source < visual.ActiveSourceCount;
            sourceRoot.gameObject.SetActive(active);
            if (!active) continue;

            float sourceSeed = Mathf.Repeat(a + source * 0.371f, 1f);
            float angle = baseAngle + source * Mathf.PI * 2f / visual.ActiveSourceCount;
            float radius = source == 0 ? (forest ? 0.38f : 0.34f) : Mathf.Lerp(forest ? 0.65f : 0.56f, forest ? 1.08f : 0.88f, sourceSeed);
            sourceRoot.SetLocalPositionAndRotation(new Vector3(
                Mathf.Cos(angle) * radiusX * radius,
                0f,
                Mathf.Sin(angle) * radiusZ * radius), Quaternion.Euler(0f, sourceSeed * 360f, 0f));
            float horizontalScale = forest
                ? Mathf.Lerp(1.45f, 1.95f, sourceSeed)
                : ruin ? Mathf.Lerp(0.34f, 0.50f, sourceSeed) : Mathf.Lerp(0.38f, 0.57f, sourceSeed);
            sourceRoot.localScale = new Vector3(
                horizontalScale,
                forest
                    ? Mathf.Lerp(1.35f, 1.85f, Mathf.Repeat(c + source * 0.217f, 1f))
                    : ruin
                        ? Mathf.Lerp(0.42f, 0.68f, Mathf.Repeat(c + source * 0.217f, 1f))
                        : Mathf.Lerp(0.58f, 0.86f, Mathf.Repeat(c + source * 0.217f, 1f)),
                horizontalScale);
            visual.SourceIntensity[source] = forest
                ? Mathf.Lerp(0.72f, 0.96f, sourceSeed)
                : Mathf.Lerp(0.78f, 1.12f, sourceSeed);
            visual.SourceDelay[source] = source == 0
                ? 0f
                : Mathf.Lerp(0.6f, 2.4f, Mathf.Repeat(b + source * 0.293f, 1f));
        }

        for (int i = 0; i < visual.Systems.Length; i++)
        {
            ParticleSystem system = visual.Systems[i];
            if (system == null || visual.SourceIndices[i] >= visual.ActiveSourceCount) continue;
            ParticleSystem.EmissionModule emission = system.emission;
            if (visual.BaseRates[i] > 0f) emission.rateOverTimeMultiplier = 0f;
            system.Play(true);
        }
    }

    private static ParticleSystem.MinMaxGradient Tint(
        ParticleSystem.MinMaxGradient source, Color tint, float amount)
    {
        switch (source.mode)
        {
            case ParticleSystemGradientMode.Color:
                return new ParticleSystem.MinMaxGradient(TintColor(source.color, tint, amount));
            case ParticleSystemGradientMode.TwoColors:
            case ParticleSystemGradientMode.RandomColor:
                return new ParticleSystem.MinMaxGradient(
                    TintColor(source.colorMin, tint, amount),
                    TintColor(source.colorMax, tint, amount));
            case ParticleSystemGradientMode.Gradient:
                return new ParticleSystem.MinMaxGradient(TintGradient(source.gradient, tint, amount));
            case ParticleSystemGradientMode.TwoGradients:
                return new ParticleSystem.MinMaxGradient(
                    TintGradient(source.gradientMin, tint, amount),
                    TintGradient(source.gradientMax, tint, amount));
            default:
                return source;
        }
    }

    private static Color TintColor(Color source, Color tint, float amount)
    {
        Color result = Color.Lerp(source, tint, amount);
        result.a = source.a;
        return result;
    }

    private static Gradient TintGradient(Gradient source, Color tint, float amount)
    {
        if (source == null) return null;
        GradientColorKey[] colors = source.colorKeys;
        GradientAlphaKey[] alphas = source.alphaKeys;
        for (int i = 0; i < colors.Length; i++)
            colors[i].color = TintColor(colors[i].color, tint, amount);
        var tinted = new Gradient();
        tinted.SetKeys(colors, alphas);
        return tinted;
    }

    private static float Signature(GlobalPosition position, float xScale, float zScale)
    {
        return Mathf.Repeat(Mathf.Sin(position.x * xScale + position.z * zScale) * 43758.5453f, 1f);
    }

    private static int ScoreSystem(Transform prefabRoot, ParticleSystem system)
    {
        string descriptor = Describe(prefabRoot, system);
        bool explicitSmoke = IsExplicitSmoke(descriptor);
        int score = explicitSmoke ? 1200 : 0;
        if (ContainsIgnoreCase(descriptor, "fuel")) score += 120;
        if (ContainsIgnoreCase(descriptor, "dark") || ContainsIgnoreCase(descriptor, "black") || ContainsIgnoreCase(descriptor, "soot")) score += 180;
        if (descriptor.Contains("fireball", StringComparison.OrdinalIgnoreCase) ||
            descriptor.Contains("flash", StringComparison.OrdinalIgnoreCase) ||
            descriptor.Contains("spark", StringComparison.OrdinalIgnoreCase) ||
            descriptor.Contains("debris", StringComparison.OrdinalIgnoreCase) ||
            descriptor.Contains("fragment", StringComparison.OrdinalIgnoreCase) ||
            descriptor.Contains("shrapnel", StringComparison.OrdinalIgnoreCase)) score -= 1400;
        if (descriptor.Contains("explosion", StringComparison.OrdinalIgnoreCase) && !explicitSmoke) score -= 1000;
        if ((descriptor.Contains("fire", StringComparison.OrdinalIgnoreCase) ||
             descriptor.Contains("flame", StringComparison.OrdinalIgnoreCase)) && !explicitSmoke) score -= 700;

        ParticleSystem.MainModule main = system.main;
        score += Mathf.RoundToInt(Mathf.Min(main.startLifetime.constantMax, 40f) * 8f);
        score += Mathf.RoundToInt(Mathf.Min(main.startSize.constantMax, 60f) * 3f);
        if (main.loop) score += 140;
        Color color = main.startColor.colorMax;
        if ((color.r + color.g + color.b) / 3f < 0.62f) score += 130;
        return score;
    }

    private static string Describe(Transform root, ParticleSystem system)
    {
        return root.name + "/" + DescribeLayer(root, system);
    }

    private static string DescribeLayer(Transform root, ParticleSystem system)
    {
        string material = string.Empty;
        ParticleSystemRenderer renderer = system.GetComponent<ParticleSystemRenderer>();
        if (renderer != null && renderer.sharedMaterial != null) material = renderer.sharedMaterial.name;
        return GetPath(root, system.transform) + "/" + material;
    }

    private static bool ContainsIgnoreCase(string value, string needle) =>
        !string.IsNullOrEmpty(value) && value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool IsExplicitSmoke(string descriptor)
    {
        return ContainsIgnoreCase(descriptor, "smoke") ||
            ContainsIgnoreCase(descriptor, "soot") ||
            ContainsIgnoreCase(descriptor, "plume");
    }

    private static bool IsTransientExplosionLayer(string descriptor)
    {
        return ContainsIgnoreCase(descriptor, "fireball") ||
            ContainsIgnoreCase(descriptor, "flash") ||
            ContainsIgnoreCase(descriptor, "spark") ||
            ContainsIgnoreCase(descriptor, "debris") ||
            ContainsIgnoreCase(descriptor, "fragment") ||
            ContainsIgnoreCase(descriptor, "shrapnel");
    }

    private static string GetPath(Transform root, Transform target)
    {
        if (target == root) return string.Empty;
        var names = new List<string>(8);
        Transform current = target;
        while (current != null && current != root)
        {
            names.Add(current.name);
            current = current.parent;
        }
        names.Reverse();
        return string.Join("/", names);
    }
}
