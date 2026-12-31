using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.Effects.Fire;

internal sealed class CloudDeckSorting
{
    private readonly Dictionary<int, Material> copies = new Dictionary<int, Material>();
    private readonly Dictionary<int, Material> sources = new Dictionary<int, Material>();

    public bool Sync(ParticleSystem[] systems, ParticleSystemRenderer[] renderers, Vector3 plume, bool behindDeck, float? deckHeight = null)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
        if (systems == null || level == null || cameras == null) return behindDeck;

        bool behind = CloudDeckPolicy.IsBehindDeck(
            cameras.transform.position.y, plume.y, Datum.LocalSeaY + (deckHeight ?? level.cloudHeight));
        if (behind == behindDeck) return behind;

        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystemRenderer renderer = renderers != null && i < renderers.Length
                ? renderers[i]
                : (systems[i] != null ? systems[i].GetComponent<ParticleSystemRenderer>() : null);
            Material current = renderer != null ? renderer.sharedMaterial : null;
            if (current == null) continue;
            Material target = behind ? BehindDeck(current) : Vanilla(current);
            if (target != current) renderer.sharedMaterial = target;
        }
        return behind;
    }

    public void Clear()
    {
        foreach (Material copy in copies.Values)
            if (copy != null) Object.Destroy(copy);
        copies.Clear();
        sources.Clear();
    }

    private Material BehindDeck(Material material)
    {
        int id = material.GetInstanceID();
        if (sources.ContainsKey(id)) return material;
        Material copy;
        if (!copies.TryGetValue(id, out copy) || copy == null)
        {
            copy = new Material(material)
            {
                name = material.name + " (behind cloud deck)",
                renderQueue = CloudDeckPolicy.BehindDeckQueue
            };
            copies[id] = copy;
            sources[copy.GetInstanceID()] = material;
        }
        return copy;
    }

    private Material Vanilla(Material material)
    {
        Material source;
        return sources.TryGetValue(material.GetInstanceID(), out source) && source != null ? source : material;
    }
}

/// <summary>
/// Shared base of one pooled flame or smoke visual: holds its particle systems and pauses it when far away, moves it with
/// the map origin and retires it for reuse.
/// </summary>
internal abstract class ParticleVisual
{
    public GameObject Root;
    public Transform RootTransform;
    public ParticleSystem[] Systems;
    public ParticleSystemRenderer[] Renderers;
    public float[] BaseRates;
    public bool Active;
    public bool Sleeping;
    public float GrowthSeconds;
    public float SizeScale = 1f;
    public float LifetimeScale = 1f;
    public CloudDeckSorting Deck;
    public bool BehindDeck;

    public virtual void SetSleeping(bool sleep)
    {
        if (Sleeping == sleep) return;
        Sleeping = sleep;
        if (sleep)
        {
            if (Systems != null)
            {
                for (int i = 0; i < Systems.Length; i++)
                {
                    if (Systems[i] != null && Systems[i].isPlaying)
                        Systems[i].Pause(true);
                }
            }
            if (Root != null) Root.SetActive(false);
        }
        else
        {
            if (Root != null) Root.SetActive(true);
            if (Systems != null)
            {
                for (int i = 0; i < Systems.Length; i++)
                {
                    if (Systems[i] != null)
                        Systems[i].Play(true);
                }
            }
        }
    }

    public void SetPosition(GlobalPosition position)
    {
        if (Root != null)
        {
            Transform t = RootTransform != null ? RootTransform : Root.transform;
            t.position = position.ToLocalPosition();
        }
    }

    public void SetLocalPosition(Vector3 localPosition)
    {
        if (Root != null)
        {
            Transform t = RootTransform != null ? RootTransform : Root.transform;
            t.position = localPosition;
        }
    }

    public void Retire()
    {
        Sleeping = false;
        Active = false;
        if (Systems != null)
        {
            for (int i = 0; i < Systems.Length; i++)
                if (Systems[i] != null)
                    Systems[i].Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (Root != null) Root.SetActive(false);
    }
}

/// <summary>
/// Builds and reuses the flames, embers and flickering light of each fire site from the game's own fire material, including
/// the burning edge of a forest fire front.
/// </summary>
internal sealed class FireVisualPool
{
    internal sealed class Visual : ParticleVisual
    {
        public Vector3[] BaseShapes;
        public ParticleSystem.MinMaxCurve[] BaseSizes;
        public ParticleSystem.MinMaxCurve[] BaseLifetimes;
        public ParticleSystem.MainModule[] MainModules;
        public ParticleSystem.EmissionModule[] EmissionModules;
        public ParticleSystem.ShapeModule[] ShapeModules;
        public ParticleSystem.VelocityOverLifetimeModule[] VelocityModules;
        public ParticleSystem.NoiseModule[] NoiseModules;
        public bool[] LayerHasNoise;
        public Light Light;
        public float FlameIntensity;
        public bool Forest;
        public float FootprintScale;
        public float EmissionScale;
        public float LightScale;
        public float FlickerSeed;
        public float ClusterScale = 1f;

        public float LodScale = 1f;
        public float CameraDistance;
        public FireFrontCell Cell;
        public bool HasExposedEdges => Cell == null || frontFraction > 0f;
        public Mesh FrontMesh;
        private int frontMask = -1;
        private Vector3 groundNormal = Vector3.up;
        private readonly List<Vector3> frontVertices = new List<Vector3>(FireFrontCell.MaximumVertices * 4);
        private readonly List<int> frontTriangles = new List<int>(FireFrontCell.MaximumVertices * 6);
        private float frontFraction = 1f;
        private bool constantsApplied, appliedForest;
        private bool noiseActive = true;
        private float appliedSize, appliedLifetime;
        private Vector3 appliedWind;

        public void SetForestCell(FireFrontCell cell, Vector3 normal)
        {
            Cell = cell;
            groundNormal = normal;
            Root.transform.localScale = Vector3.one;
            Root.transform.rotation = Quaternion.identity;
            if (FrontMesh == null) FrontMesh = new Mesh { name = "Forest flame front" };
            frontMask = -1;
            SetFrontEdges(0);
        }

        public void SetFrontEdges(int connectedMask)
        {
            if (Cell == null || frontMask == connectedMask) return;
            frontMask = connectedMask;

            var vertices = frontVertices; vertices.Clear();
            var triangles = frontTriangles; triangles.Clear();
            frontFraction = Mathf.Clamp01((Cell.Count - CountEdges(connectedMask)) / (float)Cell.Count);
            for (int i = 0; i < Cell.Count; i++)
            {
                if ((connectedMask & (1 << i)) != 0) continue;
                FireFrontCell.Point a = Cell.Vertices[i], b = Cell.Vertices[(i + 1) % Cell.Count];
                int start = vertices.Count;
                vertices.Add(GroundVertex(a.X, a.Z));
                vertices.Add(GroundVertex(b.X, b.Z));
                vertices.Add(GroundVertex(a.X * 0.72f, a.Z * 0.72f));
                vertices.Add(GroundVertex(b.X * 0.72f, b.Z * 0.72f));
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                triangles.Add(start + 1); triangles.Add(start + 2); triangles.Add(start + 3);
            }

            for (int i = 0; Systems != null && i < Systems.Length; i++)
            {
                var shape = Systems[i].shape; shape.enabled = false;
                shape.shapeType = ParticleSystemShapeType.Box; shape.mesh = null;
            }
            FrontMesh.Clear(); FrontMesh.SetVertices(vertices); FrontMesh.SetTriangles(triangles, 0);
            if (vertices.Count > 0) FrontMesh.RecalculateNormals();
            for (int i = 0; Systems != null && i < Systems.Length; i++)
            {
                var shape = Systems[i].shape;
                shape.enabled = vertices.Count > 0;
                shape.shapeType = vertices.Count > 0 ? ParticleSystemShapeType.Mesh : ParticleSystemShapeType.Box;
                shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
                shape.mesh = vertices.Count > 0 ? FrontMesh : null; shape.scale = Vector3.one; shape.position = Vector3.zero;
            }
        }

        private Vector3 GroundVertex(float x, float z) => new Vector3(x,
            groundNormal.y > 0.25f ? 0.25f - (x * groundNormal.x + z * groundNormal.z) / groundNormal.y : 0.25f, z);

        public override void SetSleeping(bool sleep)
        {
            if (sleep && !Sleeping) SetLight(false);
            base.SetSleeping(sleep);
        }

        public void SetLight(bool enabled)
        {
            if (Light == null) return;
            bool want = enabled && FlameIntensity > 0.025f && CameraDistance <= 1200f && (!Forest || frontFraction > 0f);
            if (Light.enabled != want) Light.enabled = want;
            if (!want || Root == null) return;
            Vector3 pos = (RootTransform != null ? RootTransform : Root.transform).position;
            float seed = pos.x * 0.001f + pos.z * 0.002f;
            float flicker = 0.72f + Mathf.PerlinNoise(seed, Time.timeSinceLevelLoad * 2.7f) * 0.28f;
            Light.intensity = (0.25f + 2.35f * FlameIntensity) * flicker * LightScale;
            Light.range = Mathf.Lerp(14f, Forest ? 54f : 32f, FlameIntensity) * LightScale *
                (Forest ? Mathf.Lerp(1f, 1.34f, (ClusterScale - 1f) / 2f) : 1f);
        }

        public void SetClusterScale(float scale)
        {
            ClusterScale = Forest ? Mathf.Clamp(scale, 1f, 3f) : 1f;
        }

        public void Configure(bool forest, GlobalPosition position)
        {
            Forest = forest;
            constantsApplied = false;
            float a = Signature(position, 0.017f, 0.031f);
            float b = Signature(position, 0.043f, -0.019f);
            FootprintScale = forest ? Mathf.Lerp(1.06f, 1.34f, a) : Mathf.Lerp(0.32f, 0.53f, a);
            EmissionScale = forest ? Mathf.Lerp(1.02f, 1.24f, b) : Mathf.Lerp(0.42f, 0.67f, b);
            LightScale = forest ? Mathf.Lerp(0.82f, 1f, a) : Mathf.Lerp(0.55f, 0.78f, a);
            GrowthSeconds = forest ? Mathf.Lerp(5.5f, 9f, b) : Mathf.Lerp(12f, 21f, b);
            FlickerSeed = a * 13.7f + b * 29.1f;
            SizeScale = forest ? Mathf.Lerp(1.06f, 1.30f, a) : Mathf.Lerp(0.80f, 0.98f, a);
            LifetimeScale = forest ? Mathf.Lerp(1.08f, 1.32f, b) : Mathf.Lerp(0.90f, 1.04f, b);
            if (Root != null)
            {
                float scale = forest ? Mathf.Lerp(1.04f, 1.18f, b) : Mathf.Lerp(0.68f, 0.84f, b);
                Root.transform.localScale = Vector3.one * scale;
                if (forest && Cell != null)
                {
                    Root.transform.localScale = Vector3.one;
                    Root.transform.rotation = Quaternion.identity;
                }
            }
            for (int i = 0; Systems != null && i < Systems.Length; i++)
            {
                ParticleSystem.MainModule main = Systems[i].main;
                bool tongue = forest && i < 3;
                main.startSize3D = tongue;
                main.startSize = BaseSizes[i];
                main.startLifetime = BaseLifetimes[i];
                main.startRotation = tongue
                    ? new ParticleSystem.MinMaxCurve(-0.16f, 0.16f)
                    : new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                ParticleSystem.ShapeModule shape = Systems[i].shape;
                shape.position = forest && Cell == null ? 0.5f * BaseShapes[i].y * Vector3.up : Vector3.zero;
                if (!forest || Cell == null) { shape.enabled = true; shape.shapeType = ParticleSystemShapeType.Box; shape.mesh = null; }
            }
        }

        public void SetPhase(float ageSeconds, float remainingFraction, Vector3 wind)
        {
            if (Systems == null || BaseRates == null) return;
            if (Root != null && Deck != null)
                BehindDeck = Deck.Sync(Systems, Renderers, (RootTransform != null ? RootTransform : Root.transform).position, BehindDeck);
            if (Cell != null && Forest && frontFraction <= 0f)
            {
                FlameIntensity = 0f;
                for (int i = 0; i < Systems.Length; i++)
                {
                    ParticleSystem ps = Systems[i];
                    if (ps == null) continue;
                    EmissionModules[i].rateOverTimeMultiplier = 0f;
                    if (ps.particleCount == 0 && ps.isPlaying) ps.Pause(false);
                }
                return;
            }
            bool wantNoise = CameraDistance <= 600f;
            if (wantNoise != noiseActive && NoiseModules != null && LayerHasNoise != null)
            {
                noiseActive = wantNoise;
                for (int i = 0; i < NoiseModules.Length && i < LayerHasNoise.Length; i++)
                    if (LayerHasNoise[i]) NoiseModules[i].enabled = wantNoise;
            }
            float now = Time.timeSinceLevelLoad;
            float growth = Smooth01(ageSeconds / Mathf.Max(GrowthSeconds, 1f));
            float flameEnd = Smooth01(remainingFraction / 0.22f);
            float flare = 0.76f + Mathf.PerlinNoise(FlickerSeed, now * 0.38f) * 0.34f;
            FlameIntensity = (0.018f + growth * 0.982f) * flameEnd * EmissionScale * flare;
            if (Forest && Cell == null)
                FlameIntensity *= Mathf.Lerp(1f, 1.30f, (ClusterScale - 1f) / 2f);

            if (Forest) FlameIntensity *= 1f + 0.55f * Mathf.Clamp01(1f - Mathf.Abs(remainingFraction - 0.3f) / 0.1f);

            float smoulder = Forest ? 0.24f * growth * EmissionScale * Smooth01(remainingFraction / 0.06f) : 0f;
            float spread = Mathf.Lerp(FootprintScale * 0.24f, FootprintScale, growth) *
                (Forest ? ClusterScale : 1f);

            bool refresh = !constantsApplied || appliedForest != Forest ||
                appliedSize != SizeScale || appliedLifetime != LifetimeScale;

            bool windChanged = refresh || Mathf.Abs(wind.x - appliedWind.x) > 0.25f ||
                Mathf.Abs(wind.z - appliedWind.z) > 0.25f;
            bool cellShape = Cell != null && Forest;
            float emberDistFade = 1f - Smooth01((CameraDistance - 450f) / 450f);
            float coreDistFade = 1f - Smooth01((CameraDistance - 1600f) / 1400f);
            for (int i = 0; i < Systems.Length && i < BaseRates.Length; i++)
            {
                ParticleSystem system = Systems[i];
                if (system == null) continue;
                bool ember = i == 3;
                float layerDistFade = ember ? emberDistFade : (i == 0 ? coreDistFade : 1f);
                if (layerDistFade <= 0f && !refresh && !windChanged)
                {
                    EmissionModules[i].rateOverTimeMultiplier = 0f;
                    if (system.particleCount == 0 && system.isPlaying) system.Pause(false);
                    continue;
                }
                if (refresh)
                {
                    ref ParticleSystem.MainModule main = ref MainModules[i];
                    if (Forest)
                    {
                        main.startLifetime = new ParticleSystem.MinMaxCurve(
                            BaseLifetimes[i].constantMin * LifetimeScale,
                            BaseLifetimes[i].constantMax * LifetimeScale);
                        float width = SizeScale * (ember ? 0.32f : 0.72f);
                        var size = new ParticleSystem.MinMaxCurve(
                            BaseSizes[i].constantMin * width, BaseSizes[i].constantMax * width);
                        if (ember) main.startSize = size;
                        else
                        {
                            main.startSizeX = size;
                            main.startSizeZ = size;
                            float height = i == 2 ? 2.1f : i == 0 ? 1.55f : 1.25f;
                            main.startSizeY = new ParticleSystem.MinMaxCurve(
                                size.constantMin * height, size.constantMax * height);
                        }
                    }
                    else
                    {
                        main.startLifetimeMultiplier = LifetimeScale;
                        main.startSizeMultiplier = SizeScale;
                    }
                }
                float layerPulse = layerDistFade > 0f && Forest ? 0.65f + Mathf.PerlinNoise(
                    FlickerSeed + i * 7.31f, now * (ember ? 0.45f : 1.1f)) * 0.7f : 1f;
                float rate = ember && !FxBus.Profile.FireEmbersEnabled ? 0f : BaseRates[i] * (ember ? Mathf.Max(FlameIntensity, smoulder) : FlameIntensity) *
                    layerPulse * (Cell == null ? 1f : frontFraction) * LodScale * layerDistFade * FxBus.Profile.ParticleScale;
                EmissionModules[i].rateOverTimeMultiplier = rate;
                if (rate <= 0f)
                {
                    if (system.particleCount == 0 && system.isPlaying) system.Pause(false);
                }
                else if (!Sleeping && !system.isPlaying)
                {
                    system.Play(false);
                }
                if (!cellShape && (rate > 0f || refresh))
                {
                    ShapeModules[i].scale = new Vector3(
                        BaseShapes[i].x * spread,
                        BaseShapes[i].y,
                        BaseShapes[i].z * spread);
                }
                if (!windChanged) continue;
                float drift = Forest && ember ? 0.55f : 0.16f;
                float driftX = (Forest ? Mathf.Clamp(wind.x, -18f, 18f) : wind.x) * drift;
                float driftZ = (Forest ? Mathf.Clamp(wind.z, -18f, 18f) : wind.z) * drift;

                VelocityModules[i].x = new ParticleSystem.MinMaxCurve(driftX, driftX);
                VelocityModules[i].z = new ParticleSystem.MinMaxCurve(driftZ, driftZ);
            }
            constantsApplied = true;
            if (windChanged) appliedWind = wind;
            appliedForest = Forest; appliedSize = SizeScale; appliedLifetime = LifetimeScale;
        }

        private static float Smooth01(float value) => Scalar.SmoothStep(0f, 1f, value);

        private static int CountEdges(int value)
        {
            int count = 0;
            while (value > 0) { count += value & 1; value >>= 1; }
            return count;
        }

        private static float Signature(GlobalPosition position, float xScale, float zScale)
        {
            return Mathf.Repeat(Mathf.Sin(position.x * xScale + position.z * zScale) * 43758.5453f, 1f);
        }
    }

    private const int MaximumVisuals = 32;

    private readonly List<Visual> visuals = new List<Visual>(24);
    private readonly CloudDeckSorting deck = new CloudDeckSorting();
    private Material flameMaterial;
    private ParticleSystem flameTemplate;
    private bool templatesSearched;

    public bool Warm(int idleWanted)
    {
        int idle = 0;
        for (int i = 0; i < visuals.Count; i++) if (!visuals[i].Active) idle++;
        if (idle >= idleWanted || visuals.Count >= MaximumVisuals) return false;
        Visual visual = Create();
        if (visual.Root != null) visual.Root.SetActive(false);
        visuals.Add(visual);
        return true;
    }

    public Visual Acquire(GlobalPosition position, bool forest)
    {
        for (int i = 0; i < visuals.Count; i++)
        {
            if (!visuals[i].Active)
            {
                Activate(visuals[i], position, forest);
                return visuals[i];
            }
        }
        if (visuals.Count >= MaximumVisuals) return null;
        Visual visual = Create();
        visuals.Add(visual);
        Activate(visual, position, forest);
        return visual;
    }

    public void Release(Visual visual)
    {
        if (visual == null || !visual.Active) return;
        visual.FlameIntensity = 0f;
        visual.SetLight(false);
        visual.Retire();
    }

    public void Clear()
    {
        for (int i = 0; i < visuals.Count; i++)
        {
            if (visuals[i].FrontMesh != null) Object.Destroy(visuals[i].FrontMesh);
            if (visuals[i].Root != null) Object.Destroy(visuals[i].Root);
        }
        visuals.Clear();
        deck.Clear();
        // The templates are prefab assets that outlive a mission: walk the encyclopedia again only if they are gone.
        if (flameMaterial == null || flameTemplate == null)
        {
            templatesSearched = false;
            flameTemplate = null;
        }
    }

    private Visual Create()
    {
        FindMaterials();
        var root = new GameObject("BoscaliSummer.FireSite");
        root.transform.SetParent(Datum.origin, false);
        var systems = new List<ParticleSystem>(3);
        var rates = new List<float>(3);
        var shapes = new List<Vector3>(3);

        if (flameMaterial != null)
        {
            AddFlameLayer(root.transform, "FlameCore", flameMaterial,
                new Vector3(16f, 0.9f, 13f), 10f, 0.4f, 1f, 0.4f, 1.5f, 1.9f, 4.2f, 140, false,
                systems, rates, shapes);
            AddFlameLayer(root.transform, "SurfaceFlame", flameMaterial,
                new Vector3(30f, 1.2f, 23f), 11f, 0.65f, 1.45f, 0.5f, 2.2f, 2.8f, 6.0f, 140, true,
                systems, rates, shapes);
            AddFlameLayer(root.transform, "FlameTongues", flameMaterial,
                new Vector3(22f, 1f, 17f), 4.5f, 1.1f, 2.35f, 1.4f, 3.8f, 3.4f, 7.6f, 90, true,
                systems, rates, shapes);
            AddEmberLayer(root.transform, "Embers", flameMaterial,
                new Vector3(26f, 0.8f, 20f), 6f, 2.4f, 4.6f, 5.5f, 11f, 0.28f, 0.85f,
                systems, rates, shapes);
        }

        var lightObject = new GameObject("FireLight");
        lightObject.transform.SetParent(root.transform, false);
        lightObject.transform.localPosition = Vector3.up * 5f;
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(1f, 0.42f, 0.08f);
        light.range = 58f;
        light.intensity = 0f;
        light.shadows = LightShadows.None;
        light.enabled = false;

        var sizes = new ParticleSystem.MinMaxCurve[systems.Count];
        var lifetimes = new ParticleSystem.MinMaxCurve[systems.Count];
        var mainModules = new ParticleSystem.MainModule[systems.Count];
        var emissionModules = new ParticleSystem.EmissionModule[systems.Count];
        var shapeModules = new ParticleSystem.ShapeModule[systems.Count];
        var velocityModules = new ParticleSystem.VelocityOverLifetimeModule[systems.Count];
        var noiseModules = new ParticleSystem.NoiseModule[systems.Count];
        var layerHasNoise = new bool[systems.Count];
        var renderers = new ParticleSystemRenderer[systems.Count];
        for (int i = 0; i < systems.Count; i++)
        {
            ParticleSystem ps = systems[i];
            mainModules[i] = ps.main;
            emissionModules[i] = ps.emission;
            shapeModules[i] = ps.shape;
            velocityModules[i] = ps.velocityOverLifetime;
            noiseModules[i] = ps.noise;
            layerHasNoise[i] = noiseModules[i].enabled;
            sizes[i] = mainModules[i].startSize;
            lifetimes[i] = mainModules[i].startLifetime;
            renderers[i] = ps.GetComponent<ParticleSystemRenderer>();
        }

        return new Visual
        {
            Root = root,
            RootTransform = root.transform,
            Systems = systems.ToArray(),
            Renderers = renderers,
            Deck = deck,
            BaseRates = rates.ToArray(),
            BaseShapes = shapes.ToArray(),
            BaseSizes = sizes,
            BaseLifetimes = lifetimes,
            MainModules = mainModules,
            EmissionModules = emissionModules,
            ShapeModules = shapeModules,
            VelocityModules = velocityModules,
            NoiseModules = noiseModules,
            LayerHasNoise = layerHasNoise,
            Light = light
        };
    }

    private static readonly string[] ExplosiveKeywords = { "explosion", "spark", "shrapnel", "debris", "impact", "muzzle" };

    private void FindMaterials()
    {
        if (templatesSearched) return;
        Encyclopedia encyclopedia = GameAccess.EncyclopediaOrNull;
        if (encyclopedia == null) return;
        templatesSearched = true;
        int flameScore = int.MinValue;
        var seen = new HashSet<GameObject>();
        var particles = new List<DamageParticles>(4);
        var systems = new List<ParticleSystem>(8);
        var parts = new List<UnitPart>(16);

        void ScanPrefab(GameObject prefab)
        {
            if (flameScore >= 85 || prefab == null || !seen.Add(prefab)) return;
            particles.Clear();
            prefab.GetComponentsInChildren(true, particles);
            for (int e = 0; e < particles.Count && flameScore < 85; e++)
            {
                DamageParticles effect = particles[e];
                if (effect == null) continue;
                string effectName = effect.name;
                bool effectFire = ContainsIgnoreCase(effectName, "fire") || ContainsIgnoreCase(effectName, "flame");
                systems.Clear();
                effect.GetComponentsInChildren(true, systems);
                for (int i = 0; i < systems.Count && flameScore < 85; i++)
                {
                    string sysName = systems[i].name;
                    if (!effectFire && !ContainsIgnoreCase(sysName, "fire") && !ContainsIgnoreCase(sysName, "flame"))
                        continue;
                    ParticleSystemRenderer renderer = systems[i].GetComponent<ParticleSystemRenderer>();
                    if (renderer == null || renderer.sharedMaterial == null) continue;
                    int score = ScoreMaterial(effectName, sysName);
                    if (score > flameScore) { flameScore = score; flameMaterial = renderer.sharedMaterial; flameTemplate = systems[i]; }
                }
            }
        }

        void ScanUnit(UnitDefinition def)
        {
            if (flameScore >= 85 || def == null || def.unitPrefab == null) return;
            ScanPrefab(def.unitPrefab);
            if (flameScore >= 85) return;
            Building building = def.unitPrefab.GetComponentInChildren<Building>(true);
            if (building != null) ScanPrefab(building.wreckage);
            if (flameScore >= 85) return;
            parts.Clear();
            def.unitPrefab.GetComponentsInChildren(true, parts);
            for (int i = 0; i < parts.Count && flameScore < 85; i++)
            {
                UnitPart part = parts[i];
                if (part == null) continue;
                if (part.damageEffects != null)
                    for (int d = 0; d < part.damageEffects.Count && flameScore < 85; d++)
                        if (part.damageEffects[d] != null) ScanPrefab(part.damageEffects[d].prefab);
                if (part.disintegrationEffects != null)
                    for (int d = 0; d < part.disintegrationEffects.Length && flameScore < 85; d++)
                        ScanPrefab(part.disintegrationEffects[d]);
            }
        }

        if (encyclopedia.buildings != null)
            for (int i = 0; i < encyclopedia.buildings.Count && flameScore < 85; i++) ScanUnit(encyclopedia.buildings[i]);
        if (encyclopedia.vehicles != null)
            for (int i = 0; i < encyclopedia.vehicles.Count && flameScore < 85; i++) ScanUnit(encyclopedia.vehicles[i]);
        if (encyclopedia.aircraft != null)
            for (int i = 0; i < encyclopedia.aircraft.Count && flameScore < 85; i++) ScanUnit(encyclopedia.aircraft[i]);
        if (encyclopedia.ships != null)
            for (int i = 0; i < encyclopedia.ships.Count && flameScore < 85; i++) ScanUnit(encyclopedia.ships[i]);

        Plugin.Logger.LogInfo($"Fire flame material ready: {flameMaterial != null} " +
            $"(flipbook {DescribeFlipbook(flameTemplate)}).");
    }

    private static bool ContainsIgnoreCase(string value, string needle) =>
        !string.IsNullOrEmpty(value) && value.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0;

    private static int ScoreMaterial(string effectName, string sysName)
    {
        int score = ContainsIgnoreCase(effectName, "flame") || ContainsIgnoreCase(sysName, "flame") ? 60 : 40;
        if (ContainsIgnoreCase(effectName, "damage") || ContainsIgnoreCase(sysName, "damage") ||
            ContainsIgnoreCase(effectName, "burn") || ContainsIgnoreCase(sysName, "burn")) score += 25;
        if (ContainsIgnoreCase(effectName, "engine") || ContainsIgnoreCase(sysName, "engine")) score += 8;
        for (int i = 0; i < ExplosiveKeywords.Length; i++)
            if (ContainsIgnoreCase(effectName, ExplosiveKeywords[i]) || ContainsIgnoreCase(sysName, ExplosiveKeywords[i]))
                score -= 80;
        return score;
    }

    private void AddFlameLayer(
        Transform parent, string name, Material material, Vector3 shapeScale, float rate,
        float lifeMin, float lifeMax, float speedMin, float speedMax, float sizeMin, float sizeMax,
        int maxParticles, bool enableNoise,
        List<ParticleSystem> systems, List<float> rates, List<Vector3> shapes)
    {
        ParticleSystem system = CreateSystem(parent, name, material, shapeScale, rate,
            lifeMin, lifeMax, speedMin, speedMax, sizeMin, sizeMax, maxParticles);
        ParticleSystem.MainModule main = system.main;
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.30f, 0.02f, 0.68f),
            new Color(1f, 0.66f, 0.10f, 0.92f));
        main.gravityModifier = -0.05f;

        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = enableNoise;

        if (enableNoise)
        {
            noise.quality = ParticleSystemNoiseQuality.Low;
            noise.strength = 1.8f;
            noise.frequency = 0.32f;
            noise.scrollSpeed = 0.42f;
            noise.damping = true;
        }

        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = FlameGradient();

        ParticleSystem.SizeOverLifetimeModule sizeOverLife = system.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, FlameSizeCurve());
        Register(system, shapeScale, rate, systems, rates, shapes);
    }

    private void AddEmberLayer(
        Transform parent, string name, Material material, Vector3 shapeScale, float rate,
        float lifeMin, float lifeMax, float speedMin, float speedMax, float sizeMin, float sizeMax,
        List<ParticleSystem> systems, List<float> rates, List<Vector3> shapes)
    {
        ParticleSystem system = CreateSystem(parent, name, material, shapeScale, rate,
            lifeMin, lifeMax, speedMin, speedMax, sizeMin, sizeMax, 80);
        ParticleSystem.MainModule main = system.main;
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(1f, 0.80f, 0.34f, 1f),
            new Color(1f, 0.34f, 0.05f, 0.96f));

        main.gravityModifier = 0.02f;

        ParticleSystem.NoiseModule noise = system.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = 2.6f;
        noise.frequency = 0.46f;
        noise.scrollSpeed = 0.85f;
        noise.damping = true;

        ParticleSystem.ColorOverLifetimeModule color = system.colorOverLifetime;
        color.enabled = true;
        color.color = EmberGradient();

        ParticleSystem.SizeOverLifetimeModule sizeOverLife = system.sizeOverLifetime;
        sizeOverLife.enabled = true;
        sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, EmberSizeCurve());
        if (system.TryGetComponent(out ParticleSystemRenderer emberRenderer))
        {
            // Render embers as crisp rising glowing spark streaks instead of square billboards.
            emberRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            emberRenderer.velocityScale = 0.042f;
            emberRenderer.lengthScale = 1.45f;
        }
        Register(system, shapeScale, rate, systems, rates, shapes);
    }

    private ParticleSystem CreateSystem(
        Transform parent, string name, Material material, Vector3 shapeScale, float rate,
        float lifeMin, float lifeMax, float speedMin, float speedMax, float sizeMin, float sizeMax,
        int maxParticles)
    {
        var gameObject = new GameObject(name);
        gameObject.transform.SetParent(parent, false);
        ParticleSystem system = gameObject.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 4f;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);

        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.maxParticles = maxParticles;
        main.stopAction = ParticleSystemStopAction.None;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = true;
        emission.rateOverTime = rate;

        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = shapeScale;

        ParticleSystem.VelocityOverLifetimeModule velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.y = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystemRenderer renderer = gameObject.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.sortMode = ParticleSystemSortMode.None;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortingFudge = -1f;
        ApplyTextureSheet(system);
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        return system;
    }

    private void ApplyTextureSheet(ParticleSystem system)
    {
        if (flameTemplate == null) return;
        ParticleSystem.TextureSheetAnimationModule source = flameTemplate.textureSheetAnimation;
        ParticleSystem.TextureSheetAnimationModule target = system.textureSheetAnimation;

        target.enabled = source.enabled;
        if (!source.enabled) return;
        target.mode = source.mode;
        target.numTilesX = source.numTilesX;
        target.numTilesY = source.numTilesY;
        target.animation = source.animation;
        target.rowMode = source.rowMode;
        target.frameOverTime = source.frameOverTime;
        target.frameOverTimeMultiplier = source.frameOverTimeMultiplier;
        target.startFrame = source.startFrame;
        target.startFrameMultiplier = source.startFrameMultiplier;
        target.cycleCount = source.cycleCount;
        target.rowIndex = source.rowIndex;

        ParticleSystemRenderer sourceRenderer = flameTemplate.GetComponent<ParticleSystemRenderer>();
        ParticleSystemRenderer targetRenderer = system.GetComponent<ParticleSystemRenderer>();
        if (sourceRenderer != null && targetRenderer != null) targetRenderer.flip = sourceRenderer.flip;
        target.uvChannelMask = source.uvChannelMask;
        target.speedRange = source.speedRange;
        if (source.mode != ParticleSystemAnimationMode.Sprites) return;
        for (int i = target.spriteCount - 1; i >= 0; i--) target.RemoveSprite(i);
        for (int i = 0; i < source.spriteCount; i++) target.AddSprite(source.GetSprite(i));
    }

    private static string DescribeFlipbook(ParticleSystem template)
    {
        if (template == null) return "no template";
        ParticleSystem.TextureSheetAnimationModule sheet = template.textureSheetAnimation;
        if (!sheet.enabled) return "disabled";
        return sheet.numTilesX + "x" + sheet.numTilesY + " " + sheet.mode;
    }

    private static AnimationCurve FlameSizeCurve()
    {
        var curve = new AnimationCurve();
        curve.AddKey(new Keyframe(0f, 0.35f));
        curve.AddKey(new Keyframe(0.32f, 1f));
        curve.AddKey(new Keyframe(1f, 0.18f));
        return curve;
    }

    private static AnimationCurve EmberSizeCurve()
    {
        var curve = new AnimationCurve();
        curve.AddKey(new Keyframe(0f, 0.9f));
        curve.AddKey(new Keyframe(0.55f, 0.55f));
        curve.AddKey(new Keyframe(1f, 0.12f));
        return curve;
    }

    private static ParticleSystem.MinMaxGradient FlameGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.94f, 0.58f), 0f),
                new GradientColorKey(new Color(1f, 0.48f, 0.06f), 0.28f),
                new GradientColorKey(new Color(0.72f, 0.11f, 0.015f), 0.68f),
                new GradientColorKey(new Color(0.12f, 0.03f, 0.01f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.9f, 0.07f),
                new GradientAlphaKey(0.72f, 0.45f),
                new GradientAlphaKey(0f, 1f)
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }

    private static ParticleSystem.MinMaxGradient EmberGradient()
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.88f, 0.42f), 0f),
                new GradientColorKey(new Color(1f, 0.42f, 0.05f), 0.55f),
                new GradientColorKey(new Color(0.32f, 0.07f, 0.01f), 1f)
            },
            new[]
            {
                new GradientAlphaKey(0f, 0f),
                new GradientAlphaKey(0.95f, 0.10f),
                new GradientAlphaKey(0.55f, 0.62f),
                new GradientAlphaKey(0f, 1f)
            });
        return new ParticleSystem.MinMaxGradient(gradient);
    }

    private static void Register(
        ParticleSystem system, Vector3 shape, float rate,
        List<ParticleSystem> systems, List<float> rates, List<Vector3> shapes)
    {
        systems.Add(system);
        rates.Add(rate);
        shapes.Add(shape);
    }

    private static void Activate(Visual visual, GlobalPosition position, bool forest)
    {
        visual.Active = true;
        visual.Sleeping = false;
        visual.ClusterScale = 1f;
        visual.LodScale = 1f;
        visual.CameraDistance = 0f;
        visual.FlameIntensity = 0f;
        visual.Cell = null;
        visual.Configure(forest, position);
        visual.Root.SetActive(true);
        visual.SetPosition(position);
        float yaw = Mathf.Repeat(position.x * 0.071f + position.z * 0.039f, 360f);
        visual.Root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        if (visual.Systems != null)
        {
            for (int i = 0; i < visual.Systems.Length; i++)
            {
                if (visual.Systems[i] == null) continue;
                ParticleSystem.EmissionModule emission = visual.Systems[i].emission;
                emission.rateOverTimeMultiplier = 0f;
                visual.Systems[i].Play(true);
            }
        }
    }
}
