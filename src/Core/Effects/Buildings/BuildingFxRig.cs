using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Buildings;

/// <summary>
/// One shared particle system per kind of building effect (collapse dust, black smoke, embers, sparks, fireball, shock
/// ring, skyline smoke), cloned from packed prefabs and emitted by hand.
/// </summary>
internal sealed class BuildingFxRig
{
    internal enum Fx
    {
        Roll,
        Plume,
        Chunks,
        Curtain,
        Dark,
        Embers,
        Sparks,
        Puff,
        Glow,
        RuinPlume,
        RuinDark,
        Flame,
        Fireball,
        Flash,
        Droplets,
        ShockRing,
        BaseSurge,
        SkylineColumn
    }

    private static readonly (string Prefab, string Child, int Capacity)[] Table =
    {
        ("fx-collapse-dust", "GroundRoll", 200),
        ("fx-collapse-dust", "Plume", 240),
        ("fx-collapse-dust", "Chunks", 160),
        ("fx-collapse-dust", "Curtain", 140),
        ("fx-fuel-fireball", "BlackSmoke", 180),
        ("fx-fuel-fireball", "Embers", 160),
        ("fx-hit-sparks", "Sparks", 160),
        ("fx-hit-sparks", "SmokePuff", 120),
        ("fx-hit-sparks", "Pop", 36),
        ("fx-collapse-dust", "Plume", 220),
        ("fx-fuel-fireball", "BlackSmoke", 180),
        ("fx-fuel-fireball", "Fireball", 120),
        ("fx-fuel-fireball", "Fireball", 110),
        ("fx-fuel-fireball", "Flash", 32),
        ("fx-fuel-fireball", "Droplets", 110),
        ("ops-cruise-impact", "ShockRing", 16),
        ("ops-cruise-impact", "DustSkirt", 200),
        ("ops-cruise-impact", "SmokeColumn", 320),
    };

    private static readonly Color32 DebrisDark = new Color32(0x3a, 0x34, 0x2e, 255), DebrisLight = new Color32(0x74, 0x6a, 0x5d, 255);

    internal static Color32 Debris() => Color32.Lerp(DebrisDark, DebrisLight, Random.value);

    private readonly ParticleSystem[] systems = new ParticleSystem[Table.Length];
    private readonly ParticleSystemRenderer[] renderers = new ParticleSystemRenderer[Table.Length];
    private readonly bool[] paused = new bool[Table.Length];
    private readonly List<ParticleSystem> found = new List<ParticleSystem>(8);
    private GameObject root;
    private bool failed;
    private bool windInitialized;
    private int warmCursor;
    private float appliedScale = -1f;
    private Vector3 appliedWind;
    private ParticleSystem.EmitParams emit;

    internal bool IsWarmed => root != null && warmCursor >= Table.Length;

    internal int Live
    {
        get
        {
            int live = 0;
            foreach (ParticleSystem system in systems) if (system != null) live += system.particleCount;
            return live;
        }
    }

    internal bool WarmStep(float particleScale, int perStep = 2)
    {
        if (failed || GameManager.IsHeadless || Datum.origin == null) return false;
        if (root == null)
        {
            root = new GameObject("BoscaliSummer.BuildingFx");
            root.transform.SetParent(Datum.origin, false);
            windInitialized = false;
            appliedScale = particleScale;
            warmCursor = 0;
        }
        int end = Mathf.Min(Table.Length, warmCursor + Mathf.Max(1, perStep));
        for (; warmCursor < end; warmCursor++)
        {
            int i = warmCursor;
            if (systems[i] != null) continue;
            systems[i] = Build((Fx)i, Table[i].Prefab, Table[i].Child, Table[i].Capacity, particleScale, out renderers[i]);
            if (systems[i] == null)
                Debug.LogWarning("[BuildingFx] missing particle system " + Table[i].Prefab + "/" + Table[i].Child);
        }
        if (warmCursor >= Table.Length)
        {
            bool any = false;
            for (int i = 0; i < systems.Length; i++) if (systems[i] != null) { any = true; break; }
            if (!any) { failed = true; Object.Destroy(root); root = null; return false; }
            return true;
        }
        return false;
    }

    internal bool Ensure(float particleScale)
    {
        if (IsWarmed)
        {
            SyncQuality(particleScale);
            return true;
        }
        if (failed || GameManager.IsHeadless || Datum.origin == null) return false;
        return WarmStep(particleScale, Table.Length);
    }

    private void SyncQuality(float particleScale)
    {
        if (Mathf.Abs(particleScale - appliedScale) < 0.02f) return;
        appliedScale = particleScale;
        float sizeScale = SizeScaleFor(particleScale);
        for (int i = 0; i < systems.Length; i++)
        {
            ParticleSystem system = systems[i];
            if (system == null) continue;
            ParticleSystem.MainModule main = system.main;
            main.maxParticles = Mathf.Max(8, FxBudget.ScaleCount(Table[i].Capacity, particleScale));
            ParticleSystemRenderer renderer = renderers[i];
            if (renderer != null) renderer.maxParticleSize = MaxScreenSize((Fx)i) * sizeScale;
        }
    }

    private static float SizeScaleFor(float particleScale) =>
        particleScale <= 0.6f ? 0.74f : particleScale <= 0.85f ? 0.88f : 1.0f;

    internal void SyncWind(Vector3 wind)
    {
        if (root == null) return;
        Vector3 horiz = new Vector3(Mathf.Clamp(wind.x, -16f, 16f), 0f, Mathf.Clamp(wind.z, -16f, 16f));
        if (horiz.sqrMagnitude < 2.25f) horiz = new Vector3(1.8f, 0f, 0.7f);
        if (windInitialized && (horiz - appliedWind).sqrMagnitude < 0.16f) return;
        windInitialized = true;
        appliedWind = horiz;

        ApplyWindForce(Fx.SkylineColumn, horiz * 0.34f, -0.14f);
        ApplyWindForce(Fx.Dark, horiz * 0.28f, -0.10f);
        ApplyWindForce(Fx.RuinDark, horiz * 0.30f, -0.12f);
        ApplyWindForce(Fx.RuinPlume, horiz * 0.26f, -0.06f);
        ApplyWindForce(Fx.Plume, horiz * 0.22f, -0.05f);
        ApplyWindForce(Fx.Embers, horiz * 0.38f, 0.25f);
    }

    private void ApplyWindForce(Fx fx, Vector3 lateralForce, float verticalForce)
    {
        ParticleSystem system = systems[(int)fx];
        if (system == null) return;
        ParticleSystem.ForceOverLifetimeModule force = system.forceOverLifetime;
        force.enabled = true;
        force.space = ParticleSystemSimulationSpace.World;
        force.x = new ParticleSystem.MinMaxCurve(lateralForce.x);
        force.y = new ParticleSystem.MinMaxCurve(verticalForce);
        force.z = new ParticleSystem.MinMaxCurve(lateralForce.z);
    }

    private ParticleSystem Build(Fx fx, string prefabId, string child, int capacity, float particleScale, out ParticleSystemRenderer psRenderer)
    {
        psRenderer = null;
        GameObject prefab = ParticleFx.Prefab(prefabId);
        if (prefab == null) return null;
        found.Clear();
        prefab.GetComponentsInChildren(true, found);
        ParticleSystem source = null;
        foreach (ParticleSystem candidate in found) if (candidate.name == child) { source = candidate; break; }
        found.Clear();
        if (source == null) return null;

        ParticleSystem system = Object.Instantiate(source, root.transform, false);
        system.name = fx.ToString();
        for (int i = system.transform.childCount - 1; i >= 0; i--) Object.Destroy(system.transform.GetChild(i).gameObject);
        system.transform.localPosition = Vector3.zero;
        system.transform.localRotation = Quaternion.identity;
        system.transform.localScale = Vector3.one;
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.duration = 1f;
        main.startDelay = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = Datum.origin;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.maxParticles = Mathf.Max(8, FxBudget.ScaleCount(capacity, particleScale));
        main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;
        ParticleSystem.CollisionModule collision = system.collision;
        collision.enabled = false;
        ParticleSystem.VelocityOverLifetimeModule drift = system.velocityOverLifetime;
        drift.enabled = false;

        ParticleSystem.NoiseModule noise = system.noise;
        if (noise.enabled)
        {
            bool volumetric = fx == Fx.Plume || fx == Fx.Dark || fx == Fx.RuinPlume || fx == Fx.RuinDark ||
                fx == Fx.SkylineColumn || fx == Fx.Roll || fx == Fx.BaseSurge;
            noise.quality = ParticleSystemNoiseQuality.Low;
            noise.strengthMultiplier *= volumetric ? 0.58f : 0.35f;
        }

        if (fx == Fx.Dark || fx == Fx.RuinDark)
        {
            main.gravityModifier = 0f;
            ParticleSystem.LimitVelocityOverLifetimeModule drag = system.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.dampen = 0.12f;
            drag.limit = 6.2f;
            ParticleSystem.SizeOverLifetimeModule sol = system.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.85f), new Keyframe(0.35f, 1.55f), new Keyframe(1f, 2.55f)));
            ParticleSystem.ColorOverLifetimeModule col = system.colorOverLifetime;
            col.enabled = true;
            var soot = new Gradient();
            soot.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.68f, 0.66f, 0.64f), 0f),
                    new GradientColorKey(new Color(0.78f, 0.77f, 0.76f), 0.55f),
                    new GradientColorKey(new Color(0.88f, 0.87f, 0.86f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.80f, 0.12f),
                    new GradientAlphaKey(0.52f, 0.65f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = soot;
        }
        else if (fx == Fx.SkylineColumn)
        {
            main.gravityModifier = 0f;
            ParticleSystem.LimitVelocityOverLifetimeModule drag = system.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.dampen = 0.08f;
            drag.limit = 8.5f;
            ParticleSystem.ColorOverLifetimeModule col = system.colorOverLifetime;
            col.enabled = true;
            var pillar = new Gradient();
            pillar.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.78f, 0.56f), 0f),
                    new GradientColorKey(new Color(0.62f, 0.61f, 0.60f), 0.10f),
                    new GradientColorKey(new Color(0.74f, 0.73f, 0.72f), 0.55f),
                    new GradientColorKey(new Color(0.86f, 0.85f, 0.84f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.86f, 0.08f),
                    new GradientAlphaKey(0.64f, 0.60f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = pillar;
            ParticleSystem.SizeOverLifetimeModule sol = system.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.88f), new Keyframe(0.30f, 1.65f), new Keyframe(1f, 2.95f)));
        }
        else if (fx == Fx.RuinPlume || fx == Fx.Plume)
        {
            main.gravityModifier = 0f;
            ParticleSystem.LimitVelocityOverLifetimeModule drag = system.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.dampen = 0.10f;
            drag.limit = 6.5f;
            ParticleSystem.SizeOverLifetimeModule sol = system.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.68f), new Keyframe(0.35f, 1.32f), new Keyframe(1f, 2.25f)));
        }
        else if (fx == Fx.BaseSurge)
        {
            main.gravityModifier = -0.012f;
            ParticleSystem.ColorOverLifetimeModule col = system.colorOverLifetime;
            col.enabled = true;
            var dust = new Gradient();
            dust.SetKeys(
                new[] { new GradientColorKey(new Color(0.88f, 0.83f, 0.76f), 0f), new GradientColorKey(new Color(0.74f, 0.70f, 0.64f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.86f, 0.08f), new GradientAlphaKey(0.55f, 0.55f), new GradientAlphaKey(0f, 1f) });
            col.color = dust;
        }
        else if (fx == Fx.Flame)
        {
            main.gravityModifier = -0.10f;
            ParticleSystem.ColorOverLifetimeModule col = system.colorOverLifetime;
            col.enabled = true;
            var fire = new Gradient();
            fire.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.92f, 0.58f), 0f),
                    new GradientColorKey(new Color(1f, 0.50f, 0.08f), 0.30f),
                    new GradientColorKey(new Color(0.55f, 0.10f, 0.01f), 0.68f),
                    new GradientColorKey(new Color(0.12f, 0.02f, 0.005f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.48f, 0.14f),
                    new GradientAlphaKey(0.22f, 0.56f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = fire;
            ParticleSystem.SizeOverLifetimeModule sol = system.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.42f), new Keyframe(0.28f, 0.95f), new Keyframe(1f, 0.25f)));
        }
        else if (fx == Fx.Embers)
        {
            main.gravityModifier = -0.08f;
        }

        if (system.TryGetComponent(out ParticleSystemRenderer renderer))
        {
            psRenderer = renderer;
            renderer.minParticleSize = 0.002f;
            renderer.maxParticleSize = MaxScreenSize(fx) * SizeScaleFor(particleScale);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        system.Play(false);
        // Prime native particle and trail ring buffers during staggered scene warm-up instead of the first combat impact.
        emit.position = Vector3.zero;
        emit.velocity = Vector3.zero;
        emit.startSize = 0.001f;
        emit.startLifetime = 0.02f;
        emit.startColor = new Color32(0, 0, 0, 0);
        emit.rotation = 0f;
        system.Emit(emit, 1);
        system.Clear(false);
        system.Pause(false);
        paused[(int)fx] = true;
        return system;
    }

    private static float MaxScreenSize(Fx fx)
    {
        switch (fx)
        {
            case Fx.ShockRing: return 0.45f;
            case Fx.BaseSurge:
            case Fx.Roll: return 0.26f;
            case Fx.SkylineColumn: return 0.25f;
            case Fx.Plume:
            case Fx.Curtain:
            case Fx.Dark:
            case Fx.RuinPlume:
            case Fx.RuinDark: return 0.20f;
            case Fx.Fireball: return 0.22f;
            case Fx.Flame: return 0.14f;
            case Fx.Embers: return 0.05f;
            default: return 0.18f;
        }
    }

    internal void Emit(Fx fx, Vector3 originLocal, Vector3 velocity, float size, float life, Color32 colour)
    {
        int index = (int)fx;
        ParticleSystem system = systems[index];
        if (root == null || system == null || size <= 0f) return;
        if (paused[index]) { paused[index] = false; system.Play(false); }
        emit.position = originLocal;
        emit.velocity = velocity;
        emit.startSize = size;
        emit.startLifetime = life;
        emit.startColor = colour;
        emit.rotation = fx == Fx.ShockRing ? 0f : Random.Range(0f, 360f);
        system.Emit(emit, 1);
    }

    internal void Reset()
    {
        if (root != null) Object.Destroy(root);
        root = null;
        failed = false;
        windInitialized = false;
        warmCursor = 0;
        appliedScale = -1f;
        System.Array.Clear(systems, 0, systems.Length);
        System.Array.Clear(renderers, 0, renderers.Length);
        System.Array.Clear(paused, 0, paused.Length);
    }
}
