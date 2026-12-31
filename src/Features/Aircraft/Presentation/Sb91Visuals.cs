using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using BoscaliSummer.Features.Airframes.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal enum Sb91LiveryKind
{
    Bdf = 0,
    Pala = 1,
}

/// <summary>Model, BDF/PALA paint, gold canopy glass, lamps, sprites, and 4-engine thrust FX for the SB-91 Needletail.</summary>
internal static class Sb91Visuals
{
    private const string SkinPrefix = "SB91_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private const int LiveryCount = 2;

    private static readonly (string matName, string texName, string outMatName)[] LiveryVariants =
    {
        ("SB91_Skin_BDF", "SB91_Skin_BDF_Basecolor", "SB91_Skin_BDF"),
        ("SB91_Skin_PALA", "SB91_Skin_PALA_Basecolor", "SB91_Skin_PALA"),
    };

    private static readonly Color GoldGlassColor = new Color(0.30f, 0.17f, 0.035f, 0.38f);

    private static GameObject airframePrefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Material goldGlassMaterial;
    private static Material darkScreenMaterial;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return airframePrefab != null;
        }
    }

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Sb91Domain.BundleName);
        AssetStore.ReleaseBundle(Sb91Domain.BundleName, true);
        airframePrefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        liveryTextures = null;
        if (goldGlassMaterial != null) { Object.Destroy(goldGlassMaterial); goldGlassMaterial = null; }
        if (darkScreenMaterial != null) { Object.Destroy(darkScreenMaterial); darkScreenMaterial = null; }
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleTexture(Sb91Domain.BundleName, MaxBundleBytes, bundleTextures, name);
    }

    private static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleMaterial(Sb91Domain.BundleName, MaxBundleBytes, bundleMaterials, bundleTextures, name);
    }

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Sb91Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Sb91Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Sb91Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        if (cachedAirframeDiagram != null) cachedAirframeDiagram.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedAirframeDiagram;
    }

    private static void EnsureLoaded()
    {
        if (loaded || !AssetStore.Has(Sb91Domain.BundleName)) return;
        loaded = true;
        airframePrefab = AirframeInternals.LoadBundlePrefab(
            Sb91Domain.BundleName, MaxBundleBytes, Sb91Domain.AirframePrefabName, bundleTextures, bundleMaterials);
        if (airframePrefab == null)
        {
            Debug.LogWarning("[SB91] " + Sb91Domain.BundleName + " is not present or missing prefab '" + Sb91Domain.AirframePrefabName + "'.");
            return;
        }
        Debug.Log("[SB91] Bundle loaded: airframe=True, textures=" + bundleTextures.Count + ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (airframePrefab == null)
            throw new InvalidOperationException("SB-91 Needletail bundle prefab 'BS_SB91Needletail' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(airframePrefab, root, false);
        art.name = "SB91Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        art.transform.localScale = Vector3.one;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        AirframeInternals.Install(Sb91Domain.InternalsBundleName, SkinPrefix, art.transform, nodes);

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skinList = new List<Renderer>(64);
        var skinSlots = new List<byte>(64);
        var pbrNonSkin = new HashSet<Material>();
        var lampMaterials = new HashSet<Material>();

        Material glassMat = GetOrBuildGoldGlass();
        Material screenMat = GetOrBuildDarkScreen();

        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r) || r == null) continue;
            Material[] mats = r.sharedMaterials;
            if (mats == null) continue;
            bool changed = false;
            bool isGlassObj = false;

            for (int i = 0; i < mats.Length; i++)
            {
                Material m = mats[i];
                if (m == null) continue;
                string name = m.name;
                if (name.StartsWith(SkinPrefix, StringComparison.Ordinal))
                {
                    skinList.Add(r);
                    skinSlots.Add((byte)i);
                }
                else if (name.StartsWith("SB91_Glass", StringComparison.Ordinal))
                {
                    isGlassObj = true;
                    if (glassMat != null) { mats[i] = glassMat; changed = true; }
                }
                else if (name.StartsWith("SB91_Screen", StringComparison.Ordinal))
                {
                    if (screenMat != null && !string.Equals(t.name, "Screen_Map", StringComparison.Ordinal))
                    {
                        mats[i] = screenMat;
                        changed = true;
                    }
                }
                else if (name.StartsWith("SB91_Lamp_", StringComparison.Ordinal))
                {
                    lampMaterials.Add(m);
                }
                else if (name.StartsWith("SB91_Mech", StringComparison.Ordinal) ||
                         name.StartsWith("SB91_Cockpit", StringComparison.Ordinal) ||
                         name.StartsWith("SB91_Panels", StringComparison.Ordinal))
                {
                    pbrNonSkin.Add(m);
                }
            }

            if (changed) r.sharedMaterials = mats;
            if (isGlassObj) r.shadowCastingMode = ShadowCastingMode.Off;
        }

        foreach (Material m in pbrNonSkin)
            AirframeInternals.EnsureNonSkinPbrKeywords(m);

        ConfigureLampMaterials(lampMaterials);

        if (skinList.Count == 0)
        {
            Debug.LogWarning("[SB91] No SB91_Skin renderers found on bundle prefab.");
            return;
        }

        if (liveryMaterials == null || liveryMaterials[0] == null)
        {
            EnsureLoaded();
            AirframeInternals.BuildLiveryMaterials(
                aircraft,
                skinList[0].sharedMaterial,
                SkinPrefix,
                Sb91Domain.InternalsBundleName,
                FindBundleTexture,
                FindBundleMaterial,
                LiveryVariants,
                out liveryMaterials,
                out liveryTextures,
                bumpScale: 1f,
                logTag: "SB91");
        }

        Material defaultSkin = GetLiveryMaterial(Sb91LiveryKind.Bdf);
        if (defaultSkin != null)
        {
            for (int i = 0; i < skinList.Count; i++)
                AirframeInternals.ReplaceMaterialSlot(skinList[i], SkinPrefix, defaultSkin);
        }

        AirframeSkin.Wire(aircraft, skinList, skinSlots);
        aircraft.gameObject.AddComponent<Sb91LiverySwapper>();
    }

    private static Material GetOrBuildGoldGlass()
    {
        if (goldGlassMaterial != null) return goldGlassMaterial;
        Material authored = FindBundleMaterial("SB91_Glass");
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        Material mat = authored != null ? new Material(authored) : (shader != null ? new Material(shader) : null);
        if (mat == null) return null;
        mat.name = "SB91_Glass_Gold";
        mat.hideFlags = HideFlags.DontUnloadUnusedAsset;

        // Preserve authored URP/Lit dense gold-tinted radar-absorbing canopy film.
        if (mat.HasProperty(ShaderIds.Surface)) mat.SetFloat(ShaderIds.Surface, 1f);
        if (mat.HasProperty(ShaderIds.Blend)) mat.SetFloat(ShaderIds.Blend, 0f);
        if (mat.HasProperty(ShaderIds.SrcBlend)) mat.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.SrcAlpha);
        if (mat.HasProperty(ShaderIds.DstBlend)) mat.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty(ShaderIds.ZWrite)) mat.SetFloat(ShaderIds.ZWrite, 0f);
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, GoldGlassColor);
        if (mat.HasProperty(ShaderIds.Color)) mat.SetColor(ShaderIds.Color, GoldGlassColor);
        if (mat.HasProperty(ShaderIds.Metallic)) mat.SetFloat(ShaderIds.Metallic, 0.35f);
        if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 0.92f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        goldGlassMaterial = mat;
        return goldGlassMaterial;
    }

    private static Material GetOrBuildDarkScreen()
    {
        if (darkScreenMaterial != null) return darkScreenMaterial;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { name = "SB91_Screen_Dark", hideFlags = HideFlags.DontUnloadUnusedAsset };
        if (mat.HasProperty(ShaderIds.BaseColor)) mat.SetColor(ShaderIds.BaseColor, new Color(0.012f, 0.016f, 0.018f, 1f));
        if (mat.HasProperty(ShaderIds.Metallic)) mat.SetFloat(ShaderIds.Metallic, 0.1f);
        if (mat.HasProperty(ShaderIds.Smoothness)) mat.SetFloat(ShaderIds.Smoothness, 0.88f);
        if (mat.HasProperty(ShaderIds.EmissionColor)) mat.SetColor(ShaderIds.EmissionColor, Color.black);
        darkScreenMaterial = mat;
        return darkScreenMaterial;
    }

    private static void ConfigureLampMaterials(HashSet<Material> lampMats)
    {
        foreach (Material m in lampMats)
        {
            if (m == null) continue;
            Color col;
            if (m.name.IndexOf("Red", StringComparison.OrdinalIgnoreCase) >= 0) col = new Color(1.0f, 0.14f, 0.10f);
            else if (m.name.IndexOf("Amber", StringComparison.OrdinalIgnoreCase) >= 0) col = new Color(1.0f, 0.62f, 0.08f);
            else if (m.name.IndexOf("Green", StringComparison.OrdinalIgnoreCase) >= 0) col = new Color(0.16f, 0.96f, 0.34f);
            else col = new Color(0.95f, 0.97f, 1.0f);

            if (m.HasProperty(ShaderIds.BaseColor)) m.SetColor(ShaderIds.BaseColor, col);
            if (m.HasProperty(ShaderIds.EmissionColor))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor(ShaderIds.EmissionColor, col * 2.2f);
            }
        }
    }

    internal static Material GetLiveryMaterial(Sb91LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Sb91LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static Sb91LiveryKind ResolveLivery(string factionName, string liveryName) =>
        Sb91Domain.ResolveLiveryIndex(factionName, liveryName) == 1 ? Sb91LiveryKind.Pala : Sb91LiveryKind.Bdf;
}

internal sealed class Sb91LiverySwapper : AirframeLiverySwapper<Sb91LiveryKind>
{
    protected override Sb91LiveryKind InitialKind => Sb91LiveryKind.Bdf;
    protected override string[] FallbackLiveryNames => Sb91Domain.LiveryKeys;
    protected override Sb91LiveryKind ResolveKind(string factionName, string liveryName) => Sb91Visuals.ResolveLivery(factionName, liveryName);
    protected override Texture2D ResolveTexture(Sb91LiveryKind kind) => Sb91Visuals.GetLiveryTexture(kind);
}

internal sealed class Sb91ThrustFxDriver : MonoBehaviour
{
    [SerializeField] private Transform[] exhaustAnchors;
    [SerializeField] private Turbofan[] engines;
    private Aircraft aircraft;
    private Sb91Systems systems;
    private AircraftThrustFx thrustFx;

    internal void Bind(Transform[] anchors, Turbofan[] fans)
    {
        exhaustAnchors = anchors;
        engines = fans;
    }

    private void Start()
    {
        if (exhaustAnchors == null || exhaustAnchors.Length == 0 || Application.isBatchMode || GameManager.IsHeadless) return;
        aircraft = GetComponent<Aircraft>();
        systems = GetComponent<Sb91Systems>();
        if (aircraft == null) return;

        AircraftThrustProfile profile = AircraftThrustProfile.ForPreset(AircraftThrustPreset.HeavyTurbofan);
        var specs = new AircraftThrustEmitterSpec[exhaustAnchors.Length];
        for (int i = 0; i < exhaustAnchors.Length; i++)
            specs[i] = AircraftThrustEmitterSpec.Create(exhaustAnchors[i], profile, groupId: i, scale: 1.45f);
        thrustFx = AircraftThrustFx.Install(aircraft, specs, autoSampleThrottle: false);
    }

    private void LateUpdate()
    {
        if (thrustFx == null || aircraft == null || Application.isBatchMode || GameManager.IsHeadless) return;
        ControlInputs inp = aircraft.GetInputs();
        float throttle = inp != null ? Mathf.Clamp01(inp.throttle) : 0f;
        bool dead = aircraft.disabled || !aircraft.Ignition;
        bool sleeping = systems != null && systems.InnerEnginesSleeping;

        for (int i = 0; i < exhaustAnchors.Length; i++)
        {
            bool isInner = i == 1 || i == 2;
            Turbofan fan = engines != null && i < engines.Length ? engines[i] : null;
            bool alive = (fan == null || (fan.isActiveAndEnabled && fan.gameObject.activeInHierarchy)) && !(sleeping && isInner);
            float rpm = fan != null && alive ? Mathf.Clamp01(fan.GetRPMRatio()) : 0f;
            float ab = alive && !dead && throttle > 0.86f ? Mathf.InverseLerp(0.86f, 1.0f, throttle) : 0f;
            thrustFx.SetGroup(i, new AircraftThrustInput(
                throttle: alive ? throttle : 0f,
                afterburner: ab,
                rpmRatio: rpm,
                airDensity: 0f,
                suppression: 1f,
                powerFactor: !dead && alive ? 1f : 0f,
                isShutDown: dead || !alive));
        }
    }
}
