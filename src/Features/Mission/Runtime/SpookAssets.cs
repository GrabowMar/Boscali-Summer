using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Effects.Fx;

namespace BoscaliSummer.Features.Mission.Runtime;

internal static class SpookAudio
{
    public const string Stamp = "spook-stamp", File = "spook-file", Whisper = "spook-whisper",
        Wake = "spook-wake", Ace = "spook-ace", Gate = "spook-gate";

    private static AudioSource source;

    public static int Played { get; private set; }

    public static void Menu(string name, RectTransform page, float volume = .8f)
    {
        if (DynamicMap.mapMaximized && page != null && page.gameObject.activeInHierarchy) Play(name, volume);
    }

    public static void Play(string name, float volume = .8f)
    {
        try
        {
            if (source == null)
            {
                var go = new GameObject("BoscaliSummer.SpookAudio");
                UnityEngine.Object.DontDestroyOnLoad(go);
                source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
            }
            AudioMixerGroup group = SoundManager.i != null ? SoundManager.i.EffectsMixer : null;
            if (group == null) return;
            if (source.outputAudioMixerGroup != group) source.outputAudioMixerGroup = group;
            AudioClip clip = SfxClips.Get(name);
            if (clip == null || !FxVoiceBus.TryOneShot(clip.length)) return;
            source.PlayOneShot(clip, volume);
            Played++;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("[Spooktober] sound " + name + ": " + e.Message); }
    }
}

internal static class SpookAssets
{
    private const string Resource = "BoscaliSummer.Spooktober.spooktober.bundle";
    private const string ParticleResource = "BoscaliSummer.Spooktober.hell-particles.bundle";
    private const string MeshBundle = "BoscaliSummer.Spooktober.hell-meshes.bundle";

    private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
    private static GameObject portalParticles;
    private static Shader radGhost, hellfire, hellPortal, hellMatter, hellSky, ashSurface, hellInfection;
    private static Material[] matterShared;
    private static Material ashShared, infectionShared;
    private static bool attempted, particlesAttempted;

    public static Shader RadGhost { get { Load(); return radGhost; } }
    public static Shader Hellfire { get { Load(); return hellfire; } }
    public static Shader HellPortal { get { Load(); return hellPortal; } }
    internal static Shader HellMatter { get { Load(); return hellMatter; } }
    internal static Shader HellSky { get { Load(); return hellSky; } }
    internal static Shader AshSurface { get { Load(); return ashSurface; } }
    internal static Shader HellInfection { get { Load(); return hellInfection; } }
    internal static GameObject PortalParticles { get { LoadParticles(); return portalParticles; } }

    internal static Mesh Mesh(string key)
    {
        if (key == null) return null;
        if (!Meshes.TryGetValue(key, out Mesh mesh))
        {
            AssetBundle bundle = AssetStore.Bundle(MeshBundle, 24 * 1024 * 1024, typeof(SpookAssets).Assembly);
            Meshes[key] = mesh = bundle == null ? null : bundle.LoadAsset<Mesh>(key);
        }
        return mesh;
    }

    internal static Material[] MatterMaterials => matterShared ??= CreateMatterMaterials();

    internal static Material AshMaterial()
    {
        if (ashShared != null) return ashShared;
        Shader shader = AshSurface;
        if (shader == null) return null;
        ashShared = new Material(shader) { name = "Hell Sooted Wasteland" };
        return ashShared;
    }

    internal static Material InfectionMaterial()
    {
        if (infectionShared != null) return infectionShared;
        Shader shader = HellInfection;
        if (shader == null) return null;
        infectionShared = new Material(shader) { name = "Hell Branching Infection" };
        return infectionShared;
    }

    internal static Vector2 GroundUv(GlobalPosition at) => new Vector2(at.x, at.z);

    internal static void Release()
    {
        if (matterShared != null)
        {
            foreach (Material material in matterShared)
                if (material != null) UnityEngine.Object.Destroy(material);
            matterShared = null;
        }
        if (ashShared != null) UnityEngine.Object.Destroy(ashShared);
        if (infectionShared != null) UnityEngine.Object.Destroy(infectionShared);
        ashShared = infectionShared = null;

        Meshes.Clear();
        AssetStore.ReleaseBundle(MeshBundle, true);
        AssetStore.ReleaseBundle(Resource, true);
        AssetStore.ReleaseBundle(ParticleResource, true);
        portalParticles = null;
        particlesAttempted = false;
        radGhost = hellfire = hellPortal = hellMatter = hellSky = ashSurface = hellInfection = null;
        attempted = false;
    }

    private static Material[] CreateMatterMaterials()
    {
        Shader shader = HellMatter;
        if (shader == null) shader = Hellfire;
        if (shader == null) return new Material[3];
        var result = new Material[3];
        for (int i = 0; i < result.Length; i++)
        {
            var material = new Material(shader) { name = "Hell " + (i == 0 ? "Obsidian" : i == 1 ? "Exposed Ribs" : "Furnace") };
            material.SetColor("_Char", i == 0 ? new Color(.035f, .038f, .045f) : new Color(.095f, .063f, .052f));
            material.SetFloat("_Layer", i);
            material.SetFloat("_Intensity", i == 2 ? 2.1f : .18f);
            material.SetFloat("_NoiseScale", .65f);
            material.SetFloat("_FarDistance", 1000000f);
            material.SetFloat("_CrackWidth", .035f);
            result[i] = material;
        }
        return result;
    }

    private static void LoadParticles()
    {
        if (particlesAttempted) return;
        particlesAttempted = true;
        try
        {
            AssetBundle particleBundle = AssetStore.Bundle(ParticleResource, 512 * 1024, typeof(SpookAssets).Assembly);
            portalParticles = particleBundle != null ? particleBundle.LoadAsset<GameObject>("assets/hellparticles/hellportalparticles.prefab") : null;
        }
        catch (Exception error) { Debug.LogWarning("[Spooktober] hell-particles.bundle: " + error.Message); }
        if (portalParticles == null) Debug.LogWarning("[Spooktober] Authored portal particles unavailable; using the small native ash fallback");
    }

    private static void Load()
    {
        if (attempted) return;
        attempted = true;
        try
        {
            AssetBundle bundle = AssetStore.Bundle(Resource, 512 * 1024, typeof(SpookAssets).Assembly);
            if (bundle != null)
                foreach (Shader shader in bundle.LoadAllAssets<Shader>())
                {
                    if (!shader.isSupported) continue;
                    if (shader.name == "Boscali/RadGhost") radGhost = shader;
                    else if (shader.name == "Boscali/Hellfire") hellfire = shader;
                    else if (shader.name == "Boscali/HellPortal") hellPortal = shader;
                    else if (shader.name == "Boscali/HellMatter") hellMatter = shader;
                    else if (shader.name == "Boscali/HellSky") hellSky = shader;
                    else if (shader.name == "Boscali/SootedWasteland") ashSurface = shader;
                    else if (shader.name == "Boscali/HellInfection") hellInfection = shader;
                }
        }
        catch (Exception error) { Debug.LogError("[Spooktober] spooktober.bundle: " + error.Message); }
        if (radGhost == null) Debug.LogWarning("[Spooktober] Boscali/RadGhost unavailable (nomodkit/mods/boscalisummer/tools/Compile-SpooktoberAssets.ps1): rad look is embers only");
        if (hellfire == null || hellPortal == null) Debug.LogWarning("[Spooktober] Boscali/Hellfire or HellPortal unavailable: hell look is embers only");
    }
}
