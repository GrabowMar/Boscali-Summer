using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

internal sealed class HellPortal
{
    private const int GridSide = 25;
    private static readonly List<HellPortal> Open = new List<HellPortal>();
    private static readonly int ExtentScaleId = Shader.PropertyToID("_ExtentScale");
    private static readonly int GroundMeshId = Shader.PropertyToID("_GroundMesh");

    public readonly GameObject Root;
    public readonly float Radius;
    private readonly Material material;
    private readonly Mesh surfaceMesh;
    private readonly List<ParticleSystem> effects = new List<ParticleSystem>(3);
    private static Gradient ashColour, emberColour, waveColour;

    public float Scale { get; private set; } = 1f;
    internal bool IsDimensionExit { get; set; }
    internal int ParticleBudget { get; private set; }
    internal int EffectSystems => effects.Count;

    private HellPortal(Vector3 worldPos, Quaternion facing, float radius)
    {
        Radius = Mathf.Max(10f, radius);
        Root = new GameObject("HellPortal");
        if (Datum.origin != null) Root.transform.SetParent(Datum.origin, true);
        Root.transform.SetPositionAndRotation(worldPos, facing);

        Shader shader = SpookAssets.HellPortal;
        if (shader != null)
        {
            var disc = new GameObject("Abyss");
            disc.transform.SetParent(Root.transform, false);
            surfaceMesh = BuildSurface();
            disc.AddComponent<MeshFilter>().sharedMesh = surfaceMesh;
            material = new Material(shader) { name = "BoscaliSummer.HellPortal" };
            if (material.HasProperty(GroundMeshId)) material.SetFloat(GroundMeshId, 1f);
            if (material.HasProperty(ExtentScaleId)) material.SetFloat(ExtentScaleId, 1f);
            MeshRenderer r = disc.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        BuildCrown();

        try
        {
            AshColumn();
            RisingEmbers();
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] hell rift atmosphere: " + e.Message); }
    }

    public void SetScale(float scale)
    {
        if (Root == null) return;
        Scale = Mathf.Clamp(scale, 1f, HellRules.MaxGateScale);
        Root.transform.localScale = Vector3.one * Scale;
    }

    private Mesh BuildSurface()
    {
        var vertices = new Vector3[GridSide * GridSide];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[(GridSide - 1) * (GridSide - 1) * 6];
        for (int z = 0; z < GridSide; z++)
            for (int x = 0; x < GridSide; x++)
            {
                int i = z * GridSide + x;
                float u = x / (float)(GridSide - 1);
                float v = z / (float)(GridSide - 1);
                uv[i] = new Vector2(u, v);

                float nx = u * 2f - 1f;
                float nz = v * 2f - 1f;
                float rNorm = Mathf.Sqrt(nx * nx + nz * nz);
                Vector3 world = Root.transform.TransformPoint(new Vector3(nx * Radius, 0f, nz * Radius));
                Vector3 from = new Vector3(world.x, Root.transform.position.y + 750f, world.z);
                float groundY = SampleSurface(from, out float hitY) ? hitY + 0.6f : Root.transform.position.y - 2.5f;
                float skirt = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.84f, 1f, rNorm)) * 12f;
                world.y = groundY - skirt;
                vertices[i] = Root.transform.InverseTransformPoint(world);

                if (x == GridSide - 1 || z == GridSide - 1) continue;
                int t = (z * (GridSide - 1) + x) * 6;
                triangles[t] = i;
                triangles[t + 1] = i + GridSide;
                triangles[t + 2] = i + 1;
                triangles[t + 3] = i + 1;
                triangles[t + 4] = i + GridSide;
                triangles[t + 5] = i + GridSide + 1;
            }
        var mesh = new Mesh { name = "HellRiftVortexDisc", vertices = vertices, uv = uv, triangles = triangles };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private void BuildCrown()
    {
        Mesh crownMesh = SpookAssets.Mesh("hell_gate_ring");
        if (crownMesh == null) return;
        var crown = new GameObject("GateCrown", typeof(MeshFilter), typeof(MeshRenderer));
        crown.transform.SetParent(Root.transform, false);
        crown.transform.localPosition = new Vector3(0f, -0.5f, 0f);
        crown.transform.localScale = Vector3.one * Radius;
        crown.GetComponent<MeshFilter>().sharedMesh = crownMesh;
        MeshRenderer r = crown.GetComponent<MeshRenderer>();
        r.sharedMaterials = crownMesh.subMeshCount <= 2 ? SpookAssets.MatterMaterials2 : SpookAssets.MatterMaterials;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = true;
    }

    private static bool SampleSurface(Vector3 from, out float y)
    {
        y = 0f;
        for (int i = 0; i < 6 && Physics.Raycast(from, Vector3.down, out RaycastHit hit, 1800f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore); i++)
        {
            if (hit.collider != null &&
                (HellDimension.IsSurface(hit.collider) || GameAssets.i == null || hit.collider.sharedMaterial == GameAssets.i.terrainMaterial))
            {
                y = hit.point.y;
                return true;
            }
            from = hit.point + Vector3.down * 0.05f;
        }
        return false;
    }

    public void Shockwave()
    {
        if (Root == null || Datum.origin == null) return;
        ParticleSystem ps = RadGhostLook.NewEmbers("HellRiftShockwave", Datum.origin, 1f, 72, WaveColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetPositionAndRotation(Root.transform.position + Vector3.up * 4f, Quaternion.Euler(-90f, 0f, 0f));
        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.0f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(2.8f, 5.8f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * Scale * 0.85f;
        shape.radiusThickness = 0.08f;
        ParticleSystem.VelocityOverLifetimeModule expand = ps.velocityOverLifetime;
        expand.space = ParticleSystemSimulationSpace.Local;
        expand.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        expand.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        expand.z = new ParticleSystem.MinMaxCurve(6f, 14f);
        expand.radial = new ParticleSystem.MinMaxCurve(45f, 85f);
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(4, Mathf.RoundToInt(48f * FxBus.Scales.Particles))) });
        ps.GetComponent<ParticleSystemRenderer>().minParticleSize = 0.002f;
        ps.gameObject.SetActive(true);
        ps.Play();
        Object.Destroy(ps.gameObject, 3.5f);
    }

    public bool Alive => Root != null;

    public static HellPortal Spawn(Vector3 worldPos, Quaternion facing, float radius = 145f)
    {
        var portal = new HellPortal(worldPos, facing, radius);
        Open.Add(portal);
        return portal;
    }

    public void Close(bool playFx = true)
    {
        if (playFx && Root != null && Application.isPlaying) Shockwave();
        if (material != null) Object.Destroy(material);
        if (surfaceMesh != null) Object.Destroy(surfaceMesh);
        if (Root != null) Object.Destroy(Root);
        Open.Remove(this);
    }

    public static void CloseAll(bool playFx = false)
    {
        for (int i = Open.Count - 1; i >= 0; i--) Open[i].Close(playFx);
    }

    public static int Count => Open.Count;
    public static IReadOnlyList<HellPortal> All => Open;
    public static HellPortal First => Open.Count > 0 ? Open[0] : null;

    private void AshColumn()
    {
        Material puff = SmokeFx.Puff;
        if (puff == null) return;
        ParticleSystem ps = RadGhostLook.NewEmbers("HellRiftAshColumn", Root.transform, 1f, 96, AshColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetLocalPositionAndRotation(Vector3.up * 6f, Quaternion.Euler(-90f, 0f, 0f));
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
        main.startSize = new ParticleSystem.MinMaxCurve(7f, 18f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * 0.72f;
        shape.radiusThickness = 0.35f;
        ParticleSystem.VelocityOverLifetimeModule rise = ps.velocityOverLifetime;
        rise.space = ParticleSystemSimulationSpace.Local;
        rise.x = new ParticleSystem.MinMaxCurve(-2f, 2f);
        rise.y = new ParticleSystem.MinMaxCurve(-2f, 2f);
        rise.z = new ParticleSystem.MinMaxCurve(18f, 36f);
        rise.radial = new ParticleSystem.MinMaxCurve(-6f, 2f);
        ParticleSystem.NoiseModule noise = ps.noise;
        noise.strength = 2.5f;
        ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
        renderer.sharedMaterial = puff;
        renderer.minParticleSize = 0.002f;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 12f * FxBus.Scales.Particles;
        ps.gameObject.SetActive(true);
        ps.Play();
        effects.Add(ps);
        ParticleBudget += main.maxParticles;
    }

    private void RisingEmbers()
    {
        ParticleSystem ps = RadGhostLook.NewEmbers("HellRiftEmbers", Root.transform, 1f, 96, EmberColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetLocalPositionAndRotation(Vector3.up * 4f, Quaternion.Euler(-90f, 0f, 0f));
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.4f, 3.6f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * 0.78f;
        shape.radiusThickness = 0.3f;
        ParticleSystem.VelocityOverLifetimeModule rise = ps.velocityOverLifetime;
        rise.space = ParticleSystemSimulationSpace.Local;
        rise.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rise.y = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rise.z = new ParticleSystem.MinMaxCurve(24f, 52f);
        rise.radial = new ParticleSystem.MinMaxCurve(-8f, -2f);
        ParticleSystem.NoiseModule noise = ps.noise;
        noise.strength = 3f;
        ps.GetComponent<ParticleSystemRenderer>().minParticleSize = 0.002f;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 16f * FxBus.Scales.Particles;
        ps.gameObject.SetActive(true);
        ps.Play();
        effects.Add(ps);
        ParticleBudget += main.maxParticles;
    }

    private static Gradient AshColour => ashColour ?? (ashColour = DustGradient(new Color(.14f, .10f, .09f), .45f));
    private static Gradient EmberColour => emberColour ?? (emberColour = DustGradient(new Color(1.1f, .32f, .06f), .85f));
    private static Gradient WaveColour => waveColour ?? (waveColour = DustGradient(new Color(1.3f, .52f, .10f), .90f));

    private static Gradient DustGradient(Color color, float alpha)
    {
        var gradient = new Gradient();
        gradient.SetKeys(new[] { new GradientColorKey(color, 0f), new GradientColorKey(color * .35f, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha, .18f), new GradientAlphaKey(0f, 1f) });
        return gradient;
    }
}
