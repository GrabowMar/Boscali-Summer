using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>
/// Sets up the look of chaff: a glittering cloud or trailing ribbon of silver foil strips with a soft haze; also makes the
/// game's flares larger and visible from farther away.
/// </summary>
internal sealed class ChaffVisuals
{
    public const float BloomMinScreen = 0.006f, BloomAlpha = 0.55f;
    public const float FlareSize = 1.4f, FlareMinScreen = 0.004f;

    private const string FoilMatKey = "BoscaliSummer.ChaffFoil";
    private static Material sharedFoil;
    private static Mesh sharedStrip;

    public bool Configure(ParticleSystem particles, Transform origin, float seconds, bool ribbon = false)
    {
        if (origin == null) return false;
        ref readonly VisualProfile vp = ref FxBus.Profile;
        int stripCap = Mathf.Clamp(vp.ChaffStripCap, 24, 96);
        bool glints = vp.ChaffGlintsEnabled;

        particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        float visibleSeconds = ribbon ? Mathf.Min(seconds, 14f) : seconds;
        var main = particles.main;

        main.loop = true;
        main.duration = seconds * 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(visibleSeconds * 0.75f, visibleSeconds * 0.96f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(ribbon ? 0.5f : 3f, ribbon ? 2.5f : 9f);

        main.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.52f);
        main.startRotation3D = true;
        main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = glints
            ? new ParticleSystem.MinMaxGradient(new Color(0.84f, 0.88f, 0.95f, 0.94f), new Color(1f, 0.96f, 0.86f, 1f))
            : new ParticleSystem.MinMaxGradient(new Color(0.78f, 0.82f, 0.88f, 0.9f), Color.white);
        main.gravityModifier = 0.008f;
        main.maxParticles = ribbon ? Mathf.Clamp(stripCap * 10, 320, 960) : Mathf.Max(stripCap + 24, 64);
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = origin;
        main.cullingMode = ribbon ? ParticleSystemCullingMode.AlwaysSimulate : ParticleSystemCullingMode.Automatic;

        var emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = ribbon ? 0.22f * vp.ParticleScale : 0f;
        short burstA = (short)Mathf.Clamp(Mathf.RoundToInt(stripCap * 0.60f), 16, 64);
        short burstB = (short)Mathf.Clamp(Mathf.RoundToInt(stripCap * 0.40f), 12, 48);
        emission.SetBursts(ribbon ? System.Array.Empty<ParticleSystem.Burst>() : new[]
        {
            new ParticleSystem.Burst(0f, burstA), new ParticleSystem.Burst(0.08f, burstB)
        });
        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = ribbon ? 1.2f : 0.25f;
        var drag = particles.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 0.85f;
        drag.multiplyDragByParticleSize = false;
        drag.multiplyDragByParticleVelocity = false;
        var noise = particles.noise;
        noise.enabled = true;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.strength = 0.35f;
        noise.frequency = 0.45f;
        noise.scrollSpeed = 0.2f;
        noise.damping = true;
        var rotation = particles.rotationOverLifetime;
        rotation.enabled = true;
        rotation.separateAxes = true;
        rotation.x = new ParticleSystem.MinMaxCurve(-4f, 5f);
        rotation.y = new ParticleSystem.MinMaxCurve(-3f, 3.5f);
        rotation.z = new ParticleSystem.MinMaxCurve(-2f, 2.5f);
        var size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.65f), new Keyframe(0.07f, 1f), new Keyframe(0.7f, 1f), new Keyframe(1f, 0.5f)));
        var fade = particles.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.035f),
                new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.enabled = EnsureAssets();
        if (!renderer.enabled) return false;
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = sharedStrip;
        renderer.sharedMaterial = sharedFoil;
        renderer.alignment = ParticleSystemRenderSpace.World;
        renderer.minParticleSize = glints ? 0.0018f : 0f;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortMode = ParticleSystemSortMode.None;
        renderer.lightProbeUsage = LightProbeUsage.BlendProbes;
        if (!ribbon) Bloom(particles, origin, visibleSeconds);
        return true;
    }

    private void Bloom(ParticleSystem parent, Transform origin, float seconds)
    {
        Transform child = parent.transform.Find("Bloom");
        GameObject go = child != null ? child.gameObject : new GameObject("Bloom");
        go.transform.SetParent(parent.transform, false);
        if (!go.TryGetComponent<ParticleSystem>(out var cloud)) cloud = go.AddComponent<ParticleSystem>();
        cloud.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = cloud.main;
        main.loop = true;
        main.duration = seconds * 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(seconds * 0.8f, seconds);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 2f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.5f, 4f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.86f, 0.89f, 0.93f, BloomAlpha);
        main.gravityModifier = 0.004f;
        main.maxParticles = 8;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = origin;
        main.cullingMode = ParticleSystemCullingMode.Automatic;
        var emission = cloud.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0.02f, 3) });
        var shape = cloud.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.5f;
        var drag = cloud.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 1.2f;
        drag.multiplyDragByParticleSize = false;
        drag.multiplyDragByParticleVelocity = false;
        var size = cloud.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.4f), new Keyframe(0.25f, 1f), new Keyframe(1f, 2.2f)));
        var fade = cloud.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.06f),
                new GradientAlphaKey(0.6f, 0.5f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var renderer = cloud.GetComponent<ParticleSystemRenderer>();
        Material puff = SmokeFx.Puff;
        renderer.enabled = puff != null;
        if (!renderer.enabled) return;
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        SmokeFx.Bind(renderer, puff);
        renderer.minParticleSize = BloomMinScreen;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sortMode = ParticleSystemSortMode.Distance;
    }

    public static void BrightenFlare(ParticleSystem core)
    {
        var renderer = core != null ? core.GetComponent<ParticleSystemRenderer>() : null;
        if (renderer == null) return;
        if (renderer.minParticleSize < FlareMinScreen) renderer.minParticleSize = FlareMinScreen;
        if (Immersion.FlareField.IsOwningVisuals) return;
        var main = core.main;
        main.startSizeMultiplier *= FlareSize;
    }

    private static void Transparent(Material m)
    {
        m.SetFloat(ShaderIds.Surface, 1f);
        m.SetFloat(ShaderIds.Blend, 0f);
        m.SetFloat(ShaderIds.ColorMode, 0f);
        m.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        m.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat(ShaderIds.SrcBlendAlpha, (float)BlendMode.One);
        m.SetFloat(ShaderIds.DstBlendAlpha, (float)BlendMode.OneMinusSrcAlpha);
        m.SetFloat(ShaderIds.ZWrite, 0f);
        m.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.SetOverrideTag("RenderType", "Transparent");
    }

    private static bool EnsureAssets()
    {
        if (sharedFoil != null && sharedStrip != null && MaterialPool.IsUsable(sharedFoil.shader)) return true;

        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit");
        if (shader == null) return false;
        sharedFoil = MaterialPool.GetOrCreate(FoilMatKey, shader);
        sharedFoil.SetColor(ShaderIds.BaseColor, new Color(0.92f, 0.94f, 0.98f, 1f));
        sharedFoil.SetFloat(ShaderIds.Metallic, 0.82f);
        sharedFoil.SetFloat(ShaderIds.Smoothness, 0.78f);
        Transparent(sharedFoil);
        sharedFoil.SetFloat(ShaderIds.ReceiveShadows, 0f);
        sharedFoil.SetColor(ShaderIds.EmissionColor, new Color(0.10f, 0.11f, 0.13f, 1f));
        sharedFoil.EnableKeyword("_RECEIVE_SHADOWS_OFF");
        sharedFoil.EnableKeyword("_EMISSION");

        if (sharedStrip == null)
        {
            sharedStrip = new Mesh { name = "Folded chaff fibre cluster", hideFlags = HideFlags.HideAndDontSave };
            sharedStrip.vertices = new[] { new Vector3(-0.1f, -0.5f, 0f), new Vector3(0f, -0.5f, 0.025f),
                new Vector3(0.1f, -0.5f, 0f), new Vector3(-0.1f, 0.5f, 0f),
                new Vector3(0f, 0.5f, 0.025f), new Vector3(0.1f, 0.5f, 0f) };
            sharedStrip.uv = new[] { Vector2.zero, new Vector2(0.5f, 0f), Vector2.right,
                Vector2.up, new Vector2(0.5f, 1f), Vector2.one };
            sharedStrip.triangles = new[] { 0, 3, 1, 1, 3, 4, 1, 4, 2, 2, 4, 5 };
            sharedStrip.RecalculateNormals();
            sharedStrip.RecalculateBounds();
            sharedStrip.UploadMeshData(true);
        }
        return true;
    }

    public void Clear()
    {
        // Shared pooled material is owned by MaterialPool; static mesh lives across dispensers.
    }

    internal static void ReleaseShared()
    {
        sharedFoil = null;
        if (sharedStrip != null) Object.Destroy(sharedStrip);
        sharedStrip = null;
    }
}
