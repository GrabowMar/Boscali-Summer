using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the KM-24.</summary>
internal static class Km24Visuals
{
    private const string SkinName = "KM24_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] SkinMaterials = { SkinName, SkinName + "_PALA" }; // in the order of Km24Domain.LiveryNames

    private static bool loaded;
    private static GameObject model;
    private static readonly Dictionary<string, Material> materials = new(StringComparer.Ordinal);
    private static readonly List<Object> made = new();
    private static Texture2D[] paintSheets;

    internal static bool HasBundlePrefab
    {
        get
        {
            Load();
            return model != null;
        }
    }

    private static void Load()
    {
        if (loaded || !AssetStore.Has(Km24Domain.BundleName)) return;
        loaded = true;
        model = AirframeInternals.LoadBundlePrefab(Km24Domain.BundleName, MaxBundleBytes, Km24Domain.AirframePrefabName, null, materials);
        if (model == null)
            Debug.LogWarning("[KM24] " + Km24Domain.BundleName + " is not in the asset store or missing prefab '" + Km24Domain.AirframePrefabName + "'.");
    }

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Km24Domain.BundleName, MaxBundleBytes, materials, null, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Km24Domain.BundleName);
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Km24Domain.BundleName, true);
    }

    /// <summary>Hides the donor's art and puts the model in its place. Returns the model's nodes by name.</summary>
    internal static Dictionary<string, Transform> InstallModel(Aircraft aircraft)
    {
        Load();
        Transform root = aircraft.transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
        foreach (LODGroup old in root.GetComponentsInChildren<LODGroup>(true)) Object.DestroyImmediate(old);
        foreach (Collider old in root.GetComponentsInChildren<Collider>(true)) old.enabled = false;

        GameObject art = Object.Instantiate(model, root, false);
        art.name = "KM24Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(Km24Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("KM-24 found no aircraft skin on the donor.");

        var skins = new List<Renderer>(96);
        var slots = new List<byte>(96);
        foreach (Transform node in nodes.Values)
        {
            if (!node.TryGetComponent(out Renderer r)) continue;
            Material[] all = r.sharedMaterials;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (all[i].name.StartsWith(SkinName, StringComparison.Ordinal))
                {
                    skins.Add(r);
                    slots.Add((byte)i);
                }
                else AirframeInternals.EnsureNonSkinPbrKeywords(all[i]);
            }
        }

        // The bundle lists its materials, not their textures: the paint comes off the two skins the author tool made.
        Material art = LoadMaterial(SkinName);
        paintSheets = Array.ConvertAll(SkinMaterials, name => (Texture2D)LoadMaterial(name).GetTexture(ShaderIds.BaseMap));
        var paint = new Material(stock) { name = SkinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, paintSheets[0]);
        paint.SetTexture(ShaderIds.Livery, paintSheets[0]);
        paint.SetTexture(ShaderIds.Normal, art.GetTexture(ShaderIds.BumpMap));
        paint.SetTexture(ShaderIds.Metallic, art.GetTexture(ShaderIds.MetallicGlossMap));
        paint.SetTexture(ShaderIds.AO, art.GetTexture(ShaderIds.OcclusionMap));
        AirframeInternals.BindLazyMap(paint, ShaderIds.BasecolorDmg, Km24Domain.InternalsBundleName, "Damage");
        AirframeInternals.BindLazyMap(paint, ShaderIds.NormalDmg, Km24Domain.InternalsBundleName, "NormalDmg");
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Km24LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (Km24Domain.LiveryNames[0], FactionCatalog.Bdf),
            (Km24Domain.LiveryNames[1], FactionCatalog.Pala));
    }

    internal static Texture2D SheetAt(int index) =>
        paintSheets != null && index >= 0 && index < paintSheets.Length ? paintSheets[index] : null;

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the KM-24 in the livery the player picked, or the faction's.</summary>
internal sealed class Km24LiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Km24Domain.LiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => Km24Visuals.SheetAt(kind);
}
