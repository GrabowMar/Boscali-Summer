using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal readonly struct Sa74AshInput
{
    public readonly Vector3 Wind;       // m/s
    public readonly float Intensity;    // 0..1, Sa74Ash.Intensity
    public readonly float Fire;         // 0..1, the firestorm's share of the aftermath
    public readonly float Dark;         // 0..1, how far the ash has darkened the day
    public readonly float Light;        // 0..1, the ambient light the flakes catch
    public readonly Vector3 ToSun;      // unit vector toward the sun
    public readonly float SunVisible;   // 0..1

    public Sa74AshInput(Vector3 wind, float intensity, float fire, float dark, float light, Vector3 toSun, float sunVisible)
    {
        Wind = wind;
        Intensity = intensity;
        Fire = fire;
        Dark = dark;
        Light = light;
        ToSun = toSun;
        SunVisible = sunVisible;
    }
}

// Fallout around the camera: soft out-of-focus flakes in the foreground, the main fall of crisp ones, a faint dust veil that gives
// the air depth, and embers while the firestorm burns. The flakes are lit by the sun's forward scatter (they glow when you look
// toward it) and warmed by the fire, and the fall follows the camera's own motion so it still reads from a fast cockpit.
// Particle counts follow FxBus.Scales.Particles.
internal sealed class Sa74AshFall
{
    private sealed class Layer
    {
        internal ParticleSystem Ps;
        internal ParticleSystem.MainModule Main;
        internal ParticleSystem.EmissionModule Emission;
        internal ParticleSystem.VelocityOverLifetimeModule Velocity;
        internal ParticleSystem.NoiseModule Noise;
        internal float LifeMin, LifeMax;
    }

    private GameObject root;
    private Texture2D flakeSheet;
    private Material flakeMaterial;
    private Layer near, mid, veil, embers;
    private Vector3 lastEye;
    private bool hasEye;
    private Vector3 eyeVelocity;
    private Quaternion heading = Quaternion.identity;

    internal bool Built => root != null;

    internal bool Build()
    {
        if (root != null) return true;
        if (Datum.origin == null) return false;
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Material puff = SmokeFx.Puff;
        Material glow = GlowFx.Glow;
        if (!MaterialPool.IsUsable(shader) || puff == null) return false;

        flakeSheet = BuildFlakeSheet();
        flakeMaterial = MakeFlakeMaterial(shader, flakeSheet);
        root = new GameObject("SA-74N fallout");
        root.transform.SetParent(Datum.origin, false);

        // Boxes are long toward the view (z), so the fall lies in front of the camera instead of mostly beside and behind it. The
        // flakes that read are the ones within thirty metres or so (a flake farther off is a pixel or two), so the density is there:
        // size then runs from soft out-of-focus dust at arm's length to small crisp specks in the middle distance.
        near = MakeLayer("ForegroundFlakes", flakeMaterial, 420, 5f, 8f, 0.08f, 0.22f, new Vector3(14f, 9f, 20f), 0.05f, 0.5f);
        mid = MakeLayer("FallingAsh", flakeMaterial, 6400, 6f, 10f, 0.07f, 0.20f, new Vector3(40f, 26f, 70f), 0.022f, 1f);
        veil = MakeLayer("DustVeil", puff, 110, 14f, 22f, 5f, 12f, new Vector3(260f, 70f, 260f), 0.35f, 0f);
        if (glow != null)
            embers = MakeLayer("Embers", glow, 90, 4f, 8f, 0.05f, 0.12f, new Vector3(30f, 20f, 60f), 0.02f, 0f);
        return true;
    }

    internal void Tick(Camera camera, in Sa74AshInput input)
    {
        if (camera == null || Datum.origin == null) return;
        // Nothing is built until something falls.
        if (root == null && (input.Intensity < 0.005f || !Build())) return;

        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
        Vector3 eye = camera.transform.position;
        if (hasEye)
        {
            Vector3 moved = eye - lastEye;
            // A floating-origin shift is a jump, not a flight.
            Vector3 v = moved.sqrMagnitude < 600f * 600f * dt * dt ? moved / dt : Vector3.zero;
            eyeVelocity = Vector3.Lerp(eyeVelocity, v, 1f - Mathf.Exp(-6f * dt));
        }
        lastEye = eye;
        hasEye = true;

        GlobalPosition eyeGlobal = eye.ToGlobalPosition();
        float intensity = eyeGlobal.y < -1f ? 0f : input.Intensity * Sa74Ash.Gust(Time.time);
        float pScale = FxBus.Scales.Particles;
        float speed = eyeVelocity.magnitude;
        // A fast camera sweeps through far more air per second: more flakes, living shorter, so the fall in front of it keeps its density.
        float fast = 1f + Mathf.Min(5f, speed / 45f);
        float lifeScale = 1f / Mathf.Sqrt(fast);

        Vector3 fwd = camera.transform.forward;
        Vector3 lead = Vector3.ClampMagnitude(eyeVelocity * 1.2f, 260f);
        // The boxes face the way the camera looks along the ground (looking straight up or down they keep their last heading).
        Vector3 flat = new Vector3(fwd.x, 0f, fwd.z);
        if (flat.sqrMagnitude > 0.04f) heading = Quaternion.LookRotation(flat.normalized, Vector3.up);
        Vector3 ahead = heading * Vector3.forward;
        near.Ps.transform.SetPositionAndRotation(eye + ahead * 11f + Vector3.up * 2f + lead * 0.15f, heading);
        mid.Ps.transform.SetPositionAndRotation(eye + ahead * 40f + Vector3.up * 4f + lead * 0.5f, heading);
        veil.Ps.transform.SetPositionAndRotation(eye + ahead * 110f + Vector3.up * 10f, heading);
        if (embers != null) embers.Ps.transform.SetPositionAndRotation(eye + ahead * 32f + Vector3.up * 3f + lead * 0.3f, heading);

        // Never straight down: a minimum drift keeps the ash visibly wind-blown.
        Vector3 wind = Vector3.ClampMagnitude(input.Wind, 14f);
        if (wind.sqrMagnitude < 9f) wind = new Vector3(3f, 0f, 1.2f);

        // Flakes are lit by what is left of the day, but the exposure of the whole frame falls with the ash, so they are held a little
        // brighter than the ground: bright flakes against murky air is how the fall reads at all.
        float light = Mathf.Lerp(0.65f, 1.25f, Mathf.Clamp01(input.Light)) + 0.12f * input.Dark;
        float cosSun = Vector3.Dot(fwd, input.ToSun);
        float forward = Sa74Ash.ForwardGain(cosSun, input.SunVisible);
        // The fire's light warms the flakes; it never turns them orange, only the embers glow.
        Color warm = Color.Lerp(Color.white, new Color(1f, 0.74f, 0.54f), Mathf.Clamp01(input.Fire) * 0.45f);
        Color litAsh = Scale(new Color(0.86f, 0.83f, 0.78f), warm, light * forward);
        // Each flake draws a colour between the two: ash and soot, so some are always lighter or darker than whatever they fly against.
        Color darkAsh = Scale(new Color(0.42f, 0.40f, 0.37f), warm, light * (0.65f + 0.35f * forward));

        Drive(near, intensity * 60f * pScale, 1f, lifeScale, wind, 0.55f, 1.15f, 1.9f, 0.26f,
            new ParticleSystem.MinMaxGradient(WithAlpha(darkAsh, 0.28f), WithAlpha(litAsh, 0.50f)));
        Drive(mid, intensity * 680f * pScale * fast, 1f, lifeScale, wind, 0.8f, 1.8f, 1.6f, 0.30f,
            new ParticleSystem.MinMaxGradient(WithAlpha(darkAsh, 0.80f), WithAlpha(litAsh, 1.00f)));
        Color dust = Scale(new Color(0.46f, 0.41f, 0.35f), warm, light * (0.7f + 0.3f * forward));
        Drive(veil, intensity * 4.5f * pScale, 1f, 1f, wind * 0.8f, 0.15f, 0.5f, 0.55f, 0.07f,
            new ParticleSystem.MinMaxGradient(WithAlpha(dust, 0.020f), WithAlpha(dust, 0.050f)));

        if (embers != null)
        {
            float fire = Mathf.Clamp01(input.Fire);
            Drive(embers, fire * intensity * 14f * pScale, 1f, lifeScale, wind, -0.35f, 0.95f, 2.3f, 0.38f,
                new ParticleSystem.MinMaxGradient(new Color(2.4f, 0.8f, 0.2f, 0.55f), new Color(3.2f, 1.25f, 0.34f, 0.95f)));
        }
    }

    internal void Dispose()
    {
        if (root != null) Object.Destroy(root);
        if (flakeMaterial != null) Object.Destroy(flakeMaterial);
        if (flakeSheet != null) Object.Destroy(flakeSheet);
        root = null;
        flakeMaterial = null;
        flakeSheet = null;
        near = mid = veil = embers = null;
        hasEye = false;
        eyeVelocity = Vector3.zero;
        heading = Quaternion.identity;
    }

    private static void Drive(Layer layer, float rate, float rateScale, float lifeScale, Vector3 wind, float fallMin, float fallMax,
        float noiseStrength, float noiseFrequency, ParticleSystem.MinMaxGradient color)
    {
        if (layer == null || layer.Ps == null) return;
        layer.Emission.rateOverTimeMultiplier = rate * rateScale;
        layer.Main.startColor = color;
        layer.Main.startLifetime = new ParticleSystem.MinMaxCurve(layer.LifeMin * lifeScale, layer.LifeMax * lifeScale);
        layer.Velocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.8f, wind.x * 1.2f);
        layer.Velocity.y = new ParticleSystem.MinMaxCurve(-fallMax, -fallMin);
        layer.Velocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.8f, wind.z * 1.2f);
        layer.Noise.strength = new ParticleSystem.MinMaxCurve(noiseStrength);
        layer.Noise.frequency = noiseFrequency;
        if (rate > 0.001f)
        {
            if (!layer.Ps.isPlaying) layer.Ps.Play();
        }
        else if (layer.Ps.isPlaying && layer.Ps.particleCount == 0)
        {
            layer.Ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    // flakeFrames: 0 for a layer that is not made of flakes; otherwise the share of the flake sheet its particles pick from (0.5 = the
    // first two, soft shapes only; 1 = all four).
    private Layer MakeLayer(string layerName, Material material, int maxParticles, float lifeMin, float lifeMax, float sizeMin, float sizeMax,
        Vector3 box, float maxViewportSize, float flakeFrames)
    {
        bool flakes = flakeFrames > 0f;
        var host = new GameObject(layerName);
        host.transform.SetParent(root.transform, false);
        ParticleSystem ps = host.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.playOnAwake = false;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
        main.startSpeed = 0f;
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = Color.white;
        main.maxParticles = maxParticles;
        main.gravityModifier = 0f;
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;

        var emission = ps.emission;
        emission.enabled = true;
        emission.rateOverTime = 1f;
        emission.rateOverTimeMultiplier = 0f;

        var shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = box;

        var velocity = ps.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        var zero = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.x = zero;
        velocity.y = zero;
        velocity.z = zero;
        velocity.orbitalX = zero;
        velocity.orbitalY = zero;
        velocity.orbitalZ = zero;
        velocity.radial = zero;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 1.5f;
        noise.frequency = 0.3f;
        noise.scrollSpeed = 0.3f;
        noise.octaveCount = 2;
        noise.quality = ParticleSystemNoiseQuality.Low;
        noise.damping = true;

        if (flakes)
        {
            // They tumble as they fall.
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.z = new ParticleSystem.MinMaxCurve(-1.3f, 1.3f);

            // Four flake shapes in one sheet, picked per particle.
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.mode = ParticleSystemAnimationMode.Grid;
            sheet.numTilesX = 2;
            sheet.numTilesY = 2;
            sheet.animation = ParticleSystemAnimationType.WholeSheet;
            sheet.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0f, flakeFrames * 0.999f);
            sheet.cycleCount = 1;
        }

        var fade = ps.colorOverLifetime;
        fade.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.14f), new GradientAlphaKey(1f, 0.70f), new GradientAlphaKey(0f, 1f) });
        fade.color = gradient;

        var renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.alignment = ParticleSystemRenderSpace.View;
        renderer.maxParticleSize = maxViewportSize;
        // A distant flake is a speck, never nothing: without a floor the far fall shrinks below a pixel and aliases away.
        if (flakes) renderer.minParticleSize = 0.0030f;
        renderer.sortMode = ParticleSystemSortMode.Distance;

        var layer = new Layer { Ps = ps, Main = main, Emission = emission, Velocity = velocity, Noise = noise, LifeMin = lifeMin, LifeMax = lifeMax };
        return layer;
    }

    private static Color Scale(Color c, Color tint, float gain) =>
        new Color(c.r * tint.r * gain, c.g * tint.g * gain, c.b * tint.b * gain, 1f);

    private static Color WithAlpha(Color c, float alpha) => new Color(c.r, c.g, c.b, alpha);

    private static Material MakeFlakeMaterial(Shader shader, Texture2D sheet)
    {
        var m = new Material(shader) { name = "SA-74N ash flake", hideFlags = HideFlags.HideAndDontSave };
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
        if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, sheet);
        if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, sheet);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, Color.white);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, Color.white);
        return m;
    }

    private static void Set(Material m, int id, float value)
    {
        if (m.HasProperty(id)) m.SetFloat(id, value);
    }

    // 2 x 2 cells of 64 px, the shapes of Sa74Ash.FlakeAlpha: a soft disc and a clump of three (out-of-focus dust, the only two the
    // foreground layer draws), then a ragged flake and a thin sliver. Each is zero before its cell's border, so the mip chain only
    // ever blurs them together and no quad shows its edge.
    private static Texture2D BuildFlakeSheet()
    {
        const int cell = 64, size = cell * 2;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "SA-74N ash flakes",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        var pixels = new Color32[size * size];
        for (int c = 0; c < 4; c++)
        {
            int ox = (c % 2) * cell, oy = (c / 2) * cell;
            for (int y = 0; y < cell; y++)
            {
                for (int x = 0; x < cell; x++)
                {
                    float u = (x + 0.5f) / cell * 2f - 1f, v = (y + 0.5f) / cell * 2f - 1f;
                    float a = Sa74Ash.FlakeAlpha(c, u, v);
                    float grain = 0.80f + 0.20f * Mathf.PerlinNoise(c * 7.3f + x * 0.21f, y * 0.21f);
                    float shade = 0.88f + 0.12f * Mathf.PerlinNoise(31f + x * 0.13f, c * 3.1f + y * 0.13f);
                    byte g = (byte)(Mathf.Clamp01(shade) * 255f);
                    pixels[(oy + y) * size + ox + x] = new Color32(g, g, g, (byte)(Mathf.Clamp01(a * grain) * 255f));
                }
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return tex;
    }
}
