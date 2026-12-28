using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The visible hellgate on the ground: swirling disc fitted to the terrain, stone crown, ash and embers, a shockwave, and
/// growth with each wave.
/// </summary>
internal sealed class HellPortal
{
    private const int GridSide = 25;
    private static readonly List<HellPortal> Open = new List<HellPortal>();
    private static readonly int ExtentScaleId = Shader.PropertyToID("_ExtentScale");
    private static readonly int GroundMeshId = Shader.PropertyToID("_GroundMesh");

    public readonly GameObject Root;
    public readonly float Radius;
    private readonly Transform rim;
    private readonly Material material;
    private readonly Mesh surfaceMesh;
    private readonly List<ParticleSystem> effects = new List<ParticleSystem>(3);
    private static Gradient ashColour, emberColour, waveColour;

    public float Scale { get; private set; } = 1f;
    internal int ParticleBudget { get; private set; }
    internal int EffectSystems => effects.Count;

    private HellPortal(Vector3 worldPos, Quaternion facing, float radius)
    {
        Radius = Mathf.Max(10f, radius);
        Root = new GameObject("HellPortal");
        if (Datum.origin != null) Root.transform.SetParent(Datum.origin, true);
        Root.transform.SetPositionAndRotation(worldPos, facing);
        rim = new GameObject("Rift Lip").transform;
        rim.SetParent(Root.transform, false);

        Shader shader = SpookAssets.HellPortal;
        if (shader != null)
        {
            var disc = new GameObject("Abyss");
            disc.transform.SetParent(Root.transform, false);
            surfaceMesh = new Mesh { name = "HellRiftVortexDisc" };
            BuildSurface();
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
        float next = Mathf.Clamp(scale, 1f, HellRules.MaxGateScale);
        if (!float.IsFinite(next) || Mathf.Approximately(next, Scale)) return;
        Scale = next;
        Root.transform.localScale = Vector3.one * Scale;
        // Re-sample only when a wave expands the gate. Scaling the original heights
        // would also scale the slope and the clearance above the canopy.
        if (surfaceMesh != null) BuildSurface();
    }

    private void BuildSurface()
    {
        var vertices = new Vector3[GridSide * GridSide];
        var uv = new Vector2[vertices.Length];
        var triangles = new int[(GridSide - 1) * (GridSide - 1) * 6];
        const int half = GridSide / 2;
        float baseY = Root.transform.position.y;
        float high = baseY - 3f;
        for (int z = 0; z < GridSide; z++)
            for (int x = 0; x < GridSide; x++)
            {
                int i = z * GridSide + x;
                // Map each square loop of the grid onto a circle. The last two loops
                // support the crown and bury its outer wall in the sampled hillside.
                Vector2 direction = new Vector2(x - half, z - half).normalized;
                int loop = Mathf.Max(Mathf.Abs(x - half), Mathf.Abs(z - half));
                float radial = loop / (float)half;
                float textureRadius = radial;
                if (loop == half)
                {
                    float crag = Mathf.PerlinNoise(13f + direction.x * 11f, 9f + direction.y * 11f);
                    radial = 1.02f + .23f * crag;
                }
                else if (loop == half - 1)
                {
                    radial = .99f;
                    textureRadius = .865f;
                }
                uv[i] = Vector2.one * .5f + direction * (.5f * textureRadius);
                Vector3 local = new Vector3(direction.x, 0f, direction.y) * (Radius * radial);
                Vector3 from = Root.transform.TransformPoint(local) + Vector3.up * 750f;
                float groundY = SampleSurface(from, out float hitY) ? hitY : baseY - 3f;
                if (loop == half) local.y = (groundY - baseY - 8f) / Scale;
                else
                {
                    high = Mathf.Max(high, groundY);
                    local.y = -7f * (1f - Mathf.SmoothStep(0f, 1f, radial / .8f)) / Scale;
                }
                vertices[i] = local;

                if (x == GridSide - 1 || z == GridSide - 1) continue;
                int t = (z * (GridSide - 1) + x) * 6;
                triangles[t] = i;
                triangles[t + 1] = i + GridSide;
                triangles[t + 2] = i + 1;
                triangles[t + 3] = i + 1;
                triangles[t + 4] = i + GridSide;
                triangles[t + 5] = i + GridSide + 1;
            }
        // Level the opening over treetops and recess the throat. Keep the visual lip
        // within the existing entry cylinder even if a wave reaches a steep cliff.
        float lift = Mathf.Min(high - baseY + 28f, HellRules.EntryHeight * .6f);
        rim.localPosition = Vector3.up * (lift / Scale);
        for (int z = 1; z < GridSide - 1; z++)
            for (int x = 1; x < GridSide - 1; x++)
                vertices[z * GridSide + x].y += lift / Scale;
        surfaceMesh.vertices = vertices;
        surfaceMesh.uv = uv;
        surfaceMesh.triangles = triangles;
        surfaceMesh.RecalculateNormals();
        surfaceMesh.RecalculateBounds();
    }

    private void BuildCrown()
    {
        Mesh crownMesh = SpookAssets.Mesh("hell_gate_ring");
        if (crownMesh == null) return;
        var crown = new GameObject("GateCrown", typeof(MeshFilter), typeof(MeshRenderer));
        crown.transform.SetParent(rim, false);
        crown.transform.localScale = new Vector3(1f, 1.45f, 1f) * Radius;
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
        ps.transform.SetPositionAndRotation(rim.position + Vector3.up * 4f, Quaternion.Euler(-90f, 0f, 0f));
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

    public static HellPortal Spawn(Vector3 worldPos, Quaternion facing, float radius = HellRules.PortalRadius)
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

    private void AshColumn()
    {
        Material puff = SmokeFx.Puff;
        if (puff == null) return;
        ParticleSystem ps = RadGhostLook.NewEmbers("HellRiftAshColumn", rim, 1f, 96, AshColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetLocalPositionAndRotation(Vector3.up * 6f, Quaternion.Euler(-90f, 0f, 0f));
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
        main.startSize = new ParticleSystem.MinMaxCurve(13f, 29f);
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
        SmokeFx.Bind(renderer, puff);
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
        ParticleSystem ps = RadGhostLook.NewEmbers("HellRiftEmbers", rim, 1f, 96, EmberColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetLocalPositionAndRotation(Vector3.up * 4f, Quaternion.Euler(-90f, 0f, 0f));
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.5f, 6f);
        main.startSize = new ParticleSystem.MinMaxCurve(2.6f, 6.8f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * 0.78f;
        shape.radiusThickness = 0.18f;
        ParticleSystem.VelocityOverLifetimeModule rise = ps.velocityOverLifetime;
        rise.space = ParticleSystemSimulationSpace.Local;
        rise.x = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rise.y = new ParticleSystem.MinMaxCurve(-3f, 3f);
        rise.z = new ParticleSystem.MinMaxCurve(24f, 52f);
        rise.radial = new ParticleSystem.MinMaxCurve(-12f, -4f);
        rise.orbitalX = rise.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        rise.orbitalZ = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);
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
