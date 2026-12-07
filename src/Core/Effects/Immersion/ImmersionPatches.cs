using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

[HarmonyPatch(typeof(CameraCockpitState), "UpdateState")]
internal static class CockpitHeadRotationPatch
{
    private static void Postfix(CameraStateManager cam)
    {
        CockpitImmersionService manager = CockpitImmersionService.Live;
        if (manager == null || cam == null || cam.currentState != cam.cockpitState) return;
        manager.ApplyCameraOffset(cam);
    }
}

[HarmonyPatch(typeof(CameraCockpitState), "LeaveState")]
internal static class CockpitHeadResetPatch
{
    private static void Prefix()
    {
        if (CockpitImmersionService.Live != null) CockpitImmersionService.Live.RemoveCameraOffset();
    }
}

[HarmonyPatch(typeof(Gun), "SpawnBullet")]
internal static class GunShotShakePatch
{
    private static void Postfix(Gun __instance)
    {
        if (CockpitImmersionService.IsCockpitActive && ReferenceEquals(__instance.attachedUnit, CockpitImmersionService.FollowingUnit))
            CockpitImmersionService.OnGunShot(__instance);
    }
}

[HarmonyPatch]
internal static class PlayerHitPatch
{
    private static bool warned;

    private static MethodBase TargetMethod()
    {
        MethodBase target = GameRefs.AircraftRefs.AircraftRpcDamage;
        if (target == null && !warned)
        {
            warned = true;
            Plugin.Logger?.LogWarning("[Immersion] Aircraft.UserCode_RpcDamage_* not found; pilot stress ignores hits.");
        }
        return target;
    }

    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Aircraft __instance, DamageInfo __1)
    {
        if (CockpitImmersionService.IsCockpitActive && ReferenceEquals(__instance, CockpitImmersionService.FollowingUnit))
        {
            float pierce = __1.pierceDamage.Decompress(), blast = __1.blastDamage.Decompress();
            VisorEvents.Hit(pierce, blast);
            if (CockpitImmersionService.Live != null) CockpitImmersionService.Live.OnPlayerHit(pierce, blast);
        }
    }
}

internal static class SoftTones
{
    private const float CutoffHz = 2600f;
    private const float Gain = 0.6f;
    private const float LongestSeconds = 5f;

    internal static ConfigEntry<bool> Master;
    internal static ConfigEntry<bool> Soft;
    private static readonly Dictionary<AudioClip, AudioClip> softened = new Dictionary<AudioClip, AudioClip>();

    internal static bool On => Soft != null && Soft.Value && Master != null && Master.Value;

    internal static AudioClip Soften(AudioClip clip)
    {
        if (clip == null) return clip;
        if (softened.TryGetValue(clip, out AudioClip soft) && soft != null) return soft;
        soft = clip;
        int channels = clip.channels, samples = clip.samples;
        if (!clip.name.StartsWith("BoscaliSfx.") && channels > 0 && samples > 0 && samples <= clip.frequency * LongestSeconds
            && clip.loadType == AudioClipLoadType.DecompressOnLoad)
        {
            var data = new float[samples * channels];
            if (clip.GetData(data, 0))
            {
                float a = 1f - Mathf.Exp(-2f * Mathf.PI * CutoffHz / clip.frequency);
                for (int c = 0; c < channels; c++)
                {
                    float y1 = 0f, y2 = 0f;
                    for (int i = c; i < data.Length; i += channels)
                    {
                        y1 += a * (data[i] - y1);
                        y2 += a * (y1 - y2);
                        data[i] = y2 * Gain;
                    }
                }
                soft = AudioClip.Create(clip.name + ".soft", samples, channels, clip.frequency, false);
                soft.SetData(data, 0);
            }
        }
        softened[clip] = soft;
        return soft;
    }
}

[HarmonyPatch(typeof(RadarWarning), "Start")]
internal static class RadarToneCapturePatch
{
    internal static AudioClip VanillaNew;
    internal static AudioClip VanillaExisting;

    private static void Postfix(AudioClip ___radarWarningNew, AudioClip ___radarWarningExisting)
    {
        VanillaNew = ___radarWarningNew;
        VanillaExisting = ___radarWarningExisting;
    }
}

[HarmonyPatch(typeof(SoundManager), nameof(SoundManager.PlayRadarWarningOneShot))]
internal static class RadarToneSwapPatch
{
    private const float NewGap = 1.5f;
    private const float SweepGap = 1.2f;

    private static float lastNew = -10f;
    private static float lastSweep = -10f;

    private static bool Prefix(ref AudioClip audioClip)
    {
        if (!SoftTones.On || audioClip == null) return true;
        float now = Time.unscaledTime;
        if (ReferenceEquals(audioClip, RadarToneCapturePatch.VanillaNew))
        {
            if (now - lastNew < NewGap) return false;
            lastNew = now;
            lastSweep = now;
            AudioClip soft = SfxClips.Get("radar-new");
            if (soft != null) audioClip = soft;
        }
        else if (ReferenceEquals(audioClip, RadarToneCapturePatch.VanillaExisting))
        {
            if (now - lastSweep < SweepGap) return false;
            lastSweep = now;
            AudioClip soft = SfxClips.Get("radar-sweep");
            if (soft != null) audioClip = soft;
        }
        return true;
    }
}

[HarmonyPatch]
internal static class MissileAlarmSoftPatch
{
    private sealed class Vanilla
    {
        public AudioClip[] Clips;
        public AudioClip Alert;
    }

    private static readonly ConditionalWeakTable<object, Vanilla> vanilla = new ConditionalWeakTable<object, Vanilla>();

    private static MethodBase TargetMethod() => GameRefs.NativeCore.ThreatListMissileAlarmSetup;

    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(object __instance, ref AudioClip[] ___alarmClips, ref AudioClip ___alertClip)
    {
        if (!vanilla.TryGetValue(__instance, out Vanilla original))
        {
            original = new Vanilla { Clips = ___alarmClips, Alert = ___alertClip };
            vanilla.Add(__instance, original);
        }
        if (original.Clips == null || original.Clips.Length == 0) return;
        if (!SoftTones.On)
        {
            ___alarmClips = original.Clips;
            ___alertClip = original.Alert;
            return;
        }
        var clips = new AudioClip[original.Clips.Length];
        for (int i = 0; i < clips.Length; i++)
        {
            clips[i] = SfxClips.Get(i == 0 ? "missile-alarm-0" : i == 1 ? "missile-alarm-1" : "missile-alarm-2");
            if (clips[i] == null) clips[i] = original.Clips[i];
        }
        ___alarmClips = clips;
        ___alertClip = SfxClips.Get("missile-alert");
        if (___alertClip == null) ___alertClip = original.Alert;
    }
}

[HarmonyPatch]
internal static class InterfaceSoftPatch
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        if (GameRefs.NativeCore.SoundManagerPlayInterfaceOneShot != null)
            yield return GameRefs.NativeCore.SoundManagerPlayInterfaceOneShot;
        if (GameRefs.NativeCore.SoundManagerPlayInterface != null)
            yield return GameRefs.NativeCore.SoundManagerPlayInterface;
        if (GameRefs.NativeCore.SoundManagerPlayMenuOneShot != null)
            yield return GameRefs.NativeCore.SoundManagerPlayMenuOneShot;
        if (GameRefs.NativeCore.SoundManagerPlayMenu != null)
            yield return GameRefs.NativeCore.SoundManagerPlayMenu;
    }

    private static void Prefix(ref AudioClip audioClip)
    {
        if (SoftTones.On) audioClip = SoftTones.Soften(audioClip);
    }
}

[HarmonyPatch(typeof(AoADisplay), nameof(AoADisplay.Initialize))]
internal static class StallHornPatch
{
    private static void Postfix(AudioSource ___hornSource, ref AudioClip ___stallVoice)
    {
        if (!SoftTones.On) return;
        AudioClip horn = SfxClips.Get("stall-horn"), voice = SfxClips.Get("vo-stall");
        if (___hornSource != null && horn != null) ___hornSource.clip = horn;
        if (voice != null) ___stallVoice = voice;
    }
}

[HarmonyPatch(typeof(RPMGauge), nameof(RPMGauge.Initialize))]
internal static class RpmWarningSoftPatch
{
    private static void Postfix(AudioSource ___warningSource)
    {
        if (SoftTones.On && ___warningSource != null) ___warningSource.clip = SoftTones.Soften(___warningSource.clip);
    }
}

[HarmonyPatch(typeof(VRSWarning), nameof(VRSWarning.Initialize))]
internal static class VrsWarningSoftPatch
{
    private static void Postfix(AudioSource ___warningSource)
    {
        if (SoftTones.On && ___warningSource != null) ___warningSource.clip = SoftTones.Soften(___warningSource.clip);
    }
}

[HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
internal static class NearMissCrackPatch
{
    private static void Prefix(BulletSim.Bullet __instance, out GlobalPosition __state) => __state = __instance.position;

    private static void Postfix(BulletSim.Bullet __instance, GlobalPosition __state, Transform muzzle, WeaponInfo info, Unit owner,
        bool hasCamera, GlobalPosition cameraPos)
    {
        if (!WorldFx.CrackArmed || muzzle != null || !hasCamera) return;
        NearMissCrack.Consider(__state, __instance.position, __instance.velocity, info, owner, cameraPos);
    }
}

[HarmonyPatch(typeof(ExplosionAudioManager.ManagedExplosion), nameof(ExplosionAudioManager.ManagedExplosion.Play))]
internal static class ExplosionMufflePatch
{
    private const float CanopyCutoffHz = 3200f;

    private static void Postfix(AudioSource ___audioSource, AudioLowPassFilter ___filter)
    {
        if (CockpitImmersionService.IsCockpitActive && ___audioSource != null)
        {
            CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
            Camera eye = cameraState != null ? cameraState.mainCamera : null;
            if (eye != null) ExplosionFlash.Report(___audioSource.transform.position, eye.transform.position);
        }
        if (!WorldFx.MuffleArmed || !CockpitImmersionService.IsCockpitActive || ___audioSource == null || ___filter == null) return;
        ___audioSource.bypassEffects = false;
        ___filter.cutoffFrequency = Mathf.Min(___filter.cutoffFrequency, CanopyCutoffHz);
    }
}

internal static class ParkedAircraft
{
    private static readonly ConditionalWeakTable<PilotParkedState, Aircraft> Owners = new ConditionalWeakTable<PilotParkedState, Aircraft>();
    private static readonly ConditionalWeakTable<Aircraft, object> Quiet = new ConditionalWeakTable<Aircraft, object>();
    internal static Type NavLightType => GameRefs.NativeCore.NavLightType;

    internal static bool IsQuiet(Aircraft aircraft) => aircraft != null && Quiet.TryGetValue(aircraft, out _);

    internal static void Enter(PilotParkedState state, Aircraft aircraft)
    {
        if (aircraft == null) return;
        Owners.Remove(state);
        Owners.Add(state, aircraft);
        Quiet.Remove(aircraft);
        Quiet.Add(aircraft, aircraft);
        SetLights(aircraft, false);
        SetCrew(aircraft, false);
    }

    internal static void Leave(PilotParkedState state)
    {
        if (!Owners.TryGetValue(state, out Aircraft aircraft) || aircraft == null) return;
        Owners.Remove(state);
        if (!Quiet.Remove(aircraft)) return;
        SetCrew(aircraft, true);
        LandingGear.GearState gear = aircraft.gearState;
        SetLights(aircraft, gear == LandingGear.GearState.LockedExtended || gear == LandingGear.GearState.Extending);
    }

    private static void SetLights(Aircraft aircraft, bool on)
    {
        if (aircraft == null || SceneSingleton<CameraStateManager>.i == null) return;
        foreach (NavLights lights in aircraft.GetComponentsInChildren<NavLights>(true))
        {
            if (lights == null || lights.navLights == null) continue;
            foreach (NavLights.NavLight light in lights.navLights)
            {
                if (!CanToggle(light)) continue;
                try { light.Toggle(on); }
                catch (Exception ex) { ModLog.WarnOnce("Immersion.ParkedNavLightToggle", ex); }
            }
        }
    }

    private static bool CanToggle(NavLights.NavLight light)
    {
        if (light == null || light.renderer == null || light.manager == null || light.objects == null) return false;
        if (light.part != null && light.part.IsDetached()) return false;
        for (int i = 0; i < light.objects.Length; i++)
            if (light.objects[i] == null) return false;
        return true;
    }

    private static void SetCrew(Aircraft aircraft, bool visible)
    {
        Pilot[] pilots = aircraft.pilots;
        for (int i = 0; pilots != null && i < pilots.Length; i++) if (pilots[i] != null) pilots[i].TogglePilotVisibility(visible);
    }
}

[HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.EnterState))]
internal static class ParkedEnterPatch
{
    private static void Postfix(PilotParkedState __instance, Pilot pilot)
    {
        if (WorldFx.ParkedArmed && pilot != null) ParkedAircraft.Enter(__instance, pilot.aircraft);
    }
}

[HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.LeaveState))]
internal static class ParkedLeavePatch
{
    private static void Postfix(PilotParkedState __instance) => ParkedAircraft.Leave(__instance);
}

[HarmonyPatch]
internal static class ParkedNavLightPatch
{
    private static bool Prepare() => ParkedAircraft.NavLightType != null && TargetMethod() != null;
    private static MethodBase TargetMethod() => GameRefs.NativeCore.NavLightToggle;

    private static void Prefix(ref bool enabled, Aircraft ___aircraft)
    {
        if (enabled && ParkedAircraft.IsQuiet(___aircraft)) enabled = false;
    }
}

[HarmonyPatch(typeof(Shockwave), "Start")]
internal static class NuclearShockwavePatch
{
    private static void Postfix(Shockwave __instance, float ___yieldKilotons)
    {
        if (__instance == null || ___yieldKilotons < BoscaliSummer.Core.Math.NuclearBlastMath.MinYieldKt) return;
        Vector3 local = __instance.transform.position;
        Vector3 global = Datum.origin != null ? local.ToGlobalPosition().AsVector3() : local;
        WeatherState.ReportNuclearFlash(global, ___yieldKilotons, Time.time);
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera eye = cams != null ? cams.mainCamera : null;
        if (eye != null && CockpitImmersionService.IsCockpitActive)
            ExplosionFlash.ReportNuclear(local, eye.transform.position, ___yieldKilotons);
        WorldFx.OnNuclearBlast(global, ___yieldKilotons);
    }
}
