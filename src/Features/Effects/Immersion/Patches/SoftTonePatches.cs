using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Immersion.Patches
{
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
                audioClip = SfxClips.Get("radar-new") ?? audioClip;
            }
            else if (ReferenceEquals(audioClip, RadarToneCapturePatch.VanillaExisting))
            {
                if (now - lastSweep < SweepGap) return false;
                lastSweep = now;
                audioClip = SfxClips.Get("radar-sweep") ?? audioClip;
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

        private static MethodBase TargetMethod() => AccessTools.Method(AccessTools.Inner(typeof(ThreatList), "MissileAlarm"), "Setup");

        private static void Prefix(object __instance)
        {
            Traverse alarm = Traverse.Create(__instance);
            if (!vanilla.TryGetValue(__instance, out Vanilla original))
            {
                original = new Vanilla { Clips = alarm.Field("alarmClips").GetValue<AudioClip[]>(), Alert = alarm.Field("alertClip").GetValue<AudioClip>() };
                vanilla.Add(__instance, original);
            }
            if (original.Clips == null || original.Clips.Length == 0) return;
            if (!SoftTones.On)
            {
                alarm.Field("alarmClips").SetValue(original.Clips);
                alarm.Field("alertClip").SetValue(original.Alert);
                return;
            }
            var clips = new AudioClip[original.Clips.Length];
            for (int i = 0; i < clips.Length; i++)
                clips[i] = SfxClips.Get(i == 0 ? "missile-alarm-0" : i == 1 ? "missile-alarm-1" : "missile-alarm-2") ?? original.Clips[i];
            alarm.Field("alarmClips").SetValue(clips);
            alarm.Field("alertClip").SetValue(SfxClips.Get("missile-alert") ?? original.Alert);
        }
    }

    [HarmonyPatch]
    internal static class InterfaceSoftPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SoundManager), nameof(SoundManager.PlayInterfaceOneShot));
            yield return AccessTools.Method(typeof(SoundManager), nameof(SoundManager.PlayInterface));
            yield return AccessTools.Method(typeof(SoundManager), nameof(SoundManager.PlayMenuOneShot));
            yield return AccessTools.Method(typeof(SoundManager), nameof(SoundManager.PlayMenu));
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
            if (___hornSource != null) ___hornSource.clip = SfxClips.Get("stall-horn") ?? ___hornSource.clip;
            ___stallVoice = SfxClips.Get("vo-stall") ?? ___stallVoice;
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
}
