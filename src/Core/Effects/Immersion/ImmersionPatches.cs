using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Effects;
using NuclearOption.PhysicalHUD;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Game;

namespace BoscaliSummer.Core.Effects.Immersion;

[HarmonyPatch]
internal static class CockpitHeadRotationPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.CameraCockpitStateUpdateState;
    private static bool Prepare() => TargetMethod() != null;

    // Native smoothing reads the previous local rotation. Remove our last head offset
    // first so it cannot accumulate into the pilot's aim over successive frames.
    private static void Prefix()
    {
        if (CockpitImmersionService.Live != null) CockpitHeadResetPatch.RestoreView();
    }

    private static void Postfix(CameraStateManager cam)
    {
        try
        {
            CockpitImmersionService manager = CockpitImmersionService.Live;
            if (manager == null || cam == null || cam.currentState != cam.cockpitState) return;
            manager.ApplyCameraOffset(cam);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.CockpitHeadRotation", ex); }
    }
}

[HarmonyPatch]
internal static class CockpitHeadResetPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.CameraCockpitStateLeaveState;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix() => RestoreView();

    internal static void RestoreView()
    {
        try
        {
            if (CockpitImmersionService.Live != null) CockpitImmersionService.Live.RemoveCameraOffset();
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.CockpitHeadReset", ex); }
    }
}

[HarmonyPatch]
internal static class GunShotShakePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.GunSpawnBullet;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Gun __instance, Transform[] ___muzzles)
    {
        if (__instance == null) return;
        try
        {
            if (CockpitImmersionService.IsCockpitActive && ReferenceEquals(__instance.attachedUnit, CockpitImmersionService.FollowingUnit))
                CockpitImmersionService.OnGunShot(__instance);
            CombatMinorFx.OnGunShot(__instance, ___muzzles);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.GunShotShake", ex); }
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
        if (__instance == null) return;
        try
        {
            if (CockpitImmersionService.IsCockpitActive && ReferenceEquals(__instance, CockpitImmersionService.FollowingUnit))
            {
                float pierce = __1.pierceDamage.Decompress(), blast = __1.blastDamage.Decompress();
                VisorEvents.Hit();
                if (CockpitImmersionService.Live != null) CockpitImmersionService.Live.OnPlayerHit(pierce, blast);
            }
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.PlayerHit", ex); }
    }
}

// The red picture over the whole screen gives way to the pilot's own eyes (PilotEyes).
[HarmonyPatch(typeof(GameplayUI), nameof(GameplayUI.FlashHurt))]
internal static class HurtPicturePatch
{
    private static bool Prefix(GameplayUI __instance, float remainingHitPoints)
    {
        if (!CockpitImmersionService.ShowsWounds) return true;
        __instance.pilotHitPoints = remainingHitPoints;
        return false;
    }
}

internal static class SoftTones
{
    private const float CutoffHz = 2600f;
    private const float Gain = 0.6f;
    private const float LongestSeconds = 5f;

    private static ConfigEntry<bool> master;
    private static ConfigEntry<bool> soft;
    private static bool onCached;
    private static readonly Dictionary<AudioClip, AudioClip> softened = new Dictionary<AudioClip, AudioClip>();
    private static readonly List<AudioClip> createdClips = new List<AudioClip>();
    private static readonly HashSet<AudioClip> exempt = new HashSet<AudioClip>();

    internal static ConfigEntry<bool> Master
    {
        get => master;
        set
        {
            if (ReferenceEquals(master, value)) return;
            if (master != null) master.SettingChanged -= OnSettingChanged;
            master = value;
            if (master != null) master.SettingChanged += OnSettingChanged;
            SyncOn();
        }
    }

    internal static ConfigEntry<bool> Soft
    {
        get => soft;
        set
        {
            if (ReferenceEquals(soft, value)) return;
            if (soft != null) soft.SettingChanged -= OnSettingChanged;
            soft = value;
            if (soft != null) soft.SettingChanged += OnSettingChanged;
            SyncOn();
        }
    }

    internal static bool On => onCached;

    private static void OnSettingChanged(object sender, EventArgs e) => SyncOn();
    private static void SyncOn() => onCached = soft != null && soft.Value && master != null && master.Value;

    internal static void Release()
    {
        Master = null;
        Soft = null;
        for (int i = 0; i < createdClips.Count; i++)
            if (createdClips[i] != null) UnityEngine.Object.Destroy(createdClips[i]);
        createdClips.Clear();
        softened.Clear();
        exempt.Clear();
    }

    internal static void Exempt(AudioClip clip)
    {
        if (clip != null) exempt.Add(clip);
    }

    internal static AudioClip Soften(AudioClip clip)
    {
        if (clip == null || exempt.Contains(clip)) return clip;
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
                createdClips.Add(soft);
            }
        }
        softened[clip] = soft;
        return soft;
    }
}

[HarmonyPatch]
internal static class RadarToneCapturePatch
{
    internal static AudioClip VanillaNew;
    // Game 0.35 split the old existing-contact tone in three; Targeted stays vanilla so the new lock cue is kept.
    internal static AudioClip VanillaDetected, VanillaNotDetected;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.RadarWarningStart;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AudioClip ___radarWarningNew, AudioClip ___radarWarningDetected, AudioClip ___radarWarningNotDetected)
    {
        VanillaNew = ___radarWarningNew;
        VanillaDetected = ___radarWarningDetected;
        VanillaNotDetected = ___radarWarningNotDetected;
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
        try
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
            else if (ReferenceEquals(audioClip, RadarToneCapturePatch.VanillaDetected) || ReferenceEquals(audioClip, RadarToneCapturePatch.VanillaNotDetected))
            {
                if (now - lastSweep < SweepGap) return false;
                lastSweep = now;
                AudioClip soft = SfxClips.Get("radar-sweep");
                if (soft != null) audioClip = soft;
            }
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.RadarToneSwap", ex); }
        return true;
    }
}

[HarmonyPatch(typeof(ThreatList), nameof(ThreatList.SetAircraft))]
internal static class ThreatListAlertExemptPatch
{
    private static void Postfix(Array ___alarmTypes)
    {
        if (___alarmTypes == null) return;
        try
        {
            Func<object, object> readAlert = GameRefs.NativeCore.ThreatAlertInfoAlertFn;
            if (readAlert == null) return;
            for (int i = 0; i < ___alarmTypes.Length; i++)
            {
                object alarm = ___alarmTypes.GetValue(i);
                if (alarm != null && readAlert(alarm) is AudioClip alert && alert != null)
                    SoftTones.Exempt(alert);
            }
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.ThreatListAlertExempt", ex); }
    }
}

[HarmonyPatch]
internal static class ThreatListMissileCompatPatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.ThreatListOnMissileWarning;
    private static bool Prepare() => TargetMethod() != null;

    private static void Prefix(MissileWarning.OnMissileWarning e, IDictionary ___alarmLookup)
    {
        if (e.missile == null || ___alarmLookup == null || ___alarmLookup.Count == 0) return;
        try
        {
            byte normalized = MissileThreatRules.NormalizeSeekerModeByte((byte)e.missile.seekerMode);
            if ((byte)e.missile.seekerMode != normalized)
                e.missile.seekerMode = (Missile.SeekerMode)normalized;

            string seekerType = e.missile.GetSeekerType() ?? string.Empty;
            if (___alarmLookup.Contains(seekerType)) return;

            string fallbackKey = MissileThreatRules.ResolveFallbackSeekerKey(seekerType);
            object fallbackAlarm = ___alarmLookup.Contains(fallbackKey) ? ___alarmLookup[fallbackKey] : null;
            if (fallbackAlarm == null)
            {
                foreach (DictionaryEntry entry in ___alarmLookup)
                {
                    if (entry.Value != null) { fallbackAlarm = entry.Value; break; }
                }
            }
            if (fallbackAlarm != null)
                ___alarmLookup[seekerType] = fallbackAlarm;
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.ThreatListMissileCompat", ex); }
    }
}

[HarmonyPatch]
internal static class InterfaceSoftPatch
{
    private static bool Prepare()
    {
        using IEnumerator<MethodBase> e = TargetMethods().GetEnumerator();
        return e.MoveNext();
    }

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

    private static bool Prefix(ref AudioClip audioClip)
    {
        try
        {
            if (HudCue(audioClip) is VisorClip cue) { VisorSound.Play(cue); return false; }
            if (SoftTones.On) audioClip = SoftTones.Soften(audioClip);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.InterfaceSoft", ex); }
        return true;
    }

    // The mod's sound for one the game's own HUD is about to play; null leaves the game's.
    private static VisorClip? HudCue(AudioClip clip)
    {
        CombatHUD hud = SceneSingleton<CombatHUD>.i;
        if (!VisorSound.Enabled || clip == null || hud == null) return null;
        if (clip == hud.selectSound) return VisorClip.Target;
        if (clip == hud.deselectSound) return VisorClip.Untarget;
        if (clip == hud.deselectAllSound) return VisorClip.Clear;
        if (clip == hud.weaponSwitchSound) return VisorClip.Weapon;
        return GameAssets.i != null && clip == GameAssets.i.hitMarkerSound ? VisorClip.Hit : null;
    }
}

[HarmonyPatch]
internal static class StallHornPatch
{
    // The flat HUD and the 3D HUD each have their own horn.
    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(AoADisplay), nameof(AoADisplay.Initialize));
        yield return AccessTools.DeclaredMethod(typeof(PhysicalAoADisplay), nameof(PhysicalAoADisplay.Initialize));
    }

    private static void Postfix(AudioSource ___hornSource, ref AudioClip ___stallVoice)
    {
        try
        {
            if (!SoftTones.On) return;
            AudioClip horn = SfxClips.Get("stall-horn"), voice = SfxClips.Get("vo-stall");
            if (___hornSource != null && horn != null) ___hornSource.clip = horn;
            if (voice != null) ___stallVoice = voice;
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.StallHorn", ex); }
    }
}

[HarmonyPatch(typeof(RPMGauge), nameof(RPMGauge.Initialize))]
internal static class RpmWarningSoftPatch
{
    private static void Postfix(AudioSource ___warningSource)
    {
        try
        {
            if (SoftTones.On && ___warningSource != null) ___warningSource.clip = SoftTones.Soften(___warningSource.clip);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.RpmWarningSoft", ex); }
    }
}

[HarmonyPatch(typeof(VRSWarning), nameof(VRSWarning.Initialize))]
internal static class VrsWarningSoftPatch
{
    private static void Postfix(AudioSource ___warningSource)
    {
        try
        {
            if (SoftTones.On && ___warningSource != null) ___warningSource.clip = SoftTones.Soften(___warningSource.clip);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.VrsWarningSoft", ex); }
    }
}

// Both of the warnings above, as the 3D HUD sounds them.
[HarmonyPatch(typeof(PhysicalRPMGauge), nameof(PhysicalRPMGauge.Initialize))]
internal static class RotorWarning3dSoftPatch
{
    private static void Postfix(AudioSource ___rpmWarningSource, AudioSource ___vrsWarningSource)
    {
        try
        {
            if (!SoftTones.On) return;
            if (___rpmWarningSource != null) ___rpmWarningSource.clip = SoftTones.Soften(___rpmWarningSource.clip);
            if (___vrsWarningSource != null) ___vrsWarningSource.clip = SoftTones.Soften(___vrsWarningSource.clip);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.RotorWarning3dSoft", ex); }
    }
}

[HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
internal static class NearMissCrackPatch
{
    private static bool Prepare() => GameRefs.NativeCore.BulletTrajectoryTrace != null;

    private static void Prefix(BulletSim.Bullet __instance, out GlobalPosition __state)
    {
        if (!WorldFx.CrackArmed || __instance == null) { __state = default; return; }
        __state = __instance.position;
    }

    private static void Postfix(BulletSim.Bullet __instance, GlobalPosition __state, Transform muzzle, WeaponInfo info, Unit owner,
        bool hasCamera, GlobalPosition cameraPos)
    {
        if (__instance == null || !WorldFx.CrackArmed || muzzle != null || !hasCamera) return;
        try
        {
            NearMissCrack.Consider(__state, __instance.position, __instance.velocity, info, owner, cameraPos);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.NearMissCrack", ex); }
    }
}

[HarmonyPatch]
internal static class ExplosionMufflePatch
{
    private const float CanopyCutoffHz = 3200f;

    private static MethodBase TargetMethod() => GameRefs.NativeCore.ManagedExplosionPlay;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(AudioSource ___audioSource, AudioLowPassFilter ___filter)
    {
        try
        {
            if (___audioSource != null)
            {
                Vector3 localPos = ___audioSource.transform.position;
                Vector3 globalPos = Datum.origin != null ? localPos.ToGlobalPosition().AsVector3() : localPos;
                WeatherState.ReportBlastFlash(globalPos, Time.time);
                if (CockpitImmersionService.IsCockpitActive)
                {
                    CameraStateManager cameraState = SceneSingleton<CameraStateManager>.i;
                    Camera eye = cameraState != null ? cameraState.mainCamera : null;
                    if (eye != null) ExplosionFlash.Report(localPos, eye.transform.position);
                }
            }
            if (!WorldFx.MuffleArmed || !CockpitImmersionService.IsCockpitActive || ___audioSource == null || ___filter == null) return;
            ___audioSource.bypassEffects = false;
            ___filter.cutoffFrequency = Mathf.Min(___filter.cutoffFrequency, CanopyCutoffHz);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.ExplosionMuffle", ex); }
    }
}

/// <summary>
/// Keeps parked AI aircraft dark and empty: hides crew and turns navigation lights off when the game's parked state begins,
/// and restores both when it ends.
/// </summary>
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

    private static readonly List<NavLights> navLightsScratch = new List<NavLights>(4);

    private static void SetLights(Aircraft aircraft, bool on)
    {
        if (aircraft == null || SceneSingleton<CameraStateManager>.i == null) return;
        navLightsScratch.Clear();
        try
        {
            aircraft.GetComponentsInChildren(true, navLightsScratch);
            for (int i = 0; i < navLightsScratch.Count; i++)
            {
                NavLights lights = navLightsScratch[i];
                if (lights == null || lights.navLights == null) continue;
                foreach (NavLights.NavLight light in lights.navLights)
                {
                    if (!CanToggle(light)) continue;
                    try { light.Toggle(on); }
                    catch (Exception ex) { ModLog.WarnOnce("Immersion.ParkedNavLightToggle", ex); }
                }
            }
        }
        finally
        {
            navLightsScratch.Clear();
        }
    }

    private static bool CanToggle(NavLights.NavLight light)
    {
        if (light == null || light.manager == null || light.objects == null) return false;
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

[HarmonyPatch]
internal static class SeatedPilotOutfitPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.PilotOnInitialize;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Pilot __instance)
    {
        try { PilotOutfit.Dress(__instance, PilotOutfit.LookOf(__instance)); }
        catch (Exception ex) { PatchGuard.Report("Immersion.SeatedPilotOutfit", ex); }
    }
}

[HarmonyPatch]
internal static class EjectedPilotOutfitPatch
{
    private static MethodBase TargetMethod() => GameRefs.AircraftRefs.PilotDismountedOnStartClient;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(PilotDismounted __instance)
    {
        try { PilotOutfit.Dress(__instance, PilotOutfit.LookOf(__instance)); }
        catch (Exception ex) { PatchGuard.Report("Immersion.EjectedPilotOutfit", ex); }
    }
}

[HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.EnterState))]
internal static class ParkedEnterPatch
{
    private static void Postfix(PilotParkedState __instance, Pilot pilot)
    {
        if (__instance == null) return;
        try
        {
            if (WorldFx.ParkedArmed && pilot != null) ParkedAircraft.Enter(__instance, pilot.aircraft);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.ParkedEnter", ex); }
    }
}

[HarmonyPatch(typeof(PilotParkedState), nameof(PilotParkedState.LeaveState))]
internal static class ParkedLeavePatch
{
    private static void Postfix(PilotParkedState __instance)
    {
        if (__instance == null) return;
        try { ParkedAircraft.Leave(__instance); }
        catch (Exception ex) { PatchGuard.Report("Immersion.ParkedLeave", ex); }
    }
}

[HarmonyPatch]
internal static class ParkedNavLightPatch
{
    private static bool Prepare() => ParkedAircraft.NavLightType != null && TargetMethod() != null;
    private static MethodBase TargetMethod() => GameRefs.NativeCore.NavLightToggle;

    private static void Prefix(ref bool enabled, Aircraft ___aircraft)
    {
        try
        {
            if (enabled && ParkedAircraft.IsQuiet(___aircraft)) enabled = false;
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.ParkedNavLight", ex); }
    }
}

[HarmonyPatch]
internal static class NuclearShockwavePatch
{
    private static MethodBase TargetMethod() => GameRefs.NativeCore.ShockwaveStart;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(Shockwave __instance, float ___yieldKilotons)
    {
        if (__instance == null) return;
        try
        {
            if (___yieldKilotons < BoscaliSummer.Core.Math.NuclearBlastMath.MinYieldKt) return;
            Vector3 local = __instance.transform.position;
            Vector3 global = Datum.origin != null ? local.ToGlobalPosition().AsVector3() : local;
            WeatherState.ReportNuclearFlash(global, ___yieldKilotons, Time.time);
            CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
            Camera eye = cams != null ? cams.mainCamera : null;
            if (eye != null && CockpitImmersionService.IsCockpitActive)
                ExplosionFlash.ReportNuclear(local, eye.transform.position, ___yieldKilotons);
            WorldFx.OnNuclearBlast(global, ___yieldKilotons);
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.NuclearShockwave", ex); }
    }
}

// --- Aircraft, Countermeasures & Combat Minor VFX Overhaul Patches (air-vfx) ---

[HarmonyPatch]
internal static class IrFlareLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.IrFlareLaunch;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(IRFlare __instance)
    {
        try { FlareField.Track(__instance); }
        catch (Exception ex) { PatchGuard.Report("Immersion.IrFlareLaunch", ex); }
    }
}

[HarmonyPatch]
internal static class IrFlareEmitPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.IrFlareEmit;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix() => !FlareField.IsOwningVisuals;
}

[HarmonyPatch]
internal static class SpecialFlareLaunchPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.SpecialFlareLaunch;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(SpecialFlare __instance)
    {
        try { FlareField.Track(__instance); }
        catch (Exception ex) { PatchGuard.Report("Immersion.SpecialFlareLaunch", ex); }
    }
}

[HarmonyPatch]
internal static class SpecialFlareEmitPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.SpecialFlareEmit;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix() => !FlareField.IsOwningVisuals;
}

/// <summary>
/// Eliminates vanilla JetNozzle.Afterburner.Run per-frame `.material` cloning by routing `_EmissionColor`,
/// `_Brightness`, and `_Temperature` through cached per-renderer MaterialPropertyBlocks while preserving exact
/// afterburner audio, thrust, fuel consumption, and IR parity.
/// </summary>
[HarmonyPatch]
internal static class JetAfterburnerMpbPatch
{
    private static readonly MethodInfo RendererGetMaterial = AccessTools.PropertyGetter(typeof(Renderer), nameof(Renderer.material));
    private static readonly MethodInfo MaterialSetColor = AccessTools.Method(typeof(Material), nameof(Material.SetColor), new[] { typeof(string), typeof(Color) });
    private static readonly MethodInfo MaterialSetFloat = AccessTools.Method(typeof(Material), nameof(Material.SetFloat), new[] { typeof(string), typeof(float) });
    private static readonly MethodInfo HelperSetColor = AccessTools.Method(typeof(EngineVfxField), nameof(EngineVfxField.SetNozzleGlowColorMpb));
    private static readonly MethodInfo HelperSetFloat = AccessTools.Method(typeof(EngineVfxField), nameof(EngineVfxField.SetFlameFloatMpb));

    private static MethodBase TargetMethod() => GameRefs.VfxRefs.JetAfterburnerRun;
    private static bool Prepare() => TargetMethod() != null && RendererGetMaterial != null &&
        MaterialSetColor != null && MaterialSetFloat != null && HelperSetColor != null && HelperSetFloat != null;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        int matGets = 0, setters = 0;

        for (int i = 0; i < list.Count; i++)
        {
            CodeInstruction ci = list[i];
            if (ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call) continue;
            if (ReferenceEquals(ci.operand, RendererGetMaterial)) matGets++;
            else if (ReferenceEquals(ci.operand, MaterialSetColor) || ReferenceEquals(ci.operand, MaterialSetFloat)) setters++;
        }

        // Only commit rewritten IL when every Renderer.get_material matches a rewritten Material setter 1:1.
        if (matGets <= 0 || matGets != setters)
        {
            ModLog.WarnOnce("Immersion.JetAfterburnerMpbPatch", $"Unexpected IL shape (gets={matGets}, setters={setters}); leaving vanilla Run intact.");
            return list;
        }

        // Mutate instructions in place so Harmony preserves all branch labels and exception blocks.
        for (int i = 0; i < list.Count; i++)
        {
            CodeInstruction ci = list[i];
            if (ci.opcode != OpCodes.Callvirt && ci.opcode != OpCodes.Call) continue;
            if (ReferenceEquals(ci.operand, RendererGetMaterial))
            {
                ci.opcode = OpCodes.Nop;
                ci.operand = null;
            }
            else if (ReferenceEquals(ci.operand, MaterialSetColor))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = HelperSetColor;
            }
            else if (ReferenceEquals(ci.operand, MaterialSetFloat))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = HelperSetFloat;
            }
        }
        return list;
    }
}

[HarmonyPatch]
internal static class JetNozzleHeatHazeCullPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.JetNozzleSlowUpdate;
    private static bool Prepare() => TargetMethod() != null && GameRefs.VfxRefs.JetNozzleHeatHazeSystemGetter != null;

    private static void Postfix(JetNozzle __instance)
    {
        try { EngineVfxField.UpdateVanillaHeatHaze(__instance); }
        catch (Exception ex) { PatchGuard.Report("Immersion.JetNozzleHeatHazeCull", ex); }
    }
}

/// <summary>
/// Eliminates vanilla ConstantSpeedProp.PropAnimate per-frame `.mesh` and `.material` cloning while keeping
/// hub rotation, blade visibility, and propeller audio 100% identical to vanilla.
/// </summary>
[HarmonyPatch]
internal static class ConstantSpeedPropPerfPatch
{
    private static readonly MethodInfo FilterSetMesh = AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh));
    private static readonly MethodInfo RendererSetMaterial = AccessTools.PropertySetter(typeof(Renderer), nameof(Renderer.material));
    private static readonly MethodInfo HelperSetMesh = AccessTools.Method(typeof(EngineVfxField), nameof(EngineVfxField.SetSharedMeshCached));
    private static readonly MethodInfo HelperSetMaterial = AccessTools.Method(typeof(EngineVfxField), nameof(EngineVfxField.SetSharedMaterialCached));

    private static MethodBase TargetMethod() => GameRefs.VfxRefs.ConstantSpeedPropAnimate;
    private static bool Prepare() => TargetMethod() != null && FilterSetMesh != null && RendererSetMaterial != null &&
        HelperSetMesh != null && HelperSetMaterial != null;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        for (int i = 0; i < list.Count; i++)
        {
            CodeInstruction ci = list[i];
            if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call) && ReferenceEquals(ci.operand, FilterSetMesh))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = HelperSetMesh;
            }
            else if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call) && ReferenceEquals(ci.operand, RendererSetMaterial))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = HelperSetMaterial;
            }
        }
        return list;
    }
}

/// <summary>
/// Eliminates vanilla PropFan.Prop.Animate per-frame `.mesh` cloning on tiltrotors/propfans.
/// </summary>
[HarmonyPatch]
internal static class PropFanPerfPatch
{
    private static readonly MethodInfo FilterSetMesh = AccessTools.PropertySetter(typeof(MeshFilter), nameof(MeshFilter.mesh));
    private static readonly MethodInfo HelperSetMesh = AccessTools.Method(typeof(EngineVfxField), nameof(EngineVfxField.SetSharedMeshCached));

    private static MethodBase TargetMethod() => GameRefs.VfxRefs.PropFanPropAnimate;
    private static bool Prepare() => TargetMethod() != null && FilterSetMesh != null && HelperSetMesh != null;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = new List<CodeInstruction>(instructions);
        for (int i = 0; i < list.Count; i++)
        {
            CodeInstruction ci = list[i];
            if ((ci.opcode == OpCodes.Callvirt || ci.opcode == OpCodes.Call) && ReferenceEquals(ci.operand, FilterSetMesh))
            {
                ci.opcode = OpCodes.Call;
                ci.operand = HelperSetMesh;
            }
        }
        return list;
    }
}

/// <summary>
/// Suppresses duplicate vanilla VaporEmitter contrails and aerodynamic/transonic vapour whenever Boscali's GPU
/// contrails or batched vapour field own them (or on Performance tier), eliminating nozzle-lip clipping and
/// vanilla's 50 Hz transonic AnimationCurve.SetKeys rebuilds.
/// </summary>
[HarmonyPatch]
internal static class VanillaVaporSuppressPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.VaporEmitterEmit;
    private static bool Prepare() => TargetMethod() != null && GameRefs.VfxRefs.VaporEmitterContrailRef != null;

    private static bool Prefix(VaporEmitter __instance)
    {
        if (__instance == null) return true;
        try
        {
            ref readonly VisualProfile vp = ref FxBus.Profile;
            bool isContrail = GameRefs.VfxRefs.VaporEmitterContrailRef(__instance);
            bool suppress = isContrail
                ? (WorldFx.ContrailsOwning || vp.ContrailTier == 0)
                : (WorldFx.VapourOwning || vp.VapourTier == 0);
            if (suppress)
            {
                // Stop/clear playOnAwake or localSpace emitters so no vanilla contrail/vapor particles leak at the nozzle.
                ParticleSystem ps = __instance.particles;
                if (ps != null && (ps.isPlaying || ps.particleCount > 0))
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                return false;
            }
        }
        catch (Exception ex) { PatchGuard.Report("Immersion.VanillaVaporSuppress", ex); }
        return true;
    }
}

[HarmonyPatch(typeof(ParticleEffectManager), nameof(ParticleEffectManager.GetPrefabEffect))]
internal static class PrefabImpactCheckoutPatch
{
    private static void Postfix(ParticleEffectManager.PrefabEffect __result)
    {
        try { CombatMinorFx.MarkCheckedOut(__result); }
        catch (Exception ex) { PatchGuard.Report("Immersion.PrefabImpactCheckout", ex); }
    }
}

[HarmonyPatch]
internal static class PrefabImpactFxPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.PrefabEffectPlay;
    private static bool Prepare() => TargetMethod() != null;

    private static bool Prefix(ParticleEffectManager.PrefabEffect __instance, Vector3 position, Quaternion rotation)
    {
        try { return CombatMinorFx.OnPrefabEffectPlay(__instance, position, rotation); }
        catch (Exception ex) { PatchGuard.Report("Immersion.PrefabImpactFx", ex); return true; }
    }
}

[HarmonyPatch]
internal static class TracerCrispnessPatch
{
    private static MethodBase TargetMethod() => GameRefs.VfxRefs.BulletSimTracerViewSetup;
    private static bool Prepare() => TargetMethod() != null;

    private static void Postfix(object __instance)
    {
        try { CombatMinorFx.OnTracerSetup(__instance); }
        catch (Exception ex) { PatchGuard.Report("Immersion.TracerCrispness", ex); }
    }
}
