using System.Collections.Generic;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.World.Domain;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Features.World.Visuals;

/// <summary>
/// Draws the nearest tornado: one mesh of a funnel and the skirt of dust or spray at its foot, shaped and turned by
/// Boscali/Tornado on the GPU.
/// </summary>
internal sealed class TornadoVisuals : IClientEffect
{
    private const float Range = 60000f;
    private const int Around = 48, Up = 56, SkirtUp = 10;
    private static readonly int ShapeId = Shader.PropertyToID("_Shape");
    private static readonly int StateId = Shader.PropertyToID("_State");
    private static readonly int LeanId = Shader.PropertyToID("_Lean");
    private static readonly int SunDirId = Shader.PropertyToID("_SunDir");
    private static readonly int FootColourId = Shader.PropertyToID("_FootColor");
    private static readonly int FlashId = Shader.PropertyToID("_Flash");
    private static readonly int RainId = Shader.PropertyToID("_Rain");
    private static readonly Color Dust = new Color(0.36f, 0.29f, 0.21f), Spray = new Color(0.72f, 0.77f, 0.8f);

    private readonly StormCell[] storms = new StormCell[8];
    private GameObject root;
    private MeshRenderer renderer;
    private Mesh mesh;
    private Material material;
    private float nextProbe, cloudBase, ground;
    private bool water, failed;

    public string EffectId => "Tornado";
    internal bool Active { get; private set; }
    internal Tornado Current { get; private set; }

    /// <summary>How hard its wind blows at the camera: 0 beyond a couple of kilometres, 1 in the funnel.</summary>
    internal float Wind01 { get; private set; }

    internal void Tick(WeatherField field, float time, Camera camera, Vector3 wind, Vector3 sunDirection, Color sun, Vector4 flash, float rain)
    {
        if (field == null || !field.IsBuilt || camera == null || !TryNearest(field, time, camera, out Tornado t) || !Ensure())
        {
            Hide();
            return;
        }
        if (!Active || Time.unscaledTime >= nextProbe)
        {
            nextProbe = Time.unscaledTime + 1f;
            Probe(field, t, !Active);
        }
        Current = t;
        Active = true;

        float tall = Mathf.Max(200f, cloudBase - ground);
        Vector3 foot = new GlobalPosition(t.X, ground, t.Z).ToLocalPosition();
        root.transform.position = foot;
        Vector3 off = camera.transform.position - foot;
        float reach = Mathf.Clamp01(off.y / tall), away = new Vector2(off.x, off.z).magnitude;
        float near = 1f - Mathf.InverseLerp(Mathf.Lerp(t.FootRadius, t.TopRadius, reach * reach), 2600f, away);
        Wind01 = off.y < tall && reach >= t.Tip ? near * near * t.Grown : 0f;

        Color fog = RenderSettings.fogColor;
        Color ambient = RenderSettings.ambientSkyColor * (RenderSettings.ambientIntensity * 0.45f) + fog * 0.35f;
        material.SetVector(ShapeId, new Vector4(t.FootRadius, t.TopRadius, tall * 1.18f, t.Seed));
        material.SetVector(StateId, new Vector4(t.Tip, t.Debris, t.Grown, time % 3600f));
        material.SetVector(LeanId, new Vector4(wind.x, 0f, wind.z, 0f) * 14f);
        material.SetVector(SunDirId, sunDirection);
        material.SetColor(ShaderIds.SunColor, sun);
        material.SetColor(ShaderIds.Ambient, ambient);
        material.SetColor(FootColourId, water ? Spray : Dust);
        Vector3 flashLocal = new GlobalPosition(flash.x, flash.y, flash.z).ToLocalPosition();
        material.SetVector(FlashId, new Vector4(flashLocal.x, flashLocal.y, flashLocal.z, flash.w));
        material.SetFloat(RainId, rain);
        if (!renderer.enabled) renderer.enabled = true;
    }

    private bool TryNearest(WeatherField field, float time, Camera camera, out Tornado tornado)
    {
        tornado = default;
        GlobalPosition at = camera.transform.GlobalPosition();
        int count = field.NearestStorms(at.x, at.z, Range, storms);
        WeatherMath.HeadingToVector(field.PrevailingHeading, out float downX, out float downZ);
        for (int i = 0; i < count; i++)
            if (Tornadoes.TryCell(storms[i], field.Frame, downX, downZ, time, out tornado)) return true;
        return false;
    }

    // The cloud's base over it and the ground under it, eased so a hill or a map tile that loads never makes it jump.
    private void Probe(WeatherField field, in Tornado t, bool snap)
    {
        float wantBase = field.Sample(t.X, t.Z).CloudBase, wantGround = 0f;
        Vector3 high = new GlobalPosition(t.X, wantBase, t.Z).ToLocalPosition();
        water = !Physics.Raycast(high, Vector3.down, out RaycastHit hit, wantBase, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore);
        if (!water)
        {
            wantGround = Mathf.Max(0f, hit.point.GlobalY());
            water = wantGround < 1f;
        }
        cloudBase = snap ? wantBase : Mathf.Lerp(cloudBase, wantBase, 0.25f);
        ground = snap ? wantGround : Mathf.Lerp(ground, wantGround, 0.35f);
    }

    private bool Ensure()
    {
        if (root != null) return true;
        if (failed) return false;
        Shader shader = CanopyShaderBundle.GetTornadoShader();
        if (shader == null) { failed = true; return false; }
        // After the water, which hides what is drawn before it. shortcut: smoke nearer than the tornado is drawn under it, upgrade when that is seen.
        material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 3001 };
        mesh = Build();
        root = new GameObject("BoscaliTornado") { hideFlags = HideFlags.DontSave };
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        renderer = root.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.enabled = false;
        return true;
    }

    // Vertices carry (turn 0..1, height 0..1, 0 = funnel / 1 = skirt); the shader makes the shape.
    private static Mesh Build()
    {
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        Tube(vertices, triangles, Up, 0f);
        Tube(vertices, triangles, SkirtUp, 1f);
        var built = new Mesh { name = "BoscaliTornado", hideFlags = HideFlags.HideAndDontSave };
        built.SetVertices(vertices);
        built.SetTriangles(triangles, 0, false);
        built.bounds = new Bounds(new Vector3(0f, 1500f, 0f), new Vector3(5000f, 5000f, 5000f));
        built.UploadMeshData(true);
        return built;
    }

    private static void Tube(List<Vector3> vertices, List<int> triangles, int rows, float part)
    {
        int first = vertices.Count;
        for (int y = 0; y <= rows; y++)
        for (int x = 0; x <= Around; x++)
        {
            vertices.Add(new Vector3(x / (float)Around, y / (float)rows, part));
            if (x == Around || y == rows) continue;
            int a = first + y * (Around + 1) + x, b = a + Around + 1;
            triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
            triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
        }
    }

    private void Hide()
    {
        Active = false;
        Wind01 = 0f;
        if (renderer != null && renderer.enabled) renderer.enabled = false;
    }

    public void ReleaseFx()
    {
        Hide();
        if (root != null) Object.Destroy(root);
        if (mesh != null) Object.Destroy(mesh);
        if (material != null) Object.Destroy(material);
        root = null; renderer = null; mesh = null; material = null;
        failed = false;
    }

    public void DescribeFx(IDictionary<string, object> state)
    {
        state["fx.tornado.active"] = Active;
        state["fx.tornado.x"] = Current.X;
        state["fx.tornado.z"] = Current.Z;
        state["fx.tornado.base"] = cloudBase;
        state["fx.tornado.ground"] = ground;
        state["fx.tornado.grown"] = Current.Grown;
        state["fx.tornado.wind"] = Wind01;
    }
}
