using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Core.Effects.Immersion;

/// <summary>
/// Plays the sharp crack of a supersonic round that passes close to the camera, deeper for heavy shells, which also jolt
/// the view; your own rounds stay silent.
/// </summary>
internal sealed class NearMissCrack
{
    internal const float Radius = 40f;
    private const float MinGap = .07f, SpeedOfSound = 340f;
    private static float lastAt = -1f;
    private readonly AudioSource[] voices = new AudioSource[3];
    private readonly Transform[] voiceTransforms = new Transform[3];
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
            voiceTransforms[i] = go.transform;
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
        Transform t = voiceTransforms[next];
        next = (next + 1) % voices.Length;
        if (s == null) return;
        if (!routed)
        {
            AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (group != null) { for (int i = 0; i < voices.Length; i++) if (voices[i] != null) voices[i].outputAudioMixerGroup = group; routed = true; }
        }

        float heavy = massPerRound > 0f ? Mathf.InverseLerp(Mathf.Log(.01f), Mathf.Log(1f), Mathf.Log(massPerRound)) : .4f;
        t.position = at;
        s.pitch = Mathf.Lerp(1.15f, .7f, heavy) * Random.Range(.92f, 1.08f);
        s.PlayOneShot(clip, Mathf.Lerp(.6f, 1f, heavy));
        Played++;
        if (heavy > .55f && SceneSingleton<CameraStateManager>.i != null)
            SceneSingleton<CameraStateManager>.i.ShakeCamera(Mathf.Clamp01(1f - miss / Radius) * .6f, 0f);
    }

    internal void Reset() { next = 0; lastAt = -1f; }

    internal void Release()
    {
        for (int i = 0; i < voices.Length; i++) if (voices[i] != null) Object.Destroy(voices[i].gameObject);
        routed = false;
    }
}

/// <summary>
/// Plays a sonic boom when the shock cone of a supersonic missile or another aircraft sweeps over the camera, once per
/// pass; your own aircraft is left out.
/// </summary>
internal sealed class MissileBoom
{
    private const float Reach = 1500f, AircraftReach = 3500f, ScanEvery = .5f;
    private const int MaxTracked = 48;

    private sealed class TrackedUnit
    {
        public Transform Transform;
        public Rigidbody Body;
        public bool IsAircraft;
        public bool Inside;
        public bool Heard;
    }

    private readonly Dictionary<Unit, TrackedUnit> tracked = new Dictionary<Unit, TrackedUnit>(MaxTracked);
    private readonly Stack<TrackedUnit> pool = new Stack<TrackedUnit>(MaxTracked);
    private readonly HashSet<Unit> heard = new HashSet<Unit>();
    private readonly List<Unit> drop = new List<Unit>(16);
    private readonly AudioSource[] voices = new AudioSource[2];
    private readonly Transform[] voiceTransforms = new Transform[2];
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
        float nowTime = Time.unscaledTime;
        if (nowTime >= nextScan)
        {
            nextScan = nowTime + ScanEvery;
            drop.Clear();
            foreach (KeyValuePair<Unit, TrackedUnit> kv in tracked)
            {
                Unit u = kv.Key;
                TrackedUnit entry = kv.Value;
                float reach = entry.IsAircraft ? AircraftReach : Reach;
                if (u == null || u.disabled || entry.Transform == null || (entry.Transform.position - listener).sqrMagnitude > reach * reach)
                    drop.Add(u);
            }
            for (int i = 0; i < drop.Count; i++)
            {
                Unit u = drop[i];
                if (tracked.TryGetValue(u, out TrackedUnit entry))
                {
                    tracked.Remove(u);
                    Recycle(entry);
                }
                heard.Remove(u);
            }
            drop.Clear();
            foreach (Unit u in heard)
                if (u == null) drop.Add(u);
            for (int i = 0; i < drop.Count; i++) heard.Remove(drop[i]);
            List<Unit> units = UnitRegistry.allUnits;
            for (int i = 0; units != null && i < units.Count && tracked.Count < MaxTracked; i++)
            {
                Unit u = units[i];
                if (u == null || u.disabled || tracked.ContainsKey(u) || heard.Contains(u)) continue;
                bool isAircraft = u is Aircraft;
                if (!isAircraft && !(u is Missile)) continue;
                if (isAircraft && GameManager.IsLocalAircraft(u)) continue;
                float reach = isAircraft ? AircraftReach : Reach;
                Transform t = u.transform;
                if ((t.position - listener).sqrMagnitude < reach * reach)
                {
                    TrackedUnit entry = pool.Count > 0 ? pool.Pop() : new TrackedUnit();
                    entry.Transform = t;
                    entry.Body = u is Missile m ? m.rb : ((Aircraft)u).rb;
                    entry.IsAircraft = isAircraft;
                    entry.Inside = false;
                    entry.Heard = false;
                    tracked[u] = entry;
                }
            }
        }
        foreach (KeyValuePair<Unit, TrackedUnit> kv in tracked)
        {
            TrackedUnit entry = kv.Value;
            if (entry.Heard) continue;
            Unit u = kv.Key;
            if (u == null || u.disabled || entry.Body == null || entry.Transform == null) continue;
            Vector3 at = entry.Transform.position;
            bool now = InsideCone(listener - at, entry.Body.linearVelocity, LevelInfo.GetSpeedOfSound(at.GlobalY()));
            if (now && !entry.Inside)
            {
                if (nowTime - lastBoom <= .2f) continue;
                if (Play(listener, at, entry.IsAircraft, host))
                {
                    entry.Heard = true;
                    heard.Add(u);
                    lastBoom = nowTime;
                }
                else continue;
            }
            entry.Inside = now;
        }
    }

    private void Recycle(TrackedUnit entry)
    {
        entry.Transform = null;
        entry.Body = null;
        entry.IsAircraft = false;
        entry.Inside = false;
        entry.Heard = false;
        pool.Push(entry);
    }

    private bool Play(Vector3 listener, Vector3 sourcePos, bool isAircraft, Transform host)
    {
        AudioClip clip = GameAssets.i != null ? GameAssets.i.sonicBoom : null;
        if (clip == null || host == null) return false;
        float pitch = isAircraft ? .85f : 1.3f;
        float reach = isAircraft ? AircraftReach : Reach;
        if (!FxVoiceBus.TryOneShot(clip.length / pitch)) return false;
        AudioSource s = AcquireVoice(host, out Transform t);
        if (s == null) return false;
        float distance = Vector3.Distance(listener, sourcePos);
        t.position = listener + (sourcePos - listener) * Mathf.Min(1f, 60f / Mathf.Max(1f, distance));
        s.pitch = pitch;
        s.PlayOneShot(clip, isAircraft ? Mathf.Lerp(1f, .30f, distance / reach) : Mathf.Lerp(.7f, .25f, distance / reach));
        Played++;
        return true;
    }

    private AudioSource AcquireVoice(Transform host, out Transform voiceTransform)
    {
        AudioSource voice = voices[nextVoice];
        voiceTransform = voiceTransforms[nextVoice];
        if (voice == null)
        {
            var go = new GameObject("BoscaliMissileBoom" + nextVoice) { hideFlags = HideFlags.DontSave };
            voiceTransform = go.transform;
            voiceTransform.SetParent(host, false);
            voice = go.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1f;
            voice.dopplerLevel = 0f;
            voice.minDistance = 40f;
            voice.maxDistance = 400f;
            voices[nextVoice] = voice;
            voiceTransforms[nextVoice] = voiceTransform;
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
        foreach (KeyValuePair<Unit, TrackedUnit> kv in tracked) Recycle(kv.Value);
        tracked.Clear();
        heard.Clear();
        drop.Clear();
        routed = false;
    }

    internal void Release()
    {
        Reset();
        for (int i = 0; i < voices.Length; i++)
        {
            if (voices[i] != null) Object.Destroy(voices[i].gameObject);
            voices[i] = null;
            voiceTransforms[i] = null;
        }
    }
}
