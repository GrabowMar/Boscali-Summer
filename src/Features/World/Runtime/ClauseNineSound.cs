using System;
using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.World.Runtime;

// What one hears aboard the company's ship: short sounds where they happen, and what runs for as long as it runs. A thing in a place that
// cannot be seen from where one stands sounds as through a bulkhead.
internal sealed class ClauseNineSound : MonoBehaviour
{
    private const int Voices = 10;
    private const float Through = .18f, Muffled = 520f, Clear = 22000f, Fade = 1.6f;

    private sealed class Loop
    {
        internal AudioSource Voice;
        internal AudioLowPassFilter Wall;
        internal ulong Places;
        internal Func<float> Volume, Pitch;
        internal bool Reaches(Vector3 ear) => Voice.spatialBlend == 0f || (Voice.transform.position - ear).sqrMagnitude < Voice.maxDistance * Voice.maxDistance;
    }

    private readonly List<Loop> loops = new List<Loop>();
    private readonly AudioSource[] shots = new AudioSource[Voices];
    private ClauseNineRooms rooms;
    private Renderer cabin;
    private int next;

    internal void Fit(ClauseNineRooms owner)
    {
        rooms = owner;
        Transform control = transform.Find("rooms/control");    // her engineers sit behind glass
        if (control != null) cabin = control.GetComponent<Renderer>();
        for (int i = 0; i < Voices; i++) shots[i] = Voice("Sound " + i, 1.5f);
    }

    internal void Play(string clip, Vector3 at, float volume = 1f, float near = 1.5f, float pitch = 1f)
    {
        AudioClip sound = SfxClips.Get(clip);
        if (sound == null)
        {
            ModLog.WarnOnce("ClauseNineSound." + clip, "there is no sound called " + clip);
            return;
        }
        AudioSource voice = shots[next++ % Voices];
        voice.transform.position = at;
        voice.minDistance = near;
        voice.maxDistance = near * 40f;
        voice.pitch = pitch;
        voice.clip = sound;
        voice.volume = volume;
        voice.Play();
    }

    // Runs for as long as its volume says so. places: where one hears it as if one stood beside it; elsewhere it comes through the walls. Without
    // a spot of its own it is heard alike wherever one stands. Answers with that spot, for a thing that moves.
    internal Transform Hum(string clip, Vector3? at, string places, Func<float> volume, Func<float> pitch = null, float near = 2f) =>
        Hum(clip, at, places != null ? rooms.View.Mask(places) : ulong.MaxValue, volume, pitch, near);

    internal Transform Hum(string clip, Vector3? at, ulong places, Func<float> volume, Func<float> pitch, float near)
    {
        AudioSource voice = Voice(clip, near);
        voice.clip = SfxClips.Get(clip);
        voice.loop = true;
        voice.volume = 0f;
        if (at.HasValue) voice.transform.position = at.Value;
        else voice.spatialBlend = 0f;
        if (voice.clip == null) ModLog.WarnOnce("ClauseNineSound." + clip, "there is no sound called " + clip);
        var wall = voice.gameObject.AddComponent<AudioLowPassFilter>();
        wall.cutoffFrequency = Clear;
        loops.Add(new Loop { Voice = voice, Wall = wall, Places = places, Volume = volume, Pitch = pitch });
        return voice.transform;
    }

    private void Update()
    {
        Camera ear = Camera.main;
        if (ear == null || rooms == null) return;
        float step = Fade * Time.deltaTime;
        bool glass = cabin != null && cabin.bounds.Contains(ear.transform.position);
        foreach (Loop loop in loops)
        {
            if (loop.Voice.clip == null) continue;
            bool open = loop.Places == ulong.MaxValue || (rooms.View.Sees(loop.Places) && !(glass && !cabin.bounds.Contains(loop.Voice.transform.position)));
            float to = loop.Reaches(ear.transform.position) ? loop.Volume() * (open ? 1f : Through) : 0f;
            loop.Voice.volume = Mathf.MoveTowards(loop.Voice.volume, to, step);
            if (loop.Pitch != null) loop.Voice.pitch = Mathf.MoveTowards(loop.Voice.pitch, loop.Pitch(), step);
            loop.Wall.cutoffFrequency = Mathf.Lerp(loop.Wall.cutoffFrequency, open ? Clear : Muffled, 1f - Mathf.Exp(-9f * Time.deltaTime));
            bool sounds = loop.Voice.volume > .001f || to > 0f;
            if (sounds && !loop.Voice.isPlaying) loop.Voice.Play();
            else if (!sounds && loop.Voice.isPlaying) loop.Voice.Pause();
        }
    }

    private AudioSource Voice(string name, float near)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource voice = go.AddComponent<AudioSource>();
        voice.playOnAwake = false;
        voice.spatialBlend = 1f;
        voice.dopplerLevel = 0f;
        voice.minDistance = near;
        voice.maxDistance = near * 40f;
        if (SoundManager.i != null) voice.outputAudioMixerGroup = SoundManager.i.EffectsMixer;
        return voice;
    }
}
