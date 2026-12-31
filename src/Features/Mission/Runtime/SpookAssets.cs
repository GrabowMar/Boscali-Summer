using System;
using UnityEngine;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;
using BoscaliSummer.Core.Ui;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class SpookAudio
{
    public const string Stamp = "spook-stamp", File = "spook-file", Whisper = "spook-whisper",
        Wake = "spook-wake", Ace = "spook-ace", Gate = "spook-gate", Gigafly = "gigafly-buzz";

    private static AudioSource source;

    public static int Played { get; private set; }

    public static void Menu(string name, RectTransform page, float volume = .8f)
    {
        if (DynamicMap.mapMaximized && page != null && page.gameObject.activeInHierarchy) Play(name, volume);
    }

    public static void Play(string name, float volume = .8f)
    {
        if (Application.isBatchMode) return;
        try
        {
            if (source == null)
            {
                var go = new GameObject("BoscaliSummer.SpookAudio");
                UnityEngine.Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                AvAudioSynth.Configure2D(source, loop: false, priority: 48);
            }
            if (!AudioKit.Route(source, AudioMixerKind.Effects)) return;
            AudioClip clip = SfxClips.Get(name);
            if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
            source.PlayOneShot(clip, volume);
            Played++;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] sound " + name + ": " + e.Message); }
    }

    public static void Release()
    {
        if (source == null) return;
        UnityEngine.Object.Destroy(source.gameObject);
        source = null;
    }
}

/// <summary>
/// Procedural Voidspawn Cosmic Horror adaptive audio synthesizer via <see cref="AvAudioSynth"/> and
/// <see cref="AudioKit"/>: 0.4 s vacuum drop into pelagic leviathan groan on crossing, layered abyssal sub-bass &amp;
/// dissonant nerve-harmonic drone shifting per shattered Void Heart, telegraphed Anomaly Pulse charge/impact cues, and
/// pitch-randomized organic chitin/crystalline rupture SFX.
/// </summary>
internal static class FoldAudio
{
    private const int SampleRate = 22050;
    private const string DroneVoiceId = "fold-drone";
    private const float PlayRetryCooldown = 1f;
    private const float BaseDroneGain = 0.28f;
    private const float TensionDroneGain = 0.26f;

    private static GameObject host;
    private static AudioSource oneShotSource, droneBaseSource, droneTensionSource;
    private static AudioClip crossingClip, droneBaseClip, droneTensionClip, pulseChargeClip, pulseHitClip;
    private static AudioClip[] shatterClips;
    private static bool clipsBuilt, droneSlotHeld;
    private static float baseRetryAt, tensionRetryAt;
    private static uint rng = 0x51A7F01Du;
    private static int lastShatter = -1;

    internal static int CuesPlayed { get; private set; }
    internal static bool DroneActive => droneBaseSource != null && droneBaseSource.isPlaying && droneBaseSource.volume > 0.005f;

    internal static void PlayCrossing(float volume = 0.9f)
    {
        if (Application.isBatchMode) return;
        EnsureClips();
        PlayOneShot(crossingClip, Mathf.Clamp01(volume), 1f);
    }

    internal static void PlayShatter(float volume = 0.85f)
    {
        if (Application.isBatchMode) return;
        EnsureClips();
        if (shatterClips == null || shatterClips.Length == 0) return;
        int count = shatterClips.Length;
        int idx = NextVariant(lastShatter, count);
        lastShatter = idx;
        float pitch = 1f + NextSigned() * 0.06f;
        float gain = Mathf.Clamp01(volume) * (1f + NextSigned() * 0.08f);
        PlayOneShot(shatterClips[idx], gain, pitch);
    }

    internal static void PlayPulseCharge(float volume = 0.72f)
    {
        if (Application.isBatchMode) return;
        EnsureClips();
        PlayOneShot(pulseChargeClip, Mathf.Clamp01(volume), 1f + NextSigned() * 0.02f);
    }

    internal static void PlayPulseImpact(float volume = 0.88f)
    {
        if (Application.isBatchMode) return;
        EnsureClips();
        PlayOneShot(pulseHitClip, Mathf.Clamp01(volume), 1f + NextSigned() * 0.04f);
    }

    internal static void UpdateDrone(bool insideFold, int brokenAnchors, float unravel01, float dt)
    {
        if (Application.isBatchMode) return;
        if (!insideFold && host == null) return;
        if (insideFold)
        {
            EnsureClips();
            if (!EnsureHost()) return;
        }
        if (droneBaseSource == null || droneTensionSource == null) return;

        bool routed = AudioKit.Route(droneBaseSource, AudioMixerKind.Effects) &&
                      AudioKit.Route(droneTensionSource, AudioMixerKind.Effects);
        if (!routed)
        {
            StopDroneImmediate();
            return;
        }

        float step = Mathf.Clamp(dt, 0f, 0.1f);
        float now = Time.unscaledTime;
        int broken = Mathf.Clamp(brokenAnchors, 0, 3);
        float unravel = Mathf.Clamp01(unravel01);

        float targetBase = insideFold ? BaseDroneGain * (1f + 0.15f * broken) : 0f;
        float tensionMix = broken == 0 ? 0.12f : broken == 1 ? 0.42f : broken == 2 ? 0.76f : 1f;
        float targetTension = insideFold ? TensionDroneGain * Mathf.Max(tensionMix, unravel) : 0f;

        float targetBasePitch = 1f + broken * 0.03f + unravel * 0.11f;
        float targetTensionPitch = 1f + broken * 0.055f + unravel * 0.16f;

        bool wantSlot = insideFold || droneBaseSource.volume > 0.004f || droneTensionSource.volume > 0.004f;
        if (!droneSlotHeld && wantSlot && FxVoiceBus.TryStartLoop(DroneVoiceId))
            droneSlotHeld = true;

        if (!droneSlotHeld) return;

        StepLoop(droneBaseSource, droneBaseClip, ref baseRetryAt, targetBase, targetBasePitch, step, now);
        StepLoop(droneTensionSource, droneTensionClip, ref tensionRetryAt, targetTension, targetTensionPitch, step, now);

        if (!insideFold && droneBaseSource.volume <= 0.002f && droneTensionSource.volume <= 0.002f)
            StopDroneImmediate();
    }

    internal static void StopDroneImmediate()
    {
        if (droneBaseSource != null) { droneBaseSource.Stop(); droneBaseSource.volume = 0f; }
        if (droneTensionSource != null) { droneTensionSource.Stop(); droneTensionSource.volume = 0f; }
        if (droneSlotHeld)
        {
            FxVoiceBus.EndLoop(DroneVoiceId);
            droneSlotHeld = false;
        }
    }

    internal static void Release()
    {
        StopDroneImmediate();
        if (host != null) UnityEngine.Object.Destroy(host);
        host = null;
        oneShotSource = droneBaseSource = droneTensionSource = null;

        DestroyClip(ref crossingClip);
        DestroyClip(ref droneBaseClip);
        DestroyClip(ref droneTensionClip);
        DestroyClip(ref pulseChargeClip);
        DestroyClip(ref pulseHitClip);
        if (shatterClips != null)
        {
            for (int i = 0; i < shatterClips.Length; i++) DestroyClip(ref shatterClips[i]);
            shatterClips = null;
        }
        clipsBuilt = false;
        baseRetryAt = tensionRetryAt = 0f;
        lastShatter = -1;
    }

    private static void DestroyClip(ref AudioClip clip)
    {
        if (clip != null) UnityEngine.Object.Destroy(clip);
        clip = null;
    }

    private static void StepLoop(AudioSource src, AudioClip clip, ref float retryAt, float targetVol, float targetPitch, float dt, float now)
    {
        if (src == null || clip == null) return;
        if (src.clip != clip) src.clip = clip;
        src.volume = Mathf.MoveTowards(src.volume, targetVol, dt * (targetVol > src.volume ? 0.35f : 0.65f));
        src.pitch = Mathf.MoveTowards(src.pitch, targetPitch, dt * 0.25f);
        if (src.volume > 0.003f)
        {
            if (!src.isPlaying && now >= retryAt)
            {
                retryAt = now + PlayRetryCooldown;
                src.Play();
            }
        }
        else if (src.isPlaying)
        {
            src.Stop();
        }
    }

    private static void PlayOneShot(AudioClip clip, float volume, float pitch)
    {
        if (clip == null || volume <= 0.001f || !EnsureHost()) return;
        if (!AudioKit.Route(oneShotSource, AudioMixerKind.Effects)) return;
        if (!FxVoiceBus.TryOneShot(clip.length)) return;
        oneShotSource.pitch = Mathf.Clamp(pitch, 0.7f, 1.35f);
        oneShotSource.PlayOneShot(clip, Mathf.Clamp01(volume));
        CuesPlayed++;
    }

    private static bool EnsureHost()
    {
        if (host != null && oneShotSource != null && droneBaseSource != null && droneTensionSource != null)
            return true;
        try
        {
            host = new GameObject("BoscaliSummer.FoldAudio") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(host);

            oneShotSource = host.AddComponent<AudioSource>();
            AvAudioSynth.Configure2D(oneShotSource, loop: false, priority: 44);

            droneBaseSource = MakeChildSource("FoldDroneBase");
            droneTensionSource = MakeChildSource("FoldDroneTension");
            return true;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] FoldAudio host: " + e.Message);
            return false;
        }
    }

    private static AudioSource MakeChildSource(string name)
    {
        var child = new GameObject(name);
        child.transform.SetParent(host.transform, false);
        AudioSource src = child.AddComponent<AudioSource>();
        AvAudioSynth.Configure2D(src, loop: true, priority: 52);
        src.volume = 0f;
        return src;
    }

    private static void EnsureClips()
    {
        if (clipsBuilt) return;
        clipsBuilt = true;
        try
        {
            crossingClip = BuildCrossingClip();
            droneBaseClip = BuildDroneBaseClip();
            droneTensionClip = BuildDroneTensionClip();
            pulseChargeClip = BuildPulseChargeClip();
            pulseHitClip = BuildPulseHitClip();
            shatterClips = new[]
            {
                BuildRuptureClip("FoldRupture0", 0x1A2B3C4Du, 1.00f),
                BuildRuptureClip("FoldRupture1", 0x5E6F7081u, 1.11f),
                BuildRuptureClip("FoldRupture2", 0x92A3B4C5u, 0.88f),
            };
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("[Spooktober] FoldAudio synth: " + e.Message);
        }
    }

    // 0.4 s vacuum air-drop + stark dead-air stillness + deep pelagic leviathan resonant groan.
    private static AudioClip BuildCrossingClip()
    {
        const float duration = 1.45f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        uint state = 0xC051C001u;
        float lp = 0f;
        double phaseSub = 0.0, phaseGroan = 0.0, phaseOvertone = 0.0;
        const double twoPi = System.Math.PI * 2.0;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float s = 0f;

            // Phase 1 (0..0.38 s): sudden vacuum pressure suction downward.
            if (t < 0.38f)
            {
                float u = t / 0.38f;
                float env = Mathf.Sin(u * Mathf.PI) * (1f - 0.35f * u);
                float alpha = Mathf.Lerp(0.30f, 0.012f, u * u);
                lp += alpha * (AvAudioSynth.NextWhiteNoise(ref state) - lp);
                float subHz = Mathf.Lerp(108f, 30f, u);
                phaseSub += twoPi * subHz / SampleRate;
                s += (lp * 0.62f + (float)System.Math.Sin(phaseSub) * 0.56f) * env;
            }
            // Phase 2 (0.38..0.46 s): eerie 80 ms abyssal vacuum silence.
            // Phase 3 (0.46..1.45 s): pelagic leviathan descending sub-groan + glassy nerve shimmer.
            else if (t >= 0.46f)
            {
                float dt = t - 0.46f;
                float env = Mathf.Exp(-dt * 2.4f) * Mathf.Clamp01(dt / 0.045f);
                float groanHz = Mathf.Lerp(54f, 31f, Mathf.Clamp01(dt / 0.90f));
                float mod = 1f + 0.04f * (float)System.Math.Sin(twoPi * 3.8 * dt);
                phaseGroan += twoPi * (groanHz * mod) / SampleRate;
                phaseOvertone += twoPi * (groanHz * 2.98 * mod) / SampleRate;
                float body = (float)System.Math.Sin(phaseGroan) * 0.80f
                           + (float)System.Math.Sin(phaseGroan * 1.5) * 0.36f
                           + (float)System.Math.Sin(phaseOvertone) * 0.24f;
                float nerve = ((float)System.Math.Sin(twoPi * 392.0 * dt)
                             + 0.52f * (float)System.Math.Sin(twoPi * 554.0 * dt)) * 0.16f * Mathf.Exp(-dt * 3.6f);
                s += body * env + nerve;
            }

            buf[i] = AvAudioSynth.SoftClipTanh(s, 1.2f);
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.24f, 0.80f);
        return AudioKit.CreateMonoClip("FoldCrossing", buf, SampleRate);
    }

    // 8.0 s seamless loop: deep pelagic leviathan sub-bass breathing drone (exact integer cycles -> zero seam click).
    private static AudioClip BuildDroneBaseClip()
    {
        const float duration = 8.0f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        uint state = 0xF01DBAA5u;
        float lp = 0f;
        const double twoPi = System.Math.PI * 2.0;

        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            float breath = 0.72f + 0.28f * (float)System.Math.Sin(twoPi * 0.25 * t);  // 2 cycles per 8 s
            float swell = 0.78f + 0.22f * (float)System.Math.Sin(twoPi * 0.375 * t);  // 3 cycles per 8 s
            double fm = 0.45 * System.Math.Sin(twoPi * 0.25 * t);
            float sub = (float)System.Math.Sin(twoPi * 32.0 * t + fm) * 0.58f
                      + (float)System.Math.Sin(twoPi * 48.0 * t) * 0.30f * breath
                      + (float)System.Math.Sin(twoPi * 64.125 * t + fm * 0.6) * 0.20f * swell
                      + (float)System.Math.Sin(twoPi * 96.25 * t) * 0.11f * breath;
            lp += 0.010f * (AvAudioSynth.NextWhiteNoise(ref state) - lp);
            buf[i] = sub + lp * 0.22f * breath;
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.20f, 0.82f);
        return AudioKit.CreateMonoClip("FoldDroneBase", buf, SampleRate);
    }

    // 8.0 s seamless loop: dissonant abyssal nerve-tritone harmonic groan fading in per shattered Void Heart.
    private static AudioClip BuildDroneTensionClip()
    {
        const float duration = 8.0f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        const double twoPi = System.Math.PI * 2.0;

        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            float swellA = 0.62f + 0.38f * (float)System.Math.Sin(twoPi * 0.5 * t);    // 4 cycles
            float swellB = 0.62f + 0.38f * (float)System.Math.Sin(twoPi * 0.625 * t);  // 5 cycles
            double vib = 0.35 * System.Math.Sin(twoPi * 0.375 * t);
            // Tritone / minor-second pelagic tension intervals (all exact multiples of 0.125 Hz over 8 s).
            float s = (float)System.Math.Sin(twoPi * 112.0 * t + vib) * 0.34f * swellA
                    + (float)System.Math.Sin(twoPi * 158.5 * t) * 0.28f * swellB
                    + (float)System.Math.Sin(twoPi * 224.25 * t - vib) * 0.20f * swellA
                    + (float)System.Math.Sin(twoPi * 317.0 * t) * 0.14f * swellB
                    + (float)System.Math.Sin(twoPi * 476.25 * t) * 0.08f * swellA;
            buf[i] = s;
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.18f, 0.82f);
        return AudioKit.CreateMonoClip("FoldDroneTension", buf, SampleRate);
    }

    // Organic chitin carapace crack + wet sub-rupture thump + eerie descending bioluminescent resonance.
    private static AudioClip BuildRuptureClip(string name, uint seed, float pitchMul)
    {
        const float duration = 0.96f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        uint state = seed;
        float hpPrev = 0f, lp = 0f;
        double phaseDrop = 0.0;
        const double twoPi = System.Math.PI * 2.0;
        double f0 = 620.0 * pitchMul;
        double f1 = 1040.0 * pitchMul;
        double f2 = 1690.0 * pitchMul;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float attack = Mathf.Clamp01(t / 0.004f);
            float noise = AvAudioSynth.NextWhiteNoise(ref state);
            float hp = noise - hpPrev;
            hpPrev = noise * 0.80f;
            lp += 0.08f * (noise - lp);

            // Sharp dual chitin crack transients at t=0 and t=0.045s.
            float crackA = hp * Mathf.Exp(-t * 28f) * 0.60f;
            float crackB = t > 0.045f ? hp * Mathf.Exp(-(t - 0.045f) * 22f) * 0.38f : 0f;
            float viscera = lp * Mathf.Exp(-t * 8.5f) * 0.38f;

            // Deep organic sub-rupture drop (92 -> 34 Hz).
            float dropHz = Mathf.Lerp(92f, 34f, Mathf.Clamp01(t / 0.38f));
            phaseDrop += twoPi * dropHz / SampleRate;
            float sub = (float)System.Math.Sin(phaseDrop) * Mathf.Exp(-t * 6.8f) * 0.58f;

            // Crystalline nerve-overtone shimmer trailing off.
            float chime = ((float)System.Math.Sin(twoPi * f0 * t) * Mathf.Exp(-t * 4.5f)
                         + (float)System.Math.Sin(twoPi * f1 * t) * Mathf.Exp(-t * 6.2f) * 0.65f
                         + (float)System.Math.Sin(twoPi * f2 * t) * Mathf.Exp(-t * 8.8f) * 0.35f) * 0.32f;

            buf[i] = AvAudioSynth.SoftClipTanh((crackA + crackB + viscera + sub + chime) * attack, 1.25f);
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.22f, 0.82f);
        return AudioKit.CreateMonoClip(name, buf, SampleRate);
    }

    // Rising eldritch leviathan pressure inhalation telegraph before an Anomaly Pulse fires.
    private static AudioClip BuildPulseChargeClip()
    {
        const float duration = 1.65f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        double phaseA = 0.0, phaseB = 0.0;
        const double twoPi = System.Math.PI * 2.0;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float u = t / duration;
            float env = Mathf.SmoothStep(0f, 1f, u * 1.35f) * (1f - Mathf.SmoothStep(0.92f, 1f, u));
            float hzA = Mathf.Lerp(48f, 198f, u * u);
            float hzB = Mathf.Lerp(142f, 594f, u * u);
            phaseA += twoPi * hzA / SampleRate;
            phaseB += twoPi * hzB / SampleRate;
            float s = ((float)System.Math.Sin(phaseA) * 0.66f + (float)System.Math.Sin(phaseB) * 0.30f) * env;
            buf[i] = AvAudioSynth.SoftClipTanh(s, 1.15f);
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.20f, 0.82f);
        return AudioKit.CreateMonoClip("FoldPulseCharge", buf, SampleRate);
    }

    // Unshielded Anomaly Pulse impact: abyssal shockwave thump + neural static surge.
    private static AudioClip BuildPulseHitClip()
    {
        const float duration = 0.78f;
        int n = (int)(SampleRate * duration);
        var buf = new float[n];
        uint state = 0xA0AA11E5u;
        double phase = 0.0;
        const double twoPi = System.Math.PI * 2.0;

        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SampleRate;
            float hz = Mathf.Lerp(86f, 26f, Mathf.Clamp01(t / 0.38f));
            phase += twoPi * hz / SampleRate;
            float thump = (float)System.Math.Sin(phase) * Mathf.Exp(-t * 5.8f) * 0.86f;
            float crackle = AvAudioSynth.NextWhiteNoise(ref state) * Mathf.Exp(-t * 12f) * 0.36f;
            float ring = (float)System.Math.Sin(twoPi * 466.0 * t) * Mathf.Exp(-t * 7.8f) * 0.24f;
            buf[i] = AvAudioSynth.SoftClipTanh(thump + crackle + ring, 1.25f);
        }

        AvAudioSynth.NormalizeRmsSoftKnee(buf, 0.24f, 0.80f);
        return AudioKit.CreateMonoClip("FoldPulseHit", buf, SampleRate);
    }

    private static int NextVariant(int last, int count)
    {
        if (count <= 1) return 0;
        rng = unchecked(rng * 1664525u + 1013904223u);
        int step = 1 + (int)((rng >> 16) % (uint)(count - 1));
        return ((last < 0 ? 0 : last) + step) % count;
    }

    private static float NextSigned()
    {
        rng = unchecked(rng * 1664525u + 1013904223u);
        return ((rng >> 8) * (1f / 8388608f)) - 1f;
    }
}

/// <summary>
/// Loads the RadGhost shader and the 5 Voidspawn Fold shaders from <c>spooktober.bundle</c>, owns the shared
/// GPU-instanced Fold materials, and frees all runtime shaders, materials, meshes and procedural audio on teardown.
/// </summary>
internal static class SpookAssets
{
    private const string Resource = "BoscaliSummer.Spooktober.spooktober.bundle";

    private static readonly int LayerId = Shader.PropertyToID("_Layer");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int StrengthId = Shader.PropertyToID("_Strength");
    private static readonly int UnravelId = Shader.PropertyToID("_Unravel");
    private static readonly int FogColorId = Shader.PropertyToID("_FogColor");
    private static readonly int FogDensityId = Shader.PropertyToID("_FogDensity");
    private static readonly int MistColorId = Shader.PropertyToID("_Color");
    private static readonly int MistEdgeColorId = Shader.PropertyToID("_EdgeColor");
    private static readonly int MistDensityId = Shader.PropertyToID("_Density");
    private static readonly int MistScrollSpeedId = Shader.PropertyToID("_ScrollSpeed");
    private static readonly int MistRadiusId = Shader.PropertyToID("_Radius");
    private static readonly int MistNoiseScaleId = Shader.PropertyToID("_NoiseScale");

    private static Shader radGhost, foldAperture, foldSurface, foldSky, foldFlesh, foldBleed, foldMist;
    private static Material[] foldSurfaceInterior, foldSurfaceOverworld;
    private static Material foldBleedShared;
    private static Material anchorBeamShared;
    private static Texture2D softLine;
    private static Material horizonTetherShared;
    private static Material overworldTetherShared;
    private static Material foldMistLowShared, foldMistMidShared, overworldMistCollarShared;
    private static Material overworldBleedFogLowShared, overworldBleedFogHighShared;
    private static bool attempted;

    public static Shader RadGhost { get { Load(); return radGhost; } }
    public static Shader FoldAperture { get { Load(); return foldAperture; } }
    internal static Shader FoldSurface { get { Load(); return foldSurface; } }
    internal static Shader FoldSky { get { Load(); return foldSky; } }
    internal static Shader FoldFlesh { get { Load(); return foldFlesh; } }
    internal static Shader FoldBleed { get { Load(); return foldBleed; } }
    internal static Shader FoldMist { get { Load(); return foldMist; } }

    public static Shader HellPortal => FoldAperture;

    /// <summary>Shared instanced FoldSurface materials for inside The Fold: rock and sinew, threads of light, the hearts of the anchors.</summary>
    internal static Material[] FoldSurfaceMaterials => foldSurfaceInterior ??= CreateFoldSurfaceMaterials(interior: true);

    /// <summary>Shared instanced FoldSurface materials for overworld props (FogDensity=0 so native Unity fog applies).</summary>
    internal static Material[] OverworldSurfaceMaterials => foldSurfaceOverworld ??= CreateFoldSurfaceMaterials(interior: false);

    /// <summary>Shared instanced FoldBleed material for overworld Reality Bleed ichor-mycelium ground discs.</summary>
    internal static Material BleedMaterial()
    {
        if (foldBleedShared != null) return foldBleedShared;
        Shader shader = FoldBleed;
        if (shader == null) return null;
        foldBleedShared = new Material(shader) { name = "Fold Reality Bleed", enableInstancing = true };
        return foldBleedShared;
    }

    /// <summary>The light that rises from the heart of an anchor.</summary>
    internal static Material AnchorBeamMaterial()
    {
        if (anchorBeamShared != null) return anchorBeamShared;
        anchorBeamShared = CreateAdditiveFilamentMaterial("Fold Anchor Vertical Beacon", new Color(1.25f, 1.05f, 0.66f, 0.42f), 2f, 1.75f);
        return anchorBeamShared;
    }

    /// <summary>Shared delicate pale-gold filament material for curved horizon tethers linking Resonant Anchors.</summary>
    internal static Material HorizonTetherMaterial()
    {
        if (horizonTetherShared != null) return horizonTetherShared;
        horizonTetherShared = CreateAdditiveFilamentMaterial("Fold Horizon Tether", new Color(1.08f, 0.98f, 0.70f, 0.22f), 2f, 1.35f);
        return horizonTetherShared;
    }

    /// <summary>Shared restrained cold Cherenkov cyan-indigo translucent filament for curved overworld Outer Resonance Pylons.</summary>
    internal static Material OverworldTetherMaterial()
    {
        if (overworldTetherShared != null) return overworldTetherShared;
        overworldTetherShared = CreateAdditiveFilamentMaterial("Fold Overworld Pylon Filament", new Color(0.68f, 0.92f, 1.15f, 0.42f), 1f, 1.55f);
        return overworldTetherShared;
    }

    /// <summary>Drifting cool luminous steel-indigo abyssal mist deck inside The Fold (Boscali/FoldMist).</summary>
    internal static Material FoldMistDeckMaterial(bool deepDeck)
    {
        if (deepDeck && foldMistLowShared != null) return foldMistLowShared;
        if (!deepDeck && foldMistMidShared != null) return foldMistMidShared;
        Shader shader = FoldMist;
        if (shader == null) return null;
        var mat = new Material(shader)
        {
            name = deepDeck ? "Fold Abyssal Mist Low" : "Fold Abyssal Mist Mid",
            enableInstancing = true
        };
        if (mat.HasProperty(MistColorId))
            mat.SetColor(MistColorId, deepDeck ? new Color(0.21f, 0.17f, 0.33f, 1f) : new Color(0.33f, 0.34f, 0.46f, 1f));
        if (mat.HasProperty(MistEdgeColorId))
            mat.SetColor(MistEdgeColorId, deepDeck ? new Color(0.12f, 0.09f, 0.21f, 1f) : new Color(0.20f, 0.18f, 0.32f, 1f));
        if (mat.HasProperty(MistDensityId)) mat.SetFloat(MistDensityId, deepDeck ? 0.56f : 0.24f);
        if (mat.HasProperty(MistScrollSpeedId)) mat.SetFloat(MistScrollSpeedId, deepDeck ? 0.018f : 0.026f);
        if (mat.HasProperty(MistRadiusId)) mat.SetFloat(MistRadiusId, 10000f);
        if (mat.HasProperty(MistNoiseScaleId)) mat.SetFloat(MistNoiseScaleId, deepDeck ? 0.00050f : 0.00072f);
        if (deepDeck) foldMistLowShared = mat;
        else foldMistMidShared = mat;
        return mat;
    }

    /// <summary>Subtle drifting void-mist collar under the suspended overworld Aperture (Boscali/FoldMist).</summary>
    internal static Material OverworldMistCollarMaterial()
    {
        if (overworldMistCollarShared != null) return overworldMistCollarShared;
        Shader shader = FoldMist;
        if (shader == null) return null;
        var mat = new Material(shader) { name = "Aperture Overworld Mist Collar", enableInstancing = true };
        if (mat.HasProperty(MistColorId)) mat.SetColor(MistColorId, new Color(0.26f, 0.36f, 0.50f, 1f));
        if (mat.HasProperty(MistEdgeColorId)) mat.SetColor(MistEdgeColorId, new Color(0.16f, 0.19f, 0.30f, 1f));
        if (mat.HasProperty(MistDensityId)) mat.SetFloat(MistDensityId, 0.34f);
        if (mat.HasProperty(MistScrollSpeedId)) mat.SetFloat(MistScrollSpeedId, 0.045f);
        if (mat.HasProperty(MistRadiusId)) mat.SetFloat(MistRadiusId, 260f);
        if (mat.HasProperty(MistNoiseScaleId)) mat.SetFloat(MistNoiseScaleId, 0.0085f);
        overworldMistCollarShared = mat;
        return overworldMistCollarShared;
    }

    /// <summary>Terrain-conforming creeping overworld void-fog shrouds expanding in lockstep with FoldBleed (_Age/_Duration via MPB).</summary>
    internal static Material OverworldCreepingFogMaterial(bool lowLayer)
    {
        if (lowLayer && overworldBleedFogLowShared != null) return overworldBleedFogLowShared;
        if (!lowLayer && overworldBleedFogHighShared != null) return overworldBleedFogHighShared;
        Shader shader = FoldMist;
        if (shader == null) return null;
        var mat = new Material(shader)
        {
            name = lowLayer ? "Fold Overworld Creeping Fog Low" : "Fold Overworld Creeping Fog High",
            enableInstancing = true
        };
        // Low layer: eerie cool misty ground-hugging wisps; High layer: soft pale cyan-indigo upper mist pockets.
        if (mat.HasProperty(MistColorId))
            mat.SetColor(MistColorId, lowLayer ? new Color(0.24f, 0.31f, 0.42f, 1f) : new Color(0.30f, 0.40f, 0.54f, 1f));
        if (mat.HasProperty(MistEdgeColorId))
            mat.SetColor(MistEdgeColorId, lowLayer ? new Color(0.14f, 0.17f, 0.26f, 1f) : new Color(0.18f, 0.22f, 0.34f, 1f));
        if (mat.HasProperty(MistDensityId)) mat.SetFloat(MistDensityId, lowLayer ? 0.42f : 0.22f);
        if (mat.HasProperty(MistScrollSpeedId)) mat.SetFloat(MistScrollSpeedId, lowLayer ? 0.026f : 0.040f);
        if (mat.HasProperty(MistNoiseScaleId)) mat.SetFloat(MistNoiseScaleId, lowLayer ? 0.0085f : 0.0072f);
        if (lowLayer) overworldBleedFogLowShared = mat;
        else overworldBleedFogHighShared = mat;
        return mat;
    }

    // Bright along the middle of a line, faint to its edges.
    private static Texture2D SoftLine()
    {
        if (softLine != null) return softLine;
        softLine = new Texture2D(1, 64, TextureFormat.RGBA32, false) { name = "Fold soft line", wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < 64; y++)
        {
            float off = Mathf.Abs((y + 0.5f) / 32f - 1f);
            softLine.SetPixel(0, y, new Color(1f, 1f, 1f, 0.72f * Mathf.Exp(-off * off * 60f) + 0.28f * (1f - off) * (1f - off)));
        }
        softLine.Apply(false, true);
        return softLine;
    }

    private static Material CreateAdditiveFilamentMaterial(string matName, Color tint, float fallbackLayer, float fallbackIntensity)
    {
        // Particles/Unlit multiplies vertex colors & alpha gradients on LineRenderers cleanly in URP.
        Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = FoldSurface;
        if (shader == null) return null;
        var mat = new Material(shader) { name = matName, enableInstancing = true };
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = 3005;
        if (mat.HasProperty(ShaderIds.Surface)) mat.SetFloat(ShaderIds.Surface, 1f);
        if (mat.HasProperty(ShaderIds.Blend)) mat.SetFloat(ShaderIds.Blend, 2f);
        if (mat.HasProperty(ShaderIds.SrcBlend)) mat.SetFloat(ShaderIds.SrcBlend, (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetFloat(ShaderIds.DstBlend, (float)UnityEngine.Rendering.BlendMode.One);
        if (mat.HasProperty(ShaderIds.ZWrite)) mat.SetFloat(ShaderIds.ZWrite, 0f);
        if (mat.HasProperty(ShaderIds.Cull)) mat.SetFloat(ShaderIds.Cull, (float)UnityEngine.Rendering.CullMode.Off);
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, tint);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, tint);
        mat.mainTexture = SoftLine();
        if (mat.HasProperty(LayerId)) mat.SetFloat(LayerId, fallbackLayer);
        if (mat.HasProperty(IntensityId)) mat.SetFloat(IntensityId, fallbackIntensity);
        return mat;
    }

    internal static void SetInteriorUnravel(float unravel01)
    {
        if (foldSurfaceInterior == null) return;
        float clamped = Mathf.Clamp01(unravel01);
        for (int i = 0; i < foldSurfaceInterior.Length; i++)
        {
            Material mat = foldSurfaceInterior[i];
            if (mat != null && mat.HasProperty(UnravelId)) mat.SetFloat(UnravelId, clamped);
        }
    }

    internal static void Release() => ReleaseInternal(unloadShaders: true);

    // Keeps Boscali/RadGhost alive for HangarXray's persistent glass/fuel materials while dropping the bundle header & all Spooktober materials/audio/meshes.
    internal static void ReleaseForMenu() => ReleaseInternal(unloadShaders: false);

    private static void ReleaseInternal(bool unloadShaders)
    {
        SpookAudio.Release();
        FoldAudio.Release();
        RadGhostLook.ReleaseCaches();
        FoldMeshKit.Release();

        DestroyMaterials(ref foldSurfaceInterior);
        DestroyMaterials(ref foldSurfaceOverworld);
        if (foldBleedShared != null) UnityEngine.Object.Destroy(foldBleedShared);
        if (anchorBeamShared != null) UnityEngine.Object.Destroy(anchorBeamShared);
        if (horizonTetherShared != null) UnityEngine.Object.Destroy(horizonTetherShared);
        if (overworldTetherShared != null) UnityEngine.Object.Destroy(overworldTetherShared);
        if (foldMistLowShared != null) UnityEngine.Object.Destroy(foldMistLowShared);
        if (foldMistMidShared != null) UnityEngine.Object.Destroy(foldMistMidShared);
        if (overworldMistCollarShared != null) UnityEngine.Object.Destroy(overworldMistCollarShared);
        if (overworldBleedFogLowShared != null) UnityEngine.Object.Destroy(overworldBleedFogLowShared);
        if (overworldBleedFogHighShared != null) UnityEngine.Object.Destroy(overworldBleedFogHighShared);
        if (softLine != null) UnityEngine.Object.Destroy(softLine);
        softLine = null;
        foldBleedShared = null;
        anchorBeamShared = null;
        horizonTetherShared = null;
        overworldTetherShared = null;
        foldMistLowShared = foldMistMidShared = overworldMistCollarShared = null;
        overworldBleedFogLowShared = overworldBleedFogHighShared = null;

        AssetStore.ReleaseBundle(Resource, unloadShaders);
        radGhost = foldAperture = foldSurface = foldSky = foldFlesh = foldBleed = foldMist = null;
        attempted = false;
    }

    private static void DestroyMaterials(ref Material[] set)
    {
        if (set == null) return;
        for (int i = 0; i < set.Length; i++)
            if (set[i] != null) UnityEngine.Object.Destroy(set[i]);
        set = null;
    }

    private static Material[] CreateFoldSurfaceMaterials(bool interior)
    {
        Shader shader = FoldSurface;
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) return new Material[3];

        var result = new Material[3];
        Color fogColor = new Color(0.31f, 0.35f, 0.44f, 1f);     // the horizon of FoldSky.shader
        float fogDensity = interior ? 0.00011f : 0f;
        for (int i = 0; i < result.Length; i++)
        {
            var mat = new Material(shader)
            {
                name = (interior ? "Fold " : "Aperture ") + (i == 0 ? "Rock" : i == 1 ? "Thread" : "Heart"),
                enableInstancing = true
            };
            if (mat.HasProperty(LayerId)) mat.SetFloat(LayerId, i);
            if (mat.HasProperty(IntensityId)) mat.SetFloat(IntensityId, 1f);
            if (mat.HasProperty(StrengthId)) mat.SetFloat(StrengthId, 1f);
            if (mat.HasProperty(UnravelId)) mat.SetFloat(UnravelId, 0f);
            if (mat.HasProperty(FogColorId)) mat.SetColor(FogColorId, fogColor);
            if (mat.HasProperty(FogDensityId)) mat.SetFloat(FogDensityId, fogDensity);
            result[i] = mat;
        }
        return result;
    }

    private static void Load()
    {
        if (attempted) return;
        attempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 512 * 1024);
            if (bundle != null)
                foreach (Shader shader in bundle.LoadAllAssets<Shader>())
                {
                    if (!shader.isSupported) continue;
                    if (shader.name == "Boscali/RadGhost") radGhost = shader;
                    else if (shader.name == "Boscali/FoldAperture") foldAperture = shader;
                    else if (shader.name == "Boscali/FoldSurface") foldSurface = shader;
                    else if (shader.name == "Boscali/FoldSky") foldSky = shader;
                    else if (shader.name == "Boscali/FoldFlesh") foldFlesh = shader;
                    else if (shader.name == "Boscali/FoldBleed") foldBleed = shader;
                    else if (shader.name == "Boscali/FoldMist") foldMist = shader;
                }
        }
        catch (Exception error) { Debug.LogError("[Spooktober] spooktober.bundle: " + error.Message); }
        if (radGhost == null) Debug.LogWarning("[Spooktober] Boscali/RadGhost unavailable (nomodkit/mods/boscalisummer/tools/Compile-SpooktoberAssets.ps1): rad look is embers only");
        if (foldAperture == null || foldSurface == null || foldSky == null || foldFlesh == null || foldBleed == null)
            Debug.LogWarning("[Spooktober] one or more Boscali/Fold* shaders unavailable in spooktober.bundle");
    }
}
