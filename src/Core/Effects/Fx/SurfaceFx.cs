using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Effects.Fx;

/// <summary>The shared additive glow material with a soft round spot texture, used for light points, flashes, fireballs and sky optics.</summary>
internal static class GlowFx
{
    private const string MaterialKey = "BoscaliSummer.Glow";
    private static Texture2D texture;
    private static Material cached;

    public static Material Glow => cached != null && texture != null && MaterialPool.IsUsable(cached.shader) ? cached : Make();

    internal static void Release()
    {
        cached = null;
        if (texture != null)
        {
            Object.Destroy(texture);
            texture = null;
        }
    }

    private static Material Make()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (!MaterialPool.IsUsable(shader)) return null;
        Material m = MaterialPool.GetOrCreate(MaterialKey, shader);
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent;
        Set(m, ShaderIds.Surface, 1f); Set(m, ShaderIds.Blend, 2f); Set(m, ShaderIds.Mode, 4f);
        Set(m, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        Set(m, ShaderIds.DstBlend, (float)BlendMode.One);
        Set(m, ShaderIds.ZWrite, 0f); Set(m, ShaderIds.Cull, (float)CullMode.Off);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, Texture);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, Texture);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, new Color(1.6f, 1.6f, 1.6f, 1f));
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, new Color(1.6f, 1.6f, 1.6f, 1f));
        cached = m;
        return m;
    }

    private static void Set(Material m, int id, float value) { if (m.HasProperty(id)) m.SetFloat(id, value); }

    private static Texture2D Texture
    {
        get
        {
            if (texture != null) return texture;
            const int res = 128;
            texture = new Texture2D(res, res, TextureFormat.RGBA32, false)
                { name = "BoscaliSummer.GlowTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[res * res];
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Exp(-r * r * 6f) + 0.32f * Mathf.Exp(-r * 3.2f);
                    a *= 1f - Mathf.SmoothStep(0.8f, 1f, r);
                    px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
                }
            texture.SetPixels(px);
            texture.Apply(false, true);
            return texture;
        }
    }
}

/// <summary>
/// The shared smoke and dust puff material: takes over the look of the game's own midground smoke once that is loaded, and
/// uses a plain unlit puff until then.
/// </summary>
internal static class SmokeFx
{
    private const string MaterialKey = "BoscaliSummer.SmokePuff";
    private const string GameSmoke = "smoke_midground";
    // The base game's smoke streams: the Tangent turns with the particle, so the smoke shader keeps each puff's sun side
    // lit while it spins.
    private static readonly List<ParticleSystemVertexStream> LitStreams = new List<ParticleSystemVertexStream>
    {
        ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Normal, ParticleSystemVertexStream.Color,
        ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Tangent,
    };
    private static Texture2D puff;
    private static Material cached;
    private static bool gameLook;
    private static float nextLookAt;

    // The mod's one smoke material: the base game's own midground smoke, tinted per effect by the particle colour. An
    // unlit puff stands in until the game has loaded it; the look changes in place, so early users get it too.
    public static Material Puff
    {
        get
        {
            Material smoke = cached != null && (gameLook || puff != null) && MaterialPool.IsUsable(cached.shader) ? cached : Make();
            if (!gameLook && smoke != null && Time.unscaledTime >= nextLookAt) TakeGameLook(smoke);
            return smoke;
        }
    }

    private static Material nativeSmokeMidground;

    private static void TakeGameLook(Material smoke)
    {
        nextLookAt = Time.unscaledTime + 10f;
        if (nativeSmokeMidground == null || !MaterialPool.IsUsable(nativeSmokeMidground.shader))
        {
            nativeSmokeMidground = null;
            foreach (Material material in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (material != null && material.name == GameSmoke && MaterialPool.IsUsable(material.shader))
                {
                    nativeSmokeMidground = material;
                    break;
                }
            }
        }
        if (nativeSmokeMidground == null) return;
        smoke.shader = nativeSmokeMidground.shader;
        smoke.CopyPropertiesFromMaterial(nativeSmokeMidground);
        gameLook = true;
    }

    // Gives the renderer its material, and Puff the vertex streams the smoke shader lights by.
    public static void Bind(ParticleSystemRenderer renderer, Material material)
    {
        if (renderer == null) return;
        renderer.sharedMaterial = material;
        if (material != null && material == cached) renderer.SetActiveVertexStreams(LitStreams);
    }

    internal static void Release()
    {
        cached = null;
        gameLook = false;
        nativeSmokeMidground = null;
        nextLookAt = 0f;
        if (puff != null)
        {
            Object.Destroy(puff);
            puff = null;
        }
    }

    private static Material Make()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (!MaterialPool.IsUsable(shader)) return null;
        Material m = MaterialPool.GetOrCreate(MaterialKey, shader);
        m.renderQueue = (int)RenderQueue.Transparent;
        m.SetOverrideTag("RenderType", "Transparent");
        Set(m, ShaderIds.Surface, 1f);
        Set(m, ShaderIds.Blend, 0f);
        Set(m, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        Set(m, ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
        Set(m, ShaderIds.ZWrite, 0f);
        Set(m, ShaderIds.Cull, (float)CullMode.Off);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, Texture);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, Texture);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, Color.white);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, Color.white);
        cached = m;
        gameLook = false;
        return m;
    }

    private static void Set(Material m, int id, float value) { if (m.HasProperty(id)) m.SetFloat(id, value); }

    private static Texture2D Texture
    {
        get
        {
            if (puff != null) return puff;
            const int res = 64;
            puff = new Texture2D(res, res, TextureFormat.RGBA32, false)
                { name = "BoscaliSummer.SmokePuffTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[res * res];
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float rim = 1f - Mathf.SmoothStep(0.35f, 1f, r);
                    float grain = 0.8f + 0.2f * Mathf.PerlinNoise(x * 0.31f, y * 0.31f);
                    px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(rim * rim * grain));
                }
            puff.SetPixels(px);
            puff.Apply(false, true);
            return puff;
        }
    }
}

/// <summary>
/// Puts green marker smoke on a landing zone: for a set number of seconds under an arriving aircraft or air assault, or
/// burning until the caller removes it.
/// </summary>
internal static class LandingSmoke
{
    private const int MaximumParticles = 96;
    private const float PuffsPerSecond = 14f;

    public static void Pop(Vector3 globalLanding, float seconds) => Create(globalLanding, Mathf.Max(1f, seconds), false);

    public static GameObject Mark(Vector3 globalLanding) => Create(globalLanding, 5f, true);

    private static GameObject Create(Vector3 globalLanding, float seconds, bool persistent)
    {
        Material mat = SmokeFx.Puff;
        if (Datum.origin == null || mat == null) return null;

        Vector3 localPos = new GlobalPosition(globalLanding.x, globalLanding.y, globalLanding.z).ToLocalPosition();
        if (!persistent && FxFrame.ShouldCull(localPos, 4000f, checkBehind: true, behindMarginM: 200f))
            return null;

        var go = new GameObject(persistent ? "BoscaliSummer.LandingZoneSmoke" : "BoscaliSummer.LandingSmoke");
        go.SetActive(false);
        go.transform.SetParent(Datum.origin, false);
        go.transform.position = localPos;
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);

        ParticleSystem particles = go.AddComponent<ParticleSystem>();
        var main = particles.main;
        main.playOnAwake = false;
        main.loop = persistent;
        main.duration = seconds;
        main.stopAction = ParticleSystemStopAction.Destroy;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 5.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 3.6f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(
            new Color(0.55f, 0.95f, 0.6f, 1f), new Color(0.35f, 0.85f, 0.4f, 1f));
        main.gravityModifier = -0.05f;
        main.maxParticles = Mathf.Max(24, FxBudget.ScaleCount(MaximumParticles, FxBus.Profile.ParticleScale));
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.cullingMode = ParticleSystemCullingMode.PauseAndCatchup;

        var emission = particles.emission;
        emission.rateOverTime = persistent ? new ParticleSystem.MinMaxCurve(PuffsPerSecond) :
            new ParticleSystem.MinMaxCurve(PuffsPerSecond, new AnimationCurve(
                new Keyframe(0f, 1f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0f)));

        var shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 8f;
        shape.radius = 2.5f;

        var size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.5f), new Keyframe(0.35f, 1f), new Keyframe(1f, 1.7f)));

        var fade = particles.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.15f),
                new GradientAlphaKey(0.35f, 0.6f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var renderer = particles.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        SmokeFx.Bind(renderer, mat);
        renderer.minParticleSize = 0f;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        go.SetActive(true);
        particles.Play(true);

        if (!persistent) Object.Destroy(go, seconds + 12f);
        return go;
    }
}
