using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Features.Cockpit.Runtime;

#pragma warning disable IDE0051

namespace BoscaliSummer.Features.Cockpit.Patches;

[HarmonyPatch(typeof(Turret), "DatalinkTargetSearch")]
internal static class RemoteTurretSearchPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            ClientSavings savings = ClientSavings.Active;
            if (savings == null || !savings.SkipTurretSearch) return true;
            // Skip only turrets the host simulates: the pilot's own aircraft (LocalSim) still has to find its targets.
            Unit unit = __instance != null ? __instance.GetAttachedUnit() : null;
            return unit != null && unit.LocalSim;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.RemoteTurretSearch", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(Turret), "FixedUpdate")]
internal static class SleepingTurretPatch
{
    [HarmonyPrefix]
    private static bool Prefix(Turret __instance)
    {
        try
        {
            ClientSavings savings = ClientSavings.Active;
            if (__instance == null || savings == null || !savings.HasSleeping)
                return true;
            Unit unit = __instance.GetAttachedUnit();
            return unit == null || !savings.Sleeping(unit) || unit.IsServer || unit.LocalSim;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.SleepingTurret", e);
            return true;
        }
    }
}

[HarmonyPatch(typeof(BulletSim), nameof(BulletSim.AddBullet))]
internal static class DistantTracerPatch
{
    [HarmonyPrefix]
    private static bool Prefix(BulletSim __instance, bool ___visualOnly, Transform muzzle, ref bool tracer)
    {
        try
        {
            ClientSavings savings = ClientSavings.Active;
            if (muzzle == null || savings == null)
                return true;
            if (___visualOnly)
                return savings.KeepTracer(muzzle.position, tracer);
            if (tracer)
            {
                Unit owner = GameRefs.VfxRefs.BulletSimOwnerRef != null && __instance != null
                    ? GameRefs.VfxRefs.BulletSimOwnerRef(__instance) : null;
                if (!savings.KeepVisualTracerOnly(muzzle.position, owner))
                    tracer = false;
            }
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.DistantTracer", e);
            return true;
        }
    }
}

/// <summary>
/// Stops a sound before Unity plays it when its source is switched off, or when it is a non-looping 3D sound beyond
/// earshot; missiles are exempt from the distance check.
/// </summary>
[HarmonyPatch]
internal static class AudioSourcePlayGuardPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.AudioSourcePlay != null) yield return GameRefs.NativeCore.AudioSourcePlay;
        if (GameRefs.NativeCore.AudioSourcePlayOneShot != null) yield return GameRefs.NativeCore.AudioSourcePlayOneShot;
    }

    [HarmonyPrefix]
    private static bool Prefix(AudioSource __instance)
    {
        try
        {
            return __instance != null && __instance.enabled && BaseGameTuning.ShouldAllowAudioPlay(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.AudioSourcePlayGuard", e);
            return true;
        }
    }
}

[HarmonyPatch]
internal static class UnitAudioSpawnCullPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitAwake;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance)
    {
        try
        {
            if (__instance != null) BaseGameTuning.OnUnitAudioAwake(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.UnitAudioSpawnCull", e);
        }
    }
}

[HarmonyPatch]
internal static class UnitAudioInitWakePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.UnitInitializeUnit;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Unit __instance)
    {
        try
        {
            if (__instance != null) BaseGameTuning.OnUnitAudioInitialize(__instance);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.UnitAudioInitWake", e);
        }
    }
}

/// <summary>
/// Frustum- and distance-culls vanilla global particle emissions and applies size-compensated count LOD via
/// <see cref="FxFrame"/> and <see cref="FxBus.Profile"/> to cut overdraw and CPU particle simulation cost.
/// </summary>
[HarmonyPatch]
internal static class ParticleEmitCullPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.ParticleEffectManagerEmitParticles;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(ref int number, GlobalPosition origin, ref float startSize)
    {
        try
        {
            if (number <= 0 || GameManager.IsHeadless || Application.isBatchMode) return true;
            ref readonly VisualProfile profile = ref FxBus.Profile;
            float cullM = profile.VanillaParticleCullM;
            float scaleCap = profile.ParticleScale < 1f ? profile.ParticleScale : 1f;
            if (cullM <= 0f && scaleCap >= 0.99f) return true;

            Vector3 localPos = origin.ToLocalPosition();
            if (!FxFrame.IsVisible(localPos, cullM, out float distSq, checkBehind: true, behindMarginM: 280f))
                return false;

            float lod = FxFrame.DistanceLod(distSq, profile.VanillaParticleLodM, cullM);
            float factor = lod * scaleCap;
            if (factor >= 0.96f) return true;
            if (factor <= 0.05f) return false;

            int orig = number;
            int scaled = Mathf.FloorToInt(orig * factor);
            if (scaled < 1)
            {
                if (factor < 0.25f && ((Time.frameCount + orig) & 1) != 0) return false;
                scaled = 1;
            }
            if (scaled < orig)
            {
                startSize = FxBudget.CompensateSize(startSize, (float)scaled / orig);
                number = scaled;
            }
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.ParticleEmitCull", e);
            return true;
        }
    }
}

/// <summary>
/// Tiered distance cadence + 0.35 px write hysteresis for non-selected vanilla HUD unit markers, preventing
/// per-frame WorldToScreenPoint and Canvas vertex rebuild churn while keeping close, selected, fresh, flashing
/// and rapidly panning markers at full frame rate.
/// </summary>
[HarmonyPatch]
internal static class HudUnitMarkerCadencePatch
{
    private const float NearSq = 2500f * 2500f;
    private const float FarSq = 10000f * 10000f;
    private const float StrategicSq = 25000f * 25000f;
    private const float CamSteadyDot = 0.99985f;
    private const float CamSteadyMoveSq = 400f;

    private sealed class MarkerState
    {
        public bool HasPos;
        public Vector3 LastScreenPos;
        public Vector3 LastCamFwd;
        public GlobalPosition LastViewPos;
        public float NextUpdate;
    }

    private static readonly ConditionalWeakTable<HUDUnitMarker, MarkerState> States =
        new ConditionalWeakTable<HUDUnitMarker, MarkerState>();

    private static MethodBase TargetMethod() => GameRefs.VfxRefs.HudUnitMarkerUpdatePosition;
    private static bool Prepare() =>
        TargetMethod() != null &&
        GameRefs.VfxRefs.HudUnitMarkerUnitRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerImageRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerTransformRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerSelectedRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerHiddenRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerOutdatedRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerFreshRef != null &&
        GameRefs.VfxRefs.HudUnitMarkerFlashingRef != null;

    [HarmonyPriority(Priority.Low)]
    [HarmonyPrefix]
    private static bool Prefix(HUDUnitMarker __instance, FactionHQ hq, GlobalPosition viewPosition, Vector3 cameraForward)
    {
        try
        {
            if (__instance == null) return true;
            ref readonly VisualProfile profile = ref FxBus.Profile;
            if (profile.HudMarkerStrategicHz <= 0f && profile.HudMarkerHysteresisPx <= 0f) return true;

            if (GameRefs.VfxRefs.HudUnitMarkerHiddenRef(__instance) ||
                GameRefs.VfxRefs.HudUnitMarkerSelectedRef(__instance) ||
                GameRefs.VfxRefs.HudUnitMarkerFreshRef(__instance) ||
                GameRefs.VfxRefs.HudUnitMarkerFlashingRef(__instance))
                return true;

            Unit unit = GameRefs.VfxRefs.HudUnitMarkerUnitRef(__instance);
            Image image = GameRefs.VfxRefs.HudUnitMarkerImageRef(__instance);
            Transform tr = GameRefs.VfxRefs.HudUnitMarkerTransformRef(__instance);
            if (unit == null || image == null || tr == null) return true;

            GlobalPosition known = unit.GlobalPosition();
            if (GameRefs.VfxRefs.HudUnitMarkerOutdatedRef(__instance) &&
                (hq == null || !hq.TryGetKnownPosition(unit, out known)))
                return false;

            Vector3 delta = known - viewPosition;
            if (Vector3.Dot(delta, cameraForward) < 0f)
            {
                if (image.enabled) image.enabled = false;
                return false;
            }

            MarkerState state = States.GetOrCreateValue(__instance);
            float distSq = delta.sqrMagnitude;
            float hz = distSq >= StrategicSq ? profile.HudMarkerStrategicHz
                : distSq >= FarSq ? profile.HudMarkerFarHz
                : distSq >= NearSq ? profile.HudMarkerReducedHz
                : 0f;

            float now = Time.unscaledTime;
            if (hz > 0f && state.HasPos && image.enabled && now < state.NextUpdate &&
                Vector3.Dot(cameraForward, state.LastCamFwd) > CamSteadyDot &&
                (viewPosition - state.LastViewPos).sqrMagnitude < CamSteadyMoveSq)
                return false;

            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            Camera cam = cams != null ? cams.mainCamera : null;
            if (cam == null) return true;

            if (!image.enabled) image.enabled = true;
            Vector3 screen = cam.WorldToScreenPoint(known.ToLocalPosition());
            screen.z = 0f;
            float hystSq = profile.HudMarkerHysteresisPx * profile.HudMarkerHysteresisPx;
            if (!state.HasPos || (screen - state.LastScreenPos).sqrMagnitude >= hystSq)
            {
                tr.position = screen;
                state.LastScreenPos = screen;
                state.HasPos = true;
            }
            state.LastCamFwd = cameraForward;
            state.LastViewPos = viewPosition;
            if (hz > 0f) state.NextUpdate = now + (1f / hz);
            return false;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.HudUnitMarkerCadence", e);
            return true;
        }
    }
}

/// <summary>
/// Reduces vanilla minimap icon sweep cadence while the tactical map is minimized; runs at full speed whenever
/// the player opens the map.
/// </summary>
[HarmonyPatch]
internal static class MinimapIconCadencePatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.DynamicMapUpdateIcons;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(DynamicMap __instance)
    {
        try
        {
            if (DynamicMap.mapMaximized) return true;
            if (__instance != null && GameRefs.VfxRefs.DynamicMapIsJumpingRef != null &&
                GameRefs.VfxRefs.DynamicMapIsJumpingRef(__instance))
                return true;
            int skip = FxBus.Profile.MinimapIconSkipFrames;
            if (skip <= 0) return true;
            return (Time.frameCount % (skip + 1)) == 0;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.MinimapIconCadence", e);
            return true;
        }
    }
}

/// <summary>
/// Scales vanilla <c>Unit.displayDetail</c> for non-followed, non-local units according to
/// <see cref="VisualProfile.DisplayDetailScale"/> so presentation-only audio/animation/effect loops throttle smoothly.
/// </summary>
[HarmonyPatch]
internal static class CameraUnitDetailScalePatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.CameraStateManagerSetUnitDetail;
    private static bool Prepare() =>
        TargetMethod() != null &&
        GameRefs.VfxRefs.CameraDetailAircraftIndexRef != null &&
        GameRefs.VfxRefs.CameraDetailUnitIndexRef != null;

    [HarmonyPrefix]
    private static void Prefix(CameraStateManager __instance, out int __state)
    {
        __state = __instance != null ? GameRefs.VfxRefs.CameraDetailUnitIndexRef(__instance) : 0;
    }

    [HarmonyPostfix]
    private static void Postfix(CameraStateManager __instance, int __state)
    {
        try
        {
            float scale = FxBus.Profile.DisplayDetailScale;
            if (scale >= 0.99f || __instance == null) return;

            Unit followed = __instance.followingUnit;
            List<Aircraft> allAir = UnitRegistry.allAircraft;
            if (allAir != null && allAir.Count > 0)
            {
                int ai = GameRefs.VfxRefs.CameraDetailAircraftIndexRef(__instance);
                if (ai >= 0 && ai < allAir.Count)
                {
                    Aircraft air = allAir[ai];
                    if (air != null && !ReferenceEquals(air, followed) && !GameManager.IsLocalAircraft(air))
                        air.displayDetail *= scale;
                }
            }

            List<Unit> allUnits = UnitRegistry.allUnits;
            int count = allUnits != null ? allUnits.Count : 0;
            if (count <= 0) return;

            int endIdx = GameRefs.VfxRefs.CameraDetailUnitIndexRef(__instance);
            int idx = __state % count;
            int guard = Math.Min(count, 12);
            for (int step = 0; step < guard; step++)
            {
                idx = idx < count - 1 ? idx + 1 : 0;
                Unit unit = allUnits[idx];
                if (unit != null && !ReferenceEquals(unit, followed) && !GameManager.IsLocalAircraft(unit))
                    unit.displayDetail *= scale;
                if (idx == endIdx) break;
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.CameraUnitDetailScale", e);
        }
    }
}

/// <summary>
/// Stops and skips distant ship wake particle updates beyond <see cref="VisualProfile.ShipWakeCullM"/>, waking
/// seamlessly when the camera approaches.
/// </summary>
[HarmonyPatch]
internal static class ShipWakeCullPatch
{
    private sealed class WakeCullFlag { public bool Culled; }
    private static readonly ConditionalWeakTable<Ship, WakeCullFlag> CulledShips =
        new ConditionalWeakTable<Ship, WakeCullFlag>();

    private static MethodBase TargetMethod() => GameRefs.VfxRefs.ShipUpdateParticles;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPrefix]
    private static bool Prefix(Ship __instance)
    {
        try
        {
            if (__instance == null) return true;
            float cullM = FxBus.Profile.ShipWakeCullM;
            if (cullM <= 0f || ReferenceEquals(__instance, FxFrame.FollowingUnit)) return true;

            bool cull = FxFrame.ShouldCull(__instance.transform.position, cullM, checkBehind: true, behindMarginM: 350f);
            WakeCullFlag flag = CulledShips.GetOrCreateValue(__instance);
            if (cull)
            {
                if (!flag.Culled)
                {
                    flag.Culled = true;
                    GameRefs.VfxRefs.ShipStopWakesFn?.Invoke(__instance);
                }
                return false;
            }
            flag.Culled = false;
            return true;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.ShipWakeCull", e);
            return true;
        }
    }
}

/// <summary>
/// Enforces the per-frame dynamic FX point-light budget (<see cref="FxFrame.TryClaimPointLight"/>) on vanilla
/// burning wreckage fire lights.
/// </summary>
[HarmonyPatch]
internal static class DamageParticlesLightBudgetPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.DamageParticlesUpdate;
    private static bool Prepare() => TargetMethod() != null && GameRefs.VfxRefs.DamageParticlesFireLightRef != null;

    [HarmonyPrefix]
    private static void Prefix(DamageParticles __instance)
    {
        try
        {
            if (__instance == null) return;
            Light fireLight = GameRefs.VfxRefs.DamageParticlesFireLightRef(__instance);
            if (fireLight == null) return;
            bool allow = FxFrame.TryClaimPointLight(fireLight.transform.position);
            if (fireLight.enabled != allow) fireLight.enabled = allow;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.DamageParticlesLightBudget", e);
        }
    }
}

/// <summary>
/// Enforces the per-frame dynamic FX point-light budget on vanilla explosion light animations while keeping
/// nuclear flashes (&gt; 10,000 intensity) and normal lifetime destruction untouched.
/// </summary>
[HarmonyPatch]
internal static class LightAnimationBudgetPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.LightAnimationUpdate;
    private static bool Prepare() =>
        TargetMethod() != null &&
        GameRefs.VfxRefs.LightAnimationLightRef != null &&
        GameRefs.VfxRefs.LightAnimationIntensityRef != null;

    [HarmonyPrefix]
    private static void Prefix(LightAnimation __instance)
    {
        try
        {
            if (__instance == null) return;
            Light light = GameRefs.VfxRefs.LightAnimationLightRef(__instance);
            if (light == null) return;
            if (GameRefs.VfxRefs.LightAnimationIntensityRef(__instance) > 10000f)
            {
                if (!light.enabled) light.enabled = true;
                return;
            }
            bool allow = FxFrame.TryClaimPointLight(light.transform.position);
            if (light.enabled != allow) light.enabled = allow;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.LightAnimationLightBudget", e);
        }
    }
}

/// <summary>
/// Always-on zero-tradeoff leak fix (part 1): records the unique DecalProjector material instantiated by
/// <c>Shockwave.Start</c> so it can be destroyed cleanly even if <c>groundDecal</c> is destroyed first.
/// </summary>
[HarmonyPatch]
internal static class ShockwaveMaterialCapturePatch
{
    internal static readonly ConditionalWeakTable<Shockwave, Material> DecalMaterials =
        new ConditionalWeakTable<Shockwave, Material>();

    private static MethodBase TargetMethod() => GameRefs.NativeCore.ShockwaveStart;
    private static bool Prepare() => TargetMethod() != null && GameRefs.VfxRefs.ShockwaveDecalProjectorRef != null;

    [HarmonyPostfix]
    private static void Postfix(Shockwave __instance)
    {
        try
        {
            if (__instance == null) return;
            DecalProjector proj = GameRefs.VfxRefs.ShockwaveDecalProjectorRef(__instance);
            if (proj != null && proj.material != null)
            {
                DecalMaterials.Remove(__instance);
                DecalMaterials.Add(__instance, proj.material);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.ShockwaveMaterialCapture", e);
        }
    }
}

/// <summary>
/// Always-on zero-tradeoff leak fix (part 2): destroys the per-instance ground-decal and vapor-cloud materials
/// created by <c>Shockwave.Start</c> when the shockwave ends. Active even at <see cref="OptimizationTier.Off"/>.
/// </summary>
[HarmonyPatch]
internal static class ShockwaveMaterialLeakFixPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.ShockwaveOnDestroy;
    private static bool Prepare() => TargetMethod() != null;

    [HarmonyPostfix]
    private static void Postfix(Shockwave __instance)
    {
        try
        {
            if (__instance == null) return;
            Material decalMat = null;
            if (ShockwaveMaterialCapturePatch.DecalMaterials.TryGetValue(__instance, out Material captured))
            {
                decalMat = captured;
                ShockwaveMaterialCapturePatch.DecalMaterials.Remove(__instance);
            }
            if (decalMat != null) UnityEngine.Object.Destroy(decalMat);

            if (GameRefs.VfxRefs.ShockwaveVaporCloudMatRef != null)
            {
                Material vaporMat = GameRefs.VfxRefs.ShockwaveVaporCloudMatRef(__instance);
                if (vaporMat != null && !ReferenceEquals(vaporMat, decalMat))
                    UnityEngine.Object.Destroy(vaporMat);
            }
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.ShockwaveMaterialLeakFix", e);
        }
    }
}

/// <summary>
/// Always-on zero-tradeoff leak fix: eliminates the per-light material clone allocated by
/// <c>NavLights.NavLight.Initialize</c> (<c>renderer.material</c>) by restoring the original shared material and
/// destroying the temporary clone. Active even at <see cref="OptimizationTier.Off"/>.
/// </summary>
[HarmonyPatch]
internal static class NavLightSharedMaterialFixPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.NavLightInitialize;
    private static bool Prepare() =>
        TargetMethod() != null &&
        GameRefs.VfxRefs.NavLightRendererRef != null &&
        GameRefs.VfxRefs.NavLightBaseMaterialRef != null &&
        GameRefs.VfxRefs.NavLightLitMaterialRef != null &&
        GameRefs.VfxRefs.NavLightIsOnRef != null;

    [HarmonyPrefix]
    private static void Prefix(object __instance, out Material __state)
    {
        __state = null;
        try
        {
            if (__instance == null) return;
            Renderer r = GameRefs.VfxRefs.NavLightRendererRef(__instance);
            if (r != null) __state = r.sharedMaterial;
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.NavLightSharedMaterialPre", e);
        }
    }

    [HarmonyPostfix]
    private static void Postfix(object __instance, Material __state)
    {
        try
        {
            if (__instance == null || __state == null) return;
            Renderer r = GameRefs.VfxRefs.NavLightRendererRef(__instance);
            if (r == null) return;
            Material cloned = GameRefs.VfxRefs.NavLightBaseMaterialRef(__instance);
            Material lit = GameRefs.VfxRefs.NavLightLitMaterialRef(__instance);
            GameRefs.VfxRefs.NavLightBaseMaterialRef(__instance) = __state;
            bool isOn = GameRefs.VfxRefs.NavLightIsOnRef(__instance);
            r.sharedMaterial = isOn && lit != null ? lit : __state;
            if (cloned != null && !ReferenceEquals(cloned, __state) && !ReferenceEquals(cloned, lit))
                UnityEngine.Object.Destroy(cloned);
        }
        catch (Exception e)
        {
            PatchGuard.Report("Cockpit.NavLightSharedMaterialPost", e);
        }
    }
}
