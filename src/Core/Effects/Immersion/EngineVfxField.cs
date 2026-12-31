using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Fixes vanilla jet/prop material and mesh cloning leaks (via cached MaterialPropertyBlock and sharedMesh/sharedMaterial),
/// distance-culls muddy vanilla heat-haze distortion, and upgrades every vanilla JetNozzle with crisp Ace Combat 8 / Arma 3
/// Mach shock-diamond plumes, inner dry/AB thermal nozzle glow, scrolling exhaust turbulence, and close-range tarmac bounce lights,
/// reusing the textures already packed in core-fx.bsa (zero extra VRAM).
/// </summary>
internal sealed class EngineVfxField
{
    private const string TexShockDiamond = "BoscaliSummer.Fx.Thrust.thrust_shock_diamond.png";
    private const string TexOuterPlume = "BoscaliSummer.Fx.Thrust.thrust_outer_plume.png";
    private const string TexNoiseTile = "BoscaliSummer.Fx.Thrust.thrust_noise_tile.png";
    private const string TexNozzleGlow = "BoscaliSummer.Fx.Thrust.thrust_nozzle_glow.png";

    private const string MatKeyCore = "BoscaliSummer.EngineVfx.Core";
    private const string MatKeyOuter = "BoscaliSummer.EngineVfx.Outer";
    private const string MatKeyNoise = "BoscaliSummer.EngineVfx.Noise";
    private const string MatKeyGlow = "BoscaliSummer.EngineVfx.Glow";

    private const int MaxActiveRigs = 32;
    private const int MaxBounceLights = 2;
    private const int MaxMpbCache = 256;

    // --- Static MPB & vanilla attenuation state (called directly from transpiled vanilla Afterburner/Prop methods) ---
    private sealed class RendererMpbEntry
    {
        public Renderer Renderer;
        public MaterialPropertyBlock Block;
        public bool WasDarkGlow;
    }

    private static readonly Dictionary<int, RendererMpbEntry> mpbCache = new Dictionary<int, RendererMpbEntry>(64);
    private static readonly Dictionary<int, float> flameOverrideLod = new Dictionary<int, float>(32);

    internal static EngineVfxField Live { get; private set; }

    internal static void SetNozzleGlowColorMpb(Renderer renderer, string propertyName, Color color)
    {
        if (renderer == null) return;
        int id = renderer.GetInstanceID();
        if (!mpbCache.TryGetValue(id, out RendererMpbEntry entry) || !ReferenceEquals(entry.Renderer, renderer))
        {
            if (mpbCache.Count >= MaxMpbCache) mpbCache.Clear();
            entry = new RendererMpbEntry { Renderer = renderer, Block = new MaterialPropertyBlock(), WasDarkGlow = false };
            mpbCache[id] = entry;
        }
        bool isDark = color.r < 0.004f && color.g < 0.004f && color.b < 0.004f;
        if (isDark && entry.WasDarkGlow) return;
        entry.WasDarkGlow = isDark;
        Color clamped = Color.black;
        if (!isDark)
        {
            EngineVfxMath.ClampVanillaNozzleGlow(color.r, color.g, color.b, FxBus.Profile.EnginePlumeTier,
                out float nr, out float ng, out float nb);
            clamped = new Color(nr, ng, nb, color.a);
        }
        renderer.GetPropertyBlock(entry.Block);
        entry.Block.SetColor(ShaderIds.EmissionColor, clamped);
        renderer.SetPropertyBlock(entry.Block);
    }

    internal static void SetFlameFloatMpb(Renderer renderer, string propertyName, float value)
    {
        if (renderer == null) return;
        int id = renderer.GetInstanceID();
        if (!mpbCache.TryGetValue(id, out RendererMpbEntry entry) || !ReferenceEquals(entry.Renderer, renderer))
        {
            if (mpbCache.Count >= MaxMpbCache) mpbCache.Clear();
            entry = new RendererMpbEntry { Renderer = renderer, Block = new MaterialPropertyBlock() };
            mpbCache[id] = entry;
        }
        int propId = string.Equals(propertyName, "_Temperature", StringComparison.Ordinal)
            ? ShaderIds.Temperature
            : ShaderIds.Brightness;
        if (propId == ShaderIds.Brightness && flameOverrideLod.TryGetValue(id, out float lod))
            value *= EngineVfxMath.VanillaFlameMultiplier(FxBus.Profile.EnginePlumeTier, lod);

        renderer.GetPropertyBlock(entry.Block);
        entry.Block.SetFloat(propId, value);
        renderer.SetPropertyBlock(entry.Block);
    }

    internal static void SetSharedMeshCached(MeshFilter filter, Mesh mesh)
    {
        if (filter != null && filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;
    }

    internal static void SetSharedMaterialCached(Renderer renderer, Material material)
    {
        if (renderer != null && renderer.sharedMaterial != material)
            renderer.sharedMaterial = material;
    }

    internal static void UpdateVanillaHeatHaze(JetNozzle nozzle)
    {
        if (nozzle == null || GameRefs.VfxRefs.JetNozzleHeatHazeSystemGetter == null) return;
        ParticleSystem ps = GameRefs.VfxRefs.JetNozzleHeatHazeSystemGetter(nozzle);
        if (ps == null) return;

        ref readonly VisualProfile vp = ref FxBus.Profile;
        float cullM = vp.HeatHazeCullM;
        float distSq = 0f;
        bool visible = cullM > 0f && FxFrame.IsVisible(ps.transform.position, cullM, out distSq, checkBehind: true, behindMarginM: 35f);
        ParticleSystem.EmissionModule em = ps.emission;
        if (!visible)
        {
            if (em.enabled) em.enabled = false;
            if (ps.particleCount > 0) ps.Clear(false);
            return;
        }
        if (!em.enabled) em.enabled = true;
        // Soften vanilla's overly heavy grey heat-haze spheres, taper in thin high-altitude air, and fade before cull distance.
        float lod = FxFrame.DistanceLod(distSq, cullM * 0.45f, cullM);
        float altThin = 1f;
        Aircraft plane = GameRefs.VfxRefs.JetNozzleAircraftRef != null ? GameRefs.VfxRefs.JetNozzleAircraftRef(nozzle) : null;
        if (plane != null)
            altThin = Mathf.Clamp01(plane.airDensity / EngineVfxMath.SeaLevelDensityKgM3);
        float scale = lod * (0.25f + 0.75f * altThin);
        em.rateOverTimeMultiplier *= 0.44f * scale;
        ParticleSystem.MainModule main = ps.main;
        ParticleSystem.MinMaxGradient col = main.startColor;
        if (col.mode == ParticleSystemGradientMode.Color)
        {
            Color c = col.color;
            c.a *= 0.55f * scale;
            main.startColor = c;
        }
    }

    // --- Instance-level vanilla JetNozzle plume rigs ---
    private sealed class CraftCache
    {
        public Aircraft Aircraft;
        public JetNozzle[] Nozzles;
        public bool HasCustomThrustFx;
        public int SeenFrame;
    }

    private sealed class NozzleRig
    {
        public JetNozzle Nozzle;
        public Aircraft Aircraft;
        public Renderer VanillaFlameRenderer;
        public int[] VanillaFlameRendererIds;
        public int VanillaFlameCount;
        public float NozzleRadius;
        public float Seed;
        public float PrevAb;
        public float IgnitionBurst;
        public float ScrollOffset;
        public int SeenFrame;

        public GameObject Root;
        public Transform CoreTransform;
        public MeshRenderer CoreRenderer;
        public MaterialPropertyBlock CoreBlock;
        public bool CoreShown;

        public Transform OuterTransform;
        public MeshRenderer OuterRenderer;
        public MaterialPropertyBlock OuterBlock;
        public bool OuterShown;

        public Transform NoiseTransform;
        public MeshRenderer NoiseRenderer;
        public MaterialPropertyBlock NoiseBlock;
        public bool NoiseShown;

        public Transform GlowTransform;
        public MeshRenderer GlowRenderer;
        public MaterialPropertyBlock GlowBlock;
        public bool GlowShown;
    }

    private readonly Dictionary<int, CraftCache> craftCache = new Dictionary<int, CraftCache>(48);
    private readonly Dictionary<int, NozzleRig> activeRigs = new Dictionary<int, NozzleRig>(MaxActiveRigs);
    private readonly List<int> pruneKeys = new List<int>(16);

    private bool assetsReady;
    private Material matCore;
    private Material matOuter;
    private Material matNoise;
    private Material matGlow;
    private Mesh meshCore;
    private Mesh meshOuter;
    private Mesh meshNoiseTube;
    private Mesh meshDisc;
    private readonly List<Texture2D> fallbackTextures = new List<Texture2D>(4);

    private GameObject lightRoot;
    private Light[] bounceLights;
    private readonly Vector3[] bouncePositions = new Vector3[MaxBounceLights];
    private readonly float[] bounceDistSqs = new float[MaxBounceLights];
    private readonly float[] bounceStrengths = new float[MaxBounceLights];

    private int frame;
    private int activePlumes;
    private int activeBounceLights;

    internal int ActivePlumes => activePlumes;
    internal int ActiveBounceLights => activeBounceLights;

    internal EngineVfxField()
    {
        Live = this;
    }

    internal void Tick(float dt, float now)
    {
        if (GameManager.IsHeadless || Application.isBatchMode) return;
        frame++;
        activePlumes = 0;

        ref readonly VisualProfile vp = ref FxBus.Profile;
        byte tier = vp.EnginePlumeTier;
        float rangeM = vp.EnginePlumeRangeM;

        if (tier == 0 || rangeM <= 0f || Datum.origin == null)
        {
            if (activeRigs.Count > 0) ClearRigs();
            DisableBounceLights();
            return;
        }

        if (!EnsureAssets()) return;

        int bounceCap = vp.ReducedFlashes ? 0 : Mathf.Min(vp.EngineBounceLights, MaxBounceLights);
        float bounceRangeM = vp.EngineBounceRangeM;
        for (int b = 0; b < MaxBounceLights; b++)
        {
            bounceDistSqs[b] = float.MaxValue;
            bounceStrengths[b] = 0f;
        }

        List<Aircraft> all = UnitRegistry.allAircraft;
        if (all != null)
        {
            Unit following = FxFrame.FollowingUnit;
            for (int i = 0; i < all.Count; i++)
            {
                Aircraft plane = all[i];
                if (plane == null || plane.disabled) continue;
                bool isFocus = ReferenceEquals(plane, following) || GameManager.IsLocalAircraft(plane);
                if (!FxFrame.IsVisible(plane.transform.position, rangeM, out float distSq, checkBehind: !isFocus, behindMarginM: 60f) && !isFocus)
                    continue;

                CraftCache info = GetCraftCache(plane);
                if (info.HasCustomThrustFx || info.Nozzles == null || info.Nozzles.Length == 0) continue;

                float distLod = isFocus ? 1f : FxFrame.DistanceLod(distSq, rangeM * 0.62f, rangeM);
                float densityRatio = EngineVfxMath.AirDensityRatio(plane.airDensity);

                for (int n = 0; n < info.Nozzles.Length; n++)
                {
                    JetNozzle nozzle = info.Nozzles[n];
                    if (nozzle == null || !nozzle.isActiveAndEnabled) continue;
                    if (nozzle.part != null && nozzle.part.IsDetached()) continue;

                    float abAmount = ReadAfterburnerPeak(nozzle, out Renderer vanillaFlame);
                    float glowLvl = EngineVfxMath.NozzleGlowLevel(nozzle.rpmRatio, nozzle.thrustRatio, abAmount);
                    if (glowLvl < 0.02f && abAmount < 0.015f) continue;

                    NozzleRig rig = AcquireRig(plane, nozzle, vanillaFlame);
                    if (rig == null) continue;
                    rig.SeenFrame = frame;

                    StepRig(rig, abAmount, glowLvl, densityRatio, distLod, tier, dt, now, out float bouncePower);
                    if (rig.CoreShown || rig.GlowShown) activePlumes++;

                    if (bounceCap > 0 && bouncePower > 0.1f && distSq < bounceRangeM * bounceRangeM && plane.radarAlt < 24f)
                    {
                        Transform t = rig.Root.transform;
                        Vector3 bouncePos = t.position - t.forward * (rig.NozzleRadius * 4.5f);
                        InsertBounceCandidate(bouncePos, distSq, bouncePower, bounceCap);
                    }
                }
            }
        }

        // Release rigs that went out of range, shut down, or were destroyed.
        pruneKeys.Clear();
        foreach (KeyValuePair<int, NozzleRig> pair in activeRigs)
        {
            if (pair.Value.SeenFrame != frame || pair.Value.Root == null || pair.Value.Nozzle == null)
                pruneKeys.Add(pair.Key);
        }
        for (int i = 0; i < pruneKeys.Count; i++)
        {
            int key = pruneKeys[i];
            if (activeRigs.TryGetValue(key, out NozzleRig stale))
            {
                DestroyRig(stale);
                activeRigs.Remove(key);
            }
        }

        if ((frame & 255) == 0) PruneCaches();
        UpdateBounceLights(bounceCap, bounceRangeM);
    }

    private void StepRig(NozzleRig rig, float abAmount, float glowLvl, float densityRatio, float distLod,
        byte tier, float dt, float now, out float bouncePower)
    {
        rig.IgnitionBurst = EngineVfxMath.IgnitionBurstStep(rig.PrevAb, abAmount, rig.IgnitionBurst, dt);
        rig.PrevAb = abAmount;
        float flicker = EngineVfxMath.PlumeFlicker(now, rig.Seed);
        rig.ScrollOffset = (rig.ScrollOffset + dt * (2.6f + 4.4f * abAmount)) % 100f;

        // Track ALL vanilla afterburner stage flame renderers so every vanilla pink ring steps aside when our crisp plume runs.
        if (rig.VanillaFlameRendererIds != null)
        {
            for (int f = 0; f < rig.VanillaFlameCount; f++)
            {
                int fid = rig.VanillaFlameRendererIds[f];
                if (fid == 0) continue;
                if (tier >= 2 && abAmount > 0.015f)
                    flameOverrideLod[fid] = distLod;
                else
                    flameOverrideLod.Remove(fid);
            }
        }

        // 1. Inner thermal nozzle liner glow (Tier >= 1).
        // Fade our disc slightly during full afterburner because vanilla's clamped nozzleGlowRenderer already
        // lights the throat; keeps dry military furnace glow at 100% while preventing axial additive stacking.
        bool showGlow = tier >= 1 && glowLvl > 0.02f && distLod > 0.04f;
        if (rig.GlowRenderer != null)
        {
            if (rig.GlowShown != showGlow) { rig.GlowRenderer.enabled = showGlow; rig.GlowShown = showGlow; }
            if (showGlow)
            {
                float gr = rig.NozzleRadius * 0.78f;
                rig.GlowTransform.localScale = new Vector3(gr, gr, 1f);
                EngineVfxMath.NozzleGlowColor(glowLvl, abAmount, out float nr, out float ng, out float nb);
                float abYield = 1f - 0.65f * Mathf.Clamp01(abAmount);
                float alpha = Mathf.Clamp01((0.36f + 0.44f * glowLvl) * abYield * distLod);
                var col = new Color(nr, ng, nb, alpha);
                rig.GlowBlock.SetColor(ShaderIds.BaseColor, col);
                rig.GlowBlock.SetColor(ShaderIds.Color, col);
                rig.GlowRenderer.SetPropertyBlock(rig.GlowBlock);
            }
        }

        // 2 & 3. Mach shock-diamond core + outer shear envelope (Tier >= 2).
        bool showPlume = tier >= 2 && abAmount > 0.015f && distLod > 0.04f;
        bouncePower = 0f;
        if (!showPlume)
        {
            if (rig.CoreRenderer != null && rig.CoreShown) { rig.CoreRenderer.enabled = false; rig.CoreShown = false; }
            if (rig.OuterRenderer != null && rig.OuterShown) { rig.OuterRenderer.enabled = false; rig.OuterShown = false; }
            if (rig.NoiseRenderer != null && rig.NoiseShown) { rig.NoiseRenderer.enabled = false; rig.NoiseShown = false; }
            return;
        }

        EngineVfxMath.PlumeDimensions(abAmount, rig.NozzleRadius, densityRatio, rig.IgnitionBurst, flicker,
            out float coreRad, out float coreLen, out float outerRad, out float outerLen);
        EngineVfxMath.PlumeColors(abAmount, rig.IgnitionBurst, flicker, distLod,
            out float cr, out float cg, out float cb, out float ca,
            out float or, out float og, out float ob, out float oa);

        if (rig.CoreRenderer != null)
        {
            if (!rig.CoreShown) { rig.CoreRenderer.enabled = true; rig.CoreShown = true; }
            rig.CoreTransform.localScale = new Vector3(coreRad, coreRad, coreLen);
            var col = new Color(cr, cg, cb, ca);
            rig.CoreBlock.SetColor(ShaderIds.BaseColor, col);
            rig.CoreBlock.SetColor(ShaderIds.Color, col);
            rig.CoreRenderer.SetPropertyBlock(rig.CoreBlock);
        }

        if (rig.OuterRenderer != null)
        {
            if (!rig.OuterShown) { rig.OuterRenderer.enabled = true; rig.OuterShown = true; }
            rig.OuterTransform.localScale = new Vector3(outerRad, outerRad, outerLen);
            var col = new Color(or, og, ob, oa);
            rig.OuterBlock.SetColor(ShaderIds.BaseColor, col);
            rig.OuterBlock.SetColor(ShaderIds.Color, col);
            rig.OuterRenderer.SetPropertyBlock(rig.OuterBlock);
        }

        // 4. Scrolling turbulent exhaust shear tube (Tier >= 3).
        bool showNoise = tier >= 3 && oa > 0.03f;
        if (rig.NoiseRenderer != null)
        {
            if (rig.NoiseShown != showNoise) { rig.NoiseRenderer.enabled = showNoise; rig.NoiseShown = showNoise; }
            if (showNoise)
            {
                rig.NoiseTransform.localScale = new Vector3(outerRad * 0.88f, outerRad * 0.88f, outerLen * 0.92f);
                var col = new Color(or * 0.55f, og * 0.55f, ob * 0.55f, oa * 0.36f);
                var st = new Vector4(1.35f, 1f, -rig.ScrollOffset, 0f);
                rig.NoiseBlock.SetColor(ShaderIds.BaseColor, col);
                rig.NoiseBlock.SetColor(ShaderIds.Color, col);
                rig.NoiseBlock.SetVector(ShaderIds.BaseMapSt, st);
                rig.NoiseBlock.SetVector(ShaderIds.MainTexSt, st);
                rig.NoiseRenderer.SetPropertyBlock(rig.NoiseBlock);
            }
        }

        bouncePower = abAmount * flicker * (1f + 0.35f * rig.IgnitionBurst);
    }

    private void InsertBounceCandidate(Vector3 pos, float distSq, float power, int cap)
    {
        int slot = -1;
        for (int k = 0; k < cap; k++)
        {
            if (distSq < bounceDistSqs[k]) { slot = k; break; }
        }
        if (slot < 0) return;
        for (int k = cap - 1; k > slot; k--)
        {
            bouncePositions[k] = bouncePositions[k - 1];
            bounceDistSqs[k] = bounceDistSqs[k - 1];
            bounceStrengths[k] = bounceStrengths[k - 1];
        }
        bouncePositions[slot] = pos;
        bounceDistSqs[slot] = distSq;
        bounceStrengths[slot] = power;
    }

    private void UpdateBounceLights(int cap, float rangeM)
    {
        activeBounceLights = 0;
        if (cap <= 0 || Datum.origin == null)
        {
            DisableBounceLights();
            return;
        }
        EnsureBounceLights();
        for (int i = 0; i < bounceLights.Length; i++)
        {
            Light light = bounceLights[i];
            if (light == null) continue;
            if (i >= cap || bounceStrengths[i] <= 0.05f || !FxFrame.TryClaimPointLight(bounceDistSqs[i], priority: false))
            {
                if (light.enabled) light.enabled = false;
                continue;
            }
            float lod = FxFrame.DistanceLod(bounceDistSqs[i], rangeM * 0.5f, rangeM);
            light.transform.position = bouncePositions[i];
            light.intensity = 4.2f * bounceStrengths[i] * lod;
            light.range = 32f + 16f * bounceStrengths[i];
            if (!light.enabled) light.enabled = true;
            activeBounceLights++;
        }
    }

    private void EnsureBounceLights()
    {
        if (lightRoot != null && bounceLights != null) return;
        lightRoot = new GameObject("BoscaliEngineBounceLights") { hideFlags = HideFlags.DontSave };
        lightRoot.transform.SetParent(Datum.origin, false);
        bounceLights = new Light[MaxBounceLights];
        for (int i = 0; i < MaxBounceLights; i++)
        {
            var go = new GameObject("Bounce_" + i) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(lightRoot.transform, false);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.56f, 0.22f);
            light.shadows = LightShadows.None;
            light.renderMode = LightRenderMode.Auto;
            light.enabled = false;
            bounceLights[i] = light;
        }
    }

    private void DisableBounceLights()
    {
        activeBounceLights = 0;
        if (bounceLights == null) return;
        for (int i = 0; i < bounceLights.Length; i++)
            if (bounceLights[i] != null && bounceLights[i].enabled) bounceLights[i].enabled = false;
    }

    private CraftCache GetCraftCache(Aircraft plane)
    {
        int id = plane.GetInstanceID();
        if (!craftCache.TryGetValue(id, out CraftCache cache) || cache.Aircraft != plane)
        {
            cache = new CraftCache
            {
                Aircraft = plane,
                // Check by component type name so Core never references BoscaliSummer.Features.*.
                HasCustomThrustFx = plane.GetComponent("AircraftThrustFx") != null,
                Nozzles = plane.nozzles is { Length: > 0 } listed ? listed : plane.GetComponentsInChildren<JetNozzle>(true),
            };
            craftCache[id] = cache;
        }
        cache.SeenFrame = frame;
        return cache;
    }

    private static float ReadAfterburnerPeak(JetNozzle nozzle, out Renderer flameRenderer)
    {
        flameRenderer = null;
        float peak = 0f;
        JetNozzle.Afterburner[] stages = nozzle.afterburners;
        if (stages == null) return 0f;
        for (int i = 0; i < stages.Length; i++)
        {
            JetNozzle.Afterburner stage = stages[i];
            if (stage == null) continue;
            if (flameRenderer == null && GameRefs.VfxRefs.JetAfterburnerFlameRef != null)
                flameRenderer = GameRefs.VfxRefs.JetAfterburnerFlameRef(stage);
            if (GameRefs.VfxRefs.JetAfterburnerThrottleStartRef != null &&
                GameRefs.VfxRefs.JetAfterburnerThrottleEndRef != null)
            {
                float start = GameRefs.VfxRefs.JetAfterburnerThrottleStartRef(stage);
                float end = GameRefs.VfxRefs.JetAfterburnerThrottleEndRef(stage);
                if (start >= 1f || end <= start) continue;
            }
            float amt = GameRefs.VfxRefs.JetAfterburnerAmountRef != null
                ? GameRefs.VfxRefs.JetAfterburnerAmountRef(stage)
                : 0f;
            if (amt > peak) peak = amt;
        }
        return Mathf.Clamp01(peak);
    }

    private NozzleRig AcquireRig(Aircraft plane, JetNozzle nozzle, Renderer vanillaFlame)
    {
        int id = nozzle.GetInstanceID();
        if (activeRigs.TryGetValue(id, out NozzleRig existing) && existing.Root != null)
            return existing;
        if (activeRigs.Count >= MaxActiveRigs) return null;

        Transform anchor = nozzle.thrustTransform != null ? nozzle.thrustTransform : nozzle.transform;
        if (anchor == null) return null;

        // Measure physical nozzle exit radius from nozzleGlowRenderer or thrust rating.
        float measuredExtent = 0f;
        Vector3 localExitOffset = Vector3.zero;
        if (vanillaFlame != null)
        {
            Vector3 rel = anchor.InverseTransformPoint(vanillaFlame.transform.position);
            localExitOffset = new Vector3(0f, 0f, Mathf.Clamp(rel.z, -1.2f, 0.5f));
            if (vanillaFlame.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Vector3 ext = Vector3.Scale(mf.sharedMesh.bounds.extents, vanillaFlame.transform.lossyScale);
                measuredExtent = Mathf.Max(ext.x, ext.y) * 0.85f;
            }
        }
        float radius = EngineVfxMath.EstimateNozzleRadius(nozzle.GetMaxThrust(), measuredExtent);

        int layer = plane.gameObject.layer;
        var rootGo = new GameObject("BoscaliEnginePlume") { hideFlags = HideFlags.DontSave, layer = layer };
        rootGo.transform.SetParent(anchor, false);
        rootGo.transform.SetLocalPositionAndRotation(localExitOffset, Quaternion.identity);
        rootGo.transform.localScale = Vector3.one;

        int[] flameIds = null;
        int flameCount = 0;
        JetNozzle.Afterburner[] stages = nozzle.afterburners;
        if (stages != null && stages.Length > 0 && GameRefs.VfxRefs.JetAfterburnerFlameRef != null)
        {
            flameIds = new int[stages.Length];
            for (int s = 0; s < stages.Length; s++)
            {
                if (stages[s] == null) continue;
                Renderer fr = GameRefs.VfxRefs.JetAfterburnerFlameRef(stages[s]);
                if (fr != null) flameIds[flameCount++] = fr.GetInstanceID();
            }
        }

        var rig = new NozzleRig
        {
            Nozzle = nozzle,
            Aircraft = plane,
            VanillaFlameRenderer = vanillaFlame,
            VanillaFlameRendererIds = flameIds,
            VanillaFlameCount = flameCount,
            NozzleRadius = radius,
            Seed = ((uint)(id * 73856093) & 0xFFFFu) / 65536f,
            Root = rootGo,
        };

        if (matCore != null && meshCore != null)
        {
            rig.CoreRenderer = CreatePart(rootGo.transform, "Core", meshCore, matCore, layer, out rig.CoreTransform, out rig.CoreBlock);
            rig.CoreTransform.localPosition = new Vector3(0f, 0f, -0.10f);
        }
        if (matOuter != null && meshOuter != null)
        {
            rig.OuterRenderer = CreatePart(rootGo.transform, "Outer", meshOuter, matOuter, layer, out rig.OuterTransform, out rig.OuterBlock);
            rig.OuterTransform.localPosition = new Vector3(0f, 0f, -0.05f);
        }
        if (matNoise != null && meshNoiseTube != null)
            rig.NoiseRenderer = CreatePart(rootGo.transform, "Noise", meshNoiseTube, matNoise, layer, out rig.NoiseTransform, out rig.NoiseBlock);
        if (matGlow != null && meshDisc != null)
        {
            rig.GlowRenderer = CreatePart(rootGo.transform, "Glow", meshDisc, matGlow, layer, out rig.GlowTransform, out rig.GlowBlock);
            // Tuck thermal liner glow slightly inside the nozzle throat so it illuminates the cavity without spilling over the rear wings.
            rig.GlowTransform.localPosition = new Vector3(0f, 0f, 0.08f);
        }

        activeRigs[id] = rig;
        return rig;
    }

    private static MeshRenderer CreatePart(Transform parent, string name, Mesh mesh, Material material, int layer,
        out Transform childTransform, out MaterialPropertyBlock block)
    {
        var go = new GameObject(name) { hideFlags = HideFlags.DontSave, layer = layer };
        childTransform = go.transform;
        childTransform.SetParent(parent, false);
        childTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        childTransform.localScale = Vector3.one;

        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        mr.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        mr.enabled = false;
        block = new MaterialPropertyBlock();
        return mr;
    }

    private bool EnsureAssets()
    {
        if (assetsReady && matCore != null && meshCore != null) return true;
        assetsReady = true;

        Shader shader = Shader.Find("CloudAware/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (!MaterialPool.IsUsable(shader)) return false;

        Texture2D texCore = LoadTex(TexShockDiamond, linear: false, repeat: false, BuildFallbackDiamond);
        Texture2D texOuter = LoadTex(TexOuterPlume, linear: false, repeat: false, BuildFallbackPlume);
        Texture2D texNoise = LoadTex(TexNoiseTile, linear: true, repeat: true, BuildFallbackNoise);
        Texture2D texGlow = LoadTex(TexNozzleGlow, linear: false, repeat: false, BuildFallbackGlow);

        matCore = CreateAdditiveMat(MatKeyCore, shader, texCore, 49f);
        matOuter = CreateAdditiveMat(MatKeyOuter, shader, texOuter, 47f);
        matNoise = CreateAdditiveMat(MatKeyNoise, shader, texNoise, 46f);
        matGlow = CreateAdditiveMat(MatKeyGlow, shader, texGlow, 45f);

        // 2 crossed planes per layer halves additive overdraw vs 3+4 and keeps individual Mach diamonds razor-sharp.
        if (meshCore == null) meshCore = BuildCrossedPlumeMesh("EngineVfx_Core", 2, 0.86f, 0.56f);
        if (meshOuter == null) meshOuter = BuildCrossedPlumeMesh("EngineVfx_Outer", 2, 0.96f, 0.78f);
        if (meshNoiseTube == null) meshNoiseTube = BuildNoiseTubeMesh("EngineVfx_Noise", 10, 6);
        if (meshDisc == null) meshDisc = BuildDiscMesh("EngineVfx_Disc");
        return matCore != null;
    }

    private static Material CreateAdditiveMat(string key, Shader shader, Texture2D tex, float queueOffset)
    {
        Material m = MaterialPool.GetOrCreate(key, shader);
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent + (int)queueOffset;
        SetFloat(m, ShaderIds.Surface, 1f);
        SetFloat(m, ShaderIds.Blend, 2f);
        SetFloat(m, ShaderIds.Mode, 4f);
        SetFloat(m, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        SetFloat(m, ShaderIds.DstBlend, (float)BlendMode.One);
        SetFloat(m, ShaderIds.SrcBlendAlpha, (float)BlendMode.One);
        SetFloat(m, ShaderIds.DstBlendAlpha, (float)BlendMode.One);
        SetFloat(m, ShaderIds.ZWrite, 0f);
        SetFloat(m, ShaderIds.Cull, (float)CullMode.Off);
        SetFloat(m, ShaderIds.SoftParticlesEnabled, 1f);
        SetFloat(m, ShaderIds.SoftParticlesNearFadeDistance, 0f);
        SetFloat(m, ShaderIds.SoftParticlesFarFadeDistance, 1f);
        SetFloat(m, ShaderIds.QueueOffset, queueOffset);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.DisableKeyword("_DISTORTION_ON");
        if (tex != null)
        {
            if (m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, tex);
            if (m.HasProperty(ShaderIds.MainTex)) m.SetTexture(ShaderIds.MainTex, tex);
        }
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, Color.white);
        if (m.HasProperty(ShaderIds.Color)) m.SetColor(ShaderIds.Color, Color.white);
        return m;
    }

    private static void SetFloat(Material m, int id, float value)
    {
        if (m.HasProperty(id)) m.SetFloat(id, value);
    }

    private Texture2D LoadTex(string logicalName, bool linear, bool repeat, Func<Texture2D> fallback)
    {
        Texture2D tex = AssetStore.Texture(logicalName, mipChain: true, linear: linear);
        if (tex == null && fallback != null)
        {
            tex = fallback();
            if (tex != null)
            {
                tex.hideFlags = HideFlags.HideAndDontSave;
                fallbackTextures.Add(tex);
            }
        }
        if (tex != null)
        {
            tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Trilinear;
        }
        return tex;
    }

    private static Mesh BuildCrossedPlumeMesh(string name, int planes, float bow, float tailTaper)
    {
        const int segs = 8;
        int vpp = (segs + 1) * 2;
        var verts = new Vector3[planes * vpp];
        var uvs = new Vector2[planes * vpp];
        var tris = new int[planes * segs * 6];
        for (int p = 0; p < planes; p++)
        {
            float angle = p * Mathf.PI / planes;
            var right = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            int vb = p * vpp;
            int tb = p * segs * 6;
            for (int s = 0; s <= segs; s++)
            {
                float u = s / (float)segs;
                float halfW = Mathf.Lerp(bow, tailTaper, u * u);
                if (u > 0.08f && u < 0.85f) halfW *= 1f + 0.07f * Mathf.Sin(u * Mathf.PI);
                int idx = vb + s * 2;
                verts[idx] = -right * halfW + new Vector3(0f, 0f, -u);
                verts[idx + 1] = right * halfW + new Vector3(0f, 0f, -u);
                uvs[idx] = new Vector2(u, 0f);
                uvs[idx + 1] = new Vector2(u, 1f);
            }
            for (int s = 0; s < segs; s++)
            {
                int i0 = vb + s * 2;
                int t = tb + s * 6;
                tris[t] = i0; tris[t + 1] = i0 + 2; tris[t + 2] = i0 + 1;
                tris[t + 3] = i0 + 1; tris[t + 4] = i0 + 2; tris[t + 5] = i0 + 3;
            }
        }
        var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Mesh BuildNoiseTubeMesh(string name, int radialSegs, int axialSegs)
    {
        int ring = radialSegs + 1;
        var verts = new Vector3[ring * (axialSegs + 1)];
        var uvs = new Vector2[verts.Length];
        var cols = new Color[verts.Length];
        var tris = new int[radialSegs * axialSegs * 6];
        for (int a = 0; a <= axialSegs; a++)
        {
            float t = a / (float)axialSegs;
            float radius = Mathf.Lerp(0.62f, 0.94f, t);
            float alpha = Mathf.SmoothStep(0f, 1f, t / 0.16f) * Mathf.SmoothStep(0f, 1f, (1f - t) / 0.42f);
            for (int r = 0; r <= radialSegs; r++)
            {
                float v = r / (float)radialSegs;
                float theta = v * Mathf.PI * 2f;
                int idx = a * ring + r;
                verts[idx] = new Vector3(Mathf.Cos(theta) * radius, Mathf.Sin(theta) * radius, -t);
                uvs[idx] = new Vector2(t, v);
                cols[idx] = new Color(1f, 1f, 1f, alpha);
            }
        }
        int k = 0;
        for (int a = 0; a < axialSegs; a++)
        {
            for (int r = 0; r < radialSegs; r++)
            {
                int i0 = a * ring + r;
                int i1 = i0 + 1;
                int i2 = i0 + ring;
                int i3 = i2 + 1;
                tris[k++] = i0; tris[k++] = i2; tris[k++] = i1;
                tris[k++] = i1; tris[k++] = i2; tris[k++] = i3;
            }
        }
        var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.colors = cols;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Mesh BuildDiscMesh(string name)
    {
        var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
        mesh.vertices = new[]
        {
            new Vector3(-1f, -1f, -0.02f),
            new Vector3(1f, -1f, -0.02f),
            new Vector3(-1f, 1f, -0.02f),
            new Vector3(1f, 1f, -0.02f),
        };
        mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static Texture2D BuildFallbackDiamond()
    {
        const int w = 64, h = 32;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "EngineVfx.FallbackDiamond" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h * 2f - 1f;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float edge = (1f - u) * Mathf.SmoothStep(0f, 1f, u / 0.08f);
                float wave = 0.5f + 0.5f * Mathf.Cos(u * Mathf.PI * 10f);
                float rad = Mathf.Abs(v) / Mathf.Max(0.08f, 0.62f * (1f - 0.55f * u) * (0.55f + 0.45f * wave));
                px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Exp(-rad * rad * 4.5f) * edge * (0.65f + 0.55f * wave)));
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackPlume()
    {
        const int w = 64, h = 32;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "EngineVfx.FallbackPlume" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h * 2f - 1f;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float fadeU = Mathf.SmoothStep(0f, 1f, u / 0.06f) * Mathf.Pow(1f - u, 1.4f);
                px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Exp(-v * v * 5.2f) * fadeU));
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackNoise()
    {
        const int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "EngineVfx.FallbackNoise" };
        var px = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float fy = y / (float)s * Mathf.PI * 2f;
            for (int x = 0; x < s; x++)
            {
                float fx = x / (float)s * Mathf.PI * 2f;
                float n = Mathf.Clamp01(0.5f + 0.25f * Mathf.Sin(fx * 2f + Mathf.Cos(fy * 3f)) + 0.15f * Mathf.Sin(fx * 5f - fy * 4f));
                px[y * s + x] = new Color(n, n, n, 1f);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackGlow()
    {
        const int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "EngineVfx.FallbackGlow" };
        var px = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float v = (y + 0.5f) / s * 2f - 1f;
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Clamp01(Mathf.Exp(-r * r * 3.8f) * (1f - Mathf.SmoothStep(0.75f, 1f, r)));
                px[y * s + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private void PruneCaches()
    {
        pruneKeys.Clear();
        foreach (KeyValuePair<int, CraftCache> pair in craftCache)
            if (frame - pair.Value.SeenFrame > 600 || pair.Value.Aircraft == null) pruneKeys.Add(pair.Key);
        for (int i = 0; i < pruneKeys.Count; i++) craftCache.Remove(pruneKeys[i]);

        pruneKeys.Clear();
        foreach (KeyValuePair<int, RendererMpbEntry> pair in mpbCache)
            if (pair.Value.Renderer == null) pruneKeys.Add(pair.Key);
        for (int i = 0; i < pruneKeys.Count; i++) mpbCache.Remove(pruneKeys[i]);
    }

    private static void DestroyRig(NozzleRig rig)
    {
        if (rig.VanillaFlameRendererIds != null)
        {
            for (int f = 0; f < rig.VanillaFlameCount; f++)
            {
                if (rig.VanillaFlameRendererIds[f] != 0)
                    flameOverrideLod.Remove(rig.VanillaFlameRendererIds[f]);
            }
        }
        if (rig.Root != null) UnityEngine.Object.Destroy(rig.Root);
    }

    private void ClearRigs()
    {
        foreach (NozzleRig rig in activeRigs.Values) DestroyRig(rig);
        activeRigs.Clear();
        flameOverrideLod.Clear();
        activePlumes = 0;
    }

    internal void Reset()
    {
        ClearRigs();
        craftCache.Clear();
        mpbCache.Clear();
        pruneKeys.Clear();
        if (lightRoot != null) UnityEngine.Object.Destroy(lightRoot);
        lightRoot = null;
        bounceLights = null;
        activeBounceLights = 0;
        frame = 0;
    }

    internal void ReleaseResources()
    {
        Reset();
        assetsReady = false;
        matCore = matOuter = matNoise = matGlow = null;
        DestroyMesh(ref meshCore);
        DestroyMesh(ref meshOuter);
        DestroyMesh(ref meshNoiseTube);
        DestroyMesh(ref meshDisc);
        for (int i = 0; i < fallbackTextures.Count; i++)
            if (fallbackTextures[i] != null) UnityEngine.Object.Destroy(fallbackTextures[i]);
        fallbackTextures.Clear();
        if (ReferenceEquals(Live, this)) Live = null;
    }

    private static void DestroyMesh(ref Mesh mesh)
    {
        if (mesh != null) { UnityEngine.Object.Destroy(mesh); mesh = null; }
    }
}
