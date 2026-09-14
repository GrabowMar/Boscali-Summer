using UnityEngine;
using BoscaliSummer.Core.Fx;

namespace BoscaliSummer.Features.Events.Presentation
{
    internal sealed class EventAlertTone
    {
        private const float Interval = 8f;

        private readonly AudioSource source;
        private float nextAllowed;

        public EventAlertTone(Transform parent)
        {
            var host = new GameObject("BoscaliEventAlertTone");
            host.transform.SetParent(parent, false);
            source = host.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0.3f;
        }

        public void Play()
        {
            AudioClip clip = SfxClips.Get("master-caution");
            if (source == null || clip == null || Time.unscaledTime < nextAllowed) return;
            nextAllowed = Time.unscaledTime + Interval;
            if (source.outputAudioMixerGroup == null && SoundManager.i != null) source.outputAudioMixerGroup = SoundManager.i.InterfaceMixer;
            source.PlayOneShot(clip);
        }
    }
}
