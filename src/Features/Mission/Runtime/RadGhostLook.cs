using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// Dresses a unit in the glowing blue ghost shader of the fallen ace or the burning look of Hell's Army, with rising
/// embers, and puts its own materials back afterwards.
/// </summary>
internal static class RadGhostLook
{
    internal sealed class Profile
    {
        public float NoiseScale, ScanDensity, ShimmerCm, FarDistance, EmberRate, EmberScale;

        public bool Hell;

        public static readonly Profile Aircraft = new Profile
            { NoiseScale = 0.5f, ScanDensity = 2f, ShimmerCm = 4f, FarDistance = 4000f, EmberRate = 400f, EmberScale = 1f };

        public static readonly Profile HellVehicle = new Profile
            { NoiseScale = 0.35f, FarDistance = 3000f, EmberRate = 150f, EmberScale = 1.5f, Hell = true };

        public static readonly Profile HellBuilding = new Profile
            { NoiseScale = 0.07f, FarDistance = 12000f, EmberRate = 14f, EmberScale = 3f, Hell = true };
    }

    internal sealed class Handle
    {
        public readonly GameObject Root;
        private readonly List<Renderer> renderers = new List<Renderer>();
        private readonly List<Material[]> originals = new List<Material[]>();
        private readonly Material material;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly ParticleSystem embers;
        private readonly float rate;
        private readonly bool isRadGhost;
        private float strength = 1f;
        private float shimmerCm;
        private float emberMultiplier = 1f;
        private Color phaseTint = Color.white;
        private Vector4 anchorPos;
        private bool removed;

        public bool Alive => !removed && Root != null;

        internal Handle(GameObject root, Profile profile)
        {
            Root = root;
            rate = profile.EmberRate;
            shimmerCm = profile.ShimmerCm;
            isRadGhost = !profile.Hell;
            material = GetSharedMaterial(profile);
            Vector3 rootPos = root.transform.position;
            anchorPos = new Vector4(rootPos.x, rootPos.y, rootPos.z, 0f);

            Renderer largest = null;
            float best = -1f;
            foreach (Renderer r in RenderersOf(root))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                float size = r.bounds.size.sqrMagnitude;

                if (size > best && r.gameObject.activeInHierarchy && MeshOf(r) != null) { best = size; largest = r; }
                if (material == null) continue;
                Material[] own = r.sharedMaterials;
                var ghost = new Material[own.Length];
                for (int i = 0; i < ghost.Length; i++) ghost[i] = material;
                renderers.Add(r);
                originals.Add(own);
                r.sharedMaterials = ghost;
            }
            if (largest != null) embers = Embers(largest, root.transform, profile);
            ApplyProperties();
        }

        public void SetStrength(float value)
        {
            strength = Mathf.Clamp01(value);
            ApplyProperties();
            UpdateEmbers();
        }

        public void SetPhaseTint(Color tint)
        {
            phaseTint = tint;
            ApplyProperties();
        }

        public void SetAnchor(Vector3 pos)
        {
            anchorPos = new Vector4(pos.x, pos.y, pos.z, 0f);
            ApplyProperties();
        }

        internal void SetVisualBoost(float shimmer, float emberScale)
        {
            shimmerCm = shimmer;
            emberMultiplier = Mathf.Max(0f, emberScale);
            ApplyProperties();
            UpdateEmbers();
        }

        private void UpdateEmbers()
        {
            if (embers == null) return;
            ParticleSystem.EmissionModule emission = embers.emission;
            emission.rateOverTime = rate * strength * emberMultiplier * FxBus.Scales.Particles;
        }

        private void ApplyProperties()
        {
            if (removed || material == null) return;
            block.SetFloat(StrengthId, strength);
            if (isRadGhost)
            {
                block.SetColor(PhaseTintId, phaseTint);
                block.SetVector(AnchorPosId, anchorPos);
                block.SetFloat(ShimmerId, shimmerCm);
            }
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r != null) r.SetPropertyBlock(block);
            }
        }

        public void Remove()
        {
            if (removed) return;
            removed = true;
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;

                foreach (Material worn in r.sharedMaterials)
                    if (worn != null && worn != material && material != null && worn.shader == material.shader)
                        UnityEngine.Object.Destroy(worn);
                r.SetPropertyBlock(null);
                r.sharedMaterials = originals[i];
            }
            renderers.Clear();
            originals.Clear();
            if (embers != null) UnityEngine.Object.Destroy(embers.gameObject);
            Live.Remove(this);
        }
    }

    private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");
    private static readonly int ScanDensityId = Shader.PropertyToID("_ScanDensity");
    private static readonly int ShimmerId = Shader.PropertyToID("_ShimmerScale");
    private static readonly int FarId = Shader.PropertyToID("_FarDistance");
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");
    private static readonly int PhaseTintId = Shader.PropertyToID("_PhaseTint");
    private static readonly int AnchorPosId = Shader.PropertyToID("_AnchorPos");
    private static readonly List<Handle> Live = new List<Handle>();
    private static readonly Dictionary<Profile, Material> SharedMaterials = new Dictionary<Profile, Material>();
    private static readonly List<Renderer> ScanScratch = new List<Renderer>();
    private static readonly List<Renderer> PartScanScratch = new List<Renderer>();
    private static readonly string[] EffectWords =
    {
        "muzzle", "flash", "flame", "exhaust", "trail", "tracer", "smoke", "spark", "beam",
        "afterburner", "burner", "jetwash", "flare", "chaff"
    };
    private static Material glowMaterial;
    private static Gradient emberColour, fireColour;

    private static Material GlowMaterial => glowMaterial != null ? glowMaterial : (glowMaterial = GlowFx.Glow);

    private static Material GetSharedMaterial(Profile profile)
    {
        if (SharedMaterials.TryGetValue(profile, out Material mat) && mat != null) return mat;
        Shader shader = profile.Hell ? SpookAssets.Hellfire : SpookAssets.RadGhost;
        if (shader == null) return null;
        mat = new Material(shader)
        {
            name = profile.Hell ? "BoscaliSummer.Hellfire" : "BoscaliSummer.RadGhost",
            enableInstancing = true
        };
        mat.SetFloat(NoiseScaleId, profile.NoiseScale);
        mat.SetFloat(FarId, profile.FarDistance);
        if (!profile.Hell)
        {
            mat.SetFloat(ScanDensityId, profile.ScanDensity);
            mat.SetFloat(ShimmerId, profile.ShimmerCm);
        }
        SharedMaterials[profile] = mat;
        return mat;
    }

    internal static Handle Find(GameObject root)
    {
        if (root == null) return null;
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            Handle h = Live[i];
            if (!h.Alive) h.Remove();
            else if (h.Root == root) return h;
        }
        return null;
    }

    public static Handle Apply(GameObject root, Profile profile, float strength = 1f)
    {
        if (root == null || profile == null) return null;
        Handle found = Find(root);
        if (found == null)
        {
            found = new Handle(root, profile);
            Live.Add(found);
        }
        found.SetStrength(strength);
        return found;
    }

    public static void Burst(Vector3 worldPos, bool fire = false)
    {
        if (Datum.origin == null) return;
        ParticleSystem ps = NewEmbers("RadGhostBurst", Datum.origin, 1f, 300, fire ? FireColour : EmberColour);
        ps.transform.position = worldPos;
        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 14f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 4f;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(240 * FxBus.Scales.Particles)) });
        ps.Play();
        UnityEngine.Object.Destroy(ps.gameObject, 2.5f);
    }

    public static void RemoveAll()
    {
        for (int i = Live.Count - 1; i >= 0; i--) Live[i].Remove();
    }

    internal static void ReleaseCaches()
    {
        RemoveAll();
        foreach (Material mat in SharedMaterials.Values)
            if (mat != null) UnityEngine.Object.Destroy(mat);
        SharedMaterials.Clear();
        glowMaterial = null;
        emberColour = null;
        fireColour = null;
    }

    internal static List<Renderer> RenderersOf(GameObject root)
    {
        var found = new List<Renderer>();
        ScanScratch.Clear();
        root.GetComponentsInChildren(true, ScanScratch);
        Aircraft aircraft = root.GetComponent<Aircraft>();
        Renderer[] cockpitRenderers = aircraft != null ? aircraft.cockpitRenderers : null;

        for (int i = 0; i < ScanScratch.Count; i++)
            TryAddRenderer(found, ScanScratch[i], cockpitRenderers, aircraft != null);

        if (root.TryGetComponent(out Unit unit) && unit.partLookup != null)
        {
            for (int i = 0; i < unit.partLookup.Count; i++)
            {
                UnitPart part = unit.partLookup[i];
                if (part == null || part.transform.IsChildOf(root.transform)) continue;
                PartScanScratch.Clear();
                part.GetComponentsInChildren(true, PartScanScratch);
                for (int j = 0; j < PartScanScratch.Count; j++)
                {
                    Renderer r = PartScanScratch[j];
                    if (!found.Contains(r)) TryAddRenderer(found, r, cockpitRenderers, aircraft != null);
                }
            }
        }
        ScanScratch.Clear();
        PartScanScratch.Clear();
        return found;
    }

    private static void TryAddRenderer(List<Renderer> found, Renderer r, Renderer[] cockpitRenderers, bool isAircraft)
    {
        if (r == null || !(r is MeshRenderer || r is SkinnedMeshRenderer)) return;
        int layer = r.gameObject.layer;
        if (layer == PhysicsLayers.Effects || layer == PhysicsLayers.Cockpit ||
            layer == PhysicsLayers.HUD || layer == PhysicsLayers.UI) return;
        if (cockpitRenderers != null)
        {
            for (int i = 0; i < cockpitRenderers.Length; i++)
                if (cockpitRenderers[i] == r) return;
        }
        if (isAircraft && r.GetComponentInParent<Pilot>(true) != null) return;
        if (Effect(r) || DebugGeometry(r.transform)) return;
        found.Add(r);
    }

    private static bool DebugGeometry(Transform transform)
    {
        for (int depth = 0; transform != null && depth < 24; depth++, transform = transform.parent)
        {
            string name = transform.name;
            if (name.Contains("debug", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("marker", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("selection", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("gizmo", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("arrow", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("OpsCompound_", StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool Effect(Renderer renderer)
    {
        if (renderer.gameObject.layer == PhysicsLayers.Effects || renderer.GetComponentInParent<ParticleSystem>(true) != null) return true;
        Transform transform = renderer.transform;
        for (int depth = 0; transform != null && depth < 24; depth++, transform = transform.parent)
        {
            string name = transform.name;
            for (int i = 0; i < EffectWords.Length; i++)
                if (name.Contains(EffectWords[i], StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static Mesh MeshOf(Renderer r) => r is SkinnedMeshRenderer skinned ? skinned.sharedMesh
        : r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;

    private static ParticleSystem Embers(Renderer source, Transform root, Profile profile)
    {
        Mesh mesh = MeshOf(source);
        bool surface = mesh.isReadable;
        ParticleSystem ps = NewEmbers(profile.Hell ? "HellEmbers" : "RadGhostEmbers", surface ? root : source.transform, profile.EmberScale,
            Mathf.CeilToInt(profile.EmberRate * 2f), profile.Hell ? FireColour : EmberColour);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        if (!surface)
        {
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.position = mesh.bounds.center;
            shape.scale = mesh.bounds.size;
        }
        else if (source is SkinnedMeshRenderer skinned)
        {
            shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
            shape.skinnedMeshRenderer = skinned;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
        }
        else
        {
            shape.shapeType = ParticleSystemShapeType.MeshRenderer;
            shape.meshRenderer = (MeshRenderer)source;
            shape.meshShapeType = ParticleSystemMeshShapeType.Triangle;
        }

        ParticleSystem.InheritVelocityModule inherit = ps.inheritVelocity;
        inherit.enabled = true;
        inherit.mode = ParticleSystemInheritVelocityMode.Initial;
        inherit.curve = 0.9f;
        ps.Play();
        return ps;
    }

    internal static ParticleSystem NewEmbers(string name, Transform parent, float scale, int max, Gradient colour)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ParticleSystem.MainModule main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.15f * scale, 0.4f * scale);
        main.startColor = Color.white;
        main.maxParticles = max;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        if (Datum.origin != null)
        {
            main.simulationSpace = ParticleSystemSimulationSpace.Custom;
            main.customSimulationSpace = Datum.origin;
        }
        else main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.VelocityOverLifetimeModule rise = ps.velocityOverLifetime;
        rise.enabled = true;
        rise.space = ParticleSystemSimulationSpace.World;
        rise.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        rise.y = new ParticleSystem.MinMaxCurve(0.4f * scale, 1.2f * scale);
        rise.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        ParticleSystem.NoiseModule noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.3f * scale;
        noise.frequency = 0.5f / scale;
        noise.scrollSpeed = 0.3f;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.octaveCount = 1;
        ParticleSystem.ColorOverLifetimeModule tint = ps.colorOverLifetime;
        tint.enabled = true;
        tint.color = colour;
        ParticleSystem.SizeOverLifetimeModule shrink = ps.sizeOverLifetime;
        shrink.enabled = true;
        shrink.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.3f));

        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = GlowMaterial;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortMode = ParticleSystemSortMode.None;
        renderer.minParticleSize = 0.0015f;
        go.SetActive(true);
        return ps;
    }

    internal static Gradient FireColour
    {
        get
        {
            if (fireColour != null) return fireColour;
            fireColour = new Gradient();
            fireColour.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.85f, 0.4f), 0f), new GradientColorKey(new Color(1f, 0.4f, 0.05f), 0.3f),
                    new GradientColorKey(new Color(0.6f, 0.03f, 0f), 0.75f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.7f, 0.6f),
                    new GradientAlphaKey(0f, 1f) });
            return fireColour;
        }
    }

    private static Gradient EmberColour
    {
        get
        {
            if (emberColour != null) return emberColour;
            emberColour = new Gradient();
            emberColour.SetKeys(
                new[] { new GradientColorKey(new Color(0.15f, 0.45f, 1f), 0f), new GradientColorKey(new Color(0.5f, 0.95f, 1f), 0.3f),
                    new GradientColorKey(new Color(0.1f, 0.25f, 1f), 0.75f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.08f), new GradientAlphaKey(0.7f, 0.6f),
                    new GradientAlphaKey(0f, 1f) });
            return emberColour;
        }
    }
}
