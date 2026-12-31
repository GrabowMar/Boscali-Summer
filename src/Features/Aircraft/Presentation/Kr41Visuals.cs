using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the KR-41.</summary>
internal static class Kr41Visuals
{
    private const string SkinName = "KR41_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] LiveryNames = { "BDF", "PALA" }; // BDF first, in the order of the paint sheets below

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
        if (loaded || !AssetStore.Has(Kr41Domain.BundleName)) return;
        loaded = true;
        model = AirframeInternals.LoadBundlePrefab(Kr41Domain.BundleName, MaxBundleBytes, Kr41Domain.JsonKey, null, materials);
        if (model == null)
            Debug.LogWarning("[KR41] " + Kr41Domain.BundleName + " is not in the asset store or missing prefab '" + Kr41Domain.JsonKey + "'.");
    }

    private static Material LoadMaterial(string name) =>
        AirframeInternals.LoadBundleMaterial(Kr41Domain.BundleName, MaxBundleBytes, materials, null, name);

    internal static void Release()
    {
        AirframeInternals.ClearBundleAssetIndex(Kr41Domain.BundleName);
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Kr41Domain.BundleName, true);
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
        art.name = "KR41Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(Kr41Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("KR-41 found no aircraft skin on the donor.");

        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
        foreach (Renderer r in aircraft.GetComponentsInChildren<Renderer>(true)) // the cockpit view's copies too
        {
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
        Material art = LoadMaterial(SkinName), pala = LoadMaterial(SkinName + "_PALA");
        Texture normal = art.GetTexture(ShaderIds.BumpMap), metal = art.GetTexture(ShaderIds.MetallicGlossMap), occlusion = art.GetTexture(ShaderIds.OcclusionMap);
        paintSheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)pala.GetTexture(ShaderIds.BaseMap) };
        var paint = new Material(stock) { name = SkinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, paintSheets[0]);
        paint.SetTexture(ShaderIds.Livery, paintSheets[0]);
        paint.SetTexture(ShaderIds.Normal, normal);
        paint.SetTexture(ShaderIds.Metallic, metal);
        paint.SetTexture(ShaderIds.AO, occlusion);
        AirframeInternals.BindLazyMap(paint, ShaderIds.BasecolorDmg, Kr41Domain.InternalsBundleName, "Damage");
        AirframeInternals.BindLazyMap(paint, ShaderIds.NormalDmg, Kr41Domain.InternalsBundleName, "NormalDmg");
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Kr41LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (LiveryNames[0], FactionCatalog.Bdf),
            (LiveryNames[1], FactionCatalog.Pala));
    }

    internal static int ResolveLiveryIndex(string faction, string liveryName)
    {
        int i = liveryName == null ? -1 : Array.IndexOf(LiveryNames, liveryName);
        if (i >= 0) return i;
        if (!string.IsNullOrEmpty(faction) &&
            (faction.IndexOf("PALA", StringComparison.OrdinalIgnoreCase) >= 0 ||
             faction.IndexOf("Primeva", StringComparison.OrdinalIgnoreCase) >= 0))
            return 1;
        return 0;
    }

    /// <summary>The glass as its pilot sees it: thinner, and no mirror.</summary>
    internal static Material InnerGlass(Material outer)
    {
        var clear = new Material(outer) { name = outer.name + "_Inside", hideFlags = HideFlags.DontUnloadUnusedAsset };
        clear.SetColor(ShaderIds.BaseColor, new Color(.22f, .18f, .10f, .07f));
        clear.SetFloat(ShaderIds.Metallic, 0f);
        clear.SetFloat(ShaderIds.Smoothness, 0f); // seen edge-on beside the bow, any polish mirrors the sky as a pale band
        made.Add(clear);
        return clear;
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

/// <summary>Paints the KR-41 in the livery the player picked, or the faction's.</summary>
internal sealed class Kr41LiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Kr41Visuals.ResolveLiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => Kr41Visuals.SheetAt(kind);
}
