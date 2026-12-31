using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

internal enum Kr37LiveryKind
{
    Default = 0,
    BdfDigitalGrey = 1,
    PalaMatteBlack = 2,
}

/// <summary>
/// Loads and installs the KR-37 Rosomakha's model, builds its liveries, picks one by livery or faction name, and supplies
/// its map icon, stores picture and KRD-9 missile model.
/// </summary>
internal static class Kr37Visuals
{
    internal const string InternalsBundle = "BoscaliSummer.KR37Rosomakha.internals.bundle";
    private const int MaxBundleBytes = 256 * 1024 * 1024;

    private static readonly (string matName, string texName, string outMatName)[] LiveryVariants =
    {
        (null, null, "KR37_Skin_Base"),
        ("KR37_Skin_BDF", "KR37_Skin_BDF_Basecolor", "KR37_Skin_BDF"),
        ("KR37_Skin_PALA", "KR37_Skin_PALA_Basecolor", "KR37_Skin_PALA"),
    };

    private static GameObject airframePrefab;
    private static GameObject krd9Prefab;
    private static bool loaded;
    private static readonly Dictionary<string, Texture2D> bundleTextures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Material> bundleMaterials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private static Material[] liveryMaterials;
    private static Texture2D[] liveryTextures;
    private static Sprite cachedMapIcon;
    private static Sprite cachedStoresProfile;
    private static Sprite cachedAirframeDiagram;

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Kr37Domain.BundleName);
        AssetStore.ReleaseBundle(Kr37Domain.BundleName, true);
        airframePrefab = null;
        krd9Prefab = null;
        loaded = false;
        bundleTextures.Clear();
        bundleMaterials.Clear();
        AirframeInternals.DestroyMaterials(ref liveryMaterials);
        liveryTextures = null;
        cachedMapIcon = null;
        cachedStoresProfile = null;
        cachedAirframeDiagram = null;
    }

    internal static Texture2D FindBundleTexture(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleTexture(Kr37Domain.BundleName, MaxBundleBytes, bundleTextures, name);
    }

    private static Material FindBundleMaterial(string name)
    {
        EnsureLoaded();
        return AirframeInternals.LoadBundleMaterial(Kr37Domain.BundleName, MaxBundleBytes, bundleMaterials, bundleTextures, name);
    }

    internal static GameObject LoadKrd9Prefab()
    {
        EnsureLoaded();
        if (krd9Prefab == null && AssetStore.Has(Kr37Domain.BundleName))
            krd9Prefab = AirframeInternals.LoadBundlePrefab(
                Kr37Domain.BundleName, MaxBundleBytes, Kr37Domain.Krd9PrefabName, bundleTextures, bundleMaterials);
        return krd9Prefab;
    }

    internal static Sprite LoadMapIcon()
    {
        if (cachedMapIcon != null) return cachedMapIcon;
        cachedMapIcon = AssetStore.Sprite(Kr37Domain.MapIconAsset, 100f, 512 * 1024);
        if (cachedMapIcon != null) cachedMapIcon.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedMapIcon;
    }

    internal static Sprite LoadStoresProfile()
    {
        if (cachedStoresProfile != null) return cachedStoresProfile;
        cachedStoresProfile = AssetStore.Sprite(Kr37Domain.StoresProfileAsset, 100f, 1024 * 1024);
        if (cachedStoresProfile == null)
            cachedStoresProfile = AssetStore.Sprite(Kr37Domain.StoresProfileAsset + ".png", 100f, 1024 * 1024);
        if (cachedStoresProfile != null) cachedStoresProfile.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedStoresProfile;
    }

    internal static Sprite LoadAirframeDiagram()
    {
        if (cachedAirframeDiagram != null) return cachedAirframeDiagram;
        cachedAirframeDiagram = AssetStore.Sprite(Kr37Domain.AirframeDiagramAsset, 100f, 1024 * 1024);
        if (cachedAirframeDiagram == null)
            cachedAirframeDiagram = AssetStore.Sprite(Kr37Domain.AirframeDiagramAsset + ".png", 100f, 1024 * 1024);
        if (cachedAirframeDiagram != null) cachedAirframeDiagram.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return cachedAirframeDiagram;
    }

    internal static bool HasBundlePrefab
    {
        get
        {
            EnsureLoaded();
            return airframePrefab != null;
        }
    }

    private static void EnsureLoaded()
    {
        if (loaded || !AssetStore.Has(Kr37Domain.BundleName)) return;
        loaded = true;
        airframePrefab = AirframeInternals.LoadBundlePrefab(
            Kr37Domain.BundleName, MaxBundleBytes, Kr37Domain.AirframePrefabName, bundleTextures, bundleMaterials);
        if (airframePrefab == null)
        {
            Debug.LogWarning("[KR37] kr37-rosomakha.bundle is not present or missing prefab '" + Kr37Domain.AirframePrefabName + "'.");
            return;
        }
        Debug.Log("[KR37] Bundle loaded: airframe=True, textures=" + bundleTextures.Count + ", materials=" + bundleMaterials.Count);
    }

    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        EnsureLoaded();
        if (airframePrefab == null)
            throw new InvalidOperationException("KR-37 Rosomakha bundle prefab 'BS_KR37Rosomakha' could not be loaded.");

        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null) r.enabled = false;
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            if (c != null) c.enabled = false;

        GameObject art = Object.Instantiate(airframePrefab, root, false);
        art.name = "KR37Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        // Scale the authored meshes and anchors together before the game binds physics and cockpit systems.
        art.transform.localScale = Vector3.one * Kr37Domain.AirframeScale;

        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            if (t == null) continue;
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }

        if (nodes.TryGetValue("BS_KR37_Fuselage_Radome", out Transform radome) && radome != null &&
            root.InverseTransformPoint(radome.position).z < 2f)
        {
            art.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        }
        AirframeInternals.Install(InternalsBundle, "KR37_Skin", art.transform, nodes);

        foreach (Collider c in art.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.DestroyImmediate(c);

        return nodes;
    }

    internal static void RefitMaterials(Aircraft aircraft, Dictionary<string, Transform> nodes)
    {
        var skins = new List<Renderer>();
        var slots = new List<byte>();
        foreach (Transform t in nodes.Values)
        {
            if (t == null || !t.TryGetComponent(out Renderer r)) continue;
            int slot = Array.FindIndex(r.sharedMaterials, m => m != null && m.name.StartsWith("KR37_Skin", StringComparison.Ordinal));
            if (slot < 0) continue;
            skins.Add(r);
            slots.Add((byte)slot);
        }

        if (skins.Count == 0)
        {
            Debug.LogWarning("[KR37] No KR37_Skin renderers found on bundle prefab.");
            return;
        }

        EnsureLiveryMaterials(aircraft, skins[0].sharedMaterials[slots[0]]);

        for (int i = 0; i < skins.Count; i++)
        {
            Material[] worn = skins[i].sharedMaterials;
            worn[slots[i]] = GetLiveryMaterial(Kr37LiveryKind.Default);
            skins[i].sharedMaterials = worn;
        }

        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Kr37LiverySwapper>();
    }

    internal static Material GetLiveryMaterial(Kr37LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryMaterials != null && idx >= 0 && idx < liveryMaterials.Length && liveryMaterials[idx] != null)
            return liveryMaterials[idx];
        return liveryMaterials != null && liveryMaterials.Length > 0 ? liveryMaterials[0] : null;
    }

    internal static Texture2D GetLiveryTexture(Kr37LiveryKind kind)
    {
        int idx = (int)kind;
        if (liveryTextures != null && idx >= 0 && idx < liveryTextures.Length) return liveryTextures[idx];
        return null;
    }

    internal static Material BuildKrd9SkinMaterial(Aircraft donorAircraft)
    {
        EnsureLoaded();
        Material template = GetLiveryMaterial(Kr37LiveryKind.Default);
        if (template == null && donorAircraft != null)
        {
            bundleMaterials.TryGetValue("KR37_Skin", out Material authoredSkin);
            EnsureLiveryMaterials(donorAircraft, authoredSkin);
            template = GetLiveryMaterial(Kr37LiveryKind.Default);
        }
        return template;
    }

    private static void EnsureLiveryMaterials(Aircraft aircraft, Material bundleSkin)
    {
        if (liveryMaterials != null && liveryMaterials[0] != null) return;
        EnsureLoaded();
        AirframeInternals.BuildLiveryMaterials(
            aircraft,
            bundleSkin,
            "KR37_Skin",
            InternalsBundle,
            FindBundleTexture,
            FindBundleMaterial,
            LiveryVariants,
            out liveryMaterials,
            out liveryTextures,
            bumpScale: 0.62f,
            logTag: "KR37");
    }

    internal static Kr37LiveryKind ResolveLivery(string factionName, string liveryName)
    {
        if (!string.IsNullOrEmpty(liveryName))
        {
            if (liveryName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.PalaMatteBlack;
            if (liveryName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.BdfDigitalGrey;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.PalaMatteBlack;
            if (factionName.IndexOf("BDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                factionName.IndexOf("Boscali", StringComparison.OrdinalIgnoreCase) >= 0) return Kr37LiveryKind.BdfDigitalGrey;
        }
        return Kr37LiveryKind.BdfDigitalGrey;
    }
}

internal sealed class Kr37LiverySwapper : AirframeLiverySwapper<Kr37LiveryKind>
{
    private static readonly string[] FallbackNames = { "BDF", "PALA" };

    protected override Kr37LiveryKind InitialKind => Kr37LiveryKind.BdfDigitalGrey;
    protected override string[] FallbackLiveryNames => FallbackNames;
    protected override Kr37LiveryKind ResolveKind(string factionName, string liveryName) => Kr37Visuals.ResolveLivery(factionName, liveryName);
    protected override Texture2D ResolveTexture(Kr37LiveryKind kind) => Kr37Visuals.GetLiveryTexture(kind);
}
