using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Effects;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Airframes.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BoscaliSummer.Features.Airframes.Presentation;

/// <summary>Model, paint and pictures of the UH-14.</summary>
internal static class Uh14Visuals
{
    private const string SkinName = "UH14_Skin";
    private const int MaxBundleBytes = 256 * 1024 * 1024;
    private static readonly string[] LiveryNames = { "Auxiliary Olive", "Hill Desert", "Coastal Grey" }; // in the order of the paint sheets below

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
        if (loaded) return;
        loaded = true;
        AssetBundle bundle = AssetStore.Bundle(Uh14Domain.BundleName, MaxBundleBytes);
        if (bundle == null)
        {
            Debug.LogWarning("[UH14] " + Uh14Domain.BundleName + " is not in the asset store.");
            return;
        }
        model = bundle.LoadAsset<GameObject>(Uh14Domain.AirframePrefabName);
        if (model != null) AssetStore.UseGameShaders(model);
        foreach (Material material in bundle.LoadAllAssets<Material>())
        {
            AssetStore.UseGameShader(material);
            materials[material.name] = material;
        }
    }

    internal static void Release()
    {
        foreach (Object thing in made) Object.Destroy(thing);
        made.Clear();
        materials.Clear();
        paintSheets = null;
        model = null;
        loaded = false;
        AssetStore.ReleaseBundle(Uh14Domain.BundleName, true);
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
        art.name = "UH14Art";
        art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        var nodes = new Dictionary<string, Transform>(StringComparer.Ordinal);
        foreach (Transform t in art.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = root.gameObject.layer;
            if (!nodes.ContainsKey(t.name)) nodes.Add(t.name, t);
        }
        AirframeInternals.Install(Uh14Domain.InternalsBundleName, SkinName, art.transform, nodes);
        foreach (Collider c in art.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        return nodes;
    }

    // The game's own skin shader shows bullet damage and takes the paint as its livery map.
    internal static void Paint(Aircraft aircraft, AircraftParameters parameters, Dictionary<string, Transform> nodes)
    {
        Material stock = AirframeInternals.FindDonorAircraftSkin(aircraft);
        if (stock == null) throw new InvalidOperationException("UH-14 found no aircraft skin on the donor.");

        var skins = new List<Renderer>(64);
        var slots = new List<byte>(64);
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

        // The bundle lists its materials, not their textures: the paint comes off the three skins the author tool made.
        Material art = materials[SkinName], desert = materials[SkinName + "_DESERT"], coast = materials[SkinName + "_COAST"];
        Texture normal = art.GetTexture(ShaderIds.BumpMap), metal = art.GetTexture(ShaderIds.MetallicGlossMap), occlusion = art.GetTexture(ShaderIds.OcclusionMap);
        Texture2D scars = AirframeInternals.Map(Uh14Domain.InternalsBundleName, "Damage");
        Texture2D dents = AirframeInternals.Map(Uh14Domain.InternalsBundleName, "NormalDmg");
        paintSheets = new[] { (Texture2D)art.GetTexture(ShaderIds.BaseMap), (Texture2D)desert.GetTexture(ShaderIds.BaseMap),
            (Texture2D)coast.GetTexture(ShaderIds.BaseMap) };
        var paint = new Material(stock) { name = SkinName, hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(paint);
        AirframeInternals.ResetSkinScalars(paint);
        paint.SetTexture(ShaderIds.Basecolor, paintSheets[0]);
        paint.SetTexture(ShaderIds.Livery, paintSheets[0]);
        paint.SetTexture(ShaderIds.Normal, normal);
        paint.SetTexture(ShaderIds.Metallic, metal);
        paint.SetTexture(ShaderIds.AO, occlusion);
        if (scars != null) paint.SetTexture(ShaderIds.BasecolorDmg, scars);
        if (dents != null) paint.SetTexture(ShaderIds.NormalDmg, dents);
        for (int i = 0; i < skins.Count; i++)
        {
            Material[] all = skins[i].sharedMaterials;
            all[slots[i]] = paint;
            skins[i].sharedMaterials = all;
        }
        AirframeSkin.Wire(aircraft, skins, slots);
        aircraft.gameObject.AddComponent<Uh14LiverySwapper>();

        // The hangar needs a stock livery behind each name; the swapper paints over what it loads.
        parameters.liveries = FactionCatalog.BuildLiveries(
            parameters,
            (LiveryNames[0], FactionCatalog.Bdf),
            (LiveryNames[1], FactionCatalog.Pala),
            (LiveryNames[2], null));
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

    internal static Texture2D SheetAt(int index) =>
        paintSheets != null && index >= 0 && index < paintSheets.Length ? paintSheets[index] : null;

    /// <summary>The display glass with nothing on it.</summary>
    internal static Material DarkGlass(Material displays)
    {
        var glass = new Material(displays) { name = "UH14_DarkGlass", hideFlags = HideFlags.DontUnloadUnusedAsset };
        made.Add(glass);
        glass.SetTexture(ShaderIds.BaseMap, null);
        glass.SetTexture(ShaderIds.EmissionMap, null);
        glass.SetColor(ShaderIds.BaseColor, new Color(.012f, .020f, .016f));
        glass.SetColor(ShaderIds.EmissionColor, Color.black);
        return glass;
    }

    internal static Sprite Picture(string asset)
    {
        Sprite sprite = AssetStore.Sprite(asset, 100f, 2 * 1024 * 1024);
        if (sprite != null) sprite.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sprite;
    }
}

/// <summary>Paints the UH-14 in the livery the player picked, or the faction's.</summary>
internal sealed class Uh14LiverySwapper : AirframeLiverySwapper<int>
{
    protected override int ResolveKind(string factionName, string liveryName) => Uh14Visuals.ResolveLiveryIndex(factionName, liveryName);
    protected override Texture2D ResolveTexture(int kind) => Uh14Visuals.SheetAt(kind);
}
