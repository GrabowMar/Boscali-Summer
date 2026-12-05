using UnityEngine;
using BoscaliSummer.Core.Fx;
using BoscaliSummer.Features.UrbanCombat.Domain;

namespace BoscaliSummer.Features.UrbanCombat.Visuals.Warzone
{
    internal sealed class FirefightAudio
    {
        public const int MaxSlots = 2;
        private const int SampleRate = 22050;
        private const float ClipSeconds = 8f;
        private const float MaxDistance = 5000f;

        private readonly AudioSource[] sources = new AudioSource[MaxSlots];
        private readonly GameObject[] roots = new GameObject[MaxSlots];
        private readonly bool[] loopActive = new bool[MaxSlots];
        private AudioClip clip;

        public void Sync(
            bool enabled,
            Vector3 camGlobal,
            Vector3 originShift,
            Vector3 zone0Pos, float zone0Heat, BattleStage zone0Stage, bool hasZone0,
            Vector3 zone1Pos, float zone1Heat, BattleStage zone1Stage, bool hasZone1)
        {
            if (!enabled || Datum.origin == null)
            {
                StopAll();
                return;
            }

            UpdateSlot(0, hasZone0, zone0Pos, zone0Heat, zone0Stage, camGlobal, originShift);
            UpdateSlot(1, hasZone1, zone1Pos, zone1Heat, zone1Stage, camGlobal, originShift);
        }

        public void StopAll()
        {
            for (int i = 0; i < MaxSlots; i++)
                StopSlot(i);
        }

        public void Release()
        {
            StopAll();
            for (int i = 0; i < MaxSlots; i++)
            {
                if (roots[i] != null) Object.Destroy(roots[i]);
                roots[i] = null;
                sources[i] = null;
            }
            if (clip != null)
            {
                Object.Destroy(clip);
                clip = null;
            }
        }

        private void UpdateSlot(
            int slot, bool hasZone, Vector3 zoneGlobal, float heat, BattleStage stage,
            Vector3 camGlobal, Vector3 originShift)
        {
            if (!hasZone || stage < BattleStage.Alert ||
                HorizontalDistSq(zoneGlobal, camGlobal) > MaxDistance * MaxDistance)
            {
                StopSlot(slot);
                return;
            }

            EnsureSlot(slot);
            AudioSource src = sources[slot];
            if (src == null || clip == null)
            {
                StopSlot(slot);
                return;
            }

            if (SoundManager.i != null && src.outputAudioMixerGroup != SoundManager.i.EffectsMixer)
                src.outputAudioMixerGroup = SoundManager.i.EffectsMixer;

            if (src.outputAudioMixerGroup == null)
            {
                StopSlot(slot);
                return;
            }

            roots[slot].transform.position = zoneGlobal + originShift;
            float vol = 0.35f * Mathf.Clamp01(heat) * (stage >= BattleStage.Firefight ? 1f : 0.4f);

            string voiceId = "urban.firefight." + slot;
            if (!loopActive[slot])
            {
                if (!FxVoiceBus.TryStartLoop(voiceId))
                    return;
                loopActive[slot] = true;
            }

            src.volume = vol;
            if (!src.isPlaying) src.Play();
        }

        private void StopSlot(int slot)
        {
            if (sources[slot] != null && sources[slot].isPlaying)
                sources[slot].Stop();
            if (loopActive[slot])
            {
                FxVoiceBus.EndLoop("urban.firefight." + slot);
                loopActive[slot] = false;
            }
        }

        private void EnsureSlot(int slot)
        {
            if (clip == null)
            {
                float[] samples = FirefightAudioSynth.Generate(SampleRate, ClipSeconds, 0x55A10F3Bu);
                clip = AudioClip.Create("BoscaliSummer.FirefightLoop", samples.Length, 1, SampleRate, false);
                clip.SetData(samples, 0);
            }

            if (roots[slot] == null)
            {
                var go = new GameObject("BoscaliSummer.FirefightAudio." + slot);
                go.transform.SetParent(Datum.origin, false);
                AudioSource src = go.AddComponent<AudioSource>();
                src.clip = clip;
                src.loop = true;
                src.playOnAwake = false;
                src.spatialBlend = 1f;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Logarithmic;
                src.minDistance = 250f;
                src.maxDistance = 6000f;
                if (SoundManager.i != null) src.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
                roots[slot] = go;
                sources[slot] = src;
            }
            else if (roots[slot].transform.parent != Datum.origin)
            {
                roots[slot].transform.SetParent(Datum.origin, true);
            }
        }

        private static float HorizontalDistSq(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
