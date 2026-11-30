using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Core.Lifecycle;
using BoscaliSummer.Features.Vanguard.Runtime;

namespace BoscaliSummer.Features.Vanguard.Presentation
{
    [DefaultExecutionOrder(1950)]
    internal sealed class Sa74BlastAudio : MonoBehaviour, ISceneService
    {
        private const int MaximumVoices = 3, MaximumPending = 32;
        private const float MaximumDistance = 160000f;
        private static readonly float MaximumArrivalAge = ArrivalSeconds(MaximumDistance) + 2f;
        private static Sa74BlastAudio instance;
        private readonly AudioSource[] sources = new AudioSource[MaximumVoices];
        private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[MaximumVoices];
        private readonly HashSet<uint> seen = new HashSet<uint>();
        private readonly List<Arrival> arrivals = new List<Arrival>();
        private GameObject audioRoot;
        private AudioClip clip;
        private bool audioFailed;
        private uint epoch;

        private sealed class Arrival
        {
            internal Sa74Fallout.Site Site;
            internal float LastAge;
            internal int Voice = -1;
            internal bool Resolved;
        }

        internal static bool Ready => instance != null && instance.clip != null;
        internal static bool OwnsNativeAudio => Ready;
        private void Awake()
        {
            instance = this;
            epoch = Sa74Fallout.Epoch;
            if (Application.isBatchMode) return;
            EnsureAudio();
        }

        internal static void Observe(Sa74Fallout.Site site, bool fresh)
        {
            Sa74BlastAudio owner = instance;
            if (owner == null || Application.isBatchMode || site == null) return;
            if (owner.epoch != Sa74Fallout.Epoch) owner.ResetForScene();
            if (!owner.seen.Add(site.Id)) return;
            float age = Mathf.Max(0f, Time.time - site.Started);
            if (!fresh || age > 2f || owner.audioFailed) { return; }
            owner.arrivals.RemoveAll(a => a.Resolved && a.Voice < 0);
            if (owner.arrivals.Count >= MaximumPending) { return; }
            owner.arrivals.Add(new Arrival { Site = site, LastAge = age });
        }

        internal static float ArrivalSeconds(float distance) => Domain.Sa74BlastShape.ArrivalSeconds(distance);

        private void EnsureAudio()
        {
            if (clip != null || audioFailed) return;
            clip = SfxClips.Get("sa74-blast");
            if (clip == null) { audioFailed = true; return; }
            audioRoot = new GameObject("SA-74N pressure arrival voices");
            audioRoot.transform.SetParent(transform, false);
            for (int i = 0; i < MaximumVoices; i++)
            {
                var voice = new GameObject("PressureVoice" + i);
                voice.transform.SetParent(audioRoot.transform, false);
                AudioSource source = sources[i] = voice.AddComponent<AudioSource>();
                source.clip = clip; source.playOnAwake = source.loop = false;
                source.spatialBlend = source.dopplerLevel = source.reverbZoneMix = 0f;
                source.priority = 20; source.volume = 0f;
                filters[i] = voice.AddComponent<AudioLowPassFilter>();
            }
        }

        private void LateUpdate()
        {
            if (Application.isBatchMode) return;
            EnsureAudio();
            if (epoch != Sa74Fallout.Epoch || (!Sa74Fallout.Active && (arrivals.Count != 0 || seen.Count != 0))) ResetForScene();
            if (arrivals.Count == 0) return;
            CameraStateManager cameras = SceneSingleton<CameraStateManager>.i;
            Camera camera = cameras != null ? cameras.mainCamera : null;
            if (camera == null) camera = Camera.main;
            if (camera == null) return;
            bool cockpit = cameras != null && cameras.currentState == cameras.cockpitState;
            SoundManager sound = SoundManager.i;
            var mixer = sound != null ? sound.EffectsMixer : null;
            foreach (Arrival arrival in arrivals)
            {
                if (arrival.Resolved && arrival.Voice < 0) continue;
                float age = Mathf.Max(0f, Time.time - arrival.Site.Started);
                if (arrival.Voice < 0 && age > MaximumArrivalAge)
                {
                    arrival.Resolved = true;
                    continue;
                }
                float delta = age - arrival.LastAge;
                arrival.LastAge = age;

                if (delta < -.15f || delta > Mathf.Max(.75f, Time.deltaTime * 2f + .15f))
                {
                    if (arrival.Voice >= 0) sources[arrival.Voice].Stop();
                    arrival.Voice = -1; arrival.Resolved = true;
                    continue;
                }
                Vector3 direction = arrival.Site.Position.ToLocalPosition() - camera.transform.position;
                float distance = direction.magnitude;
                float gain = 1f / Mathf.Sqrt(1f + distance * distance / (100000f * 100000f));
                if (cockpit) gain *= .8f;
                if (arrival.Voice >= 0)
                {
                    if (!sources[arrival.Voice].isPlaying) { arrival.Voice = -1; continue; }
                    // Seconds of wind follow the front: one kick decayed before the roar did.
                    float rumble = gain * Mathf.Exp(-sources[arrival.Voice].time / 3f) * Time.deltaTime;
                    if (cameras != null) cameras.ShakeCamera(4f * rumble, 1.5f * rumble);
                }
                else
                {
                    if (age < ArrivalSeconds(distance) || clip == null || mixer == null) continue;
                    if (distance > MaximumDistance) { arrival.Resolved = true; continue; }
                    int free = -1;
                    for (int i = 0; i < MaximumVoices && free < 0; i++) if (!sources[i].isPlaying) free = i;
                    arrival.Resolved = true;

                    if (free < 0) { continue; }
                    arrival.Voice = free;
                    if (cameras != null) cameras.ShakeCamera(1.2f * gain, .15f * gain);
                }
                AudioSource source = sources[arrival.Voice];
                source.outputAudioMixerGroup = mixer;
                source.volume = gain;
                source.panStereo = distance > 1f ? Mathf.Clamp(Vector3.Dot(camera.transform.right, direction / distance) * .45f, -.45f, .45f) : 0f;
                filters[arrival.Voice].cutoffFrequency = Mathf.Min(cockpit ? 2600f : 9000f, 9000f / (1f + distance / 18000f));
                if (!source.isPlaying) source.Play();
            }
        }

        public void ResetForScene()
        {
            foreach (AudioSource source in sources) if (source != null) source.Stop();
            arrivals.Clear(); seen.Clear(); epoch = Sa74Fallout.Epoch;
        }
        private void OnDestroy()
        {
            ResetForScene();
            if (audioRoot != null) Destroy(audioRoot);
            if (instance == this) instance = null;
        }
    }

    [HarmonyPatch(typeof(ExplosionAudio), "Start")]
    internal static class Sa74NativeBlastAudioPatch
    {
        private static bool Prefix(ExplosionAudio __instance)
        {
            if (!Sa74BlastAudio.OwnsNativeAudio || __instance.GetComponentInParent<Sa74BlastTag>() == null) return true;
            foreach (AudioSource source in __instance.GetComponentsInChildren<AudioSource>(true)) { source.Stop(); source.enabled = false; }
            UnityEngine.Object.Destroy(__instance);
            return false;
        }
    }
}
