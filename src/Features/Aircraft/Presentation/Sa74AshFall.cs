using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Airframes.Domain;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal readonly struct Sa74AshInput
{
    public readonly Vector3 Wind;       // m/s
    public readonly float Intensity;    // 0..1, Sa74Ash.LocalFall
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

// One tile of billboard seeds. The shader draws the nearest periodic copy of each seed, moving with the
// air in Datum coordinates. The camera only selects the tile and the draw distance, never the trajectory.
internal sealed class Sa74AshFall
{
    private static readonly int DriftId = Shader.PropertyToID("_AshDrift");
    private static readonly int LightId = Shader.PropertyToID("_AshLight");
    private static readonly int DarkId = Shader.PropertyToID("_AshDark");
    private static readonly int FieldId = Shader.PropertyToID("_AshField");
    private static readonly int CamVelId = Shader.PropertyToID("_AshCamVel");

    private GameObject root;
    private MeshRenderer renderer;
    private Mesh mesh;
    private Texture2D flakeSheet;
    private Material material;
    private Vector3 drift;
    private GlobalPosition prevEye;
    private Vector3 camVelSmoothed;
    private bool hasPrevEye;
    private bool shaderMissing;

    private bool Build()
    {
        if (shaderMissing) return false;
        Shader shader = AssetStore.Shader("BoscaliSummer.Vanguard.sa74n-vfx.bundle", "Boscali/Sa74Ash");
        if (!MaterialPool.IsUsable(shader))
        {
            shaderMissing = true;
            return false;
        }

        flakeSheet = BuildFlakeSheet();
        material = new Material(shader) { name = "SA-74N drifting ash", hideFlags = HideFlags.HideAndDontSave };
        material.SetTexture(ShaderIds.MainTex, flakeSheet);
        mesh = BuildSeeds(Mathf.RoundToInt(4096f * FxBus.Scales.Particles));
        root = new GameObject("SA-74N fallout");
        root.transform.SetParent(Datum.origin, false);
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = root.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.allowOcclusionWhenDynamic = false;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        return true;
    }

    internal void Hide()
    {
        hasPrevEye = false;
        camVelSmoothed = Vector3.zero;
        if (renderer != null && renderer.enabled) renderer.enabled = false;
    }

    internal void Tick(Camera camera, in Sa74AshInput input)
    {
        if (root == null && !Build()) return;
        if (!renderer.enabled) renderer.enabled = true;
        GlobalPosition eye = camera.transform.position.ToGlobalPosition();
        Vector3 tile = new Vector3(Sa74Ash.TileOrigin(eye.x), Sa74Ash.TileOrigin(eye.y), Sa74Ash.TileOrigin(eye.z));
        if (root.transform.localPosition != tile) root.transform.localPosition = tile;

        // Track smoothed camera velocity for subtle canopy-airspeed ash/ember parallax streak (reset on teleports).
        float dt = Time.deltaTime;
        if (hasPrevEye && dt > 1e-4f)
        {
            Vector3 step = new Vector3(eye.x - prevEye.x, eye.y - prevEye.y, eye.z - prevEye.z);
            if (step.sqrMagnitude > 500f * 500f)
                camVelSmoothed = Vector3.zero;
            else
            {
                Vector3 instVel = Vector3.ClampMagnitude(step / dt, 420f);
                camVelSmoothed = Vector3.Lerp(camVelSmoothed, instVel, 1f - Mathf.Exp(-dt * 8f));
            }
        }
        prevEye = eye;
        hasPrevEye = true;

        // Integrate wind rather than multiplying the current weather by the age of the effect.
        drift += Vector3.ClampMagnitude(input.Wind, 22f) * dt;
        drift.x = Mathf.Repeat(drift.x, Sa74Ash.TileSize);
        drift.y = Mathf.Repeat(drift.y, Sa74Ash.TileSize);
        drift.z = Mathf.Repeat(drift.z, Sa74Ash.TileSize);
        float intensity = input.Intensity * Sa74Ash.Gust(Time.time);
        float light = Mathf.Lerp(.68f, 1.32f, Mathf.Clamp01(input.Light)) + .14f * input.Dark;
        float scatter = Sa74Ash.ForwardGain(Vector3.Dot(camera.transform.forward, input.ToSun), input.SunVisible);
        Color warm = Color.Lerp(Color.white, new Color(1f, .76f, .52f), input.Fire * .48f);
        material.SetVector(DriftId, drift);
        material.SetVector(FieldId, new Vector4(Sa74Ash.TileSize, Mathf.Repeat(Time.time, 256f) / 256f, intensity, input.Fire));
        material.SetVector(LightId, new Color(.88f, .86f, .83f) * warm * (light * scatter));
        material.SetVector(DarkId, new Color(.18f, .17f, .18f) * warm * (light * (.62f + .38f * scatter)));
        if (material.HasProperty(CamVelId)) material.SetVector(CamVelId, camVelSmoothed);
    }

    internal void Dispose()
    {
        if (root != null) Object.Destroy(root);
        if (mesh != null) Object.Destroy(mesh);
        if (material != null) Object.Destroy(material);
        if (flakeSheet != null) Object.Destroy(flakeSheet);
        root = null;
        renderer = null;
        mesh = null;
        material = null;
        flakeSheet = null;
        hasPrevEye = false;
        camVelSmoothed = Vector3.zero;
    }

    private static Mesh BuildSeeds(int count)
    {
        var positions = new Vector3[count * 4];
        var corners = new Vector2[positions.Length];
        var seeds = new Color32[positions.Length];
        var indices = new int[count * 6];
        for (int i = 0; i < count; i++)
        {
            uint h = Deterministic.Hash(74, i, 0);
            var seed = new Color32((byte)h, (byte)(h >> 8), (byte)(h >> 16), (byte)(h >> 24));
            var position = new Vector3(Deterministic.UnitFloat(Deterministic.Hash(74, i, 1)),
                Deterministic.UnitFloat(Deterministic.Hash(74, i, 2)), Deterministic.UnitFloat(Deterministic.Hash(74, i, 3)));
            int v = i * 4, k = i * 6;
            for (int j = 0; j < 4; j++)
            {
                positions[v + j] = position;
                corners[v + j] = new Vector2(j & 1, j >> 1);
                seeds[v + j] = seed;
            }
            indices[k] = v; indices[k + 1] = v + 2; indices[k + 2] = v + 1;
            indices[k + 3] = v + 1; indices[k + 4] = v + 2; indices[k + 5] = v + 3;
        }
        var result = new Mesh
        {
            name = "SA-74N ash seeds", hideFlags = HideFlags.HideAndDontSave,
            vertices = positions, uv = corners, colors32 = seeds, triangles = indices,
            // Eye and visible particles can each lie half a tile away from their respective centres.
            bounds = new Bounds(Vector3.zero, Vector3.one * (2f * Sa74Ash.TileSize))
        };
        result.UploadMeshData(true);
        return result;
    }

    // 2 x 2 cells of 64 px, the shapes of Sa74Ash.FlakeAlpha: a soft disc and a clump of three, then a ragged flake and a thin sliver. Each is zero before its cell's border, so the mip chain only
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
