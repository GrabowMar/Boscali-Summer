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
        Wake = "spook-wake", Ace = "spook-ace", Gate = "spook-gate", Gigafly = "gigafly-buzz";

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
/// Loads the shaders, meshes and shared materials for the ghost look, hellfire, Hell portal, sky and ground from the
/// Spooktober bundles, and frees them on teardown.
/// </summary>
internal static class SpookAssets
{
    private const string Resource = "BoscaliSummer.Spooktober.spooktober.bundle";
    private const string MeshBundle = "BoscaliSummer.Spooktober.hell-meshes.bundle";

    private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
    private static Shader radGhost, hellfire, hellPortal, hellMatter, hellSky, hellGround, hellInfection;
    private static Material[] matterShared, matterShared2;
    private static Material groundShared, infectionShared;
    private static bool attempted;

    public static Shader RadGhost { get { Load(); return radGhost; } }
    public static Shader Hellfire { get { Load(); return hellfire; } }
    public static Shader HellPortal { get { Load(); return hellPortal; } }
    internal static Shader HellMatter { get { Load(); return hellMatter; } }
    internal static Shader HellSky { get { Load(); return hellSky; } }
    internal static Shader HellGround { get { Load(); return hellGround; } }
    internal static Shader HellInfection { get { Load(); return hellInfection; } }

    internal static Mesh Mesh(string key)
    {
        if (key == null) return null;
        if (!Meshes.TryGetValue(key, out Mesh mesh))
        {
            AssetBundle bundle = AssetStore.Bundle(MeshBundle, 24 * 1024 * 1024);
            Meshes[key] = mesh = bundle == null ? null : bundle.LoadAsset<Mesh>(key);
        }
        return mesh;
    }

    internal static Material[] MatterMaterials => matterShared ??= CreateMatterMaterials();

    internal static Material[] MatterMaterials2 => matterShared2 ??= new[] { MatterMaterials[0], MatterMaterials[1] };

    internal static Material GroundMaterial()
    {
        if (groundShared != null) return groundShared;
        Shader shader = HellGround;
        if (shader == null) return null;
        groundShared = new Material(shader) { name = "Hell Ground", enableInstancing = true };
        return groundShared;
    }

    internal static Material InfectionMaterial()
    {
        if (infectionShared != null) return infectionShared;
        Shader shader = HellInfection;
        if (shader == null) return null;
        infectionShared = new Material(shader) { name = "Hell Branching Infection" };
        return infectionShared;
    }

    internal static void Release()
    {
        SpookAudio.Release();
        RadGhostLook.ReleaseCaches();

        if (matterShared != null)
        {
            foreach (Material material in matterShared)
                if (material != null) UnityEngine.Object.Destroy(material);
            matterShared = null;
        }
        matterShared2 = null;
        if (groundShared != null) UnityEngine.Object.Destroy(groundShared);
        if (infectionShared != null) UnityEngine.Object.Destroy(infectionShared);
        groundShared = infectionShared = null;

        Meshes.Clear();
        AssetStore.ReleaseBundle(MeshBundle, true);
        AssetStore.ReleaseBundle(Resource, true);
        radGhost = hellfire = hellPortal = hellMatter = hellSky = hellGround = hellInfection = null;
        attempted = false;
    }

    private static readonly int CharId = Shader.PropertyToID("_Char");
    private static readonly int LayerId = Shader.PropertyToID("_Layer");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
    private static readonly int NoiseScaleId = Shader.PropertyToID("_NoiseScale");

    private static Material[] CreateMatterMaterials()
    {
        Shader shader = HellMatter;
        if (shader == null) shader = Hellfire;
        if (shader == null) return new Material[3];
        var result = new Material[3];
        for (int i = 0; i < result.Length; i++)
        {
            var material = new Material(shader)
            {
                name = "Hell " + (i == 0 ? "Obsidian" : i == 1 ? "Exposed Ribs" : "Furnace"),
                enableInstancing = true
            };
            material.SetColor(CharId, i == 0 ? new Color(.035f, .038f, .045f) : new Color(.095f, .063f, .052f));
            material.SetFloat(LayerId, i);
            material.SetFloat(IntensityId, i == 2 ? 2.1f : .18f);
            material.SetFloat(NoiseScaleId, .65f);
            result[i] = material;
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
                    else if (shader.name == "Boscali/Hellfire") hellfire = shader;
                    else if (shader.name == "Boscali/HellPortal") hellPortal = shader;
                    else if (shader.name == "Boscali/HellMatter") hellMatter = shader;
                    else if (shader.name == "Boscali/HellSky") hellSky = shader;
                    else if (shader.name == "Boscali/HellGround") hellGround = shader;
                    else if (shader.name == "Boscali/HellInfection") hellInfection = shader;
                }
        }
        catch (Exception error) { Debug.LogError("[Spooktober] spooktober.bundle: " + error.Message); }
        if (radGhost == null) Debug.LogWarning("[Spooktober] Boscali/RadGhost unavailable (nomodkit/mods/boscalisummer/tools/Compile-SpooktoberAssets.ps1): rad look is embers only");
        if (hellfire == null || hellPortal == null) Debug.LogWarning("[Spooktober] Boscali/Hellfire or HellPortal unavailable: hell look is embers only");
    }
}
