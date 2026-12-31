using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Mission.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Mission.Runtime;

/// <summary>
/// The suspended aerial Aperture (~140 m AGL): a razor-chiseled vertical geometric diamond void tear driven by
/// <c>Boscali/FoldAperture</c> showing inverted brutalist monoliths in parallax, slowly levitating sheared dark
/// earth/basalt chunks suspended below the rift (Exhibit A), restrained cold cyan-white refraction motes, slim
/// translucent outer-rim filaments from the 3 Outer Resonance Pylons, and a phase shockwave.
/// </summary>
internal sealed class HellPortal
{
    internal const float DefaultAltitudeAgl = 140f;
    private const int DebrisCount = 30;
    private const int MaxPylonTethers = 3;
    private const int TetherSegments = 16;

    private static readonly List<HellPortal> Open = new List<HellPortal>();
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");
    private static readonly int ResonanceId = Shader.PropertyToID("_Resonance");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly Vector3[] TetherScratch = new Vector3[TetherSegments];
    private static AnimationCurve tetherWidthCurve;
    private static Gradient tetherColorGrad;

    public readonly GameObject Root;
    public readonly float Radius;
    public readonly GlobalPosition GroundGlobal;
    public readonly float AltitudeAgl;
    public Vector3 GroundAnchor => Root != null ? Root.transform.position - Vector3.up * AltitudeAgl : GroundGlobal.ToLocalPosition();

    private readonly Transform tearTransform;
    private readonly MeshRenderer tearRenderer;
    private readonly Material material;
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private readonly List<ParticleSystem> effects = new List<ParticleSystem>(2);
    private readonly Transform[] debris = new Transform[DebrisCount];
    private readonly Vector3[] debrisBase = new Vector3[DebrisCount];
    private readonly float[] debrisPhase = new float[DebrisCount];
    private readonly LineRenderer[] tetherLines = new LineRenderer[MaxPylonTethers];
    private readonly GameObject[] tetherObjects = new GameObject[MaxPylonTethers];

    private static Gradient sporeColour, waveColour;
    private float resonance01 = 0.85f;
    private float strength01 = 1f;
    private float pulseKick;

    public float Scale { get; private set; } = 1f;
    internal float Resonance01 => resonance01;
    internal int ParticleBudget { get; private set; }
    internal int EffectSystems => effects.Count;
    internal int ActiveTethers { get; private set; }
    public bool Alive => Root != null;

    private HellPortal(Vector3 groundPos, Quaternion facing, float radius, float altitudeAgl)
    {
        Radius = Mathf.Max(20f, radius);
        AltitudeAgl = Mathf.Max(40f, altitudeAgl);
        GroundGlobal = groundPos.ToGlobalPosition();

        Root = new GameObject("HellPortal");
        if (Datum.origin != null) Root.transform.SetParent(Datum.origin, true);
        Root.transform.SetPositionAndRotation(groundPos + Vector3.up * AltitudeAgl, facing);

        Shader shader = SpookAssets.FoldAperture;
        if (shader != null)
        {
            // Keep child name "Abyss" for clean SimHook inspection alongside FoldAperture shader.
            var tear = new GameObject("Abyss", typeof(MeshFilter), typeof(MeshRenderer));
            tear.transform.SetParent(Root.transform, false);
            tear.transform.localScale = Vector3.one * Radius;
            tear.GetComponent<MeshFilter>().sharedMesh = FoldMeshKit.ApertureTear;

            material = new Material(shader) { name = "BoscaliSummer.FoldAperture", enableInstancing = true };
            tearRenderer = tear.GetComponent<MeshRenderer>();
            tearRenderer.sharedMaterial = material;
            tearRenderer.shadowCastingMode = ShadowCastingMode.Off;
            tearRenderer.receiveShadows = false;
            tearTransform = tear.transform;
            ApplyProperties();
        }

        BuildMistCollar();
        BuildFloatingFragments();
        BuildPylonTethers();

        try
        {
            RefractionMotes();
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] Aperture mote FX: " + e.Message); }
    }

    public void SetScale(float scale)
    {
        if (Root == null) return;
        float next = Mathf.Clamp(scale, 0.8f, HellRules.MaxGateScale);
        if (!float.IsFinite(next) || Mathf.Approximately(next, Scale)) return;
        Scale = next;
    }

    internal void SetResonance(float resonance01Value)
    {
        float clamped = Mathf.Clamp01(resonance01Value);
        if (Mathf.Approximately(clamped, resonance01)) return;
        resonance01 = clamped;
        ApplyProperties();
    }

    internal void Frame(float now, IReadOnlyList<Unit> outerPylons)
    {
        if (Root == null) return;
        float dt = Mathf.Clamp(Time.deltaTime, 0f, 0.1f);

        Vector3 rootPos = Root.transform.position;
        // Subtle gravitational hover breath of the suspended diamond fracture.
        float breath = 1f + Mathf.Sin(now * 0.85f) * 0.022f;
        if (tearTransform != null)
        {
            tearTransform.localPosition = new Vector3(0f, Mathf.Sin(now * 0.55f) * 3.0f, 0f);
            tearTransform.localScale = Vector3.one * (Radius * Scale * breath);
        }

        // Smooth camera-facing azimuth when distant (>450m), locking inside 350m for straight fly-through entry.
        Camera cam = WorldEffectCamera.Main;
        if (cam != null)
        {
            Vector3 toCam = cam.transform.position - rootPos;
            toCam.y = 0f;
            if (toCam.sqrMagnitude > 450f * 450f)
            {
                Quaternion want = Quaternion.LookRotation(toCam.normalized, Vector3.up);
                Root.transform.rotation = Quaternion.RotateTowards(Root.transform.rotation, want, 38f * dt);
            }
        }

        if (pulseKick > 0.001f)
        {
            pulseKick = Mathf.MoveTowards(pulseKick, 0f, dt * 0.9f);
            ApplyProperties();
        }

        // Slowly levitating dark earth & sheared basalt debris chunks suspended below the fracture (Exhibit A).
        for (int i = 0; i < debris.Length; i++)
        {
            Transform tr = debris[i];
            if (tr == null) continue;
            float p = debrisPhase[i];
            float orbit = now * (0.07f + (i % 3) * 0.025f) + p;
            Vector3 b = debrisBase[i];
            float r = Mathf.Sqrt(b.x * b.x + b.z * b.z);
            float yBob = Mathf.Sin(now * 0.55f + p * 1.7f) * 4.5f;
            tr.localPosition = new Vector3(Mathf.Cos(orbit) * r, b.y + yBob, Mathf.Sin(orbit) * r);
            tr.localRotation = Quaternion.Euler(
                Mathf.Sin(now * 0.30f + p) * 22f,
                (now * 9f + p * 73f) % 360f,
                Mathf.Cos(now * 0.26f + p) * 18f);
        }

        // Gently arcing, undulating slim translucent filaments (16-segment curve, NOT stiff laser-pointer lines!)
        // anchored onto the outer lower rim on each pylon's azimuth so the void throat stays 100% open.
        int active = 0;
        float rimScale = Radius * Scale;
        for (int i = 0; i < MaxPylonTethers; i++)
        {
            GameObject go = tetherObjects[i];
            LineRenderer lr = tetherLines[i];
            if (go == null || lr == null) continue;
            Unit pylon = outerPylons != null && i < outerPylons.Count ? outerPylons[i] : null;
            bool alive = pylon != null && !pylon.disabled;
            if (go.activeSelf != alive) go.SetActive(alive);
            if (!alive) continue;
            active++;

            Vector3 from = pylon.transform.position + Vector3.up * 23f;
            Vector3 toSpire = from - rootPos;
            toSpire.y = 0f;
            Vector3 rimDir = toSpire.sqrMagnitude > 1f ? toSpire.normalized : Vector3.forward;
            Vector3 rimAttach = rootPos + rimDir * (rimScale * 0.54f) + Vector3.down * (rimScale * 0.46f);
            Vector3 span = rimAttach - from;
            float dist = span.magnitude;
            if (dist > 1f)
            {
                Vector3 side = Vector3.Cross(span / dist, Vector3.up);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
                side.Normalize();
                // Quadratic Bezier control point dipping softly below the straight chord for organic gravitational arc.
                float sag = Mathf.Clamp(dist * 0.14f, 18f, 68f);
                Vector3 ctrl = (from + rimAttach) * 0.5f + Vector3.down * sag;
                for (int s = 0; s < TetherSegments; s++)
                {
                    float u = s / (float)(TetherSegments - 1);
                    float inv = 1f - u;
                    Vector3 pt = inv * inv * from + 2f * inv * u * ctrl + u * u * rimAttach;
                    float env = Mathf.Sin(u * Mathf.PI);
                    float wave = Mathf.Sin(u * 9.5f - now * 2.2f + i * 2.1f) * 3.8f * env;
                    float lift = Mathf.Cos(u * 6.2f - now * 1.5f + i * 1.4f) * 2.4f * env;
                    TetherScratch[s] = pt + side * wave + Vector3.up * lift;
                }
                lr.SetPositions(TetherScratch);
                lr.widthMultiplier = (0.78f + 0.24f * resonance01) * (1f + 0.08f * Mathf.Sin(now * 2.1f + i * 2.1f));
            }
        }
        ActiveTethers = active;
    }

    private void ApplyProperties()
    {
        if (tearRenderer == null) return;
        block.SetFloat(StrengthId, strength01);
        block.SetFloat(ResonanceId, resonance01);
        block.SetFloat(IntensityId, 1.35f + resonance01 * 0.45f + pulseKick * 0.9f);
        tearRenderer.SetPropertyBlock(block);
    }

    private void BuildMistCollar()
    {
        Material mistMat = SpookAssets.OverworldMistCollarMaterial();
        if (mistMat == null) return;
        // Aerial refractive mist collar suspended around the Aperture's lower tip (well above rolling hills;
        // terrain-conforming ground fog is handled by HellTerritory's dual FoldMist shrouds).
        var collar = new GameObject("ApertureMistCollar", typeof(MeshFilter), typeof(MeshRenderer));
        collar.transform.SetParent(Root.transform, false);
        collar.transform.localPosition = new Vector3(0f, -Radius * 0.55f, 0f);
        collar.transform.localScale = new Vector3(Radius * 2.2f, 1f, Radius * 2.2f);
        collar.GetComponent<MeshFilter>().sharedMesh = FoldMeshKit.MistDisc;
        MeshRenderer mr = collar.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mistMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private void BuildFloatingFragments()
    {
        Mesh shardMesh = FoldMeshKit.DebrisShard;
        Material[] mats = SpookAssets.OverworldSurfaceMaterials;
        if (shardMesh == null || mats == null || mats.Length == 0 || mats[0] == null) return;

        var group = new GameObject("ApertureLevitatedDebris");
        group.transform.SetParent(Root.transform, false);
        for (int i = 0; i < DebrisCount; i++)
        {
            float frac = i / (float)DebrisCount;
            float angle = frac * Mathf.PI * 2f + (i % 3) * 0.37f;
            float radial = Mathf.Lerp(Radius * 0.16f, Radius * 1.45f, ((i * 11 + 3) % DebrisCount) / (float)DebrisCount);
            float yLocal = -AltitudeAgl * Mathf.Lerp(0.28f, 0.96f, ((i * 7 + 5) % DebrisCount) / (float)DebrisCount);
            float scale = Mathf.Lerp(2.4f, 13.5f, ((i * 5 + 1) % DebrisCount) / (float)DebrisCount);

            var go = new GameObject("BasaltChunk_" + i, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(group.transform, false);
            go.transform.localPosition = new Vector3(Mathf.Cos(angle) * radial, yLocal, Mathf.Sin(angle) * radial);
            go.transform.localScale = new Vector3(scale, scale * Mathf.Lerp(0.55f, 0.95f, (i % 4) / 3f), scale * Mathf.Lerp(0.70f, 1.25f, (i % 5) / 4f));
            go.GetComponent<MeshFilter>().sharedMesh = shardMesh;
            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mats[0];
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;

            debris[i] = go.transform;
            debrisBase[i] = go.transform.localPosition;
            debrisPhase[i] = angle;
        }
    }

    private void BuildPylonTethers()
    {
        Material beamMat = SpookAssets.OverworldTetherMaterial();
        if (beamMat == null) return;

        tetherWidthCurve ??= new AnimationCurve(
            new Keyframe(0.00f, 0.45f),
            new Keyframe(0.50f, 1.00f),
            new Keyframe(1.00f, 0.35f));
        if (tetherColorGrad == null)
        {
            tetherColorGrad = new Gradient();
            tetherColorGrad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.95f, 0.88f, 0.64f), 0f),
                    new GradientColorKey(new Color(0.52f, 0.84f, 1.00f), 0.45f),
                    new GradientColorKey(new Color(0.45f, 0.58f, 0.92f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.65f, 0f),
                    new GradientAlphaKey(0.95f, 0.50f),
                    new GradientAlphaKey(0.50f, 1f)
                });
        }

        for (int i = 0; i < MaxPylonTethers; i++)
        {
            var go = new GameObject("SpireUmbilical_" + i);
            go.transform.SetParent(Datum.origin != null ? Datum.origin : Root.transform, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = TetherSegments;
            lr.sharedMaterial = beamMat;
            lr.colorGradient = tetherColorGrad;
            lr.widthCurve = tetherWidthCurve;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            go.SetActive(false);
            tetherObjects[i] = go;
            tetherLines[i] = lr;
        }
    }

    public void Shockwave()
    {
        if (Root == null || Datum.origin == null) return;
        pulseKick = 1f;
        ApplyProperties();

        ParticleSystem ps = RadGhostLook.NewEmbers("ApertureSporeWave", Datum.origin, 1f, 64, WaveColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetPositionAndRotation(Root.transform.position, Root.transform.rotation);
        ParticleSystem.MainModule main = ps.main;
        main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(3.4f, 7.2f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * Scale * 0.65f;
        shape.radiusThickness = 0.08f;
        ParticleSystem.VelocityOverLifetimeModule expand = ps.velocityOverLifetime;
        expand.space = ParticleSystemSimulationSpace.Local;
        expand.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        expand.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        expand.z = new ParticleSystem.MinMaxCurve(-8f, 8f);
        expand.radial = new ParticleSystem.MinMaxCurve(55f, 110f);
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(6, Mathf.RoundToInt(42f * FxBus.Scales.Particles))) });
        ps.GetComponent<ParticleSystemRenderer>().minParticleSize = 0.002f;
        ps.gameObject.SetActive(true);
        ps.Play();
        Object.Destroy(ps.gameObject, 3.0f);
    }

    public static HellPortal Spawn(Vector3 groundPos, Quaternion facing, float radius = HellRules.PortalRadius, float altitudeAgl = DefaultAltitudeAgl)
    {
        var portal = new HellPortal(groundPos, facing, radius, altitudeAgl);
        Open.Add(portal);
        return portal;
    }

    public void Close(bool playFx = true)
    {
        if (playFx && Root != null && Application.isPlaying) Shockwave();
        for (int i = 0; i < tetherObjects.Length; i++)
        {
            if (tetherObjects[i] != null) Object.Destroy(tetherObjects[i]);
            tetherObjects[i] = null;
            tetherLines[i] = null;
        }
        if (material != null) Object.Destroy(material);
        if (Root != null) Object.Destroy(Root);
        Open.Remove(this);
    }

    public static void CloseAll(bool playFx = false)
    {
        for (int i = Open.Count - 1; i >= 0; i--) Open[i].Close(playFx);
    }

    public static int Count => Open.Count;
    public static IReadOnlyList<HellPortal> All => Open;

    private void RefractionMotes()
    {
        ParticleSystem ps = RadGhostLook.NewEmbers("ApertureRefractionMotes", Root.transform, 1f, 48, SporeColour);
        ps.gameObject.SetActive(false);
        ps.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        ParticleSystem.MainModule main = ps.main;
        main.startLifetime = new ParticleSystem.MinMaxCurve(3.6f, 6.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.4f, 3.6f);
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = Radius * 0.72f;
        shape.radiusThickness = 0.20f;
        ParticleSystem.VelocityOverLifetimeModule drift = ps.velocityOverLifetime;
        drift.space = ParticleSystemSimulationSpace.Local;
        drift.x = new ParticleSystem.MinMaxCurve(-2.0f, 2.0f);
        drift.y = new ParticleSystem.MinMaxCurve(3f, 11f);
        drift.z = new ParticleSystem.MinMaxCurve(-3f, 3f);
        drift.radial = new ParticleSystem.MinMaxCurve(-10f, -3f);
        drift.orbitalX = drift.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        drift.orbitalZ = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
        ParticleSystem.NoiseModule noise = ps.noise;
        noise.strength = 1.6f;
        ps.GetComponent<ParticleSystemRenderer>().minParticleSize = 0.002f;
        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 8f * FxBus.Scales.Particles;
        ps.gameObject.SetActive(true);
        ps.Play();
        effects.Add(ps);
        ParticleBudget += main.maxParticles;
    }

    // Restrained cold Cherenkov cyan-white (#7DD3FC) + deep shadowy void-indigo spice (zero neon pink/magenta).
    private static Gradient SporeColour => sporeColour ??= BiolumGradient(
        new Color(0.49f, 0.83f, 0.99f), new Color(0.28f, 0.34f, 0.56f), 0.48f);

    private static Gradient WaveColour => waveColour ??= BiolumGradient(
        new Color(0.75f, 0.92f, 1.00f), new Color(0.42f, 0.62f, 0.88f), 0.72f);

    private static Gradient BiolumGradient(Color violet, Color cyan, float alpha)
    {
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(violet, 0f), new GradientColorKey(cyan, 0.58f), new GradientColorKey(violet * 0.35f, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(alpha, 0.18f), new GradientAlphaKey(0f, 1f) });
        return gradient;
    }
}
