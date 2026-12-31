using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Minor combat visual polish and CPU culling:
/// 1) Distance + frustum culling for minor vanilla <see cref="ParticleEffectManager.PrefabEffect"/> bursts (cleanly
///    returning pooled effects without leaking; major explosions/nukes/bombs always exempt).
/// 2) One shared Datum-space velocity-stretched spark pool for crisp near-camera armor/concrete impact sparks and
///    close-range gun muzzle propellant glints (zero Instantiate, zero GC).
/// 3) Subtle one-time HDR readability polish on cached vanilla bullet tracer materials.
/// </summary>
internal sealed class CombatMinorFx
{
    private const int MaxSparkParticles = 420;
    private const float MuzzleGlintRangeM = 180f;

    private static readonly HashSet<int> polishedTracerMats = new HashSet<int>();

    private readonly Dictionary<int, bool> majorPrefabCache = new Dictionary<int, bool>(64);
    private readonly Dictionary<int, bool> waterPrefabCache = new Dictionary<int, bool>(64);
    private readonly Dictionary<int, ParticleEffectManager.PooledEffectReturner> returnerCache =
        new Dictionary<int, ParticleEffectManager.PooledEffectReturner>(128);
    private readonly HashSet<int> checkedOutIds = new HashSet<int>();

    private GameObject root;
    private ParticleSystem sparkSystem;
    private Transform boundDatum;
    private uint rng = 0x517CC1B7u;
    private int culledImpacts;
    private int sparkBursts;

    internal static CombatMinorFx Live { get; private set; }
    internal int CulledImpacts => culledImpacts;
    internal int SparkParticles => sparkSystem != null ? sparkSystem.particleCount : 0;
    internal int SparkBursts => sparkBursts;

    internal CombatMinorFx()
    {
        Live = this;
    }

    /// <summary>
    /// Records a <see cref="ParticleEffectManager.PrefabEffect"/> freshly handed out by
    /// <see cref="ParticleEffectManager.GetPrefabEffect"/> so culled effects are returned to their pool exactly once
    /// without double-releasing reused <see cref="BulletSim"/> impact slots.
    /// </summary>
    internal static void MarkCheckedOut(ParticleEffectManager.PrefabEffect effect)
    {
        CombatMinorFx live = Live;
        if (live == null || effect == null || effect.gameObject == null) return;
        if (live.checkedOutIds.Count >= 512) live.checkedOutIds.Clear();
        live.checkedOutIds.Add(effect.gameObject.GetInstanceID());
    }

    /// <summary>
    /// Evaluates whether a vanilla <see cref="ParticleEffectManager.PrefabEffect"/> should play at <paramref name="position"/>.
    /// Returns false when distance/frustum-culled (and safely returns freshly checked-out pooled instances once without
    /// double-releasing reused BulletSim slots). Also emits crisp near-camera spark flecks on non-water impacts.
    /// </summary>
    internal static bool OnPrefabEffectPlay(ParticleEffectManager.PrefabEffect effect, Vector3 position, Quaternion rotation)
    {
        if (effect == null || effect.gameObject == null || GameManager.IsHeadless || Application.isBatchMode)
            return true;
        CombatMinorFx live = Live;
        if (live == null) return true;

        int goId = effect.gameObject.GetInstanceID();
        ref readonly VisualProfile vp = ref FxBus.Profile;
        bool isMajor = live.IsMajorExplosion(effect.gameObject);
        float cullM = SurfaceWakeMath.ImpactCullRange(vp.ImpactCullM, isMajor);

        if (cullM > 0f && FxFrame.ShouldCull(position, cullM, checkBehind: true, behindMarginM: 180f))
        {
            if (live.checkedOutIds.Remove(goId))
            {
                ParticleEffectManager.PooledEffectReturner ret = live.GetReturner(effect.gameObject, goId);
                if (ret != null && ret.pool != null)
                    ret.pool.Release(effect);
            }
            live.culledImpacts++;
            return false;
        }

        // Effect is about to play normally; its PooledEffectReturner will release it when playback finishes.
        live.checkedOutIds.Remove(goId);

        if (!isMajor && vp.ArmorSparkRangeM > 1f && Datum.origin != null && !live.IsWaterImpact(effect.gameObject) &&
            FxFrame.IsVisible(position, vp.ArmorSparkRangeM, out float distSq, checkBehind: true, behindMarginM: 25f))
        {
            int count = SurfaceWakeMath.ArmorSparkCount(Mathf.Sqrt(distSq), vp.ArmorSparkRangeM, vp.ParticleScale);
            if (count > 0)
                live.EmitImpactSparks(position, rotation * Vector3.forward, count);
        }
        return true;
    }

    private ParticleEffectManager.PooledEffectReturner GetReturner(GameObject go, int goId)
    {
        if (returnerCache.TryGetValue(goId, out ParticleEffectManager.PooledEffectReturner cached))
        {
            if (cached != null) return cached;
            returnerCache.Remove(goId);
        }
        if (returnerCache.Count >= 256) returnerCache.Clear();
        go.TryGetComponent(out ParticleEffectManager.PooledEffectReturner found);
        if (found != null) returnerCache[goId] = found;
        return found;
    }

    /// <summary>
    /// Emits brief, crisp propellant glint sparks at a gun's muzzle when firing close to the camera (external/nearby).
    /// </summary>
    internal static void OnGunShot(Gun gun, Transform[] muzzles)
    {
        CombatMinorFx live = Live;
        if (live == null || gun == null || muzzles == null || muzzles.Length == 0 || Datum.origin == null) return;
        ref readonly VisualProfile vp = ref FxBus.Profile;
        if (!vp.MuzzleGlintEnabled || vp.ReducedFlashes) return;
        if (CockpitImmersionService.IsCockpitActive && ReferenceEquals(gun.attachedUnit, FxFrame.FollowingUnit))
            return; // Avoid blinding cockpit glass with external muzzle sparks.

        Transform m = muzzles[0];
        if (m == null) return;
        Vector3 pos = m.position;
        if (!FxFrame.IsVisible(pos, MuzzleGlintRangeM, out float distSq, checkBehind: true, behindMarginM: 15f))
            return;
        if (distSq < 2.25f) return;
        live.EmitMuzzleGlint(pos, m.forward, vp.ParticleScale);
    }

    /// <summary>
    /// Subtly sharpens cached vanilla tracer emission materials once per unique color (zero per-frame allocations).
    /// </summary>
    internal static void OnTracerSetup(object tracerView)
    {
        CombatMinorFx live = Live;
        if (live == null || tracerView == null || GameRefs.VfxRefs.BulletSimTracerViewRendRef == null) return;
        Renderer rend = GameRefs.VfxRefs.BulletSimTracerViewRendRef(tracerView);
        if (rend == null) return;
        Material mat = rend.sharedMaterial;
        if (mat == null) return;
        int id = mat.GetInstanceID();
        if (!polishedTracerMats.Add(id)) return;
        if (mat.HasProperty(ShaderIds.EmissionColor))
        {
            Color em = mat.GetColor(ShaderIds.EmissionColor);
            // Gentle HDR crispness lift without blowing out into neon bars.
            float peak = em.maxColorComponent;
            if (peak > 0.01f && peak < 2.4f)
            {
                float lift = Mathf.Min(1.28f, 2.4f / peak);
                mat.SetColor(ShaderIds.EmissionColor, em * lift);
            }
        }
    }

    private void EmitImpactSparks(Vector3 worldPos, Vector3 reflectDir, int count)
    {
        Transform datum = Datum.origin;
        if (datum == null || !EnsureSystem(datum)) return;
        Vector3 dir = reflectDir.sqrMagnitude > 0.01f ? reflectDir.normalized : Vector3.up;
        Vector3 datumPos = datum.InverseTransformPoint(worldPos);
        sparkBursts++;

        for (int i = 0; i < count; i++)
        {
            Vector3 spread = new Vector3(Next(-0.75f, 0.75f), Next(0.15f, 0.95f), Next(-0.75f, 0.75f));
            Vector3 vel = (dir + spread).normalized * Next(10f, 34f);
            Color col = i == 0 ? new Color(1f, 0.96f, 0.80f, 1f) : new Color(1f, Next(0.62f, 0.88f), Next(0.20f, 0.45f), 1f);
            sparkSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datumPos,
                velocity = datum.InverseTransformDirection(vel),
                startSize = Next(0.08f, 0.22f),
                startLifetime = Next(0.14f, 0.42f),
                startColor = col,
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private void EmitMuzzleGlint(Vector3 muzzlePos, Vector3 forward, float particleScale)
    {
        Transform datum = Datum.origin;
        if (datum == null || !EnsureSystem(datum)) return;
        int count = particleScale >= 0.95f ? 3 : 2;
        Vector3 datumPos = datum.InverseTransformPoint(muzzlePos);
        for (int i = 0; i < count; i++)
        {
            Vector3 spread = new Vector3(Next(-0.22f, 0.22f), Next(-0.22f, 0.22f), Next(-0.22f, 0.22f));
            Vector3 vel = (forward + spread).normalized * Next(26f, 52f);
            sparkSystem.Emit(new ParticleSystem.EmitParams
            {
                position = datumPos,
                velocity = datum.InverseTransformDirection(vel),
                startSize = Next(0.07f, 0.15f),
                startLifetime = Next(0.045f, 0.095f),
                startColor = new Color(1f, 0.88f, 0.56f, 0.95f),
                applyShapeToPosition = false,
            }, 1);
        }
    }

    private bool IsMajorExplosion(GameObject go)
    {
        int id = go.GetInstanceID();
        if (majorPrefabCache.TryGetValue(id, out bool cached)) return cached;
        bool major = SurfaceWakeMath.IsMajorExplosionName(go.name);
        if (majorPrefabCache.Count >= 256) majorPrefabCache.Clear();
        majorPrefabCache[id] = major;
        return major;
    }

    private bool IsWaterImpact(GameObject go)
    {
        int id = go.GetInstanceID();
        if (waterPrefabCache.TryGetValue(id, out bool cached)) return cached;
        string name = go.name ?? string.Empty;
        bool water = name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
            name.IndexOf("splash", System.StringComparison.OrdinalIgnoreCase) >= 0;
        if (waterPrefabCache.Count >= 256) waterPrefabCache.Clear();
        waterPrefabCache[id] = water;
        return water;
    }

    private bool EnsureSystem(Transform datum)
    {
        if (root != null && boundDatum == datum) return true;
        Material glow = GlowFx.Glow;
        if (glow == null) return false;
        DestroyRoot();

        root = new GameObject("BoscaliCombatSparks") { hideFlags = HideFlags.DontSave };
        root.transform.SetParent(datum, false);
        boundDatum = datum;

        sparkSystem = root.AddComponent<ParticleSystem>();
        sparkSystem.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule main = sparkSystem.main;
        main.playOnAwake = false;
        main.loop = true;
        main.maxParticles = MaxSparkParticles;
        main.simulationSpace = ParticleSystemSimulationSpace.Custom;
        main.customSimulationSpace = datum;
        main.startSpeed = 0f;
        main.gravityModifier = 0.95f;

        ParticleSystem.EmissionModule em = sparkSystem.emission;
        em.rateOverTime = 0f;
        ParticleSystem.ShapeModule shape = sparkSystem.shape;
        shape.enabled = false;

        ParticleSystem.LimitVelocityOverLifetimeModule drag = sparkSystem.limitVelocityOverLifetime;
        drag.enabled = true;
        drag.drag = 2.4f;
        drag.multiplyDragByParticleSize = false;

        ParticleSystem.ColorOverLifetimeModule col = sparkSystem.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.70f, 0.25f), 0.4f), new GradientColorKey(new Color(0.95f, 0.22f, 0.04f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.85f, 0.55f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        ParticleSystemRenderer r = root.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch;
        r.velocityScale = 0.032f;
        r.lengthScale = 1.6f;
        r.sharedMaterial = glow;
        r.maxParticleSize = 0.055f;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;

        sparkSystem.Play();
        return true;
    }

    private float Next(float min, float max)
    {
        rng ^= rng << 13;
        rng ^= rng >> 17;
        rng ^= rng << 5;
        return min + (max - min) * (rng & 0xFFFFFFu) / 16777216f;
    }

    private void DestroyRoot()
    {
        if (root != null) Object.Destroy(root);
        root = null;
        sparkSystem = null;
        boundDatum = null;
    }

    internal void Reset()
    {
        DestroyRoot();
        majorPrefabCache.Clear();
        waterPrefabCache.Clear();
        returnerCache.Clear();
        checkedOutIds.Clear();
        culledImpacts = 0;
        sparkBursts = 0;
    }

    internal void ReleaseResources()
    {
        Reset();
        polishedTracerMats.Clear();
        if (ReferenceEquals(Live, this)) Live = null;
    }
}
