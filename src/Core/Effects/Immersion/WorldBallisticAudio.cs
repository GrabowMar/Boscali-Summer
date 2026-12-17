using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

internal sealed class NearMissCrack
{
    internal const float Radius = 40f;
    private const float MinGap = .07f, SpeedOfSound = 340f;
    private static float lastAt = -1f;
    private readonly AudioSource[] voices = new AudioSource[3];
    private static readonly string[] Clips = { "near-crack-0", "near-crack-1" };
    private int next;
    private bool routed;

    internal int Played { get; private set; }

    internal NearMissCrack(GameObject host)
    {
        for (int i = 0; i < voices.Length; i++)
        {
            var go = new GameObject("BoscaliCrack" + i) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(host.transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 4f;
            s.maxDistance = 200f;
            s.dopplerLevel = 0f;
            voices[i] = s;
        }
    }

    internal static void Consider(GlobalPosition from, GlobalPosition to, Vector3 velocity, WeaponInfo info, Unit owner, GlobalPosition ear)
    {
        if (velocity.sqrMagnitude < SpeedOfSound * SpeedOfSound) return;
        Vector3 step = to - from, rel = ear - from;
        float length2 = step.sqrMagnitude;
        if (length2 < .01f) return;
        float t = Vector3.Dot(rel, step) / length2;
        if (t <= 0f || t > 1f) return;
        float miss = (rel - step * t).magnitude;
        if (miss > Radius) return;
        float now = Time.unscaledTime;
        if (now - lastAt < MinGap) return;
        if (owner != null && GameManager.IsLocalAircraft(owner)) return;
        lastAt = now;
        if (WorldFx.Live != null) WorldFx.Live.Crack.Play((from + step * t).ToLocalPosition(), info != null ? info.massPerRound : 0f, miss);
    }

    private void Play(Vector3 at, float massPerRound, float miss)
    {
        AudioClip clip = SfxClips.Get(Clips[Random.Range(0, Clips.Length)]);
        if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
        AudioSource s = voices[next];
        next = (next + 1) % voices.Length;
        if (s == null) return;
        if (!routed)
        {
            AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (group != null) { for (int i = 0; i < voices.Length; i++) if (voices[i] != null) voices[i].outputAudioMixerGroup = group; routed = true; }
        }

        float heavy = massPerRound > 0f ? Mathf.InverseLerp(Mathf.Log(.01f), Mathf.Log(1f), Mathf.Log(massPerRound)) : .4f;
        s.transform.position = at;
        s.pitch = Mathf.Lerp(1.15f, .7f, heavy) * Random.Range(.92f, 1.08f);
        s.PlayOneShot(clip, Mathf.Lerp(.6f, 1f, heavy));
        Played++;
        if (heavy > .55f && SceneSingleton<CameraStateManager>.i != null)
            SceneSingleton<CameraStateManager>.i.ShakeCamera(Mathf.Clamp01(1f - miss / Radius) * .6f, 0f);
    }

    internal void Reset() => next = 0;

    internal void Release()
    {
        for (int i = 0; i < voices.Length; i++) if (voices[i] != null) Object.Destroy(voices[i].gameObject);
        routed = false;
    }
}

internal sealed class MissileBoom
{
    private const float Reach = 1500f, ScanEvery = .5f;
    private const int MaxTracked = 48;

    private readonly Dictionary<Missile, bool> inside = new Dictionary<Missile, bool>();
    private readonly HashSet<Missile> heard = new HashSet<Missile>();
    private readonly List<Missile> drop = new List<Missile>();
    private readonly AudioSource[] voices = new AudioSource[2];
    private int nextVoice;
    private bool routed;
    private float nextScan, lastBoom = -10f;

    internal int Played { get; private set; }

    internal static bool InsideCone(Vector3 toListener, Vector3 velocity, float soundSpeed)
    {
        float speed = velocity.magnitude, distance = toListener.magnitude;
        if (soundSpeed <= 0f || speed <= soundSpeed || distance < 1f) return false;
        float mach = speed / soundSpeed;
        return Vector3.Dot(toListener / distance, -velocity / speed) > Mathf.Sqrt(1f - 1f / (mach * mach));
    }

    internal void Tick(Vector3 listener, bool enabled, Transform host)
    {
        if (!enabled) { Reset(); return; }
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanEvery;
            drop.Clear();
            foreach (Missile m in inside.Keys)
                if (m == null || (m.transform.position - listener).sqrMagnitude > Reach * Reach) drop.Add(m);
            foreach (Missile m in drop) { inside.Remove(m); heard.Remove(m); }
            heard.RemoveWhere(m => m == null);
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count && inside.Count < MaxTracked; i++)
                if (units[i] is Missile m && m != null && !inside.ContainsKey(m) && !heard.Contains(m) &&
                    (m.transform.position - listener).sqrMagnitude < Reach * Reach)
                    inside[m] = false;
        }
        drop.Clear();
        foreach (var kv in inside)
        {
            Missile m = kv.Key;
            if (m == null || m.rb == null || heard.Contains(m)) continue;
            Vector3 at = m.transform.position;
            bool now = InsideCone(listener - at, m.rb.linearVelocity, LevelInfo.GetSpeedOfSound(at.GlobalY()));
            if (now && !kv.Value && Time.unscaledTime - lastBoom > .2f && Play(listener, at, host))
            {
                heard.Add(m);
                lastBoom = Time.unscaledTime;
            }
            if (now != kv.Value) drop.Add(m);
        }
        foreach (Missile m in drop) if (inside.TryGetValue(m, out bool value)) inside[m] = !value;
    }

    private bool Play(Vector3 listener, Vector3 missile, Transform host)
    {
        AudioClip clip = GameAssets.i != null ? GameAssets.i.sonicBoom : null;
        if (clip == null || host == null) return false;
        const float pitch = 1.3f;
        if (!FxVoiceBus.TryOneShot(clip.length / pitch)) return false;
        AudioSource s = AcquireVoice(host);
        if (s == null) return false;
        float distance = Vector3.Distance(listener, missile);
        s.transform.position = listener + (missile - listener) * Mathf.Min(1f, 60f / Mathf.Max(1f, distance));
        s.pitch = pitch;
        s.PlayOneShot(clip, Mathf.Lerp(.7f, .25f, distance / Reach));
        Played++;
        return true;
    }

    private AudioSource AcquireVoice(Transform host)
    {
        AudioSource voice = voices[nextVoice];
        if (voice == null)
        {
            var go = new GameObject("BoscaliMissileBoom" + nextVoice) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(host, false);
            voice = go.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.dopplerLevel = 0f;
            voice.minDistance = 40f;
            voice.maxDistance = 400f;
            voices[nextVoice] = voice;
            routed = false;
        }
        nextVoice = (nextVoice + 1) % voices.Length;
        if (!routed)
        {
            AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (group != null)
            {
                for (int i = 0; i < voices.Length; i++) if (voices[i] != null) voices[i].outputAudioMixerGroup = group;
                routed = true;
            }
        }
        return voice;
    }

    internal void Reset()
    {
        inside.Clear();
        heard.Clear();
        routed = false;
    }

    internal void Release()
    {
        Reset();
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] != null) Object.Destroy(voices[i].gameObject);
            voices[i] = null;
        }
    }
}
