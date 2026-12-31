using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Airframes.Domain;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>
/// Declarative descriptor for a single nozzle, slot exhaust, booster bell, tilt-duct,
/// lift-fan, or proprotor emitter managed by <see cref="AircraftThrustFx"/>.
/// Plume meshes always emit along the anchor's local <c>-Z</c> axis starting at <see cref="LocalOffset"/>.
/// </summary>
public struct AircraftThrustEmitterSpec
{
    public Transform Anchor;
    public AircraftThrustProfile Profile;
    public int GroupId;
    public Vector3 LocalOffset;
    public Quaternion LocalRotation;
    public float Scale;
    public Vector3 WashLocalOffset;
    public Renderer ExternalGlowRenderer;
    public Renderer ExternalAfterburnerRenderer;
    public bool DriveExternalGlowOnly;
    public bool DriveExternalAfterburnerOnly;
    public bool NoTurbulence; // the scrolling shell has a hard outline against a black sky

    public static AircraftThrustEmitterSpec Create(
        Transform anchor,
        AircraftThrustPreset preset,
        int groupId = 0,
        float scale = 1f,
        Vector3 localOffset = default,
        Quaternion? localRotation = null,
        Renderer externalGlowRenderer = null,
        Renderer externalAfterburnerRenderer = null)
    {
        return new AircraftThrustEmitterSpec
        {
            Anchor = anchor,
            Profile = AircraftThrustProfile.ForPreset(preset),
            GroupId = groupId,
            Scale = scale <= 0f ? 1f : scale,
            LocalOffset = localOffset,
            LocalRotation = localRotation.HasValue ? localRotation.Value : Quaternion.identity,
            ExternalGlowRenderer = externalGlowRenderer,
            ExternalAfterburnerRenderer = externalAfterburnerRenderer,
        };
    }

    public static AircraftThrustEmitterSpec Create(
        Transform anchor,
        AircraftThrustProfile profile,
        int groupId = 0,
        float scale = 1f,
        Vector3 localOffset = default,
        Quaternion? localRotation = null,
        Renderer externalGlowRenderer = null,
        Renderer externalAfterburnerRenderer = null)
    {
        return new AircraftThrustEmitterSpec
        {
            Anchor = anchor,
            Profile = profile,
            GroupId = groupId,
            Scale = scale <= 0f ? 1f : scale,
            LocalOffset = localOffset,
            LocalRotation = localRotation.HasValue ? localRotation.Value : Quaternion.identity,
            ExternalGlowRenderer = externalGlowRenderer,
            ExternalAfterburnerRenderer = externalAfterburnerRenderer,
        };
    }
}

/// <summary>
/// Standardized zero-allocation thrust, Mach-diamond afterburner, shear-plume,
/// inner nozzle thermal glow, duct/rotor airflow wash, and heat-shimmer controller.
/// </summary>
public sealed class AircraftThrustFx : MonoBehaviour
{
    public const string TexShockDiamond = "BoscaliSummer.Fx.Thrust.thrust_shock_diamond.png";
    public const string TexOuterPlume = "BoscaliSummer.Fx.Thrust.thrust_outer_plume.png";
    public const string TexNoiseTile = "BoscaliSummer.Fx.Thrust.thrust_noise_tile.png";
    public const string TexNozzleGlow = "BoscaliSummer.Fx.Thrust.thrust_nozzle_glow.png";
    public const string TexAirflowRing = "BoscaliSummer.Fx.Thrust.thrust_airflow_ring.png";
    public const string TexHeatWarp = "BoscaliSummer.Fx.Thrust.thrust_heat_warp.png";

    private const float SeaLevelDensityKgM3 = 1.225f;

    private const string MatKeyCore = "BoscaliSummer.ThrustFx.Core";
    private const string MatKeyOuter = "BoscaliSummer.ThrustFx.Outer";
    private const string MatKeyNoise = "BoscaliSummer.ThrustFx.Noise";
    private const string MatKeyGlow = "BoscaliSummer.ThrustFx.Glow";
    private const string MatKeyWash = "BoscaliSummer.ThrustFx.Wash";
    private const string MatKeyShimmer = "BoscaliSummer.ThrustFx.Shimmer";

    private const float DistantNoiseCullM = 1800f;

    private static bool assetsInitialized;
    private static bool assetsHaveDistortion;
    private static Material matCore;
    private static Material matOuter;
    private static Material matNoise;
    private static Material matGlow;
    private static Material matWash;
    private static Material matShimmer;

    private static Mesh meshCore;
    private static Mesh meshOuter;
    private static Mesh meshNoiseTube;
    private static Mesh meshDisc;
    private static Mesh meshShimmer;
    private static readonly List<Texture2D> fallbackTextures = new List<Texture2D>(6);

    private sealed class EmitterRig
    {
        public AircraftThrustProfile Profile;
        public int GroupId;
        public float Seed;
        public float Scale;
        public AircraftThrustInput PendingInput;
        public AircraftThrustState State;

        public Transform Root;
        public UnitPart OwnerPart;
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

        public Transform WashTransform;
        public MeshRenderer WashRenderer;
        public MaterialPropertyBlock WashBlock;
        public float WashAngle;
        public bool WashShown;

        public Transform ShimmerTransform;
        public MeshRenderer ShimmerRenderer;
        public MaterialPropertyBlock ShimmerBlock;
        public bool ShimmerShown;

        public Renderer ExternalGlowRenderer;
        public MaterialPropertyBlock ExternalGlowBlock;
        public bool ExternalGlowDirty;

        public Renderer ExternalAbRenderer;
        public MaterialPropertyBlock ExternalAbBlock;
        public bool ExternalAbHasNative;
        public bool ExternalAbShown;
    }

    private Aircraft aircraft;
    private EmitterRig[] rigs = Array.Empty<EmitterRig>();
    private bool autoSampleThrottle;
    private float globalSuppression = 1f;
    private bool forceShutdown;
    private bool distanceCulled;

    public int EmitterCount => rigs.Length;

    /// <summary>
    /// Installs or replaces a standardized <see cref="AircraftThrustFx"/> controller on <paramref name="aircraft"/>.
    /// Safe to call in headless mode (no meshes or materials are allocated when batch/headless).
    /// </summary>
    public static AircraftThrustFx Install(
        Aircraft aircraft,
        AircraftThrustEmitterSpec[] emitters,
        bool autoSampleThrottle = false)
    {
        if (aircraft == null) return null;
        AircraftThrustFx existing = aircraft.GetComponent<AircraftThrustFx>();
        if (existing != null) existing.ClearRigs();
        AircraftThrustFx fx = existing != null ? existing : aircraft.gameObject.AddComponent<AircraftThrustFx>();
        fx.aircraft = aircraft;
        fx.autoSampleThrottle = autoSampleThrottle;
        fx.globalSuppression = 1f;
        fx.forceShutdown = false;
        fx.BuildRigs(emitters);
        return fx;
    }

    /// <summary>
    /// Convenience single-preset installer attaching identical rigs to multiple nozzle anchors.
    /// </summary>
    public static AircraftThrustFx Install(
        Aircraft aircraft,
        AircraftThrustPreset preset,
        Transform[] anchors,
        float scale = 1f,
        bool autoSampleThrottle = true)
    {
        if (aircraft == null || anchors == null || anchors.Length == 0) return null;
        var specs = new AircraftThrustEmitterSpec[anchors.Length];
        AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(preset);
        for (int i = 0; i < anchors.Length; i++)
            specs[i] = AircraftThrustEmitterSpec.Create(anchors[i], profile, 0, scale);
        return Install(aircraft, specs, autoSampleThrottle);
    }

    /// <summary>Sets an input snapshot for every emitter matching <paramref name="groupId"/>.</summary>
    public void SetGroup(int groupId, in AircraftThrustInput input)
    {
        for (int i = 0; i < rigs.Length; i++)
        {
            if (rigs[i].GroupId == groupId)
                rigs[i].PendingInput = input;
        }
    }

    /// <summary>Sets an input snapshot for a single emitter by index.</summary>
    public void SetInput(int emitterIndex, in AircraftThrustInput input)
    {
        if (emitterIndex >= 0 && emitterIndex < rigs.Length)
            rigs[emitterIndex].PendingInput = input;
    }

    /// <summary>Triggers a smooth shutdown fade across all emitters.</summary>
    public void SetShutdown(bool shutDown)
    {
        forceShutdown = shutDown;
    }

    /// <summary>Updates all emitters immediately using the supplied <paramref name="profile"/> scale override on a group.</summary>
    public void SetGroupScale(int groupId, float scale)
    {
        float s = scale <= 0f ? 1f : scale;
        for (int i = 0; i < rigs.Length; i++)
        {
            if (rigs[i].GroupId == groupId)
                rigs[i].Scale = s;
        }
    }

    /// <summary>
    /// Reads the peak live native <see cref="JetNozzle.Afterburner"/> output from <paramref name="nozzle"/>.
    /// Sets <paramref name="hasConfiguredStage"/> when the nozzle owns at least one active afterburner stage
    /// (ignoring unconfigured stock defaults with <c>throttleStart &gt;= 1</c>).
    /// </summary>
    public static float ReadNativeAfterburner(JetNozzle nozzle, out bool hasConfiguredStage)
    {
        hasConfiguredStage = false;
        if (nozzle == null || nozzle.afterburners == null) return 0f;
        float peak = 0f;
        for (int i = 0; i < nozzle.afterburners.Length; i++)
        {
            JetNozzle.Afterburner stage = nozzle.afterburners[i];
            if (stage == null || stage.throttleStart >= 1f || stage.throttleEnd <= stage.throttleStart) continue;
            hasConfiguredStage = true;
            if (stage.afterburnerAmount > peak) peak = stage.afterburnerAmount;
        }
        return Mathf.Clamp01(peak);
    }

    /// <summary>Clears cached procedural meshes and fallback textures on mod teardown.</summary>
    public static void ReleaseCachedAssets()
    {
        assetsInitialized = false;
        assetsHaveDistortion = false;
        matCore = null;
        matOuter = null;
        matNoise = null;
        matGlow = null;
        matWash = null;
        matShimmer = null;

        DestroyMesh(ref meshCore);
        DestroyMesh(ref meshOuter);
        DestroyMesh(ref meshNoiseTube);
        DestroyMesh(ref meshDisc);
        DestroyMesh(ref meshShimmer);

        for (int i = 0; i < fallbackTextures.Count; i++)
        {
            if (fallbackTextures[i] != null)
                Object.Destroy(fallbackTextures[i]);
        }
        fallbackTextures.Clear();
    }

    private void Awake()
    {
        if (aircraft == null)
            aircraft = GetComponent<Aircraft>();
    }

    private void OnDestroy()
    {
        ClearRigs();
    }

    private void LateUpdate()
    {
        if (rigs.Length == 0 || Application.isBatchMode || GameManager.IsHeadless) return;

        ref readonly VisualProfile vp = ref FxBus.Profile;
        bool isFocus = aircraft != null &&
            (GameManager.IsLocalAircraft(aircraft) || ReferenceEquals(aircraft, FxFrame.FollowingUnit));
        float distSq = FxFrame.SqrDistanceToCamera(transform.position);
        float maxRangeM = vp.EnginePlumeRangeM > 0f
            ? vp.EnginePlumeRangeM
            : (vp.VanillaParticleCullM > 0f ? vp.VanillaParticleCullM : 4000f);

        if (!isFocus && maxRangeM > 0f && distSq > maxRangeM * maxRangeM)
        {
            if (!distanceCulled)
            {
                distanceCulled = true;
                HideAllRigs();
            }
            return;
        }
        distanceCulled = false;

        bool allowNoise = isFocus
            ? vp.EnginePlumeTier >= 1
            : (vp.EnginePlumeTier >= 2 && distSq <= DistantNoiseCullM * DistantNoiseCullM);
        bool allowShimmer = vp.HeatHazeCullM > 0f && vp.EnginePlumeTier >= 2 &&
            distSq <= vp.HeatHazeCullM * vp.HeatHazeCullM;

        float dt = Time.deltaTime;
        float now = Time.time;
        bool dead = forceShutdown || (aircraft != null && aircraft.disabled);
        float density = ReadAirDensity();

        float autoThrottle = 0f;
        bool autoIgnition = true;
        if (autoSampleThrottle && aircraft != null && !dead)
        {
            ControlInputs inp = aircraft.GetInputs();
            autoThrottle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
            autoIgnition = aircraft.Ignition;
        }

        for (int i = 0; i < rigs.Length; i++)
        {
            EmitterRig rig = rigs[i];
            if (rig.Root == null) continue;

            bool rigDead = dead || (rig.OwnerPart != null && rig.OwnerPart.IsDetached());
            AircraftThrustInput input = rig.PendingInput;
            if (autoSampleThrottle)
            {
                bool autoDead = rigDead || !autoIgnition;
                input = AircraftThrustInput.FromThrottle(
                    autoDead ? 0f : autoThrottle,
                    autoDead ? 0f : Mathf.Max(0.25f, autoThrottle),
                    rig.Profile.AbThreshold,
                    density,
                    globalSuppression,
                    autoDead ? 0f : 1f,
                    autoDead);
            }
            else
            {
                float d = input.AirDensity > 0f ? input.AirDensity : density;
                input = new AircraftThrustInput(
                    input.Throttle,
                    input.Afterburner,
                    input.RpmRatio,
                    d,
                    input.Suppression * globalSuppression,
                    rigDead ? 0f : input.PowerFactor,
                    rigDead || input.IsShutDown);
            }

            rig.State.Step(rig.Profile, in input, dt, now, rig.Seed, out AircraftThrustOutput o);
            ApplyRigOutput(rig, in o, dt, allowNoise, allowShimmer);
        }
    }

    private void HideAllRigs()
    {
        for (int i = 0; i < rigs.Length; i++)
        {
            EmitterRig rig = rigs[i];
            if (rig.CoreRenderer != null && rig.CoreShown) { rig.CoreRenderer.enabled = false; rig.CoreShown = false; }
            if (rig.OuterRenderer != null && rig.OuterShown) { rig.OuterRenderer.enabled = false; rig.OuterShown = false; }
            if (rig.NoiseRenderer != null && rig.NoiseShown) { rig.NoiseRenderer.enabled = false; rig.NoiseShown = false; }
            if (rig.GlowRenderer != null && rig.GlowShown) { rig.GlowRenderer.enabled = false; rig.GlowShown = false; }
            if (rig.WashRenderer != null && rig.WashShown) { rig.WashRenderer.enabled = false; rig.WashShown = false; }
            if (rig.ShimmerRenderer != null && rig.ShimmerShown) { rig.ShimmerRenderer.enabled = false; rig.ShimmerShown = false; }
            if (rig.ExternalAbRenderer != null && rig.ExternalAbHasNative && rig.ExternalAbShown)
            {
                rig.ExternalAbRenderer.enabled = false;
                rig.ExternalAbShown = false;
            }
        }
    }

    private float ReadAirDensity()
    {
        if (aircraft != null && aircraft.airDensity > 0f)
            return AircraftThrustDomain.Clamp01(aircraft.airDensity / SeaLevelDensityKgM3);
        float alt = transform.position.y;
        if (Datum.origin != null)
            alt = transform.position.y - Datum.origin.position.y;
        return AircraftThrustDomain.ComputeIsaAirDensity(alt);
    }

    private static void ApplyRigOutput(EmitterRig rig, in AircraftThrustOutput o, float dt, bool allowNoise, bool allowShimmer)
    {
        float s = rig.Scale;

        // 1. Shock-diamond core (never UV-scrolled so diamonds remain locked to nozzle shock train).
        if (rig.CoreRenderer != null)
        {
            if (o.CoreVisible != rig.CoreShown)
            {
                rig.CoreRenderer.enabled = o.CoreVisible;
                rig.CoreShown = o.CoreVisible;
            }
            if (o.CoreVisible)
            {
                rig.CoreTransform.localScale = new Vector3(o.CoreRadiusX * s, o.CoreRadiusY * s, o.CoreLength * s);
                Color c = new Color(o.CoreColor.R, o.CoreColor.G, o.CoreColor.B, o.CoreAlpha);
                rig.CoreBlock.SetColor(ShaderIds.BaseColor, c);
                rig.CoreBlock.SetColor(ShaderIds.Color, c);
                rig.CoreRenderer.SetPropertyBlock(rig.CoreBlock);
            }
        }

        // 2. Outer turbulent shear-layer envelope.
        if (rig.OuterRenderer != null)
        {
            if (o.OuterVisible != rig.OuterShown)
            {
                rig.OuterRenderer.enabled = o.OuterVisible;
                rig.OuterShown = o.OuterVisible;
            }
            if (o.OuterVisible)
            {
                rig.OuterTransform.localScale = new Vector3(o.OuterRadiusX * s, o.OuterRadiusY * s, o.OuterLength * s);
                Color c = new Color(o.OuterColor.R, o.OuterColor.G, o.OuterColor.B, o.OuterAlpha);
                rig.OuterBlock.SetColor(ShaderIds.BaseColor, c);
                rig.OuterBlock.SetColor(ShaderIds.Color, c);
                rig.OuterRenderer.SetPropertyBlock(rig.OuterBlock);
            }
        }

        // 3. Seamless UV-scrolling turbulence shell (phase accumulated smoothly via dt).
        if (rig.NoiseRenderer != null)
        {
            bool showNoise = allowNoise && o.OuterVisible && o.OuterAlpha > 0.03f;
            if (showNoise != rig.NoiseShown)
            {
                rig.NoiseRenderer.enabled = showNoise;
                rig.NoiseShown = showNoise;
            }
            if (showNoise)
            {
                rig.NoiseTransform.localScale = new Vector3(o.OuterRadiusX * 0.92f * s, o.OuterRadiusY * 0.92f * s, o.OuterLength * 0.96f * s);
                Color c = new Color(o.OuterColor.R * 0.85f, o.OuterColor.G * 0.85f, o.OuterColor.B * 0.85f, o.OuterAlpha * 0.55f);
                Vector4 st = new Vector4(1.4f, 1.0f, -o.ScrollOffset, 0f);
                rig.NoiseBlock.SetColor(ShaderIds.BaseColor, c);
                rig.NoiseBlock.SetColor(ShaderIds.Color, c);
                rig.NoiseBlock.SetVector(ShaderIds.BaseMapSt, st);
                rig.NoiseBlock.SetVector(ShaderIds.MainTexSt, st);
                rig.NoiseRenderer.SetPropertyBlock(rig.NoiseBlock);
            }
        }

        // 4. Inner recessed flameholder / thermal glow disc.
        if (rig.GlowRenderer != null)
        {
            if (o.GlowVisible != rig.GlowShown)
            {
                rig.GlowRenderer.enabled = o.GlowVisible;
                rig.GlowShown = o.GlowVisible;
            }
            if (o.GlowVisible)
            {
                float rx = rig.Profile.Radius * rig.Profile.SlotAspectX * 0.96f * s;
                float ry = rig.Profile.Radius * rig.Profile.SlotAspectY * 0.96f * s;
                rig.GlowTransform.localScale = new Vector3(rx, ry, 1f);
                float alpha = Mathf.Clamp01(0.28f + 0.72f * Mathf.Clamp01(o.NozzleGlowLevel));
                Color c = new Color(o.NozzleGlowColor.R, o.NozzleGlowColor.G, o.NozzleGlowColor.B, alpha);
                rig.GlowBlock.SetColor(ShaderIds.BaseColor, c);
                rig.GlowBlock.SetColor(ShaderIds.Color, c);
                rig.GlowRenderer.SetPropertyBlock(rig.GlowBlock);
            }
        }

        // 5. Spinning ducted-fan / proprotor / lift-fan airflow wash ring.
        if (rig.WashRenderer != null)
        {
            if (o.WashVisible != rig.WashShown)
            {
                rig.WashRenderer.enabled = o.WashVisible;
                rig.WashShown = o.WashVisible;
            }
            if (o.WashVisible)
            {
                rig.WashAngle += o.WashSpinSpeed * dt;
                if (rig.WashAngle >= 360f) rig.WashAngle -= 360f;
                rig.WashTransform.localRotation = Quaternion.Euler(0f, 0f, rig.WashAngle);
                float wr = o.WashRadius * s;
                rig.WashTransform.localScale = new Vector3(wr, wr, 1f);
                Color c = new Color(o.WashColor.R, o.WashColor.G, o.WashColor.B, o.WashAlpha);
                rig.WashBlock.SetColor(ShaderIds.BaseColor, c);
                rig.WashBlock.SetColor(ShaderIds.Color, c);
                rig.WashRenderer.SetPropertyBlock(rig.WashBlock);
            }
        }

        // 6. Depth-safe heat shimmer refraction pass (behind additive flame, queue offset -25).
        if (rig.ShimmerRenderer != null)
        {
            bool showShimmer = allowShimmer && o.ShimmerVisible;
            if (showShimmer != rig.ShimmerShown)
            {
                rig.ShimmerRenderer.enabled = showShimmer;
                rig.ShimmerShown = showShimmer;
            }
            if (showShimmer)
            {
                float sr = o.ShimmerScale * s;
                float sl = Mathf.Max(0.4f, o.OuterLength * 0.92f) * s;
                rig.ShimmerTransform.localScale = new Vector3(sr * rig.Profile.SlotAspectX, sr * rig.Profile.SlotAspectY, sl);
                Color c = new Color(1f, 1f, 1f, o.ShimmerAlpha);
                Vector4 st = new Vector4(1.0f, 1.0f, -o.ScrollOffset * 0.65f, 0f);
                rig.ShimmerBlock.SetColor(ShaderIds.BaseColor, c);
                rig.ShimmerBlock.SetVector(ShaderIds.BaseMapSt, st);
                rig.ShimmerRenderer.SetPropertyBlock(rig.ShimmerBlock);
            }
        }

        // 7. Optional external authored nozzle liner mesh (MPB only, preserves existing keys).
        if (rig.ExternalGlowRenderer != null)
        {
            if (o.GlowVisible || rig.ExternalGlowDirty)
            {
                Color em = o.GlowVisible
                    ? new Color(o.NozzleGlowColor.R, o.NozzleGlowColor.G, o.NozzleGlowColor.B, 1f)
                    : Color.black;
                rig.ExternalGlowRenderer.GetPropertyBlock(rig.ExternalGlowBlock);
                rig.ExternalGlowBlock.SetColor(ShaderIds.EmissionColor, em);
                rig.ExternalGlowRenderer.SetPropertyBlock(rig.ExternalGlowBlock);
                rig.ExternalGlowDirty = o.GlowVisible;
            }
        }

        // 8. Optional external vanilla Shader Graphs/Afterburner renderer (never writes localScale!).
        if (rig.ExternalAbRenderer != null && rig.ExternalAbHasNative)
        {
            bool showAb = o.NativeBrightness > 0.01f;
            if (showAb != rig.ExternalAbShown || rig.ExternalAbRenderer.enabled != showAb)
            {
                rig.ExternalAbRenderer.enabled = showAb;
                rig.ExternalAbShown = showAb;
            }
            if (showAb)
            {
                rig.ExternalAbRenderer.GetPropertyBlock(rig.ExternalAbBlock);
                rig.ExternalAbBlock.SetFloat(ShaderIds.Brightness, o.NativeBrightness * 140f);
                rig.ExternalAbBlock.SetFloat(ShaderIds.Temperature, o.Temperature);
                rig.ExternalAbRenderer.SetPropertyBlock(rig.ExternalAbBlock);
            }
        }
    }

    private void BuildRigs(AircraftThrustEmitterSpec[] specs)
    {
        if (specs == null || specs.Length == 0 || Application.isBatchMode || GameManager.IsHeadless)
        {
            rigs = Array.Empty<EmitterRig>();
            return;
        }

        EnsureAssets();

        var built = new List<EmitterRig>(specs.Length);
        int layer = gameObject.layer;

        for (int i = 0; i < specs.Length; i++)
        {
            AircraftThrustEmitterSpec spec = specs[i];
            if (spec.Anchor == null || spec.Profile == null) continue;

            float scale = spec.Scale <= 0f ? 1f : spec.Scale;
            Quaternion rot = spec.LocalRotation;
            if (rot.x == 0f && rot.y == 0f && rot.z == 0f && rot.w == 0f)
                rot = Quaternion.identity;

            var rig = new EmitterRig
            {
                Profile = spec.Profile,
                GroupId = spec.GroupId,
                Seed = (i + 1) * 1.618034f,
                Scale = scale,
                PendingInput = new AircraftThrustInput(0f, 0f, 0f, 0f, 1f, 1f, false),
            };

            var rootGo = new GameObject("ThrustFx_" + i);
            rootGo.layer = layer;
            Transform root = rootGo.transform;
            root.SetParent(spec.Anchor, false);
            root.SetLocalPositionAndRotation(spec.LocalOffset, rot);
            root.localScale = Vector3.one;
            rig.Root = root;
            rig.OwnerPart = spec.Anchor.GetComponentInParent<UnitPart>(true);

            if (spec.ExternalGlowRenderer != null)
            {
                rig.ExternalGlowRenderer = spec.ExternalGlowRenderer;
                rig.ExternalGlowBlock = new MaterialPropertyBlock();
                rig.ExternalGlowDirty = true;
            }

            if (spec.ExternalAfterburnerRenderer != null)
            {
                rig.ExternalAbRenderer = spec.ExternalAfterburnerRenderer;
                rig.ExternalAbBlock = new MaterialPropertyBlock();
                Material shared = spec.ExternalAfterburnerRenderer.sharedMaterial;
                rig.ExternalAbHasNative = shared != null && shared.HasProperty(ShaderIds.Brightness) && shared.HasProperty(ShaderIds.Temperature);
                if (rig.ExternalAbHasNative)
                    spec.ExternalAfterburnerRenderer.enabled = false;
                rig.ExternalAbShown = spec.ExternalAfterburnerRenderer.enabled;
            }

            bool buildPlume = !spec.DriveExternalGlowOnly && !spec.DriveExternalAfterburnerOnly;
            bool skipProceduralPlume = rig.ExternalAbHasNative && spec.Profile.PreferNativeAfterburner;

            if (buildPlume && !skipProceduralPlume && spec.Profile.UseCorePlume && matCore != null && meshCore != null)
                rig.CoreRenderer = CreatePart(root, "Core", meshCore, matCore, layer, out rig.CoreTransform, out rig.CoreBlock);

            if (buildPlume && !skipProceduralPlume && spec.Profile.UseOuterPlume && matOuter != null && meshOuter != null)
                rig.OuterRenderer = CreatePart(root, "Outer", meshOuter, matOuter, layer, out rig.OuterTransform, out rig.OuterBlock);

            if (buildPlume && !skipProceduralPlume && spec.Profile.UseOuterPlume && !spec.NoTurbulence && matNoise != null && meshNoiseTube != null)
                rig.NoiseRenderer = CreatePart(root, "Noise", meshNoiseTube, matNoise, layer, out rig.NoiseTransform, out rig.NoiseBlock);

            if (buildPlume && spec.Profile.UseNozzleGlow && spec.ExternalGlowRenderer == null && matGlow != null && meshDisc != null)
                rig.GlowRenderer = CreatePart(root, "NozzleGlow", meshDisc, matGlow, layer, out rig.GlowTransform, out rig.GlowBlock);

            if (buildPlume && spec.Profile.UseWashRing && matWash != null && meshDisc != null)
            {
                rig.WashRenderer = CreatePart(root, "WashRing", meshDisc, matWash, layer, out rig.WashTransform, out rig.WashBlock);
                rig.WashTransform.localPosition = spec.WashLocalOffset;
            }

            if (buildPlume && !skipProceduralPlume && spec.Profile.UseHeatShimmer && assetsHaveDistortion && matShimmer != null && meshShimmer != null)
                rig.ShimmerRenderer = CreatePart(root, "HeatShimmer", meshShimmer, matShimmer, layer, out rig.ShimmerTransform, out rig.ShimmerBlock);

            built.Add(rig);
        }

        rigs = built.ToArray();
    }

    private void ClearRigs()
    {
        for (int i = 0; i < rigs.Length; i++)
        {
            EmitterRig rig = rigs[i];
            if (rig.Root != null)
                Object.Destroy(rig.Root.gameObject);
        }
        rigs = Array.Empty<EmitterRig>();
        distanceCulled = false;
    }

    private static MeshRenderer CreatePart(
        Transform parent,
        string name,
        Mesh mesh,
        Material material,
        int layer,
        out Transform childTransform,
        out MaterialPropertyBlock block)
    {
        var go = new GameObject(name);
        go.layer = layer;
        childTransform = go.transform;
        childTransform.SetParent(parent, false);
        childTransform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        childTransform.localScale = Vector3.one;

        MeshFilter filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;

        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        renderer.enabled = false;

        block = new MaterialPropertyBlock();
        return renderer;
    }

    /// <summary>The flame of this effect for a machine that is no aircraft: meshes one unit long that blow along -Z.</summary>
    internal static bool TryGetPlume(out Mesh core, out Material coreMaterial, out Mesh outer, out Material outerMaterial)
    {
        EnsureAssets();
        core = meshCore;
        coreMaterial = matCore;
        outer = meshOuter;
        outerMaterial = matOuter;
        return core != null && coreMaterial != null && outer != null && outerMaterial != null;
    }

    private static void EnsureAssets()
    {
        if (assetsInitialized && matCore != null && meshCore != null) return;
        assetsInitialized = true;

        Shader cloudShader = Shader.Find("CloudAware/Particles/Unlit");
        Shader additiveShader = cloudShader;
        if (additiveShader == null) additiveShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (additiveShader == null) additiveShader = Shader.Find("Particles/Standard Unlit");
        if (additiveShader == null) additiveShader = Shader.Find("Sprites/Default");

        Texture2D texCore = LoadOrFallback(TexShockDiamond, linear: false, repeat: false, BuildFallbackDiamond);
        Texture2D texOuter = LoadOrFallback(TexOuterPlume, linear: false, repeat: false, BuildFallbackPlume);
        Texture2D texNoise = LoadOrFallback(TexNoiseTile, linear: true, repeat: true, BuildFallbackNoise);
        Texture2D texGlow = LoadOrFallback(TexNozzleGlow, linear: false, repeat: false, BuildFallbackGlow);
        Texture2D texWash = LoadOrFallback(TexAirflowRing, linear: false, repeat: false, BuildFallbackWash);
        Texture2D texWarp = LoadOrFallback(TexHeatWarp, linear: true, repeat: true, null);

        if (MaterialPool.IsUsable(additiveShader))
        {
            matCore = CreateAdditiveMaterial(MatKeyCore, additiveShader, texCore, 49f);
            matOuter = CreateAdditiveMaterial(MatKeyOuter, additiveShader, texOuter, 47f);
            matNoise = CreateAdditiveMaterial(MatKeyNoise, additiveShader, texNoise, 46f);
            matGlow = CreateAdditiveMaterial(MatKeyGlow, additiveShader, texGlow, 45f);
            matWash = CreateAdditiveMaterial(MatKeyWash, additiveShader, texWash, 44f);
        }

        assetsHaveDistortion = MaterialPool.IsUsable(cloudShader) && texWarp != null;
        if (assetsHaveDistortion)
            matShimmer = CreateDistortionMaterial(MatKeyShimmer, cloudShader, texOuter, texWarp);

        if (meshCore == null) meshCore = BuildCrossedPlumeMesh("ThrustFx_CoreMesh", 3, bow: 0.92f, tailTaper: 0.68f);
        if (meshOuter == null) meshOuter = BuildCrossedPlumeMesh("ThrustFx_OuterMesh", 4, bow: 1.0f, tailTaper: 0.88f);
        if (meshNoiseTube == null) meshNoiseTube = BuildNoiseTubeMesh("ThrustFx_NoiseTube", 12, 8);
        if (meshDisc == null) meshDisc = BuildDiscMesh("ThrustFx_DiscMesh");
        if (meshShimmer == null) meshShimmer = BuildCrossedPlumeMesh("ThrustFx_ShimmerMesh", 2, bow: 1.15f, tailTaper: 1.35f);
    }

    private static Material CreateAdditiveMaterial(string key, Shader shader, Texture2D tex, float queueOffset)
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
        SetFloat(m, ShaderIds.SoftParticlesFarFadeDistance, 1.0f);
        SetFloat(m, ShaderIds.SoftParticlesNearFadeDistance, 0.0f);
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

    private static Material CreateDistortionMaterial(string key, Shader shader, Texture2D alphaMask, Texture2D normalMap)
    {
        Material m = MaterialPool.GetOrCreate(key, shader);
        m.SetOverrideTag("RenderType", "Transparent");
        m.renderQueue = (int)RenderQueue.Transparent - 25;
        SetFloat(m, ShaderIds.Surface, 1f);
        SetFloat(m, ShaderIds.Blend, 0f);
        SetFloat(m, ShaderIds.Mode, 0f);
        SetFloat(m, ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        SetFloat(m, ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
        SetFloat(m, ShaderIds.ZWrite, 0f);
        SetFloat(m, ShaderIds.Cull, (float)CullMode.Off);
        SetFloat(m, ShaderIds.DistortionEnabled, 1f);
        SetFloat(m, ShaderIds.DistortionStrength, 1.3f);
        SetFloat(m, ShaderIds.DistortionStrengthScaled, 0.11f);
        SetFloat(m, ShaderIds.DistortionBlend, 1.0f);
        SetFloat(m, ShaderIds.QueueOffset, -25f);
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        m.EnableKeyword("_DISTORTION_ON");
        if (alphaMask != null && m.HasProperty(ShaderIds.BaseMap)) m.SetTexture(ShaderIds.BaseMap, alphaMask);
        if (normalMap != null && m.HasProperty(ShaderIds.BumpMap)) m.SetTexture(ShaderIds.BumpMap, normalMap);
        if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, Color.white);
        return m;
    }

    private static void SetFloat(Material m, int id, float value)
    {
        if (m.HasProperty(id)) m.SetFloat(id, value);
    }

    private static Texture2D LoadOrFallback(string logicalName, bool linear, bool repeat, Func<Texture2D> fallback)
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

    // U=0 nozzle root (z=0) -> U=1 exhaust tip (z=-1), V=0..1 across width.
    private static Mesh BuildCrossedPlumeMesh(string name, int planes, float bow, float tailTaper)
    {
        const int segs = 10;
        int vertsPerPlane = (segs + 1) * 2;
        var verts = new Vector3[planes * vertsPerPlane];
        var uvs = new Vector2[planes * vertsPerPlane];
        var tris = new int[planes * segs * 6];

        for (int p = 0; p < planes; p++)
        {
            float angle = p * Mathf.PI / planes;
            Vector3 right = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            int vb = p * vertsPerPlane;
            int tb = p * segs * 6;

            for (int s = 0; s <= segs; s++)
            {
                float u = s / (float)segs;
                float z = -u;
                float halfW = Mathf.Lerp(bow, tailTaper, u * u);
                if (u > 0.08f && u < 0.85f)
                    halfW *= 1f + 0.08f * Mathf.Sin(u * Mathf.PI);

                int idx = vb + s * 2;
                verts[idx] = -right * halfW + new Vector3(0f, 0f, z);
                verts[idx + 1] = right * halfW + new Vector3(0f, 0f, z);
                uvs[idx] = new Vector2(u, 0f);
                uvs[idx + 1] = new Vector2(u, 1f);
            }

            for (int s = 0; s < segs; s++)
            {
                int i0 = vb + s * 2;
                int t = tb + s * 6;
                tris[t] = i0;
                tris[t + 1] = i0 + 2;
                tris[t + 2] = i0 + 1;
                tris[t + 3] = i0 + 1;
                tris[t + 4] = i0 + 2;
                tris[t + 5] = i0 + 3;
            }
        }

        var mesh = new Mesh { name = name };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    // Open tapered cylinder for scrolling seamless turbulence with smooth vertex-alpha root/tip fade.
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
            float z = -t;
            float radius = Mathf.Lerp(0.62f, 0.94f, t);
            float alpha = Mathf.SmoothStep(0f, 1f, t / 0.16f) * Mathf.SmoothStep(0f, 1f, (1f - t) / 0.42f);

            for (int r = 0; r <= radialSegs; r++)
            {
                float v = r / (float)radialSegs;
                float theta = v * Mathf.PI * 2f;
                int idx = a * ring + r;
                verts[idx] = new Vector3(Mathf.Cos(theta) * radius, Mathf.Sin(theta) * radius, z);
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
                tris[k++] = i0;
                tris[k++] = i2;
                tris[k++] = i1;
                tris[k++] = i1;
                tris[k++] = i2;
                tris[k++] = i3;
            }
        }

        var mesh = new Mesh { name = name };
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
        var mesh = new Mesh { name = name };
        mesh.vertices = new[]
        {
            new Vector3(-1f, -1f, -0.025f),
            new Vector3(1f, -1f, -0.025f),
            new Vector3(-1f, 1f, -0.025f),
            new Vector3(1f, 1f, -0.025f),
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(1f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
        };
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static void DestroyMesh(ref Mesh mesh)
    {
        if (mesh != null)
        {
            Object.Destroy(mesh);
            mesh = null;
        }
    }

    // Minimal procedural fallbacks ensure zero white boxes if an old .bsa lacks Core/Effects/Assets/Thrust/*.png.
    private static Texture2D BuildFallbackDiamond()
    {
        const int w = 128, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "ThrustFx.FallbackDiamond" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h * 2f - 1f;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float edge = (1f - u) * Mathf.SmoothStep(0f, 1f, u / 0.08f);
                float env = 0.62f * (1f - 0.55f * u);
                float wave = 0.5f + 0.5f * Mathf.Cos(u * Mathf.PI * 10f);
                float rad = Mathf.Abs(v) / Mathf.Max(0.08f, env * (0.55f + 0.45f * wave));
                float a = Mathf.Clamp01(Mathf.Exp(-rad * rad * 4.5f) * edge * (0.65f + 0.55f * wave));
                px[y * w + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackPlume()
    {
        const int w = 128, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "ThrustFx.FallbackPlume" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h * 2f - 1f;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float fadeU = Mathf.SmoothStep(0f, 1f, u / 0.06f) * Mathf.Pow(1f - u, 1.4f);
                float a = Mathf.Clamp01(Mathf.Exp(-v * v * 5.2f) * fadeU);
                px[y * w + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackNoise()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "ThrustFx.FallbackNoise" };
        var px = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float fy = y / (float)s * Mathf.PI * 2f;
            for (int x = 0; x < s; x++)
            {
                float fx = x / (float)s * Mathf.PI * 2f;
                float n = 0.5f + 0.25f * Mathf.Sin(fx * 2f + Mathf.Cos(fy * 3f))
                               + 0.15f * Mathf.Sin(fx * 5f - fy * 4f)
                               + 0.10f * Mathf.Cos(fx * 7f + fy * 6f);
                float a = Mathf.Clamp01(n);
                px[y * s + x] = new Color(a, a, a, 1f);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackGlow()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "ThrustFx.FallbackGlow" };
        var px = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float v = (y + 0.5f) / s * 2f - 1f;
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float ang = Mathf.Atan2(v, u);
                float vanes = 0.85f + 0.15f * Mathf.Cos(ang * 12f);
                float a = Mathf.Clamp01((Mathf.Exp(-r * r * 3.8f) * 0.9f) * vanes * (1f - Mathf.SmoothStep(0.75f, 1f, r)));
                px[y * s + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }

    private static Texture2D BuildFallbackWash()
    {
        const int s = 64;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { name = "ThrustFx.FallbackWash" };
        var px = new Color[s * s];
        for (int y = 0; y < s; y++)
        {
            float v = (y + 0.5f) / s * 2f - 1f;
            for (int x = 0; x < s; x++)
            {
                float u = (x + 0.5f) / s * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float d = (r - 0.62f) / 0.18f;
                float ang = Mathf.Atan2(v, u) + r * 3f;
                float swirl = 0.72f + 0.28f * Mathf.Sin(ang * 8f);
                float a = Mathf.Clamp01(Mathf.Exp(-d * d * 2.5f) * swirl * (1f - Mathf.SmoothStep(0.85f, 1f, r)));
                px[y * s + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, true);
        return tex;
    }
}
