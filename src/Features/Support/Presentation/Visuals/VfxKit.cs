using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Features.Support.Visuals;

internal static class SupportParticles
{
    private static Material glow, smoke, lightning;

    public static Material Lightning
    {
        get
        {
            if (lightning != null) return lightning;
            lightning = new Material(Material(true)) { name = "Support.Lightning" };
            if (lightning.HasProperty(ShaderIds.BaseMap)) lightning.SetTexture(ShaderIds.BaseMap, Texture2D.whiteTexture);
            if (lightning.HasProperty(ShaderIds.MainTex)) lightning.SetTexture(ShaderIds.MainTex, Texture2D.whiteTexture);
            return lightning;
        }
    }

    public static Material Material(bool additive)
    {
        if (additive && glow != null) return glow;
        if (!additive && smoke != null) return smoke;
        var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        var material = new Material(shader) { name = additive ? "Support.Glow" : "Support.Dust" };
        Configure(material, additive);
        if (additive) glow = material; else smoke = material;
        return material;
    }

    public static void Configure(Material material, bool additive)
    {
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        Set(ShaderIds.Surface, 1); Set(ShaderIds.Blend, additive ? 2 : 0);
        Set(ShaderIds.Mode, additive ? 4 : 2);
        Set(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        Set(ShaderIds.DstBlend, (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        Set(ShaderIds.ZWrite, 0); Set(ShaderIds.Cull, (float)CullMode.Off);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword("_ALPHABLEND_ON");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        if (material.HasProperty(ShaderIds.BaseColor)) material.SetColor(ShaderIds.BaseColor, Color.white);
        if (material.HasProperty(ShaderIds.Color)) material.SetColor(ShaderIds.Color, Color.white);
        if (material.HasProperty(ShaderIds.BaseMap)) material.SetTexture(ShaderIds.BaseMap, ProceduralVfxTextures.SoftPuffTexture);
        if (material.HasProperty(ShaderIds.MainTex)) material.SetTexture(ShaderIds.MainTex, ProceduralVfxTextures.SoftPuffTexture);
        void Set(int key, float value) { if (material.HasProperty(key)) material.SetFloat(key, value); }
    }

    public static ParticleSystem Layer(Transform parent, string name, bool additive,
        int budget, float lifetime, float size, Color color, float gravity = 0f,
        Gradient fade = null)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false; main.loop = false; main.duration = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = budget; main.startLifetime = lifetime;
        main.startSpeed = 0; main.startSize = size; main.startColor = color;
        main.gravityModifier = gravity;
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var rotation = ps.rotationOverLifetime; rotation.enabled = true;
        rotation.z = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
        var growth = ps.sizeOverLifetime; growth.enabled = true;
        growth.size = new ParticleSystem.MinMaxCurve(1f,
            AnimationCurve.Linear(0, 0.45f, 1, additive ? 1.1f : 2.8f));
        var fadeOverLifetime = ps.colorOverLifetime; fadeOverLifetime.enabled = true;
        if (fade != null)
        {
            fadeOverLifetime.color = fade;
        }
        else
        {
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.06f),
                    new GradientAlphaKey(0.7f, 0.35f), new GradientAlphaKey(0, 1) });
            fadeOverLifetime.color = gradient;
        }
        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = Material(additive);
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        go.SetActive(true); ps.Play();
        return ps;
    }

    public static void Ring(ParticleSystem ps, int count, float radius, float speed, float lift)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = i * Mathf.PI * 2 / count;
            var direction = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            ps.Emit(new ParticleSystem.EmitParams {
                position = direction * radius + Vector3.up * Random.Range(0f, 5f),
                velocity = Random.Range(0.92f, 1.08f) * speed * direction + Vector3.up * lift,
                rotation = Random.Range(0f, 360f)
            }, 1);
        }
    }

    public static T Rent<T>(List<T> active, Stack<T> free, string name) where T : Component
    {
        T e = free.Count > 0 ? free.Pop() : new GameObject(name).AddComponent<T>();
        e.transform.SetParent(Datum.origin, false);
        e.gameObject.SetActive(true);
        active.Add(e);
        return e;
    }

    public static void Recycle<T>(List<T> active, Stack<T> free, T effect) where T : Component
    {
        active.Remove(effect);
        effect.gameObject.SetActive(false);
        free.Push(effect);
    }

    public static void DestroyPool<T>(List<T> active, Stack<T> free) where T : Component
    {
        for (int i = 0; i < active.Count; i++) if (active[i] != null) Object.Destroy(active[i].gameObject);
        active.Clear();
        while (free.Count > 0) { T e = free.Pop(); if (e != null) Object.Destroy(e.gameObject); }
    }

    public static void Reset()
    {
        Object.Destroy(glow); Object.Destroy(smoke); Object.Destroy(lightning);
        glow = smoke = lightning = null;
    }
}

internal static class ProceduralVfxTextures
{
    private static Texture2D softPuffTexture;

    public static Texture2D SoftPuffTexture
    {
        get
        {
            if (softPuffTexture == null)
            {
                const int res = 128;
                softPuffTexture = new Texture2D(res, res, TextureFormat.RGBA32, false)
                {
                    name = "BoscaliProceduralSoftPuff",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };

                Color[] pixels = new Color[res * res];
                float center = (res - 1) * 0.5f;
                float maxDist = center;

                for (int y = 0; y < res; y++)
                {
                    for (int x = 0; x < res; x++)
                    {
                        float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                        float norm = Mathf.Clamp01(dist / maxDist);

                        float alpha = norm >= 1f ? 0f : Mathf.Clamp01(0.5f * (1f + Mathf.Cos(norm * Mathf.PI)));
                        float noise = 0.55f + 0.3f * Mathf.PerlinNoise(x * 0.07f, y * 0.07f)
                            + 0.15f * Mathf.PerlinNoise(x * 0.19f + 7f, y * 0.19f);
                        alpha = alpha * alpha * noise;

                        pixels[y * res + x] = new Color(1f, 1f, 1f, alpha);
                    }
                }

                softPuffTexture.SetPixels(pixels);
                softPuffTexture.Apply(false, true);
            }

            return softPuffTexture;
        }
    }
}

internal static class CineFx
{
    private static Texture2D smokeSheet, glowTexture, ringTexture;
    private static Material smoke, glow, ringAlpha, ringAdd;

    public static Material Smoke => smoke != null ? smoke : smoke = Make("Cine.Smoke", false, SmokeSheet, 1f);

    public static Material Glow => glow != null ? glow : glow = Make("Cine.Glow", true, GlowTexture, 1.6f);

    public static Material RingAlpha => ringAlpha != null ? ringAlpha : ringAlpha = Make("Cine.RingAlpha", false, RingTexture, 1f);

    public static Material RingAdd => ringAdd != null ? ringAdd : ringAdd = Make("Cine.RingAdd", true, RingTexture, 1.3f);

    public static void Reset()
    {
        Destroy(ref smoke); Destroy(ref glow); Destroy(ref ringAlpha); Destroy(ref ringAdd);
        Destroy(ref smokeSheet); Destroy(ref glowTexture); Destroy(ref ringTexture);
    }

    private static void Destroy<T>(ref T o) where T : Object { if (o != null) Object.Destroy(o); o = null; }

    private static Material Make(string name, bool additive, Texture2D texture, float gain)
    {
        Material m = new Material(SupportParticles.Material(additive)) { name = name };
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, texture);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, texture);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, new Color(gain, gain, gain, 1f));
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, new Color(gain, gain, gain, 1f));
        return m;
    }

    private static Texture2D SmokeSheet
    {
        get
        {
            if (smokeSheet != null) return smokeSheet;
            const int tile = 128, res = tile * 2;
            smokeSheet = NewTexture("Cine.SmokeSheet", res);
            var px = new Color[res * res];
            for (int k = 0; k < 4; k++)
            {
                int ox = (k % 2) * tile, oy = (k / 2) * tile;
                float seed = k * 37.17f + 3.1f;
                for (int y = 0; y < tile; y++)
                    for (int x = 0; x < tile; x++)
                    {
                        float u = (x + 0.5f) / tile * 2f - 1f, v = (y + 0.5f) / tile * 2f - 1f;
                        float r = Mathf.Sqrt(u * u + v * v);
                        float mask = 1f - Scalar.SmoothStep(0.3f, 1f, r);
                        float n = Fbm(u * 1.9f + seed, v * 1.9f + seed * 0.7f);
                        float a = Mathf.Clamp01((n - 0.22f) * 2.3f) * mask;
                        a = Mathf.Pow(a, 0.85f);

                        float lit = Fbm(u * 1.9f + seed - 0.12f, v * 1.9f + seed * 0.7f + 0.12f);
                        float shade = Mathf.Clamp01(0.62f + (n - lit) * 3.2f + 0.2f * (1f - r));
                        px[(oy + y) * res + ox + x] = new Color(shade, shade, shade, a);
                    }
            }
            smokeSheet.SetPixels(px);
            smokeSheet.Apply(false, true);
            return smokeSheet;
        }
    }

    private static Texture2D GlowTexture
    {
        get
        {
            if (glowTexture != null) return glowTexture;
            const int res = 128;
            glowTexture = NewTexture("Cine.Glow", res);
            var px = new Color[res * res];
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Exp(-r * r * 6f) + 0.32f * Mathf.Exp(-r * 3.2f);
                    a *= 1f - Scalar.SmoothStep(0.8f, 1f, r);
                    px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
                }
            glowTexture.SetPixels(px);
            glowTexture.Apply(false, true);
            return glowTexture;
        }
    }

    private static Texture2D RingTexture
    {
        get
        {
            if (ringTexture != null) return ringTexture;
            const int res = 256;
            ringTexture = NewTexture("Cine.Ring", res);
            var px = new Color[res * res];
            for (int y = 0; y < res; y++)
                for (int x = 0; x < res; x++)
                {
                    float u = (x + 0.5f) / res * 2f - 1f, v = (y + 0.5f) / res * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float d = (r - 0.88f) / 0.06f;
                    float a = Mathf.Exp(-d * d) + 0.16f * Scalar.SmoothStep(0.15f, 0.88f, r) * (1f - Scalar.SmoothStep(0.88f, 0.97f, r));
                    a *= 1f - Scalar.SmoothStep(0.95f, 1f, r);
                    a *= 0.82f + 0.18f * Mathf.PerlinNoise(Mathf.Atan2(v, u) * 5f + 10f, r * 6f);
                    px[y * res + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(a));
                }
            ringTexture.SetPixels(px);
            ringTexture.Apply(false, true);
            return ringTexture;
        }
    }

    private static Texture2D NewTexture(string name, int res) =>
        new Texture2D(res, res, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };

    private static float Fbm(float x, float y)
    {
        float sum = 0f, amp = 0.5f, f = 1f;
        for (int o = 0; o < 4; o++) { sum += amp * Mathf.PerlinNoise(x * f + 11f, y * f + 5f); amp *= 0.5f; f *= 2.03f; }
        return sum / 0.9375f;
    }

    public static ParticleSystem Layer(Transform root, string name, Material material, int max,
        ParticleSystemRenderMode mode = ParticleSystemRenderMode.Billboard, bool sheet = false, float lengthScale = 2f, float velocityScale = 0.03f)
    {
        var go = new GameObject(name);
        go.SetActive(false);
        go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.playOnAwake = false; main.loop = false; main.duration = 1f;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = max; main.startLifetime = 1f; main.startSpeed = 0f; main.startSize = 1f; main.startColor = Color.white;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        var emission = ps.emission; emission.enabled = false;
        var shape = ps.shape; shape.enabled = false;
        var life = ps.colorOverLifetime; life.enabled = true; life.color = Fade();
        if (sheet)
        {
            var tsa = ps.textureSheetAnimation;
            tsa.enabled = true; tsa.mode = ParticleSystemAnimationMode.Grid;
            tsa.numTilesX = 2; tsa.numTilesY = 2; tsa.animation = ParticleSystemAnimationType.WholeSheet;
            tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 0.999f);
        }
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material; r.renderMode = mode;
        r.maxParticleSize = 6f; r.minParticleSize = 0f;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        r.sortMode = ParticleSystemSortMode.None;
        if (mode == ParticleSystemRenderMode.Stretch) { r.lengthScale = lengthScale; r.velocityScale = velocityScale; }
        go.SetActive(true);
        return ps;
    }

    public static Gradient Fade(float rise = 0.06f, float fall = 0.55f, float peak = 1f)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peak, rise), new GradientAlphaKey(peak, fall), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    public static Gradient Ramp(Color a, float ta, Color b, float tb, Color c, float tc, Color d, float td)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, ta), new GradientColorKey(b, tb), new GradientColorKey(c, tc), new GradientColorKey(d, td) },
            new[] { new GradientAlphaKey(a.a, ta), new GradientAlphaKey(b.a, tb), new GradientAlphaKey(c.a, tc), new GradientAlphaKey(d.a, td) });
        return g;
    }

    public static void Tint(ParticleSystem ps, Gradient gradient)
    {
        var c = ps.colorOverLifetime; c.enabled = true; c.color = gradient;
    }

    public static void Grow(ParticleSystem ps, float from, float to, float knee = 0.35f)
    {
        var s = ps.sizeOverLifetime; s.enabled = true;
        s.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, from), new Keyframe(knee, Mathf.Lerp(from, to, 0.7f)), new Keyframe(1f, to)));
    }

    public static void Drag(ParticleSystem ps, float dampen, float limit = 0f)
    {
        var l = ps.limitVelocityOverLifetime; l.enabled = true;
        l.limit = limit; l.dampen = dampen;
    }

    public static void Turbulence(ParticleSystem ps, float strength, float frequency)
    {
        var n = ps.noise; n.enabled = true;
        n.strength = strength; n.frequency = frequency; n.scrollSpeed = 0.25f; n.damping = true;
        n.quality = ParticleSystemNoiseQuality.Low; n.octaveCount = 2;
    }

    public static void Spin(ParticleSystem ps, float degreesPerSecond)
    {
        var r = ps.rotationOverLifetime; r.enabled = true;
        float turn = degreesPerSecond * Mathf.Deg2Rad;
        r.z = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, turn));
    }

    public static void Drift(ParticleSystem ps, Vector3 velocity)
    {
        var v = ps.velocityOverLifetime; v.enabled = true; v.space = ParticleSystemSimulationSpace.Local;
        v.x = velocity.x; v.y = velocity.y; v.z = velocity.z;
    }

    public static Vector3 ToSim(Vector3 world) => Datum.origin != null ? Datum.origin.InverseTransformPoint(world) : world;

    public static Vector3 Wind()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        Vector3 w = level != null ? level.GetWind() : Vector3.zero;
        w.y = 0f;
        return w.sqrMagnitude < 0.25f ? new Vector3(2.5f, 0f, 1f) : Vector3.ClampMagnitude(w, 14f);
    }

    public static float Day01()
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        return level != null ? Mathf.InverseLerp(0.03f, 0.35f, level.GetAmbientLight()) : 1f;
    }

    public static void Play(AudioSource source, float delay = 0f)
    {
        var mixer = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
        if (source == null || source.clip == null || mixer == null ||
            !FxVoiceBus.TryOneShot(source.clip.length / Mathf.Max(.1f, Mathf.Abs(source.pitch)) + delay)) return;
        source.outputAudioMixerGroup = mixer;
        if (delay > 0f) source.PlayDelayed(delay);
        else source.Play();
    }

    public static AudioSource Speaker(GameObject go, AudioClip clip, float min, float max, float volume)
    {
        var s = go.AddComponent<AudioSource>();
        s.clip = clip; s.spatialBlend = 1f; s.minDistance = min; s.maxDistance = max; s.volume = volume;
        s.rolloffMode = AudioRolloffMode.Logarithmic; s.playOnAwake = false;
        if (SoundManager.i != null) s.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        return s;
    }
}
